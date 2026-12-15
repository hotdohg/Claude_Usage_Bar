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

    /// <summary>위젯 바로 위(작업표시줄 위쪽)에 띄움. rect는 물리 픽셀.</summary>
    internal void ShowNear(Native.RECT widget)
    {
        double scale = Native.TaskbarDpiScale();
        Refresh();
        Show();
        UpdateLayout();

        var wa = SystemParameters.WorkArea;                 // DIP
        double cx = (widget.Left + widget.Right) / 2.0 / scale;
        double left = Math.Clamp(cx - ActualWidth / 2, wa.Left, wa.Right - ActualWidth);
        double top = widget.Top / scale > wa.Top + wa.Height / 2
            ? widget.Top / scale - ActualHeight              // 아래쪽 작업표시줄 → 위로 펼침
            : widget.Bottom / scale;                         // 위쪽 작업표시줄 → 아래로 펼침
        Left = left;
        Top = Math.Max(wa.Top, Math.Min(top, wa.Bottom - ActualHeight));
        Activate();
    }
}
