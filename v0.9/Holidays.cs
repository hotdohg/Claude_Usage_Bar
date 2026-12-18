namespace ClaudeUsageBar;

/// <summary>
/// 한국 공휴일 (관공서 공휴일 기준, 대체공휴일·선거일 포함). 인터넷 없이 쓰도록 표로 내장.
/// 2026·2027년만 들어 있음 — 그 뒤 해나 회사 휴무일은 설정 > 근무 > 추가 휴무일로 넣기.
/// </summary>
public static class Holidays
{
    private static readonly Dictionary<DateTime, string> Table = new()
    {
        // 2026
        [new(2026, 1, 1)] = "신정",
        [new(2026, 2, 16)] = "설날 연휴",
        [new(2026, 2, 17)] = "설날",
        [new(2026, 2, 18)] = "설날 연휴",
        [new(2026, 3, 1)] = "삼일절",
        [new(2026, 3, 2)] = "대체공휴일(삼일절)",
        [new(2026, 5, 1)] = "노동절",
        [new(2026, 5, 5)] = "어린이날",
        [new(2026, 5, 24)] = "부처님오신날",
        [new(2026, 5, 25)] = "대체공휴일(부처님오신날)",
        [new(2026, 6, 3)] = "지방선거일",
        [new(2026, 6, 6)] = "현충일",
        [new(2026, 7, 17)] = "제헌절",
        [new(2026, 8, 15)] = "광복절",
        [new(2026, 8, 17)] = "대체공휴일(광복절)",
        [new(2026, 9, 24)] = "추석 연휴",
        [new(2026, 9, 25)] = "추석",
        [new(2026, 9, 26)] = "추석 연휴",
        [new(2026, 10, 3)] = "개천절",
        [new(2026, 10, 5)] = "대체공휴일(개천절)",
        [new(2026, 10, 9)] = "한글날",
        [new(2026, 12, 25)] = "성탄절",
        // 2027
        [new(2027, 1, 1)] = "신정",
        [new(2027, 2, 6)] = "설날 연휴",
        [new(2027, 2, 7)] = "설날",
        [new(2027, 2, 8)] = "설날 연휴",
        [new(2027, 2, 9)] = "대체공휴일(설날)",
        [new(2027, 3, 1)] = "삼일절",
        [new(2027, 5, 1)] = "노동절",
        [new(2027, 5, 3)] = "대체공휴일(노동절)",
        [new(2027, 5, 5)] = "어린이날",
        [new(2027, 5, 13)] = "부처님오신날",
        [new(2027, 6, 6)] = "현충일",
        [new(2027, 7, 17)] = "제헌절",
        [new(2027, 7, 19)] = "대체공휴일(제헌절)",
        [new(2027, 8, 15)] = "광복절",
        [new(2027, 8, 16)] = "대체공휴일(광복절)",
        [new(2027, 9, 14)] = "추석 연휴",
        [new(2027, 9, 15)] = "추석",
        [new(2027, 9, 16)] = "추석 연휴",
        [new(2027, 10, 3)] = "개천절",
        [new(2027, 10, 4)] = "대체공휴일(개천절)",
        [new(2027, 10, 9)] = "한글날",
        [new(2027, 10, 11)] = "대체공휴일(한글날)",
        [new(2027, 12, 25)] = "성탄절",
        [new(2027, 12, 27)] = "대체공휴일(성탄절)",
    };

    public static int LastYear => Table.Keys.Max(d => d.Year);

    /// <summary>그날이 쉬는 날이면 이름 (내장 공휴일은 설정이 켜져 있을 때만, 추가 휴무일은 항상).</summary>
    public static string? NameOf(DateTime date)
    {
        var d = date.Date;
        var s = Settings.Current;
        var custom = s.CustomHolidays.FirstOrDefault(c => DateTime.TryParse(c.Date, out var cd) && cd.Date == d);
        if (custom is not null) return string.IsNullOrWhiteSpace(custom.Name) ? "휴무" : custom.Name;
        if (s.HolidayAutoOff && Table.TryGetValue(d, out var name)) return name;
        return null;
    }

    /// <summary>오늘부터 다가오는 쉬는 날 (평일만, 설정 화면용).</summary>
    public static IEnumerable<(DateTime date, string name)> Upcoming(int count)
    {
        var today = DateTime.Today;
        var all = new List<(DateTime, string)>();
        if (Settings.Current.HolidayAutoOff) all.AddRange(Table.Where(kv => kv.Key >= today).Select(kv => (kv.Key, kv.Value)));
        foreach (var c in Settings.Current.CustomHolidays)
            if (DateTime.TryParse(c.Date, out var cd) && cd.Date >= today) all.Add((cd.Date, c.Name));
        return all.Where(x => x.Item1.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                  .OrderBy(x => x.Item1).Take(count);
    }
}
