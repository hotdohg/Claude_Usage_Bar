using System.Windows.Media;
using Microsoft.Win32;

namespace ClaudeUsageBar;

/// <summary>
/// 작업표시줄 테마(라이트/다크)에 맞춘 색. 시리즈 색은 검증된 범주형 팔레트 1·2번 슬롯
/// (파랑=5시간 세션, 주황=7일 주간), 경고/위험은 상태 전용 색 + 아이콘과 함께만 씀.
/// </summary>
public sealed class Theme
{
    public bool IsLight { get; }
    public Brush Surface { get; }
    public Brush Border { get; }
    public Brush TextPrimary { get; }
    public Brush TextSecondary { get; }
    public Brush Track { get; }
    public Brush Grid { get; }
    public Color Session { get; }
    public Color Weekly { get; }
    public Brush SessionBrush { get; }
    public Brush WeeklyBrush { get; }
    public Brush Warning { get; }
    public Brush Critical { get; }

    private Theme(bool light)
    {
        IsLight = light;
        Surface = B(light ? "#FFFFFF" : "#191919");
        Border = B(light ? "#DCDCDC" : "#383838");
        TextPrimary = B(light ? "#191919" : "#EFEFEF");
        TextSecondary = B(light ? "#666666" : "#9C9C9C");
        Track = B(light ? "#E2E2E2" : "#3A3A3A");
        Grid = B(light ? "#EBEBEB" : "#2C2C2C");
        Session = C(light ? "#257DE0" : "#338CED");
        Weekly = C(light ? "#F47230" : "#E76624");
        SessionBrush = Freeze(new SolidColorBrush(Session));
        WeeklyBrush = Freeze(new SolidColorBrush(Weekly));
        Warning = B(light ? "#B37400" : "#FBB315");
        Critical = B("#DC3C3D");
    }

    public static Theme Current() => new(TaskbarIsLight());

    /// <summary>작업표시줄은 "시스템" 테마(SystemUsesLightTheme)를 따름.</summary>
    public static bool TaskbarIsLight()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
    }

    public Brush StatusFor(double pct) => pct >= 95 ? Critical : Warning;

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Brush B(string hex) => Freeze(new SolidColorBrush(C(hex)));
    private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }
}

public static class Fmt
{
    /// <summary>위젯용 짧은 남은 시간: 38m / 2h14m / 3d4h</summary>
    public static string Short(DateTimeOffset? at)
    {
        if (at is null) return "";
        var d = at.Value - DateTimeOffset.Now;
        if (d <= TimeSpan.Zero) return "곧";
        if (d.TotalHours < 1) return $"{(int)Math.Ceiling(d.TotalMinutes)}m";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h{d.Minutes:00}m";
        return $"{(int)d.TotalDays}d{d.Hours}h";
    }

    /// <summary>상세창용: "16:20 (2시간 14분 후)" / "12/18(목) 09:00 (2일 19시간 후)"</summary>
    public static string Long(DateTimeOffset? at)
    {
        if (at is null) return "알 수 없음";
        var local = at.Value.ToLocalTime();
        var d = at.Value - DateTimeOffset.Now;
        string when = local.Date == DateTime.Today
            ? local.ToString("HH:mm")
            : local.ToString("M/d(ddd) HH:mm", new System.Globalization.CultureInfo("ko-KR"));
        string left = d <= TimeSpan.Zero ? "곧"
            : d.TotalHours < 1 ? $"{(int)Math.Ceiling(d.TotalMinutes)}분 후"
            : d.TotalHours < 24 ? $"{(int)d.TotalHours}시간 {d.Minutes}분 후"
            : $"{(int)d.TotalDays}일 {d.Hours}시간 후";
        return $"{when} ({left})";
    }

    public static string Pct(double? v) => v is null ? "--" : $"{Math.Round(v.Value):0}%";

    public static string FriendlyKey(string key) => key switch
    {
        "seven_day_opus" => "주간 Opus",
        "seven_day_sonnet" => "주간 Sonnet",
        "seven_day_oauth_apps" => "주간 OAuth 앱",
        _ => key
    };
}
