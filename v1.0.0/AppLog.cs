using System.IO;

namespace ClaudeUsageBar;

/// <summary>
/// 오류 기록: %APPDATA%\ClaudeUsageBar\logs\errors.log (512KB 넘으면 errors.1.log로 넘김).
/// 같은 오류는 10분에 한 번만 적음. 설정 → 정보 → "기록 폴더 열기"로 볼 수 있음.
/// </summary>
internal static class AppLog
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, DateTime> Recent = new();
    private const long MaxBytes = 512 * 1024;

    public static string Dir => Path.Combine(AppPaths.Dir, "logs");
    public static string FilePath => Path.Combine(Dir, "errors.log");

    /// <summary>가장 최근 오류 한 줄 (정보 탭에 표시).</summary>
    public static string? LastError { get; private set; }

    public static void Error(string where, Exception? e, string? msg = null) => Write("오류", where, e, msg);
    public static void Info(string where, string msg) => Write("알림", where, null, msg);

    private static void Write(string level, string where, Exception? e, string? msg)
    {
        try
        {
            var text = msg ?? e?.Message ?? "";
            lock (Gate)
            {
                var key = $"{level}|{where}|{e?.GetType().Name}|{text}";
                var now = DateTime.Now;
                if (Recent.TryGetValue(key, out var t) && now - t < TimeSpan.FromMinutes(10)) return;
                Recent[key] = now;
                if (level == "오류") LastError = $"{now:MM-dd HH:mm} {where}: {text}";

                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > MaxBytes)
                    File.Move(FilePath, Path.Combine(Dir, "errors.1.log"), overwrite: true);
                var line = $"{now:yyyy-MM-dd HH:mm:ss} [{level}] v{SafeFile.AppVersion} {where}: {text}";
                if (e is not null) line += Environment.NewLine + "    " + e.ToString().Replace(Environment.NewLine, Environment.NewLine + "    ");
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch { /* 기록 실패는 무시 (기록 때문에 앱이 멈추면 안 됨) */ }
    }
}
