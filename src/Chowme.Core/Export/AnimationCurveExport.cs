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

    /// <summary>
    /// Trims an animation to [startFrame, endFrame] counted at fps (0-based; endFrame 0 means the end of the take)
    /// without resampling its curves. Keys inside the range keep their interpolation and tangents; boundary keys
    /// are added with the sampled value and the exact tangent of the original curve, so cubic, linear and step
    /// segments keep their shape. Key times start at zero. A full, empty or inverted range returns the same object.
    /// </summary>
    public static AnimationData? Trim(AnimationData anim, double startFrame, double endFrame, double fps)
    {
        if (!anim.Playable) return null;
        fps = double.IsFinite(fps) && fps > 0 ? fps : AnimationRetargeter.DefaultFps;
        fps = Math.Clamp(fps, 1, 240);
        double duration = anim.Duration;
        double start = double.IsFinite(startFrame) && startFrame > 0 ? startFrame / fps : 0;
        double end = double.IsFinite(endFrame) && endFrame > 0 ? endFrame / fps : duration;
        start = Math.Clamp(start, 0, Math.Max(0, duration - 1e-4));
        end = Math.Clamp(end, 0, duration);
        if (end <= start + 1e-5) { start = 0; end = duration; }
        if (start <= 1e-9 && end >= duration - 1e-9) return anim;
        double tps = anim.TicksPerSecond > 0 ? anim.TicksPerSecond : AnimationRetargeter.DefaultFps;
        double t0 = start * tps, t1 = end * tps;
        var result = AnimationCloner.Clone(anim);
        result.Duration = end - start;
        result.TicksPerSecond = tps;
        foreach (var ch in result.Channels)
        {
            if (ch.PositionKeys.Length > 0) ch.PositionKeys = TrimVectorKeys(ch.PositionKeys, t0, t1);
            if (ch.ScalingKeys.Length > 0) ch.ScalingKeys = TrimVectorKeys(ch.ScalingKeys, t0, t1);
            if (ch.EulerKeys.Length > 0) ch.EulerKeys = TrimVectorKeys(ch.EulerKeys, t0, t1);
            if (ch.RotationKeys.Length > 0) ch.RotationKeys = TrimQuaternionKeys(ch.RotationKeys, t0, t1);
            if (ch.ProgressionKeys.Length > 0)
                ch.ProgressionKeys = ToScalarKeys(TrimVectorKeys(ToVectorKeys(ch.ProgressionKeys), t0, t1));
        }
        foreach (var mc in result.MorphChannels)
        {
            if (mc.Keys.Length > 0) mc.Keys = ToMorphKeys(TrimVectorKeys(ToVectorKeys(mc.Keys), t0, t1));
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

    private const double TrimEpsilon = 1e-7;

    private static float SafeWeight(float weight) => float.IsFinite(weight) ? weight : 1f;

    private static double ShiftTrimmedTime(double time, double t0, double span)
    {
        double shifted = time - t0;
        if (shifted < TrimEpsilon) shifted = 0;
        if (span - shifted < TrimEpsilon) shifted = span;
        return Math.Clamp(shifted, 0, span);
    }

    /// <summary>Derivative of the Hermite segment keys[index] -> keys[index + 1] at the given time, in value units per tick.</summary>
    private static Vector3 VectorDerivative(VectorKeyData[] keys, int index, double time)
    {
        var a = keys[index];
        var b = keys[index + 1];
        double span = b.Time - a.Time;
        if (span <= 1e-12) return Vector3.Zero;
        double f = Math.Clamp((time - a.Time) / span, 0.0, 1.0);
        Vector3 m0 = (a.AutoTangent ? AnimationSampler.AutoTangent(keys, index) : a.OutTangent) * SafeWeight(a.OutWeight);
        Vector3 m1 = (b.AutoTangent ? AnimationSampler.AutoTangent(keys, index + 1) : b.InTangent) * SafeWeight(b.InWeight);
        double f2 = f * f;
        return (float)(6 * f2 - 6 * f) * (a.Value - b.Value) / (float)span
            + (float)(3 * f2 - 4 * f + 1) * m0
            + (float)(3 * f2 - 2 * f) * m1;
    }

    private static VectorKeyData[] TrimVectorKeys(VectorKeyData[] source, double t0, double t1)
    {
        if (source.Length == 0) return source;
        double span = t1 - t0;
        var keys = new VectorKeyData[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            keys[i] = AnimationCloner.CloneKey(source[i]);
            // Materialize automatic tangents so the trimmed neighbors do not change the curve shape.
            if (keys[i].Interpolation == KeyInterpolation.Cubic && keys[i].AutoTangent)
            {
                Vector3 auto = AnimationSampler.AutoTangent(source, i);
                keys[i].InTangent = auto;
                keys[i].OutTangent = auto;
                keys[i].AutoTangent = false;
            }
        }
        int first = 0;
        while (first < keys.Length && keys[first].Time < t0 - TrimEpsilon) first++;
        int last = keys.Length - 1;
        while (last >= 0 && keys[last].Time > t1 + TrimEpsilon) last--;
        bool hasStart = first <= last && Math.Abs(keys[first].Time - t0) <= TrimEpsilon;
        bool hasEnd = first <= last && Math.Abs(keys[last].Time - t1) <= TrimEpsilon;
        var result = new List<VectorKeyData>(Math.Max(2, last - first + 3));

        if (!hasStart)
        {
            var startKey = new VectorKeyData { Time = 0, Value = AnimationSampler.SampleVector(keys, t0) };
            if (t0 < keys[0].Time - TrimEpsilon)
            {
                startKey.Value = keys[0].Value;
                startKey.Interpolation = KeyInterpolation.Linear;
            }
            else if (t0 > keys[^1].Time + TrimEpsilon)
            {
                startKey.Value = keys[^1].Value;
                startKey.Interpolation = KeyInterpolation.Linear;
            }
            else
            {
                int aIdx = 0;
                while (aIdx + 1 < keys.Length && keys[aIdx + 1].Time < t0 - TrimEpsilon) aIdx++;
                var a = keys[aIdx];
                startKey.Interpolation = a.Interpolation;
                if (a.Interpolation == KeyInterpolation.Cubic)
                {
                    Vector3 d = VectorDerivative(keys, aIdx, t0);
                    startKey.OutTangent = d;
                    startKey.OutWeight = 1f;
                    startKey.InTangent = d;
                    startKey.InWeight = 1f;
                }
            }
            result.Add(startKey);
        }

        for (int i = Math.Max(0, first); i <= last; i++)
        {
            var key = keys[i];
            key.Time = ShiftTrimmedTime(key.Time, t0, span);
            result.Add(key);
        }

        if (!hasEnd)
        {
            var endKey = new VectorKeyData { Time = span, Value = AnimationSampler.SampleVector(keys, t1) };
            if (t1 > keys[^1].Time + TrimEpsilon)
            {
                endKey.Value = keys[^1].Value;
                endKey.Interpolation = KeyInterpolation.Linear;
                // The original curve holds the last value after its last key; make the new tail constant too.
                if (last == keys.Length - 1 && result.Count > 0) result[^1].Interpolation = KeyInterpolation.Linear;
            }
            else if (t1 < keys[0].Time - TrimEpsilon)
            {
                endKey.Value = keys[0].Value;
                endKey.Interpolation = KeyInterpolation.Linear;
            }
            else
            {
                int aIdx = 0;
                while (aIdx + 1 < keys.Length && keys[aIdx + 1].Time < t1 - TrimEpsilon) aIdx++;
                var a = keys[aIdx];
                endKey.Interpolation = KeyInterpolation.Linear;
                if (a.Interpolation == KeyInterpolation.Cubic)
                {
                    Vector3 d = VectorDerivative(keys, aIdx, t1);
                    endKey.InTangent = d;
                    endKey.InWeight = 1f;
                    endKey.OutTangent = d;
                    endKey.OutWeight = 1f;
                }
            }
            result.Add(endKey);
        }
        return result.ToArray();
    }

    private static QuaternionKeyData[] TrimQuaternionKeys(QuaternionKeyData[] source, double t0, double t1)
    {
        if (source.Length == 0) return source;
        double span = t1 - t0;
        var keys = source.Select(AnimationCloner.CloneKey).ToArray();
        int first = 0;
        while (first < keys.Length && keys[first].Time < t0 - TrimEpsilon) first++;
        int last = keys.Length - 1;
        while (last >= 0 && keys[last].Time > t1 + TrimEpsilon) last--;
        bool hasStart = first <= last && Math.Abs(keys[first].Time - t0) <= TrimEpsilon;
        bool hasEnd = first <= last && Math.Abs(keys[last].Time - t1) <= TrimEpsilon;
        var result = new List<QuaternionKeyData>(Math.Max(2, last - first + 3));

        if (!hasStart)
        {
            var startKey = new QuaternionKeyData { Time = 0, Value = AnimationSampler.SampleRotation(keys, t0) };
            if (t0 < keys[0].Time - TrimEpsilon) startKey.Value = keys[0].Value;
            else if (t0 > keys[^1].Time + TrimEpsilon) startKey.Value = keys[^1].Value;
            else
            {
                int aIdx = 0;
                while (aIdx + 1 < keys.Length && keys[aIdx + 1].Time < t0 - TrimEpsilon) aIdx++;
                startKey.Interpolation = keys[aIdx].Interpolation;
            }
            startKey.Interpolation = startKey.Interpolation == KeyInterpolation.Step ? KeyInterpolation.Step : KeyInterpolation.Linear;
            result.Add(startKey);
        }

        for (int i = Math.Max(0, first); i <= last; i++)
        {
            var key = keys[i];
            key.Time = ShiftTrimmedTime(key.Time, t0, span);
            result.Add(key);
        }

        if (!hasEnd)
        {
            var endKey = new QuaternionKeyData { Time = span, Value = AnimationSampler.SampleRotation(keys, t1), Interpolation = KeyInterpolation.Linear };
            if (t1 > keys[^1].Time + TrimEpsilon) endKey.Value = keys[^1].Value;
            else if (t1 < keys[0].Time - TrimEpsilon) endKey.Value = keys[0].Value;
            result.Add(endKey);
        }
        return result.ToArray();
    }

    private static VectorKeyData[] ToVectorKeys(ScalarKeyData[] keys) => keys.Select(k => new VectorKeyData
    {
        Time = k.Time,
        Value = new Vector3(k.Value, 0, 0),
        Interpolation = k.Interpolation,
        InTangent = new Vector3(k.InTangent, 0, 0),
        OutTangent = new Vector3(k.OutTangent, 0, 0),
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    }).ToArray();

    private static ScalarKeyData[] ToScalarKeys(VectorKeyData[] keys) => keys.Select(k => new ScalarKeyData
    {
        Time = k.Time,
        Value = k.Value.X,
        Interpolation = k.Interpolation,
        InTangent = k.InTangent.X,
        OutTangent = k.OutTangent.X,
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    }).ToArray();

    private static VectorKeyData[] ToVectorKeys(MorphKeyData[] keys) => keys.Select(k => new VectorKeyData
    {
        Time = k.Time,
        Value = new Vector3(k.Value, 0, 0),
        Interpolation = k.Interpolation,
        InTangent = new Vector3(k.InTangent, 0, 0),
        OutTangent = new Vector3(k.OutTangent, 0, 0),
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    }).ToArray();

    private static MorphKeyData[] ToMorphKeys(VectorKeyData[] keys) => keys.Select(k => new MorphKeyData
    {
        Time = k.Time,
        Value = k.Value.X,
        Interpolation = k.Interpolation,
        InTangent = k.InTangent.X,
        OutTangent = k.OutTangent.X,
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    }).ToArray();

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
