using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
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
    private readonly string _versionString;
    private readonly DispatcherTimer _pollTimer;
    private readonly NotifyIcon _trayIcon;
    private readonly EventWaitHandle? _showWindowEvent;
    private readonly HttpClient _healthHttp;

    private AppSettings _settings;
    private bool _loadWarning;
    private int _pageIndex;
    private bool _exitRequested;
    private bool _serviceAvailable;
    private bool _active;
    private bool _pending;
    private string _forcedSmokeState = "";
    private string _lastError = "";
    private string _healthCode = "UNKNOWN";
    private string _healthAt = "";
    private string _healthReason = "";
    private long _healthLatencyMs = -1;
    private long _healthJitterMs = -1;
    private string _healthUdpSummary = "";
    private bool _healthChecking;
    private string _lastSessionGen = "";
    private string _lastDiagText = "";
    private string _appliedFingerprint = "";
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
    private bool _suppressImmediateSave;
    private string _latestReleaseUrl = "";
    private string _latestInstallerUrl = "";
    private string _latestVersionFound = "";
    private bool _proxyModeActive;
    private string _proxyModeHost = "192.168.49.1";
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
        _versionString = ReadVersionString();
        if (!smokeTest)
        {
            // Crash-safe recovery: restore Windows proxy if an earlier No-Admin Proxy session ended abruptly.
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        }

        var (loaded, warn) = smokeTest ? (SettingsStore.CreateDefaults(), false) : SettingsStore.Load(_settingsPath);
        _settings = loaded;
        if (!smokeTest)
        {
            _settings.StartWithWindows = StartupManager.IsEnabled();
        }
        _loadWarning = warn;

        InitializeComponent();

        _healthHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(4) })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        LoadBrandAssets();
        PopulateControlsFromSettings();
        RefreshAdapterChoices();

        _trayIcon = new NotifyIcon { Visible = !smokeTest };
        string icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "akislink.ico");
        if (File.Exists(icoPath)) _trayIcon.Icon = new Icon(icoPath);
        _trayIcon.MouseUp += TrayIcon_MouseUp;

        if (!smokeTest)
        {
            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AkisLinkNativeShowWindow");
        }

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pollTimer.Tick += async (_, _) => await PollTickAsync();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) _trayPopup?.Hide();
        };
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;

        RefreshLanguageAndTheme();
        ShowPage(0);

        if (_smokeTest)
        {
            Loaded += async (_, _) => await RunSmokeTestAsync();
        }
        else
        {
            _pollTimer.Start();
            if (startMinimized)
            {
                _ = PollTickAsync();
            }
            else
            {
                Loaded += async (_, _) => await PollTickAsync();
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
        return "2.0.0";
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
        VersionText.Text = $"{_versionString}\nWindows x64 (Native)";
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

    private void RefreshTunAndSplitChoices()
    {
        int stackIdx = _settings.TunStack switch { "gvisor" => 1, "system" => 2, _ => 0 };
        TunStackCombo.Items.Clear();
        TunStackCombo.Items.Add(T("Mixed • balanced TCP/UDP speed (default)", "Karışık (Mixed) • dengeli TCP/UDP hızı (varsayılan)"));
        TunStackCombo.Items.Add(T("gVisor • maximum Windows 11 stability", "gVisor • en yüksek Windows 11 kararlılığı"));
        TunStackCombo.Items.Add(T("System • native kernel TCP stack", "Sistem • yerel çekirdek TCP yığını"));
        TunStackCombo.SelectedIndex = stackIdx;

        int splitIdx = _settings.SplitTunnelMode == "include" ? 1 : 0;
        SplitTunnelModeCombo.Items.Clear();
        SplitTunnelModeCombo.Items.Add(T(
            "All PC apps via phone • Exclude listed apps (default)",
            "Tüm PC uygulamaları telefon üzerinden • Listedekileri hariç tut (varsayılan)"));
        SplitTunnelModeCombo.Items.Add(T(
            "SplitWire Mode • ONLY listed apps via phone (rest stay on Wi-Fi/Ethernet)",
            "SplitWire Modu • YALNIZCA listedeki uygulamalar telefondan (diğerleri normal ağda kalır)"));
        SplitTunnelModeCombo.SelectedIndex = splitIdx;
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

    private void RefreshDnsChoices()
    {
        int idx = DnsCombo.SelectedIndex;
        if (idx < 0) idx = Array.IndexOf(SettingsStore.ValidDnsPresets, _settings.DnsPreset);
        if (idx < 0) idx = 0;

        DnsCombo.Items.Clear();
        DnsCombo.Items.Add("Cloudflare DoH (1.1.1.1)");
        DnsCombo.Items.Add("Google DoH (8.8.8.8)");
        DnsCombo.Items.Add("Quad9 DoH (9.9.9.9)");
        DnsCombo.Items.Add("AdGuard DoH (94.140.14.14)");
        DnsCombo.Items.Add(T("Plain UDP DNS (1.1.1.1:53)", "Düz UDP DNS (1.1.1.1:53)"));
        DnsCombo.Items.Add(T("Custom DoH (HTTPS URL)", "Özel DoH (HTTPS adresi)"));
        DnsCombo.SelectedIndex = idx;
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

    private void RefreshLanguageAndTheme()
    {
        EnglishButton.IsEnabled = _settings.Language != "en";
        TurkishButton.IsEnabled = _settings.Language != "tr";
        TaglineText.Text = T("Mobile internet, made simple", "Mobil internet, kolayca");

        NavConnection.Content = T("Connection", "Bağlantı");
        NavSettings.Content = T("Settings", "Ayarlar");
        NavGuide.Content = T("Guide", "Rehber");
        NavDiagnostics.Content = T("Diagnostics", "Tanılama");

        HomeHeadline.Text = T("Your phone. Your connection.", "Telefonunuz. Bağlantınız.");
        WifiModeBtn.Content = T("Wi-Fi Hotspot", "Wi-Fi Erişim Noktası");
        UsbRndisModeBtn.Content = T("USB Direct (No ADB)", "USB Doğrudan (ADB'siz)");
        UsbModeBtn.Content = T("USB Cable (ADB)", "USB Kablo (ADB)");
        SsidLabel.Text = T("Phone Wi-Fi network", "Telefon Wi-Fi ağı");
        OpenWifiBtn.Content = T("Open Wi-Fi", "Wi-Fi aç");
        JoinWifiBtn.Content = T("Join Wi-Fi…", "Wi-Fi'a katıl…");
        DetectWifiBtn.Content = T("Detect Wi-Fi", "Wi-Fi algıla");
        CheckInternetBtn.Content = T("Network Doctor", "Ağ Doktoru");
        PresetTitle.Text = T("Choose a preset on your phone", "Telefonda bir ön ayar seçin");
        PresetBody.Text = T(
            "Default • mobile forwarding, DPI bypass off.\nDefault + DPI Bypass • adds the tested OOB method for restricted platforms.\nSmart Auto-Bypass • connects directly first and enables OOB only when blocked.\nCustom • tune methods or run the carrier strategy tester on your phone.",
            "Varsayılan • mobil iletim, DPI engel aşma kapalı.\nVarsayılan + DPI engel aşma • kısıtlı platformlar için test edilmiş OOB yöntemini ekler.\nAkıllı Otomatik Engel Aşma • önce doğrudan bağlanır, yalnızca engelde OOB açar.\nÖzel • telefonda yöntemleri ayarlayın veya operatör testini çalıştırın.");
        TrayNote.Text = T("Closing hides the app in the tray. Disconnect stops routing.", "Kapatmak uygulamayı sistem tepsisine gizler. Bağlantıyı kes, yönlendirmeyi durdurur.");

        SettingsHeadline.Text = T("Make it yours", "Size göre ayarlayın");
        AppearanceTitle.Text = T("Appearance & Behavior", "Görünüm ve Davranış");
        ThemeSystemBtn.Content = T("System", "Sistem");
        ThemeLightBtn.Content = T("Light", "Açık");
        ThemeDarkBtn.Content = T("Dark", "Koyu");
        MinimizeToTrayCheck.Content = T("Close to tray", "Kapatınca sistem tepsisine gizle");
        StartWithWindowsCheck.Content = T("Start minimized with Windows", "Windows ile birlikte tepside başlat");
        AutoConnectCheck.Content = T("Auto-connect when phone hotspot or USB phone is detected", "Telefon erişim noktası veya USB telefonu algılandığında otomatik bağlan");

        ServiceTitle.Text = T("Routing Mode & Background Service", "Yönlendirme Modu ve Arka Plan Hizmeti");
        RoutingModeLabel.Text = T("Routing mode • System Proxy works even without Windows Administrator rights", "Yönlendirme modu • Sistem Proxy, Windows Yönetici izni olmadan bile çalışır");
        InstallServiceBtn.Content = T("Install / Start Service", "Hizmeti Kur / Başlat");
        UninstallServiceBtn.Content = T("Uninstall Service", "Hizmeti Kaldır");

        GuardsUpdatesTitle.Text = T("Data Limit & Updates", "Veri Sınırı ve Güncellemeler");
        DataLimitLabel.Text = T("Session data limit warning / auto-disconnect", "Oturum veri sınırı uyarısı / otomatik kesme");
        AutoDisconnectLimitCheck.Content = T("Auto-disconnect when data limit is reached (otherwise warn only)", "Veri sınırına ulaşınca bağlantıyı otomatik kes (aksi halde yalnızca uyar)");
        CheckUpdatesBtn.Content = T("Check for updates", "Güncellemeleri kontrol et");
        InstallUpdateBtn.Content = T("Download & install update", "Güncellemeyi indir ve kur");
        OpenReleaseBtn.Content = T("Open release page", "Sürüm sayfasını aç");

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
            "1. Enable mobile data on your phone and open AkisLink.\n2. Choose Wi-Fi Hotspot (wireless) or USB Cable (charges while sharing) and start sharing.\n3. For Wi-Fi, join the displayed network on Windows. For USB, plug in your cable.\n4. Click Connect in AkisLink on Windows.\n5. Click Check internet, then open your apps.",
            "1. Telefonunuzda mobil veriyi açın ve AkisLink uygulamasını başlatın.\n2. Wi-Fi Erişim Noktası (kablosuz) veya USB Kablo (şarj ederken paylaşım) seçip paylaşımı başlatın.\n3. Wi-Fi için Windows'tan gösterilen ağa katılın; USB için kabloyu takın.\n4. Windows'ta AkisLink içinde Bağlan'a tıklayın.\n5. İnterneti kontrol et'e tıklayıp uygulamalarınızı kullanın.");
        GuideCardTitle.Text = T("What AkisLink does", "AkisLink ne yapar");
        GuideCardBody.Text = T(
            "Windows creates a temporary network adapter. Your phone forwards TCP and UDP directly through mobile data with no remote VPN server. Optional DPI bypass runs on the phone; Data Saver pauses Windows Update & OneDrive while connected.",
            "Windows geçici bir ağ bağdaştırıcısı oluşturur. Telefon, uzak VPN sunucusu olmadan TCP ve UDP'yi doğrudan mobil veriden iletir. İsteğe bağlı DPI engel aşma telefonda çalışır; Veri tasarrufu bağlıyken Windows Update ve OneDrive'ı duraklatır.");
        CampusNote.Text = T(
            "Before joining GSBWIFI or eduroam, disconnect AkisLink (Wi-Fi mode also stops automatically if your PC switches to another Wi-Fi network).",
            "GSBWIFI veya eduroam'a katılmadan önce AkisLink bağlantısını kesin (PC başka bir Wi-Fi ağına geçerse Wi-Fi modu otomatik durur).");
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
            _trayPopup.OpenButton.Content = T("Open AkisLink", "AkisLink'i aç");
            _trayPopup.QuitButton.Content = T("Quit and stop routing", "Çık ve yönlendirmeyi durdur");
        }

        RefreshDnsChoices();
        RefreshDataLimitChoices();
        RefreshRoutingModeChoices();
        RefreshTunAndSplitChoices();
        RefreshHistoryUi();
        ApplyTheme();
        UpdateUiState();
    }

    private void ShowPage(int index)
    {
        _pageIndex = index;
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
        if (_showWindowEvent != null && _showWindowEvent.WaitOne(0))
        {
            RestoreWindow();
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
            // When connected to Background Service over Named Pipe, the service itself verifies _singBox live state.
            // In portable UAC mode, use PROCESS_QUERY_LIMITED_INFORMATION so non-elevated UI can inspect elevated sing-box.exe.
            bool engineAlive = _serviceAvailable || IsEngineRunning(liveStatus.EnginePid);
            _active = liveStatus.Phase == "ROUTING_READY" && engineAlive;
            _pending = liveStatus.Phase is "STARTING" or "WAIT_WIFI" or "WAIT_USB";
            _appliedFingerprint = liveStatus.AppliedFingerprint ?? "";
            _apiPort = liveStatus.ApiPort;
            _apiSecret = liveStatus.ApiSecret ?? "";
            _startedUtc = DateTime.TryParse(liveStatus.StartedUtc, out var dt) ? dt.ToUniversalTime() : null;
            if (!_active && liveStatus.Phase == "FAILED" && !string.IsNullOrEmpty(liveStatus.Code))
            {
                _lastError = liveStatus.Code;
            }
        }
        else
        {
            _active = false;
            if (_portableWorker is { HasExited: true })
            {
                _pending = false;
                _portableWorker = null;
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
                TelemetryText.Visibility = Visibility.Visible;
                SparklineBorder.Visibility = Visibility.Visible;

                if (_settings.SessionDataLimitGb > 0)
                {
                    long limitBytes = _settings.SessionDataLimitGb * 1024L * 1024L * 1024L;
                    if (totalBytes >= limitBytes)
                    {
                        if (_settings.AutoDisconnectOnLimit)
                        {
                            _manualDisconnectLatch = true;
                            await StopConnectionAsync(userInitiated: false);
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
            }
            else
            {
                TelemetryText.Visibility = Visibility.Collapsed;
                SparklineBorder.Visibility = Visibility.Collapsed;
            }
        }
        else if (!_smokeTest)
        {
            TelemetryText.Visibility = Visibility.Collapsed;
            SparklineBorder.Visibility = Visibility.Collapsed;
        }

        if (!_active && !_pending && _settings.AutoConnect && !_smokeTest)
        {
            await TryAutoConnectAsync();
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
                detected = !string.IsNullOrWhiteSpace(targetSsid) && WlanNative.GetWifiInterfaces().Any(w =>
                    w.IsConnected && string.Equals(w.Ssid, targetSsid, StringComparison.Ordinal));
            }

            if (!detected)
            {
                _manualDisconnectLatch = false;
                return;
            }

            if (!_manualDisconnectLatch && !_active && !_pending)
            {
                await StartConnectionAsync();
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
            return JsonSerializer.Deserialize<SessionStatus>(File.ReadAllText(path), SettingsStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsEngineRunning(int pid) =>
        ProcessNative.IsProcessAlive(pid, "sing-box");

    private void UpdateUiState(string sessionTotal = "")
    {
        bool isUsbAdb = _settings.ConnectionMode == "usb";
        bool isUsbRndis = _settings.ConnectionMode == "usb_rndis";
        bool isAnyUsb = isUsbAdb || isUsbRndis;
        bool isProxyMode = _settings.RoutingMode == "proxy";
        RoutingBadgeText.Visibility = isProxyMode ? Visibility.Visible : Visibility.Collapsed;
        RoutingBadgeText.Text = T(
            "System Proxy Mode (No Admin needed) • Routes browsers & proxy-aware apps via phone :8080",
            "Sistem Proxy Modu (Yönetici gerekmez) • Tarayıcıları ve proxy destekli uygulamaları telefon :8080 üzerinden yönlendirir");
        WifiFieldsPanel.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        UsbNoticeText.Visibility = isAnyUsb ? Visibility.Visible : Visibility.Collapsed;
        UsbNoticeText.Text = isUsbRndis
            ? T("USB Direct (No ADB): fastest cable mode — turn on Android USB Tethering, tap Start in USB Direct on your phone, and click Connect (zero USB debugging or adb needed).",
                "USB Doğrudan (ADB'siz): en hızlı kablo modu — Android USB İnternet Paylaşımı'nı açın, telefonda USB Doğrudan'ı başlatın ve Bağlan'a tıklayın (USB hata ayıklama veya adb gerekmez).")
            : T("USB Cable (ADB) shares full browsing, voice, and gaming over a phone cable while charging (requires USB debugging and adb).",
                "USB Kablo (ADB) şarj ederken tek kablo üzerinden tam gezinme, ses ve oyun paylaşır (USB hata ayıklama ve adb gerekir).");
        OpenWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        JoinWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;
        DetectWifiBtn.Visibility = isAnyUsb ? Visibility.Collapsed : Visibility.Visible;

        var lineBrush = (System.Windows.Media.Brush)Resources["Line"];
        WifiModeBtn.BorderBrush = !isAnyUsb ? AccentBrush : lineBrush;
        UsbRndisModeBtn.BorderBrush = isUsbRndis ? AccentBrush : lineBrush;
        UsbModeBtn.BorderBrush = isUsbAdb ? AccentBrush : lineBrush;
        WifiModeBtn.IsEnabled = !(_active || _pending);
        UsbRndisModeBtn.IsEnabled = !(_active || _pending);
        UsbModeBtn.IsEnabled = !(_active || _pending);

        if (_active)
        {
            StatusText.Text = _healthCode == "PASS"
                ? T("Internet check passed", "İnternet kontrolü başarılı")
                : T("Routing ready • internet check needed", "Yönlendirme hazır • internet kontrolü gerekli");
            StatusText.Foreground = _healthCode == "PASS" ? System.Windows.Media.Brushes.ForestGreen : System.Windows.Media.Brushes.SteelBlue;
            HintText.Text = T(
                "The forwarding engine is running. Use Network Doctor to verify latency & UDP; test individual apps separately.",
                "İletim motoru çalışıyor. Gecikme ve UDP'yi doğrulamak için Ağ Doktoru'nu kullanın; uygulamaları ayrıca test edin.");
        }
        else if (_pending)
        {
            StatusText.Text = T("Waiting for phone", "Telefon bekleniyor");
            StatusText.Foreground = System.Windows.Media.Brushes.DarkOrange;
            HintText.Text = isUsbRndis
                ? T("Plug in your USB cable, enable Android USB Tethering, and start USB Direct in AkisLink on your phone.", "USB kablosunu takın, Android USB İnternet Paylaşımı'nı açın ve telefondaki AkisLink'te USB Doğrudan'ı başlatın.")
                : isUsbAdb
                    ? T("Plug in your phone over USB and start USB ADB sharing in AkisLink on your phone. Cancel stops waiting.", "Telefonu USB ile bağlayın ve telefondaki AkisLink'te USB ADB paylaşımını başlatın. İptal et, beklemeyi durdurur.")
                    : T("Join the selected hotspot in Windows Wi-Fi. Cancel stops waiting.", "Windows Wi-Fi'dan seçili erişim noktasına katılın. İptal et, beklemeyi durdurur.");
        }
        else
        {
            StatusText.Text = T("Disconnected", "Bağlantı kesildi");
            StatusText.Foreground = System.Windows.Media.Brushes.Gray;
            HintText.Text = !string.IsNullOrEmpty(_lastError)
                ? Strings.RecoveryMessage(_settings.Language, _lastError)
                : isUsbRndis
                    ? T("Plug in USB, enable Android USB Tethering, start USB Direct on your phone, and click Connect.", "USB'yi takın, Android USB İnternet Paylaşımı'nı açın, telefonda USB Doğrudan'ı başlatıp Bağlan'a tıklayın.")
                    : isUsbAdb
                        ? T("Switch your phone AkisLink app to USB ADB, start sharing, plug in USB, and click Connect.", "Telefonunuzdaki AkisLink'i USB ADB moduna alın, paylaşımı başlatın, USB'yi takıp Bağlan'a tıklayın.")
                        : T("Start sharing on the phone, join its Wi-Fi network, and click Connect.", "Telefonda paylaşımı başlatın, Wi-Fi ağına katılın ve Bağlan'a tıklayın.");
        }

        string actionLabel = _active
            ? T("Disconnect", "Bağlantıyı kes")
            : _pending
                ? T("Cancel connection", "Bağlantıyı iptal et")
                : T("Connect", "Bağlan");
        ActionBtn.Content = actionLabel;
        if (_trayPopup != null) _trayPopup.ActionButton.Content = actionLabel;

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
                     Ipv6Check, PasteSetupBtn, SaveSettingsBtn, GamingPresetBtn, DiscardSettingsBtn
                 })
        {
            ctrl.IsEnabled = allowEdit;
        }

        bool savedPending = _active && !string.IsNullOrEmpty(_appliedFingerprint)
                            && _appliedFingerprint != _settings.ConnectionFingerprint();
        SettingsNoticeText.Text = savedPending
            ? T("Saved changes are pending. Disconnect and reconnect to apply them.", "Kaydedilen değişiklikler bekliyor. Uygulamak için bağlantıyı kesip yeniden bağlanın.")
            : T("Save stages changes for the next connection. Settings lock while connecting.", "Kaydet, değişiklikleri sonraki bağlantı için hazırlar. Bağlanırken ayarlar kilitlenir.");

        ServiceStatusText.Text = _serviceAvailable
            ? T("Background service is running — Connect/Disconnect works without UAC prompts.", "Arka plan hizmeti çalışıyor — Bağlan/Bağlantıyı kes yönetici istemi olmadan çalışır.")
            : T("Not installed (portable UAC mode). Install once to eliminate repeated Windows administrator prompts.", "Kurulu değil (taşınabilir yönetici modu). Tekrarlanan Windows yönetici istemlerini kaldırmak için bir kez kurun.");
        InstallServiceBtn.IsEnabled = !_serviceAvailable;
        UninstallServiceBtn.IsEnabled = _serviceAvailable;

        HealthText.Text = _healthCode switch
        {
            "PASS" => _healthLatencyMs >= 0
                ? T(
                    $"Network Doctor ({_healthAt}): HTTPS avg {_healthLatencyMs} ms (jitter {_healthJitterMs} ms) • {_healthUdpSummary}",
                    $"Ağ Doktoru ({_healthAt}): HTTPS ort. {_healthLatencyMs} ms (jitter {_healthJitterMs} ms) • {_healthUdpSummary}")
                : T($"HTTPS check passed at {_healthAt}. This verifies one endpoint, not every app.", $"HTTPS kontrolü {_healthAt} saatinde başarılı oldu. Bu, her uygulamayı değil, tek uç noktayı doğrular."),
            "FAIL" => T("Network Doctor failed. Confirm mobile data; try Smart Auto-Bypass or OOB on the phone, then retry.", "Ağ Doktoru başarısız. Mobil veriyi doğrulayın; telefonda Akıllı Otomatik Engel Aşma veya OOB deneyip tekrar deneyin."),
            "CHECKING" => T("Running Network Doctor (3x HTTPS latency + jitter + STUN UDP check)…", "Ağ Doktoru çalışıyor (3x HTTPS gecikme + jitter + STUN UDP testi)…"),
            _ => T("Run Network Doctor while connected to verify HTTPS latency, jitter, and UDP voice/gaming reachability.", "HTTPS gecikmesi, jitter ve UDP ses/oyun erişimini doğrulamak için bağlıyken Ağ Doktoru'nu çalıştırın.")
        };

        string diag = $"AkisLink {_versionString} (Native C# WPF)\r\n" +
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
            : T("Disconnected", "Bağlantı kesildi");
        string fullTray = $"AkisLink - {trayLabel}";
        _trayIcon.Text = fullTray.Length > 63 ? fullTray[..63] : fullTray;
    }

    private void SaveCurrentSettings()
    {
        SettingsStore.Save(_settingsPath, _settings);
    }

    private async Task StartConnectionAsync()
    {
        if (_settings.ConnectionMode == "wifi")
        {
            string ssid = SsidBox.Text.Trim();
            if (!SettingsStore.IsValidSsid(ssid))
            {
                _lastError = "SSID_INVALID";
                ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "SSID_INVALID");
                UpdateUiState();
                return;
            }
            _settings.Ssid = ssid;
        }
        SaveCurrentSettings();
        _lastError = "";
        ValidationText.Text = "";

        if (_settings.RoutingMode == "proxy")
        {
            await StartProxyModeAsync();
            return;
        }

        if (_serviceAvailable)
        {
            var reply = await PipeClient.SendAsync(new PipeCommand { Action = "start", Settings = _settings }, timeoutMs: 2000);
            if (reply is { Ok: true })
            {
                _pending = true;
                UpdateUiState();
                return;
            }
        }

        // Portable UAC fallback: spawn AkisLink.Service.exe --worker <settingsPath> elevated
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "AkisLink.Service.exe");
        if (!File.Exists(serviceExe))
        {
            _lastError = "START_DENIED";
            ValidationText.Text = T("AkisLink.Service.exe was not found next to AkisLink.exe.", "AkisLink.exe yanında AkisLink.Service.exe bulunamadı.");
            UpdateUiState();
            return;
        }
        try
        {
            string stopFile = Path.Combine(_runtimeDir, "native-stop-request");
            if (File.Exists(stopFile)) File.Delete(stopFile);
            string staleStatus = Path.Combine(_runtimeDir, "native-session.json");
            if (File.Exists(staleStatus)) File.Delete(staleStatus);
            var psi = new ProcessStartInfo(serviceExe, $"--worker \"{_settingsPath}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            _portableWorker = Process.Start(psi);
            _pending = true;
        }
        catch
        {
            _lastError = "START_DENIED";
            ValidationText.Text = Strings.RecoveryMessage(_settings.Language, "START_DENIED");
        }
        UpdateUiState();
    }

    private async Task StartProxyModeAsync()
    {
        bool isUsbAdb = _settings.ConnectionMode == "usb";
        bool isUsbRndis = _settings.ConnectionMode == "usb_rndis";
        _pending = true;
        UpdateUiState();
        try
        {
            string targetHost;
            if (isUsbAdb)
            {
                string? adb = AdbHelper.ResolveExecutable(_settings.AdbPath, AppContext.BaseDirectory);
                if (adb == null)
                {
                    _lastError = "ADB_MISSING";
                    _pending = false;
                    UpdateUiState();
                    return;
                }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                if (!await AdbHelper.IsDeviceReadyAsync(adb, cts.Token))
                {
                    _lastError = "USB_NO_DEVICE";
                    _pending = false;
                    UpdateUiState();
                    return;
                }
                var (exit, _) = await AdbHelper.RunAsync(adb, "forward tcp:8080 tcp:8080", cts.Token);
                if (exit != 0)
                {
                    _lastError = "USB_NO_DEVICE";
                    _pending = false;
                    UpdateUiState();
                    return;
                }
                _proxyModeAdbPath = adb;
                targetHost = "127.0.0.1";
            }
            else if (isUsbRndis)
            {
                var rndis = UsbNetworkNative.FindActiveUsbRndisAdapter();
                if (rndis == null)
                {
                    _lastError = "USB_RNDIS_MISSING";
                    _pending = false;
                    UpdateUiState();
                    return;
                }
                _proxyModeRndisAdapter = rndis.AdapterName;
                targetHost = rndis.PhoneGatewayIpv4;
            }
            else
            {
                var matched = WlanNative.GetWifiInterfaces().FirstOrDefault(w =>
                    w.IsConnected && string.Equals(w.Ssid, _settings.Ssid, StringComparison.Ordinal));
                if (matched == null)
                {
                    _lastError = "WIFI_TIMEOUT";
                    _pending = false;
                    UpdateUiState();
                    return;
                }
                _proxyModeAdapterGuid = matched.InterfaceGuid;
                targetHost = _settings.PhoneAddress.Trim();
            }

            bool reachable = await WindowsProxyManager.ProbeHttpProxyAsync(targetHost, 8080);
            if (!reachable)
            {
                if (isUsbAdb && _proxyModeAdbPath != null)
                {
                    try { await AdbHelper.RunAsync(_proxyModeAdbPath, "forward --remove tcp:8080", CancellationToken.None); } catch { }
                    _proxyModeAdbPath = null;
                }
                _proxyModeRndisAdapter = null;
                _lastError = "HTTP_PROXY_UNREACHABLE";
                _pending = false;
                UpdateUiState();
                return;
            }

            WindowsProxyManager.Enable(_runtimeDir, targetHost, 8080, _settings.BypassLan);
            _proxyModeHost = targetHost;
            _proxyModeActive = true;
            _proxyDisconnectStreak = 0;
            _startedUtc = DateTime.UtcNow;
            _active = true;
            _pending = false;
            UpdateUiState();
        }
        catch
        {
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
            _proxyModeActive = false;
            _active = false;
            _pending = false;
            _lastError = "HTTP_PROXY_UNREACHABLE";
            UpdateUiState();
        }
    }

    private async Task MonitorProxyModeLinkAsync()
    {
        if (!_proxyModeActive) return;
        if (_settings.ConnectionMode == "usb")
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
        else if (_settings.ConnectionMode == "usb_rndis")
        {
            bool up = !string.IsNullOrEmpty(_proxyModeRndisAdapter) && UsbNetworkNative.IsAdapterStillUp(_proxyModeRndisAdapter);
            if (!up)
            {
                _proxyDisconnectStreak++;
                if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
            }
            else _proxyDisconnectStreak = 0;
        }
        else
        {
            var ifaces = WlanNative.GetWifiInterfaces();
            var match = _proxyModeAdapterGuid != Guid.Empty
                ? ifaces.FirstOrDefault(w => w.InterfaceGuid == _proxyModeAdapterGuid)
                : ifaces.FirstOrDefault(w => w.IsConnected);
            if (match is { IsConnected: true } && !string.Equals(match.Ssid, _settings.Ssid, StringComparison.Ordinal))
            {
                await StopProxyModeAsync();
                return;
            }
            if (match is not { IsConnected: true })
            {
                _proxyDisconnectStreak++;
                if (_proxyDisconnectStreak >= 3) await StopProxyModeAsync();
            }
            else _proxyDisconnectStreak = 0;
        }
    }

    private async Task StopProxyModeAsync()
    {
        _proxyModeActive = false;
        _active = false;
        _proxyModeRndisAdapter = null;
        WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        if (!string.IsNullOrEmpty(_proxyModeAdbPath))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await AdbHelper.RunAsync(_proxyModeAdbPath, "forward --remove tcp:8080", cts.Token);
            }
            catch { }
            _proxyModeAdbPath = null;
        }
    }

    private async Task StopConnectionAsync(bool userInitiated = true)
    {
        if (userInitiated) _manualDisconnectLatch = true;
        _pending = false;
        _healthCode = "UNKNOWN";
        _healthLatencyMs = -1;
        _lastError = "";
        if (_proxyModeActive)
        {
            await StopProxyModeAsync();
            UpdateUiState();
            return;
        }
        if (_serviceAvailable)
        {
            await PipeClient.SendAsync(new PipeCommand { Action = "stop" }, timeoutMs: 3000);
        }
        else
        {
            try
            {
                File.WriteAllText(Path.Combine(_runtimeDir, "native-stop-request"), "stop");
            }
            catch { }
        }
        UpdateUiState();
    }

    private void RunServiceInstaller(string flag)
    {
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "AkisLink.Service.exe");
        if (!File.Exists(serviceExe))
        {
            ValidationText.Text = T("AkisLink.Service.exe not found.", "AkisLink.Service.exe bulunamadı.");
            return;
        }
        try
        {
            var psi = new ProcessStartInfo(serviceExe, flag)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(10000);
            ValidationText.Text = proc is { ExitCode: 0 }
                ? T("Service updated successfully.", "Hizmet başarıyla güncellendi.")
                : T("Service command did not complete. Check administrator permission.", "Hizmet komutu tamamlanamadı. Yönetici iznini kontrol edin.");
        }
        catch
        {
            ValidationText.Text = T("Administrator permission was declined.", "Yönetici izni reddedildi.");
        }
    }

    private void RestoreWindow()
    {
        _trayPopup?.Hide();
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowTrayPopup()
    {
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
                    if (_active || _pending) await StopConnectionAsync();
                    _exitRequested = true;
                    Close();
                });
            RefreshLanguageAndTheme();
        }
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
        if (e.OriginalSource is TextBlock or Border or System.Windows.Controls.Image) DragMove();
    }
    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int idx)) ShowPage(idx);
    }
    private void EnglishButton_Click(object sender, RoutedEventArgs e) { _settings.Language = "en"; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void TurkishButton_Click(object sender, RoutedEventArgs e) { _settings.Language = "tr"; ValidationText.Text = ""; SaveCurrentSettings(); RefreshLanguageAndTheme(); }
    private void WifiModeBtn_Click(object sender, RoutedEventArgs e) { _settings.ConnectionMode = "wifi"; _manualDisconnectLatch = false; _lastError = ""; ValidationText.Text = ""; SaveCurrentSettings(); UpdateUiState(); }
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
        _settings.StartWithWindows = want;
        if (!_smokeTest)
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AkisLink.exe");
            bool ok = StartupManager.SetEnabled(want, exePath);
            if (!ok)
            {
                ValidationText.Text = T("Could not update Windows startup entry.", "Windows başlangıç kaydı güncellenemedi.");
            }
        }
        SaveCurrentSettings();
    }
    private void AutoConnectCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressImmediateSave) return;
        _settings.AutoConnect = AutoConnectCheck.IsChecked == true;
        _manualDisconnectLatch = false;
        SaveCurrentSettings();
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
        try
        {
            var progress = new Progress<int>(pct =>
                UpdateStatusText.Text = T($"Downloading v{_latestVersionFound} installer… {pct}%", $"v{_latestVersionFound} kurulum dosyası indiriliyor… %{pct}"));
            UpdateStatusText.Text = T($"Downloading v{_latestVersionFound} installer…", $"v{_latestVersionFound} kurulum dosyası indiriliyor…");
            string setupExe = await UpdateChecker.DownloadInstallerAsync(_latestInstallerUrl, _latestVersionFound, progress);
            UpdateStatusText.Text = T("Launching installer… AkisLink will update automatically.", "Kurulum başlatılıyor… AkisLink otomatik güncellenecek.");
            Process.Start(new ProcessStartInfo(setupExe) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = T($"Download failed ({ex.GetType().Name}). Use Open release page instead.", $"İndirme başarısız ({ex.GetType().Name}). Sürüm sayfasını aç'ı kullanabilirsiniz.");
        }
        finally
        {
            InstallUpdateBtn.IsEnabled = true;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }
    private void OpenReleaseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(_latestReleaseUrl, UriKind.Absolute, out var uri) && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }
    private void InstallServiceBtn_Click(object sender, RoutedEventArgs e) { RunServiceInstaller("--install-service"); _ = PollTickAsync(); }
    private void UninstallServiceBtn_Click(object sender, RoutedEventArgs e) { RunServiceInstaller("--uninstall-service"); _ = PollTickAsync(); }
    private void AdvancedToggle_Changed(object sender, RoutedEventArgs e)
    {
        AdvancedPanel.Visibility = AdvancedToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (AdvancedToggle.IsChecked == true) RefreshAdapterChoices();
    }
    private void DnsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCustomDohVisibility();
    private void OpenWifiBtn_Click(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("explorer.exe", "ms-availablenetworks:") { UseShellExecute = true });

    private void JoinWifiBtn_Click(object sender, RoutedEventArgs e)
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
            Width = 420,
            Height = 230,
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
            Margin = new Thickness(0, 0, 0, 14)
        };
        panel.Children.Add(pwdBox);
        var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new System.Windows.Controls.Button { Content = T("Cancel", "İptal"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => dlg.DialogResult = false;
        var join = new System.Windows.Controls.Button
        {
            Content = T("Join network", "Ağa katıl"),
            Padding = new Thickness(14, 7, 14, 7),
            Background = (SolidColorBrush)new BrushConverter().ConvertFromString("#1277C7")!,
            Foreground = System.Windows.Media.Brushes.White
        };
        join.Click += (_, _) => dlg.DialogResult = true;
        btnRow.Children.Add(cancel);
        btnRow.Children.Add(join);
        panel.Children.Add(btnRow);
        dlg.Content = panel;
        if (dlg.ShowDialog() != true) return;
        string pass = pwdBox.Password;
        if (pass.Length < 8 || pass.Length > 63)
        {
            ValidationText.Text = T("WPA2 password must be 8 to 63 characters.", "WPA2 parolası 8 ile 63 karakter arasında olmalıdır.");
            return;
        }
        var (ok, detail) = WlanNative.ConnectToWifi(ssid, pass, _settings.InterfaceAlias);
        ValidationText.Text = ok
            ? T($"Connecting Windows Wi-Fi to {ssid}… Click Connect once joined.", $"Windows Wi-Fi {ssid} ağına bağlanıyor… Katılınca Bağlan'a tıklayın.")
            : T($"Could not join {ssid} ({detail}). Try Open Wi-Fi instead.", $"{ssid} ağına katılınamadı ({detail}). Bunun yerine Wi-Fi aç'ı deneyin.");
    }

    private void PickAppsBtn_Click(object sender, RoutedEventArgs e)
    {
        var picker = new AppPickerWindow(Resources, _settings.Language, BypassAppsBox.Text) { Owner = this };
        if (picker.ShowDialog() == true)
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
        catch { }
    }

    private void PresetDiscordBtn_Click(object sender, RoutedEventArgs e) => AppendAppPreset(SingBoxConfigBuilder.DiscordPresetApps);
    private void PresetBrowsersBtn_Click(object sender, RoutedEventArgs e) => AppendAppPreset(SingBoxConfigBuilder.BrowserPresetApps);

    private void DetectWifiBtn_Click(object sender, RoutedEventArgs e)
    {
        var found = WlanNative.GetWifiInterfaces().FirstOrDefault(w =>
            w.IsConnected && (w.Ssid.StartsWith("DIRECT-AL-", StringComparison.Ordinal) || w.Ssid.StartsWith("DIRECT-SW-", StringComparison.Ordinal)));
        if (found != null)
        {
            SsidBox.Text = found.Ssid;
            ValidationText.Text = T("Detected phone hotspot: ", "Algılanan telefon erişim noktası: ") + found.Ssid;
        }
        else
        {
            ValidationText.Text = T("No DIRECT-AL-* phone hotspot is currently connected. Join it in Windows Wi-Fi first.", "Şu anda bağlı DIRECT-AL-* telefon erişim noktası yok. Önce Windows Wi-Fi'dan bağlanın.");
        }
    }

    private async void ActionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_active || _pending) await StopConnectionAsync();
        else await StartConnectionAsync();
    }

    private async void CheckInternetBtn_Click(object sender, RoutedEventArgs e)
    {
        _healthChecking = true;
        _healthCode = "CHECKING";
        _healthReason = "";
        string gen = _lastSessionGen;
        UpdateUiState();
        try
        {
            string? proxyTarget = _proxyModeActive ? $"{_proxyModeHost}:8080" : null;
            var report = await NetworkDoctor.RunFullCheckAsync(proxyTarget);
            if (gen == _lastSessionGen && _active)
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
        catch (Exception ex)
        {
            if (gen == _lastSessionGen && _active)
            {
                _healthCode = "FAIL";
                _healthAt = DateTime.Now.ToString("HH:mm:ss");
                _healthReason = $"Doctor: {ex.GetType().Name}";
            }
        }
        finally
        {
            _healthChecking = false;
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
        string normalizedApps;
        try
        {
            normalizedApps = string.Join(", ", SettingsStore.ParseAndValidateBypassApps(BypassAppsBox.Text));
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
        _settings.BypassLan = BypassLanCheck.IsChecked == true;
        _settings.BlockQuic = BlockQuicCheck.IsChecked == true;
        _settings.SplitTunnelMode = SplitTunnelModeCombo.SelectedIndex == 1 ? "include" : "exclude";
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
        RefreshDnsChoices();
        RefreshTunAndSplitChoices();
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

    private void CopyReportBtn_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(DiagBox.Text);
        ValidationText.Text = T("Report copied. Nothing was uploaded.", "Rapor kopyalandı. Hiçbir şey yüklenmedi.");
    }

    private void CopyProxyBtn_Click(object sender, RoutedEventArgs e)
    {
        string uri = $"socks5://{_settings.PhoneAddress}:{_settings.Port}";
        System.Windows.Clipboard.SetText(uri);
        ValidationText.Text = T("Copied SOCKS5 proxy for other devices: ", "Diğer cihazlar için SOCKS5 proxy kopyalandı: ") + uri;
    }

    private void CopyHttpProxyBtn_Click(object sender, RoutedEventArgs e)
    {
        string host = _settings.ConnectionMode == "usb" ? "127.0.0.1" : _settings.PhoneAddress;
        string pac = $"http://{host}:8080/proxy.pac";
        System.Windows.Clipboard.SetText(pac);
        ValidationText.Text = T("Copied Auto-Proxy (PAC) URL for iPhone/Mac/Console: ", "iPhone/Mac/Konsol için Otomatik Proxy (PAC) adresi kopyalandı: ") + pac;
    }

    private void OpenLogBtn_Click(object sender, RoutedEventArgs e)
    {
        string path = Path.Combine(_runtimeDir, "client-error.log");
        if (!File.Exists(path)) path = Path.Combine(_runtimeDir, "client.log");
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void TrayIcon_MouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            if (e.Button == MouseButtons.Right) ShowTrayPopup();
            else RestoreWindow();
        });
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_smokeTest) return;
        if (!_exitRequested && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (_active || _pending) await StopConnectionAsync();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _pollTimer.Stop();
        if (_proxyModeActive && !_smokeTest)
        {
            WindowsProxyManager.RestoreIfNeeded(_runtimeDir);
        }
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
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

            // 4. Settings & Diagnostics screenshots (Dark & Light)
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
