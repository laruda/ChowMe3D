namespace Chowme.Core;

/// <summary>One bone rotation driven by a muscle group slider. Axis is 0=X, 1=Y, 2=Z in model space; Factor is a signed fraction.</summary>
public readonly record struct MuscleBoneRotation(HumanBoneId Bone, int Axis, float Factor);

/// <summary>One slider of the Muscle Groups Assistant.</summary>
public sealed record MuscleControlDef(string Key, string LocKey, string Group, float MaxDegrees, MuscleBoneRotation[] Rotations);

/// <summary>Definitions of the humanoid muscle groups used by the Muscle Groups Assistant.</summary>
public static class MuscleGroups
{
    public const string Upper = "upper";
    public const string Lower = "lower";
    public const string Hands = "hands";

    public static readonly MuscleControlDef[] Controls = Build();

    /// <summary>Mapped bones of one control that exist in the humanoid map.</summary>
    public static IEnumerable<int> MappedNodes(MuscleControlDef control, IReadOnlyDictionary<HumanBoneId, int> map)
    {
        foreach (var rotation in control.Rotations)
            if (map.TryGetValue(rotation.Bone, out int node)) yield return node;
    }

    private static MuscleControlDef[] Build()
    {
        var list = new List<MuscleControlDef>
        {
            // Upper body.
            new("upper.bend", "yoink.editor.muscle.slider.upper.bend", Upper, 35f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.Spine, 0, 0.35f),
                new MuscleBoneRotation(HumanBoneId.Chest, 0, 0.35f),
                new MuscleBoneRotation(HumanBoneId.UpperChest, 0, 0.30f)
            }),
            new("upper.twist", "yoink.editor.muscle.slider.upper.twist", Upper, 30f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.Spine, 1, 0.30f),
                new MuscleBoneRotation(HumanBoneId.Chest, 1, 0.35f),
                new MuscleBoneRotation(HumanBoneId.UpperChest, 1, 0.35f)
            }),
            new("upper.side", "yoink.editor.muscle.slider.upper.side", Upper, 25f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.Spine, 2, -0.50f),
                new MuscleBoneRotation(HumanBoneId.Chest, 2, -0.50f)
            }),
            new("upper.head.nod", "yoink.editor.muscle.slider.upper.headNod", Upper, 25f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.Neck, 0, -0.40f),
                new MuscleBoneRotation(HumanBoneId.Head, 0, -0.60f)
            }),
            new("upper.head.turn", "yoink.editor.muscle.slider.upper.headTurn", Upper, 35f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.Neck, 1, 0.35f),
                new MuscleBoneRotation(HumanBoneId.Head, 1, 0.65f)
            }),
            new("upper.arm.raise", "yoink.editor.muscle.slider.upper.armRaise", Upper, 70f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftUpperArm, 2, 1f),
                new MuscleBoneRotation(HumanBoneId.RightUpperArm, 2, -1f)
            }),
            new("upper.arm.forward", "yoink.editor.muscle.slider.upper.armForward", Upper, 55f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftUpperArm, 1, -1f),
                new MuscleBoneRotation(HumanBoneId.RightUpperArm, 1, 1f)
            }),
            new("upper.elbow", "yoink.editor.muscle.slider.upper.elbow", Upper, 80f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftLowerArm, 1, -1f),
                new MuscleBoneRotation(HumanBoneId.RightLowerArm, 1, 1f)
            }),

            // Lower body.
            new("lower.legs.flex", "yoink.editor.muscle.slider.lower.flex", Lower, 70f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftUpperLeg, 0, -0.50f),
                new MuscleBoneRotation(HumanBoneId.RightUpperLeg, 0, -0.50f),
                new MuscleBoneRotation(HumanBoneId.LeftLowerLeg, 0, 0.90f),
                new MuscleBoneRotation(HumanBoneId.RightLowerLeg, 0, 0.90f),
                new MuscleBoneRotation(HumanBoneId.LeftFoot, 0, -0.35f),
                new MuscleBoneRotation(HumanBoneId.RightFoot, 0, -0.35f)
            }),
            new("lower.hip", "yoink.editor.muscle.slider.lower.hip", Lower, 55f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftUpperLeg, 0, -1f),
                new MuscleBoneRotation(HumanBoneId.RightUpperLeg, 0, -1f)
            }),
            new("lower.knee", "yoink.editor.muscle.slider.lower.knee", Lower, 80f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftLowerLeg, 0, 1f),
                new MuscleBoneRotation(HumanBoneId.RightLowerLeg, 0, 1f)
            }),
            new("lower.ankle", "yoink.editor.muscle.slider.lower.ankle", Lower, 30f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftFoot, 0, 1f),
                new MuscleBoneRotation(HumanBoneId.RightFoot, 0, 1f)
            }),
            new("lower.open", "yoink.editor.muscle.slider.lower.open", Lower, 35f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftUpperLeg, 2, 1f),
                new MuscleBoneRotation(HumanBoneId.RightUpperLeg, 2, -1f)
            }),

            // Hands.
            new("hands.wrist", "yoink.editor.muscle.slider.hands.wrist", Hands, 35f, new[]
            {
                new MuscleBoneRotation(HumanBoneId.LeftHand, 2, -1f),
                new MuscleBoneRotation(HumanBoneId.RightHand, 2, 1f)
            }),
            new("hands.fist", "yoink.editor.muscle.slider.hands.fist", Hands, 80f, FingerRotations(AllFingers())),
            new("hands.thumb", "yoink.editor.muscle.slider.hands.thumb", Hands, 70f, FingerRotations(new[]
            {
                HumanBoneId.LeftThumbProximal, HumanBoneId.LeftThumbIntermediate, HumanBoneId.LeftThumbDistal,
                HumanBoneId.RightThumbProximal, HumanBoneId.RightThumbIntermediate, HumanBoneId.RightThumbDistal
            })),
            new("hands.index", "yoink.editor.muscle.slider.hands.index", Hands, 80f, FingerRotations(new[]
            {
                HumanBoneId.LeftIndexProximal, HumanBoneId.LeftIndexIntermediate, HumanBoneId.LeftIndexDistal,
                HumanBoneId.RightIndexProximal, HumanBoneId.RightIndexIntermediate, HumanBoneId.RightIndexDistal
            })),
            new("hands.middle", "yoink.editor.muscle.slider.hands.middle", Hands, 80f, FingerRotations(new[]
            {
                HumanBoneId.LeftMiddleProximal, HumanBoneId.LeftMiddleIntermediate, HumanBoneId.LeftMiddleDistal,
                HumanBoneId.RightMiddleProximal, HumanBoneId.RightMiddleIntermediate, HumanBoneId.RightMiddleDistal
            })),
            new("hands.ring", "yoink.editor.muscle.slider.hands.ring", Hands, 80f, FingerRotations(new[]
            {
                HumanBoneId.LeftRingProximal, HumanBoneId.LeftRingIntermediate, HumanBoneId.LeftRingDistal,
                HumanBoneId.RightRingProximal, HumanBoneId.RightRingIntermediate, HumanBoneId.RightRingDistal
            })),
            new("hands.little", "yoink.editor.muscle.slider.hands.little", Hands, 80f, FingerRotations(new[]
            {
                HumanBoneId.LeftLittleProximal, HumanBoneId.LeftLittleIntermediate, HumanBoneId.LeftLittleDistal,
                HumanBoneId.RightLittleProximal, HumanBoneId.RightLittleIntermediate, HumanBoneId.RightLittleDistal
            }))
        };
        return list.ToArray();
    }

    private static HumanBoneId[] AllFingers()
    {
        var bones = new List<HumanBoneId>();
        foreach (HumanBoneId id in Enum.GetValues<HumanBoneId>())
            if (id.ToString().Contains("Thumb", StringComparison.Ordinal) ||
                id.ToString().Contains("Index", StringComparison.Ordinal) ||
                id.ToString().Contains("Middle", StringComparison.Ordinal) ||
                id.ToString().Contains("Ring", StringComparison.Ordinal) ||
                id.ToString().Contains("Little", StringComparison.Ordinal))
                bones.Add(id);
        return bones.ToArray();
    }

    private static MuscleBoneRotation[] FingerRotations(HumanBoneId[] bones)
    {
        var rotations = new MuscleBoneRotation[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            string name = bones[i].ToString();
            bool left = name.StartsWith("Left", StringComparison.Ordinal);
            // The thumb points across the palm in T-pose and forward in VRM rigs; rotating it around the
            // character up axis curls it toward the hand in T-pose, A-pose and VRM rest poses.
            if (name.Contains("Thumb", StringComparison.Ordinal))
                rotations[i] = new MuscleBoneRotation(bones[i], 1, left ? 1f : -1f);
            else
                rotations[i] = new MuscleBoneRotation(bones[i], 2, left ? -1f : 1f);
        }
        return rotations;
    }
}
