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
            "AkisLink", "Runtime");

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

        if (args.Length > 0 && args[0].Equals("--install-service", StringComparison.OrdinalIgnoreCase))
        {
            if (!ProcessNative.IsAdministrator())
            {
                Console.Error.WriteLine("Administrator privileges required to install AkisLinkService.");
                return 5;
            }
            string exePath = Environment.ProcessPath ?? Path.Combine(baseDir, "AkisLink.Service.exe");
            await RunScAsync($"stop {ScmHost.ServiceName}").ConfigureAwait(false);
            await RunScAsync($"delete {ScmHost.ServiceName}").ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);
            int createCode = await RunScAsync($"create {ScmHost.ServiceName} binPath= \"\\\"{exePath}\\\" --service\" start= auto DisplayName= \"AkisLink Routing Service\"").ConfigureAwait(false);
            if (createCode != 0) return createCode;
            await RunScAsync($"description {ScmHost.ServiceName} \"Manages temporary AkisLink sing-box routing without repeated UAC prompts.\"").ConfigureAwait(false);
            return await RunScAsync($"start {ScmHost.ServiceName}").ConfigureAwait(false);
        }

        if (args.Length > 0 && args[0].Equals("--uninstall-service", StringComparison.OrdinalIgnoreCase))
        {
            if (!ProcessNative.IsAdministrator())
            {
                Console.Error.WriteLine("Administrator privileges required to uninstall AkisLinkService.");
                return 5;
            }
            await RunScAsync($"stop {ScmHost.ServiceName}").ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);
            return await RunScAsync($"delete {ScmHost.ServiceName}").ConfigureAwait(false);
        }

        if (args.Length >= 2 && args[0].Equals("--worker", StringComparison.OrdinalIgnoreCase))
        {
            // Detach hidden console so AttachConsole + CTRL_BREAK_EVENT can gracefully stop sing-box.exe.
            ProcessNative.DetachOwnConsole();
            // One-shot elevated portable worker mode (used when background service is not installed).
            string settingsPath = Path.GetFullPath(args[1]);
            string userRuntime = Path.GetDirectoryName(settingsPath) ?? SettingsStore.GetRuntimeDirectory();
            var (settings, _) = SettingsStore.Load(settingsPath);
            using var controller = new RoutingController(baseDir, userRuntime);
            string stopFile = Path.Combine(userRuntime, "native-stop-request");
            if (File.Exists(stopFile)) File.Delete(stopFile);

            controller.Start(settings);
            while (true)
            {
                await Task.Delay(400).ConfigureAwait(false);
                var st = controller.CurrentStatus;
                if (st.Phase is "STOPPED" or "FAILED") break;
                if (File.Exists(stopFile))
                {
                    await controller.StopAsync().ConfigureAwait(false);
                    break;
                }
            }
            return 0;
        }

        Console.WriteLine("AkisLink.Service usage: --service | --install-service | --uninstall-service | --worker <settings.json>");
        return 2;
    }

    private static async Task<int> RunScAsync(string arguments)
    {
        var psi = new ProcessStartInfo("sc.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return 1;
        await proc.WaitForExitAsync().ConfigureAwait(false);
        return proc.ExitCode;
    }
}
