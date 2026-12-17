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
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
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
        if (card)
        {
            Width = s.FloatWidth is { } fw && fw >= minW ? fw : w;
            Height = s.FloatHeight is { } fh && fh >= minH ? fh : h;
        }
        else { Width = w; Height = h; }
        ResizeMode = card && !s.FloatLocked ? ResizeMode.CanResizeWithGrip : ResizeMode.NoResize;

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

    internal void FollowTile()
    {
        if (_tile is null || _hwnd == IntPtr.Zero) return;
        _tile.Follow(Rect());
    }

    public void RenderWork() => _tile?.RenderValues();

    /// <summary>타일 높이(물리 px, 겹치는 부분 뺌). 화면 안 맞춤·자석에 씀.</summary>
    private int TileExtraPx()
    {
        if (_tile is not { IsVisible: true }) return 0;
        int h = _tile.ExtraBelowPx();
        return h == 0 ? 0 : Math.Max(0, h - (int)Math.Round(8 * (Rect().Width / Math.Max(1, ActualWidth))));
    }

    public void ApplyTileSettings()
    {
        SyncTile();
        _tile?.ApplySettings();
        FollowTile();
    }

    /// <summary>타일을 잡고 끌면 위젯째 이동.</summary>
    public void DragFromTile()
    {
        var before = Rect();
        Native.BeginDrag(_hwnd);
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
        int x = s.FloatX is { } fx ? wa.Left + fx : wa.Right - me.Width - (int)(16 * bar.Scale);
        int tile = TileExtraPx();
        int y = s.FloatY is { } fy ? wa.Top + fy : wa.Bottom - me.Height - tile - (int)(16 * bar.Scale);
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - me.Width));
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - me.Height - tile));
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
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
        if (_applying || !IsLoaded || Settings.Current.FloatSize == "small") return;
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
            try { DragMove(); } catch (InvalidOperationException) { }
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
        if (msg == Native.WM_MOVING && Settings.Current.FloatSnap)
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            var bars = Native.GetBars();
            var bar = Native.BarAt(bars, (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            if (bar is not null)
            {
                var wa = Native.WorkArea(bar.Monitor);
                int th = (int)(18 * bar.Scale), w = r.Width, h = r.Height;
                // 그림자 여백(6 DIP)만큼은 화면 밖으로 나가도 되게
                int pad = (int)(6 * bar.Scale);
                if (Math.Abs(r.Left + pad - wa.Left) < th) r.Left = wa.Left - pad;
                else if (Math.Abs(r.Right - pad - wa.Right) < th) r.Left = wa.Right - w + pad;
                if (Math.Abs(r.Top + pad - wa.Top) < th) r.Top = wa.Top - pad;
                else
                {
                    int tile = TileExtraPx();   // 아래 붙은 근무 타일까지 포함해서 바닥에 붙임
                    int bottom = r.Bottom + tile - (tile > 0 ? 0 : pad);
                    if (Math.Abs(bottom - wa.Bottom) < th) r.Top = wa.Bottom - h - tile + (tile > 0 ? 0 : pad);
                }
                r.Right = r.Left + w;
                r.Bottom = r.Top + h;
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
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
