using System.Numerics;

namespace Chowme.Core;

/// <summary>Builds new animations for the target without a source take: a fixed pose and a blend of two animations.</summary>
public static class AnimationComposer
{
    /// <summary>Creates a one-frame animation that holds the pose of <paramref name="anim"/> at the given time.</summary>
    public static AnimationData? BuildPose(AnimationData? anim, double time, string name, double fps = AnimationRetargeter.DefaultFps)
    {
        if (anim == null || !anim.Playable) return null;
        fps = Math.Clamp(fps, 1, 240);
        double tick = Math.Clamp(time, 0, anim.Duration) * anim.TicksPerSecond;
        var result = new AnimationData { Name = name, TicksPerSecond = fps, Duration = 1.0 / fps };
        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < 0) continue;
            var newChannel = new AnimationChannelData { NodeIndex = ch.NodeIndex };
            if (ch.PositionKeys.Length > 0)
                newChannel.PositionKeys = new[] { new VectorKeyData { Time = 0, Value = SampleVector(ch.PositionKeys, tick) } };
            if (ch.RotationKeys.Length > 0)
                newChannel.RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = SampleRotation(ch.RotationKeys, tick) } };
            if (ch.ScalingKeys.Length > 0)
                newChannel.ScalingKeys = new[] { new VectorKeyData { Time = 0, Value = SampleVector(ch.ScalingKeys, tick) } };
            if (newChannel.PositionKeys.Length > 0 || newChannel.RotationKeys.Length > 0 || newChannel.ScalingKeys.Length > 0)
                result.Channels.Add(newChannel);
        }
        return result.Channels.Count > 0 ? result : null;
    }

    /// <summary>
    /// Blends two animations of the scene: factor 0 gives <paramref name="a"/>, factor 1 gives <paramref name="b"/>.
    /// Missing channels fall back to the node rest pose.
    /// </summary>
    public static AnimationData? Blend(ModelScene scene, AnimationData? a, AnimationData? b, double factor, string name, double fps = AnimationRetargeter.DefaultFps)
    {
        if (scene == null || a == null || b == null || !a.Playable || !b.Playable) return null;
        fps = Math.Clamp(fps, 1, 240);
        factor = Math.Clamp(double.IsFinite(factor) ? factor : 0.5, 0, 1);
        double duration = Math.Max(a.Duration, b.Duration);
        if (duration <= 1e-5) return null;
        int frames = Math.Max(1, (int)Math.Ceiling(duration * fps));

        var mapA = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in a.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count) mapA.TryAdd(ch.NodeIndex, ch);
        var mapB = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in b.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count) mapB.TryAdd(ch.NodeIndex, ch);

        var result = new AnimationData { Name = name, TicksPerSecond = fps, Duration = frames / fps };
        foreach (int nodeIndex in mapA.Keys.Union(mapB.Keys).OrderBy(i => i))
        {
            mapA.TryGetValue(nodeIndex, out var ca);
            mapB.TryGetValue(nodeIndex, out var cb);
            var node = scene.Nodes[nodeIndex];
            var channel = new AnimationChannelData { NodeIndex = nodeIndex };
            bool hasPos = (ca?.PositionKeys.Length ?? 0) > 0 || (cb?.PositionKeys.Length ?? 0) > 0;
            bool hasRot = (ca?.RotationKeys.Length ?? 0) > 0 || (cb?.RotationKeys.Length ?? 0) > 0;
            bool hasScl = (ca?.ScalingKeys.Length ?? 0) > 0 || (cb?.ScalingKeys.Length ?? 0) > 0;
            var posKeys = hasPos ? new VectorKeyData[frames + 1] : null;
            var rotKeys = hasRot ? new QuaternionKeyData[frames + 1] : null;
            var sclKeys = hasScl ? new VectorKeyData[frames + 1] : null;
            for (int f = 0; f <= frames; f++)
            {
                double t = f / fps;
                if (hasPos)
                {
                    Vector3 pa = ca != null && ca.PositionKeys.Length > 0 ? SampleVector(ca.PositionKeys, t * a.TicksPerSecond) : node.BasePosition;
                    Vector3 pb = cb != null && cb.PositionKeys.Length > 0 ? SampleVector(cb.PositionKeys, t * b.TicksPerSecond) : node.BasePosition;
                    posKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(pa, pb, (float)factor) };
                }
                if (hasRot)
                {
                    Quaternion ra = ca != null && ca.RotationKeys.Length > 0 ? SampleRotation(ca.RotationKeys, t * a.TicksPerSecond) : SafeQuat(node.BaseRotation);
                    Quaternion rb = cb != null && cb.RotationKeys.Length > 0 ? SampleRotation(cb.RotationKeys, t * b.TicksPerSecond) : SafeQuat(node.BaseRotation);
                    rotKeys![f] = new QuaternionKeyData { Time = f, Value = Quaternion.Normalize(Quaternion.Slerp(ra, rb, (float)factor)) };
                }
                if (hasScl)
                {
                    Vector3 sa = ca != null && ca.ScalingKeys.Length > 0 ? SampleVector(ca.ScalingKeys, t * a.TicksPerSecond) : node.BaseScale;
                    Vector3 sb = cb != null && cb.ScalingKeys.Length > 0 ? SampleVector(cb.ScalingKeys, t * b.TicksPerSecond) : node.BaseScale;
                    sclKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(sa, sb, (float)factor) };
                }
            }
            if (posKeys != null) channel.PositionKeys = posKeys;
            if (rotKeys != null) channel.RotationKeys = rotKeys;
            if (sclKeys != null) channel.ScalingKeys = sclKeys;
            result.Channels.Add(channel);
        }
        return result.Channels.Count > 0 ? result : null;
    }

    private static Vector3 SampleVector(VectorKeyData[] keys, double t)
    {
        if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
        int last = keys.Length - 1;
        if (t >= keys[last].Time) return keys[last].Value;
        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= t) lo = mid; else hi = mid;
        }
        var ka = keys[lo];
        var kb = keys[hi];
        double span = kb.Time - ka.Time;
        float f = span > 1e-12 ? (float)((t - ka.Time) / span) : 0f;
        return Vector3.Lerp(ka.Value, kb.Value, f);
    }

    private static Quaternion SampleRotation(QuaternionKeyData[] keys, double t)
    {
        if (keys.Length == 1 || t <= keys[0].Time) return SafeQuat(keys[0].Value);
        int last = keys.Length - 1;
        if (t >= keys[last].Time) return SafeQuat(keys[last].Value);
        int lo = 0, hi = last;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid].Time <= t) lo = mid; else hi = mid;
        }
        var ka = keys[lo];
        var kb = keys[hi];
        double span = kb.Time - ka.Time;
        float f = span > 1e-12 ? (float)((t - ka.Time) / span) : 0f;
        return Quaternion.Normalize(Quaternion.Slerp(SafeQuat(ka.Value), SafeQuat(kb.Value), f));
    }

    private static Quaternion SafeQuat(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }
}
