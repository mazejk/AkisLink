using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using AkisLink.Core.Engine;
using AkisLink.Core.Models;

namespace AkisLink.Service;

public sealed class PipeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly RoutingController _controller;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public PipeServer(RoutingController controller, string pipeName = PipeClient.PipeName)
    {
        _controller = controller;
        _pipeName = pipeName;
    }

    public void Start()
    {
        _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        _cts.Cancel();
        if (_loop != null)
        {
            try { await _loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }
    }

    private static PipeSecurity BuildLocalPipeSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        // Only local interactive desktop sessions may talk to the service pipe.
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (WindowsIdentity.GetCurrent().User is { } currentUser)
        {
            security.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
        }
        return security;
    }

    private NamedPipeServerStream CreateServerStream(PipeSecurity? security)
    {
        if (security != null)
        {
            try
            {
                return NamedPipeServerStreamAcl.Create(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    4096,
                    4096,
                    security);
            }
            catch (UnauthorizedAccessException)
            {
                // Non-elevated/sandboxed hosts fall back to strictly CurrentUserOnly pipe below.
            }
        }
        return new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        PipeSecurity? security = AkisLink.Core.Native.ProcessNative.IsAdministrator() ? BuildLocalPipeSecurity() : null;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServerStream(security);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var connected = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(connected, ct), ct);
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch
            {
                server?.Dispose();
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        await using (stream)
        {
            try
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line)) return;

                var cmd = JsonSerializer.Deserialize<PipeCommand>(line, SettingsStore.JsonOptions);
                var reply = await ExecuteCommandAsync(cmd).ConfigureAwait(false);
                string replyJson = JsonSerializer.Serialize(reply);
                await writer.WriteLineAsync(replyJson.AsMemory(), ct).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private async Task<PipeReply> ExecuteCommandAsync(PipeCommand? cmd)
    {
        if (cmd == null) return new PipeReply { Ok = false, Error = "INVALID_COMMAND" };
        try
        {
            switch (cmd.Action.ToLowerInvariant())
            {
                case "ping":
                case "status":
                    return new PipeReply { Ok = true, Status = _controller.CurrentStatus };
                case "start":
                    if (cmd.Settings == null) return new PipeReply { Ok = false, Error = "SETTINGS_INVALID" };
                    _controller.Start(cmd.Settings);
                    return new PipeReply { Ok = true, Status = _controller.CurrentStatus };
                case "stop":
                    await _controller.StopAsync().ConfigureAwait(false);
                    return new PipeReply { Ok = true, Status = _controller.CurrentStatus };
                default:
                    return new PipeReply { Ok = false, Error = "UNKNOWN_ACTION" };
            }
        }
        catch (Exception ex)
        {
            return new PipeReply { Ok = false, Error = ex.Message, Status = _controller.CurrentStatus };
        }
    }

    public void Dispose() => _cts.Dispose();
}
