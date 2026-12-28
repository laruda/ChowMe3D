using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Prepares animations for export with real tangents and computes the tangent arrays used by the GLB and FBX
/// exporters. Tangents are expressed in value units per second, as glTF CUBICSPLINE expects.
/// </summary>
public static class AnimationCurveExport
{
    /// <summary>
    /// Bakes animations that curves cannot hold. Without real tangents every non-linear animation is resampled to
    /// linear keys at its own FPS. With real tangents only unsupported data is baked (Euler or progressive rotation,
    /// mixed step channels and non-linear morph channels); other curves keep their keys and tangents.
    /// </summary>
    public static IReadOnlyList<AnimationData>? Prepare(IReadOnlyList<AnimationData>? animations, bool realTangents)
    {
        if (animations == null) return null;
        var result = new List<AnimationData>(animations.Count);
        foreach (var anim in animations)
        {
            if (!realTangents)
            {
                result.Add(BakeLinear(anim));
                continue;
            }
            result.Add(PrepareRealTangents(anim));
        }
        return result;
    }

    private static AnimationData BakeLinear(AnimationData anim)
    {
        if (!AnimationSampler.RequiresBake(anim)) return anim;
        double fps = anim.Fps > 0 ? anim.Fps : anim.TicksPerSecond > 0 ? anim.TicksPerSecond : 30;
        return AnimationRetargeter.Resample(anim, 0, 0, fps) ?? anim;
    }

    private static AnimationData PrepareRealTangents(AnimationData anim)
    {
        if (!AnimationSampler.RequiresBake(anim)) return anim;
        // Morph curves are written as sampled linear weights; non-linear morphs fall back to a linear bake.
        foreach (var mc in anim.MorphChannels)
            if (mc.Keys.Any(k => k.Interpolation != KeyInterpolation.Linear || k.AutoTangent || k.WeightedTangent))
                return BakeLinear(anim);
        foreach (var ch in anim.Channels)
        {
            if (MixesStep(ch.PositionKeys) || MixesStep(ch.ScalingKeys)) return BakeLinear(anim);
            if (ch.RotationKeys.Length > 0 && ch.RotationKeys.Any(k => k.Interpolation == KeyInterpolation.Cubic))
                return BakeLinear(anim);
            if (ch.RotationKeys.Length > 0 && ch.RotationKeys.Any(k => k.Interpolation != KeyInterpolation.Linear)
                && !ch.RotationKeys.All(k => k.Interpolation == KeyInterpolation.Step))
                return BakeLinear(anim);
        }
        bool needsRotationBake = anim.Channels.Any(ch =>
            (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
            || (ch.RotationMode == RotationMode.ProgressiveQuaternion && ch.ProgressionKeys.Length > 0));
        if (!needsRotationBake) return anim;

        var copy = AnimationCloner.Clone(anim);
        double fps = anim.Fps > 0 ? anim.Fps : anim.TicksPerSecond > 0 ? anim.TicksPerSecond : 30;
        fps = Math.Clamp(fps, 1, 240);
        double tps = anim.TicksPerSecond > 0 ? anim.TicksPerSecond : fps;
        foreach (var ch in copy.Channels)
        {
            bool euler = ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0;
            bool progressive = ch.RotationMode == RotationMode.ProgressiveQuaternion && ch.ProgressionKeys.Length > 0;
            if (!euler && !progressive) continue;
            int frames = Math.Max(1, (int)Math.Ceiling(anim.Duration * fps - 1e-6));
            var keys = new QuaternionKeyData[frames + 1];
            for (int f = 0; f <= frames; f++)
            {
                double time = Math.Min(anim.Duration, f / fps) * tps;
                keys[f] = new QuaternionKeyData { Time = time, Value = AnimationSampler.SampleRotation(ch, time) };
            }
            ch.RotationMode = RotationMode.Quaternion;
            ch.EulerKeys = Array.Empty<VectorKeyData>();
            ch.ProgressionKeys = Array.Empty<ScalarKeyData>();
            ch.RotationKeys = keys;
        }
        return copy;
    }

    private static bool MixesStep(VectorKeyData[] keys) =>
        keys.Any(k => k.Interpolation == KeyInterpolation.Step) && keys.Any(k => k.Interpolation != KeyInterpolation.Step);

    /// <summary>True when every key of a vector channel holds its value (STEP sampler).</summary>
    public static bool AllStep(VectorKeyData[] keys) => keys.Length > 0 && keys.All(k => k.Interpolation == KeyInterpolation.Step);

    /// <summary>True when a vector channel needs a cubic sampler (any cubic key).</summary>
    public static bool HasCubic(VectorKeyData[] keys) => keys.Any(k => k.Interpolation == KeyInterpolation.Cubic);

    /// <summary>Incoming and outgoing tangents of every key of one axis, in value units per second.</summary>
    public static void VectorTangents(VectorKeyData[] keys, double ticksPerSecond, int axis, out double[] inTangents, out double[] outTangents)
    {
        int count = keys.Length;
        inTangents = new double[count];
        outTangents = new double[count];
        double tps = ticksPerSecond > 1e-9 ? ticksPerSecond : 1.0;
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                var prev = keys[i - 1];
                if (prev.Interpolation == KeyInterpolation.Cubic)
                {
                    var key = keys[i];
                    Vector3 t = key.AutoTangent ? AnimationSampler.AutoTangent(keys, i) : key.InTangent;
                    double w = double.IsFinite(key.InWeight) ? key.InWeight : 1.0;
                    inTangents[i] = Axis(t, axis) * w * tps;
                }
                else if (prev.Interpolation == KeyInterpolation.Linear)
                {
                    double dt = keys[i].Time - prev.Time;
                    if (dt > 1e-12) inTangents[i] = (Axis(keys[i].Value, axis) - Axis(prev.Value, axis)) / dt * tps;
                }
            }
            if (i < count - 1)
            {
                var key = keys[i];
                if (key.Interpolation == KeyInterpolation.Cubic)
                {
                    Vector3 t = key.AutoTangent ? AnimationSampler.AutoTangent(keys, i) : key.OutTangent;
                    double w = double.IsFinite(key.OutWeight) ? key.OutWeight : 1.0;
                    outTangents[i] = Axis(t, axis) * w * tps;
                }
                else if (key.Interpolation == KeyInterpolation.Linear)
                {
                    double dt = keys[i + 1].Time - key.Time;
                    if (dt > 1e-12) outTangents[i] = (Axis(keys[i + 1].Value, axis) - Axis(key.Value, axis)) / dt * tps;
                }
            }
        }
    }

    private static double Axis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
}
