using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>작업표시줄 위 위젯 하나 = 모니터 하나. 데이터는 UsageService에서 받음.</summary>
public partial class TaskbarWindow : Window
{
    private readonly UsageService _svc = UsageService.Instance;
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };

    private IntPtr _hwnd;
    private Theme _theme = Theme.Current();

    /// <summary>이 위젯이 담당하는 모니터 (\\.\DISPLAYn).</summary>
    public string Device { get; private set; }
    internal Bar? CurrentBar { get; private set; }
    internal Native.RECT Placed => _placed;

    private Native.RECT _placed;
    private bool _hiddenForFullscreen;
    private int _guardTicks;

    private bool _pressed, _dragging;
    private int _pressCursorX, _grabOffsetX;
    private List<Bar> _bars = new();

    public TaskbarWindow(string device)
    {
        Device = device;
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Reposition();
        };

        MouseEnter += (_, _) => HoverBg.Background = Draw.Alpha(_theme.IsLight ? Colors.Black : Colors.White, 0x14);
        MouseLeave += (_, _) => HoverBg.Background = Brushes.Transparent;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        ContextMenu = WidgetMenu.Build(this);

        _guard.Tick += (_, _) => Guard();
        _clock.Tick += (_, _) => RenderValues();
        Loaded += (_, _) => { ApplySettings(); _guard.Start(); _clock.Start(); };
        Closed += (_, _) => { _guard.Stop(); _clock.Stop(); };
    }

    // ───────────────────────── 설정 / 테마 / 표시 ─────────────────────────

    private (double width, double chart, double bar) Dims()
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

        Plate.Background = _theme.Plate ?? Brushes.Transparent;
        foreach (var tb in new[] { LblSession, LblWeekly, ResetSession, ResetWeekly })
            tb.Foreground = _theme.TextSecondary;
        PctSession.Foreground = PctWeekly.Foreground = _theme.TextPrimary;
        TrackSession.Background = TrackWeekly.Background = _theme.Track;
        BarSession.Background = _theme.SessionBrush;
        BarWeekly.Background = _theme.WeeklyBrush;
        LblSession.Text = s.ValueMode == "remaining" ? "5h↓" : "5h";
        LblWeekly.Text = s.ValueMode == "remaining" ? "7d↓" : "7d";

        Reposition();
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

        ToolTip = BuildTooltip();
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

    private object BuildTooltip()
    {
        var lines = new List<string> { "Claude 사용량" };
        if (_svc.Last is { } s)
        {
            lines.Add($"5시간 세션  {Fmt.Pct(s.FiveHour?.Utilization)} 사용 · 리셋 {Fmt.Long(s.FiveHour?.ResetsAt)}");
            lines.Add($"7일 주간    {Fmt.Pct(s.SevenDay?.Utilization)} 사용 · 리셋 {Fmt.Long(s.SevenDay?.ResetsAt)}");
            lines.Add($"갱신 {s.FetchedAt:HH:mm} · {_svc.SourceLabel}");
        }
        if (_svc.Status is { IsOk: false } st) lines.Add($"⚠ Claude 상태: {st.Korean}");
        if (_svc.LastError is not null) lines.Add("⚠ " + _svc.LastError);
        lines.Add(_svc.NeedsLogin && _svc.Last is null
            ? "클릭: claude.ai 로그인"
            : "클릭: 상세 차트 · 드래그: 위치/모니터 이동 · 우클릭: 메뉴");
        return string.Join(Environment.NewLine, lines);
    }

    // ───────────────────────── 배치 ─────────────────────────

    private Bar? FindBar()
    {
        _bars = Native.GetBars();
        return _bars.FirstOrDefault(b => b.Device == Device);
    }

    private int WidthPx(Bar bar) => bar.Horizontal ? (int)Math.Round(Dims().width * bar.Scale) : bar.Band.Width;
    private int HeightPx(Bar bar) => bar.Horizontal ? bar.Band.Height : (int)Math.Round(48 * bar.Scale);

    public void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var bar = FindBar();
        if (bar is null) return;   // 모니터가 빠지면 WidgetManager가 정리
        CurrentBar = bar;

        int w = WidthPx(bar), h = HeightPx(bar), x, y;
        if (bar.Horizontal)
        {
            y = bar.Band.Top;
            int right = Settings.Current.Offsets.TryGetValue(Device, out var off)
                ? bar.Band.Right - off
                : (bar.TrayLeft ?? bar.Band.Right - (int)(260 * bar.Scale)) - (int)(8 * bar.Scale);
            x = Math.Clamp(right - w, bar.Band.Left, bar.Band.Right - w);
        }
        else
        {
            x = bar.Band.Left;
            y = bar.Band.Top + (int)(4 * bar.Scale);
        }
        Place(x, y, w, h);
    }

    private void Place(int x, int y, int w, int h)
    {
        _placed = new Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        if (!_hiddenForFullscreen)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || _dragging || CurrentBar is null) return;

        bool fs = Settings.Current.HideOnFullscreen && Native.IsFullscreenAppActive(CurrentBar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else { Show(); Reposition(); }
        }
        if (_hiddenForFullscreen) return;

        if (++_guardTicks % 7 == 0)
        {
            var now = FindBar();
            var b = CurrentBar;
            if (now is not null && (now.Band.Top != b.Band.Top || now.Band.Height != b.Band.Height ||
                                    now.Band.Right != b.Band.Right || Math.Abs(now.Scale - b.Scale) > 0.01))
            { Reposition(); return; }
        }
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ───────────────────────── 마우스 ─────────────────────────

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (!Native.GetCursorPos(out var p)) return;
        _pressed = true;
        _dragging = false;
        _pressCursorX = p.X;
        _grabOffsetX = p.X - _placed.Left;
        _bars = Native.GetBars();
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || !Native.GetCursorPos(out var p) || CurrentBar is null) return;
        if (!_dragging && Math.Abs(p.X - _pressCursorX) < 5) return;
        _dragging = true;

        // 다른 모니터로 끌면 따라감 — 단, 그 모니터에 이미 다른 위젯이 있으면 현재 모니터에 머묾
        var target = Native.BarAtCursor(_bars) ?? CurrentBar;
        if (target.Device != Device && App.Widgets.Has(target.Device)) target = CurrentBar;

        int w = WidthPx(target), h = HeightPx(target);
        int grab = target.Device == CurrentBar.Device
            ? _grabOffsetX
            : (int)Math.Round(_grabOffsetX * target.Scale / CurrentBar.Scale);
        int x, y;
        if (target.Horizontal)
        {
            x = Math.Clamp(p.X - grab, target.Band.Left, target.Band.Right - w);
            y = target.Band.Top;
        }
        else { x = target.Band.Left; y = target.Band.Top + (int)(4 * target.Scale); }

        if (target.Device != CurrentBar.Device) { _grabOffsetX = grab; CurrentBar = target; }
        Place(x, y, w, h);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        if (_dragging)
        {
            _dragging = false;
            if (CurrentBar is { } bar)
            {
                var s = Settings.Current;
                if (bar.Device != Device)
                {
                    // 모니터 바꿈: 표시 목록에서 이 위젯의 모니터를 새 모니터로 교체
                    App.Widgets.Rename(this, Device, bar.Device);
                    s.Offsets.Remove(Device);
                    Device = bar.Device;
                }
                s.Offsets[Device] = bar.Band.Right - _placed.Right;
                s.Save(notify: false);
                Reposition();
            }
            return;
        }
        if (_svc.NeedsLogin && _svc.Last is null) { _ = _svc.ShowLoginAsync(); return; }
        App.ToggleDetail(this);
    }
}

/// <summary>위젯 우클릭 메뉴 (모든 위젯 공통).</summary>
internal static class WidgetMenu
{
    public static ContextMenu Build(TaskbarWindow w)
    {
        var svc = UsageService.Instance;
        var menu = new ContextMenu();

        MenuItem Item(string header, Action act)
        {
            var m = new MenuItem { Header = header };
            m.Click += (_, _) => act();
            return m;
        }

        var monitors = new MenuItem { Header = "표시할 모니터" };
        var startup = new MenuItem { Header = "Windows 시작 시 실행", IsCheckable = true };
        startup.Click += (_, _) => Startup.Set(startup.IsChecked);

        menu.Items.Add(Item("지금 새로고침", () => _ = svc.RefreshAsync()));
        menu.Items.Add(Item("오늘의 브리핑", App.ShowBriefing));
        menu.Items.Add(new Separator());
        menu.Items.Add(monitors);
        menu.Items.Add(Item("이 위젯 위치 초기화", () =>
        {
            Settings.Current.Offsets.Remove(w.Device);
            Settings.Current.Save(notify: false);
            w.Reposition();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("설정…", App.ShowSettings));
        menu.Items.Add(startup);
        menu.Items.Add(Item("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true })));
        menu.Items.Add(Item("종료", () => Application.Current.Shutdown()));

        menu.Opened += (_, _) =>
        {
            monitors.Items.Clear();
            foreach (var b in Native.GetBars())
            {
                var item = new MenuItem
                {
                    Header = b.Label, IsCheckable = true, StaysOpenOnClick = true,
                    IsChecked = App.Widgets.Has(b.Device),
                };
                string dev = b.Device;
                item.Click += (_, _) => App.Widgets.SetShown(dev, item.IsChecked);
                monitors.Items.Add(item);
            }
            startup.IsChecked = Startup.IsEnabled;
        };
        return menu;
    }
}
