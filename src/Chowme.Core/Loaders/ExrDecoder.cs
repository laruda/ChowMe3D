using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Prowl.Aperture;
using TinyEXR;
using ProwlImage = Prowl.Aperture.Image;

namespace Chowme.Core;

/// <summary>
/// OpenEXR reader. TinyEXR.NET decodes standard scanline, tiled, mipmapped and multipart files with
/// NONE, RLE, ZIPS, ZIP, PIZ, PXR24, B44/B44A and HTJ2K compression. Prowl.Aperture is the fallback
/// for files TinyEXR cannot decode, including DWAA and DWAB compression. A built-in scanline reader
/// is kept as a last fallback. Output is linear RGBA floats, row 0 = top of the data window.
/// </summary>
public static class ExrDecoder
{
    private const int Magic = 20000630; // 0x76 0x2f 0x31 0x01

    private sealed class Channel
    {
        public string Name = "";
        public int PixelType; // 0 = UINT, 1 = HALF, 2 = FLOAT
        public int XSampling = 1;
        public int YSampling = 1;
        public int BytesPerSample => PixelType == 1 ? 2 : 4;
    }

    public static (int Width, int Height, float[] Rgba) Decode(byte[] data)
    {
        if (data.Length < 16) throw new ModelLoadException("The EXR file is too small.");
        ExrResult result = ExrResult.InvalidFile;
        try
        {
            result = Exr.LoadEXRFromMemory(data, out var quickRgba, out int quickWidth, out int quickHeight);
            if (result == ExrResult.Success && quickRgba != null && quickWidth > 0 && quickHeight > 0 && quickRgba.Length >= quickWidth * quickHeight * 4)
                return (quickWidth, quickHeight, quickRgba);
        }
        catch
        {
            // Other decoders below are tried before reporting an error.
        }
        string prowlError;
        try
        {
            return DecodeProwl(data);
        }
        catch (ModelLoadException ex)
        {
            prowlError = ex.Message;
        }
        try
        {
            return DecodeLegacy(data);
        }
        catch (ModelLoadException ex)
        {
            string? dwa = ReadDwaCompression(data);
            if (dwa != null)
                throw new ModelLoadException($"Could not decode the {dwa}-compressed OpenEXR file: {prowlError}", ex);
            throw new ModelLoadException(result == ExrResult.Success
                ? ex.Message
                : $"Could not decode the OpenEXR file ({result}): {prowlError}", ex);
        }
    }

    /// <summary>Decodes through Prowl.Aperture (supports DWAA/DWAB and all standard OpenEXR compressions).</summary>
    private static (int Width, int Height, float[] Rgba) DecodeProwl(byte[] data)
    {
        var options = new DecodeOptions { TargetPixelFormat = PixelFormat.RgbaF32, RowAlignment = 4 };
        if (!ProwlImage.TryLoad(data, options, out ProwlImage? image, out ApertureError error) || image == null)
            throw new ModelLoadException($"Prowl.Aperture rejected the OpenEXR data ({error}).");
        using (image)
        {
            int width = checked((int)image.Width);
            int height = checked((int)image.Height);
            if (width <= 0 || height <= 0)
                throw new ModelLoadException($"OpenEXR image has an invalid size ({width}x{height}).");
            if ((long)width * height > 160_000_000L)
                throw new ModelLoadException($"OpenEXR image is too large ({width}x{height}).");
            var frame = image.RootFrame;
            if (frame.PixelFormat != PixelFormat.RgbaF32)
                throw new ModelLoadException($"Unexpected OpenEXR pixel format ({frame.PixelFormat}).");
            var rgba = new float[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                var row = frame.GetRow(y);
                var floats = MemoryMarshal.Cast<byte, float>(row);
                if (floats.Length < width * 4)
                    throw new ModelLoadException("OpenEXR row data is truncated.");
                floats.Slice(0, width * 4).CopyTo(rgba.AsSpan(y * width * 4));
            }
            return (width, height, rgba);
        }
    }

    /// <summary>Returns "DWAA" or "DWAB" when the header declares that compression, otherwise null.</summary>
    private static string? ReadDwaCompression(byte[] data)
    {
        try
        {
            int pos = 8;
            while (pos < data.Length)
            {
                string name = ReadCString(data, ref pos);
                if (name.Length == 0) break;
                ReadCString(data, ref pos); // attribute type
                int size = ReadI32(data, ref pos);
                if (size < 0 || pos + size > data.Length) break;
                if (name == "compression" && size >= 1)
                    return data[pos] switch { 8 => "DWAA", 9 => "DWAB", _ => null };
                pos += size;
            }
        }
        catch
        {
            // Header parsing is best effort; the caller still reports the decode error.
        }
        return null;
    }

    private static (int Width, int Height, float[] Rgba) DecodeLegacy(byte[] data)
    {
        if (data.Length < 16) throw new ModelLoadException("The EXR file is too small.");
        int pos = 0;
        int magic = ReadI32(data, ref pos);
        if (magic != Magic) throw new ModelLoadException("Not an OpenEXR file (bad magic number).");
        int versionField = ReadI32(data, ref pos);
        int version = versionField & 0xFF;
        if (version != 2) throw new ModelLoadException($"Unsupported OpenEXR version {version}.");
        if ((versionField & 0x200) != 0) throw new ModelLoadException("Tiled OpenEXR files are not supported.");
        if ((versionField & 0x800) != 0) throw new ModelLoadException("Deep OpenEXR files are not supported.");
        if ((versionField & 0x1000) != 0) throw new ModelLoadException("Multi-part OpenEXR files are not supported.");

        var channels = new List<Channel>();
        int compression = -1;
        int xMin = 0, yMin = 0, xMax = -1, yMax = -1;
        int lineOrder = 0;
        bool haveWindow = false;

        while (true)
        {
            string name = ReadCString(data, ref pos);
            if (name.Length == 0) break;
            string type = ReadCString(data, ref pos);
            int size = ReadI32(data, ref pos);
            if (size < 0 || pos + size > data.Length) throw new ModelLoadException("Corrupt OpenEXR header.");
            int valueStart = pos;
            switch (name)
            {
                case "channels":
                    channels = ParseChannels(data, ref pos, valueStart + size);
                    break;
                case "compression":
                    if (size >= 1) compression = data[valueStart];
                    break;
                case "dataWindow":
                    if (size >= 16)
                    {
                        xMin = ReadI32(data, ref pos);
                        yMin = ReadI32(data, ref pos);
                        xMax = ReadI32(data, ref pos);
                        yMax = ReadI32(data, ref pos);
                        haveWindow = true;
                    }
                    break;
                case "lineOrder":
                    if (size >= 1) lineOrder = data[valueStart];
                    break;
            }
            pos = valueStart + size;
        }

        if (!haveWindow || xMax < xMin || yMax < yMin)
            throw new ModelLoadException("OpenEXR file has no valid data window.");
        if (compression < 0) throw new ModelLoadException("OpenEXR file has no compression attribute.");
        if (channels.Count == 0) throw new ModelLoadException("OpenEXR file has no channels.");

        int width = xMax - xMin + 1;
        int height = yMax - yMin + 1;
        if ((long)width * height > 160_000_000L)
            throw new ModelLoadException($"OpenEXR image is too large ({width}x{height}).");

        int linesPerBlock;
        switch (compression)
        {
            case 0: linesPerBlock = 1; break;          // NO_COMPRESSION
            case 2: linesPerBlock = 1; break;          // ZIPS_COMPRESSION
            case 3: linesPerBlock = 16; break;         // ZIP_COMPRESSION
            case 4: linesPerBlock = 32; break;         // PIZ_COMPRESSION
            case 1: throw new ModelLoadException("EXR RLE compression is not supported. Re-save the file with ZIP or no compression.");
            case 5: throw new ModelLoadException("EXR PXR24 compression is not supported. Re-save the file with ZIP or no compression.");
            case 6:
            case 7: throw new ModelLoadException("EXR B44 compression is not supported. Re-save the file with ZIP or no compression.");
            case 8:
            case 9: throw new ModelLoadException("EXR DWA compression is not supported. Re-save the file with ZIP or no compression.");
            default: throw new ModelLoadException($"Unknown EXR compression type {compression}.");
        }

        int blockCount = (height + linesPerBlock - 1) / linesPerBlock;
        if (pos + (long)blockCount * 8 > data.Length) throw new ModelLoadException("Corrupt OpenEXR offset table.");
        var offsets = new long[blockCount];
        for (int i = 0; i < blockCount; i++)
        {
            ulong off = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8));
            pos += 8;
            if (off > (ulong)data.Length) throw new ModelLoadException("Corrupt OpenEXR block offset.");
            offsets[i] = (long)off;
        }

        // Channel lookup for the pixels we need.
        var chanIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int rIdx = -1, gIdx = -1, bIdx = -1, aIdx = -1, yIdx = -1;
        for (int c = 0; c < channels.Count; c++)
        {
            string cn = channels[c].Name;
            if (cn.Equals("R", StringComparison.OrdinalIgnoreCase) && rIdx < 0) rIdx = c;
            else if (cn.Equals("G", StringComparison.OrdinalIgnoreCase) && gIdx < 0) gIdx = c;
            else if (cn.Equals("B", StringComparison.OrdinalIgnoreCase) && bIdx < 0) bIdx = c;
            else if (cn.Equals("A", StringComparison.OrdinalIgnoreCase) && aIdx < 0) aIdx = c;
            else if (cn.Equals("Y", StringComparison.OrdinalIgnoreCase) && yIdx < 0) yIdx = c;
        }
        if (rIdx < 0 && yIdx < 0)
            throw new ModelLoadException("OpenEXR file has no R/G/B or Y channels.");
        bool useLuma = rIdx < 0;

        var rgba = new float[width * height * 4];
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 1f;

        int linesDone = 0;
        for (int block = 0; block < blockCount; block++)
        {
            long off = offsets[block];
            if (off < 0 || off + 8 > data.Length) throw new ModelLoadException("Corrupt OpenEXR block offset.");
            int bp = (int)off;
            int blockY = ReadI32(data, ref bp);
            int packedSize = ReadI32(data, ref bp);
            if (packedSize < 0 || bp + packedSize > data.Length) throw new ModelLoadException("Corrupt OpenEXR scanline block.");

            int linesInBlock = Math.Min(linesPerBlock, height - block * linesPerBlock);
            if (linesInBlock <= 0) linesInBlock = Math.Min(linesPerBlock, height - linesDone);
            // Uncompressed size for the lines actually present in this block.
            int rawSize = 0;
            for (int l = 0; l < linesInBlock; l++)
                foreach (var ch in channels)
                    rawSize += ((width + ch.XSampling - 1) / ch.XSampling) * ch.BytesPerSample;

            byte[] raw;
            if (compression == 0)
            {
                if (packedSize < rawSize) throw new ModelLoadException("Truncated OpenEXR scanline block.");
                raw = new byte[rawSize];
                Buffer.BlockCopy(data, bp, raw, 0, rawSize);
            }
            else if (compression == 4 && packedSize >= rawSize && packedSize == rawSize)
            {
                // PIZ falls back to storing the raw block when compression does not shrink it.
                raw = new byte[rawSize];
                Buffer.BlockCopy(data, bp, raw, 0, rawSize);
            }
            else if (compression == 4)
            {
                foreach (var ch in channels)
                {
                    if (ch.XSampling != 1 || ch.YSampling != 1)
                        throw new ModelLoadException("Subsampled OpenEXR channels are not supported.");
                }
                var wordCounts = new int[channels.Count];
                for (int c = 0; c < channels.Count; c++) wordCounts[c] = channels[c].BytesPerSample / 2;
                raw = PizDecoder.Decompress(data, bp, packedSize, width, linesInBlock, wordCounts);
                if (raw.Length != rawSize) throw new ModelLoadException("Corrupt PIZ block size.");
            }
            else
            {
                byte[] inflated;
                try
                {
                    using var input = new MemoryStream(data, bp, packedSize, writable: false);
                    using var z = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream(rawSize);
                    z.CopyTo(output);
                    inflated = output.ToArray();
                }
                catch (Exception ex)
                {
                    throw new ModelLoadException($"Could not decompress OpenEXR scanline block: {ex.Message}", ex);
                }
                if (inflated.Length < rawSize) throw new ModelLoadException("Truncated OpenEXR scanline block after decompression.");
                PredictorDecode(inflated, rawSize);
                raw = ReorderDecode(inflated, rawSize);
            }

            int rp = 0;
            for (int l = 0; l < linesInBlock; l++)
            {
                // Scanline y coordinate stored in the block header is the y of its first line.
                int fileY = blockY + l;
                int row = fileY - yMin;
                if (row < 0 || row >= height)
                    throw new ModelLoadException("OpenEXR scanline lies outside the data window.");

                for (int c = 0; c < channels.Count; c++)
                {
                    var ch = channels[c];
                    int count = (width + ch.XSampling - 1) / ch.XSampling;
                    bool used = c == rIdx || c == gIdx || c == bIdx || c == aIdx || c == yIdx;
                    int sampleBytes = ch.BytesPerSample;
                    if (rp + count * sampleBytes > raw.Length)
                        throw new ModelLoadException("OpenEXR scanline data is truncated.");
                    if (used)
                    {
                        int rowBase = row * width * 4;
                        for (int x = 0; x < width; x++)
                        {
                            int srcX = x / ch.XSampling;
                            if (srcX >= count) srcX = count - 1;
                            int sp = rp + srcX * sampleBytes;
                            float value = ReadSample(raw, sp, ch.PixelType);
                            int di = rowBase + x * 4;
                            if (c == rIdx) rgba[di] = value;
                            else if (c == gIdx) rgba[di + 1] = value;
                            else if (c == bIdx) rgba[di + 2] = value;
                            else if (c == aIdx) rgba[di + 3] = value;
                            else if (c == yIdx && useLuma)
                            {
                                rgba[di] = value; rgba[di + 1] = value; rgba[di + 2] = value;
                            }
                        }
                    }
                    rp += count * sampleBytes;
                }
            }
            linesDone += linesInBlock;
        }

        _ = chanIndex;
        return (width, height, rgba);
    }

    private static float ReadSample(byte[] raw, int offset, int pixelType)
    {
        switch (pixelType)
        {
            case 1: // HALF
                return (float)BinaryPrimitives.ReadHalfLittleEndian(raw.AsSpan(offset, 2));
            case 2: // FLOAT
                return BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(offset, 4));
            case 0: // UINT
            default:
                return BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(offset, 4));
        }
    }

    private static void PredictorDecode(byte[] data, int count)
    {
        for (int i = 1; i < count; i++)
        {
            int d = data[i] + data[i - 1] - 128;
            data[i] = (byte)d;
        }
    }

    private static byte[] ReorderDecode(byte[] src, int size)
    {
        var dst = new byte[size];
        int half = (size + 1) / 2;
        int t1 = 0, t2 = half, s = 0;
        while (s < size)
        {
            dst[s++] = src[t1++];
            if (s < size) dst[s++] = src[t2++];
        }
        return dst;
    }

    private static List<Channel> ParseChannels(byte[] data, ref int pos, int end)
    {
        var list = new List<Channel>();
        while (pos < end)
        {
            string name = ReadCString(data, ref pos);
            if (name.Length == 0) break;
            if (pos + 16 > end) throw new ModelLoadException("Corrupt OpenEXR channel list.");
            int pixelType = ReadI32(data, ref pos);
            pos += 4; // pLinear + 3 reserved bytes
            int xSampling = ReadI32(data, ref pos);
            int ySampling = ReadI32(data, ref pos);
            if (xSampling <= 0) xSampling = 1;
            if (ySampling <= 0) ySampling = 1;
            if (pixelType < 0 || pixelType > 2) throw new ModelLoadException("Unsupported OpenEXR channel type.");
            list.Add(new Channel { Name = name, PixelType = pixelType, XSampling = xSampling, YSampling = ySampling });
        }
        return list;
    }

    private static int ReadI32(byte[] data, ref int pos)
    {
        if (pos + 4 > data.Length) throw new ModelLoadException("Unexpected end of OpenEXR data.");
        int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4));
        pos += 4;
        return v;
    }

    private static string ReadCString(byte[] data, ref int pos)
    {
        int start = pos;
        while (pos < data.Length && data[pos] != 0) pos++;
        if (pos >= data.Length) throw new ModelLoadException("Unexpected end of OpenEXR header.");
        string s = Encoding.ASCII.GetString(data, start, pos - start);
        pos++; // skip the terminator
        return s;
    }
}
