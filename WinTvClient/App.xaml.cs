using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WinTvClient;

public partial class App : Application
{
    public static string DefaultPlaylist => "";   // no hardcoded path; user opens via dialog

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Catch any unhandled exception and show it instead of silently dying
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.ToString(), "Startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.ExceptionObject?.ToString() ?? "Unknown error", "Fatal error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        };

        // Add exe directory to PATH so mpv-2.dll is found (single-file publish: BaseDirectory
        // is a temp extraction dir, so we also add the actual exe's directory)
        var dirs = new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(Environment.ProcessPath) ?? ""
        };
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var d in dirs)
            if (!string.IsNullOrEmpty(d) && !path.Contains(d, StringComparison.OrdinalIgnoreCase))
                path = d + Path.PathSeparator + path;
        Environment.SetEnvironmentVariable("PATH", path);
    }
}
