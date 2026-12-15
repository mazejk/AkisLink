using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AkisLink.Core.Engine;
using AkisLink.Core.Localization;

namespace AkisLink.Desktop;

/// <summary>
/// Clean, themed modal dialog listing running Windows desktop apps + popular SplitWire apps
/// so users can pick split-tunnel apps with checkboxes instead of typing .exe names by hand.
/// </summary>
public sealed class AppPickerWindow : Window
{
    private static readonly HashSet<string> NoiseProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss.exe", "csrss.exe", "wininit.exe", "services.exe",
        "lsass.exe", "svchost.exe", "fontdrvhost.exe", "winlogon.exe", "dwm.exe", "sihost.exe",
        "taskhostw.exe", "conhost.exe", "RuntimeBroker.exe", "SearchIndexer.exe", "ctfmon.exe",
        "spoolsv.exe", "WmiPrvSE.exe", "dllhost.exe", "audiodg.exe", "Memory Compression",
        "FCarriers.exe", "FCarriers.Service.exe", "AkisLink.exe", "AkisLink.Service.exe", "sing-box.exe"
    };

    private static readonly string[] SuggestedApps =
    [
        "Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe",
        "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "opera_gx.exe", "vivaldi.exe",
        "steam.exe", "RobloxPlayerBeta.exe", "Spotify.exe", "Telegram.exe", "WhatsApp.exe"
    ];

    private readonly StackPanel _listPanel;
    private readonly System.Windows.Controls.TextBox _filterBox;
    private readonly Dictionary<string, System.Windows.Controls.CheckBox> _checks = new(StringComparer.OrdinalIgnoreCase);

    public string SelectedAppsCsv { get; private set; } = "";

    public AppPickerWindow(ResourceDictionary themeResources, string lang, string existingCsv)
    {
        string T(string en, string tr) => Strings.T(lang, en, tr);

        Title = T("Pick apps for split tunneling", "Bölünmüş tünel için uygulama seçin");
        Width = 460;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13.5;

        foreach (string key in new[] { "Canvas", "Surface", "Field", "Ink", "Muted", "Line" })
        {
            if (themeResources[key] is SolidColorBrush b) Resources[key] = b;
        }
        Background = (System.Windows.Media.Brush)Resources["Canvas"];
        Foreground = (System.Windows.Media.Brush)Resources["Ink"];

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(existingCsv))
        {
            foreach (string rawPart in existingCsv.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    foreach (string app in SettingsStore.ParseAndValidateBypassApps(rawPart)) existing.Add(app);
                }
                catch { }
            }
        }

        var candidates = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string a in existing) candidates.Add(a);
        foreach (string a in SuggestedApps) candidates.Add(a);
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    string exe = proc.ProcessName + ".exe";
                    if (!NoiseProcesses.Contains(exe) && !NoiseProcesses.Contains(proc.ProcessName))
                    {
                        // Only list process names that pass SettingsStore validation so Apply + Save never rejects them.
                        string[] validated = SettingsStore.ParseAndValidateBypassApps(exe);
                        if (validated.Length == 1) candidates.Add(validated[0]);
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }
        }
        catch { }

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hint = new TextBlock
        {
            Text = T("Check the apps you want in your split-tunnel list:", "Bölünmüş tünel listenize eklemek istediğiniz uygulamaları işaretleyin:"),
            Foreground = (System.Windows.Media.Brush)Resources["Muted"],
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(hint, 0);
        root.Children.Add(hint);

        _filterBox = new System.Windows.Controls.TextBox
        {
            Background = (System.Windows.Media.Brush)Resources["Field"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            BorderBrush = (System.Windows.Media.Brush)Resources["Line"],
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 10)
        };
        _filterBox.TextChanged += (_, _) => ApplyFilter();
        Grid.SetRow(_filterBox, 1);
        root.Children.Add(_filterBox);

        _listPanel = new StackPanel();
        foreach (string exe in candidates)
        {
            var cb = new System.Windows.Controls.CheckBox
            {
                Content = exe,
                IsChecked = existing.Contains(exe),
                Foreground = (System.Windows.Media.Brush)Resources["Ink"],
                Margin = new Thickness(4, 4, 4, 4)
            };
            _checks[exe] = cb;
            _listPanel.Children.Add(cb);
        }

        var listBorder = new Border
        {
            Background = (System.Windows.Media.Brush)Resources["Surface"],
            BorderBrush = (System.Windows.Media.Brush)Resources["Line"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _listPanel }
        };
        Grid.SetRow(listBorder, 2);
        root.Children.Add(listBorder);

        var footer = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancelBtn = new System.Windows.Controls.Button
        {
            Content = T("Cancel", "İptal"),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Background = (System.Windows.Media.Brush)Resources["Surface"],
            Foreground = (System.Windows.Media.Brush)Resources["Ink"],
            BorderBrush = (System.Windows.Media.Brush)Resources["Line"]
        };
        cancelBtn.Click += (_, _) => { DialogResult = false; Close(); };

        var okBtn = new System.Windows.Controls.Button
        {
            Content = T("Apply selection", "Seçimi uygula"),
            Padding = new Thickness(14, 7, 14, 7),
            Background = (SolidColorBrush)new BrushConverter().ConvertFromString("#1277C7")!,
            Foreground = System.Windows.Media.Brushes.White,
            BorderThickness = new Thickness(0)
        };
        okBtn.Click += (_, _) =>
        {
            SelectedAppsCsv = string.Join(", ", _checks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key));
            DialogResult = true;
            Close();
        };
        footer.Children.Add(cancelBtn);
        footer.Children.Add(okBtn);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = root;
    }

    private void ApplyFilter()
    {
        string q = _filterBox.Text.Trim();
        foreach (var (name, cb) in _checks)
        {
            cb.Visibility = string.IsNullOrEmpty(q) || name.Contains(q, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }
}
