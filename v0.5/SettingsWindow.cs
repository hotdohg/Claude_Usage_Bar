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

    public SettingsWindow()
    {
        Title = "Claude 사용량 위젯 — 설정";
        Width = 560; Height = 640;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
        tabs.Items.Add(Tab("작업표시줄", MonitorPage()));
        tabs.Items.Add(Tab("떠 있는 위젯", FloatPage()));
        tabs.Items.Add(Tab("근무", WorkPage()));
        tabs.Items.Add(Tab("표시·테마", DisplayPage()));
        tabs.Items.Add(Tab("그래프", GraphPage()));
        tabs.Items.Add(Tab("알림·브리핑", AlertPage()));
        tabs.Items.Add(Tab("트레이·단축키", TrayPage()));
        tabs.Items.Add(Tab("데이터", DataPage()));
        tabs.Items.Add(Tab("정보", AboutPage()));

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
        p.Children.Add(Check("떠 있는 위젯 켜기 (바탕화면 어디든)", () => S.FloatEnabled, v => S.FloatEnabled = v));
        p.Children.Add(Note("작업표시줄 위젯과 따로 켜고 끌 수 있어요. 둘 다 켜도 돼요."));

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

    private UIElement WorkPage()
    {
        var p = Page();
        p.Children.Add(Header("퇴근 시간 계산"));
        p.Children.Add(Combo("계산 방식", new[] { ("hours", "출근 시각 + 근무시간 (+ 점심)"), ("fixed", "매일 같은 퇴근 시각") },
            () => S.WorkMode, v => S.WorkMode = v));
        p.Children.Add(TimeRow("출근 시각", () => S.WorkStart, v => S.WorkStart = v, "예: 09:00"));
        p.Children.Add(TimeRow("근무 시간 (점심 제외)", () => $"{S.WorkMinutes / 60}:{S.WorkMinutes % 60:00}", v =>
        {
            if (TimeSpan.TryParse(v, out var t)) S.WorkMinutes = (int)t.TotalMinutes;
        }, "예: 8:00", duration: true));
        p.Children.Add(TimeRow("점심 시작", () => S.LunchStart, v => S.LunchStart = v, "예: 12:00"));
        p.Children.Add(TimeRow("점심 끝", () => S.LunchEnd, v => S.LunchEnd = v, "예: 13:00"));
        p.Children.Add(TimeRow("고정 퇴근 시각", () => S.FixedLeave, v => S.FixedLeave = v, "\"매일 같은 퇴근 시각\"일 때"));
        var preview = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        void Preview()
        {
            var sc = WorkService.Instance.Schedule(DateTime.Now);
            preview.Text = sc.Workday
                ? $"오늘: {sc.Start:HH:mm} 출근 → {sc.Leave:HH:mm} 퇴근" + (sc.Label is null ? "" : $" ({sc.Label})")
                : "오늘: 휴무";
        }
        Preview();
        Settings.Changed += Preview;
        WorkService.Instance.Changed += Preview;
        Closed += (_, _) => { Settings.Changed -= Preview; WorkService.Instance.Changed -= Preview; };
        p.Children.Add(preview);
        p.Children.Add(Buttons(("오늘만 조정 (반차·조퇴·휴무)…", App.ShowTodayAdjust)));

        p.Children.Add(Header("표시"));
        p.Children.Add(Check("작업표시줄 위젯에 표시 (최대 2줄)", () => S.WorkOnTaskbar, v => S.WorkOnTaskbar = v));
        var items = new[] { ("leave", "퇴근까지 1H19M"), ("lunch", "점심까지 1M"), ("week", "이번 주 32H10M/52H"), ("none", "표시 안 함") };
        p.Children.Add(Combo("첫째 줄", items, () => S.WorkLine1, v => S.WorkLine1 = v));
        p.Children.Add(Combo("둘째 줄", items, () => S.WorkLine2, v => S.WorkLine2 = v));
        p.Children.Add(Note("점심이 지나면 \"점심까지\" 줄은 자동으로 사라져요."));
        p.Children.Add(Check("떠 있는 위젯 아래에 근무 타일 붙이기", () => S.WorkTile, v => S.WorkTile = v));
        p.Children.Add(Note("근무 타일: 퇴근까지·점심까지, 오늘 진행 막대, 이번 주 근무, [화면 끄기] [잠금+끄기] [메모] [오늘 조정] 버튼."));

        p.Children.Add(Header("주간 근무시간", "출근은 설정(또는 오늘 조정) 시각, 퇴근은 그날 PC를 마지막으로 쓴 시각(잠금 전)으로 계산해요. 틀린 날은 아래에서 고치세요."));
        p.Children.Add(Combo("주간 기준", new[] { 40, 52, 60 }.Select(v => (v.ToString(), $"{v}시간")).ToArray(),
            () => S.WeeklyLimitHours.ToString(), v => S.WeeklyLimitHours = int.Parse(v)));
        p.Children.Add(_weekList);
        RebuildWeek();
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
            Text = $"이번 주 합계 {WorkService.Hours(w.WeekTotal())} / {S.WeeklyLimitHours}H",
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
            var v = box.Text.Trim();
            bool valid = TimeSpan.TryParse(v.Contains(':') ? v : v + ":00", out var t)
                         && (duration ? t.TotalMinutes is >= 30 and <= 24 * 60 : t >= TimeSpan.Zero && t < TimeSpan.FromDays(1));
            if (!valid) { tip.Text = "⚠ " + hint; tip.Foreground = Brushes.IndianRed; return; }
            tip.Text = hint; tip.Foreground = Brushes.Gray;
            var norm = duration ? $"{(int)t.TotalHours}:{t.Minutes:00}" : t.ToString(@"hh\:mm");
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
        p.Children.Add(Buttons(("모든 설정 기본값으로", () =>
        {
            if (MessageBox.Show(this, "모니터 선택과 위치를 뺀 모든 설정을 기본값으로 되돌릴까요?", "기본값 복원",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            S.ResetToDefaults();
            var again = new SettingsWindow { Left = Left, Top = Top, WindowStartupLocation = WindowStartupLocation.Manual };
            Close();
            again.Show();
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
