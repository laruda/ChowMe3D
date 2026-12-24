using System.IO;
using System.Text.Json;

namespace Chowme.Services;

/// <summary>User preferences persisted in %APPDATA%\Chowme\settings.json.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "";
    public List<string> RecentFiles { get; set; } = new();
    public string LastDirectory { get; set; } = "";
    public double WindowWidth { get; set; } = 1320;
    public double WindowHeight { get; set; } = 860;
    public bool WindowMaximized { get; set; }
    public string LightPreset { get; set; } = "studio";
    public string EnginePreset { get; set; } = "none";
    public string EnvironmentPath { get; set; } = "";
    public bool ShowGrid { get; set; } = true;
    public bool Shadows { get; set; } = true;
    public bool InvertCamera { get; set; } = false;
    public bool ShowViewGizmo { get; set; } = true;
    public bool ShowRuler { get; set; } = true;
    public string RulerColor { get; set; } = "#FFFFFF";
    public string RulerStyle { get; set; } = "ticks";
    public string WireColor { get; set; } = "#FFFFFF";
    public double WireOpacity { get; set; } = 0.9;
    public bool DoubleSided { get; set; } = true;
    public int AnimationFpsCap { get; set; } = 60;
    public string Shading { get; set; } = "pbr";
    public bool RecentExpanded { get; set; } = true;
    public string MeasureUnit { get; set; } = "cm";
    public string Theme { get; set; } = "default";
    public string BackgroundImagePath { get; set; } = "";
    public bool SyncCamera { get; set; }
    public Dictionary<string, string> Shortcuts { get; set; } = new();

    private static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme");

    private static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static string DefaultScreenshotDirectory
    {
        get
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrWhiteSpace(pictures)) pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(pictures, "Chowme");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (loaded != null)
                {
                    loaded.RecentFiles ??= new();
                    loaded.Language ??= "";
                    loaded.LastDirectory ??= "";
                    loaded.LightPreset ??= "studio";
                    loaded.EnginePreset ??= "none";
                    if (loaded.EnginePreset != "unity" && loaded.EnginePreset != "unreal" && loaded.EnginePreset != "godot") loaded.EnginePreset = "none";
                    loaded.EnvironmentPath ??= "";
                    loaded.Shading ??= "pbr";
                    if (loaded.Shading != "toon" && loaded.Shading != "anime") loaded.Shading = "pbr";
                    loaded.RulerStyle ??= "ticks";
                    if (loaded.RulerStyle != "line" && loaded.RulerStyle != "dashed") loaded.RulerStyle = "ticks";
                    loaded.RulerColor ??= "#FFFFFF";
                    if (loaded.RulerColor.Length != 7 || loaded.RulerColor[0] != '#' ||
                        !int.TryParse(loaded.RulerColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.RulerColor = "#FFFFFF";
                    loaded.WireColor ??= "#FFFFFF";
                    if (loaded.WireColor.Length != 7 || loaded.WireColor[0] != '#' ||
                        !int.TryParse(loaded.WireColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.WireColor = "#FFFFFF";
                    loaded.WireOpacity = double.IsFinite(loaded.WireOpacity) ? Math.Clamp(loaded.WireOpacity, 0.0, 1.0) : 0.9;
                    loaded.AnimationFpsCap = Math.Clamp(loaded.AnimationFpsCap <= 0 ? 60 : loaded.AnimationFpsCap, 1, 240);
                    loaded.Theme = ThemeManager.Normalize(loaded.Theme);
                    loaded.BackgroundImagePath ??= "";
                    loaded.Shortcuts ??= new();
                    if (loaded.MeasureUnit != "cm" && loaded.MeasureUnit != "ft") loaded.MeasureUnit = "cm";
                    return loaded;
                }
            }
        }
        catch { /* corrupt or inaccessible settings: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch { /* preferences are best effort */ }
    }

    public void AddRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 8) RecentFiles.RemoveRange(8, RecentFiles.Count - 8);
    }

    public void RemoveRecent(string path) =>
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
}
