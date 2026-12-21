namespace ClaudeUsageBar;

/// <summary>현재 세션 안에서 최근 사용 속도로 리셋 전 한도 도달 여부를 추정.</summary>
public static class Projection
{
    public sealed record Result(double ProjectedAtReset, DateTimeOffset? HitsLimitAt, double PerHour);

    public static Result? ForSession(IReadOnlyList<Sample> samples, DateTimeOffset? reset)
    {
        if (reset is null) return null;
        var now = DateTimeOffset.Now;
        if (reset <= now) return null;
        var windowStart = reset.Value - TimeSpan.FromHours(5);
        var lookback = now - TimeSpan.FromMinutes(60);

        var pts = samples.Where(s => s.H5 is not null && s.T >= windowStart && s.T >= lookback)
                         .Select(s => (t: s.T, v: s.H5!.Value)).ToList();
        if (pts.Count < 2 || (pts[^1].t - pts[0].t).TotalMinutes < 5) return null;

        double hours = (pts[^1].t - pts[0].t).TotalHours;
        double perHour = Math.Max(0, (pts[^1].v - pts[0].v) / hours);
        double last = pts[^1].v;
        double hoursLeft = (reset.Value - pts[^1].t).TotalHours;
        double atReset = Math.Min(100, last + perHour * hoursLeft);

        DateTimeOffset? hit = null;
        if (perHour > 0 && last < 100)
        {
            var eta = pts[^1].t + TimeSpan.FromHours((100 - last) / perHour);
            if (eta < reset) hit = eta;
        }
        return new Result(atReset, hit, perHour);
    }
}
