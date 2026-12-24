using System.Globalization;
using System.Numerics;

namespace Chowme.Core;

/// <summary>Loads high dynamic range environment images (.hdr, .exr) for the viewport background.</summary>
public static class EnvironmentLoader
{
    public const int MaxWidth = 1024;

    public static bool IsEnvironmentFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".hdr" || ext == ".exr";
    }

    public static EnvironmentMap Load(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ModelLoadException("No environment file was specified.");
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) { throw new ModelLoadException($"Invalid file path: {ex.Message}", ex); }
        if (!File.Exists(fullPath)) throw new ModelLoadException($"File not found: {fullPath}");

        string ext = Path.GetExtension(fullPath).ToLowerInvariant();
        byte[] bytes;
        try { bytes = File.ReadAllBytes(fullPath); }
        catch (Exception ex) { throw new ModelLoadException($"Could not read '{Path.GetFileName(fullPath)}': {ex.Message}", ex); }

        ct.ThrowIfCancellationRequested();
        int width, height;
        float[] rgba;
        string format;
        try
        {
            switch (ext)
            {
                case ".hdr":
                    (width, height, rgba) = HdrDecoder.Decode(bytes);
                    format = "Radiance HDR";
                    break;
                case ".exr":
                    (width, height, rgba) = ExrDecoder.Decode(bytes);
                    format = "OpenEXR";
                    break;
                default:
                    throw new ModelLoadException($"Unsupported environment format: {ext}");
            }
        }
        catch (ModelLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ModelLoadException($"Could not decode '{Path.GetFileName(fullPath)}' as {ext.TrimStart('.').ToUpperInvariant()}: {ex.Message}", ex);
        }

        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4)
            throw new ModelLoadException($"'{Path.GetFileName(fullPath)}' contains no image data.");

        // Sanitize and downscale to a size that is cheap to upload and sample.
        int targetW = width, targetH = height;
        if (width > MaxWidth)
        {
            float scale = MaxWidth / (float)width;
            targetW = MaxWidth;
            targetH = Math.Max(1, (int)MathF.Round(height * scale));
        }
        float[] output = targetW == width && targetH == height ? rgba : Downsample(rgba, width, height, targetW, targetH);
        Sanitize(output, targetW, targetH);

        var map = new EnvironmentMap
        {
            FilePath = fullPath,
            FileName = Path.GetFileName(fullPath),
            FormatName = format,
            Width = targetW,
            Height = targetH,
            Rgba = output
        };
        ComputeAverages(map);
        return map;
    }

    private static void Sanitize(float[] rgba, int width, int height)
    {
        int count = width * height * 4;
        for (int i = 0; i < rgba.Length; i++)
        {
            if (!float.IsFinite(rgba[i]) || rgba[i] < 0f) rgba[i] = 0f;
            else if (rgba[i] > 65000f) rgba[i] = 65000f;
        }
        for (int i = 3; i < count; i += 4)
        {
            // Alpha is not used for environments.
            rgba[i] = 1f;
        }
    }

    private static float[] Downsample(float[] src, int width, int height, int targetW, int targetH)
    {
        var dst = new float[targetW * targetH * 4];
        for (int y = 0; y < targetH; y++)
        {
            int y0 = (int)((long)y * height / targetH);
            int y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * height / targetH));
            if (y1 > height) y1 = height;
            for (int x = 0; x < targetW; x++)
            {
                int x0 = (int)((long)x * width / targetW);
                int x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * width / targetW));
                if (x1 > width) x1 = width;
                float r = 0, g = 0, b = 0, a = 0;
                int n = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    int row = sy * width;
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int si = (row + sx) * 4;
                        r += src[si]; g += src[si + 1]; b += src[si + 2]; a += src[si + 3];
                        n++;
                    }
                }
                if (n == 0) n = 1;
                int di = (y * targetW + x) * 4;
                dst[di] = r / n; dst[di + 1] = g / n; dst[di + 2] = b / n; dst[di + 3] = a / n;
            }
        }
        return dst;
    }

    private static void ComputeAverages(EnvironmentMap map)
    {
        int w = map.Width, h = map.Height;
        var sky = new Vector3(0);
        var ground = new Vector3(0);
        long skyCount = 0, groundCount = 0;
        for (int y = 0; y < h; y++)
        {
            // Weight rows by the solid angle of a latitude band (cos(latitude)).
            float v = (y + 0.5f) / h;
            float theta = v * MathF.PI;
            float weight = MathF.Max(MathF.Sin(theta), 0.02f);
            int row = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int i = row + x * 4;
                var c = new Vector3(map.Rgba[i], map.Rgba[i + 1], map.Rgba[i + 2]);
                if (y < h / 2) { sky += c * weight; skyCount++; }
                else { ground += c * weight; groundCount++; }
            }
        }
        map.AverageSky = skyCount > 0 ? sky / skyCount : Vector3.Zero;
        map.AverageGround = groundCount > 0 ? ground / groundCount : Vector3.Zero;
    }

    internal static int ParseInt(string s)
    {
        if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            throw new ModelLoadException($"Invalid number '{s}' in image header.");
        return v;
    }
}
