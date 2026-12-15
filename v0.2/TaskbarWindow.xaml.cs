using System.Diagnostics;
using System.IO;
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
    private ClaudeWebSource? _web;
    private LoginWindow? _login;
    private bool _autoLoginShown;
    private bool _fetching;

    public UsageSnapshot? Last { get; private set; }
    public string? LastError { get; private set; }
    public bool NeedsLogin { get; private set; }
    public string SourceLabel { get; private set; } = "";
    public HistoryStore History => _history;
    public Theme CurrentTheme => _theme;

    // 배치 상태 (물리 px)
    private List<Bar> _bars = new();
    private Bar? _bar;
    private Native.RECT _placed;
    private bool _hiddenForFullscreen;
    private int _guardTicks;

    // 드래그
    private bool _pressed, _dragging;
    private int _pressCursorX, _grabOffsetX;

    public TaskbarWindow()
    {
        InitializeComponent();
        _history.Load();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            _web = new ClaudeWebSource(_hwnd);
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
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(async () => await RefreshAsync());
        };

        Loaded += async (_, _) =>
        {
            RenderValues();
            await RefreshAsync();
        };
    }

    // ───────────────────────── 데이터 ─────────────────────────

    private async Task<UsageSnapshot> FetchAnyAsync()
    {
        string mode = _settings.Source;
        bool hasCode = File.Exists(UsageClient.CredentialsPath);

        if (mode == "code" || (mode == "auto" && hasCode))
        {
            try
            {
                var s = await UsageClient.FetchAsync();
                SourceLabel = "Claude Code 로그인";
                return s;
            }
            catch (UsageException e) when (mode == "auto" && e.IsAuth)
            {
                // Claude Code 토큰이 만료됐으면 claude.ai 로그인으로 넘어감
            }
        }
        if (_web is null) throw new UsageException("초기화 중");
        var w = await _web.FetchAsync();
        SourceLabel = "claude.ai 로그인";
        return w;
    }

    public async Task RefreshAsync()
    {
        if (_fetching) return;
        _fetching = true;
        _poll.Stop();
        var next = PollInterval;
        try
        {
            var snap = await FetchAnyAsync();
            Last = snap;
            LastError = null;
            NeedsLogin = false;
            _history.Add(new Sample(snap.FetchedAt, snap.FiveHour?.Utilization, snap.SevenDay?.Utilization,
                snap.FiveHour?.ResetsAt, snap.SevenDay?.ResetsAt));
        }
        catch (UsageException e)
        {
            LastError = e.Message;
            NeedsLogin = e.NeedsLogin;
            if (e.IsRateLimited) next = BackoffInterval;
        }
        catch (Exception e)
        {
            LastError = "알 수 없는 오류: " + e.Message;
        }
        finally { _fetching = false; }

        RenderValues();
        _detail?.Refresh();
        _poll.Interval = next;
        _poll.Start();

        // 처음 실행 시 로그인이 필요하면 로그인 창을 한 번 자동으로 띄움
        if (NeedsLogin && !_autoLoginShown && Last is null)
        {
            _autoLoginShown = true;
            await ShowLoginAsync();
        }
    }

    public async Task ShowLoginAsync()
    {
        if (_web is null) return;
        if (_login is not null) { _login.Activate(); return; }
        try
        {
            var env = await _web.EnvAsync();
            _login = new LoginWindow(env);
            _login.Closed += async (_, _) =>
            {
                bool ok = _login!.LoggedIn;
                _login = null;
                if (ok) await RefreshAsync();
            };
            _login.Show();
        }
        catch (UsageException e)
        {
            LastError = e.Message;
            RenderValues();
        }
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
            lines.Add($"갱신 {s.FetchedAt:HH:mm} · {SourceLabel}");
        }
        if (LastError is not null) lines.Add("⚠ " + LastError);
        lines.Add(NeedsLogin ? "클릭: claude.ai 로그인" : "클릭: 상세 차트 · 드래그: 위치/모니터 이동 · 우클릭: 메뉴");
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

    // ───────────────────────── 배치 (모니터별 작업표시줄) ─────────────────────────

    private Bar? SavedBar()
    {
        _bars = Native.GetBars();
        return _bars.FirstOrDefault(b => b.Device == _settings.MonitorDevice)
            ?? _bars.FirstOrDefault(b => b.IsPrimary)
            ?? _bars.FirstOrDefault();
    }

    private int WidthPx(Bar bar) => bar.Horizontal ? (int)Math.Round(WidthDip * bar.Scale) : bar.Band.Width;
    private int HeightPx(Bar bar) => bar.Horizontal ? bar.Band.Height : (int)Math.Round(48 * bar.Scale);

    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var bar = SavedBar();
        if (bar is null) return;
        _bar = bar;

        int w = WidthPx(bar), h = HeightPx(bar), x, y;
        if (bar.Horizontal)
        {
            y = bar.Band.Top;
            int right = _settings.OffsetFromRight is { } off
                ? bar.Band.Right - off
                : (bar.TrayLeft ?? bar.Band.Right - (int)(260 * bar.Scale)) - (int)(8 * bar.Scale);
            x = Math.Clamp(right - w, bar.Band.Left, bar.Band.Right - w);
        }
        else
        {
            // 세로 작업표시줄(Win10): 위쪽에 붙임
            x = bar.Band.Left;
            y = bar.Band.Top + (int)(4 * bar.Scale);
        }
        Place(x, y, w, h);
    }

    private void Place(int x, int y, int w, int h)
    {
        _placed = new Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void MoveToMonitor(string device)
    {
        _settings.MonitorDevice = device;
        _settings.OffsetFromRight = null;     // 새 모니터에선 시계 왼쪽부터
        _settings.Save();
        _detail?.Hide();
        Reposition();
    }

    /// <summary>작업표시줄이 클릭될 때마다 위로 올라오므로 계속 최상위 재지정. 전체화면 앱이 있으면 숨김.</summary>
    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || _dragging || _bar is null) return;

        bool fs = Native.IsFullscreenAppActive(_bar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else { Show(); Reposition(); }
        }
        if (_hiddenForFullscreen) return;

        // 2초마다 작업표시줄/모니터 구성 변화 확인
        if (++_guardTicks % 7 == 0)
        {
            var now = SavedBar();
            if (now is not null && (now.Band.Top != _bar.Band.Top || now.Band.Height != _bar.Band.Height ||
                                    now.Band.Right != _bar.Band.Right || now.Device != _bar.Device ||
                                    Math.Abs(now.Scale - _bar.Scale) > 0.01))
            { Reposition(); return; }
        }
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ───────────────────────── 마우스: 클릭 / 드래그 (모니터 간 이동 포함) ─────────────────────────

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
        if (!_pressed || !Native.GetCursorPos(out var p)) return;
        if (!_dragging && Math.Abs(p.X - _pressCursorX) < 5) return;
        _dragging = true;

        // 커서가 있는 모니터의 작업표시줄로 따라감
        var bar = Native.BarAtCursor(_bars) ?? _bar;
        if (bar is null) return;
        int w = WidthPx(bar), h = HeightPx(bar);
        double ratio = _bar is null ? 1 : bar.Scale / _bar.Scale;   // DPI 다른 모니터로 넘어가면 잡은 지점 보정
        int grab = (int)Math.Round(_grabOffsetX * (bar == _bar ? 1 : ratio));
        int x, y;
        if (bar.Horizontal)
        {
            x = Math.Clamp(p.X - grab, bar.Band.Left, bar.Band.Right - w);
            y = bar.Band.Top;
        }
        else { x = bar.Band.Left; y = bar.Band.Top + (int)(4 * bar.Scale); }

        if (bar != _bar) { _grabOffsetX = grab; _bar = bar; }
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
            if (_bar is not null)
            {
                _settings.MonitorDevice = _bar.Device;
                _settings.OffsetFromRight = _bar.Band.Right - _placed.Right;
                _settings.Save();
                Reposition();   // DPI 바뀐 경우 크기 확정
            }
            return;
        }
        if (NeedsLogin && Last is null) { _ = ShowLoginAsync(); return; }
        ToggleDetail();
    }

    private void ToggleDetail()
    {
        if (_detail is { IsVisible: true }) { _detail.Hide(); return; }
        if ((DateTime.Now - _detailClosedAt).TotalMilliseconds < 300) return;   // 방금 포커스 잃고 닫힘
        if (_bar is null) return;
        _detail ??= CreateDetail();
        _detail.ShowNear(_bar, _placed);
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

        var monitors = new MenuItem { Header = "모니터 이동" };
        var resetPos = new MenuItem { Header = "위치 초기화 (시계 왼쪽)" };
        resetPos.Click += (_, _) => { _settings.OffsetFromRight = null; _settings.Save(); Reposition(); };

        var source = new MenuItem { Header = "데이터 소스" };
        foreach (var (key, label) in new[] { ("auto", "자동 (Claude Code 토큰 → claude.ai 로그인)"),
                                             ("web", "claude.ai 로그인만"), ("code", "Claude Code 토큰만") })
        {
            var item = new MenuItem { Header = label, Tag = key, IsCheckable = true };
            item.Click += async (_, _) => { _settings.Source = key; _settings.Save(); await RefreshAsync(); };
            source.Items.Add(item);
        }
        var login = new MenuItem { Header = "claude.ai 로그인…" };
        login.Click += async (_, _) => await ShowLoginAsync();
        var logout = new MenuItem { Header = "claude.ai 로그아웃" };
        logout.Click += async (_, _) =>
        {
            if (_web is not null) await _web.LogoutAsync();
            await RefreshAsync();
        };

        var startup = new MenuItem { Header = "Windows 시작 시 실행", IsCheckable = true };
        startup.Click += (_, _) => Startup.Set(startup.IsChecked);

        var folder = new MenuItem { Header = "기록 폴더 열기" };
        folder.Click += (_, _) => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true });

        var quit = new MenuItem { Header = "종료" };
        quit.Click += (_, _) => Application.Current.Shutdown();

        menu.Items.Add(refresh);
        menu.Items.Add(new Separator());
        menu.Items.Add(monitors);
        menu.Items.Add(resetPos);
        menu.Items.Add(new Separator());
        menu.Items.Add(source);
        menu.Items.Add(login);
        menu.Items.Add(logout);
        menu.Items.Add(new Separator());
        menu.Items.Add(startup);
        menu.Items.Add(folder);
        menu.Items.Add(quit);

        // 메뉴 열 때마다 모니터 목록과 체크 상태 갱신
        menu.Opened += (_, _) =>
        {
            monitors.Items.Clear();
            foreach (var b in Native.GetBars())
            {
                var item = new MenuItem { Header = b.Label, IsCheckable = true, IsChecked = _bar?.Device == b.Device };
                string dev = b.Device;
                item.Click += (_, _) => MoveToMonitor(dev);
                monitors.Items.Add(item);
            }
            monitors.IsEnabled = monitors.Items.Count > 1;
            foreach (MenuItem it in source.Items) it.IsChecked = (string)it.Tag == _settings.Source;
            startup.IsChecked = Startup.IsEnabled;
        };
        ContextMenu = menu;
    }
}
