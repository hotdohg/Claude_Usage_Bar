using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ClaudeUsageBar;

/// <summary>
/// 설치하기: %LOCALAPPDATA%\Programs\ClaudeUsageBar 에 exe(와 팀설정.json)를 복사하고, 시작 메뉴 바로 가기와 자동 실행을 잡은 뒤
/// 거기서 다시 켬. 관리자 권한 필요 없음. 설정·기록(%APPDATA%\ClaudeUsageBar)은 그대로.
/// 팀원은 zip을 받아 exe를 한 번 누르고 [예]만 누르면 끝.
/// </summary>
internal static class Installer
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ClaudeUsageBar");
    public static string Exe => Path.Combine(Dir, "ClaudeUsageBar.exe");
    private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Claude Usage Bar.lnk");

    public static bool IsInstalled =>
        string.Equals(Path.GetDirectoryName(Environment.ProcessPath ?? ""), Dir, StringComparison.OrdinalIgnoreCase);

    /// <summary>처음 켰거나 zip 안에서 실행 중이면 설치를 권함 (이미 설치돼 있으면 안 물음).</summary>
    /// <returns>설치를 시작했으면 true (이 프로세스는 곧 꺼짐).</returns>
    public static bool OfferAtStartup()
    {
        if (IsInstalled) return false;
        bool fromTemp = ClaudeUsageBar.Startup.RunningFromTemp;
        if (!Settings.FirstRun && !fromTemp) return false;
        var why = fromTemp ? "지금 압축 파일 안에서 바로 실행 중이에요. 이대로면 나중에 지워져서 자동 실행·업데이트가 안 돼요.\n\n" : "";
        var r = Dialogs.Show(why +
            "Claude Usage Bar를 이 PC에 설치할까요?\n\n" +
            $"• 설치 위치: {Dir}\n• 시작 메뉴에 'Claude Usage Bar' 추가\n• Windows 시작 시 자동 실행\n• 새 버전이 나오면 알아서 업데이트\n\n" +
            "[예] 설치   [아니요] 설치하지 않고 지금 위치에서 실행",
            "Claude Usage Bar 설치", MessageBoxButton.YesNo, MessageBoxImage.Question);
        return r == MessageBoxResult.Yes && Install();
    }

    public static bool Install()
    {
        try
        {
            var src = Environment.ProcessPath!;
            var srcDir = Path.GetDirectoryName(src)!;
            Directory.CreateDirectory(Dir);
            Settings.Flush();
            File.Copy(src, Exe, overwrite: true);
            if (Team.FindFile() is { } team) File.Copy(team, Path.Combine(Dir, Path.GetFileName(team)), overwrite: true);
            foreach (var extra in new[] { "실행방법.txt", "README.md" })
                if (File.Exists(Path.Combine(srcDir, extra))) File.Copy(Path.Combine(srcDir, extra), Path.Combine(Dir, extra), overwrite: true);
            MakeShortcut();
            ClaudeUsageBar.Startup.SetPath(Exe);
            AppLog.Info("설치", $"{src} → {Exe}");
            // 처음 켠 PC면 설치된 쪽에서도 "처음"으로 보고 팀 설정을 바로 적용
            App.RestartWith(Exe, Settings.FirstRun ? "--installed --first" : "--installed");
            return true;
        }
        catch (Exception e)
        {
            AppLog.Error("설치", e);
            Dialogs.Show("설치하지 못했어요: " + e.Message, "Claude Usage Bar 설치", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private static void MakeShortcut()
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic lnk = shell.CreateShortcut(Shortcut);
            lnk.TargetPath = Exe;
            lnk.WorkingDirectory = Dir;
            lnk.Description = "Claude 사용량·근무 위젯";
            lnk.IconLocation = Exe + ",0";
            lnk.Save();
        }
        catch (Exception e) { AppLog.Error("시작 메뉴 바로 가기", e); }
    }

    /// <summary>제거: 시작 메뉴·자동 실행을 지우고, 끈 뒤 설치 폴더를 지움. 설정·기록은 고르면 같이 지움.</summary>
    public static void Uninstall()
    {
        if (!IsInstalled) return;
        var r = Dialogs.Show("Claude Usage Bar를 제거할까요?\n\n설정·기록(할 일·메모·근무 기록 포함)도 같이 지울까요?\n\n" +
                             "[예] 전부 지우기   [아니요] 프로그램만 지우고 설정·기록은 남기기   [취소] 그만두기",
            "Claude Usage Bar 제거", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (r == MessageBoxResult.Cancel) return;
        try
        {
            if (File.Exists(Shortcut)) File.Delete(Shortcut);
            ClaudeUsageBar.Startup.Set(false);
            Settings.Flush();
            var cmd = $"/c timeout /t 3 /nobreak >nul & rmdir /s /q \"{Dir}\"";
            if (r == MessageBoxResult.Yes) cmd += $" & rmdir /s /q \"{AppPaths.Dir}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            AppLog.Info("제거", r == MessageBoxResult.Yes ? "전부" : "프로그램만");
            Application.Current.Shutdown();
        }
        catch (Exception e)
        {
            AppLog.Error("제거", e);
            Dialogs.Show("제거하지 못했어요: " + e.Message, "Claude Usage Bar 제거", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
