using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClaudeUsageBar;

/// <summary>빠른 실행: 폴더·파일·프로그램·웹 주소 열기와 아이콘.</summary>
public static class Launch
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new();

    public static bool IsUrl(string t) => t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static string Kind(LaunchItem i) =>
        IsUrl(i.Target) ? "웹" : Directory.Exists(i.Target) ? "폴더" :
        i.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || i.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? "프로그램" :
        File.Exists(i.Target) ? "파일" : "없음";

    /// <summary>항목 열기. 경로가 없으면(네트워크 드라이브 끊김 등) 알림.</summary>
    public static void Open(LaunchItem i)
    {
        try
        {
            if (!IsUrl(i.Target) && !Directory.Exists(i.Target) && !File.Exists(i.Target))
            {
                Toast.Show("열 수 없음", $"{i.Name}: 경로를 찾을 수 없어요 — {i.Target}", "warn");
                return;
            }
            var psi = new ProcessStartInfo(i.Target) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(i.Args)) psi.Arguments = i.Args;
            if (File.Exists(i.Target)) psi.WorkingDirectory = Path.GetDirectoryName(i.Target) ?? "";
            Process.Start(psi);
        }
        catch (Exception e) { Toast.Show("열 수 없음", $"{i.Name}: {e.Message}", "warn"); }
    }

    public static string DefaultName(string target)
    {
        if (IsUrl(target)) return Uri.TryCreate(target, UriKind.Absolute, out var u) ? u.Host : target;
        var name = Path.GetFileNameWithoutExtension(target.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? target : name;
    }

    /// <summary>탐색기에서 보이는 아이콘 (16px). 없으면 null.</summary>
    public static ImageSource? Icon(LaunchItem i)
    {
        if (IconCache.TryGetValue(i.Target, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            if (File.Exists(i.Target))
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(i.Target);
                if (ico is not null)
                {
                    img = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                    img.Freeze();
                }
            }
        }
        catch { }
        IconCache[i.Target] = img;
        return img;
    }

    /// <summary>파일이 아니면 글자 아이콘.</summary>
    public static string Glyph(LaunchItem i) => Kind(i) switch { "폴더" => "📁", "웹" => "🌐", "없음" => "⚠", _ => "📄" };
}
