using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClaudeUsageBar;

/// <summary>하루치 근무 기록. "오늘만 조정"과 PC 사용 시각(주간 합계용)을 함께 저장.</summary>
public sealed class DayRecord
{
    // 오늘만 조정 (반차·조퇴 등)
    public string? StartOverride { get; set; }     // "14:00"
    public int? MinutesOverride { get; set; }      // 근무 분 (점심 제외)
    public string? LeaveOverride { get; set; }     // 퇴근 시각 직접 지정
    public string? Label { get; set; }             // "오전 반차" 등 표시용
    public bool? Workday { get; set; }             // 주말 출근(true) / 평일 휴가(false)

    // 주간 합계용: PC를 실제로 쓴 시각 (잠금 중은 제외)
    public DateTime? FirstActive { get; set; }
    public DateTime? LastActive { get; set; }

    // 근무 기록 직접 수정
    public string? EditedStart { get; set; }
    public string? EditedEnd { get; set; }

    public bool HasAdjust => StartOverride is not null || MinutesOverride is not null || LeaveOverride is not null || Label is not null || Workday is not null;
}

/// <summary>하루 일정 계산 결과 (로컬 시각).</summary>
public sealed record DaySchedule(DateTime Start, DateTime Leave, DateTime LunchStart, DateTime LunchEnd, bool Workday, string? Label);

/// <summary>
/// 퇴근·점심 계산과 근무 기록.
/// 퇴근 = 출근 + 근무시간 (+ 점심이 끼면 점심시간) 또는 고정 퇴근 시각, 그날만 조정 가능.
/// 주간 합계 = 날마다 (퇴근 - 출근 - 점심) 합. 퇴근은 그날 PC를 마지막으로 쓴 시각(잠금 전), 직접 수정 가능.
/// </summary>
public sealed class WorkService
{
    public static WorkService Instance { get; } = new();
    private static string FilePath => Path.Combine(AppPaths.Dir, "worklog.json");

    private Dictionary<string, DayRecord> _days = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _locked;
    private DateTime _lastSave = DateTime.MinValue;

    /// <summary>표시값이 바뀔 수 있을 때 (30초마다, 조정·수정 시).</summary>
    public event Action? Changed;

    private WorkService()
    {
        Load();
        _tick.Tick += (_, _) => { Track(); Changed?.Invoke(); };
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            { Track(); _locked = true; Save(); }
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            { _locked = false; Track(); }
        };
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Suspend) { Track(); _locked = true; Save(); }
            else if (e.Mode == PowerModes.Resume) { _locked = false; Track(); }
        };
        SystemEvents.SessionEnding += (_, _) => { Track(); Save(); };
    }

    public void Start()
    {
        // 오늘 처음 실행: PC가 오늘 켜졌으면 부팅 시각부터 사용 중으로 봄
        var today = Day(DateTime.Today);
        if (today.FirstActive is null)
        {
            var boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            today.FirstActive = boot.Date == DateTime.Today ? boot : DateTime.Now;
        }
        Track();
        _tick.Start();
    }

    public void Stop() { Track(); Save(); }

    // ───────── 저장 ─────────

    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd");

    public DayRecord Day(DateTime date)
    {
        var k = Key(date);
        if (!_days.TryGetValue(k, out var r)) _days[k] = r = new DayRecord();
        return r;
    }

    private DayRecord? Find(DateTime date) => _days.TryGetValue(Key(date), out var r) ? r : null;

    private void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                _days = JsonSerializer.Deserialize<Dictionary<string, DayRecord>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { _days = new(); }
        // 1년 넘은 기록 정리
        var cutoff = Key(DateTime.Today.AddDays(-370));
        foreach (var k in _days.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) _days.Remove(k);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_days, new JsonSerializerOptions { WriteIndented = true }));
            _lastSave = DateTime.Now;
        }
        catch { }
    }

    /// <summary>잠금이 아니면 오늘 "마지막 사용" 시각 갱신.</summary>
    private void Track()
    {
        if (_locked) return;
        var now = DateTime.Now;
        var r = Day(now.Date);
        r.FirstActive ??= now;
        r.LastActive = now;
        if (now - _lastSave > TimeSpan.FromMinutes(5)) Save();
    }

    // ───────── 일정 계산 ─────────

    public static TimeSpan ParseTime(string? s, TimeSpan fallback) =>
        TimeSpan.TryParse(s, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : fallback;

    /// <summary>출근 + 근무시간, 점심이 끼면 점심시간만큼 뒤로.</summary>
    public static DateTime LeaveFrom(DateTime start, int minutes, DateTime l1, DateTime l2)
    {
        var end = start.AddMinutes(minutes);
        if (start < l2 && end > l1)
            end = start <= l1 ? end + (l2 - l1) : l2.AddMinutes(minutes);
        return end;
    }

    public DaySchedule Schedule(DateTime date)
    {
        var s = Settings.Current;
        var r = Find(date.Date);
        var d = date.Date;
        var l1 = d + ParseTime(s.LunchStart, TimeSpan.FromHours(12));
        var l2 = d + ParseTime(s.LunchEnd, TimeSpan.FromHours(13));
        if (l2 < l1) l2 = l1;
        var start = d + ParseTime(r?.StartOverride ?? s.WorkStart, TimeSpan.FromHours(9));
        int minutes = r?.MinutesOverride ?? s.WorkMinutes;

        DateTime leave;
        if (r?.LeaveOverride is { } lo) leave = d + ParseTime(lo, TimeSpan.FromHours(18));
        else if (s.WorkMode == "fixed" && r?.StartOverride is null && r?.MinutesOverride is null)
            leave = d + ParseTime(s.FixedLeave, TimeSpan.FromHours(18));
        else leave = LeaveFrom(start, minutes, l1, l2);

        bool workday = r?.Workday ?? d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        return new DaySchedule(start, leave, l1, l2, workday, r?.Label);
    }

    // ───────── 표시 문자열 ─────────

    /// <summary>1H19M / 19M (1분 미만은 1M로 올림).</summary>
    public static string Dur(TimeSpan t)
    {
        int m = (int)Math.Ceiling(Math.Max(0, t.TotalMinutes));
        return m >= 60 ? $"{m / 60}H{m % 60:00}M" : $"{m}M";
    }

    public static string Hours(TimeSpan t)
    {
        int m = (int)Math.Round(Math.Max(0, t.TotalMinutes));
        return $"{m / 60}H{m % 60:00}M";
    }

    /// <summary>항목 하나의 한 줄 표시. 해당 없으면 null (예: 점심 지난 뒤 "점심까지").</summary>
    public string? Line(string item, DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var sc = Schedule(now);
        switch (item)
        {
            case "leave":
                if (!sc.Workday) return "오늘 휴무";
                return now < sc.Leave ? $"퇴근까지 {Dur(sc.Leave - now)}" : $"퇴근 +{Dur(now - sc.Leave)}";
            case "lunch":
                if (!sc.Workday || sc.Leave <= sc.LunchStart || sc.Start >= sc.LunchEnd) return null;
                if (now < sc.LunchStart) return $"점심까지 {Dur(sc.LunchStart - now)}";
                if (now < sc.LunchEnd) return $"점심 끝까지 {Dur(sc.LunchEnd - now)}";
                return null;
            case "week":
                return $"이번 주 {Hours(WeekTotal(now))}/{Settings.Current.WeeklyLimitHours}H";
            default:
                return null;
        }
    }

    /// <summary>오늘 출근~퇴근 중 지난 비율 (0~1), 근무일 아니면 null.</summary>
    public double? DayProgress(DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var sc = Schedule(now);
        if (!sc.Workday || sc.Leave <= sc.Start) return null;
        return Math.Clamp((now - sc.Start).TotalMinutes / (sc.Leave - sc.Start).TotalMinutes, 0, 1);
    }

    // ───────── 근무 기록 / 주간 합계 ─────────

    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));   // 월요일

    /// <summary>그날 집계에 쓰는 출근·퇴근 (없으면 null = 근무 안 함).</summary>
    public (DateTime start, DateTime end)? Counted(DateTime date, DateTime? now = null)
    {
        var d = date.Date;
        var r = Find(d);
        if (r is null) return null;
        var n = now ?? DateTime.Now;
        var sc = Schedule(d);
        bool used = r.FirstActive is not null || r.EditedStart is not null || r.EditedEnd is not null;
        if (!used) return null;
        if (!sc.Workday && r.EditedStart is null && r.EditedEnd is null && r.Workday is null) return null;   // 주말에 잠깐 켠 건 제외

        var start = r.EditedStart is { } es ? d + ParseTime(es, sc.Start.TimeOfDay) : sc.Start;
        DateTime end;
        if (r.EditedEnd is { } ee) end = d + ParseTime(ee, sc.Leave.TimeOfDay);
        else if (d == n.Date) end = _locked ? (r.LastActive ?? n) : n;
        else end = r.LastActive ?? sc.Leave;
        return end > start ? (start, end) : null;
    }

    public TimeSpan Worked(DateTime date, DateTime? now = null)
    {
        if (Counted(date, now) is not { } c) return TimeSpan.Zero;
        var sc = Schedule(date);
        var lunch = Overlap(c.start, c.end, sc.LunchStart, sc.LunchEnd);
        return c.end - c.start - lunch;
    }

    private static TimeSpan Overlap(DateTime a, DateTime b, DateTime c, DateTime d)
    {
        var s = a > c ? a : c;
        var e = b < d ? b : d;
        return e > s ? e - s : TimeSpan.Zero;
    }

    public TimeSpan WeekTotal(DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var ws = WeekStart(now);
        var total = TimeSpan.Zero;
        for (var d = ws; d <= now.Date; d = d.AddDays(1)) total += Worked(d, now);
        return total;
    }

    // ───────── 오늘만 조정 / 기록 수정 ─────────

    public void SetToday(string? label, string? start, int? minutes, string? leave, bool? workday)
    {
        var r = Day(DateTime.Today);
        r.Label = label; r.StartOverride = start; r.MinutesOverride = minutes; r.LeaveOverride = leave; r.Workday = workday;
        Save();
        Changed?.Invoke();
    }

    public void ClearToday() => SetToday(null, null, null, null, null);

    public void EditDay(DateTime date, string? start, string? end)
    {
        var r = Day(date);
        r.EditedStart = string.IsNullOrWhiteSpace(start) ? null : start;
        r.EditedEnd = string.IsNullOrWhiteSpace(end) ? null : end;
        Save();
        Changed?.Invoke();
    }

    public DayRecord? Peek(DateTime date) => Find(date);
}
