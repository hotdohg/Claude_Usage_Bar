using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>
/// 위젯 위에 잠깐 뜨는 알림 카드. 클릭하면 상세 차트.
/// 여러 개가 오면 위로 쌓임 (새 알림이 위젯 바로 위, 먼저 온 건 그 위). 같은 알림은 다시 띄우지 않고 시간만 늘림. 최대 4개.
/// </summary>
internal sealed class Toast : Window
{
    private static readonly List<Toast> Open = new();
    private const int MaxOpen = 4;
    private readonly DispatcherTimer _timer = new();
    private readonly string _key;
    private IntPtr _hwnd;

    /// <param name="keep">중요한 알림(타이머·사용량·퇴근·업데이트): 자리를 비운 사이면 Windows 알림 센터에도 남김.</param>
    public static void Show(string title, string body, string kind, Action? onClick = null, bool keep = false)
    {
        if (keep && Settings.Current.NotifyCenterAway && (WorkService.Instance.IsAway || Native.IdleTime() > TimeSpan.FromMinutes(2)))
            App.CenterNotify(title, body, onClick);
        var key = title + "\n" + body;
        if (Open.FirstOrDefault(x => x._key == key) is { } same)
        {
            same._timer.Stop();
            same._timer.Start();
            return;
        }
        while (Open.Count >= MaxOpen) Open[0].Close();
        var t = new Toast(title, body, kind, onClick, key);
        t.Closed += (_, _) => { Open.Remove(t); Restack(); };
        Open.Add(t);
        t.Present();
    }

    private Toast(string title, string body, string kind, Action? onClick, string key)
    {
        _key = key;
        Left = -32000; Top = -32000;   // 자리 잡기 전에 엉뚱한 곳에 잠깐 보이지 않게
        var t = Theme.Current();
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = UiFont.Family;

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
        _hwnd = new WindowInteropHelper(this).Handle;
        Restack();
        _timer.Start();
    }

    /// <summary>열린 알림을 위젯 옆에 차례로 쌓음 (새 것이 위젯 가까이).</summary>
    private static void Restack()
    {
        var list = Open.Where(t => t._hwnd != IntPtr.Zero).ToList();
        if (list.Count == 0) return;
        var anchor = App.PopupAnchor();
        Native.RECT m, wr;
        if (anchor is { } a) { m = a.bar.MonitorRect; wr = a.rect; }
        else
        {
            // 위젯이 없으면 주 모니터 작업 영역 오른쪽 아래
            var bars = Native.GetBars();
            var b = bars.FirstOrDefault(x => x.IsPrimary) ?? bars.FirstOrDefault();
            if (b is null) return;
            m = Native.WorkArea(b.Monitor);
            wr = new Native.RECT { Left = m.Right, Right = m.Right, Top = m.Bottom, Bottom = m.Bottom };
        }
        // 위로 쌓을 자리가 모자라면(작업표시줄이 위에 있을 때 등) 아래로
        int total = 0;
        foreach (var t in list) { t.UpdateLayout(); Native.GetWindowRect(t._hwnd, out var r); total += r.Height; }
        bool up = wr.Top - total >= m.Top || wr.Bottom + total > m.Bottom;
        int edge = up ? wr.Top : wr.Bottom;
        for (int i = list.Count - 1; i >= 0; i--)   // 새 것부터
        {
            var t = list[i];
            Native.GetWindowRect(t._hwnd, out var me);
            int x = Math.Clamp(wr.Right - me.Width, m.Left, Math.Max(m.Left, m.Right - me.Width));
            int y = up ? edge - me.Height : edge;
            Native.SetWindowPos(t._hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            edge = up ? y : y + me.Height;
        }
    }
}
