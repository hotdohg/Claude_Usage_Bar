using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace ClaudeUsageBar;

/// <summary>위젯 우클릭 메뉴. 작업표시줄 위젯용 / 떠 있는 위젯용.</summary>
internal static class WidgetMenu
{
    private static Settings S => Settings.Current;

    private sealed class Builder
    {
        public readonly ContextMenu Menu = new();
        private readonly List<Action> _refresh = new();

        public Builder() => Menu.Opened += (_, _) => _refresh.ForEach(r => r());

        public MenuItem Item(string header, Action act, string? gesture = null, ItemsControl? parent = null)
        {
            var m = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            m.Click += (_, _) => act();
            (parent ?? Menu).Items.Add(m);
            return m;
        }

        /// <summary>체크 항목: 메뉴를 열 때마다 현재 값으로 표시.</summary>
        public MenuItem Check(string header, Func<bool> get, Action<bool> set, ItemsControl? parent = null, Func<string>? gesture = null)
        {
            var m = new MenuItem { Header = header, IsCheckable = true };
            m.Click += (_, _) => set(m.IsChecked);
            _refresh.Add(() => { m.IsChecked = get(); if (gesture is not null) m.InputGestureText = gesture(); });
            (parent ?? Menu).Items.Add(m);
            return m;
        }

        /// <summary>여러 개 중 하나 고르기 (하위 메뉴).</summary>
        public MenuItem Choice<T>(string header, (T value, string label)[] options, Func<T> get, Action<T> set)
        {
            var parent = new MenuItem { Header = header };
            foreach (var (value, label) in options)
            {
                var v = value;
                Check(label, () => Equals(get(), v), _ => set(v), parent);
            }
            Menu.Items.Add(parent);
            return parent;
        }

        public void Sep() => Menu.Items.Add(new Separator());
        public void OnOpen(Action a) => _refresh.Add(a);

        /// <summary>
        /// 결합 메뉴 (세 조각 공통): "보이기"(Claude 사용량·근무 타일·버튼 막대 각각 켜고 끄기) + "붙이기"(이 조각을 어디에).
        /// </summary>
        public void Pieces(string key)
        {
            var show = new MenuItem { Header = "떠 있는 위젯 보이기" };
            foreach (var k in Docking.Keys)
            {
                var kk = k;
                Check(Docking.Label(kk), () => App.PieceShown(kk), v => App.SetPieceShown(kk, v), show);
            }
            Menu.Items.Add(show);
            Choice($"이 {Docking.Label(key)} 붙이기", Docking.Options(key), () => Docking.Value(key), v => DockTo(key, v));
            var align = Choice("붙을 때 맞추기", Docking.Aligns(key).Select(a => (a, Docking.AlignLabel(a))).ToArray(), () => Docking.Align(key), v => { Docking.SetAlign(key, v); Docking.LayoutAll(); });
            OnOpen(() => align.IsEnabled = Docking.To(key) != "");
        }

        /// <summary>새로고침 · 브리핑 · Claude 열기</summary>
        public void Top()
        {
            Item("지금 새로고침", () => _ = UsageService.Instance.RefreshAsync());
            Item("오늘의 브리핑", App.ShowBriefing);
            var claude = Item("Claude 열기", App.OpenClaude);
            OnOpen(() => claude.InputGestureText = S.HotkeyOpenClaude);
            Sep();
            // 업무 도구 — 기능을 끈 항목은 메뉴에서도 숨김
            var work = new MenuItem { Header = "업무 도구" };
            var adjust = Item("오늘 근무 조정 (반차·조퇴)…", App.ShowTodayAdjust, parent: work);
            var memo = Item("빠른 메모", App.ShowMemo, parent: work);
            var todo = Item("할 일", App.ShowTodo, parent: work);
            var timer = Item("타이머 · 스톱워치", App.ShowTimer, parent: work);
            var launch = new MenuItem { Header = "빠른 실행" };
            work.Items.Add(launch);
            var sep = new Separator();
            work.Items.Add(sep);
            var off = Item("화면 끄기", App.MonitorsOff, parent: work);
            var lockOff = Item("잠금 + 화면 끄기", App.LockAndMonitorsOff, parent: work);
            Menu.Items.Add(work);
            OnOpen(() =>
            {
                Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
                adjust.Visibility = V(S.FeatWork);
                memo.Visibility = V(S.FeatMemo);
                todo.Visibility = V(S.FeatTodo);
                todo.Header = S.FeatTodo && TodoStore.Instance.Remaining > 0 ? $"할 일 ({TodoStore.Instance.Remaining})" : "할 일";
                timer.Visibility = V(S.FeatTimer);
                timer.Header = TimerService.Instance.Line() ?? "타이머 · 스톱워치";
                off.Visibility = lockOff.Visibility = sep.Visibility = V(S.FeatScreen);
                launch.Visibility = V(S.FeatLaunch && S.Launchers.Count > 0);
                launch.Items.Clear();
                foreach (var l in S.Launchers.Where(l => !string.IsNullOrWhiteSpace(l.Target)))
                {
                    var li = l;
                    var mi = new MenuItem { Header = string.IsNullOrWhiteSpace(l.Name) ? Launch.DefaultName(l.Target) : l.Name, ToolTip = l.Target };
                    if (Launch.Icon(l) is { } img) mi.Icon = new System.Windows.Controls.Image { Source = img, Width = 16, Height = 16 };
                    mi.Click += (_, _) => Launch.Open(li);
                    launch.Items.Add(mi);
                }
                work.Visibility = V(S.FeatWork || S.FeatMemo || S.FeatTodo || S.FeatTimer || S.FeatScreen || (S.FeatLaunch && S.Launchers.Count > 0));
            });
            Sep();
        }

        /// <summary>설정 · 시작 시 실행 · 종료</summary>
        public void Bottom()
        {
            Sep();
            Item("설정…", App.ShowSettings);
            Check("Windows 시작 시 실행", () => Startup.IsEnabled, Startup.Set);
            Item("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true }));
            var up = Item("업데이트 확인", () =>
            {
                if (ClaudeUsageBar.Update.Available is { } a) ClaudeUsageBar.Update.Ask(a);
                else _ = ClaudeUsageBar.Update.CheckAsync(manual: true);
            });
            OnOpen(() => up.Header = ClaudeUsageBar.Update.Available is { } a ? $"⬆ v{a.Version}로 업데이트" : "업데이트 확인");
            Item("종료", () => Application.Current.Shutdown());
        }
    }

    private static void Save(Action<Settings> change)
    {
        change(S);
        S.Save();
    }

    public static ContextMenu Build(TaskbarWindow w)
    {
        var b = new Builder();
        b.Top();

        var monitors = new MenuItem { Header = "표시할 모니터" };
        b.Menu.Items.Add(monitors);
        b.OnOpen(() =>
        {
            monitors.Items.Clear();
            foreach (var bar in Native.GetBars())
            {
                var item = new MenuItem
                {
                    Header = bar.Label, IsCheckable = true, StaysOpenOnClick = true,
                    IsChecked = App.Widgets.Has(bar.Device),
                };
                string dev = bar.Device;
                item.Click += (_, _) => App.Widgets.SetShown(dev, item.IsChecked);
                monitors.Items.Add(item);
            }
        });
        b.Item("이 위젯 위치 초기화", () =>
        {
            S.Offsets.Remove(w.Device);
            S.Save(notify: false);
            w.Reposition();
        });
        b.Sep();
        var show = new MenuItem { Header = "작업표시줄에 보이기" };
        b.Check("Claude 사용량 (미니 차트·막대)", () => S.TaskbarShowUsage, v => Save(s => s.TaskbarShowUsage = v), show);
        b.Check("근무·할 일·타이머 줄", () => S.WorkOnTaskbar, v => Save(s => s.WorkOnTaskbar = v), show);
        b.Menu.Items.Add(show);
        TimeMenus(b);
        b.Check("작업표시줄 위젯", () => S.TaskbarEnabled, v => Save(s => s.TaskbarEnabled = v));
        b.Check("떠 있는 위젯", () => S.FloatEnabled, v => Save(s => s.FloatEnabled = v));
        b.Check("위젯 숨기기", () => App.WidgetsHidden, _ => App.ToggleWidgetsHidden(), gesture: () => S.HotkeyToggle);
        b.Bottom();
        return b.Menu;
    }

    /// <summary>key 조각을 v("tile:below" 같은 값, ""=따로)에 붙임. 꺼져 있는 조각에 붙이면 그 조각을 켬.</summary>
    internal static void DockTo(string key, string v)
    {
        var to = v.Split(':')[0];
        if (to.Length > 0 && !App.PieceShown(to)) App.SetPieceShown(to, true);
        Docking.SetValue(key, v);
        Docking.LayoutAll();
    }

    public static ContextMenu BuildForFloating(FloatingWindow f)
    {
        var b = new Builder();
        b.Top();
        b.Choice("크기", new[] { ("small", "작게 (바 모양)"), ("medium", "보통 (카드)"), ("large", "크게 (카드 + 기간 차트)") },
            () => S.FloatSize, v => Save(s => { s.FloatSize = v; s.FloatWidth = s.FloatHeight = null; }));
        b.Choice("표시 위치", new[] { ("top", "항상 위"), ("desktop", "바탕화면에만 (다른 창 아래)") },
            () => S.FloatLayer, v => Save(s => s.FloatLayer = v));
        b.Choice("투명도", new[] { 100, 90, 80, 70, 50, 30 }.Select(v => (v, v == 100 ? "불투명" : $"{v}%")).ToArray(),
            () => S.FloatOpacity, v => Save(s => s.FloatOpacity = v));
        b.Check("위치 고정", () => S.FloatLocked, v => Save(s => s.FloatLocked = v));
        b.Check("클릭 통과 (해제: 트레이 메뉴·단축키)", () => S.FloatClickThrough, _ => App.ToggleClickThrough(), gesture: () => S.HotkeyClickThrough);
        b.Check("화면 가장자리 자석", () => S.FloatSnap, v => Save(s => s.FloatSnap = v));
        b.Pieces("usage");
        b.Item("위치·크기 초기화", f.ResetPosition);
        b.Sep();
        b.Check("작업표시줄 위젯", () => S.TaskbarEnabled, v => Save(s => s.TaskbarEnabled = v));
        b.Item("떠 있는 위젯 닫기", () => Save(s => s.FloatEnabled = false));
        b.Check("위젯 숨기기", () => App.WidgetsHidden, _ => App.ToggleWidgetsHidden(), gesture: () => S.HotkeyToggle);
        b.Bottom();
        return b.Menu;
    }

    /// <summary>시간 표기 (시간만/시·분/시·분·초) + 표기 방식 + 시간만일 때 반올림.</summary>
    private static void TimeMenus(Builder b)
    {
        b.Choice("시간 표기", new[] { ("h", "시간만"), ("hm", "시·분"), ("hms", "시·분·초") },
            () => S.DurationFormat, v => Save(s => s.DurationFormat = v));
        b.Choice("표기 방식", StyleOptions, () => S.DurationStyle, v => Save(s => s.DurationStyle = v));
        var round = b.Choice("시간만: 남은 분은", RoundOptions, () => S.HourRound, v => Save(s => s.HourRound = v));
        b.OnOpen(() => round.IsEnabled = S.DurationFormat == "h");
    }

    internal static readonly (string, string)[] StyleOptions =
    {
        ("HM", "1H19M (대문자)"), ("hm", "1h 19m (소문자)"), ("ko", "1시간 19분 (한글)"), ("colon", "1:19 (콜론)"),
    };

    internal static readonly (string, string)[] RoundOptions =
    {
        ("floor", "버림 — 1시간 50분 → 1H"), ("round", "반올림 — 1시간 30분 → 2H"), ("ceil", "올림 — 1시간 1분 → 2H"), ("decimal", "소수 — 1시간 19분 → 1.3H"),
    };

    internal static readonly (string, string)[] DockOptions =
        { ("free", "따로 (떼어내기)"), ("above", "위젯 위"), ("below", "위젯 아래"), ("left", "위젯 왼쪽"), ("right", "위젯 오른쪽") };

    internal static readonly (int, string)[] SizeOptions =
        { (13, "작게 (13)"), (16, "조금 작게 (16)"), (22, "보통 (22)"), (28, "크게 (28)"), (36, "더 크게 (36)"), (48, "아주 크게 (48)") };

    /// <summary>버튼 막대 우클릭 메뉴.</summary>
    public static ContextMenu BuildForBar(ButtonBar bar)
    {
        var b = new Builder();
        b.Choice("방향", new[] { (false, "가로"), (true, "세로") }, () => S.BarVertical, v => Save(s => s.BarVertical = v));
        b.Pieces("bar");
        b.Check("버튼 (화면 끄기·메모·타이머 등)", () => S.ButtonsMode == "separate", v => Save(s => s.ButtonsMode = v ? "separate" : "tile"));
        b.Check("빠른 실행", () => S.LaunchMode == "separate", v => Save(s => s.LaunchMode = v ? "separate" : "tile"));
        var btns = new MenuItem { Header = "보이는 버튼" };
        b.Check("화면 끄기", () => S.TileBtnMonitor, v => Save(s => s.TileBtnMonitor = v), btns);
        b.Check("잠금+끄기", () => S.TileBtnLock, v => Save(s => s.TileBtnLock = v), btns);
        b.Check("메모", () => S.TileBtnMemo, v => Save(s => s.TileBtnMemo = v), btns);
        b.Check("할 일", () => S.TileBtnTodo, v => Save(s => s.TileBtnTodo = v), btns);
        b.Check("타이머", () => S.TileBtnTimer, v => Save(s => s.TileBtnTimer = v), btns);
        b.Check("오늘 조정", () => S.TileBtnAdjust, v => Save(s => s.TileBtnAdjust = v), btns);
        b.Menu.Items.Add(btns);
        b.Sep();
        b.Item("근무 타일로 되돌리기", () => Save(s => { s.ButtonsMode = "tile"; s.LaunchMode = "tile"; }));
        b.Item("위치 초기화", bar.ResetPosition);
        b.Item("설정…", () => App.ShowSettings("tile"));
        return b.Menu;
    }

    /// <summary>근무 타일 우클릭 메뉴: 접기 · 크기 · 붙는 위치 · 따로/붙이기 · 보이는 항목 · 버튼 · 닫기.</summary>
    public static ContextMenu BuildForTile(WorkTile t)
    {
        var b = new Builder();
        b.Check("접기 (퇴근까지 한 줄만)", () => S.TileCollapsed, v => Save(s => s.TileCollapsed = v));
        b.Choice("접었을 때", new[] { ("line", "퇴근까지 1H19M (한 줄)"), ("time", "남은 시간만 (1H19M)") },
            () => S.TileFoldStyle, v => Save(s => s.TileFoldStyle = v));
        b.Choice("접었을 때 글자 크기", SizeOptions, () => S.TileFoldSize, v => Save(s => s.TileFoldSize = v));
        b.Choice("퇴근까지 글자 크기 (펼쳤을 때)", SizeOptions, () => S.TileLeaveSize, v => Save(s => s.TileLeaveSize = v));
        b.Choice("크기", new[] { ("small", "작게"), ("medium", "보통"), ("large", "크게") },
            () => S.TileSize, v => Save(s => s.TileSize = v));
        b.Pieces("tile");

        var items = new MenuItem { Header = "보이는 항목" };
        b.Check("퇴근까지 (큰 글씨)", () => S.TileShowLeave, v => Save(s => s.TileShowLeave = v), items);
        b.Check("다음 휴게 (점심까지 등)", () => S.TileShowBreak, v => Save(s => s.TileShowBreak = v), items);
        b.Check("코어타임 (유연근무)", () => S.TileShowCore, v => Save(s => s.TileShowCore = v), items);
        b.Check("오늘 진행 막대", () => S.TileShowProgress, v => Save(s => s.TileShowProgress = v), items);
        b.Check("이번 주 근무", () => S.TileShowWeek, v => Save(s => s.TileShowWeek = v), items);
        b.Check("타이머 (돌아갈 때)", () => S.TileShowTimer, v => Save(s => s.TileShowTimer = v), items);
        b.Check("할 일", () => S.TileShowTodo, v => Save(s => s.TileShowTodo = v), items);
        b.Check("빠른 실행 버튼", () => S.TileShowLaunch, v => Save(s => s.TileShowLaunch = v), items);
        b.Menu.Items.Add(items);
        var btns = new MenuItem { Header = "버튼" };
        b.Check("화면 끄기", () => S.TileBtnMonitor, v => Save(s => s.TileBtnMonitor = v), btns);
        b.Check("잠금+끄기", () => S.TileBtnLock, v => Save(s => s.TileBtnLock = v), btns);
        b.Check("메모", () => S.TileBtnMemo, v => Save(s => s.TileBtnMemo = v), btns);
        b.Check("할 일", () => S.TileBtnTodo, v => Save(s => s.TileBtnTodo = v), btns);
        b.Check("타이머", () => S.TileBtnTimer, v => Save(s => s.TileBtnTimer = v), btns);
        b.Check("오늘 조정", () => S.TileBtnAdjust, v => Save(s => s.TileBtnAdjust = v), btns);
        b.Menu.Items.Add(btns);
        b.Choice("버튼 위치", new[] { ("tile", "타일 안"), ("separate", "따로 빼기 (버튼 막대)") },
            () => S.ButtonsMode, v => App.SetButtonsMode(v, false));
        b.Choice("빠른 실행 위치", new[] { ("tile", "타일 안"), ("separate", "따로 빼기 (버튼 막대)") },
            () => S.LaunchMode, v => Save(s => s.LaunchMode = v));
        b.Sep();
        TimeMenus(b);
        b.Item("오늘 근무 조정 (반차·조퇴)…", App.ShowTodayAdjust);
        b.Item("위치 초기화", t.ResetPosition);
        b.Item("근무 타일 닫기", App.CloseTile);
        b.Sep();
        b.Item("설정…", () => App.ShowSettings("tile"));
        return b.Menu;
    }
}
