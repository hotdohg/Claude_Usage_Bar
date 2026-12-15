using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClaudeUsageBar;

public partial class DetailWindow : Window
{
    private readonly TaskbarWindow _owner;
    private ChartRange _range = ChartRange.Session;

    public DetailWindow(TaskbarWindow owner)
    {
        _owner = owner;
        InitializeComponent();
        ApplyTheme();
    }

    public void ApplyTheme()
    {
        var t = _owner.CurrentTheme;
        Card.Background = t.Surface;
        Card.BorderBrush = t.Border;
        Foreground = t.TextPrimary;
        foreach (var tb in new[] { TitleText, LegSession, LegWeekly, V1, V2, V3 }) tb.Foreground = t.TextPrimary;
        foreach (var tb in new[] { Updated, K1, K2, K3, Others }) tb.Foreground = t.TextSecondary;
        Error.Foreground = t.Critical;
        SwSession.Background = t.SessionBrush;
        SwWeekly.Background = t.WeeklyBrush;
        BtnRefresh.Background = Brushes.Transparent;
        BtnRefresh.BorderBrush = t.Border;
        BtnRefresh.Foreground = t.TextPrimary;
        Chart.Theme = t;
        StyleChips();
        Refresh();
    }

    private void StyleChips()
    {
        var t = _owner.CurrentTheme;
        foreach (var (b, r) in new[] { (BtnSession, ChartRange.Session), (BtnDay, ChartRange.Day), (BtnWeek, ChartRange.Week) })
        {
            bool on = r == _range;
            b.Background = on ? t.TextPrimary : Brushes.Transparent;
            b.Foreground = on ? t.Surface : t.TextSecondary;
            b.BorderBrush = on ? t.TextPrimary : t.Border;
        }
    }

    public void Refresh()
    {
        var s = _owner.Last;
        var history = _owner.History.Samples;

        Updated.Text = s is null ? "" : $"갱신 {s.FetchedAt:HH:mm}";
        LegSession.Text = $"5시간 세션 {Fmt.Pct(s?.FiveHour?.Utilization)}";
        LegWeekly.Text = $"7일 주간 {Fmt.Pct(s?.SevenDay?.Utilization)}";
        V1.Text = Fmt.Long(s?.FiveHour?.ResetsAt);
        V2.Text = Fmt.Long(s?.SevenDay?.ResetsAt);

        var proj = Projection.ForSession(history, s?.FiveHour?.ResetsAt);
        if (proj is null)
            V3.Text = "기록이 쌓이면 계산돼요 (최근 1시간 사용 속도 기준)";
        else if (proj.HitsLimitAt is { } hit)
            V3.Text = $"⚠ 지금 속도(시간당 +{proj.PerHour:0}%)면 {hit.ToLocalTime():HH:mm}에 세션 한도 도달 — 리셋보다 먼저";
        else if (proj.PerHour < 0.5)
            V3.Text = "최근 1시간 사용 거의 없음";
        else
            V3.Text = $"지금 속도(시간당 +{proj.PerHour:0}%)면 리셋 때 약 {proj.ProjectedAtReset:0}% — 여유 있음";

        if (s is { Others.Count: > 0 })
        {
            Others.Text = "기타 한도: " + string.Join(" · ",
                s.Others.Select(o => $"{Fmt.FriendlyKey(o.Key)} {Fmt.Pct(o.Utilization)}"));
            Others.Visibility = Visibility.Visible;
        }
        else Others.Visibility = Visibility.Collapsed;

        if (_owner.LastError is { } err)
        {
            Error.Text = "⚠ " + err;
            Error.Visibility = Visibility.Visible;
        }
        else Error.Visibility = Visibility.Collapsed;

        Chart.Samples = history;
        Chart.Range = _range;
        Chart.SessionReset = s?.FiveHour?.ResetsAt;
        Chart.ProjectedAtReset = _range == ChartRange.Session ? proj?.ProjectedAtReset : null;
        Chart.InvalidateVisual();
    }

    private void OnRange(object sender, RoutedEventArgs e)
    {
        _range = Enum.Parse<ChartRange>((string)((Button)sender).Tag);
        StyleChips();
        Refresh();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await _owner.RefreshAsync();

    /// <summary>위젯 바로 위(작업표시줄 위쪽)에 띄움. 좌표는 모두 물리 픽셀, 위젯이 있는 모니터 기준.</summary>
    internal void ShowNear(Bar bar, Native.RECT widget)
    {
        Refresh();
        Show();
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;

        // 1) 먼저 대상 모니터로 옮겨서 그 모니터 DPI로 크기가 정해지게 함
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bar.MonitorRect.Left + 10, bar.MonitorRect.Top + 10, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        UpdateLayout();
        Native.GetWindowRect(hwnd, out var me);

        // 2) 위젯 가운데 위/아래에 배치, 모니터 밖으로 안 나가게
        var m = bar.MonitorRect;
        int x = (widget.Left + widget.Right) / 2 - me.Width / 2;
        bool taskbarAtBottom = bar.Band.Top > m.Top + m.Height / 2;
        int y = taskbarAtBottom ? widget.Top - me.Height : widget.Bottom;
        x = Math.Clamp(x, m.Left, Math.Max(m.Left, m.Right - me.Width));
        y = Math.Clamp(y, m.Top, Math.Max(m.Top, m.Bottom - me.Height));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE);
        Activate();
    }
}
