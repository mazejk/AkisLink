using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace AkisLink.Core.Native;

public static class ProcessNative
{
    public static void SaveTextAtomic(string path, string text)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;
    private const int ErrorAccessDenied = 5;

    public static string? GetProcessImagePath(int processId)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            uint length = 32768;
            var path = new StringBuilder((int)length);
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Checks whether a process is still running, even when called from a non-elevated UI process
    /// against an elevated (Admin) or SYSTEM service child process such as sing-box.exe.
    /// </summary>
    public static bool IsProcessAlive(int processId, string? expectedImageSubstring = null)
    {
        if (processId <= 0) return false;
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            // ERROR_ACCESS_DENIED means the PID exists at a higher privilege level.
            return Marshal.GetLastWin32Error() == ErrorAccessDenied;
        }
        try
        {
            if (!GetExitCodeProcess(handle, out uint exitCode) || exitCode != StillActive)
                return false;

            if (!string.IsNullOrEmpty(expectedImageSubstring))
            {
                uint length = 32768;
                var path = new StringBuilder((int)length);
                if (QueryFullProcessImageName(handle, 0, path, ref length))
                {
                    return path.ToString().Contains(expectedImageSubstring, StringComparison.OrdinalIgnoreCase);
                }
            }
            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
