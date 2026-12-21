using System.Runtime.InteropServices;
using System.Text;

namespace ClaudeUsageBar;

/// <summary>모니터 하나와 그 위의 작업표시줄 영역(물리 픽셀).</summary>
internal sealed record Bar(
    IntPtr Monitor,
    string Device,          // 예: \\.\DISPLAY2  (설정 저장용)
    bool IsPrimary,
    Native.RECT MonitorRect,
    Native.RECT Band,       // 위젯이 놓일 띠 = 작업표시줄 영역 (없으면 화면 맨 아래 띠)
    bool HasTaskbar,
    bool Horizontal,
    double Scale,           // 이 모니터의 DPI 배율
    int? TrayLeft)          // 트레이/시계 왼쪽 X (기본 위치 계산용)
{
    public int Number { get; init; }
    public string Label => $"모니터 {Number}" + (IsPrimary ? " (주)" : "") + (HasTaskbar ? "" : " — 작업표시줄 없음");
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr lprc, IntPtr data);

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    public const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    public const int WS_MAXIMIZEBOX = 0x10000, WS_MINIMIZEBOX = 0x20000;
    public const int WM_WINDOWPOSCHANGING = 0x0046;

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }
    public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint MONITOR_DEFAULTTONEAREST = 2, MONITORINFOF_PRIMARY = 1;

    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFOEX mi);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint dpiX, out uint dpiY);

    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    private static double ScaleOf(IntPtr monitor)
    {
        try { if (GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0) return x / 96.0; }
        catch { }
        return 1.0;
    }

    /// <summary>모든 모니터와 각 모니터의 작업표시줄. 주 모니터가 1번, 나머지는 왼쪽부터.</summary>
    public static List<Bar> GetBars()
    {
        // 작업표시줄 창: 주 = Shell_TrayWnd, 보조 = Shell_SecondaryTrayWnd (여러 개)
        var taskbars = new List<IntPtr>();
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) taskbars.Add(main);
        IntPtr prev = IntPtr.Zero;
        while ((prev = FindWindowEx(IntPtr.Zero, prev, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            taskbars.Add(prev);

        int? mainTrayLeft = null;
        if (main != IntPtr.Zero)
        {
            var tray = FindWindowEx(main, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray != IntPtr.Zero && GetWindowRect(tray, out var tr) && tr.Width > 0) mainTrayLeft = tr.Left;
        }

        var bars = new List<Bar>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref mi)) return true;
            bool primary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
            double scale = ScaleOf(hMon);

            IntPtr tb = taskbars.FirstOrDefault(h => IsWindowVisible(h) && MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST) == hMon);
            RECT band;
            bool has = tb != IntPtr.Zero && GetWindowRect(tb, out band) && band.Width > 0 && band.Height > 0;
            if (!has)
            {
                // 이 모니터에 작업표시줄이 없으면 화면 맨 아래 띠에 둠
                int h = (int)Math.Round(48 * scale);
                band = new RECT { Left = mi.rcMonitor.Left, Right = mi.rcMonitor.Right, Bottom = mi.rcMonitor.Bottom, Top = mi.rcMonitor.Bottom - h };
            }
            else GetWindowRect(tb, out band);

            // 작업표시줄 영역을 모니터 안으로 자름 (자동 숨김 시 화면 밖으로 나가 있는 경우)
            band.Left = Math.Max(band.Left, mi.rcMonitor.Left);
            band.Right = Math.Min(band.Right, mi.rcMonitor.Right);

            int? trayLeft = primary && has ? mainTrayLeft
                          : has ? band.Right - (int)Math.Round(110 * scale)   // 보조 작업표시줄의 시계 자리
                          : null;

            bars.Add(new Bar(hMon, mi.szDevice, primary, mi.rcMonitor, band, has, band.Width >= band.Height, scale, trayLeft));
            return true;
        }, IntPtr.Zero);

        return bars.OrderByDescending(b => b.IsPrimary).ThenBy(b => b.MonitorRect.Left).ThenBy(b => b.MonitorRect.Top)
                   .Select((b, i) => b with { Number = i + 1 }).ToList();
    }

    /// <summary>좌표가 속한 모니터.</summary>
    public static Bar? BarAt(List<Bar> bars, int x, int y)
    {
        var mon = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        return bars.FirstOrDefault(b => b.Monitor == mon);
    }

    public static readonly IntPtr HWND_BOTTOM = new(1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000;
    public const int WM_MOVING = 0x0216, WM_HOTKEY = 0x0312;

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);

    /// <summary>모든 모니터 끄기 (마우스·키보드를 건드리면 Windows가 다시 켬).</summary>
    public static void MonitorsOff() =>
        PostMessage(new IntPtr(0xFFFF), 0x0112 /*WM_SYSCOMMAND*/, new IntPtr(0xF170) /*SC_MONITORPOWER*/, new IntPtr(2));

    /// <summary>다른 창(떠 있는 위젯)을 제목 표시줄 잡듯 끌기 시작.</summary>
    public static void BeginDrag(IntPtr hwnd)
    {
        ReleaseCapture();
        SendMessage(hwnd, 0x00A1 /*WM_NCLBUTTONDOWN*/, new IntPtr(2) /*HTCAPTION*/, IntPtr.Zero);
    }

    /// <summary>모니터의 작업 영역(작업표시줄 뺀 영역, 물리 px).</summary>
    public static RECT WorkArea(IntPtr monitor)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(monitor, ref mi) ? mi.rcWork : default;
    }

    /// <summary>
    /// 사각형(물리 px)을 그 모니터 작업 영역 안에 넣으려면 얼마나 옮겨야 하는지.
    /// 그림자 여백(padDip)만큼은 화면 밖에 걸쳐도 됨. 작업 영역보다 크면 왼쪽·위에 맞춤.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    /// <summary>키보드·마우스를 마지막으로 건드린 뒤 지난 시간.</summary>
    public static TimeSpan IdleTime()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref li)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - li.dwTime));
    }

    public static (int dx, int dy) FitOffset(RECT r, double padDip = 6)
    {
        var bar = BarAt(GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        if (bar is null) return (0, 0);
        var wa = WorkArea(bar.Monitor);
        int pad = (int)Math.Round(padDip * bar.Scale);
        static int Axis(int lo, int hi, int waLo, int waHi, int pad)
        {
            if (hi - lo - 2 * pad > waHi - waLo) return waLo - pad - lo;   // 너무 크면 앞쪽에 맞춤
            if (lo + pad < waLo) return waLo - pad - lo;
            if (hi - pad > waHi) return waHi + pad - hi;
            return 0;
        }
        return (Axis(r.Left, r.Right, wa.Left, wa.Right, pad), Axis(r.Top, r.Bottom, wa.Top, wa.Bottom, pad));
    }

    /// <summary>창이 화면 밖으로 나갔으면 안으로 밀어 넣음. 옮겼으면 true.</summary>
    public static bool FitInWorkArea(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return false;
        var (dx, dy) = FitOffset(r);
        if (dx == 0 && dy == 0) return false;
        SetWindowPos(hwnd, IntPtr.Zero, r.Left + dx, r.Top + dy, 0, 0, 0x1 /*NOSIZE*/ | 0x10 /*NOACTIVATE*/ | 0x4 /*NOZORDER*/);
        return true;
    }

    public static Bar? BarAtCursor(List<Bar> bars)
    {
        if (!GetCursorPos(out var p)) return null;
        var mon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
        return bars.FirstOrDefault(b => b.Monitor == mon);
    }

    /// <summary>해당 모니터에서 전체화면 앱(게임, 영상, 발표)이 앞에 있는지.</summary>
    public static bool IsFullscreenAppActive(Bar bar)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == GetShellWindow() || fg == GetDesktopWindow()) return false;
        var cls = ClassOf(fg);
        if (cls is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST) != bar.Monitor) return false;
        if (!GetWindowRect(fg, out var wr)) return false;
        var m = bar.MonitorRect;
        return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
    }
}
