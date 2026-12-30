using System.Numerics;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>Kind of edit stored in the undo history, used to show a readable label per step.</summary>
public enum AnimationUndoKind
{
    Edit = 0,
    AddKey,
    DeleteKey,
    MoveKeys,
    Value,
    Paste,
    Mirror,
    Pose,
    Ik,
    Transform,
    Clip,
    Layer,
    Tools
}

/// <summary>One key of the cross-session key clipboard, serialized to a small JSON file.</summary>
public sealed class AnimationClipboardKeyDto
{
    public int NodeIndex { get; set; }
    public int Kind { get; set; }
    public int RelativeFrame { get; set; }
    public bool IsQuaternion { get; set; }
    public float[] Vector { get; set; } = new float[3];
    public float[] Rotation { get; set; } = new float[4] { 0f, 0f, 0f, 1f };
    public int Interpolation { get; set; }
    public float[] InTangent { get; set; } = new float[3];
    public float[] OutTangent { get; set; } = new float[3];
    public float InWeight { get; set; } = 1f;
    public float OutWeight { get; set; } = 1f;
}

/// <summary>Undo history, shared key clipboard, live pose mirror, motion path keys and IK extras of the
/// Animation Editor session. Kept in this part so the main session file stays readable.</summary>
public sealed partial class AnimationEditSession
{
    // ------------------------------------------------------------------ Undo history

    /// <summary>Kinds of the stored undo steps, newest first.</summary>
    public IReadOnlyList<AnimationUndoKind> UndoHistoryKinds => _undo.Select(s => s.Kind).ToList();

    /// <summary>Kinds of the stored redo steps, newest first.</summary>
    public IReadOnlyList<AnimationUndoKind> RedoHistoryKinds => _redo.Select(s => s.Kind).ToList();

    /// <summary>Undoes up to <paramref name="steps"/> steps. Returns how many steps were undone.</summary>
    public int UndoTo(int steps)
    {
        int done = 0;
        for (int i = 0; i < steps; i++)
        {
            if (!Undo()) break;
            done++;
        }
        return done;
    }

    /// <summary>Redoes up to <paramref name="steps"/> steps. Returns how many steps were redone.</summary>
    public int RedoTo(int steps)
    {
        int done = 0;
        for (int i = 0; i < steps; i++)
        {
            if (!Redo()) break;
            done++;
        }
        return done;
    }

    // ------------------------------------------------------------------ Cross-session key clipboard

    /// <summary>Serializes the copied keys to JSON so they can be pasted into another clip or session.</summary>
    public string ExportClipboardJson()
    {
        var dto = new List<AnimationClipboardKeyDto>(_clipboard.Count);
        foreach (var clip in _clipboard)
        {
            dto.Add(new AnimationClipboardKeyDto
            {
                NodeIndex = clip.NodeIndex,
                Kind = (int)clip.Kind,
                RelativeFrame = clip.RelativeFrame,
                IsQuaternion = clip.IsQuaternion,
                Vector = new[] { clip.Vector.X, clip.Vector.Y, clip.Vector.Z },
                Rotation = new[] { clip.Rotation.X, clip.Rotation.Y, clip.Rotation.Z, clip.Rotation.W },
                Interpolation = (int)clip.Interpolation,
                InTangent = new[] { clip.InTangent.X, clip.InTangent.Y, clip.InTangent.Z },
                OutTangent = new[] { clip.OutTangent.X, clip.OutTangent.Y, clip.OutTangent.Z },
                InWeight = clip.InWeight,
                OutWeight = clip.OutWeight
            });
        }
        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Loads copied keys from JSON written by <see cref="ExportClipboardJson"/>. Returns the key count.</summary>
    public int ImportClipboardJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            var dto = JsonSerializer.Deserialize<List<AnimationClipboardKeyDto>>(json);
            if (dto == null) return 0;
            var keys = new List<ClipKey>();
            foreach (var k in dto)
            {
                if (k == null || k.Vector.Length < 3 || k.Rotation.Length < 4 || k.InTangent.Length < 3 || k.OutTangent.Length < 3) continue;
                float[] v = k.Vector, r = k.Rotation, it = k.InTangent, ot = k.OutTangent;
                if (!float.IsFinite(v[0]) || !float.IsFinite(v[1]) || !float.IsFinite(v[2])) continue;
                if (!float.IsFinite(r[0]) || !float.IsFinite(r[1]) || !float.IsFinite(r[2]) || !float.IsFinite(r[3])) continue;
                keys.Add(new ClipKey
                {
                    NodeIndex = k.NodeIndex,
                    Kind = (AnimationPropertyKind)Math.Clamp(k.Kind, 0, 2),
                    RelativeFrame = k.RelativeFrame,
                    IsQuaternion = k.IsQuaternion,
                    Vector = new Vector3(v[0], v[1], v[2]),
                    Rotation = Quaternion.Normalize(new Quaternion(r[0], r[1], r[2], r[3])),
                    Interpolation = (KeyInterpolation)Math.Clamp(k.Interpolation, 0, 2),
                    InTangent = new Vector3(it[0], it[1], it[2]),
                    OutTangent = new Vector3(ot[0], ot[1], ot[2]),
                    InWeight = float.IsFinite(k.InWeight) ? k.InWeight : 1f,
                    OutWeight = float.IsFinite(k.OutWeight) ? k.OutWeight : 1f
                });
            }
            if (keys.Count == 0) return 0;
            _clipboard.Clear();
            _clipboard.AddRange(keys);
            return _clipboard.Count;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    // ------------------------------------------------------------------ Bone mirror and live mirror

    /// <summary>Returns the left/right partner bone of a bone (by name), or -1 when it has no partner.</summary>
    public int FindMirroredBone(int nodeIndex)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return -1;
        string? mirroredName = MirrorName(_scene.Nodes[nodeIndex].Name ?? "");
        if (string.IsNullOrEmpty(mirroredName)) return -1;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (i == nodeIndex) continue;
            if (string.Equals(_scene.Nodes[i].Name, mirroredName, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    /// <summary>Applies the mirrored rotation of a pose edit made on one bone to its left/right partner bone
    /// (live pose mirror). The world axis is mirrored on the X plane through the model center.</summary>
    public bool MirrorRotateBoneWorldAxis(int sourceNode, Vector3 sourceWorldAxis, float radians)
    {
        int partner = FindMirroredBone(sourceNode);
        if (partner < 0) return false;
        Vector3 mirroredAxis = new(sourceWorldAxis.X, -sourceWorldAxis.Y, -sourceWorldAxis.Z);
        return RotateBoneWorldAxis(partner, mirroredAxis, radians);
    }

    // ------------------------------------------------------------------ Motion path key editing

    /// <summary>World matrix of a node at a frame, sampled from the animation curves.</summary>
    public bool TryGetWorldMatrixAtFrame(int frame, int nodeIndex, out Matrix4x4 nodeWorld)
    {
        nodeWorld = Matrix4x4.Identity;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        int n = _scene.Nodes.Count;
        double tick = TickOfFrame(Math.Clamp(frame, 0, LastFrame));
        var channels = new AnimationChannelData?[n];
        foreach (var ch in _animation.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < n) channels[ch.NodeIndex] = ch;
        var world = new Matrix4x4[n];
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            var node = _scene.Nodes[i];
            Vector3 p = node.BasePosition;
            Quaternion r = node.BaseRotation;
            Vector3 s = node.BaseScale;
            if (channels[i] is { } ch)
            {
                if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
                if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
            }
            var local = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(QuatSafe(r)) * Matrix4x4.CreateTranslation(p);
            int parent = node.Parent;
            world[i] = parent >= 0 && parent < n ? local * world[parent] : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
        nodeWorld = world[nodeIndex];
        return true;
    }

    /// <summary>World matrix of a node in the rest pose (base transforms).</summary>
    public bool TryGetRestWorldMatrix(int nodeIndex, out Matrix4x4 nodeWorld)
    {
        nodeWorld = Matrix4x4.Identity;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        int n = _scene.Nodes.Count;
        var world = new Matrix4x4[n];
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            var node = _scene.Nodes[i];
            var local = Matrix4x4.CreateScale(node.BaseScale) * Matrix4x4.CreateFromQuaternion(QuatSafe(node.BaseRotation)) * Matrix4x4.CreateTranslation(node.BasePosition);
            int parent = node.Parent;
            world[i] = parent >= 0 && parent < n
                ? local * world[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
        nodeWorld = world[nodeIndex];
        return true;
    }

    /// <summary>Sets the position key of a bone at a frame to a world position (motion path editing). Adds the key
    /// when allowed. Returns false when there is no channel or the value is not finite.</summary>
    public bool SetPositionKeyWorld(int nodeIndex, int frame, Vector3 worldPos, bool addIfMissing)
    {
        if (_scene == null || !IsFinite(worldPos)) return false;
        if (nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        frame = Math.Clamp(frame, 0, Math.Max(0, LastFrame));
        var ch = FindChannel(nodeIndex);
        if (ch == null || ch.PositionKeys.Length == 0) return false;
        if (FindVectorKeyAtFrame(ch.PositionKeys, frame) == null && !addIfMissing) return false;
        if (!TryGetWorldMatrixAtFrame(frame, nodeIndex, out var _)) return false;
        Vector3 local;
        int parent = _scene.Nodes[nodeIndex].Parent;
        if (parent >= 0 && parent < _scene.Nodes.Count && TryGetWorldMatrixAtFrame(frame, parent, out var parentWorld))
        {
            if (!Matrix4x4.Invert(parentWorld, out var inverse)) return false;
            local = Vector3.Transform(worldPos, inverse);
        }
        else
        {
            float rescale = _scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f;
            local = worldPos / rescale;
        }
        if (!IsFinite(local)) return false;
        PushUndo(AnimationUndoKind.MoveKeys);
        double tick = TickOfFrame(frame);
        ch.PositionKeys = UpsertVectorValue(ch.PositionKeys, tick, frame, local);
        AfterEdit();
        return true;
    }

    /// <summary>World position of the position key of a bone at a frame.</summary>
    public bool TryGetPositionKeyWorld(int nodeIndex, int frame, out Vector3 worldPos)
    {
        worldPos = default;
        var ch = FindChannel(nodeIndex);
        if (ch == null || ch.PositionKeys.Length == 0) return false;
        frame = Math.Clamp(frame, 0, Math.Max(0, LastFrame));
        if (!TryGetWorldMatrixAtFrame(frame, nodeIndex, out var world)) return false;
        worldPos = world.Translation;
        return IsFinite(worldPos);
    }

    // ------------------------------------------------------------------ IK extras: stretch, twist, foot roll, root motion, hinge

    /// <summary>Sets the maximum stretch fraction (0 to 1) of a limb IK chain. 0 disables stretching.</summary>
    public void SetIkLimbStretchMax(int endNode, float maxFraction)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(maxFraction)) return;
        setup.StretchMax = Math.Clamp(maxFraction, 0f, 1f);
    }

    /// <summary>Sets the maximum compression fraction (0 to 0.6) of a limb IK chain. 0 disables compression.
    /// While compressing, the bones get wider to keep their volume.</summary>
    public void SetIkLimbCompressMax(int endNode, float maxFraction)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(maxFraction)) return;
        setup.CompressMax = Math.Clamp(maxFraction, 0f, 0.6f);
    }

    /// <summary>Sets the twist share (0 to 0.5) of a limb: part of the lower bone roll moves to the upper bone.</summary>
    public void SetIkLimbTwistShare(int endNode, float share)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(share)) return;
        setup.TwistShare = Math.Clamp(share, 0f, 0.5f);
    }

    public void SetIkLimbFootRoll(int endNode, bool enabled)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.FootRoll = enabled;
    }

    public void SetIkLimbToeNode(int endNode, int toeNode)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.ToeNode = toeNode;
    }

    public void SetIkLimbFollowRootMotion(int endNode, bool enabled)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.FollowRootMotion = enabled;
    }

    /// <summary>First real child bone of a limb end bone (the toe bone of a foot), or -1 when there is none.</summary>
    public int IkAutoToeNode(int endNode)
    {
        if (_scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return -1;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (_scene.Nodes[i].Parent != endNode) continue;
            if (IsTransformHelperNode(_scene.Nodes[i])) continue;
            return i;
        }
        return -1;
    }

    /// <summary>Sets the hinge axis of a bone: -1 free, 0 X, 1 Y, 2 Z. With a hinge, the two other Euler axes are
    /// kept at zero before the joint limits are applied.</summary>
    public void SetJointHinge(int nodeIndex, int axis)
    {
        if (nodeIndex < 0) return;
        axis = Math.Clamp(axis, -1, 2);
        if (axis < 0) _jointHinge.Remove(nodeIndex);
        else _jointHinge[nodeIndex] = axis;
    }

    public void ClearJointHinge(int nodeIndex) => _jointHinge.Remove(nodeIndex);

    public bool TryGetJointHinge(int nodeIndex, out int axis) => _jointHinge.TryGetValue(nodeIndex, out axis);

    public IEnumerable<int> JointHingeNodes => _jointHinge.Keys;

    private readonly Dictionary<int, int> _jointHinge = new();
    private float _ikStretchMax;
    private float _ikCompressMax;
    private float _ikTwistShare;

    /// <summary>Applies the hinge projection (zero the other axes) and then the joint limits.</summary>
    /// <summary>Clamps an angle to [lo, hi] with a smooth damping band of <paramref name="soft"/> radians
    /// before each limit (0 = hard clamp). Used by joint limits while solving IK.</summary>
    private static float SoftClampDegrees(float value, float lo, float hi, float soft)
    {
        if (!(soft > 1e-5f)) return Math.Clamp(value, lo, hi);
        if (value <= lo) return lo;
        if (value >= hi) return hi;
        float margin = MathF.Min(soft, (hi - lo) * 0.5f);
        if (margin <= 1e-5f) return Math.Clamp(value, lo, hi);
        if (value > hi - margin)
        {
            float t = (value - (hi - margin)) / margin;
            return hi - margin + margin * MathF.Tanh(t);
        }
        if (value < lo + margin)
        {
            float t = ((lo + margin) - value) / margin;
            return lo + margin - margin * MathF.Tanh(t);
        }
        return value;
    }

    private Quaternion ApplyHingeAndLimit(int nodeIndex, Quaternion rot)
    {
        bool hasHinge = _jointHinge.TryGetValue(nodeIndex, out int hinge);
        Vector3 min = default, max = default;
        bool hasLimit = _jointMinDeg.TryGetValue(nodeIndex, out min) && _jointMaxDeg.TryGetValue(nodeIndex, out max);
        bool hasSwingTwist = _jointSwingDeg.ContainsKey(nodeIndex);
        float humanSwing = 0f, humanTwistMin = 0f, humanTwistMax = 0f;
        bool hasHuman = HumanoidJointLimitsEnabled && TryGetHumanoidJointLimits(nodeIndex, out humanSwing, out humanTwistMin, out humanTwistMax);
        if (!hasHinge && !hasLimit && !hasSwingTwist && !hasHuman) return rot;
        Quaternion limited = rot;
        if (hasHinge || hasLimit)
        {
            Vector3 raw = AnimationSampler.ToEuler(rot);
            Vector3 e = hasHinge
                ? new Vector3(hinge == 0 ? raw.X : 0f, hinge == 1 ? raw.Y : 0f, hinge == 2 ? raw.Z : 0f)
                : raw;
            if (hasLimit)
            {
                const float deg = MathF.PI / 180f;
                float soft = Math.Clamp(_ikSoftLimitDeg, 0f, 30f) * deg;
                e = new Vector3(
                    SoftClampDegrees(e.X, min.X * deg, max.X * deg, soft),
                    SoftClampDegrees(e.Y, min.Y * deg, max.Y * deg, soft),
                    SoftClampDegrees(e.Z, min.Z * deg, max.Z * deg, soft));
            }
            bool unchanged = hasLimit && !hasHinge && Vector3.DistanceSquared(e, AnimationSampler.ToEuler(rot)) < 1e-12f;
            limited = unchanged ? ApplySwingTwistLimit(nodeIndex, rot) : ApplySwingTwistLimit(nodeIndex, QuatSafe(AnimationSampler.FromEuler(e)));
        }
        else if (hasSwingTwist)
        {
            limited = ApplySwingTwistLimit(nodeIndex, rot);
        }
        if (hasHuman) limited = ApplyHumanoidJointLimit(nodeIndex, limited, humanSwing, humanTwistMin, humanTwistMax);
        return limited;
    }

    /// <summary>Default anatomical limits of humanoid joints (swing and twist around the bone axis, relative to
    /// the bind pose). They are on by default and can be turned off to animate a broken bone.</summary>
    public bool HumanoidJointLimitsEnabled { get; set; } = true;

    private ModelScene? _humanoidLimitScene;
    private Dictionary<int, HumanBoneId>? _humanoidLimitNodes;

    private bool TryGetHumanoidJointLimits(int nodeIndex, out float swing, out float twistMin, out float twistMax)
    {
        swing = 0f; twistMin = 0f; twistMax = 0f;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        if (!ReferenceEquals(_humanoidLimitScene, _scene) || _humanoidLimitNodes == null)
        {
            _humanoidLimitScene = _scene;
            _humanoidLimitNodes = new Dictionary<int, HumanBoneId>();
            foreach (var pair in HumanoidRigDetector.Detect(_scene))
                if (pair.Value >= 0 && pair.Value < _scene.Nodes.Count) _humanoidLimitNodes[pair.Value] = pair.Key;
        }
        if (!_humanoidLimitNodes.TryGetValue(nodeIndex, out var id)) return false;
        switch (id)
        {
            case HumanBoneId.Hips: swing = 100f; twistMin = -90f; twistMax = 90f; break;
            case HumanBoneId.Spine: swing = 60f; twistMin = -45f; twistMax = 45f; break;
            case HumanBoneId.Chest: swing = 60f; twistMin = -45f; twistMax = 45f; break;
            case HumanBoneId.UpperChest: swing = 50f; twistMin = -40f; twistMax = 40f; break;
            case HumanBoneId.Neck: swing = 60f; twistMin = -70f; twistMax = 70f; break;
            case HumanBoneId.Head: swing = 50f; twistMin = -70f; twistMax = 70f; break;
            case HumanBoneId.LeftShoulder:
            case HumanBoneId.RightShoulder: swing = 80f; twistMin = -45f; twistMax = 45f; break;
            case HumanBoneId.LeftUpperArm:
            case HumanBoneId.RightUpperArm: swing = 160f; twistMin = -100f; twistMax = 100f; break;
            case HumanBoneId.LeftLowerArm:
            case HumanBoneId.RightLowerArm: swing = 150f; twistMin = -90f; twistMax = 90f; break;
            case HumanBoneId.LeftHand:
            case HumanBoneId.RightHand: swing = 80f; twistMin = -90f; twistMax = 90f; break;
            case HumanBoneId.LeftUpperLeg:
            case HumanBoneId.RightUpperLeg: swing = 140f; twistMin = -90f; twistMax = 90f; break;
            case HumanBoneId.LeftLowerLeg:
            case HumanBoneId.RightLowerLeg: swing = 150f; twistMin = -25f; twistMax = 25f; break;
            case HumanBoneId.LeftFoot:
            case HumanBoneId.RightFoot: swing = 70f; twistMin = -40f; twistMax = 40f; break;
            case HumanBoneId.LeftToes:
            case HumanBoneId.RightToes: swing = 50f; twistMin = -15f; twistMax = 15f; break;
            default: swing = 110f; twistMin = -30f; twistMax = 30f; break;
        }
        return true;
    }

    private Quaternion ApplyHumanoidJointLimit(int nodeIndex, Quaternion rot, float swingMax, float twistMin, float twistMax)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return rot;
        Quaternion baseRot = Quaternion.Normalize(_scene.Nodes[nodeIndex].BaseRotation);
        if (!IsFiniteQuat(baseRot)) baseRot = Quaternion.Identity;
        Quaternion delta = Quaternion.Normalize(Quaternion.Inverse(baseRot) * QuatSafe(rot));
        // Quaternions q and -q are the same rotation: use the positive-W half so the twist angle stays in
        // -180..180 instead of jumping to 360 when an IK solve leaves a negated quaternion.
        if (delta.W < 0f) delta = Quaternion.Negate(delta);
        // Twist around the local Y bone axis and swing as the remaining rotation (same convention as the
        // per-bone swing-twist limits).
        Quaternion twistRaw = new(0f, delta.Y, 0f, delta.W);
        float len = twistRaw.Length();
        Quaternion twist = len > 1e-8f ? Quaternion.Normalize(twistRaw) : Quaternion.Identity;
        Quaternion swing = Quaternion.Normalize(delta * Quaternion.Inverse(twist));
        if (swing.W < 0f) swing = Quaternion.Negate(swing);
        float twistDeg = 2f * MathF.Atan2(twist.Y, twist.W) * 180f / MathF.PI;
        twistDeg = Math.Clamp(twistDeg, twistMin, twistMax);
        twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, twistDeg * MathF.PI / 180f);
        Vector3 swingVec = new(swing.X, swing.Y, swing.Z);
        float swingLen = swingVec.Length();
        float swingDeg = 2f * MathF.Atan2(swingLen, Math.Clamp(swing.W, -1f, 1f)) * 180f / MathF.PI;
        if (swingDeg > swingMax && swingLen > 1e-8f)
        {
            float scale = MathF.Sin(swingMax * MathF.PI / 360f) / swingLen;
            swing = Quaternion.Normalize(new Quaternion(swingVec * scale, MathF.Cos(swingMax * MathF.PI / 360f)));
        }
        if (_humanoidLimitNodes != null && _humanoidLimitNodes.TryGetValue(nodeIndex, out var humanId))
            swing = ConstrainHumanoidHingeSwing(nodeIndex, humanId, swing);
        // The decomposition above is delta = swing * twist (swing = delta * inverse(twist)); compose it in
        // the same order, so a rotation inside the limits is returned unchanged instead of drifting a little
        // on every solve.
        return Quaternion.Normalize(baseRot * Quaternion.Normalize(swing * twist));
    }

    /// <summary>Knees and elbows bend only one way: blocks hyperextension and keeps the bend near the natural
    /// hinge axis (legs toward the back, arms toward the front), with a small sideways allowance.</summary>
    private Quaternion ConstrainHumanoidHingeSwing(int nodeIndex, HumanBoneId id, Quaternion swing)
    {
        bool knee = id is HumanBoneId.LeftLowerLeg or HumanBoneId.RightLowerLeg;
        bool elbow = id is HumanBoneId.LeftLowerArm or HumanBoneId.RightLowerArm;
        if (!knee && !elbow) return swing;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return swing;
        HumanBoneId childId;
        if (knee) childId = id == HumanBoneId.LeftLowerLeg ? HumanBoneId.LeftFoot : HumanBoneId.RightFoot;
        else childId = id == HumanBoneId.LeftLowerArm ? HumanBoneId.LeftHand : HumanBoneId.RightHand;
        int childNode = HumanoidNodeForLimit(childId);
        if (childNode < 0 || childNode == nodeIndex)
        {
            // Fallback: use the direct child bone of the joint.
            childNode = -1;
            for (int i = 0; i < _scene.Nodes.Count; i++)
                if (_scene.Nodes[i].Parent == nodeIndex && i != nodeIndex) { childNode = i; break; }
        }
        if (childNode < 0 || childNode == nodeIndex) return swing;
        if (!TryGetRestWorldPosition(nodeIndex, out var jointPos) || !TryGetRestWorldPosition(childNode, out var childPos)) return swing;
        Vector3 childDir = childPos - jointPos;
        if (childDir.LengthSquared() < 1e-10f) return swing;
        childDir = Vector3.Normalize(childDir);
        if (!TryGetRestWorldMatrix(nodeIndex, out var restM)) return swing;
        Quaternion restWorld = Quaternion.Normalize(QuatFromMatrix(RotationPart(restM)));
        Quaternion invRestWorld = Quaternion.Inverse(restWorld);
        // Work in the swing's own (rest-relative local) frame. Converting the rest child direction and the
        // desired bend direction into that frame keeps the hinge correct whatever the parent bones are doing
        // (hip raised, arm lowered, torso bent). Using the rest world rotation directly rejected valid bends
        // as soon as a shoulder or hip moved, so elbows and knees stopped reaching their targets.
        Vector3 childLocal = Vector3.Normalize(Vector3.Transform(childDir, invRestWorld));
        // Same body forward the IK solver uses for its natural bend hint, so knees and elbows bend in the
        // plane the hinge allows instead of fighting the limit and stopping short of the target.
        Vector3 forward = TryGetHumanoidForward(out var bodyForward) ? bodyForward : Vector3.UnitZ;
        Vector3 desired = knee ? -forward : forward;
        Vector3 desiredLocal = Vector3.Transform(desired, invRestWorld);
        desiredLocal -= childLocal * Vector3.Dot(desiredLocal, childLocal);
        if (desiredLocal.LengthSquared() < 1e-8f) return swing;
        desiredLocal = Vector3.Normalize(desiredLocal);
        HumanBoneId parentId;
        if (knee) parentId = id == HumanBoneId.LeftLowerLeg ? HumanBoneId.LeftUpperLeg : HumanBoneId.RightUpperLeg;
        else parentId = id == HumanBoneId.LeftLowerArm ? HumanBoneId.LeftUpperArm : HumanBoneId.RightUpperArm;
        int parentNode = HumanoidNodeForLimit(parentId);
        Vector3 parentDir = default;
        bool hasParentDir = false;
        if (parentNode >= 0 && parentNode != nodeIndex && TryGetRestWorldPosition(parentNode, out var parentRestPos))
        {
            Vector3 pv = jointPos - parentRestPos;
            if (pv.LengthSquared() > 1e-10f) { parentDir = Vector3.Normalize(pv); hasParentDir = true; }
        }
        Vector3 axisLocal = Vector3.Normalize(Vector3.Cross(childLocal, desiredLocal));
        Vector3 parentLocal = hasParentDir ? Vector3.Normalize(Vector3.Transform(parentDir, invRestWorld)) : childLocal;
        // A limb bone can rest slightly bent (T-pose elbows are not perfectly straight). Rotating the joint
        // toward the straight line is not hyperextension: allow it down to the straight pose, and block only
        // what would cross to the wrong side. Without this an elbow or knee could never straighten and the
        // limb stopped a few centimetres short of its real reach.
        float restBend = MathF.Atan2(
            Vector3.Dot(Vector3.Cross(parentLocal, childLocal), axisLocal),
            Math.Clamp(Vector3.Dot(parentLocal, childLocal), -1f, 1f));
        if (swing.W < 0f) swing = Quaternion.Negate(swing);
        // Fast path: when the solved bend already stays inside the allowed hinge cone (at most 18 degrees off
        // the natural knee or elbow side, including straightening a slightly bent rest limb), keep the solved
        // rotation untouched. The target is then reached exactly; the clamp below only fixes bad bends.
        Vector3 naturalChild = Vector3.Transform(desired, invRestWorld);
        naturalChild -= parentLocal * Vector3.Dot(naturalChild, parentLocal);
        if (naturalChild.LengthSquared() > 1e-8f)
        {
            naturalChild = Vector3.Normalize(naturalChild);
            Vector3 movedChild = Vector3.Transform(childLocal, swing);
            Vector3 bendVec = movedChild - parentLocal * Vector3.Dot(movedChild, parentLocal);
            float bendSize = bendVec.Length();
            const float allowedConeDeg = 18f;
            if (bendSize < 1e-4f || Vector3.Dot(bendVec / bendSize, naturalChild) >= MathF.Cos(allowedConeDeg * MathF.PI / 180f))
                return swing;
        }
        Vector3 v = new(swing.X, swing.Y, swing.Z);
        float along = Vector3.Dot(v, axisLocal);
        if (along <= 1e-7f && restBend <= 1e-6f) return Quaternion.Identity;
        float bendAngle = 2f * MathF.Atan2(along, MathF.Max(1e-6f, swing.W));
        float minBend = -MathF.Max(0f, restBend);
        // Positive bend opens the joint toward the natural side; below minBend it would hyperextend.
        if (bendAngle < minBend)
        {
            if (minBend <= -1e-6f) bendAngle = minBend;
            else return Quaternion.Identity;
        }
        Quaternion bendQ = bendAngle >= 0f
            ? Quaternion.CreateFromAxisAngle(axisLocal, bendAngle)
            : Quaternion.CreateFromAxisAngle(-axisLocal, -bendAngle);
        bendQ = Quaternion.Normalize(bendQ);
        Quaternion side = Quaternion.Normalize(Quaternion.Inverse(bendQ) * swing);
        Vector3 sideVec = new(side.X, side.Y, side.Z);
        float sideLen = sideVec.Length();
        const float maxSideDeg = 18f;
        float sideDeg = 2f * MathF.Atan2(sideLen, MathF.Abs(side.W)) * 180f / MathF.PI;
        if (sideDeg > maxSideDeg && sideLen > 1e-8f)
        {
            float scale = MathF.Sin(maxSideDeg * MathF.PI / 360f) / sideLen;
            side = Quaternion.Normalize(new Quaternion(sideVec * scale, MathF.Cos(maxSideDeg * MathF.PI / 360f)));
        }
        return Quaternion.Normalize(bendQ * side);
    }

    private int HumanoidNodeForLimit(HumanBoneId id)
    {
        if (_humanoidLimitNodes == null) return -1;
        foreach (var pair in _humanoidLimitNodes)
            if (pair.Value == id) return pair.Key;
        return -1;
    }

    /// <summary>Root (top ancestor) motion offset at the current frame relative to frame 0. Used to keep an IK
    /// target planted in the world while the root moves.</summary>
    private Vector3 RootMotionOffsetFor(int endNode)
    {
        if (_scene == null || _scene.Nodes.Count == 0) return Vector3.Zero;
        int n = _scene.Nodes.Count;
        int root = Math.Clamp(endNode, 0, n - 1);
        int guard = 0;
        while (root >= 0 && root < n && _scene.Nodes[root].Parent >= 0 && guard++ < n)
            root = _scene.Nodes[root].Parent;
        if (root < 0 || root >= n) return Vector3.Zero;
        var current = new Vector3[n];
        var start = new Vector3[n];
        if (!TryGetWorldPositionsAtFrame(CurrentFrame, current) || !TryGetWorldPositionsAtFrame(0, start)) return Vector3.Zero;
        Vector3 offset = current[root] - start[root];
        return IsFinite(offset) ? offset : Vector3.Zero;
    }

    /// <summary>Distributes part of the lower bone twist to the upper bone of a two-bone chain and keeps the end
    /// bone on its target.</summary>
    private void ApplyTwistShare(int mid, int upper, int endNode, Vector3 target, Matrix4x4[] worldBase,
        Dictionary<int, Quaternion> newRot)
    {
        var world = new Matrix4x4[worldBase.Length];
        ComputeWorldWith(newRot, world);
        Vector3 axisWorld = world[endNode].Translation - world[mid].Translation;
        if (axisWorld.LengthSquared() < 1e-10f) return;
        axisWorld = Vector3.Normalize(axisWorld);
        if (!TryGetRestWorldMatrix(mid, out var restMid)) return;
        Quaternion solved = QuatFromMatrix(RotationPart(world[mid]));
        Quaternion rest = QuatFromMatrix(RotationPart(restMid));
        Quaternion delta = Quaternion.Normalize(solved * Quaternion.Inverse(rest));
        Vector3 v = new(delta.X, delta.Y, delta.Z);
        float angle = 2f * MathF.Atan2(Vector3.Dot(v, axisWorld), delta.W);
        if (angle > MathF.PI) angle -= 2f * MathF.PI;
        if (angle < -MathF.PI) angle += 2f * MathF.PI;
        float move = angle * _ikTwistShare;
        if (MathF.Abs(move) < 1e-4f) return;
        Vector3 axisUpper = world[mid].Translation - world[upper].Translation;
        if (axisUpper.LengthSquared() < 1e-10f) return;
        axisUpper = Vector3.Normalize(axisUpper);
        Matrix4x4 dUpper = Matrix4x4.CreateFromAxisAngle(axisUpper, -move);
        Matrix4x4 rpU = ParentWorldRotation(world, upper);
        Matrix4x4 lu = Matrix4x4.CreateFromQuaternion(newRot[upper]) * rpU * dUpper * Matrix4x4.Transpose(rpU);
        newRot[upper] = QuatFromMatrix(lu);
        // Aim the lower bone again so the end bone stays on the IK target after the upper roll.
        ComputeWorldWith(newRot, world);
        Vector3 e1 = world[mid].Translation, h1 = world[endNode].Translation;
        Vector3 v0 = h1 - e1, v1 = target - e1;
        if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) return;
        Matrix4x4 dMid = RotationBetween(v0, v1);
        Matrix4x4 rpM = ParentWorldRotation(world, mid);
        Matrix4x4 lm = Matrix4x4.CreateFromQuaternion(newRot[mid]) * rpM * dMid * Matrix4x4.Transpose(rpM);
        newRot[mid] = QuatFromMatrix(lm);
    }

    /// <summary>Foot roll: rotates the foot around the toe (ankle below the toe height) or around the heel (ankle
    /// above it) instead of leaving the foot flat, so the ball or the heel stays planted.</summary>
    private bool ApplyFootRoll(int endNode, IkLimbSetup setup)
    {
        if (!_hasPose || _scene == null) return false;
        int toe = setup.ToeNode >= 0 && setup.ToeNode < _scene.Nodes.Count ? setup.ToeNode : IkAutoToeNode(endNode);
        if (toe < 0 || toe == endNode) return false;
        if (!TryGetRestWorldPosition(endNode, out var a0) || !TryGetRestWorldPosition(toe, out var b0)) return false;
        var world = ComputeWorkingWorld();
        Vector3 t = world[endNode].Translation;
        const float eps = 1e-4f;
        Vector2 flatRest = new(b0.X - a0.X, b0.Z - a0.Z);
        float flatLen = flatRest.Length();
        if (flatLen < 1e-5f) return false;
        Vector3 forward = new(flatRest.X / flatLen, 0f, flatRest.Y / flatLen);
        // Heel, ball and toe zones: the foot pivots on the ball (between ankle and toe) in both directions.
        // With the ankle below rest the heel rests and the toes lift (heel support); with the ankle above rest
        // the heel lifts and the toes point down (toe support). The two zones tilt the foot opposite ways.
        Vector3 ball = Vector3.Lerp(a0, b0, 0.7f);
        Matrix4x4 delta = Matrix4x4.Identity;
        if (t.Y < a0.Y - eps || t.Y > a0.Y + eps)
        {
            Vector3 from = a0 - ball, to = t - ball;
            if (from.LengthSquared() > 1e-10f && to.LengthSquared() > 1e-10f) delta = RotationBetween(from, to);
        }
        // Auto tilt: turning the foot left or right banks it slightly around its forward axis.
        Vector3 toeNow = world[toe].Translation;
        Vector3 curFlat = toeNow - t;
        curFlat.Y = 0f;
        float bank = 0f;
        if (curFlat.LengthSquared() > 1e-8f)
        {
            curFlat = Vector3.Normalize(curFlat);
            float yaw = MathF.Atan2(Vector3.Cross(forward, curFlat).Y, Math.Clamp(Vector3.Dot(forward, curFlat), -1f, 1f));
            if (MathF.Abs(yaw) > 0.02f) bank = Math.Clamp(yaw * 0.35f, -12f * MathF.PI / 180f, 12f * MathF.PI / 180f);
        }
        if (delta == Matrix4x4.Identity && MathF.Abs(bank) < 1e-5f) return false;
        if (!TryGetRestWorldMatrix(endNode, out var restM)) return false;
        if (MathF.Abs(bank) > 1e-5f) delta = Matrix4x4.CreateFromAxisAngle(forward, bank) * delta;
        Quaternion wantedWorld = QuatFromMatrix(RotationPart(delta * restM));
        int parent = _scene.Nodes[endNode].Parent;
        Quaternion parentRot = parent >= 0 && parent < world.Length ? QuatFromMatrix(RotationPart(world[parent])) : Quaternion.Identity;
        Quaternion local = Quaternion.Normalize(Quaternion.Inverse(parentRot) * wantedWorld);
        if (QuatClose(local, _workRot[endNode])) return false;
        _workRot[endNode] = local;
        if (AutoKey != AutoKeyMode.Off)
            WritePoseProperty(_animation, endNode, AnimationPropertyKind.Rotation, LocalPoseAt(endNode), AutoKey == AutoKeyMode.Update);
        return true;
    }

    /// <summary>Motion path key points of one bone: key frames with the world position of the bone at each frame.
    /// Uses the position keys when the bone is animated in position, otherwise every key frame of the bone.</summary>
    public bool TryGetMotionPathKeys(int nodeIndex, out List<(int Frame, Vector3 World)> keys)
    {
        keys = new List<(int Frame, Vector3 World)>();
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        bool hasPosition = false;
        foreach (var ch in _animation.Channels)
            if (ch.NodeIndex == nodeIndex && ch.PositionKeys.Length > 0) { hasPosition = true; break; }
        var frames = new SortedSet<int>();
        foreach (var row in Rows())
        {
            if (row.NodeIndex != nodeIndex) continue;
            if (hasPosition && row.Kind != AnimationPropertyKind.Position) continue;
            foreach (int frame in row.Frames) frames.Add(Math.Clamp(frame, 0, Math.Max(0, LastFrame)));
        }
        var scratch = new Vector3[_scene.Nodes.Count];
        foreach (int frame in frames)
            if (TryGetWorldPositionsAtFrame(frame, scratch)) keys.Add((frame, scratch[nodeIndex]));
        return keys.Count > 0;
    }

    /// <summary>Replaces the active clip with an autosave copy (recovery question asked when the editor opens).</summary>
    public void RestoreAnimation(AnimationData clip)
    {
        if (clip == null) return;
        SaveActiveLayerAnimation();
        _activeLayerIndex = -1;
        ReplaceRoot(clip);
        _selection.Clear();
        _undo.Clear();
        _redo.Clear();
        SyncClipTiming();
        ResetPose();
    }
}
