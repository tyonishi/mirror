using Microsoft.UI.Xaml;

namespace Mirror.Desktop;

public partial class App : Application
{
    private MainWindow? _window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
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
        _window.Activate();
    }
}