using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>
/// '항상 위' 위젯 뒤에 가려지지 않는 확인 창·입력 창.
/// 위젯들이 항상 위에 있어서, 주인 없는 MessageBox는 그 뒤로 숨을 수 있었음 → 보이지 않는 '항상 위' 창을 주인으로 씀.
/// </summary>
internal static class Dialogs
{
    private static Window TopOwner()
    {
        var wa = SystemParameters.WorkArea;
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, Topmost = true, ResizeMode = ResizeMode.NoResize,
            Width = 1, Height = 1, Left = wa.Left + wa.Width / 2, Top = wa.Top + wa.Height / 2,
        };
        w.Show();
        w.Activate();
        return w;
    }

    public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information)
    {
        var owner = TopOwner();
        try { return MessageBox.Show(owner, text, caption, buttons, icon); }
        finally { owner.Close(); }
    }

    /// <summary>한 줄 입력 (이름 바꾸기 등). 취소하면 null.</summary>
    public static string? Input(string title, string label, string initial)
    {
        var t = Theme.Current();
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false, FontFamily = UiFont.Family,
        };
        var p = new StackPanel { Margin = new Thickness(16), Width = 320 };
        p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
        var box = new TextBox { Text = initial, Padding = new Thickness(4, 3, 4, 3) };
        p.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "확인", Padding = new Thickness(14, 3, 14, 3), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", Padding = new Thickness(14, 3, 14, 3), IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        p.Children.Add(buttons);
        w.Content = p;
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); Keyboard.Focus(box); };
        return w.ShowDialog() == true ? box.Text.Trim() : null;
    }
}
