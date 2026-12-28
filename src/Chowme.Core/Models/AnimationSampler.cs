using System.Numerics;

namespace Chowme.Core;

/// <summary>Interpolation from a key to the next key of the same curve.</summary>
public enum KeyInterpolation
{
    Linear = 0,
    Step = 1,
    Cubic = 2
}

/// <summary>Tangent type of a curve key, as shown in the Animation Editor (Auto, Free, Linear, Step, Weight).</summary>
public enum CurveTangentMode
{
    Auto = 0,
    Free = 1,
    Linear = 2,
    Step = 3,
    Weight = 4
}

/// <summary>How the rotation of a channel is stored and evaluated.</summary>
public enum RotationMode
{
    /// <summary>Quaternion keys interpolated with the shortest-path spherical interpolation (slerp).</summary>
    Quaternion = 0,
    /// <summary>Euler angles in degrees (X, Y, Z) read from <see cref="AnimationChannelData.EulerKeys"/>.</summary>
    Euler = 1,
    /// <summary>Quaternion keys whose rotation speed follows <see cref="AnimationChannelData.ProgressionKeys"/>.</summary>
    ProgressiveQuaternion = 2
}

/// <summary>
/// Common evaluator for animation curves: preview, retargeting, comparison and export sample through here.
/// Position, scaling, Euler rotation and morph curves honor <see cref="KeyInterpolation"/>: Linear, Step or
/// Cubic (Hermite with InTangent/OutTangent in value units per tick; the weight scales the tangent).
/// Rotation follows <see cref="AnimationChannelData.RotationMode"/>: Quaternion (slerp), Euler (EulerKeys in
/// degrees X, Y, Z) or ProgressiveQuaternion (quaternion keys driven by the progression curve, in degrees).
/// </summary>
public static class AnimationSampler
{
    /// <summary>True when the channel holds rotation data for its current rotation mode.</summary>
    public static bool HasRotation(AnimationChannelData channel) =>
        channel.RotationKeys.Length > 0 || (channel.RotationMode == RotationMode.Euler && channel.EulerKeys.Length > 0);

    /// <summary>Last time in ticks of the rotation data of the channel (at least a tiny epsilon).</summary>
    public static double RotationEndTime(AnimationChannelData channel)
    {
        double end = 0;
        if (channel.RotationKeys.Length > 0) end = Math.Max(end, channel.RotationKeys[^1].Time);
        if (channel.EulerKeys.Length > 0) end = Math.Max(end, channel.EulerKeys[^1].Time);
        if (channel.ProgressionKeys.Length > 0) end = Math.Max(end, channel.ProgressionKeys[^1].Time);
        return Math.Max(end, 1e-9);
    }

    public static Vector3 SampleVector(VectorKeyData[] keys, double time)
    {
        if (keys.Length == 0) return Vector3.Zero;
        if (keys.Length == 1 || time <= keys[0].Time) return keys[0].Value;
        int last = keys.Length - 1;
        if (time >= keys[last].Time) return keys[last].Value;

        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }

        var a = keys[lo];
        var b = keys[hi];
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((time - a.Time) / span) : 0f;
        return a.Interpolation switch
        {
            KeyInterpolation.Step => a.Value,
            KeyInterpolation.Cubic => Hermite(a.Value, b.Value,
                (a.AutoTangent ? AutoTangent(keys, lo) : a.OutTangent) * SafeWeight(a.OutWeight),
                (b.AutoTangent ? AutoTangent(keys, hi) : b.InTangent) * SafeWeight(b.InWeight), (float)span, f),
            _ => Vector3.Lerp(a.Value, b.Value, f)
        };
    }

    public static float SampleProgression(ScalarKeyData[] keys, double time)
    {
        if (keys.Length == 0) return 0f;
        if (keys.Length == 1 || time <= keys[0].Time) return keys[0].Value;
        int last = keys.Length - 1;
        if (time >= keys[last].Time) return keys[last].Value;

        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }

        var a = keys[lo];
        var b = keys[hi];
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((time - a.Time) / span) : 0f;
        return a.Interpolation switch
        {
            KeyInterpolation.Step => a.Value,
            KeyInterpolation.Cubic => Hermite(a.Value, b.Value,
                (a.AutoTangent ? AutoTangent(keys, lo) : a.OutTangent) * SafeWeight(a.OutWeight),
                (b.AutoTangent ? AutoTangent(keys, hi) : b.InTangent) * SafeWeight(b.InWeight), (float)span, f),
            _ => a.Value + (b.Value - a.Value) * f
        };
    }

    public static float SampleMorph(MorphKeyData[] keys, double time)
    {
        if (keys.Length == 0) return 0f;
        if (keys.Length == 1 || time <= keys[0].Time) return keys[0].Value;
        int last = keys.Length - 1;
        if (time >= keys[last].Time) return keys[last].Value;

        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }

        var a = keys[lo];
        var b = keys[hi];
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((time - a.Time) / span) : 0f;
        return a.Interpolation switch
        {
            KeyInterpolation.Step => a.Value,
            KeyInterpolation.Cubic => Hermite(a.Value, b.Value,
                (a.AutoTangent ? AutoTangent(keys, lo) : a.OutTangent) * SafeWeight(a.OutWeight),
                (b.AutoTangent ? AutoTangent(keys, hi) : b.InTangent) * SafeWeight(b.InWeight), (float)span, f),
            _ => a.Value + (b.Value - a.Value) * f
        };
    }

    /// <summary>Editor tangent type of a vector key.</summary>
    public static CurveTangentMode TangentModeOf(VectorKeyData key)
    {
        if (key.Interpolation == KeyInterpolation.Step) return CurveTangentMode.Step;
        if (key.Interpolation == KeyInterpolation.Linear) return CurveTangentMode.Linear;
        if (key.AutoTangent) return CurveTangentMode.Auto;
        return key.WeightedTangent ? CurveTangentMode.Weight : CurveTangentMode.Free;
    }

    /// <summary>Automatic smooth tangent of a key (Catmull-Rom slope, flat at the ends), in value units per tick.</summary>
    public static Vector3 AutoTangent(VectorKeyData[] keys, int index)
    {
        if (index <= 0 || index >= keys.Length - 1) return Vector3.Zero;
        double span = keys[index + 1].Time - keys[index - 1].Time;
        if (span <= 1e-9) return Vector3.Zero;
        return (keys[index + 1].Value - keys[index - 1].Value) / (float)span;
    }

    /// <summary>Automatic smooth tangent of a scalar progression key (Catmull-Rom slope, flat at the ends).</summary>
    public static float AutoTangent(ScalarKeyData[] keys, int index)
    {
        if (index <= 0 || index >= keys.Length - 1) return 0f;
        double span = keys[index + 1].Time - keys[index - 1].Time;
        if (span <= 1e-9) return 0f;
        return (keys[index + 1].Value - keys[index - 1].Value) / (float)span;
    }

    /// <summary>Automatic smooth tangent of a morph key (Catmull-Rom slope, flat at the ends).</summary>
    public static float AutoTangent(MorphKeyData[] keys, int index)
    {
        if (index <= 0 || index >= keys.Length - 1) return 0f;
        double span = keys[index + 1].Time - keys[index - 1].Time;
        if (span <= 1e-9) return 0f;
        return (keys[index + 1].Value - keys[index - 1].Value) / (float)span;
    }

    /// <summary>Samples the rotation of a channel according to its <see cref="AnimationChannelData.RotationMode"/>.</summary>
    public static Quaternion SampleRotation(AnimationChannelData channel, double time)
    {
        if (channel.RotationMode == RotationMode.Euler && channel.EulerKeys.Length > 0)
            return FromEuler(SampleVector(channel.EulerKeys, time));
        return SampleQuaternionKeys(channel, time);
    }

    /// <summary>Samples plain quaternion keys (linear slerp or step). Used by the editor for quaternion curves.</summary>
    public static Quaternion SampleRotation(QuaternionKeyData[] keys, double time)
    {
        if (keys.Length == 0) return Quaternion.Identity;
        if (keys.Length == 1 || time <= keys[0].Time) return SafeQuat(keys[0].Value);
        int last = keys.Length - 1;
        if (time >= keys[last].Time) return SafeQuat(keys[last].Value);

        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }

        var a = keys[lo];
        var b = keys[hi];
        if (a.Interpolation == KeyInterpolation.Step) return SafeQuat(a.Value);
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((time - a.Time) / span) : 0f;
        return Quaternion.Normalize(Quaternion.Slerp(SafeQuat(a.Value), SafeQuat(b.Value), f));
    }

    private static Quaternion SampleQuaternionKeys(AnimationChannelData channel, double time)
    {
        var keys = channel.RotationKeys;
        if (keys.Length == 0) return Quaternion.Identity;
        if (keys.Length == 1 || time <= keys[0].Time) return SafeQuat(keys[0].Value);
        int last = keys.Length - 1;
        if (time >= keys[last].Time) return SafeQuat(keys[last].Value);

        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }

        var a = keys[lo];
        var b = keys[hi];
        if (a.Interpolation == KeyInterpolation.Step) return SafeQuat(a.Value);
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((time - a.Time) / span) : 0f;
        if (channel.RotationMode == RotationMode.ProgressiveQuaternion && channel.ProgressionKeys.Length > 0 && span > 1e-12)
        {
            // The progression curve is the accumulated rotation (degrees); the share of the segment gives the slerp factor.
            double pa = SampleProgression(channel.ProgressionKeys, a.Time);
            double pb = SampleProgression(channel.ProgressionKeys, b.Time);
            double pt = SampleProgression(channel.ProgressionKeys, time);
            double total = pb - pa;
            if (Math.Abs(total) > 1e-5) f = (float)((pt - pa) / total);
        }
        if (!float.IsFinite(f)) f = 0f;
        f = Math.Clamp(f, -1f, 2f);
        return Quaternion.Normalize(Quaternion.Slerp(SafeQuat(a.Value), SafeQuat(b.Value), f));
    }

    /// <summary>Euler degrees (X, Y, Z) to quaternion. The rotation applies Z first, then X, then Y (Unity order).</summary>
    public static Quaternion FromEuler(Vector3 degrees) => SafeQuat(Quaternion.CreateFromYawPitchRoll(
        degrees.Y * (MathF.PI / 180f), degrees.X * (MathF.PI / 180f), degrees.Z * (MathF.PI / 180f)));

    /// <summary>Quaternion to Euler degrees (X, Y, Z), inverse of <see cref="FromEuler"/>.</summary>
    public static Vector3 ToEuler(Quaternion q)
    {
        var m = Matrix4x4.CreateFromQuaternion(SafeQuat(q));
        float sinX = Math.Clamp(-m.M32, -1f, 1f);
        float x = MathF.Asin(sinX);
        float y, z;
        if (MathF.Abs(sinX) < 0.99999f)
        {
            y = MathF.Atan2(m.M31, m.M33);
            z = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            // Gimbal lock: keep Z at zero and take the combined Y rotation from the first column.
            z = 0f;
            float sign = m.M32 < 0f ? 1f : -1f;
            y = MathF.Atan2(sign * m.M21, m.M11);
        }
        const float toDeg = 180f / MathF.PI;
        return new Vector3(x * toDeg, y * toDeg, z * toDeg);
    }

    /// <summary>
    /// True when the animation uses data that linear key writing cannot represent: non-linear interpolation,
    /// cubic tangents or a non-quaternion rotation mode. Exporters bake these animations first.
    /// </summary>
    public static bool RequiresBake(AnimationData animation)
    {
        foreach (var ch in animation.Channels)
        {
            if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0) return true;
            if (ch.RotationMode == RotationMode.ProgressiveQuaternion && ch.ProgressionKeys.Length > 0) return true;
            if (ch.PositionKeys.Any(NonLinear) || ch.ScalingKeys.Any(NonLinear) || ch.EulerKeys.Any(NonLinear)) return true;
            if (ch.RotationKeys.Any(k => k.Interpolation != KeyInterpolation.Linear)) return true;
            if (ch.ProgressionKeys.Any(k => k.Interpolation != KeyInterpolation.Linear || k.AutoTangent || k.WeightedTangent)) return true;
        }
        foreach (var mc in animation.MorphChannels)
            if (mc.Keys.Any(k => k.Interpolation != KeyInterpolation.Linear || k.AutoTangent || k.WeightedTangent)) return true;
        return false;

        static bool NonLinear(VectorKeyData k) => k.Interpolation != KeyInterpolation.Linear || k.AutoTangent || k.WeightedTangent;
    }

    private static Vector3 Hermite(Vector3 v0, Vector3 v1, Vector3 m0, Vector3 m1, float dt, float f)
    {
        float f2 = f * f, f3 = f2 * f;
        float h00 = 2f * f3 - 3f * f2 + 1f;
        float h10 = f3 - 2f * f2 + f;
        float h01 = -2f * f3 + 3f * f2;
        float h11 = f3 - f2;
        return h00 * v0 + h10 * (m0 * dt) + h01 * v1 + h11 * (m1 * dt);
    }

    private static float Hermite(float v0, float v1, float m0, float m1, float dt, float f)
    {
        float f2 = f * f, f3 = f2 * f;
        float h00 = 2f * f3 - 3f * f2 + 1f;
        float h10 = f3 - 2f * f2 + f;
        float h01 = -2f * f3 + 3f * f2;
        float h11 = f3 - f2;
        return h00 * v0 + h10 * m0 * dt + h01 * v1 + h11 * m1 * dt;
    }

    private static float SafeWeight(float weight) => float.IsFinite(weight) ? weight : 1f;

    private static Quaternion SafeQuat(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }
}
