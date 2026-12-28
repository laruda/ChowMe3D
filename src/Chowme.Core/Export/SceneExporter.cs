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

    /// <summary>
    /// Writes one file with the given animations. VRM writes a GLB with the VRMC_vrm 1.0 extension.
    /// With engine options the scene is copied and prepared (axes, scale, cleanup, LODs, colliders,
    /// root motion, texture packs) before writing; side files go next to the exported model.
    /// </summary>
    public static void Export(ModelScene scene, string path, ModelExportFormat format, IReadOnlyList<AnimationData>? animations = null,
        IReadOnlyDictionary<HumanBoneId, int>? humanoid = null, ExportOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (format == ModelExportFormat.Vrm && (humanoid == null || !humanoid.Any(kv => kv.Value >= 0 && kv.Value < scene.Nodes.Count)))
            throw new InvalidOperationException("VRM export needs at least one mapped humanoid bone.");
        options ??= new ExportOptions();
        options.Normalize();
        if (options.IsDefault)
        {
            ExportCore(scene, path, format, animations, humanoid, options, ct);
            return;
        }
        // The prepared copy keeps the node order and appends at most one root, so the humanoid map stays valid.
        var prepared = ExportProcessor.Prepare(scene, options, animations, humanoid);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        WriteSideFiles(prepared, options, format, directory ?? "", Path.GetFileNameWithoutExtension(fullPath), ct);
        ExportCore(prepared.Scene, fullPath, format, prepared.Animations, humanoid, options, ct);
    }

    /// <summary>
    /// Applies the engine options and writes each file next to the model: PNG textures in
    /// &lt;name&gt;_Textures, colliders in &lt;name&gt;_colliders.json and, optionally, LOD meshes in the model.
    /// </summary>
    private static void WriteSideFiles(ExportPrepared prepared, ExportOptions options, ModelExportFormat format, string folder, string baseName, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(folder)) return;
        if (format == ModelExportFormat.Fbx && options.UnityEventsScript)
            UnityEventsScript.Write(folder);
        if (options.ExportTextures || options.TexturePack != TexturePackMode.None)
        {
            string texFolder = Path.Combine(folder, baseName + "_Textures");
            TexturePackager.ExportTextures(prepared.Scene, texFolder, baseName, options.TexturePack, options.FlipNormalGreen, ct);
        }
        if (options.Colliders && prepared.Colliders.Count > 0)
        {
            string jsonPath = Path.Combine(folder, baseName + "_colliders.json");
            ColliderGenerator.WriteJson(prepared.Colliders, jsonPath);
        }
    }

    private static void ExportCore(ModelScene scene, string path, ModelExportFormat format, IReadOnlyList<AnimationData>? animations,
        IReadOnlyDictionary<HumanBoneId, int>? humanoid, ExportOptions options, CancellationToken ct)
    {
        animations = AnimationCurveExport.Prepare(animations, options.RealTangents);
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
        ModelExportFormat format, IReadOnlyDictionary<HumanBoneId, int>? humanoid = null, ExportOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(animations);
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("No output folder was given.", nameof(folder));
        Directory.CreateDirectory(folder);
        options ??= new ExportOptions();
        options.Normalize();

        ModelScene exportScene = scene;
        List<AnimationData> exportAnims = animations.ToList();
        if (!options.IsDefault)
        {
            var prepared = ExportProcessor.Prepare(scene, options, animations, humanoid);
            exportScene = prepared.Scene;
            exportAnims = prepared.Animations;
            string modelStem = Sanitize(Path.GetFileNameWithoutExtension((modelName ?? "").Trim()), "model");
            WriteSideFiles(prepared, options, format, folder, modelStem, ct);
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        foreach (var anim in exportAnims.Where(a => a.Playable))
        {
            string name = BatchFileName(modelName ?? "", anim.Name, format);
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            string candidate = name;
            for (int n = 2; !used.Add(candidate); n++) candidate = $"{stem} ({n}){ext}";
            string path = Path.Combine(folder, candidate);
            ExportCore(exportScene, path, format, new[] { anim }, humanoid, options, ct);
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
