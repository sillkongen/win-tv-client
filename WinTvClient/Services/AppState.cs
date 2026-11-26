using System.IO;
using System.Text.Json;

namespace WinTvClient.Services;

public class AppState
{
    static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "tv-client", "state.json");

    public string? LastSource  { get; set; }
    public int     LastChannel { get; set; }
    public int     Volume      { get; set; } = 100;
    public bool    Muted       { get; set; }
    public double  Width       { get; set; } = 1100;
    public double  Height      { get; set; } = 680;
    public bool    HideDead    { get; set; } = true;

    public static AppState Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<AppState>(json) ?? new AppState();
            }
        }
        catch { }
        return new AppState();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
