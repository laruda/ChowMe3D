using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>Hand pose templates for fingers with progressive curl.</summary>
public enum HandPoseTemplate
{
    Open = 0,
    Fist = 1,
    Relaxed = 2,
    Point = 3,
    Peace = 4
}

/// <summary>One frame where a foot or hand bone goes below the ground plane.</summary>
public sealed class GroundPenetrationInfo
{
    public int Node { get; set; }
    public string Name { get; set; } = "";
    public int Frame { get; set; }
    public float Depth { get; set; }
}

/// <summary>Configurable validation rules of a clip. Zero or negative values disable a rule.</summary>
public sealed class ValidationRuleSettings
{
    public float MaxDurationSeconds { get; set; } = 0f;
    public int MaxKeysPerBone { get; set; } = 0;
    public float MaxAngleJumpDeg { get; set; } = 0f;
    public float MaxRootDrift { get; set; } = 0f;
}

/// <summary>A warning mark shown on the timeline (frame, short label and severity).</summary>
public sealed class ValidationMark
{
    public int Frame { get; set; }
    public string Label { get; set; } = "";
    public bool Error { get; set; } = true;
}

/// <summary>Result of running the configurable validation rules.</summary>
public sealed class ValidationReport
{
    public bool Ok { get; set; }
    public List<ValidationMark> Marks { get; set; } = new();
    public string Summary { get; set; } = "";
}

/// <summary>Waveform of one audio track shown in the timeline.</summary>
public sealed class AudioTrackWave
{
    public string Name { get; set; } = "";
    public float[] Peaks { get; set; } = Array.Empty<float>();
    public double Duration { get; set; }
    public double StartSeconds { get; set; }
}

/// <summary>Named bone pose exported for pasting into another model (bones match by name).</summary>
public sealed class NamedPoseBoneDto
{
    public string Name { get; set; } = "";
    public float[] Position { get; set; } = new float[3];
    public float[] Rotation { get; set; } = new float[4] { 0f, 0f, 0f, 1f };
    public float[] Scale { get; set; } = new float[3] { 1f, 1f, 1f };
}

/// <summary>The 20 accepted Animation Editor improvements: auto-key thresholds, bone locks, named pose paste,
/// hand templates, elastic IK, foot roll, ground penetration, curve clamp/smooth/noise, curve mirror, FPS
/// resample, loop close, validation rules and live key recording.</summary>
public sealed partial class AnimationEditSession
{
    // ------------------------------------------------------------------ 1. Auto-key thresholds

    /// <summary>Minimum rotation change (degrees) needed to auto-key a rotation channel. Zero keys every change.</summary>
    public float AutoKeyMinAngleDeg { get; set; }
    /// <summary>Minimum position or scale change needed to auto-key that channel. Zero keys every change.</summary>
    public float AutoKeyMinDistance { get; set; }

    private bool MeetsAutoKeyThreshold(int nodeIndex, AnimationPropertyKind kind, BoneLocalPose local, double tick)
    {
        if (AutoKey != AutoKeyMode.Generate) return true;
        if (AutoKeyMinAngleDeg <= 0f && AutoKeyMinDistance <= 0f) return true;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return true;
        var (p, r, s) = EvaluateAnimationLocal(nodeIndex, tick);
        if (kind == AnimationPropertyKind.Position)
            return AutoKeyMinDistance <= 0f || Vector3.Distance(p, local.Position) >= AutoKeyMinDistance;
        if (kind == AnimationPropertyKind.Scale)
            return AutoKeyMinDistance <= 0f || Vector3.Distance(s, local.Scale) >= AutoKeyMinDistance;
        if (AutoKeyMinAngleDeg <= 0f) return true;
        float dot = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(r), Quaternion.Normalize(local.Rotation)));
        float deg = 2f * MathF.Acos(MathF.Min(1f, dot)) * 180f / MathF.PI;
        return deg >= AutoKeyMinAngleDeg;
    }

    // ------------------------------------------------------------------ 3. Bone and channel locks

    private readonly HashSet<int> _lockedNodes = new();
    private readonly HashSet<(int Node, AnimationPropertyKind Kind)> _lockedChannels = new();

    public bool IsNodeLocked(int nodeIndex) => _lockedNodes.Contains(nodeIndex);

    public bool IsChannelLocked(int nodeIndex, AnimationPropertyKind kind) =>
        _lockedNodes.Contains(nodeIndex) || _lockedChannels.Contains((nodeIndex, kind));

    public bool IsLockedForEdit(int nodeIndex, AnimationPropertyKind kind) => IsChannelLocked(nodeIndex, kind);

    public void SetNodeLocked(int nodeIndex, bool locked)
    {
        if (nodeIndex < 0) return;
        if (locked) _lockedNodes.Add(nodeIndex);
        else _lockedNodes.Remove(nodeIndex);
    }

    public void SetChannelLocked(int nodeIndex, AnimationPropertyKind kind, bool locked)
    {
        if (nodeIndex < 0) return;
        if (locked) _lockedChannels.Add((nodeIndex, kind));
        else _lockedChannels.Remove((nodeIndex, kind));
    }

    public int LockedNodeCount => _lockedNodes.Count;
    public int LockedChannelCount => _lockedChannels.Count;

    public int ClearLocks()
    {
        int count = _lockedNodes.Count + _lockedChannels.Count;
        _lockedNodes.Clear();
        _lockedChannels.Clear();
        return count;
    }

    // ------------------------------------------------------------------ 4. Named pose copy and paste

    /// <summary>Serializes the working pose of every bone by bone name, so it can be pasted into a model with
    /// the same or similar skeleton names.</summary>
    public string ExportPoseByName()
    {
        var list = new List<NamedPoseBoneDto>();
        if (_hasPose && _scene != null)
        {
            for (int i = 0; i < _scene.Nodes.Count && i < _workPos.Length; i++)
            {
                string name = _scene.Nodes[i].Name ?? "";
                if (name.Length == 0) continue;
                var q = QueuedNormalized(_workRot[i]);
                list.Add(new NamedPoseBoneDto
                {
                    Name = name,
                    Position = new[] { _workPos[i].X, _workPos[i].Y, _workPos[i].Z },
                    Rotation = new[] { q.X, q.Y, q.Z, q.W },
                    Scale = new[] { _workScale[i].X, _workScale[i].Y, _workScale[i].Z }
                });
            }
        }
        return JsonSerializer.Serialize(list);
    }

    private static Quaternion QueuedNormalized(Quaternion q)
    {
        if (!float.IsFinite(q.X) || !float.IsFinite(q.Y) || !float.IsFinite(q.Z) || !float.IsFinite(q.W)) return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    /// <summary>Applies a pose written by <see cref="ExportPoseByName"/> to the current model. Bones are matched by
    /// name (exact, then case-insensitive, ignoring common side separators). Returns how many bones changed.</summary>
    public int PastePoseByName(string? json, float weight = 1f, bool mirror = false)
    {
        if (_scene == null || string.IsNullOrWhiteSpace(json)) return 0;
        List<NamedPoseBoneDto>? list;
        try { list = JsonSerializer.Deserialize<List<NamedPoseBoneDto>>(json); }
        catch (Exception) { return 0; }
        if (list == null || list.Count == 0) return 0;
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            string name = _scene.Nodes[i].Name ?? "";
            if (name.Length > 0) byName.TryAdd(name, i);
        }
        var pose = new PoseData();
        foreach (var bone in list)
        {
            if (bone == null || string.IsNullOrWhiteSpace(bone.Name)) continue;
            if (bone.Position.Length < 3 || bone.Rotation.Length < 4 || bone.Scale.Length < 3) continue;
            if (!byName.TryGetValue(bone.Name, out int node))
            {
                string compact = bone.Name.Replace("_", "").Replace(".", "").Replace("-", "").Replace(" ", "");
                node = -1;
                for (int i = 0; i < _scene.Nodes.Count; i++)
                {
                    string other = (_scene.Nodes[i].Name ?? "").Replace("_", "").Replace(".", "").Replace("-", "").Replace(" ", "");
                    if (other.Length > 0 && string.Equals(other, compact, StringComparison.OrdinalIgnoreCase)) { node = i; break; }
                }
                if (node < 0) continue;
            }
            if (IsNodeLocked(node)) continue;
            var p = new Vector3(bone.Position[0], bone.Position[1], bone.Position[2]);
            var q = QueuedNormalized(new Quaternion(bone.Rotation[0], bone.Rotation[1], bone.Rotation[2], bone.Rotation[3]));
            var s = new Vector3(bone.Scale[0], bone.Scale[1], bone.Scale[2]);
            if (!IsFinite(p) || !IsFinite(s)) continue;
            pose.Bones[node] = new BoneLocalPose { Position = p, Rotation = q, Scale = s };
        }
        return pose.Bones.Count == 0 ? 0 : PastePose(pose, mirror, weight);
    }

    // ------------------------------------------------------------------ 5. Hand pose templates

    private static bool IsHandName(string lower) =>
        lower.Contains("hand") || lower.Contains("wrist") || lower.Contains("mano") || lower.Contains("muñeca") ||
        lower.Contains("mune") || lower.Contains("手首") || lower.EndsWith("手") || lower.Contains("palm");

    private static bool IsFingerName(string lower) =>
        lower.Contains("finger") || lower.Contains("thumb") || lower.Contains("index") || lower.Contains("middle") ||
        lower.Contains("ring") || lower.Contains("pinky") || lower.Contains("little") || lower.Contains("dedo") ||
        lower.Contains("pulgar") || lower.Contains("índice") || lower.Contains("indice") || lower.Contains("anular") ||
        lower.Contains("meñique") || lower.Contains("menique") || lower.Contains("親指") || lower.Contains("人指") ||
        lower.Contains("中指") || lower.Contains("薬指") || lower.Contains("小指") || lower.Contains("指");

    private static int FingerKind(string lower)
    {
        if (lower.Contains("thumb") || lower.Contains("pulgar") || lower.Contains("親指")) return 0;
        if (lower.Contains("index") || lower.Contains("indice") || lower.Contains("índice") || lower.Contains("人指")) return 1;
        if (lower.Contains("middle") || lower.Contains("medio") || lower.Contains("中指")) return 2;
        if (lower.Contains("ring") || lower.Contains("anular") || lower.Contains("薬指")) return 3;
        if (lower.Contains("pinky") || lower.Contains("little") || lower.Contains("meñique") || lower.Contains("menique") || lower.Contains("小指")) return 4;
        return 5;
    }

    private static float HandTemplateFactor(HandPoseTemplate template, int finger)
    {
        switch (template)
        {
            case HandPoseTemplate.Open: return 0f;
            case HandPoseTemplate.Fist: return finger == 0 ? 0.55f : 1f;
            case HandPoseTemplate.Relaxed: return finger == 0 ? 0.25f : 0.38f;
            case HandPoseTemplate.Point: return finger == 1 ? 0f : finger == 0 ? 0.55f : 0.95f;
            case HandPoseTemplate.Peace:
                if (finger == 1 || finger == 2) return 0f;
                return finger == 0 ? 0.7f : 0.95f;
            default: return 0f;
        }
    }

    /// <summary>Applies a hand pose template with progressive curl (progress 0 to 1) to the fingers of one hand,
    /// or to every detected hand when <paramref name="handNode"/> is -1. Returns how many finger bones changed.</summary>
    public int ApplyHandPoseTemplate(HandPoseTemplate template, float progress, int handNode = -1)
    {
        if (!_hasPose || _scene == null) return 0;
        progress = float.IsFinite(progress) ? Math.Clamp(progress, 0f, 1f) : 1f;
        int n = _scene.Nodes.Count;
        // Group finger bones by their nearest hand ancestor (or by the given hand node).
        var groups = new Dictionary<int, List<(int Node, int Depth)>>();
        for (int i = 0; i < n; i++)
        {
            string lower = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            if (!IsFingerName(lower)) continue;
            int hand = -1;
            int depth = 0;
            int cur = _scene.Nodes[i].Parent;
            while (cur >= 0 && cur < n && depth < 12)
            {
                depth++;
                string parentName = (_scene.Nodes[cur].Name ?? "").ToLowerInvariant();
                if (IsHandName(parentName)) { hand = cur; break; }
                cur = _scene.Nodes[cur].Parent;
            }
            if (hand < 0)
            {
                // No bone with a hand-like name: use the top ancestor below the arm chain as the group.
                int top = i;
                int guard = 0;
                while (_scene.Nodes[top].Parent >= 0 && guard++ < 4 && IsFingerName((_scene.Nodes[_scene.Nodes[top].Parent].Name ?? "").ToLowerInvariant()))
                    top = _scene.Nodes[top].Parent;
                hand = top;
            }
            if (handNode >= 0 && hand != handNode) continue;
            if (!groups.TryGetValue(hand, out var list)) { list = new(); groups[hand] = list; }
            int boneDepth = 0;
            int walk = _scene.Nodes[i].Parent;
            int guard2 = 0;
            while (walk >= 0 && walk != hand && guard2++ < 12) { boneDepth++; walk = _scene.Nodes[walk].Parent; }
            if (walk == hand) boneDepth++;
            list.Add((i, Math.Min(boneDepth, 3)));
        }
        if (groups.Count == 0) return 0;
        var pose = new PoseData();
        const float baseAngle = 80f * MathF.PI / 180f;
        foreach (var pair in groups)
        {
            foreach (var (node, depth) in pair.Value)
            {
                var data = _scene.Nodes[node];
                string lower = (data.Name ?? "").ToLowerInvariant();
                int finger = FingerKind(lower);
                float factor = HandTemplateFactor(template, finger < 5 ? finger : 5);
                float joint = depth <= 0 ? 0.9f : depth == 1 ? 1f : depth == 2 ? 0.7f : 0.5f;
                float angle = baseAngle * factor * joint * progress;
                Quaternion baseRot = float.IsFinite(data.BaseRotation.LengthSquared()) ? data.BaseRotation : Quaternion.Identity;
                if (!float.IsFinite(baseRot.X) || !float.IsFinite(baseRot.Y) || !float.IsFinite(baseRot.Z) || !float.IsFinite(baseRot.W)) baseRot = Quaternion.Identity;
                Vector3 axis = Vector3.UnitX;
                int firstChild = -1;
                for (int c = 0; c < n; c++) if (_scene.Nodes[c].Parent == node) { firstChild = c; break; }
                if (firstChild >= 0)
                {
                    Vector3 dir = _scene.Nodes[firstChild].BasePosition;
                    if (MathF.Abs(dir.X) > MathF.Abs(dir.Y) && MathF.Abs(dir.X) > MathF.Abs(dir.Z)) axis = Vector3.UnitZ;
                }
                Quaternion rot = angle > 1e-6f ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, angle) * Quaternion.Normalize(baseRot)) : Quaternion.Normalize(baseRot);
                pose.Bones[node] = new BoneLocalPose { Position = data.BasePosition, Rotation = rot, Scale = data.BaseScale };
            }
        }
        if (pose.Bones.Count == 0) return 0;
        return PastePose(pose, false, 1f);
    }

    // ------------------------------------------------------------------ 6. Elastic IK stretch

    private bool _ikElasticStretch;

    public void SetIkLimbElastic(int endNode, bool enabled)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.Elastic = enabled;
    }

    // ------------------------------------------------------------------ 7. Automatic foot roll

    /// <summary>Adds heel-to-toe roll keys to each foot during the frames it touches the ground: at the start of
    /// the contact the toes lift (heel strike) and at the end the heel lifts (toe-off). Returns keyed frames.</summary>
    public int AutoFootRoll(float groundY, float pitchDeg = 18f, float heightTolerance = 0.06f)
    {
        if (_scene == null || !_hasPose) return 0;
        var feet = FindFootBones();
        if (feet.Count == 0) return 0;
        int n = _scene.Nodes.Count;
        var world = new Vector3[n];
        int oldFrame = CurrentFrame;
        var oldAuto = AutoKey;
        bool oldRange = PlaybackRangeEnabled;
        if (oldRange) PlaybackRangeEnabled = false;
        BeginEditGroup();
        AutoKey = AutoKeyMode.Generate;
        int keyed = 0;
        try
        {
            foreach (int foot in feet)
            {
                if (foot < 0 || foot >= n || IsNodeLocked(foot) || IsChannelLocked(foot, AnimationPropertyKind.Rotation)) continue;
                int toe = IkAutoToeNode(foot);
                if (toe < 0 || toe >= n) continue;
                var stance = new List<int>();
                for (int f = 0; f <= LastFrame; f++)
                {
                    if (!TryGetWorldPositionsAtFrame(f, world)) continue;
                    float low = MathF.Min(world[foot].Y, world[toe].Y);
                    if (low <= groundY + heightTolerance) stance.Add(f);
                }
                int index = 0;
                while (index < stance.Count)
                {
                    int start = stance[index];
                    int end = start;
                    while (index + 1 < stance.Count && stance[index + 1] == end + 1) { index++; end = stance[index]; }
                    index++;
                    int length = end - start + 1;
                    if (length < 3) continue;
                    for (int f = start; f <= end; f++)
                    {
                        float u = (f - start + 0.5f) / length;
                        float phase;
                        if (u < 0.25f) phase = -(1f - u / 0.25f);
                        else if (u > 0.72f) phase = (u - 0.72f) / 0.28f;
                        else continue;
                        if (MathF.Abs(phase) < 0.05f) continue;
                        SetCurrentFrame(f);
                        if (!TryGetWorkingWorldPosition(foot, out var footPos) || !TryGetWorkingWorldPosition(toe, out var toePos)) continue;
                        Vector3 forward = new(toePos.X - footPos.X, 0f, toePos.Z - footPos.Z);
                        if (forward.LengthSquared() < 1e-8f) continue;
                        forward = Vector3.Normalize(forward);
                        Vector3 lateral = Vector3.Cross(Vector3.UnitY, forward);
                        if (lateral.LengthSquared() < 1e-8f) continue;
                        lateral = Vector3.Normalize(lateral);
                        float angle = phase * pitchDeg * MathF.PI / 180f;
                        if (RotateBoneWorldAxis(foot, lateral, angle)) keyed++;
                    }
                }
            }
        }
        finally
        {
            EndEditGroup();
            AutoKey = oldAuto;
            if (oldRange) PlaybackRangeEnabled = true;
            SetCurrentFrame(oldFrame);
            ResetPose();
        }
        if (keyed > 0) { HasChanges = true; AfterEdit(); }
        return keyed;
    }

    // ------------------------------------------------------------------ 8. Ground penetration detection

    /// <summary>Finds frames where a foot or hand bone goes below <paramref name="groundY"/> by more than the
    /// tolerance. Returns one entry per bone and frame, with the depth of the penetration.</summary>
    public IReadOnlyList<GroundPenetrationInfo> DetectGroundPenetration(float groundY, float tolerance = 0.01f)
    {
        var result = new List<GroundPenetrationInfo>();
        if (_scene == null || _scene.Nodes.Count == 0) return result;
        var nodes = new List<int>();
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            string lower = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            if (IsHandName(lower) || IsFingerName(lower) || lower.Contains("foot") || lower.Contains("toe") ||
                lower.Contains("ankle") || lower.Contains("heel") || lower.Contains("pie") || lower.Contains("talón") ||
                lower.Contains("talon") || lower.Contains("足"))
                nodes.Add(i);
        }
        if (nodes.Count == 0) return result;
        int n = _scene.Nodes.Count;
        var world = new Vector3[n];
        for (int f = 0; f <= LastFrame; f++)
        {
            if (!TryGetWorldPositionsAtFrame(f, world)) continue;
            foreach (int node in nodes)
            {
                if (node < 0 || node >= world.Length) continue;
                Vector3 p = world[node];
                if (!IsFinite(p)) continue;
                float depth = groundY - p.Y;
                if (depth > tolerance)
                {
                    result.Add(new GroundPenetrationInfo
                    {
                        Node = node,
                        Name = _scene.Nodes[node].Name ?? ("#" + node),
                        Frame = f,
                        Depth = depth
                    });
                }
            }
        }
        return result;
    }

    // ------------------------------------------------------------------ Validation marks

    private readonly List<ValidationMark> _validationMarks = new();
    public IReadOnlyList<ValidationMark> ValidationMarks => _validationMarks;

    public void SetValidationMarks(IEnumerable<ValidationMark>? marks)
    {
        _validationMarks.Clear();
        if (marks != null) _validationMarks.AddRange(marks);
    }

    public void ClearValidationMarks() => _validationMarks.Clear();

    // ------------------------------------------------------------------ Row key refs

    /// <summary>Every key of one property row as references, including quaternion rotation keys.</summary>
    public IReadOnlyList<AnimationKeyRef> RowKeyRefs(int nodeIndex, AnimationPropertyKind kind)
    {
        var list = new List<AnimationKeyRef>();
        var ch = FindChannel(nodeIndex);
        if (ch == null) return list;
        IEnumerable<double> times = kind switch
        {
            AnimationPropertyKind.Position => ch.PositionKeys.Select(k => k.Time),
            AnimationPropertyKind.Scale => ch.ScalingKeys.Select(k => k.Time),
            AnimationPropertyKind.Rotation => UsesEulerKeys(ch)
                ? ch.EulerKeys.Select(k => k.Time)
                : ch.RotationKeys.Select(k => k.Time),
            _ => Array.Empty<double>()
        };
        foreach (double time in times.Distinct())
        {
            var keyRef = new AnimationKeyRef(nodeIndex, kind, FrameOfTime(time));
            if (!list.Contains(keyRef) && KeyExists(keyRef)) list.Add(keyRef);
        }
        return list;
    }

    // ------------------------------------------------------------------ 9. Clamp and smooth curves

    /// <summary>Clamps the value of every selected vector key to the range. Returns how many keys changed.</summary>
    public int ClampKeys(IReadOnlyCollection<AnimationKeyRef>? targets, float min, float max)
    {
        if (targets == null || targets.Count == 0 || !float.IsFinite(min) || !float.IsFinite(max)) return 0;
        if (min > max) (min, max) = (max, min);
        PushUndo(AnimationUndoKind.Tools);
        int changed = 0;
        foreach (var keyRef in targets.Distinct().ToList())
        {
            if (!KeyExists(keyRef) || IsLockedForEdit(keyRef.NodeIndex, keyRef.Kind)) continue;
            if (!TryGetCurveKey(keyRef, out var arr, out int index)) continue;
            var key = arr[index];
            Vector3 v = new(Math.Clamp(key.Value.X, min, max), Math.Clamp(key.Value.Y, min, max), Math.Clamp(key.Value.Z, min, max));
            if (Vector3.DistanceSquared(v, key.Value) < 1e-12f) continue;
            key.Value = v;
            key.AutoTangent = false;
            changed++;
        }
        if (changed == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return changed;
    }

    /// <summary>Replaces each selected key value by the average of its previous and next key, blended by
    /// strength (0 to 1), for the given number of passes. Returns how many keys changed.</summary>
    public int SmoothKeys(IReadOnlyCollection<AnimationKeyRef>? targets, float strength, int passes = 1)
    {
        if (targets == null || targets.Count == 0 || !float.IsFinite(strength)) return 0;
        strength = Math.Clamp(strength, 0f, 1f);
        passes = Math.Clamp(passes, 1, 8);
        if (strength <= 1e-4f) return 0;
        var refs = targets.Distinct().ToList();
        PushUndo(AnimationUndoKind.Tools);
        int changed = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            foreach (var keyRef in refs)
            {
                if (!KeyExists(keyRef) || IsLockedForEdit(keyRef.NodeIndex, keyRef.Kind)) continue;
                if (!TryGetCurveKey(keyRef, out var arr, out int index)) continue;
                int prev = index - 1, next = index + 1;
                if (prev < 0 || next >= arr.Length) continue;
                var key = arr[index];
                Vector3 a = Vector3.Lerp(arr[prev].Value, arr[next].Value, 0.5f);
                Vector3 v = Vector3.Lerp(key.Value, a, strength);
                if (Vector3.DistanceSquared(v, key.Value) < 1e-12f) continue;
                key.Value = v;
                key.AutoTangent = false;
                changed++;
            }
        }
        if (changed == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return changed;
    }

    // ------------------------------------------------------------------ 10. Curve noise filter

    private static Vector3 NoiseFilterValue(VectorKeyData[] arr, int index)
    {
        var key = arr[index];
        if (index <= 0 || index >= arr.Length - 1) return key.Value;
        Vector3 avg = Vector3.Lerp(arr[index - 1].Value, arr[index + 1].Value, 0.5f);
        return avg;
    }

    /// <summary>Counts the keys a noise filter would change and the largest change, without editing the clip.</summary>
    public (int Changed, float MaxDelta) PreviewNoiseFilter(IReadOnlyCollection<AnimationKeyRef>? targets, float strength)
    {
        int changed = 0;
        float maxDelta = 0f;
        if (targets == null || targets.Count == 0 || !float.IsFinite(strength)) return (0, 0f);
        strength = Math.Clamp(strength, 0f, 1f);
        foreach (var keyRef in targets.Distinct())
        {
            if (!KeyExists(keyRef) || IsLockedForEdit(keyRef.NodeIndex, keyRef.Kind)) continue;
            if (!TryGetCurveKey(keyRef, out var arr, out int index)) continue;
            Vector3 filtered = Vector3.Lerp(arr[index].Value, NoiseFilterValue(arr, index), strength);
            float delta = Vector3.Distance(filtered, arr[index].Value);
            if (delta < 1e-5f) continue;
            changed++;
            if (delta > maxDelta) maxDelta = delta;
        }
        return (changed, maxDelta);
    }

    /// <summary>Applies a 3-point noise filter (average of the previous and next keys) with the given strength
    /// to the target keys. Returns how many keys changed.</summary>
    public int FilterNoiseKeys(IReadOnlyCollection<AnimationKeyRef>? targets, float strength)
    {
        if (targets == null || targets.Count == 0 || !float.IsFinite(strength)) return 0;
        strength = Math.Clamp(strength, 0f, 1f);
        if (strength <= 1e-4f) return 0;
        PushUndo(AnimationUndoKind.Tools);
        int changed = 0;
        foreach (var keyRef in targets.Distinct().ToList())
        {
            if (!KeyExists(keyRef) || IsLockedForEdit(keyRef.NodeIndex, keyRef.Kind)) continue;
            if (!TryGetCurveKey(keyRef, out var arr, out int index)) continue;
            Vector3 filtered = Vector3.Lerp(arr[index].Value, NoiseFilterValue(arr, index), strength);
            var key = arr[index];
            if (Vector3.DistanceSquared(filtered, key.Value) < 1e-10f) continue;
            key.Value = filtered;
            key.AutoTangent = false;
            changed++;
        }
        if (changed == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return changed;
    }

    // ------------------------------------------------------------------ 11. Mirror a curve to the partner bone

    private AnimationChannelData EnsureChannel(AnimationData anim, int nodeIndex)
    {
        var ch = FindChannelIn(anim, nodeIndex);
        if (ch != null) return ch;
        ch = new AnimationChannelData { NodeIndex = nodeIndex };
        anim.Channels.Add(ch);
        return ch;
    }

    private BoneLocalPose MirrorLocalPose(int sourceNode, int partner, BoneLocalPose source)
    {
        var pose = new PoseData();
        pose.Bones[sourceNode] = source;
        var target = _scene!.Nodes[partner];
        pose.Bones[partner] = new BoneLocalPose { Position = target.BasePosition, Rotation = target.BaseRotation, Scale = target.BaseScale };
        var mirrored = MirrorPose(pose);
        if (mirrored.Bones.TryGetValue(partner, out var result) && IsFinitePose(result)) return result;
        return source;
    }

    /// <summary>Copies the curve of one bone to its left/right partner with the mirrored values (X reflected
    /// around the skeleton center and converted to the partner bone local axes). The key times are the same.
    /// Returns how many keys were written to the partner curve.</summary>
    public int MirrorCurveToPartner(int sourceNode, AnimationPropertyKind kind)
    {
        if (_scene == null || sourceNode < 0 || sourceNode >= _scene.Nodes.Count) return 0;
        int partner = FindMirroredBone(sourceNode);
        if (partner < 0) return 0;
        if (IsLockedForEdit(partner, kind)) return 0;
        var src = FindChannel(sourceNode);
        if (src == null) return 0;
        var srcNode = _scene.Nodes[sourceNode];
        int written = 0;
        PushUndo(AnimationUndoKind.Tools);
        if (kind == AnimationPropertyKind.Position && src.PositionKeys.Length > 0)
        {
            var keys = new VectorKeyData[src.PositionKeys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var k = src.PositionKeys[i];
                var local = MirrorLocalPose(sourceNode, partner, new BoneLocalPose { Position = k.Value, Rotation = srcNode.BaseRotation, Scale = srcNode.BaseScale });
                keys[i] = AnimationCloner.CloneKey(k);
                keys[i].Value = local.Position;
            }
            EnsureChannel(_animation, partner).PositionKeys = keys;
            written = keys.Length;
        }
        else if (kind == AnimationPropertyKind.Scale && src.ScalingKeys.Length > 0)
        {
            var keys = new VectorKeyData[src.ScalingKeys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var k = src.ScalingKeys[i];
                var local = MirrorLocalPose(sourceNode, partner, new BoneLocalPose { Position = srcNode.BasePosition, Rotation = srcNode.BaseRotation, Scale = k.Value });
                keys[i] = AnimationCloner.CloneKey(k);
                keys[i].Value = local.Scale;
            }
            EnsureChannel(_animation, partner).ScalingKeys = keys;
            written = keys.Length;
        }
        else if (kind == AnimationPropertyKind.Rotation)
        {
            var dst = EnsureChannel(_animation, partner);
            if (src.RotationMode == RotationMode.Euler && src.EulerKeys.Length > 0)
            {
                var keys = new VectorKeyData[src.EulerKeys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    var k = src.EulerKeys[i];
                    var local = MirrorLocalPose(sourceNode, partner, new BoneLocalPose { Position = srcNode.BasePosition, Rotation = QuatSafe(AnimationSampler.FromEuler(k.Value)), Scale = srcNode.BaseScale });
                    keys[i] = AnimationCloner.CloneKey(k);
                    keys[i].Value = AnimationSampler.ToEuler(local.Rotation);
                }
                dst.RotationMode = RotationMode.Euler;
                dst.EulerKeys = keys;
                written = keys.Length;
            }
            else if (src.RotationKeys.Length > 0)
            {
                var keys = new QuaternionKeyData[src.RotationKeys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    var k = src.RotationKeys[i];
                    var local = MirrorLocalPose(sourceNode, partner, new BoneLocalPose { Position = srcNode.BasePosition, Rotation = k.Value, Scale = srcNode.BaseScale });
                    keys[i] = new QuaternionKeyData { Time = k.Time, Value = local.Rotation, Interpolation = k.Interpolation };
                }
                dst.RotationMode = RotationMode.Quaternion;
                dst.RotationKeys = keys;
                written = keys.Length;
            }
        }
        if (written == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return written;
    }

    // ------------------------------------------------------------------ 12. Resample the clip to another FPS

    /// <summary>Converts the active clip to another frame rate, resampling every curve on the new frame grid.
    /// Returns false when there is no scene or the frame rate is the same.</summary>
    public bool ResampleClipFps(double fps)
    {
        if (_scene == null || !double.IsFinite(fps)) return false;
        fps = Math.Clamp(Math.Round(fps), 1, 240);
        if (Math.Abs(fps - Fps) < 1e-9) return false;
        SaveActiveLayerAnimation();
        var baked = AnimationStudio.Bake(_scene, _rootAnimation, fps);
        if (baked == null) return false;
        _undo.Push(new UndoState { Animation = AnimationCloner.Clone(_rootAnimation), Frame = CurrentFrame, Kind = AnimationUndoKind.Clip });
        _redo.Clear();
        ReplaceRoot(baked);
        _selection.Clear();
        HasChanges = true;
        SyncClipTiming();
        ResetPose();
        return true;
    }

    // ------------------------------------------------------------------ 13. Close loop automatically

    private VectorKeyData[] SetVectorKeyAt(VectorKeyData[] keys, int frame, double tick, Vector3 value, out bool changed)
    {
        changed = false;
        int index = Array.FindIndex(keys, k => FrameOfTime(k.Time) == frame);
        if (index >= 0)
        {
            var key = keys[index];
            if (Vector3.DistanceSquared(key.Value, value) < 1e-10f) return keys;
            key.Value = value;
            key.AutoTangent = false;
            changed = true;
            return keys;
        }
        var added = new List<VectorKeyData>(keys) { new() { Time = tick, Value = value } };
        added.Sort((a, b) => a.Time.CompareTo(b.Time));
        changed = true;
        return added.ToArray();
    }

    /// <summary>Copies the first-frame value of every animated channel to the last frame, so the clip loops
    /// seamlessly. Returns how many channels changed.</summary>
    public int CloseLoop()
    {
        if (_scene == null || _animation.Duration <= 1e-6) return 0;
        double endTick = TickOfFrame(LastFrame);
        PushUndo(AnimationUndoKind.Tools);
        int changed = 0;
        foreach (var ch in _animation.Channels)
        {
            if (ch.NodeIndex < 0 || IsNodeLocked(ch.NodeIndex)) continue;
            if (ch.PositionKeys.Length > 0 && !IsChannelLocked(ch.NodeIndex, AnimationPropertyKind.Position))
            {
                Vector3 first = AnimationSampler.SampleVector(ch.PositionKeys, 0);
                ch.PositionKeys = SetVectorKeyAt(ch.PositionKeys, LastFrame, endTick, first, out bool done);
                if (done) changed++;
            }
            if (ch.ScalingKeys.Length > 0 && !IsChannelLocked(ch.NodeIndex, AnimationPropertyKind.Scale))
            {
                Vector3 first = AnimationSampler.SampleVector(ch.ScalingKeys, 0);
                ch.ScalingKeys = SetVectorKeyAt(ch.ScalingKeys, LastFrame, endTick, first, out bool done);
                if (done) changed++;
            }
            if (AnimationSampler.HasRotation(ch) && !IsChannelLocked(ch.NodeIndex, AnimationPropertyKind.Rotation))
            {
                if (UsesEulerKeys(ch) && ch.EulerKeys.Length > 0)
                {
                    Vector3 first = AnimationSampler.SampleVector(ch.EulerKeys, 0);
                    ch.EulerKeys = SetVectorKeyAt(ch.EulerKeys, LastFrame, endTick, first, out bool done);
                    if (done) changed++;
                }
                else if (ch.RotationKeys.Length > 0)
                {
                    Quaternion first = Quaternion.Normalize(AnimationSampler.SampleRotation(ch, 0));
                    int index = Array.FindIndex(ch.RotationKeys, k => FrameOfTime(k.Time) == LastFrame);
                    if (index >= 0)
                    {
                        if (MathF.Abs(Quaternion.Dot(Quaternion.Normalize(ch.RotationKeys[index].Value), first)) < 1f - 1e-7f)
                        {
                            ch.RotationKeys[index].Value = first;
                            changed++;
                        }
                    }
                    else
                    {
                        var added = new List<QuaternionKeyData>(ch.RotationKeys) { new() { Time = endTick, Value = first } };
                        added.Sort((a, b) => a.Time.CompareTo(b.Time));
                        ch.RotationKeys = added.ToArray();
                        changed++;
                    }
                }
            }
        }
        if (changed == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return changed;
    }

    // ------------------------------------------------------------------ 15. Configurable validation rules

    /// <summary>Runs the enabled validation rules and stores the warning marks on the session so the timeline
    /// can show them. Zero or negative rule values are skipped.</summary>
    public ValidationReport ValidateClip(ValidationRuleSettings? rules, int rootNode = -1)
    {
        rules ??= new ValidationRuleSettings();
        var report = new ValidationReport();
        var marks = report.Marks;
        if (_scene == null || _scene.Nodes.Count == 0 || _animation.Duration <= 1e-6)
        {
            report.Ok = true;
            report.Summary = "no data";
            SetValidationMarks(null);
            return report;
        }
        if (rules.MaxDurationSeconds > 0f && _animation.Duration > rules.MaxDurationSeconds + 1e-6)
            marks.Add(new ValidationMark { Frame = LastFrame, Label = $"duration {_animation.Duration:0.##}s > {rules.MaxDurationSeconds:0.##}s" });
        if (rules.MaxKeysPerBone > 0)
        {
            var perNode = new Dictionary<int, int>();
            var extraFrame = new Dictionary<int, int>();
            foreach (var ch in _animation.Channels)
            {
                if (ch.NodeIndex < 0) continue;
                int keys = ch.PositionKeys.Length + ch.ScalingKeys.Length + ch.EulerKeys.Length + ch.RotationKeys.Length;
                if (keys == 0) continue;
                perNode.TryGetValue(ch.NodeIndex, out int total);
                total += keys;
                perNode[ch.NodeIndex] = total;
                if (total > rules.MaxKeysPerBone && !extraFrame.ContainsKey(ch.NodeIndex))
                {
                    int overflow = total - rules.MaxKeysPerBone;
                    var rowTimes = ch.PositionKeys.Select(k => k.Time)
                        .Concat(ch.ScalingKeys.Select(k => k.Time))
                        .Concat(ch.EulerKeys.Select(k => k.Time))
                        .Concat(ch.RotationKeys.Select(k => k.Time))
                        .OrderBy(t => t).ToList();
                    extraFrame[ch.NodeIndex] = rowTimes.Count > rules.MaxKeysPerBone
                        ? FrameOfTime(rowTimes[Math.Min(rules.MaxKeysPerBone, rowTimes.Count - 1)])
                        : 0;
                    _ = overflow;
                }
            }
            foreach (var pair in perNode)
            {
                if (pair.Value <= rules.MaxKeysPerBone) continue;
                string name = _scene.Nodes[pair.Key].Name ?? ("#" + pair.Key);
                marks.Add(new ValidationMark
                {
                    Frame = extraFrame.TryGetValue(pair.Key, out int f) ? f : 0,
                    Label = $"keys {name} {pair.Value} > {rules.MaxKeysPerBone}"
                });
            }
        }
        if (rules.MaxAngleJumpDeg > 0f)
        {
            foreach (var ch in _animation.Channels)
            {
                if (ch.NodeIndex < 0) continue;
                string name = _scene.Nodes[ch.NodeIndex].Name ?? ("#" + ch.NodeIndex);
                if (UsesEulerKeys(ch) && ch.EulerKeys.Length > 1)
                {
                    for (int i = 1; i < ch.EulerKeys.Length; i++)
                    {
                        float gap = MathF.Max(1f, (float)(FrameOfTime(ch.EulerKeys[i].Time) - FrameOfTime(ch.EulerKeys[i - 1].Time)));
                        float jump = Vector3.Distance(ch.EulerKeys[i].Value, ch.EulerKeys[i - 1].Value) * 180f / MathF.PI / gap;
                        if (jump > rules.MaxAngleJumpDeg)
                            marks.Add(new ValidationMark { Frame = FrameOfTime(ch.EulerKeys[i].Time), Label = $"jump {name} {jump:0.#}°" });
                    }
                }
                else if (ch.RotationKeys.Length > 1)
                {
                    for (int i = 1; i < ch.RotationKeys.Length; i++)
                    {
                        float gap = MathF.Max(1f, (float)(FrameOfTime(ch.RotationKeys[i].Time) - FrameOfTime(ch.RotationKeys[i - 1].Time)));
                        float dot = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(ch.RotationKeys[i].Value), Quaternion.Normalize(ch.RotationKeys[i - 1].Value)));
                        float jump = 2f * MathF.Acos(MathF.Min(1f, dot)) * 180f / MathF.PI / gap;
                        if (jump > rules.MaxAngleJumpDeg)
                            marks.Add(new ValidationMark { Frame = FrameOfTime(ch.RotationKeys[i].Time), Label = $"jump {name} {jump:0.#}°" });
                    }
                }
            }
        }
        if (rules.MaxRootDrift > 0f)
        {
            var loop = ValidateLoop(rootNode);
            if (loop.RootHorizontalDrift > rules.MaxRootDrift || loop.RootVerticalDrift > rules.MaxRootDrift)
                marks.Add(new ValidationMark { Frame = LastFrame, Label = $"root drift {loop.RootHorizontalDrift:0.###}/{loop.RootVerticalDrift:0.###}" });
        }
        report.Ok = marks.Count == 0;
        report.Summary = marks.Count == 0
            ? "OK"
            : $"{marks.Count} mark(s): " + string.Join("; ", marks.Take(3).Select(m => $"{m.Label} @{m.Frame}"));
        SetValidationMarks(marks);
        return report;
    }

    // ------------------------------------------------------------------ 18. Live key recording

    /// <summary>Writes keys at the current frame for every channel whose working pose differs from the
    /// animation (for example when a bone is dragged while the clip plays). Returns how many keys were written.</summary>
    public int KeyWorkingPoseAtCurrentFrame()
    {
        if (!_hasPose || _scene == null) return 0;
        int n = _scene.Nodes.Count;
        double tick = TickOfFrame(CurrentFrame);
        var pending = new List<(int Node, AnimationPropertyKind Kind, BoneLocalPose Local)>();
        for (int i = 0; i < n && i < _workPos.Length; i++)
        {
            if (IsNodeLocked(i)) continue;
            var local = LocalPoseAt(i);
            if (!IsChannelLocked(i, AnimationPropertyKind.Position) && PoseValueChanged(_animation, i, AnimationPropertyKind.Position, local, tick))
                pending.Add((i, AnimationPropertyKind.Position, local));
            if (!IsChannelLocked(i, AnimationPropertyKind.Rotation) && PoseValueChanged(_animation, i, AnimationPropertyKind.Rotation, local, tick))
                pending.Add((i, AnimationPropertyKind.Rotation, local));
            if (!IsChannelLocked(i, AnimationPropertyKind.Scale) && PoseValueChanged(_animation, i, AnimationPropertyKind.Scale, local, tick))
                pending.Add((i, AnimationPropertyKind.Scale, local));
        }
        if (pending.Count == 0) return 0;
        PushUndo(AnimationUndoKind.Pose);
        int written = 0;
        foreach (var (node, kind, local) in pending)
            if (WritePoseProperty(_animation, node, kind, local, false)) written++;
        if (written == 0)
        {
            if (_undo.Count > 0 && _editGroupDepth == 0) _undo.Pop();
            return 0;
        }
        HasChanges = true;
        for (int i = _selection.Count - 1; i >= 0; i--)
            if (!KeyExists(_selection[i])) _selection.RemoveAt(i);
        return written;
    }
}
