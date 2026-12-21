using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace ClaudeUsageBar;

public partial class App : Application
{
    private static Mutex? _single;
    private static DetailWindow? _detail;
    private static DateTime _detailClosedAt;
    private static SettingsWindow? _settings;
    private static BriefingWindow? _briefing;
    private static FloatingWindow? _float;
    private static Tray? _tray;
    private static Hotkeys? _hotkeys;
    private static MemoWindow? _memo;
    private static TodayAdjustWindow? _adjust;
    private static WorkTile? _tile;       // 근무 타일 (혼자 떠 있거나 다른 조각에 붙음)
    private static ButtonBar? _buttonBar;  // 따로 뺀 버튼 막대

    public static WidgetManager Widgets { get; } = new();

    /// <summary>단축키/트레이로 모든 위젯을 잠깐 숨긴 상태 (저장 안 함).</summary>
    public static bool WidgetsHidden { get; private set; }

    /// <summary>등록 못 한 단축키 (설정 창에 표시).</summary>
    public static IReadOnlyList<string> FailedHotkeys => _hotkeys?.Failed ?? new List<string>();

    protected override void OnStartup(StartupEventArgs e)
    {
        // 회사 프록시가 로그인을 요구해도 Windows 로그인 정보로 통과 (업데이트·상태·Claude Code 조회)
        try { System.Net.Http.HttpClient.DefaultProxy.Credentials = System.Net.CredentialCache.DefaultCredentials; } catch { }
        _single = new Mutex(true, @"Local\ClaudeUsageBar.Single", out bool first);
        // 업데이트로 다시 켜진 경우: 옛 프로세스가 내려갈 때까지 잠깐 기다림
        int ui = Array.IndexOf(e.Args, "--updated");
        string? updatedFrom = ui >= 0 && ui + 1 < e.Args.Length ? e.Args[ui + 1] : null;
        bool installed = e.Args.Contains("--installed");
        bool firstFromInstall = e.Args.Contains("--first");
        if (!first && (ui >= 0 || installed))
        {
            try { first = _single.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            // 이미 실행 중 — 옛 버전이 떠 있을 수도 있으니 알려 줌 (예전엔 조용히 꺼져서 옛 버전이 도는 걸 몰랐음)
            MessageBox.Show("Claude Usage Bar가 이미 실행 중이에요.\n\n다른 버전이 떠 있을 수 있어요. 작업표시줄 위젯(또는 트레이 아이콘)을 우클릭 → 종료한 뒤 이 exe를 다시 실행해 주세요.",
                "Claude Usage Bar " + SafeFile.AppVersion, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        base.OnStartup(e);
        // 예상 못 한 오류도 앱은 계속 돌게 하되, 기록은 남김 (설정 → 정보 → 기록 폴더 열기)
        DispatcherUnhandledException += (_, ex) => { AppLog.Error("화면", ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => { AppLog.Error("앱", ex.ExceptionObject as Exception); Settings.Flush(); };
        TaskScheduler.UnobservedTaskException += (_, ex) => { AppLog.Error("백그라운드", ex.Exception); ex.SetObserved(); };
        SystemEvents.SessionEnding += (_, _) => Settings.Flush();   // PC 끌 때 미뤄 둔 저장

        var svc = UsageService.Instance;
        svc.Updated += () =>
        {
            Widgets.Render();
            _float?.RenderValues();
            _tray?.Update();
            _detail?.Refresh();
            _briefing?.Rebuild();
        };
        svc.Notify += (title, body, kind) => Toast.Show(title, body, kind, keep: true);
        svc.BriefingDue += ShowBriefing;

        Settings.Changed += () =>
        {
            Widgets.Sync();
            Widgets.ApplySettings();
            SyncFloating();
            _float?.ApplySettings();
            SyncTile();
            _tile?.ApplySettings();
            SyncButtonBar();
            _buttonBar?.ApplySettings();
            Docking.LayoutAll();   // 붙이기가 바뀌었으면 덩어리 다시 맞춤
            _tray?.ApplySettings();
            _hotkeys?.Register();
            WorkService.Instance.ApplyRefresh();
            _detail?.ApplyTheme();
            _briefing?.Rebuild();
            svc.Reschedule();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Current.Dispatcher.BeginInvoke(() =>
        {
            Widgets.Sync();
            _float?.RestorePosition();
            _tile?.RestorePosition();
            _buttonBar?.RestorePosition();
        });
        SystemEvents.UserPreferenceChanged += (_, ev) =>
        {
            if (ev.Category == UserPreferenceCategory.General && Settings.Current.ThemeMode == "auto")
                Current.Dispatcher.BeginInvoke(() =>
                {
                    Widgets.ApplySettings();
                    _float?.ApplySettings();
                    _tile?.ApplySettings();
                    _buttonBar?.ApplySettings();
                    _tray?.Update();
                    _detail?.ApplyTheme();
                });
        };
        SystemEvents.PowerModeChanged += (_, ev) =>
        {
            if (ev.Mode == PowerModes.Resume) Current.Dispatcher.BeginInvoke(() => _ = svc.RefreshAsync());
        };

        var work = WorkService.Instance;
        void RenderWork()
        {
            Widgets.Render();
            _tile?.RenderValues();
        }
        work.Changed += () => { RenderWork(); _tray?.Update(); WorkAlerts.Tick(); };
        TodoDates.IsHoliday = d => Holidays.NameOf(d) is not null;   // 평일 반복은 공휴일·추가 휴무일 건너뜀
        TimerService.Instance.Changed += RenderWork;     // 타이머는 1초마다
        TodoStore.Instance.Changed += RenderWork;

        _tray = new Tray();
        _hotkeys = new Hotkeys();
        _hotkeys.Register();
        Widgets.Sync();
        SyncFloating();
        SyncTile();
        SyncButtonBar();
        svc.Start();
        Launch.StartWatch();
        Update.StartAuto();
        _ = Task.Run(Update.CleanupOld);   // 업데이트 뒤 남은 옛 exe 지우기
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            if (installed)
                Toast.Show("설치했어요", "시작 메뉴 'Claude Usage Bar'와 자동 실행을 잡았어요. 받은 zip·압축 푼 폴더는 지워도 돼요.", "good", () => { });
            else if (Installer.OfferAtStartup()) return;   // 처음 켰거나 zip 안에서 실행 중이면 설치 권하기 → 설치하면 여기서 끝
            Team.CheckAtStartup(silent: Settings.FirstRun || firstFromInstall);   // exe 옆 팀설정.json
        });
        if (updatedFrom is not null)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => Toast.Show("업데이트 완료", $"v{updatedFrom} → v{SafeFile.AppVersion}로 바꿨어요. 설정·기록은 그대로예요.", "good"));

        // 자동 실행이 옛 버전 exe를 가리키면 이 exe로 바꿈 + 설정을 되살렸으면 알림
        var oldExe = ClaudeUsageBar.Startup.FixPath();
        var notes = new List<string>();
        if (ClaudeUsageBar.Startup.RunningFromTemp)
            notes.Add("압축 파일 안에서 바로 실행 중이에요. 압축을 풀어 한 폴더에 두고 거기서 실행해야 설정·자동 실행·업데이트가 안전해요.");
        if (oldExe is not null) AppLog.Info("자동 실행", $"경로를 이 exe로 바꿈 (예전: {oldExe})");
        if (oldExe is not null) notes.Add($"Windows 시작 시 실행이 다른 폴더의 exe를 가리키고 있어서 이 버전으로 바꿨어요.\n(예전: {oldExe})");
        if (Settings.LoadNotice is not null) notes.Add(Settings.LoadNotice);
        if (notes.Count > 0)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => Toast.Show("설정 지킴", string.Join("\n", notes), "info"));
        work.Start();
    }

    /// <summary>업데이트한 exe로 다시 켜기: 단일 실행 잠금을 먼저 풀고 새 프로세스를 띄운 뒤 끔.</summary>
    public static void RestartForUpdate(string exe, string fromVersion) => RestartWith(exe, $"--updated {fromVersion}");

    /// <summary>다른 exe(업데이트·설치한 것)로 넘겨 주고 끔.</summary>
    public static void RestartWith(string exe, string args)
    {
        Settings.Flush();
        WorkService.Instance.Stop();
        try { _single?.ReleaseMutex(); } catch { }
        _single?.Dispose();
        _single = null;
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Settings.Flush();
        WorkService.Instance.Stop();
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }

    // ───────── 떠 있는 위젯 ─────────

    private static void SyncFloating()
    {
        bool want = Settings.Current.FloatEnabled && !WidgetsHidden;
        if (want && _float is null)
        {
            _float = new FloatingWindow();
            _float.Show();
        }
        else if (!want && _float is not null)
        {
            if (!Settings.Current.FloatEnabled) Docking.ReleaseChildren("usage");   // 끄면 붙어 있던 조각은 그 자리에 남음
            _float.Close();
            _float = null;
        }
    }

    public static void ToggleWidgetsHidden()
    {
        WidgetsHidden = !WidgetsHidden;
        Widgets.Sync();
        SyncFloating();
        SyncTile();
        SyncButtonBar();
        _detail?.Hide();
        if (WidgetsHidden && !Settings.Current.TrayIcon)
            Toast.Show("위젯 숨김", $"{Settings.Current.HotkeyToggle}를 다시 누르면 보여요.", "info");
    }

    /// <summary>떠 있는 위젯 클릭 통과 켜기/끄기 (클릭 통과 중엔 위젯을 눌러 끌 수 없어서 단축키·트레이로).</summary>
    public static void ToggleClickThrough()
    {
        var s = Settings.Current;
        s.FloatClickThrough = !s.FloatClickThrough;
        if (s.FloatClickThrough && !s.FloatEnabled) s.FloatEnabled = true;
        s.Save();
        Toast.Show(s.FloatClickThrough ? "클릭 통과 켜짐" : "클릭 통과 꺼짐",
            s.FloatClickThrough
                ? $"떠 있는 위젯을 마우스가 지나쳐요. 끄려면 {s.HotkeyClickThrough} 또는 트레이 메뉴."
                : "떠 있는 위젯을 다시 누르고 옮길 수 있어요.", "info");
    }

    // ───────── 근무 타일 ─────────

    private static void SyncTile()
    {
        bool want = Settings.Current.TileMode != "off" && !WidgetsHidden;
        if (want && _tile is null)
        {
            _tile = new WorkTile();
            _tile.Show();
        }
        else if (!want && _tile is not null)
        {
            if (Settings.Current.TileMode == "off") Docking.ReleaseChildren("tile");
            _tile.Close();
            _tile = null;
        }
    }

    // ───────── 버튼 막대 ─────────

    private static void SyncButtonBar()
    {
        bool want = ButtonBar.Wanted() && !WidgetsHidden;
        if (want && _buttonBar is null)
        {
            _buttonBar = new ButtonBar();
            _buttonBar.Show();
        }
        else if (!want && _buttonBar is not null)
        {
            if (!ButtonBar.Wanted()) Docking.ReleaseChildren("bar");
            _buttonBar.Close();
            _buttonBar = null;
        }
    }

    /// <summary>Windows 알림 센터에 남는 알림 (트레이 아이콘 알림).</summary>
    public static void CenterNotify(string title, string body, Action? onClick) => _tray?.Balloon(title, body, onClick);

    public static void ResetBarPosition() => _buttonBar?.ResetPosition();

    /// <summary>떠 있는 조각들 (결합용, 숨어 있어도 창이 있으면 돌려줌).</summary>
    internal static FloatingWindow? FloatingWin => _float;
    internal static WorkTile? TileWin => _tile;
    internal static ButtonBar? Bar => _buttonBar;

        /// <summary>버튼·빠른 실행을 타일 안에 둘지(tile) 버튼 막대로 뺄지(separate).</summary>
    public static void SetButtonsMode(string mode, bool launchToo)
    {
        var s = Settings.Current;
        s.ButtonsMode = mode;
        if (launchToo) s.LaunchMode = mode;
        s.Save();
        if (mode == "separate" && !ButtonBar.Wanted())
            Toast.Show("버튼 막대", "보일 버튼이 없어요. 설정 → 근무 타일 → 버튼에서 켜 주세요.", "info");
    }

    /// <summary>떠 있는 조각 켜고 끄기: usage(Claude 사용량) / tile(근무 타일) / bar(버튼 막대).</summary>
    public static void SetPieceShown(string key, bool on)
    {
        var s = Settings.Current;
        switch (key)
        {
            case "usage": s.FloatEnabled = on; break;
            case "tile": s.TileMode = on ? "on" : "off"; break;
            default:
                s.ButtonsMode = on ? "separate" : "tile";
                s.LaunchMode = on ? "separate" : "tile";
                break;
        }
        s.Save();
        if (key == "bar" && on && !ButtonBar.Wanted())
            Toast.Show("버튼 막대", "보일 버튼·빠른 실행이 없어요. 설정 → 근무 타일 → 버튼에서 켜 주세요.", "info");
    }

    public static bool PieceShown(string key) => key switch
    {
        "usage" => Settings.Current.FloatEnabled,
        "tile" => Settings.Current.TileMode != "off",
        _ => ButtonBar.Wanted(),
    };

    /// <summary>근무 타일 켜고 끄기 (예전 메뉴 호환: "off"면 끄고 나머지는 켬).</summary>
    public static void SetTileMode(string mode) => SetPieceShown("tile", mode != "off");

    /// <summary>타일의 × 버튼.</summary>
    public static void CloseTile()
    {
        SetTileMode("off");
        Toast.Show("근무 타일 닫음", "트레이 아이콘 메뉴 → 근무 타일, 또는 설정 → 근무 타일에서 다시 켤 수 있어요.", "info");
    }

    // ───────── 모니터 끄기 · 메모 · 오늘 조정 ─────────

    /// <summary>모든 모니터 끄기. 버튼을 뗄 때 마우스 움직임으로 바로 켜지지 않게 잠깐 기다림.</summary>
    public static void MonitorsOff()
    {
        _detail?.Hide();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        t.Tick += (_, _) => { t.Stop(); Native.MonitorsOff(); };
        t.Start();
    }

    /// <summary>PC 잠그고 모니터 끄기 (자리 비울 때).</summary>
    public static void LockAndMonitorsOff()
    {
        _detail?.Hide();
        Native.LockWorkStation();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        t.Tick += (_, _) => { t.Stop(); Native.MonitorsOff(); };
        t.Start();
    }

    public static void ShowMemo() => ShowMemo("memo");
    public static void ShowTodo() => ShowMemo("todo");

    public static void ShowMemo(string tab)
    {
        var s = Settings.Current;
        if (!s.FeatMemo && !s.FeatTodo) return;
        if (_memo is null)
        {
            s.MemoTab = tab;
            _memo = new MemoWindow();
            _memo.Closed += (_, _) => _memo = null;
            _memo.Show();
        }
        else _memo.SelectTab(tab);
        if (_memo.WindowState == WindowState.Minimized) _memo.WindowState = WindowState.Normal;
        _memo.Activate();
    }

    private static TimerWindow? _timer;

    public static void ShowTimer()
    {
        if (_timer is null)
        {
            _timer = new TimerWindow();
            _timer.Closed += (_, _) => _timer = null;
            _timer.Show();
        }
        if (_timer.WindowState == WindowState.Minimized) _timer.WindowState = WindowState.Normal;
        _timer.Activate();
    }

    public static void ShowTodayAdjust()
    {
        if (_adjust is null)
        {
            _adjust = new TodayAdjustWindow();
            _adjust.Closed += (_, _) => _adjust = null;
            _adjust.Show();
        }
        _adjust.Activate();
    }

    // ───────── Claude 열기 ─────────

    /// <summary>Claude 데스크톱 앱을 열고, 없으면 claude.ai를 브라우저로.</summary>
    public static void OpenClaude()
    {
        bool Start(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; }
            catch { return false; }
        }

        if (Settings.Current.ClaudeOpenTarget == "app")
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var exe in new[]
                     {
                         Path.Combine(local, "AnthropicClaude", "claude.exe"),
                         Path.Combine(local, "Programs", "Claude", "Claude.exe"),
                     })
                if (File.Exists(exe) && Start(exe)) return;

            // 앱이 등록한 claude:// 주소가 있으면 그걸로 (스토어 설치 등)
            using var proto = Registry.ClassesRoot.OpenSubKey("claude");
            if (proto is not null && Start("claude://")) return;
        }
        Start("https://claude.ai/new");
    }

    // ───────── 공용 창 ─────────

    /// <summary>상세 차트를 anchor(물리 px) 근처에 열고 닫기.</summary>
    internal static void ToggleDetail(Bar? bar, Native.RECT anchor)
    {
        if (_detail is { IsVisible: true }) { _detail.Hide(); return; }
        if ((DateTime.Now - _detailClosedAt).TotalMilliseconds < 300) return;   // 방금 포커스 잃고 닫힘
        if (bar is null) return;
        if (_detail is null)
        {
            _detail = new DetailWindow();
            _detail.Deactivated += (_, _) =>
            {
                if (_detail.IsVisible) { _detail.Hide(); _detailClosedAt = DateTime.Now; }
            };
        }
        _detail.ShowNear(bar, anchor);
    }

    /// <summary>트레이 클릭·단축키: 마우스 커서 근처에 상세 차트.</summary>
    public static void ShowDetailAtCursor()
    {
        if (_detail is { IsVisible: true }) { _detail.Hide(); return; }
        if (!Native.GetCursorPos(out var p)) return;
        var bar = Native.BarAt(Native.GetBars(), p.X, p.Y);
        _detailClosedAt = DateTime.MinValue;
        ToggleDetail(bar, new Native.RECT { Left = p.X - 1, Right = p.X + 1, Top = p.Y - 4, Bottom = p.Y + 4 });
    }

    /// <summary>알림 팝업을 붙일 위치: 작업표시줄 위젯 → 떠 있는 위젯 → 없으면 null(화면 오른쪽 아래).</summary>
    internal static (Bar bar, Native.RECT rect)? PopupAnchor()
    {
        var w = Widgets.All.FirstOrDefault();
        if (w?.CurrentBar is { } b) return (b, w.Placed);
        if (_float is { IsVisible: true } f && f.CurrentBar() is { } fb) return (fb, f.Rect());
        return null;
    }

    public static void ShowSettings() => ShowSettings(null);

    public static void ShowSettings(string? page)
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(page);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        else if (page is not null) _settings.SelectPage(page);
        _settings.Activate();
    }

    public static void ShowBriefing()
    {
        if (_briefing is null)
        {
            _briefing = new BriefingWindow();
            _briefing.Closed += (_, _) => _briefing = null;
            _briefing.Show();
        }
        _briefing.Rebuild();
        _briefing.Activate();
    }
}

/// <summary>설정의 "표시할 모니터" 목록에 맞춰 모니터마다 작업표시줄 위젯을 하나씩 띄우고 정리.</summary>
public sealed class WidgetManager
{
    private readonly Dictionary<string, TaskbarWindow> _windows = new();

    public bool Has(string device) => _windows.ContainsKey(device);
    public IEnumerable<TaskbarWindow> All => _windows.Values;

    /// <summary>표시할 모니터 목록(연결된 것만). 비었으면 주 모니터.</summary>
    private static List<string> Wanted()
    {
        var bars = Native.GetBars();
        var wanted = Settings.Current.Displays.Where(d => bars.Any(b => b.Device == d)).Distinct().ToList();
        if (wanted.Count == 0)
        {
            var primary = bars.FirstOrDefault(b => b.IsPrimary) ?? bars.FirstOrDefault();
            if (primary is not null) wanted.Add(primary.Device);
        }
        return wanted;
    }

    public void Sync()
    {
        var wanted = Settings.Current.TaskbarEnabled && !App.WidgetsHidden ? Wanted() : new List<string>();
        foreach (var dev in _windows.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _windows[dev].Close();
            _windows.Remove(dev);
        }
        foreach (var dev in wanted.Where(d => !_windows.ContainsKey(d)))
        {
            var w = new TaskbarWindow(dev);
            _windows[dev] = w;
            w.Show();
        }
        foreach (var w in _windows.Values) w.Reposition();
    }

    /// <summary>메뉴/설정에서 모니터 켜고 끄기. 마지막 하나는 끌 수 없음.</summary>
    public void SetShown(string device, bool on)
    {
        var s = Settings.Current;
        var list = Wanted();
        if (on && !list.Contains(device)) list.Add(device);
        if (!on && list.Count > 1) list.Remove(device);
        s.Displays = list;
        s.Save();
    }

    /// <summary>위젯을 다른 모니터로 끌어 옮겼을 때.</summary>
    public void Rename(TaskbarWindow w, string from, string to)
    {
        _windows.Remove(from);
        _windows[to] = w;
        var s = Settings.Current;
        var list = Wanted();
        int i = list.IndexOf(from);
        if (i >= 0) list[i] = to; else list.Add(to);
        s.Displays = list.Distinct().ToList();
        s.Save(notify: false);
    }

    public void Render() { foreach (var w in _windows.Values) w.RenderValues(); }
    public void ApplySettings() { foreach (var w in _windows.Values) w.ApplySettings(); }
}
