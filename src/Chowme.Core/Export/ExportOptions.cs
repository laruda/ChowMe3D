using System.Text.Json;

namespace Chowme.Core;

/// <summary>Up axis written by the exporter. Models in Chowme are Y-up by default.</summary>
public enum ExportAxis
{
    YUp,
    ZUp
}

/// <summary>Forward direction of the character. NegZ is the viewer/FBX/glTF default.</summary>
public enum ExportForward
{
    NegZ,
    PosZ,
    PosX
}

/// <summary>Animation clip name convention used by the target engine.</summary>
public enum ExportNaming
{
    Default,
    Unity
}

/// <summary>Packed texture map written next to the export.</summary>
public enum TexturePackMode
{
    None,
    /// <summary>Unreal ORM: R = occlusion, G = roughness, B = metallic.</summary>
    Orm,
    /// <summary>Unity metallic-smoothness: R = metallic, A = smoothness (1 - roughness).</summary>
    MetallicSmoothness
}

/// <summary>Extra steps applied when exporting a model for a game engine.</summary>
public sealed class ExportOptions
{
    public ExportAxis Axis { get; set; } = ExportAxis.YUp;
    public ExportForward Forward { get; set; } = ExportForward.NegZ;
    public float Scale { get; set; } = 1f;
    public ExportNaming Naming { get; set; } = ExportNaming.Default;

    /// <summary>Removes bone name prefixes such as mixamorig: or Armature|.</summary>
    public bool StripBonePrefixes { get; set; }

    /// <summary>Drops tiny weights, normalizes them and removes skin bones with no weight.</summary>
    public bool PruneWeights { get; set; }

    public bool ExportTextures { get; set; }
    public TexturePackMode TexturePack { get; set; } = TexturePackMode.None;
    public bool FlipNormalGreen { get; set; }

    /// <summary>Number of extra LOD meshes to generate and export (0 to 2).</summary>
    public int LodLevels { get; set; }

    /// <summary>Adds simple COL_ collider meshes and a colliders JSON next to the file.</summary>
    public bool Colliders { get; set; }

    /// <summary>Exports each animation as an in-place clip plus a root motion clip.</summary>
    public bool SeparateRootMotion { get; set; }

    /// <summary>Writes real curves (FBX tangents, glTF CUBICSPLINE/STEP) instead of baking them to linear keys.</summary>
    public bool RealTangents { get; set; }

    /// <summary>Copies a Unity AssetPostprocessor script next to the FBX that applies the _events.json events to each clip.</summary>
    public bool UnityEventsScript { get; set; }

    public bool IsDefault =>
        Axis == ExportAxis.YUp && Forward == ExportForward.NegZ && MathF.Abs(Scale - 1f) < 1e-6f
        && Naming == ExportNaming.Default && !StripBonePrefixes && !PruneWeights
        && !ExportTextures && TexturePack == TexturePackMode.None && !FlipNormalGreen
        && LodLevels <= 0 && !Colliders && !SeparateRootMotion && !RealTangents && !UnityEventsScript;

    public ExportOptions Clone() => (ExportOptions)MemberwiseClone();

    public void Normalize()
    {
        if (!float.IsFinite(Scale) || Scale <= 0f) Scale = 1f;
        Scale = Math.Clamp(Scale, 0.0001f, 10000f);
        LodLevels = Math.Clamp(LodLevels, 0, 2);
        if (!Enum.IsDefined(Axis)) Axis = ExportAxis.YUp;
        if (!Enum.IsDefined(Forward)) Forward = ExportForward.NegZ;
        if (!Enum.IsDefined(Naming)) Naming = ExportNaming.Default;
        if (!Enum.IsDefined(TexturePack)) TexturePack = TexturePackMode.None;
    }
}

/// <summary>Named export preset: output format, FPS and engine options.</summary>
public sealed class ExportProfile
{
    public string Name { get; set; } = "Default";
    public string Format { get; set; } = "fbx";
    public string Fps { get; set; } = "30";
    public ExportOptions Options { get; set; } = new();

    public ExportProfile Clone() => new()
    {
        Name = Name, Format = Format, Fps = Fps, Options = (Options ?? new ExportOptions()).Clone()
    };

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name.Trim();
        if (Format != "glb" && Format != "vrm") Format = "fbx";
        if (Fps != "60") Fps = "30";
        Options ??= new ExportOptions();
        Options.Normalize();
    }

    public static List<ExportProfile> BuiltIn() => new()
    {
        new ExportProfile { Name = "Default", Format = "fbx", Fps = "30" },
        new ExportProfile
        {
            Name = "Unity", Format = "fbx", Fps = "30",
            Options = new ExportOptions
            {
                Naming = ExportNaming.Unity, StripBonePrefixes = true, PruneWeights = true,
                ExportTextures = true, TexturePack = TexturePackMode.MetallicSmoothness, UnityEventsScript = true
            }
        },
        new ExportProfile
        {
            Name = "Unreal", Format = "fbx", Fps = "30",
            Options = new ExportOptions
            {
                Axis = ExportAxis.ZUp, StripBonePrefixes = true, PruneWeights = true,
                ExportTextures = true, TexturePack = TexturePackMode.Orm
            }
        },
        new ExportProfile { Name = "Godot", Format = "glb", Fps = "30" }
    };
}

/// <summary>JSON storage for custom export profiles. Built-in profiles are always available separately.</summary>
public static class ExportProfiles
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string ToJson(IEnumerable<ExportProfile> profiles)
    {
        var list = (profiles ?? Array.Empty<ExportProfile>()).Select(p => p.Clone()).ToList();
        foreach (var p in list) p.Normalize();
        return JsonSerializer.Serialize(list, JsonOptions);
    }

    public static List<ExportProfile> FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<ExportProfile>>(json, JsonOptions) ?? new();
            var result = new List<ExportProfile>();
            foreach (var p in list)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                p.Normalize();
                result.Add(p);
            }
            return result;
        }
        catch
        {
            return new();
        }
    }

    public static List<ExportProfile> Load(string path)
    {
        try { return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new(); }
        catch { return new(); }
    }

    public static void Save(string path, IEnumerable<ExportProfile> profiles)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson(profiles));
        }
        catch { /* profiles are best effort */ }
    }

    public static void Upsert(List<ExportProfile> profiles, ExportProfile profile)
    {
        profile.Normalize();
        int index = profiles.FindIndex(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) profiles[index] = profile;
        else profiles.Add(profile);
    }

    public static bool Remove(List<ExportProfile> profiles, string name) =>
        profiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>All profiles for the UI: built-ins first, then custom ones that do not replace a built-in.</summary>
    public static List<ExportProfile> Combine(IEnumerable<ExportProfile>? custom = null)
    {
        var all = ExportProfile.BuiltIn();
        foreach (var p in custom ?? Array.Empty<ExportProfile>())
        {
            p.Normalize();
            int index = all.FindIndex(b => string.Equals(b.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) all[index] = p;
            else all.Add(p);
        }
        return all;
    }
}
