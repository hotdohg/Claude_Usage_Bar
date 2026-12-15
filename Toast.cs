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

    public static void Show(string title, string body, string kind)
    {
        _current?.Close();
        _current = new Toast(title, body, kind);
        _current.Closed += (_, _) => _current = null;
        _current.Present();
    }

    private Toast(string title, string body, string kind)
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
            Close();
            var w = App.Widgets.All.FirstOrDefault();
            if (w is not null) App.ToggleDetail(w);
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
        var anchor = App.Widgets.All.FirstOrDefault();
        if (anchor?.CurrentBar is { } bar)
        {
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bar.MonitorRect.Left + 10, bar.MonitorRect.Top + 10, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            UpdateLayout();
            Native.GetWindowRect(hwnd, out var me);
            var wr = anchor.Placed;
            var m = bar.MonitorRect;
            int x = Math.Clamp(wr.Right - me.Width, m.Left, m.Right - me.Width);
            bool bottom = bar.Band.Top > m.Top + m.Height / 2;
            int y = bottom ? wr.Top - me.Height : wr.Bottom;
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
