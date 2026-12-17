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
/// 떠 있는 위젯 바로 아래에 붙는 네모 근무 타일.
/// 퇴근까지 · 점심까지 · 오늘 진행 막대 · 이번 주 근무 합계 · [화면 끄기] [잠금+끄기] [메모] [오늘 조정].
/// 위젯을 따라 움직이고, 타일을 끌면 위젯째 이동.
/// </summary>
internal sealed class WorkTile : Window
{
    private readonly FloatingWindow _owner;
    private readonly Border _card = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(6, 0, 6, 6) };
    private readonly TextBlock _leaveLabel = new() { FontSize = 11 };
    private readonly TextBlock _leaveValue = new() { FontSize = 22, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _tag = new() { FontSize = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sub = new() { FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _dayTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _dayFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _dayRange = new() { FontSize = 10, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _week = new() { FontSize = 11, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _weekTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 0, 0) };
    private readonly Border _weekFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly List<Button> _btns = new();
    private double _dayFrac, _weekFrac;
    private IntPtr _hwnd;
    private Theme _t = Theme.Current();

    public WorkTile(FloatingWindow owner)
    {
        _owner = owner;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        _card.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = 0.3 };

        _dayTrack.Child = _dayFill;
        _weekTrack.Child = _weekFill;
        _dayTrack.SizeChanged += (_, _) => Bars();
        _weekTrack.SizeChanged += (_, _) => Bars();

        var head = new DockPanel();
        var valueRow = new StackPanel { Orientation = Orientation.Horizontal };
        valueRow.Children.Add(_leaveValue);
        valueRow.Children.Add(_tag);
        DockPanel.SetDock(_leaveLabel, Dock.Top);
        head.Children.Add(_leaveLabel);
        head.Children.Add(valueRow);

        Btn("⏻ 화면 끄기", "모든 모니터 끄기 — 마우스나 키보드를 건드리면 다시 켜져요", App.MonitorsOff);
        Btn("🔒 잠금+끄기", "PC 잠그고 모니터 끄기 (자리 비울 때)", App.LockAndMonitorsOff);
        Btn("📝 메모", "빠른 메모", App.ShowMemo);
        Btn("⏱ 오늘 조정", "반차·조퇴 등 오늘만 출근·퇴근 바꾸기", App.ShowTodayAdjust);

        var root = new StackPanel();
        foreach (var e in new UIElement[] { head, _sub, _dayTrack, _dayRange, _week, _weekTrack, _buttons }) root.Children.Add(e);
        _card.Child = root;
        Content = _card;

        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; ApplyExStyle(); };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
                if (d is ButtonBase) return;
            e.Handled = true;
            if (!Settings.Current.FloatLocked) _owner.DragFromTile();
        };
        ContextMenu = WidgetMenu.BuildForFloating(owner);
        ApplySettings();
    }

    private void Btn(string text, string tip, Action act)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, FontSize = 11, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.Hand, Focusable = false, Template = CardView.ChipTemplate,
        };
        b.Click += (_, _) => act();
        _btns.Add(b);
        _buttons.Children.Add(b);
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        _t = Theme.Current();
        _card.Background = _t.Plate is { } p && s.Background == "solid" ? p : _t.FloatingPlate;
        _card.BorderBrush = _t.Border;
        Opacity = s.FloatOpacity / 100.0;
        _leaveLabel.Foreground = _sub.Foreground = _dayRange.Foreground = _week.Foreground = _tag.Foreground = _t.TextSecondary;
        _dayTrack.Background = _weekTrack.Background = _t.Track;
        foreach (var b in _btns)
        {
            b.Background = Brushes.Transparent;
            b.Foreground = _t.TextSecondary;
            b.BorderBrush = _t.Border;
        }
        ApplyExStyle();
        RenderValues();
    }

    private void ApplyExStyle()
    {
        if (_hwnd == IntPtr.Zero) return;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
        ex = Settings.Current.FloatClickThrough ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
    }

    public void RenderValues()
    {
        var w = WorkService.Instance;
        var now = DateTime.Now;
        var sc = w.Schedule(now);

        if (!sc.Workday)
        {
            _leaveLabel.Text = "오늘";
            _leaveValue.Text = "휴무";
            _sub.Text = "";
        }
        else if (now < sc.Leave)
        {
            _leaveLabel.Text = "퇴근까지";
            _leaveValue.Text = WorkService.Dur(sc.Leave - now);
            _sub.Text = (w.Line("lunch", now) is { } l ? l + " · " : "") + $"{sc.Leave:HH:mm} 퇴근";
        }
        else
        {
            _leaveLabel.Text = "퇴근 시간 지남";
            _leaveValue.Text = "+" + WorkService.Dur(now - sc.Leave);
            _sub.Text = $"{sc.Leave:HH:mm} 퇴근";
        }
        _leaveValue.Foreground = sc.Workday && now >= sc.Leave ? _t.Warning : _t.TextPrimary;
        _tag.Text = sc.Label ?? "";

        _dayFrac = w.DayProgress(now) ?? 0;
        _dayTrack.Visibility = _dayRange.Visibility = sc.Workday ? Visibility.Visible : Visibility.Collapsed;
        _dayRange.Text = $"{sc.Start:HH:mm} 출근  ·  점심 {sc.LunchStart:HH:mm}–{sc.LunchEnd:HH:mm}  ·  {sc.Leave:HH:mm} 퇴근";
        _dayFill.Background = _t.TextSecondary;

        var week = w.WeekTotal(now);
        int limit = Settings.Current.WeeklyLimitHours;
        _weekFrac = Math.Clamp(week.TotalHours / limit, 0, 1);
        bool over = week.TotalHours > limit, near = week.TotalHours >= limit * 0.9;
        _week.Text = (over ? "⚠ " : "") + $"이번 주 {WorkService.Hours(week)} / {limit}H";
        _week.Foreground = over ? _t.Critical : near ? _t.Warning : _t.TextSecondary;
        _weekFill.Background = over ? _t.Critical : near ? _t.Warning : _t.TextSecondary;
        Bars();
        ToolTip = "드래그: 위젯째 이동 · 우클릭: 메뉴";
    }

    private void Bars()
    {
        _dayFill.Width = _dayTrack.ActualWidth * _dayFrac;
        _weekFill.Width = _weekTrack.ActualWidth * _weekFrac;
    }

    /// <summary>떠 있는 위젯 바로 아래에 같은 폭으로 붙임 (물리 px).</summary>
    public void Follow(Native.RECT ownerRect, double ownerWidthDip)
    {
        if (_hwnd == IntPtr.Zero) return;
        Width = ownerWidthDip;
        Native.GetWindowRect(_hwnd, out var me);
        // 위젯 카드의 그림자 여백(6 DIP)만큼 겹쳐서 붙어 보이게
        double scale = ownerRect.Width / Math.Max(1, ownerWidthDip);
        int overlap = (int)Math.Round(6 * scale) - (int)Math.Round(2 * scale);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, ownerRect.Left, ownerRect.Bottom - overlap, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /*NOZORDER*/);
    }
}
