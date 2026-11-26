using System.IO;
using System.Windows;

namespace WinTvClient;

public partial class App : Application
{
    // Default playlist — sibling repo path used by the Python client
    public static readonly string DefaultPlaylist = Path.Combine(
        AppContext.BaseDirectory, "..", "linux-tv-client", "github", "iptv", "M3U8", "TV.m3u8");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Add app directory to PATH so mpv-2.dll is found
        var appDir = AppContext.BaseDirectory;
        var path   = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Contains(appDir, StringComparison.OrdinalIgnoreCase))
            Environment.SetEnvironmentVariable("PATH", appDir + Path.PathSeparator + path);
    }
}
