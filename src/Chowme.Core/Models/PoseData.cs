using System.Numerics;

namespace Chowme.Core;

/// <summary>Auto-key mode of the Animation Editor pose tools.</summary>
public enum AutoKeyMode
{
    /// <summary>Pose edits do not write keys; they stay as a pending preview pose.</summary>
    Off = 0,
    /// <summary>Pose edits only update keys that already exist at the current frame.</summary>
    Update = 1,
    /// <summary>Pose edits create or update keys at the current frame.</summary>
    Generate = 2
}

/// <summary>Bend plane used by the two-bone IK solver when there is no pole target.</summary>
public enum IkPlane
{
    XY = 0,
    XZ = 1,
    YZ = 2
}

/// <summary>Local transform of one node in a pose snapshot or reference pose.</summary>
public sealed class BoneLocalPose
{
    public Vector3 Position { get; set; }
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 Scale { get; set; } = Vector3.One;

    public BoneLocalPose Clone() => new() { Position = Position, Rotation = Rotation, Scale = Scale };
}

/// <summary>Snapshot of the local pose of the bones, used to copy, paste and mirror poses.</summary>
public sealed class PoseData
{
    public Dictionary<int, BoneLocalPose> Bones { get; } = new();

    public PoseData Clone()
    {
        var copy = new PoseData();
        foreach (var (node, local) in Bones) copy.Bones[node] = local.Clone();
        return copy;
    }
}
