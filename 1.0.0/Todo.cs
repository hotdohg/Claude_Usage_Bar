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

    public void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Items.Add(new TodoItem { Text = text.Trim() });
        Save();
    }

    public void SetDone(TodoItem i, bool done) { i.Done = done; i.DoneAt = done ? DateTime.Now : null; Save(); }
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

    public void Rename(TodoItem i, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == i.Text) return;
        i.Text = text.Trim();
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
        var hint = new TextBlock { Text = "할 일 입력 후 Enter", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(8, 5, 0, 0), IsHitTestVisible = false };
        var inputGrid = new Grid();
        inputGrid.Children.Add(_input);
        inputGrid.Children.Add(hint);
        _input.TextChanged += (_, _) => hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        DockPanel.SetDock(inputGrid, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(inputGrid);
        root.Children.Add(foot);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _store.Changed += Rebuild;
        Unloaded += (_, _) => _store.Changed -= Rebuild;
        Loaded += (_, _) => { _store.Changed -= Rebuild; _store.Changed += Rebuild; Rebuild(); };
        Rebuild();
    }

    public void FocusInput() => _input.Focus();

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
        _count.Text = $"남은 할 일 {_store.Remaining}개";
    }

    private UIElement Row(TodoItem it)
    {
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var cb = new CheckBox { IsChecked = it.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        cb.Click += (_, _) => _store.SetDone(it, cb.IsChecked == true);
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
