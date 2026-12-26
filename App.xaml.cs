using System.Windows;

namespace ExplorerPanel;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _show, _exit;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ExplorerPanel.Show");
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ExplorerPanel.Exit");
        _mutex = new Mutex(true, @"Local\ExplorerPanel", out bool first);
        bool wantExit = e.Args.Contains("--exit");

        // Второй запуск только показывает (или с --exit закрывает) уже работающую панель.
        if (!first || wantExit)
        {
            if (!first) (wantExit ? _exit : _show).Set();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        Listen(_show, window.ShowPanel);
        Listen(_exit, window.Close);
        window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        (MainWindow as MainWindow)?.PrepareForShutdown();
        base.OnSessionEnding(e);
    }

    private void Listen(EventWaitHandle handle, Action action) =>
        ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => Dispatcher.BeginInvoke(action), null, -1, false);
}
