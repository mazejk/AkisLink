using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AkisLink.Desktop;

public sealed class TrayPopupWindow : Window
{
    public TextBlock StatusText { get; }
    public System.Windows.Controls.Button OpenButton { get; }
    public System.Windows.Controls.Button ActionButton { get; }
    public System.Windows.Controls.Button QuitButton { get; }

    public TrayPopupWindow(ResourceDictionary sharedResources, Action onOpen, Action onAction, Action onQuit)
    {
        Width = 310;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 14;
        Resources = sharedResources;

        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18)
        };
        border.SetResourceReference(Border.BackgroundProperty, "Canvas");
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        border.SetResourceReference(TextElement.ForegroundProperty, "Ink");

        var panel = new StackPanel();
        border.Child = panel;
        Content = border;

        panel.Children.Add(new TextBlock
        {
            Text = "FCarriers",
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 2)
        });

        StatusText = new TextBlock
        {
            Text = "",
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(StatusText);

        OpenButton = new System.Windows.Controls.Button { HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 4) };
        OpenButton.Click += (_, _) => onOpen();
        panel.Children.Add(OpenButton);

        ActionButton = new System.Windows.Controls.Button
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 4, 0, 4),
            Background = (System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#1277C7")!,
            Foreground = System.Windows.Media.Brushes.White
        };
        ActionButton.Click += (_, _) => onAction();
        panel.Children.Add(ActionButton);

        QuitButton = new System.Windows.Controls.Button { HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 0) };
        QuitButton.Click += (_, _) => onQuit();
        panel.Children.Add(QuitButton);

        Deactivated += (_, _) => Hide();
    }
}
