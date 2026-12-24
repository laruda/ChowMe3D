namespace Chowme.Core;

/// <summary>
/// Supported model file extensions and helpers shared by the app, the installer metadata and the loaders.
/// </summary>
public static class ModelFormats
{
    /// <summary>Extensions that can be passed to <see cref="ModelLoader.Load"/> and registered in Windows.</summary>
    public static readonly string[] Extensions =
    {
        ".fbx", ".obj", ".gltf", ".glb", ".vrm", ".pmx", ".stl", ".ply", ".dae", ".3ds", ".3mf",
        ".md2", ".md3", ".md5mesh", ".wrl", ".vrml", ".x",
        ".usd", ".usda", ".usdc", ".usdz"
    };

    /// <summary>Extensions shown in open dialogs and on the welcome page (grouped for readability).</summary>
    public static readonly string[] DisplayFormatGroups =
    {
        "FBX", "OBJ", "GLTF", "GLB", "VRM", "PMX", "STL", "PLY", "DAE", "3DS", "3MF", "MD2", "MD3", "MD5", "WRL", "X", "USD", "USDZ"
    };

    private static readonly HashSet<string> ExtensionSet =
        new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return ExtensionSet.Contains(Path.GetExtension(path));
    }

    public static string DialogFilter =>
        "Modelos 3D|" + string.Join(";", Extensions.Select(e => "*" + e)) + "|Todos los archivos|*.*";
}
