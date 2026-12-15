using Microsoft.Win32;

namespace AkisLink.Core.Native;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FCarriers";
    private const string LegacyValueName = "AkisLink";

    public static bool IsEnabled(string? expectedExePath = null)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string v || string.IsNullOrWhiteSpace(v)) return false;
            if (string.IsNullOrWhiteSpace(expectedExePath)) return true;
            string registered = ExtractExePath(v);
            if (string.IsNullOrWhiteSpace(registered)) return false;
            return Path.GetFullPath(registered).Equals(Path.GetFullPath(expectedExePath.Trim().Trim('"')), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string ExtractExePath(string rawCommand)
    {
        string trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('"'))
        {
            int end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : "";
        }
        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    public static bool SetEnabled(bool enable, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return false;
            if (enable)
            {
                string safeExe = exePath.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(safeExe)) return false;
                key.SetValue(ValueName, $"\"{safeExe}\" --minimized", RegistryValueKind.String);
                key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
