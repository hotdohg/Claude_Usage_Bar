using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>오늘만 근무 조정: 정상 / 오전·오후 반차 / 오전·오후 반반차 / 조퇴 / 휴무 / 직접.</summary>
internal sealed class TodayAdjustWindow : Window
{
    private readonly WorkService _w = WorkService.Instance;
    private readonly TextBox _start = Box(), _hours = Box(), _leave = Box();
    private readonly CheckBox _off = new() { Content = "오늘 휴무 (휴가 등)", Margin = new Thickness(0, 8, 0, 0) };
    private readonly CheckBox _weekend = new() { Content = "주말·휴일 근무", Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _preview = new() { Margin = new Thickness(0, 10, 0, 0), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _err = new() { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
    private string? _label;

    private static TextBox Box() => new() { Width = 70, Padding = new Thickness(4, 3, 4, 3) };

    public TodayAdjustWindow()
    {
        Title = "오늘 근무 조정";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var s = Settings.Current;
        var r = _w.Peek(DateTime.Today);
        var sc = _w.Schedule(DateTime.Now);
        _label = r?.Label;
        _start.Text = r?.StartOverride ?? sc.Start.ToString("HH:mm");
        var rule = WorkService.Rule(DateTime.Today);
        _hours.Text = HM(r?.MinutesOverride ?? (rule.Minutes > 0 ? rule.Minutes : WorkService.Rule(DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7))).Minutes));
        _leave.Text = r?.LeaveOverride ?? "";
        _off.IsChecked = r?.Workday == false;
        _weekend.IsChecked = r?.Workday == true;

        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Preset(string text, Action a)
        {
            var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => { a(); Update(); };
            presets.Children.Add(b);
        }
        // 오늘이 쉬는 요일이면 월요일 규칙을 기준으로 (주말 근무 조정용)
        var baseRule = rule.Workday ? rule : WorkService.Rule(DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7)));
        var normalStart = WorkService.ParseTime(baseRule.Start, TimeSpan.FromHours(9));
        int full = baseRule.Minutes, half = full / 2, quarter = full / 4;
        var breaks = WorkService.BreaksOn(DateTime.Today);
        var normalLeave = WorkService.LeaveFrom(DateTime.Today + normalStart, full, breaks);
        // 원래 퇴근 시각에 맞춰 minutes만큼 일하려면 몇 시에 출근해야 하는지 (사이에 낀 점심·휴게는 빼고)
        DateTime StartFor(int minutes)
        {
            var st = normalLeave.AddMinutes(-minutes);
            for (int i = 0; i < 600 && WorkService.LeaveFrom(st, minutes, breaks) > normalLeave; i++) st = st.AddMinutes(-1);
            return st;
        }
        Preset("정상", () => { _label = null; _start.Text = normalStart.ToString(@"hh\:mm"); _hours.Text = HM(full); _leave.Text = ""; _off.IsChecked = false; });
        Preset("오전 반차", () =>
        {
            _label = "오전 반차";
            _start.Text = StartFor(half).ToString("HH:mm");   // 예: 18:00 - 4시간 = 14:00 출근
            _hours.Text = HM(half); _leave.Text = ""; _off.IsChecked = false;
        });
        Preset("오후 반차", () =>
        {
            _label = "오후 반차";
            _start.Text = normalStart.ToString(@"hh\:mm"); _hours.Text = HM(half); _leave.Text = ""; _off.IsChecked = false;   // 예: 09:00 + 4시간 + 점심 = 14:00 퇴근
        });
        Preset("오전 반반차", () =>
        {
            _label = "오전 반반차";
            _start.Text = StartFor(full - quarter).ToString("HH:mm");   // 예: 18:00까지 6시간 (점심 끼면 11:00 출근)
            _hours.Text = HM(full - quarter); _leave.Text = ""; _off.IsChecked = false;
        });
        Preset("오후 반반차", () =>
        {
            _label = "오후 반반차";
            _start.Text = normalStart.ToString(@"hh\:mm"); _hours.Text = HM(full - quarter); _leave.Text = ""; _off.IsChecked = false;   // 예: 09:00 + 6시간 + 점심 = 16:00 퇴근
        });
        Preset("조퇴", () => { _label = "조퇴"; _leave.Focus(); _off.IsChecked = false; });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Row(int i, string label, UIElement input, string hint)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            sp.Children.Add(input);
            sp.Children.Add(new TextBlock { Text = hint, Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            Grid.SetRow(l, i); Grid.SetRow(sp, i); Grid.SetColumn(sp, 1);
            grid.Children.Add(l); grid.Children.Add(sp);
        }
        Row(0, "출근 시각", _start, "예: 09:00");
        Row(1, "근무 시간", _hours, "점심 제외, 예: 8:00");
        Row(2, "퇴근 시각 (직접)", _leave, "비우면 자동 계산");

        foreach (var tb in new[] { _start, _hours, _leave }) tb.TextChanged += (_, _) => Update();
        _off.Click += (_, _) => { if (_off.IsChecked == true) _weekend.IsChecked = false; Update(); };
        _weekend.Click += (_, _) => { if (_weekend.IsChecked == true) _off.IsChecked = false; Update(); };

        var ok = new Button { Content = "오늘만 적용", IsDefault = true, Padding = new Thickness(14, 4, 14, 4) };
        var reset = new Button { Content = "조정 없애기", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(6, 0, 0, 0) };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(6, 0, 0, 0) };
        ok.Click += (_, _) => Apply();
        reset.Click += (_, _) => { _w.ClearToday(); Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok); buttons.Children.Add(reset); buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        root.Children.Add(new TextBlock { Text = DateTime.Today.ToString("M월 d일 (ddd)", new System.Globalization.CultureInfo("ko-KR")) + " — 오늘만 적용, 내일은 원래대로", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(presets);
        root.Children.Add(grid);
        root.Children.Add(_off);
        root.Children.Add(_weekend);
        root.Children.Add(_preview);
        root.Children.Add(_err);
        root.Children.Add(buttons);
        Content = root;
        Update();
    }

    private static string HM(int minutes) => $"{minutes / 60}:{minutes % 60:00}";

    /// <summary>근무 시간 "8:00"·"800"·"8"·"7.5" → 분.</summary>
    private static int? ParseHM(string s) =>
        WorkService.NormalizeTime(s, duration: true) is { } n && TimeSpan.TryParse(n, out var t) ? (int)t.TotalMinutes : null;

    /// <summary>시각 "0900"·"9"·"9:30" → TimeSpan.</summary>
    private static TimeSpan? T(string s) =>
        WorkService.NormalizeTime(s) is { } n && TimeSpan.TryParse(n, out var t) ? t : null;

    private static bool ValidTime(string s) => T(s) is not null;

    private void Update()
    {
        _err.Text = "";
        if (_off.IsChecked == true) { _preview.Text = "오늘 휴무 — 퇴근 표시 대신 \"오늘 휴무\""; return; }
        if (!ValidTime(_start.Text)) { _preview.Text = ""; _err.Text = "출근 시각은 09:00 형식으로"; return; }
        var d = DateTime.Today;
        var s = Settings.Current;
        DateTime leave;
        if (_leave.Text.Trim().Length > 0)
        {
            if (!ValidTime(_leave.Text)) { _preview.Text = ""; _err.Text = "퇴근 시각은 17:30 형식으로"; return; }
            leave = d + T(_leave.Text)!.Value;
        }
        else
        {
            if (ParseHM(_hours.Text) is not { } m) { _preview.Text = ""; _err.Text = "근무 시간은 8:00 형식으로"; return; }
            leave = WorkService.LeaveFrom(d + T(_start.Text)!.Value, m, WorkService.BreaksOn(d));
        }
        _preview.Text = (_label is null ? "" : _label + " · ") + $"{T(_start.Text):hh\\:mm} 출근 → {leave:HH:mm} 퇴근";
    }

    private void Apply()
    {
        Update();
        if (_err.Text.Length > 0) return;
        if (_off.IsChecked == true) { _w.SetToday("휴무", null, null, null, false); Close(); return; }
        var s = Settings.Current;
        string start = T(_start.Text)!.Value.ToString(@"hh\:mm");
        int? minutes = ParseHM(_hours.Text);
        string? leave = _leave.Text.Trim().Length > 0 ? T(_leave.Text)!.Value.ToString(@"hh\:mm") : null;
        var todayRule = WorkService.Rule(DateTime.Today);
        bool sameStart = start == WorkService.ParseTime(todayRule.Start, TimeSpan.FromHours(9)).ToString(@"hh\:mm") && !s.FlexEnabled;
        _w.SetToday(_label,
            sameStart ? null : start,
            minutes == todayRule.Minutes ? null : minutes,
            leave,
            _weekend.IsChecked == true ? true : null);
        Close();
    }
}
