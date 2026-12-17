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

        /// <summary>새로고침 · 브리핑 · Claude 열기</summary>
        public void Top()
        {
            Item("지금 새로고침", () => _ = UsageService.Instance.RefreshAsync());
            Item("오늘의 브리핑", App.ShowBriefing);
            var claude = Item("Claude 열기", App.OpenClaude);
            OnOpen(() => claude.InputGestureText = S.HotkeyOpenClaude);
            Sep();
            var work = new MenuItem { Header = "근무" };
            Item("오늘 근무 조정 (반차·조퇴)…", App.ShowTodayAdjust, parent: work);
            Item("빠른 메모", App.ShowMemo, parent: work);
            work.Items.Add(new Separator());
            Item("화면 끄기", App.MonitorsOff, parent: work);
            Item("잠금 + 화면 끄기", App.LockAndMonitorsOff, parent: work);
            Menu.Items.Add(work);
            Sep();
        }

        /// <summary>설정 · 시작 시 실행 · 종료</summary>
        public void Bottom()
        {
            Sep();
            Item("설정…", App.ShowSettings);
            Check("Windows 시작 시 실행", () => Startup.IsEnabled, Startup.Set);
            Item("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(AppPaths.Dir) { UseShellExecute = true }));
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
        b.Check("작업표시줄 위젯", () => S.TaskbarEnabled, v => Save(s => s.TaskbarEnabled = v));
        b.Check("떠 있는 위젯", () => S.FloatEnabled, v => Save(s => s.FloatEnabled = v));
        b.Check("위젯 숨기기", () => App.WidgetsHidden, _ => App.ToggleWidgetsHidden(), gesture: () => S.HotkeyToggle);
        b.Bottom();
        return b.Menu;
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
        b.Check("아래에 근무 타일 (퇴근·점심·주간 근무)", () => S.WorkTile, v => Save(s => s.WorkTile = v));
        b.Item("위치·크기 초기화", f.ResetPosition);
        b.Sep();
        b.Check("작업표시줄 위젯", () => S.TaskbarEnabled, v => Save(s => s.TaskbarEnabled = v));
        b.Item("떠 있는 위젯 닫기", () => Save(s => s.FloatEnabled = false));
        b.Check("위젯 숨기기", () => App.WidgetsHidden, _ => App.ToggleWidgetsHidden(), gesture: () => S.HotkeyToggle);
        b.Bottom();
        return b.Menu;
    }
}
