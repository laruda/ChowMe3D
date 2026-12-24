using System.Text;

namespace Chowme.Core;

/// <summary>
/// Radiance RGBE (.hdr / .pic) reader. Supports the standard new-style RLE scanlines and the older
/// flat RGBE format. Returns linear RGBA floats.
/// </summary>
public static class HdrDecoder
{
    public static (int Width, int Height, float[] Rgba) Decode(byte[] data)
    {
        if (data.Length < 16) throw new ModelLoadException("The HDR file is too small.");
        int pos = 0;
        string first = ReadLine(data, ref pos);
        if (!first.StartsWith("#?", StringComparison.Ordinal))
            throw new ModelLoadException("Not a Radiance HDR file (missing #? header).");

        bool formatSeen = false;
        while (pos < data.Length)
        {
            string line = ReadLine(data, ref pos);
            if (line.Length == 0) break;
            if (line.StartsWith("FORMAT=", StringComparison.OrdinalIgnoreCase))
            {
                string fmt = line.Substring(7).Trim();
                if (!fmt.Equals("32-bit_rle_rgbe", StringComparison.OrdinalIgnoreCase))
                    throw new ModelLoadException($"Unsupported HDR format '{fmt}' (only 32-bit_rle_rgbe is supported).");
                formatSeen = true;
            }
            // EXPOSURE=, GAMMA=, color correction and comments are ignored.
        }
        if (!formatSeen) { /* some files omit FORMAT; continue with defaults */ }

        // Resolution line: e.g. "-Y 512 +X 1024" (standard top-down, left-right).
        string res = ReadLine(data, ref pos);
        while (res.Length == 0 && pos < data.Length) res = ReadLine(data, ref pos);
        string[] parts = res.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4)
            throw new ModelLoadException("Invalid HDR resolution line.");
        string yAxis = parts[0];
        string xAxis = parts[2];
        int h = EnvironmentLoader.ParseInt(parts[1]);
        int w = EnvironmentLoader.ParseInt(parts[3]);
        if (w <= 0 || h <= 0 || w > 32768 || h > 32768)
            throw new ModelLoadException($"Invalid HDR image size {w}x{h}.");

        var rgba = new float[w * h * 4];
        bool flipY = yAxis.StartsWith("+", StringComparison.Ordinal);
        bool flipX = xAxis.StartsWith("-", StringComparison.Ordinal);

        var scan = new byte[w * 4];
        var channels = new byte[4][];
        for (int c = 0; c < 4; c++) channels[c] = new byte[w];

        for (int y = 0; y < h; y++)
        {
            if (w < 8 || w > 32767)
            {
                // Flat RGBE scanlines.
                int outRow = flipY ? h - 1 - y : y;
                for (int x = 0; x < w; x++)
                {
                    if (pos + 4 > data.Length) throw new ModelLoadException("Unexpected end of HDR data.");
                    WritePixel(rgba, w, outRow, flipX ? w - 1 - x : x, data[pos], data[pos + 1], data[pos + 2], data[pos + 3]);
                    pos += 4;
                }
                continue;
            }

            if (pos + 4 > data.Length) throw new ModelLoadException("Unexpected end of HDR data.");
            int b0 = data[pos], b1 = data[pos + 1], b2 = data[pos + 2], b3 = data[pos + 3];
            bool newRle = b0 == 2 && b1 == 2 && ((b2 << 8) | b3) == w;
            if (!newRle)
            {
                // Old-style flat data: this scanline starts with a normal RGBE pixel.
                int outRow = flipY ? h - 1 - y : y;
                for (int x = 0; x < w; x++)
                {
                    if (pos + 4 > data.Length) throw new ModelLoadException("Unexpected end of HDR data.");
                    WritePixel(rgba, w, outRow, flipX ? w - 1 - x : x, data[pos], data[pos + 1], data[pos + 2], data[pos + 3]);
                    pos += 4;
                }
                continue;
            }
            pos += 4;

            for (int c = 0; c < 4; c++)
            {
                int x = 0;
                var ch = channels[c];
                while (x < w)
                {
                    if (pos >= data.Length) throw new ModelLoadException("Unexpected end of HDR scanline.");
                    int count = data[pos++];
                    if (count > 128)
                    {
                        int run = count - 128;
                        if (run == 0 || x + run > w) throw new ModelLoadException("Invalid HDR RLE run.");
                        if (pos >= data.Length) throw new ModelLoadException("Unexpected end of HDR scanline.");
                        byte value = data[pos++];
                        for (int k = 0; k < run; k++) ch[x++] = value;
                    }
                    else
                    {
                        if (count == 0 || x + count > w) throw new ModelLoadException("Invalid HDR RLE literal.");
                        if (pos + count > data.Length) throw new ModelLoadException("Unexpected end of HDR scanline.");
                        Buffer.BlockCopy(data, pos, ch, x, count);
                        pos += count;
                        x += count;
                    }
                }
            }

            int row = flipY ? h - 1 - y : y;
            for (int x = 0; x < w; x++)
                WritePixel(rgba, w, row, flipX ? w - 1 - x : x, channels[0][x], channels[1][x], channels[2][x], channels[3][x]);
        }

        return (w, h, rgba);
    }

    private static void WritePixel(float[] rgba, int width, int row, int x, byte r, byte g, byte b, byte e)
    {
        int i = (row * width + x) * 4;
        if (e == 0)
        {
            rgba[i] = 0; rgba[i + 1] = 0; rgba[i + 2] = 0; rgba[i + 3] = 1;
            return;
        }
        float f = MathF.Pow(2f, e - 136f); // ldexp(1, e - (128 + 8))
        rgba[i] = r * f;
        rgba[i + 1] = g * f;
        rgba[i + 2] = b * f;
        rgba[i + 3] = 1f;
    }

    private static string ReadLine(byte[] data, ref int pos)
    {
        var sb = new StringBuilder();
        while (pos < data.Length)
        {
            byte b = data[pos++];
            if (b == (byte)'\n') break;
            if (b != (byte)'\r') sb.Append((char)b);
        }
        return sb.ToString();
    }
}
