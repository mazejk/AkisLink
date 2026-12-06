using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AkisLink.Core.Native;

public static class ProcessNative
{
    private static readonly object ConsoleSignalGate = new();
    // Rooted static delegate so GC never collects it while registered with kernel32.
    // Returning true suppresses CTRL_C_EVENT (0) and CTRL_BREAK_EVENT (1) in the caller
    // (SetConsoleCtrlHandler(null, true) only suppresses CTRL_C, NOT CTRL_BREAK!).
    private static readonly ConsoleCtrlDelegate IgnoreCtrlHandler = ctrlType => ctrlType is 0 or 1;

    public static void SaveTextAtomic(string path, string text)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Move(temporary, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < 4)
                {
                    Thread.Sleep(25 * (attempt + 1));
                }
            }
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    public static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate? handlerRoutine, bool add);

    private delegate bool ConsoleCtrlDelegate(uint ctrlType);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;
    private const int ErrorAccessDenied = 5;
    private const uint CtrlBreakEvent = 1;
    private const uint CreateNewConsole = 0x00000010;
    private const uint CreateNewProcessGroup = 0x00000200;
    private const int StartfUseShowWindow = 0x00000001;
    private const int StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const uint GenericWrite = 0x40000000;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWriteDelete = 0x00000001 | 0x00000002 | 0x00000004;
    private const uint CreateAlways = 2;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;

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

    /// <summary>
    /// Starts a child console executable (such as sing-box.exe) in its own hidden console &amp; process group
    /// with stdout/stderr written directly to log files, so CTRL_BREAK_EVENT can trigger a clean graceful shutdown
    /// (allowing sing-box to remove its Wintun adapter and Windows routes cleanly) without flashing any window.
    /// </summary>
    public static Process StartHiddenConsoleProcess(
        string exePath,
        string arguments,
        string workingDirectory,
        string stdoutLogPath,
        string stderrLogPath)
    {
        var sa = new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            bInheritHandle = true
        };

        using var nulIn = CreateFileW("NUL", GenericRead, FileShareReadWriteDelete, ref sa, OpenExisting, FileAttributeNormal, IntPtr.Zero);
        using var outFile = CreateFileW(stdoutLogPath, GenericWrite, FileShareReadWriteDelete, ref sa, CreateAlways, FileAttributeNormal, IntPtr.Zero);
        using var errFile = CreateFileW(stderrLogPath, GenericWrite, FileShareReadWriteDelete, ref sa, CreateAlways, FileAttributeNormal, IntPtr.Zero);

        if (outFile.IsInvalid || errFile.IsInvalid)
        {
            throw new IOException($"Failed to open log files for {Path.GetFileName(exePath)} (Win32={Marshal.GetLastWin32Error()}).");
        }

        var si = new STARTUPINFO
        {
            cb = Marshal.SizeOf<STARTUPINFO>(),
            dwFlags = StartfUseShowWindow | StartfUseStdHandles,
            wShowWindow = SwHide,
            hStdInput = nulIn.IsInvalid ? IntPtr.Zero : nulIn.DangerousGetHandle(),
            hStdOutput = outFile.DangerousGetHandle(),
            hStdError = errFile.DangerousGetHandle()
        };

        var cmdLine = new StringBuilder($"\"{exePath}\" {arguments}");
        bool ok = CreateProcessW(
            exePath,
            cmdLine,
            IntPtr.Zero,
            IntPtr.Zero,
            bInheritHandles: true,
            CreateNewConsole | CreateNewProcessGroup,
            IntPtr.Zero,
            workingDirectory,
            ref si,
            out var pi);

        if (!ok)
        {
            throw new InvalidOperationException($"CreateProcessW failed for {Path.GetFileName(exePath)} (Win32={Marshal.GetLastWin32Error()}).");
        }

        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return Process.GetProcessById(pi.dwProcessId);
    }

    /// <summary>
    /// Attempts to deliver CTRL_BREAK_EVENT to a hidden-console process so Go runtimes (sing-box)
    /// execute their os.Interrupt cleanup handler (closing Wintun and restoring Windows routes/DNS).
    /// </summary>
    public static void DetachOwnConsole()
    {
        try { FreeConsole(); } catch { }
    }

    public static bool TrySendCtrlBreak(int processId)
    {
        if (processId <= 0) return false;
        lock (ConsoleSignalGate)
        {
            // If caller already owns a visible console window, avoid detaching it; try direct group signal first.
            if (GetConsoleWindow() != IntPtr.Zero)
            {
                return GenerateConsoleCtrlEvent(CtrlBreakEvent, (uint)processId);
            }

            // Detach any residual headless/Session-0 console handle before attaching to the child's hidden console.
            FreeConsole();
            if (!AttachConsole((uint)processId))
            {
                return false;
            }
            SetConsoleCtrlHandler(IgnoreCtrlHandler, true);
            try
            {
                // Target the child's specific process group ID (created via CreateNewProcessGroup)
                // so CTRL_BREAK_EVENT is delivered to sing-box.exe rather than self-signaling the host service.
                bool sent = GenerateConsoleCtrlEvent(CtrlBreakEvent, (uint)processId);
                if (!sent)
                {
                    sent = GenerateConsoleCtrlEvent(CtrlBreakEvent, 0);
                }
                Thread.Sleep(150);
                return sent;
            }
            finally
            {
                FreeConsole();
                SetConsoleCtrlHandler(IgnoreCtrlHandler, false);
            }
        }
    }

    /// <summary>
    /// Gracefully stops a process via CTRL_BREAK_EVENT (so sing-box tears down its Wintun adapter &amp; routes),
    /// then falls back to hard Kill(entireProcessTree: true) if it does not exit within timeoutMs.
    /// Safe to call even if the process already exited or another thread disposed a Process wrapper.
    /// </summary>
    public static async Task<bool> TerminateGracefullyAsync(int processId, int timeoutMs = 3500)
    {
        if (processId <= 0 || !IsProcessAlive(processId)) return true;

        bool signaled = TrySendCtrlBreak(processId);
        if (signaled)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (!IsProcessAlive(processId)) return true;
                await Task.Delay(100).ConfigureAwait(false);
            }
        }

        // Fallback: force-terminate if still running.
        try
        {
            using var proc = Process.GetProcessById(processId);
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false); } catch { }
            }
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
        catch { }

        return !IsProcessAlive(processId);
    }
}
