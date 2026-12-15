using System.Runtime.InteropServices;

namespace AkisLink.Service;

/// <summary>
/// Minimal zero-NuGet Windows Service Control Manager (SCM) host via advapi32.dll.
/// </summary>
public static class ScmHost
{
    public const string ServiceName = "FCarriersService";
    public const string LegacyServiceName = "AkisLinkService";

    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceStartPending = 0x00000002;
    private const uint ServiceStopPending = 0x00000003;
    private const uint ServiceRunning = 0x00000004;
    private const uint ServiceStopped = 0x00000001;
    private const uint ServiceAcceptStop = 0x00000001;
    private const uint ServiceAcceptShutdown = 0x00000004;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceControlShutdown = 0x00000005;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_TABLE_ENTRY
    {
        public string? lpServiceName;
        public ServiceMainDelegate? lpServiceProc;
    }

    private delegate void ServiceMainDelegate(uint argc, IntPtr argv);
    private delegate uint HandlerExDelegate(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartServiceCtrlDispatcherW([In] SERVICE_TABLE_ENTRY[] serviceTable);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(string serviceName, HandlerExDelegate handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceStatus(IntPtr statusHandle, ref SERVICE_STATUS status);

    private static IntPtr _statusHandle;
    private static ManualResetEventSlim? _stopEvent;
    private static ServiceMainDelegate? _mainDelegate;
    private static HandlerExDelegate? _handlerDelegate;

    public static void Run(Action onStart, Func<Task> onStop)
    {
        _stopEvent = new ManualResetEventSlim(false);
        _handlerDelegate = (control, _, _, _) =>
        {
            if (control is ServiceControlStop or ServiceControlShutdown)
            {
                ReportStatus(ServiceStopPending, 0, 15000);
                _stopEvent.Set();
            }
            return 0;
        };

        _mainDelegate = (_, _) =>
        {
            _statusHandle = RegisterServiceCtrlHandlerExW(ServiceName, _handlerDelegate, IntPtr.Zero);
            if (_statusHandle == IntPtr.Zero) return;

            ReportStatus(ServiceStartPending, 0, 3000);
            try
            {
                onStart();
                ReportStatus(ServiceRunning, ServiceAcceptStop | ServiceAcceptShutdown, 0);
                _stopEvent.Wait();
            }
            finally
            {
                uint checkPoint = 1;
                using var progressTimer = new Timer(_ =>
                {
                    ReportStatus(ServiceStopPending, 0, 15000, Interlocked.Increment(ref checkPoint));
                }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
                try { onStop().GetAwaiter().GetResult(); } catch { }
                progressTimer.Change(Timeout.Infinite, Timeout.Infinite);
                ReportStatus(ServiceStopped, 0, 0);
            }
        };

        var table = new[]
        {
            new SERVICE_TABLE_ENTRY { lpServiceName = ServiceName, lpServiceProc = _mainDelegate },
            new SERVICE_TABLE_ENTRY { lpServiceName = null, lpServiceProc = null }
        };
        StartServiceCtrlDispatcherW(table);
    }

    private static void ReportStatus(uint state, uint accepted, uint waitHint, uint checkPoint = 0)
    {
        if (_statusHandle == IntPtr.Zero) return;
        var status = new SERVICE_STATUS
        {
            dwServiceType = ServiceWin32OwnProcess,
            dwCurrentState = state,
            dwControlsAccepted = accepted,
            dwWin32ExitCode = 0,
            dwServiceSpecificExitCode = 0,
            dwCheckPoint = checkPoint,
            dwWaitHint = waitHint
        };
        SetServiceStatus(_statusHandle, ref status);
    }
}
