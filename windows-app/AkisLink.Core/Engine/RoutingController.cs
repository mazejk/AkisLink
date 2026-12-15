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
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private CancellationTokenSource? _sessionCts;
    private Task? _sessionTask;
    private Process? _singBox;
    private int _singBoxPid;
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
                if (snap.Phase == "ROUTING_READY" && (_singBoxPid <= 0 || !ProcessNative.IsProcessAlive(_singBoxPid, "sing-box")))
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

    public async Task StartAsync(AppSettings settings)
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            CancellationTokenSource? oldCts;
            lock (_gate)
            {
                if (_sessionTask != null && !_sessionTask.IsCompleted)
                {
                    throw new InvalidOperationException("CLIENT_ALREADY_RUNNING");
                }
                oldCts = _sessionCts;
                var cloned = settings.Clone();
                SettingsStore.Normalize(cloned);
                _sessionCts = new CancellationTokenSource();
                var ct = _sessionCts.Token;
                UpdateStatus("STARTING", "", 0, 0, "", "", cloned.ConnectionFingerprint());
                _sessionTask = Task.Run(() => RunSessionAsync(cloned, ct), CancellationToken.None);
            }
            try { oldCts?.Dispose(); } catch { }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public void Start(AppSettings settings) => StartAsync(settings).GetAwaiter().GetResult();

    public Task WaitForSessionExitAsync()
    {
        Task? task;
        lock (_gate) task = _sessionTask;
        return task ?? Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            CancellationTokenSource? cts;
            Task? task;
            int trackedPid;
            lock (_gate)
            {
                cts = _sessionCts;
                task = _sessionTask;
                trackedPid = _singBoxPid;
            }
            // Cancel the monitoring loop; RunSessionAsync's finally block performs graceful sing-box teardown.
            try { cts?.Cancel(); } catch { }
            if (task != null)
            {
                try { await task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); } catch { }
            }
            // Belt-and-suspenders: guarantee neither the tracked PID nor any orphaned AkisLink sing-box.exe remains alive.
            if (trackedPid > 0 && ProcessNative.IsProcessAlive(trackedPid, "sing-box"))
            {
                await ProcessNative.TerminateGracefullyAsync(trackedPid, 3000).ConfigureAwait(false);
            }
            await CleanupAllOwnedEnginesAsync().ConfigureAwait(false);
            lock (_gate)
            {
                _singBox = null;
                _singBoxPid = 0;
            }
            UpdateStatus("STOPPED", "", 0, 0, "", "", "");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task CleanupAllOwnedEnginesAsync()
    {
        string? singBoxPath = FindSingBoxPath();
        if (singBoxPath != null)
        {
            await CleanupOrphanedSingBoxAsync(singBoxPath, CancellationToken.None).ConfigureAwait(false);
        }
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
        Process? proc = null;
        int enginePid = 0;
        bool engineFailed = false;
        bool engineExitedUnexpectedly = false;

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
                    await Task.Delay(600, ct).ConfigureAwait(false);
                }
                var (fwdExit, _) = await AdbHelper.RunAsync(adbPath, $"forward tcp:{settings.Port} tcp:{settings.Port}", ct).ConfigureAwait(false);
                if (fwdExit != 0)
                {
                    UpdateStatus("FAILED", "USB_NO_DEVICE");
                    return;
                }
                adbForwarded = true;

                string? probeError = await ProbeSocks5WithGraceAsync("127.0.0.1", settings.Port, 2500, ct).ConfigureAwait(false);
                if (probeError != null)
                {
                    UpdateStatus("FAILED", probeError);
                    return;
                }
            }
            else if (isUsbRndis)
            {
                UpdateStatus("WAIT_USB", "", 0, 0, "", "", settings.ConnectionFingerprint());
                DateTime deadline = DateTime.UtcNow.AddMinutes(10);
                UsbRndisAdapter? matchedRndis = null;
                string? lastProbeError = null;
                while (matchedRndis == null)
                {
                    var candidates = UsbNetworkNative.FindCandidateUsbRndisAdapters();
                    if (candidates.Count > 0)
                    {
                        foreach (var cand in candidates)
                        {
                            string? err = await ProbeSocks5Async(cand.PhoneGatewayIpv4, settings.Port, ct, timeoutMs: 1500).ConfigureAwait(false);
                            if (err == null)
                            {
                                matchedRndis = cand;
                                break;
                            }
                            lastProbeError = err;
                        }
                        if (matchedRndis != null) break;
                        // If adapters exist but none answered yet, fail fast when only one unmistakable RNDIS exists or keep waiting until deadline.
                        if (DateTime.UtcNow >= deadline)
                        {
                            UpdateStatus("FAILED", lastProbeError ?? "PHONE_UNREACHABLE");
                            return;
                        }
                    }
                    else if (DateTime.UtcNow >= deadline)
                    {
                        UpdateStatus("FAILED", "USB_RNDIS_MISSING");
                        return;
                    }
                    await Task.Delay(600, ct).ConfigureAwait(false);
                }
                resolvedAdapter = matchedRndis.AdapterName;
                serverOverride = matchedRndis.PhoneGatewayIpv4;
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
                WifiInterfaceStatus? matched = FindConnectedHotspot(settings.Ssid, settings.InterfaceAlias);
                if (matched == null)
                {
                    // Immediately attempt to join a saved Windows Wi-Fi profile before entering the wait loop.
                    WlanNative.ConnectToSavedProfile(settings.Ssid, settings.InterfaceAlias, skipIfConnecting: true);
                }
                DateTime lastJoinAttemptUtc = DateTime.UtcNow;
                DateTime lastScanUtc = DateTime.MinValue;
                while (matched == null)
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        UpdateStatus("FAILED", "WIFI_TIMEOUT");
                        return;
                    }
                    await Task.Delay(600, ct).ConfigureAwait(false);
                    matched = FindConnectedHotspot(settings.Ssid, settings.InterfaceAlias);
                    if (matched != null) break;

                    DateTime now = DateTime.UtcNow;
                    if ((now - lastJoinAttemptUtc).TotalSeconds >= 5)
                    {
                        var avail = WlanNative.GetAvailableNetworks(settings.InterfaceAlias);
                        bool targetVisible = avail.Any(n => string.Equals(n.Ssid, settings.Ssid, StringComparison.Ordinal));
                        if (targetVisible || avail.Length == 0)
                        {
                            WlanNative.ConnectToSavedProfile(settings.Ssid, settings.InterfaceAlias, skipIfConnecting: true);
                            lastJoinAttemptUtc = now;
                        }
                        if (!targetVisible && (now - lastScanUtc).TotalSeconds >= 15)
                        {
                            WlanNative.RequestWifiScan(settings.InterfaceAlias);
                            lastScanUtc = now;
                        }
                    }
                }
                resolvedAdapter = string.IsNullOrWhiteSpace(matched.AdapterName)
                    ? (settings.InterfaceAlias == "Auto" ? "Wi-Fi" : settings.InterfaceAlias)
                    : matched.AdapterName;
                adapterGuid = matched.InterfaceGuid;

                // Fast-path probe immediately (saves ~2.5s when already joined); retries smoothly if DHCP/ARP just came up.
                string? probeError = await ProbeSocks5WithGraceAsync(settings.PhoneAddress.Trim(), settings.Port, 4000, ct).ConfigureAwait(false);
                if (probeError != null)
                {
                    UpdateStatus("FAILED", probeError);
                    return;
                }
            }

            // Clean up any orphaned AkisLink sing-box.exe from an earlier crashed session and pick a free TUN name.
            await CleanupOrphanedSingBoxAsync(singBoxPath, ct).ConfigureAwait(false);
            string tunName = PickAvailableTunName();
            string? directIface = UsbNetworkNative.FindNonPhoneDirectInterface(isUsbAdb ? null : resolvedAdapter);

            GeneratedSingBoxConfig built;
            try
            {
                built = SingBoxConfigBuilder.Build(
                    settings,
                    resolvedAdapter,
                    serverOverride: serverOverride,
                    tunInterfaceName: tunName,
                    directInterface: directIface);
            }
            catch (ArgumentException)
            {
                UpdateStatus("FAILED", "SETTINGS_INVALID");
                return;
            }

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
            proc = ProcessNative.StartHiddenConsoleProcess(
                singBoxPath,
                $"run -c \"{configPath}\"",
                _runtimeDirectory,
                logPath,
                errPath);
            enginePid = proc.Id;
            lock (_gate)
            {
                _singBox = proc;
                _singBoxPid = enginePid;
            }

            string startedUtc = DateTime.UtcNow.ToString("o");
            UpdateStatus("ROUTING_READY", "", enginePid, built.ApiPort, built.ApiSecret, startedUtc, settings.ConnectionFingerprint());

            // Event-driven Wi-Fi change tracking: avoids polling wlanapi.dll every 2s
            // (which triggers the Windows 11 24H2 taskbar Location icon 24/7).
            int wifiNetChanged = 0;
            NetworkAddressChangedEventHandler? onAddrChanged = null;
            NetworkAvailabilityChangedEventHandler? onAvailChanged = null;
            if (!isUsbAdb && !isUsbRndis)
            {
                onAddrChanged = (_, _) => Interlocked.Exchange(ref wifiNetChanged, 1);
                onAvailChanged = (_, _) => Interlocked.Exchange(ref wifiNetChanged, 1);
                try
                {
                    NetworkChange.NetworkAddressChanged += onAddrChanged;
                    NetworkChange.NetworkAvailabilityChanged += onAvailChanged;
                }
                catch { }
            }

            try
            {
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
                        bool rndisUp = UsbNetworkNative.IsAdapterStillUp(resolvedAdapter, serverOverride);
                        if (!rndisUp)
                        {
                            disconnectStreak++;
                            if (disconnectStreak >= 3) break;
                        }
                        else disconnectStreak = 0;
                    }
                    else
                    {
                        bool nicUp = WlanNative.IsWifiAdapterUpNoLocation(adapterGuid, resolvedAdapter);
                        if (!nicUp)
                        {
                            disconnectStreak++;
                            if (disconnectStreak >= 3) break;
                        }
                        else if (Interlocked.Exchange(ref wifiNetChanged, 0) != 0)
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
                        else
                        {
                            disconnectStreak = 0;
                        }
                    }
                }
            }
            finally
            {
                if (onAddrChanged != null) try { NetworkChange.NetworkAddressChanged -= onAddrChanged; } catch { }
                if (onAvailChanged != null) try { NetworkChange.NetworkAvailabilityChanged -= onAvailChanged; } catch { }
            }

            engineExitedUnexpectedly = proc.HasExited && proc.ExitCode != 0 && !ct.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            // Expected on Disconnect; finally guarantees graceful sing-box teardown before reporting STOPPED.
        }
        catch
        {
            engineFailed = true;
        }
        finally
        {
            // ALWAYS shut down sing-box gracefully (so Wintun adapter & Windows routes are cleanly removed)
            // BEFORE disposing the Process handle or reporting STOPPED to the UI!
            if (enginePid > 0)
            {
                await ProcessNative.TerminateGracefullyAsync(enginePid, 3500).ConfigureAwait(false);
            }
            lock (_gate)
            {
                _singBox = null;
                _singBoxPid = 0;
            }
            try { proc?.Dispose(); } catch { }
            if (adbForwarded && adbPath != null)
            {
                try
                {
                    using var adbCleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await AdbHelper.RunAsync(adbPath, $"forward --remove tcp:{settings.Port}", adbCleanupCts.Token).ConfigureAwait(false);
                }
                catch { }
            }
            if (engineExitedUnexpectedly)
            {
                UpdateStatus("FAILED", "ENGINE_EXIT");
            }
            else if (engineFailed)
            {
                UpdateStatus("FAILED", "ROUTING_FAILED");
            }
            else
            {
                // Preserve specific earlier failure codes (e.g., WIFI_TIMEOUT, PHONE_UNREACHABLE) if set before engine start.
                bool alreadyFailed;
                lock (_gate) alreadyFailed = _status.Phase == "FAILED";
                if (!alreadyFailed) UpdateStatus("STOPPED", "");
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
                        await ProcessNative.TerminateGracefullyAsync(proc.Id, 2500).ConfigureAwait(false);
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
            try { await Task.Delay(500, ct).ConfigureAwait(false); } catch { }
        }
    }

    private static string PickAvailableTunName()
    {
        try
        {
            var existing = new HashSet<string>(
                NetworkInterface.GetAllNetworkInterfaces().Select(n => n.Name),
                StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains("FCarriersHotspot")) return "FCarriersHotspot";
            for (int i = 2; i <= 16; i++)
            {
                string candidate = $"FCarriersHotspot{i}";
                if (!existing.Contains(candidate)) return candidate;
            }
        }
        catch { }
        return $"FCarriers_{Guid.NewGuid().ToString("N")[..6]}";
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

    private static async Task<string?> ProbeSocks5WithGraceAsync(string host, int port, int graceMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        string? lastErr = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            lastErr = await ProbeSocks5Async(host, port, ct, timeoutMs: 1500).ConfigureAwait(false);
            if (lastErr == null) return null;
            if (sw.ElapsedMilliseconds >= graceMs) return lastErr;
            await Task.Delay(350, ct).ConfigureAwait(false);
        }
    }

    private static async Task<string?> ProbeSocks5Async(string host, int port, CancellationToken ct, int timeoutMs = 2500)
    {
        using var tcp = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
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
        try
        {
            // Drain both stdout and stderr concurrently to avoid 4 KB anonymous pipe deadlocks.
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(ct)).ConfigureAwait(false);
            return proc.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }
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
                WorkerPid = Environment.ProcessId,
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
        WorkerPid = s.WorkerPid,
        ApiPort = s.ApiPort,
        ApiSecret = s.ApiSecret,
        StartedUtc = s.StartedUtc,
        AppliedFingerprint = s.AppliedFingerprint
    };

    public void Dispose()
    {
        Task? task;
        int pid;
        lock (_gate)
        {
            task = _sessionTask;
            pid = _singBoxPid;
        }
        try { _sessionCts?.Cancel(); } catch { }
        if (task != null)
        {
            try { task.Wait(TimeSpan.FromSeconds(5)); } catch { }
        }
        if (pid > 0 && ProcessNative.IsProcessAlive(pid, "sing-box"))
        {
            try { ProcessNative.TerminateGracefullyAsync(pid, 2500).GetAwaiter().GetResult(); } catch { }
        }
        try { _sessionCts?.Dispose(); } catch { }
        _lifecycleLock.Dispose();
    }
}
