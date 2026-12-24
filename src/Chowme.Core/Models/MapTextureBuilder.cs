namespace Chowme.Core;

/// <summary>Builds the GPU textures used by the user-assigned AO, metallic and roughness maps.</summary>
public static class MapTextureBuilder
{
    /// <summary>Prepares an occlusion map: optional inversion, luminance copied to the red channel.</summary>
    public static TextureData? PrepareAo(TextureData? src, bool invert)
    {
        if (!IsValid(src)) return null;
        var rgba = new byte[src!.Rgba.Length];
        var s = src.Rgba;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            byte v = (byte)((0.2126f * s[i] + 0.7152f * s[i + 1] + 0.0722f * s[i + 2]));
            if (invert) v = (byte)(255 - v);
            rgba[i] = v;
            rgba[i + 1] = v;
            rgba[i + 2] = v;
            rgba[i + 3] = 255;
        }
        return new TextureData
        {
            Name = src.Name,
            SourcePath = src.SourcePath,
            Width = src.Width,
            Height = src.Height,
            Rgba = rgba
        };
    }

    /// <summary>
    /// Packs a metallic map and a roughness map into the metal-rough layout:
    /// G = roughness, B = metallic. A missing channel is filled with 1 so the material factor still applies.
    /// When Invert is set on roughness the map is read as smoothness (roughness = 1 - value).
    /// </summary>
    public static TextureData? PackMetalRough(TextureData? metallic, bool invertMetallic, TextureData? roughness, bool invertRoughness)
    {
        bool hasM = IsValid(metallic);
        bool hasR = IsValid(roughness);
        if (!hasM && !hasR) return null;

        int w = 0, h = 0;
        if (hasR) { w = Math.Max(w, roughness!.Width); h = Math.Max(h, roughness.Height); }
        if (hasM) { w = Math.Max(w, metallic!.Width); h = Math.Max(h, metallic.Height); }
        w = Math.Clamp(w, 1, 4096);
        h = Math.Clamp(h, 1, 4096);

        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float metal = hasM ? SampleLuma(metallic!, u, v) : 1f;
                if (hasM && invertMetallic) metal = 1f - metal;

                float roughnessVal = 1f;
                if (hasR)
                {
                    float r = SampleLuma(roughness!, u, v);
                    // Maps are roughness by default; Invert means the map stores smoothness.
                    roughnessVal = invertRoughness ? 1f - r : r;
                }

                int o = (y * w + x) * 4;
                rgba[o] = 0;
                rgba[o + 1] = ToByte(roughnessVal);
                rgba[o + 2] = ToByte(metal);
                rgba[o + 3] = 255;
            }
        }

        return new TextureData
        {
            Name = "Custom metallic/roughness",
            Width = w,
            Height = h,
            Rgba = rgba
        };
    }

    private static bool IsValid(TextureData? td)
        => td != null && td.Width > 0 && td.Height > 0 && td.Rgba.Length >= td.Width * td.Height * 4;

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private static float SampleLuma(TextureData t, float u, float v)
    {
        float fx = u * t.Width - 0.5f;
        float fy = v * t.Height - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float l00 = Luma(t, Wrap(x0, t.Width), Wrap(y0, t.Height));
        float l10 = Luma(t, Wrap(x0 + 1, t.Width), Wrap(y0, t.Height));
        float l01 = Luma(t, Wrap(x0, t.Width), Wrap(y0 + 1, t.Height));
        float l11 = Luma(t, Wrap(x0 + 1, t.Width), Wrap(y0 + 1, t.Height));
        float top = l00 + (l10 - l00) * tx;
        float bottom = l01 + (l11 - l01) * tx;
        return top + (bottom - top) * ty;
    }

    private static int Wrap(int v, int n)
    {
        v %= n;
        return v < 0 ? v + n : v;
    }

    private static float Luma(TextureData t, int x, int y)
    {
        int i = (y * t.Width + x) * 4;
        return (0.2126f * t.Rgba[i] + 0.7152f * t.Rgba[i + 1] + 0.0722f * t.Rgba[i + 2]) / 255f;
    }
}
