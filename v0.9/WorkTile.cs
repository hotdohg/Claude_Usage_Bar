using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>
/// 근무 타일: 퇴근까지 · 다음 휴게 · 코어타임 · 오늘 진행 막대 · 이번 주 근무 · 버튼.
/// 두 가지로 씀 — 떠 있는 위젯에 붙이기(위/아래/왼쪽/오른쪽, 위젯을 따라 움직임) 또는 따로 띄우기(혼자 이동).
/// 오른쪽 위 ▾ 접기(퇴근 한 줄만) · × 닫기. 크기(작게/보통/크게), 보이는 항목·버튼은 설정·우클릭 메뉴에서.
/// </summary>
internal sealed class WorkTile : Window
{
    private readonly FloatingWindow? _owner;   // null = 따로 띄운 타일
    private readonly Border _card = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(6) };
    private readonly TextBlock _leaveLabel = new();
    private readonly TextBlock _leaveValue = new() { FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _inline = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };   // 접었을 때 한 줄
    private readonly Viewbox _inlineBox = new() { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _tag = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _break = new() { Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _core = new() { Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _dayTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _dayFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _dayRange = new() { Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _week = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _weekTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 0, 0) };
    private readonly Border _weekFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly StackPanel _todo = new() { Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
    private readonly TextBlock _todoHead = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _todoItems = new();
    private readonly DockPanel _timer = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _timerText = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
    private readonly Button _timerPause, _timerStop;
    private readonly WrapPanel _launch = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _full = new();       // 펼쳤을 때 본문
    private readonly StackPanel _headFull = new();   // 펼쳤을 때 머리 (라벨 + 큰 값)
    private readonly Button _bFold, _bClose;
    private readonly Dictionary<string, Button> _btns = new();
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private double _dayFrac, _weekFrac;
    private IntPtr _hwnd;
    private bool _hiddenForFullscreen;
    private bool _dragging;   // 끄는 중엔 위젯을 따라가지 않음
    private Theme _t = Theme.Current();

    public bool Standalone => _owner is null;

    public WorkTile(FloatingWindow? owner)
    {
        _owner = owner;
        if (owner is not null) Owner = owner;
        Title = "근무 타일";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        _card.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = 0.3 };

        _dayTrack.Child = _dayFill;
        _weekTrack.Child = _weekFill;
        _dayTrack.SizeChanged += (_, _) => Bars();
        _weekTrack.SizeChanged += (_, _) => Bars();

        // 머리: [라벨/큰 값 또는 접힌 한 줄]  …  [▾][×]
        _bFold = Mini("▾", "접기 / 펼치기", () => { var s = Settings.Current; s.TileCollapsed = !s.TileCollapsed; s.Save(); });
        _bClose = Mini("×", "근무 타일 닫기 (트레이 메뉴·설정에서 다시 켜기)", App.CloseTile);
        var corner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        corner.Children.Add(_bFold);
        corner.Children.Add(_bClose);
        var valueRow = new StackPanel { Orientation = Orientation.Horizontal };
        valueRow.Children.Add(_leaveValue);
        valueRow.Children.Add(_tag);
        _headFull.Children.Add(_leaveLabel);
        // 글자를 크게 해도 타일 폭을 넘으면 잘리지 않고 줄어들게
        _headFull.Children.Add(new Viewbox { Child = valueRow, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(corner, Dock.Right);
        head.Children.Add(corner);
        var headSwap = new Grid();
        headSwap.Children.Add(_headFull);
        _inlineBox.Child = _inline;
        headSwap.Children.Add(_inlineBox);
        head.Children.Add(headSwap);

        foreach (var (key, text, tip, act) in ButtonDefs) Btn(key, text, tip, act);

        // 할 일: "☑ 할 일 3개" + 맨 위 2개 (클릭하면 할 일 창)
        _todo.Children.Add(_todoHead);
        _todo.Children.Add(_todoItems);
        _todo.MouseLeftButtonUp += (_, e) => { e.Handled = true; App.ShowTodo(); };
        _todo.ToolTip = "클릭: 할 일 목록";
        // 타이머: "⏱ 회의 24:13"  [❚❚] [■]
        _timerPause = Mini("❚❚", "멈춤 / 계속", () => TimerService.Instance.Toggle());
        _timerStop = Mini("■", "타이머 끄기", () => TimerService.Instance.Reset());
        DockPanel.SetDock(_timerStop, Dock.Right);
        DockPanel.SetDock(_timerPause, Dock.Right);
        _timer.Children.Add(_timerStop);
        _timer.Children.Add(_timerPause);
        _timer.Children.Add(_timerText);
        _timerText.MouseLeftButtonUp += (_, e) => { e.Handled = true; App.ShowTimer(); };
        _timerText.ToolTip = "클릭: 타이머 창";

        foreach (var e in new UIElement[] { _break, _core, _dayTrack, _dayRange, _week, _weekTrack, _timer, _todo, _launch, _buttons }) _full.Children.Add(e);
        var root = new StackPanel();
        root.Children.Add(head);
        root.Children.Add(_full);
        _card.Child = root;
        Content = _card;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);   // 붙은 타일도: 끌 때 위젯에 착 붙는 자석
            ApplyExStyle();
            if (Standalone) RestorePosition();
        };
        PreviewMouseLeftButtonDown += OnDown;
        // 접거나 펼쳐서 크기가 바뀌면: 붙은 타일은 위젯이 다시 맞춤(화면 밖으로 안 나가게), 따로 띄운 타일은 화면 안으로
        SizeChanged += (_, _) => { if (_owner is not null) _owner.TileResized(); else KeepOnScreen(); };
        ContextMenu = WidgetMenu.BuildForTile(this);
        if (Standalone)
        {
            _guard.Tick += (_, _) => Guard();
            Loaded += (_, _) => _guard.Start();
            Closed += (_, _) => _guard.Stop();
            Activated += (_, _) => { if (Settings.Current.FloatLayer == "desktop") SendToBottom(); };
        }
        ApplySettings();
    }

    private Button Mini(string text, string tip, Action act)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(2, 0, 0, 0),
            Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate, BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
        };
        b.Click += (_, _) => act();
        return b;
    }

    private void Btn(string key, string text, string tip, Action act)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate,
        };
        b.Click += (_, _) => act();
        _btns[key] = b;
        _buttons.Children.Add(b);
    }

    // ───────── 버튼·빠른 실행 (버튼 막대도 같이 씀) ─────────

    internal static readonly (string key, string text, string tip, Action act)[] ButtonDefs =
    {
        ("monitor", "⏻ 화면 끄기", "모든 모니터 끄기 — 마우스나 키보드를 건드리면 다시 켜져요", App.MonitorsOff),
        ("lock", "🔒 잠금+끄기", "PC 잠그고 모니터 끄기 (자리 비울 때)", App.LockAndMonitorsOff),
        ("memo", "📝 메모", "빠른 메모", App.ShowMemo),
        ("todo", "☑ 할 일", "할 일 목록", App.ShowTodo),
        ("timer", "⏱ 타이머", "회의 타이머 · 스톱워치", App.ShowTimer),
        ("adjust", "📅 오늘 조정", "반차·조퇴 등 오늘만 출근·퇴근 바꾸기", App.ShowTodayAdjust),
    };

    /// <summary>버튼을 보일지: 버튼 설정 + 기능이 켜져 있을 때만.</summary>
    internal static bool ButtonOn(string key)
    {
        var s = Settings.Current;
        return key switch
        {
            "monitor" => s.TileBtnMonitor && s.FeatScreen,
            "lock" => s.TileBtnLock && s.FeatScreen,
            "memo" => s.TileBtnMemo && s.FeatMemo,
            "todo" => s.TileBtnTodo && s.FeatTodo,
            "timer" => s.TileBtnTimer && s.FeatTimer,
            "adjust" => s.TileBtnAdjust && s.FeatWork,
            _ => false,
        };
    }

    /// <summary>보일 빠른 실행 항목.</summary>
    internal static List<LaunchItem> LaunchItems()
    {
        var s = Settings.Current;
        return s.FeatLaunch && s.TileShowLaunch ? s.Launchers.Where(l => l.OnTile && !string.IsNullOrWhiteSpace(l.Target)).ToList() : new();
    }

    /// <summary>빠른 실행 버튼 하나 (아이콘 + 이름).</summary>
    internal static Button LaunchChip(LaunchItem it, double f, Theme t)
    {
        var s = Settings.Current;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (Launch.Icon(it) is { } img) row.Children.Add(new Image { Source = img, Width = 16 * f, Height = 16 * f, Margin = new Thickness(0, 0, s.LaunchShowNames ? 4 : 0, 0) });
        else row.Children.Add(new TextBlock { Text = Launch.Glyph(it), FontSize = 11 * f, Margin = new Thickness(0, 0, s.LaunchShowNames ? 4 : 0, 0) });
        if (s.LaunchShowNames) row.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(it.Name) ? Launch.DefaultName(it.Target) : it.Name, FontSize = 11 * f, VerticalAlignment = VerticalAlignment.Center, Foreground = t.TextSecondary });
        var b = new Button
        {
            Content = row, ToolTip = $"{it.Name}\n{it.Target}", Padding = new Thickness(6, 2, 7, 2), Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate,
            Background = Brushes.Transparent, BorderBrush = t.Border,
        };
        b.Click += (_, _) => Launch.Open(it);
        return b;
    }

    // ───────── 설정 반영 ─────────

    private static double Scale => Settings.Current.TileSize switch { "small" => 0.85, "large" => 1.2, _ => 1.0 };

    /// <summary>타일 폭(DIP, 그림자 여백 포함). 위젯 위/아래에 붙으면 위젯 폭을 따름.</summary>
    private double WidthDip()
    {
        var s = Settings.Current;
        if (_owner is not null && s.TileSide is "below" or "above" && _owner.ActualWidth > 0) return _owner.ActualWidth;
        return s.TileSize switch { "small" => 190, "large" => 300, _ => 240 } + 12;
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        _t = Theme.Current();
        double k = Scale;
        double f = k * UiFont.K;   // 글자 크기 (설정 → 표시·테마 → 글꼴)
        bool collapsed = s.TileCollapsed;
        FontFamily = UiFont.Family;

        _card.Background = _t.Plate is { } p && s.Background == "solid" ? p : _t.FloatingPlate;
        _card.BorderBrush = _t.Border;
        _card.Padding = collapsed ? new Thickness(12 * k, 6 * k, 6 * k, 6 * k) : new Thickness(14 * k, 10 * k, 8 * k, 10 * k);
        Opacity = s.FloatOpacity / 100.0;
        Width = WidthDip();
        if (Standalone) Topmost = s.FloatLayer == "top";

        _leaveLabel.FontSize = 11 * f;
        _leaveValue.FontSize = s.TileLeaveSize * f;
        _inline.FontSize = s.TileFoldSize * f;
        _tag.FontSize = 10 * f;
        foreach (var tb in new[] { _break, _core, _week, _todoHead }) tb.FontSize = 11 * f;
        _timerText.FontSize = 13 * f;
        _timerPause.FontSize = _timerStop.FontSize = 11 * f;
        _dayRange.FontSize = 10 * f;
        foreach (var b in _btns.Values) b.FontSize = 11 * f;
        _bFold.FontSize = _bClose.FontSize = 12 * f;
        _bFold.Content = collapsed ? "▸" : "▾";
        _bFold.ToolTip = collapsed ? "펼치기" : "접기 (퇴근까지 한 줄만)";

        _leaveLabel.Foreground = _break.Foreground = _core.Foreground = _dayRange.Foreground = _week.Foreground = _tag.Foreground = _t.TextSecondary;
        _dayTrack.Background = _weekTrack.Background = _t.Track;
        foreach (var b in _btns.Values)
        {
            b.Background = Brushes.Transparent;
            b.Foreground = _t.TextSecondary;
            b.BorderBrush = _t.Border;
        }
        _bFold.Foreground = _bClose.Foreground = _t.TextSecondary;

        _full.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        _headFull.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        _inlineBox.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        _headFull.Margin = new Thickness(0);
        // 버튼: 타일 설정 + 기능이 켜져 있을 때만. 버튼 막대로 뺐으면 타일엔 없음
        bool inTile = s.ButtonsMode != "separate";
        foreach (var (key, b) in _btns) b.Visibility = inTile && ButtonOn(key) ? Visibility.Visible : Visibility.Collapsed;
        _buttons.Visibility = _btns.Values.Any(b => b.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        _timerPause.Foreground = _timerStop.Foreground = _t.TextSecondary;
        _todoHead.Foreground = _t.TextSecondary;
        BuildLaunch(f);

        ApplyExStyle();
        RenderValues();
        if (Standalone && s.FloatLayer == "desktop") SendToBottom();
    }

    private void ApplyExStyle()
    {
        if (_hwnd == IntPtr.Zero) return;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
        ex = Settings.Current.FloatClickThrough ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
    }

    /// <summary>빠른 실행 버튼 (버튼 막대로 뺐으면 타일엔 없음).</summary>
    private void BuildLaunch(double f)
    {
        _launch.Children.Clear();
        var items = Settings.Current.LaunchMode == "separate" ? new() : LaunchItems();
        _launch.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var it in items) _launch.Children.Add(LaunchChip(it, f, _t));
    }

    public void RenderValues()
    {
        var s = Settings.Current;
        RenderExtras();
        var w = WorkService.Instance;
        var now = DateTime.Now;
        var sc = w.Schedule(now);
        bool over = sc.Workday && now >= sc.Leave;

        string label, value;
        if (!sc.Workday) { label = sc.Holiday is null ? "오늘" : sc.Holiday; value = "휴무"; }
        else if (!over) { label = "퇴근까지"; value = WorkService.Dur(sc.Leave - now); }
        else { label = "퇴근 시간 지남"; value = "+" + WorkService.Dur(now - sc.Leave); }

        bool showLeave = s.FeatWork && (s.TileShowLeave || s.TileCollapsed);   // 접힌 상태는 퇴근이 기본
        _headFull.Visibility = !s.TileCollapsed && showLeave ? Visibility.Visible : Visibility.Collapsed;
        _leaveLabel.Text = label;
        _leaveValue.Text = value;
        _leaveValue.Foreground = over ? _t.Warning : _t.TextPrimary;
        _tag.Text = sc.Label ?? "";
        if (s.FeatWork)
            _inline.Text = s.TileFoldStyle == "time"
                ? (sc.Workday ? (over ? $"+{WorkService.Dur(now - sc.Leave)}" : WorkService.Dur(sc.Leave - now)) : "휴무")   // 남은 시간만
                : sc.Workday ? (over ? $"퇴근 +{WorkService.Dur(now - sc.Leave)}" : $"퇴근까지 {WorkService.Dur(sc.Leave - now)}") : $"{label} 휴무";
        _inline.Foreground = over ? _t.Warning : _t.TextPrimary;

        // 다음 휴게
        var br = w.Line("break", now);
        _break.Text = br is null ? (sc.Workday && showLeave ? $"{sc.Leave:HH:mm} 퇴근" : "") : br + (sc.Workday ? $" · {sc.Leave:HH:mm} 퇴근" : "");
        _break.Visibility = s.FeatWork && s.TileShowBreak && _break.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 코어타임 (유연근무일 때만)
        if (sc.CoreStart is { } c1 && sc.CoreEnd is { } c2 && sc.Workday)
        {
            _core.Text = $"코어타임 {c1:HH:mm}–{c2:HH:mm}" + (w.Line("core", now) is { } cl ? $" · {cl}" : "") + $" · 출근 {sc.Start:HH:mm}";
            _core.Visibility = s.FeatWork && s.TileShowCore ? Visibility.Visible : Visibility.Collapsed;
        }
        else _core.Visibility = Visibility.Collapsed;

        // 오늘 진행
        _dayFrac = w.DayProgress(now) ?? 0;
        bool prog = s.FeatWork && s.TileShowProgress && sc.Workday;
        _dayTrack.Visibility = _dayRange.Visibility = prog ? Visibility.Visible : Visibility.Collapsed;
        var rest = string.Join(" · ", sc.Breaks.Where(b => b.End > sc.Start && b.Start < sc.Leave).Select(b => $"{b.Name} {b.Start:HH:mm}"));
        _dayRange.Text = $"{sc.Start:HH:mm} 출근" + (rest.Length > 0 ? $" · {rest}" : "") + $" · {sc.Leave:HH:mm} 퇴근";
        _dayFill.Background = _t.TextSecondary;
        _dayTrack.Margin = new Thickness(0, _headFull.Visibility == Visibility.Visible || _break.Visibility == Visibility.Visible ? 8 : 0, 0, 0);

        // 이번 주
        var week = w.WeekTotal(now);
        int limit = s.WeeklyLimitHours;
        _weekFrac = Math.Clamp(week.TotalHours / limit, 0, 1);
        bool wOver = week.TotalHours > limit, near = week.TotalHours >= limit * 0.9;
        _week.Text = (wOver ? "⚠ " : "") + $"이번 주 {WorkService.Hours(week)} / {WorkService.HoursUnit(limit)}";
        _week.Foreground = wOver ? _t.Critical : near ? _t.Warning : _t.TextSecondary;
        _weekFill.Background = wOver ? _t.Critical : near ? _t.Warning : _t.TextSecondary;
        _week.Visibility = _weekTrack.Visibility = s.FeatWork && s.TileShowWeek ? Visibility.Visible : Visibility.Collapsed;
        Bars();

        ToolTip = (s.TileCollapsed && s.TileFoldStyle == "time" && s.FeatWork && sc.Workday ? $"{label} {value} ({sc.Leave:HH:mm} 퇴근)\n" : "")
                  + (Standalone ? "끌기: 이동 · 위젯 가장자리에 놓으면 붙음" : "끌기: 떼어내기 · Shift+끌기: 위젯째 이동") + " · ▾ 접기 · × 닫기 · 우클릭: 메뉴";
    }

    /// <summary>타이머·할 일 줄 (1초마다 불려도 가볍게), 접힌 한 줄도 여기서 정함.</summary>
    private void RenderExtras()
    {
        var s = Settings.Current;
        double f = Scale * UiFont.K;
        var tm = TimerService.Instance;
        bool timerOn = s.FeatTimer && s.TileShowTimer && tm.Active;
        _timer.Visibility = timerOn ? Visibility.Visible : Visibility.Collapsed;
        if (timerOn)
        {
            _timerText.Text = tm.Line();
            _timerText.Foreground = tm.Overtime ? _t.Warning : _t.TextPrimary;
            _timerPause.Content = tm.Running ? "❚❚" : "▶";
        }

        var todo = TodoStore.Instance;
        bool todoOn = s.FeatTodo && s.TileShowTodo;
        _todo.Visibility = todoOn ? Visibility.Visible : Visibility.Collapsed;
        if (todoOn)
        {
            _todoHead.Text = todo.Remaining == 0 ? "☑ 할 일 없음" : $"☑ 할 일 {todo.Remaining}개";
            _todoItems.Children.Clear();
            foreach (var it in todo.Open.Take(2))
                _todoItems.Children.Add(new TextBlock
                {
                    Text = "· " + it.Text, FontSize = 11 * f, Foreground = _t.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
                });
        }

        // 접힌 한 줄: 근무가 꺼져 있으면 타이머 → 할 일 순
        if (!s.FeatWork)
            _inline.Text = tm.Active && s.FeatTimer ? tm.Line() : s.FeatTodo ? $"☑ 할 일 {todo.Remaining}개" : "근무 타일";
    }

    private void Bars()
    {
        _dayFill.Width = _dayTrack.ActualWidth * _dayFrac;
        _weekFill.Width = _weekTrack.ActualWidth * _weekFrac;
    }

    // ───────── 붙은 타일: 위젯 따라가기 ─────────

    /// <summary>떠 있는 위젯 옆(설정한 방향)에 붙임. 좌표는 물리 px.</summary>
    public void Follow(Native.RECT o)
    {
        if (_hwnd == IntPtr.Zero || _owner is null || _dragging) return;
        Width = WidthDip();
        UpdateLayout();
        Native.GetWindowRect(_hwnd, out var me);
        double scale = o.Width / Math.Max(1, _owner.ActualWidth);
        int join = (int)Math.Round(8 * scale);   // 그림자 여백 두 개(6+6) - 틈 4
        int x, y;
        switch (Settings.Current.TileSide)
        {
            case "above": x = o.Left; y = o.Top + join - me.Height; break;
            case "left": x = o.Left + join - me.Width; y = o.Top; break;
            case "right": x = o.Right - join; y = o.Top; break;
            default: x = o.Left; y = o.Bottom - join; break;
        }
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /*NOZORDER*/);
    }

    internal IntPtr Hwnd => _hwnd;

    // ───────── 마우스 ─────────

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        e.Handled = true;
        var s = Settings.Current;
        if (s.FloatLocked) return;
        // Shift+끌기: 붙은 상태 그대로 위젯째 이동
        if (_owner is not null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { _owner.DragFromTile(); return; }

        var before = Rect();
        _dragging = true;
        try { DragMove(); } catch (InvalidOperationException) { }
        finally { _dragging = false; }
        var after = Rect();
        bool moved = Math.Abs(after.Left - before.Left) > 3 || Math.Abs(after.Top - before.Top) > 3;
        if (!moved) { _owner?.FollowTile(); return; }

        // 놓은 곳이 위젯 가장자리 근처면 붙이고(결합), 아니면 따로 띄움(분해)
        var f = _owner ?? App.Floating;
        var side = f?.DockSideNear(after, forBar: false);
        if (side is not null)
        {
            s.TileSide = side;
            s.TileMode = "attached";
            s.Save();
            _owner?.ApplyTileSettings();
        }
        else if (_owner is not null)
        {
            SavePosition();          // 떨어진 자리 기억 → 따로 띄운 타일이 거기서 열림
            App.SetTileMode("standalone");
        }
        else SavePosition();
        if (s.FloatLayer == "desktop") SendToBottom();
    }

    // ───────── 따로 띄운 타일: 위치·자석·층 ─────────

    internal Native.RECT Rect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r;
    }

    private void SendToBottom()
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void RestorePosition()
    {
        if (_hwnd == IntPtr.Zero || !Standalone) return;
        var s = Settings.Current;
        var bars = Native.GetBars();
        var bar = bars.FirstOrDefault(b => b.Device == s.TileDevice) ?? bars.FirstOrDefault(b => b.IsPrimary) ?? bars.FirstOrDefault();
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, wa.Left + 20, wa.Top + 20, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
        UpdateLayout();
        var me = Rect();
        int x = s.TileX is { } tx ? wa.Left + tx : wa.Right - me.Width - (int)(16 * bar.Scale);
        int y = s.TileY is { } ty ? wa.Top + ty : wa.Bottom - me.Height - (int)(16 * bar.Scale);
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - me.Width));
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - me.Height));
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
    }

    private void SavePosition()
    {
        var r = Rect();
        var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        var s = Settings.Current;
        s.TileDevice = bar.Device;
        s.TileX = r.Left - wa.Left;
        s.TileY = r.Top - wa.Top;
        s.Save(notify: false);
    }

    /// <summary>펼쳐서 커진 타일이 화면 밖으로 나가면 안으로 밀어 넣음 (그 위치를 저장).</summary>
    private void KeepOnScreen()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        if (Native.FitInWorkArea(_hwnd)) SavePosition();
    }

    public void ResetPosition()
    {
        var s = Settings.Current;
        s.TileDevice = null; s.TileX = s.TileY = null;
        s.Save(notify: false);
        RestorePosition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOVING && _dragging && (_owner ?? App.Floating) is { } f)
        {
            // 위젯 가장자리 가까이 오면 붙을 자리로 착 (놓으면 결합)
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            if (f.DockSideNear(r, forBar: false) is { } side)
            {
                var (x, y) = f.DockPos(side, r.Width, r.Height, forBar: false);
                int w = r.Width, h = r.Height;
                r.Left = x; r.Top = y; r.Right = x + w; r.Bottom = y + h;
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
        }
        if (msg == Native.WM_MOVING && Settings.Current.FloatSnap)
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            if (bar is not null)
            {
                var wa = Native.WorkArea(bar.Monitor);
                int th = (int)(18 * bar.Scale), w = r.Width, h = r.Height, pad = (int)(6 * bar.Scale);
                if (Math.Abs(r.Left + pad - wa.Left) < th) r.Left = wa.Left - pad;
                else if (Math.Abs(r.Right - pad - wa.Right) < th) r.Left = wa.Right - w + pad;
                if (Math.Abs(r.Top + pad - wa.Top) < th) r.Top = wa.Top - pad;
                else if (Math.Abs(r.Bottom - pad - wa.Bottom) < th) r.Top = wa.Bottom - h + pad;
                r.Right = r.Left + w;
                r.Bottom = r.Top + h;
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
        }
        return IntPtr.Zero;
    }

    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || App.WidgetsHidden) return;
        var s = Settings.Current;
        var r = Rect();
        var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        bool fs = s.FloatLayer == "top" && s.HideOnFullscreen && bar is not null && Native.IsFullscreenAppActive(bar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else Show();
        }
        if (!fs && s.FloatLayer == "desktop" && !IsActive) SendToBottom();
    }
}
