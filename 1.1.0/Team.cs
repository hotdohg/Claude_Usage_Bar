using System.IO;
using System.Security.Cryptography;

namespace ClaudeUsageBar;

/// <summary>
/// 팀 배포: exe와 같은 폴더의 "팀설정.json"(근무 규칙·빠른 실행·회사 휴무일 등)을 가져옴.
/// - 이 PC에서 처음 켤 때는 바로 적용
/// - 그 뒤 파일이 바뀌면(팀장이 새 파일을 나눠 주면) 알림 → 누르면 적용
/// 빠른 실행·추가 휴무일은 덮어쓰지 않고 없는 것만 더함.
/// </summary>
internal static class Team
{
    private static readonly string[] Names = { "팀설정.json", "team.json", "ClaudeUsageBar-팀설정.json" };

    public static string? FindFile()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        if (string.IsNullOrEmpty(dir)) return null;
        return Names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <param name="silent">처음 켠 PC면 묻지 않고 바로 적용.</param>
    public static void CheckAtStartup(bool silent)
    {
        try
        {
            var path = FindFile();
            if (path is null) return;
            var hash = Hash(path);
            var s = Settings.Current;
            if (s.TeamFileHash == hash) return;
            var src = SettingsIO.Read(path);
            var parts = SettingsIO.PartsIn(src);
            if (parts.Count == 0) return;
            var label = string.Join(" · ", SettingsIO.Parts.Where(p => parts.Contains(p.key)).Select(p => p.label));
            if (silent)
            {
                Apply(path, hash);
                Toast.Show("팀 설정을 가져왔어요", label + " — 설정에서 언제든 바꿀 수 있어요.", "good", () => { });
            }
            else
                Toast.Show("팀 설정 파일이 바뀌었어요", $"{label} — 눌러서 가져오기 (빠른 실행·휴무일은 없는 것만 더함)", "info", () =>
                {
                    if (Dialogs.Show($"{Path.GetFileName(path)}에서 가져올까요?\n\n{label}\n\n근무 시간 같은 값은 팀 설정으로 바뀌고, 빠른 실행·추가 휴무일은 없는 것만 더해요.",
                            "팀 설정", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes)
                        Apply(path, hash);
                    else { Settings.Current.TeamFileHash = hash; Settings.Current.Save(notify: false); }   // 이 파일은 다시 묻지 않음
                }, keep: true);
        }
        catch (Exception e) { AppLog.Error("팀 설정", e); }
    }

    private static void Apply(string path, string hash)
    {
        var src = SettingsIO.Read(path);
        int n = SettingsIO.Apply(src, SettingsIO.PartsIn(src));
        Settings.Current.TeamFileHash = hash;
        Settings.Current.Save();
        AppLog.Info("팀 설정", $"{path} 적용 ({n}개)");
    }
}
