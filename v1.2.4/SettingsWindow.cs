using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>설정 창. 바꾸는 즉시 저장되고 모든 위젯에 반영됨.</summary>
internal sealed class SettingsWindow : Window
{
    private static Settings S => Settings.Current;
    private readonly StackPanel _monitorList = new();
    private readonly TextBlock _footer = new() { Margin = new Thickness(14, 6, 14, 10), Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };

    private readonly TabControl _tabs = new() { Margin = new Thickness(10, 10, 10, 0) };

    public SettingsWindow(string? page = null)
    {
        Title = "Claude 사용량 위젯 — 설정";
        Width = 560; Height = 640;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var tabs = _tabs;
        tabs.Items.Add(Tab("기능", FeaturePage()));
        tabs.Items.Add(Tab("작업표시줄", MonitorPage()));
        tabs.Items.Add(Tab("떠 있는 위젯", FloatPage()));
        tabs.Items.Add(Tab("근무", WorkPage()));
        tabs.Items.Add(Tab("근무 타일", TilePage()));
        tabs.Items.Add(Tab("빠른 실행", LaunchPage()));
        tabs.Items.Add(Tab("표시·테마", DisplayPage()));
        tabs.Items.Add(Tab("그래프", GraphPage()));
        tabs.Items.Add(Tab("알림·브리핑", AlertPage()));
        tabs.Items.Add(Tab("트레이·단축키", TrayPage()));
        tabs.Items.Add(Tab("데이터", DataPage()));
        tabs.Items.Add(Tab("정보", AboutPage()));
        if (page is not null) SelectPage(page);

        var dock = new DockPanel();
        DockPanel.SetDock(_footer, Dock.Bottom);
        dock.Children.Add(_footer);
        dock.Children.Add(tabs);
        Content = dock;

        var svc = UsageService.Instance;
        void Foot() => _footer.Text = svc.Last is { } l
            ? $"마지막 갱신 {l.FetchedAt:HH:mm} · {svc.SourceLabel}" + (svc.LastError is { } e ? $" · ⚠ {e}" : "")
            : svc.LastError is { } e2 ? "⚠ " + e2 : "불러오는 중…";
        Foot();
        svc.Updated += Foot;
        Settings.Changed += RebuildMonitors;
        Closed += (_, _) => { svc.Updated -= Foot; Settings.Changed -= RebuildMonitors; };
    }

    // ───────── 페이지 ─────────

    private UIElement MonitorPage()
    {
        var p = Page();
        p.Children.Add(Check("작업표시줄 위젯 켜기", () => S.TaskbarEnabled, v => S.TaskbarEnabled = v));
        p.Children.Add(Header("위젯을 띄울 모니터", "여러 개 고르면 모니터마다 위젯이 하나씩 떠요. 최소 1개."));
        p.Children.Add(_monitorList);
        RebuildMonitors();
        p.Children.Add(Buttons(
            ("모니터 번호 확인", () => Identify.Show(Native.GetBars())),
            ("모든 위젯 위치 초기화", () => { S.Offsets.Clear(); S.Save(); })));
        p.Children.Add(Header("동작"));
        p.Children.Add(Check("전체화면 앱(게임·영상·발표) 실행 중엔 숨기기", () => S.HideOnFullscreen, v => S.HideOnFullscreen = v));
        p.Children.Add(Note("위젯은 작업표시줄 위에서 끌어서 옮길 수 있고, 다른 모니터 작업표시줄로 끌면 그 모니터로 이동해요. " +
                            "보조 모니터에 작업표시줄이 없으면 Windows 설정 > 작업 표시줄 동작 > \"모든 디스플레이에 작업 표시줄 표시\"를 켜세요."));
        return Scroll(p);
    }

    private UIElement FloatPage()
    {
        var p = Page();
        p.Children.Add(Header("떠 있는 위젯 세 가지", "Claude 사용량·근무 타일·버튼 막대를 각각 켜고 끌 수 있고, 아무것끼리나 붙일 수 있어요 (예: 사용량은 끄고 근무 타일 + 버튼 막대만)."));
        foreach (var k in Docking.Keys)
        {
            var key = k;
            p.Children.Add(Check($"{Docking.Label(key)} 보이기", () => App.PieceShown(key), v => App.SetPieceShown(key, v)));
            p.Children.Add(Combo("   붙이기", Docking.Options(key), () => Docking.Value(key), v => WidgetMenu.DockTo(key, v), save: false));
            p.Children.Add(Combo("   맞추기", Docking.Aligns(key).Select(a => (a, Docking.AlignLabel(a))).ToArray(), () => Docking.Align(key), v => { Docking.SetAlign(key, v); Docking.LayoutAll(); }, save: false));
        }
        p.Children.Add(Note("끌어서 다른 위젯 가장자리 가까이 놓으면 착 붙고, 붙은 걸 끌어내면 떨어져요. 아무 데도 안 붙은 위젯을 끌면 붙은 것까지 같이 움직이고, " +
                            "붙은 위젯을 Shift+끌기해도 같이 움직여요. 위젯을 끄면 거기 붙어 있던 위젯은 그 자리에 남아요. 작업표시줄 위젯과는 따로예요."));

        p.Children.Add(Header("모양"));
        p.Children.Add(Combo("크기", new[] { ("small", "작게 — 작업표시줄과 같은 바 모양"), ("medium", "보통 — 카드 (큰 숫자 + 미니 차트)"), ("large", "크게 — 카드 + 기간 선택 차트 + 예측") },
            () => S.FloatSize, v => { S.FloatSize = v; S.FloatWidth = S.FloatHeight = null; }));
        p.Children.Add(Note("보통·크게는 위젯 오른쪽 아래 모서리를 끌어서 크기를 바꿀 수 있어요 (위치 고정 중엔 안 됨)."));
        p.Children.Add(Slider("투명도", 20, 100, 5, () => S.FloatOpacity, v => S.FloatOpacity = (int)v, v => v >= 100 ? "불투명" : $"{v:0}%"));

        p.Children.Add(Header("동작"));
        p.Children.Add(Combo("표시 위치", new[] { ("top", "항상 위 — 다른 창 위에 떠 있음"), ("desktop", "바탕화면에만 — 다른 창 아래에 깔림") },
            () => S.FloatLayer, v => S.FloatLayer = v));
        p.Children.Add(Check("위치 고정 (끌어도 안 움직임, 클릭은 됨)", () => S.FloatLocked, v => S.FloatLocked = v));
        p.Children.Add(Check("클릭 통과 (마우스가 위젯을 지나 뒤 창으로)", () => S.FloatClickThrough, v => S.FloatClickThrough = v));
        p.Children.Add(Note($"클릭 통과 중엔 위젯을 누를 수 없어요. 끄려면 트레이 아이콘 메뉴나 단축키({S.HotkeyClickThrough})를 쓰세요."));
        p.Children.Add(Check("화면 가장자리 자석 (가까이 끌면 착 붙음)", () => S.FloatSnap, v => S.FloatSnap = v));
        p.Children.Add(Note("전체화면 앱 실행 중 숨기기는 \"작업표시줄\" 탭 설정을 같이 따라요 (항상 위일 때만)."));
        p.Children.Add(Buttons(("위치·크기 초기화", () =>
        {
            S.FloatX = S.FloatY = null; S.FloatWidth = S.FloatHeight = null; S.FloatDevice = null;
            S.Save();
        })));
        return Scroll(p);
    }

    private readonly StackPanel _weekList = new();

    public void SelectPage(string page)
    {
        foreach (TabItem t in _tabs.Items)
            if ((page == "tile" && (string)t.Header == "근무 타일") || (page == "work" && (string)t.Header == "근무") ||
                (page == "data" && (string)t.Header == "데이터") || (page == "launch" && (string)t.Header == "빠른 실행") ||
                (page == "keys" && (string)t.Header == "트레이·단축키") || (page == "about" && (string)t.Header == "정보") ||
                (page == "alert" && (string)t.Header == "알림·브리핑"))
                _tabs.SelectedItem = t;
    }

    private readonly StackPanel _dayRules = new();
    private readonly StackPanel _breakList = new();
    private readonly StackPanel _holidayList = new();
    private static readonly string[] DayNames = { "월", "화", "수", "목", "금", "토", "일" };

    private UIElement WorkPage()
    {
        var p = Page();
        var preview = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        void Preview()
        {
            var sc = WorkService.Instance.Schedule(DateTime.Now);
            preview.Text = !sc.Workday ? "오늘: 휴무" + (sc.Holiday is { } h ? $" ({h})" : "")
                : $"오늘: {sc.Start:HH:mm} 출근 → {sc.Leave:HH:mm} 퇴근" + (sc.Label is null ? "" : $" ({sc.Label})") + (sc.Flex ? " · 유연근무" : "");
        }
        Preview();
        Settings.Changed += Preview;
        WorkService.Instance.Changed += Preview;
        Closed += (_, _) => { Settings.Changed -= Preview; WorkService.Instance.Changed -= Preview; };
        p.Children.Add(preview);
        p.Children.Add(Buttons(("오늘만 조정 (반차·조퇴·휴무)…", App.ShowTodayAdjust)));

        // ── 요일별 ──
        p.Children.Add(Header("요일별 근무", "쉬는 요일은 체크를 끄세요. 근무 시간은 휴게시간을 뺀 시간이에요."));
        p.Children.Add(Combo("퇴근 계산", new[] { ("hours", "출근 + 근무 시간 (+ 휴게시간)"), ("fixed", "요일별 고정 퇴근 시각") },
            () => S.WorkMode, v => S.WorkMode = v));
        p.Children.Add(_dayRules);
        RebuildDays();

        // ── 휴게시간 ──
        p.Children.Add(Header("휴게시간", "근무 중에 끼면 퇴근이 그만큼 늦어져요. 이름은 \"점심까지 1M\"처럼 표시돼요."));
        p.Children.Add(_breakList);
        RebuildBreaks();

        // ── 공휴일 ──
        p.Children.Add(Header("공휴일 · 휴무일"));
        p.Children.Add(Check($"한국 공휴일 자동 휴무 (대체공휴일 포함, {Holidays.LastYear}년까지 내장)", () => S.HolidayAutoOff, v => S.HolidayAutoOff = v));
        p.Children.Add(Note("회사 창립기념일·하계휴가처럼 따로 쉬는 날, 임시공휴일, 2030년 이후 선거일(날짜가 정해지면)은 아래에 추가하세요."));
        p.Children.Add(_holidayList);
        RebuildHolidays();

        // ── 유연근무 ──
        p.Children.Add(Header("유연근무 (코어타임)", "켜면 출근 = 오늘 PC를 처음 쓴 시각(잠금 해제·부팅). 퇴근 = 출근 + 근무 시간, 코어타임 끝보다 이르면 코어타임 끝."));
        p.Children.Add(Check("유연근무 사용", () => S.FlexEnabled, v => S.FlexEnabled = v));
        p.Children.Add(TimeRow("출근 가능 시작", () => S.FlexEarliest, v => S.FlexEarliest = v, "이보다 일찍 켜도 이 시각부터 계산"));
        p.Children.Add(TimeRow("출근 가능 끝", () => S.FlexLatest, v => S.FlexLatest = v, "참고용 (늦으면 실제 시각 기준)"));
        p.Children.Add(TimeRow("코어타임 시작", () => S.CoreStart, v => S.CoreStart = v, "예: 10:00"));
        p.Children.Add(TimeRow("코어타임 끝", () => S.CoreEnd, v => S.CoreEnd = v, "예: 16:00"));
        p.Children.Add(Note("출근 시각이 틀리면 \"오늘만 조정\"에서 고치세요."));

        // ── 작업표시줄 ──
        p.Children.Add(Header("작업표시줄 위젯 표시"));
        p.Children.Add(Check("작업표시줄 위젯에 표시 (최대 2줄)", () => S.WorkOnTaskbar, v => S.WorkOnTaskbar = v));
        var items = new[] { ("leave", "퇴근까지 1H19M"), ("lunch", "다음 휴게까지 (점심까지 1M)"), ("core", "코어타임까지 / 코어 끝까지"), ("week", "이번 주 32H10M/52H"), ("timer", "타이머 (돌아갈 때)"), ("todo", "할 일 개수"), ("none", "표시 안 함") };
        p.Children.Add(Combo("첫째 줄", items, () => S.WorkLine1, v => S.WorkLine1 = v));
        p.Children.Add(Combo("둘째 줄", items, () => S.WorkLine2, v => S.WorkLine2 = v));
        p.Children.Add(Note("휴게시간이 다 지나면 그 줄은 자동으로 사라져요. 근무 타일은 \"근무 타일\" 탭에서."));

        // ── 주간 ──
        p.Children.Add(Header("주간 근무시간", "출근은 설정(유연근무면 PC 첫 사용) 시각, 퇴근은 그날 PC를 마지막으로 쓴 시각(잠금·자리 비움 전)으로 계산해요. 틀린 날은 아래에서 고치세요."));
        p.Children.Add(Slider("자리 비움", 0, 60, 5, () => S.AwayMinutes, v => S.AwayMinutes = (int)v, v => v == 0 ? "끄기" : $"{v:0}분"));
        p.Children.Add(Note("키보드·마우스 입력이 이 시간 넘게 없으면 자리를 비운 걸로 보고, 그날 마지막 사용 시각을 마지막 입력 때로 잡아요. " +
                            "PC를 잠그지 않고 퇴근해도 근무 합계가 밤까지 늘어나지 않아요."));

        p.Children.Add(Header("퇴근 알림", "근무일에만, 잠겼거나 자리를 비운 동안엔 띄우지 않아요. 남은 할 일이 있으면 같이 알려 줘요."));
        p.Children.Add(Slider("퇴근 전 알림", 0, 60, 5, () => S.LeaveAlertMinutes, v => S.LeaveAlertMinutes = (int)v, v => v == 0 ? "끄기" : $"{v:0}분 전"));
        p.Children.Add(Check("퇴근 시각에 알림 (오늘 근무 시간과 함께)", () => S.LeaveAlertAt, v => S.LeaveAlertAt = v));
        p.Children.Add(Slider("초과 근무 알림", 0, 120, 10, () => S.OvertimeAlertMinutes, v => S.OvertimeAlertMinutes = (int)v,
            v => v == 0 ? "끄기" : $"퇴근 {v:0}분 뒤부터 1시간마다"));
        p.Children.Add(Combo("주간 기준", new[] { 40, 52, 60 }.Select(v => (v.ToString(), $"{v}시간")).ToArray(),
            () => S.WeeklyLimitHours.ToString(), v => S.WeeklyLimitHours = int.Parse(v)));
        p.Children.Add(_weekList);
        RebuildWeek();
        return Scroll(p);
    }

    /// <summary>요일별 표: [근무] 요일 · 출근 · 근무 시간 · 고정 퇴근.</summary>
    private void RebuildDays()
    {
        _dayRules.Children.Clear();
        var head = new Grid();
        DayCols(head);
        AddCells(head, new UIElement[] { Small(""), Small("출근"), Small("근무 시간"), Small("고정 퇴근") });
        _dayRules.Children.Add(head);
        for (int i = 0; i < 7; i++)
        {
            var rule = S.Week[i];
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            DayCols(g);
            var on = new CheckBox { Content = DayNames[i] + "요일", IsChecked = rule.Workday, VerticalAlignment = VerticalAlignment.Center };
            var start = TimeBox(() => rule.Start, v => rule.Start = v);
            var hours = TimeBox(() => $"{rule.Minutes / 60}:{rule.Minutes % 60:00}", v => rule.Minutes = (int)TimeSpan.Parse(v).TotalMinutes, duration: true);
            var leave = TimeBox(() => rule.Leave, v => rule.Leave = v);
            void Enable() { start.IsEnabled = hours.IsEnabled = leave.IsEnabled = rule.Workday; }
            on.Click += (_, _) => { rule.Workday = on.IsChecked == true; Enable(); S.Save(); };
            Enable();
            AddCells(g, new UIElement[] { on, start, hours, leave });
            _dayRules.Children.Add(g);
        }
        _dayRules.Children.Add(Buttons(("월요일 시간을 평일 전체에 복사", () =>
        {
            var m = S.Week[0];
            for (int i = 1; i < 5; i++) { S.Week[i].Start = m.Start; S.Week[i].Minutes = m.Minutes; S.Week[i].Leave = m.Leave; }
            S.Save();
            RebuildDays();
        })));
    }

    private static void DayCols(Grid g)
    {
        foreach (var w in new[] { 90.0, 80, 80, 80 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    /// <summary>휴게시간 목록: 이름 · 시작 · 끝 · 사용 · 삭제, 아래에 추가.</summary>
    private void RebuildBreaks()
    {
        _breakList.Children.Clear();
        var breaks = S.Breaks ??= new();
        var head = new Grid();
        BreakCols(head);
        AddCells(head, new UIElement[] { Small("이름"), Small("시작"), Small("끝"), Small("사용"), Small("") });
        _breakList.Children.Add(head);
        if (breaks.Count == 0) _breakList.Children.Add(Note("휴게시간 없음"));
        foreach (var br in breaks.ToList())
        {
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            BreakCols(g);
            var name = new TextBox { Text = br.Name, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 0, 6, 0) };
            name.LostFocus += (_, _) => { if (name.Text.Trim() != br.Name) { br.Name = name.Text.Trim(); S.Save(); } };
            var start = TimeBox(() => br.Start, v => br.Start = v);
            var end = TimeBox(() => br.End, v => br.End = v);
            var on = new CheckBox { IsChecked = br.Enabled, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            on.Click += (_, _) => { br.Enabled = on.IsChecked == true; S.Save(); };
            var del = new Button { Content = "삭제", Padding = new Thickness(6, 0, 6, 0) };
            del.Click += (_, _) => { breaks.Remove(br); S.Save(); RebuildBreaks(); };
            AddCells(g, new UIElement[] { name, start, end, on, del });
            _breakList.Children.Add(g);
        }
        _breakList.Children.Add(Buttons(
            ("+ 휴게시간 추가", () => { breaks.Add(new BreakRule { Name = "휴게", Start = "15:00", End = "15:10" }); S.Save(); RebuildBreaks(); }),
            ("+ 저녁시간", () => { breaks.Add(new BreakRule { Name = "저녁", Start = "18:00", End = "18:30" }); S.Save(); RebuildBreaks(); })));
    }

    private static void BreakCols(Grid g)
    {
        foreach (var w in new[] { 110.0, 80, 80, 50, 60 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    /// <summary>추가 휴무일 목록 + 다가오는 쉬는 날.</summary>
    private void RebuildHolidays()
    {
        _holidayList.Children.Clear();
        foreach (var h in S.CustomHolidays.OrderBy(h => h.Date).ToList())
        {
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            BreakCols(g);
            var date = new TextBlock { Text = h.Date, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBox { Text = h.Name, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 0, 6, 0) };
            name.LostFocus += (_, _) => { if (name.Text.Trim() != h.Name) { h.Name = name.Text.Trim(); S.Save(); } };
            var del = new Button { Content = "삭제", Padding = new Thickness(6, 0, 6, 0) };
            del.Click += (_, _) => { S.CustomHolidays.Remove(h); S.Save(); RebuildHolidays(); };
            Grid.SetColumnSpan(name, 3);
            AddCells(g, new UIElement[] { date, name });
            Grid.SetColumn(del, 4);
            g.Children.Add(del);
            _holidayList.Children.Add(g);
        }
        var picker = new DatePicker { SelectedDate = DateTime.Today.AddDays(1), Width = 130 };
        var newName = new TextBox { Text = "회사 휴무", Width = 140, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(6, 0, 6, 0) };
        var add = new Button { Content = "+ 휴무일 추가", Padding = new Thickness(8, 1, 8, 1) };
        add.Click += (_, _) =>
        {
            if (picker.SelectedDate is not { } d) return;
            var key = d.ToString("yyyy-MM-dd");
            S.CustomHolidays.RemoveAll(c => c.Date == key);
            S.CustomHolidays.Add(new CustomHoliday { Date = key, Name = string.IsNullOrWhiteSpace(newName.Text) ? "휴무" : newName.Text.Trim() });
            S.Save();
            RebuildHolidays();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(picker); row.Children.Add(newName); row.Children.Add(add);
        _holidayList.Children.Add(row);

        var ko = new System.Globalization.CultureInfo("ko-KR");
        var next = Holidays.Upcoming(5).Select(x => $"{x.date.ToString("M'/'d(ddd)", ko)} {x.name}").ToList();
        _holidayList.Children.Add(Note(next.Count == 0 ? "다가오는 평일 휴무 없음" : "다가오는 평일 휴무: " + string.Join(" · ", next)));
    }

    /// <summary>표 안의 작은 시각 입력칸 (Enter 또는 칸을 벗어날 때 저장, 형식이 틀리면 빨간 테두리).</summary>
    private static TextBox TimeBox(Func<string> get, Action<string> set, bool duration = false)
    {
        var box = new TextBox { Text = get(), Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 0, 6, 0) };
        void Commit()
        {
            // "0900"·"900"·"9"·"9.30" → 09:00 / 근무 시간 "800"·"8" → 8:00
            var norm = box.Text.Trim() == "0" && duration ? "0:00" : WorkService.NormalizeTime(box.Text, duration);
            if (norm is null) { box.BorderBrush = Brushes.IndianRed; return; }
            box.ClearValue(Control.BorderBrushProperty);
            box.Text = norm;
            if (norm == get()) return;
            set(norm);
            Settings.Current.Save();
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        return box;
    }

    private UIElement FeaturePage()
    {
        var p = Page();
        p.Children.Add(Header("기능 켜고 끄기", "끈 기능은 위젯·근무 타일·우클릭 메뉴·트레이에서 모두 숨겨요. 기록은 지워지지 않아요."));
        p.Children.Add(Check("근무 시간 — 퇴근·휴게 계산, 근무 타일의 근무 항목, 주간 근무", () => S.FeatWork, v => S.FeatWork = v));
        p.Children.Add(Check("빠른 실행 — 폴더·파일·프로그램·웹 주소 바로 열기", () => S.FeatLaunch, v => S.FeatLaunch = v));
        p.Children.Add(Check("할 일 — 체크박스 할 일 목록", () => S.FeatTodo, v => S.FeatTodo = v));
        p.Children.Add(Check("타이머·스톱워치 — 회의 타이머", () => S.FeatTimer, v => S.FeatTimer = v));
        p.Children.Add(Check("빠른 메모", () => S.FeatMemo, v => S.FeatMemo = v));
        p.Children.Add(Check("화면 끄기 · 잠금+끄기", () => S.FeatScreen, v => S.FeatScreen = v));

        p.Children.Add(Header("시간 표기", "퇴근까지·휴게까지·코어타임·이번 주 근무처럼 시간을 보여주는 방식."));
        var preview = new TextBlock { Margin = new Thickness(140, 2, 0, 4), FontWeight = FontWeights.SemiBold };
        void Preview()
        {
            var sample = new TimeSpan(1, 19, 5);
            preview.Text = $"미리 보기: 퇴근까지 {WorkService.Dur(sample)} · 45분 남으면 {WorkService.Dur(TimeSpan.FromMinutes(45))} · 이번 주 {WorkService.Hours(new TimeSpan(38, 30, 0))}";
        }
        p.Children.Add(Combo("표기", new[] { ("h", "시간만 — 1H (1시간 안 남으면 분)"), ("hm", "시·분 — 1H19M"), ("hms", "시·분·초 — 1H19M05S (1초마다 갱신)") },
            () => S.DurationFormat, v => { S.DurationFormat = v; Preview(); }));
        p.Children.Add(Combo("표기 방식", WidgetMenu.StyleOptions, () => S.DurationStyle, v => { S.DurationStyle = v; Preview(); }));
        p.Children.Add(Combo("시간만: 남은 분은", WidgetMenu.RoundOptions, () => S.HourRound, v => { S.HourRound = v; Preview(); }));
        Preview();
        p.Children.Add(preview);
        p.Children.Add(Note("시각 입력칸은 0900, 900, 9, 9.30처럼 넣어도 09:00 / 09:30으로 바뀌어 저장돼요. 근무 시간도 800 → 8:00."));

        p.Children.Add(Header("작업표시줄 위젯에 보이기"));
        p.Children.Add(Check("Claude 사용량 (미니 차트·막대)", () => S.TaskbarShowUsage, v => S.TaskbarShowUsage = v));
        p.Children.Add(Check("근무·할 일·타이머 줄 (최대 2줄, 항목은 근무 탭에서)", () => S.WorkOnTaskbar, v => S.WorkOnTaskbar = v));
        p.Children.Add(Note("둘 다 끄면 사용량은 보이게 돼요. 작업표시줄 위젯 자체를 끄려면 \"작업표시줄\" 탭."));

        p.Children.Add(Header("타이머"));
        var presets = new TextBox { Text = string.Join(", ", S.TimerPresets), Padding = new Thickness(4, 3, 4, 3) };
        var pTip = new TextBlock { Text = "분 단위, 쉼표로 (예: 5, 10, 15, 30, 60)", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        presets.LostFocus += (_, _) =>
        {
            var list = presets.Text.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var m) ? m : 0).Where(m => m is > 0 and <= 24 * 60).Distinct().OrderBy(m => m).ToList();
            if (list.Count == 0) { pTip.Text = "⚠ 숫자를 쉼표로 넣어 주세요"; pTip.Foreground = Brushes.IndianRed; return; }
            S.TimerPresets = list; presets.Text = string.Join(", ", list);
            pTip.Text = "분 단위, 쉼표로 (예: 5, 10, 15, 30, 60)"; pTip.Foreground = Brushes.Gray;
            S.Save();
        };
        var pg = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        pg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        pg.ColumnDefinitions.Add(new ColumnDefinition());
        pg.Children.Add(new TextBlock { Text = "빠른 타이머 버튼", VerticalAlignment = VerticalAlignment.Center });
        var pv = new StackPanel(); pv.Children.Add(presets); pv.Children.Add(pTip);
        Grid.SetColumn(pv, 1); pg.Children.Add(pv);
        p.Children.Add(pg);
        p.Children.Add(Check("타이머가 끝나면 소리", () => S.TimerSound, v => S.TimerSound = v));
        p.Children.Add(Buttons(("타이머 열기", App.ShowTimer), ("할 일 열기", App.ShowTodo)));
        return Scroll(p);
    }

    private readonly StackPanel _launchList = new();

    private UIElement LaunchPage()
    {
        var p = Page();
        p.Children.Add(Header("빠른 실행", "자주 여는 폴더·파일·프로그램·웹 주소를 근무 타일 버튼과 우클릭 메뉴·트레이 메뉴에서 바로 열어요."));
        p.Children.Add(Check("타일 버튼에 이름도 표시 (끄면 아이콘만)", () => S.LaunchShowNames, v => S.LaunchShowNames = v));
        p.Children.Add(_launchList);
        RebuildLaunch();

        var url = new TextBox { Width = 260, Padding = new Thickness(4, 2, 4, 2), Text = "https://" };
        var addUrl = new Button { Content = "+ 웹 주소", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        addUrl.Click += (_, _) =>
        {
            var u = url.Text.Trim();
            if (!Launch.IsUrl(u) || u.Length < 10) { url.BorderBrush = Brushes.IndianRed; return; }
            AddLaunch(u);
            url.Text = "https://";
        };
        p.Children.Add(Buttons(
            ("+ 폴더", () =>
            {
                var d = new Microsoft.Win32.OpenFolderDialog { Title = "빠른 실행에 넣을 폴더" };
                if (d.ShowDialog(this) == true) AddLaunch(d.FolderName);
            }),
            ("+ 파일·프로그램", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "빠른 실행에 넣을 파일 또는 프로그램(.exe)", Filter = "모든 파일|*.*|프로그램|*.exe;*.lnk" };
                if (d.ShowDialog(this) == true) AddLaunch(d.FileName);
            })));
        var urlRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        urlRow.Children.Add(url); urlRow.Children.Add(addUrl);
        p.Children.Add(urlRow);
        p.Children.Add(Note("네트워크 드라이브(\\\\서버\\공유)나 바로 가기(.lnk)도 돼요. 프로그램에 줄 인자가 있으면 인자 칸에 넣으세요."));
        return Scroll(p);
    }

    private void AddLaunch(string target)
    {
        S.Launchers.Add(new LaunchItem { Target = target, Name = Launch.DefaultName(target) });
        S.Save();
        RebuildLaunch();
    }

    /// <summary>빠른 실행 목록: [타일] 이름 · 경로 · 인자 · ▲▼ · 열기 · 삭제.</summary>
    private void RebuildLaunch()
    {
        _launchList.Children.Clear();
        if (S.Launchers.Count == 0) { _launchList.Children.Add(Note("아직 없음 — 아래 버튼으로 추가하세요.")); return; }
        var head = new Grid();
        LaunchCols(head);
        AddCells(head, new UIElement[] { Small("타일"), Small("이름"), Small("경로 / 인자"), Small("") });
        _launchList.Children.Add(head);
        foreach (var it in S.Launchers.ToList())
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            LaunchCols(g);
            var onTile = new CheckBox { IsChecked = it.OnTile, VerticalAlignment = VerticalAlignment.Center, ToolTip = "근무 타일 버튼으로 보이기" };
            onTile.Click += (_, _) => { it.OnTile = onTile.IsChecked == true; S.Save(); };
            var name = new TextBox { Text = it.Name, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 0, 6, 0) };
            name.LostFocus += (_, _) => { if (name.Text.Trim() != it.Name) { it.Name = name.Text.Trim(); S.Save(); } };
            var pathCol = new StackPanel();
            var target = new TextBox { Text = it.Target, Padding = new Thickness(3, 1, 3, 1), FontSize = 11 };
            target.LostFocus += (_, _) => { if (target.Text.Trim() != it.Target && target.Text.Trim().Length > 0) { it.Target = target.Text.Trim(); S.Save(); RebuildLaunch(); } };
            var args = new TextBox { Text = it.Args ?? "", Padding = new Thickness(3, 1, 3, 1), FontSize = 11, Margin = new Thickness(0, 2, 0, 0), ToolTip = "프로그램 실행 인자 (선택)" };
            args.LostFocus += (_, _) => { var a = args.Text.Trim(); if (a != (it.Args ?? "")) { it.Args = a.Length == 0 ? null : a; S.Save(); } };
            var kind = Launch.Kind(it);
            pathCol.Children.Add(target);
            if (kind == "프로그램") pathCol.Children.Add(args);
            if (Launch.Exists(it) == false)
                pathCol.Children.Add(new TextBlock
                {
                    Text = Launch.IsNetwork(it.Target) ? "⚠ 지금은 서버에 연결할 수 없어요 (회사 네트워크·VPN 확인)" : "⚠ 지금은 경로를 찾을 수 없어요",
                    Foreground = Brushes.IndianRed, FontSize = 11,
                });
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            Button T(string c, string tip, Action a) { var b = new Button { Content = c, ToolTip = tip, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, 0, 2, 0) }; b.Click += (_, _) => a(); tools.Children.Add(b); return b; }
            T("▲", "위로", () => { int i = S.Launchers.IndexOf(it); if (i > 0) { S.Launchers.RemoveAt(i); S.Launchers.Insert(i - 1, it); S.Save(); RebuildLaunch(); } });
            T("▼", "아래로", () => { int i = S.Launchers.IndexOf(it); if (i < S.Launchers.Count - 1) { S.Launchers.RemoveAt(i); S.Launchers.Insert(i + 1, it); S.Save(); RebuildLaunch(); } });
            T("열기", "지금 열어보기", () => Launch.Open(it));
            T("삭제", "목록에서 빼기 (파일은 그대로)", () => { S.Launchers.Remove(it); S.Save(); RebuildLaunch(); });
            AddCells(g, new UIElement[] { onTile, name, pathCol, tools });
            _launchList.Children.Add(g);
        }
    }

    private static void LaunchCols(Grid g)
    {
        foreach (var w in new[] { 34.0, 100, 200, 140 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    private UIElement TilePage()
    {
        var p = Page();
        p.Children.Add(Header("근무 타일", "퇴근까지·다음 휴게·코어타임·오늘 진행·이번 주 근무와 버튼을 모은 네모 위젯."));
        p.Children.Add(Check("근무 타일 보이기", () => App.PieceShown("tile"), v => App.SetPieceShown("tile", v)));
        p.Children.Add(Combo("붙이기", Docking.Options("tile"), () => Docking.Value("tile"), v => WidgetMenu.DockTo("tile", v), save: false));
        p.Children.Add(Combo("크기", new[] { ("small", "작게"), ("medium", "보통"), ("large", "크게") },
            () => S.TileSize, v => S.TileSize = v));
        p.Children.Add(Check("접기 (퇴근까지 한 줄만 — 타일의 ▾ 버튼과 같음)", () => S.TileCollapsed, v => S.TileCollapsed = v));
        p.Children.Add(Header("퇴근까지 글자", "남은 시간 숫자 크기. 타일 크기·글자 크기(%)가 같이 곱해지고, 타일 폭보다 길면 알아서 줄어들어요."));
        p.Children.Add(Slider("펼쳤을 때", 10, 72, 1, () => S.TileLeaveSize, v => S.TileLeaveSize = (int)v, v => $"{v:0}"));
        p.Children.Add(Combo("접었을 때", new[] { ("line", "한 줄 — 퇴근까지 1H19M"), ("time", "남은 시간만 — 1H19M") },
            () => S.TileFoldStyle, v => S.TileFoldStyle = v));
        p.Children.Add(Slider("접었을 때 크기", 10, 72, 1, () => S.TileFoldSize, v => S.TileFoldSize = (int)v, v => $"{v:0}"));
        p.Children.Add(Note("예: 접었을 때 \"남은 시간만\" + 크기 36 → 접으면 큰 숫자 하나만 보여요. 퇴근 시간이 지나면 +12M처럼 주황색, 쉬는 날은 \"휴무\"."));
        p.Children.Add(Note("타일 오른쪽 위 ▾ 접기 · × 닫기. 닫은 뒤엔 트레이 메뉴 → 근무 타일에서 다시 켤 수 있어요. " +
                            "투명도·항상 위/바탕화면·위치 고정·클릭 통과·자석은 \"떠 있는 위젯\" 탭 설정을 같이 따라요."));

        p.Children.Add(Header("보이는 항목"));
        p.Children.Add(Check("퇴근까지 (큰 글씨)", () => S.TileShowLeave, v => S.TileShowLeave = v));
        p.Children.Add(Check("다음 휴게까지 (점심까지 등)", () => S.TileShowBreak, v => S.TileShowBreak = v));
        p.Children.Add(Check("코어타임 (유연근무 켰을 때)", () => S.TileShowCore, v => S.TileShowCore = v));
        p.Children.Add(Check("오늘 진행 막대 (출근·휴게·퇴근 시각)", () => S.TileShowProgress, v => S.TileShowProgress = v));
        p.Children.Add(Check("이번 주 근무 합계", () => S.TileShowWeek, v => S.TileShowWeek = v));
        p.Children.Add(Check("타이머·스톱워치 (돌아갈 때만)", () => S.TileShowTimer, v => S.TileShowTimer = v));
        p.Children.Add(Check("할 일 (남은 개수 + 맨 위 2개)", () => S.TileShowTodo, v => S.TileShowTodo = v));
        p.Children.Add(Check("빠른 실행 버튼", () => S.TileShowLaunch, v => S.TileShowLaunch = v));

        p.Children.Add(Header("버튼", "화면 끄기·메모·타이머 같은 버튼과 빠른 실행은 타일에서 따로 빼서 \"버튼 막대\"로 띄울 수 있어요."));
        p.Children.Add(Combo("버튼 위치", new[] { ("tile", "근무 타일 안"), ("separate", "따로 빼기 — 버튼 막대") },
            () => S.ButtonsMode, v => S.ButtonsMode = v));
        p.Children.Add(Combo("빠른 실행 위치", new[] { ("tile", "근무 타일 안"), ("separate", "따로 빼기 — 버튼 막대") },
            () => S.LaunchMode, v => S.LaunchMode = v));
        p.Children.Add(Combo("버튼 막대 방향", new[] { ("h", "가로"), ("v", "세로") },
            () => S.BarVertical ? "v" : "h", v => S.BarVertical = v == "v"));
        p.Children.Add(Combo("버튼 막대 붙이기", Docking.Options("bar"), () => Docking.Value("bar"), v => WidgetMenu.DockTo("bar", v), save: false));
        p.Children.Add(Note("결합·분해: 위젯끼리 끌어서 가장자리 가까이 놓으면 착 붙고, 붙은 걸 끌어내면 떨어져요. 버튼 막대는 근무 타일에도 붙어요 (타일 폭에 꽉 차게)."));
        p.Children.Add(Note("버튼 막대는 왼쪽 ⋮ 손잡이를 잡고 옮겨요. 근무 타일을 꺼도 버튼 막대는 따로 남아요. 투명도·항상 위·고정·클릭 통과·자석은 \"떠 있는 위젯\" 탭을 따라요."));
        p.Children.Add(Check("⏻ 화면 끄기", () => S.TileBtnMonitor, v => S.TileBtnMonitor = v));
        p.Children.Add(Check("🔒 잠금+끄기", () => S.TileBtnLock, v => S.TileBtnLock = v));
        p.Children.Add(Check("📝 메모", () => S.TileBtnMemo, v => S.TileBtnMemo = v));
        p.Children.Add(Check("☑ 할 일", () => S.TileBtnTodo, v => S.TileBtnTodo = v));
        p.Children.Add(Check("⏱ 타이머", () => S.TileBtnTimer, v => S.TileBtnTimer = v));
        p.Children.Add(Check("📅 오늘 조정", () => S.TileBtnAdjust, v => S.TileBtnAdjust = v));
        p.Children.Add(Note("기능 탭에서 끈 기능의 항목·버튼은 여기서 켜져 있어도 숨겨져요."));
        p.Children.Add(Buttons(("따로 띄운 타일 위치 초기화", () => { S.TileX = S.TileY = null; S.TileDevice = null; S.Save(); }),
                               ("버튼 막대 위치 초기화", () => { S.BarX = S.BarY = null; S.BarDevice = null; S.Save(); App.ResetBarPosition(); })));
        return Scroll(p);
    }

    /// <summary>이번 주(월~일) 근무 기록 표. 출근·퇴근 직접 수정 가능.</summary>
    private void RebuildWeek()
    {
        _weekList.Children.Clear();
        var w = WorkService.Instance;
        var ko = new System.Globalization.CultureInfo("ko-KR");
        var ws = WorkService.WeekStart(DateTime.Today);
        var head = new Grid { Margin = new Thickness(0, 4, 0, 2) };
        ColumnsFor(head);
        AddCells(head, new UIElement[]
        {
            Small("날짜"), Small("출근"), Small("퇴근"), Small("근무"), Small(""),
        });
        _weekList.Children.Add(head);
        for (int i = 0; i < 7; i++)
        {
            var d = ws.AddDays(i);
            if (d > DateTime.Today) break;
            var c = w.Counted(d);
            var rec = w.Peek(d);
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            ColumnsFor(g);
            var start = new TextBox { Text = c?.start.ToString("HH:mm") ?? "", Width = 60, Padding = new Thickness(3, 1, 3, 1) };
            var end = new TextBox { Text = c is { } cc && (d < DateTime.Today || rec?.EditedEnd is not null) ? cc.end.ToString("HH:mm") : "", Width = 60, Padding = new Thickness(3, 1, 3, 1) };
            if (d == DateTime.Today && rec?.EditedEnd is null) end.ToolTip = "오늘은 지금까지로 계산 중";
            var worked = new TextBlock { Text = WorkService.Hours(w.Worked(d)), VerticalAlignment = VerticalAlignment.Center };
            var save = new Button { Content = "고치기", Padding = new Thickness(6, 0, 6, 0) };
            save.Click += (_, _) =>
            {
                bool ok(string x) => x.Trim().Length == 0 || TimeSpan.TryParse(x.Trim(), out _);
                if (!ok(start.Text) || !ok(end.Text)) { MessageBox.Show(this, "시각은 09:00 형식으로 넣어 주세요.", "근무 기록"); return; }
                w.EditDay(d, start.Text.Trim(), end.Text.Trim());
                RebuildWeek();
            };
            AddCells(g, new UIElement[]
            {
                new TextBlock { Text = d.ToString("M'/'d (ddd)", ko) + (rec?.Label is { } lb ? $" {lb}" : ""), VerticalAlignment = VerticalAlignment.Center },
                start, end, worked, save,
            });
            _weekList.Children.Add(g);
        }
        _weekList.Children.Add(new TextBlock
        {
            Text = $"이번 주 합계 {WorkService.Hours(w.WeekTotal())} / {WorkService.HoursUnit(S.WeeklyLimitHours)}",
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0),
        });
        _weekList.Children.Add(Note("고친 값을 지우고 \"고치기\"를 누르면 자동 기록으로 돌아가요."));
    }

    private static void ColumnsFor(Grid g)
    {
        foreach (var w in new[] { 130.0, 70, 70, 80, 70 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    private static void AddCells(Grid g, UIElement[] cells)
    {
        for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); g.Children.Add(cells[i]); }
    }

    private static TextBlock Small(string t) => new() { Text = t, Foreground = Brushes.Gray, FontSize = 11 };

    /// <summary>시각 입력칸: 형식이 맞을 때만 저장 (Enter 또는 칸을 벗어날 때).</summary>
    private static UIElement TimeRow(string label, Func<string> get, Action<string> set, string hint, bool duration = false)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var box = new TextBox { Text = get(), Padding = new Thickness(4, 3, 4, 3) };
        var tip = new TextBlock { Text = hint, Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        void Commit()
        {
            var norm = WorkService.NormalizeTime(box.Text, duration);   // "0900" → 09:00
            if (norm is null) { tip.Text = "⚠ " + hint; tip.Foreground = Brushes.IndianRed; return; }
            tip.Text = hint; tip.Foreground = Brushes.Gray;
            box.Text = norm;
            if (norm == get()) return;
            set(norm);
            Settings.Current.Save();
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        Grid.SetColumn(box, 1);
        Grid.SetColumn(tip, 2);
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(box);
        grid.Children.Add(tip);
        return grid;
    }

    private UIElement TrayPage()
    {
        var p = Page();
        p.Children.Add(Header("트레이 아이콘", "시계 옆 아이콘이 세션(위)·주간(아래) 막대로 사용량을 보여줘요. 클릭: 상세 차트, 우클릭: 메뉴."));
        p.Children.Add(Check("트레이 아이콘 표시", () => S.TrayIcon, v => S.TrayIcon = v));
        p.Children.Add(Note("작업표시줄 위젯과 떠 있는 위젯을 둘 다 끄면 트레이 아이콘은 항상 켜져요."));

        p.Children.Add(Header("단축키", "입력칸을 누르고 원하는 조합(Ctrl·Alt·Shift·Win + 키)을 누르세요. 지우기: Backspace."));
        p.Children.Add(HotkeyRow("위젯 보이기/숨기기", () => S.HotkeyToggle, v => S.HotkeyToggle = v));
        p.Children.Add(HotkeyRow("상세 차트 (마우스 위치)", () => S.HotkeyDetail, v => S.HotkeyDetail = v));
        p.Children.Add(HotkeyRow("떠 있는 위젯 클릭 통과", () => S.HotkeyClickThrough, v => S.HotkeyClickThrough = v));
        p.Children.Add(HotkeyRow("Claude 열기", () => S.HotkeyOpenClaude, v => S.HotkeyOpenClaude = v));
        p.Children.Add(HotkeyRow("메모", () => S.HotkeyMemo, v => S.HotkeyMemo = v));
        p.Children.Add(HotkeyRow("할 일", () => S.HotkeyTodo, v => S.HotkeyTodo = v));
        p.Children.Add(HotkeyRow("타이머", () => S.HotkeyTimer, v => S.HotkeyTimer = v));
        p.Children.Add(HotkeyRow("화면 끄기", () => S.HotkeyMonitorOff, v => S.HotkeyMonitorOff = v));
        string LaunchName(int i)
        {
            var list = S.Launchers.Where(l => !string.IsNullOrWhiteSpace(l.Target)).ToList();
            return i < list.Count ? $"빠른 실행 {i + 1} ({(string.IsNullOrWhiteSpace(list[i].Name) ? Launch.DefaultName(list[i].Target) : list[i].Name)})" : $"빠른 실행 {i + 1}";
        }
        p.Children.Add(HotkeyRow(LaunchName(0), () => S.HotkeyLaunch1, v => S.HotkeyLaunch1 = v));
        p.Children.Add(HotkeyRow(LaunchName(1), () => S.HotkeyLaunch2, v => S.HotkeyLaunch2 = v));
        p.Children.Add(HotkeyRow(LaunchName(2), () => S.HotkeyLaunch3, v => S.HotkeyLaunch3 = v));
        p.Children.Add(HotkeyRow(LaunchName(3), () => S.HotkeyLaunch4, v => S.HotkeyLaunch4 = v));
        p.Children.Add(HotkeyRow(LaunchName(4), () => S.HotkeyLaunch5, v => S.HotkeyLaunch5 = v));
        p.Children.Add(Note("빠른 실행 n번은 \"빠른 실행\" 탭 목록의 순서예요. 추천 조합: Ctrl+Alt+1 ~ 5."));
        var failed = new TextBlock { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        void ShowFailed() => failed.Text = App.FailedHotkeys.Count == 0 ? "" :
            "⚠ 다른 프로그램이 이미 쓰는 단축키라 등록 못 함: " + string.Join(", ", App.FailedHotkeys);
        ShowFailed();
        Settings.Changed += ShowFailed;
        Closed += (_, _) => Settings.Changed -= ShowFailed;
        p.Children.Add(failed);

        p.Children.Add(Header("Claude 열기", "위젯·상세 차트의 \"Claude ↗\" 버튼, 메뉴, 단축키로 열어요."));
        p.Children.Add(Combo("열 대상", new[] { ("app", "Claude 데스크톱 앱 (없으면 웹)"), ("web", "claude.ai 웹") },
            () => S.ClaudeOpenTarget, v => S.ClaudeOpenTarget = v));
        p.Children.Add(Buttons(("지금 열어보기", App.OpenClaude)));
        return Scroll(p);
    }

    /// <summary>단축키 입력칸: 누른 조합을 그대로 기록.</summary>
    private static UIElement HotkeyRow(string label, Func<string> get, Action<string> set)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var box = new TextBox { Text = get(), IsReadOnly = true, Padding = new Thickness(4, 3, 4, 3), Cursor = System.Windows.Input.Cursors.Hand, IsReadOnlyCaretVisible = false };
        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (key is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete)
            {
                box.Text = "";
            }
            else
            {
                var combo = Hotkeys.Format(System.Windows.Input.Keyboard.Modifiers, key);
                if (combo is null) return;
                box.Text = combo;
            }
            set(box.Text);
            Settings.Current.Save();
        };
        box.GotFocus += (_, _) => box.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF8, 0xE1));
        box.LostFocus += (_, _) => box.ClearValue(TextBox.BackgroundProperty);
        Grid.SetColumn(box, 1);
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(box);
        return grid;
    }

    private static UIElement Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> fmt)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        var val = new TextBlock { Text = fmt(get()), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var sl = new System.Windows.Controls.Slider
        {
            Minimum = min, Maximum = max, Value = get(), TickFrequency = step, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        sl.ValueChanged += (_, e) =>
        {
            val.Text = fmt(e.NewValue);
            set(e.NewValue);
            Settings.Current.Save();
        };
        Grid.SetColumn(sl, 1);
        Grid.SetColumn(val, 2);
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(sl);
        grid.Children.Add(val);
        return grid;
    }

    private void RebuildMonitors()
    {
        _monitorList.Children.Clear();
        var bars = Native.GetBars();
        foreach (var b in bars)
        {
            var r = b.MonitorRect;
            var cb = new CheckBox
            {
                Content = $"{b.Label}   {r.Width}×{r.Height}, 배율 {b.Scale * 100:0}%",
                IsChecked = App.Widgets.Has(b.Device),
                Margin = new Thickness(0, 4, 0, 4),
            };
            string dev = b.Device;
            cb.Click += (_, _) =>
            {
                App.Widgets.SetShown(dev, cb.IsChecked == true);
                Dispatcher.BeginInvoke(RebuildMonitors, DispatcherPriority.Background);
            };
            _monitorList.Children.Add(cb);
        }
    }

    private UIElement DisplayPage()
    {
        var p = Page();
        p.Children.Add(Header("테마"));
        p.Children.Add(Combo("색상 모드", new[] { ("auto", "자동 (작업표시줄 따라감)"), ("light", "라이트"), ("dark", "다크") },
            () => S.ThemeMode, v => S.ThemeMode = v));
        p.Children.Add(Combo("위젯 배경", new[] { ("none", "없음 (작업표시줄에 녹아듦)"), ("subtle", "반투명 판"), ("solid", "불투명 판") },
            () => S.Background, v => S.Background = v));
        p.Children.Add(Combo("세션 색", new[] { ("blue", "파랑"), ("aqua", "청록"), ("violet", "보라") },
            () => S.SessionColor, v => S.SessionColor = v));
        p.Children.Add(Note("주간은 주황 고정 — 세션 색과 색약에서도 구분되는 조합만 고를 수 있어요."));

        p.Children.Add(Header("글꼴", "모든 위젯(작업표시줄·떠 있는 위젯·근무 타일·버튼 막대·상세 차트·알림)에 적용."));
        var fontCb = new ComboBox { IsTextSearchEnabled = true };
        fontCb.Items.Add(new ComboBoxItem { Content = "기본 (Segoe UI)", Tag = "" });
        foreach (var (key, label) in UiFont.Installed()) fontCb.Items.Add(new ComboBoxItem { Content = label, Tag = key });
        fontCb.SelectedItem = fontCb.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == S.FontName) ?? fontCb.Items[0];
        var sampleText = new TextBlock
        {
            Text = "퇴근까지 1H19M · 5h 43% · 7d 61% · 0123456789 · 가나다 ABC",
            FontSize = 14, Margin = new Thickness(140, 4, 0, 4), FontFamily = UiFont.Family,
        };
        fontCb.SelectionChanged += (_, _) =>
        {
            if (fontCb.SelectedItem is not ComboBoxItem it) return;
            S.FontName = (string)it.Tag;
            sampleText.FontFamily = UiFont.Family;
            Settings.Current.Save();
        };
        var fg = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        fg.ColumnDefinitions.Add(new ColumnDefinition());
        fg.Children.Add(new TextBlock { Text = "글꼴", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(fontCb, 1);
        fg.Children.Add(fontCb);
        p.Children.Add(fg);
        p.Children.Add(sampleText);
        p.Children.Add(Slider("글자 크기", 80, 150, 10, () => S.FontScale, v => S.FontScale = (int)v, v => $"{v:0}%"));
        p.Children.Add(Note("글자 크기는 떠 있는 위젯(카드)·근무 타일·버튼 막대에 적용돼요. 작업표시줄은 높이가 정해져 있어 글꼴만 바뀌고, 칸 폭은 글꼴에 맞춰 늘어나요. " +
                            "한글이 없는 글꼴을 고르면 한글은 맑은 고딕으로 보여요."));

        p.Children.Add(Header("위젯 내용"));
        p.Children.Add(Combo("크기", new[] { ("compact", "작게"), ("normal", "보통"), ("wide", "넓게 (차트 크게)") },
            () => S.Size, v => S.Size = v));
        p.Children.Add(Combo("숫자 표시", new[] { ("used", "사용한 % (43%)"), ("remaining", "남은 % (57%, ↓ 표시)") },
            () => S.ValueMode, v => S.ValueMode = v));
        p.Children.Add(Check("리셋까지 남은 시간 표시", () => S.ShowResetTime, v => S.ShowResetTime = v));
        p.Children.Add(Check("7일 주간 줄 표시", () => S.ShowWeeklyRow, v => S.ShowWeeklyRow = v));
        return Scroll(p);
    }

    private UIElement GraphPage()
    {
        var p = Page();
        p.Children.Add(Header("위젯 미니 차트"));
        p.Children.Add(Combo("형태", new[] { ("area", "영역"), ("line", "선"), ("bars", "막대"), ("none", "숨기기") },
            () => S.MiniChart, v => S.MiniChart = v));
        p.Children.Add(Combo("데이터", new[] { ("session", "현재 5시간 세션"), ("weekly", "최근 7일 주간") },
            () => S.MiniSeries, v => S.MiniSeries = v));

        p.Children.Add(Header("상세 차트 (위젯 클릭)"));
        p.Children.Add(Combo("처음 보여줄 기간", new[] { ("Session", "현재 세션"), ("Day", "24시간"), ("Week", "7일") },
            () => S.DetailRange, v => S.DetailRange = v));
        p.Children.Add(Check("세션 예측선 (지금 속도로 리셋까지)", () => S.ShowProjection, v => S.ShowProjection = v));
        p.Children.Add(Check("경고선 표시", () => S.ShowThresholdLine, v => S.ShowThresholdLine = v));
        return Scroll(p);
    }

    private UIElement AlertPage()
    {
        var p = Page();
        p.Children.Add(Header("알림 센터", "위젯 옆 알림은 몇 초 뒤 사라져요. 자리를 비운 사이(잠금·입력 없음 2분)에 온 타이머·사용량·퇴근·업데이트 알림은 Windows 알림 센터에도 남겨요."));
        p.Children.Add(Check("자리 비웠을 때 온 알림은 Windows 알림 센터에도 남기기 (트레이 아이콘이 켜져 있어야 해요)", () => S.NotifyCenterAway, v => S.NotifyCenterAway = v));
        p.Children.Add(Header("할 일 알림"));
        p.Children.Add(Check("아침에 오늘·지난 마감 할 일 알림 (그날 처음 PC를 쓸 때 한 번)", () => S.TodoMorningAlert, v => S.TodoMorningAlert = v));
        p.Children.Add(Note("할 일은 끝에 \"내일\", \"금요일까지\", \"12/24\", \"매주 월\", \"평일\", \"매월 25일\"처럼 적으면 마감·반복으로 알아들어요. 할 일을 우클릭해도 바꿀 수 있어요."));

        p.Children.Add(Header("경고 기준"));
        p.Children.Add(Combo("경고 (⚠ 노랑)", new[] { 60, 70, 75, 80, 85, 90 }.Select(v => (v.ToString(), $"{v}%")).ToArray(),
            () => S.WarnAt.ToString(), v => S.WarnAt = int.Parse(v)));
        p.Children.Add(Combo("위험 (⚠ 빨강)", new[] { 85, 90, 95, 98 }.Select(v => (v.ToString(), $"{v}%")).ToArray(),
            () => S.CriticalAt.ToString(), v => S.CriticalAt = int.Parse(v)));

        p.Children.Add(Header("알림 팝업"));
        p.Children.Add(Check("경고/위험 기준을 넘을 때", () => S.NotifyThreshold, v => S.NotifyThreshold = v));
        p.Children.Add(Check("많이 쓴 세션이 리셋됐을 때", () => S.NotifyReset, v => S.NotifyReset = v));
        p.Children.Add(Check("Claude 장애 발생·해소 (status.claude.com)", () => S.NotifyStatus, v => S.NotifyStatus = v));
        p.Children.Add(Combo("표시 시간", new[] { 5, 8, 15, 30 }.Select(v => (v.ToString(), $"{v}초")).ToArray(),
            () => S.NotifySeconds.ToString(), v => S.NotifySeconds = int.Parse(v)));
        p.Children.Add(Buttons(("알림 미리보기", () => Toast.Show("세션 사용량 경고", $"5시간 세션 {S.WarnAt}% 사용 · 리셋 16:20 (2시간 14분 후)", "warn"))));

        p.Children.Add(Header("매일 브리핑", "현재 사용량, 주간 페이스, 어제 요약, 자주 쓰는 시간대, Claude 상태를 정리해 보여줘요."));
        p.Children.Add(Check("매일 브리핑 보기", () => S.BriefingEnabled, v => S.BriefingEnabled = v));
        var times = Enumerable.Range(12, 25).Select(i => TimeSpan.FromMinutes(i * 30)).Select(t => t.ToString(@"hh\:mm")).ToArray();
        p.Children.Add(Combo("시각", times.Select(t => (t, t)).ToArray(), () => S.BriefingTime, v => S.BriefingTime = v));
        p.Children.Add(Note("PC가 그 시각 이후 처음 켜져 있을 때 하루 한 번 떠요."));
        p.Children.Add(Check("Claude 서비스 상태 포함", () => S.BriefingIncludesStatus, v => S.BriefingIncludesStatus = v));
        p.Children.Add(Buttons(("지금 브리핑 보기", App.ShowBriefing)));
        return Scroll(p);
    }


    private UIElement DataPage()
    {
        var svc = UsageService.Instance;
        var p = Page();
        p.Children.Add(Header("데이터 소스"));
        p.Children.Add(Combo("가져오는 곳", new[]
            {
                ("auto", "자동 (Claude Code 토큰 → 없으면 claude.ai 로그인)"),
                ("web", "claude.ai 로그인만"),
                ("code", "Claude Code 토큰만"),
            }, () => S.Source, v => { S.Source = v; _ = svc.RefreshAsync(); }, save: true));
        p.Children.Add(Buttons(
            ("claude.ai 로그인…", () => _ = svc.ShowLoginAsync()),
            ("로그아웃", () => _ = svc.LogoutAsync()),
            ("지금 새로고침", () => _ = svc.RefreshAsync())));

        p.Children.Add(Header("조회"));
        p.Children.Add(Combo("조회 주기", new[] { 1, 2, 3, 5, 10, 15 }.Select(v => (v.ToString(), $"{v}분")).ToArray(),
            () => S.PollMinutes.ToString(), v => S.PollMinutes = int.Parse(v)));
        p.Children.Add(Note("너무 자주 조회하면 서버가 잠시 막을 수 있어요(429). 그럴 땐 자동으로 10분 쉬어요."));
        p.Children.Add(Check("Claude 서비스 상태 확인 (5분마다 status.claude.com)", () => S.CheckStatus, v => S.CheckStatus = v));
        p.Children.Add(Check("claude.ai 방식: 조회 끝나면 숨은 웹 엔진 닫기 (메모리 절약, 조회 때 1~2초 더 걸림)", () => S.WebRelease, v => S.WebRelease = v));

        p.Children.Add(Header("기록 · 실행"));
        p.Children.Add(Check("Windows 시작 시 실행", () => Startup.IsEnabled, Startup.Set, save: false));
        p.Children.Add(Buttons(
            ("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true })),
            ("차트 기록 지우기", () =>
            {
                if (MessageBox.Show(this, "차트용 사용량 기록(최근 8일)을 모두 지울까요?", "기록 지우기",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    svc.ClearHistory();
            })));
        p.Children.Add(Header("설정 내보내기 · 가져오기", "근무 규칙·빠른 실행을 팀원에게 나눠 주거나 PC를 바꿀 때 옮겨요. 화면 위치·모니터는 빠져요."));
        p.Children.Add(Buttons(
            ("설정 내보내기…", () => SettingsIO.Export(this)),
            ("팀 배포 파일 만들기…", () => SettingsIO.Export(this, team: true)),
            ("설정 가져오기…", () =>
            {
                if (!SettingsIO.Import(this)) return;
                Close();
                App.ShowSettings("data");
            })));
        p.Children.Add(Buttons(("모든 설정 기본값으로", () =>
        {
            if (MessageBox.Show(this, "모니터 선택과 위치를 뺀 모든 설정을 기본값으로 되돌릴까요?", "기본값 복원",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            S.ResetToDefaults();
            Close();
            App.ShowSettings("data");
        })));
        return Scroll(p);
    }

    private UIElement AboutPage()
    {
        var p = Page();
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        p.Children.Add(Header($"Claude Usage Bar v{ver?.ToString(3)}"));
        p.Children.Add(Note("작업표시줄 위에 Claude 사용량(5시간 세션 · 7일 주간)을 차트로 보여주는 개인용 위젯."));
        p.Children.Add(Note("사용량은 claude.ai 설정 > 사용량 화면(또는 Claude Code /usage)이 쓰는 비공식 엔드포인트에서 가져와요. " +
                            "예고 없이 바뀔 수 있고, 그러면 위젯에 오류가 표시돼요."));
        p.Children.Add(Note("브리핑은 위젯이 쌓은 기록으로 계산해요. AI를 호출하지 않아서 사용량을 쓰지 않아요."));
        p.Children.Add(Note($"기록·설정 위치: {AppPaths.Dir}"));
        p.Children.Add(Buttons(("Claude 상태 페이지", () => Process.Start(new ProcessStartInfo("https://status.claude.com") { UseShellExecute = true }))));

        p.Children.Add(Header("설치", "설치하면 정해진 폴더에서 돌아서 자동 실행·업데이트가 안전해요. 관리자 권한은 필요 없어요."));
        if (Installer.IsInstalled)
        {
            p.Children.Add(Note($"설치됨: {Installer.Dir}"));
            p.Children.Add(Buttons(("제거…", Installer.Uninstall)));
        }
        else
        {
            p.Children.Add(Note($"지금 위치: {Environment.ProcessPath}\n설치하면 {Installer.Dir} 로 옮기고, 시작 메뉴·자동 실행을 잡은 뒤 거기서 다시 켜요 (설정·기록은 그대로)."));
            p.Children.Add(Buttons(("설치하기", () => Installer.Install())));
        }
        p.Children.Add(Note("팀에 나눠 줄 때: 설정 → 데이터 → [팀 배포 파일 만들기]로 만든 팀설정.json을 exe와 같은 zip에 넣어 주세요. 팀원이 exe를 누르고 [설치]만 하면 근무 규칙·빠른 실행이 같이 들어가요."));

        p.Children.Add(Header("업데이트", "GitHub 저장소에서 새 버전을 확인해요. 업데이트하면 같은 폴더의 exe를 바꾸고 다시 켜요 (설정·기록은 그대로)."));
        var upState = new TextBlock { Margin = new Thickness(0, 2, 0, 4), TextWrapping = TextWrapping.Wrap };
        void UpState() => upState.Text = ClaudeUsageBar.Update.Available is { } a
            ? $"새 버전 v{a.Version}이 있어요." + (string.IsNullOrWhiteSpace(a.Notes) ? "" : " " + a.Notes)
            : S.UpdateLastCheck is { } t ? $"마지막 확인 {t:M'/'d HH:mm} — 최신 버전이에요." : "아직 확인하지 않았어요.";
        UpState();
        ClaudeUsageBar.Update.Changed += UpState;
        Closed += (_, _) => ClaudeUsageBar.Update.Changed -= UpState;
        p.Children.Add(upState);
        p.Children.Add(Check("하루 한 번 새 버전 확인", () => S.UpdateCheck, v => S.UpdateCheck = v));
        p.Children.Add(Buttons(
            ("지금 확인", () =>
            {
                if (ClaudeUsageBar.Update.Available is { } a) ClaudeUsageBar.Update.Ask(a);
                else _ = ClaudeUsageBar.Update.CheckAsync(manual: true);
            }),
            ("저장소 페이지", ClaudeUsageBar.Update.OpenPage)));
        if (ClaudeUsageBar.Startup.RunningFromTemp)
            p.Children.Add(Note("⚠ 압축 파일 안에서 바로 실행 중이에요. 압축을 풀어 한 폴더에 두고 실행해야 자동 실행·업데이트가 돼요."));

        p.Children.Add(Header("오류 기록", "문제가 생기면 이 기록을 보여 주세요. 같은 오류는 10분에 한 번만 적어요."));
        p.Children.Add(Note(AppLog.LastError is { } le ? "최근 오류: " + le : "이번 실행에선 오류가 없어요."));
        p.Children.Add(Buttons(
            ("오류 기록 열기", () =>
            {
                if (System.IO.File.Exists(AppLog.FilePath)) Process.Start(new ProcessStartInfo(AppLog.FilePath) { UseShellExecute = true });
                else MessageBox.Show(this, "아직 기록된 오류가 없어요.", "오류 기록", MessageBoxButton.OK, MessageBoxImage.Information);
            }),
            ("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true }))));
        return Scroll(p);
    }

    // ───────── 작은 부품들 ─────────

    private static TabItem Tab(string header, UIElement content) => new() { Header = header, Content = content };
    private static StackPanel Page() => new() { Margin = new Thickness(16, 8, 16, 16) };
    private static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private static UIElement Header(string title, string? sub = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 14, 0, 6) };
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        if (sub is not null)
            sp.Children.Add(new TextBlock { Text = sub, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        return sp;
    }

    private static UIElement Note(string text) =>
        new TextBlock { Text = text, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };

    private static UIElement Combo(string label, (string key, string text)[] options, Func<string> get, Action<string> set, bool save = true)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var cb = new ComboBox();
        foreach (var (k, t) in options) cb.Items.Add(new ComboBoxItem { Content = t, Tag = k });
        cb.SelectedItem = cb.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == get()) ?? cb.Items[0];
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is ComboBoxItem it)
            {
                set((string)it.Tag);
                if (save) Settings.Current.Save();
            }
        };
        Grid.SetColumn(cb, 1);
        grid.Children.Add(lbl);
        grid.Children.Add(cb);
        return grid;
    }

    private static UIElement Check(string label, Func<bool> get, Action<bool> set, bool save = true)
    {
        var cb = new CheckBox { Content = label, IsChecked = get(), Margin = new Thickness(0, 5, 0, 5) };
        cb.Click += (_, _) =>
        {
            set(cb.IsChecked == true);
            if (save) Settings.Current.Save();
        };
        return cb;
    }

    private static UIElement Buttons(params (string text, Action act)[] items)
    {
        var sp = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
        foreach (var (t, a) in items)
        {
            var b = new Button { Content = t, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4) };
            b.Click += (_, _) => a();
            sp.Children.Add(b);
        }
        return sp;
    }
}

/// <summary>"모니터 번호 확인": 모니터마다 큰 번호를 2초간 띄움.</summary>
internal static class Identify
{
    public static void Show(List<Bar> bars)
    {
        foreach (var b in bars)
        {
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight,
                Content = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x19, 0x19, 0x19)),
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(40, 16, 40, 16),
                    Child = new TextBlock
                    {
                        Text = b.Number.ToString() + (b.IsPrimary ? " (주)" : ""), FontSize = 72,
                        FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                    },
                },
            };
            w.Show();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, b.MonitorRect.Left + 40, b.MonitorRect.Top + 40, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) => { t.Stop(); w.Close(); };
            t.Start();
        }
    }
}
