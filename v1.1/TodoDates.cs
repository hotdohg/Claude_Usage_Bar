using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeUsageBar;

/// <summary>
/// 할 일 마감일·반복 — 입력 끝에 붙은 말을 알아들음 (화면과 무관한 순수 계산, 테스트용으로 따로 둠).
/// 예) "주간보고 매주 월" → 매주 월요일 반복, 마감 다음 월요일 / "보고서 금요일까지" → 이번(다가오는) 금요일
///     "자료 정리 내일" / "견적 12/24" / "회의록 12월 24일" / "정산 매월 25일" / "일일 점검 평일"
/// "24일"처럼 날짜만 있으면 "까지"를 붙여야 알아들음 (보통 글자와 헷갈리지 않게).
/// </summary>
public static class TodoDates
{
    /// <summary>평일 반복에서 건너뛸 날 (공휴일·추가 휴무일). 앱이 시작할 때 연결.</summary>
    public static Func<DateTime, bool> IsHoliday = _ => false;

    private const string DayChars = "월화수목금토일";   // 월=0 … 일=6
    public static int Dow(DateTime d) => ((int)d.DayOfWeek + 6) % 7;
    public static string DayName(DateTime d) => DayChars[Dow(d)].ToString();

    public sealed record Parsed(string Text, DateTime? Due, string? Repeat);

    private const string Until = @"(?:\s*까지)?";
    private static readonly Regex RWeekdays = new(@"(?:^|\s)(?:매일\s*\(?평일\)?|평일마다|평일|주중)\s*$");
    private static readonly Regex RDaily = new(@"(?:^|\s)매일\s*$");
    private static readonly Regex RWeekly = new(@"(?:^|\s)매주\s*((?:[월화수목금토일](?:요일)?\s*[,·]?\s*)+)$");
    private static readonly Regex RMonthly = new(@"(?:^|\s)(?:매월|매달)\s*(\d{1,2})\s*일\s*$");
    private static readonly Regex DRel = new(@"(?:^|\s)(오늘|내일|모레)" + Until + @"\s*$");
    private static readonly Regex DNextWeek = new(@"(?:^|\s)다음\s*주\s*([월화수목금토일])(?:요일)?" + Until + @"\s*$");
    private static readonly Regex DDay = new(@"(?:^|\s)([월화수목금토일])요일" + Until + @"\s*$");
    private static readonly Regex DIso = new(@"(?:^|\s)(\d{4})[-./](\d{1,2})[-./](\d{1,2})" + Until + @"\s*$");
    private static readonly Regex DKor = new(@"(?:^|\s)(\d{1,2})\s*월\s*(\d{1,2})\s*일" + Until + @"\s*$");
    private static readonly Regex DSlash = new(@"(?:^|\s)(\d{1,2})/(\d{1,2})" + Until + @"\s*$");
    private static readonly Regex DDotUntil = new(@"(?:^|\s)(\d{1,2})\.(\d{1,2})\s*까지\s*$");
    private static readonly Regex DDayOfMonth = new(@"(?:^|\s)(\d{1,2})\s*일\s*까지\s*$");

    public static Parsed Parse(string input, DateTime today)
    {
        today = today.Date;
        var text = (input ?? "").Trim();
        DateTime? due = null;
        string? repeat = null;
        for (int guard = 0; guard < 3; guard++)
        {
            Match m;
            if (repeat is null && (m = RWeekdays.Match(text)).Success) { repeat = "weekdays"; text = Cut(text, m); continue; }
            if (repeat is null && (m = RDaily.Match(text)).Success) { repeat = "daily"; text = Cut(text, m); continue; }
            if (repeat is null && (m = RWeekly.Match(text)).Success)
            {
                var days = m.Groups[1].Value.Replace("요일", "").Where(c => DayChars.Contains(c)).Select(c => DayChars.IndexOf(c)).Distinct().OrderBy(x => x).ToList();
                if (days.Count > 0) { repeat = "weekly:" + string.Join(",", days); text = Cut(text, m); continue; }
            }
            if (repeat is null && (m = RMonthly.Match(text)).Success)
            {
                int d = int.Parse(m.Groups[1].Value);
                if (d is >= 1 and <= 31) { repeat = "monthly:" + d; text = Cut(text, m); continue; }
            }
            if (due is null && (m = DRel.Match(text)).Success)
            {
                due = today.AddDays(m.Groups[1].Value switch { "오늘" => 0, "내일" => 1, _ => 2 });
                text = Cut(text, m); continue;
            }
            if (due is null && (m = DNextWeek.Match(text)).Success)
            {
                var monNext = today.AddDays(7 - Dow(today));   // 다음 주 월요일
                due = monNext.AddDays(DayChars.IndexOf(m.Groups[1].Value[0]));
                text = Cut(text, m); continue;
            }
            if (due is null && (m = DDay.Match(text)).Success)
            {
                int target = DayChars.IndexOf(m.Groups[1].Value[0]);
                due = today.AddDays((target - Dow(today) + 7) % 7);   // 오늘 포함 다가오는 그 요일
                text = Cut(text, m); continue;
            }
            if (due is null && (m = DIso.Match(text)).Success && TryDate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), out var iso))
            { due = iso; text = Cut(text, m); continue; }
            if (due is null && ((m = DKor.Match(text)).Success || (m = DSlash.Match(text)).Success || (m = DDotUntil.Match(text)).Success)
                && MonthDay(today, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) is { } md)
            { due = md; text = Cut(text, m); continue; }
            if (due is null && (m = DDayOfMonth.Match(text)).Success)
            {
                int d = int.Parse(m.Groups[1].Value);
                if (d is >= 1 and <= 31)
                {
                    var cand = ClampDay(today.Year, today.Month, d);
                    if (cand < today) { var nm = today.AddMonths(1); cand = ClampDay(nm.Year, nm.Month, d); }
                    due = cand; text = Cut(text, m); continue;
                }
            }
            break;
        }
        if (repeat is not null && due is null) due = Next(repeat, today);
        if (string.IsNullOrWhiteSpace(text)) text = (input ?? "").Trim();   // 날짜만 적었으면 글자는 그대로
        return new Parsed(text, due, repeat);
    }

    private static string Cut(string text, Match m) => text[..m.Index].TrimEnd();

    private static bool TryDate(int y, int mo, int d, out DateTime date)
    {
        date = default;
        if (mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) return false;
        date = new DateTime(y, mo, d);
        return true;
    }

    /// <summary>월/일만 있으면 올해, 이미 지났으면(30일 넘게) 내년.</summary>
    private static DateTime? MonthDay(DateTime today, int mo, int d)
    {
        if (!TryDate(today.Year, mo, d, out var dt)) return null;
        if (dt < today.AddDays(-30) && TryDate(today.Year + 1, mo, d, out var next)) return next;
        return dt;
    }

    private static DateTime ClampDay(int y, int mo, int d) => new(y, mo, Math.Min(d, DateTime.DaysInMonth(y, mo)));

    /// <summary>from(포함) 이후 반복 규칙에 맞는 첫 날.</summary>
    public static DateTime Next(string repeat, DateTime from)
    {
        from = from.Date;
        if (repeat == "daily") return from;
        if (repeat == "weekdays")
        {
            var d = from;
            for (int i = 0; i < 40 && (Dow(d) >= 5 || IsHoliday(d)); i++) d = d.AddDays(1);
            return d;
        }
        if (repeat.StartsWith("weekly:"))
        {
            var days = repeat[7..].Split(',').Select(x => int.TryParse(x, out var v) ? v : -1).Where(v => v is >= 0 and <= 6).ToHashSet();
            if (days.Count == 0) return from;
            var d = from;
            while (!days.Contains(Dow(d))) d = d.AddDays(1);
            return d;
        }
        if (repeat.StartsWith("monthly:") && int.TryParse(repeat[8..], out var md))
        {
            var cand = ClampDay(from.Year, from.Month, md);
            if (cand < from) { var nm = from.AddMonths(1); cand = ClampDay(nm.Year, nm.Month, md); }
            return cand;
        }
        return from;
    }

    /// <summary>반복 할 일을 끝냈을 때 다음 마감: 원래 마감과 오늘 중 늦은 날의 다음부터.</summary>
    public static DateTime AfterDone(string repeat, DateTime? due, DateTime today)
    {
        var basis = due is { } d && d.Date > today.Date ? d.Date : today.Date;
        return Next(repeat, basis.AddDays(1));
    }

    public static string? RepeatLabel(string? repeat)
    {
        if (string.IsNullOrEmpty(repeat)) return null;
        if (repeat == "daily") return "매일";
        if (repeat == "weekdays") return "평일";
        if (repeat.StartsWith("weekly:"))
            return "매주 " + string.Join("·", repeat[7..].Split(',').Select(x => int.TryParse(x, out var v) && v is >= 0 and <= 6 ? DayChars[v].ToString() : "").Where(x => x.Length > 0));
        if (repeat.StartsWith("monthly:")) return $"매월 {repeat[8..]}일";
        return null;
    }

    /// <summary>마감 표시: (글자, 단계) — 단계 2=지남, 1=오늘, 0=그 밖.</summary>
    public static (string text, int level)? Badge(DateTime? due, DateTime today)
    {
        if (due is not { } d) return null;
        int days = (d.Date - today.Date).Days;
        if (days < 0) return ($"지남 {-days}일", 2);
        if (days == 0) return ("오늘", 1);
        if (days == 1) return ("내일", 0);
        return ($"{d.ToString("M'/'d", CultureInfo.InvariantCulture)}({DayName(d)})", 0);
    }

    public static string? Key(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime? FromKey(string? s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
