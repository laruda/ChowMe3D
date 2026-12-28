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
                newChannel.PositionKeys = new[] { new VectorKeyData { Time = 0, Value = AnimationSampler.SampleVector(ch.PositionKeys, tick) } };
            if (AnimationSampler.HasRotation(ch))
                newChannel.RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = AnimationSampler.SampleRotation(ch, tick) } };
            if (ch.ScalingKeys.Length > 0)
                newChannel.ScalingKeys = new[] { new VectorKeyData { Time = 0, Value = AnimationSampler.SampleVector(ch.ScalingKeys, tick) } };
            if (newChannel.PositionKeys.Length > 0 || newChannel.RotationKeys.Length > 0 || newChannel.ScalingKeys.Length > 0)
                result.Channels.Add(newChannel);
        }
        foreach (var mc in anim.MorphChannels)
        {
            if (mc.Keys.Length == 0) continue;
            result.MorphChannels.Add(new MorphChannelData
            {
                MeshIndex = mc.MeshIndex,
                TargetIndex = mc.TargetIndex,
                Keys = new[] { new MorphKeyData { Time = 0, Value = AnimationSampler.SampleMorph(mc.Keys, tick) } }
            });
        }
        return result.Channels.Count > 0 || result.MorphChannels.Count > 0 ? result : null;
    }

    /// <summary>
    /// Blends two animations of the scene: factor 0 gives <paramref name="a"/>, factor 1 gives <paramref name="b"/>.
    /// Missing channels fall back to the node rest pose (or morph weight 0).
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
        var morphA = MorphMap(a);
        var morphB = MorphMap(b);

        var result = new AnimationData { Name = name, TicksPerSecond = fps, Duration = frames / fps };
        foreach (int nodeIndex in mapA.Keys.Union(mapB.Keys).OrderBy(i => i))
        {
            mapA.TryGetValue(nodeIndex, out var ca);
            mapB.TryGetValue(nodeIndex, out var cb);
            var node = scene.Nodes[nodeIndex];
            var channel = new AnimationChannelData { NodeIndex = nodeIndex };
            bool hasPos = (ca?.PositionKeys.Length ?? 0) > 0 || (cb?.PositionKeys.Length ?? 0) > 0;
            bool hasRot = (ca != null && AnimationSampler.HasRotation(ca)) || (cb != null && AnimationSampler.HasRotation(cb));
            bool hasScl = (ca?.ScalingKeys.Length ?? 0) > 0 || (cb?.ScalingKeys.Length ?? 0) > 0;
            var posKeys = hasPos ? new VectorKeyData[frames + 1] : null;
            var rotKeys = hasRot ? new QuaternionKeyData[frames + 1] : null;
            var sclKeys = hasScl ? new VectorKeyData[frames + 1] : null;
            for (int f = 0; f <= frames; f++)
            {
                double t = f / fps;
                if (hasPos)
                {
                    Vector3 pa = ca != null && ca.PositionKeys.Length > 0 ? AnimationSampler.SampleVector(ca.PositionKeys, t * a.TicksPerSecond) : node.BasePosition;
                    Vector3 pb = cb != null && cb.PositionKeys.Length > 0 ? AnimationSampler.SampleVector(cb.PositionKeys, t * b.TicksPerSecond) : node.BasePosition;
                    posKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(pa, pb, (float)factor) };
                }
                if (hasRot)
                {
                    Quaternion ra = ca != null && AnimationSampler.HasRotation(ca) ? AnimationSampler.SampleRotation(ca, t * a.TicksPerSecond) : SafeQuat(node.BaseRotation);
                    Quaternion rb = cb != null && AnimationSampler.HasRotation(cb) ? AnimationSampler.SampleRotation(cb, t * b.TicksPerSecond) : SafeQuat(node.BaseRotation);
                    rotKeys![f] = new QuaternionKeyData { Time = f, Value = Quaternion.Normalize(Quaternion.Slerp(ra, rb, (float)factor)) };
                }
                if (hasScl)
                {
                    Vector3 sa = ca != null && ca.ScalingKeys.Length > 0 ? AnimationSampler.SampleVector(ca.ScalingKeys, t * a.TicksPerSecond) : node.BaseScale;
                    Vector3 sb = cb != null && cb.ScalingKeys.Length > 0 ? AnimationSampler.SampleVector(cb.ScalingKeys, t * b.TicksPerSecond) : node.BaseScale;
                    sclKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(sa, sb, (float)factor) };
                }
            }
            if (posKeys != null) channel.PositionKeys = posKeys;
            if (rotKeys != null) channel.RotationKeys = rotKeys;
            if (sclKeys != null) channel.ScalingKeys = sclKeys;
            result.Channels.Add(channel);
        }
        foreach (var key in morphA.Keys.Union(morphB.Keys).OrderBy(k => k.MeshIndex).ThenBy(k => k.TargetIndex))
        {
            morphA.TryGetValue(key, out var ma);
            morphB.TryGetValue(key, out var mb);
            var keys = new MorphKeyData[frames + 1];
            for (int f = 0; f <= frames; f++)
            {
                double t = f / fps;
                float va = ma != null && ma.Keys.Length > 0 ? AnimationSampler.SampleMorph(ma.Keys, t * a.TicksPerSecond) : 0f;
                float vb = mb != null && mb.Keys.Length > 0 ? AnimationSampler.SampleMorph(mb.Keys, t * b.TicksPerSecond) : 0f;
                keys[f] = new MorphKeyData { Time = f, Value = va + (vb - va) * (float)factor };
            }
            result.MorphChannels.Add(new MorphChannelData { MeshIndex = key.MeshIndex, TargetIndex = key.TargetIndex, Keys = keys });
        }
        return result.Channels.Count > 0 || result.MorphChannels.Count > 0 ? result : null;
    }

    /// <summary>
    /// Plays <paramref name="a"/> and then <paramref name="b"/>, overlapping them with a crossfade of
    /// <paramref name="blendSeconds"/> at the junction so the pose does not jump.
    /// Missing channels fall back to the node rest pose.
    /// </summary>
    public static AnimationData? JoinWithCrossfade(ModelScene? scene, AnimationData? a, AnimationData? b, double blendSeconds, string name,
        double fps = AnimationRetargeter.DefaultFps)
    {
        if (a == null || b == null || !a.Playable || !b.Playable) return null;
        if (a.Duration <= 1e-5 || b.Duration <= 1e-5) return null;
        fps = Math.Clamp(fps, 1, 240);
        double blend = Math.Clamp(double.IsFinite(blendSeconds) ? blendSeconds : 0, 0, Math.Min(a.Duration, b.Duration));
        double bStart = a.Duration - blend;
        double total = a.Duration + b.Duration - blend;
        if (total <= 1e-5) return null;
        int frames = Math.Max(2, (int)Math.Ceiling(total * fps));

        var mapA = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in a.Channels)
            if (ch.NodeIndex >= 0 && (scene == null || ch.NodeIndex < scene.Nodes.Count)) mapA.TryAdd(ch.NodeIndex, ch);
        var mapB = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in b.Channels)
            if (ch.NodeIndex >= 0 && (scene == null || ch.NodeIndex < scene.Nodes.Count)) mapB.TryAdd(ch.NodeIndex, ch);
        var morphA = MorphMap(a);
        var morphB = MorphMap(b);

        var restPos = Vector3.Zero;
        var restRot = Quaternion.Identity;
        var restScl = Vector3.One;
        var result = new AnimationData { Name = name, TicksPerSecond = fps, Duration = frames / fps };
        foreach (int nodeIndex in mapA.Keys.Union(mapB.Keys).OrderBy(i => i))
        {
            mapA.TryGetValue(nodeIndex, out var ca);
            mapB.TryGetValue(nodeIndex, out var cb);
            var node = scene != null && nodeIndex >= 0 && nodeIndex < scene.Nodes.Count ? scene.Nodes[nodeIndex] : null;
            if (node != null)
            {
                restPos = node.BasePosition;
                restRot = SafeQuat(node.BaseRotation);
                restScl = node.BaseScale;
            }
            var channel = new AnimationChannelData { NodeIndex = nodeIndex };
            bool hasPos = (ca?.PositionKeys.Length ?? 0) > 0 || (cb?.PositionKeys.Length ?? 0) > 0;
            bool hasRot = (ca != null && AnimationSampler.HasRotation(ca)) || (cb != null && AnimationSampler.HasRotation(cb));
            bool hasScl = (ca?.ScalingKeys.Length ?? 0) > 0 || (cb?.ScalingKeys.Length ?? 0) > 0;
            var posKeys = hasPos ? new VectorKeyData[frames + 1] : null;
            var rotKeys = hasRot ? new QuaternionKeyData[frames + 1] : null;
            var sclKeys = hasScl ? new VectorKeyData[frames + 1] : null;
            for (int f = 0; f <= frames; f++)
            {
                double t = (double)f / fps;
                double raw = blend > 1e-9 ? Math.Clamp((t - bStart) / blend, 0, 1) : (t >= bStart ? 1 : 0);
                float w = (float)(raw * raw * (3 - 2 * raw));
                double ta = Math.Clamp(t, 0, a.Duration) * a.TicksPerSecond;
                double tb = Math.Clamp(t - bStart, 0, b.Duration) * b.TicksPerSecond;
                if (hasPos)
                {
                    Vector3 pa = ca != null && ca.PositionKeys.Length > 0 ? AnimationSampler.SampleVector(ca.PositionKeys, ta) : restPos;
                    Vector3 pb = cb != null && cb.PositionKeys.Length > 0 ? AnimationSampler.SampleVector(cb.PositionKeys, tb) : restPos;
                    posKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(pa, pb, w) };
                }
                if (hasRot)
                {
                    Quaternion ra = ca != null && AnimationSampler.HasRotation(ca) ? AnimationSampler.SampleRotation(ca, ta) : restRot;
                    Quaternion rb = cb != null && AnimationSampler.HasRotation(cb) ? AnimationSampler.SampleRotation(cb, tb) : restRot;
                    rotKeys![f] = new QuaternionKeyData { Time = f, Value = Quaternion.Normalize(Quaternion.Slerp(ra, rb, w)) };
                }
                if (hasScl)
                {
                    Vector3 sa = ca != null && ca.ScalingKeys.Length > 0 ? AnimationSampler.SampleVector(ca.ScalingKeys, ta) : restScl;
                    Vector3 sb = cb != null && cb.ScalingKeys.Length > 0 ? AnimationSampler.SampleVector(cb.ScalingKeys, tb) : restScl;
                    sclKeys![f] = new VectorKeyData { Time = f, Value = Vector3.Lerp(sa, sb, w) };
                }
            }
            if (posKeys != null) channel.PositionKeys = posKeys;
            if (rotKeys != null) channel.RotationKeys = rotKeys;
            if (sclKeys != null) channel.ScalingKeys = sclKeys;
            result.Channels.Add(channel);
        }
        foreach (var key in morphA.Keys.Union(morphB.Keys).OrderBy(k => k.MeshIndex).ThenBy(k => k.TargetIndex))
        {
            morphA.TryGetValue(key, out var ma);
            morphB.TryGetValue(key, out var mb);
            var keys = new MorphKeyData[frames + 1];
            for (int f = 0; f <= frames; f++)
            {
                double t = (double)f / fps;
                double raw = blend > 1e-9 ? Math.Clamp((t - bStart) / blend, 0, 1) : (t >= bStart ? 1 : 0);
                float w = (float)(raw * raw * (3 - 2 * raw));
                double ta = Math.Clamp(t, 0, a.Duration) * a.TicksPerSecond;
                double tb = Math.Clamp(t - bStart, 0, b.Duration) * b.TicksPerSecond;
                float va = ma != null && ma.Keys.Length > 0 ? AnimationSampler.SampleMorph(ma.Keys, ta) : 0f;
                float vb = mb != null && mb.Keys.Length > 0 ? AnimationSampler.SampleMorph(mb.Keys, tb) : 0f;
                keys[f] = new MorphKeyData { Time = f, Value = va + (vb - va) * w };
            }
            result.MorphChannels.Add(new MorphChannelData { MeshIndex = key.MeshIndex, TargetIndex = key.TargetIndex, Keys = keys });
        }
        return result.Channels.Count > 0 || result.MorphChannels.Count > 0 ? result : null;
    }

    private static Dictionary<(int MeshIndex, int TargetIndex), MorphChannelData> MorphMap(AnimationData anim)
    {
        var map = new Dictionary<(int MeshIndex, int TargetIndex), MorphChannelData>();
        foreach (var mc in anim.MorphChannels)
            if (mc.Keys.Length > 0) map.TryAdd((mc.MeshIndex, mc.TargetIndex), mc);
        return map;
    }

    private static Quaternion SafeQuat(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }
}
