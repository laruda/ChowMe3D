using System.Numerics;

namespace Chowme.Core;

/// <summary>Extra IK helpers: diagnostics, clavicle and hip aids, end-bone orientation, collision avoidance,
/// soft limits, live-record threshold and quick fixes.</summary>
public sealed partial class AnimationEditSession
{
    private float _ikSoftLimitDeg;
    private float _ikRecordThresholdDeg;

    /// <summary>While IK auto-keys, ignore rotation changes smaller than this many degrees (0 = key every change).
    /// Useful when dragging IK handles live to avoid key spam.</summary>
    public float IkRecordThresholdDeg
    {
        get => _ikRecordThresholdDeg;
        set => _ikRecordThresholdDeg = float.IsFinite(value) ? Math.Clamp(value, 0f, 45f) : 0f;
    }

    private bool IkKeyDeltaAllowed(Quaternion a, Quaternion b)
    {
        if (_ikRecordThresholdDeg <= 1e-4f) return true;
        float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))), 0f, 1f);
        float deg = 2f * MathF.Acos(dot) * 180f / MathF.PI;
        return deg >= _ikRecordThresholdDeg;
    }

    /// <summary>Result of an IK limb check: reach, error, stretch, flexion and warning codes.</summary>
    public sealed class IkLimbDiagnostics
    {
        public int EndNode { get; set; } = -1;
        public bool HasLimb { get; set; }
        public float Reach { get; set; }
        public float TargetDistance { get; set; }
        public float EndError { get; set; }
        public float StretchPercent { get; set; }
        public float ElbowFlexDeg { get; set; }
        public List<string> Warnings { get; } = new();
        public List<Vector3> ChainPoints { get; } = new();
        public Vector3? CollisionPoint { get; set; }
    }

    public void SetIkLimbChainLength(int endNode, int chainLength)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.ChainLengthOverride = Math.Clamp(chainLength, 0, 4);
    }

    public void SetIkLimbPoleNode(int endNode, int poleNode)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.PoleNode = poleNode;
        if (poleNode >= 0) setup.HasPole = true;
    }

    /// <summary>Moves the target of a limb IK rig. When the target follows the body (or a grab node), its local
    /// offset is updated too, so the next automatic solve keeps the dragged position instead of snapping back.</summary>
    /// <summary>True when the limb has at least one keyed IK target.</summary>
    public bool HasIkTargetKeys(int endNode) => _ikLimbs.TryGetValue(endNode, out var setup) && setup.TargetKeys.Count > 0;

    /// <summary>Keys the world IK target of a limb at a frame.</summary>
    public bool SetIkTargetKey(int endNode, int frame, Vector3 target)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !IsFinite(target)) return false;
        int clamped = Math.Clamp(frame, 0, Math.Max(0, LastFrame));
        setup.TargetKeys[clamped] = target;
        setup.Target = target;
        return true;
    }

    /// <summary>Removes the IK target key of a limb at a frame.</summary>
    public bool RemoveIkTargetKey(int endNode, int frame)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        return setup.TargetKeys.Remove(Math.Clamp(frame, 0, Math.Max(0, LastFrame)));
    }

    public void ClearIkTargetKeys(int endNode)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.TargetKeys.Clear();
    }

    /// <summary>World target of a limb at a frame from its target keys. Returns false outside the keyed span
    /// (before the first key or after the last key) and when the limb has no target keys. Between keys the
    /// target is interpolated linearly.</summary>
    public bool TryGetIkTargetKeyAtFrame(int endNode, int frame, out Vector3 target)
    {
        target = default;
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || setup.TargetKeys.Count == 0) return false;
        int first = int.MaxValue, last = int.MinValue;
        foreach (var pair in setup.TargetKeys)
        {
            if (pair.Key < first) first = pair.Key;
            if (pair.Key > last) last = pair.Key;
        }
        if (frame < first || frame > last) return false;
        int prevFrame = int.MinValue, nextFrame = int.MaxValue;
        Vector3 prev = default, next = default;
        foreach (var pair in setup.TargetKeys)
        {
            if (pair.Key == frame) { target = pair.Value; return true; }
            if (pair.Key < frame && pair.Key > prevFrame) { prevFrame = pair.Key; prev = pair.Value; }
            if (pair.Key > frame && pair.Key < nextFrame) { nextFrame = pair.Key; next = pair.Value; }
        }
        if (prevFrame == int.MinValue || nextFrame == int.MaxValue) return false;
        float t = (frame - prevFrame) / (float)(nextFrame - prevFrame);
        target = Vector3.Lerp(prev, next, Math.Clamp(t, 0f, 1f));
        return IsFinite(target);
    }

    public void SetIkLimbTarget(int endNode, Vector3 target)
    {
        if (!_hasPose || _scene == null || !IsFinite(target)) return;
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.Target = target;
        var world = ComputeWorkingWorld();
        if (setup.TargetFollowsBody && setup.TargetAnchorNode >= 0 && setup.TargetAnchorNode < world.Length &&
            Matrix4x4.Invert(world[setup.TargetAnchorNode], out var targetInv))
        {
            Vector3 local = Vector3.Transform(target, targetInv);
            if (IsFinite(local)) setup.TargetLocal = local;
        }
        if (setup.HasGrab && setup.GrabNode >= 0 && setup.GrabNode < world.Length &&
            Matrix4x4.Invert(world[setup.GrabNode], out var grabInv))
        {
            Vector3 grabLocal = Vector3.Transform(target, grabInv);
            if (IsFinite(grabLocal)) setup.GrabLocal = grabLocal;
        }
    }

    public void SetIkLimbTargetFollowsBody(int endNode, bool follow)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.TargetFollowsBody = follow;
        if (!follow) return;
        int anchor = IkPoleAnchorNode(endNode);
        if (anchor < 0) return;
        var world = ComputeWorkingWorld();
        if (anchor >= world.Length || !Matrix4x4.Invert(world[anchor], out var inv)) return;
        Vector3 local = Vector3.Transform(setup.Target, inv);
        if (!IsFinite(local)) return;
        setup.TargetAnchorNode = anchor;
        setup.TargetLocal = local;
    }

    public void SetIkLimbAvoidCollision(int endNode, bool avoid)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.AvoidBodyCollision = avoid;
    }

    public void SetIkLimbSoftLimit(int endNode, float degrees)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup) && float.IsFinite(degrees))
            setup.SoftLimitDeg = Math.Clamp(degrees, 0f, 30f);
    }

    public void SetIkLimbGroundPlane(int endNode, bool enabled, float groundY = 0f)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.HasGroundPlane = enabled;
        if (enabled) setup.GroundY = float.IsFinite(groundY) ? groundY : setup.GroundY;
    }

    public void SetIkLimbEndOrientation(int endNode, bool enabled, Quaternion? worldRotation = null, float weight = 1f)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return;
        if (!enabled) { setup.HasEndOrientation = false; return; }
        Quaternion rot = worldRotation ?? CaptureIkEndRotation(endNode);
        if (!IsFiniteQuat(rot)) return;
        setup.HasEndOrientation = true;
        setup.EndOrientation = Quaternion.Normalize(rot);
        if (float.IsFinite(weight)) setup.EndOrientationWeight = Math.Clamp(weight, 0f, 1f);
    }

    /// <summary>Current world rotation of a bone, stored as its IK end orientation target.</summary>
    public bool CaptureIkEndOrientation(int endNode)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.ContainsKey(endNode)) return false;
        SetIkLimbEndOrientation(endNode, true, CaptureIkEndRotation(endNode));
        return true;
    }

    private Quaternion CaptureIkEndRotation(int endNode)
    {
        var world = ComputeWorkingWorld();
        if (endNode < 0 || endNode >= world.Length) return Quaternion.Identity;
        return QuatFromMatrix(RotationPart(world[endNode]));
    }

    private static bool IsFiniteQuat(Quaternion q) =>
        float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W) && q.LengthSquared() > 1e-10f;

    public void SetIkLimbClavicleAssist(int endNode, float weight, float threshold = 0.85f)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(weight)) return;
        setup.ClavicleAssist = Math.Clamp(weight, 0f, 1f);
        if (float.IsFinite(threshold)) setup.ClavicleThreshold = Math.Clamp(threshold, 0f, 1f);
    }

    public void SetIkLimbHipCompensation(int endNode, float weight)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup) && float.IsFinite(weight))
            setup.HipCompensation = Math.Clamp(weight, 0f, 1f);
    }

    private Vector3 ResolveIkLimbTargetWorld(int end, IkLimbSetup setup, out Vector3 rootOffset)
    {
        rootOffset = setup.FollowRootMotion ? RootMotionOffsetFor(end) : Vector3.Zero;
        Vector3 baseTarget = setup.Target;
        if (setup.HasGrab && setup.GrabNode >= 0 && setup.GrabNode < _scene!.Nodes.Count && _hasPose)
        {
            var grabWorld = ComputeWorkingWorld();
            if (setup.GrabNode < grabWorld.Length)
            {
                Vector3 grabbed = Vector3.Transform(setup.GrabLocal, grabWorld[setup.GrabNode]);
                if (IsFinite(grabbed)) baseTarget = grabbed;
            }
        }
        else if (setup.TargetFollowsBody && setup.TargetAnchorNode >= 0 && setup.TargetAnchorNode < _scene!.Nodes.Count && _hasPose)
        {
            var world = ComputeWorkingWorld();
            if (setup.TargetAnchorNode < world.Length)
            {
                Vector3 anchored = Vector3.Transform(setup.TargetLocal, world[setup.TargetAnchorNode]);
                if (IsFinite(anchored)) baseTarget = anchored;
            }
        }
        if (TryGetIkTargetKeyAtFrame(end, CurrentFrame, out var keyedTarget) && IsFinite(keyedTarget)) baseTarget = keyedTarget;
        Vector3 target = baseTarget - rootOffset;
        // Foot Plant and the ground plane only stop the foot going below the ground. A foot that is already
        // in the air keeps its height; Foot Plant never pulls it down to the ground.
        if (ResolveIkLimbGroundHeight(setup, target, out float groundY, out _) && target.Y < groundY) target.Y = groundY;
        return target;
    }

    private Vector3? ResolveIkLimbPoleWorld(int end, IkLimbSetup setup)
    {
        if (setup.UsePoleNumeric && ResolveIkPoleNumeric(end, setup) is Vector3 numericPole) return numericPole;
        if (setup.PoleNode >= 0 && _scene != null && setup.PoleNode < _scene.Nodes.Count && _hasPose)
        {
            var world = ComputeWorkingWorld();
            if (setup.PoleNode < world.Length && IsFinite(world[setup.PoleNode].Translation)) return world[setup.PoleNode].Translation;
        }
        if (!setup.HasPole) return null;
        Vector3 pole = setup.Pole;
        if (setup.PoleFollowsBody && setup.PoleAnchorNode >= 0 && setup.PoleAnchorNode < _scene!.Nodes.Count && _hasPose)
        {
            var world = ComputeWorkingWorld();
            if (setup.PoleAnchorNode < world.Length)
            {
                Vector3 p = Vector3.Transform(setup.PoleLocal, world[setup.PoleAnchorNode]);
                if (IsFinite(p)) { setup.Pole = p; pole = p; }
            }
        }
        return IsFinite(pole) ? pole : null;
    }

    /// <summary>Body bones treated as simple capsules for elbow/knee collision checks.</summary>
    private IEnumerable<(string Name, Vector3 A, Vector3 B, float Radius)> IkBodyCapsules(Matrix4x4[] world)
    {
        if (_scene == null) yield break;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (i >= world.Length) break;
            string name = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            if (!(name.Contains("hip") || name.Contains("pelvis") || name.Contains("spine") || name.Contains("chest") || name.Contains("torso") || name.Contains("neck") || name.Contains("head")))
                continue;
            int parent = _scene.Nodes[i].Parent;
            if (parent < 0 || parent >= world.Length) continue;
            Vector3 a = world[parent].Translation, b = world[i].Translation;
            float len = Vector3.Distance(a, b);
            if (len < 1e-4f) continue;
            yield return (name, a, b, len * 0.42f);
        }
    }

    private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float len2 = ab.LengthSquared();
        if (len2 < 1e-12f) return a;
        float t = Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f);
        return a + ab * t;
    }

    private bool IkElbowInsideBody(int end, out Vector3 elbow, out Vector3 center, out float radius)
    {
        elbow = center = default;
        radius = 0f;
        if (!_hasPose || _scene == null) return false;
        var chain = CollectIkChain(end, _ikChainLength);
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        elbow = world[chain[0]].Translation;
        foreach (var capsule in IkBodyCapsules(world))
        {
            Vector3 closest = ClosestPointOnSegment(capsule.A, capsule.B, elbow);
            float dist = Vector3.Distance(elbow, closest);
            if (dist < capsule.Radius)
            {
                center = closest;
                radius = capsule.Radius;
                return true;
            }
        }
        return false;
    }

    /// <summary>Moves the pole so the elbow or knee leaves the body capsules. Returns true when the pole changed.</summary>
    private bool AdjustIkPoleForBody(int end, Vector3 poleWorld, out Vector3 adjusted)
    {
        adjusted = poleWorld;
        if (!IkElbowInsideBody(end, out var elbow, out var center, out float radius)) return false;
        var chain = CollectIkChain(end, _ikChainLength);
        if (chain.Count < 2 || _scene == null) return false;
        var world = ComputeWorkingWorld();
        int upper = chain[1];
        Vector3 s = world[upper].Translation;
        Vector3 axis = world[end].Translation - s;
        if (axis.LengthSquared() < 1e-10f) axis = elbow - center;
        if (axis.LengthSquared() < 1e-10f) return false;
        axis = Vector3.Normalize(axis);
        Vector3 outward = elbow - center;
        outward -= axis * Vector3.Dot(outward, axis);
        if (outward.LengthSquared() < 1e-10f)
        {
            outward = Vector3.Cross(axis, Vector3.UnitY);
            if (outward.LengthSquared() < 1e-8f) outward = Vector3.Cross(axis, Vector3.UnitZ);
        }
        if (outward.LengthSquared() < 1e-10f) return false;
        outward = Vector3.Normalize(outward);
        float axisPart = Vector3.Dot(poleWorld - s, axis);
        float poleLen = MathF.Max(radius * 2.2f, (poleWorld - s).Length() * 0.5f);
        adjusted = s + axis * axisPart + outward * poleLen;
        return IsFinite(adjusted);
    }

    /// <summary>Shifts the torso or hip bone toward an out-of-reach IK target (weight from HipCompensation).</summary>
    private bool ApplyIkHipCompensationPre(int end, IkLimbSetup setup, Vector3 targetWorld)
    {
        if (!_hasPose || _scene == null || setup.HipCompensation <= 1e-4f) return false;
        var chain = CollectIkChain(end, _ikChainLength);
        if (chain.Count < 2 || chain.Count > _scene.Nodes.Count) return false;
        int upper = chain[chain.Count - 1];
        int topParent = _scene.Nodes[upper].Parent;
        if (topParent < 0 || topParent >= _scene.Nodes.Count) return false;
        if (IsLockedForEdit(topParent, AnimationPropertyKind.Position)) return false;
        var world = ComputeWorkingWorld();
        if (topParent >= world.Length) return false;
        float reach = 0f;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            Vector3 from = world[chain[i]].Translation;
            Vector3 to = i == 0 ? world[end].Translation : world[chain[i - 1]].Translation;
            reach += Vector3.Distance(from, to);
        }
        if (reach < 1e-5f) return false;
        Vector3 hipPos = world[topParent].Translation;
        Vector3 toTarget = targetWorld - hipPos;
        float want = toTarget.Length();
        float excess = want - reach;
        if (want < 1e-5f || excess <= 1e-4f) return false;
        float weight = Math.Clamp(setup.HipCompensation, 0f, 1f);
        Vector3 delta = toTarget / want * excess * weight * 0.6f;
        float maxShift = reach * 0.25f;
        if (delta.Length() > maxShift) delta = Vector3.Normalize(delta) * maxShift;
        int parent = _scene.Nodes[topParent].Parent;
        Vector3 localDelta = parent >= 0 && parent < world.Length
            ? WorldDeltaToLocal(world[parent], delta)
            : delta / (_scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f);
        if (_posLocks[0]) localDelta.X = 0f;
        if (_posLocks[1]) localDelta.Y = 0f;
        if (_posLocks[2]) localDelta.Z = 0f;
        if (!IsFinite(localDelta) || localDelta.LengthSquared() < 1e-14f) return false;
        Vector3 next = _workPos[topParent] + localDelta;
        if (!IsFinite(next)) return false;
        bool write = AutoKey != AutoKeyMode.Off && ShouldWriteKey(topParent, AnimationPropertyKind.Position);
        if (write) PushUndo(AnimationUndoKind.Ik);
        else PushPoseUndo();
        _workPos[topParent] = next;
        bool anyKey = false;
        if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, topParent, AnimationPropertyKind.Position,
                LocalPoseAt(topParent), AutoKey == AutoKeyMode.Update))
            anyKey = true;
        if (anyKey) MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Lets the shoulder or clavicle bone share the reach when the limb is near full extension.</summary>
    private bool ApplyIkClavicleAssist(int end, IkLimbSetup setup, Vector3 targetWorld)
    {
        if (!_hasPose || _scene == null || setup.ClavicleAssist <= 1e-4f) return false;
        var chain = CollectIkChain(end, _ikChainLength);
        if (chain.Count < 2 || chain.Count > _scene.Nodes.Count) return false;
        int top = chain[chain.Count - 1];
        int clav = _scene.Nodes[top].Parent;
        if (clav < 0 || clav >= _scene.Nodes.Count) return false;
        if (IsLockedForEdit(clav, AnimationPropertyKind.Rotation)) return false;
        var world = ComputeWorkingWorld();
        if (clav >= world.Length) return false;
        Vector3 pivot = world[clav].Translation;
        Vector3 topPos = world[top].Translation;
        float limbLen = Vector3.Distance(pivot, topPos);
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            Vector3 from = world[chain[i]].Translation;
            Vector3 to = i == 0 ? world[end].Translation : world[chain[i - 1]].Translation;
            limbLen += Vector3.Distance(from, to);
        }
        if (limbLen < 1e-5f) return false;
        Vector3 toTarget = targetWorld - pivot;
        float wantDist = toTarget.Length();
        if (wantDist < 1e-5f) return false;
        float extension = wantDist / limbLen;
        float start = Math.Clamp(setup.ClavicleThreshold, 0f, 1f);
        if (extension <= start) return false;
        float factor = Math.Clamp((extension - start) / MathF.Max(1e-3f, 1f - start), 0f, 1f) * Math.Clamp(setup.ClavicleAssist, 0f, 1f);
        if (factor <= 1e-4f) return false;
        Vector3 currentDir = topPos - pivot;
        if (currentDir.LengthSquared() < 1e-10f) return false;
        currentDir = Vector3.Normalize(currentDir);
        Vector3 desiredDir = Vector3.Normalize(toTarget);
        float dot = Math.Clamp(Vector3.Dot(currentDir, desiredDir), -1f, 1f);
        float angle = MathF.Acos(dot);
        if (angle < 1e-3f) return false;
        Vector3 axis = Vector3.Cross(currentDir, desiredDir);
        if (axis.LengthSquared() < 1e-8f) return false;
        axis = Vector3.Normalize(axis);
        Quaternion deltaWorld = Quaternion.CreateFromAxisAngle(axis, angle * factor * 0.85f);
        Quaternion clavWorld = QuatFromMatrix(RotationPart(world[clav]));
        Quaternion localDelta = Quaternion.Normalize(Quaternion.Inverse(clavWorld) * deltaWorld * clavWorld);
        Quaternion oldLocal = Quaternion.Normalize(_workRot[clav]);
        Quaternion newLocal = Quaternion.Normalize(localDelta * oldLocal);
        newLocal = ApplyRotationLocks(clav, oldLocal, newLocal);
        if (QuatClose(newLocal, oldLocal)) return false;
        bool write = AutoKey != AutoKeyMode.Off && ShouldWriteKey(clav, AnimationPropertyKind.Rotation);
        if (write) PushUndo(AnimationUndoKind.Ik);
        else PushPoseUndo();
        _workRot[clav] = newLocal;
        if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, clav, AnimationPropertyKind.Rotation,
                LocalPoseAt(clav), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Rotates the end bone (hand or foot) toward the saved world orientation.</summary>
    private bool ApplyIkEndOrientation(int end, IkLimbSetup setup, float blend)
    {
        if (!_hasPose || _scene == null || !setup.HasEndOrientation || setup.EndOrientationWeight <= 1e-4f) return false;
        if (end < 0 || end >= _scene.Nodes.Count || IsLockedForEdit(end, AnimationPropertyKind.Rotation)) return false;
        int parent = _scene.Nodes[end].Parent;
        if (parent < 0 || parent >= _scene.Nodes.Count) return false;
        var world = ComputeWorkingWorld();
        if (end >= world.Length || parent >= world.Length) return false;
        Quaternion currentWorld = QuatFromMatrix(RotationPart(world[end]));
        Quaternion targetWorld = Quaternion.Normalize(setup.EndOrientation);
        Quaternion delta = targetWorld * Quaternion.Inverse(currentWorld);
        float weight = Math.Clamp(setup.EndOrientationWeight, 0f, 1f) * Math.Clamp(blend, 0f, 1f);
        if (weight <= 1e-4f) return false;
        Quaternion blended = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, delta, weight));
        Quaternion parentWorld = QuatFromMatrix(RotationPart(world[parent]));
        Quaternion newWorld = Quaternion.Normalize(blended * currentWorld);
        Quaternion newLocal = Quaternion.Normalize(Quaternion.Inverse(parentWorld) * newWorld);
        Quaternion oldLocal = Quaternion.Normalize(_workRot[end]);
        newLocal = ApplyRotationLocks(end, oldLocal, newLocal);
        if (QuatClose(newLocal, oldLocal)) return false;
        bool write = AutoKey != AutoKeyMode.Off && ShouldWriteKey(end, AnimationPropertyKind.Rotation);
        if (write) PushUndo(AnimationUndoKind.Ik);
        else PushPoseUndo();
        _workRot[end] = newLocal;
        if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, end, AnimationPropertyKind.Rotation,
                LocalPoseAt(end), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    private int FindHipNode()
    {
        if (_scene == null) return -1;
        int best = -1, bestScore = 0;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            string name = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            int score = 0;
            if (name == "hips" || name == "hip") score = 3;
            else if (name.Contains("hips") || name.Contains("pelvis")) score = 2;
            else if (name == "root" || name == "armature") score = 1;
            if (score > bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    /// <summary>Moves the hip bone up or down in world space and solves the limb IK again (squat helper).
    /// Positive values raise the hips; negative values lower them.</summary>
    public bool ShiftHipsForIk(float deltaY)
    {
        if (!_hasPose || _scene == null || !float.IsFinite(deltaY) || MathF.Abs(deltaY) < 1e-6f) return false;
        int hips = FindHipNode();
        if (hips < 0 || hips >= _scene.Nodes.Count || IsLockedForEdit(hips, AnimationPropertyKind.Position)) return false;
        var world = ComputeWorkingWorld();
        if (hips >= world.Length) return false;
        Vector3 delta = new(0f, deltaY, 0f);
        int parent = _scene.Nodes[hips].Parent;
        Vector3 localDelta = parent >= 0 && parent < world.Length
            ? WorldDeltaToLocal(world[parent], delta)
            : delta / (_scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f);
        if (!IsFinite(localDelta)) return false;
        bool ownGroup = _editGroupDepth == 0;
        if (ownGroup) BeginEditGroup();
        try
        {
            bool write = AutoKey != AutoKeyMode.Off && ShouldWriteKey(hips, AnimationPropertyKind.Position);
            if (write) PushUndo(AnimationUndoKind.Ik);
            else PushPoseUndo();
            _workPos[hips] += localDelta;
            if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, hips, AnimationPropertyKind.Position,
                    LocalPoseAt(hips), AutoKey == AutoKeyMode.Update))
                MarkAnimationChangedFromPose();
            SolveIkLimbs();
        }
        finally
        {
            if (ownGroup) EndEditGroup();
        }
        return true;
    }

    /// <summary>Flips the elbow or knee pole to the other side of the shoulder-target line. Returns false when
    /// the limb has no IK setup or no chain.</summary>
    public bool AutoCorrectIkPole(int endNode)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        if (endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        int mid = chain[0], upper = chain[1];
        Vector3 s = world[upper].Translation, e = world[mid].Translation, h = world[endNode].Translation;
        Vector3 axis = h - s;
        if (axis.LengthSquared() < 1e-10f) axis = e - s;
        if (axis.LengthSquared() < 1e-10f) return false;
        axis = Vector3.Normalize(axis);
        float len = MathF.Max(Vector3.Distance(s, e) + Vector3.Distance(e, h), 1e-3f);
        Vector3 currentPerp = e - s;
        currentPerp -= axis * Vector3.Dot(currentPerp, axis);
        if (currentPerp.LengthSquared() < 1e-10f)
        {
            Vector3? poleNow = ResolveIkLimbPoleWorld(endNode, setup);
            if (poleNow is Vector3 pn)
            {
                currentPerp = pn - s;
                currentPerp -= axis * Vector3.Dot(currentPerp, axis);
            }
        }
        if (currentPerp.LengthSquared() < 1e-10f)
        {
            currentPerp = Vector3.Cross(axis, Vector3.UnitY);
            if (currentPerp.LengthSquared() < 1e-8f) currentPerp = Vector3.Cross(axis, Vector3.UnitZ);
        }
        if (currentPerp.LengthSquared() < 1e-10f) return false;
        currentPerp = Vector3.Normalize(currentPerp);
        Vector3? oldPole = ResolveIkLimbPoleWorld(endNode, setup);
        float along = oldPole is Vector3 op ? Vector3.Dot(op - s, axis) : 0f;
        Vector3 newPole = s + axis * along + (-currentPerp) * (len * 0.35f);
        if (!IsFinite(newPole)) return false;
        setup.HasPole = true;
        setup.Pole = newPole;
        setup.PoleNode = -1;
        if (setup.PoleFollowsBody) TryStoreIkPoleLocal(endNode, setup, newPole);
        return true;
    }

    /// <summary>Diagnostics of one IK limb at the current pose: reach, target distance, error, stretch,
    /// flexion, pole side, warnings for limits, hyperextension and collision.</summary>
    public IkLimbDiagnostics GetIkLimbDiagnostics(int endNode)
    {
        var diag = new IkLimbDiagnostics { EndNode = endNode };
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return diag;
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || setup == null || !setup.Enabled) return diag;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count == 0) return diag;
        diag.HasLimb = true;
        var world = ComputeWorkingWorld();
        for (int i = chain.Count - 1; i >= 0; i--) diag.ChainPoints.Add(world[chain[i]].Translation);
        diag.ChainPoints.Add(world[endNode].Translation);
        float reach = 0f;
        for (int i = 1; i < diag.ChainPoints.Count; i++) reach += Vector3.Distance(diag.ChainPoints[i - 1], diag.ChainPoints[i]);
        diag.Reach = reach;
        Vector3 rootPos = diag.ChainPoints[0];
        Vector3 target = ResolveIkLimbTargetWorld(endNode, setup, out _);
        diag.TargetDistance = Vector3.Distance(target, rootPos);
        diag.EndError = Vector3.Distance(world[endNode].Translation, target);
        if (reach > 1e-5f) diag.StretchPercent = MathF.Max(0f, diag.TargetDistance / reach - 1f) * 100f;
        if (chain.Count == 2)
        {
            int mid = chain[0], upper = chain[1];
            Vector3 v1 = world[upper].Translation - world[mid].Translation;
            Vector3 v2 = world[endNode].Translation - world[mid].Translation;
            if (v1.LengthSquared() > 1e-10f && v2.LengthSquared() > 1e-10f)
            {
                float dot = Math.Clamp(Vector3.Dot(Vector3.Normalize(v1), Vector3.Normalize(v2)), -1f, 1f);
                float interior = MathF.Acos(dot) * 180f / MathF.PI;
                diag.ElbowFlexDeg = 180f - interior;
            }
            Vector3 axis = world[endNode].Translation - world[upper].Translation;
            if (axis.LengthSquared() > 1e-10f)
            {
                axis = Vector3.Normalize(axis);
                Vector3 elbowPerp = world[mid].Translation - world[upper].Translation;
                elbowPerp -= axis * Vector3.Dot(elbowPerp, axis);
                Vector3? poleWorld = ResolveIkLimbPoleWorld(endNode, setup);
                if (poleWorld is Vector3 pole && elbowPerp.LengthSquared() > 1e-10f)
                {
                    Vector3 polePerp = pole - world[upper].Translation;
                    polePerp -= axis * Vector3.Dot(polePerp, axis);
                    if (polePerp.LengthSquared() > 1e-10f && Vector3.Dot(elbowPerp, polePerp) < -1e-5f * elbowPerp.Length() * polePerp.Length())
                        diag.Warnings.Add("invertedPole");
                }
            }
        }
        if (reach > 1e-5f && diag.TargetDistance > reach * 1.001f)
            diag.Warnings.Add(setup.StretchMax > 1e-4f ? "stretched" : "outOfReach");
        if (diag.EndError > reach * 0.02f + 1e-3f) diag.Warnings.Add("unreached");
        if (chain.Count == 2 && diag.ElbowFlexDeg < 3f) diag.Warnings.Add("hyperextension");
        foreach (int joint in chain)
        {
            if (!TryGetJointLimit(joint, out var min, out var max)) continue;
            Vector3 e = AnimationSampler.ToEuler(_workRot[joint]) * (180f / MathF.PI);
            bool at = false, near = false;
            for (int axis = 0; axis < 3; axis++)
            {
                float v = axis == 0 ? e.X : axis == 1 ? e.Y : e.Z;
                float lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
                float hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
                float band = MathF.Max(5f, setup.SoftLimitDeg);
                if (v <= lo + 1.5f || v >= hi - 1.5f) at = true;
                else if (v <= lo + band || v >= hi - band) near = true;
            }
            if (at && !diag.Warnings.Contains("atLimit")) diag.Warnings.Add("atLimit");
            else if (near && !diag.Warnings.Contains("nearLimit")) diag.Warnings.Add("nearLimit");
        }
        if (setup.AvoidBodyCollision && IkElbowInsideBody(endNode, out _, out _, out _) && !diag.Warnings.Contains("collision"))
            diag.Warnings.Add("collision");
        if (setup.AvoidMeshCollision && IkElbowInsideMesh(endNode, out var meshPoint, out _, out _))
        {
            diag.CollisionPoint = meshPoint;
            if (!diag.Warnings.Contains("meshCollision")) diag.Warnings.Add("meshCollision");
        }
        if (_ikOscillation.Contains(endNode) && !diag.Warnings.Contains("oscillation")) diag.Warnings.Add("oscillation");
        if ((setup.AutoGroundPlane || setup.GroundPlaneIndex >= 0) && ResolveIkLimbGroundHeight(setup, target, out _, out bool groundAmbiguous) && groundAmbiguous)
            diag.Warnings.Add("twoGroundPlanes");
        if (setup.HasGroundPlane || setup.AutoGroundPlane || setup.GroundPlaneIndex >= 0)
        {
            var contact = GetIkGroundContact(endNode);
            if (contact.HasGround)
            {
                if (contact.PenetrateNext && !diag.Warnings.Contains("groundPenetrate")) diag.Warnings.Add("groundPenetrate");
                if (contact.FloatNext && !diag.Warnings.Contains("groundFloat")) diag.Warnings.Add("groundFloat");
            }
        }
        return diag;
    }
}
