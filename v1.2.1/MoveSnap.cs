using System.Runtime.InteropServices;

namespace ClaudeUsageBar;

/// <summary>
/// 끄는 동안 마우스가 실제로 가리키는 자리. WM_MOVING에서 창 위치를 바꾸면 Windows가 그 자리부터 다시 움직여서
/// 한 번 붙으면 안 떨어지는(끈적이는) 문제가 생김 → 시작할 때 마우스·창 위치를 기억해 두고 매번 원래 자리를 다시 계산.
/// </summary>
internal sealed class DragTrack
{
    private readonly Native.POINT _c0;
    private readonly Native.RECT _r0;
    private readonly bool _ok;

    public DragTrack(IntPtr hwnd) => _ok = Native.GetCursorPos(out _c0) & Native.GetWindowRect(hwnd, out _r0);

    public Native.RECT Raw(Native.RECT proposed)
    {
        if (!_ok || !Native.GetCursorPos(out var c)) return proposed;
        int dx = c.X - _c0.X, dy = c.Y - _c0.Y;
        return new Native.RECT { Left = _r0.Left + dx, Top = _r0.Top + dy, Right = _r0.Left + dx + proposed.Width, Bottom = _r0.Top + dy + proposed.Height };
    }
}

internal static class MoveSnap
{
    /// <summary>WM_MOVING: 마우스 기준 자리 → 위젯에 붙을 자리(dock) 또는 화면 가장자리 자석.</summary>
    public static void Apply(IntPtr lParam, DragTrack? track, Func<Native.RECT, (int x, int y)?> dock)
    {
        var r = Marshal.PtrToStructure<Native.RECT>(lParam);
        if (track is not null) r = track.Raw(r);
        int w = r.Width, h = r.Height;
        if (dock(r) is { } p) { r.Left = p.x; r.Top = p.y; }
        else if (Settings.Current.FloatSnap) EdgeSnap(ref r);
        r.Right = r.Left + w;
        r.Bottom = r.Top + h;
        Marshal.StructureToPtr(r, lParam, false);
    }

    /// <summary>화면 작업 영역 가장자리 18 DIP 안이면 착 붙임 (그림자 여백 6 DIP는 밖으로).</summary>
    public static void EdgeSnap(ref Native.RECT r)
    {
        var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        int th = (int)(18 * bar.Scale), w = r.Width, h = r.Height, pad = (int)(6 * bar.Scale);
        if (Math.Abs(r.Left + pad - wa.Left) < th) r.Left = wa.Left - pad;
        else if (Math.Abs(r.Right - pad - wa.Right) < th) r.Left = wa.Right - w + pad;
        if (Math.Abs(r.Top + pad - wa.Top) < th) r.Top = wa.Top - pad;
        else if (Math.Abs(r.Bottom - pad - wa.Bottom) < th) r.Top = wa.Bottom - h + pad;
        r.Right = r.Left + w;
        r.Bottom = r.Top + h;
    }
}
