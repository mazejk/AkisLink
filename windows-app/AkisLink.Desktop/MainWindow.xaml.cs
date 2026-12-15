using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AkisLink.Core.Engine;
using AkisLink.Core.Localization;
using AkisLink.Core.Models;
using AkisLink.Core.Native;
using Microsoft.Win32;

namespace AkisLink.Desktop;

public partial class MainWindow : Window
{
    private readonly bool _smokeTest;
    private readonly string _runtimeDir;
    private readonly string _settingsPath;
    private readonly string _historyPath;
    private readonly string _profilesPath;
    private readonly string _versionString;
    private List<SavedProfile> _profiles = [];
    private readonly DispatcherTimer _pollTimer;
    private readonly NotifyIcon _trayIcon;
    private Icon? _trayIconHandle;
    private readonly EventWaitHandle? _showWindowEvent;
    private readonly HttpClient _healthHttp;

    private AppSettings _settings;
    private bool _loadWarning;
    private int _pageIndex;
    private bool _exitRequested;
    private bool _shutdownCleanupDone;
    private bool _closingInProgress;
    private bool _pollInFlight;
    private bool _connectionOpInFlight;
    private bool _serviceOpInFlight;
    private bool _modalDialogOpen;
    private bool _serviceAvailable;
    private bool _active;
    private bool _pending;
    private string _forcedSmokeState = "";
    private string _lastError = "";
    private string _lastConsumedFailureTimestamp = "";
    private string _healthCode = "UNKNOWN";
    private string _healthAt = "";
    private string _healthReason = "";
    private long _healthLatencyMs = -1;
    private long _healthJitterMs = -1;
    private string _healthUdpSummary = "";
    private bool _healthChecking;
    private CancellationTokenSource? _healthCheckCts;
    private CancellationTokenSource? _proxyStartCts;
    private CancellationTokenSource? _updateDownloadCts;
    private CancellationTokenSource? _silentUpdateCts;
    private string _lastSessionGen = "";
    private string _lastDiagText = "";
    private string _appliedFingerprint = "";
    private string _lastTraySummary = "";
    private int _linkProbeTick;
    private bool _linkProbeBusy;
    private string _linkReadyEn = "";
    private string _linkReadyTr = "";
    private bool _linkReadyHighlight;
    private int _apiPort;
    private string _apiSecret = "";
    private DateTime? _startedUtc;
    private long _prevDl;
    private long _prevUl;
    private DateTime? _prevPollUtc;
    private readonly Queue<long> _dlSamples = new();
    private readonly Queue<long> _ulSamples = new();
    private const int MaxSparklineSamples = 45;
    private bool _manualDisconnectLatch;
    private bool _dataLimitWarned;
    private bool _autoDetectBusy;
    private int _autoDetectTick;
    private DateTime _lastWifiAutoJoinAttemptUtc = DateTime.MinValue;
    private DateTime _lastWifiAutoProbeUtc = DateTime.MinValue;
    private DateTime _lastWifiScanUtc = DateTime.MinValue;
    private DateTime _lastWaitWifiJoinUtc = DateTime.MinValue;
    private int _waitWifiJoinBusy;
    private int _networkChangedForProxy;
    private int _networkChangedForReadiness = 1;
    private int _networkChangedForAutoConnect = 1;
    private bool _networkEventsHooked;
    private bool _suppressImmediateSave;
    private string _latestReleaseUrl = "";
    private string _latestInstallerUrl = "";
    private string _latestVersionFound = "";
    private bool _proxyModeActive;
    private string _proxyModeHost = "192.168.49.1";
    private string _proxySessionConnectionMode = "wifi";
    private string _proxySessionSsid = "";
    private string? _proxyModeAdbPath;
    private string? _proxyModeRndisAdapter;
    private Guid _proxyModeAdapterGuid;
    private int _proxyDisconnectStreak;
    private bool _wasActiveForHistory;
    private DateTime _trackedSessionStartUtc;
    private string _trackedSessionMode = "";
    private long _trackedSessionBytes;
    private Process? _portableWorker;
    private TrayPopupWindow? _trayPopup;

    private static readonly int[] DataLimitGbValues = [0, 1, 2, 5, 10, 20];
    private static readonly SolidColorBrush AccentBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#31BDE6")!;

    public MainWindow(bool smokeTest, string? smokeDir = null, bool startMinimized = false)
    {
        _smokeTest = smokeTest;
        _runtimeDir = !string.IsNullOrWhiteSpace(smokeDir) ? smokeDir : SettingsStore.GetRuntimeDirectory(smokeTest);
        Directory.CreateDirectory(_runtimeDir);
        _settingsPath = Path.Combine(_runtimeDir, smokeTest ? "smoke-settings.json" : "user-settings.json");
        _historyPath = Path.Combine(_runtimeDir, smokeTest ? "smoke-history.json" : "session-history.json");
        _profilesPath = Path.Combine(_runtimeDir, smokeTest ? "smoke-profiles.json" : "profiles.json");
        _versionString = ReadVersionString();
        if (!smokeTest)
        {
            // Crash-safe recovery: restore Windows proxy if an earlier No-Admin Proxy session ended abruptly.
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        }

        var (loaded, warn) = smokeTest ? (SettingsStore.CreateDefaults(), false) : SettingsStore.Load(_settingsPath);
        _settings = loaded;
        if (smokeTest)
        {
            _settings.SimpleMode = false;
            _settings.SetupCompleted = true;
        }
        else
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FCarriers.exe");
            if (StartupManager.IsEnabled() && !StartupManager.IsEnabled(exePath))
            {
                // Auto-repair stale Run registry path after moving or upgrading AkisLink.
                StartupManager.SetEnabled(true, exePath);
            }
            _settings.StartWithWindows = StartupManager.IsEnabled(exePath);
            CleanupStalePortableSessionFile();
        }
        _loadWarning = warn;
        _profiles = ProfileStore.LoadAll(_profilesPath);

        InitializeComponent();

        // Scale window comfortably to the user's screen work area so controls never feel cramped or clipped.
        if (!smokeTest)
        {
            var wa = SystemParameters.WorkArea;
            Width = Math.Clamp(wa.Width * 0.72, 920, 1140);
            Height = Math.Clamp(wa.Height * 0.86, 680, 880);
        }

        _healthHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(4) })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        LoadBrandAssets();
        PopulateControlsFromSettings();
        RefreshAdapterChoices();

        _trayIcon = new NotifyIcon { Visible = !smokeTest };
        string icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "akislink.ico");
        if (File.Exists(icoPath))
        {
            _trayIconHandle = new Icon(icoPath);
            _trayIcon.Icon = _trayIconHandle;
        }
        _trayIcon.MouseUp += TrayIcon_MouseUp;

        if (!smokeTest)
        {
            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FCarriersNativeShowWindow");
        }

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pollTimer.Tick += async (_, _) => await PollTickAsync();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _trayPopup?.Hide();
                return;
            }
            if (_modalDialogOpen || _closingInProgress) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.D1: case Key.NumPad1: ShowPage(0); e.Handled = true; break;
                    case Key.D2: case Key.NumPad2: ShowPage(1); e.Handled = true; break;
                    case Key.D3: case Key.NumPad3: ShowPage(2); e.Handled = true; break;
                    case Key.D4: case Key.NumPad4: ShowPage(3); e.Handled = true; break;
                    case Key.Return:
                        if (!_connectionOpInFlight)
                        {
                            e.Handled = true;
                            ActionBtn_Click(this, new RoutedEventArgs());
                        }
                        break;
                    case Key.T:
                        if (_active && !_healthChecking)
                        {
                            e.Handled = true;
                            CheckInternetBtn_Click(this, new RoutedEventArgs());
                        }
                        break;
                }
            }
        };
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
        if (!smokeTest)
        {
            try
            {
                NetworkChange.NetworkAddressChanged += OnWindowsNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged += OnWindowsNetworkAvailabilityChanged;
                _networkEventsHooked = true;
            }
            catch { }
        }

        RefreshLanguageAndTheme();
        ShowPage(0);

        if (_smokeTest)
        {
            Loaded += async (_, _) => await RunSmokeTestAsync();
        }
        else
        {
            _pollTimer.Start();
            _ = RunSilentStartupUpdateCheckAsync();
            if (startMinimized)
            {
                _ = PollTickAsync();
            }
            else
            {
                Loaded += async (_, _) =>
                {
                    await PollTickAsync();
                    if (!_settings.SetupCompleted && IsLoaded && IsVisible && !_exitRequested)
                    {
                        RunSetupWizard();
                    }
                };
            }
        }
    }

    private string T(string en, string tr) => Strings.T(_settings.Language, en, tr);

    private static string ReadVersionString()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "version.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("version", out var v))
                    return v.GetString() ?? "2.0.0";
            }
        }
        catch { }
        return "3.0.0";
    }

    private void LoadBrandAssets()
    {
        string pngPath = Path.Combine(AppContext.BaseDirectory, "assets", "akislink.png");
        if (File.Exists(pngPath))
        {
            var bmp = new BitmapImage(new Uri(pngPath, UriKind.Absolute));
            BrandImage.Source = bmp;
            Icon = bmp;
        }
        VersionText.Text = $"v{_versionString} • by mazejk\nWindows x64 (Native)";
    }

    private void PopulateControlsFromSettings()
    {
        _suppressImmediateSave = true;
        try
        {
            SsidBox.Text = _settings.Ssid;
            PhoneIpBox.Text = _settings.PhoneAddress;
            PortBox.Text = _settings.Port.ToString();
            AdapterCombo.Text = _settings.InterfaceAlias;
            CustomDohBox.Text = _settings.CustomDohUrl;
            MtuBox.Text = _settings.Mtu.ToString();
            DataSaverCheck.IsChecked = _settings.DataSaver;
            BlockAdsCheck.IsChecked = _settings.BlockAds;
            BypassLanCheck.IsChecked = _settings.BypassLan;
            BlockQuicCheck.IsChecked = _settings.BlockQuic;
            BypassAppsBox.Text = _settings.BypassApps;
            AdbPathBox.Text = _settings.AdbPath;
            Ipv6Check.IsChecked = _settings.EnableIPv6;
            MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;
            StartWithWindowsCheck.IsChecked = _settings.StartWithWindows;
            AutoConnectCheck.IsChecked = _settings.AutoConnect;
            QuickBlockAdsCheck.IsChecked = _settings.BlockAds;
            AutoDisconnectLimitCheck.IsChecked = _settings.AutoDisconnectOnLimit;
        }
        finally
        {
            _suppressImmediateSave = false;
        }
    }

    private void RefreshRoutingModeChoices()
    {
        _suppressImmediateSave = true;
        try
        {
            RoutingModeCombo.Items.Clear();
            RoutingModeCombo.Items.Add(T(
                "Full Device (TUN adapter) • All apps, games & voice (recommended)",
                "Tüm Cihaz (TUN bağdaştırıcısı) • Tüm uygulamalar, oyunlar ve ses (önerilen)"));
            RoutingModeCombo.Items.Add(T(
                "System Proxy Only (No Admin needed) • Browsers & proxy-aware apps",
                "Yalnızca Sistem Proxy (Yönetici gerekmez) • Tarayıcılar ve proxy destekli uygulamalar"));
            RoutingModeCombo.SelectedIndex = _settings.RoutingMode == "proxy" ? 1 : 0;
        }
        finally
        {
            _suppressImmediateSave = false;
        }
    }

    private void RefreshTunAndSplitChoices(bool preserveDraft = true)
    {
        int stackIdx = preserveDraft && TunStackCombo.SelectedIndex >= 0
            ? TunStackCombo.SelectedIndex
            : (_settings.TunStack switch { "gvisor" => 1, "system" => 2, _ => 0 });
        TunStackCombo.Items.Clear();
        TunStackCombo.Items.Add(T("Mixed • balanced TCP/UDP speed (default)", "Karışık (Mixed) • dengeli TCP/UDP hızı (varsayılan)"));
        TunStackCombo.Items.Add(T("gVisor • maximum Windows 11 stability", "gVisor • en yüksek Windows 11 kararlılığı"));
        TunStackCombo.Items.Add(T("System • native kernel TCP stack", "Sistem • yerel çekirdek TCP yığını"));
        TunStackCombo.SelectedIndex = Math.Clamp(stackIdx, 0, 2);

        int splitIdx = preserveDraft && SplitTunnelModeCombo.SelectedIndex >= 0
            ? SplitTunnelModeCombo.SelectedIndex
            : (_settings.SplitTunnelMode == "include" ? 1 : 0);
        SplitTunnelModeCombo.Items.Clear();
        SplitTunnelModeCombo.Items.Add(T(
            "All PC apps via phone • Exclude listed apps (default)",
            "Tüm PC uygulamaları telefon üzerinden • Listedekileri hariç tut (varsayılan)"));
        SplitTunnelModeCombo.Items.Add(T(
            "SplitWire Mode • ONLY listed apps via phone (rest stay on Wi-Fi/Ethernet)",
            "SplitWire Modu • YALNIZCA listedeki uygulamalar telefondan (diğerleri normal ağda kalır)"));
        SplitTunnelModeCombo.SelectedIndex = Math.Clamp(splitIdx, 0, 1);
    }

    private void RefreshHistoryUi()
    {
        var entries = SessionHistoryStore.Load(_historyPath);
        var rollup = SessionHistoryStore.SummarizeLastDays(entries, 7);
        HistorySummaryText.Text = T(
            $"Last 7 days: {SettingsStore.FormatBytes(rollup.TotalBytes)} across {rollup.SessionCount} session(s) • Total time: {(int)rollup.TotalDuration.TotalHours:00}:{rollup.TotalDuration.Minutes:00}:{rollup.TotalDuration.Seconds:00}",
            $"Son 7 gün: {rollup.SessionCount} oturumda {SettingsStore.FormatBytes(rollup.TotalBytes)} • Toplam süre: {(int)rollup.TotalDuration.TotalHours:00}:{rollup.TotalDuration.Minutes:00}:{rollup.TotalDuration.Seconds:00}");
        if (entries.Count == 0)
        {
            HistoryBox.Text = T("No completed sessions recorded yet.", "Henüz tamamlanmış oturum kaydı yok.");
        }
        else
        {
            var lines = entries.Select(e =>
            {
                var dur = TimeSpan.FromSeconds(Math.Max(0, e.DurationSeconds));
                string durText = $"{(int)dur.TotalHours:00}:{dur.Minutes:00}:{dur.Seconds:00}";
                string bytesText = e.TotalBytes > 0 ? SettingsStore.FormatBytes(e.TotalBytes) : "—";
                return $"{e.EndedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  |  {e.Mode,-12}  |  {durText}  |  {bytesText}";
            });
            HistoryBox.Text = string.Join("\r\n", lines);
        }
    }

    private void RefreshDataLimitChoices()
    {
        _suppressImmediateSave = true;
        try
        {
            int idx = Array.IndexOf(DataLimitGbValues, _settings.SessionDataLimitGb);
            if (idx < 0) idx = 0;
            DataLimitCombo.Items.Clear();
            DataLimitCombo.Items.Add(T("Off (Unlimited)", "Kapalı (Sınırsız)"));
            DataLimitCombo.Items.Add("1 GB");
            DataLimitCombo.Items.Add("2 GB");
            DataLimitCombo.Items.Add("5 GB");
            DataLimitCombo.Items.Add("10 GB");
            DataLimitCombo.Items.Add("20 GB");
            DataLimitCombo.SelectedIndex = idx;
        }
        finally
        {
            _suppressImmediateSave = false;
        }
    }

    private void RefreshAdapterChoices()
    {
        string current = AdapterCombo.Text;
        AdapterCombo.Items.Clear();
        foreach (string name in WlanNative.ListWifiAdapterNames())
        {
            AdapterCombo.Items.Add(name);
        }
        if (!string.IsNullOrWhiteSpace(current) && !AdapterCombo.Items.Contains(current))
        {
            AdapterCombo.Items.Add(current);
        }
        AdapterCombo.Text = string.IsNullOrWhiteSpace(current) ? _settings.InterfaceAlias : current;
    }

    private void RefreshDnsChoices(bool preserveDraft = true)
    {
        int idx = preserveDraft && DnsCombo.SelectedIndex >= 0
            ? DnsCombo.SelectedIndex
            : Array.IndexOf(SettingsStore.ValidDnsPresets, _settings.DnsPreset);
        if (idx < 0) idx = 0;

        DnsCombo.Items.Clear();
        DnsCombo.Items.Add("Cloudflare DoH (1.1.1.1)");
        DnsCombo.Items.Add("Google DoH (8.8.8.8)");
        DnsCombo.Items.Add("Quad9 DoH (9.9.9.9)");
        DnsCombo.Items.Add("AdGuard DoH (94.140.14.14)");
        DnsCombo.Items.Add(T("Plain UDP DNS (1.1.1.1:53)", "Düz UDP DNS (1.1.1.1:53)"));
        DnsCombo.Items.Add(T("Custom DoH (HTTPS URL)", "Özel DoH (HTTPS adresi)"));
        DnsCombo.SelectedIndex = Math.Clamp(idx, 0, 5);
        UpdateCustomDohVisibility();
    }

    private void UpdateCustomDohVisibility()
    {
        bool isCustom = DnsCombo.SelectedIndex >= 0
                        && DnsCombo.SelectedIndex < SettingsStore.ValidDnsPresets.Length
                        && SettingsStore.ValidDnsPresets[DnsCombo.SelectedIndex] == "custom";
        var vis = isCustom ? Visibility.Visible : Visibility.Collapsed;
        CustomDohLabel.Visibility = vis;
        CustomDohBox.Visibility = vis;
    }

    private void ApplyTheme()
    {
        bool dark = _settings.Theme == "dark";
        if (_settings.Theme == "system")
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                dark = key?.GetValue("AppsUseLightTheme") is int val && val == 0;
            }
            catch { dark = false; }
        }

        var conv = new BrushConverter();
        void SetBrush(string key, string hex)
        {
            var brush = (SolidColorBrush)conv.ConvertFromString(hex)!;
            Resources[key] = brush;
            if (_trayPopup != null) _trayPopup.Resources[key] = brush;
        }

        if (dark)
        {
            SetBrush("Canvas", "#101722");
            SetBrush("Surface", "#192333");
            SetBrush("Field", "#111C2C");
            SetBrush("Ink", "#EDF4FF");
            SetBrush("Muted", "#ABC0D8");
            SetBrush("Line", "#2A3B50");
        }
        else
        {
            SetBrush("Canvas", "#F4F7FB");
            SetBrush("Surface", "#FFFFFF");
            SetBrush("Field", "#EEF3FA");
            SetBrush("Ink", "#152942");
            SetBrush("Muted", "#556B83");
            SetBrush("Line", "#D7E2EE");
        }

        ShowPage(_pageIndex);
    }

    private void RefreshProfilesUi()
    {
        _profiles = ProfileStore.LoadAll(_profilesPath);
        string selected = ProfileCombo.SelectedItem as string ?? _settings.ActiveProfileName;
        ProfileCombo.Items.Clear();
        if (_profiles.Count == 0)
        {
            ProfileCombo.Items.Add(T("(No saved profiles yet)", "(Henüz kayıtlı profil yok)"));
            ProfileCombo.SelectedIndex = 0;
            LoadProfileBtn.IsEnabled = false;
            DeleteProfileBtn.IsEnabled = false;
        }
        else
        {
            foreach (var p in _profiles) ProfileCombo.Items.Add(p.Name);
            int idx = _profiles.FindIndex(p => p.Name.Equals(selected, StringComparison.OrdinalIgnoreCase));
            ProfileCombo.SelectedIndex = idx >= 0 ? idx : 0;
            LoadProfileBtn.IsEnabled = !(_active || _pending);
            DeleteProfileBtn.IsEnabled = true;
        }
    }

    private void RunSetupWizard()
    {
        if (_active || _pending || _modalDialogOpen) return;
        string origLang = _settings.Language;
        string origTheme = _settings.Theme;
        _modalDialogOpen = true;
        try
        {
            var wizard = new SetupWizardWindow(
                _settings,
                Resources,
                onPreviewAppearance: (lang, theme) =>
                {
                    _settings.Language = lang;
                    _settings.Theme = theme;
                    RefreshLanguageAndTheme();
                })
            {
                Owner = this
            };

            bool? result = wizard.ShowDialog();
            if (result == true)
            {
                bool keepStartWithWin = _settings.StartWithWindows;
                _settings = wizard.ResultSettings.Clone();
                _settings.StartWithWindows = keepStartWithWin;
                _settings.SetupCompleted = true;
                SaveCurrentSettings();
                PopulateControlsFromSettings();
                RefreshDnsChoices(preserveDraft: false);
                RefreshTunAndSplitChoices(preserveDraft: false);
                RefreshLanguageAndTheme();
                ValidationText.Text = T("Setup completed! You are ready to connect.", "Kurulum tamamlandı! Bağlanmaya hazırsınız.");
            }
            else
            {
                // Roll back live-previewed appearance on cancel/skip so canceling never mutates saved choices.
                _settings.Language = origLang;
                _settings.Theme = origTheme;
                _settings.SetupCompleted = true;
                SaveCurrentSettings();
                RefreshLanguageAndTheme();
            }
        }
        finally
        {
            _modalDialogOpen = false;
        }
    }

    private void ComboBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Prevent accidental dropdown value changes when scrolling down/up the Settings page.
        if (sender is System.Windows.Controls.ComboBox cb && !cb.IsDropDownOpen)
        {
            e.Handled = true;
            var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            PageHost.RaiseEvent(forwarded);
        }
    }

    private void RefreshLanguageAndTheme()
    {
        bool simple = _settings.SimpleMode;
        EnglishButton.IsEnabled = _settings.Language != "en";
        TurkishButton.IsEnabled = _settings.Language != "tr";
        ModeToggleBtn.Content = simple
            ? T("Mode: Simple", "Mod: Basit")
            : T("Mode: Advanced", "Mod: Gelişmiş");
        TaglineText.Text = T("Mobile internet, made simple", "Mobil internet, kolayca");

        NavConnection.Content = T("Connection", "Bağlantı");
        NavSettings.Content = T("Settings", "Ayarlar");
        NavGuide.Content = T("Guide", "Rehber");
        NavDiagnostics.Content = simple ? T("Status & Logs", "Durum") : T("Diagnostics", "Tanılama");

        HomeHeadline.Text = simple
            ? T("Share your phone's internet", "Telefon internetini paylaş")
            : T("Your phone. Your connection.", "Telefonunuz. Bağlantınız.");
        WifiModeBtn.Content = T("Wi-Fi Hotspot", "Wi-Fi");
        UsbRndisModeBtn.Content = simple ? T("USB Cable (Fast)", "USB Kablo (Hızlı)") : T("USB Direct (No ADB)", "USB Doğrudan (ADB'siz)");
        UsbModeBtn.Content = simple ? T("USB Alternative", "USB Alternatif") : T("USB Cable (ADB)", "USB Kablo (ADB)");
        SsidLabel.Text = T("Phone Wi-Fi network", "Telefon Wi-Fi ağı");
        OpenWifiBtn.Content = T("Open Wi-Fi", "Wi-Fi aç");
        JoinWifiBtn.Content = T("Join Wi-Fi…", "Wi-Fi'a katıl…");
        DetectWifiBtn.Content = T("Detect Wi-Fi", "Wi-Fi algıla");
        CheckInternetBtn.Content = simple ? T("Test internet", "İnterneti test et") : T("Network Doctor", "Ağ Doktoru");
        PresetTitle.Text = T("Choose a preset on your phone", "Telefonda bir ön ayar seçin");
        PresetBody.Text = T(
            "Default • mobile forwarding, DPI bypass off.\nDefault + DPI Bypass • adds the tested OOB method for restricted platforms.\nSmart Auto-Bypass • connects directly first and enables OOB only when blocked.\nCustom • tune methods or run the carrier strategy tester on your phone.",
            "Varsayılan • mobil iletim, DPI engel aşma kapalı.\nVarsayılan + DPI engel aşma • kısıtlı platformlar için test edilmiş OOB yöntemini ekler.\nAkıllı Otomatik Engel Aşma • önce doğrudan bağlanır, yalnızca engelde OOB açar.\nÖzel • telefonda yöntemleri ayarlayın veya operatör testini çalıştırın.");
        TrayNote.Text = simple
            ? T("Closing hides FCarriers in the taskbar tray.", "Kapatınca FCarriers sağ alt tepsiye gizlenir.")
            : T("Closing hides the app in the tray. Disconnect stops routing.", "Kapatmak uygulamayı sistem tepsisine gizler. Bağlantıyı kes, yönlendirmeyi durdurur.");

        SettingsHeadline.Text = simple ? T("Settings", "Ayarlar") : T("Make it yours", "Size göre ayarlayın");
        ExperienceTitle.Text = T("Experience Mode & Setup Wizard", "Kullanım Modu ve Kurulum Sihirbazı");
        ExperienceDesc.Text = simple
            ? T("Simple Mode keeps screens calm and easy to read. Switch to Advanced Mode anytime for full network tuning.", "Basit Mod ekranları sade ve anlaşılır tutar. Tüm ağ ayarları için istediğiniz zaman Gelişmiş Mod'a geçebilirsiniz.")
            : T("Advanced Mode unlocks DNS/DoH, MTU, SplitWire app picker, ad blocking, and detailed diagnostics.", "Gelişmiş Mod; DNS/DoH, MTU, SplitWire uygulama seçici, reklam engelleyici ve ayrıntılı tanılamayı açar.");
        SimpleModeBtn.Content = T("Simple Mode", "Basit Mod");
        AdvancedModeBtn.Content = T("Advanced Mode", "Gelişmiş Mod");
        RunWizardBtn.Content = T("Run setup wizard again", "Kurulum sihirbazını tekrar aç");

        AppearanceTitle.Text = T("Appearance & Behavior", "Görünüm ve Davranış");
        string resetLabel = T("Reset to defaults", "Varsayılana dön");
        ResetAppearanceBtn.Content = resetLabel;
        ResetRoutingBtn.Content = resetLabel;
        ResetLimitsBtn.Content = resetLabel;
        ResetNetworkBtn.Content = T("Reset network defaults", "Ağı varsayılana dön");
        ThemeSystemBtn.Content = T("System", "Sistem");
        ThemeLightBtn.Content = T("Light", "Açık");
        ThemeDarkBtn.Content = T("Dark", "Koyu");
        MinimizeToTrayCheck.Content = T("Close to tray", "Kapatınca sistem tepsisine gizle");
        StartWithWindowsCheck.Content = T("Start minimized with Windows", "Windows ile birlikte tepside başlat");
        AutoConnectCheck.Content = T("Auto-join phone Wi-Fi & connect when phone is detected", "Telefon algılandığında Wi-Fi'a otomatik katıl ve bağlan");
        QuickBlockAdsCheck.Content = T("Ad & tracker blocker • blocks ads, popups & telemetry (AdGuard DNS + 100+ ad filter)", "Reklam ve izleyici engelleyici • reklamları, açılır pencereleri ve telemetriyi engeller (AdGuard DNS + 100+ filtre)");

        ServiceTitle.Text = simple
            ? T("One-Click Connect (No Admin Popups)", "Tek Tık Bağlantı (Yönetici Onayı Olmadan)")
            : T("Routing Mode & Background Service", "Yönlendirme Modu ve Arka Plan Hizmeti");
        RoutingModeLabel.Text = T("Routing mode • System Proxy works even without Windows Administrator rights", "Yönlendirme modu • Sistem Proxy, Windows Yönetici izni olmadan bile çalışır");
        InstallServiceBtn.Content = T("Install / Start Service", "Hizmeti Kur / Başlat");
        UninstallServiceBtn.Content = T("Uninstall Service", "Hizmeti Kaldır");

        ProfilesTitle.Text = T("Profiles & Backup (Import / Export)", "Profiller ve Yedekleme (İçe / Dışa Aktar)");
        ProfilesDesc.Text = T("Save different setups (e.g. Home, Gaming, School) and switch or share them as a JSON file.", "Farklı ayarları profil olarak kaydedin (örn. Ev, Oyun, Okul) veya JSON dosyası olarak yedekleyip aktarın.");
        LoadProfileBtn.Content = T("Load", "Yükle");
        SaveProfileBtn.Content = T("Save current…", "Mevcut ayarı kaydet…");
        DeleteProfileBtn.Content = T("Delete", "Sil");
        ExportSettingsBtn.Content = T("Export JSON…", "Dışa aktar…");
        ImportSettingsBtn.Content = T("Import JSON…", "İçe aktar…");

        GuardsUpdatesTitle.Text = T("Data Limit & Updates", "Veri Sınırı ve Güncellemeler");
        DataLimitLabel.Text = T("Session data limit warning / auto-disconnect", "Oturum veri sınırı uyarısı / otomatik kesme");
        AutoDisconnectLimitCheck.Content = T("Auto-disconnect when data limit is reached (otherwise warn only)", "Veri sınırına ulaşınca bağlantıyı otomatik kes (aksi halde yalnızca uyar)");
        CheckUpdatesBtn.Content = T("Check for updates", "Güncellemeleri kontrol et");
        InstallUpdateBtn.Content = T("Download & install update", "Güncellemeyi indir ve kur");
        OpenReleaseBtn.Content = T("Open release page", "Sürüm sayfasını aç");

        FactoryResetTitle.Text = T("Reset Everything", "Her Şeyi Sıfırla");
        FactoryResetDesc.Text = T("Restores all settings to factory defaults, clears saved profiles and session history, and re-enables the setup wizard.", "Tüm ayarları fabrika varsayılanlarına döndürür, kayıtlı profilleri ve oturum geçmişini temizler.");
        FactoryResetBtn.Content = T("Reset all settings to defaults…", "Tüm ayarları sıfırla…");

        AdvancedToggle.Content = T("Advanced connection settings", "Gelişmiş bağlantı ayarları");
        PhoneIpLabel.Text = T("Phone IPv4 address • shown by the phone", "Telefon IPv4 adresi • telefonda gösterilir");
        PortLabel.Text = T("Proxy port • normally 1080", "Proxy bağlantı noktası • genellikle 1080");
        AdapterLabel.Text = T("Windows Wi-Fi adapter • Auto detects the active hotspot adapter", "Windows Wi-Fi bağdaştırıcısı • Otomatik etkin bağdaştırıcıyı algılar");
        DnsLabel.Text = T("DNS server • encrypted DoH runs through the phone", "DNS sunucusu • şifreli DoH telefon üzerinden çalışır");
        CustomDohLabel.Text = T("Custom DoH URL • https://...", "Özel DoH adresi • https://...");
        MtuLabel.Text = T("TUN MTU • 1280 to 1500 (1400 recommended for cellular UDP)", "TUN MTU • 1280 ile 1500 arası (mobil UDP için 1400 önerilir)");
        TunStackLabel.Text = T("TUN stack • switch to gVisor if Windows 11 hangs on Mixed", "TUN yığını • Windows 11 Mixed modda takılırsa gVisor seçin");
        DataSaverCheck.Content = T("Data saver • pause Windows Update & OneDrive while tethered", "Veri tasarrufu • bağlıyken Windows Update ve OneDrive'ı duraklat");
        BlockAdsCheck.Content = T("Block ads & Windows telemetry • uses AdGuard DNS + ad filter (saves 15–25% data)", "Reklamları ve Windows telemetrisini engelle • AdGuard DNS + filtre (%15-25 veri tasarrufu)");
        BypassLanCheck.Content = T("Bypass local LAN (192.168.x.x / 10.x.x.x)", "Yerel ağı (LAN) atla (192.168.x.x / 10.x.x.x)");
        BlockQuicCheck.Content = T("Block QUIC (UDP 443) • forces browsers to TCP for DPI bypass", "QUIC (UDP 443) engelle • tarayıcıları DPI aşma için TCP'ye yönlendirir");
        SplitTunnelModeLabel.Text = T("Split-tunnel behavior (SplitWire Dual-Network support)", "Bölünmüş tünel davranışı (SplitWire Çift-Ağ desteği)");
        BypassAppsLabel.Text = T("Split-tunnel app list • comma-separated .exe names (or use Pick apps)", "Bölünmüş tünel uygulama listesi • virgülle ayrılmış .exe adları (veya Uygulama seç)");
        PickAppsBtn.Content = T("Pick running apps…", "Çalışan uygulamaları seç…");
        PresetDiscordBtn.Content = "+ Discord";
        PresetBrowsersBtn.Content = T("+ Browsers", "+ Tarayıcılar");
        AdbPathLabel.Text = T("ADB executable path (USB mode) • leave blank to auto-detect", "ADB yürütülebilir yolu (USB modu) • otomatik algılama için boş bırakın");
        Ipv6Check.Content = T("IPv6 destinations • experimental", "IPv6 hedefleri • deneysel");
        Ipv6Note.Text = T("Requires working cellular IPv6. IPv4 is the tested default.", "Çalışan mobil IPv6 gerekir. Test edilmiş varsayılan IPv4'tür.");
        PasteSetupBtn.Content = T("Paste phone setup", "Telefon kurulumunu yapıştır");
        SaveSettingsBtn.Content = T("Save for next connection", "Sonraki bağlantı için kaydet");
        GamingPresetBtn.Content = T("Gaming / Low-Latency preset", "Oyun / Düşük Gecikme ön ayarı");
        DiscardSettingsBtn.Content = T("Discard edits", "Düzenlemeleri iptal et");
        DraftFooter.Text = T("Language and theme apply immediately. Draft edits stay intact.", "Dil ve tema hemen uygulanır. Taslak değişiklikler korunur.");

        GuideHeadline.Text = T("A few steps to get online", "Bağlanmak için birkaç adım");
        GuideSteps.Text = T(
            "1. Enable mobile data on your phone and open FCarriers.\n2. Choose Wi-Fi Hotspot (wireless) or USB Cable (charges while sharing) and start sharing.\n3. For Wi-Fi, click Join Wi-Fi… once to save the phone password — after that, Connect joins Wi-Fi automatically. For USB, plug in your cable.\n4. Click Connect in FCarriers on Windows.\n5. Click Check internet, then open your apps.",
            "1. Telefonunuzda mobil veriyi açın ve FCarriers uygulamasını başlatın.\n2. Wi-Fi Erişim Noktası (kablosuz) veya USB Kablo (şarj ederken paylaşım) seçip paylaşımı başlatın.\n3. Wi-Fi için parolayı kaydetmek üzere bir kez Wi-Fi'a katıl…'a tıklayın — sonrasında Bağlan Wi-Fi ağına otomatik katılır. USB için kabloyu takın.\n4. Windows'ta FCarriers içinde Bağlan'a tıklayın.\n5. İnterneti kontrol et'e tıklayıp uygulamalarınızı kullanın.");
        GuideCardTitle.Text = T("What FCarriers does", "FCarriers ne yapar");
        GuideCardBody.Text = T(
            "Windows creates a temporary network adapter. Your phone forwards TCP and UDP directly through mobile data with no remote VPN server. Optional DPI bypass and Ad Blocker run locally; Data Saver pauses Windows Update & OneDrive while connected.",
            "Windows geçici bir ağ bağdaştırıcısı oluşturur. Telefon, uzak VPN sunucusu olmadan TCP ve UDP'yi doğrudan mobil veriden iletir. İsteğe bağlı DPI engel aşma ve Reklam Engelleyici yerel olarak çalışır; Veri tasarrufu bağlıyken Windows Update ve OneDrive'ı duraklatır.");
        CampusNote.Text = T(
            "Before joining GSBWIFI or eduroam, disconnect FCarriers (Wi-Fi mode also stops automatically if your PC switches to another Wi-Fi network).",
            "GSBWIFI veya eduroam'a katılmadan önce FCarriers bağlantısını kesin (PC başka bir Wi-Fi ağına geçerse Wi-Fi modu otomatik durur).");
        PreviewNote.Text = T(
            "Tip: Installing the optional Background Service in Settings removes the Windows administrator prompt on every Connect.",
            "İpucu: Ayarlar'dan isteğe bağlı Arka Plan Hizmetini kurmak her Bağlan tıklamasında çıkan Windows yönetici isteğini kaldırır.");

        DiagHeadline.Text = T("Understand what happened", "Ne olduğunu anlayın");
        CopyReportBtn.Content = T("Copy private-safe report", "Gizli bilgiler çıkarılmış raporu kopyala");
        CopyProxyBtn.Content = T("Copy SOCKS5 proxy", "SOCKS5 proxy kopyala");
        CopyHttpProxyBtn.Content = T("Copy HTTP / PAC proxy", "HTTP / PAC proxy kopyala");
        OpenLogBtn.Content = T("Open technical log", "Teknik günlüğü aç");
        DiagNote.Text = T(
            "Reports exclude passwords, browsing history, and Wi-Fi names. Nothing is uploaded automatically.",
            "Raporlar parolaları, gezinme geçmişini ve Wi-Fi adlarını içermez. Hiçbir şey otomatik yüklenmez.");
        HistoryTitle.Text = T("Recent sessions & data usage (local only)", "Son oturumlar ve veri kullanımı (yalnızca yerel)");
        ClearHistoryBtn.Content = T("Clear history", "Geçmişi temizle");

        if (_trayPopup != null)
        {
            _trayPopup.StatusText.Text = string.IsNullOrEmpty(_lastTraySummary)
            ? (_active ? T("Routing ready", "Yönlendirme hazır") : _pending ? T("Connecting…", "Bağlanıyor…") : T("Disconnected", "Bağlantı kesildi"))
            : _lastTraySummary;
        _trayPopup.OpenButton.Content = T("Open FCarriers", "FCarriers'i aç");
            _trayPopup.QuitButton.Content = T("Quit and stop routing", "Çık ve yönlendirmeyi durdur");
        }

        RefreshDnsChoices();
        RefreshDataLimitChoices();
        RefreshRoutingModeChoices();
        RefreshTunAndSplitChoices();
        RefreshProfilesUi();
        RefreshHistoryUi();
        ApplyTheme();
        UpdateUiState();
    }

    private void ShowPage(int index)
    {
        _pageIndex = index;
        if (index == 0) Interlocked.Exchange(ref _networkChangedForReadiness, 1);
        PageConnection.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageGuide.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageDiagnostics.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

        var navButtons = new[] { NavConnection, NavSettings, NavGuide, NavDiagnostics };
        var lineBrush = (System.Windows.Media.Brush)Resources["Line"];
        for (int i = 0; i < navButtons.Length; i++)
        {
            navButtons[i].BorderBrush = i == index ? AccentBrush : lineBrush;
        }
    }

    private async Task PollTickAsync()
    {
        if (_pollInFlight || _closingInProgress) return;
        _pollInFlight = true;
        try
        {
            await PollTickCoreAsync();
        }
        catch { }
        finally
        {
            _pollInFlight = false;
        }
    }

    private async Task PollTickCoreAsync()
    {
        if (_showWindowEvent != null)
        {
            try { if (_showWindowEvent.WaitOne(0)) RestoreWindow(); } catch (ObjectDisposedException) { return; }
        }

        SessionStatus? liveStatus = null;
        if (!_smokeTest && !_proxyModeActive)
        {
            var reply = await PipeClient.SendAsync(new PipeCommand { Action = "status" }, timeoutMs: 300);
            if (reply is { Ok: true, Status: not null })
            {
                _serviceAvailable = true;
                liveStatus = reply.Status;
            }
            else
            {
                _serviceAvailable = false;
                liveStatus = ReadPortableStatus();
            }
        }

        if (_smokeTest && !string.IsNullOrEmpty(_forcedSmokeState))
        {
            _active = _forcedSmokeState == "ACTIVE";
            _pending = _forcedSmokeState == "PENDING";
        }
        else if (_proxyModeActive)
        {
            await MonitorProxyModeLinkAsync();
            _active = _proxyModeActive;
            _pending = false;
        }
        else if (liveStatus != null)
        {
            bool engineAlive = _serviceAvailable || IsEngineRunning(liveStatus.EnginePid);
            bool workerAlive = _serviceAvailable || IsPortableWorkerAlive(liveStatus);
            _active = liveStatus.Phase == "ROUTING_READY" && engineAlive;
            _pending = (liveStatus.Phase is "STARTING" or "WAIT_WIFI" or "WAIT_USB") && workerAlive;
            if (!_active && !_pending && !_serviceAvailable && (liveStatus.Phase is "STARTING" or "WAIT_WIFI" or "WAIT_USB" or "ROUTING_READY"))
            {
                // Stale portable session file from a crashed/killed --worker: clear so app never deadlocks in Connecting.
                DeletePortableSessionFile();
                DisposePortableWorker();
            }
            _appliedFingerprint = liveStatus.AppliedFingerprint ?? "";
            _apiPort = liveStatus.ApiPort;
            _apiSecret = liveStatus.ApiSecret ?? "";
            _startedUtc = DateTime.TryParse(liveStatus.StartedUtc, out var dt) ? dt.ToUniversalTime() : null;
            if (!_active && liveStatus.Phase == "FAILED" && !string.IsNullOrEmpty(liveStatus.Code)
                && !string.Equals(liveStatus.Timestamp, _lastConsumedFailureTimestamp, StringComparison.Ordinal))
            {
                _lastError = liveStatus.Code;
                _lastConsumedFailureTimestamp = liveStatus.Timestamp ?? "";
            }
        }
        else
        {
            _active = false;
            if (_portableWorker is { HasExited: true })
            {
                _pending = false;
                DisposePortableWorker();
            }
        }

        if (!_smokeTest)
        {
            if (_active && !_wasActiveForHistory)
            {
                _wasActiveForHistory = true;
                _trackedSessionStartUtc = _startedUtc ?? DateTime.UtcNow;
                string transportLabel = _settings.ConnectionMode switch
                {
                    "usb" => "USB ADB",
                    "usb_rndis" => "USB Direct",
                    _ => "Wi-Fi"
                };
                _trackedSessionMode = transportLabel + (_proxyModeActive ? " Proxy" : " TUN");
                _trackedSessionBytes = 0;
            }
            else if (!_active && _wasActiveForHistory)
            {
                _wasActiveForHistory = false;
                DateTime ended = DateTime.UtcNow;
                long durSec = Math.Max(0, (long)(ended - _trackedSessionStartUtc).TotalSeconds);
                if (durSec >= 3 || _trackedSessionBytes > 0)
                {
                    SessionHistoryStore.Record(_historyPath, new SessionHistoryEntry
                    {
                        StartedUtc = _trackedSessionStartUtc,
                        EndedUtc = ended,
                        DurationSeconds = durSec,
                        Mode = _trackedSessionMode,
                        TotalBytes = _trackedSessionBytes
                    });
                    RefreshHistoryUi();
                }
            }
        }

        string gen = _active ? $"{(_proxyModeActive ? "proxy" : _apiPort.ToString())}:{_startedUtc?.Ticks}" : "";
        if (_lastSessionGen != gen)
        {
            CancelHealthCheck();
            _healthCode = "UNKNOWN";
            _healthAt = "";
            _healthReason = "";
            _healthLatencyMs = -1;
            _healthJitterMs = -1;
            _healthUdpSummary = "";
            _prevDl = 0;
            _prevUl = 0;
            _prevPollUtc = null;
            _dlSamples.Clear();
            _ulSamples.Clear();
            _dataLimitWarned = false;
            _lastSessionGen = gen;
            if (!string.IsNullOrEmpty(gen)) ValidationText.Text = "";
        }

        string sessionTotal = "";
        if (_active && _proxyModeActive && !_smokeTest)
        {
            DateTime now = DateTime.UtcNow;
            string uptime = _startedUtc.HasValue && now >= _startedUtc.Value
                ? $"{(now - _startedUtc.Value):hh\\:mm\\:ss}"
                : "00:00:00";
            TelemetryText.Text = T(
                $"System Proxy active ({_proxyModeHost}:8080) • No Admin mode • Uptime: {uptime}",
                $"Sistem Proxy etkin ({_proxyModeHost}:8080) • Yönetici gerektirmeyen mod • Süre: {uptime}");
            TelemetryText.Visibility = Visibility.Visible;
            SparklineBorder.Visibility = Visibility.Collapsed;
        }
        else if (_active && !_smokeTest && _apiPort > 0)
        {
            var snap = await TelemetryClient.FetchAsync(_apiPort, _apiSecret);
            if (snap.Available)
            {
                DateTime now = DateTime.UtcNow;
                long dlRate = 0, ulRate = 0;
                if (_prevPollUtc.HasValue)
                {
                    double dtSec = (now - _prevPollUtc.Value).TotalSeconds;
                    if (dtSec >= 0.2)
                    {
                        dlRate = (long)Math.Max(0, (snap.DownloadTotal - _prevDl) / dtSec);
                        ulRate = (long)Math.Max(0, (snap.UploadTotal - _prevUl) / dtSec);
                    }
                }
                _prevDl = snap.DownloadTotal;
                _prevUl = snap.UploadTotal;
                _prevPollUtc = now;

                PushSpeedSample(dlRate, ulRate);
                RenderSparkline();

                string uptime = _startedUtc.HasValue && now >= _startedUtc.Value
                    ? $" • {(now - _startedUtc.Value):hh\\:mm\\:ss}"
                    : "";
                long totalBytes = snap.DownloadTotal + snap.UploadTotal;
                _trackedSessionBytes = Math.Max(_trackedSessionBytes, totalBytes);
                sessionTotal = SettingsStore.FormatBytes(totalBytes);
                TelemetryText.Text = T(
                    $"↓ {SettingsStore.FormatBytes(dlRate)}/s • ↑ {SettingsStore.FormatBytes(ulRate)}/s • Session: {sessionTotal} • Active: {snap.ActiveConnections}{uptime}",
                    $"↓ {SettingsStore.FormatBytes(dlRate)}/s • ↑ {SettingsStore.FormatBytes(ulRate)}/s • Oturum: {sessionTotal} • Aktif: {snap.ActiveConnections}{uptime}");
                _lastTraySummary = T(
                    $"Connected • ↓ {SettingsStore.FormatBytes(dlRate)}/s • ↑ {SettingsStore.FormatBytes(ulRate)}/s • {sessionTotal}",
                    $"Bağlı • ↓ {SettingsStore.FormatBytes(dlRate)}/s • ↑ {SettingsStore.FormatBytes(ulRate)}/s • {sessionTotal}");
                TelemetryText.Visibility = Visibility.Visible;
                SparklineBorder.Visibility = Visibility.Visible;

                if (_settings.SessionDataLimitGb > 0)
                {
                    long limitBytes = _settings.SessionDataLimitGb * 1024L * 1024L * 1024L;
                    double pct = Math.Min(100.0, (totalBytes * 100.0) / Math.Max(1L, limitBytes));
                    DataLimitBarBorder.Visibility = Visibility.Visible;
                    DataLimitProgressBar.Value = pct;
                    string barColor = pct >= 95.0 ? "#EF4444" : (pct >= 80.0 ? "#F59E0B" : "#31BDE6");
                    DataLimitProgressBar.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(barColor)!;
                    DataLimitBarText.Text = T(
                        $"Session data cap: {sessionTotal} / {_settings.SessionDataLimitGb} GB ({pct:0}%)",
                        $"Oturum veri sınırı: {sessionTotal} / {_settings.SessionDataLimitGb} GB (%{pct:0})");
                    if (totalBytes >= limitBytes)
                    {
                        if (_settings.AutoDisconnectOnLimit)
                        {
                            _manualDisconnectLatch = true;
                            await StopConnectionAsync(userInitiated: false, preserveLastError: true);
                            _lastError = "DATA_LIMIT";
                            ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "DATA_LIMIT");
                        }
                        else if (!_dataLimitWarned)
                        {
                            _dataLimitWarned = true;
                            ValidationText.Text = T(
                                $"Session data usage reached your {_settings.SessionDataLimitGb} GB alert threshold ({sessionTotal}).",
                                $"Oturum veri kullanımı {_settings.SessionDataLimitGb} GB uyarı eşiğinize ulaştı ({sessionTotal}).");
                        }
                    }
                }
                else
                {
                    DataLimitBarBorder.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                TelemetryText.Visibility = Visibility.Collapsed;
                SparklineBorder.Visibility = Visibility.Collapsed;
                DataLimitBarBorder.Visibility = Visibility.Collapsed;
            }
        }
        else if (!_smokeTest)
        {
            TelemetryText.Visibility = Visibility.Collapsed;
            SparklineBorder.Visibility = Visibility.Collapsed;
            DataLimitBarBorder.Visibility = Visibility.Collapsed;
        }

        if (!_active && !_pending && !_smokeTest)
        {
            RefreshLinkReadinessAsync();
            if (_settings.AutoConnect)
            {
                await TryAutoConnectAsync();
            }
        }
        else
        {
            _linkReadyEn = "";
            _linkReadyTr = "";
            if (_pending && !_proxyModeActive && !_smokeTest
                && _settings.ConnectionMode == "wifi"
                && liveStatus?.Phase == "WAIT_WIFI")
            {
                TryUserSessionWifiJoinDuringWait();
            }
        }

        UpdateUiState(sessionTotal);
    }

    private void PushSpeedSample(long dlRate, long ulRate)
    {
        if (_dlSamples.Count >= MaxSparklineSamples) _dlSamples.Dequeue();
        if (_ulSamples.Count >= MaxSparklineSamples) _ulSamples.Dequeue();
        _dlSamples.Enqueue(Math.Max(0, dlRate));
        _ulSamples.Enqueue(Math.Max(0, ulRate));
    }

    private void RenderSparkline()
    {
        if (_dlSamples.Count == 0) return;
        double width = SparklineCanvas.ActualWidth > 20 ? SparklineCanvas.ActualWidth : 520;
        double height = SparklineCanvas.ActualHeight > 10 ? SparklineCanvas.ActualHeight : 56;
        double topPad = 19;
        double usableH = Math.Max(10, height - topPad - 3);

        long peak = 1024;
        foreach (long v in _dlSamples) if (v > peak) peak = v;
        foreach (long v in _ulSamples) if (v > peak) peak = v;

        PointCollection BuildPoints(Queue<long> samples)
        {
            var pts = new PointCollection();
            int n = samples.Count;
            double stepX = width / Math.Max(1, MaxSparklineSamples - 1);
            int offset = MaxSparklineSamples - n;
            int i = 0;
            foreach (long val in samples)
            {
                double x = (offset + i) * stepX;
                double ratio = Math.Min(1.0, val / (double)peak);
                double y = topPad + usableH * (1.0 - ratio);
                pts.Add(new System.Windows.Point(x, y));
                i++;
            }
            return pts;
        }

        DownloadLine.Points = BuildPoints(_dlSamples);
        UploadLine.Points = BuildPoints(_ulSamples);
        SparklineLegendText.Text = T("Live speed  ↓ Blue  ↑ Green", "Canlı hız  ↓ Mavi  ↑ Yeşil");
        SparklinePeakText.Text = T($"Peak: {SettingsStore.FormatBytes(peak)}/s", $"Tepe: {SettingsStore.FormatBytes(peak)}/s");
    }

    private void SparklineCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SparklineBorder.Visibility == Visibility.Visible) RenderSparkline();
    }

    private async Task TryAutoConnectAsync()
    {
        if (_modalDialogOpen || _connectionOpInFlight || SsidBox.IsKeyboardFocusWithin) return;
        _autoDetectTick++;
        if (_autoDetectTick % 3 != 0 || _autoDetectBusy) return;
        _autoDetectBusy = true;
        try
        {
            bool detected;
            if (_settings.ConnectionMode == "usb")
            {
                string? adb = AdbHelper.ResolveExecutable(_settings.AdbPath, AppContext.BaseDirectory);
                if (string.IsNullOrEmpty(adb))
                {
                    _manualDisconnectLatch = false;
                    return;
                }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                detected = await AdbHelper.IsDeviceReadyAsync(adb, cts.Token);
            }
            else if (_settings.ConnectionMode == "usb_rndis")
            {
                detected = UsbNetworkNative.FindActiveUsbRndisAdapter() != null;
            }
            else
            {
                string targetSsid = _settings.Ssid;
                string ifaceAlias = _settings.InterfaceAlias;
                if (string.IsNullOrWhiteSpace(targetSsid))
                {
                    _manualDisconnectLatch = false;
                    return;
                }

                // Minimize Windows 11 24H2 Location triggers:
                // 1) If Wi-Fi is currently up (e.g. home/campus Wi-Fi or already connected to phone),
                //    only query wlanapi when Windows reports an actual NetworkChange event.
                // 2) When Wi-Fi is idle/disconnected, throttle availability checks to every 15s (scan every 30s).
                bool anyWifiUp = WlanNative.HasAnyWifiAdapterUpNoLocation();
                DateTime now = DateTime.UtcNow;
                if (anyWifiUp)
                {
                    if (Interlocked.Exchange(ref _networkChangedForAutoConnect, 0) == 0)
                    {
                        return;
                    }
                    bool onTarget = await Task.Run(() =>
                        WlanNative.GetWifiInterfaces().Any(w => w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal)));
                    if (onTarget)
                    {
                        detected = true;
                    }
                    else
                    {
                        _manualDisconnectLatch = false;
                        return;
                    }
                }
                else
                {
                    if ((now - _lastWifiAutoProbeUtc).TotalSeconds < 15) return;
                    _lastWifiAutoProbeUtc = now;

                    var (isConnected, isVisible, anyOtherConnected, anyConnecting, hasSavedProfile) = await Task.Run(() =>
                    {
                        var ifaces = WlanNative.GetWifiInterfaces();
                        bool onTarget = ifaces.Any(w => w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal));
                        if (onTarget) return (true, true, false, false, true);

                        bool otherConn = ifaces.Any(w => w.IsConnected);
                        bool connecting = ifaces.Any(w => w.IsConnecting);
                        var avail = WlanNative.GetAvailableNetworks(ifaceAlias);
                        var match = avail.FirstOrDefault(n => string.Equals(n.Ssid, targetSsid, StringComparison.Ordinal));
                        bool visible = match != null;
                        bool saved = visible && (match!.HasProfile || WlanNative.HasSavedProfile(targetSsid, ifaceAlias));
                        return (false, visible, otherConn, connecting, saved);
                    });

                    if (isConnected)
                    {
                        detected = true;
                    }
                    else
                    {
                        if (!isVisible)
                        {
                            _manualDisconnectLatch = false;
                            if (!anyOtherConnected && !anyConnecting && (now - _lastWifiScanUtc).TotalSeconds >= 30)
                            {
                                _lastWifiScanUtc = now;
                                _ = Task.Run(() => WlanNative.RequestWifiScan(ifaceAlias));
                            }
                            return;
                        }

                        if (!_manualDisconnectLatch && !_active && !_pending
                            && !anyOtherConnected && !anyConnecting && hasSavedProfile
                            && (now - _lastWifiAutoJoinAttemptUtc).TotalSeconds >= 15)
                        {
                            _lastWifiAutoJoinAttemptUtc = now;
                            await Task.Run(() => WlanNative.ConnectToSavedProfile(targetSsid, ifaceAlias, skipIfConnecting: true));
                        }
                        return;
                    }
                }
            }

            if (!detected)
            {
                _manualDisconnectLatch = false;
                return;
            }

            if (!_manualDisconnectLatch && !_active && !_pending)
            {
                bool started = await StartConnectionAsync(autoInitiated: true);
                if (!started)
                {
                    // Latch after a failed auto-connect (e.g., UAC declined or phone sharing not started yet)
                    // so we never bombard the user with UAC prompts every 3 seconds; resets once phone disconnects.
                    _manualDisconnectLatch = true;
                }
            }
        }
        catch { }
        finally
        {
            _autoDetectBusy = false;
        }
    }

    private SessionStatus? ReadPortableStatus()
    {
        string path = Path.Combine(_runtimeDir, "native-session.json");
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<SessionStatus>(ProcessNative.ReadAllTextShared(path), SettingsStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private bool IsPortableWorkerAlive(SessionStatus status)
    {
        if (status.WorkerPid > 0 && ProcessNative.IsProcessAlive(status.WorkerPid, "FCarriers.Service")) return true;
        try { if (_portableWorker != null && !_portableWorker.HasExited) return true; } catch { }
        return false;
    }

    private void DeletePortableSessionFile()
    {
        try
        {
            string path = Path.Combine(_runtimeDir, "native-session.json");
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    private void CleanupStalePortableSessionFile()
    {
        var st = ReadPortableStatus();
        if (st == null) return;
        bool alive = IsEngineRunning(st.EnginePid) || IsPortableWorkerAlive(st);
        if (!alive)
        {
            DeletePortableSessionFile();
        }
    }

    private void DisposePortableWorker()
    {
        try { _portableWorker?.Dispose(); } catch { }
        _portableWorker = null;
    }

    private void CancelHealthCheck()
    {
        try { _healthCheckCts?.Cancel(); } catch { }
        try { _healthCheckCts?.Dispose(); } catch { }
        _healthCheckCts = null;
        _healthChecking = false;
    }

    private static bool IsEngineRunning(int pid) =>
        ProcessNative.IsProcessAlive(pid, "sing-box");

    private void UpdateUiState(string sessionTotal = "")
    {
        bool simple = _settings.SimpleMode;
        bool isUsbAdb = _settings.ConnectionMode == "usb";
        bool isUsbRndis = _settings.ConnectionMode == "usb_rndis";
        bool isAnyUsb = isUsbAdb || isUsbRndis;
        bool isProxyMode = _settings.RoutingMode == "proxy";

        PresetCard.Visibility = simple ? Visibility.Collapsed : Visibility.Visible;
        // Keep RoutingModePanel visible even in Simple Mode when System Proxy is active so users can switch back to TUN.
        RoutingModePanel.Visibility = (!simple || isProxyMode) ? Visibility.Visible : Visibility.Collapsed;
        ResetRoutingBtn.Visibility = (!simple || isProxyMode) ? Visibility.Visible : Visibility.Collapsed;
        AdvancedSection.Visibility = simple ? Visibility.Collapsed : Visibility.Visible;
        if (simple) AdvancedToggle.IsChecked = false;

        RoutingBadgeText.Visibility = (isProxyMode || _settings.BlockAds) ? Visibility.Visible : Visibility.Collapsed;
        string adBadge = _settings.BlockAds ? T(" • Ad Blocker ON", " • Reklam Engelleyici AÇIK") : "";
        RoutingBadgeText.Text = isProxyMode
            ? (simple
                ? T("Browser Proxy Mode (No Admin needed)", "Tarayıcı Proxy Modu (Yönetici gerekmez)") + adBadge
                : T("System Proxy Mode (No Admin needed) • Routes browsers & proxy-aware apps via phone :8080",
                    "Sistem Proxy Modu (Yönetici gerekmez) • Tarayıcıları ve proxy destekli uygulamaları telefon :8080 üzerinden yönlendirir") + adBadge)
            : T("Ad & tracker blocker enabled (AdGuard DNS + built-in ad filter)", "Reklam ve izleyici engelleyici etkin (AdGuard DNS + yerleşik filtre)");
        WifiFieldsPanel.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        UsbNoticeText.Visibility = isAnyUsb ? Visibility.Visible : Visibility.Collapsed;
        UsbNoticeText.Text = isUsbRndis
            ? (simple
                ? T("Plug in USB, turn on USB Tethering on your phone, start USB Cable in FCarriers on the phone, then click Connect.",
                    "USB kablosunu takın, telefonda USB İnternet Paylaşımı'nı ve FCarriers'te USB Kablo'yu açıp Bağlan'a tıklayın.")
                : T("USB Direct (No ADB): fastest cable mode — turn on Android USB Tethering, tap Start in USB Direct on your phone, and click Connect (zero USB debugging or adb needed).",
                    "USB Doğrudan (ADB'siz): en hızlı kablo modu — Android USB İnternet Paylaşımı'nı açın, telefonda USB Doğrudan'ı başlatın ve Bağlan'a tıklayın (USB hata ayıklama veya adb gerekmez)."))
            : T("USB Cable (ADB) shares full browsing, voice, and gaming over a phone cable while charging (requires USB debugging and adb).",
                "USB Kablo (ADB) şarj ederken tek kablo üzerinden tam gezinme, ses ve oyun paylaşır (USB hata ayıklama ve adb gerekir).");
        OpenWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        JoinWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        DetectWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;

        var lineBrush = (System.Windows.Media.Brush)Resources["Line"];
        WifiModeBtn.BorderBrush = !isAnyUsb ? AccentBrush : lineBrush;
        UsbRndisModeBtn.BorderBrush = isUsbRndis ? AccentBrush : lineBrush;
        UsbModeBtn.BorderBrush = isUsbAdb ? AccentBrush : lineBrush;
        SimpleModeBtn.BorderBrush = simple ? AccentBrush : lineBrush;
        AdvancedModeBtn.BorderBrush = !simple ? AccentBrush : lineBrush;
        WifiModeBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        UsbRndisModeBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        UsbModeBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        ActionBtn.IsEnabled = !_connectionOpInFlight;
        LoadProfileBtn.IsEnabled = _profiles.Count > 0 && !(_active || _pending || _connectionOpInFlight);
        ImportSettingsBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        RunWizardBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        RoutingModeCombo.IsEnabled = !(_active || _pending || _connectionOpInFlight);
        ResetRoutingBtn.IsEnabled = !(_active || _pending || _connectionOpInFlight);

        if (_active)
        {
            StatusDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString("#22C55E")!;
            StatusText.Text = _healthCode == "PASS"
                ? (simple ? T("Connected • Internet works", "Bağlı • İnternet çalışıyor") : T("Internet check passed", "İnternet kontrolü başarılı"))
                : (simple ? T("Connected", "Bağlı") : T("Routing ready • internet check needed", "Yönlendirme hazır • internet kontrolü gerekli"));
            StatusText.Foreground = (System.Windows.Media.Brush)Resources["Ink"];
            HintText.Text = simple
                ? T("You are online through your phone. Click Test internet anytime to double-check.", "Telefonunuz üzerinden internete bağlısınız. İsterseniz İnterneti test et ile doğrulayabilirsiniz.")
                : T("The forwarding engine is running. Use Network Doctor to verify latency & UDP; test individual apps separately.",
                    "İletim motoru çalışıyor. Gecikme ve UDP'yi doğrulamak için Ağ Doktoru'nu kullanın; uygulamaları ayrıca test edin.");
        }
        else if (_pending)
        {
            StatusDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString("#F59E0B")!;
            StatusText.Text = T("Connecting…", "Bağlanıyor…");
            StatusText.Foreground = (System.Windows.Media.Brush)Resources["Ink"];
            HintText.Text = isUsbRndis
                ? T("Plug in your USB cable, enable USB Tethering on your phone, and start USB Direct in the phone app.", "USB kablosunu takın, telefonda USB İnternet Paylaşımı'nı açın ve telefon uygulamasında USB Doğrudan'ı başlatın.")
                : isUsbAdb
                    ? T("Plug in your phone over USB and start USB ADB in the phone app.", "Telefonu USB ile bağlayın ve telefon uygulamasında USB ADB'yi başlatın.")
                    : T("Joining your phone's Wi-Fi network and starting routing…", "Telefonunuzun Wi-Fi ağına katılınıyor ve yönlendirme başlatılıyor…");
        }
        else
        {
            StatusDot.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString("#64748B")!;
            StatusText.Text = simple ? T("Ready to connect", "Bağlanmaya hazır") : T("Disconnected", "Bağlantı kesildi");
            StatusText.Foreground = (System.Windows.Media.Brush)Resources["Ink"];
            HintText.Text = !string.IsNullOrEmpty(_lastError)
                ? Strings.RecoveryMessage(_settings.Language, _lastError)
                : isUsbRndis
                    ? T("Turn on USB Tethering on your phone, start sharing there, and click Connect.", "Telefonda USB İnternet Paylaşımı'nı ve paylaşımı açıp Bağlan'a tıklayın.")
                    : isUsbAdb
                        ? T("Start USB ADB on your phone, plug in the cable, and click Connect.", "Telefonda USB ADB'yi başlatın, kabloyu takıp Bağlan'a tıklayın.")
                        : T("Start sharing on your phone and click Connect — FCarriers joins saved phone Wi-Fi automatically.", "Telefonda paylaşımı başlatın ve Bağlan'a tıklayın — FCarriers kayıtlı telefon Wi-Fi ağına otomatik katılır.");
        }

        string actionLabel = _active
            ? T("Disconnect", "Bağlantıyı kes")
            : _pending
                ? T("Cancel connection", "Bağlantıyı iptal et")
                : T("Connect", "Bağlan");
        ActionBtn.Content = actionLabel;
        if (_trayPopup != null)
        {
            _trayPopup.ActionButton.Content = actionLabel;
            _trayPopup.ActionButton.IsEnabled = !_connectionOpInFlight;
        }

        SsidBox.IsEnabled = !(_active || _pending);
        JoinWifiBtn.IsEnabled = !(_active || _pending);
        DetectWifiBtn.IsEnabled = !(_active || _pending);
        CheckInternetBtn.IsEnabled = _active && !_healthChecking;

        bool allowEdit = !_pending;
        foreach (var ctrl in new UIElement[]
                 {
                     PhoneIpBox, PortBox, AdapterCombo, DnsCombo, CustomDohBox, MtuBox, TunStackCombo,
                     DataSaverCheck, BlockAdsCheck, BypassLanCheck, BlockQuicCheck, SplitTunnelModeCombo,
                     BypassAppsBox, PickAppsBtn, PresetDiscordBtn, PresetBrowsersBtn, AdbPathBox,
                     Ipv6Check, PasteSetupBtn, SaveSettingsBtn, GamingPresetBtn, ResetNetworkBtn, DiscardSettingsBtn
                 })
        {
            ctrl.IsEnabled = allowEdit;
        }

        bool savedPending = _active && !string.IsNullOrEmpty(_appliedFingerprint)
                            && _appliedFingerprint != _settings.ConnectionFingerprint();
        SettingsNoticeText.Text = savedPending
            ? T("Saved changes are pending. Reconnect to apply them.", "Kaydedilen değişiklikler bekliyor. Uygulamak için yeniden bağlanın.")
            : T("Save stages changes for the next connection. Settings lock while connecting.", "Kaydet, değişiklikleri sonraki bağlantı için hazırlar. Bağlanırken ayarlar kilitlenir.");
        ApplyReconnectBtn.Content = T("Apply & Reconnect now", "Şimdi uygula ve yeniden bağlan");
        ApplyReconnectBtn.Visibility = savedPending ? Visibility.Visible : Visibility.Collapsed;
        ApplyReconnectBtn.IsEnabled = savedPending && !_connectionOpInFlight;

        if (!string.IsNullOrEmpty(_latestVersionFound))
        {
            UpdateBannerBtn.Content = T($"Update v{_latestVersionFound}", $"Güncelle v{_latestVersionFound}");
            UpdateBannerBtn.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateBannerBtn.Visibility = Visibility.Collapsed;
        }

        if (!_active && !_pending && !string.IsNullOrEmpty(_linkReadyEn))
        {
            LinkReadinessText.Text = T(_linkReadyEn, _linkReadyTr);
            LinkReadinessText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(_linkReadyHighlight ? "#22C55E" : "#31BDE6")!;
            LinkReadinessText.Visibility = Visibility.Visible;
        }
        else
        {
            LinkReadinessText.Visibility = Visibility.Collapsed;
        }

        ServiceStatusText.Text = _serviceAvailable
            ? T("Background service is running — Connect/Disconnect works without UAC prompts.", "Arka plan hizmeti çalışıyor — Bağlan/Bağlantıyı kes yönetici istemi olmadan çalışır.")
            : T("Not installed (portable UAC mode). Install once to eliminate repeated Windows administrator prompts.", "Kurulu değil (taşınabilir yönetici modu). Tekrarlanan Windows yönetici istemlerini kaldırmak için bir kez kurun.");
        InstallServiceBtn.IsEnabled = !_serviceAvailable && !_serviceOpInFlight;
        UninstallServiceBtn.IsEnabled = _serviceAvailable && !_serviceOpInFlight;

        HealthText.Text = _healthCode switch
        {
            "PASS" => _healthLatencyMs >= 0
                ? T(
                    $"Network Doctor ({_healthAt}): HTTPS avg {_healthLatencyMs} ms (jitter {_healthJitterMs} ms) • {_healthUdpSummary}",
                    $"Ağ Doktoru ({_healthAt}): HTTPS ort. {_healthLatencyMs} ms (jitter {_healthJitterMs} ms) • {_healthUdpSummary}")
                : T($"HTTPS check passed at {_healthAt}. This verifies one endpoint, not every app.", $"HTTPS kontrolü {_healthAt} saatinde başarılı oldu. Bu, her uygulamayı değil, tek uç noktayı doğrular."),
            "FAIL" => T("Network Doctor failed. Confirm mobile data; try Smart Auto-Bypass or OOB on the phone, then retry.", "Ağ Doktoru başarısız. Mobil veriyi doğrulayın; telefonda Akıllı Otomatik Engel Aşma veya OOB deneyip tekrar deneyin."),
            "CHECKING" => simple
                ? T("Testing your internet connection…", "İnternet bağlantınız test ediliyor…")
                : T("Running Network Doctor (3x HTTPS latency + jitter + STUN UDP check)…", "Ağ Doktoru çalışıyor (3x HTTPS gecikme + jitter + STUN UDP testi)…"),
            _ => simple
                ? T("Click Test internet while connected to confirm your connection works.", "Bağlıyken bağlantınızın çalıştığını doğrulamak için İnterneti test et'e tıklayın.")
                : T("Run Network Doctor while connected to verify HTTPS latency, jitter, and UDP voice/gaming reachability.", "HTTPS gecikmesi, jitter ve UDP ses/oyun erişimini doğrulamak için bağlıyken Ağ Doktoru'nu çalıştırın.")
        };

        string diag = $"FCarriers v{_versionString} by mazejk (Native C# WPF)\r\n" +
                      T("Mode: ", "Mod: ") + $"{_settings.ConnectionMode} ({_settings.RoutingMode}, stack={_settings.TunStack}, split={_settings.SplitTunnelMode})\r\n" +
                      T("Background service: ", "Arka plan hizmeti: ") + (_serviceAvailable ? "Running" : "Portable UAC") + "\r\n" +
                      T("Engine running: ", "Motor çalışıyor: ") + _active + "\r\n" +
                      T("DNS preset: ", "DNS ön ayarı: ") + $"{_settings.DnsPreset} (MTU={_settings.Mtu}, DataSaver={_settings.DataSaver}, BlockAds={_settings.BlockAds}, LAN bypass={_settings.BypassLan}, Block QUIC={_settings.BlockQuic})\r\n" +
                      T("Bypassed apps: ", "Tünel dışı uygulamalar: ") + (string.IsNullOrEmpty(_settings.BypassApps) ? "none" : _settings.BypassApps) + "\r\n" +
                      T("Internet check: ", "İnternet kontrolü: ") + _healthCode + "\r\n" +
                      T("Last error code: ", "Son hata kodu: ") + _lastError + "\r\n" +
                      T("Pending saved settings: ", "Bekleyen kayıtlı ayarlar: ") + savedPending + "\r\n" +
                      T("Carrier accounting: unverified", "Operatör kota hesaplaması: doğrulanmadı") + "\r\n" +
                      _healthReason;
        if (_loadWarning)
        {
            diag += "\r\nSETTINGS_LOAD: " + T("Saved settings could not be read; defaults loaded.", "Kayıtlı ayarlar okunamadı; varsayılanlar yüklendi.");
        }
        if (diag != _lastDiagText)
        {
            DiagBox.Text = diag;
            _lastDiagText = diag;
        }

        string trayLabel = _active
            ? (string.IsNullOrEmpty(sessionTotal) ? T("Routing ready", "Yönlendirme hazır") : $"{T("Routing ready", "Yönlendirme hazır")} ({sessionTotal})")
            : _pending
                ? T("Connecting…", "Bağlanıyor…")
                : T("Disconnected", "Bağlantı kesildi");
        if (!_active)
        {
            _lastTraySummary = trayLabel;
        }
        else if (_proxyModeActive)
        {
            _lastTraySummary = T($"Proxy active ({_proxyModeHost}:8080)", $"Proxy etkin ({_proxyModeHost}:8080)");
        }
        else if (string.IsNullOrEmpty(_lastTraySummary))
        {
            _lastTraySummary = trayLabel;
        }
        if (_trayPopup != null)
        {
            _trayPopup.StatusText.Text = _lastTraySummary;
        }
        string fullTray = $"FCarriers - {trayLabel}";
        _trayIcon.Text = fullTray.Length > 63 ? fullTray[..63] : fullTray;
    }

    private async Task RunSilentStartupUpdateCheckAsync()
    {
        var cts = new CancellationTokenSource();
        _silentUpdateCts = cts;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(8), cts.Token);
            var result = await UpdateChecker.CheckLatestAsync(_versionString, ct: cts.Token);
            if (!cts.IsCancellationRequested && result.Success && result.UpdateAvailable)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_closingInProgress) return;
                    _latestReleaseUrl = result.ReleaseUrl;
                    _latestInstallerUrl = result.InstallerDownloadUrl;
                    _latestVersionFound = result.LatestVersion;
                    UpdateStatusText.Text = T(
                        $"New version available: v{result.LatestVersion} (current: {_versionString})",
                        $"Yeni sürüm mevcut: v{result.LatestVersion} (mevcut: {_versionString})");
                    if (!string.IsNullOrEmpty(_latestInstallerUrl))
                    {
                        InstallUpdateBtn.Visibility = Visibility.Visible;
                    }
                    OpenReleaseBtn.Visibility = Visibility.Visible;
                    UpdateUiState();
                });
            }
        }
        catch { }
        finally
        {
            if (ReferenceEquals(_silentUpdateCts, cts)) _silentUpdateCts = null;
            cts.Dispose();
        }
    }

    private void RefreshLinkReadinessAsync()
    {
        // Never poll hardware or WLAN APIs while hidden/minimized in tray or viewing another page
        // (eliminates continuous Windows 11 24H2 taskbar Location icon activity).
        if (!IsVisible || WindowState == WindowState.Minimized || _pageIndex != 0) return;

        string mode = _settings.ConnectionMode;
        if (mode == "wifi")
        {
            // Event-driven for Wi-Fi: only probe once on window open/restore/network change, never on a 3s loop.
            if (_linkProbeBusy || Interlocked.Exchange(ref _networkChangedForReadiness, 0) == 0) return;
        }
        else
        {
            _linkProbeTick++;
            if (_linkProbeBusy || (_linkProbeTick > 1 && _linkProbeTick % 3 != 0)) return;
        }
        _linkProbeBusy = true;
        string targetSsid = _settings.Ssid;
        string ifaceAlias = _settings.InterfaceAlias;
        string adbPref = _settings.AdbPath;
        _ = Task.Run(async () =>
        {
            string en = "";
            string tr = "";
            bool ready = false;
            try
            {
                if (mode == "usb_rndis")
                {
                    var cand = UsbNetworkNative.FindActiveUsbRndisAdapter();
                    if (cand != null)
                    {
                        en = $"✓ USB Direct cable ready ({cand.PhoneGatewayIpv4})";
                        tr = $"✓ USB Doğrudan kablo hazır ({cand.PhoneGatewayIpv4})";
                        ready = true;
                    }
                }
                else if (mode == "usb")
                {
                    string? adb = AdbHelper.ResolveExecutable(adbPref, AppContext.BaseDirectory);
                    if (!string.IsNullOrEmpty(adb))
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                        if (await AdbHelper.IsDeviceReadyAsync(adb, cts.Token).ConfigureAwait(false))
                        {
                            en = "✓ USB ADB phone detected and ready";
                            tr = "✓ USB ADB telefon algılandı ve hazır";
                            ready = true;
                        }
                    }
                }
                else
                {
                    // Avoid calling WlanGetAvailableNetworkList automatically (triggers Windows Location icon).
                    // Only check the currently connected SSID when a Wi-Fi adapter is up; Detect Wi-Fi / Connect scan on demand.
                    if (WlanNative.HasAnyWifiAdapterUpNoLocation())
                    {
                        var ifaces = WlanNative.GetWifiInterfaces();
                        var exact = !string.IsNullOrWhiteSpace(targetSsid)
                            ? ifaces.FirstOrDefault(w => w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal))
                            : null;
                        if (exact != null)
                        {
                            en = $"✓ Connected to phone Wi-Fi ({exact.Ssid}) — ready to Connect";
                            tr = $"✓ Telefon Wi-Fi ağına bağlı ({exact.Ssid}) — Bağlanmaya hazır";
                            ready = true;
                        }
                        else
                        {
                            var otherHotspot = ifaces.FirstOrDefault(w =>
                                w.IsConnected && (w.Ssid.StartsWith("DIRECT-FC-", StringComparison.Ordinal)
                                                  || w.Ssid.StartsWith("DIRECT-AL-", StringComparison.Ordinal)
                                                  || w.Ssid.StartsWith("DIRECT-SW-", StringComparison.Ordinal)));
                            if (otherHotspot != null)
                            {
                                en = $"Phone hotspot detected ({otherHotspot.Ssid}) — click Detect Wi-Fi to use it";
                                tr = $"Telefon erişim noktası algılandı ({otherHotspot.Ssid}) — kullanmak için Wi-Fi algıla'ya tıklayın";
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(en) && UsbNetworkNative.FindActiveUsbRndisAdapter() != null)
                    {
                        en = "USB Tethering cable detected — switch to USB Cable for max speed";
                        tr = "USB İnternet Paylaşımı kablosu algılandı — en yüksek hız için USB Kablo'ya geçebilirsiniz";
                    }
                }
            }
            catch { }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    _linkProbeBusy = false;
                    if (!_active && !_pending && !_closingInProgress)
                    {
                        _linkReadyEn = en;
                        _linkReadyTr = tr;
                        _linkReadyHighlight = ready;
                        UpdateUiState();
                    }
                });
            }
        });
    }

    private void SaveCurrentSettings()
    {
        try
        {
            SettingsStore.Save(_settingsPath, _settings);
        }
        catch (Exception ex)
        {
            ValidationText.Text = T(
                $"Could not save settings ({ex.GetType().Name}).",
                $"Ayarlar kaydedilemedi ({ex.GetType().Name}).");
        }
    }

    public void HandleSessionEnding()
    {
        _exitRequested = true;
        _closingInProgress = true;
        _pollTimer.Stop();
        CancelHealthCheck();
        CancelProxyStart();
        CancelUpdateDownload();
        try { _silentUpdateCts?.Cancel(); _silentUpdateCts?.Dispose(); } catch { }
        _silentUpdateCts = null;
        FlushSessionHistoryIfActive();
        if (!_smokeTest)
        {
            try { WindowsProxyManager.RestoreIfNeeded(_runtimeDir); } catch { }
            if ((_active || _pending) && !_proxyModeActive)
            {
                try { File.WriteAllText(Path.Combine(_runtimeDir, "native-stop-request"), "stop"); } catch { }
            }
        }
    }

    private void CancelProxyStart()
    {
        try { _proxyStartCts?.Cancel(); } catch { }
        try { _proxyStartCts?.Dispose(); } catch { }
        _proxyStartCts = null;
    }

    private void CancelUpdateDownload()
    {
        try { _updateDownloadCts?.Cancel(); } catch { }
        try { _updateDownloadCts?.Dispose(); } catch { }
        _updateDownloadCts = null;
    }

    private void FlushSessionHistoryIfActive()
    {
        if (_smokeTest || !_wasActiveForHistory) return;
        _wasActiveForHistory = false;
        DateTime ended = DateTime.UtcNow;
        long durSec = Math.Max(0, (long)(ended - _trackedSessionStartUtc).TotalSeconds);
        if (durSec >= 3 || _trackedSessionBytes > 0)
        {
            try
            {
                SessionHistoryStore.Record(_historyPath, new SessionHistoryEntry
                {
                    StartedUtc = _trackedSessionStartUtc,
                    EndedUtc = ended,
                    DurationSeconds = durSec,
                    Mode = _trackedSessionMode,
                    TotalBytes = _trackedSessionBytes
                });
                RefreshHistoryUi();
            }
            catch { }
        }
    }

    private async Task<bool> StartConnectionAsync(bool autoInitiated = false, bool skipInitialWifiJoin = false)
    {
        if (_connectionOpInFlight || _closingInProgress) return false;

        if (_settings.ConnectionMode == "wifi")
        {
            string ssid = autoInitiated ? _settings.Ssid.Trim() : SsidBox.Text.Trim();
            if (!SettingsStore.IsValidSsid(ssid))
            {
                _lastError = "SSID_INVALID";
                ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "SSID_INVALID");
                UpdateUiState();
                return false;
            }
            _settings.Ssid = ssid;
        }
        if (_settings.RoutingMode != "proxy"
            && string.Equals(_settings.SplitTunnelMode, "include", StringComparison.OrdinalIgnoreCase)
            && SettingsStore.ParseAndValidateBypassApps(_settings.BypassApps).Length == 0)
        {
            _lastError = "";
            ValidationText.Text = T(
                "Include-only split tunnel requires at least one app in Settings -> Bypassed apps.",
                "Yalnızca seçili uygulamalar modu için Ayarlar -> Tünel dışı uygulamalar alanına en az bir uygulama ekleyin.");
            UpdateUiState();
            return false;
        }

        if (!autoInitiated) _manualDisconnectLatch = false;
        SaveCurrentSettings();
        _lastError = "";
        ValidationText.Text = "";

        _connectionOpInFlight = true;
        UpdateUiState();
        try
        {
            if (_settings.RoutingMode == "proxy")
            {
                return await StartProxyModeAsync(skipInitialWifiJoin);
            }

            if (_settings.ConnectionMode == "wifi" && !_smokeTest)
            {
                _lastWaitWifiJoinUtc = DateTime.UtcNow;
                string wifiSsid = _settings.Ssid;
                if (skipInitialWifiJoin)
                {
                    ValidationText.Text = T(
                        $"Saved & joining {wifiSsid} — connecting FCarriers…",
                        $"{wifiSsid} kaydedildi ve katılınıyor — FCarriers bağlanıyor…");
                }
                else
                {
                    string wifiAlias = _settings.InterfaceAlias;
                    var (joinOk, joinDetail) = await Task.Run(() =>
                        WlanNative.ConnectToSavedProfile(wifiSsid, wifiAlias, skipIfConnecting: true));
                    if (!joinOk && joinDetail == "NO_SAVED_PROFILE" && !autoInitiated)
                    {
                        ValidationText.Text = T(
                            $"No saved Windows Wi-Fi profile for {wifiSsid}. Click Join Wi-Fi… once to save the password for auto-join, or connect in Windows Wi-Fi.",
                            $"{wifiSsid} için kayıtlı Windows Wi-Fi profili yok. Otomatik katılım için parolayı bir kez Wi-Fi'a katıl… ile kaydedin veya Windows Wi-Fi'dan bağlanın.");
                    }
                    else if (joinOk && joinDetail != "ALREADY_CONNECTED")
                    {
                        ValidationText.Text = T(
                            $"Auto-joining Windows Wi-Fi ({wifiSsid})…",
                            $"Windows Wi-Fi ağına otomatik katılınıyor ({wifiSsid})…");
                    }
                }
            }

            var startSettings = _settings.Clone();
            if (startSettings.ConnectionMode == "usb" && string.IsNullOrWhiteSpace(startSettings.AdbPath))
            {
                // Resolve adb.exe in the signed-in user session before handing off to LocalSystem service.
                string? resolvedAdb = AdbHelper.ResolveExecutable("", AppContext.BaseDirectory);
                if (!string.IsNullOrEmpty(resolvedAdb))
                {
                    startSettings.AdbPath = resolvedAdb;
                }
            }

            if (_serviceAvailable)
            {
                var reply = await PipeClient.SendAsync(new PipeCommand { Action = "start", Settings = startSettings }, timeoutMs: 2500);
                if (reply is { Ok: true })
                {
                    _pending = true;
                    return true;
                }
                if (reply is { Ok: false })
                {
                    // Service answered and rejected the start request — do NOT silently fall through to UAC worker.
                    _lastError = !string.IsNullOrWhiteSpace(reply.Status?.Code) ? reply.Status.Code : "START_DENIED";
                    ValidationText.Text = !string.IsNullOrWhiteSpace(reply.Error)
                        ? reply.Error
                        : Strings.RecoveryMessage(_settings.Language, _lastError);
                    return false;
                }
                _serviceAvailable = false;
            }

            // Portable UAC fallback: spawn FCarriers.Service.exe --worker <settingsPath> elevated
            string serviceExe = Path.Combine(AppContext.BaseDirectory, "FCarriers.Service.exe");
            if (!File.Exists(serviceExe))
            {
                _lastError = "START_DENIED";
                ValidationText.Text = T("FCarriers.Service.exe was not found next to FCarriers.exe.", "FCarriers.exe yanında FCarriers.Service.exe bulunamadı.");
                return false;
            }
            try
            {
                DisposePortableWorker();
                string stopFile = Path.Combine(_runtimeDir, "native-stop-request");
                if (File.Exists(stopFile)) File.Delete(stopFile);
                DeletePortableSessionFile();
                var psi = new ProcessStartInfo(serviceExe, $"--worker \"{_settingsPath}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                _portableWorker = Process.Start(psi);
                if (_portableWorker == null)
                {
                    _lastError = "START_DENIED";
                    ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "START_DENIED");
                    return false;
                }
                _pending = true;
                return true;
            }
            catch
            {
                _lastError = "START_DENIED";
                ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "START_DENIED");
                return false;
            }
        }
        finally
        {
            _connectionOpInFlight = false;
            UpdateUiState();
        }
    }

    private async Task<bool> StartProxyModeAsync(bool skipInitialWifiJoin = false)
    {
        CancelProxyStart();
        var startCts = new CancellationTokenSource();
        _proxyStartCts = startCts;
        var ct = startCts.Token;

        string mode = _settings.ConnectionMode;
        string ssid = _settings.Ssid;
        bool isUsbAdb = mode == "usb";
        bool isUsbRndis = mode == "usb_rndis";
        _pending = true;
        UpdateUiState();
        try
        {
            string targetHost = "";
            bool reachable = false;
            if (isUsbAdb)
            {
                string? adb = AdbHelper.ResolveExecutable(_settings.AdbPath, AppContext.BaseDirectory);
                if (adb == null)
                {
                    _lastError = "ADB_MISSING";
                    _pending = false;
                    return false;
                }
                using var adbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                adbCts.CancelAfter(TimeSpan.FromSeconds(5));
                if (!await AdbHelper.IsDeviceReadyAsync(adb, adbCts.Token))
                {
                    _lastError = "USB_NO_DEVICE";
                    _pending = false;
                    return false;
                }
                var (exit, _) = await AdbHelper.RunAsync(adb, "forward tcp:8080 tcp:8080", adbCts.Token);
                if (exit != 0)
                {
                    _lastError = "USB_NO_DEVICE";
                    _pending = false;
                    return false;
                }
                _proxyModeAdbPath = adb;
                targetHost = "127.0.0.1";
                reachable = await WindowsProxyManager.ProbeHttpProxyAsync(targetHost, 8080, ct);
            }
            else if (isUsbRndis)
            {
                var candidates = UsbNetworkNative.FindCandidateUsbRndisAdapters();
                if (candidates.Count == 0)
                {
                    _lastError = "USB_RNDIS_MISSING";
                    _pending = false;
                    return false;
                }
                foreach (var cand in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await WindowsProxyManager.ProbeHttpProxyAsync(cand.PhoneGatewayIpv4, 8080, ct))
                    {
                        _proxyModeRndisAdapter = cand.AdapterName;
                        targetHost = cand.PhoneGatewayIpv4;
                        reachable = true;
                        break;
                    }
                }
            }
            else
            {
                string ifaceAlias = _settings.InterfaceAlias;
                static WifiInterfaceStatus? FindWifi(string targetSsid, string alias)
                {
                    var list = WlanNative.GetWifiInterfaces();
                    if (!string.IsNullOrWhiteSpace(alias) && !alias.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                    {
                        var exact = list.FirstOrDefault(w =>
                            w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal)
                            && w.AdapterName.Equals(alias, StringComparison.OrdinalIgnoreCase));
                        if (exact != null) return exact;
                    }
                    return list.FirstOrDefault(w => w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal));
                }

                var matched = await Task.Run(() => FindWifi(ssid, ifaceAlias), ct);
                if (matched == null)
                {
                    if (!skipInitialWifiJoin)
                    {
                        var (joinOk, joinDetail) = await Task.Run(() =>
                            WlanNative.ConnectToSavedProfile(ssid, ifaceAlias, skipIfConnecting: true), ct);
                        if (!joinOk && joinDetail == "NO_SAVED_PROFILE")
                        {
                            _lastError = "WIFI_TIMEOUT";
                            ValidationText.Text = T(
                                $"No saved Windows Wi-Fi profile for {ssid}. Click Join Wi-Fi… once to save the password for auto-join.",
                                $"{ssid} için kayıtlı Windows Wi-Fi profili yok. Otomatik katılım için parolayı bir kez Wi-Fi'a katıl… ile kaydedin.");
                            _pending = false;
                            return false;
                        }
                    }
                    ValidationText.Text = T(
                        $"Auto-joining Windows Wi-Fi ({ssid})…",
                        $"Windows Wi-Fi ağına otomatik katılınıyor ({ssid})…");
                    DateTime wifiDeadline = DateTime.UtcNow.AddSeconds(12);
                    while (matched == null && DateTime.UtcNow < wifiDeadline)
                    {
                        await Task.Delay(400, ct);
                        matched = await Task.Run(() => FindWifi(ssid, ifaceAlias), ct);
                    }
                }
                if (matched == null)
                {
                    _lastError = "WIFI_TIMEOUT";
                    _pending = false;
                    return false;
                }
                _proxyModeAdapterGuid = matched.InterfaceGuid;
                targetHost = _settings.PhoneAddress.Trim();
                DateTime probeDeadline = DateTime.UtcNow.AddSeconds(4);
                while (!reachable)
                {
                    ct.ThrowIfCancellationRequested();
                    reachable = await WindowsProxyManager.ProbeHttpProxyAsync(targetHost, 8080, ct);
                    if (reachable || DateTime.UtcNow >= probeDeadline) break;
                    await Task.Delay(350, ct);
                }
            }

            ct.ThrowIfCancellationRequested();
            if (!reachable)
            {
                await CleanupProxyAdbForwardAsync();
                _proxyModeRndisAdapter = null;
                _lastError = "HTTP_PROXY_UNREACHABLE";
                _pending = false;
                return false;
            }

            WindowsProxyManager.Enable(_runtimeDir, targetHost, 8080, _settings.BypassLan);
            _proxyModeHost = targetHost;
            _proxySessionConnectionMode = mode;
            _proxySessionSsid = ssid;
            _proxyModeActive = true;
            _proxyDisconnectStreak = 0;
            _startedUtc = DateTime.UtcNow;
            _active = true;
            _pending = false;
            return true;
        }
        catch (OperationCanceledException)
        {
            await CleanupProxyAdbForwardAsync();
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
            _proxyModeActive = false;
            _proxyModeRndisAdapter = null;
            _active = false;
            _pending = false;
            return false;
        }
        catch
        {
            await CleanupProxyAdbForwardAsync();
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
            _proxyModeActive = false;
            _proxyModeRndisAdapter = null;
            _active = false;
            _pending = false;
            _lastError = "HTTP_PROXY_UNREACHABLE";
            return false;
        }
        finally
        {
            if (ReferenceEquals(_proxyStartCts, startCts))
            {
                _proxyStartCts = null;
            }
            startCts.Dispose();
        }
    }

    private async Task CleanupProxyAdbForwardAsync()
    {
        if (string.IsNullOrEmpty(_proxyModeAdbPath)) return;
        string adb = _proxyModeAdbPath;
        _proxyModeAdbPath = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await AdbHelper.RunAsync(adb, "forward --remove tcp:8080", cts.Token);
        }
        catch { }
    }

    private async Task MonitorProxyModeLinkAsync()
    {
        if (!_proxyModeActive) return;
        if (_proxySessionConnectionMode == "usb")
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            bool ready = _proxyModeAdbPath != null && await AdbHelper.IsDeviceReadyAsync(_proxyModeAdbPath, cts.Token);
            if (!ready)
            {
                _proxyDisconnectStreak++;
                if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
            }
            else _proxyDisconnectStreak = 0;
        }
        else if (_proxySessionConnectionMode == "usb_rndis")
        {
            bool up = !string.IsNullOrEmpty(_proxyModeRndisAdapter)
                      && UsbNetworkNative.IsAdapterStillUp(_proxyModeRndisAdapter, _proxyModeHost);
            if (!up)
            {
                _proxyDisconnectStreak++;
                if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
            }
            else _proxyDisconnectStreak = 0;
        }
        else
        {
            if (!WlanNative.IsWifiAdapterUpNoLocation(_proxyModeAdapterGuid))
            {
                _proxyDisconnectStreak++;
                if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
                return;
            }
            if (Interlocked.Exchange(ref _networkChangedForProxy, 0) != 0)
            {
                var ifaces = WlanNative.GetWifiInterfaces();
                var match = _proxyModeAdapterGuid != Guid.Empty
                    ? ifaces.FirstOrDefault(w => w.InterfaceGuid == _proxyModeAdapterGuid)
                    : ifaces.FirstOrDefault(w => w.IsConnected);
                if (match is { IsConnected: true } && !string.Equals(match.Ssid, _proxySessionSsid, StringComparison.Ordinal))
                {
                    await StopProxyModeAsync();
                    return;
                }
                if (match is not { IsConnected: true })
                {
                    _proxyDisconnectStreak++;
                    if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
                    return;
                }
            }
            _proxyDisconnectStreak = 0;
        }
    }

    private async Task StopProxyModeAsync()
    {
        _proxyModeActive = false;
        _active = false;
        _proxyModeRndisAdapter = null;
        _proxyModeAdapterGuid = Guid.Empty;
        TelemetryText.Visibility = Visibility.Collapsed;
        SparklineBorder.Visibility = Visibility.Collapsed;
        FlushSessionHistoryIfActive();
        WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        await CleanupProxyAdbForwardAsync();
    }

    private async Task StopConnectionAsync(bool userInitiated = true, bool preserveLastError = false)
    {
        if (userInitiated) _manualDisconnectLatch = true;
        CancelProxyStart();
        CancelHealthCheck();
        if (_connectionOpInFlight) return;

        _connectionOpInFlight = true;
        _pending = false;
        _healthCode = "UNKNOWN";
        _healthLatencyMs = -1;
        if (!preserveLastError) _lastError = "";
        UpdateUiState();
        try
        {
            if (_proxyModeActive)
            {
                await StopProxyModeAsync();
                return;
            }
            if (_serviceAvailable)
            {
                await PipeClient.SendAsync(new PipeCommand { Action = "stop" }, timeoutMs: 8000);
            }
            else
            {
                // Also try the service pipe in case AkisLinkService was briefly unavailable on the last poll.
                try { await PipeClient.SendAsync(new PipeCommand { Action = "stop" }, timeoutMs: 1500); } catch { }
                try
                {
                    File.WriteAllText(Path.Combine(_runtimeDir, "native-stop-request"), "stop");
                }
                catch { }
                if (_portableWorker != null && !_portableWorker.HasExited)
                {
                    try
                    {
                        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                        await _portableWorker.WaitForExitAsync(waitCts.Token);
                    }
                    catch { }
                }
                DisposePortableWorker();
                CleanupStalePortableSessionFile();
            }
            _active = false;
            TelemetryText.Visibility = Visibility.Collapsed;
            SparklineBorder.Visibility = Visibility.Collapsed;
            FlushSessionHistoryIfActive();
        }
        finally
        {
            _connectionOpInFlight = false;
            if (!_pollInFlight && !_closingInProgress)
            {
                await PollTickAsync();
            }
            else
            {
                UpdateUiState();
            }
        }
    }

    private async Task RunServiceInstallerAsync(string flag)
    {
        if (_serviceOpInFlight) return;
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "FCarriers.Service.exe");
        if (!File.Exists(serviceExe))
        {
            ValidationText.Text = T("FCarriers.Service.exe not found.", "FCarriers.Service.exe bulunamadı.");
            return;
        }
        _serviceOpInFlight = true;
        UpdateUiState();
        try
        {
            var psi = new ProcessStartInfo(serviceExe, flag)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                ValidationText.Text = T("Service command could not start.", "Hizmet komutu başlatılamadı.");
                return;
            }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
                ValidationText.Text = proc.ExitCode == 0
                    ? T("Service updated successfully.", "Hizmet başarıyla güncellendi.")
                    : T("Service command did not complete. Check administrator permission.", "Hizmet komutu tamamlanamadı. Yönetici iznini kontrol edin.");
            }
            catch (OperationCanceledException)
            {
                ValidationText.Text = T("Service command is taking longer than expected. Check Windows Services.", "Hizmet komutu beklenenden uzun sürüyor. Windows Hizmetleri'ni kontrol edin.");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            ValidationText.Text = T("Administrator permission was declined.", "Yönetici izni reddedildi.");
        }
        catch (Exception ex)
        {
            ValidationText.Text = T($"Service command failed ({ex.Message}).", $"Hizmet komutu başarısız ({ex.Message}).");
        }
        finally
        {
            _serviceOpInFlight = false;
            await PollTickAsync();
            UpdateUiState();
        }
    }

    private void SyncTrayPopupText()
    {
        if (_trayPopup == null) return;
        _trayPopup.StatusText.Text = string.IsNullOrEmpty(_lastTraySummary)
            ? (_active ? T("Routing ready", "Yönlendirme hazır") : _pending ? T("Connecting…", "Bağlanıyor…") : T("Disconnected", "Bağlantı kesildi"))
            : _lastTraySummary;
        _trayPopup.OpenButton.Content = T("Open FCarriers", "FCarriers'i aç");
        _trayPopup.QuitButton.Content = T("Quit and stop routing", "Çık ve yönlendirmeyi durdur");
        _trayPopup.ActionButton.Content = _active
            ? T("Disconnect", "Bağlantıyı kes")
            : _pending
                ? T("Cancel connection", "Bağlantıyı iptal et")
                : T("Connect", "Bağlan");
        _trayPopup.ActionButton.IsEnabled = !_connectionOpInFlight;
    }

    private void OnWindowsNetworkChanged(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _networkChangedForProxy, 1);
        Interlocked.Exchange(ref _networkChangedForReadiness, 1);
        Interlocked.Exchange(ref _networkChangedForAutoConnect, 1);
    }

    private void OnWindowsNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        Interlocked.Exchange(ref _networkChangedForProxy, 1);
        Interlocked.Exchange(ref _networkChangedForReadiness, 1);
        Interlocked.Exchange(ref _networkChangedForAutoConnect, 1);
    }

    private void RestoreWindow()
    {
        _trayPopup?.Hide();
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Interlocked.Exchange(ref _networkChangedForReadiness, 1);
    }

    private void ShowTrayPopup()
    {
        if (_modalDialogOpen || _closingInProgress) return;
        if (_trayPopup == null)
        {
            _trayPopup = new TrayPopupWindow(
                Resources,
                onOpen: RestoreWindow,
                onAction: async () =>
                {
                    _trayPopup?.Hide();
                    if (_active || _pending) await StopConnectionAsync();
                    else { RestoreWindow(); await StartConnectionAsync(); }
                },
                onQuit: async () =>
                {
                    _trayPopup?.Hide();
                    if (_active || _pending) await StopConnectionAsync();
                    _exitRequested = true;
                    Close();
                });
        }
        SyncTrayPopupText();
        _trayPopup.Show();
        _trayPopup.UpdateLayout();
        var src = PresentationSource.FromVisual(_trayPopup);
        if (src?.CompositionTarget != null)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var screen = Screen.FromPoint(cursor).WorkingArea;
            var pt = src.CompositionTarget.TransformFromDevice.Transform(new System.Windows.Point(cursor.X, cursor.Y));
            var bottom = src.CompositionTarget.TransformFromDevice.Transform(new System.Windows.Point(screen.Right, screen.Bottom));
            var top = src.CompositionTarget.TransformFromDevice.Transform(new System.Windows.Point(screen.Left, screen.Top));
            _trayPopup.Left = Math.Max(top.X, Math.Min(pt.X - 280, bottom.X - 310));
            _trayPopup.Top = Math.Max(top.Y, Math.Min(pt.Y - _trayPopup.ActualHeight, bottom.Y - _trayPopup.ActualHeight - 10));
        }
        _trayPopup.Activate();
    }

    // --- Event Handlers ---
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is TextBlock or Border or System.Windows.Controls.Image)
        {
            try { DragMove(); } catch (InvalidOperationException) { }
        }
    }
    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int idx)) ShowPage(idx);
    }
    private void EnglishButton_Click(object sender, RoutedEventArgs e) { _settings.Language = "en"; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void TurkishButton_Click(object sender, RoutedEventArgs e) { _settings.Language = "tr"; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void ModeToggleBtn_Click(object sender, RoutedEventArgs e) { _settings.SimpleMode = !_settings.SimpleMode; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void UpdateBannerBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(1);
        UpdateStatusText.BringIntoView();
    }
    private async void ApplyReconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionOpInFlight || !_active) return;
        await StopConnectionAsync(userInitiated: false);
        await Task.Delay(350);
        ShowPage(0);
        await StartConnectionAsync();
    }
    private void SimpleModeBtn_Click(object sender, RoutedEventArgs e) { _settings.SimpleMode = true; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void AdvancedModeBtn_Click(object sender, RoutedEventArgs e) { _settings.SimpleMode = false; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void RunWizardBtn_Click(object sender, RoutedEventArgs e) => RunSetupWizard();

    private void ResetAppearanceBtn_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.ResetAppearanceDefaults(_settings);
        if (!_smokeTest) StartupManager.SetEnabled(false, "");
        SaveCurrentSettings();
        PopulateControlsFromSettings();
        RefreshLanguageAndTheme();
        ValidationText.Text = T("Appearance & behavior restored to defaults.", "Görünüm ve davranış varsayılana döndürüldü.");
    }

    private void ResetRoutingBtn_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.ResetRoutingDefaults(_settings);
        SaveCurrentSettings();
        PopulateControlsFromSettings();
        RefreshLanguageAndTheme();
        ValidationText.Text = T("Routing mode restored to default (Full Device TUN).", "Yönlendirme modu varsayılana döndürüldü (Tüm Cihaz TUN).");
    }

    private void ResetLimitsBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.SessionDataLimitGb = 0;
        _settings.AutoDisconnectOnLimit = false;
        _dataLimitWarned = false;
        SaveCurrentSettings();
        PopulateControlsFromSettings();
        RefreshDataLimitChoices();
        ValidationText.Text = T("Data limit restored to default (Off).", "Veri sınırı varsayılana döndürüldü (Kapalı).");
    }

    private void ResetNetworkBtn_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.ResetNetworkDefaults(_settings);
        SaveCurrentSettings();
        PopulateControlsFromSettings();
        RefreshDnsChoices(preserveDraft: false);
        RefreshTunAndSplitChoices(preserveDraft: false);
        UpdateUiState();
        ValidationText.Text = T("Advanced network settings restored to defaults (Data Saver OFF).", "Gelişmiş ağ ayarları varsayılana döndürüldü (Veri Tasarrufu KAPALI).");
    }

    private async void FactoryResetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!FactoryResetBtn.IsEnabled) return;
        MessageBoxResult confirm;
        _modalDialogOpen = true;
        try
        {
            confirm = System.Windows.MessageBox.Show(
                this,
                T("This will reset ALL FCarriers settings to factory defaults, delete saved profiles and local session history, and disconnect any active session.\n\nAre you sure?",
                  "Bu işlem TÜM FCarriers ayarlarını fabrika varsayılanlarına döndürecek, kayıtlı profilleri ve oturum geçmişini silecek ve etkin bağlantıyı kesecektir.\n\nEmin misiniz?"),
                T("Confirm full reset", "Tam sıfırlamayı onayla"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
        }
        finally
        {
            _modalDialogOpen = false;
        }
        if (confirm != MessageBoxResult.Yes) return;

        FactoryResetBtn.IsEnabled = false;
        try
        {
            if (_active || _pending) await StopConnectionAsync();
            if (!_smokeTest) StartupManager.SetEnabled(false, "");
            ProfileStore.ClearAll(_profilesPath);
            SessionHistoryStore.Clear(_historyPath);
            string keepLang = _settings.Language;
            _settings = SettingsStore.CreateDefaults();
            _settings.Language = keepLang;
            _settings.SetupCompleted = false;
            SaveCurrentSettings();
            PopulateControlsFromSettings();
            RefreshDnsChoices(preserveDraft: false);
            RefreshTunAndSplitChoices(preserveDraft: false);
            RefreshLanguageAndTheme();
            ValidationText.Text = T("All settings, profiles, and history have been reset to defaults.", "Tüm ayarlar, profiller ve geçmiş varsayılana sıfırlandı.");
        }
        catch (Exception ex)
        {
            ValidationText.Text = T($"Reset failed ({ex.Message}).", $"Sıfırlama başarısız ({ex.Message}).");
        }
        finally
        {
            FactoryResetBtn.IsEnabled = true;
        }
    }

    private void SaveProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Owner = this,
            Title = T("Save Profile", "Profil Kaydet"),
            Width = 400,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)Resources["Canvas"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            FontFamily = FontFamily,
            FontSize = 13.5
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = T("Enter a name for this profile (e.g. Home, Gaming, School):", "Bu profil için bir ad girin (örn. Ev, Oyun, Okul):"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var nameBox = new System.Windows.Controls.TextBox
        {
            Text = string.IsNullOrWhiteSpace(_settings.ActiveProfileName) ? "My Profile" : _settings.ActiveProfileName,
            Background = (System.Windows.Media.Brush)Resources["Field"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            BorderBrush = (System.Windows.Media.Brush)Resources["Line"],
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 12)
        };
        panel.Children.Add(nameBox);
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new System.Windows.Controls.Button { Content = T("Cancel", "İptal"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => dlg.DialogResult = false;
        var ok = new System.Windows.Controls.Button { Content = T("Save", "Kaydet"), Padding = new Thickness(14, 7, 14, 7), Background = (SolidColorBrush)new BrushConverter().ConvertFromString("#1277C7")!, Foreground = System.Windows.Media.Brushes.White };
        ok.Click += (_, _) => dlg.DialogResult = true;
        row.Children.Add(cancel); row.Children.Add(ok);
        panel.Children.Add(row);
        dlg.Content = panel;
        bool? dialogResult;
        _modalDialogOpen = true;
        try { dialogResult = dlg.ShowDialog(); }
        finally { _modalDialogOpen = false; }
        if (dialogResult != true) return;

        string clean = ProfileStore.SanitizeName(nameBox.Text);
        if (string.IsNullOrEmpty(clean))
        {
            ValidationText.Text = T("Enter a valid profile name.", "Geçerli bir profil adı girin.");
            return;
        }
        if (SettingsStore.IsValidSsid(SsidBox.Text))
        {
            _settings.Ssid = SsidBox.Text.Trim();
        }
        _settings.ActiveProfileName = clean;
        SaveCurrentSettings();
        try
        {
            ProfileStore.SaveProfile(_profilesPath, clean, _settings);
            RefreshProfilesUi();
            ValidationText.Text = T($"Saved profile: {clean}", $"Profil kaydedildi: {clean}");
        }
        catch (Exception ex)
        {
            ValidationText.Text = T($"Could not save profile ({ex.Message}).", $"Profil kaydedilemedi ({ex.Message}).");
        }
    }

    private void LoadProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_active || _pending || _connectionOpInFlight) return;
        if (_profiles.Count == 0 || ProfileCombo.SelectedIndex < 0 || ProfileCombo.SelectedIndex >= _profiles.Count) return;
        var chosen = _profiles[ProfileCombo.SelectedIndex];
        bool keepSetup = _settings.SetupCompleted;
        bool keepStartWithWindows = _settings.StartWithWindows;
        _settings = chosen.Settings.Clone();
        _settings.ActiveProfileName = chosen.Name;
        _settings.SetupCompleted = keepSetup;
        _settings.StartWithWindows = keepStartWithWindows;
        SaveCurrentSettings();
        PopulateControlsFromSettings();
        RefreshDnsChoices(preserveDraft: false);
        RefreshTunAndSplitChoices(preserveDraft: false);
        RefreshLanguageAndTheme();
        ValidationText.Text = T($"Loaded profile: {chosen.Name}", $"Profil yüklendi: {chosen.Name}");
    }

    private void DeleteProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_profiles.Count == 0 || ProfileCombo.SelectedIndex < 0 || ProfileCombo.SelectedIndex >= _profiles.Count) return;
        string name = _profiles[ProfileCombo.SelectedIndex].Name;
        try
        {
            ProfileStore.DeleteProfile(_profilesPath, name);
            RefreshProfilesUi();
            ValidationText.Text = T($"Deleted profile: {name}", $"Profil silindi: {name}");
        }
        catch (Exception ex)
        {
            ValidationText.Text = T($"Could not delete profile ({ex.Message}).", $"Profil silinemedi ({ex.Message}).");
        }
    }

    private void ExportSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Export FCarriers settings", "FCarriers ayarlarını dışa aktar"),
            Filter = "FCarriers JSON (*.json)|*.json",
            FileName = $"fcarriers-settings-{DateTime.Now:yyyyMMdd}.json"
        };
        bool? picked;
        _modalDialogOpen = true;
        try { picked = dlg.ShowDialog(this); }
        finally { _modalDialogOpen = false; }
        if (picked != true) return;
        try
        {
            ProfileStore.ExportToFile(dlg.FileName, _settings, _profiles);
            ValidationText.Text = T("Settings and profiles exported successfully.", "Ayarlar ve profiller başarıyla dışa aktarıldı.");
        }
        catch (Exception ex)
        {
            ValidationText.Text = T($"Export failed: {ex.Message}", $"Dışa aktarma başarısız: {ex.Message}");
        }
    }

    private void ImportSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_active || _pending || _connectionOpInFlight) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Import FCarriers settings", "FCarriers ayarlarını içe aktar"),
            Filter = "FCarriers JSON (*.json)|*.json"
        };
        bool? picked;
        _modalDialogOpen = true;
        try { picked = dlg.ShowDialog(this); }
        finally { _modalDialogOpen = false; }
        if (picked != true) return;
        try
        {
            var bundle = ProfileStore.ImportFromFile(dlg.FileName);
            bool keepStartWithWindows = _settings.StartWithWindows;
            _settings = bundle.Settings.Clone();
            _settings.StartWithWindows = keepStartWithWindows;
            _settings.SetupCompleted = true;
            SaveCurrentSettings();
            foreach (var p in bundle.Profiles)
            {
                ProfileStore.SaveProfile(_profilesPath, p.Name, p.Settings);
            }
            PopulateControlsFromSettings();
            RefreshDnsChoices(preserveDraft: false);
            RefreshTunAndSplitChoices(preserveDraft: false);
            RefreshLanguageAndTheme();
            ValidationText.Text = T($"Imported settings and {bundle.Profiles.Count} profile(s).", $"Ayarlar ve {bundle.Profiles.Count} profil içe aktarıldı.");
        }
        catch
        {
            ValidationText.Text = T("Could not import this file. Choose a valid FCarriers JSON export.", "Bu dosya içe aktarılamadı. Geçerli bir FCarriers JSON dosyası seçin.");
        }
    }
    private void WifiModeBtn_Click(object sender, RoutedEventArgs e) { _settings.ConnectionMode = "wifi"; _manualDisconnectLatch = false; _lastError = ""; ValidationText.Text = ""; Interlocked.Exchange(ref _networkChangedForReadiness, 1); SaveCurrentSettings(); UpdateUiState(); }
    private void UsbRndisModeBtn_Click(object sender, RoutedEventArgs e) { _settings.ConnectionMode = "usb_rndis"; _manualDisconnectLatch = false; _lastError = ""; ValidationText.Text = ""; SaveCurrentSettings(); UpdateUiState(); }
    private void UsbModeBtn_Click(object sender, RoutedEventArgs e) { _settings.ConnectionMode = "usb"; _manualDisconnectLatch = false; _lastError = ""; ValidationText.Text = ""; SaveCurrentSettings(); UpdateUiState(); }
    private void GamingPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        MtuBox.Text = "1380";
        TunStackCombo.SelectedIndex = 0;
        DataSaverCheck.IsChecked = true;
        BlockAdsCheck.IsChecked = true;
        BypassLanCheck.IsChecked = true;
        BlockQuicCheck.IsChecked = false;
        ValidationText.Text = T(
            "Gaming / Low-Latency preset loaded as a draft (MTU 1380, Data Saver + Ad Blocker ON). Click Save to apply.",
            "Oyun / Düşük Gecikme ön ayarı taslak olarak yüklendi (MTU 1380, Veri Tasarrufu + Reklam Engelleyici AÇIK). Uygulamak için Kaydet'e tıklayın.");
    }
    private void ThemeSystemBtn_Click(object sender, RoutedEventArgs e) { _settings.Theme = "system"; SaveCurrentSettings(); ApplyTheme(); }
    private void ThemeLightBtn_Click(object sender, RoutedEventArgs e) { _settings.Theme = "light"; SaveCurrentSettings(); ApplyTheme(); }
    private void ThemeDarkBtn_Click(object sender, RoutedEventArgs e) { _settings.Theme = "dark"; SaveCurrentSettings(); ApplyTheme(); }
    private void MinimizeToTrayCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        SaveCurrentSettings();
    }
    private void StartWithWindowsCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        bool want = StartWithWindowsCheck.IsChecked == true;
        if (!_smokeTest)
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FCarriers.exe");
            bool ok = StartupManager.SetEnabled(want, exePath);
            if (!ok)
            {
                _suppressImmediateSave = true;
                try { StartWithWindowsCheck.IsChecked = !want; }
                finally { _suppressImmediateSave = false; }
                _settings.StartWithWindows = !want;
                ValidationText.Text = T("Could not update Windows startup entry.", "Windows başlangıç kaydı güncellenemedi.");
                return;
            }
        }
        _settings.StartWithWindows = want;
        SaveCurrentSettings();
    }
    private void AutoConnectCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        _settings.AutoConnect = AutoConnectCheck.IsChecked == true;
        _manualDisconnectLatch = false;
        Interlocked.Exchange(ref _networkChangedForAutoConnect, 1);
        SaveCurrentSettings();
    }
    private void QuickBlockAdsCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        bool want = QuickBlockAdsCheck.IsChecked == true;
        _settings.BlockAds = want;
        _suppressImmediateSave = true;
        try { BlockAdsCheck.IsChecked = want; }
        finally { _suppressImmediateSave = false; }
        SaveCurrentSettings();
        UpdateUiState();
        if (_active)
        {
            ValidationText.Text = want
                ? T("Ad Blocker enabled. Click Apply & Reconnect now to activate on this session.", "Reklam Engelleyici açıldı. Bu oturumda etkinleştirmek için Şimdi uygula ve yeniden bağlan'a tıklayın.")
                : T("Ad Blocker disabled. Click Apply & Reconnect now to apply.", "Reklam Engelleyici kapatıldı. Uygulamak için Şimdi uygula ve yeniden bağlan'a tıklayın.");
        }
    }
    private void RoutingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        _settings.RoutingMode = RoutingModeCombo.SelectedIndex == 1 ? "proxy" : "tun";
        SaveCurrentSettings();
        UpdateUiState();
    }
    private void ClearHistoryBtn_Click(object sender, RoutedEventArgs e)
    {
        SessionHistoryStore.Clear(_historyPath);
        RefreshHistoryUi();
        ValidationText.Text = T("Session history cleared.", "Oturum geçmişi temizlendi.");
    }
    private void DataLimitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        int idx = DataLimitCombo.SelectedIndex;
        if (idx >= 0 && idx < DataLimitGbValues.Length)
        {
            _settings.SessionDataLimitGb = DataLimitGbValues[idx];
            _dataLimitWarned = false;
            SaveCurrentSettings();
        }
    }
    private void AutoDisconnectLimitCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        _settings.AutoDisconnectOnLimit = AutoDisconnectLimitCheck.IsChecked == true;
        SaveCurrentSettings();
    }
    private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesBtn.IsEnabled = false;
        InstallUpdateBtn.Visibility = Visibility.Collapsed;
        OpenReleaseBtn.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = T("Checking GitHub Releases…", "GitHub Sürümleri kontrol ediliyor…");
        var result = await UpdateChecker.CheckLatestAsync(_versionString);
        CheckUpdatesBtn.IsEnabled = true;
        if (!result.Success)
        {
            UpdateStatusText.Text = T($"Could not check updates ({result.ErrorMessage}).", $"Güncellemeler kontrol edilemedi ({result.ErrorMessage}).");
            return;
        }
        if (result.UpdateAvailable)
        {
            _latestReleaseUrl = result.ReleaseUrl;
            _latestInstallerUrl = result.InstallerDownloadUrl;
            _latestVersionFound = result.LatestVersion;
            UpdateStatusText.Text = T($"New version available: v{result.LatestVersion} (current: {_versionString})", $"Yeni sürüm mevcut: v{result.LatestVersion} (mevcut: {_versionString})");
            if (!string.IsNullOrEmpty(_latestInstallerUrl))
            {
                InstallUpdateBtn.Visibility = Visibility.Visible;
            }
            OpenReleaseBtn.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateStatusText.Text = T($"You are up to date (v{_versionString}).", $"Güncelsiniz (v{_versionString}).");
        }
    }
    private async void InstallUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_latestInstallerUrl)) return;
        InstallUpdateBtn.IsEnabled = false;
        CheckUpdatesBtn.IsEnabled = false;
        CancelUpdateDownload();
        var dlCts = new CancellationTokenSource();
        _updateDownloadCts = dlCts;
        bool downloading = true;
        try
        {
            var progress = new Progress<int>(pct =>
            {
                if (downloading)
                {
                    UpdateStatusText.Text = T($"Downloading v{_latestVersionFound} installer… {pct}%", $"v{_latestVersionFound} kurulum dosyası indiriliyor… %{pct}");
                }
            });
            UpdateStatusText.Text = T($"Downloading v{_latestVersionFound} installer…", $"v{_latestVersionFound} kurulum dosyası indiriliyor…");
            string setupExe = await UpdateChecker.DownloadInstallerAsync(_latestInstallerUrl, _latestVersionFound, progress, dlCts.Token);
            downloading = false;
            UpdateStatusText.Text = T("Stopping routing and launching installer…", "Yönlendirme durduruluyor ve kurulum başlatılıyor…");
            if (_active || _pending)
            {
                await StopConnectionAsync();
            }
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
            Process.Start(new ProcessStartInfo(setupExe) { UseShellExecute = true });
            _exitRequested = true;
            _shutdownCleanupDone = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            downloading = false;
            UpdateStatusText.Text = T("Update download canceled.", "Güncelleme indirmesi iptal edildi.");
        }
        catch (Exception ex)
        {
            downloading = false;
            UpdateStatusText.Text = T($"Download failed ({ex.GetType().Name}). Use Open release page instead.", $"İndirme başarısız ({ex.GetType().Name}). Sürüm sayfasını aç'ı kullanabilirsiniz.");
        }
        finally
        {
            if (ReferenceEquals(_updateDownloadCts, dlCts))
            {
                _updateDownloadCts = null;
            }
            dlCts.Dispose();
            InstallUpdateBtn.IsEnabled = true;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }
    private void OpenReleaseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(_latestReleaseUrl, UriKind.Absolute, out var uri) && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch { ValidationText.Text = T("Could not open your web browser.", "Web tarayıcısı açılamadı."); }
        }
    }
    private async void InstallServiceBtn_Click(object sender, RoutedEventArgs e) => await RunServiceInstallerAsync("--install-service");
    private async void UninstallServiceBtn_Click(object sender, RoutedEventArgs e) => await RunServiceInstallerAsync("--uninstall-service");
    private void AdvancedToggle_Changed(object sender, RoutedEventArgs e)
    {
        AdvancedPanel.Visibility = AdvancedToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (AdvancedToggle.IsChecked == true) RefreshAdapterChoices();
    }
    private void DnsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCustomDohVisibility();
    private void OpenWifiBtn_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "ms-availablenetworks:") { UseShellExecute = true }); }
        catch { ValidationText.Text = T("Could not open Windows Wi-Fi panel.", "Windows Wi-Fi paneli açılamadı."); }
    }

    private async void JoinWifiBtn_Click(object sender, RoutedEventArgs e)
    {
        string ssid = SsidBox.Text.Trim();
        if (!SettingsStore.IsValidSsid(ssid))
        {
            ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "SSID_INVALID");
            SsidBox.Focus();
            return;
        }
        var dlg = new Window
        {
            Owner = this,
            Title = T("Join Phone Wi-Fi", "Telefon Wi-Fi Ağına Katıl"),
            Width = 430,
            MinHeight = 230,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)Resources["Canvas"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            FontFamily = FontFamily,
            FontSize = 13.5
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = T($"Enter the Wi-Fi password shown on your phone for {ssid}:", $"{ssid} için telefonunuzda gösterilen Wi-Fi parolasını girin:"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });
        var pwdBox = new PasswordBox
        {
            Background = (System.Windows.Media.Brush)Resources["Field"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            BorderBrush = (System.Windows.Media.Brush)Resources["Line"],
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 10)
        };
        panel.Children.Add(pwdBox);
        var autoJoinCheck = new System.Windows.Controls.CheckBox
        {
            Content = T("Remember network & connect automatically", "Ağı hatırla ve otomatik bağlan"),
            IsChecked = true,
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            Margin = new Thickness(0, 0, 0, 14)
        };
        panel.Children.Add(autoJoinCheck);
        var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new System.Windows.Controls.Button { Content = T("Cancel", "İptal"), IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => dlg.DialogResult = false;
        var join = new System.Windows.Controls.Button
        {
            Content = T("Join & Connect", "Katıl ve Bağlan"),
            IsDefault = true,
            Padding = new Thickness(14, 7, 14, 7),
            Background = (SolidColorBrush)new BrushConverter().ConvertFromString("#1277C7")!,
            Foreground = System.Windows.Media.Brushes.White
        };
        join.Click += (_, _) => dlg.DialogResult = true;
        btnRow.Children.Add(cancel);
        btnRow.Children.Add(join);
        panel.Children.Add(btnRow);
        dlg.Content = panel;
        dlg.Loaded += (_, _) => pwdBox.Focus();
        bool? joined;
        _modalDialogOpen = true;
        try { joined = dlg.ShowDialog(); }
        finally { _modalDialogOpen = false; }
        if (joined != true) return;
        string pass = pwdBox.Password;
        if (pass.Length < 8 || pass.Length > 63)
        {
            ValidationText.Text = T("WPA2 password must be 8 to 63 characters.", "WPA2 parolası 8 ile 63 karakter arasında olmalıdır.");
            return;
        }
        bool rememberAuto = autoJoinCheck.IsChecked == true;
        _settings.Ssid = ssid;
        SaveCurrentSettings();
        string ifaceAlias = _settings.InterfaceAlias;
        ValidationText.Text = T($"Saving profile & joining {ssid}…", $"Profil kaydediliyor ve {ssid} ağına katılınıyor…");
        var (ok, detail) = await Task.Run(() => WlanNative.ConnectToWifi(ssid, pass, ifaceAlias, autoConnect: rememberAuto));
        if (!ok)
        {
            ValidationText.Text = T($"Could not join {ssid} ({detail}). Try Open Wi-Fi instead.", $"{ssid} ağına katılınamadı ({detail}). Bunun yerine Wi-Fi aç'ı deneyin.");
            return;
        }
        if (!_active && !_pending && !_connectionOpInFlight)
        {
            await StartConnectionAsync(autoInitiated: false, skipInitialWifiJoin: true);
        }
        else
        {
            ValidationText.Text = T($"Connecting Windows Wi-Fi to {ssid}…", $"Windows Wi-Fi {ssid} ağına bağlanıyor…");
        }
    }

    private void PickAppsBtn_Click(object sender, RoutedEventArgs e)
    {
        var picker = new AppPickerWindow(Resources, _settings.Language, BypassAppsBox.Text) { Owner = this };
        bool? picked;
        _modalDialogOpen = true;
        try { picked = picker.ShowDialog(); }
        finally { _modalDialogOpen = false; }
        if (picked == true)
        {
            BypassAppsBox.Text = picker.SelectedAppsCsv;
            ValidationText.Text = T("Updated app list as a draft. Click Save to apply.", "Uygulama listesi taslak olarak güncellendi. Uygulamak için Kaydet'e tıklayın.");
        }
    }

    private void AppendAppPreset(string presetCsv)
    {
        try
        {
            string combined = string.IsNullOrWhiteSpace(BypassAppsBox.Text) ? presetCsv : $"{BypassAppsBox.Text}, {presetCsv}";
            BypassAppsBox.Text = string.Join(", ", SettingsStore.ParseAndValidateBypassApps(combined));
            ValidationText.Text = T("Added preset apps as a draft. Click Save to apply.", "Ön ayar uygulamaları taslak olarak eklendi. Uygulamak için Kaydet'e tıklayın.");
        }
        catch
        {
            ValidationText.Text = T("Fix invalid entries in the bypassed apps box before adding a preset.", "Ön ayar eklemeden önce tünel dışı uygulamalar alanındaki geçersiz girdileri düzeltin.");
        }
    }

    private void PresetDiscordBtn_Click(object sender, RoutedEventArgs e) => AppendAppPreset(SingBoxConfigBuilder.DiscordPresetApps);
    private void PresetBrowsersBtn_Click(object sender, RoutedEventArgs e) => AppendAppPreset(SingBoxConfigBuilder.BrowserPresetApps);

    private void DetectWifiBtn_Click(object sender, RoutedEventArgs e)
    {
        static bool IsAppHotspot(string s) =>
            s.StartsWith("DIRECT-FC-", StringComparison.Ordinal)
            || s.StartsWith("DIRECT-AL-", StringComparison.Ordinal)
            || s.StartsWith("DIRECT-SW-", StringComparison.Ordinal);

        var found = WlanNative.GetWifiInterfaces().FirstOrDefault(w => w.IsConnected && IsAppHotspot(w.Ssid));
        if (found != null)
        {
            SsidBox.Text = found.Ssid;
            _settings.Ssid = found.Ssid;
            SaveCurrentSettings();
            ValidationText.Text = T("Detected connected phone hotspot: ", "Bağlı telefon erişim noktası algılandı: ") + found.Ssid;
            return;
        }

        var nearby = WlanNative.GetAvailableNetworks(_settings.InterfaceAlias)
            .Where(n => IsAppHotspot(n.Ssid))
            .OrderByDescending(n => n.HasProfile)
            .ThenByDescending(n => n.SignalQuality)
            .FirstOrDefault();
        if (nearby != null)
        {
            SsidBox.Text = nearby.Ssid;
            _settings.Ssid = nearby.Ssid;
            SaveCurrentSettings();
            bool hasProfile = nearby.HasProfile || WlanNative.HasSavedProfile(nearby.Ssid, _settings.InterfaceAlias);
            ValidationText.Text = hasProfile
                ? T($"Detected phone hotspot in range: {nearby.Ssid} (saved — click Connect to auto-join).", $"Yakında telefon erişim noktası algılandı: {nearby.Ssid} (kayıtlı — otomatik katılmak için Bağlan'a tıklayın).")
                : T($"Detected phone hotspot in range: {nearby.Ssid}. Click Join Wi-Fi… once to save its password.", $"Yakında telefon erişim noktası algılandı: {nearby.Ssid}. Parolasını kaydetmek için bir kez Wi-Fi'a katıl…'a tıklayın.");
        }
        else
        {
            WlanNative.RequestWifiScan(_settings.InterfaceAlias);
            ValidationText.Text = T("No FCarriers phone hotspot (DIRECT-FC-* / DIRECT-AL-*) found yet. Start sharing on your phone and click Detect Wi-Fi again.", "Henüz FCarriers telefon erişim noktası (DIRECT-FC-* / DIRECT-AL-*) bulunamadı. Telefonda paylaşımı başlatıp tekrar Wi-Fi algıla'ya tıklayın.");
        }
    }

    private void TryUserSessionWifiJoinDuringWait()
    {
        DateTime now = DateTime.UtcNow;
        if ((now - _lastWaitWifiJoinUtc).TotalSeconds < 5) return;
        string targetSsid = _settings.Ssid;
        string ifaceAlias = _settings.InterfaceAlias;
        if (!SettingsStore.IsValidSsid(targetSsid)) return;
        if (Interlocked.CompareExchange(ref _waitWifiJoinBusy, 1, 0) != 0) return;
        _lastWaitWifiJoinUtc = now;
        _ = Task.Run(() =>
        {
            try
            {
                var ifaces = WlanNative.GetWifiInterfaces();
                if (ifaces.Any(w => w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal))) return;
                if (ifaces.Any(w => w.IsConnecting)) return;
                var avail = WlanNative.GetAvailableNetworks(ifaceAlias);
                if (avail.Length == 0 || avail.Any(n => string.Equals(n.Ssid, targetSsid, StringComparison.Ordinal)))
                {
                    WlanNative.ConnectToSavedProfile(targetSsid, ifaceAlias, skipIfConnecting: true);
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _waitWifiJoinBusy, 0);
            }
        });
    }

    private async void ActionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_active || _pending) await StopConnectionAsync();
        else await StartConnectionAsync();
    }

    private async void CheckInternetBtn_Click(object sender, RoutedEventArgs e)
    {
        CancelHealthCheck();
        var checkCts = new CancellationTokenSource();
        _healthCheckCts = checkCts;
        _healthChecking = true;
        _healthCode = "CHECKING";
        _healthReason = "";
        string gen = _lastSessionGen;
        UpdateUiState();
        try
        {
            string? proxyTarget = _proxyModeActive ? $"{_proxyModeHost}:8080" : null;
            var report = await NetworkDoctor.RunFullCheckAsync(proxyTarget, checkCts.Token);
            if (!checkCts.IsCancellationRequested && gen == _lastSessionGen && _active)
            {
                _healthCode = report.HttpsOk ? "PASS" : "FAIL";
                _healthLatencyMs = report.AvgLatencyMs;
                _healthJitterMs = report.JitterMs;
                _healthUdpSummary = report.UdpOk
                    ? T($"UDP Voice/Game OK ({report.UdpLatencyMs} ms)", $"UDP Ses/Oyun OK ({report.UdpLatencyMs} ms)")
                    : report.UdpDetail;
                _healthAt = DateTime.Now.ToString("HH:mm:ss");
                _healthReason = $"Doctor: HTTPS={report.HttpsDetail} avg={report.AvgLatencyMs}ms jitter={report.JitterMs}ms | UDP={report.UdpDetail}";
            }
        }
        catch (OperationCanceledException)
        {
            // Disconnected or superseded by a newer check — keep silent.
        }
        catch (Exception ex)
        {
            if (!checkCts.IsCancellationRequested && gen == _lastSessionGen && _active)
            {
                _healthCode = "FAIL";
                _healthAt = DateTime.Now.ToString("HH:mm:ss");
                _healthReason = $"Doctor: {ex.GetType().Name}";
            }
        }
        finally
        {
            if (ReferenceEquals(_healthCheckCts, checkCts))
            {
                _healthCheckCts = null;
                _healthChecking = false;
            }
            checkCts.Dispose();
            UpdateUiState();
        }
    }

    private void SaveSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!SettingsStore.IsValidIPv4(PhoneIpBox.Text))
        {
            ValidationText.Text = T("Enter a valid phone IPv4 address, usually 192.168.49.1.", "Geçerli bir telefon IPv4 adresi girin; genellikle 192.168.49.1.");
            PhoneIpBox.Focus();
            return;
        }
        if (!int.TryParse(PortBox.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            ValidationText.Text = T("Port must be 1 to 65535.", "Bağlantı noktası 1 ile 65535 arasında olmalı.");
            PortBox.Focus();
            return;
        }
        if (!int.TryParse(MtuBox.Text.Trim(), out int mtu) || mtu < 1280 || mtu > 1500)
        {
            ValidationText.Text = T("MTU must be 1280 to 1500.", "MTU 1280 ile 1500 arasında olmalı.");
            MtuBox.Focus();
            return;
        }
        string dns = DnsCombo.SelectedIndex >= 0 && DnsCombo.SelectedIndex < SettingsStore.ValidDnsPresets.Length
            ? SettingsStore.ValidDnsPresets[DnsCombo.SelectedIndex]
            : "cloudflare";
        string customDoh = CustomDohBox.Text.Trim();
        if (dns == "custom" && !SettingsStore.IsValidCustomDohUrl(customDoh))
        {
            ValidationText.Text = T("Custom DoH URL must start with https:// and include a valid host.", "Özel DoH adresi https:// ile başlamalı ve geçerli bir sunucu içermelidir.");
            CustomDohBox.Focus();
            return;
        }
        string splitMode = SplitTunnelModeCombo.SelectedIndex == 1 ? "include" : "exclude";
        string normalizedApps;
        try
        {
            string[] parsedApps = SettingsStore.ParseAndValidateBypassApps(BypassAppsBox.Text);
            if (splitMode == "include" && parsedApps.Length == 0)
            {
                ValidationText.Text = T(
                    "Include-only split tunnel requires at least one app (e.g. Discord.exe, chrome.exe).",
                    "Yalnızca seçili uygulamalar modu için en az bir uygulama girin (örn. Discord.exe, chrome.exe).");
                BypassAppsBox.Focus();
                return;
            }
            normalizedApps = string.Join(", ", parsedApps);
        }
        catch
        {
            ValidationText.Text = T("Enter valid process file names separated by commas (e.g. steam.exe), without folder paths.", "Klasör yolu olmadan virgülle ayrılmış geçerli işlem dosya adları girin (örn. steam.exe).");
            BypassAppsBox.Focus();
            return;
        }

        string adapter = string.IsNullOrWhiteSpace(AdapterCombo.Text) ? "Auto" : AdapterCombo.Text.Trim();
        AdapterCombo.Text = adapter;
        BypassAppsBox.Text = normalizedApps;

        _settings.PhoneAddress = PhoneIpBox.Text.Trim();
        _settings.Port = port;
        _settings.InterfaceAlias = adapter;
        _settings.DnsPreset = dns;
        _settings.CustomDohUrl = customDoh;
        _settings.Mtu = mtu;
        _settings.TunStack = TunStackCombo.SelectedIndex switch { 1 => "gvisor", 2 => "system", _ => "mixed" };
        _settings.DataSaver = DataSaverCheck.IsChecked == true;
        _settings.BlockAds = BlockAdsCheck.IsChecked == true;
        _suppressImmediateSave = true;
        try { QuickBlockAdsCheck.IsChecked = _settings.BlockAds; }
        finally { _suppressImmediateSave = false; }
        _settings.BypassLan = BypassLanCheck.IsChecked == true;
        _settings.BlockQuic = BlockQuicCheck.IsChecked == true;
        _settings.SplitTunnelMode = splitMode;
        _settings.BypassApps = normalizedApps;
        _settings.AdbPath = AdbPathBox.Text.Trim();
        _settings.EnableIPv6 = Ipv6Check.IsChecked == true;
        if (!_active && SettingsStore.IsValidSsid(SsidBox.Text)) _settings.Ssid = SsidBox.Text.Trim();

        SaveCurrentSettings();
        ValidationText.Text = T("Saved. These values apply on the next connection.", "Kaydedildi. Bu değerler sonraki bağlantıda uygulanır.");
        UpdateUiState();
    }

    private void DiscardSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        PopulateControlsFromSettings();
        RefreshDnsChoices(preserveDraft: false);
        RefreshTunAndSplitChoices(preserveDraft: false);
        ValidationText.Text = "";
    }

    private void PasteSetupBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(System.Windows.Clipboard.GetText());
            string ssid = doc.RootElement.GetProperty("ssid").GetString() ?? "";
            string ip = doc.RootElement.GetProperty("phoneAddress").GetString() ?? "";
            int port = doc.RootElement.GetProperty("port").GetInt32();
            if (!SettingsStore.IsValidSsid(ssid) || !SettingsStore.IsValidIPv4(ip) || port < 1 || port > 65535)
                throw new InvalidDataException();
            if (_active && ssid != _settings.Ssid)
            {
                ValidationText.Text = T("Disconnect before changing the phone Wi-Fi network.", "Telefon Wi-Fi ağını değiştirmeden önce bağlantıyı kesin.");
                return;
            }
            SsidBox.Text = ssid;
            PhoneIpBox.Text = ip;
            PortBox.Text = port.ToString();
            ValidationText.Text = T("Setup pasted as a draft. Save before connecting.", "Kurulum taslak olarak yapıştırıldı. Bağlanmadan önce kaydedin.");
        }
        catch
        {
            ValidationText.Text = T("Use Copy PC setup in the phone app; clipboard data is invalid.", "Telefon uygulamasında PC kurulumunu kopyala'yı kullanın; pano verisi geçersiz.");
        }
    }

    private bool TryCopyClipboard(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            return true;
        }
        catch
        {
            ValidationText.Text = T("Windows clipboard is busy right now. Please try again.", "Windows panosu şu anda meşgul. Lütfen tekrar deneyin.");
            return false;
        }
    }

    private string ResolveCopyProxyHost() => _settings.ConnectionMode switch
    {
        "usb" => "127.0.0.1",
        "usb_rndis" => UsbNetworkNative.FindActiveUsbRndisAdapter()?.PhoneGatewayIpv4 ?? _settings.PhoneAddress,
        _ => _settings.PhoneAddress
    };

    private void CopyReportBtn_Click(object sender, RoutedEventArgs e)
    {
        if (TryCopyClipboard(DiagBox.Text))
        {
            ValidationText.Text = T("Report copied. Nothing was uploaded.", "Rapor kopyalandı. Hiçbir şey yüklenmedi.");
        }
    }

    private void CopyProxyBtn_Click(object sender, RoutedEventArgs e)
    {
        string uri = $"socks5://{ResolveCopyProxyHost()}:{_settings.Port}";
        if (TryCopyClipboard(uri))
        {
            ValidationText.Text = T("Copied SOCKS5 proxy for other devices: ", "Diğer cihazlar için SOCKS5 proxy kopyalandı: ") + uri;
        }
    }

    private void CopyHttpProxyBtn_Click(object sender, RoutedEventArgs e)
    {
        string pac = $"http://{ResolveCopyProxyHost()}:8080/proxy.pac";
        if (TryCopyClipboard(pac))
        {
            ValidationText.Text = T("Copied Auto-Proxy (PAC) URL for iPhone/Mac/Console: ", "iPhone/Mac/Konsol için Otomatik Proxy (PAC) adresi kopyalandı: ") + pac;
        }
    }

    private void OpenLogBtn_Click(object sender, RoutedEventArgs e)
    {
        string serviceRuntime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FCarriers", "Runtime");
        string[] searchDirs = _serviceAvailable ? [serviceRuntime, _runtimeDir] : [_runtimeDir, serviceRuntime];
        string? found = null;
        foreach (string dir in searchDirs)
        {
            string errLog = Path.Combine(dir, "client-error.log");
            if (File.Exists(errLog)) { found = errLog; break; }
            string stdLog = Path.Combine(dir, "client.log");
            if (File.Exists(stdLog)) { found = stdLog; break; }
        }
        if (found == null)
        {
            ValidationText.Text = T("No technical log file exists yet. Connect once to generate one.", "Henüz teknik günlük dosyası yok. Oluşturmak için bir kez bağlanın.");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{found}\"") { UseShellExecute = true });
        }
        catch
        {
            ValidationText.Text = T("Could not open the technical log file.", "Teknik günlük dosyası açılamadı.");
        }
    }

    private void TrayIcon_MouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            if (e.Button == MouseButtons.Right) ShowTrayPopup();
            else RestoreWindow();
        });
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_smokeTest) return;
        if (!_exitRequested && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (!_shutdownCleanupDone && (_active || _pending || _connectionOpInFlight))
        {
            e.Cancel = true;
            if (!_closingInProgress)
            {
                _closingInProgress = true;
                _ = ShutdownAndCloseAsync();
            }
        }
    }

    private async Task ShutdownAndCloseAsync()
    {
        _pollTimer.Stop();
        CancelProxyStart();
        CancelHealthCheck();
        CancelUpdateDownload();
        try
        {
            for (int i = 0; i < 30 && _connectionOpInFlight; i++)
            {
                await Task.Delay(100);
            }
            if (_active || _pending)
            {
                await StopConnectionAsync();
            }
            else
            {
                FlushSessionHistoryIfActive();
            }
        }
        catch { }
        finally
        {
            _shutdownCleanupDone = true;
            _exitRequested = true;
            Close();
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _pollTimer.Stop();
        if (_networkEventsHooked)
        {
            try
            {
                NetworkChange.NetworkAddressChanged -= OnWindowsNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnWindowsNetworkAvailabilityChanged;
            }
            catch { }
            _networkEventsHooked = false;
        }
        CancelHealthCheck();
        CancelProxyStart();
        CancelUpdateDownload();
        try { _silentUpdateCts?.Cancel(); _silentUpdateCts?.Dispose(); } catch { }
        _silentUpdateCts = null;
        FlushSessionHistoryIfActive();
        if (_proxyModeActive && !_smokeTest)
        {
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        }
        DisposePortableWorker();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayIconHandle?.Dispose();
        _trayIconHandle = null;
        _trayPopup?.Close();
        _showWindowEvent?.Dispose();
        _healthHttp.Dispose();
    }

    // --- Automated UI Smoke Test (`--smoke-test`) ---
    private async Task RunSmokeTestAsync()
    {
        try
        {
            void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SMOKE_FAIL: " + msg); }
            async Task PumpAsync() { UpdateLayout(); await Task.Delay(120); }
            void Snapshot(Window win, string name)
            {
                win.UpdateLayout();
                int w = Math.Max(1, (int)win.ActualWidth);
                int h = Math.Max(1, (int)win.ActualHeight);
                var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(win);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(_runtimeDir, name));
                enc.Save(fs);
            }

            _ = WlanNative.GetWifiInterfaces();
            _forcedSmokeState = "IDLE";
            SaveCurrentSettings();

            // 1. Language persistence & draft preservation
            foreach (string lang in new[] { "tr", "en", "tr", "en" })
            {
                if (lang == "tr") TurkishButton_Click(this, new RoutedEventArgs());
                else EnglishButton_Click(this, new RoutedEventArgs());
                var (reloaded, _) = SettingsStore.Load(_settingsPath);
                Assert(reloaded.Language == lang && string.IsNullOrEmpty(ValidationText.Text), $"Language save failed for {lang}");
            }
            PhoneIpBox.Text = "192.168.49.9";
            TurkishButton_Click(this, new RoutedEventArgs());
            Assert(PhoneIpBox.Text == "192.168.49.9", "Language switch discarded draft");
            EnglishButton_Click(this, new RoutedEventArgs());

            // 2. Inline validation & persistence
            ShowPage(1);
            AdvancedToggle.IsChecked = true;
            PhoneIpBox.Text = "invalid"; SaveSettingsBtn_Click(this, new RoutedEventArgs());
            Assert(!string.IsNullOrEmpty(ValidationText.Text), "IPv4 validation missing");
            DiscardSettingsBtn_Click(this, new RoutedEventArgs());

            PortBox.Text = "abc"; SaveSettingsBtn_Click(this, new RoutedEventArgs());
            Assert(!string.IsNullOrEmpty(ValidationText.Text), "Port validation missing");
            DiscardSettingsBtn_Click(this, new RoutedEventArgs());

            MtuBox.Text = "999"; SaveSettingsBtn_Click(this, new RoutedEventArgs());
            Assert(!string.IsNullOrEmpty(ValidationText.Text), "MTU validation missing");
            DiscardSettingsBtn_Click(this, new RoutedEventArgs());

            BypassAppsBox.Text = @"..\evil.exe"; SaveSettingsBtn_Click(this, new RoutedEventArgs());
            Assert(!string.IsNullOrEmpty(ValidationText.Text), "BypassApps traversal validation missing");
            DiscardSettingsBtn_Click(this, new RoutedEventArgs());

            DnsCombo.SelectedIndex = 5;
            CustomDohBox.Text = "http://insecure.example/dns-query";
            SaveSettingsBtn_Click(this, new RoutedEventArgs());
            Assert(!string.IsNullOrEmpty(ValidationText.Text), "Custom DoH HTTPS validation missing");

            CustomDohBox.Text = "https://dns.google/dns-query";
            MtuBox.Text = "1360";
            DataSaverCheck.IsChecked = true;
            BlockQuicCheck.IsChecked = true;
            BypassAppsBox.Text = "steam, OneDrive.exe";
            SaveSettingsBtn_Click(this, new RoutedEventArgs());
            var (savedAdv, _) = SettingsStore.Load(_settingsPath);
            Assert(savedAdv.DnsPreset == "custom" && savedAdv.Mtu == 1360 && savedAdv.BlockQuic && savedAdv.DataSaver && savedAdv.BypassApps == "steam.exe, OneDrive.exe",
                "Advanced settings did not persist");

            DnsCombo.SelectedIndex = 0; CustomDohBox.Text = ""; MtuBox.Text = "1400"; BlockQuicCheck.IsChecked = false; BypassAppsBox.Text = "";
            SaveSettingsBtn_Click(this, new RoutedEventArgs());
            ValidationText.Text = "";

            // 3. USB Direct (No ADB), USB ADB, and Wi-Fi toggle + live speed sparkline preview
            ShowPage(0);
            _settings.Theme = "dark"; ApplyTheme();
            UsbRndisModeBtn_Click(this, new RoutedEventArgs());
            await PumpAsync();
            Assert(WifiFieldsPanel.Visibility == Visibility.Collapsed && UsbNoticeText.Visibility == Visibility.Visible, "USB Direct mode UI toggle failed");
            Snapshot(this, "native-dark-en-usb-direct.png");
            UsbModeBtn_Click(this, new RoutedEventArgs());
            await PumpAsync();
            Assert(WifiFieldsPanel.Visibility == Visibility.Collapsed && UsbNoticeText.Visibility == Visibility.Visible, "USB ADB mode UI toggle failed");
            Snapshot(this, "native-dark-en-usb.png");
            WifiModeBtn_Click(this, new RoutedEventArgs());
            _forcedSmokeState = "ACTIVE";
            await PollTickAsync();
            _dlSamples.Clear(); _ulSamples.Clear();
            long[] demoDl = [120_000, 480_000, 1_850_000, 4_200_000, 6_400_000, 5_100_000, 8_900_000, 12_400_000, 11_200_000, 9_800_000, 14_600_000, 13_100_000];
            long[] demoUl = [40_000, 120_000, 310_000, 620_000, 510_000, 840_000, 1_100_000, 920_000, 1_450_000, 1_200_000, 1_650_000, 1_380_000];
            for (int i = 0; i < demoDl.Length; i++) PushSpeedSample(demoDl[i], demoUl[i]);
            TelemetryText.Text = "↓ 12.5 MB/s • ↑ 1.3 MB/s • Session: 428.4 MB • Active: 18 • 00:14:32";
            TelemetryText.Visibility = Visibility.Visible;
            SparklineBorder.Visibility = Visibility.Visible;
            await PumpAsync();
            RenderSparkline();
            await PumpAsync();
            Assert(DownloadLine.Points.Count == demoDl.Length && UploadLine.Points.Count == demoUl.Length, "Sparkline points failed");
            Snapshot(this, "native-dark-en-wifi.png");
            TelemetryText.Visibility = Visibility.Collapsed;
            SparklineBorder.Visibility = Visibility.Collapsed;
            _forcedSmokeState = "IDLE";

            // 4. Settings, Simple Mode (TR), & Diagnostics screenshots (Dark & Light)
            ShowPage(1); PageHost.ScrollToHome(); await PumpAsync();
            Snapshot(this, "native-dark-en-settings.png");
            AdvancedToggle.IsChecked = true;
            PresetDiscordBtn_Click(this, new RoutedEventArgs());
            Assert(BypassAppsBox.Text.Contains("Discord.exe"), "Discord preset failed");
            PageHost.ScrollToEnd(); await PumpAsync();
            Snapshot(this, "native-dark-en-settings-adv.png");
            BypassAppsBox.Text = "";
            _settings.Theme = "light"; ApplyTheme(); PageHost.ScrollToHome(); await PumpAsync();
            Snapshot(this, "native-light-en-settings.png");
            _settings.Theme = "dark"; ApplyTheme(); PageHost.ScrollToHome();

            // Capture calm Turkish Simple Mode screen
            ValidationText.Text = "";
            _settings.SimpleMode = true;
            _settings.Language = "tr";
            RefreshLanguageAndTheme();
            ShowPage(0); await PumpAsync();
            Assert(PresetCard.Visibility == Visibility.Collapsed && AdvancedSection.Visibility == Visibility.Collapsed, "Simple Mode did not hide advanced panels");
            Snapshot(this, "native-dark-tr-simple.png");
            _settings.SimpleMode = false;
            _settings.Language = "en";
            RefreshLanguageAndTheme();

            SessionHistoryStore.Clear(_historyPath);
            SessionHistoryStore.Record(_historyPath, new SessionHistoryEntry
            {
                StartedUtc = DateTime.UtcNow.AddHours(-2),
                EndedUtc = DateTime.UtcNow.AddHours(-1),
                DurationSeconds = 3600,
                Mode = "Wi-Fi TUN",
                TotalBytes = 642_000_000
            });
            SessionHistoryStore.Record(_historyPath, new SessionHistoryEntry
            {
                StartedUtc = DateTime.UtcNow.AddMinutes(-25),
                EndedUtc = DateTime.UtcNow.AddMinutes(-5),
                DurationSeconds = 1200,
                Mode = "USB Proxy",
                TotalBytes = 128_500_000
            });
            RefreshHistoryUi();
            ShowPage(3); await PumpAsync();
            Snapshot(this, "native-dark-en-diagnostics.png");
            SessionHistoryStore.Clear(_historyPath);
            RefreshHistoryUi();
            ShowPage(0);

            // 5. Window + Tray state sync & pending lock
            _trayPopup = new TrayPopupWindow(Resources, () => { }, () => { }, () => { });
            RefreshLanguageAndTheme();
            foreach (string phase in new[] { "IDLE", "PENDING", "ACTIVE" })
            {
                _forcedSmokeState = phase;
                await PollTickAsync();
                string expected = phase switch { "IDLE" => "Connect", "PENDING" => "Cancel connection", _ => "Disconnect" };
                Assert((string)ActionBtn.Content == expected && (string)_trayPopup.ActionButton.Content == expected, $"State mismatch on {phase}");
                if (phase == "PENDING") Assert(!SaveSettingsBtn.IsEnabled, "Settings not locked while connecting");
            }

            File.WriteAllText(Path.Combine(_runtimeDir, "native-smoke-result.txt"), "PASS");
            Environment.ExitCode = 0;
            Close();
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(_runtimeDir, "native-smoke-result.txt"), "FAIL: " + ex);
            Environment.ExitCode = 1;
            Close();
        }
    }
}
