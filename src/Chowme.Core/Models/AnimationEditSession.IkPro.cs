using System.Numerics;

namespace Chowme.Core;

/// <summary>One key of an IK blend curve: value, handles (slopes in value per frame) and mode
/// (0 linear, 1 Bezier with handles, 2 Auto Clamped, 3 Step).</summary>
public sealed class IkCurveKey
{
    public float Value { get; set; } = 1f;
    public float InTangent { get; set; }
    public float OutTangent { get; set; }
    public int Mode { get; set; }
}

/// <summary>Kind of simple Blender-style constraint applied by the editor IK pass.</summary>
public enum IkConstraintKind
{
    CopyRotation = 0,
    DampedTrack = 1,
    LockedTrack = 2,
    ChildOf = 3
}

/// <summary>Limit arc used by the 3D limit overlay: reference axis, rotation axis and angle range in degrees.</summary>
public sealed class IkLimitArc
{
    public Vector3 Origin { get; set; }
    public Vector3 Ref { get; set; }
    public Vector3 Axis { get; set; }
    public float Radius { get; set; }
    public float MinDeg { get; set; }
    public float MaxDeg { get; set; }
    public float CurrentDeg { get; set; }
    public float BandDeg { get; set; }
}

/// <summary>Ground contact information of an IK limb (predictive contact helpers).</summary>
public sealed class IkGroundContactInfo
{
    public bool HasGround { get; set; }
    public float GroundY { get; set; }
    public float Clearance { get; set; }
    public string State { get; set; } = "contact";
    public string Zone { get; set; } = "flat";
    public float PrevClearance { get; set; } = float.NaN;
    public float NextClearance { get; set; } = float.NaN;
    public bool FloatNext { get; set; }
    public bool PenetrateNext { get; set; }
}

/// <summary>Heel, ball and toe zone positions of a planted foot.</summary>
public sealed class IkFootZones
{
    public bool HasFoot { get; set; }
    public Vector3 Heel { get; set; }
    public Vector3 Ball { get; set; }
    public Vector3 Toe { get; set; }
    public string Zone { get; set; } = "flat";
    public float GroundY { get; set; }
}

public sealed partial class AnimationEditSession
{
    /// <summary>Blender-like editor constraint: Copy Rotation, Damped Track, Locked Track or Child Of.</summary>
    public sealed class IkConstraint
    {
        public IkConstraintKind Kind { get; set; }
        public int Node { get; set; } = -1;
        public int TargetNode { get; set; } = -1;
        public float Weight { get; set; } = 1f;
        public bool Enabled { get; set; } = true;
        /// <summary>Weight keys (frame to weight) for an animatedable influence.</summary>
        public SortedDictionary<int, float> WeightKeys { get; } = new();
        public bool HasChildOffset { get; set; }
        public Vector3 ChildOffsetPosition { get; set; }
        public Quaternion ChildOffsetRotation { get; set; } = Quaternion.Identity;
    }

    private readonly List<IkConstraint> _ikConstraints = new();
    private readonly List<float> _ikGroundPlanes = new();
    private readonly Dictionary<int, float> _jointSwingDeg = new();
    private readonly Dictionary<int, float> _jointTwistMinDeg = new();
    private readonly Dictionary<int, float> _jointTwistMaxDeg = new();
    private readonly HashSet<int> _ikOscillation = new();
    private readonly Dictionary<int, Vector3> _ikMeshPoint = new();
    private int _ikIterations = 24;
    private float _ikTolerance = 0.0005f;

    public IReadOnlyList<IkConstraint> IkConstraints => _ikConstraints;
    public IReadOnlyList<float> IkGroundPlanes => _ikGroundPlanes;

    /// <summary>Iteration limit of the CCD/FABRIK fallback solver for chains of 3 or 4 bones.</summary>
    public int IkIterations
    {
        get => _ikIterations;
        set => _ikIterations = Math.Clamp(value, 1, 64);
    }

    /// <summary>Convergence tolerance as a fraction of the chain length (0.0005 = 0.05 %).</summary>
    public float IkTolerance
    {
        get => _ikTolerance;
        set => _ikTolerance = float.IsFinite(value) ? Math.Clamp(value, 0.00001f, 0.1f) : 0.0005f;
    }

    /// <summary>Real bones of the IK chain of a limb end (knee/elbow first). Empty when the bone has no chain.</summary>
    public List<int> IkChainNodes(int endNode, int maxJoints = 0)
    {
        if (_scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return new List<int>();
        int chainLen = maxJoints > 0 ? Math.Clamp(maxJoints, 1, 8) : IkChainLength;
        if (_ikLimbs.TryGetValue(endNode, out var setup) && setup.ChainLengthOverride > 0 && maxJoints <= 0)
            chainLen = Math.Clamp(setup.ChainLengthOverride, 1, 4);
        return CollectIkChain(endNode, chainLen);
    }

    // ------------------------------------------------------------------ Ground planes of several heights

    public void AddIkGroundPlane(float y)
    {
        if (!float.IsFinite(y)) return;
        _ikGroundPlanes.Add(y);
        _ikGroundPlanes.Sort();
    }

    public void SetIkGroundPlanes(IEnumerable<float>? heights)
    {
        _ikGroundPlanes.Clear();
        if (heights == null) return;
        foreach (float y in heights) if (float.IsFinite(y)) _ikGroundPlanes.Add(y);
        _ikGroundPlanes.Sort();
    }

    public bool RemoveIkGroundPlane(int index)
    {
        if (index < 0 || index >= _ikGroundPlanes.Count) return false;
        _ikGroundPlanes.RemoveAt(index);
        return true;
    }

    public void ClearIkGroundPlanes() => _ikGroundPlanes.Clear();

    public void SetIkLimbAutoGroundPlane(int endNode, bool auto)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.AutoGroundPlane = auto;
    }

    public void SetIkLimbGroundPlaneIndex(int endNode, int index)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.GroundPlaneIndex = index;
    }

    /// <summary>Ground height that applies to a limb: nearest plane to the target when auto planes are on,
    /// the chosen plane index, or the single limb ground plane. Also reports two possible contacts.</summary>
    private bool ResolveIkLimbGroundHeight(IkLimbSetup setup, Vector3 target, out float groundY, out bool ambiguous)
    {
        groundY = setup.GroundY;
        ambiguous = false;
        if (setup.AutoGroundPlane && _ikGroundPlanes.Count > 0)
        {
            float best = _ikGroundPlanes[0];
            float bestDiff = MathF.Abs(target.Y - best);
            for (int i = 1; i < _ikGroundPlanes.Count; i++)
            {
                float diff = MathF.Abs(target.Y - _ikGroundPlanes[i]);
                if (MathF.Abs(diff - bestDiff) < 1e-3f) ambiguous = true;
                if (diff < bestDiff) { bestDiff = diff; best = _ikGroundPlanes[i]; }
            }
            groundY = best;
            return true;
        }
        if (setup.GroundPlaneIndex >= 0 && setup.GroundPlaneIndex < _ikGroundPlanes.Count)
        {
            groundY = _ikGroundPlanes[setup.GroundPlaneIndex];
            return true;
        }
        if (setup.HasGroundPlane) return true;
        if (setup.GroundPlaneIndex >= 0 && _ikGroundPlanes.Count > 0) return true;
        return false;
    }

    // ------------------------------------------------------------------ Swing-twist limits

    /// <summary>Sets swing-twist limits of a bone: maximum swing cone (degrees) and twist range around its Y axis.</summary>
    public void SetJointSwingTwist(int nodeIndex, float swingDeg, float twistMinDeg, float twistMaxDeg)
    {
        if (nodeIndex < 0 || !float.IsFinite(swingDeg) || !float.IsFinite(twistMinDeg) || !float.IsFinite(twistMaxDeg)) return;
        _jointSwingDeg[nodeIndex] = Math.Clamp(swingDeg, 0f, 180f);
        float lo = Math.Clamp(MathF.Min(twistMinDeg, twistMaxDeg), -360f, 360f);
        float hi = Math.Clamp(MathF.Max(twistMinDeg, twistMaxDeg), -360f, 360f);
        _jointTwistMinDeg[nodeIndex] = lo;
        _jointTwistMaxDeg[nodeIndex] = hi;
    }

    public void ClearJointSwingTwist(int nodeIndex)
    {
        _jointSwingDeg.Remove(nodeIndex);
        _jointTwistMinDeg.Remove(nodeIndex);
        _jointTwistMaxDeg.Remove(nodeIndex);
    }

    public bool TryGetJointSwingTwist(int nodeIndex, out float swingDeg, out float twistMinDeg, out float twistMaxDeg)
    {
        bool ok = _jointSwingDeg.TryGetValue(nodeIndex, out swingDeg);
        if (!_jointTwistMinDeg.TryGetValue(nodeIndex, out twistMinDeg)) { twistMinDeg = -180f; ok = false; }
        if (!_jointTwistMaxDeg.TryGetValue(nodeIndex, out twistMaxDeg)) { twistMaxDeg = 180f; ok = false; }
        return ok;
    }

    public IEnumerable<int> JointSwingTwistNodes => _jointSwingDeg.Keys;

    private Quaternion ApplySwingTwistLimit(int nodeIndex, Quaternion rot)
    {
        bool hasSwing = _jointSwingDeg.TryGetValue(nodeIndex, out float swingMax) && swingMax > 1e-4f;
        float twistMax = 0f;
        bool hasTwist = _jointTwistMinDeg.TryGetValue(nodeIndex, out float twistMin) && _jointTwistMaxDeg.TryGetValue(nodeIndex, out twistMax);
        if (!hasSwing && !hasTwist) return rot;
        Quaternion q = QuatSafe(rot);
        // Twist part around the local Y bone axis and the remaining swing rotation.
        Quaternion twistRaw = new(0f, q.Y, 0f, q.W);
        float len = twistRaw.Length();
        Quaternion twist = len > 1e-8f ? Quaternion.Normalize(twistRaw) : Quaternion.Identity;
        Quaternion swing = Quaternion.Normalize(q * Quaternion.Inverse(twist));
        if (swing.W < 0f) swing = Quaternion.Negate(swing);
        float twistDeg = 2f * MathF.Atan2(twist.Y, twist.W) * 180f / MathF.PI;
        if (hasTwist) twistDeg = Math.Clamp(twistDeg, twistMin, twistMax);
        twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, twistDeg * MathF.PI / 180f);
        Vector3 swingVec = new(swing.X, swing.Y, swing.Z);
        float swingLen = swingVec.Length();
        float swingDeg = 2f * MathF.Atan2(swingLen, Math.Clamp(swing.W, -1f, 1f)) * 180f / MathF.PI;
        if (hasSwing && swingDeg > swingMax && swingLen > 1e-8f)
        {
            float scale = MathF.Sin(swingMax * MathF.PI / 360f) / swingLen;
            swing = Quaternion.Normalize(new Quaternion(swingVec * scale, MathF.Cos(swingMax * MathF.PI / 360f)));
        }
        // Same order as the decomposition above (q = swing * twist) so a rotation inside the limits is
        // returned unchanged and repeated solves do not drift.
        return QuatSafe(swing * twist);
    }

    // ------------------------------------------------------------------ Blend and stretch curves

    private static float HermiteCurve(IReadOnlyList<KeyValuePair<int, IkCurveKey>> keys, int index, float frame)
    {
        var a = keys[index];
        var b = keys[index + 1];
        float span = MathF.Max(1e-5f, b.Key - a.Key);
        float t = Math.Clamp((frame - a.Key) / span, 0f, 1f);
        if (a.Value.Mode == 3) return Math.Clamp(a.Value.Value, 0f, 1f);
        float v0 = Math.Clamp(a.Value.Value, 0f, 1f);
        float v1 = Math.Clamp(b.Value.Value, 0f, 1f);
        float m0 = a.Value.Mode == 0 ? (v1 - v0) / span : a.Value.OutTangent / span * span;
        float m1 = b.Value.Mode == 0 ? (v1 - v0) / span : b.Value.InTangent;
        if (a.Value.Mode == 2) m0 = AutoSlope(keys, index, true);
        if (b.Value.Mode == 2) m1 = AutoSlope(keys, index + 1, false);
        if (a.Value.Mode == 2 && b.Value.Mode == 2)
        {
            m0 = AutoClampedSlope(keys, index, true);
            m1 = AutoClampedSlope(keys, index + 1, false);
        }
        float t2 = t * t, t3 = t2 * t;
        float h00 = 2f * t3 - 3f * t2 + 1f;
        float h10 = t3 - 2f * t2 + t;
        float h01 = -2f * t3 + 3f * t2;
        float h11 = t3 - t2;
        float value = h00 * v0 + h10 * span * m0 + h01 * v1 + h11 * span * m1;
        return Math.Clamp(value, 0f, 1f);
    }

    private static float AutoSlope(IReadOnlyList<KeyValuePair<int, IkCurveKey>> keys, int index, bool outgoing)
    {
        if (keys.Count < 2) return 0f;
        int i0 = outgoing ? index - 1 : index;
        int i1 = outgoing ? index : index + 1;
        if (i0 < 0) { i0 = 0; i1 = 1; }
        if (i1 >= keys.Count) { i0 = keys.Count - 2; i1 = keys.Count - 1; }
        float span = MathF.Max(1e-5f, keys[i1].Key - keys[i0].Key);
        return (Math.Clamp(keys[i1].Value.Value, 0f, 1f) - Math.Clamp(keys[i0].Value.Value, 0f, 1f)) / span;
    }

    private static float AutoClampedSlope(IReadOnlyList<KeyValuePair<int, IkCurveKey>> keys, int index, bool outgoing)
    {
        if (keys.Count < 2) return 0f;
        if (index <= 0 || index >= keys.Count - 1) return 0f;
        float prev = Math.Clamp(keys[index - 1].Value.Value, 0f, 1f);
        float cur = Math.Clamp(keys[index].Value.Value, 0f, 1f);
        float next = Math.Clamp(keys[index + 1].Value.Value, 0f, 1f);
        if ((cur - prev) * (next - cur) <= 0f) return 0f;
        float slope = AutoSlope(keys, index, outgoing);
        float spanPrev = MathF.Max(1e-5f, keys[index].Key - keys[index - 1].Key);
        float spanNext = MathF.Max(1e-5f, keys[index + 1].Key - keys[index].Key);
        float max = 3f * MathF.Min(MathF.Abs((cur - prev) / spanPrev), MathF.Abs((next - cur) / spanNext));
        float sign = slope >= 0f ? 1f : -1f;
        return sign * MathF.Min(MathF.Abs(slope), max);
    }

    private bool TryEvaluateIkBlendCurve(IkLimbSetup setup, int frame, out float value)
    {
        value = 1f;
        if (setup.BlendCurve.Count == 0) return false;
        var keys = setup.BlendCurve.ToList();
        if (frame <= keys[0].Key) { value = Math.Clamp(keys[0].Value.Value, 0f, 1f); return true; }
        if (frame >= keys[^1].Key) { value = Math.Clamp(keys[^1].Value.Value, 0f, 1f); return true; }
        for (int i = 0; i + 1 < keys.Count; i++)
        {
            if (frame >= keys[i].Key && frame <= keys[i + 1].Key)
            {
                value = HermiteCurve(keys, i, frame);
                return true;
            }
        }
        return false;
    }

    /// <summary>Sets a blend curve key of a limb with a mode and optional in/out slopes (value per frame).</summary>
    public bool SetIkBlendCurveKey(int endNode, int frame, float value, int mode = 0, float inTangent = 0f, float outTangent = 0f)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(value)) return false;
        frame = Math.Clamp(frame, 0, Math.Max(0, LastFrame));
        setup.BlendCurve[frame] = new IkCurveKey
        {
            Value = Math.Clamp(value, 0f, 1f),
            Mode = Math.Clamp(mode, 0, 3),
            InTangent = float.IsFinite(inTangent) ? inTangent : 0f,
            OutTangent = float.IsFinite(outTangent) ? outTangent : 0f
        };
        return true;
    }

    public bool RemoveIkBlendCurveKey(int endNode, int frame)
    {
        return _ikLimbs.TryGetValue(endNode, out var setup) && setup.BlendCurve.Remove(frame);
    }

    /// <summary>Keys the current limb blend at the current frame as a curve key with a mode and handles.</summary>
    public bool KeyIkBlendCurve(int endNode, int mode, float inTangent, float outTangent)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        return SetIkBlendCurveKey(endNode, CurrentFrame, setup.Blend, mode, inTangent, outTangent);
    }

    /// <summary>Keys the current stretch limit of a limb at the current frame (stretch curve).</summary>
    public bool KeyIkLimbStretch(int endNode, float? value = null)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        float v = Math.Clamp(value ?? setup.StretchMax, 0f, 1f);
        setup.StretchKeys[Math.Clamp(CurrentFrame, 0, Math.Max(0, LastFrame))] = v;
        return true;
    }

    public bool RemoveIkLimbStretchKey(int endNode, int frame)
    {
        return _ikLimbs.TryGetValue(endNode, out var setup) && setup.StretchKeys.Remove(frame);
    }

    /// <summary>Stretch fraction of a limb at a frame: sampled from its stretch keys or the fixed value.</summary>
    public float EvaluateIkLimbStretch(IkLimbSetup setup, int frame)
    {
        if (setup == null) return 0f;
        if (setup.StretchKeys.Count == 0) return Math.Clamp(setup.StretchMax, 0f, 1f);
        var keys = setup.StretchKeys.ToList();
        if (frame <= keys[0].Key) return Math.Clamp(keys[0].Value, 0f, 1f);
        if (frame >= keys[^1].Key) return Math.Clamp(keys[^1].Value, 0f, 1f);
        for (int i = 0; i + 1 < keys.Count; i++)
        {
            if (frame >= keys[i].Key && frame <= keys[i + 1].Key)
            {
                float t = (frame - keys[i].Key) / MathF.Max(1e-5f, keys[i + 1].Key - keys[i].Key);
                float s = t * t * (3f - 2f * t);
                return Math.Clamp(keys[i].Value + (keys[i + 1].Value - keys[i].Value) * s, 0f, 1f);
            }
        }
        return Math.Clamp(setup.StretchMax, 0f, 1f);
    }

    // ------------------------------------------------------------------ Spline IK

    public void SetIkLimbSplineStretch(int endNode, bool stretch)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.SplineStretch = stretch;
    }

    public void SetIkLimbSplineBones(int endNode, int bones)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.SplineBones = Math.Clamp(bones, 2, 8);
    }

    /// <summary>Builds a Bezier spline from the current pose of the limb chain (root to end) so a tail,
    /// spine or rope can follow it. Returns false when the limb has no IK setup or no chain.</summary>
    public bool CreateIkSplineFromPose(int endNode, int bones = 0)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        int count = Math.Clamp(bones > 0 ? bones : (setup.SplineBones > 0 ? setup.SplineBones : 4), 2, 8);
        setup.SplineBones = count;
        var chain = CollectSplineBones(endNode, count);
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        var pts = new List<Vector3>();
        foreach (int node in chain) pts.Add(world[node].Translation);
        Vector3 p0 = pts[0], p3 = pts[^1];
        Vector3 p1 = pts[Math.Max(1, pts.Count / 3)];
        Vector3 p2 = pts[Math.Max(1, (pts.Count * 2) / 3)];
        if (pts.Count < 4)
        {
            p1 = Vector3.Lerp(p0, p3, 1f / 3f);
            p2 = Vector3.Lerp(p0, p3, 2f / 3f);
        }
        if (!IsFinite(p0) || !IsFinite(p1) || !IsFinite(p2) || !IsFinite(p3)) return false;
        setup.SplinePoints = new[] { p0, p1, p2, p3 };
        setup.Target = p3;
        setup.UseSpline = true;
        return true;
    }

    public bool SetIkLimbSpline(int endNode, bool enabled)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        if (!enabled) { setup.UseSpline = false; return true; }
        if (setup.SplinePoints.Length != 4) return CreateIkSplineFromPose(endNode);
        setup.UseSpline = true;
        return true;
    }

    public bool SetIkSplinePoints(int endNode, Vector3[]? points)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || points == null || points.Length != 4) return false;
        for (int i = 0; i < 4; i++) if (!IsFinite(points[i])) return false;
        setup.SplinePoints = new[] { points[0], points[1], points[2], points[3] };
        setup.Target = points[3];
        return true;
    }

    private ModelScene? _splineRigScene;
    private readonly HashSet<int> _splineRigTips = new();

    private bool IsHumanoidLimbTip(int endNode)
    {
        if (_scene == null) return false;
        if (!ReferenceEquals(_splineRigScene, _scene))
        {
            _splineRigScene = _scene;
            _splineRigTips.Clear();
            foreach (var pair in HumanoidRigDetector.Detect(_scene))
                if (pair.Key is HumanBoneId.LeftFoot or HumanBoneId.RightFoot or HumanBoneId.LeftHand or HumanBoneId.RightHand)
                    _splineRigTips.Add(pair.Value);
        }
        return _splineRigTips.Contains(endNode);
    }

    private List<int> CollectSplineBones(int endNode, int maxBones)
    {
        var ordered = new List<int>();
        if (_scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return ordered;
        // A humanoid foot or hand spline uses the limb only (upper leg/arm, lower leg/arm and foot/hand):
        // climbing further would rotate the hips or chest and deform the whole body.
        int limit = Math.Clamp(maxBones, 2, 8);
        if (IsHumanoidLimbTip(endNode)) limit = Math.Min(limit, 3);
        var up = new List<int>();
        int cur = _scene.Nodes[endNode].Parent;
        int guard = 0;
        while (cur >= 0 && cur < _scene.Nodes.Count && up.Count < limit - 1 && guard++ < _scene.Nodes.Count)
        {
            // A branching joint (hips, chest) splits the body: a spine or tail spline must stop below it
            // instead of rotating the hips or the whole torso when its curve moves.
            if (IsBranchingJoint(cur)) break;
            var node = _scene.Nodes[cur];
            if (!IsTransformHelperNode(node) && node.Parent >= 0) up.Add(cur);
            cur = node.Parent;
        }
        up.Reverse();
        ordered.AddRange(up);
        ordered.Add(endNode);
        return ordered;
    }

    private static Vector3 BezierPoint(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
    }

    private List<(float Length, Vector3 Point)> SampleBezier(Vector3[] ctrl, int samples = 64)
    {
        var list = new List<(float, Vector3)>(samples + 1);
        Vector3 prev = ctrl[0];
        float total = 0f;
        list.Add((0f, prev));
        for (int i = 1; i <= samples; i++)
        {
            Vector3 p = BezierPoint(ctrl[0], ctrl[1], ctrl[2], ctrl[3], i / (float)samples);
            total += Vector3.Distance(prev, p);
            list.Add((total, p));
            prev = p;
        }
        return list;
    }

    private static Vector3 SampleBezierAtLength(List<(float Length, Vector3 Point)> samples, float distance)
    {
        if (samples.Count == 0) return default;
        if (distance <= samples[0].Length) return samples[0].Point;
        for (int i = 1; i < samples.Count; i++)
        {
            if (distance <= samples[i].Length)
            {
                float span = MathF.Max(1e-6f, samples[i].Length - samples[i - 1].Length);
                float t = Math.Clamp((distance - samples[i - 1].Length) / span, 0f, 1f);
                return Vector3.Lerp(samples[i - 1].Point, samples[i].Point, t);
            }
        }
        return samples[^1].Point;
    }

    /// <summary>Solves a limb as a Spline IK chain that follows its Bezier curve with preserved bone lengths
    /// (or stretching to the curve length when enabled).</summary>
    private bool SolveSplineIkLimb(int endNode, IkLimbSetup setup, float blend)
    {
        if (!_hasPose || _scene == null || setup.SplinePoints.Length != 4) return false;
        int requested = setup.SplineBones >= 2 ? setup.SplineBones : (setup.ChainLengthOverride > 0 ? setup.ChainLengthOverride : 4);
        var nodes = CollectSplineBones(endNode, Math.Clamp(requested, 2, 8));
        int count = nodes.Count;
        if (count < 2) return false;
        if (nodes.Any(n => IsLockedForEdit(n, AnimationPropertyKind.Rotation))) return false;
        if (IsHumanoidLimbTip(endNode)) return SolveHumanoidSplineIkLimb(endNode, setup, blend);
        var world = ComputeWorkingWorld();
        var lengths = new float[count - 1];
        float totalLen = 0f;
        for (int i = 0; i + 1 < count; i++)
        {
            lengths[i] = Vector3.Distance(world[nodes[i]].Translation, world[nodes[i + 1]].Translation);
            totalLen += lengths[i];
        }
        if (totalLen < 1e-5f) return false;
        var samples = SampleBezier(setup.SplinePoints);
        float curveLen = samples[^1].Length;
        if (curveLen < 1e-5f) return false;
        float scale = 1f;
        if (setup.SplineStretch && curveLen > totalLen) scale = curveLen / totalLen;
        else if (setup.SplineStretch && curveLen < totalLen) scale = curveLen / totalLen;
        var targetPositions = new Vector3[count];
        float accum = 0f;
        for (int i = 0; i < count; i++)
        {
            float s = setup.SplineStretch ? accum * scale : accum;
            targetPositions[i] = SampleBezierAtLength(samples, MathF.Min(s, curveLen));
            if (i + 1 < count) accum += lengths[i];
        }
        bool undo = false;
        bool any = false;
        bool scaleChanged = false;
        if (setup.SplineStretch && MathF.Abs(scale - 1f) > 1e-4f)
        {
            Vector3 baseScale = _scene.Nodes[nodes[0]].BaseScale;
            if (Vector3.DistanceSquared(_workScale[nodes[0]], baseScale) > 1e-10f || true)
            {
                // Stretch bones along their length so the chain reaches the curve end.
                for (int i = 0; i + 1 < count; i++)
                {
                    Vector3 bs = _scene.Nodes[nodes[i]].BaseScale;
                    Vector3 next = new(bs.X, bs.Y * scale, bs.Z);
                    if (Vector3.DistanceSquared(_workScale[nodes[i]], next) > 1e-10f)
                    {
                        if (!undo)
                        {
                            if (AutoKey != AutoKeyMode.Off && ShouldWriteKey(nodes[i], AnimationPropertyKind.Scale)) PushUndo(AnimationUndoKind.Ik);
                            else PushPoseUndo();
                            undo = true;
                        }
                        _workScale[nodes[i]] = next;
                        scaleChanged = true;
                    }
                }
            }
        }
        for (int i = 0; i + 1 < count; i++)
        {
            world = ComputeWorkingWorld();
            int node = nodes[i];
            Vector3 curPos = world[node].Translation;
            Vector3 nextPos = world[nodes[i + 1]].Translation;
            Vector3 curDir = nextPos - curPos;
            Vector3 wantDir = targetPositions[i + 1] - targetPositions[i];
            if (curDir.LengthSquared() < 1e-12f || wantDir.LengthSquared() < 1e-12f) continue;
            Quaternion oldLocal = Quaternion.Normalize(_workRot[node]);
            Matrix4x4 dWorld = RotationBetween(curDir, wantDir);
            Quaternion dq = QuatFromMatrix(dWorld);
            Quaternion currentWorld = QuatFromMatrix(RotationPart(world[node]));
            Quaternion wantedWorld = Quaternion.Normalize(dq * currentWorld);
            int parent = _scene.Nodes[node].Parent;
            Quaternion parentWorld = parent >= 0 && parent < world.Length ? QuatFromMatrix(RotationPart(world[parent])) : Quaternion.Identity;
            Quaternion newLocal = Quaternion.Normalize(Quaternion.Inverse(parentWorld) * wantedWorld);
            if (blend < 1f) newLocal = Quaternion.Normalize(Quaternion.Slerp(oldLocal, newLocal, blend));
            newLocal = ApplyRotationLocks(node, oldLocal, newLocal);
            if (QuatClose(newLocal, oldLocal)) continue;
            if (!undo)
            {
                if (AutoKey != AutoKeyMode.Off && ShouldWriteKey(node, AnimationPropertyKind.Rotation)) PushUndo(AnimationUndoKind.Ik);
                else PushPoseUndo();
                undo = true;
            }
            _workRot[node] = newLocal;
            if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation,
                    LocalPoseAt(node), AutoKey == AutoKeyMode.Update))
                MarkAnimationChangedFromPose();
            any = true;
        }
        if (scaleChanged && AutoKey != AutoKeyMode.Off)
        {
            for (int i = 0; i + 1 < count; i++)
                if (WritePoseProperty(_animation, nodes[i], AnimationPropertyKind.Scale, LocalPoseAt(nodes[i]), AutoKey == AutoKeyMode.Update))
                    any = true;
            if (any) MarkAnimationChangedFromPose();
        }
        if (any) MarkAnimationChangedFromPose();
        return any;
    }

    /// <summary>Spline IK for a humanoid hand or foot: the limb follows the Bezier curve end while the knee or
    /// elbow bends toward the middle of the curve, preserving the bone lengths. The curves handles shape the bend
    /// and the end of the curve is where the hand or foot is placed.</summary>
    private bool SolveHumanoidSplineIkLimb(int endNode, IkLimbSetup setup, float blend)
    {
        if (!_hasPose || _scene == null || setup.SplinePoints.Length != 4) return false;
        var world = ComputeWorkingWorld();
        var chain = CollectIkChain(endNode, IkChainLength);
        if (chain.Count == 0 || world == null) return false;
        int top = chain[^1];
        if (top < 0 || top >= world.Length) return false;
        Vector3 root = world[top].Translation;
        Vector3 target = setup.SplinePoints[3];
        Vector3 midCurve = BezierPoint(setup.SplinePoints[0], setup.SplinePoints[1], setup.SplinePoints[2], setup.SplinePoints[3], 0.5f);
        Vector3 chord = target - root;
        bool curveBent = false;
        if (chord.LengthSquared() > 1e-10f && IsFinite(midCurve))
        {
            Vector3 rel = midCurve - root;
            Vector3 perp = rel - chord * (Vector3.Dot(rel, chord) / chord.LengthSquared());
            curveBent = perp.LengthSquared() > MathF.Max(1e-6f, chord.LengthSquared() * 0.04f);
        }
        if (!curveBent && chord.LengthSquared() > 1e-10f)
        {
            // Straight curve: bend the knee or the elbow in its natural direction so the limb can reach the
            // curve end without fighting the joint limits. The forward direction always comes from one
            // foot and its own toes, so left and right limbs bend to the same side.
            bool isHand = false;
            foreach (var pair in HumanoidRigDetector.Detect(_scene))
                if (pair.Value == endNode && (pair.Key is HumanBoneId.LeftHand or HumanBoneId.RightHand)) isHand = true;
            Vector3 forward = TryGetHumanoidForward(out var fwdFlat) ? fwdFlat : Vector3.UnitZ;
            Vector3 chordDir = Vector3.Normalize(chord);
            Vector3 wanted = isHand ? -forward : forward;
            Vector3 bend = wanted - chordDir * Vector3.Dot(wanted, chordDir);
            if (bend.LengthSquared() < 1e-6f) bend = Vector3.Cross(chordDir, Vector3.UnitX);
            if (bend.LengthSquared() < 1e-6f) bend = Vector3.Cross(chordDir, Vector3.UnitY);
            if (bend.LengthSquared() > 1e-8f)
                midCurve = (root + target) * 0.5f + Vector3.Normalize(bend) * (chord.Length() * 0.35f);
            else midCurve = (root + target) * 0.5f;
        }
        float savedBlend = IkBlend;
        Vector3? savedPole = IkPoleWorld;
        bool savedBypass = _bypassSplineSolver;
        IkBlend = blend;
        IkPoleWorld = midCurve;
        _bypassSplineSolver = true;
        try
        {
            return SolveIk(endNode, target);
        }
        finally
        {
            IkBlend = savedBlend;
            IkPoleWorld = savedPole;
            _bypassSplineSolver = savedBypass;
        }
    }

    // ------------------------------------------------------------------ Pole with numeric angle and distance

    private Vector3? ResolveIkPoleNumeric(int endNode, IkLimbSetup setup)
    {
        if (!setup.UsePoleNumeric || _scene == null || !_hasPose) return null;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count < 2) return null;
        var world = ComputeWorkingWorld();
        Vector3 root = world[chain[^1]].Translation;
        Vector3 endPos = world[endNode].Translation;
        Vector3 axis = endPos - root;
        if (axis.LengthSquared() < 1e-10f) axis = world[chain[0]].Translation - root;
        if (axis.LengthSquared() < 1e-10f) return null;
        axis = Vector3.Normalize(axis);
        Vector3 refDir;
        if (_lastIkBend.TryGetValue(endNode, out var lastBend) && lastBend.LengthSquared() > 1e-10f) refDir = lastBend;
        else
        {
            Vector3 mid = world[chain[0]].Translation - root;
            refDir = mid - axis * Vector3.Dot(mid, axis);
        }
        refDir -= axis * Vector3.Dot(refDir, axis);
        if (refDir.LengthSquared() < 1e-10f)
        {
            Vector3 alt = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            refDir = alt - axis * Vector3.Dot(alt, axis);
        }
        if (refDir.LengthSquared() < 1e-10f) return null;
        refDir = Vector3.Normalize(refDir);
        Vector3 side = Vector3.Cross(axis, refDir);
        if (side.LengthSquared() < 1e-10f) return null;
        side = Vector3.Normalize(side);
        float angle = setup.PoleAngleDeg * MathF.PI / 180f;
        Vector3 radial = refDir * MathF.Cos(angle) + side * MathF.Sin(angle);
        float reach = Vector3.Distance(root, endPos);
        float dist = setup.PoleDistance > 1e-4f ? setup.PoleDistance : MathF.Max(reach * 0.35f, 0.05f);
        Vector3 pole = root + axis * (dist * 0.25f) + radial * dist;
        return IsFinite(pole) ? pole : null;
    }

    /// <summary>Sets a pole by a numeric angle around the limb axis and a distance from the limb root.</summary>
    public bool SetIkLimbPoleNumeric(int endNode, float angleDeg, float distance, bool enabled = true)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(angleDeg) || !float.IsFinite(distance)) return false;
        setup.PoleAngleDeg = angleDeg;
        setup.PoleDistance = MathF.Max(distance, 0f);
        setup.UsePoleNumeric = enabled;
        if (enabled) setup.HasPole = true;
        return true;
    }

    // ------------------------------------------------------------------ Grab to object and aim/roll

    /// <summary>Makes the IK target follow a scene node (weapon, prop or bone) at a local grab point.</summary>
    public bool SetIkLimbGrabNode(int endNode, int grabNode, Vector3? worldPoint = null, bool orientation = false)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        if (grabNode < 0 || grabNode >= _scene.Nodes.Count || endNode >= _scene.Nodes.Count) return false;
        var world = ComputeWorkingWorld();
        Vector3 point = worldPoint ?? (TryGetWorkingWorldPosition(endNode, out var p) ? p : setup.Target);
        if (!Matrix4x4.Invert(world[grabNode], out var inv)) return false;
        Vector3 local = Vector3.Transform(point, inv);
        if (!IsFinite(local)) return false;
        setup.GrabLocal = local;
        setup.GrabNode = grabNode;
        setup.HasGrab = true;
        setup.GrabOrientation = orientation;
        Quaternion grabRot = QuatFromMatrix(RotationPart(world[grabNode]));
        Quaternion endRot = QuatFromMatrix(RotationPart(world[endNode]));
        setup.GrabRotation = Quaternion.Normalize(Quaternion.Inverse(grabRot) * endRot);
        return true;
    }

    public void SetIkLimbGrabOrientation(int endNode, bool on)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.GrabOrientation = on;
    }

    public void ClearIkLimbGrab(int endNode)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.HasGrab = false;
        setup.GrabNode = -1;
        setup.GrabOrientation = false;
    }

    public void SetIkLimbAim(int endNode, bool enabled, Vector3? aimTarget = null, float rollDeg = 0f, float weight = 1f)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.HasAim = enabled;
        if (aimTarget is Vector3 v && IsFinite(v)) setup.AimTarget = v;
        if (float.IsFinite(rollDeg)) setup.RollDeg = rollDeg;
        if (float.IsFinite(weight)) setup.AimWeight = Math.Clamp(weight, 0f, 1f);
    }

    private int IkPrimaryChild(int node)
    {
        if (_scene == null) return -1;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (_scene.Nodes[i].Parent != node) continue;
            if (IsTransformHelperNode(_scene.Nodes[i])) continue;
            return i;
        }
        return -1;
    }

    /// <summary>Aim target for the end bone and roll around the aim direction (separate orientation targets).</summary>
    private bool ApplyIkEndAimRoll(int end, IkLimbSetup setup, float blend)
    {
        if (!_hasPose || _scene == null || !setup.HasAim || setup.AimWeight <= 1e-4f) return false;
        if (end < 0 || end >= _scene.Nodes.Count || IsLockedForEdit(end, AnimationPropertyKind.Rotation)) return false;
        int parent = _scene.Nodes[end].Parent;
        if (parent < 0 || parent >= _scene.Nodes.Count) return false;
        var world = ComputeWorkingWorld();
        if (end >= world.Length || parent >= world.Length) return false;
        Vector3 endPos = world[end].Translation;
        Vector3 aimDir = setup.AimTarget - endPos;
        if (aimDir.LengthSquared() < 1e-10f) return false;
        aimDir = Vector3.Normalize(aimDir);
        int child = IkPrimaryChild(end);
        Vector3 fromDir;
        if (child >= 0 && child < world.Length)
        {
            fromDir = world[child].Translation - endPos;
            if (fromDir.LengthSquared() < 1e-12f) fromDir = Vector3.Transform(Vector3.UnitY, QuatFromMatrix(RotationPart(world[end])));
        }
        else fromDir = Vector3.Transform(Vector3.UnitY, QuatFromMatrix(RotationPart(world[end])));
        if (fromDir.LengthSquared() < 1e-12f) return false;
        fromDir = Vector3.Normalize(fromDir);
        Quaternion currentWorld = QuatFromMatrix(RotationPart(world[end]));
        Quaternion delta = QuatFromMatrix(RotationBetween(fromDir, aimDir));
        Quaternion aimed = Quaternion.Normalize(delta * currentWorld);
        if (MathF.Abs(setup.RollDeg) > 1e-4f)
            aimed = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(aimDir, setup.RollDeg * MathF.PI / 180f) * aimed);
        float weight = Math.Clamp(setup.AimWeight, 0f, 1f) * Math.Clamp(blend, 0f, 1f);
        if (weight <= 1e-4f) return false;
        Quaternion newWorld = Quaternion.Normalize(Quaternion.Slerp(currentWorld, aimed, weight));
        return ApplyIkEndWorldRotation(end, newWorld, 1f, 1f);
    }

    /// <summary>Rotates the end bone toward an absolute world rotation (grab orientation, aim or end orientation).</summary>
    private bool ApplyIkEndWorldRotation(int end, Quaternion targetWorld, float weight, float blend)
    {
        if (!_hasPose || _scene == null) return false;
        if (end < 0 || end >= _scene.Nodes.Count || IsLockedForEdit(end, AnimationPropertyKind.Rotation)) return false;
        int parent = _scene.Nodes[end].Parent;
        if (parent < 0 || parent >= _scene.Nodes.Count) return false;
        var world = ComputeWorkingWorld();
        if (end >= world.Length || parent >= world.Length) return false;
        Quaternion currentWorld = QuatFromMatrix(RotationPart(world[end]));
        Quaternion delta = Quaternion.Normalize(Quaternion.Normalize(targetWorld) * Quaternion.Inverse(currentWorld));
        float w = Math.Clamp(weight, 0f, 1f) * Math.Clamp(blend, 0f, 1f);
        if (w <= 1e-4f) return false;
        Quaternion blended = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, delta, w));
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

    // ------------------------------------------------------------------ Constraints (Copy Rotation, tracks, Child Of)

    /// <summary>Adds a simple constraint applied by the editor IK pass. Returns false when the nodes are invalid.</summary>
    public bool AddIkConstraint(IkConstraintKind kind, int node, int targetNode, float weight, out int index)
    {
        index = -1;
        if (_scene == null || node < 0 || node >= _scene.Nodes.Count || targetNode < 0 || targetNode >= _scene.Nodes.Count || node == targetNode) return false;
        var c = new IkConstraint { Kind = kind, Node = node, TargetNode = targetNode, Weight = float.IsFinite(weight) ? Math.Clamp(weight, 0f, 1f) : 1f, Enabled = true };
        if (kind == IkConstraintKind.ChildOf && _hasPose)
        {
            var world = ComputeWorkingWorld();
            if (Matrix4x4.Invert(world[targetNode], out var inv))
            {
                c.ChildOffsetPosition = Vector3.Transform(world[node].Translation, inv);
                Quaternion targetRot = QuatFromMatrix(RotationPart(world[targetNode]));
                Quaternion nodeRot = QuatFromMatrix(RotationPart(world[node]));
                c.ChildOffsetRotation = Quaternion.Normalize(Quaternion.Inverse(targetRot) * nodeRot);
                c.HasChildOffset = true;
            }
        }
        _ikConstraints.Add(c);
        index = _ikConstraints.Count - 1;
        return true;
    }

    public bool RemoveIkConstraint(int index)
    {
        if (index < 0 || index >= _ikConstraints.Count) return false;
        _ikConstraints.RemoveAt(index);
        return true;
    }

    public void ClearIkConstraints() => _ikConstraints.Clear();

    public void SetIkConstraintWeight(int index, float weight)
    {
        if (index < 0 || index >= _ikConstraints.Count || !float.IsFinite(weight)) return;
        _ikConstraints[index].Weight = Math.Clamp(weight, 0f, 1f);
    }

    public void SetIkConstraintEnabled(int index, bool enabled)
    {
        if (index >= 0 && index < _ikConstraints.Count) _ikConstraints[index].Enabled = enabled;
    }

    public bool KeyIkConstraintWeight(int index, int frame)
    {
        if (index < 0 || index >= _ikConstraints.Count) return false;
        var c = _ikConstraints[index];
        c.WeightKeys[Math.Clamp(frame, 0, Math.Max(0, LastFrame))] = Math.Clamp(c.Weight, 0f, 1f);
        return true;
    }

    public float EvaluateIkConstraintWeight(IkConstraint c, int frame)
    {
        if (c == null) return 0f;
        if (c.WeightKeys.Count == 0) return Math.Clamp(c.Weight, 0f, 1f);
        var keys = c.WeightKeys.ToList();
        if (frame <= keys[0].Key) return Math.Clamp(keys[0].Value, 0f, 1f);
        if (frame >= keys[^1].Key) return Math.Clamp(keys[^1].Value, 0f, 1f);
        for (int i = 0; i + 1 < keys.Count; i++)
        {
            if (frame >= keys[i].Key && frame <= keys[i + 1].Key)
            {
                float t = (frame - keys[i].Key) / MathF.Max(1e-5f, keys[i + 1].Key - keys[i].Key);
                return Math.Clamp(keys[i].Value + (keys[i + 1].Value - keys[i].Value) * t, 0f, 1f);
            }
        }
        return Math.Clamp(c.Weight, 0f, 1f);
    }

    private bool SolveIkConstraints()
    {
        if (_ikConstraints.Count == 0 || _scene == null || !_hasPose) return false;
        bool any = false;
        bool undo = false;
        foreach (var c in _ikConstraints)
        {
            if (c == null || !c.Enabled) continue;
            if (c.Node < 0 || c.Node >= _scene.Nodes.Count || c.TargetNode < 0 || c.TargetNode >= _scene.Nodes.Count || c.Node == c.TargetNode) continue;
            float w = EvaluateIkConstraintWeight(c, CurrentFrame);
            if (w <= 1e-4f) continue;
            int node = c.Node;
            var world = ComputeWorkingWorld();
            if (world.Length <= Math.Max(node, c.TargetNode)) continue;
            if (c.Kind == IkConstraintKind.ChildOf)
            {
                Vector3 currentPos = world[node].Translation;
                Quaternion currentRot = QuatFromMatrix(RotationPart(world[node]));
                Vector3 localPos = c.HasChildOffset ? c.ChildOffsetPosition : Vector3.Zero;
                Quaternion localRot = c.HasChildOffset ? c.ChildOffsetRotation : Quaternion.Identity;
                Vector3 desiredPos = Vector3.Transform(localPos, world[c.TargetNode]);
                Quaternion desiredRot = Quaternion.Normalize(QuatFromMatrix(RotationPart(world[c.TargetNode])) * localRot);
                Vector3 newPosWorld = Vector3.Lerp(currentPos, desiredPos, w);
                Quaternion newRotWorld = Quaternion.Normalize(Quaternion.Slerp(currentRot, desiredRot, w));
                int parent = _scene.Nodes[node].Parent;
                Vector3 newLocalPos;
                Quaternion parentWorldRot;
                if (parent >= 0 && parent < world.Length)
                {
                    if (!Matrix4x4.Invert(world[parent], out var inv)) continue;
                    newLocalPos = Vector3.Transform(newPosWorld, inv);
                    parentWorldRot = QuatFromMatrix(RotationPart(world[parent]));
                }
                else
                {
                    float rescale = _scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f;
                    newLocalPos = newPosWorld / rescale;
                    parentWorldRot = Quaternion.Identity;
                }
                if (!IsFinite(newLocalPos)) continue;
                if (_posLocks[0]) newLocalPos.X = _workPos[node].X;
                if (_posLocks[1]) newLocalPos.Y = _workPos[node].Y;
                if (_posLocks[2]) newLocalPos.Z = _workPos[node].Z;
                Quaternion oldRot = Quaternion.Normalize(_workRot[node]);
                Quaternion newLocalRot = ApplyRotationLocks(node, oldRot, Quaternion.Normalize(Quaternion.Inverse(parentWorldRot) * newRotWorld));
                bool posChanged = Vector3.DistanceSquared(newLocalPos, _workPos[node]) > 1e-16f && !IsLockedForEdit(node, AnimationPropertyKind.Position);
                bool rotChanged = !QuatClose(newLocalRot, oldRot) && !IsLockedForEdit(node, AnimationPropertyKind.Rotation);
                if (!posChanged && !rotChanged) continue;
                if (!undo)
                {
                    bool keyed = AutoKey != AutoKeyMode.Off && (ShouldWriteKey(node, AnimationPropertyKind.Position) || ShouldWriteKey(node, AnimationPropertyKind.Rotation));
                    if (keyed) PushUndo(AnimationUndoKind.Ik); else PushPoseUndo();
                    undo = true;
                }
                if (posChanged)
                {
                    _workPos[node] = newLocalPos;
                    if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, node, AnimationPropertyKind.Position, LocalPoseAt(node), AutoKey == AutoKeyMode.Update))
                        MarkAnimationChangedFromPose();
                }
                if (rotChanged)
                {
                    _workRot[node] = newLocalRot;
                    if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation, LocalPoseAt(node), AutoKey == AutoKeyMode.Update))
                        MarkAnimationChangedFromPose();
                }
                any = true;
                continue;
            }
            if (IsLockedForEdit(node, AnimationPropertyKind.Rotation)) continue;
            Quaternion curWorldRot = QuatFromMatrix(RotationPart(world[node]));
            Quaternion wantedWorld;
            if (c.Kind == IkConstraintKind.CopyRotation)
            {
                wantedWorld = QuatFromMatrix(RotationPart(world[c.TargetNode]));
            }
            else
            {
                // Damped Track and Locked Track: aim the bone toward the target node position.
                Vector3 fromPos = world[node].Translation;
                Vector3 toPos = world[c.TargetNode].Translation;
                Vector3 wantDir = toPos - fromPos;
                if (wantDir.LengthSquared() < 1e-12f) continue;
                int child = IkPrimaryChild(node);
                Vector3 curDir = child >= 0 && child < world.Length
                    ? world[child].Translation - fromPos
                    : Vector3.Transform(Vector3.UnitY, curWorldRot);
                if (curDir.LengthSquared() < 1e-12f) continue;
                Quaternion delta = QuatFromMatrix(RotationBetween(curDir, wantDir));
                wantedWorld = Quaternion.Normalize(delta * curWorldRot);
            }
            int parentNode = _scene.Nodes[node].Parent;
            Quaternion parentRot = parentNode >= 0 && parentNode < world.Length ? QuatFromMatrix(RotationPart(world[parentNode])) : Quaternion.Identity;
            Quaternion blendedWorld = Quaternion.Normalize(Quaternion.Slerp(curWorldRot, wantedWorld, w));
            Quaternion oldLocalQ = Quaternion.Normalize(_workRot[node]);
            Quaternion newLocalQ = Quaternion.Normalize(Quaternion.Inverse(parentRot) * blendedWorld);
            newLocalQ = ApplyRotationLocks(node, oldLocalQ, newLocalQ);
            if (QuatClose(newLocalQ, oldLocalQ)) continue;
            if (!undo)
            {
                if (AutoKey != AutoKeyMode.Off && ShouldWriteKey(node, AnimationPropertyKind.Rotation)) PushUndo(AnimationUndoKind.Ik);
                else PushPoseUndo();
                undo = true;
            }
            _workRot[node] = newLocalQ;
            if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation, LocalPoseAt(node), AutoKey == AutoKeyMode.Update))
                MarkAnimationChangedFromPose();
            any = true;
        }
        return any;
    }

    // ------------------------------------------------------------------ Mesh no-penetration

    /// <summary>Tests whether the elbow or knee enters the skinned mesh. Uses a probe sphere around the joint
    /// against the mesh vertices and returns a contact point and an outward push direction.</summary>
    private bool IkElbowInsideMesh(int endNode, out Vector3 point, out Vector3 outward, out float radius)
    {
        point = default;
        outward = default;
        radius = 0f;
        if (!_hasPose || _scene == null || _scene.Bounds.IsEmpty) return false;
        int savedChain = _ikChainLength;
        if (_ikLimbs.TryGetValue(endNode, out var setup) && setup.ChainLengthOverride > 0)
            _ikChainLength = Math.Clamp(setup.ChainLengthOverride, 1, 4);
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        Vector3 elbow = world[chain[0]].Translation;
        radius = MathF.Max(_scene.Bounds.Radius * 0.035f, 1e-4f);
        float probeSq = radius * radius;
        Vector3 sum = Vector3.Zero;
        int hits = 0;
        float bestSq = float.MaxValue;
        foreach (var mesh in _scene.Meshes)
        {
            var verts = mesh.WorldVertices.Length > 0 ? mesh.WorldVertices : mesh.Vertices;
            if (verts.Length == 0) continue;
            int stride = Math.Max(1, verts.Length / 1200);
            for (int i = 0; i < verts.Length; i += stride)
            {
                Vector3 v = verts[i].Position;
                float dSq = Vector3.DistanceSquared(v, elbow);
                if (dSq > probeSq) continue;
                hits++;
                sum += v;
                if (dSq < bestSq) { bestSq = dSq; point = v; }
            }
        }
        if (hits == 0) return false;
        Vector3 center = sum / hits;
        outward = elbow - center;
        if (outward.LengthSquared() < 1e-10f) outward = elbow - point;
        if (outward.LengthSquared() < 1e-10f) return false;
        outward = Vector3.Normalize(outward);
        return true;
    }

    private bool AdjustIkPoleForMesh(int end, Vector3 poleWorld, out Vector3 adjusted)
    {
        adjusted = poleWorld;
        if (!IkElbowInsideMesh(end, out var point, out var outward, out float radius)) return false;
        if (_scene == null) return false;
        int savedChain = _ikChainLength;
        if (_ikLimbs.TryGetValue(end, out var setup) && setup.ChainLengthOverride > 0)
            _ikChainLength = Math.Clamp(setup.ChainLengthOverride, 1, 4);
        List<int> chain;
        try { chain = CollectIkChain(end, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        Vector3 s = world[chain[1]].Translation;
        Vector3 axis = world[end].Translation - s;
        if (axis.LengthSquared() < 1e-10f) axis = world[chain[0]].Translation - point;
        if (axis.LengthSquared() < 1e-10f) return false;
        axis = Vector3.Normalize(axis);
        Vector3 dir = outward - axis * Vector3.Dot(outward, axis);
        if (dir.LengthSquared() < 1e-10f) return false;
        dir = Vector3.Normalize(dir);
        float along = Vector3.Dot(poleWorld - s, axis);
        float poleLen = MathF.Max(radius * 2.2f, (poleWorld - s).Length() * 0.5f);
        adjusted = s + axis * along + dir * poleLen;
        return IsFinite(adjusted);
    }

    // ------------------------------------------------------------------ Predictive ground contact and foot zones

    /// <summary>Contact state of an IK foot at the current frame and clearance in the neighboring frames.</summary>
    public IkGroundContactInfo GetIkGroundContact(int endNode)
    {
        var info = new IkGroundContactInfo();
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return info;
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return info;
        var world = ComputeWorkingWorld();
        Vector3 endPos = world[endNode].Translation;
        Vector3 target = ResolveIkLimbTargetWorld(endNode, setup, out _);
        if (!ResolveIkLimbGroundHeight(setup, target, out float groundY, out _)) return info;
        info.HasGround = true;
        info.GroundY = groundY;
        info.Clearance = endPos.Y - groundY;
        float reach = 0f;
        int savedChainLen = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChainLen;
        List<int> chainForReach;
        try { chainForReach = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChainLen; }
        Vector3 prevReach = world[chainForReach.Count > 0 ? chainForReach[^1] : endNode].Translation;
        for (int i = chainForReach.Count - 1; i >= 0; i--)
        {
            reach += Vector3.Distance(prevReach, world[chainForReach[i]].Translation);
            prevReach = world[chainForReach[i]].Translation;
        }
        reach += Vector3.Distance(prevReach, endPos);
        if (reach < 1e-4f) reach = 1f;
        float contactTol = MathF.Max(reach * 0.01f, 1e-4f);
        info.State = info.Clearance < -contactTol ? "penetrating" : info.Clearance > contactTol ? "float" : "contact";
        int toe = setup.ToeNode >= 0 && setup.ToeNode < _scene.Nodes.Count ? setup.ToeNode : IkAutoToeNode(endNode);
        if (toe >= 0 && toe < world.Length)
        {
            float toeClear = world[toe].Translation.Y - groundY;
            if (info.Clearance <= contactTol && toeClear > contactTol) info.Zone = "heel";
            else if (info.Clearance > contactTol && toeClear <= contactTol) info.Zone = "toe";
            else info.Zone = "flat";
        }
        var scratch = new Vector3[_scene.Nodes.Count];
        int current = CurrentFrame;
        if (current > 0 && TryGetWorldPositionsAtFrame(current - 1, scratch))
        {
            info.PrevClearance = scratch[endNode].Y - groundY;
            if (info.PrevClearance < -contactTol) info.PenetrateNext = true;
            if (info.PrevClearance > contactTol) info.FloatNext = true;
        }
        if (current < LastFrame && TryGetWorldPositionsAtFrame(current + 1, scratch))
        {
            info.NextClearance = scratch[endNode].Y - groundY;
            if (info.NextClearance < -contactTol) info.PenetrateNext = true;
            if (info.NextClearance > contactTol) info.FloatNext = true;
        }
        return info;
    }

    /// <summary>Heel, ball and toe zone positions of the active foot relative to its ground plane.</summary>
    public IkFootZones GetIkFootZones(int endNode)
    {
        var zones = new IkFootZones();
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return zones;
        if (!TryGetRestWorldPosition(endNode, out var a0)) return zones;
        int toe = setup.ToeNode >= 0 && setup.ToeNode < _scene.Nodes.Count ? setup.ToeNode : IkAutoToeNode(endNode);
        if (toe < 0 || !TryGetRestWorldPosition(toe, out var b0)) return zones;
        Vector2 flat = new(b0.X - a0.X, b0.Z - a0.Z);
        float len = flat.Length();
        if (len < 1e-5f) return zones;
        Vector3 forward = new(flat.X / len, 0f, flat.Y / len);
        zones.HasFoot = true;
        Vector3 target = ResolveIkLimbTargetWorld(endNode, setup, out _);
        float groundY = ResolveIkLimbGroundHeight(setup, target, out float g, out _) ? g : MathF.Min(a0.Y, b0.Y);
        zones.GroundY = groundY;
        zones.Toe = new Vector3(b0.X, groundY, b0.Z);
        zones.Ball = new Vector3(a0.X + (b0.X - a0.X) * 0.6f, groundY, a0.Z + (b0.Z - a0.Z) * 0.6f);
        zones.Heel = new Vector3(a0.X - forward.X * len * 0.55f, groundY, a0.Z - forward.Z * len * 0.55f);
        var world = ComputeWorkingWorld();
        Vector3 endPos = world[endNode].Translation;
        Vector3 toePos = world[toe].Translation;
        float tol = MathF.Max(MathF.Abs(a0.Y - b0.Y) * 0.25f, 1e-3f);
        float endClear = endPos.Y - groundY, toeClear = toePos.Y - groundY;
        if (endClear <= tol && toeClear > tol) zones.Zone = "heel";
        else if (endClear > tol && toeClear <= tol) zones.Zone = "toe";
        else zones.Zone = "flat";
        return zones;
    }

    /// <summary>Plants the selected foot on the nearest ground height: enables foot roll and the ground plane,
    /// solves the limb and writes the keys of the foot chain and end bone at the current frame.</summary>
    public bool PlantIkFoot(int endNode)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        int toe = setup.ToeNode >= 0 && setup.ToeNode < _scene.Nodes.Count ? setup.ToeNode : IkAutoToeNode(endNode);
        var world = ComputeWorkingWorld();
        float groundY = world[endNode].Translation.Y;
        if (toe >= 0 && toe < world.Length) groundY = MathF.Min(groundY, world[toe].Translation.Y);
        setup.HasGroundPlane = true;
        setup.GroundY = groundY;
        setup.FootRoll = true;
        setup.FootPlant = true;
        if (AutoKey == AutoKeyMode.Off) setup.Target = new Vector3(setup.Target.X, groundY, setup.Target.Z);
        var savedAuto = AutoKey;
        BeginEditGroup();
        try
        {
            AutoKey = AutoKeyMode.Generate;
            SolveIkLimbs();
            int savedChain = _ikChainLength;
            _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
            List<int> chain;
            try { chain = CollectIkChain(endNode, _ikChainLength); }
            finally { _ikChainLength = savedChain; }
            foreach (int node in chain)
                WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation, LocalPoseAt(node), false);
            WritePoseProperty(_animation, endNode, AnimationPropertyKind.Rotation, LocalPoseAt(endNode), false);
            MarkAnimationChangedFromPose();
        }
        finally
        {
            AutoKey = savedAuto;
            EndEditGroup();
        }
        return true;
    }

    // ------------------------------------------------------------------ IK/FK snap and keyed switches

    /// <summary>Copies the IK solved pose of a limb to FK rotation keys at the current frame and turns the limb
    /// IK off from this frame (Blender-style snap IK to FK).</summary>
    public bool SnapIkToFk(int endNode)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count == 0) return false;
        var savedAuto = AutoKey;
        BeginEditGroup();
        try
        {
            AutoKey = AutoKeyMode.Generate;
            foreach (int node in chain) WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation, LocalPoseAt(node), false);
            WritePoseProperty(_animation, endNode, AnimationPropertyKind.Rotation, LocalPoseAt(endNode), false);
            setup.Blend = 0f;
            setup.BlendKeys[Math.Clamp(CurrentFrame, 0, Math.Max(0, LastFrame))] = 0f;
            if (setup.BlendCurve.Count > 0) SetIkBlendCurveKey(endNode, CurrentFrame, 0f, 0);
            MarkAnimationChangedFromPose();
        }
        finally
        {
            AutoKey = savedAuto;
            EndEditGroup();
        }
        return true;
    }

    /// <summary>Snaps FK to IK: places the target at the hand or foot, the pole at the current bend and turns IK
    /// on with blend 1 at the current frame (Blender-style snap FK to IK).</summary>
    /// <summary>Places the saved IK handles of a limb on the current pose without moving any bone: target at the
    /// limb end, pole at the current bend and spline control points rebuilt from the limb. Used when a rig is
    /// loaded so handles match the animation instead of keeping world positions from another pose or frame.</summary>
    public bool AlignIkHandlesToPose(int endNode, bool rebuildSpline = false)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count ||
            !_ikLimbs.TryGetValue(endNode, out var setup) || !setup.Enabled) return false;
        var world = ComputeWorkingWorld();
        if (world == null || endNode >= world.Length) return false;
        Vector3 endPos = world[endNode].Translation;
        if (!IsFinite(endPos)) return false;
        bool any = false;
        if (Vector3.DistanceSquared(setup.Target, endPos) > 1e-12f) any = true;
        bool hasTargetKey = TryGetIkTargetKeyAtFrame(endNode, CurrentFrame, out var keyedTarget) && IsFinite(keyedTarget);
        Vector3 handleTarget = hasTargetKey ? keyedTarget : endPos;
        if (Vector3.DistanceSquared(setup.Target, handleTarget) > 1e-12f) any = true;
        SetIkLimbTarget(endNode, handleTarget);
        if (setup.UseSpline && setup.SplinePoints.Length == 4)
        {
            if (rebuildSpline || setup.SplinePoints.Any(p => !IsFinite(p)))
            {
                // Stale saved handles from another pose: rebuild the curve on the current limb.
                if (CreateIkSplineFromPose(endNode)) any = true;
            }
            else
            {
                // Keep the curve shape the user gave the middle handles; only carry the curve with the limb.
                if (MoveIkSplineWithLimb(endNode, setup, handleTarget)) any = true;
            }
            if (hasTargetKey) SetIkLimbTarget(endNode, handleTarget);
        }
        else if (setup.UseSpline && CreateIkSplineFromPose(endNode))
        {
            any = true;
            if (hasTargetKey) SetIkLimbTarget(endNode, handleTarget);
        }
        if (setup.HasPole && !setup.UsePoleNumeric && setup.PoleNode < 0)
        {
            int savedChain = _ikChainLength;
            _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
            List<int> chain;
            try { chain = CollectIkChain(endNode, _ikChainLength); }
            finally { _ikChainLength = savedChain; }
            if (chain.Count > 0)
            {
                Vector3 pole = world[chain[0]].Translation;
                if (IsFinite(pole))
                {
                    if (Vector3.DistanceSquared(setup.Pole, pole) > 1e-12f) any = true;
                    setup.Pole = pole;
                    if (setup.PoleFollowsBody) TryStoreIkPoleLocal(endNode, setup, pole);
                }
            }
        }
        return any;
    }

    /// <summary>Moves a user-shaped spline curve with its limb: the curve start sits on the top bone of the
    /// chain, the end on <paramref name="newEnd"/>, and the middle control points keep their place relative
    /// to the curve chord (same shape, rotated and scaled with the limb).</summary>
    private bool MoveIkSplineWithLimb(int endNode, IkLimbSetup setup, Vector3 newEnd)
    {
        if (!_hasPose || _scene == null || setup.SplinePoints.Length != 4) return false;
        int count = Math.Clamp(setup.SplineBones >= 2 ? setup.SplineBones : 4, 2, 8);
        var chain = CollectSplineBones(endNode, count);
        if (chain.Count < 2) return false;
        var world = ComputeWorkingWorld();
        if (chain[0] < 0 || chain[0] >= world.Length) return false;
        Vector3 newStart = world[chain[0]].Translation;
        if (!IsFinite(newStart) || !IsFinite(newEnd)) return false;
        Vector3 o0 = setup.SplinePoints[0], o3 = setup.SplinePoints[3];
        Vector3 oldChord = o3 - o0, newChord = newEnd - newStart;
        if (oldChord.LengthSquared() < 1e-10f || newChord.LengthSquared() < 1e-10f) return false;
        if (Vector3.DistanceSquared(o0, newStart) < 1e-12f && Vector3.DistanceSquared(o3, newEnd) < 1e-12f) return false;
        Matrix4x4 rot = RotationBetween(Vector3.Normalize(oldChord), Vector3.Normalize(newChord));
        float scale = newChord.Length() / oldChord.Length();
        Vector3 p1 = newStart + Vector3.Transform(setup.SplinePoints[1] - o0, rot) * scale;
        Vector3 p2 = newStart + Vector3.Transform(setup.SplinePoints[2] - o0, rot) * scale;
        if (!IsFinite(p1) || !IsFinite(p2)) return false;
        setup.SplinePoints = new[] { newStart, p1, p2, newEnd };
        return true;
    }

    /// <summary>Moves the end of a spline to <paramref name="newEnd"/> and carries the middle handles with the
    /// curve start and end, so a shaped curve keeps its shape when the target or the limb moves and a straight
    /// curve stays straight (its bend direction never lags behind the moving target).</summary>
    private void SyncIkSplineEnd(int endNode, IkLimbSetup setup, Vector3 newEnd)
    {
        if (setup.SplinePoints.Length != 4 || !IsFinite(newEnd)) return;
        MoveIkSplineWithLimb(endNode, setup, newEnd);
        setup.SplinePoints[3] = newEnd;
        setup.Target = newEnd;
    }

    public bool SnapFkToIk(int endNode)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        var world = ComputeWorkingWorld();
        Vector3 endPos = world[endNode].Translation;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count < 2) return false;
        setup.Enabled = true;
        setup.Target = endPos;
        setup.HasPole = true;
        setup.UsePoleNumeric = false;
        setup.Pole = world[chain[0]].Translation;
        if (setup.PoleFollowsBody) TryStoreIkPoleLocal(endNode, setup, setup.Pole);
        setup.Blend = 1f;
        setup.BlendKeys[Math.Clamp(CurrentFrame, 0, Math.Max(0, LastFrame))] = 1f;
        if (setup.BlendCurve.Count > 0) SetIkBlendCurveKey(endNode, CurrentFrame, 1f, 0);
        return true;
    }

    /// <summary>Inserts a weight 0 or 1 key at the current frame with auto-snap so the pose does not jump.</summary>
    public bool KeyIkFkSwitch(int endNode, bool toIk)
    {
        if (toIk) return SnapFkToIk(endNode);
        return SnapIkToFk(endNode);
    }

    // ------------------------------------------------------------------ Overlay helpers (trail, onion keys, mirror)

    /// <summary>Recent trail of the limb end over the last frames plus the current working position.</summary>
    public bool TryGetIkTrail(int endNode, int frames, out Vector3[] points)
    {
        points = Array.Empty<Vector3>();
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        frames = Math.Clamp(frames, 1, 60);
        var list = new List<Vector3>();
        var scratch = new Vector3[_scene.Nodes.Count];
        int current = CurrentFrame;
        for (int f = Math.Max(0, current - frames); f < current; f++)
            if (TryGetWorldPositionsAtFrame(f, scratch)) list.Add(scratch[endNode]);
        if (TryGetWorkingWorldPosition(endNode, out var now)) list.Add(now);
        points = list.ToArray();
        return points.Length > 0;
    }

    /// <summary>World positions of the IK end at the key frames around the current frame (onion skin of IK keys).</summary>
    public bool TryGetIkOnionKeyPoints(int endNode, int neighbors, out List<(int Frame, Vector3 World)> items)
    {
        items = new List<(int Frame, Vector3 World)>();
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        int current = CurrentFrame;
        var frames = new SortedSet<int>();
        foreach (var row in Rows())
        {
            if (row.NodeIndex != endNode) continue;
            foreach (int f in row.Frames) frames.Add(Math.Clamp(f, 0, Math.Max(0, LastFrame)));
        }
        var before = frames.Where(f => f < current).Reverse().Take(Math.Clamp(neighbors, 1, 6)).OrderBy(f => f).ToList();
        var after = frames.Where(f => f > current).Take(Math.Clamp(neighbors, 1, 6)).ToList();
        var scratch = new Vector3[_scene.Nodes.Count];
        foreach (int f in before.Concat(after))
            if (TryGetWorldPositionsAtFrame(f, scratch)) items.Add((f, scratch[endNode]));
        if (items.All(i => i.Frame != current) && TryGetWorkingWorldPosition(endNode, out var now))
            items.Add((current, now));
        items.Sort((a, b) => a.Frame.CompareTo(b.Frame));
        return items.Count > 0;
    }

    /// <summary>Mirrored ghost of the active limb chain and target across the model center plane.</summary>
    public bool TryGetIkMirrorGhost(int endNode, out Vector3[] chainPoints, out Vector3 target)
    {
        chainPoints = Array.Empty<Vector3>();
        target = default;
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        var world = ComputeWorkingWorld();
        if (world.Length == 0) return false;
        int root = 0, guard = 0;
        while (root >= 0 && root < _scene.Nodes.Count && _scene.Nodes[root].Parent >= 0 && guard++ < _scene.Nodes.Count)
            root = _scene.Nodes[root].Parent;
        float centerX = root >= 0 && root < world.Length ? world[root].Translation.X : 0f;
        Vector3 Mirror(Vector3 v) => new(2f * centerX - v.X, v.Y, v.Z);
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        var points = new List<Vector3>();
        for (int i = chain.Count - 1; i >= 0; i--) points.Add(Mirror(world[chain[i]].Translation));
        points.Add(Mirror(world[endNode].Translation));
        chainPoints = points.ToArray();
        Vector3 planTarget = ResolveIkLimbTargetWorld(endNode, setup, out _);
        target = Mirror(IsFinite(planTarget) ? planTarget : setup.Target);
        return chainPoints.Length > 0;
    }

    /// <summary>Limit arcs of the active limb chain joints for the 3D limit overlay.</summary>
    public List<IkLimitArc> GetIkLimitArcs(int endNode)
    {
        var arcs = new List<IkLimitArc>();
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !_ikLimbs.TryGetValue(endNode, out var setup)) return arcs;
        int savedChain = _ikChainLength;
        _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
        List<int> chain;
        try { chain = CollectIkChain(endNode, _ikChainLength); }
        finally { _ikChainLength = savedChain; }
        if (chain.Count == 0) return arcs;
        var world = ComputeWorkingWorld();
        float radius = _scene.Bounds.IsEmpty ? 0.05f : MathF.Max(_scene.Bounds.Radius * 0.09f, 1e-4f);
        foreach (int joint in chain)
        {
            if (joint < 0 || joint >= world.Length) continue;
            bool hasLimit = TryGetJointLimit(joint, out var min, out var max);
            if (!hasLimit) continue;
            Vector3 origin = world[joint].Translation;
            Vector3 e = AnimationSampler.ToEuler(_workRot[joint]) * (180f / MathF.PI);
            int parent = _scene.Nodes[joint].Parent;
            Quaternion parentRot = parent >= 0 && parent < world.Length ? QuatFromMatrix(RotationPart(world[parent])) : Quaternion.Identity;
            Vector3[] locals = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
            for (int axis = 0; axis < 3; axis++)
            {
                float lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
                float hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
                float cur = axis == 0 ? e.X : axis == 1 ? e.Y : e.Z;
                if (hi - lo < 0.5f || hi - lo > 359f) continue;
                Vector3 axisWorld = Vector3.Normalize(Vector3.Transform(locals[axis], parentRot));
                int refIdx = (axis + 1) % 3;
                Vector3 refWorld = Vector3.Normalize(Vector3.Transform(locals[refIdx], parentRot));
                arcs.Add(new IkLimitArc
                {
                    Origin = origin,
                    Ref = refWorld,
                    Axis = axisWorld,
                    Radius = radius,
                    MinDeg = lo,
                    MaxDeg = hi,
                    CurrentDeg = cur,
                    BandDeg = Math.Clamp(setup.SoftLimitDeg, 0f, 30f)
                });
            }
        }
        return arcs;
    }
}

/// <summary>Extra per-limb fields of the professional IK tools (spline, grab, aim/roll, numeric pole, ground
/// planes, curves, swing-twist, mesh avoidance).</summary>
public sealed partial class AnimationEditSession
{
    public sealed partial class IkLimbSetup
    {
        public bool UseSpline { get; set; }
        public Vector3[] SplinePoints { get; set; } = Array.Empty<Vector3>();
        public bool SplineStretch { get; set; }
        public int SplineBones { get; set; } = 4;
        public bool HasGrab { get; set; }
        public int GrabNode { get; set; } = -1;
        public Vector3 GrabLocal { get; set; }
        public bool GrabOrientation { get; set; }
        public Quaternion GrabRotation { get; set; } = Quaternion.Identity;
        public bool AvoidMeshCollision { get; set; }
        public bool UsePoleNumeric { get; set; }
        public float PoleAngleDeg { get; set; }
        public float PoleDistance { get; set; }
        public bool AutoGroundPlane { get; set; }
        public int GroundPlaneIndex { get; set; } = -1;
        public bool HasAim { get; set; }
        public Vector3 AimTarget { get; set; }
        public float AimWeight { get; set; } = 1f;
        public float RollDeg { get; set; }
        public bool FootPlant { get; set; }
        public SortedDictionary<int, IkCurveKey> BlendCurve { get; } = new();
        public SortedDictionary<int, float> StretchKeys { get; } = new();
        /// <summary>Keyed world targets per frame. Between the first and last key the limb is driven to the
        /// interpolated target; outside that span the target handle follows the animation pose.</summary>
        public SortedDictionary<int, Vector3> TargetKeys { get; } = new();
        /// <summary>Axis that aim mode tracks: 0 bone direction to child, 1 local X, 2 local Y, 3 local Z.</summary>
        public int AimAxisMode { get; set; }
    }

    private void CopyIkLimbProFields(IkLimbSetup source, IkLimbSetup copy)
    {
        copy.UseSpline = source.UseSpline;
        copy.SplinePoints = source.SplinePoints != null ? (Vector3[])source.SplinePoints.Clone() : Array.Empty<Vector3>();
        copy.SplineStretch = source.SplineStretch;
        copy.SplineBones = source.SplineBones;
        copy.HasGrab = source.HasGrab;
        copy.GrabNode = source.GrabNode;
        copy.GrabLocal = source.GrabLocal;
        copy.GrabOrientation = source.GrabOrientation;
        copy.GrabRotation = source.GrabRotation;
        copy.AvoidMeshCollision = source.AvoidMeshCollision;
        copy.UsePoleNumeric = source.UsePoleNumeric;
        copy.PoleAngleDeg = source.PoleAngleDeg;
        copy.PoleDistance = source.PoleDistance;
        copy.AutoGroundPlane = source.AutoGroundPlane;
        copy.GroundPlaneIndex = source.GroundPlaneIndex;
        copy.HasAim = source.HasAim;
        copy.AimTarget = source.AimTarget;
        copy.AimWeight = source.AimWeight;
        copy.RollDeg = source.RollDeg;
        copy.FootPlant = source.FootPlant;
        copy.AimAxisMode = source.AimAxisMode;
        copy.BlendCurve.Clear();
        foreach (var pair in source.BlendCurve)
            copy.BlendCurve[pair.Key] = new IkCurveKey { Value = pair.Value.Value, Mode = pair.Value.Mode, InTangent = pair.Value.InTangent, OutTangent = pair.Value.OutTangent };
        copy.StretchKeys.Clear();
        foreach (var pair in source.StretchKeys) copy.StretchKeys[pair.Key] = pair.Value;
        copy.TargetKeys.Clear();
        foreach (var pair in source.TargetKeys) copy.TargetKeys[pair.Key] = pair.Value;
    }
}
