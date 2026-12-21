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
public sealed record BreakSpan(string Name, DateTime Start, DateTime End);

public sealed record DaySchedule(
    DateTime Start, DateTime Leave,
    IReadOnlyList<BreakSpan> Breaks,
    bool Workday,
    string? Label,          // 오늘 조정 이름 (오전 반차 등)
    string? Holiday,        // 공휴일·휴무일 이름
    bool Flex,              // 유연근무로 계산했는지
    DateTime? CoreStart, DateTime? CoreEnd)
{
    /// <summary>지금 이후 가장 가까운 휴게 (진행 중이면 그것).</summary>
    public BreakSpan? NextBreak(DateTime now) =>
        Breaks.Where(b => b.End > now && b.Start < Leave && b.End > Start).OrderBy(b => b.Start).FirstOrDefault();
}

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

    /// <summary>초까지 표시하면 1초마다, 아니면 30초마다 갱신.</summary>
    public void ApplyRefresh() =>
        _tick.Interval = TimeSpan.FromSeconds(Settings.Current.DurationFormat == "hms" ? 1 : 30);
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
        ApplyRefresh();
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
        catch (Exception e) { SafeFile.KeepBroken(FilePath); AppLog.Error("근무 기록 읽기", e); _days = new(); }
        // 1년 넘은 기록 정리
        var cutoff = Key(DateTime.Today.AddDays(-370));
        foreach (var k in _days.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) _days.Remove(k);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            SafeFile.Write(FilePath, JsonSerializer.Serialize(_days, new JsonSerializerOptions { WriteIndented = true }));
            _lastSave = DateTime.Now;
        }
        catch (Exception e) { AppLog.Error("근무 기록 저장", e); }
    }

    private bool _away;

    /// <summary>잠겼거나 자리 비움 중 (알림을 미루거나 알림 센터로 보낼 때).</summary>
    public bool IsAway => _locked || _away;

    /// <summary>
    /// 잠금이 아니면 오늘 "마지막 사용" 시각 갱신. 키보드·마우스 입력이 설정한 시간(기본 15분) 넘게 없으면 자리 비움으로 보고
    /// 마지막 입력 시각까지만 셈 — PC를 잠그지 않고 퇴근해도 그날 근무가 밤까지 늘어나지 않게.
    /// </summary>
    private void Track()
    {
        if (_locked) return;
        var now = DateTime.Now;
        var idle = Native.IdleTime();
        int awayMin = Settings.Current.AwayMinutes;
        _away = awayMin > 0 && idle > TimeSpan.FromMinutes(awayMin);
        var r = Day(now.Date);
        if (_away)
        {
            var lastInput = now - idle;
            if (lastInput.Date == now.Date)
            {
                r.FirstActive ??= lastInput;
                if (r.LastActive is null || r.LastActive < lastInput) r.LastActive = lastInput;
            }
        }
        else
        {
            r.FirstActive ??= now;
            r.LastActive = now;
        }
        if (now - _lastSave > TimeSpan.FromMinutes(5)) Save();
    }

    // ───────── 일정 계산 ─────────

    public static TimeSpan ParseTime(string? s, TimeSpan fallback) =>
        TimeSpan.TryParse(NormalizeTime(s) ?? s, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : fallback;

    /// <summary>출근 + 근무시간. 근무 중에 휴게시간이 끼면 그만큼 뒤로 (여러 개 순서대로).</summary>
    public static DateTime LeaveFrom(DateTime start, int minutes, IEnumerable<BreakSpan> breaks)
    {
        var t = start;
        double remaining = minutes;
        foreach (var br in breaks.OrderBy(b => b.Start))
        {
            if (br.End <= t) continue;                                   // 이미 지난 휴게
            if (br.Start >= t.AddMinutes(remaining)) break;              // 일 끝난 뒤 휴게
            if (br.Start > t) remaining -= (br.Start - t).TotalMinutes;  // 휴게 전까지 일함
            t = br.End;                                                  // 휴게 끝부터 다시
        }
        return t.AddMinutes(Math.Max(0, remaining));
    }

    /// <summary>v0.5와 같은 점심 하나짜리 계산 (오늘 조정 창 미리보기 등).</summary>
    public static DateTime LeaveFrom(DateTime start, int minutes, DateTime l1, DateTime l2) =>
        LeaveFrom(start, minutes, new[] { new BreakSpan("점심", l1, l2) });

    /// <summary>요일 규칙 (0=월 … 6=일).</summary>
    public static DayRule Rule(DateTime date)
    {
        var week = Settings.Current.Week;
        int i = ((int)date.DayOfWeek + 6) % 7;
        return week.Count == 7 ? week[i] : new DayRule { Workday = i < 5 };
    }

    public static List<BreakSpan> BreaksOn(DateTime date)
    {
        var d = date.Date;
        return (Settings.Current.Breaks ?? new())
            .Where(b => b.Enabled)
            .Select(b => new BreakSpan(string.IsNullOrWhiteSpace(b.Name) ? "휴게" : b.Name.Trim(),
                                       d + ParseTime(b.Start, TimeSpan.FromHours(12)), d + ParseTime(b.End, TimeSpan.FromHours(13))))
            .Where(b => b.End > b.Start)
            .OrderBy(b => b.Start).ToList();
    }

    public DaySchedule Schedule(DateTime date)
    {
        var s = Settings.Current;
        var d = date.Date;
        var r = Find(d);
        var rule = Rule(d);
        var breaks = BreaksOn(d);
        var holiday = Holidays.NameOf(d);
        int minutes = r?.MinutesOverride ?? rule.Minutes;

        // 출근: 오늘 조정 > 유연근무(오늘 PC 첫 사용, 가능 시간 안으로) > 요일 규칙
        bool flex = s.FlexEnabled && r?.StartOverride is null;
        DateTime start;
        DateTime? core1 = null, core2 = null;
        if (r?.StartOverride is { } so) start = d + ParseTime(so, TimeSpan.FromHours(9));
        else if (flex)
        {
            var earliest = d + ParseTime(s.FlexEarliest, TimeSpan.FromHours(7));
            var planned = d + ParseTime(rule.Start, TimeSpan.FromHours(9));
            start = r?.FirstActive is { } fa && fa.Date == d ? (fa < earliest ? earliest : fa) : planned;
            start = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute, 0);
            core1 = d + ParseTime(s.CoreStart, TimeSpan.FromHours(10));
            core2 = d + ParseTime(s.CoreEnd, TimeSpan.FromHours(16));
        }
        else start = d + ParseTime(rule.Start, TimeSpan.FromHours(9));

        DateTime leave;
        if (r?.LeaveOverride is { } lo) leave = d + ParseTime(lo, TimeSpan.FromHours(18));
        else if (s.WorkMode == "fixed" && !flex && r?.StartOverride is null && r?.MinutesOverride is null)
            leave = d + ParseTime(rule.Leave, TimeSpan.FromHours(18));
        else
        {
            leave = LeaveFrom(start, minutes, breaks);
            if (flex && core2 is { } ce && leave < ce) leave = ce;   // 코어타임 끝까지는 있어야 함
        }

        bool workday = r?.Workday ?? (holiday is null && rule.Workday);
        return new DaySchedule(start, leave, breaks, workday, r?.Label, holiday, flex, core1, core2);
    }

    // ───────── 표시 문자열 ─────────

    /// <summary>남은 시간 표기 — 설정의 표기(시간만/시·분/시·분·초)·방식(1H19M/1h 19m/1시간 19분/1:19)·시간만 반올림을 따름.</summary>
    public static string Dur(TimeSpan t)
    {
        var s = Settings.Current;
        return Dur(t, s.DurationFormat, s.DurationStyle, s.HourRound);
    }

    public static string Dur(TimeSpan t, string format) => Dur(t, format, "HM", "floor");

    /// <summary>
    /// format: h = 시간만 (1시간 안 남으면 분), hm = 시·분, hms = 시·분·초.
    /// style: HM = 1H19M · hm = 1h 19m · ko = 1시간 19분 · colon = 1:19 (시간만일 땐 1h).
    /// round (시간만): floor 1H19M→1H · round 1H30M→2H · ceil 1H01M→2H · decimal 1H19M→1.3H.
    /// 분·초는 올림 (30초 남으면 1M) — "퇴근까지 0M"이 먼저 뜨지 않게.
    /// </summary>
    public static string Dur(TimeSpan t, string format, string style, string round)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (format == "hms")
        {
            int sec = (int)Math.Ceiling(t.TotalSeconds - 1e-9);
            int h = sec / 3600, m = sec % 3600 / 60, x = sec % 60;
            return style switch
            {
                "colon" => $"{h}:{m:00}:{x:00}",
                "ko" => h > 0 ? $"{h}시간 {m}분 {x}초" : m > 0 ? $"{m}분 {x}초" : $"{x}초",
                "hm" => h > 0 ? $"{h}h {m:00}m {x:00}s" : m > 0 ? $"{m}m {x:00}s" : $"{x}s",
                _ => h > 0 ? $"{h}H{m:00}M{x:00}S" : m > 0 ? $"{m}M{x:00}S" : $"{x}S",
            };
        }
        int mins = (int)Math.Ceiling(t.TotalMinutes - 1e-9);
        if (format == "h")
        {
            if (mins < 60) return style switch { "ko" => $"{mins}분", "hm" or "colon" => $"{mins}m", _ => $"{mins}M" };
            string hv = round switch
            {
                "round" => ((int)Math.Round(mins / 60.0, MidpointRounding.AwayFromZero)).ToString(),
                "ceil" => ((mins + 59) / 60).ToString(),
                "decimal" => Math.Round(mins / 60.0, 1, MidpointRounding.AwayFromZero).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                _ => (mins / 60).ToString(),
            };
            return style switch { "ko" => $"{hv}시간", "hm" or "colon" => $"{hv}h", _ => $"{hv}H" };
        }
        int hh = mins / 60, mm = mins % 60;
        return style switch
        {
            "colon" => $"{hh}:{mm:00}",
            "ko" => hh > 0 ? (mm > 0 ? $"{hh}시간 {mm}분" : $"{hh}시간") : $"{mm}분",
            "hm" => hh > 0 ? $"{hh}h {mm:00}m" : $"{mm}m",
            _ => hh > 0 ? $"{hh}H{mm:00}M" : $"{mm}M",
        };
    }

    /// <summary>시간 수만 (주간 한도 "52H"). 표기 방식을 따름.</summary>
    public static string HoursUnit(int h) => Settings.Current.DurationStyle switch
    {
        "ko" => $"{h}시간", "hm" => $"{h}h", "colon" => $"{h}:00", _ => $"{h}H",
    };

    /// <summary>
    /// 시각 입력 정리: "0900"·"900"·"9"·"9.30"·"9시30" → "09:00"/"09:30".
    /// duration=true면 근무 시간 (예: "800" → "8:00", "8" → "8:00", "7.5"는 7:30). 틀리면 null.
    /// </summary>
    public static string? NormalizeTime(string? input, bool duration = false)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var v = input.Trim().Replace(" ", "").Replace("시간", ":").Replace("시", ":").Replace("분", "")
                     .Replace('h', ':').Replace('H', ':').Replace('m', ' ').Replace('M', ' ').Trim().TrimEnd(':');
        int h, m;
        if (duration && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dec)
            && v.Contains('.') && !v.Contains(':'))
        {
            h = (int)dec; m = (int)Math.Round((dec - h) * 60);
        }
        else
        {
            v = v.Replace('.', ':');
            if (v.Contains(':'))
            {
                var parts = v.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out h) || !int.TryParse(parts[1].Length == 0 ? "0" : parts[1], out m)) return null;
            }
            else
            {
                if (!v.All(char.IsDigit) || v.Length is 0 or > 4) return null;
                if (v.Length <= 2) { h = int.Parse(v); m = 0; }
                else { h = int.Parse(v[..^2]); m = int.Parse(v[^2..]); }
            }
        }
        if (m is < 0 or > 59 || h < 0) return null;
        if (duration) return h * 60 + m is > 0 and <= 24 * 60 ? $"{h}:{m:00}" : null;
        return h <= 23 ? $"{h:00}:{m:00}" : null;
    }

    /// <summary>근무 합계 (이번 주 38H30M). 시·분으로, 표기 방식을 따름.</summary>
    public static string Hours(TimeSpan t)
    {
        int m = (int)Math.Round(Math.Max(0, t.TotalMinutes));
        int h = m / 60; m %= 60;
        return Settings.Current.DurationStyle switch
        {
            "ko" => m > 0 ? $"{h}시간 {m}분" : $"{h}시간",
            "hm" => $"{h}h {m:00}m",
            "colon" => $"{h}:{m:00}",
            _ => $"{h}H{m:00}M",
        };
    }

    /// <summary>항목 하나의 한 줄 표시. 해당 없으면 null (예: 점심 지난 뒤 "점심까지").</summary>
    public string? Line(string item, DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var sc = Schedule(now);
        switch (item)
        {
            case "leave":
                if (!sc.Workday) return sc.Holiday is { } h ? $"휴무 · {h}" : "오늘 휴무";
                return now < sc.Leave ? $"퇴근까지 {Dur(sc.Leave - now)}" : $"퇴근 +{Dur(now - sc.Leave)}";
            case "lunch":   // = 다음 휴게 (이름 그대로: 점심까지 / 오후 휴식까지)
            case "break":
                if (!sc.Workday || sc.NextBreak(now) is not { } br) return null;
                return now < br.Start ? $"{br.Name}까지 {Dur(br.Start - now)}" : $"{br.Name} 끝까지 {Dur(br.End - now)}";
            case "core":
                if (sc.CoreStart is not { } c1 || sc.CoreEnd is not { } c2 || !sc.Workday) return null;
                return now < c1 ? $"코어타임까지 {Dur(c1 - now)}" : now < c2 ? $"코어 끝까지 {Dur(c2 - now)}" : null;
            case "week":
                return $"이번 주 {Hours(WeekTotal(now))}/{HoursUnit(Settings.Current.WeeklyLimitHours)}";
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
        else if (d == n.Date) end = _locked || _away ? (r.LastActive ?? n) : n;
        else end = r.LastActive ?? sc.Leave;
        return end > start ? (start, end) : null;
    }

    public TimeSpan Worked(DateTime date, DateTime? now = null)
    {
        if (Counted(date, now) is not { } c) return TimeSpan.Zero;
        var sc = Schedule(date);
        var rest = sc.Breaks.Aggregate(TimeSpan.Zero, (acc, b) => acc + Overlap(c.start, c.end, b.Start, b.End));
        return c.end - c.start - rest;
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
