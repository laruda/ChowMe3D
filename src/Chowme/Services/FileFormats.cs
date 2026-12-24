using System.IO;

namespace Chowme.Services;

/// <summary>Supported 3D model formats, file dialog filters and friendly names.</summary>
public static class FileFormats
{
    public static readonly string[] Extensions =
    {
        ".fbx", ".glb", ".gltf", ".vrm", ".pmx", ".obj", ".stl", ".ply", ".dae", ".3ds", ".3mf",
        ".usd", ".usda", ".usdc", ".usdz", ".md2", ".md3", ".md5mesh", ".wrl", ".vrml", ".x"
    };

    /// <summary>Extensions registered for "Open with Chowme" in the Windows installer.</summary>
    public static readonly string[] AssociatedExtensions =
    {
        ".fbx", ".glb", ".gltf", ".vrm", ".pmx", ".obj", ".stl", ".ply", ".dae", ".3ds", ".3mf",
        ".usd", ".usda", ".usdc", ".usdz", ".md2", ".md3", ".md5mesh", ".wrl", ".vrml", ".x"
    };

    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path);
        return Extensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
    }

    public static string FriendlyName(string ext)
    {
        ext = ext.ToLowerInvariant();
        return ext switch
        {
            ".fbx" => "Autodesk FBX",
            ".glb" => "glTF Binary",
            ".gltf" => "glTF",
            ".vrm" => "VRM Avatar",
            ".pmx" => "MikuMikuDance PMX",
            ".obj" => "Wavefront OBJ",
            ".stl" => "STL",
            ".ply" => "Stanford PLY",
            ".dae" => "Collada",
            ".3ds" => "3D Studio",
            ".3mf" => "3D Manufacturing",
            ".usd" or ".usda" or ".usdc" => "OpenUSD",
            ".usdz" => "USDZ",
            ".md2" => "Quake II MD2",
            ".md3" => "Quake III MD3",
            ".md5mesh" => "Doom 3 MD5",
            ".wrl" or ".vrml" => "VRML",
            ".x" => "DirectX X",
            _ => ext.TrimStart('.').ToUpperInvariant()
        };
    }

    /// <summary>Builds an OpenFileDialog filter string, localized in the given language.</summary>
    public static string BuildDialogFilter(bool spanish)
    {
        string all = spanish ? "Todos los modelos 3D compatibles" : "All supported 3D models";
        string allFiles = spanish ? "Todos los archivos" : "All files";
        return $"{all}|{string.Join(";", Extensions.Select(e => "*" + e))}|" +
               $"FBX (*.fbx)|*.fbx|glTF / GLB / VRM (*.glb;*.gltf;*.vrm)|*.glb;*.gltf;*.vrm|PMX (*.pmx)|*.pmx|OBJ (*.obj)|*.obj|STL (*.stl)|*.stl|" +
               $"PLY (*.ply)|*.ply|Collada (*.dae)|*.dae|3DS (*.3ds)|*.3ds|3MF (*.3mf)|*.3mf|" +
               $"USD / USDZ (*.usd;*.usda;*.usdc;*.usdz)|*.usd;*.usda;*.usdc;*.usdz|" +
               $"Quake (*.md2;*.md3;*.md5mesh)|*.md2;*.md3;*.md5mesh|VRML (*.wrl;*.vrml)|*.wrl;*.vrml|DirectX X (*.x)|*.x|" +
               $"{allFiles}|*.*";
    }
}
