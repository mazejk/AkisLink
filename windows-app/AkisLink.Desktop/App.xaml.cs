using System.IO;
using System.Windows;

namespace AkisLink.Desktop;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool smokeTest = e.Args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = !smokeTest && e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        string? smokeDir = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i].Equals("--smoke-dir", StringComparison.OrdinalIgnoreCase))
            {
                smokeDir = Path.GetFullPath(e.Args[i + 1]);
            }
        }

        if (smokeTest)
        {
            DispatcherUnhandledException += (_, ex) =>
            {
                WriteSmokeFailure(smokeDir, ex.Exception);
                ex.Handled = true;
                Shutdown(1);
            };
        }
        else
        {
            string prodRuntimeDir = AkisLink.Core.Engine.SettingsStore.GetRuntimeDirectory(smokeTest: false);
            DispatcherUnhandledException += (_, ex) =>
            {
                try { AkisLink.Core.Native.WindowsProxyManager.RestoreIfNeeded(prodRuntimeDir); } catch { }
                try { System.Windows.MessageBox.Show($"FCarriers encountered an unexpected error:\n\n{ex.Exception.Message}", "FCarriers", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
                ex.Handled = true;
                Shutdown(1);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, _) =>
            {
                try { AkisLink.Core.Native.WindowsProxyManager.RestoreIfNeeded(prodRuntimeDir); } catch { }
            };
            SessionEnding += (_, _) =>
            {
                try { AkisLink.Core.Native.WindowsProxyManager.RestoreIfNeeded(prodRuntimeDir); } catch { }
                if (MainWindow is MainWindow mw)
                {
                    mw.HandleSessionEnding();
                }
            };
        }

        if (!smokeTest)
        {
            _singleInstanceMutex = new Mutex(false, @"Local\FCarriersNativeDesktopUi", out bool createdNew);
            if (!createdNew)
            {
                try
                {
                    using var showEvent = EventWaitHandle.OpenExisting(@"Local\FCarriersNativeShowWindow");
                    showEvent.Set();
                }
                catch { }
                Shutdown(0);
                return;
            }
        }

        try
        {
            var main = new MainWindow(smokeTest, smokeDir, startMinimized);
            MainWindow = main;
            if (!startMinimized)
            {
                main.Show();
            }
        }
        catch (Exception ex)
        {
            if (smokeTest)
            {
                WriteSmokeFailure(smokeDir, ex);
                Shutdown(1);
            }
            else
            {
                System.Windows.MessageBox.Show($"FCarriers failed to start:\n\n{ex.Message}", "FCarriers", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }
    }

    private static void WriteSmokeFailure(string? smokeDir, Exception ex)
    {
        try
        {
            string dir = smokeDir ?? AkisLink.Core.Engine.SettingsStore.GetRuntimeDirectory(smokeTest: true);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "native-smoke-result.txt"), "FAIL: " + ex);
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
