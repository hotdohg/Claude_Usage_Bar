using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClaudeUsageBar;

public sealed class TodoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime? DoneAt { get; set; }
    public string? Due { get; set; }        // 마감 yyyy-MM-dd (v1.1)
    public string? Repeat { get; set; }     // daily | weekdays | weekly:0,2 (월=0) | monthly:15 (v1.1)

    [System.Text.Json.Serialization.JsonIgnore] public DateTime? DueDate => TodoDates.FromKey(Due);
}

/// <summary>할 일 목록 (%APPDATA%\ClaudeUsageBar\todo.json). 완료 후 30일 지나면 정리.</summary>
public sealed class TodoStore
{
    public static TodoStore Instance { get; } = new();
    private static string FilePath => Path.Combine(AppPaths.Dir, "todo.json");
    public List<TodoItem> Items { get; private set; } = new();
    public event Action? Changed;

    private TodoStore()
    {
        try
        {
            if (File.Exists(FilePath)) Items = JsonSerializer.Deserialize<List<TodoItem>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e) { SafeFile.KeepBroken(FilePath); AppLog.Error("할 일 읽기", e); Items = new(); }
        Items.RemoveAll(i => i.Done && i.DoneAt is { } d && d < DateTime.Now.AddDays(-30));
    }

    public int Remaining => Items.Count(i => !i.Done);
    public IEnumerable<TodoItem> Open => Items.Where(i => !i.Done);

    /// <summary>급한 순: 지남 → 오늘 → 가까운 마감 → 마감 없음 (같으면 목록 순서).</summary>
    public List<TodoItem> Urgent(DateTime today) =>
        Open.Select((it, idx) => (it, idx))
            .OrderBy(x => x.it.DueDate is { } d ? (d.Date - today.Date).Days : int.MaxValue)
            .ThenBy(x => x.idx).Select(x => x.it).ToList();

    /// <summary>(지난 마감 수, 오늘 마감 수)</summary>
    public (int overdue, int today) DueCounts(DateTime today)
    {
        int o = 0, t = 0;
        foreach (var it in Open)
            if (it.DueDate is { } d) { if (d.Date < today.Date) o++; else if (d.Date == today.Date) t++; }
        return (o, t);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            SafeFile.Write(FilePath, JsonSerializer.Serialize(Items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) { AppLog.Error("할 일 저장", e); }
        Changed?.Invoke();
    }

    /// <summary>추가. 끝에 붙은 "내일", "금요일까지", "매주 월" 같은 말은 마감·반복으로.</summary>
    public void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var p = TodoDates.Parse(text, DateTime.Today);
        Items.Add(new TodoItem { Text = p.Text, Due = TodoDates.Key(p.Due), Repeat = p.Repeat });
        Save();
    }

    /// <summary>
    /// 완료 표시. 반복 할 일은 끝내면 다음 마감으로 넘어가고 목록에 남음 (돌려준 날짜 = 다음 마감).
    /// </summary>
    public DateTime? SetDone(TodoItem i, bool done)
    {
        if (done && !string.IsNullOrEmpty(i.Repeat))
        {
            var next = TodoDates.AfterDone(i.Repeat!, i.DueDate, DateTime.Today);
            i.Due = TodoDates.Key(next);
            i.Done = false;
            i.DoneAt = null;
            Save();
            return next;
        }
        i.Done = done;
        i.DoneAt = done ? DateTime.Now : null;
        Save();
        return null;
    }

    public void SetDue(TodoItem i, DateTime? due) { i.Due = TodoDates.Key(due); Save(); }

    public void SetRepeat(TodoItem i, string? repeat)
    {
        i.Repeat = string.IsNullOrEmpty(repeat) ? null : repeat;
        if (i.Repeat is not null && i.DueDate is null) i.Due = TodoDates.Key(TodoDates.Next(i.Repeat, DateTime.Today));
        Save();
    }
    public void Remove(TodoItem i) { Items.Remove(i); Save(); }
    public void ClearDone() { Items.RemoveAll(i => i.Done); Save(); }

    public void Move(TodoItem i, int delta)
    {
        int idx = Items.IndexOf(i), to = Math.Clamp(idx + delta, 0, Items.Count - 1);
        if (idx < 0 || to == idx) return;
        Items.RemoveAt(idx);
        Items.Insert(to, i);
        Save();
    }

    /// <summary>고치기. 고친 글 끝에 마감·반복 말을 붙이면 그것도 반영.</summary>
    public void Rename(TodoItem i, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == i.Text) return;
        var p = TodoDates.Parse(text, DateTime.Today);
        i.Text = p.Text;
        if (p.Due is not null) i.Due = TodoDates.Key(p.Due);
        if (p.Repeat is not null) i.Repeat = p.Repeat;
        Save();
    }
}

/// <summary>할 일 목록 화면 (메모 창의 "할 일" 탭). Enter로 추가, 체크로 완료, 더블클릭으로 고치기.</summary>
internal sealed class TodoView : UserControl
{
    private readonly TodoStore _store = TodoStore.Instance;
    private readonly TextBox _input = new() { Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _count = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _hideDone = new() { Content = "완료 숨기기", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private Theme _t = Theme.Current();

    public TodoView()
    {
        var hint = new TextBlock
        {
            Text = "할 일 입력 후 Enter — 예: 주간보고 매주 월 / 보고서 금요일까지", Foreground = Brushes.Gray, FontSize = 12,
            Margin = new Thickness(8, 5, 0, 0), IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var inputGrid = new Grid();
        inputGrid.Children.Add(_input);
        inputGrid.Children.Add(hint);
        // 입력하는 동안 알아들은 마감·반복을 바로 보여 줌
        var preview = new TextBlock { FontSize = 11, Margin = new Thickness(2, 3, 0, 0), Visibility = Visibility.Collapsed };
        _input.TextChanged += (_, _) =>
        {
            hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var p = TodoDates.Parse(_input.Text, DateTime.Today);
            var parts = new List<string>();
            if (p.Due is { } d) parts.Add($"마감 {d:M'/'d}({TodoDates.DayName(d)})");
            if (TodoDates.RepeatLabel(p.Repeat) is { } r) parts.Add(r + " 반복");
            preview.Text = parts.Count > 0 ? $"→ \"{p.Text}\" · {string.Join(" · ", parts)}" : "";
            preview.Foreground = _t.TextSecondary;
            preview.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        var top = new StackPanel();
        top.Children.Add(inputGrid);
        top.Children.Add(preview);
        _input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            _store.Add(_input.Text);
            _input.Text = "";
            e.Handled = true;
        };

        _hideDone.IsChecked = Settings.Current.TodoHideDone;
        _hideDone.Click += (_, _) => { Settings.Current.TodoHideDone = _hideDone.IsChecked == true; Settings.Current.Save(notify: false); Rebuild(); };
        var clear = new Button { Content = "완료 지우기", FontSize = 11, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0) };
        clear.Click += (_, _) => _store.ClearDone();
        var foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(_hideDone, Dock.Right);
        foot.Children.Add(clear);
        foot.Children.Add(_hideDone);
        foot.Children.Add(_count);

        var root = new DockPanel { Margin = new Thickness(10, 8, 10, 4) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(foot);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _store.Changed += Rebuild;
        Unloaded += (_, _) => _store.Changed -= Rebuild;
        Loaded += (_, _) => { _store.Changed -= Rebuild; _store.Changed += Rebuild; Rebuild(); };
        Rebuild();
    }

    public void FocusInput() => _input.Focus();

    private static Border Chip(string text, Brush color) => new()
    {
        BorderBrush = color, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
        Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(6, 1, 0, 1), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 10.5, Foreground = color },
    };

    /// <summary>할 일 우클릭: 마감·반복·고치기·삭제.</summary>
    private ContextMenu RowMenu(TodoItem it, Action edit)
    {
        var m = new ContextMenu();
        MenuItem Item(ItemsControl parent, string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => a();
            parent.Items.Add(mi);
            return mi;
        }
        var today = DateTime.Today;
        var due = new MenuItem { Header = "마감" };
        Item(due, "오늘", () => _store.SetDue(it, today));
        Item(due, "내일", () => _store.SetDue(it, today.AddDays(1)));
        Item(due, $"이번 주 금요일 ({TodoDates.Next("weekly:4", today):M'/'d})", () => _store.SetDue(it, TodoDates.Next("weekly:4", today)));
        Item(due, $"다음 주 월요일 ({TodoDates.Next("weekly:0", today.AddDays(1)):M'/'d})", () => _store.SetDue(it, TodoDates.Next("weekly:0", today.AddDays(1))));
        Item(due, "날짜 적기…", () =>
        {
            var v = Dialogs.Input("마감", "마감 날짜 (예: 12/24, 12월 24일, 금요일, 2027-01-08)", it.DueDate?.ToString("M'/'d") ?? "");
            if (v is null) return;
            var p = TodoDates.Parse("x " + v + (v.EndsWith("일") && !v.Contains('월') ? "까지" : ""), today);
            if (p.Due is { } d) _store.SetDue(it, d);
            else Dialogs.Show("날짜를 알아듣지 못했어요. 12/24 처럼 적어 주세요.", "마감", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        due.Items.Add(new Separator());
        Item(due, "마감 없음", () => _store.SetDue(it, null));
        m.Items.Add(due);

        var rep = new MenuItem { Header = "반복" };
        Item(rep, "안 함", () => _store.SetRepeat(it, null));
        Item(rep, "매일", () => _store.SetRepeat(it, "daily"));
        Item(rep, "평일 (공휴일 빼고)", () => _store.SetRepeat(it, "weekdays"));
        var baseDay = it.DueDate ?? today;
        Item(rep, $"매주 {TodoDates.DayName(baseDay)}요일", () => _store.SetRepeat(it, "weekly:" + TodoDates.Dow(baseDay)));
        Item(rep, $"매월 {baseDay.Day}일", () => _store.SetRepeat(it, "monthly:" + baseDay.Day));
        m.Items.Add(rep);
        m.Items.Add(new Separator());
        Item(m, "고치기", edit);
        Item(m, "삭제", () => _store.Remove(it));
        return m;
    }

    private void Rebuild()
    {
        _t = Theme.Current();
        _input.Background = _t.Surface;
        _input.Foreground = _t.TextPrimary;
        _input.CaretBrush = _t.TextPrimary;
        _count.Foreground = _t.TextSecondary;
        _hideDone.Foreground = _t.TextSecondary;
        _list.Children.Clear();
        var items = _store.Items.Where(i => !(_hideDone.IsChecked == true && i.Done)).OrderBy(i => i.Done).ToList();
        if (items.Count == 0)
            _list.Children.Add(new TextBlock { Text = "할 일 없음", Foreground = _t.TextSecondary, Margin = new Thickness(2, 4, 0, 0) });
        foreach (var it in items) _list.Children.Add(Row(it));
        var (over, today) = _store.DueCounts(DateTime.Today);
        _count.Text = $"남은 할 일 {_store.Remaining}개" + (over > 0 ? $" · 지남 {over}" : "") + (today > 0 ? $" · 오늘 {today}" : "");
    }

    private UIElement Row(TodoItem it)
    {
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var cb = new CheckBox { IsChecked = it.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        cb.Click += (_, _) =>
        {
            if (_store.SetDone(it, cb.IsChecked == true) is { } next)
                Toast.Show("반복 할 일", $"{it.Text} — 다음 마감 {next:M'/'d}({TodoDates.DayName(next)})", "good", () => { });
        };
        var text = new TextBlock
        {
            Text = it.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            Foreground = it.Done ? _t.TextSecondary : _t.TextPrimary,
            TextDecorations = it.Done ? TextDecorations.Strikethrough : null,
            ToolTip = "더블클릭: 고치기",
        };
        var edit = new TextBox { Text = it.Text, Visibility = Visibility.Collapsed, FontSize = 13 };
        text.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            text.Visibility = Visibility.Collapsed; edit.Visibility = Visibility.Visible; edit.Focus(); edit.SelectAll();
        };
        void Commit() { _store.Rename(it, edit.Text); text.Visibility = Visibility.Visible; edit.Visibility = Visibility.Collapsed; }

        edit.LostFocus += (_, _) => Commit();
        edit.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); else if (e.Key == Key.Escape) { edit.Text = it.Text; Commit(); } };

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0.0 };
        Button Tool(string c, string tip, Action a)
        {
            var b = new Button { Content = c, ToolTip = tip, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(2, 0, 0, 0), FontSize = 11, Focusable = false };
            b.Click += (_, _) => a();
            tools.Children.Add(b);
            return b;
        }
        Tool("▲", "위로", () => _store.Move(it, -1));
        Tool("▼", "아래로", () => _store.Move(it, 1));
        Tool("×", "삭제", () => _store.Remove(it));
        g.MouseEnter += (_, _) => tools.Opacity = 1;
        g.MouseLeave += (_, _) => tools.Opacity = 0;

        // 마감·반복 표시 (지남=빨강, 오늘=주황) — 글 안에 붙여서 긴 글도 줄바꿈되게
        if (!it.Done && TodoDates.Badge(it.DueDate, DateTime.Today) is { } bd)
            text.Inlines.Add(new System.Windows.Documents.InlineUIContainer(Chip(bd.text, bd.level switch { 2 => _t.Critical, 1 => _t.Warning, _ => _t.TextSecondary }))
                { BaselineAlignment = BaselineAlignment.Center });
        if (TodoDates.RepeatLabel(it.Repeat) is { } rl)
            text.Inlines.Add(new System.Windows.Documents.InlineUIContainer(Chip("↻ " + rl, _t.TextSecondary)) { BaselineAlignment = BaselineAlignment.Center });
        g.ContextMenu = RowMenu(it, () => { text.Visibility = Visibility.Collapsed; edit.Visibility = Visibility.Visible; edit.Focus(); edit.SelectAll(); });
        text.ToolTip = "더블클릭: 고치기 · 우클릭: 마감·반복";

        var mid = new Grid();
        mid.Children.Add(text);
        mid.Children.Add(edit);
        Grid.SetColumn(mid, 1);
        Grid.SetColumn(tools, 2);
        g.Children.Add(cb);
        g.Children.Add(mid);
        g.Children.Add(tools);
        return g;
    }
}
