namespace ClaudeUsageBar;

/// <summary>
/// 퇴근 알림(N분 전·퇴근 시각·초과 근무)과 아침 할 일 알림. 근무 시계(30초/1초마다)에 맞춰 확인.
/// 잠겼거나 자리를 비운 동안엔 퇴근 알림을 띄우지 않음 (돌아왔을 때 이미 지난 알림은 건너뜀).
/// </summary>
internal static class WorkAlerts
{
    private static string? _day;
    private static bool _pre, _at;
    private static DateTime _overNext;

    public static void Tick()
    {
        var s = Settings.Current;
        var now = DateTime.Now;
        var key = now.ToString("yyyy-MM-dd");
        if (_day != key) { _day = key; _pre = _at = false; _overNext = DateTime.MinValue; }
        var w = WorkService.Instance;
        if (w.IsAway) return;

        TodoMorning(s, now, key);
        if (!s.FeatWork) return;
        var sc = w.Schedule(now.Date);
        if (!sc.Workday) return;
        var leave = sc.Leave;

        if (s.LeaveAlertMinutes > 0 && !_pre && now >= leave.AddMinutes(-s.LeaveAlertMinutes) && now < leave)
        {
            _pre = true;
            Show($"퇴근 {Math.Max(1, (int)Math.Ceiling((leave - now).TotalMinutes))}분 전", $"{leave:HH:mm} 퇴근이에요." + TodoTail(), "info");
        }
        if (s.LeaveAlertAt && !_at && now >= leave && now < leave.AddMinutes(5))
        {
            _at = _pre = true;
            Show("퇴근 시간이에요", $"오늘 {WorkService.Hours(w.Worked(now.Date, now))} 근무했어요." + TodoTail(), "good");
        }
        if (s.OvertimeAlertMinutes > 0 && now >= leave.AddMinutes(s.OvertimeAlertMinutes) && now >= _overNext)
        {
            _overNext = now.AddMinutes(60);   // 그 뒤로 1시간마다
            _at = _pre = true;
            Show($"초과 근무 중 +{WorkService.Dur(now - leave)}", $"{leave:HH:mm} 퇴근 시간이 지났어요." + TodoTail(), "warn");
        }
    }

    /// <summary>아침(그날 처음 PC를 쓸 때) 오늘·지난 마감 할 일 알림, 하루 한 번.</summary>
    private static void TodoMorning(Settings s, DateTime now, string key)
    {
        if (!s.FeatTodo || !s.TodoMorningAlert || s.TodoAlertDay == key) return;
        var store = TodoStore.Instance;
        var (over, today) = store.DueCounts(now.Date);
        s.TodoAlertDay = key;
        s.Save(notify: false);
        if (over + today == 0) return;
        var names = store.Urgent(now.Date).Where(i => i.DueDate is { } d && d.Date <= now.Date).Take(3).Select(i => i.Text);
        Toast.Show($"오늘 할 일 {over + today}개", (over > 0 ? $"지남 {over} · " : "") + $"오늘 {today} — " + string.Join(", ", names), "info", App.ShowTodo, keep: true);
    }

    private static string TodoTail()
    {
        var s = Settings.Current;
        if (!s.FeatTodo) return "";
        var store = TodoStore.Instance;
        int n = store.Remaining;
        if (n == 0) return "";
        var (over, today) = store.DueCounts(DateTime.Today);
        return $"\n남은 할 일 {n}개" + (over + today > 0 ? $" (오늘·지난 마감 {over + today})" : "");
    }

    private static void Show(string title, string body, string kind) =>
        Toast.Show(title, body, kind, TodoStore.Instance.Remaining > 0 && Settings.Current.FeatTodo ? App.ShowTodo : () => { }, keep: true);
}
