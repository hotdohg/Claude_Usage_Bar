using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ClaudeUsageBar;

public sealed record UsageWindow(string Key, double Utilization, DateTimeOffset? ResetsAt);

public sealed record UsageSnapshot(
    DateTimeOffset FetchedAt,
    UsageWindow? FiveHour,
    UsageWindow? SevenDay,
    IReadOnlyList<UsageWindow> Others);

public sealed class UsageException(string message, bool auth = false, bool rateLimited = false, bool needsLogin = false)
    : Exception(message)
{
    public bool IsAuth { get; } = auth;
    public bool IsRateLimited { get; } = rateLimited;
    /// <summary>claude.ai 웹 로그인이 필요함 (위젯 클릭 시 로그인 창).</summary>
    public bool NeedsLogin { get; } = needsLogin;
}

/// <summary>
/// Claude Code 로그인(OAuth) 토큰으로 사용량을 조회.
/// 엔드포인트는 Claude Code의 /usage가 쓰는 비공식 엔드포인트라 예고 없이 바뀔 수 있음.
/// 토큰은 읽기만 하고 어디에도 저장/전송하지 않음 (api.anthropic.com 외).
/// </summary>
public static class UsageClient
{
    private const string Endpoint = "https://api.anthropic.com/api/oauth/usage";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string CredentialsPath
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrWhiteSpace(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Path.Combine(dir, ".credentials.json");
        }
    }

    private static string ReadToken()
    {
        var path = CredentialsPath;
        if (!File.Exists(path))
            throw new UsageException("Claude Code 로그인 정보 없음 — 터미널에서 claude 실행 후 로그인하세요", auth: true);

        // Claude Code가 파일을 쓰는 중일 수 있으니 공유 모드로 읽음
        string json;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs))
            json = sr.ReadToEnd();

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) ||
            !oauth.TryGetProperty("accessToken", out var tok) || tok.GetString() is not { Length: > 0 } token)
            throw new UsageException("credentials.json에 claudeAiOauth 토큰이 없음 (API 키 로그인은 지원 안 함)", auth: true);

        if (oauth.TryGetProperty("expiresAt", out var exp) && exp.ValueKind == JsonValueKind.Number)
        {
            var expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(exp.GetInt64());
            if (expiresAt < DateTimeOffset.UtcNow)
                throw new UsageException("토큰 만료 — Claude Code를 한 번 실행하면 자동 갱신됩니다", auth: true);
        }
        return token;
    }

    public static async Task<UsageSnapshot> FetchAsync(CancellationToken ct = default)
    {
        var token = ReadToken();
        using var req = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        req.Headers.UserAgent.ParseAdd("ClaudeUsageBar/0.1");

        HttpResponseMessage res;
        try { res = await Http.SendAsync(req, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        { throw new UsageException("네트워크 오류 — 연결 또는 회사 프록시를 확인하세요"); }

        using (res)
        {
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new UsageException($"인증 거부({(int)res.StatusCode}) — Claude Code를 실행해 다시 로그인하세요", auth: true);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
                throw new UsageException("조회가 너무 잦음(429) — 잠시 후 다시 시도", rateLimited: true);
            if (!res.IsSuccessStatusCode)
                throw new UsageException($"서버 응답 {(int)res.StatusCode}");

            var body = await res.Content.ReadAsStringAsync(ct);
            return Parse(body);
        }
    }

    internal static UsageSnapshot Parse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        UsageWindow? five = null, seven = null;
        var others = new List<UsageWindow>();

        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Object) continue;
            if (!p.Value.TryGetProperty("utilization", out var u) || u.ValueKind != JsonValueKind.Number) continue;

            DateTimeOffset? reset = null;
            if (p.Value.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(r.GetString(), out var dt))
                reset = dt;

            var w = new UsageWindow(p.Name, u.GetDouble(), reset);   // 0~100 (%)
            switch (p.Name)
            {
                case "five_hour": five = w; break;
                case "seven_day": seven = w; break;
                default: others.Add(w); break;
            }
        }
        return new UsageSnapshot(DateTimeOffset.Now, five, seven, others);
    }
}
