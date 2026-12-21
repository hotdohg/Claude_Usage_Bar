using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ClaudeUsageBar;

public partial class DetailWindow : Window
{
    private readonly UsageService _svc = UsageService.Instance;
    private ChartRange _range;
    private Theme _theme = Theme.Current();

    public DetailWindow()
    {
        InitializeComponent();
        FontFamily = UiFont.Family;
        _range = Enum.TryParse<ChartRange>(Settings.Current.DetailRange, out var r) ? r : ChartRange.Session;
        ApplyTheme();
    }

    public void ApplyTheme()
    {
        var t = _theme = Theme.Current();
        FontFamily = UiFont.Family;
        Card.Background = t.Surface;
        Card.BorderBrush = t.Border;
        Foreground = t.TextPrimary;
        foreach (var tb in new[] { TitleText, LegSession, LegWeekly, V1, V2, V3, V4 }) tb.Foreground = t.TextPrimary;
        foreach (var tb in new[] { Updated, K1, K2, K3, K4, Others }) tb.Foreground = t.TextSecondary;
        Error.Foreground = t.Critical;
        SwSession.Background = t.SessionBrush;
        SwWeekly.Background = t.WeeklyBrush;
        foreach (var b in new[] { BtnClaude, BtnRefresh, BtnBriefing, BtnSettings })
        {
            b.Background = Brushes.Transparent;
            b.BorderBrush = t.Border;
            b.Foreground = t.TextPrimary;
        }
        Chart.Theme = t;
        StyleChips();
        Refresh();
    }

    private void StyleChips()
    {
        foreach (var (b, r) in new[] { (BtnSession, ChartRange.Session), (BtnDay, ChartRange.Day), (BtnWeek, ChartRange.Week) })
        {
            bool on = r == _range;
            b.Background = on ? _theme.TextPrimary : Brushes.Transparent;
            b.Foreground = on ? _theme.Surface : _theme.TextSecondary;
            b.BorderBrush = on ? _theme.TextPrimary : _theme.Border;
        }
    }

    private static string Leg(double? used) =>
        used is null ? "--" : Settings.Current.ValueMode == "remaining"
            ? $"{Fmt.Pct(100 - used)} 남음" : $"{Fmt.Pct(used)} 사용";

    public void Refresh()
    {
        var s = _svc.Last;
        var st = Settings.Current;
        var history = _svc.History.Samples;

        Updated.Text = s is null ? "" : $"갱신 {s.FetchedAt:HH:mm}";
        LegSession.Text = $"5시간 세션 {Leg(s?.FiveHour?.Utilization)}";
        LegWeekly.Text = $"7일 주간 {Leg(s?.SevenDay?.Utilization)}";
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

        if (!st.CheckStatus) V4.Text = "확인 안 함 (설정에서 켤 수 있음)";
        else if (_svc.Status is { } cs)
            V4.Text = cs.IsOk ? "정상 운영 중"
                : $"⚠ {cs.Korean}" + (cs.Incidents.Count > 0 ? $" — {cs.Incidents[0]}" : "");
        else V4.Text = "확인 중…";

        if (s is { Others.Count: > 0 })
        {
            Others.Text = "기타 한도: " + string.Join(" · ",
                s.Others.Select(o => $"{Fmt.FriendlyKey(o.Key)} {Fmt.Pct(o.Utilization)}"));
            Others.Visibility = Visibility.Visible;
        }
        else Others.Visibility = Visibility.Collapsed;

        if (_svc.LastError is { } err)
        {
            Error.Text = "⚠ " + err;
            Error.Visibility = Visibility.Visible;
        }
        else Error.Visibility = Visibility.Collapsed;

        Chart.Samples = history;
        Chart.Range = _range;
        Chart.SessionReset = s?.FiveHour?.ResetsAt;
        Chart.ProjectedAtReset = _range == ChartRange.Session && st.ShowProjection ? proj?.ProjectedAtReset : null;
        Chart.ThresholdLine = st.ShowThresholdLine ? st.WarnAt : null;
        Chart.InvalidateVisual();
    }

    private void OnRange(object sender, RoutedEventArgs e)
    {
        _range = Enum.Parse<ChartRange>((string)((Button)sender).Tag);
        StyleChips();
        Refresh();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        await _svc.RefreshAsync();
        await _svc.RefreshStatusAsync();
    }

    private void OnClaude(object sender, RoutedEventArgs e) { Hide(); App.OpenClaude(); }
    private void OnBriefing(object sender, RoutedEventArgs e) { Hide(); App.ShowBriefing(); }
    private void OnSettings(object sender, RoutedEventArgs e) { Hide(); App.ShowSettings(); }

    /// <summary>위젯 바로 위(작업표시줄 위쪽)에 띄움. 좌표는 모두 물리 픽셀, 위젯이 있는 모니터 기준.</summary>
    internal void ShowNear(Bar bar, Native.RECT widget)
    {
        Refresh();
        Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bar.MonitorRect.Left + 10, bar.MonitorRect.Top + 10, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        UpdateLayout();
        Native.GetWindowRect(hwnd, out var me);

        var m = bar.MonitorRect;
        int x = (widget.Left + widget.Right) / 2 - me.Width / 2;
        // 위에 자리가 있으면 위로, 없으면 아래로 (아래쪽 작업표시줄·떠 있는 위젯 모두)
        int y = widget.Top - me.Height >= m.Top ? widget.Top - me.Height : widget.Bottom;
        x = Math.Clamp(x, m.Left, Math.Max(m.Left, m.Right - me.Width));
        y = Math.Clamp(y, m.Top, Math.Max(m.Top, m.Bottom - me.Height));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE);
        Activate();
    }
}
