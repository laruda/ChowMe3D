using System.Numerics;

namespace Chowme.Core;

/// <summary>Result of comparing the first and the last frame of one animation.</summary>
public sealed class LoopCheckResult
{
    public int NodesChecked { get; set; }
    public double MeanRotationDeg { get; set; }
    public double MaxRotationDeg { get; set; }
    public double MeanPosition { get; set; }
    public double MaxPosition { get; set; }

    /// <summary>True when the gap between the first and last frame is small enough for a clean loop.</summary>
    public bool Closes => MaxRotationDeg <= 2.0 && MaxPosition <= 0.02;
}

/// <summary>Checks whether an animation loops cleanly and closes its loop by copying the first frame into the last one.</summary>
public static class LoopCloser
{
    public static LoopCheckResult? Check(AnimationData? anim)
    {
        if (anim == null || !anim.Playable) return null;
        var first = AnimationComposer.BuildPose(anim, 0, "first");
        var last = AnimationComposer.BuildPose(anim, anim.Duration, "last");
        if (first == null || last == null) return null;
        var cmp = AnimationComparer.Compare(first, last);
        return new LoopCheckResult
        {
            NodesChecked = cmp.NodesCompared,
            MeanRotationDeg = cmp.MeanRotationDeg,
            MaxRotationDeg = cmp.MaxRotationDeg,
            MeanPosition = cmp.MeanPosition,
            MaxPosition = cmp.MaxPosition
        };
    }

    /// <summary>Returns a copy of the animation whose last rotation, position and scaling keys match the first ones.</summary>
    public static AnimationData? CloseLoop(AnimationData? anim, string? name = null)
    {
        if (anim == null || !anim.Playable) return null;
        var copy = SceneCloner.CloneAnimation(anim);
        if (!string.IsNullOrWhiteSpace(name)) copy.Name = name;
        foreach (var ch in copy.Channels)
        {
            if (ch.PositionKeys.Length > 1) ch.PositionKeys[^1].Value = ch.PositionKeys[0].Value;
            if (ch.ScalingKeys.Length > 1) ch.ScalingKeys[^1].Value = ch.ScalingKeys[0].Value;
            if (ch.RotationKeys.Length > 1)
            {
                Quaternion first = ch.RotationKeys[0].Value;
                Quaternion last = ch.RotationKeys[^1].Value;
                // Keep the shorter way around the sphere before copying the first rotation.
                if (Quaternion.Dot(first, last) < 0) first = Quaternion.Negate(first);
                ch.RotationKeys[^1].Value = first;
            }
            if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 1)
                ch.EulerKeys[^1].Value = ch.EulerKeys[0].Value;
        }
        foreach (var mc in copy.MorphChannels)
            if (mc.Keys.Length > 1) mc.Keys[^1].Value = mc.Keys[0].Value;
        return copy.Channels.Count > 0 || copy.MorphChannels.Count > 0 ? copy : null;
    }
}
