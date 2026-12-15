using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace ClaudeUsageBar;

public sealed record Sample(
    [property: JsonPropertyName("t")] DateTimeOffset T,
    [property: JsonPropertyName("h5")] double? H5,
    [property: JsonPropertyName("d7")] double? D7,
    [property: JsonPropertyName("r5")] DateTimeOffset? R5,
    [property: JsonPropertyName("r7")] DateTimeOffset? R7);

public static class AppPaths
{
    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeUsageBar");
    public static string History => Path.Combine(Dir, "history.jsonl");
    public static string Settings => Path.Combine(Dir, "settings.json");
}

/// <summary>엔드포인트는 현재 값만 주므로, 차트용 기록은 직접 쌓음 (최근 8일 보관).</summary>
public sealed class HistoryStore
{
    private static readonly TimeSpan Keep = TimeSpan.FromDays(8);
    private readonly List<Sample> _samples = new();
    public IReadOnlyList<Sample> Samples => _samples;

    public void Load()
    {
        Directory.CreateDirectory(AppPaths.Dir);
        if (!File.Exists(AppPaths.History)) return;
        var cutoff = DateTimeOffset.Now - Keep;
        foreach (var line in File.ReadLines(AppPaths.History))
        {
            try
            {
                var s = JsonSerializer.Deserialize<Sample>(line);
                if (s is not null && s.T >= cutoff) _samples.Add(s);
            }
            catch (JsonException) { /* 깨진 줄 무시 */ }
        }
        _samples.Sort((a, b) => a.T.CompareTo(b.T));
        // 오래된 줄 정리해서 다시 씀
        File.WriteAllLines(AppPaths.History, _samples.Select(s => JsonSerializer.Serialize(s)));
    }

    public void Add(Sample s)
    {
        _samples.Add(s);
        var cutoff = DateTimeOffset.Now - Keep;
        int old = _samples.FindIndex(x => x.T >= cutoff);
        if (old > 0) _samples.RemoveRange(0, old);
        try { File.AppendAllText(AppPaths.History, JsonSerializer.Serialize(s) + Environment.NewLine); }
        catch (IOException) { }
    }
}

public sealed class Settings
{
    /// <summary>작업표시줄 오른쪽 끝에서 위젯 오른쪽 끝까지 거리(물리 px). null이면 트레이 왼쪽에 자동 배치.</summary>
    public int? OffsetFromRight { get; set; }

    /// <summary>위젯이 놓인 모니터 (예: \\.\DISPLAY2). null이면 주 모니터.</summary>
    public string? MonitorDevice { get; set; }

    /// <summary>데이터 소스: "auto"(Claude Code 토큰 있으면 사용, 없으면 claude.ai 로그인) / "code" / "web"</summary>
    public string Source { get; set; } = "auto";

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.Settings)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(this));
        }
        catch { }
    }
}

public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ClaudeUsageBar";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string;
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, false);
    }
}
