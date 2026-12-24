using System.Diagnostics;
using System.Globalization;

namespace Chowme.Core;

/// <summary>Single entry point for opening any supported 3D file.</summary>
public static class ModelLoader
{
    public static bool IsSupported(string? path) => ModelFormats.IsSupported(path);

    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ModelLoadException("No file was specified.");
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) { throw new ModelLoadException($"Invalid file path: {ex.Message}", ex); }
        if (!File.Exists(fullPath))
            throw new ModelLoadException($"File not found: {fullPath}");

        string ext = Path.GetExtension(fullPath).ToLowerInvariant();
        if (!ModelFormats.IsSupported(ext))
            throw new ModelLoadException($"Unsupported file type: {ext}");

        var sw = Stopwatch.StartNew();
        ModelScene scene;
        try
        {
            scene = ext switch
            {
                ".vrm" => VrmLoader.Load(fullPath, ct),
                ".pmx" => PmxLoader.Load(fullPath, ct),
                ".wrl" or ".vrml" => VrmlLoader.Load(fullPath, ct),
                ".usd" or ".usda" or ".usdc" or ".usdz" => UsdLoader.Load(fullPath, ct),
                _ => AssimpModelLoader.Load(fullPath, ct)
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ModelLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ModelLoadException($"Could not open '{Path.GetFileName(fullPath)}': {ex.Message}", ex);
        }

        scene.FilePath = fullPath;
        scene.FileName = Path.GetFileName(fullPath);
        scene.FormatName = ext.TrimStart('.').ToUpperInvariant();
        if (scene.FormatName == "MD5MESH") scene.FormatName = "MD5";
        scene.FileSizeBytes = new FileInfo(fullPath).Length;
        scene.ImportSeconds = sw.Elapsed.TotalSeconds;

        if (scene.Meshes.Count == 0)
            throw new ModelLoadException($"'{scene.FileName}' contains no renderable geometry.");
        if (scene.Bounds.IsEmpty || !float.IsFinite(scene.Bounds.Radius) || scene.Bounds.Radius <= 0)
        {
            // Degenerate single-point models still need a usable camera range.
            scene.RecalculateBounds();
        }
        return scene;
    }
}
