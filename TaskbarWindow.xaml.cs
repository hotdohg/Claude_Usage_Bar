using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClaudeUsageBar;

public partial class TaskbarWindow : Window
{
    private const double WidthDip = 204;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan BackoffInterval = TimeSpan.FromMinutes(10);

    private readonly HistoryStore _history = new();
    private readonly Settings _settings = Settings.Load();
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _poll = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };

    private IntPtr _hwnd;
    private Theme _theme = Theme.Current();
    private DetailWindow? _detail;
    private DateTime _detailClosedAt;

    public UsageSnapshot? Last { get; private set; }
    public string? LastError { get; private set; }
    public HistoryStore History => _history;
    public Theme CurrentTheme => _theme;

    // 드래그
    private bool _pressed, _dragging;
    private int _pressScreenX, _pressWinX;

    // 현재 배치(물리 px)
    private Native.RECT _placed;
    private bool _hiddenForFullscreen;

    public TaskbarWindow()
    {
        InitializeComponent();
        _history.Load();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Reposition();
        };

        ApplyTheme();
        BuildContextMenu();

        MouseEnter += (_, _) => HoverBg.Background = Draw.Alpha(_theme.IsLight ? Colors.Black : Colors.White, 0x14);
        MouseLeave += (_, _) => HoverBg.Background = Brushes.Transparent;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;

        _guard.Tick += (_, _) => Guard();
        _guard.Start();

        _poll.Tick += async (_, _) => await RefreshAsync();
        _clock.Tick += (_, _) => RenderValues();
        _clock.Start();

        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Reposition);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(ApplyTheme);
        };
        SystemEvents.PowerModeChanged += async (_, e) =>
        {
            if (e.Mode == PowerModes.Resume) await Dispatcher.InvokeAsync(async () => await RefreshAsync());
        };

        Loaded += async (_, _) =>
        {
            RenderValues();
            await RefreshAsync();
        };
    }

    // ───────────────────────── 데이터 ─────────────────────────

    public async Task RefreshAsync()
    {
        _poll.Stop();
        var next = PollInterval;
        try
        {
            var snap = await UsageClient.FetchAsync();
            Last = snap;
            LastError = null;
            _history.Add(new Sample(snap.FetchedAt, snap.FiveHour?.Utilization, snap.SevenDay?.Utilization,
                snap.FiveHour?.ResetsAt, snap.SevenDay?.ResetsAt));
        }
        catch (UsageException e)
        {
            LastError = e.Message;
            if (e.IsRateLimited) next = BackoffInterval;
        }
        catch (Exception e)
        {
            LastError = "알 수 없는 오류: " + e.Message;
        }
        RenderValues();
        _detail?.Refresh();
        _poll.Interval = next;
        _poll.Start();
    }

    private void RenderValues()
    {
        var s = Last;
        SetRow(s?.FiveHour, BarSession, PctSession, WarnSession, ResetSession);
        SetRow(s?.SevenDay, BarWeekly, PctWeekly, WarnWeekly, ResetWeekly);

        Spark.Theme = _theme;
        Spark.Samples = _history.Samples;
        Spark.WindowEnd = s?.FiveHour?.ResetsAt;
        Spark.HasError = LastError is not null && s is null;
        Spark.InvalidateVisual();

        ToolTip = BuildTooltip();
    }

    private void SetRow(UsageWindow? w, Border bar, TextBlock pct, TextBlock warn, TextBlock reset)
    {
        double v = w?.Utilization ?? 0;
        double track = ((FrameworkElement)bar.Parent).ActualWidth;
        if (track <= 0) track = 40;
        bar.Width = w is null ? 0 : Math.Max(v > 0 ? 3 : 0, Math.Clamp(v, 0, 100) / 100 * track);
        pct.Text = Fmt.Pct(w?.Utilization);
        reset.Text = Fmt.Short(w?.ResetsAt);

        if (w is not null && v >= 80)
        {
            warn.Visibility = Visibility.Visible;
            warn.Foreground = _theme.StatusFor(v);
        }
        else warn.Visibility = Visibility.Hidden;
    }

    private object BuildTooltip()
    {
        var lines = new List<string> { "Claude 사용량" };
        if (Last is { } s)
        {
            lines.Add($"5시간 세션  {Fmt.Pct(s.FiveHour?.Utilization)} · 리셋 {Fmt.Long(s.FiveHour?.ResetsAt)}");
            lines.Add($"7일 주간    {Fmt.Pct(s.SevenDay?.Utilization)} · 리셋 {Fmt.Long(s.SevenDay?.ResetsAt)}");
            lines.Add($"갱신 {s.FetchedAt:HH:mm}");
        }
        if (LastError is not null) lines.Add("⚠ " + LastError);
        lines.Add("클릭: 상세 차트 · 드래그: 위치 이동 · 우클릭: 메뉴");
        return string.Join(Environment.NewLine, lines);
    }

    private void ApplyTheme()
    {
        _theme = Theme.Current();
        foreach (var tb in new[] { LblSession, LblWeekly, ResetSession, ResetWeekly })
            tb.Foreground = _theme.TextSecondary;
        PctSession.Foreground = PctWeekly.Foreground = _theme.TextPrimary;
        TrackSession.Background = TrackWeekly.Background = _theme.Track;
        BarSession.Background = _theme.SessionBrush;
        BarWeekly.Background = _theme.WeeklyBrush;
        RenderValues();
        _detail?.ApplyTheme();
    }

    // ───────────────────────── 작업표시줄 배치 ─────────────────────────

    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var tb = Native.GetTaskbar();
        if (tb is null) return;
        var (rc, edge, _) = tb.Value;
        double scale = Native.TaskbarDpiScale();
        int w = (int)Math.Round(WidthDip * scale);

        int x, y, h;
        if (edge is Native.ABE_BOTTOM or Native.ABE_TOP)
        {
            h = rc.Height;
            y = rc.Top;
            int right;
            if (_settings.OffsetFromRight is { } off) right = rc.Right - off;
            else right = (Native.GetTrayLeft() ?? rc.Right - (int)(260 * scale)) - (int)(8 * scale);
            x = Math.Clamp(right - w, rc.Left, rc.Right - w);
        }
        else
        {
            // 세로 작업표시줄(Win10): 위쪽에 붙임
            w = rc.Width; h = (int)(48 * scale); x = rc.Left; y = rc.Top + (int)(4 * scale);
        }

        _placed = new Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    /// <summary>작업표시줄이 클릭될 때마다 위로 올라오므로 계속 최상위 재지정. 전체화면 앱이 있으면 숨김.</summary>
    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || _dragging) return;

        bool fs = Native.IsFullscreenAppActive();
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else { Show(); Reposition(); }
        }
        if (_hiddenForFullscreen) return;

        // 작업표시줄 위치/크기가 바뀌었으면 재배치
        if (Native.GetTaskbar() is { } tb)
        {
            var rc = tb.rc;
            bool horizontal = tb.edge is Native.ABE_BOTTOM or Native.ABE_TOP;
            if (horizontal && (_placed.Top != rc.Top || _placed.Height != rc.Height)) { Reposition(); return; }
        }
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ───────────────────────── 마우스 ─────────────────────────

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        _dragging = false;
        _pressScreenX = (int)PointToScreen(e.GetPosition(this)).X;
        _pressWinX = _placed.Left;
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        int sx = (int)PointToScreen(e.GetPosition(this)).X;
        int dx = sx - _pressScreenX;
        if (!_dragging && Math.Abs(dx) < 5) return;
        _dragging = true;

        if (Native.GetTaskbar() is not { } tb) return;
        int w = _placed.Width;
        int x = Math.Clamp(_pressWinX + dx, tb.rc.Left, tb.rc.Right - w);
        _placed.Left = x; _placed.Right = x + w;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, _placed.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        if (_dragging)
        {
            _dragging = false;
            if (Native.GetTaskbar() is { } tb)
            {
                _settings.OffsetFromRight = tb.rc.Right - _placed.Right;
                _settings.Save();
            }
            return;
        }
        ToggleDetail();
    }

    private void ToggleDetail()
    {
        if (_detail is { IsVisible: true }) { _detail.Hide(); return; }
        if ((DateTime.Now - _detailClosedAt).TotalMilliseconds < 300) return; // 방금 포커스 잃고 닫힘
        _detail ??= CreateDetail();
        _detail.ShowNear(_placed);
    }

    private DetailWindow CreateDetail()
    {
        var d = new DetailWindow(this);
        d.Deactivated += (_, _) => { if (d.IsVisible) { d.Hide(); _detailClosedAt = DateTime.Now; } };
        return d;
    }

    // ───────────────────────── 메뉴 ─────────────────────────

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        var refresh = new MenuItem { Header = "지금 새로고침" };
        refresh.Click += async (_, _) => await RefreshAsync();

        var reset = new MenuItem { Header = "위치 초기화 (시계 왼쪽)" };
        reset.Click += (_, _) => { _settings.OffsetFromRight = null; _settings.Save(); Reposition(); };

        var startup = new MenuItem { Header = "Windows 시작 시 실행", IsCheckable = true, IsChecked = Startup.IsEnabled };
        startup.Click += (_, _) => Startup.Set(startup.IsChecked);

        var folder = new MenuItem { Header = "기록 폴더 열기" };
        folder.Click += (_, _) => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true });

        var quit = new MenuItem { Header = "종료" };
        quit.Click += (_, _) => Application.Current.Shutdown();

        menu.Items.Add(refresh);
        menu.Items.Add(reset);
        menu.Items.Add(new Separator());
        menu.Items.Add(startup);
        menu.Items.Add(folder);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        ContextMenu = menu;
    }
}
