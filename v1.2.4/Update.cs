using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>
/// 새 버전 확인·업데이트. GitHub 저장소(공개)의 latest.json을 읽어서 새 버전이 있으면 알려 주고,
/// 받으면 같은 폴더의 exe를 바꿔 끼운 뒤 다시 켬 → 버전마다 새 폴더를 만들 일이 없어서
/// 옛 exe가 자동 실행돼 설정을 지우던 문제가 생기지 않음.
/// </summary>
internal static class Update
{
    private const string Repo = "hotdohg/Claude_Usage_Bar";
    private const string ManifestUrl = $"https://raw.githubusercontent.com/{Repo}/main/latest.json";
    private const string RawBase = $"https://raw.githubusercontent.com/{Repo}/main/";
    public const string Page = $"https://github.com/{Repo}";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static DispatcherTimer? _timer;
    private static bool _checking, _applying;   // 확인 중 / 받는 중 (따로 둬야 "확인 → [예]"가 막히지 않음)

    /// <summary>찾은 새 버전 (없으면 null). 트레이·메뉴에 "업데이트" 표시용.</summary>
    public static Info? Available { get; private set; }
    public static event Action? Changed;

    public sealed record Info(string Version, string Zip, string Sha256, string Notes);

    static Update() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"ClaudeUsageBar/{SafeFile.AppVersion}");

    /// <summary>켜고 2분 뒤 한 번, 그 뒤로 하루에 한 번 (설정에서 끌 수 있음).</summary>
    public static void StartAuto()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            var s = Settings.Current;
            if (!s.UpdateCheck) return;
            if (s.UpdateLastCheck is { } last && DateTime.Now - last < TimeSpan.FromHours(23)) return;
            await CheckAsync(manual: false);
        };
        _timer.Start();
    }

    private static bool Newer(string v) =>
        Version.TryParse(v, out var nv) && Version.TryParse(SafeFile.AppVersion, out var cur) && nv > cur;

    /// <summary>새 버전 확인. manual이면 결과(최신임/실패)를 항상 알려 줌.</summary>
    public static async Task CheckAsync(bool manual)
    {
        if (_checking) return;
        _checking = true;
        Info? askNow = null;
        try
        {
            var json = await Http.GetStringAsync(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks);
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var info = new Info(
                r.GetProperty("version").GetString() ?? "0",
                r.GetProperty("zip").GetString() ?? "",
                r.TryGetProperty("sha256", out var h) ? h.GetString() ?? "" : "",
                r.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "");
            var s = Settings.Current;
            s.UpdateLastCheck = DateTime.Now;
            s.Save(notify: false);

            Available = Newer(info.Version) ? info : null;
            Changed?.Invoke();
            if (Available is null)
            {
                if (manual) Toast.Show("최신 버전이에요", $"지금 쓰는 v{SafeFile.AppVersion}이 가장 새 버전이에요.", "good");
                return;
            }
            if (manual) askNow = info;   // 확인이 다 끝난 뒤에 물어봄 (v1.0: 확인 중에 물어서 [예]가 무시됐음)
            else if (s.UpdateSkip != info.Version)
                Toast.Show($"새 버전 v{info.Version}", "눌러서 업데이트 — " + (string.IsNullOrWhiteSpace(info.Notes) ? "자세한 내용 보기" : info.Notes), "info", () => Ask(info), keep: true);
        }
        catch (Exception e)
        {
            AppLog.Info("업데이트 확인", e.Message);
            if (manual) Toast.Show("업데이트 확인 실패", "GitHub에 연결하지 못했어요. 네트워크(회사 프록시)를 확인하거나 저장소 페이지에서 직접 받아 주세요.", "warn",
                () => OpenPage());
        }
        finally { _checking = false; }
        if (askNow is not null) Ask(askNow);
    }

    public static void OpenPage() =>
        Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true });

    /// <summary>업데이트할지 물어봄: 예 = 지금 / 아니요 = 나중에 / 취소 = 이 버전 알리지 않기.</summary>
    public static void Ask(Info info)
    {
        var res = Dialogs.Show(
            $"Claude Usage Bar v{info.Version}이 나왔어요. (지금 v{SafeFile.AppVersion})\n\n" +
            (string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes + "\n\n") +
            "지금 업데이트할까요? 같은 폴더의 exe를 바꾸고 자동으로 다시 켜요. 설정·기록은 그대로예요.\n\n" +
            "[예] 지금 업데이트   [아니요] 나중에   [취소] 이 버전은 알리지 않기",
            "새 버전", MessageBoxButton.YesNoCancel, MessageBoxImage.Information);
        if (res == MessageBoxResult.Yes) _ = ApplyAsync(info);
        else if (res == MessageBoxResult.Cancel)
        {
            Settings.Current.UpdateSkip = info.Version;
            Settings.Current.Save(notify: false);
        }
    }

    /// <summary>받아서 exe 바꿔 끼우고 다시 켜기. 실패하면 원래 exe로 되돌림.</summary>
    public static async Task ApplyAsync(Info info)
    {
        if (_applying) return;
        if (ClaudeUsageBar.Startup.RunningFromTemp)
        {
            Dialogs.Show("압축 파일 안에서 바로 실행 중이라 업데이트할 수 없어요.\n설정 → 정보 → [설치하기]로 설치한 뒤 다시 시도해 주세요.",
                "업데이트", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var exe = Environment.ProcessPath!;
        var dir = Path.GetDirectoryName(exe)!;
        var fresh = Path.Combine(dir, "ClaudeUsageBar.new.exe");
        var old = Path.Combine(dir, "ClaudeUsageBar.old.exe");
        _applying = true;
        Toast.Show("업데이트 받는 중", $"v{info.Version} 내려받는 중이에요…", "info");
        try
        {
            // 1) zip 받기 → exe만 꺼내기
            var zipPath = Path.Combine(Path.GetTempPath(), $"ClaudeUsageBar-{info.Version}.zip");
            using (var resp = await Http.GetAsync(RawBase + info.Zip.TrimStart('/'), HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(zipPath);
                await resp.Content.CopyToAsync(fs);
            }
            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(zipPath);
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("ClaudeUsageBar.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException("zip 안에 ClaudeUsageBar.exe가 없어요");
                entry.ExtractToFile(fresh, overwrite: true);
            });
            try { File.Delete(zipPath); } catch { }

            // 2) 받은 파일이 맞는지 (SHA-256)
            if (!string.IsNullOrWhiteSpace(info.Sha256))
            {
                string got;
                await using (var f = File.OpenRead(fresh)) got = Convert.ToHexString(await SHA256.HashDataAsync(f));
                if (!got.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(fresh);
                    throw new InvalidDataException("받은 파일이 손상됐어요 (확인값 불일치). 잠시 후 다시 시도해 주세요.");
                }
            }

            // 3) 바꿔 끼우기: 실행 중인 exe는 지울 순 없어도 이름은 바꿀 수 있음
            Settings.Flush();
            File.Move(exe, old, overwrite: true);
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe, overwrite: true); throw; }   // 되돌림

            AppLog.Info("업데이트", $"v{SafeFile.AppVersion} → v{info.Version}");
            App.RestartForUpdate(exe, SafeFile.AppVersion);
        }
        catch (Exception e)
        {
            AppLog.Error("업데이트", e);
            try { if (File.Exists(fresh)) File.Delete(fresh); } catch { }
            var r = Dialogs.Show($"업데이트하지 못했어요: {e.Message}\n\n저장소 페이지에서 직접 받을까요?", "업데이트",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes) OpenPage();
        }
        finally { _applying = false; }
    }

    /// <summary>업데이트 뒤 남은 옛 exe 지우기 (다시 켤 때).</summary>
    public static void CleanupOld()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        if (string.IsNullOrEmpty(dir)) return;
        foreach (var name in new[] { "ClaudeUsageBar.old.exe", "ClaudeUsageBar.new.exe" })
        {
            var p = Path.Combine(dir, name);
            for (int i = 0; i < 10 && File.Exists(p); i++)
            {
                try { File.Delete(p); }
                catch { Thread.Sleep(300); }   // 옛 프로세스가 아직 내려가는 중
            }
        }
    }
}
