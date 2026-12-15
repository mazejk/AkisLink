using System.Diagnostics;
using AkisLink.Core.Engine;
using AkisLink.Core.Models;
using AkisLink.Core.Native;

namespace AkisLink.Service;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        string runtimeDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FCarriers", "Runtime");

        if (args.Length > 0 && args[0].Equals("--service", StringComparison.OrdinalIgnoreCase))
        {
            // Ensure the Windows service has no attached console so AttachConsole + CTRL_BREAK_EVENT
            // always reaches sing-box.exe's hidden console for clean Wintun teardown.
            ProcessNative.DetachOwnConsole();
            Directory.CreateDirectory(runtimeDir);
            using var controller = new RoutingController(baseDir, runtimeDir);
            using var pipe = new PipeServer(controller);
            ScmHost.Run(
                onStart: () => pipe.Start(),
                onStop: async () =>
                {
                    await pipe.StopAsync().ConfigureAwait(false);
                    await controller.StopAsync().ConfigureAwait(false);
                });
            return 0;
        }

        if (args.Length > 0 && args[0].Equals("--stop-all", StringComparison.OrdinalIgnoreCase))
        {
            // Graceful stop helper for Inno Setup upgrade & uninstall (never touches unrelated 3rd-party sing-box.exe).
            ProcessNative.DetachOwnConsole();
            await StopServiceAndWaitAsync(ScmHost.ServiceName, 12000).ConfigureAwait(false);
            await StopServiceAndWaitAsync(ScmHost.LegacyServiceName, 8000).ConfigureAwait(false);
            using var controller = new RoutingController(baseDir, runtimeDir);
            await controller.CleanupAllOwnedEnginesAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Length > 0 && args[0].Equals("--install-service", StringComparison.OrdinalIgnoreCase))
        {
            if (!ProcessNative.IsAdministrator())
            {
                Console.Error.WriteLine($"Administrator privileges required to install {ScmHost.ServiceName}.");
                return 5;
            }
            string exePath = Environment.ProcessPath ?? Path.Combine(baseDir, "FCarriers.Service.exe");
            await StopServiceAndWaitAsync(ScmHost.LegacyServiceName, 10000).ConfigureAwait(false);
            await RunScAsync($"delete {ScmHost.LegacyServiceName}").ConfigureAwait(false);
            await StopServiceAndWaitAsync(ScmHost.ServiceName, 15000).ConfigureAwait(false);
            await RunScAsync($"delete {ScmHost.ServiceName}").ConfigureAwait(false);

            // Retry sc create while SCM finishes removing a previously marked-for-delete service (exit code 1072).
            int createCode = 0;
            for (int attempt = 0; attempt < 15; attempt++)
            {
                createCode = await RunScAsync($"create {ScmHost.ServiceName} binPath= \"\\\"{exePath}\\\" --service\" start= auto DisplayName= \"FCarriers Routing Service\"").ConfigureAwait(false);
                if (createCode == 0) break;
                if (createCode != 1072) return createCode;
                await Task.Delay(500).ConfigureAwait(false);
            }
            if (createCode != 0) return createCode;
            await RunScAsync($"description {ScmHost.ServiceName} \"Manages temporary FCarriers sing-box routing without repeated UAC prompts.\"").ConfigureAwait(false);
            return await RunScAsync($"start {ScmHost.ServiceName}").ConfigureAwait(false);
        }

        if (args.Length > 0 && args[0].Equals("--uninstall-service", StringComparison.OrdinalIgnoreCase))
        {
            if (!ProcessNative.IsAdministrator())
            {
                Console.Error.WriteLine($"Administrator privileges required to uninstall {ScmHost.ServiceName}.");
                return 5;
            }
            await StopServiceAndWaitAsync(ScmHost.LegacyServiceName, 8000).ConfigureAwait(false);
            await RunScAsync($"delete {ScmHost.LegacyServiceName}").ConfigureAwait(false);
            await StopServiceAndWaitAsync(ScmHost.ServiceName, 15000).ConfigureAwait(false);
            using var controller = new RoutingController(baseDir, runtimeDir);
            await controller.CleanupAllOwnedEnginesAsync().ConfigureAwait(false);
            return await RunScAsync($"delete {ScmHost.ServiceName}").ConfigureAwait(false);
        }

        if (args.Length >= 2 && args[0].Equals("--worker", StringComparison.OrdinalIgnoreCase))
        {
            // Detach hidden console so AttachConsole + CTRL_BREAK_EVENT can gracefully stop sing-box.exe.
            ProcessNative.DetachOwnConsole();
            // One-shot elevated portable worker mode (used when background service is not installed).
            string settingsPath = Path.GetFullPath(args[1]);
            string userRuntime = Path.GetDirectoryName(settingsPath) ?? SettingsStore.GetRuntimeDirectory();
            string stopFile = Path.Combine(userRuntime, "native-stop-request");
            if (File.Exists(stopFile))
            {
                // User already clicked Cancel while UAC prompt or worker startup was in progress; honor it!
                try { File.Delete(stopFile); } catch { }
                return 0;
            }

            var (settings, _) = SettingsStore.Load(settingsPath);
            using var controller = new RoutingController(baseDir, userRuntime);
            await controller.StartAsync(settings).ConfigureAwait(false);
            Task sessionTask = controller.WaitForSessionExitAsync();

            while (!sessionTask.IsCompleted)
            {
                if (File.Exists(stopFile))
                {
                    await controller.StopAsync().ConfigureAwait(false);
                    try { File.Delete(stopFile); } catch { }
                    break;
                }
                await Task.WhenAny(sessionTask, Task.Delay(350)).ConfigureAwait(false);
            }
            // Ensure finally block (ENGINE_EXIT status + ADB forward cleanup) has fully finished before exiting.
            try { await sessionTask.ConfigureAwait(false); } catch { }
            return 0;
        }

        Console.WriteLine("FCarriers.Service usage: --service | --stop-all | --install-service | --uninstall-service | --worker <settings.json>");
        return 2;
    }

    private static async Task StopServiceAndWaitAsync(string serviceName, int maxWaitMs)
    {
        await RunScAsync($"stop {serviceName}").ConfigureAwait(false);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < maxWaitMs)
        {
            var (code, output) = await RunScCaptureAsync($"query {serviceName}").ConfigureAwait(false);
            // 1060 = service does not exist; STOPPED = cleanly unloaded.
            if (code == 1060 || output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            await Task.Delay(350).ConfigureAwait(false);
        }
    }

    private static async Task<int> RunScAsync(string arguments)
    {
        var (code, _) = await RunScCaptureAsync(arguments).ConfigureAwait(false);
        return code;
    }

    private static async Task<(int ExitCode, string Output)> RunScCaptureAsync(string arguments)
    {
        var psi = new ProcessStartInfo("sc.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return (1, "");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync()).ConfigureAwait(false);
        return (proc.ExitCode, outTask.Result + "\n" + errTask.Result);
    }
}
