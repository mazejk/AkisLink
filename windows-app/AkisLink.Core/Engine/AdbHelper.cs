using System.Diagnostics;

namespace AkisLink.Core.Engine;

public static class AdbHelper
{
    public static string? ResolveExecutable(string? customPath, string baseDirectory)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath)) return customPath;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "adb.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        var localCandidates = new List<string>
        {
            Path.Combine(baseDirectory, "bin", "adb.exe"),
            Path.Combine(baseDirectory, "bin", "platform-tools", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe")
        };
        string? androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrWhiteSpace(androidHome))
        {
            localCandidates.Add(Path.Combine(androidHome, "platform-tools", "adb.exe"));
        }

        return localCandidates.FirstOrDefault(File.Exists);
    }

    public static async Task<(int ExitCode, string Output)> RunAsync(string adbPath, string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(adbPath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start adb.");
        try
        {
            // Drain both stdout and stderr concurrently to prevent 4 KB anonymous pipe deadlocks.
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(ct)).ConfigureAwait(false);
            return (proc.ExitCode, outTask.Result.Trim());
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }
    }

    public static async Task<bool> IsDeviceReadyAsync(string adbPath, CancellationToken ct)
    {
        try
        {
            var (exit, output) = await RunAsync(adbPath, "get-state", ct).ConfigureAwait(false);
            return exit == 0 && output.Equals("device", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
