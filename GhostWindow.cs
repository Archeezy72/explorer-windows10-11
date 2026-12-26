using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

/// <summary>Подпись, которая едет за курсором во время перетаскивания.</summary>
internal sealed class GhostWindow : Window
{
    private readonly TextBlock _text = new() { MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis };

    public GhostWindow(FrameworkElement owner, ImageSource? icon)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = IsHitTestVisible = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        _text.Foreground = (Brush)owner.FindResource("Fg");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon != null) row.Children.Add(new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(_text);
        Content = new Border
        {
            Background = (Brush)owner.FindResource("Bg"),
            BorderBrush = (Brush)owner.FindResource("Accent"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Child = row,
        };
        SourceInitialized += (_, _) =>
            AddExStyle(new WindowInteropHelper(this).Handle, 0x20 | 0x80 | 0x08000000); // сквозное, без Alt+Tab, без фокуса
    }

    public void Follow(POINT p, string text)
    {
        _text.Text = text;
        SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), new IntPtr(-1), p.X + 14, p.Y + 14, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        if (!IsVisible) Show();
    }
}
