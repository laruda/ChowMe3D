using System;
using System.Threading.Tasks;

namespace Chowme.Rendering;

/// <summary>Minimal BC7 encoder using mode 6 (one subset, RGBA 7-bit endpoints + p-bits, 4-bit indices).</summary>
public static class Bc7Encoder
{
    private static readonly int[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    /// <summary>Compresses an RGBA8 image to BC7 blocks (16 bytes per 4x4 block). Refine adds a least-squares endpoint refinement pass.</summary>
    public static byte[] Encode(byte[] rgba, int width, int height, bool refine = false)
    {
        if (width <= 0 || height <= 0) return Array.Empty<byte>();
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        var output = new byte[blocksX * blocksY * 16];
        int rgbaLen = rgba.Length;
        Parallel.For(0, blocksY, by =>
        {
            var pixels = new float[16 * 4];
            for (int bx = 0; bx < blocksX; bx++)
            {
                int p = 0;
                for (int py = 0; py < 4; py++)
                {
                    int y = Math.Min(height - 1, by * 4 + py);
                    int row = y * width * 4;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = Math.Min(width - 1, bx * 4 + px);
                        int src = row + x * 4;
                        if (src + 3 < rgbaLen)
                        {
                            pixels[p++] = rgba[src];
                            pixels[p++] = rgba[src + 1];
                            pixels[p++] = rgba[src + 2];
                            pixels[p++] = rgba[src + 3];
                        }
                        else
                        {
                            pixels[p++] = 0f; pixels[p++] = 0f; pixels[p++] = 0f; pixels[p++] = 255f;
                        }
                    }
                }
                EncodeBlock(pixels, output, (by * blocksX + bx) * 16, refine);
            }
        });
        return output;
    }

    /// <summary>Quantizes endpoint floats to 7-bit values with one shared p-bit per endpoint (chooses the best of the 4 combinations).</summary>
    private static void QuantizeEndpoints(ReadOnlySpan<float> e0, ReadOnlySpan<float> e1,
        Span<int> q0, Span<int> q1, Span<int> r0, Span<int> r1, Span<int> pbits)
    {
        float bestErr = float.MaxValue;
        int bp0 = 0, bp1 = 0;
        for (int combo = 0; combo < 4; combo++)
        {
            int p0 = combo & 1, p1 = (combo >> 1) & 1;
            float err = 0f;
            for (int c = 0; c < 4; c++)
            {
                int nq0 = Math.Clamp((int)MathF.Round((e0[c] - p0) * 0.5f), 0, 127);
                int nq1 = Math.Clamp((int)MathF.Round((e1[c] - p1) * 0.5f), 0, 127);
                float d0 = ((nq0 << 1) | p0) - e0[c];
                float d1 = ((nq1 << 1) | p1) - e1[c];
                err += d0 * d0 + d1 * d1;
            }
            if (err < bestErr) { bestErr = err; bp0 = p0; bp1 = p1; }
        }
        pbits[0] = bp0;
        pbits[1] = bp1;
        for (int c = 0; c < 4; c++)
        {
            q0[c] = Math.Clamp((int)MathF.Round((e0[c] - bp0) * 0.5f), 0, 127);
            q1[c] = Math.Clamp((int)MathF.Round((e1[c] - bp1) * 0.5f), 0, 127);
            r0[c] = (q0[c] << 1) | bp0;
            r1[c] = (q1[c] << 1) | bp1;
        }
    }

    private static long AssignIndices(float[] pixels, Span<int> r0, Span<int> r1, Span<int> idx)
    {
        float d0 = r1[0] - r0[0], d1 = r1[1] - r0[1], d2 = r1[2] - r0[2], d3 = r1[3] - r0[3];
        float lenSq = d0 * d0 + d1 * d1 + d2 * d2 + d3 * d3;
        long totalError = 0;
        for (int i = 0; i < 16; i++)
        {
            int guess = 0;
            if (lenSq > 1e-6f)
            {
                float t = ((pixels[i * 4] - r0[0]) * d0 + (pixels[i * 4 + 1] - r0[1]) * d1
                         + (pixels[i * 4 + 2] - r0[2]) * d2 + (pixels[i * 4 + 3] - r0[3]) * d3) / lenSq;
                guess = Math.Clamp((int)MathF.Round(t * 15f), 0, 15);
            }
            int bestK = guess;
            long bestErr = long.MaxValue;
            int lo = Math.Max(0, guess - 2), hi = Math.Min(15, guess + 2);
            for (int k = lo; k <= hi; k++)
            {
                int w = Weights4[k];
                long e0 = (((64 - w) * r0[0] + w * r1[0] + 32) >> 6) - (int)pixels[i * 4];
                long e1 = (((64 - w) * r0[1] + w * r1[1] + 32) >> 6) - (int)pixels[i * 4 + 1];
                long e2 = (((64 - w) * r0[2] + w * r1[2] + 32) >> 6) - (int)pixels[i * 4 + 2];
                long e3 = (((64 - w) * r0[3] + w * r1[3] + 32) >> 6) - (int)pixels[i * 4 + 3];
                long e = e0 * e0 + e1 * e1 + e2 * e2 + e3 * e3;
                if (e < bestErr) { bestErr = e; bestK = k; }
            }
            idx[i] = bestK;
            totalError += bestErr;
        }
        return totalError;
    }

    private static void EncodeBlock(float[] pixels, byte[] output, int outPos, bool refine)
    {
        Span<float> mean = stackalloc float[4];
        for (int i = 0; i < 16; i++)
        {
            mean[0] += pixels[i * 4];
            mean[1] += pixels[i * 4 + 1];
            mean[2] += pixels[i * 4 + 2];
            mean[3] += pixels[i * 4 + 3];
        }
        mean[0] /= 16f; mean[1] /= 16f; mean[2] /= 16f; mean[3] /= 16f;

        // Covariance and principal axis (power iteration).
        Span<float> cov = stackalloc float[16];
        for (int i = 0; i < 16; i++)
        {
            float a0 = pixels[i * 4] - mean[0];
            float a1 = pixels[i * 4 + 1] - mean[1];
            float a2 = pixels[i * 4 + 2] - mean[2];
            float a3 = pixels[i * 4 + 3] - mean[3];
            cov[0] += a0 * a0; cov[1] += a0 * a1; cov[2] += a0 * a2; cov[3] += a0 * a3;
            cov[5] += a1 * a1; cov[6] += a1 * a2; cov[7] += a1 * a3;
            cov[10] += a2 * a2; cov[11] += a2 * a3;
            cov[15] += a3 * a3;
        }
        cov[4] = cov[1]; cov[8] = cov[2]; cov[9] = cov[6];
        cov[12] = cov[3]; cov[13] = cov[7]; cov[14] = cov[11];

        Span<float> axis = stackalloc float[4];
        int maxCh = 0;
        for (int c = 1; c < 4; c++) if (cov[c * 5] > cov[maxCh * 5]) maxCh = c;
        axis[maxCh] = 1f;
        for (int it = 0; it < 6; it++)
        {
            float n0 = cov[0] * axis[0] + cov[1] * axis[1] + cov[2] * axis[2] + cov[3] * axis[3];
            float n1 = cov[4] * axis[0] + cov[5] * axis[1] + cov[6] * axis[2] + cov[7] * axis[3];
            float n2 = cov[8] * axis[0] + cov[9] * axis[1] + cov[10] * axis[2] + cov[11] * axis[3];
            float n3 = cov[12] * axis[0] + cov[13] * axis[1] + cov[14] * axis[2] + cov[15] * axis[3];
            float len = MathF.Sqrt(n0 * n0 + n1 * n1 + n2 * n2 + n3 * n3);
            if (len < 1e-9f) { axis[0] = 1f; axis[1] = 0f; axis[2] = 0f; axis[3] = 0f; break; }
            axis[0] = n0 / len; axis[1] = n1 / len; axis[2] = n2 / len; axis[3] = n3 / len;
        }

        float minProj = float.MaxValue, maxProj = float.MinValue;
        for (int i = 0; i < 16; i++)
        {
            float proj = (pixels[i * 4] - mean[0]) * axis[0] + (pixels[i * 4 + 1] - mean[1]) * axis[1]
                       + (pixels[i * 4 + 2] - mean[2]) * axis[2] + (pixels[i * 4 + 3] - mean[3]) * axis[3];
            if (proj < minProj) minProj = proj;
            if (proj > maxProj) maxProj = proj;
        }

        Span<int> q0 = stackalloc int[4];
        Span<int> q1 = stackalloc int[4];
        Span<int> r0 = stackalloc int[4];
        Span<int> r1 = stackalloc int[4];
        Span<int> pbits = stackalloc int[2];
        bool flat = maxProj - minProj < 1e-5f;
        Span<float> ep0 = stackalloc float[4];
        Span<float> ep1 = stackalloc float[4];
        for (int c = 0; c < 4; c++)
        {
            ep0[c] = flat ? mean[c] : Math.Clamp(mean[c] + axis[c] * minProj, 0f, 255f);
            ep1[c] = flat ? mean[c] : Math.Clamp(mean[c] + axis[c] * maxProj, 0f, 255f);
        }
        QuantizeEndpoints(ep0, ep1, q0, q1, r0, r1, pbits);

        Span<int> idx = stackalloc int[16];
        long error = AssignIndices(pixels, r0, r1, idx);

        if (refine)
        {
            // Least-squares endpoint refit using the current index weights, with shared p-bits.
            Span<float> refE0 = stackalloc float[4];
            Span<float> refE1 = stackalloc float[4];
            float a00 = 0f, a01 = 0f, a11 = 0f;
            for (int i = 0; i < 16; i++)
            {
                float t = Weights4[idx[i]] / 64f;
                float a = 1f - t, b = t;
                a00 += a * a; a01 += a * b; a11 += b * b;
            }
            float det = a00 * a11 - a01 * a01;
            Span<int> refQ0 = stackalloc int[4];
            Span<int> refQ1 = stackalloc int[4];
            Span<int> refR0 = stackalloc int[4];
            Span<int> refR1 = stackalloc int[4];
            Span<int> refP = stackalloc int[2];
            if (MathF.Abs(det) > 1e-6f)
            {
                for (int c = 0; c < 4; c++)
                {
                    float b0 = 0f, b1 = 0f;
                    for (int i = 0; i < 16; i++)
                    {
                        float t = Weights4[idx[i]] / 64f;
                        float a = 1f - t; float b = t;
                        float p = pixels[i * 4 + c];
                        b0 += a * p; b1 += b * p;
                    }
                    refE0[c] = Math.Clamp((b0 * a11 - b1 * a01) / det, 0f, 255f);
                    refE1[c] = Math.Clamp((a00 * b1 - a01 * b0) / det, 0f, 255f);
                }
                QuantizeEndpoints(refE0, refE1, refQ0, refQ1, refR0, refR1, refP);
                Span<int> refIdx = stackalloc int[16];
                long refError = AssignIndices(pixels, refR0, refR1, refIdx);
                if (refError < error)
                {
                    error = refError;
                    for (int c = 0; c < 4; c++)
                    {
                        q0[c] = refQ0[c]; q1[c] = refQ1[c];
                        r0[c] = refR0[c]; r1[c] = refR1[c];
                    }
                    pbits[0] = refP[0]; pbits[1] = refP[1];
                    for (int i = 0; i < 16; i++) idx[i] = refIdx[i];
                }
            }
        }

        // Anchor constraint for texel 0: its index must use 3 bits (0..7).
        if (idx[0] > 7)
        {
            for (int c = 0; c < 4; c++) (q0[c], q1[c]) = (q1[c], q0[c]);
            (pbits[0], pbits[1]) = (pbits[1], pbits[0]);
            for (int i = 0; i < 16; i++) idx[i] = 15 - idx[i];
        }

        // Mode 6 bit layout:
        // [0..6] mode marker 0x40, endpoints R0,R1,G0,G1,B0,B1,A0,A1 (7 bits each),
        // [63] P0, [64] P1, [65..67] index 0 (3 bits), [68..127] indices 1..15 (4 bits each).
        UInt128 bits = 0x40;
        int pos = 7;
        for (int c = 0; c < 4; c++)
        {
            bits |= (UInt128)(uint)(q0[c] & 0x7F) << pos;
            pos += 7;
            bits |= (UInt128)(uint)(q1[c] & 0x7F) << pos;
            pos += 7;
        }
        bits |= (UInt128)(uint)(pbits[0] & 1) << pos;
        bits |= (UInt128)(uint)(pbits[1] & 1) << (pos + 1);
        pos += 2;
        bits |= (UInt128)(uint)(idx[0] & 0x7) << pos;
        pos += 3;
        for (int i = 1; i < 16; i++)
        {
            bits |= (UInt128)(uint)(idx[i] & 0xF) << pos;
            pos += 4;
        }
        for (int i = 0; i < 16; i++)
            output[outPos + i] = (byte)(bits >> (i * 8));
    }
}
