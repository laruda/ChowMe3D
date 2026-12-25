using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Chowme.Core;

/// <summary>Decodes embedded and external texture images into tightly packed RGBA8 buffers.</summary>
public static class TextureDecoder
{
    public const int MaxDimension = 4096;

    public static TextureData? TryDecode(byte[] data, string name, string? sourcePath, List<string>? warnings)
    {
        if (data.Length == 0)
        {
            warnings?.Add($"Empty texture: {name}");
            return null;
        }

        if (data.Length >= 4 && data[0] == 'D' && data[1] == 'D' && data[2] == 'S' && data[3] == ' ')
        {
            warnings?.Add($"Compressed DDS texture is not supported yet: {name}");
            return null;
        }

        bool isExr = data.Length >= 4 && data[0] == 0x76 && data[1] == 0x2F && data[2] == 0x31 && data[3] == 0x01;
        if (isExr)
        {
            try
            {
                var (width, height, rgba) = ExrDecoder.Decode(data);
                return DecodeExrToTexture(rgba, width, height, name, sourcePath, linearToSrgb: false);
            }
            catch (Exception ex)
            {
                warnings?.Add($"Could not decode EXR texture '{name}': {ex.Message}");
                return null;
            }
        }

        try
        {
            using var image = Image.Load<Rgba32>(data);
            if (image.Width > MaxDimension || image.Height > MaxDimension)
            {
                image.Mutate(ctx => ctx.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(MaxDimension, MaxDimension),
                    Sampler = KnownResamplers.Lanczos3
                }));
            }

            var pixels = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(pixels);
            return new TextureData
            {
                Name = name,
                SourcePath = sourcePath,
                Width = image.Width,
                Height = image.Height,
                Rgba = pixels
            };
        }
        catch (Exception ex)
        {
            warnings?.Add($"Could not decode texture '{name}': {ex.Message}");
            return null;
        }
    }

    public static TextureData? TryDecodeFile(string path, List<string>? warnings, bool linearToSrgb = false)
    {
        try
        {
            var data = File.ReadAllBytes(path);
            bool isExr = Path.GetExtension(path).Equals(".exr", StringComparison.OrdinalIgnoreCase)
                         || (data.Length >= 4 && data[0] == 0x76 && data[1] == 0x2F && data[2] == 0x31 && data[3] == 0x01);
            if (isExr)
            {
                try
                {
                    var (width, height, rgba) = ExrDecoder.Decode(data);
                    return DecodeExrToTexture(rgba, width, height, Path.GetFileName(path), path, linearToSrgb);
                }
                catch (Exception ex)
                {
                    warnings?.Add($"Could not decode EXR texture '{Path.GetFileName(path)}': {ex.Message}");
                    return null;
                }
            }
            return TryDecode(data, Path.GetFileName(path), path, warnings);
        }
        catch (Exception ex)
        {
            warnings?.Add($"Could not read texture '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>Converts linear float EXR pixels to 8-bit RGBA, optionally encoding base color as sRGB.</summary>
    private static TextureData? DecodeExrToTexture(float[] rgba, int width, int height, string name, string? sourcePath, bool linearToSrgb)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) return null;
        int targetW = width, targetH = height;
        if (width > MaxDimension || height > MaxDimension)
        {
            float scale = MathF.Min(MaxDimension / (float)width, MaxDimension / (float)height);
            targetW = Math.Max(1, (int)MathF.Round(width * scale));
            targetH = Math.Max(1, (int)MathF.Round(height * scale));
        }
        var pixels = new byte[targetW * targetH * 4];
        for (int y = 0; y < targetH; y++)
        {
            int sy = (int)((long)y * height / targetH);
            for (int x = 0; x < targetW; x++)
            {
                int sx = (int)((long)x * width / targetW);
                int si = (sy * width + sx) * 4;
                int di = (y * targetW + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    float v = rgba[si + c];
                    if (!float.IsFinite(v)) v = 0f;
                    v = Math.Clamp(v, 0f, 1f);
                    if (linearToSrgb)
                        v = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
                    pixels[di + c] = (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
                }
                float a = rgba[si + 3];
                if (!float.IsFinite(a)) a = 1f;
                pixels[di + 3] = (byte)Math.Clamp((int)MathF.Round(Math.Clamp(a, 0f, 1f) * 255f), 0, 255);
            }
        }
        return new TextureData { Name = name, SourcePath = sourcePath, Width = targetW, Height = targetH, Rgba = pixels };
    }

    /// <summary>Builds a texture from raw texel data. Assimp stores non-compressed texels as BGRA.</summary>
    public static TextureData? FromBgra(byte[] bgra, int width, int height, string name, List<string>? warnings)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
        {
            warnings?.Add($"Invalid embedded texture data: {name}");
            return null;
        }

        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }

        return new TextureData { Name = name, Width = width, Height = height, Rgba = rgba };
    }
}
