using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClaudeUsageBar;

/// <summary>
/// 빠른 실행: 폴더·파일·프로그램·웹 주소 열기와 아이콘.
/// 화면을 그릴 때는 디스크·네트워크를 절대 건드리지 않음 — 네트워크 폴더(\\서버\...)가 끊겨 있으면
/// 있는지 확인하는 데만 수십 초가 걸려 위젯 전체가 멈췄음. 확인은 뒤에서(최대 3초) 하고 결과를 기억해 둠.
/// </summary>
public static class Launch
{
    private static readonly Regex ExtRx = new(@"^\.(?=[0-9]*[A-Za-z])[A-Za-z0-9]{1,8}$");   // 글자가 하나는 있어야 확장자 ("v1.2" 폴더는 폴더)
    private static readonly Dictionary<string, (bool? exists, DateTime at)> Status = new();
    private static readonly HashSet<string> Checking = new();
    private static readonly Dictionary<string, ImageSource?> IconCache = new();
    private static readonly HashSet<string> IconPending = new();
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    private static System.Windows.Threading.DispatcherTimer? _watch;

    /// <summary>1분마다 경로를 뒤에서 다시 확인 (네트워크가 돌아오면 ⚠가 저절로 사라지게).</summary>
    public static void StartWatch()
    {
        if (_watch is not null) return;
        _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _watch.Tick += (_, _) =>
        {
            if (!Settings.Current.FeatLaunch) return;
            foreach (var l in Settings.Current.Launchers.Where(l => !string.IsNullOrWhiteSpace(l.Target))) Exists(l);
        };
        _watch.Start();
    }

    public static bool IsUrl(string t) => t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>네트워크 경로(\\서버\공유 또는 네트워크 드라이브 문자).</summary>
    public static bool IsNetwork(string t)
    {
        if (t.StartsWith(@"\\")) return true;
        try { return t.Length >= 2 && t[1] == ':' && new DriveInfo(t[..1]).DriveType == DriveType.Network; }
        catch { return false; }
    }

    /// <summary>종류 — 경로 모양으로만 판단 (디스크를 건드리지 않음). "21. 2026년 진행 PJT" 같은 폴더 이름의 점은 확장자로 안 봄.</summary>
    public static string Kind(LaunchItem i)
    {
        var t = i.Target.Trim();
        if (IsUrl(t)) return "웹";
        var ext = Path.GetExtension(Path.GetFileName(t.TrimEnd('\\', '/')));
        if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)) return "프로그램";
        return ExtRx.IsMatch(ext) ? "파일" : "폴더";
    }

    /// <summary>
    /// 경로가 있는지: 기억해 둔 결과 (아직 모르면 null). 오래됐으면(네트워크 60초, 로컬 15초) 뒤에서 다시 확인하고,
    /// 결과가 바뀌면 위젯을 다시 그림. UI 스레드에서만 부름.
    /// </summary>
    public static bool? Exists(LaunchItem i)
    {
        var t = i.Target.Trim();
        if (IsUrl(t)) return true;
        Refresh(t);
        return Status.TryGetValue(t, out var s) ? s.exists : null;
    }

    private static void Refresh(string t)
    {
        if (Checking.Contains(t)) return;
        if (Status.TryGetValue(t, out var s) && DateTime.Now - s.at < TimeSpan.FromSeconds(IsNetwork(t) ? 60 : 15)) return;
        var ui = Application.Current?.Dispatcher;
        if (ui is null) return;
        Checking.Add(t);
        _ = CheckAsync(t).ContinueWith(task => ui.BeginInvoke(() =>
        {
            Checking.Remove(t);
            bool? r = task.Status == TaskStatus.RanToCompletion ? task.Result : false;
            bool changed = !Status.TryGetValue(t, out var old) || old.exists != r;
            Status[t] = (r, DateTime.Now);
            if (changed) Settings.RaiseChanged();   // ⚠ 표시 등 다시 그림
        }));
    }

    /// <summary>뒤에서 확인, 최대 3초. 그보다 오래 걸리면(서버 연결 안 됨) 없는 것으로 봄.</summary>
    private static async Task<bool> CheckAsync(string t)
    {
        var work = Task.Run(() => Directory.Exists(t) || File.Exists(t));
        var done = await Task.WhenAny(work, Task.Delay(CheckTimeout)).ConfigureAwait(false);
        return done == work && work.Result;
    }

    /// <summary>항목 열기. 경로를 뒤에서 확인하고(최대 3초) 없거나 서버에 연결이 안 되면 알림.</summary>
    public static async void Open(LaunchItem i)
    {
        var t = i.Target.Trim();
        var name = string.IsNullOrWhiteSpace(i.Name) ? DefaultName(t) : i.Name;
        try
        {
            if (!IsUrl(t))
            {
                bool ok = await CheckAsync(t);
                Status[t] = (ok, DateTime.Now);
                if (!ok)
                {
                    Toast.Show("열 수 없음",
                        IsNetwork(t) ? $"{name}: 서버에 연결할 수 없어요 — 회사 네트워크·VPN을 확인하세요\n{t}" : $"{name}: 경로를 찾을 수 없어요\n{t}", "warn");
                    Settings.RaiseChanged();
                    return;
                }
            }
            var psi = new ProcessStartInfo(t) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(i.Args)) psi.Arguments = i.Args;
            if (Kind(i) is "프로그램" or "파일") psi.WorkingDirectory = Path.GetDirectoryName(t) ?? "";
            Process.Start(psi);
        }
        catch (Exception e)
        {
            Toast.Show("열 수 없음", $"{name}: {e.Message}", "warn");
            AppLog.Error("빠른 실행 열기", e, $"{t}: {e.Message}");
        }
    }

    public static string DefaultName(string target)
    {
        if (IsUrl(target)) return Uri.TryCreate(target, UriKind.Absolute, out var u) ? u.Host : target;
        var name = Path.GetFileNameWithoutExtension(target.TrimEnd('\\', '/'));
        if (Kind(new LaunchItem { Target = target }) == "폴더") name = Path.GetFileName(target.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? target : name;
    }

    /// <summary>
    /// 탐색기에서 보이는 아이콘 (파일·프로그램만). 처음엔 null을 돌려주고 뒤에서 뽑아서, 다 되면 다시 그림.
    /// </summary>
    public static ImageSource? Icon(LaunchItem i)
    {
        var t = i.Target.Trim();
        if (IconCache.TryGetValue(t, out var cached)) return cached;
        if (Kind(i) is "웹" or "폴더") { IconCache[t] = null; return null; }   // 글자 아이콘으로
        var ui = Application.Current?.Dispatcher;
        if (ui is null || !IconPending.Add(t)) return null;
        _ = Task.Run(() => ExtractPixels(t)).ContinueWith(task => ui.BeginInvoke(() =>
        {
            IconPending.Remove(t);
            ImageSource? img = null;
            if (task.Status == TaskStatus.RanToCompletion && task.Result is { } px)
            {
                var bmp = BitmapSource.Create(px.w, px.h, 96, 96, PixelFormats.Bgra32, null, px.bytes, px.w * 4);
                bmp.Freeze();
                img = bmp;
            }
            IconCache[t] = img;
            if (img is not null) Settings.RaiseChanged();
        }));
        return null;
    }

    /// <summary>아이콘 픽셀 뽑기 (뒤에서). WPF 이미지는 UI 스레드에서 만듦.</summary>
    private static (int w, int h, byte[] bytes)? ExtractPixels(string t)
    {
        try
        {
            if (!File.Exists(t)) return null;
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(t);
            if (ico is null) return null;
            using var bmp = ico.ToBitmap();
            var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[data.Stride * data.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                if (data.Stride != bmp.Width * 4) return null;   // 드묾 — 글자 아이콘으로
                return (bmp.Width, bmp.Height, bytes);
            }
            finally { bmp.UnlockBits(data); }
        }
        catch { return null; }
    }

    /// <summary>글자 아이콘. 없다고 확인된 경로는 ⚠.</summary>
    public static string Glyph(LaunchItem i) => Exists(i) == false ? "⚠" : Kind(i) switch { "폴더" => "📁", "웹" => "🌐", _ => "📄" };
}
