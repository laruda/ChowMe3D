using System.IO;

namespace Chowme.Services;

/// <summary>Small offline animated-GIF writer (GIF89a, 256-color global palette, looping forever). Each frame
/// is a byte array with R, G, B pixels of the given width and height.</summary>
public static class PreviewGifWriter
{
    private static readonly byte[] Palette = BuildPalette();
    private static readonly Dictionary<int, byte> ColorCache = new();

    private static byte[] BuildPalette()
    {
        var palette = new byte[256 * 3];
        int index = 0;
        // 6 x 6 x 6 color cube (216 colors).
        int[] levels = { 0, 51, 102, 153, 204, 255 };
        foreach (int r in levels)
            foreach (int g in levels)
                foreach (int b in levels)
                {
                    palette[index * 3] = (byte)r;
                    palette[index * 3 + 1] = (byte)g;
                    palette[index * 3 + 2] = (byte)b;
                    index++;
                }
        // 40 gray steps for the remaining entries.
        for (int i = 0; i < 40; i++)
        {
            byte v = (byte)Math.Min(255, i * 255 / 39);
            palette[index * 3] = v;
            palette[index * 3 + 1] = v;
            palette[index * 3 + 2] = v;
            index++;
        }
        return palette;
    }

    private static byte NearestColor(int r, int g, int b)
    {
        int key = (r << 16) | (g << 8) | b;
        lock (ColorCache)
        {
            if (ColorCache.TryGetValue(key, out byte cached)) return cached;
        }
        int best = 0;
        int bestDistance = int.MaxValue;
        for (int i = 0; i < 256; i++)
        {
            int dr = r - Palette[i * 3];
            int dg = g - Palette[i * 3 + 1];
            int db = b - Palette[i * 3 + 2];
            int distance = dr * dr + dg * dg + db * db;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = i;
            if (distance == 0) break;
        }
        lock (ColorCache)
        {
            if (ColorCache.Count < 200000) ColorCache[key] = (byte)best;
        }
        return (byte)best;
    }

    /// <summary>Writes an animated GIF. <paramref name="delayCs"/> is the delay per frame in hundredths of a
    /// second. Returns the number of written frames.</summary>
    public static int Write(string path, int width, int height, int delayCs, IReadOnlyList<byte[]> framesRgb)
    {
        if (width <= 0 || height <= 0 || framesRgb == null || framesRgb.Count == 0) return 0;
        using var stream = File.Create(path);
        WriteAscii(stream, "GIF89a");
        WriteUInt16(stream, width);
        WriteUInt16(stream, height);
        stream.WriteByte(0xF7); // global color table, 8 bits per channel, 256 colors
        stream.WriteByte(0);    // background color index
        stream.WriteByte(0);    // pixel aspect ratio
        stream.Write(Palette, 0, Palette.Length);
        // NETSCAPE2.0 looping extension (loop forever).
        stream.WriteByte(0x21);
        stream.WriteByte(0xFF);
        stream.WriteByte(0x0B);
        WriteAscii(stream, "NETSCAPE2.0");
        stream.WriteByte(0x03);
        stream.WriteByte(0x01);
        WriteUInt16(stream, 0);
        stream.WriteByte(0x00);
        int written = 0;
        int pixels = width * height;
        foreach (var frame in framesRgb)
        {
            if (frame == null || frame.Length < pixels * 3) continue;
            var indices = new byte[pixels];
            for (int i = 0; i < pixels; i++)
                indices[i] = NearestColor(frame[i * 3], frame[i * 3 + 1], frame[i * 3 + 2]);
            // Graphic control extension: delay and no transparency.
            stream.WriteByte(0x21);
            stream.WriteByte(0xF9);
            stream.WriteByte(0x04);
            stream.WriteByte(0x04); // disposal method 1 (leave in place), no transparency
            WriteUInt16(stream, Math.Clamp(delayCs, 0, 65535));
            stream.WriteByte(0x00);
            stream.WriteByte(0x00);
            // Image descriptor.
            stream.WriteByte(0x2C);
            WriteUInt16(stream, 0);
            WriteUInt16(stream, 0);
            WriteUInt16(stream, width);
            WriteUInt16(stream, height);
            stream.WriteByte(0x00);
            WriteLzw(stream, indices, 8);
            written++;
        }
        stream.WriteByte(0x3B);
        return written;
    }

    private static void WriteAscii(Stream stream, string text)
    {
        foreach (char c in text) stream.WriteByte((byte)c);
    }

    private static void WriteUInt16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value & 0xFF));
        stream.WriteByte((byte)((value >> 8) & 0xFF));
    }

    private static void WriteLzw(Stream stream, byte[] indices, int minCodeSize)
    {
        stream.WriteByte((byte)minCodeSize);
        int clearCode = 1 << minCodeSize;
        int endCode = clearCode + 1;
        int nextCode = endCode + 1;
        int codeSize = minCodeSize + 1;
        var dictionary = new Dictionary<int, int>();
        var block = new byte[255];
        int blockLength = 0;
        int bitBuffer = 0;
        int bitCount = 0;

        void FlushBlock()
        {
            if (blockLength == 0) return;
            stream.WriteByte((byte)blockLength);
            stream.Write(block, 0, blockLength);
            blockLength = 0;
        }

        void WriteByte(byte value)
        {
            block[blockLength++] = value;
            if (blockLength == 255) FlushBlock();
        }

        void WriteCode(int code, int size)
        {
            bitBuffer |= code << bitCount;
            bitCount += size;
            while (bitCount >= 8)
            {
                WriteByte((byte)(bitBuffer & 0xFF));
                bitBuffer >>= 8;
                bitCount -= 8;
            }
        }

        WriteCode(clearCode, codeSize);
        if (indices.Length == 0)
        {
            WriteCode(endCode, codeSize);
            if (bitCount > 0) WriteByte((byte)(bitBuffer & 0xFF));
            FlushBlock();
            stream.WriteByte(0);
            return;
        }
        int prefix = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int k = indices[i];
            int key = (prefix << 8) | k;
            if (dictionary.TryGetValue(key, out int code))
            {
                prefix = code;
                continue;
            }
            WriteCode(prefix, codeSize);
            if (nextCode < 4096)
            {
                dictionary[key] = nextCode++;
                if (nextCode == (1 << codeSize) && codeSize < 12) codeSize++;
            }
            else
            {
                WriteCode(clearCode, codeSize);
                dictionary.Clear();
                nextCode = endCode + 1;
                codeSize = minCodeSize + 1;
            }
            prefix = k;
        }
        WriteCode(prefix, codeSize);
        WriteCode(endCode, codeSize);
        if (bitCount > 0) WriteByte((byte)(bitBuffer & 0xFF));
        FlushBlock();
        stream.WriteByte(0); // block terminator
    }
}
