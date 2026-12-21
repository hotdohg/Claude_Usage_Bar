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
/// 바탕화면 어디든 띄워 두는 위젯.
/// 크기: 작게(바 모양) / 보통(카드) / 크게(카드 + 기간 차트).
/// 동작: 항상 위 또는 바탕화면에만, 투명도, 위치 고정, 클릭 통과, 가장자리 자석, 카드 크기 조절.
/// </summary>
internal sealed class FloatingWindow : Window
{
    private readonly UsageService _svc = UsageService.Instance;
    private readonly Border _card = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private UsageBarView? _bar;
    private CardView? _cardView;
    private string _builtSize = "";
    private IntPtr _hwnd;
    private bool _hiddenForFullscreen, _applying;
    private DragTrack? _track;
    private bool _dragging;   // 끄는 중: Windows 창 맞춤(화면 반쪽·최대화)이 크기를 못 바꾸게
    private WorkTile? _tile;

    public FloatingWindow()
    {
        Title = "Claude Usage Bar";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = UiFont.Family;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        _card.Margin = new Thickness(6);   // 그림자 자리
        _card.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = 0.3 };
        Content = _card;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            ApplyExStyle();
            RestorePosition();
        };
        Loaded += (_, _) => { ApplySettings(); _guard.Start(); };
        Closed += (_, _) => { _guard.Stop(); _tile?.Close(); _tile = null; };
        LocationChanged += (_, _) => FollowTile();
        Loaded += (_, _) => SyncTile();
        _guard.Tick += (_, _) => Guard();
        Activated += (_, _) => { if (Settings.Current.FloatLayer == "desktop") SendToBottom(); };

        PreviewMouseLeftButtonDown += OnDown;
        SizeChanged += (_, _) => { SaveSize(); FollowTile(); };
        StateChanged += (_, _) => { if (WindowState != WindowState.Normal) Dispatcher.BeginInvoke(() => WindowState = WindowState.Normal); };
        ContextMenu = WidgetMenu.BuildForFloating(this);
        ApplySettings();   // 크기를 먼저 정해야 처음 위치 계산이 맞음
    }

    // ───────── 설정 반영 ─────────

    private static (double w, double h, double minW, double minH) DefaultSize(string size) => size switch
    {
        "large" => (380, 340, 300, 260),
        "small" => (UsageBarView.Dims().width + 14, 60, 0, 0),
        _ => (280, 190, 230, 160),
    };

    /// <summary>카드 최대 크기(DIP). 이보다 크게 저장돼 있으면(예전 창 맞춤 문제) 기본 크기로.</summary>
    internal const double MaxCardW = 900, MaxCardH = 800;

    public void ApplySettings()
    {
        var s = Settings.Current;
        var t = Theme.Current();
        _applying = true;

        // 크기 모양이 바뀌었으면 내용 다시 만듦
        if (_builtSize != s.FloatSize)
        {
            _builtSize = s.FloatSize;
            _bar = null; _cardView = null;
            if (s.FloatSize == "small")
            {
                _bar = new UsageBarView { Floating = true, Height = 46 };
                _card.Child = _bar;
                _card.Padding = new Thickness(0);
            }
            else
            {
                _cardView = new CardView(s.FloatSize == "large");
                _card.Child = _cardView;
                _card.Padding = new Thickness(14, 10, 14, 12);
            }
        }

        var (w, h, minW, minH) = DefaultSize(s.FloatSize);
        bool card = s.FloatSize != "small";
        MinWidth = minW; MinHeight = minH;
        MaxWidth = card ? MaxCardW : double.PositiveInfinity;
        MaxHeight = card ? MaxCardH : double.PositiveInfinity;
        if (card)
        {
            Width = s.FloatWidth is { } fw && fw >= minW ? fw : w;
            Height = s.FloatHeight is { } fh && fh >= minH ? fh : h;
        }
        else { Width = w; Height = h; }
        ResizeMode = card && !s.FloatLocked ? ResizeMode.CanResizeWithGrip : ResizeMode.NoResize;

        FontFamily = UiFont.Family;
        _card.Background = t.Plate is { } p && s.Background == "solid" ? p : t.FloatingPlate;
        _card.BorderBrush = t.Border;
        Opacity = s.FloatOpacity / 100.0;
        Topmost = s.FloatLayer == "top";
        Cursor = s.FloatLocked ? Cursors.Arrow : Cursors.SizeAll;

        _bar?.ApplySettings();
        _cardView?.ApplySettings();
        ApplyExStyle();
        if (s.FloatLayer == "desktop") SendToBottom();
        _applying = false;
        RenderValues();
        SyncTile();
        _tile?.ApplySettings();
        FollowTile();
        TileResized();   // 크기·붙는 쪽·글꼴이 바뀌어 덩어리가 커졌으면 화면 안으로 (레이아웃 끝난 뒤)
    }

    public void RenderValues()
    {
        _tile?.RenderValues();
        _bar?.RenderValues();
        _cardView?.RenderValues();
        var s = Settings.Current;
        ToolTip = UsageBarView.Tooltip(s.FloatLocked
            ? "클릭: 상세 차트 · 위치 고정됨 · 우클릭: 메뉴"
            : "클릭: 상세 차트 · 끌기: 이동 · 오른쪽 아래 모서리: 크기 · 우클릭: 메뉴");
    }

    /// <summary>클릭 통과: 마우스가 위젯을 지나 뒤 창으로 감. 해제는 트레이 메뉴나 단축키로.</summary>
    private void ApplyExStyle()
    {
        if (_hwnd == IntPtr.Zero) return;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
        ex = Settings.Current.FloatClickThrough ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
        // 최대화 상자 없애기 → 화면 위쪽으로 끌어도 최대화(전체화면 크기) 안 됨
        int st = Native.GetWindowLong(_hwnd, Native.GWL_STYLE) & ~(Native.WS_MAXIMIZEBOX | Native.WS_MINIMIZEBOX);
        Native.SetWindowLong(_hwnd, Native.GWL_STYLE, st);
    }

    private void SendToBottom()
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ───────── 위치 ─────────

    // ───────── 근무 타일 (아래에 붙는 네모) ─────────

    private void SyncTile()
    {
        if (!IsLoaded) return;
        bool want = Settings.Current.TileMode == "attached";
        if (want && _tile is null)
        {
            _tile = new WorkTile(this);
            _tile.Show();
            FollowTile();
        }
        else if (!want && _tile is not null)
        {
            _tile.Close();
            _tile = null;
        }
    }

    /// <summary>붙은 조각(근무 타일 → 버튼 막대 순)을 위젯 옆으로 다시 붙임.</summary>
    internal void FollowTile()
    {
        if (_hwnd == IntPtr.Zero) return;
        _tile?.Follow(Rect());
        App.Bar?.FollowDock(this);
    }

    // ───────── 결합 / 분해: 조각을 끌어다 가장자리에 놓으면 붙고, 끌어내면 떨어짐 ─────────

    private double PxPerDip(Native.RECT o) => o.Width / Math.Max(1, ActualWidth);

    /// <summary>
    /// 조각(w×h, 물리 px)을 side 쪽에 붙일 때 왼쪽 위 좌표. 그림자 여백이 겹치게(8 DIP) 붙임.
    /// 버튼 막대는 같은 쪽에 근무 타일이 붙어 있으면 그 바깥에 붙음.
    /// </summary>
    internal (int x, int y) DockPos(string side, int w, int h, bool forBar)
    {
        var o = Rect();
        int join = (int)Math.Round(8 * PxPerDip(o));
        Native.RECT? t = forBar && _tile is { IsVisible: true } && _tile.Hwnd != IntPtr.Zero ? _tile.Rect() : null;
        string ts = Settings.Current.TileSide;
        int cx = o.Left + (o.Width - w) / 2, cy = o.Top + (o.Height - h) / 2;
        switch (side)
        {
            // 위·아래는 가로 가운데, 왼쪽·오른쪽은 세로 가운데 (비대칭 안 되게)
            case "above": { int e = t is { } tr && ts == "above" ? tr.Top : o.Top; return (cx, e + join - h); }
            case "left": { int e = t is { } tr && ts == "left" ? tr.Left : o.Left; return (e + join - w, cy); }
            case "right": { int e = t is { } tr && ts == "right" ? tr.Right : o.Right; return (e - join, cy); }
            default: { int e = t is { } tr && ts == "below" ? tr.Bottom : o.Bottom; return (cx, e - join); }
        }
    }

    /// <summary>끌고 있는 조각(물리 rect)이 위젯 어느 쪽에 붙을 만큼 가까운지 (24 DIP 안). 없으면 null.</summary>
    internal string? DockSideNear(Native.RECT r, bool forBar)
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return null;
        var o = Rect();
        int th = (int)(24 * PxPerDip(o));
        string? best = null;
        int bestD = int.MaxValue;
        foreach (var side in new[] { "above", "below", "left", "right" })
        {
            var (x, y) = DockPos(side, r.Width, r.Height, forBar);
            bool vertical = side is "above" or "below";
            int d = vertical ? Math.Abs(r.Top - y) : Math.Abs(r.Left - x);
            bool overlap = vertical ? r.Right > o.Left && r.Left < o.Right : r.Bottom > o.Top && r.Top < o.Bottom;
            if (overlap && d < th && d < bestD) { bestD = d; best = side; }
        }
        return best;
    }

    public void RenderWork() => _tile?.RenderValues();

    /// <summary>타일이 위젯 바깥으로 튀어나온 만큼(물리 px): 왼쪽·위·오른쪽·아래.</summary>
    private (int l, int t, int r, int b) TileExt()
    {
        var me = Rect();
        int l = 0, t = 0, r = 0, b = 0;
        void Add(Native.RECT x)
        {
            l = Math.Max(l, me.Left - x.Left); t = Math.Max(t, me.Top - x.Top);
            r = Math.Max(r, x.Right - me.Right); b = Math.Max(b, x.Bottom - me.Bottom);
        }
        if (_tile is { IsVisible: true } && _tile.Hwnd != IntPtr.Zero) Add(_tile.Rect());
        if (App.Bar is { } bar && bar.IsDockedTo(this)) Add(bar.Rect());   // 붙은 버튼 막대까지 한 덩어리
        return (l, t, r, b);
    }

    /// <summary>타일이 접혔다 펼쳐져 커지면(또는 붙는 쪽·크기가 바뀌면) 다시 붙이고, 위젯+타일이 화면 밖이면 같이 안으로.</summary>
    public void TileResized() => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { FollowTile(); FitGroup(); });

    /// <summary>위젯과 붙은 타일을 한 덩어리로 보고 작업 영역 안에 넣음 (옮겼으면 그 위치 저장).</summary>
    private void FitGroup()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        var me = Rect();
        var (l, t, r, b) = TileExt();
        var group = new Native.RECT { Left = me.Left - l, Top = me.Top - t, Right = me.Right + r, Bottom = me.Bottom + b };
        var (dx, dy) = Native.FitOffset(group);
        if (dx == 0 && dy == 0) return;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, me.Left + dx, me.Top + dy, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
        FollowTile();
        SavePosition();
    }

    public void ApplyTileSettings()
    {
        SyncTile();
        _tile?.ApplySettings();
        FollowTile();
        TileResized();
    }

    /// <summary>타일을 잡고 끌면 위젯째 이동.</summary>
    public void DragFromTile()
    {
        var before = Rect();
        _dragging = true;
        _track = new DragTrack(_hwnd);
        try { Native.BeginDrag(_hwnd); } finally { _dragging = false; _track = null; }
        var after = Rect();
        if (Math.Abs(after.Left - before.Left) > 3 || Math.Abs(after.Top - before.Top) > 3) SavePosition();
        if (Settings.Current.FloatLayer == "desktop") SendToBottom();
    }

    internal Native.RECT Rect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r;
    }

    internal Bar? CurrentBar()
    {
        var r = Rect();
        return Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    /// <summary>저장된 모니터·위치로. 처음이면 주 모니터 오른쪽 아래(작업표시줄 위).</summary>
    public void RestorePosition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var s = Settings.Current;
        var bars = Native.GetBars();
        var bar = bars.FirstOrDefault(b => b.Device == s.FloatDevice) ?? bars.FirstOrDefault(b => b.IsPrimary) ?? bars.FirstOrDefault();
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        // 먼저 그 모니터로 옮겨 DPI에 맞는 크기를 얻음
        Native.SetWindowPos(_hwnd, IntPtr.Zero, wa.Left + 20, wa.Top + 20, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /*NOZORDER*/);
        UpdateLayout();
        var me = Rect();
        if (s.FloatSize != "small" && (me.Width > wa.Width * 0.7 || me.Height > wa.Height * 0.7))
        {
            // 화면 반쪽만 하게 커진 채 저장돼 있으면 기본 크기로 되돌림
            s.FloatWidth = s.FloatHeight = null;
            s.Save(notify: false);
            ApplySettings();
            UpdateLayout();
            me = Rect();
        }
        var (el, et, er, eb) = TileExt();
        int x = s.FloatX is { } fx ? wa.Left + fx : wa.Right - me.Width - er - (int)(16 * bar.Scale);
        int y = s.FloatY is { } fy ? wa.Top + fy : wa.Bottom - me.Height - eb - (int)(16 * bar.Scale);
        x = Math.Clamp(x, wa.Left + el, Math.Max(wa.Left + el, wa.Right - me.Width - er));
        y = Math.Clamp(y, wa.Top + et, Math.Max(wa.Top + et, wa.Bottom - me.Height - eb));
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
        FollowTile();
    }

    private void SavePosition()
    {
        var r = Rect();
        var bar = CurrentBar();
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        var s = Settings.Current;
        s.FloatDevice = bar.Device;
        s.FloatX = r.Left - wa.Left;
        s.FloatY = r.Top - wa.Top;
        s.Save(notify: false);
    }

    private void SaveSize()
    {
        if (_applying || _dragging || !IsLoaded || Settings.Current.FloatSize == "small" || WindowState != WindowState.Normal) return;
        var s = Settings.Current;
        s.FloatWidth = Math.Round(ActualWidth);
        s.FloatHeight = Math.Round(ActualHeight);
        s.Save(notify: false);
    }

    public void ResetPosition()
    {
        var s = Settings.Current;
        s.FloatX = s.FloatY = null;
        s.FloatWidth = s.FloatHeight = null;
        s.FloatDevice = null;
        s.Save(notify: false);
        ApplySettings();
        RestorePosition();
    }

    // ───────── 마우스: 끌기 / 클릭 ─────────

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        // 카드 안 버튼·크기 조절 손잡이는 그대로 동작
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase or ResizeGrip or Thumb) return;

        if (_svc.NeedsLogin && _svc.Last is null) { e.Handled = true; _ = _svc.ShowLoginAsync(); return; }
        e.Handled = true;
        var before = Rect();
        if (!Settings.Current.FloatLocked)
        {
            _dragging = true;
            _track = new DragTrack(_hwnd);
            try { DragMove(); } catch (InvalidOperationException) { }
            finally { _dragging = false; _track = null; }
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        }
        var after = Rect();
        bool moved = Math.Abs(after.Left - before.Left) > 3 || Math.Abs(after.Top - before.Top) > 3;
        if (moved) SavePosition();
        else App.ToggleDetail(CurrentBar(), after);
        if (Settings.Current.FloatLayer == "desktop") SendToBottom();
    }

    /// <summary>끄는 동안 화면 가장자리(작업 영역) 가까이 가면 착 붙임.</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 끄는 동안 Windows 창 맞춤(가장자리 → 화면 반쪽, 위쪽 → 최대화)이 크기·위치를 바꾸려 하면 막음
        if (msg == Native.WM_WINDOWPOSCHANGING && _dragging)
        {
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
            if ((wp.flags & Native.SWP_NOSIZE) == 0)
            {
                var cur = Rect();
                if (wp.cx != cur.Width || wp.cy != cur.Height)
                {
                    wp.flags |= Native.SWP_NOSIZE | Native.SWP_NOMOVE;
                    Marshal.StructureToPtr(wp, lParam, false);
                }
            }
        }
        if (msg == Native.WM_MOVING && (Settings.Current.FloatSnap || _track is not null))
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            if (_track is not null) r = _track.Raw(r);   // 마우스 기준 (가장자리에 한 번 붙어도 끈적이지 않게)
            if (!Settings.Current.FloatSnap) { Marshal.StructureToPtr(r, lParam, false); handled = true; return (IntPtr)1; }
            var bars = Native.GetBars();
            var bar = Native.BarAt(bars, (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            if (bar is not null)
            {
                var wa = Native.WorkArea(bar.Monitor);
                int th = (int)(18 * bar.Scale), w = r.Width, h = r.Height;
                // 그림자 여백(6 DIP)만큼은 화면 밖으로 나가도 되게. 붙은 근무 타일까지 한 덩어리로 가장자리에 붙임
                int pad = (int)(6 * bar.Scale);
                var (el, et, er, eb) = TileExt();
                int gl = r.Left - el, gt = r.Top - et, gr = r.Right + er, gb = r.Bottom + eb;
                if (Math.Abs(gl + pad - wa.Left) < th) r.Left += wa.Left - pad - gl;
                else if (Math.Abs(gr - pad - wa.Right) < th) r.Left += wa.Right + pad - gr;
                if (Math.Abs(gt + pad - wa.Top) < th) r.Top += wa.Top - pad - gt;
                else if (Math.Abs(gb - pad - wa.Bottom) < th) r.Top += wa.Bottom + pad - gb;
                r.Right = r.Left + w;
                r.Bottom = r.Top + h;
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
            Marshal.StructureToPtr(r, lParam, false);
            handled = true;
            return (IntPtr)1;
        }
        return IntPtr.Zero;
    }

    // ───────── 전체화면 앱 / 층 유지 ─────────

    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || App.WidgetsHidden) return;
        var s = Settings.Current;
        var bar = CurrentBar();
        bool fs = s.FloatLayer == "top" && s.HideOnFullscreen && bar is not null && Native.IsFullscreenAppActive(bar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) { Hide(); _tile?.Hide(); } else { Show(); _tile?.Show(); FollowTile(); }
        }
        if (!fs && s.FloatLayer == "desktop" && !IsActive) SendToBottom();
    }
}
