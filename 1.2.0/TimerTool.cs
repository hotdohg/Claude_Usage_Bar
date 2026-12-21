using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>
/// 회의 타이머(카운트다운)와 스톱워치. 하나만 돌아감.
/// 타이머가 끝나면 알림(+소리) 후 초과 시간을 +로 계속 셈.
/// </summary>
public sealed class TimerService
{
    public static TimerService Instance { get; } = new();

    public enum Mode { None, Countdown, Stopwatch }
    public Mode Current { get; private set; } = Mode.None;
    public string Label { get; private set; } = "";
    public bool Running { get; private set; }
    public TimeSpan Duration { get; private set; }            // 카운트다운 길이
    public List<TimeSpan> Laps { get; } = new();

    private TimeSpan _accum;          // 멈추기 전까지 흐른 시간
    private DateTime _since;          // 마지막으로 시작한 시각
    private bool _alerted, _warned;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>1초 단위로 표시가 바뀔 때.</summary>
    public event Action? Changed;
    private int _lastSecond = -1;

    private TimerService()
    {
        _tick.Tick += (_, _) =>
        {
            var e = Elapsed;
            if (Current == Mode.Countdown && Running)
            {
                var left = Duration - e;
                if (!_warned && Duration >= TimeSpan.FromMinutes(10) && left <= TimeSpan.FromMinutes(5) && left > TimeSpan.Zero)
                {
                    _warned = true;
                    Toast.Show($"{LabelOr("타이머")} 5분 남음", $"{Duration.TotalMinutes:0}분 중 5분 남았어요.", "info", App.ShowTimer, keep: true);
                }
                if (!_alerted && left <= TimeSpan.Zero)
                {
                    _alerted = true;
                    if (Settings.Current.TimerSound) SystemSounds.Exclamation.Play();
                    Toast.Show($"{LabelOr("타이머")} 끝", $"{Duration.TotalMinutes:0}분이 지났어요. 넘긴 시간은 + 로 계속 셉니다.", "warn", App.ShowTimer, keep: true);
                }
            }
            int sec = (int)e.TotalSeconds;
            if (sec != _lastSecond) { _lastSecond = sec; Changed?.Invoke(); }
        };
    }

    private string LabelOr(string d) => string.IsNullOrWhiteSpace(Label) ? d : Label;

    public TimeSpan Elapsed => _accum + (Running ? DateTime.Now - _since : TimeSpan.Zero);

    public bool Active => Current != Mode.None;

    public void StartCountdown(TimeSpan length, string label)
    {
        Reset();
        Current = Mode.Countdown;
        Duration = length;
        Label = label;
        Resume();
    }

    public void StartStopwatch(string label = "")
    {
        Reset();
        Current = Mode.Stopwatch;
        Label = label;
        Resume();
    }

    public void Resume()
    {
        if (Current == Mode.None || Running) return;
        _since = DateTime.Now;
        Running = true;
        _tick.Start();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (!Running) return;
        _accum += DateTime.Now - _since;
        Running = false;
        Changed?.Invoke();
    }

    public void Toggle() { if (Running) Pause(); else Resume(); }

    public void Lap() { if (Current == Mode.Stopwatch) { Laps.Add(Elapsed); Changed?.Invoke(); } }

    public void AddMinutes(int m) { if (Current == Mode.Countdown) { Duration += TimeSpan.FromMinutes(m); _alerted = Elapsed >= Duration && _alerted; _warned = false; Changed?.Invoke(); } }

    public void Reset()
    {
        _tick.Stop();
        Current = Mode.None;
        Running = false;
        _accum = TimeSpan.Zero;
        Laps.Clear();
        _alerted = _warned = false;
        Label = "";
        Changed?.Invoke();
    }

    public static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = -t;
        int s = (int)t.TotalSeconds;
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
    }

    /// <summary>표시: 타이머는 남은 시간(넘으면 +), 스톱워치는 흐른 시간.</summary>
    public string Display()
    {
        if (Current == Mode.Countdown)
        {
            var left = Duration - Elapsed;
            return left >= TimeSpan.Zero ? Clock(left + TimeSpan.FromMilliseconds(999)) : "+" + Clock(left);
        }
        return Clock(Elapsed);
    }

    public bool Overtime => Current == Mode.Countdown && Elapsed > Duration;

    /// <summary>작업표시줄·타일 한 줄: "⏱ 회의 24:13" / "⏱ 스톱워치 03:12 ❚❚".</summary>
    public string? Line()
    {
        if (!Active) return null;
        var name = string.IsNullOrWhiteSpace(Label) ? (Current == Mode.Countdown ? "타이머" : "스톱워치") : Label;
        return $"⏱ {name} {Display()}" + (Running ? "" : " (멈춤)");
    }
}

/// <summary>타이머·스톱워치 창.</summary>
internal sealed class TimerWindow : Window
{
    private readonly TimerService _t = TimerService.Instance;
    private readonly TextBlock _big = new() { FontSize = 44, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly TextBlock _sub = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox _label = new() { Text = "회의", Width = 120, Padding = new Thickness(4, 2, 4, 2) };
    private readonly TextBox _custom = new() { Width = 50, Padding = new Thickness(4, 2, 4, 2), ToolTip = "분 (예: 45)" };
    private readonly Button _pause = new() { Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _lap = new() { Content = "랩", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _plus = new() { Content = "+5분", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock _laps = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly WrapPanel _presets = new() { Margin = new Thickness(0, 4, 0, 0) };

    public TimerWindow()
    {
        Title = "타이머 · 스톱워치";
        Width = 340;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        FontFamily = UiFont.Family;
        if (!string.IsNullOrWhiteSpace(Settings.Current.FontName)) _big.FontFamily = UiFont.Family;
        FontSize = 12;
        var th = Theme.Current();
        Background = th.Surface;
        Foreground = th.TextPrimary;
        _big.Foreground = th.TextPrimary;
        _sub.Foreground = _laps.Foreground = th.TextSecondary;

        var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        labelRow.Children.Add(new TextBlock { Text = "이름", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        labelRow.Children.Add(_label);

        var customRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        customRow.Children.Add(_custom);
        customRow.Children.Add(new TextBlock { Text = "분", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
        var startCustom = new Button { Content = "타이머 시작", Padding = new Thickness(10, 2, 10, 2) };
        startCustom.Click += (_, _) =>
        {
            if (int.TryParse(_custom.Text.Trim(), out var m) && m is > 0 and <= 24 * 60) _t.StartCountdown(TimeSpan.FromMinutes(m), _label.Text.Trim());
            else _custom.BorderBrush = Brushes.IndianRed;
        };
        customRow.Children.Add(startCustom);
        var sw = new Button { Content = "스톱워치 시작", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        sw.Click += (_, _) => _t.StartStopwatch(_label.Text.Trim() == "회의" ? "" : _label.Text.Trim());
        customRow.Children.Add(sw);

        _pause.Click += (_, _) => _t.Toggle();
        _lap.Click += (_, _) => _t.Lap();
        _plus.Click += (_, _) => _t.AddMinutes(5);
        var reset = new Button { Content = "초기화", Padding = new Thickness(12, 3, 12, 3) };
        reset.Click += (_, _) => _t.Reset();
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 10) };
        foreach (var b in new[] { _pause, _lap, _plus, reset }) controls.Children.Add(b);

        var sound = new CheckBox { Content = "끝날 때 소리", IsChecked = Settings.Current.TimerSound, Foreground = th.TextSecondary, Margin = new Thickness(0, 8, 0, 0) };
        sound.Click += (_, _) => { Settings.Current.TimerSound = sound.IsChecked == true; Settings.Current.Save(notify: false); };

        var root = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        root.Children.Add(_big);
        root.Children.Add(_sub);
        root.Children.Add(controls);
        root.Children.Add(labelRow);
        root.Children.Add(new TextBlock { Text = "빠른 타이머", Foreground = th.TextSecondary, Margin = new Thickness(0, 6, 0, 0) });
        root.Children.Add(_presets);
        root.Children.Add(customRow);
        root.Children.Add(sound);
        root.Children.Add(_laps);
        Content = root;

        foreach (var m in Settings.Current.TimerPresets.Where(m => m > 0).Distinct().OrderBy(m => m))
        {
            var b = new Button { Content = m >= 60 && m % 60 == 0 ? $"{m / 60}시간" : $"{m}분", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 6) };
            int mm = m;
            b.Click += (_, _) => _t.StartCountdown(TimeSpan.FromMinutes(mm), _label.Text.Trim());
            _presets.Children.Add(b);
        }

        KeyDown += (_, e) => { if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox) { _t.Toggle(); e.Handled = true; } };
        _t.Changed += Render;
        Closed += (_, _) => _t.Changed -= Render;
        Render();
    }

    private void Render()
    {
        var th = Theme.Current();
        _big.Text = _t.Active ? _t.Display() : "00:00";
        _big.Foreground = _t.Overtime ? th.Warning : th.TextPrimary;
        _sub.Text = _t.Current switch
        {
            TimerService.Mode.Countdown => $"{(string.IsNullOrWhiteSpace(_t.Label) ? "타이머" : _t.Label)} · {_t.Duration.TotalMinutes:0}분" + (_t.Overtime ? " · 시간 넘음" : ""),
            TimerService.Mode.Stopwatch => string.IsNullOrWhiteSpace(_t.Label) ? "스톱워치" : _t.Label,
            _ => "아래에서 타이머나 스톱워치를 시작하세요",
        };
        _pause.Content = _t.Running ? "멈춤" : "계속";
        _pause.IsEnabled = _t.Active;
        _lap.Visibility = _t.Current == TimerService.Mode.Stopwatch ? Visibility.Visible : Visibility.Collapsed;
        _plus.Visibility = _t.Current == TimerService.Mode.Countdown ? Visibility.Visible : Visibility.Collapsed;
        _laps.Text = _t.Laps.Count == 0 ? "" : "랩: " + string.Join("  ", _t.Laps.Select((l, i) => $"{i + 1}) {TimerService.Clock(l)}"));
    }
}
