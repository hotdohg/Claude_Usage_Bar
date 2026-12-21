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
internal sealed class ButtonBar : Window, IDockPiece
{
    private readonly Border _card = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(6) };
    private readonly StackPanel _root = new();
    private readonly TextBlock _grip = new() { Text = "⋮⋮", Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = "잡고 끌어서 이동" };
    private readonly StackPanel _buttons = new();
    private readonly StackPanel _launch = new();
    private readonly DockPanel _dockRoot = new() { LastChildFill = true };
    private readonly System.Windows.Controls.Primitives.UniformGrid _grid = new();
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private IntPtr _hwnd;
    private bool _hiddenForFullscreen, _dragging;
    private DragTrack? _track;

    // ── 결합 (Dock) ──
    public string Key => "bar";
    public IntPtr Hwnd => _hwnd;
    public bool IsDragging => _dragging;
    public void PlaceAt(int x, int y) => Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4);
    public void FitTo(IDockPiece? parent, string side) => FitDockSize();
    public void SaveFree() => SavePosition();
    public void BeginGroupDrag() => Drag();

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
        // 가로↔세로, 버튼 수가 바뀌면 덩어리를 다시 맞추고 화면 안으로
        SizeChanged += (_, _) => Docking.Resized(this);
        LocationChanged += (_, _) => Docking.Moved(this);   // 여기 붙은 조각이 따라옴
        _guard.Tick += (_, _) => Guard();
        Loaded += (_, _) => _guard.Start();
        Closed += (_, _) => _guard.Stop();
        Activated += (_, _) => { if (Settings.Current.FloatLayer == "desktop") SendToBottom(); };
        ContextMenu = WidgetMenu.BuildForBar(this);
        LaunchDrop.Enable(this, _card);
        ApplySettings();
    }

    /// <summary>지금 붙어 있는 쪽 (따로면 "free").</summary>
    /// <summary>붙어 있는 쪽 (따로면 "free").</summary>
    private string DockSide => Docking.IsDocked(this) ? Docking.Side(Key) : "free";

    public void ApplySettings()
    {
        var s = Settings.Current;
        var t = Theme.Current();
        double f = UiFont.K;
        string dock = DockSide;
        bool docked = dock != "free";
        bool stretched = docked && Docking.Align(Key) == "fill";   // 꽉 채우기면 붙은 위젯 폭(높이)으로 늘림, 아니면 원래 크기로 모서리 맞춤
        // 위·아래에 붙으면 가로, 왼쪽·오른쪽에 붙으면 세로. 따로면 설정한 방향
        bool vertical = docked ? dock is "left" or "right" : s.BarVertical;
        FontFamily = UiFont.Family;
        _card.Background = t.Plate is { } p && s.Background == "solid" ? p : t.FloatingPlate;
        _card.BorderBrush = t.Border;
        _card.Padding = stretched ? new Thickness(4, 4, 4, 4) : new Thickness(6, 6, 6, 2);
        Opacity = s.FloatOpacity / 100.0;
        Topmost = s.FloatLayer == "top";

        _grip.FontSize = 12 * f;
        _grip.Foreground = t.TextSecondary;
        _grip.Text = vertical ? "⋯" : "⋮";

        // 버튼 + 빠른 실행 (공통)
        var items = new List<Button>();
        if (s.ButtonsMode == "separate")
            foreach (var (key, text, tip, act) in WorkTile.ButtonDefs)
            {
                if (!WorkTile.ButtonOn(key)) continue;
                var b = new Button
                {
                    Content = text, ToolTip = tip, Padding = new Thickness(7, 2, 7, 2),
                    Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate, FontSize = 11 * f,
                    Background = Brushes.Transparent, Foreground = t.TextSecondary, BorderBrush = t.Border,
                };
                b.Click += (_, _) => act();
                items.Add(b);
            }
        int nButtons = items.Count;
        if (s.LaunchMode == "separate")
            foreach (var it in WorkTile.LaunchItems()) items.Add(WorkTile.LaunchChip(it, f, t));

        _root.Children.Clear();
        _buttons.Children.Clear();
        _launch.Children.Clear();
        _grid.Children.Clear();
        _dockRoot.Children.Clear();

        if (stretched)
        {
            // 붙었을 때: 위젯 폭(높이)만큼 늘이고 버튼들이 칸을 똑같이 나눔 — ⋮ | LCD 서버 | 진행중
            _grip.Margin = vertical ? new Thickness(0, 0, 0, 2) : new Thickness(2, 0, 4, 0);
            DockPanel.SetDock(_grip, vertical ? Dock.Top : Dock.Left);
            _dockRoot.Children.Add(_grip);
            foreach (var b in items)
            {
                b.Margin = new Thickness(2);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.VerticalAlignment = VerticalAlignment.Stretch;
                _grid.Children.Add(b);
            }
            _dockRoot.Children.Add(_grid);
            _card.Child = _dockRoot;
            FitDockSize();
        }
        else
        {
            _card.Child = _root;
            ClearValue(WidthProperty);
            ClearValue(HeightProperty);
            SizeToContent = SizeToContent.WidthAndHeight;
            _root.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
            _grip.Margin = vertical ? new Thickness(0, 0, 0, 4) : new Thickness(2, 0, 6, 4);
            DockPanel.SetDock(_grip, Dock.Left);
            _root.Children.Add(_grip);
            foreach (var sp in new[] { _buttons, _launch }) sp.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
            for (int i = 0; i < items.Count; i++)
            {
                var b = items[i];
                b.Margin = new Thickness(0, 0, 4, 4);
                b.HorizontalAlignment = vertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
                (i < nButtons ? _buttons : _launch).Children.Add(b);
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
        }
        ToolTip = s.FloatLocked ? "위치 고정됨 · 우클릭: 메뉴"
            : Docking.IsDocked(this) ? "끌기: 떼어내기 · Shift+끌기: 붙은 채로 같이 이동 · 우클릭: 메뉴"
            : "⋮ 잡고 끌기: 이동 · 다른 위젯 가장자리에 놓으면 붙음 · 우클릭: 메뉴";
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

    public Native.RECT Rect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r;
    }

    /// <summary>저장된 위치로. 처음이면 주 모니터 오른쪽 아래.</summary>
    /// <summary>위젯 옆 붙는 자리로 (붙여 둔 경우만, 끄는 중엔 안 함).</summary>
    /// <summary>
    /// 붙었을 때 크기: 위·아래면 위젯 폭, 왼쪽·오른쪽이면 위젯 높이. 버튼이 한 줄에 다 안 들어가면 줄을 늘려 똑같이 나눔.
    /// </summary>
    private void FitDockSize()
    {
        var fw = Docking.ParentOf(this);   // 붙은 조각 (사용량·근무 타일 어느 것이든)
        if (fw is null || DockSide == "free" || Docking.Align(Key) != "fill") return;
        bool vertical = DockSide is "left" or "right";
        int n = Math.Max(1, _grid.Children.Count);
        if (vertical)
        {
            // 붙은 위젯 높이 안에 버튼이 찌그러지지 않게: 한 칸에 가장 큰 버튼이 들어가는 만큼만 세로로 쌓고, 남으면 옆 칸으로
            double tallest = 0;
            foreach (UIElement c in _grid.Children)
            {
                c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tallest = Math.Max(tallest, c.DesiredSize.Height);
            }
            double frame = 12 /*그림자*/ + 2 /*테두리*/ + 8 /*안쪽*/;
            double availV = fw.ActualHeight - frame;
            _grip.Text = "⋯";
            _grip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double gripH = _grip.DesiredSize.Height + 2;
            int rows = tallest <= 0 ? n : (int)((availV - gripH) / tallest);
            bool gripTop = rows >= 1;
            if (!gripTop) rows = tallest <= 0 ? n : (int)(availV / tallest);   // 낮은 위젯: 손잡이를 왼쪽으로 빼서 높이를 아낌
            rows = Math.Clamp(rows, 1, n);
            int colsV = (n + rows - 1) / rows;
            rows = (n + colsV - 1) / colsV;
            _grid.Columns = colsV;
            _grid.Rows = rows;
            _grip.Text = gripTop ? "⋯" : "⋮";
            _grip.Margin = gripTop ? new Thickness(0, 0, 0, 2) : new Thickness(2, 0, 4, 0);
            DockPanel.SetDock(_grip, gripTop ? Dock.Top : Dock.Left);
            double need = frame + (gripTop ? gripH : 0) + rows * tallest;
            double h = Math.Max(fw.ActualHeight, need);   // 버튼이 안 들어가면 위젯보다 조금 길어짐
            if (Math.Abs(Height - h) > 0.5 || SizeToContent != SizeToContent.Width) Height = h;
            SizeToContent = SizeToContent.Width;
            return;
        }
        if (Math.Abs(Width - fw.ActualWidth) > 0.5 || SizeToContent != SizeToContent.Height) Width = fw.ActualWidth;
        SizeToContent = SizeToContent.Height;
        // 칸 하나에 가장 긴 버튼이 들어가게 열 수를 정함 (모자라면 두 줄로)
        double widest = 0;
        foreach (UIElement c in _grid.Children)
        {
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, c.DesiredSize.Width);
        }
        double avail = fw.ActualWidth - 12 /*그림자*/ - 2 /*테두리*/ - 8 /*안쪽*/ - (_grip.ActualWidth > 0 ? _grip.ActualWidth : 10) - 6;
        int cols = widest <= 0 ? n : Math.Clamp((int)(avail / widest), 1, n);
        _grid.Columns = cols;
        _grid.Rows = (n + cols - 1) / cols;
    }

    public void RestorePosition()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (Docking.IsDocked(this)) { Docking.Resized(this); return; }   // 붙어 있으면 바탕 조각이 자리를 잡아 줌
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
        Docking.Resized(this);   // 여기 붙은 조각까지 맞추고 화면 안으로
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
        // 붙어 있을 때 Shift+끌기: 붙은 채로 덩어리째 이동
        if (Docking.IsDocked(this) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { Docking.RootOf(this).BeginGroupDrag(); return; }
        Drag();
    }

    /// <summary>이 막대를 잡고 끌기 → 놓은 곳에 따라 붙거나(결합) 따로(분해).</summary>
    private void Drag()
    {
        var s = Settings.Current;
        var before = Rect();
        _dragging = true;
        _track = new DragTrack(_hwnd);
        try { DragMove(); } catch (InvalidOperationException) { }
        finally { _dragging = false; _track = null; }
        var after = Rect();
        bool moved = Math.Abs(after.Left - before.Left) > 3 || Math.Abs(after.Top - before.Top) > 3;
        if (moved) Docking.Dropped(this);
        else Docking.Resized(this);
        if (s.FloatLayer == "desktop") SendToBottom();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_MOVING) return IntPtr.Zero;
        // 끄는 중: 위젯(붙일 곳) 가장자리 가까이면 붙을 자리로 착, 아니면 화면 가장자리 자석. 마우스 기준이라 끈적이지 않음
        Docking.OnMoving(this, lParam, _track);
        handled = true;
        return (IntPtr)1;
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
