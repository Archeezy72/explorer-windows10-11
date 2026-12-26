using System.Text.Json;
using Microsoft.Win32;

namespace ExplorerPanel;

public sealed class Settings
{
    // Переменная окружения — чтобы проверять панель, не трогая настоящие настройки.
    private static readonly string FilePath = Environment.GetEnvironmentVariable("EXPLORER_PANEL_SETTINGS") ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExplorerPanel", "settings.json");
    public static string IconsPath => Path.Combine(Path.GetDirectoryName(FilePath)!, "desktop-icons.json");
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "ExplorerPanel";

    public bool OnLeft { get; set; }
    public string? Monitor { get; set; }
    public double Width { get; set; } = 280;
    /// <summary>0 — на всю высоту экрана.</summary>
    public double Height { get; set; }
    public bool ShowHidden { get; set; }
    public bool ShowFiles { get; set; } = true;
    public List<string> Favorites { get; set; } = [];
    /// <summary>Раскрытые папки в виде «корень|папка»: одна папка бывает видна под разными корнями.</summary>
    public List<string> ExpandedTree { get; set; } = [];
    public List<string> ExpandedFavorites { get; set; } = [];

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            s.Favorites ??= [];
            s.ExpandedTree ??= [];
            s.ExpandedFavorites ??= [];
            s.Width = Math.Clamp(s.Width, 160, 1200);
            return s;
        }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static bool AutoStart
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) != null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(RunName, false);
        }
    }

    public static bool LightTheme
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not 0;
        }
    }
}
