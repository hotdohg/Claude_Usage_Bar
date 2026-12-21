using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>
/// 빠른 실행 끌어다 놓기: 탐색기의 파일·폴더, 브라우저 주소창의 링크를 근무 타일·버튼 막대에 놓으면 바로 등록.
/// 버튼 우클릭: 열기·이름 바꾸기·순서·숨기기·삭제.
/// </summary>
internal static class LaunchDrop
{
    public static void Enable(Window w, Border card)
    {
        w.AllowDrop = true;
        Brush? normal = null;
        void Over(object? _, DragEventArgs e)
        {
            bool ok = Settings.Current.FeatLaunch && Targets(e.Data).Count > 0;
            e.Effects = ok ? DragDropEffects.Link : DragDropEffects.None;
            if (ok && normal is null) { normal = card.BorderBrush; card.BorderBrush = Theme.Current().SessionBrush; card.BorderThickness = new Thickness(2); }
            e.Handled = true;
        }
        void Leave()
        {
            if (normal is null) return;
            card.BorderBrush = normal;
            card.BorderThickness = new Thickness(1);
            normal = null;
        }
        w.DragEnter += Over;
        w.DragOver += Over;
        w.DragLeave += (_, _) => Leave();
        w.Drop += (_, e) =>
        {
            Leave();
            if (Settings.Current.FeatLaunch) Add(Targets(e.Data));
            e.Handled = true;
        };
    }

    /// <summary>놓인 것에서 경로·주소 뽑기 (.url 바로 가기는 안의 주소로).</summary>
    private static List<string> Targets(IDataObject d)
    {
        var list = new List<string>();
        try
        {
            if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] files)
                list.AddRange(files);
            else if (d.GetDataPresent("UniformResourceLocatorW") && d.GetData("UniformResourceLocatorW") is MemoryStream ms)
                list.Add(System.Text.Encoding.Unicode.GetString(ms.ToArray()).TrimEnd('\0'));
            else if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string t && Launch.IsUrl(t.Trim()))
                list.Add(t.Trim());
        }
        catch { }
        return list.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
    }

    private static void Add(List<string> targets)
    {
        var s = Settings.Current;
        var added = new List<string>();
        foreach (var raw in targets)
        {
            var path = raw.Trim();
            try
            {
                if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && !Launch.IsNetwork(path) && File.Exists(path)
                    && File.ReadLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) is { } line)
                    path = line[4..].Trim();
            }
            catch { }
            if (s.Launchers.Any(l => string.Equals(l.Target.Trim(), path, StringComparison.OrdinalIgnoreCase))) continue;
            var name = Launch.DefaultName(path);
            s.Launchers.Add(new LaunchItem { Name = name, Target = path, OnTile = true });
            added.Add(name);
        }
        if (added.Count == 0)
        {
            Toast.Show("이미 있어요", "빠른 실행에 이미 들어 있는 항목이에요.", "info", () => { });
            return;
        }
        s.TileShowLaunch = true;
        s.Save();
        Toast.Show("빠른 실행에 추가", string.Join(", ", added) + " — 버튼 우클릭으로 이름·순서를 바꿀 수 있어요.", "good", () => { });
    }

    /// <summary>빠른 실행 버튼 우클릭 메뉴.</summary>
    public static ContextMenu Menu(LaunchItem it)
    {
        var m = new ContextMenu();
        void Item(string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
        }
        var s = Settings.Current;
        string Name() => string.IsNullOrWhiteSpace(it.Name) ? Launch.DefaultName(it.Target) : it.Name;
        Item("열기", () => Launch.Open(it));
        Item("이름 바꾸기…", () =>
        {
            if (Dialogs.Input("이름 바꾸기", it.Target, Name()) is { Length: > 0 } v) { it.Name = v; Settings.Current.Save(); }
        });
        Item("◀ 앞으로", () => Move(it, -1));
        Item("뒤로 ▶", () => Move(it, 1));
        m.Items.Add(new Separator());
        Item("타일·막대에서 숨기기", () => { it.OnTile = false; Settings.Current.Save(); });
        Item("삭제…", () =>
        {
            if (Dialogs.Show($"'{Name()}'을(를) 빠른 실행에서 뺄까요?\n({it.Target})", "빠른 실행", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Settings.Current.Launchers.Remove(it);
                Settings.Current.Save();
            }
        });
        m.Items.Add(new Separator());
        Item("빠른 실행 설정…", () => App.ShowSettings("launch"));
        return m;
    }

    private static void Move(LaunchItem it, int delta)
    {
        var list = Settings.Current.Launchers;
        int i = list.IndexOf(it), j = Math.Clamp(i + delta, 0, list.Count - 1);
        if (i < 0 || i == j) return;
        list.RemoveAt(i);
        list.Insert(j, it);
        Settings.Current.Save();
    }
}
