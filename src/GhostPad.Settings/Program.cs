using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace GhostPad.Settings;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GhostPad");
        Directory.CreateDirectory(folder);
        var log = Path.Combine(folder, "settings-startup.log");
        File.AppendAllText(log, $"{DateTimeOffset.Now:O} Starting settings\n");
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                File.AppendAllText(log, "XAML application initialization\n");
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App();
            });
            File.AppendAllText(log, "Settings message loop ended\n");
        }
        catch (Exception ex)
        {
            File.AppendAllText(log, ex + "\n");
            throw;
        }
    }
}
