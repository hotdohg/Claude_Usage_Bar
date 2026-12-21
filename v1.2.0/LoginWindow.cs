using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeUsageBar;

/// <summary>claude.ai 로그인 창. 로그인이 끝나 채팅 화면으로 넘어가면 자동으로 닫힘.</summary>
internal sealed class LoginWindow : Window
{
    private readonly WebView2 _web = new();
    private readonly CoreWebView2Environment _env;
    public bool LoggedIn { get; private set; }

    public LoginWindow(CoreWebView2Environment env)
    {
        _env = env;
        Title = "Claude 사용량 위젯 — claude.ai 로그인 (한 번만)";
        Width = 480; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var hint = new TextBlock
        {
            Text = "Claude 데스크톱 앱과 같은 계정으로 로그인하세요. 로그인이 끝나면 창이 자동으로 닫힙니다.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 8, 12, 8),
        };
        var root = new DockPanel();
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        root.Children.Add(_web);
        Content = root;

        Loaded += async (_, _) =>
        {
            await _web.EnsureCoreWebView2Async(_env);
            _web.CoreWebView2.NavigationCompleted += OnNav;
            _web.CoreWebView2.Navigate("https://claude.ai/login");
        };
    }

    private void OnNav(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!Uri.TryCreate(_web.CoreWebView2.Source, UriKind.Absolute, out var u)) return;
        if (!u.Host.EndsWith("claude.ai", StringComparison.OrdinalIgnoreCase)) return;
        var path = u.AbsolutePath;
        bool inApp = path == "/" || path.StartsWith("/new") || path.StartsWith("/chat") ||
                     path.StartsWith("/recents") || path.StartsWith("/project");
        if (inApp)
        {
            LoggedIn = true;
            Close();
        }
    }
}
