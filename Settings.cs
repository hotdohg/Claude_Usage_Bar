using System.IO;
using System.Text.Json;

namespace ClaudeUsageBar;

/// <summary>모든 사용자 설정. 설정 창에서 바꾸면 즉시 저장되고 Changed 이벤트로 모든 위젯에 반영.</summary>
public sealed class Settings
{
    // ── 모니터 ──
    /// <summary>위젯을 띄울 모니터들(\\.\DISPLAY1 …). 비어 있으면 주 모니터 하나.</summary>
    public List<string> Displays { get; set; } = new();
    /// <summary>모니터별 위치: 작업표시줄 오른쪽 끝에서 위젯 오른쪽 끝까지(물리 px). 없으면 시계 왼쪽.</summary>
    public Dictionary<string, int> Offsets { get; set; } = new();
    public bool HideOnFullscreen { get; set; } = true;

    // ── 표시 / 테마 ──
    public string ThemeMode { get; set; } = "auto";        // auto(작업표시줄 따라감) | light | dark
    public string Background { get; set; } = "none";       // none | subtle(반투명 판) | solid
    public string Size { get; set; } = "normal";           // compact | normal | wide
    public string ValueMode { get; set; } = "used";        // used(사용%) | remaining(남은%)
    public bool ShowResetTime { get; set; } = true;
    public bool ShowWeeklyRow { get; set; } = true;
    public string SessionColor { get; set; } = "blue";     // blue | aqua | violet (검증된 팔레트 내에서만)

    // ── 그래프 ──
    public string MiniChart { get; set; } = "area";        // area | line | bars | none
    public string MiniSeries { get; set; } = "session";    // session(현재 5시간) | weekly(최근 7일)
    public string DetailRange { get; set; } = "Session";   // Session | Day | Week
    public bool ShowProjection { get; set; } = true;
    public bool ShowThresholdLine { get; set; } = true;

    // ── 경고 / 알림 ──
    public int WarnAt { get; set; } = 80;
    public int CriticalAt { get; set; } = 95;
    public bool NotifyThreshold { get; set; } = true;      // 경고/위험 선을 넘을 때 팝업
    public bool NotifyReset { get; set; } = true;          // 세션이 리셋됐을 때 (한도 근처까지 썼던 경우)
    public bool NotifyStatus { get; set; } = true;         // Claude 장애 발생/해소
    public int NotifySeconds { get; set; } = 8;

    // ── 브리핑 ──
    public bool BriefingEnabled { get; set; } = true;
    public string BriefingTime { get; set; } = "09:00";    // 매일 이 시각 이후 첫 실행/깨어날 때 한 번
    public DateTime? LastBriefingDate { get; set; }
    public bool BriefingIncludesStatus { get; set; } = true;

    // ── 데이터 ──
    public string Source { get; set; } = "auto";           // auto | web | code
    public int PollMinutes { get; set; } = 3;
    public bool CheckStatus { get; set; } = true;          // status.claude.com 확인

    // ─────────────────────────────────────────────

    public static Settings Current { get; private set; } = Load();
    public static event Action? Changed;

    private static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.Settings));
                if (s is not null) { s.Clamp(); return s; }
            }
        }
        catch { }
        return new Settings();
    }

    private void Clamp()
    {
        PollMinutes = Math.Clamp(PollMinutes, 1, 30);
        WarnAt = Math.Clamp(WarnAt, 10, 99);
        CriticalAt = Math.Clamp(CriticalAt, WarnAt + 1, 100);
        NotifySeconds = Math.Clamp(NotifySeconds, 3, 60);
        Displays ??= new();
        Offsets ??= new();
    }

    /// <summary>저장 + 모든 화면에 반영. 위치처럼 화면 갱신이 필요 없는 저장은 notify=false.</summary>
    public void Save(bool notify = true)
    {
        Clamp();
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
        if (notify) Changed?.Invoke();
    }

    public void ResetToDefaults()
    {
        var d = new Settings { Displays = Displays, Offsets = Offsets, LastBriefingDate = LastBriefingDate };
        Current = d;
        d.Save();
    }

    public double Shown(double used) => ValueMode == "remaining" ? 100 - used : used;
}
