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
    public static string SettingsBackup => Path.Combine(Dir, "settings.backup.json");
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

    public void Clear()
    {
        _samples.Clear();
        try { File.Delete(AppPaths.History); } catch (IOException) { }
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

public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ClaudeUsageBar";

    private static string Me => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string;
        }
    }

    /// <summary>
    /// 자동 실행이 다른 폴더의 exe(옛 버전)를 가리키면 지금 exe로 고침. 바꿨으면 그 옛 경로를 돌려줌.
    /// (옛 버전이 부팅 때 떠서 새 설정을 지우던 문제)
    /// </summary>
    public static string? FixPath()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(Name) is not string cur) return null;
            if (string.Equals(cur.Trim().Trim('"'), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return null;
            k.SetValue(Name, Me);
            return cur.Trim().Trim('"');
        }
        catch { return null; }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(Name, Me);
        else k.DeleteValue(Name, false);
    }
}
