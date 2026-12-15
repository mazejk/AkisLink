using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AkisLink.Core.Engine;
using AkisLink.Core.Localization;
using AkisLink.Core.Models;

namespace AkisLink.Desktop;

/// <summary>
/// Interactive first-run Setup Wizard (re-runnable anytime from Settings).
/// Guides users through Language & Theme, Simple vs Advanced Mode, and a quick usage preset.
/// </summary>
public sealed class SetupWizardWindow : Window
{
    private readonly AppSettings _draft;
    private readonly Action<string, string> _onPreviewAppearance;
    private int _step;
    private int _usageChoice;

    private readonly TextBlock _stepBadge;
    private readonly TextBlock _titleText;
    private readonly TextBlock _subtitleText;
    private readonly StackPanel _bodyPanel;
    private readonly System.Windows.Controls.Button _backBtn;
    private readonly System.Windows.Controls.Button _nextBtn;
    private readonly System.Windows.Controls.Button _skipBtn;

    private static readonly SolidColorBrush AccentBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#31BDE6")!;
    private static readonly SolidColorBrush PrimaryBrush = (SolidColorBrush)new BrushConverter().ConvertFromString("#1277C7")!;

    public AppSettings ResultSettings => _draft;

    public SetupWizardWindow(AppSettings initial, ResourceDictionary themeResources, Action<string, string> onPreviewAppearance)
    {
        _draft = initial.Clone();
        _onPreviewAppearance = onPreviewAppearance;
        _usageChoice = _draft.RoutingMode == "proxy" ? 4
            : _draft.SplitTunnelMode == "include" ? 3
            : _draft.ConnectionMode == "usb_rndis" ? 1
            : 0;

        Title = "FCarriers";
        Width = 620;
        Height = 540;
        MinWidth = 540;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 14;

        CopyBrushes(themeResources);
        ApplyLocalBrushes();

        var root = new Grid { Margin = new Thickness(28, 22, 28, 22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _stepBadge = new TextBlock { FontSize = 12, Foreground = AccentBrush, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        _titleText = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        _subtitleText = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        _bodyPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _bodyPanel };

        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        _skipBtn = MakeButton("", primary: false);
        _skipBtn.Click += (_, _) => { _draft.SetupCompleted = true; DialogResult = false; Close(); };
        DockPanel.SetDock(_skipBtn, Dock.Left);

        var rightBtns = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        _backBtn = MakeButton("", primary: false);
        _backBtn.Margin = new Thickness(0, 0, 8, 0);
        _backBtn.Click += (_, _) => { if (_step > 0) { _step--; RenderStep(); } };
        _nextBtn = MakeButton("", primary: true);
        _nextBtn.Click += (_, _) =>
        {
            if (_step < 3) { _step++; RenderStep(); }
            else
            {
                ApplyUsagePreset();
                _draft.SetupCompleted = true;
                DialogResult = true;
                Close();
            }
        };
        rightBtns.Children.Add(_backBtn);
        rightBtns.Children.Add(_nextBtn);
        footer.Children.Add(_skipBtn);
        footer.Children.Add(rightBtns);

        Grid.SetRow(_stepBadge, 0);
        Grid.SetRow(_titleText, 1);
        Grid.SetRow(_subtitleText, 2);
        Grid.SetRow(scroll, 3);
        Grid.SetRow(footer, 4);

        root.Children.Add(_stepBadge);
        root.Children.Add(_titleText);
        root.Children.Add(_subtitleText);
        root.Children.Add(scroll);
        root.Children.Add(footer);
        Content = root;

        RenderStep();
    }

    private string T(string en, string tr) => Strings.T(_draft.Language, en, tr);

    private void CopyBrushes(ResourceDictionary src)
    {
        foreach (string key in new[] { "Canvas", "Surface", "Field", "Ink", "Muted", "Line" })
        {
            if (src[key] is SolidColorBrush b) Resources[key] = b;
        }
    }

    private void ApplyLocalBrushes()
    {
        Background = (System.Windows.Media.Brush)Resources["Canvas"];
        Foreground = (System.Windows.Media.Brush)Resources["Ink"];
        if (_subtitleText != null) _subtitleText.Foreground = (System.Windows.Media.Brush)Resources["Muted"];
        if (_titleText != null) _titleText.Foreground = (System.Windows.Media.Brush)Resources["Ink"];
        foreach (var btn in new[] { _skipBtn, _backBtn })
        {
            if (btn == null) continue;
            btn.Background = (System.Windows.Media.Brush)Resources["Surface"];
            btn.Foreground = (System.Windows.Media.Brush)Resources["Ink"];
            btn.BorderBrush = (System.Windows.Media.Brush)Resources["Line"];
        }
    }

    private void UpdateThemeAndRedraw()
    {
        _onPreviewAppearance(_draft.Language, _draft.Theme);
        if (Owner != null) CopyBrushes(Owner.Resources);
        ApplyLocalBrushes();
        RenderStep();
    }

    private System.Windows.Controls.Button MakeButton(string text, bool primary, bool selected = false)
    {
        var btn = new System.Windows.Controls.Button
        {
            Content = text,
            Padding = new Thickness(16, 9, 16, 9),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? PrimaryBrush : (System.Windows.Media.Brush)Resources["Surface"],
            Foreground = primary ? System.Windows.Media.Brushes.White : (System.Windows.Media.Brush)Resources["Ink"],
            BorderBrush = selected ? AccentBrush : (primary ? PrimaryBrush : (System.Windows.Media.Brush)Resources["Line"]),
            BorderThickness = new Thickness(selected ? 2 : 1)
        };
        return btn;
    }

    private Border MakeOptionCard(string title, string desc, bool selected, Action onClick)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            Margin = new Thickness(0, 0, 0, 3)
        });
        stack.Children.Add(new TextBlock
        {
            Text = desc,
            FontSize = 12.5,
            Foreground = (System.Windows.Media.Brush)Resources["Muted"],
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0)
        });

        var border = new Border
        {
            Background = (System.Windows.Media.Brush)Resources["Surface"],
            BorderBrush = selected ? AccentBrush : (System.Windows.Media.Brush)Resources["Line"],
            BorderThickness = new Thickness(selected ? 2 : 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = stack
        };
        border.MouseLeftButtonUp += (_, _) => { onClick(); RenderStep(); };
        return border;
    }

    private void ApplyUsagePreset()
    {
        switch (_usageChoice)
        {
            case 0: // Daily standard
                _draft.ConnectionMode = "wifi";
                _draft.RoutingMode = "tun";
                _draft.SplitTunnelMode = "exclude";
                _draft.BypassApps = "";
                _draft.DataSaver = false;
                break;
            case 1: // USB Direct fastest
                _draft.ConnectionMode = "usb_rndis";
                _draft.RoutingMode = "tun";
                _draft.SplitTunnelMode = "exclude";
                _draft.BypassApps = "";
                _draft.DataSaver = false;
                break;
            case 2: // Gaming & Discord low latency
                _draft.RoutingMode = "tun";
                _draft.SplitTunnelMode = "exclude";
                _draft.BypassApps = "";
                _draft.Mtu = 1380;
                _draft.TunStack = "mixed";
                _draft.BlockAds = true;
                _draft.BypassLan = true;
                _draft.DataSaver = false;
                break;
            case 3: // SplitWire Discord + Browsers only
                _draft.RoutingMode = "tun";
                _draft.SplitTunnelMode = "include";
                _draft.BypassApps = SingBoxConfigBuilder.DiscordPresetApps + ", " + SingBoxConfigBuilder.BrowserPresetApps;
                _draft.DataSaver = false;
                break;
            case 4: // No Admin (System Proxy)
                _draft.RoutingMode = "proxy";
                _draft.DataSaver = false;
                break;
        }
    }

    private void RenderStep()
    {
        Title = T("FCarriers Quick Setup", "FCarriers Hızlı Kurulum");
        _stepBadge.Text = T($"Step {_step + 1} of 4", $"Adım {_step + 1} / 4");
        _skipBtn.Content = T("Skip setup", "Kurulumu atla");
        _backBtn.Content = T("Back", "Geri");
        _backBtn.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        _nextBtn.Content = _step == 3 ? T("Finish & Start", "Tamamla ve Başla") : T("Continue", "Devam et");
        _bodyPanel.Children.Clear();

        switch (_step)
        {
            case 0:
                _titleText.Text = T("Welcome to FCarriers", "FCarriers'e Hoş Geldiniz");
                _subtitleText.Text = T("Choose your language and look. You can change these anytime.", "Dilinizi ve görünümünüzü seçin. Bunları istediğiniz zaman değiştirebilirsiniz.");
                _bodyPanel.Children.Add(new TextBlock { Text = "Language / Dil", FontSize = 13, Foreground = (System.Windows.Media.Brush)Resources["Muted"], Margin = new Thickness(0, 4, 0, 6) });
                var langRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
                var enBtn = MakeButton("English", false, _draft.Language == "en");
                enBtn.Margin = new Thickness(0, 0, 10, 0);
                enBtn.Click += (_, _) => { _draft.Language = "en"; UpdateThemeAndRedraw(); };
                var trBtn = MakeButton("Türkçe", false, _draft.Language == "tr");
                trBtn.Click += (_, _) => { _draft.Language = "tr"; UpdateThemeAndRedraw(); };
                langRow.Children.Add(enBtn);
                langRow.Children.Add(trBtn);
                _bodyPanel.Children.Add(langRow);

                _bodyPanel.Children.Add(new TextBlock { Text = T("Theme", "Tema"), FontSize = 13, Foreground = (System.Windows.Media.Brush)Resources["Muted"], Margin = new Thickness(0, 4, 0, 6) });
                var themeRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                foreach (var (id, label) in new[] { ("system", T("System", "Sistem")), ("dark", T("Dark", "Koyu")), ("light", T("Light", "Açık")) })
                {
                    var tb = MakeButton(label, false, _draft.Theme == id);
                    tb.Margin = new Thickness(0, 0, 10, 0);
                    tb.Click += (_, _) => { _draft.Theme = id; UpdateThemeAndRedraw(); };
                    themeRow.Children.Add(tb);
                }
                _bodyPanel.Children.Add(themeRow);
                break;

            case 1:
                _titleText.Text = T("How simple should FCarriers be?", "FCarriers ne kadar sade olsun?");
                _subtitleText.Text = T("Pick the interface that feels most comfortable. You can switch modes anytime in Settings.", "Size en rahat gelen arayüzü seçin. Ayarlar'dan istediğiniz zaman geçiş yapabilirsiniz.");
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Simple Mode (Recommended)", "Basit Mod (Önerilen)"),
                    T("Clean, calm screen with everyday language — no technical jargon. Just Connect, Wi-Fi/USB, and basic controls.", "Sade ve anlaşılır ekran, teknik terim yok. Sadece Bağlan, Wi-Fi/USB seçimi ve temel ayarlar."),
                    _draft.SimpleMode,
                    () => _draft.SimpleMode = true));
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Advanced Mode (Power users)", "Gelişmiş Mod (Uzmanlar için)"),
                    T("Shows full network controls: DNS/DoH, MTU, TUN stack, SplitWire app picker, ad blocker, and detailed diagnostics.", "Tüm ağ kontrollerini gösterir: DNS/DoH, MTU, TUN yığını, SplitWire uygulama seçici, reklam engelleyici ve ayrıntılı tanılama."),
                    !_draft.SimpleMode,
                    () => _draft.SimpleMode = false));
                break;

            case 2:
                _titleText.Text = T("How will you use FCarriers?", "FCarriers'i nasıl kullanacaksınız?");
                _subtitleText.Text = T("We'll apply smart starting settings for you (Data Saver stays off by default).", "Sizin için en uygun başlangıç ayarlarını hazırlayalım (Veri Tasarrufu varsayılan kapalıdır).");
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Everyday Wireless (Wi-Fi Hotspot)", "Günlük Kablosuz Kullanım (Wi-Fi)"),
                    T("Share your phone's internet wirelessly to all apps on this PC.", "Telefonunuzun internetini bu bilgisayardaki tüm uygulamalara kablosuz paylaşır."),
                    _usageChoice == 0, () => _usageChoice = 0));
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Fastest Cable Connection (USB Direct, No ADB)", "En Hızlı Kablolu Bağlantı (USB Doğrudan, ADB'siz)"),
                    T("Uses a normal USB cable while charging — zero developer setup needed.", "Şarj ederken normal USB kablosu kullanır — geliştirici ayarı gerekmez."),
                    _usageChoice == 1, () => _usageChoice = 1));
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Gaming & Discord (Low Latency)", "Oyun ve Discord (Düşük Gecikme)"),
                    T("Tuned packet size (MTU 1380) and ad/telemetry blocker for smoother ping.", "Daha kararlı ping için optimize paket boyutu (MTU 1380) ve reklam engelleyici."),
                    _usageChoice == 2, () => _usageChoice = 2));
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Only Discord & Browsers (SplitWire Mode)", "Sadece Discord ve Tarayıcılar (SplitWire Modu)"),
                    T("Keeps your normal Wi-Fi/Ethernet for games & downloads; routes only Discord and browsers through your phone.", "Oyunlar ve indirmeler normal Wi-Fi/Ethernet'te kalır; sadece Discord ve tarayıcılar telefondan geçer."),
                    _usageChoice == 3, () => _usageChoice = 3));
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Work / School PC (No Admin Rights)", "İş / Okul Bilgisayarı (Yönetici İzni Yok)"),
                    T("System Proxy mode routes browsers through your phone with zero Administrator prompts.", "Sistem Proxy modu hiçbir yönetici izni istemeden tarayıcıları telefon üzerinden bağlar."),
                    _usageChoice == 4, () => _usageChoice = 4));
                break;

            case 3:
                _titleText.Text = T("You're all set!", "Her şey hazır!");
                _subtitleText.Text = T("You can re-run this setup wizard or reset everything to defaults anytime in Settings.", "Bu kurulum sihirbazını istediğiniz zaman Ayarlar'dan tekrar açabilir veya tüm ayarları sıfırlayabilirsiniz.");
                string modeName = _draft.SimpleMode ? T("Simple Mode", "Basit Mod") : T("Advanced Mode", "Gelişmiş Mod");
                string presetSummary = _usageChoice switch
                {
                    1 => T("USB Direct (No ADB)", "USB Doğrudan (ADB'siz)"),
                    2 => T("Gaming & Discord (Low Latency)", "Oyun ve Discord (Düşük Gecikme)"),
                    3 => T("SplitWire (Discord & Browsers only)", "SplitWire (Sadece Discord ve Tarayıcılar)"),
                    4 => T("System Proxy (No Admin)", "Sistem Proxy (Yönetici İzni Yok)"),
                    _ => T("Everyday Wireless (Wi-Fi Hotspot)", "Günlük Kablosuz (Wi-Fi)")
                };
                _bodyPanel.Children.Add(MakeOptionCard(
                    T("Summary of your setup", "Kurulum özeti"),
                    T($"• Interface: {modeName}\n• Starting setup: {presetSummary}\n• Data Saver: Off by default\n\nTip: Install the Background Service once in Settings so Windows won't ask for admin permission on every Connect.",
                      $"• Arayüz: {modeName}\n• Başlangıç profili: {presetSummary}\n• Veri Tasarrufu: Varsayılan kapalı\n\nİpucu: Ayarlar'dan Arka Plan Hizmetini bir kez kurarsanız her Bağlan tıklamasında Windows yönetici onayı sormaz."),
                    true, () => { }));
                break;
        }
    }
}
