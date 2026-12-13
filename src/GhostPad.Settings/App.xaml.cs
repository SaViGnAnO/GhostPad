using Microsoft.UI.Xaml;

namespace GhostPad.Settings;

public partial class App : Application
{
    private Window? _window;
    public App()
    {
        LogStage("App constructor");
        UnhandledException += (_, e) => LogFailure(e.Exception);
        try { InitializeComponent(); LogStage("Application resources loaded"); }
        catch (Exception ex) { LogFailure(ex); throw; }
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            LogStage("Creating main window");
            _window = new MainWindow();
            LogStage("Activating main window");
            _window.Activate();
        }
        catch (Exception ex) { LogFailure(ex); throw; }
    }
    internal static void LogStage(string stage)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GhostPad");
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, "settings-startup.log"), stage + "\n");
    }
    internal static void LogFailure(Exception exception)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GhostPad");
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, "settings-errors.log"), $"{DateTimeOffset.Now:O}\n{exception}\n");
    }
}
