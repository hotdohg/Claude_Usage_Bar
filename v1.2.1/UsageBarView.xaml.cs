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

    /// <summary>
    /// 설정에 따른 위젯 폭(DIP)과 칸 폭. 리셋 시간 칸("1h52m", "5d23h")이 잘리지 않게
    /// 작게 모드는 막대·% 칸을 줄이고 전체 폭을 조금 늘림.
    /// withWork = 작업표시줄 위젯의 퇴근·점심 칸 포함.
    /// </summary>
    public static (double width, double chart, double bar, double pct, double warn, double work) Dims(bool withWork = false)
    {
        var s = Settings.Current;
        bool chart = s.MiniChart != "none";
        bool reset = s.ShowResetTime;
        var (w, c, b, p, wa, wk) = s.Size switch
        {
            "compact" => (chart ? 150.0 : 114.0, chart ? 34.0 : 0.0, 28.0, 30.0, 10.0, 96.0),
            "wide" => (chart ? 250.0 : 190.0, chart ? 90.0 : 0.0, 64.0, 34.0, 12.0, 116.0),
            _ => (chart ? 180.0 : 136.0, chart ? 44.0 : 0.0, 40.0, 34.0, 12.0, 104.0),
        };
        // 칸 폭은 고른 글꼴로 실제 글자 폭을 재서 모자라면 늘림 (글꼴·표기를 바꿔도 "1H5"처럼 잘리지 않게)
        double pNeed = Math.Ceiling(UiFont.Measure("100%", 11, bold: true)) + 2;
        if (pNeed > p) { w += pNeed - p; p = pNeed; }
        if (reset) w += Math.Max(42, Math.Ceiling(UiFont.Measure("23h59m", 11)) + 6);   // 리셋 시간 칸 (최장 "23h59m"/"6d23h")
        bool work = withWork && WorkVisible();
        if (work) wk = Math.Max(wk, WorkColumnNeed());
        if (withWork && !UsageVisible()) return (wk + 16, 0, b, p, wa, wk);   // 작업표시줄: 근무 줄만
        return (w + (work ? wk : 0), c, b, p, wa, work ? wk : 0);
    }

    /// <summary>근무 칸에 필요한 폭: 고른 두 줄 항목의 가장 긴 경우를 지금 글꼴·시간 표기로 잼 (구분선 9 포함).</summary>
    private static double WorkColumnNeed()
    {
        var s = Settings.Current;
        var longT = new TimeSpan(9, 59, 59);
        var samples = new List<string>();
        foreach (var item in new[] { s.WorkLine1, s.WorkLine2 }.Where(ItemEnabled))
            samples.AddRange(item switch
            {
                "leave" => new[] { "퇴근까지 " + WorkService.Dur(longT), "퇴근 +" + WorkService.Dur(longT) },
                "break" => (s.Breaks ?? new()).Select(b => $"{b.Name} 끝까지 {WorkService.Dur(new TimeSpan(2, 59, 59))}").DefaultIfEmpty("점심 끝까지 59M").ToArray(),
                "core" => new[] { "코어 끝까지 " + WorkService.Dur(new TimeSpan(5, 59, 59)), "코어타임까지 " + WorkService.Dur(new TimeSpan(5, 59, 59)) },
                "week" => new[] { $"이번 주 {WorkService.Hours(new TimeSpan(52, 30, 0))}/{WorkService.HoursUnit(s.WeeklyLimitHours)}" },
                "timer" => new[] { "⏱ 회의 1:24:13" },
                "todo" => new[] { "☑ 할 일 10개" },
                _ => Array.Empty<string>(),
            });
        if (samples.Count == 0) return 0;
        return Math.Ceiling(samples.Max(x => UiFont.Measure(x, 11, bold: true))) + 9 + 2;
    }

    /// <summary>작업표시줄 위젯에 근무·할 일·타이머 줄을 보일지 (항목 기능이 꺼져 있으면 그 줄은 없는 셈).</summary>
    public static bool WorkVisible()
    {
        var s = Settings.Current;
        return s.WorkOnTaskbar && new[] { s.WorkLine1, s.WorkLine2 }.Any(ItemEnabled);
    }

    /// <summary>작업표시줄에 사용량(미니 차트·막대)을 보일지. 근무 줄도 없으면 사용량은 항상 보임.</summary>
    public static bool UsageVisible() => Settings.Current.TaskbarShowUsage || !WorkVisible();

    private static bool ItemEnabled(string item)
    {
        var s = Settings.Current;
        return item switch
        {
            "none" => false,
            "todo" => s.FeatTodo,
            "timer" => s.FeatTimer,
            _ => s.FeatWork,
        };
    }

    /// <summary>작업표시줄 한 줄 내용 (해당 없으면 null).</summary>
    public static string? ItemLine(string item)
    {
        if (!ItemEnabled(item)) return null;
        return item switch
        {
            "todo" => TodoStore.Instance.Remaining is var n && n > 0 ? $"☑ 할 일 {n}개" : null,
            "timer" => TimerService.Instance.Line(),
            _ => WorkService.Instance.Line(item),
        };
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        _theme = Theme.Current();
        FontFamily = UiFont.Family;
        var (_, chart, bar, pct, warnW, work) = Dims(!Floating);
        bool usage = Floating || UsageVisible();
        UsageGrid.Visibility = usage ? Visibility.Visible : Visibility.Collapsed;
        if (!usage) chart = 0;

        ColChart.Width = new GridLength(chart);
        ColPct.Width = new GridLength(pct);
        ColWarn.Width = new GridLength(warnW);
        ColWork.Width = new GridLength(work);
        WorkPanel.Visibility = work > 0 ? Visibility.Visible : Visibility.Collapsed;
        WorkSep.Background = _theme.Track;
        WorkSep.Visibility = UsageVisible() ? Visibility.Visible : Visibility.Collapsed;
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

        RenderWork();
    }

    /// <summary>퇴근·점심 칸: 설정한 항목 2개 중 지금 해당하는 것만 (예: 점심 지나면 한 줄).</summary>
    private void RenderWork()
    {
        if (WorkPanel.Visibility != Visibility.Visible) return;
        var s = Settings.Current;
        var lines = new[] { s.WorkLine1, s.WorkLine2 }.Where(i => i != "none")
            .Select(i => (item: i, text: ItemLine(i))).Where(x => x.text is not null).Take(2).ToList();
        void Set(TextBlock tb, (string item, string? text)? l)
        {
            tb.Text = l?.text ?? "";
            tb.Visibility = l is null ? Visibility.Collapsed : Visibility.Visible;
            bool over = (l?.item == "leave" && l?.text?.StartsWith("퇴근 +") == true) || (l?.item == "timer" && TimerService.Instance.Overtime);
            tb.Foreground = over ? _theme.Warning : l?.item == "leave" ? _theme.TextPrimary : _theme.TextSecondary;
            tb.FontWeight = l?.item is "leave" or "timer" ? FontWeights.SemiBold : FontWeights.Normal;
        }
        Set(WorkLine1, lines.Count > 0 ? lines[0] : null);
        Set(WorkLine2, lines.Count > 1 ? lines[1] : null);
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
