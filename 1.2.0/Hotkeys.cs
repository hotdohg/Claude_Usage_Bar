using System.Windows.Input;
using System.Windows.Interop;

namespace ClaudeUsageBar;

/// <summary>전역 단축키 (어느 창에 있든 동작). 설정의 "Ctrl+Alt+C" 같은 문자열을 등록.</summary>
internal sealed class Hotkeys : IDisposable
{
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    private readonly HwndSource _src = new(new HwndSourceParameters("ClaudeUsageBarHotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
    private readonly Dictionary<int, Action> _actions = new();

    /// <summary>다른 프로그램이 이미 쓰고 있어서 등록 못 한 단축키.</summary>
    public List<string> Failed { get; } = new();

    public Hotkeys()
    {
        _src.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == Native.WM_HOTKEY && _actions.TryGetValue(w.ToInt32(), out var act))
            {
                act();
                handled = true;
            }
            return IntPtr.Zero;
        });
    }

    private string? _registered;

    /// <summary>단축키 설정이 바뀌었을 때만 다시 등록 (설정이 바뀔 때마다 풀었다 다시 걸지 않게).</summary>
    public void Register()
    {
        var s0 = Settings.Current;
        var sig = string.Join("|", s0.HotkeyToggle, s0.HotkeyDetail, s0.HotkeyClickThrough, s0.HotkeyOpenClaude,
            s0.HotkeyMemo, s0.HotkeyTodo, s0.HotkeyTimer, s0.HotkeyMonitorOff,
            s0.HotkeyLaunch1, s0.HotkeyLaunch2, s0.HotkeyLaunch3, s0.HotkeyLaunch4, s0.HotkeyLaunch5);
        if (sig == _registered) return;
        _registered = sig;
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_src.Handle, id);
        _actions.Clear();
        Failed.Clear();

        var s = Settings.Current;
        Add(1, s.HotkeyToggle, App.ToggleWidgetsHidden);
        Add(2, s.HotkeyDetail, App.ShowDetailAtCursor);
        Add(3, s.HotkeyClickThrough, App.ToggleClickThrough);
        Add(4, s.HotkeyOpenClaude, App.OpenClaude);
        // v1.1: 업무 도구
        Add(5, s.HotkeyMemo, App.ShowMemo);
        Add(6, s.HotkeyTodo, App.ShowTodo);
        Add(7, s.HotkeyTimer, App.ShowTimer);
        Add(8, s.HotkeyMonitorOff, App.MonitorsOff);
        var launch = new[] { s.HotkeyLaunch1, s.HotkeyLaunch2, s.HotkeyLaunch3, s.HotkeyLaunch4, s.HotkeyLaunch5 };
        for (int i = 0; i < launch.Length; i++)
        {
            int n = i;   // 빠른 실행 n+1번째 (설정의 목록 순서) — 누를 때 목록을 다시 봄
            Add(9 + i, launch[i], () =>
            {
                var list = Settings.Current.Launchers.Where(l => !string.IsNullOrWhiteSpace(l.Target)).ToList();
                if (n < list.Count) Launch.Open(list[n]);
                else Toast.Show("빠른 실행", $"{n + 1}번째 빠른 실행이 없어요.", "info", () => { });
            });
        }
    }

    private void Add(int id, string combo, Action act)
    {
        if (string.IsNullOrWhiteSpace(combo) || !TryParse(combo, out var mods, out var vk)) return;
        if (Native.RegisterHotKey(_src.Handle, id, mods | MOD_NOREPEAT, vk)) _actions[id] = act;
        else Failed.Add(combo);
    }

    public static bool TryParse(string combo, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        foreach (var p in parts[..^1])
            mods |= p.ToLowerInvariant() switch
            {
                "ctrl" or "control" => MOD_CONTROL,
                "alt" => MOD_ALT,
                "shift" => MOD_SHIFT,
                "win" => MOD_WIN,
                _ => 0,
            };
        if (mods == 0) return false;
        var keyName = parts[^1];
        if (keyName.Length == 1 && char.IsDigit(keyName[0])) keyName = "D" + keyName;
        if (!Enum.TryParse<Key>(keyName, true, out var key)) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    /// <summary>눌린 키를 "Ctrl+Alt+C" 형태로 (설정 창 입력란용). 조합키 없이 누르면 null.</summary>
    public static string? Format(ModifierKeys mods, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System) return null;
        if (mods == ModifierKeys.None) return null;
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        var name = key.ToString();
        if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name[1..];
        parts.Add(name);
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_src.Handle, id);
        _src.Dispose();
    }
}
