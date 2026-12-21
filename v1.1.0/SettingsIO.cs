using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace ClaudeUsageBar;

/// <summary>
/// 설정 내보내기/가져오기 — 팀원에게 근무 규칙·빠른 실행을 나눠 주거나, PC를 바꿀 때 옮기기.
/// 이 PC에만 맞는 것(화면 위치·모니터·자동 실행·업데이트 기록)은 빼고 내보냄.
/// </summary>
internal static class SettingsIO
{
    // 묶음: 근무 / 빠른 실행 / 화면·기능 (나머지 전부)
    private static readonly HashSet<string> WorkKeys = new()
    {
        "WorkMode", "Week", "Breaks", "HolidayAutoOff", "CustomHolidays", "FlexEnabled", "FlexEarliest", "FlexLatest",
        "CoreStart", "CoreEnd", "WeeklyLimitHours", "AwayMinutes", "WorkStart", "WorkMinutes", "LunchStart", "LunchEnd", "FixedLeave",
    };
    private static readonly HashSet<string> LaunchKeys = new() { "Launchers", "LaunchShowNames", "LaunchMode" };
    private static readonly HashSet<string> MachineKeys = new()
    {
        "FloatDevice", "FloatX", "FloatY", "FloatWidth", "FloatHeight", "TileDevice", "TileX", "TileY",
        "BarDevice", "BarX", "BarY", "MemoLeft", "MemoTop", "MemoWidth", "MemoHeight", "Displays", "Offsets",
        "LastBriefingDate", "UpdateLastCheck", "UpdateSkip", "SavedBy", "SettingsRev", "Extra",
    };

    public static readonly (string key, string label, string note)[] Parts =
    {
        ("work", "근무 시간 · 휴게 · 휴무일", "요일별 출근·근무시간, 휴게시간, 유연근무·코어타임, 추가 휴무일, 주간 한도"),
        ("launch", "빠른 실행", "폴더·파일·프로그램·웹 주소 목록 (가져올 땐 없는 것만 더함)"),
        ("look", "화면·기능", "테마·글꼴·크기·표시 항목·시간 표기·알림·단축키·기능 켜고 끄기"),
    };

    private static string PartOf(string key) =>
        WorkKeys.Contains(key) ? "work" : LaunchKeys.Contains(key) ? "launch" : "look";

    private static IEnumerable<string> Keys() =>
        typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<JsonExtensionDataAttribute>() is null
                        && p.GetCustomAttribute<JsonIgnoreAttribute>() is null && !MachineKeys.Contains(p.Name))
            .Select(p => p.Name);

    // ───────── 내보내기 ─────────

    /// <param name="team">팀 배포 파일: 이름 "팀설정.json", 근무·빠른 실행만 골라 둠 (exe 옆에 두면 팀원이 처음 켤 때 자동으로 가져감).</param>
    public static void Export(Window owner, bool team = false)
    {
        var picked = PickParts(owner, team ? "팀 배포 파일 만들기" : "설정 내보내기",
            team ? "팀원에게 나눠 줄 묶음을 고르세요. 만든 \"팀설정.json\"을 exe와 같은 폴더(zip)에 넣어 주면, 팀원이 처음 켤 때 자동으로 들어가요."
                 : "파일로 내보낼 묶음을 고르세요. 화면 위치·모니터 같은 이 PC 전용 값은 빠져요.",
            team ? new HashSet<string> { "work", "launch" } : Parts.Select(p => p.key).ToHashSet(), "내보내기…");
        if (picked is null || picked.Count == 0) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = team ? "팀 배포 파일 만들기" : "설정 내보내기", Filter = "Claude Usage Bar 설정 (*.json)|*.json",
            FileName = team ? "팀설정.json" : $"ClaudeUsageBar-설정-{DateTime.Now:yyyyMMdd}.json",
        };
        if (dlg.ShowDialog(owner) != true) return;

        Settings.Flush();
        var all = JsonSerializer.SerializeToNode(Settings.Current)!.AsObject();
        var obj = new JsonObject();
        foreach (var k in Keys().Where(k => picked.Contains(PartOf(k)) && all.ContainsKey(k)))
            obj[k] = all[k]?.DeepClone();
        var doc = new JsonObject
        {
            ["app"] = "ClaudeUsageBar",
            ["version"] = SafeFile.AppVersion,
            ["exported"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            ["parts"] = new JsonArray(picked.Select(p => (JsonNode)p).ToArray()),
            ["settings"] = obj,
        };
        try
        {
            SafeFile.Write(dlg.FileName, doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Toast.Show("내보냈어요", Path.GetFileName(dlg.FileName), "good");
        }
        catch (Exception e)
        {
            AppLog.Error("설정 내보내기", e);
            MessageBox.Show(owner, "저장하지 못했어요: " + e.Message, "설정 내보내기", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ───────── 가져오기 ─────────

    /// <summary>가져왔으면 true (설정 창을 다시 열어야 함).</summary>
    public static bool Import(Window owner)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "설정 가져오기", Filter = "Claude Usage Bar 설정 (*.json)|*.json|모든 파일|*.*" };
        if (dlg.ShowDialog(owner) != true) return false;

        JsonObject src;
        try { src = Read(dlg.FileName); }   // 내보낸 파일이 아니라 settings.json을 그대로 골라도 받아 줌
        catch (Exception e)
        {
            MessageBox.Show(owner, "설정 파일을 읽지 못했어요: " + e.Message, "설정 가져오기", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var present = PartsIn(src);
        if (present.Count == 0)
        {
            MessageBox.Show(owner, "이 파일에는 가져올 설정이 없어요.", "설정 가져오기", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        var picked = PickParts(owner, "설정 가져오기",
            $"{Path.GetFileName(dlg.FileName)}에서 가져올 묶음을 고르세요. 고른 묶음은 지금 값이 바뀌어요 (빠른 실행·추가 휴무일은 없는 것만 더함).",
            present, "가져오기", only: present);
        if (picked is null || picked.Count == 0) return false;

        try
        {
            int changed = Apply(src, picked);
            AppLog.Info("설정 가져오기", $"{Path.GetFileName(dlg.FileName)}: {string.Join(", ", picked)} ({changed}개)");
            Toast.Show("가져왔어요", $"{string.Join(" · ", Parts.Where(p => picked.Contains(p.key)).Select(p => p.label))}", "good");
            return true;
        }
        catch (Exception e)
        {
            AppLog.Error("설정 가져오기", e);
            MessageBox.Show(owner, "가져오지 못했어요: " + e.Message, "설정 가져오기", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>파일 읽기: 내보낸 파일이면 "settings" 안을, settings.json을 그대로 골랐으면 전체를.</summary>
    public static JsonObject Read(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException("JSON이 아니에요");
        return root["settings"] as JsonObject ?? root;
    }

    /// <summary>파일에 들어 있는 묶음.</summary>
    public static HashSet<string> PartsIn(JsonObject src)
    {
        var keys = Keys().ToHashSet();
        return src.Select(kv => kv.Key).Where(keys.Contains).Select(PartOf).ToHashSet();
    }

    /// <summary>고른 묶음을 지금 설정에 넣고 저장. 바뀐 항목 수를 돌려줌.</summary>
    public static int Apply(JsonObject src, HashSet<string> picked)
    {
        var keys = Keys().ToHashSet();
        Settings.Flush();
        var cur = JsonSerializer.SerializeToNode(Settings.Current)!.AsObject();
        int changed = 0;
        foreach (var (k, v) in src.ToList())
        {
            if (!keys.Contains(k) || !picked.Contains(PartOf(k)) || v is null) continue;
            if (k is "Launchers" or "CustomHolidays") { changed += MergeList(cur, k, v); continue; }
            cur[k] = v.DeepClone();
            changed++;
        }
        var next = cur.Deserialize<Settings>() ?? throw new InvalidDataException();
        Settings.Replace(next);
        return changed;
    }

    /// <summary>빠른 실행(경로 기준)·추가 휴무일(날짜 기준)은 없는 것만 더함.</summary>
    private static int MergeList(JsonObject cur, string key, JsonNode incoming)
    {
        var list = cur[key] as JsonArray ?? new JsonArray();
        string Id(JsonNode? n) => key == "Launchers" ? (n?["Target"]?.GetValue<string>() ?? "").Trim().ToLowerInvariant()
                                                     : (n?["Date"]?.GetValue<string>() ?? "").Trim();
        var have = list.Select(Id).ToHashSet();
        int added = 0;
        if (incoming is JsonArray arr)
            foreach (var item in arr)
                if (item is not null && Id(item) is { Length: > 0 } id && have.Add(id)) { list.Add(item.DeepClone()); added++; }
        cur[key] = list;
        return added;
    }

    // ───────── 묶음 고르기 창 ─────────

    private static HashSet<string>? PickParts(Window owner, string title, string message, HashSet<string> initial, string okText, HashSet<string>? only = null)
    {
        var w = new Window
        {
            Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = owner.FontFamily,
        };
        var p = new StackPanel { Margin = new Thickness(18), MaxWidth = 440 };
        p.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var boxes = new List<(string key, CheckBox cb)>();
        foreach (var (key, label, note) in Parts)
        {
            if (only is not null && !only.Contains(key)) continue;
            var cb = new CheckBox { IsChecked = initial.Contains(key), Margin = new Thickness(0, 4, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = note, Opacity = 0.7, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            cb.Content = sp;
            boxes.Add((key, cb));
            p.Children.Add(cb);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = okText, Padding = new Thickness(14, 4, 14, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", Padding = new Thickness(14, 4, 14, 4), IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        p.Children.Add(buttons);
        w.Content = p;
        return w.ShowDialog() == true ? boxes.Where(b => b.cb.IsChecked == true).Select(b => b.key).ToHashSet() : null;
    }
}
