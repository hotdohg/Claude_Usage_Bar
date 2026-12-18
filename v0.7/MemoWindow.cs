using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>빠른 메모: 쓰는 즉시 자동 저장 (%APPDATA%\ClaudeUsageBar\memo.txt). 위치·크기 기억.</summary>
internal sealed class MemoWindow : Window
{
    private readonly TabControl _tabs = new() { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    private readonly TabItem _memoTab = new() { Header = "메모" };
    private readonly TabItem _todoTab = new() { Header = "할 일" };
    private TodoView? _todo;
    private static string FilePath => Path.Combine(AppPaths.Dir, "memo.txt");
    private readonly TextBox _box = new()
    {
        AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0),
        Padding = new Thickness(10, 8, 10, 8), FontSize = 13,
    };
    private readonly TextBlock _status = new() { FontSize = 10, Margin = new Thickness(10, 2, 10, 6) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public MemoWindow()
    {
        Title = "메모 · 할 일";
        var s = Settings.Current;
        Width = s.MemoWidth; Height = s.MemoHeight;
        if (s.MemoLeft is { } l && s.MemoTop is { } t && OnScreen(l, t)) { Left = l; Top = t; WindowStartupLocation = WindowStartupLocation.Manual; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = s.MemoTopmost;
        ShowInTaskbar = true;
        MinWidth = 220; MinHeight = 160;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic");

        var t2 = Theme.Current();
        Background = t2.Surface;
        _box.Background = t2.Surface;
        _box.Foreground = t2.TextPrimary;
        _box.CaretBrush = t2.TextPrimary;
        _status.Foreground = t2.TextSecondary;

        var pin = new CheckBox { Content = "항상 위", IsChecked = Topmost, Foreground = t2.TextSecondary, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        pin.Click += (_, _) => { Topmost = pin.IsChecked == true; s.MemoTopmost = Topmost; s.Save(notify: false); };
        var bottom = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(pin, Dock.Right);
        bottom.Children.Add(pin);
        bottom.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(_box);
        _memoTab.Content = root;
        var feat = Settings.Current;
        if (feat.FeatMemo) _tabs.Items.Add(_memoTab);
        if (feat.FeatTodo) { _todo = new TodoView(); _todoTab.Content = _todo; _tabs.Items.Add(_todoTab); }
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _tabs) return;
            s.MemoTab = _tabs.SelectedItem == _todoTab ? "todo" : "memo";
            s.Save(notify: false);
            Title = _tabs.Items.Count == 2 ? "메모 · 할 일" : _tabs.SelectedItem == _todoTab ? "할 일" : "빠른 메모";
        };
        Content = _tabs;
        SelectTab(s.MemoTab);

        try { if (File.Exists(FilePath)) _box.Text = File.ReadAllText(FilePath); } catch { }
        _box.CaretIndex = _box.Text.Length;
        _status.Text = "자동 저장";
        _box.TextChanged += (_, _) => { _status.Text = "저장 중…"; _saveTimer.Stop(); _saveTimer.Start(); };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveText(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { if (_tabs.SelectedItem == _todoTab) _todo?.FocusInput(); else _box.Focus(); };
        Closing += (_, _) =>
        {
            SaveText();
            s.MemoLeft = Left; s.MemoTop = Top; s.MemoWidth = ActualWidth; s.MemoHeight = ActualHeight;
            s.Save(notify: false);
        };
    }

    public void SelectTab(string tab)
    {
        _tabs.SelectedItem = tab == "todo" && _tabs.Items.Contains(_todoTab) ? _todoTab : _tabs.Items.Contains(_memoTab) ? _memoTab : _todoTab;
        if (_tabs.SelectedItem == _todoTab) _todo?.FocusInput(); else _box.Focus();
    }

    private static bool OnScreen(double l, double t) =>
        l >= SystemParameters.VirtualScreenLeft - 50 && t >= SystemParameters.VirtualScreenTop - 10 &&
        l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80 &&
        t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40;

    private void SaveText()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(FilePath, _box.Text);
            _status.Text = $"자동 저장됨 {DateTime.Now:HH:mm}";
        }
        catch (Exception e) { _status.Text = "⚠ 저장 실패: " + e.Message; }
    }
}
