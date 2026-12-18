using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>작업표시줄 위 위젯 하나 = 모니터 하나. 데이터는 UsageService에서 받음.</summary>
public partial class TaskbarWindow : Window
{
    private readonly UsageService _svc = UsageService.Instance;
    private readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };

    private IntPtr _hwnd;
    private Theme _theme = Theme.Current();

    /// <summary>이 위젯이 담당하는 모니터 (\\.\DISPLAYn).</summary>
    public string Device { get; private set; }
    internal Bar? CurrentBar { get; private set; }
    internal Native.RECT Placed => _placed;

    private Native.RECT _placed;
    private bool _hiddenForFullscreen;
    private int _guardTicks;

    private bool _pressed, _dragging;
    private int _pressCursorX, _grabOffsetX;
    private List<Bar> _bars = new();

    public TaskbarWindow(string device)
    {
        Device = device;
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Reposition();
        };

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        ContextMenu = WidgetMenu.Build(this);

        _guard.Tick += (_, _) => Guard();
        _clock.Tick += (_, _) => RenderValues();
        Loaded += (_, _) => { ApplySettings(); _guard.Start(); _clock.Start(); };
        Closed += (_, _) => { _guard.Stop(); _clock.Stop(); };
    }

    // ───────────────────────── 설정 / 표시 ─────────────────────────

    public void ApplySettings()
    {
        _theme = Theme.Current();
        View.Floating = false;
        View.ApplySettings();
        Reposition();
        RenderValues();
    }

    public void RenderValues()
    {
        View.RenderValues();
        ToolTip = UsageBarView.Tooltip("클릭: 상세 차트 · 드래그: 위치/모니터 이동 · 우클릭: 메뉴");
    }

    // ───────────────────────── 배치 ─────────────────────────

    private Bar? FindBar()
    {
        _bars = Native.GetBars();
        return _bars.FirstOrDefault(b => b.Device == Device);
    }

    private int WidthPx(Bar bar) => bar.Horizontal ? (int)Math.Round(UsageBarView.Dims(withWork: true).width * bar.Scale) : bar.Band.Width;
    private int HeightPx(Bar bar) => bar.Horizontal ? bar.Band.Height : (int)Math.Round(48 * bar.Scale);

    public void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var bar = FindBar();
        if (bar is null) return;   // 모니터가 빠지면 WidgetManager가 정리
        CurrentBar = bar;

        int w = WidthPx(bar), h = HeightPx(bar), x, y;
        if (bar.Horizontal)
        {
            y = bar.Band.Top;
            int right = Settings.Current.Offsets.TryGetValue(Device, out var off)
                ? bar.Band.Right - off
                : (bar.TrayLeft ?? bar.Band.Right - (int)(260 * bar.Scale)) - (int)(8 * bar.Scale);
            x = Math.Clamp(right - w, bar.Band.Left, bar.Band.Right - w);
        }
        else
        {
            x = bar.Band.Left;
            y = bar.Band.Top + (int)(4 * bar.Scale);
        }
        Place(x, y, w, h);
    }

    private void Place(int x, int y, int w, int h)
    {
        _placed = new Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        if (!_hiddenForFullscreen)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private void Guard()
    {
        if (_hwnd == IntPtr.Zero || _dragging || CurrentBar is null) return;

        bool fs = Settings.Current.HideOnFullscreen && Native.IsFullscreenAppActive(CurrentBar);
        if (fs != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fs;
            if (fs) Hide(); else { Show(); Reposition(); }
        }
        if (_hiddenForFullscreen) return;

        if (++_guardTicks % 7 == 0)
        {
            var now = FindBar();
            var b = CurrentBar;
            if (now is not null && (now.Band.Top != b.Band.Top || now.Band.Height != b.Band.Height ||
                                    now.Band.Right != b.Band.Right || Math.Abs(now.Scale - b.Scale) > 0.01))
            { Reposition(); return; }
        }
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ───────────────────────── 마우스 ─────────────────────────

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
        if (!_pressed || !Native.GetCursorPos(out var p) || CurrentBar is null) return;
        if (!_dragging && Math.Abs(p.X - _pressCursorX) < 5) return;
        _dragging = true;

        // 다른 모니터로 끌면 따라감 — 단, 그 모니터에 이미 다른 위젯이 있으면 현재 모니터에 머묾
        var target = Native.BarAtCursor(_bars) ?? CurrentBar;
        if (target.Device != Device && App.Widgets.Has(target.Device)) target = CurrentBar;

        int w = WidthPx(target), h = HeightPx(target);
        int grab = target.Device == CurrentBar.Device
            ? _grabOffsetX
            : (int)Math.Round(_grabOffsetX * target.Scale / CurrentBar.Scale);
        int x, y;
        if (target.Horizontal)
        {
            x = Math.Clamp(p.X - grab, target.Band.Left, target.Band.Right - w);
            y = target.Band.Top;
        }
        else { x = target.Band.Left; y = target.Band.Top + (int)(4 * target.Scale); }

        if (target.Device != CurrentBar.Device) { _grabOffsetX = grab; CurrentBar = target; }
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
            if (CurrentBar is { } bar)
            {
                var s = Settings.Current;
                if (bar.Device != Device)
                {
                    // 모니터 바꿈: 표시 목록에서 이 위젯의 모니터를 새 모니터로 교체
                    App.Widgets.Rename(this, Device, bar.Device);
                    s.Offsets.Remove(Device);
                    Device = bar.Device;
                }
                s.Offsets[Device] = bar.Band.Right - _placed.Right;
                s.Save(notify: false);
                Reposition();
            }
            return;
        }
        if (_svc.NeedsLogin && _svc.Last is null) { _ = _svc.ShowLoginAsync(); return; }
        App.ToggleDetail(CurrentBar, _placed);
    }
}
