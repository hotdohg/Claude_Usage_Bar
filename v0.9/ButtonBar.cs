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
/// 버튼 막대: 근무 타일의 버튼(화면 끄기·잠금·메모·할 일·타이머·오늘 조정)과 빠른 실행을 따로 빼서 혼자 띄움.
/// 가로/세로, 왼쪽 ⋮ 손잡이(또는 빈 곳)를 잡고 이동, 우클릭 메뉴. 투명도·항상 위·고정·클릭 통과·자석은 떠 있는 위젯 설정을 따름.
/// </summary>
internal sealed class ButtonBar : Window
{
    private readonly Border _card = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(6) };
    private readonly StackPanel _root = new();
    private readonly TextBlock _grip = new() { Text = "⋮⋮", Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = "잡고 끌어서 이동" };
    private readonly StackPanel _buttons = new();
    private readonly StackPanel _launch = new();
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private IntPtr _hwnd;
    private bool _hiddenForFullscreen, _dragging;

    /// <summary>위젯에 붙여 두기로 했고 붙일 위젯이 보이는지.</summary>
    private static bool WantsDock => Settings.Current.BarDock != "free" && App.Floating is not null;

    internal bool IsDockedTo(FloatingWindow f) => WantsDock && App.Floating == f && IsVisible && _hwnd != IntPtr.Zero && !_dragging;

    /// <summary>버튼 막대에 보일 게 있는지 (없으면 App이 안 띄움).</summary>
    public static bool Wanted()
    {
        var s = Settings.Current;
        bool btn = s.ButtonsMode == "separate" && WorkTile.ButtonDefs.Any(d => WorkTile.ButtonOn(d.key));
        bool launch = s.LaunchMode == "separate" && WorkTile.LaunchItems().Count > 0;
        return btn || launch;
    }

    public ButtonBar()
    {
        Title = "버튼 막대";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        _card.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = 0.3 };
        _card.Child = _root;
        Content = _card;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            ApplyExStyle();
            RestorePosition();
        };
        PreviewMouseLeftButtonDown += OnDown;
        // 가로↔세로, 버튼 수가 바뀌면: 붙어 있으면 위젯이 다시 맞춤, 따로면 화면 안에
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (WantsDock) App.Floating?.TileResized(); else KeepOnScreen();
        });
        _guard.Tick += (_, _) => Guard();
        Loaded += (_, _) => _guard.Start();
        Closed += (_, _) => _guard.Stop();
        Activated += (_, _) => { if (Settings.Current.FloatLayer == "desktop") SendToBottom(); };
        ContextMenu = WidgetMenu.BuildForBar(this);
        ApplySettings();
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        var t = Theme.Current();
        double f = UiFont.K;
        bool vertical = s.BarVertical;
        FontFamily = UiFont.Family;
        _card.Background = t.Plate is { } p && s.Background == "solid" ? p : t.FloatingPlate;
        _card.BorderBrush = t.Border;
        _card.Padding = new Thickness(6, 6, 6, 2);
        Opacity = s.FloatOpacity / 100.0;
        Topmost = s.FloatLayer == "top";

        _root.Children.Clear();
        _root.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        _grip.FontSize = 12 * f;
        _grip.Foreground = t.TextSecondary;
        _grip.Margin = vertical ? new Thickness(0, 0, 0, 4) : new Thickness(2, 0, 6, 4);
        _grip.Text = vertical ? "⋯" : "⋮";
        _root.Children.Add(_grip);

        // 가로: 한 줄로 쭉, 세로: 한 칸씩 아래로
        foreach (var sp in new[] { _buttons, _launch })
        {
            sp.Children.Clear();
            sp.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        }

        if (s.ButtonsMode == "separate")
            foreach (var (key, text, tip, act) in WorkTile.ButtonDefs)
            {
                if (!WorkTile.ButtonOn(key)) continue;
                var b = new Button
                {
                    Content = text, ToolTip = tip, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 4),
                    Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate, FontSize = 11 * f,
                    Background = Brushes.Transparent, Foreground = t.TextSecondary, BorderBrush = t.Border,
                    HorizontalAlignment = vertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                };
                b.Click += (_, _) => act();
                _buttons.Children.Add(b);
            }
        if (s.LaunchMode == "separate")
            foreach (var it in WorkTile.LaunchItems())
            {
                var b = WorkTile.LaunchChip(it, f, t);
                if (vertical) b.HorizontalAlignment = HorizontalAlignment.Stretch;
                _launch.Children.Add(b);
            }

        if (_buttons.Children.Count > 0) _root.Children.Add(_buttons);
        if (_launch.Children.Count > 0)
        {
            if (_buttons.Children.Count > 0)
                _root.Children.Add(new Border
                {
                    Background = t.Border,
                    Width = vertical ? double.NaN : 1, Height = vertical ? 1 : double.NaN,
                    Margin = vertical ? new Thickness(0, 0, 0, 4) : new Thickness(0, 2, 4, 6),
                });
            _root.Children.Add(_launch);
        }
        ToolTip = s.FloatLocked ? "위치 고정됨 · 우클릭: 메뉴"
            : s.BarDock != "free" ? "끌기: 떼어내기 · Shift+끌기: 위젯째 이동 · 우클릭: 메뉴"
            : "⋮ 잡고 끌기: 이동 · 위젯 가장자리에 놓으면 붙음 · 우클릭: 메뉴";
        ApplyExStyle();
        if (s.FloatLayer == "desktop") SendToBottom();
    }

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

    internal Native.RECT Rect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r;
    }

    /// <summary>저장된 위치로. 처음이면 주 모니터 오른쪽 아래.</summary>
    /// <summary>위젯 옆 붙는 자리로 (붙여 둔 경우만, 끄는 중엔 안 함).</summary>
    internal void FollowDock(FloatingWindow f)
    {
        if (_hwnd == IntPtr.Zero || _dragging || !WantsDock || App.Floating != f) return;
        UpdateLayout();
        var me = Rect();
        var (x, y) = f.DockPos(Settings.Current.BarDock, me.Width, me.Height, forBar: true);
        if (x != me.Left || y != me.Top)
            Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
    }

    public void RestorePosition()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (WantsDock) { App.Floating!.TileResized(); return; }   // 붙어 있으면 위젯이 자리를 잡아 줌
        var s = Settings.Current;
        var bars = Native.GetBars();
        var bar = bars.FirstOrDefault(b => b.Device == s.BarDevice) ?? bars.FirstOrDefault(b => b.IsPrimary) ?? bars.FirstOrDefault();
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, wa.Left + 20, wa.Top + 20, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
        UpdateLayout();
        var me = Rect();
        int x = s.BarX is { } bx ? wa.Left + bx : wa.Right - me.Width - (int)(16 * bar.Scale);
        int y = s.BarY is { } by ? wa.Top + by : wa.Bottom - me.Height - (int)(16 * bar.Scale);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
        Native.FitInWorkArea(_hwnd);
    }

    private void SavePosition()
    {
        var r = Rect();
        var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        if (bar is null) return;
        var wa = Native.WorkArea(bar.Monitor);
        var s = Settings.Current;
        s.BarDevice = bar.Device;
        s.BarX = r.Left - wa.Left;
        s.BarY = r.Top - wa.Top;
        s.Save(notify: false);
    }

    private void KeepOnScreen()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        if (Native.FitInWorkArea(_hwnd)) SavePosition();
    }

    public void ResetPosition()
    {
        var s = Settings.Current;
        s.BarDevice = null; s.BarX = s.BarY = null;
        s.Save(notify: false);
        RestorePosition();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        e.Handled = true;
        var s = Settings.Current;
        if (s.FloatLocked) return;
        // Shift+끌기: 붙은 상태 그대로 위젯째 이동
        if (WantsDock && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { App.Floating!.DragFromTile(); return; }

        var before = Rect();
        _dragging = true;
        try { DragMove(); } catch (InvalidOperationException) { }
        finally { _dragging = false; }
        var after = Rect();
        bool moved = Math.Abs(after.Left - before.Left) > 3 || Math.Abs(after.Top - before.Top) > 3;
        if (moved)
        {
            // 위젯 가장자리 근처에 놓으면 붙이고(결합), 아니면 따로(분해)
            var side = App.Floating?.DockSideNear(after, forBar: true);
            SavePosition();
            string dock = side ?? "free";
            if (dock != s.BarDock) { s.BarDock = dock; s.Save(); }
            App.Floating?.TileResized();
        }
        else if (WantsDock) App.Floating?.FollowTile();
        if (s.FloatLayer == "desktop") SendToBottom();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOVING && _dragging && App.Floating is { } f)
        {
            // 위젯(또는 붙은 근무 타일) 가장자리 가까이 오면 붙을 자리로 착
            var pr = Marshal.PtrToStructure<Native.RECT>(lParam);
            if (f.DockSideNear(pr, forBar: true) is { } side)
            {
                var (x, y) = f.DockPos(side, pr.Width, pr.Height, forBar: true);
                int w = pr.Width, h = pr.Height;
                pr.Left = x; pr.Top = y; pr.Right = x + w; pr.Bottom = y + h;
                Marshal.StructureToPtr(pr, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
        }
        if (msg == Native.WM_MOVING && Settings.Current.FloatSnap)
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            if (bar is not null)
            {
                var wa = Native.WorkArea(bar.Monitor);
                int th = (int)(18 * bar.Scale), w = r.Width, h = r.Height, pad = (int)(6 * bar.Scale);
                if (Math.Abs(r.Left + pad - wa.Left) < th) r.Left = wa.Left - pad;
                else if (Math.Abs(r.Right - pad - wa.Right) < th) r.Left = wa.Right - w + pad;
                if (Math.Abs(r.Top + pad - wa.Top) < th) r.Top = wa.Top - pad;
                else if (Math.Abs(r.Bottom - pad - wa.Bottom) < th) r.Top = wa.Bottom - h + pad;
                r.Right = r.Left + w;
                r.Bottom = r.Top + h;
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return (IntPtr)1;
            }
        }
        return IntPtr.Zero;
    }

    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || App.WidgetsHidden) return;
        var s = Settings.Current;
        var r = Rect();
        var bar = Native.BarAt(Native.GetBars(), (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        bool fs = s.FloatLayer == "top" && s.HideOnFullscreen && bar is not null && Native.IsFullscreenAppActive(bar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else Show();
        }
        if (!fs && s.FloatLayer == "desktop" && !IsActive) SendToBottom();
    }
}
