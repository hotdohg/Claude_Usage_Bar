using System.IO;
using System.Reflection;

namespace ClaudeUsageBar;

/// <summary>
/// 끊기지 않는 저장: 임시 파일에 다 쓰고 디스크에 확실히 내린 뒤 한 번에 바꿔치기.
/// 저장 도중 PC가 꺼지거나 업데이트로 재시작돼도 파일이 비거나 반쯤 잘리지 않음.
/// </summary>
internal static class SafeFile
{
    public static string AppVersion { get; } =
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0";

    /// <summary>
    /// 백신 검사 등으로 파일을 잠깐 못 쓰면 조금 기다렸다 다시 (최대 4번). 그래도 안 되면 예외.
    /// </summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var w = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
                {
                    w.Write(text);
                    w.Flush();
                    fs.Flush(flushToDisk: true);
                }
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 4 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(80 * attempt);
            }
        }
    }

    /// <summary>깨진 파일은 지우지 않고 옆에 이름 바꿔 남겨 둠 (나중에 확인용).</summary>
    public static void KeepBroken(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Copy(path, Path.Combine(Path.GetDirectoryName(path)!,
                    $"{Path.GetFileNameWithoutExtension(path)}.broken-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}"), true);
        }
        catch { }
    }
}
