using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Chowme.Core;

/// <summary>Writes material textures as PNG files with engine-friendly names and packed maps.</summary>
public static class TexturePackager
{
    /// <summary>
    /// Exports BaseColor, Normal and Emissive maps, plus an ORM map (Unreal) or a metallic-smoothness
    /// map (Unity) when requested. Returns the written file paths.
    /// </summary>
    public static List<string> ExportTextures(ModelScene scene, string folder, string baseName, TexturePackMode pack,
        bool flipNormalGreen, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (string.IsNullOrWhiteSpace(folder)) return new();
        var written = new List<string>();
        try { Directory.CreateDirectory(folder); } catch { return written; }
        string stem = Sanitize(string.IsNullOrWhiteSpace(baseName) ? "model" : baseName);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int mi = 0; mi < scene.Materials.Count; mi++)
        {
            ct.ThrowIfCancellationRequested();
            var md = scene.Materials[mi];
            string mat = Unique(usedNames, Sanitize(string.IsNullOrWhiteSpace(md.Name) ? $"Material_{mi}" : md.Name));
            WriteIf(written, md.BaseColorTexture, Path.Combine(folder, $"{stem}_{mat}_BaseColor.png"), false);
            WriteIf(written, md.NormalTexture, Path.Combine(folder, $"{stem}_{mat}_Normal.png"), flipNormalGreen);
            WriteIf(written, md.EmissiveTexture, Path.Combine(folder, $"{stem}_{mat}_Emissive.png"), false);
            if (pack == TexturePackMode.Orm && (md.MetalRoughTexture != null || md.OcclusionTexture != null))
                WritePacked(written, md, Path.Combine(folder, $"{stem}_{mat}_ORM.png"), pack);
            else if (pack == TexturePackMode.MetallicSmoothness && md.MetalRoughTexture != null)
                WritePacked(written, md, Path.Combine(folder, $"{stem}_{mat}_MetallicSmoothness.png"), pack);
        }
        return written;
    }

    private static void WriteIf(List<string> written, TextureData? tex, string path, bool flipGreen)
    {
        if (tex == null || tex.Width <= 0 || tex.Height <= 0 || tex.Rgba.Length < tex.Width * tex.Height * 4) return;
        try
        {
            var rgba = new Rgba32[tex.Width * tex.Height];
            for (int i = 0; i < rgba.Length; i++)
            {
                int o = i * 4;
                byte g = flipGreen ? (byte)(255 - tex.Rgba[o + 1]) : tex.Rgba[o + 1];
                rgba[i] = new Rgba32(tex.Rgba[o], g, tex.Rgba[o + 2], tex.Rgba[o + 3]);
            }
            using var img = Image.LoadPixelData<Rgba32>(rgba, tex.Width, tex.Height);
            img.SaveAsPng(path);
            written.Add(path);
        }
        catch { /* texture export is best effort */ }
    }

    private static void WritePacked(List<string> written, MaterialData md, string path, TexturePackMode pack)
    {
        var mr = md.MetalRoughTexture;
        var occ = md.OcclusionTexture;
        int w = Valid(mr) ? mr!.Width : Valid(occ) ? occ!.Width : 0;
        int h = Valid(mr) ? mr!.Height : Valid(occ) ? occ!.Height : 0;
        if (w <= 0 || h <= 0) return;
        try
        {
            var rgba = new byte[w * h * 4];
            byte rough = (byte)Math.Clamp(MathF.Round(md.Roughness * 255f), 0f, 255f);
            byte metal = (byte)Math.Clamp(MathF.Round(md.Metallic * 255f), 0f, 255f);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                    byte mrR = 0, mrG = rough, mrB = metal, mrA = 255;
                    if (Valid(mr))
                    {
                        Sample(mr!, u, v, out mrR, out mrG, out mrB, out mrA);
                    }
                    byte occR = 255;
                    if (Valid(occ)) Sample(occ!, u, v, out occR, out _, out _, out _);
                    int o = (y * w + x) * 4;
                    if (pack == TexturePackMode.Orm)
                    {
                        rgba[o] = occR;
                        rgba[o + 1] = mrG;
                        rgba[o + 2] = mrB;
                        rgba[o + 3] = 255;
                    }
                    else
                    {
                        rgba[o] = mrB;
                        rgba[o + 1] = 0;
                        rgba[o + 2] = 0;
                        rgba[o + 3] = (byte)(255 - mrG);
                    }
                }
            }
            using var img = Image.LoadPixelData<Rgba32>(ToRgba(rgba), w, h);
            img.SaveAsPng(path);
            written.Add(path);
        }
        catch { /* best effort */ }
    }

    private static bool Valid(TextureData? t) => t != null && t.Width > 0 && t.Height > 0 && t.Rgba.Length >= t.Width * t.Height * 4;

    private static void Sample(TextureData t, float u, float v, out byte r, out byte g, out byte b, out byte a)
    {
        int x = Math.Clamp((int)(u * t.Width), 0, t.Width - 1);
        int y = Math.Clamp((int)(v * t.Height), 0, t.Height - 1);
        int o = (y * t.Width + x) * 4;
        r = t.Rgba[o]; g = t.Rgba[o + 1]; b = t.Rgba[o + 2]; a = t.Rgba[o + 3];
    }

    private static Rgba32[] ToRgba(byte[] bytes)
    {
        var arr = new Rgba32[bytes.Length / 4];
        for (int i = 0; i < arr.Length; i++)
        {
            int o = i * 4;
            arr[i] = new Rgba32(bytes[o], bytes[o + 1], bytes[o + 2], bytes[o + 3]);
        }
        return arr;
    }

    private static string Unique(HashSet<string> used, string name)
    {
        string candidate = name;
        int n = 2;
        while (!used.Add(candidate)) candidate = $"{name}_{n++}";
        return candidate;
    }

    private static string Sanitize(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var invalid = Path.GetInvalidFileNameChars();
        foreach (char ch in raw.Trim())
            sb.Append(ch == '/' || ch == '\\' || char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0 || ch == ' ' ? '_' : ch);
        string s = sb.ToString().Trim('_', '.');
        return s.Length == 0 ? "Texture" : s;
    }
}
