using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>위젯 위에 잠깐 뜨는 알림 카드. 클릭하면 상세 차트.</summary>
internal sealed class Toast : Window
{
    private static Toast? _current;
    private readonly DispatcherTimer _timer = new();

    public static void Show(string title, string body, string kind, Action? onClick = null)
    {
        _current?.Close();
        _current = new Toast(title, body, kind, onClick);
        _current.Closed += (_, _) => _current = null;
        _current.Present();
    }

    private Toast(string title, string body, string kind, Action? onClick)
    {
        var t = Theme.Current();
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var (glyph, color) = kind switch
        {
            "critical" => ("⚠", t.Critical),
            "warn" => ("⚠", t.Warning),
            "good" => ("✓", t.Good),
            _ => ("ℹ", t.TextSecondary),
        };

        var icon = new TextBlock { Text = glyph, FontSize = 16, Foreground = color, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        var text = new StackPanel { MaxWidth = 280 };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = t.TextPrimary });
        text.Children.Add(new TextBlock { Text = body, FontSize = 12, Foreground = t.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);

        Content = new Border
        {
            Background = t.Surface, BorderBrush = t.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 16, 12), Margin = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35 },
            Child = row, Cursor = System.Windows.Input.Cursors.Hand,
        };

        MouseLeftButtonUp += (_, _) =>
        {
            if (onClick is not null) { Close(); onClick(); return; }
            Close();
            if (App.PopupAnchor() is { } a) App.ToggleDetail(a.bar, a.rect);
            else App.ShowDetailAtCursor();
        };
        _timer.Interval = TimeSpan.FromSeconds(Settings.Current.NotifySeconds);
        _timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
    }

    private void Present()
    {
        base.Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (App.PopupAnchor() is { } anchor)
        {
            var bar = anchor.bar;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bar.MonitorRect.Left + 10, bar.MonitorRect.Top + 10, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            UpdateLayout();
            Native.GetWindowRect(hwnd, out var me);
            var wr = anchor.rect;
            var m = bar.MonitorRect;
            int x = Math.Clamp(wr.Right - me.Width, m.Left, m.Right - me.Width);
            int y = wr.Top - me.Height >= m.Top ? wr.Top - me.Height : wr.Bottom;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth;
            Top = wa.Bottom - ActualHeight;
        }
        _timer.Start();
    }
}
