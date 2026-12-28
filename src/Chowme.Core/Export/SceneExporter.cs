using System.Text;

namespace Chowme.Core;

/// <summary>Output formats supported by the Yoink export card.</summary>
public enum ModelExportFormat
{
    Fbx,
    Glb,
    Vrm
}

/// <summary>Writes the target scene with its animations in the chosen format and names batch files.</summary>
public static class SceneExporter
{
    public static string Extension(ModelExportFormat format) => format switch
    {
        ModelExportFormat.Glb => ".glb",
        ModelExportFormat.Vrm => ".vrm",
        _ => ".fbx"
    };

    /// <summary>Writes one file with the given animations. VRM writes a GLB with the VRMC_vrm 1.0 extension.</summary>
    public static void Export(ModelScene scene, string path, ModelExportFormat format, IReadOnlyList<AnimationData>? animations = null,
        IReadOnlyDictionary<HumanBoneId, int>? humanoid = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (format == ModelExportFormat.Vrm && (humanoid == null || !humanoid.Any(kv => kv.Value >= 0 && kv.Value < scene.Nodes.Count)))
            throw new InvalidOperationException("VRM export needs at least one mapped humanoid bone.");
        if (format == ModelExportFormat.Fbx)
        {
            FbxExporter.Export(scene, path, animations, ct);
            return;
        }
        GlbExporter.Export(scene, path, animations, format == ModelExportFormat.Vrm, humanoid, ct);
    }

    /// <summary>Batch file name: model_animation.ext, with invalid file name characters replaced by '_'.</summary>
    public static string BatchFileName(string modelName, string animName, ModelExportFormat format)
    {
        string model = Sanitize(Path.GetFileNameWithoutExtension((modelName ?? "").Trim()), "model");
        string anim = Sanitize(animName, "animation");
        return $"{model}_{anim}{Extension(format)}";
    }

    /// <summary>Writes one file per animation into the folder and returns the written paths.</summary>
    public static List<string> ExportBatch(ModelScene scene, string folder, string modelName, IReadOnlyList<AnimationData> animations,
        ModelExportFormat format, IReadOnlyDictionary<HumanBoneId, int>? humanoid = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(animations);
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("No output folder was given.", nameof(folder));
        Directory.CreateDirectory(folder);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        foreach (var anim in animations.Where(a => a.Playable))
        {
            string name = BatchFileName(modelName, anim.Name, format);
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            string candidate = name;
            for (int n = 2; !used.Add(candidate); n++) candidate = $"{stem} ({n}){ext}";
            string path = Path.Combine(folder, candidate);
            Export(scene, path, format, new[] { anim }, humanoid, ct);
            written.Add(path);
        }
        return written;
    }

    private static string Sanitize(string raw, string fallback)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char ch in raw)
        {
            bool bad = ch == '/' || ch == '\\' || char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0;
            sb.Append(bad ? '_' : ch);
        }
        string name = sb.ToString().Trim().TrimEnd('.');
        if (name.Length == 0) name = fallback;
        if (name.Length > 120) name = name[..120];
        return name;
    }
}
