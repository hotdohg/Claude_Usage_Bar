using System.Net.Http;
using System.Text.Json;

namespace ClaudeUsageBar;

/// <summary>status.claude.com 공개 상태 정보 (인증 불필요).</summary>
public sealed record ClaudeStatus(
    string Indicator,                       // none | minor | major | critical | maintenance
    string Description,                     // 예: "All Systems Operational"
    IReadOnlyList<(string Name, string Status)> Degraded,
    IReadOnlyList<string> Incidents,
    DateTimeOffset FetchedAt)
{
    public bool IsOk => Indicator == "none";

    public string Korean => Indicator switch
    {
        "none" => "정상 운영 중",
        "minor" => "일부 기능 저하",
        "major" => "부분 장애",
        "critical" => "주요 장애",
        "maintenance" => "점검 중",
        _ => Description,
    };

    public static string ComponentKorean(string status) => status switch
    {
        "degraded_performance" => "성능 저하",
        "partial_outage" => "부분 장애",
        "major_outage" => "주요 장애",
        "under_maintenance" => "점검 중",
        _ => status,
    };
}

public static class StatusClient
{
    private const string Url = "https://status.claude.com/api/v2/summary.json";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<ClaudeStatus?> FetchAsync()
    {
        try
        {
            var json = await Http.GetStringAsync(Url);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var st = root.GetProperty("status");
            var degraded = new List<(string, string)>();
            if (root.TryGetProperty("components", out var comps))
                foreach (var c in comps.EnumerateArray())
                {
                    var s = c.GetProperty("status").GetString() ?? "";
                    if (s != "operational" && !(c.TryGetProperty("group", out var g) && g.ValueKind == JsonValueKind.True))
                        degraded.Add((c.GetProperty("name").GetString() ?? "?", s));
                }
            var incidents = new List<string>();
            if (root.TryGetProperty("incidents", out var inc))
                foreach (var i in inc.EnumerateArray())
                    incidents.Add(i.GetProperty("name").GetString() ?? "");
            return new ClaudeStatus(st.GetProperty("indicator").GetString() ?? "none",
                st.GetProperty("description").GetString() ?? "", degraded, incidents, DateTimeOffset.Now);
        }
        catch { return null; }   // 상태 확인 실패는 조용히 무시
    }
}
