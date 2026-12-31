using Microsoft.UI.Xaml;

namespace Mirror.Desktop;

public partial class App : Application
{
    private MainWindow? _window;
    private EventWaitHandle? _show;
    private RegisteredWaitHandle? _listener;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 同一ユーザー、同一ログオンセッションの先行プロセスだけが受信とログを所有する。
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        string name = $@"Local\Mirror.Desktop.Show.{identity.User!.Value}";
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name, out bool first);
        if (!first)
        {
            if (!Environment.GetCommandLineArgs().Contains("--login")) _show.Set();
            _show.Dispose();
            Exit();
            return;
        }
        // Log only protocol milestones and counters, never media or keys.
        try
        {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mirror");
            Directory.CreateDirectory(dir);
            Console.SetOut(TextWriter.Synchronized(new TimestampedLog(Path.Combine(dir,"receiver.log"))));
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
        _window=new MainWindow(Environment.GetCommandLineArgs().Contains("--preview"));
        var queue = _window.DispatcherQueue;
        _listener = ThreadPool.RegisterWaitForSingleObject(_show,
            (_, _) => queue.TryEnqueue(() => _window?.ShowExisting()), null, Timeout.Infinite, false);
        _window.Closed += (_, _) =>
        {
            _listener.Unregister(null);
            _show.Dispose();
            _window = null;
        };
        _window.Activate();
    }
}