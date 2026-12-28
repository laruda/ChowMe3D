using System.Numerics;

namespace Chowme.Core;

/// <summary>Summary of the pose difference between two animation clips.</summary>
public sealed class AnimationComparison
{
    public int Samples { get; set; }
    public int NodesCompared { get; set; }
    public double MeanRotationDeg { get; set; }
    public double MaxRotationDeg { get; set; }
    public double MeanPosition { get; set; }
    public double MaxPosition { get; set; }
    public bool Identical => MaxRotationDeg < 1e-4 && MaxPosition < 1e-6;
}

/// <summary>Compares two clips sampled at normalized time, useful after retargeting or to find duplicate clips.</summary>
public static class AnimationComparer
{
    public static AnimationComparison Compare(AnimationData a, AnimationData b, int samples = 24)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        samples = Math.Clamp(samples, 2, 240);

        var channelsA = a.Channels.Where(c => c.NodeIndex >= 0).GroupBy(c => c.NodeIndex).ToDictionary(g => g.Key, g => g.Last());
        var channelsB = b.Channels.Where(c => c.NodeIndex >= 0).GroupBy(c => c.NodeIndex).ToDictionary(g => g.Key, g => g.Last());
        var nodes = channelsA.Keys.Union(channelsB.Keys).OrderBy(n => n).ToList();

        double meanRot = 0, maxRot = 0, meanPos = 0, maxPos = 0;
        int rotCount = 0, posCount = 0;
        foreach (int node in nodes)
        {
            channelsA.TryGetValue(node, out var ca);
            channelsB.TryGetValue(node, out var cb);
            bool hasRot = (ca != null && AnimationSampler.HasRotation(ca)) || (cb != null && AnimationSampler.HasRotation(cb));
            bool hasPos = (ca?.PositionKeys.Length ?? 0) > 0 || (cb?.PositionKeys.Length ?? 0) > 0;
            for (int s = 0; s < samples; s++)
            {
                double u = samples == 1 ? 0 : (double)s / (samples - 1);
                if (hasRot)
                {
                    Quaternion qa = SampleRotation(ca, u);
                    Quaternion qb = SampleRotation(cb, u);
                    double deg = QuaternionAngleDegrees(qa, qb);
                    meanRot += deg;
                    maxRot = Math.Max(maxRot, deg);
                    rotCount++;
                }
                if (hasPos)
                {
                    Vector3 pa = SampleVector(ca, u);
                    Vector3 pb = SampleVector(cb, u);
                    double d = Vector3.Distance(pa, pb);
                    meanPos += d;
                    maxPos = Math.Max(maxPos, d);
                    posCount++;
                }
            }
        }

        return new AnimationComparison
        {
            Samples = samples,
            NodesCompared = nodes.Count,
            MeanRotationDeg = rotCount > 0 ? meanRot / rotCount : 0,
            MaxRotationDeg = maxRot,
            MeanPosition = posCount > 0 ? meanPos / posCount : 0,
            MaxPosition = maxPos
        };
    }

    private static Quaternion SampleRotation(AnimationChannelData? ch, double u)
    {
        if (ch == null || !AnimationSampler.HasRotation(ch)) return Quaternion.Identity;
        return AnimationSampler.SampleRotation(ch, u * AnimationSampler.RotationEndTime(ch));
    }

    private static Vector3 SampleVector(AnimationChannelData? ch, double u)
    {
        if (ch == null || ch.PositionKeys.Length == 0) return Vector3.Zero;
        var keys = ch.PositionKeys;
        double end = Math.Max(keys[^1].Time, 1e-9);
        return AnimationSampler.SampleVector(keys, u * end);
    }

    private static Quaternion Safe(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }

    private static double QuaternionAngleDegrees(Quaternion a, Quaternion b)
    {
        a = Safe(a);
        b = Safe(b);
        var diff = Quaternion.Normalize(a * Quaternion.Conjugate(b));
        float sinHalf = MathF.Sqrt(diff.X * diff.X + diff.Y * diff.Y + diff.Z * diff.Z);
        float cosHalf = MathF.Abs(diff.W);
        return 2.0 * Math.Atan2(sinHalf, cosHalf) * 180.0 / Math.PI;
    }
}
