using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>
/// 바 모양 사용량 표시 (미니 차트 + 5h/7d 막대). 작업표시줄 위젯과 "작게" 떠 있는 위젯이 같이 씀.
/// </summary>
public partial class UsageBarView : UserControl
{
    private readonly UsageService _svc = UsageService.Instance;
    private Theme _theme = Theme.Current();

    /// <summary>떠 있는 위젯이면 배경판을 항상 깔아 줌 (바탕화면 위에서도 글자가 보이게).</summary>
    public bool Floating { get; set; }

    public UsageBarView()
    {
        InitializeComponent();
        MouseEnter += (_, _) => HoverBg.Background = Draw.Alpha(_theme.IsLight ? Colors.Black : Colors.White, 0x14);
        MouseLeave += (_, _) => HoverBg.Background = Brushes.Transparent;
    }

    /// <summary>설정에 따른 위젯 폭(DIP)과 차트·막대 폭.</summary>
    public static (double width, double chart, double bar) Dims()
    {
        var s = Settings.Current;
        bool chart = s.MiniChart != "none";
        return s.Size switch
        {
            "compact" => (chart ? 168 : 130, chart ? 36 : 0, 30),
            "wide" => (chart ? 280 : 220, chart ? 90 : 0, 64),
            _ => (chart ? 204 : 160, chart ? 44 : 0, 40),
        };
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        _theme = Theme.Current();
        var (_, chart, bar) = Dims();

        ColChart.Width = new GridLength(chart);
        Spark.Visibility = chart > 0 ? Visibility.Visible : Visibility.Collapsed;
        ColBar.Width = new GridLength(bar);
        ColReset.Width = s.ShowResetTime ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ResetSession.Visibility = ResetWeekly.Visibility = s.ShowResetTime ? Visibility.Visible : Visibility.Collapsed;
        RowWeekly.Height = new GridLength(s.ShowWeeklyRow ? 17 : 0);
        var weekly = s.ShowWeeklyRow ? Visibility.Visible : Visibility.Collapsed;
        LblWeekly.Visibility = TrackWeekly.Visibility = PctWeekly.Visibility = weekly;
        WarnWeekly.Visibility = s.ShowWeeklyRow ? Visibility.Hidden : Visibility.Collapsed;
        ResetWeekly.Visibility = s.ShowWeeklyRow && s.ShowResetTime ? Visibility.Visible : Visibility.Collapsed;

        Plate.Background = _theme.Plate ?? (Floating ? _theme.FloatingPlate : Brushes.Transparent);
        Plate.Margin = Floating ? new Thickness(0) : new Thickness(2, 4, 2, 4);
        foreach (var tb in new[] { LblSession, LblWeekly, ResetSession, ResetWeekly })
            tb.Foreground = _theme.TextSecondary;
        PctSession.Foreground = PctWeekly.Foreground = _theme.TextPrimary;
        TrackSession.Background = TrackWeekly.Background = _theme.Track;
        BarSession.Background = _theme.SessionBrush;
        BarWeekly.Background = _theme.WeeklyBrush;
        LblSession.Text = s.ValueMode == "remaining" ? "5h↓" : "5h";
        LblWeekly.Text = s.ValueMode == "remaining" ? "7d↓" : "7d";
        RenderValues();
    }

    public void RenderValues()
    {
        var snap = _svc.Last;
        SetRow(snap?.FiveHour, BarSession, PctSession, WarnSession, ResetSession);
        if (Settings.Current.ShowWeeklyRow) SetRow(snap?.SevenDay, BarWeekly, PctWeekly, WarnWeekly, ResetWeekly);

        var s = Settings.Current;
        Spark.Theme = _theme;
        Spark.Samples = _svc.History.Samples;
        Spark.Mode = s.MiniChart;
        Spark.Weekly = s.MiniSeries == "weekly";
        Spark.WindowEnd = snap?.FiveHour?.ResetsAt;
        Spark.HasError = _svc.LastError is not null && snap is null;
        Spark.InvalidateVisual();

        if (_svc.Status is { IsOk: false } st)
        {
            StatusMark.Visibility = Visibility.Visible;
            StatusMark.Foreground = st.Indicator is "major" or "critical" ? _theme.Critical : _theme.Warning;
        }
        else StatusMark.Visibility = Visibility.Collapsed;
    }

    private void SetRow(UsageWindow? w, Border bar, TextBlock pct, TextBlock warn, TextBlock reset)
    {
        var s = Settings.Current;
        double used = w?.Utilization ?? 0;
        double shown = s.Shown(used);
        double track = ((FrameworkElement)bar.Parent).ActualWidth;
        if (track <= 0) track = Dims().bar;
        bar.Width = w is null ? 0 : Math.Max(shown > 0 ? 3 : 0, Math.Clamp(shown, 0, 100) / 100 * track);
        pct.Text = Fmt.Shown(w?.Utilization);
        reset.Text = s.ShowResetTime ? Fmt.Short(w?.ResetsAt) : "";

        if (w is not null && used >= s.WarnAt)
        {
            warn.Visibility = Visibility.Visible;
            warn.Foreground = _theme.StatusFor(used);
        }
        else if (warn.Visibility != Visibility.Collapsed) warn.Visibility = Visibility.Hidden;
    }

    /// <summary>위젯 공통 툴팁. hint = 마지막 줄 조작 안내.</summary>
    public static string Tooltip(string hint)
    {
        var svc = UsageService.Instance;
        var lines = new List<string> { "Claude 사용량" };
        if (svc.Last is { } s)
        {
            lines.Add($"5시간 세션  {Fmt.Pct(s.FiveHour?.Utilization)} 사용 · 리셋 {Fmt.Long(s.FiveHour?.ResetsAt)}");
            lines.Add($"7일 주간    {Fmt.Pct(s.SevenDay?.Utilization)} 사용 · 리셋 {Fmt.Long(s.SevenDay?.ResetsAt)}");
            lines.Add($"갱신 {s.FetchedAt:HH:mm} · {svc.SourceLabel}");
        }
        if (svc.Status is { IsOk: false } st) lines.Add($"⚠ Claude 상태: {st.Korean}");
        if (svc.LastError is not null) lines.Add("⚠ " + svc.LastError);
        lines.Add(svc.NeedsLogin && svc.Last is null ? "클릭: claude.ai 로그인" : hint);
        return string.Join(Environment.NewLine, lines);
    }
}
