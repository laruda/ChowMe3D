using System.Buffers.Binary;

namespace Chowme.Core;

/// <summary>
/// OpenEXR PIZ chunk decoder: range-compressed 16-bit data with Huffman and 2D Haar wavelet
/// transforms (port of the OpenEXR reference algorithm, BSD-3-Clause).
/// </summary>
internal static class PizDecoder
{
    private const int BitmapSize = 8192; // 65536 bits
    private const int HufEncSize = (1 << 16) + 1;
    private const int HufDecBits = 14;
    private const int HufDecSize = 1 << HufDecBits;
    private const int HufDecMask = HufDecSize - 1;
    private const int ShortZeroCodeRun = 59;
    private const int LongZeroCodeRun = 63;
    private const int ShortestLongRun = 2 + LongZeroCodeRun - ShortZeroCodeRun;
    private const int LongestLongRun = 255 + ShortestLongRun;

    /// <summary>
    /// Full PIZ block decompression. <paramref name="wordCounts"/> holds the number of 16-bit words
    /// per pixel for each channel (1 for HALF, 2 for FLOAT/UINT), in header order.
    /// </summary>
    public static byte[] Decompress(byte[] src, int srcStart, int packedSize, int width, int scanLines, int[] wordCounts)
    {
        if (scanLines <= 0 || width <= 0 || wordCounts.Length == 0) return Array.Empty<byte>();
        int totalWords = 0;
        foreach (int wc in wordCounts) totalWords += width * scanLines * wc;
        int rawSize = totalWords * 2;

        int sp = srcStart;
        int end = srcStart + packedSize;
        if (packedSize < 4) throw new ModelLoadException("Corrupt PIZ block.");
        int minNonZero = BinaryPrimitives.ReadUInt16LittleEndian(src.AsSpan(sp, 2)); sp += 2;
        int maxNonZero = BinaryPrimitives.ReadUInt16LittleEndian(src.AsSpan(sp, 2)); sp += 2;
        if (maxNonZero >= BitmapSize) throw new ModelLoadException("Corrupt PIZ bitmap.");
        var bitmap = new byte[BitmapSize];
        if (minNonZero <= maxNonZero)
        {
            int n = maxNonZero - minNonZero + 1;
            if (sp + n > end) throw new ModelLoadException("Corrupt PIZ bitmap.");
            Buffer.BlockCopy(src, sp, bitmap, minNonZero, n);
            sp += n;
        }

        var lut = new ushort[65536];
        int k = 0;
        for (int i = 0; i < 65536; i++)
        {
            if (i == 0 || (bitmap[i >> 3] & (1 << (i & 7))) != 0) lut[k++] = (ushort)i;
        }
        ushort maxValue = (ushort)(k - 1);

        if (sp + 4 > end) throw new ModelLoadException("Corrupt PIZ block (missing Huffman size).");
        int hufBytes = BinaryPrimitives.ReadInt32LittleEndian(src.AsSpan(sp, 4)); sp += 4;
        if (hufBytes < 0 || sp + hufBytes > end) throw new ModelLoadException("Corrupt PIZ block (bad Huffman size).");

        var words = new ushort[totalWords];
        HuffmanDecompress(src, sp, hufBytes, words, totalWords);

        // 2D Haar wavelet decode: each 16-bit lane of a pixel forms its own nx x ny image.
        int offset = 0;
        foreach (int wc in wordCounts)
        {
            for (int j = 0; j < wc; j++)
                Wav2Decode(words, offset + j, width, wc, scanLines, wc * width, maxValue);
            offset += width * scanLines * wc; // words per channel block
            if (offset > totalWords) throw new ModelLoadException("Corrupt PIZ channel layout.");
        }

        // Expand the range-compressed values.
        for (int i = 0; i < totalWords; i++) words[i] = lut[words[i]];

        // Rearrange into the scanline-interleaved byte layout: for each line, each channel, the
        // channel's words for that line (little endian).
        var raw = new byte[rawSize];
        int rp = 0;
        int channelBase = 0;
        int[] chanOffsets = new int[wordCounts.Length];
        for (int c = 0; c < wordCounts.Length; c++)
        {
            chanOffsets[c] = channelBase;
            channelBase += width * scanLines * wordCounts[c];
        }
        for (int y = 0; y < scanLines; y++)
        {
            for (int c = 0; c < wordCounts.Length; c++)
            {
                int wc = wordCounts[c];
                int srcWord = chanOffsets[c] + y * width * wc;
                int count = width * wc;
                for (int i = 0; i < count; i++)
                {
                    ushort v = words[srcWord + i];
                    raw[rp++] = (byte)(v & 0xFF);
                    raw[rp++] = (byte)(v >> 8);
                }
            }
        }
        return raw;
    }

    private static void Wdec14(ushort l, ushort h, out ushort a, out ushort b)
    {
        short ls = unchecked((short)l);
        short hs = unchecked((short)h);
        int hi = hs;
        int ai = ls + (hi & 1) + (hi >> 1);
        short aS = unchecked((short)ai);
        short bS = unchecked((short)(ai - hi));
        a = unchecked((ushort)aS);
        b = unchecked((ushort)bS);
    }

    private static void Wdec16(ushort l, ushort h, out ushort a, out ushort b)
    {
        int m = l;
        int d = h;
        int bb = (m - (d >> 1)) & 0xFFFF;
        int aa = (d + bb - 32768) & 0xFFFF;
        b = (ushort)bb;
        a = (ushort)aa;
    }

    private static void Wav2Decode(ushort[] arr, int baseIdx, int nx, int ox, int ny, int oy, ushort mx)
    {
        bool w14 = mx < (1 << 14);
        int n = Math.Min(nx, ny);
        int p = 1;
        while (p <= n) p <<= 1;
        p >>= 1;
        int p2 = p;
        p >>= 1;

        while (p >= 1)
        {
            int oy1 = oy * p;
            int oy2 = oy * p2;
            int ox1 = ox * p;
            int ox2 = ox * p2;
            int py = baseIdx;
            int ey = baseIdx + oy * (ny - p2);
            for (; py <= ey; py += oy2)
            {
                int px = py;
                int ex = py + ox * (nx - p2);
                for (; px <= ex; px += ox2)
                {
                    int p01 = px + ox1;
                    int p10 = px + oy1;
                    int p11 = p10 + ox1;
                    if (w14)
                    {
                        Wdec14(arr[px], arr[p10], out ushort i00, out ushort i10);
                        Wdec14(arr[p01], arr[p11], out ushort i01, out ushort i11);
                        Wdec14(i00, i01, out ushort o00, out ushort o01);
                        Wdec14(i10, i11, out ushort o10, out ushort o11);
                        arr[px] = o00; arr[p01] = o01; arr[p10] = o10; arr[p11] = o11;
                    }
                    else
                    {
                        Wdec16(arr[px], arr[p10], out ushort i00, out ushort i10);
                        Wdec16(arr[p01], arr[p11], out ushort i01, out ushort i11);
                        Wdec16(i00, i01, out ushort o00, out ushort o01);
                        Wdec16(i10, i11, out ushort o10, out ushort o11);
                        arr[px] = o00; arr[p01] = o01; arr[p10] = o10; arr[p11] = o11;
                    }
                }
                if ((nx & p) != 0)
                {
                    int p10 = px + oy1;
                    ushort i00;
                    if (w14)
                    {
                        Wdec14(arr[px], arr[p10], out i00, out ushort o10);
                        arr[p10] = o10;
                    }
                    else
                    {
                        Wdec16(arr[px], arr[p10], out i00, out ushort o10);
                        arr[p10] = o10;
                    }
                    arr[px] = i00;
                }
            }
            if ((ny & p) != 0)
            {
                int px = py;
                int ex = py + ox * (nx - p2);
                for (; px <= ex; px += ox2)
                {
                    int p01 = px + ox1;
                    ushort i00;
                    if (w14)
                    {
                        Wdec14(arr[px], arr[p01], out i00, out ushort o01);
                        arr[p01] = o01;
                    }
                    else
                    {
                        Wdec16(arr[px], arr[p01], out i00, out ushort o01);
                        arr[p01] = o01;
                    }
                    arr[px] = i00;
                }
            }
            p2 = p;
            p >>= 1;
        }
    }

    // ------------------------------------------------------------------ Huffman

    private static int HufLength(ulong code) => (int)(code & 63);
    private static ulong HufCode(ulong code) => code >> 6;

    private static void HuffmanDecompress(byte[] src, int start, int nCompressed, ushort[] output, int nRaw)
    {
        if (nCompressed < 20)
        {
            if (nRaw != 0) throw new ModelLoadException("Corrupt PIZ Huffman block.");
            return;
        }
        int im = BinaryPrimitives.ReadInt32LittleEndian(src.AsSpan(start, 4));
        int iM = BinaryPrimitives.ReadInt32LittleEndian(src.AsSpan(start + 4, 4));
        // tableLength (start+8) is informational.
        long nBits = BinaryPrimitives.ReadUInt32LittleEndian(src.AsSpan(start + 12, 4));
        if (im < 0 || iM < 0 || im >= HufEncSize || iM >= HufEncSize || im > iM)
            throw new ModelLoadException("Corrupt PIZ Huffman header.");

        int blockEnd = start + nCompressed;
        int p = start + 20;
        long nBytes = (nBits + 7) / 8;
        if (start + 20 + nBytes > blockEnd) throw new ModelLoadException("Corrupt PIZ Huffman data.");

        // Unpack the code-length table.
        var hcode = new ulong[HufEncSize];
        int tableStart = p;
        ulong c = 0;
        int lc = 0;
        int tableLimit = blockEnd;

        ulong GetBits(int count)
        {
            while (lc < count)
            {
                if (p >= tableLimit) throw new ModelLoadException("Corrupt PIZ Huffman table.");
                c = (c << 8) | src[p++];
                lc += 8;
            }
            lc -= count;
            return (c >> lc) & ((1UL << count) - 1);
        }

        int sym = im;
        while (sym <= iM)
        {
            ulong l = GetBits(6);
            hcode[sym] = l;
            if (l == LongZeroCodeRun)
            {
                ulong zeroRun = GetBits(8) + ShortestLongRun;
                if (sym + (long)zeroRun > iM + 1) throw new ModelLoadException("Corrupt PIZ Huffman zero run.");
                for (ulong z = 0; z < zeroRun; z++) hcode[sym++] = 0;
            }
            else if (l >= ShortZeroCodeRun)
            {
                ulong zeroRun = l - ShortZeroCodeRun + 2;
                if (sym + (long)zeroRun > iM + 1) throw new ModelLoadException("Corrupt PIZ Huffman zero run.");
                for (ulong z = 0; z < zeroRun; z++) hcode[sym++] = 0;
            }
            else
            {
                sym++;
            }
        }
        _ = tableStart;

        CanonicalCodeTable(hcode);

        long remaining = blockEnd - p;
        if (nBits > 8 * remaining) throw new ModelLoadException("Corrupt PIZ Huffman bit count.");

        // Build the decoding table.
        var decLen = new int[HufDecSize];
        var decLit = new int[HufDecSize];
        var decLongs = new List<int>?[HufDecSize];
        for (int s = im; s <= iM; s++)
        {
            ulong code = HufCode(hcode[s]);
            int l = HufLength(hcode[s]);
            if (l == 0) continue;
            if ((code >> l) != 0) throw new ModelLoadException("Corrupt PIZ Huffman code table.");
            if (l > HufDecBits)
            {
                int idx = (int)(code >> (l - HufDecBits));
                if (idx < 0 || idx >= HufDecSize) throw new ModelLoadException("Corrupt PIZ Huffman code table.");
                if (decLen[idx] != 0) throw new ModelLoadException("Corrupt PIZ Huffman code table.");
                (decLongs[idx] ??= new List<int>()).Add(s);
            }
            else
            {
                int startIdx = (int)(code << (HufDecBits - l));
                int count = 1 << (HufDecBits - l);
                for (int i = 0; i < count; i++)
                {
                    int idx = startIdx + i;
                    if (idx >= HufDecSize) throw new ModelLoadException("Corrupt PIZ Huffman code table.");
                    if (decLen[idx] != 0 || decLongs[idx] != null) throw new ModelLoadException("Corrupt PIZ Huffman code table.");
                    decLen[idx] = l;
                    decLit[idx] = s;
                }
            }
        }

        // Decode the bit stream.
        int inPos = p;
        int ie = p + (int)nBytes;
        int rlc = iM;
        int outPos = 0;
        ulong bits = 0;
        int bitCount = 0;

        void EmitCode(int po)
        {
            if (po == rlc)
            {
                if (bitCount < 8)
                {
                    if (inPos >= ie) throw new ModelLoadException("Corrupt PIZ Huffman stream.");
                    bits = (bits << 8) | src[inPos++];
                    bitCount += 8;
                }
                bitCount -= 8;
                int run = (int)((bits >> bitCount) & 0xFF);
                if (outPos + run > nRaw) throw new ModelLoadException("Corrupt PIZ Huffman run.");
                if (outPos < 1) throw new ModelLoadException("Corrupt PIZ Huffman run at start.");
                ushort val = output[outPos - 1];
                for (; run > 0; run--) output[outPos++] = val;
            }
            else if (outPos < nRaw)
            {
                output[outPos++] = (ushort)po;
            }
        }

        while (inPos < ie)
        {
            bits = (bits << 8) | src[inPos++];
            bitCount += 8;
            while (bitCount >= HufDecBits)
            {
                int decOffset = (int)((bits >> (bitCount - HufDecBits)) & HufDecMask);
                if (decLen[decOffset] != 0)
                {
                    int l = decLen[decOffset];
                    if (l > bitCount) throw new ModelLoadException("Corrupt PIZ Huffman stream.");
                    bitCount -= l;
                    EmitCode(decLit[decOffset]);
                }
                else
                {
                    var longs = decLongs[decOffset];
                    if (longs == null) throw new ModelLoadException("Corrupt PIZ Huffman code.");
                    bool found = false;
                    for (int j = 0; j < longs.Count; j++)
                    {
                        int s = longs[j];
                        int l = HufLength(hcode[s]);
                        while (bitCount < l && inPos < ie)
                        {
                            bits = (bits << 8) | src[inPos++];
                            bitCount += 8;
                        }
                        if (bitCount >= l && HufCode(hcode[s]) == ((bits >> (bitCount - l)) & ((1UL << l) - 1)))
                        {
                            bitCount -= l;
                            EmitCode(s);
                            found = true;
                            break;
                        }
                    }
                    if (!found) throw new ModelLoadException("Corrupt PIZ Huffman stream.");
                }
            }
        }

        // Flush remaining bits (short codes only).
        int flush = (8 - (int)(nBits & 7)) & 7;
        bits >>= flush;
        bitCount -= flush;
        while (bitCount > 0)
        {
            if (bitCount > HufDecBits) throw new ModelLoadException("Corrupt PIZ Huffman tail.");
            int decOffset = (int)((bits << (HufDecBits - bitCount)) & HufDecMask);
            if (decLen[decOffset] == 0) throw new ModelLoadException("Corrupt PIZ Huffman tail.");
            if (decLen[decOffset] > bitCount) throw new ModelLoadException("Corrupt PIZ Huffman tail.");
            bitCount -= decLen[decOffset];
            EmitCode(decLit[decOffset]);
        }
        if (outPos != nRaw) throw new ModelLoadException($"Corrupt PIZ block: decoded {outPos} of {nRaw} samples.");
    }

    private static void CanonicalCodeTable(ulong[] hcode)
    {
        var n = new ulong[59];
        for (int i = 0; i < HufEncSize; i++)
        {
            ulong len = hcode[i];
            if (len < 59) n[len]++;
        }
        ulong c = 0;
        for (int i = 58; i > 0; --i)
        {
            ulong nc = (c + n[i]) >> 1;
            n[i] = c;
            c = nc;
        }
        for (int i = 0; i < HufEncSize; i++)
        {
            ulong l = hcode[i];
            if (l > 0) hcode[i] = l | (n[l]++ << 6);
        }
    }
}
