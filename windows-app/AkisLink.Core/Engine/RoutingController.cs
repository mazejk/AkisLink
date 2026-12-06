using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AkisLink.Core.Models;
using AkisLink.Core.Native;

namespace AkisLink.Core.Engine;

public sealed class RoutingController : IDisposable
{
    private readonly string _baseDirectory;
    private readonly string _runtimeDirectory;
    private readonly object _gate = new();
    private CancellationTokenSource? _sessionCts;
    private Task? _sessionTask;
    private Process? _singBox;
    private SessionStatus _status = new();

    public RoutingController(string baseDirectory, string runtimeDirectory)
    {
        _baseDirectory = baseDirectory;
        _runtimeDirectory = runtimeDirectory;
        Directory.CreateDirectory(_runtimeDirectory);
    }

    public SessionStatus CurrentStatus
    {
        get
        {
            lock (_gate)
            {
                var snap = CloneStatus(_status);
                if (snap.Phase == "ROUTING_READY" && (_singBox == null || _singBox.HasExited))
                {
                    snap.Phase = "STOPPED";
                }
                return snap;
            }
        }
    }

    public string? FindSingBoxPath()
    {
        var candidates = new[]
        {
            Path.Combine(_baseDirectory, "bin", "sing-box.exe"),
            Path.Combine(_baseDirectory, "sing-box.exe"),
            Path.GetFullPath(Path.Combine(_baseDirectory, "..", "windows", "bin", "sing-box.exe"))
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public void Start(AppSettings settings)
    {
        lock (_gate)
        {
            if (_sessionTask != null && !_sessionTask.IsCompleted)
            {
                throw new InvalidOperationException("CLIENT_ALREADY_RUNNING");
            }
            var cloned = settings.Clone();
            SettingsStore.Normalize(cloned);
            _sessionCts = new CancellationTokenSource();
            var ct = _sessionCts.Token;
            UpdateStatus("STARTING", "", 0, 0, "", "", cloned.ConnectionFingerprint());
            _sessionTask = Task.Run(() => RunSessionAsync(cloned, ct), ct);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? task;
        Process? proc;
        lock (_gate)
        {
            cts = _sessionCts;
            task = _sessionTask;
            proc = _singBox;
        }
        try { cts?.Cancel(); } catch { }
        try
        {
            if (proc != null && !proc.HasExited) proc.Kill(entireProcessTree: true);
        }
        catch { }
        if (task != null)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
        }
        UpdateStatus("STOPPED", "", 0, 0, "", "", "");
    }

    private async Task RunSessionAsync(AppSettings settings, CancellationToken ct)
    {
        bool isUsbAdb = string.Equals(settings.ConnectionMode, "usb", StringComparison.OrdinalIgnoreCase);
        bool isUsbRndis = string.Equals(settings.ConnectionMode, "usb_rndis", StringComparison.OrdinalIgnoreCase);
        string? singBoxPath = FindSingBoxPath();
        if (singBoxPath == null)
        {
            UpdateStatus("FAILED", "ENGINE_MISSING");
            return;
        }
        if (!ProcessNative.IsAdministrator())
        {
            UpdateStatus("FAILED", "START_DENIED");
            return;
        }

        string? adbPath = null;
        bool adbForwarded = false;
        string resolvedAdapter = "Wi-Fi";
        string? serverOverride = null;
        Guid adapterGuid = Guid.Empty;

        try
        {
            if (isUsbAdb)
            {
                adbPath = AdbHelper.ResolveExecutable(settings.AdbPath, _baseDirectory);
                if (adbPath == null)
                {
                    UpdateStatus("FAILED", "ADB_MISSING");
                    return;
                }
                UpdateStatus("WAIT_USB", "", 0, 0, "", "", settings.ConnectionFingerprint());
                DateTime deadline = DateTime.UtcNow.AddMinutes(10);
                while (!await AdbHelper.IsDeviceReadyAsync(adbPath, ct).ConfigureAwait(false))
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        UpdateStatus("FAILED", "USB_NO_DEVICE");
                        return;
                    }
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                }
                var (fwdExit, _) = await AdbHelper.RunAsync(adbPath, $"forward tcp:{settings.Port} tcp:{settings.Port}", ct).ConfigureAwait(false);
                if (fwdExit != 0)
                {
                    UpdateStatus("FAILED", "USB_NO_DEVICE");
                    return;
                }
                adbForwarded = true;
            }
            else if (isUsbRndis)
            {
                UpdateStatus("WAIT_USB", "", 0, 0, "", "", settings.ConnectionFingerprint());
                DateTime deadline = DateTime.UtcNow.AddMinutes(10);
                UsbRndisAdapter? rndis;
                while ((rndis = UsbNetworkNative.FindActiveUsbRndisAdapter()) == null)
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        UpdateStatus("FAILED", "USB_RNDIS_MISSING");
                        return;
                    }
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                }
                resolvedAdapter = rndis.AdapterName;
                serverOverride = rndis.PhoneGatewayIpv4;
            }
            else
            {
                if (!SettingsStore.IsValidSsid(settings.Ssid))
                {
                    UpdateStatus("FAILED", "SSID_INVALID");
                    return;
                }
                UpdateStatus("WAIT_WIFI", "", 0, 0, "", "", settings.ConnectionFingerprint());
                DateTime deadline = DateTime.UtcNow.AddMinutes(10);
                WifiInterfaceStatus? matched = null;
                while ((matched = FindConnectedHotspot(settings.Ssid, settings.InterfaceAlias)) == null)
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        UpdateStatus("FAILED", "WIFI_TIMEOUT");
                        return;
                    }
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                }
                resolvedAdapter = string.IsNullOrWhiteSpace(matched.AdapterName)
                    ? (settings.InterfaceAlias == "Auto" ? "Wi-Fi" : settings.InterfaceAlias)
                    : matched.AdapterName;
                adapterGuid = matched.InterfaceGuid;
                await Task.Delay(2500, ct).ConfigureAwait(false);
            }

            string targetServer = isUsbAdb ? "127.0.0.1" : (serverOverride ?? settings.PhoneAddress.Trim());
            string? probeError = await ProbeSocks5Async(targetServer, settings.Port, ct).ConfigureAwait(false);
            if (probeError != null)
            {
                UpdateStatus("FAILED", probeError);
                return;
            }

            // Clean up any orphaned AkisLink sing-box.exe from an earlier crashed session and pick a free TUN name.
            await CleanupOrphanedSingBoxAsync(singBoxPath, ct).ConfigureAwait(false);
            string tunName = PickAvailableTunName();

            var built = SingBoxConfigBuilder.Build(settings, resolvedAdapter, serverOverride: serverOverride, tunInterfaceName: tunName);
            string configPath = Path.Combine(_runtimeDirectory, "hotspot.json");
            ProcessNative.SaveTextAtomic(configPath, built.Json);

            // Validate config before launching
            if (!await CheckSingBoxConfigAsync(singBoxPath, configPath, ct).ConfigureAwait(false))
            {
                UpdateStatus("FAILED", "SETTINGS_INVALID");
                return;
            }

            string logPath = Path.Combine(_runtimeDirectory, "client.log");
            string errPath = Path.Combine(_runtimeDirectory, "client-error.log");
            var psi = new ProcessStartInfo(singBoxPath, $"run -c \"{configPath}\"")
            {
                WorkingDirectory = _runtimeDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start sing-box");
            lock (_gate) _singBox = proc;

            _ = RedirectToFileAsync(proc.StandardOutput, logPath);
            _ = RedirectToFileAsync(proc.StandardError, errPath);

            string startedUtc = DateTime.UtcNow.ToString("o");
            UpdateStatus("ROUTING_READY", "", proc.Id, built.ApiPort, built.ApiSecret, startedUtc, settings.ConnectionFingerprint());

            int disconnectStreak = 0;
            while (!proc.HasExited && !ct.IsCancellationRequested)
            {
                await Task.Delay(2000, ct).ConfigureAwait(false);
                if (proc.HasExited) break;

                if (isUsbAdb)
                {
                    bool usbUp = adbPath != null && await AdbHelper.IsDeviceReadyAsync(adbPath, ct).ConfigureAwait(false);
                    if (!usbUp)
                    {
                        disconnectStreak++;
                        if (disconnectStreak >= 3) break;
                    }
                    else disconnectStreak = 0;
                }
                else if (isUsbRndis)
                {
                    bool rndisUp = UsbNetworkNative.IsAdapterStillUp(resolvedAdapter);
                    if (!rndisUp)
                    {
                        disconnectStreak++;
                        if (disconnectStreak >= 3) break;
                    }
                    else disconnectStreak = 0;
                }
                else
                {
                    string state = CheckWifiLink(settings.Ssid, adapterGuid);
                    if (state == "DIFFERENT_SSID")
                    {
                        // Stop immediately when switching onto campus/other Wi-Fi (GSBWIFI, eduroam).
                        break;
                    }
                    if (state == "DISCONNECTED")
                    {
                        disconnectStreak++;
                        if (disconnectStreak >= 3) break;
                    }
                    else disconnectStreak = 0;
                }
            }

            bool failed = proc.HasExited && proc.ExitCode != 0 && !ct.IsCancellationRequested;
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                try { await proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }
            UpdateStatus(failed ? "FAILED" : "STOPPED", failed ? "ENGINE_EXIT" : "");
        }
        catch (OperationCanceledException)
        {
            UpdateStatus("STOPPED", "");
        }
        catch
        {
            UpdateStatus("FAILED", "ROUTING_FAILED");
        }
        finally
        {
            lock (_gate) _singBox = null;
            if (adbForwarded && adbPath != null)
            {
                try { await AdbHelper.RunAsync(adbPath, $"forward --remove tcp:{settings.Port}", CancellationToken.None).ConfigureAwait(false); } catch { }
            }
        }
    }

    private static async Task CleanupOrphanedSingBoxAsync(string singBoxPath, CancellationToken ct)
    {
        bool killedAny = false;
        try
        {
            string fullTarget = Path.GetFullPath(singBoxPath);
            foreach (var proc in Process.GetProcessesByName("sing-box"))
            {
                try
                {
                    string? img = ProcessNative.GetProcessImagePath(proc.Id);
                    if (img != null && Path.GetFullPath(img).Equals(fullTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        proc.Kill(entireProcessTree: true);
                        try { await proc.WaitForExitAsync(ct).ConfigureAwait(false); } catch { }
                        killedAny = true;
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }
        }
        catch { }

        if (killedAny)
        {
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
    }

    private static string PickAvailableTunName()
    {
        try
        {
            var existing = new HashSet<string>(
                NetworkInterface.GetAllNetworkInterfaces().Select(n => n.Name),
                StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains("AkisLinkHotspot")) return "AkisLinkHotspot";
            for (int i = 2; i <= 16; i++)
            {
                string candidate = $"AkisLinkHotspot{i}";
                if (!existing.Contains(candidate)) return candidate;
            }
        }
        catch { }
        return $"AkisLink_{Guid.NewGuid().ToString("N")[..6]}";
    }

    private static WifiInterfaceStatus? FindConnectedHotspot(string expectedSsid, string preferredAlias)
    {
        var interfaces = WlanNative.GetWifiInterfaces();
        if (!string.IsNullOrWhiteSpace(preferredAlias) && !preferredAlias.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            var specific = interfaces.FirstOrDefault(w =>
                w.IsConnected && w.Ssid == expectedSsid && w.AdapterName.Equals(preferredAlias, StringComparison.OrdinalIgnoreCase));
            if (specific != null) return specific;
        }
        return interfaces.FirstOrDefault(w => w.IsConnected && w.Ssid == expectedSsid);
    }

    private static string CheckWifiLink(string expectedSsid, Guid adapterGuid)
    {
        var interfaces = WlanNative.GetWifiInterfaces();
        var match = adapterGuid != Guid.Empty
            ? interfaces.FirstOrDefault(w => w.InterfaceGuid == adapterGuid)
            : interfaces.FirstOrDefault();
        if (match == null || !match.IsConnected) return "DISCONNECTED";
        return match.Ssid == expectedSsid ? "CONNECTED" : "DIFFERENT_SSID";
    }

    private static async Task<string?> ProbeSocks5Async(string host, int port, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(3000);
        try
        {
            await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return "PHONE_UNREACHABLE";
        }
        catch (SocketException)
        {
            return "PHONE_UNREACHABLE";
        }

        try
        {
            var stream = tcp.GetStream();
            await stream.WriteAsync(new byte[] { 5, 1, 0 }, timeoutCts.Token).ConfigureAwait(false);
            byte[] reply = new byte[2];
            await stream.ReadExactlyAsync(reply, timeoutCts.Token).ConfigureAwait(false);
            return (reply[0] == 5 && reply[1] == 0) ? null : "PHONE_NOT_READY";
        }
        catch
        {
            return "PHONE_NOT_READY";
        }
    }

    private static async Task<bool> CheckSingBoxConfigAsync(string singBoxPath, string configPath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(singBoxPath, $"check -c \"{configPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return false;
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return proc.ExitCode == 0;
    }

    private static async Task RedirectToFileAsync(StreamReader reader, string path)
    {
        try
        {
            await using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                await writer.WriteLineAsync(line).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private void UpdateStatus(string phase, string code = "", int pid = 0, int apiPort = 0, string apiSecret = "", string startedUtc = "", string fingerprint = "")
    {
        SessionStatus snapshot;
        lock (_gate)
        {
            _status = new SessionStatus
            {
                Phase = phase,
                Code = code,
                Timestamp = DateTime.UtcNow.ToString("o"),
                EnginePid = pid,
                ApiPort = apiPort,
                ApiSecret = apiSecret,
                StartedUtc = startedUtc,
                AppliedFingerprint = fingerprint
            };
            snapshot = CloneStatus(_status);
        }
        try
        {
            string statePath = Path.Combine(_runtimeDirectory, "native-session.json");
            ProcessNative.SaveTextAtomic(statePath, JsonSerializer.Serialize(snapshot, SettingsStore.JsonOptions));
        }
        catch { }
    }

    private static SessionStatus CloneStatus(SessionStatus s) => new()
    {
        Phase = s.Phase,
        Code = s.Code,
        Timestamp = s.Timestamp,
        EnginePid = s.EnginePid,
        ApiPort = s.ApiPort,
        ApiSecret = s.ApiSecret,
        StartedUtc = s.StartedUtc,
        AppliedFingerprint = s.AppliedFingerprint
    };

    public void Dispose()
    {
        try { _sessionCts?.Cancel(); } catch { }
        try { if (_singBox != null && !_singBox.HasExited) _singBox.Kill(entireProcessTree: true); } catch { }
        _sessionCts?.Dispose();
    }
}
