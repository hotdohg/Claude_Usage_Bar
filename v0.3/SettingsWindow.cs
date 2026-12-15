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
        Width = 500; Height = 600;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
        tabs.Items.Add(Tab("모니터", MonitorPage()));
        tabs.Items.Add(Tab("표시·테마", DisplayPage()));
        tabs.Items.Add(Tab("그래프", GraphPage()));
        tabs.Items.Add(Tab("알림·브리핑", AlertPage()));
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
