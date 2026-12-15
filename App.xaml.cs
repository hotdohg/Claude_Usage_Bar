using System.Windows;

namespace ClaudeUsageBar;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        _single = new Mutex(true, @"Local\ClaudeUsageBar.Single", out bool first);
        if (!first) { Shutdown(); return; }   // 이미 실행 중
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) => { ex.Handled = true; };
        new TaskbarWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
