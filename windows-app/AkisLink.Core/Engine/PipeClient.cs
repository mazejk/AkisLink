using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AkisLink.Core.Models;

namespace AkisLink.Core.Engine;

public static class PipeClient
{
    public const string PipeName = "FCarriersServicePipe";

    public static async Task<PipeReply?> SendAsync(PipeCommand command, string pipeName = PipeName, int timeoutMs = 800, CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(Math.Max(100, timeoutMs));
            var token = timeoutCts.Token;

            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(timeoutMs, token).ConfigureAwait(false);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);

            string payload = JsonSerializer.Serialize(command);
            await writer.WriteLineAsync(payload.AsMemory(), token).ConfigureAwait(false);
            string? line = await reader.ReadLineAsync(token).ConfigureAwait(false);
            if (string.IsNullOrEmpty(line)) return null;
            return JsonSerializer.Deserialize<PipeReply>(line, SettingsStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
