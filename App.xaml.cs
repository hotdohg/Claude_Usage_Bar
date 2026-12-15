using System.Windows;
using Microsoft.Win32;

namespace ClaudeUsageBar;

public partial class App : Application
{
    private Mutex? _single;
    private static DetailWindow? _detail;
    private static DateTime _detailClosedAt;
    private static SettingsWindow? _settings;
    private static BriefingWindow? _briefing;

    public static WidgetManager Widgets { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        _single = new Mutex(true, @"Local\ClaudeUsageBar.Single", out bool first);
        if (!first) { Shutdown(); return; }   // 이미 실행 중
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) => { ex.Handled = true; };

        var svc = UsageService.Instance;
        svc.Updated += () =>
        {
            Widgets.Render();
            _detail?.Refresh();
            _briefing?.Rebuild();
        };
        svc.Notify += (title, body, kind) => Toast.Show(title, body, kind);
        svc.BriefingDue += ShowBriefing;

        Settings.Changed += () =>
        {
            Widgets.Sync();
            Widgets.ApplySettings();
            _detail?.ApplyTheme();
            _briefing?.Rebuild();
            svc.Reschedule();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Current.Dispatcher.BeginInvoke(Widgets.Sync);
        SystemEvents.UserPreferenceChanged += (_, ev) =>
        {
            if (ev.Category == UserPreferenceCategory.General && Settings.Current.ThemeMode == "auto")
                Current.Dispatcher.BeginInvoke(() => { Widgets.ApplySettings(); _detail?.ApplyTheme(); });
        };
        SystemEvents.PowerModeChanged += (_, ev) =>
        {
            if (ev.Mode == PowerModes.Resume) Current.Dispatcher.BeginInvoke(() => _ = svc.RefreshAsync());
        };

        Widgets.Sync();
        svc.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }

    // ───────── 공용 창 ─────────

    public static void ToggleDetail(TaskbarWindow from)
    {
        if (_detail is { IsVisible: true }) { _detail.Hide(); return; }
        if ((DateTime.Now - _detailClosedAt).TotalMilliseconds < 300) return;   // 방금 포커스 잃고 닫힘
        if (from.CurrentBar is not { } bar) return;
        if (_detail is null)
        {
            _detail = new DetailWindow();
            _detail.Deactivated += (_, _) =>
            {
                if (_detail.IsVisible) { _detail.Hide(); _detailClosedAt = DateTime.Now; }
            };
        }
        _detail.ShowNear(bar, from.Placed);
    }

    public static void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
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

/// <summary>설정의 "표시할 모니터" 목록에 맞춰 모니터마다 위젯을 하나씩 띄우고 정리.</summary>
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
        var wanted = Wanted();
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
