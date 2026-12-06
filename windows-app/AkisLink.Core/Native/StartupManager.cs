using Microsoft.Win32;

namespace AkisLink.Core.Native;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AkisLink";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string v && !string.IsNullOrWhiteSpace(v);
        }
        catch
        {
            return false;
        }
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
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
