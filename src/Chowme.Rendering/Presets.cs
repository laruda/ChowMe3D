using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Chowme.Core;

namespace Chowme.Rendering;

internal static class PresetJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        WriteIndented = true
    };
}

/// <summary>Captures and applies full SceneSettings looks through public writable properties.</summary>
public static class SceneLookSnapshot
{
    private static bool Allowed(PropertyInfo p) =>
        p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
        && p.Name != nameof(SceneSettings.Environment)
        && !p.Name.StartsWith("OnionSkin", StringComparison.Ordinal)
        && !p.Name.StartsWith("Fly", StringComparison.Ordinal);

    public static Dictionary<string, JsonElement> Capture(SceneSettings settings)
    {
        var map = new Dictionary<string, JsonElement>();
        foreach (var p in typeof(SceneSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!Allowed(p)) continue;
            map[p.Name] = JsonSerializer.SerializeToElement(p.GetValue(settings), p.PropertyType, PresetJson.Options);
        }
        return map;
    }

    public static void Apply(SceneSettings settings, IReadOnlyDictionary<string, JsonElement> values)
    {
        foreach (var p in typeof(SceneSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!Allowed(p) || !values.TryGetValue(p.Name, out var el)) continue;
            try
            {
                var value = el.Deserialize(p.PropertyType, PresetJson.Options);
                if (value != null) p.SetValue(settings, value);
            }
            catch { /* skip incompatible entries from older versions */ }
        }
    }
}

/// <summary>Per-model MatCap settings saved next to the onion profiles.</summary>
public sealed class MatCapProfile
{
    public bool Enabled { get; set; }
    public string Preset { get; set; } = "neutral";
    public float Intensity { get; set; } = 1f;
    public float Hue { get; set; }
    public float RotationDeg { get; set; }
    public bool Multiply { get; set; }
    public float ShadowFade { get; set; }
    public Vector3 Color { get; set; } = Vector3.One;

    public static MatCapProfile Capture(SceneSettings s) => new()
    {
        Enabled = s.MatCapEnabled, Preset = s.MatCapPreset, Intensity = s.MatCapIntensity, Hue = s.MatCapHue,
        RotationDeg = s.MatCapRotationDeg, Multiply = s.MatCapMultiply, ShadowFade = s.MatCapShadowFade, Color = s.MatCapColor
    };

    public void ApplyTo(SceneSettings s)
    {
        s.MatCapEnabled = Enabled;
        s.MatCapPreset = Preset is "warm" or "metal" or "toon" ? Preset : "neutral";
        s.MatCapIntensity = Intensity;
        s.MatCapHue = Hue;
        s.MatCapRotationDeg = RotationDeg;
        s.MatCapMultiply = Multiply;
        s.MatCapShadowFade = ShadowFade;
        s.MatCapColor = Color;
    }
}

/// <summary>Stores and restores MatCap settings per model.</summary>
public static class MatCapProfileStore
{
    private static string DirectoryPath =>
        Path.Combine(ChowmePaths.AppDataRoot, "matcap-profiles");

    private static string ProfilePath(ModelScene scene)
    {
        string source = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
        string name = Path.GetFileNameWithoutExtension(source);
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        if (name.Length > 40) name = name[..40];
        byte[] hash = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(source.ToLowerInvariant()));
        string tag = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        return Path.Combine(DirectoryPath, $"{name}_{tag}.json");
    }

    public static void Save(ModelScene scene, MatCapProfile profile)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(ProfilePath(scene), JsonSerializer.Serialize(profile, PresetJson.Options));
        }
        catch { /* best effort */ }
    }

    public static MatCapProfile? Load(ModelScene scene)
    {
        try
        {
            string path = ProfilePath(scene);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<MatCapProfile>(File.ReadAllText(path), PresetJson.Options);
        }
        catch { return null; }
    }
}

public sealed class CameraState
{
    public Vector3 Target { get; set; }
    public float Distance { get; set; } = 5f;
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public float FieldOfViewDeg { get; set; } = 36f;
    public bool Orthographic { get; set; }
    public bool FlyMode { get; set; }
    public Vector3 FlyPosition { get; set; }
}

public static class ObjectClone
{
    public static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, PresetJson.Options), PresetJson.Options)!;
}
