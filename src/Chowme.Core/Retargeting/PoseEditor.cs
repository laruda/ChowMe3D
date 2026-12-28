using System.Numerics;

namespace Chowme.Core;

/// <summary>Deep copies of animations used by pose editing and undo.</summary>
public static class AnimationCloner
{
    public static AnimationData Clone(AnimationData? source)
    {
        var copy = new AnimationData();
        if (source == null) return copy;
        copy.Name = source.Name;
        copy.Duration = source.Duration;
        copy.TicksPerSecond = source.TicksPerSecond;
        copy.Fps = source.Fps;
        copy.Loop = source.Loop;
        foreach (var ch in source.Channels) copy.Channels.Add(CloneChannel(ch));
        foreach (var mc in source.MorphChannels)
            copy.MorphChannels.Add(new MorphChannelData
            {
                MeshIndex = mc.MeshIndex,
                TargetIndex = mc.TargetIndex,
                Keys = mc.Keys.Select(CloneKey).ToArray()
            });
        foreach (var ev in source.Events)
            copy.Events.Add(new AnimationEventData { Name = ev.Name, Time = ev.Time, Data = ev.Data });
        foreach (var marker in source.Markers)
            copy.Markers.Add(new AnimationMarkerData { Name = marker.Name, Time = marker.Time, Note = marker.Note });
        foreach (var constraint in source.Constraints)
            copy.Constraints.Add(new AnimationConstraintData
            {
                Name = constraint.Name,
                Kind = constraint.Kind,
                NodeIndex = constraint.NodeIndex,
                TargetNode = constraint.TargetNode,
                TargetPosition = constraint.TargetPosition,
                Weight = constraint.Weight,
                Enabled = constraint.Enabled
            });
        foreach (var layer in source.Layers)
        {
            var layerCopy = new AnimationLayerData
            {
                Name = layer.Name,
                Weight = layer.Weight,
                Blend = layer.Blend,
                Enabled = layer.Enabled,
                MaskNodes = new HashSet<int>(layer.MaskNodes),
                Animation = Clone(layer.Animation)
            };
            layerCopy.Animation.Layers.Clear();
            layerCopy.Animation.Events.Clear();
            layerCopy.Animation.Markers.Clear();
            layerCopy.Animation.Constraints.Clear();
            copy.Layers.Add(layerCopy);
        }
        return copy;
    }

    public static VectorKeyData CloneKey(VectorKeyData k) => new()
    {
        Time = k.Time,
        Value = k.Value,
        Interpolation = k.Interpolation,
        InTangent = k.InTangent,
        OutTangent = k.OutTangent,
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    };

    public static QuaternionKeyData CloneKey(QuaternionKeyData k) => new()
    {
        Time = k.Time,
        Value = k.Value,
        Interpolation = k.Interpolation
    };

    public static ScalarKeyData CloneKey(ScalarKeyData k) => new()
    {
        Time = k.Time,
        Value = k.Value,
        Interpolation = k.Interpolation,
        InTangent = k.InTangent,
        OutTangent = k.OutTangent,
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    };

    public static MorphKeyData CloneKey(MorphKeyData k) => new()
    {
        Time = k.Time,
        Value = k.Value,
        Interpolation = k.Interpolation,
        InTangent = k.InTangent,
        OutTangent = k.OutTangent,
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    };

    public static AnimationChannelData CloneChannel(AnimationChannelData ch) => new()
    {
        NodeIndex = ch.NodeIndex,
        PositionKeys = ch.PositionKeys.Select(CloneKey).ToArray(),
        RotationKeys = ch.RotationKeys.Select(CloneKey).ToArray(),
        ScalingKeys = ch.ScalingKeys.Select(CloneKey).ToArray(),
        RotationMode = ch.RotationMode,
        EulerKeys = ch.EulerKeys.Select(CloneKey).ToArray(),
        ProgressionKeys = ch.ProgressionKeys.Select(CloneKey).ToArray()
    };
}

/// <summary>
/// Edits the pose of one animation from a dragged bone handle. The edit is baked into the animation keys (all
/// frames of the touched bones), so the result previews, blends and exports like any other animation.
/// FK rotates only the dragged bone (and the bones below it) so the limb points at the mouse.
/// IK rotates the nearest bones of the chain so the dragged bone reaches the mouse; without a chain it moves the bone.
/// Move translates the dragged bone; Scale changes its size by the distance from the joint to the mouse.
/// A session takes a reference pose at a time; every Apply* call starts again from that original pose.
/// </summary>
public sealed class PoseEditSession
{
    private readonly ModelScene _scene;
    private readonly AnimationData _anim;
    private readonly AnimationData _snapshot;
    private readonly Dictionary<int, AnimationChannelData> _snapshotChannels = new();
    private readonly Dictionary<int, AnimationChannelData> _working = new();
    private readonly int[] _topo;
    private readonly Vector3[] _refPos;
    private readonly Vector3[] _refScale;
    private readonly Quaternion[] _refRot;
    private readonly Matrix4x4[] _refLocalRot;
    private readonly Matrix4x4[] _refWorld;
    private readonly int[] _chain;

    /// <summary>Time in seconds of the reference pose (the timeline time when the drag started).</summary>
    public double ReferenceTime { get; }
    /// <summary>Node index of the dragged bone.</summary>
    public int Node { get; }
    /// <summary>World position of the dragged bone in the reference pose.</summary>
    public Vector3 NodeWorldPosition => _refWorld[Node].Translation;
    /// <summary>World position of the limb tip (average of the child bones) in the reference pose.</summary>
    public Vector3 TipWorldPosition => RefTip(Node);
    /// <summary>Bones rotated by IK, nearest to the dragged bone first (at most two, never the hips).</summary>
    public int[] IkChain => _chain;
    /// <summary>True when IK has no chain and moves the dragged bone itself.</summary>
    public bool IkMovesNodeOnly => _chain.Length == 0;

    public PoseEditSession(ModelScene scene, AnimationData animation, double referenceTime,
        IReadOnlyDictionary<HumanBoneId, int>? targetMap, int node)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _anim = animation ?? throw new ArgumentNullException(nameof(animation));
        if (node < 0 || node >= scene.Nodes.Count) throw new ArgumentOutOfRangeException(nameof(node));
        Node = node;
        ReferenceTime = Math.Max(0, double.IsFinite(referenceTime) ? referenceTime : 0);

        _snapshot = AnimationCloner.Clone(animation);
        foreach (var ch in _snapshot.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count) _snapshotChannels.TryAdd(ch.NodeIndex, ch);

        int n = scene.Nodes.Count;
        _topo = AnimationRetargeter.TopologicalOrder(scene);
        _refPos = new Vector3[n];
        _refScale = new Vector3[n];
        _refRot = new Quaternion[n];
        _refLocalRot = new Matrix4x4[n];
        _refWorld = new Matrix4x4[n];
        double tick = ReferenceTime * animation.TicksPerSecond;
        for (int i = 0; i < n; i++)
        {
            var nd = scene.Nodes[i];
            Vector3 p = nd.BasePosition;
            Quaternion r = nd.BaseRotation;
            Vector3 s = nd.BaseScale;
            if (_snapshotChannels.TryGetValue(i, out var ch))
            {
                if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
                if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
            }
            _refPos[i] = p;
            _refScale[i] = s;
            _refRot[i] = SafeQuat(r);
            _refLocalRot[i] = Matrix4x4.CreateFromQuaternion(_refRot[i]);
        }
        foreach (int i in _topo)
        {
            int parent = scene.Nodes[i].Parent;
            var local = Matrix4x4.CreateScale(_refScale[i]) * _refLocalRot[i] * Matrix4x4.CreateTranslation(_refPos[i]);
            _refWorld[i] = parent >= 0 && parent < n
                ? local * _refWorld[parent]
                : Matrix4x4.CreateScale(scene.RescaleFactor) * local;
        }

        int hipsNode = targetMap != null && targetMap.TryGetValue(HumanBoneId.Hips, out int hips) && hips >= 0 && hips < n ? hips : -1;
        var mapped = new HashSet<int>();
        if (targetMap != null)
            foreach (var kv in targetMap)
                if (kv.Value >= 0 && kv.Value < n) mapped.Add(kv.Value);
        var chain = new List<int>();
        int cur = scene.Nodes[node].Parent;
        while (cur >= 0 && cur < n && chain.Count < 2 && cur != hipsNode && mapped.Contains(cur))
        {
            chain.Add(cur);
            cur = scene.Nodes[cur].Parent;
        }
        _chain = chain.ToArray();
    }

    /// <summary>FK: rotates only the dragged bone so the limb (joint → tip) points at the given world point.</summary>
    public void ApplyFk(Vector3 targetWorld)
    {
        ResetToSnapshot();
        if (!IsFinite(targetWorld)) return;
        Vector3 joint = _refWorld[Node].Translation;
        Vector3 tip = RefTip(Node);
        Vector3 v0 = tip - joint;
        Vector3 v1 = targetWorld - joint;
        if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) return;
        Matrix4x4 dWorld = RotationBetween(v0, v1);
        Matrix4x4 rp = ParentWorldRotation(Node);
        Matrix4x4 dLocal = rp * dWorld * Matrix4x4.Transpose(rp);
        ApplyRotationDelta(Node, dLocal);
    }

    /// <summary>IK: rotates the bones of the chain so the dragged bone reaches the given world point. Without a chain, moves the bone itself.</summary>
    public void ApplyIk(Vector3 targetWorld)
    {
        ResetToSnapshot();
        if (!IsFinite(targetWorld)) return;
        Vector3 endRef = _refWorld[Node].Translation;
        if (_chain.Length == 0)
        {
            ApplyTranslationDelta(Node, WorldToLocalDelta(Node, targetWorld - endRef));
            return;
        }
        int n = _scene.Nodes.Count;
        var localRot = (Matrix4x4[])_refLocalRot.Clone();
        var world = new Matrix4x4[n];
        for (int iter = 0; iter < 12; iter++)
        {
            ComputeWorld(localRot, world);
            for (int j = 0; j < _chain.Length; j++)
            {
                int joint = _chain[j];
                Vector3 jp = world[joint].Translation;
                Vector3 ep = world[Node].Translation;
                if (Vector3.DistanceSquared(ep, targetWorld) < 1e-10f) break;
                Vector3 v0 = ep - jp;
                Vector3 v1 = targetWorld - jp;
                if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) continue;
                Matrix4x4 dWorld = RotationBetween(v0, v1);
                Matrix4x4 rp = ParentWorldRotation(world, joint);
                localRot[joint] = localRot[joint] * (rp * dWorld * Matrix4x4.Transpose(rp));
                ComputeWorld(localRot, world);
            }
            if (Vector3.DistanceSquared(world[Node].Translation, targetWorld) < 1e-8f) break;
        }
        foreach (int joint in _chain)
            ApplyRotationDelta(joint, Matrix4x4.Transpose(_refLocalRot[joint]) * localRot[joint]);
    }

    /// <summary>Moves the dragged bone in world space to the given point, keeping its rotation.</summary>
    public void ApplyMove(Vector3 targetWorld)
    {
        ResetToSnapshot();
        if (!IsFinite(targetWorld)) return;
        Vector3 endRef = _refWorld[Node].Translation;
        ApplyTranslationDelta(Node, WorldToLocalDelta(Node, targetWorld - endRef));
    }

    /// <summary>Scales the dragged bone by the distance ratio between the joint and the mouse point.</summary>
    public void ApplyScale(Vector3 targetWorld)
    {
        ResetToSnapshot();
        if (!IsFinite(targetWorld)) return;
        Vector3 joint = _refWorld[Node].Translation;
        float d0 = (RefTip(Node) - joint).Length();
        float d1 = (targetWorld - joint).Length();
        if (d0 < 1e-6f || d1 < 1e-6f) return;
        ApplyScaleFactor(Node, Math.Clamp(d1 / d0, 0.05f, 20f));
    }

    private void ComputeWorld(Matrix4x4[] localRot, Matrix4x4[] world)
    {
        int n = _scene.Nodes.Count;
        foreach (int i in _topo)
        {
            int parent = _scene.Nodes[i].Parent;
            var local = Matrix4x4.CreateScale(_refScale[i]) * localRot[i] * Matrix4x4.CreateTranslation(_refPos[i]);
            world[i] = parent >= 0 && parent < n
                ? local * world[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
    }

    private Matrix4x4 ParentWorldRotation(int node)
    {
        int parent = _scene.Nodes[node].Parent;
        if (parent >= 0 && parent < _refWorld.Length) return RotationPart(_refWorld[parent]);
        return Matrix4x4.Identity;
    }

    private Matrix4x4 ParentWorldRotation(Matrix4x4[] world, int node)
    {
        int parent = _scene.Nodes[node].Parent;
        if (parent >= 0 && parent < world.Length) return RotationPart(world[parent]);
        return Matrix4x4.Identity;
    }

    private Vector3 RefTip(int node)
    {
        Vector3 joint = _refWorld[node].Translation;
        Vector3 sum = Vector3.Zero;
        int count = 0;
        // Child lists are not filled by every loader, so children are found by their parent index.
        for (int c = 0; c < _scene.Nodes.Count; c++)
        {
            if (c == node || _scene.Nodes[c].Parent != node) continue;
            Vector3 cp = _refWorld[c].Translation;
            if (!IsFinite(cp)) continue;
            sum += cp;
            count++;
        }
        if (count > 0)
        {
            Vector3 tip = sum / count;
            if ((tip - joint).LengthSquared() > 1e-10f) return tip;
        }
        int parent = _scene.Nodes[node].Parent;
        if (parent >= 0 && parent < _refWorld.Length)
        {
            Vector3 dir = joint - _refWorld[parent].Translation;
            if (dir.LengthSquared() > 1e-10f) return joint + dir;
        }
        return joint + new Vector3(0f, 0.05f, 0f);
    }

    private void ResetToSnapshot()
    {
        _anim.Channels.Clear();
        _working.Clear();
        foreach (var ch in _snapshot.Channels)
        {
            var copy = AnimationCloner.CloneChannel(ch);
            _anim.Channels.Add(copy);
            if (copy.NodeIndex >= 0) _working.TryAdd(copy.NodeIndex, copy);
        }
    }

    private AnimationChannelData AddChannel(int node)
    {
        var channel = new AnimationChannelData { NodeIndex = node };
        _anim.Channels.Add(channel);
        _working[node] = channel;
        return channel;
    }

    private void ApplyRotationDelta(int node, Matrix4x4 dLocal)
    {
        _working.TryGetValue(node, out var channel);
        if (channel?.RotationMode == RotationMode.Euler && channel.EulerKeys.Length > 0)
        {
            // Euler curves: rotate each Euler key and write it back as degrees (kept close to the old value).
            var eulerKeys = channel.EulerKeys;
            var updatedEuler = new VectorKeyData[eulerKeys.Length];
            Quaternion prevEuler = Quaternion.Identity;
            bool hasPrevEuler = false;
            for (int i = 0; i < eulerKeys.Length; i++)
            {
                Matrix4x4 r = Matrix4x4.CreateFromQuaternion(AnimationSampler.FromEuler(eulerKeys[i].Value)) * dLocal;
                Quaternion q = QuatFromMatrix(r);
                if (hasPrevEuler && Quaternion.Dot(q, prevEuler) < 0f) q = Quaternion.Negate(q);
                updatedEuler[i] = new VectorKeyData
                {
                    Time = eulerKeys[i].Time,
                    Value = UnwrapEuler(AnimationSampler.ToEuler(q), eulerKeys[i].Value)
                };
                prevEuler = q;
                hasPrevEuler = true;
            }
            channel.EulerKeys = updatedEuler;
            return;
        }
        var keys = channel?.RotationKeys ?? Array.Empty<QuaternionKeyData>();
        if (keys.Length == 0)
        {
            channel ??= AddChannel(node);
            Matrix4x4 r = _refLocalRot[node] * dLocal;
            channel.RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = QuatFromMatrix(r) } };
            return;
        }
        var updated = new QuaternionKeyData[keys.Length];
        Quaternion prev = Quaternion.Identity;
        bool hasPrev = false;
        for (int i = 0; i < keys.Length; i++)
        {
            Matrix4x4 r = Matrix4x4.CreateFromQuaternion(SafeQuat(keys[i].Value)) * dLocal;
            Quaternion q = QuatFromMatrix(r);
            if (hasPrev && Quaternion.Dot(q, prev) < 0f) q = Quaternion.Negate(q);
            updated[i] = new QuaternionKeyData { Time = keys[i].Time, Value = q, Interpolation = keys[i].Interpolation };
            prev = q;
            hasPrev = true;
        }
        channel!.RotationKeys = updated;
    }

    private void ApplyTranslationDelta(int node, Vector3 deltaLocal)
    {
        if (!IsFinite(deltaLocal) || deltaLocal.LengthSquared() < 1e-16f) return;
        _working.TryGetValue(node, out var channel);
        var keys = channel?.PositionKeys ?? Array.Empty<VectorKeyData>();
        if (keys.Length == 0)
        {
            channel ??= AddChannel(node);
            channel.PositionKeys = new[] { new VectorKeyData { Time = 0, Value = _refPos[node] + deltaLocal } };
            return;
        }
        var updated = new VectorKeyData[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            var copy = AnimationCloner.CloneKey(keys[i]);
            copy.Value += deltaLocal;
            updated[i] = copy;
        }
        channel!.PositionKeys = updated;
    }

    private void ApplyScaleFactor(int node, float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0f) return;
        _working.TryGetValue(node, out var channel);
        var keys = channel?.ScalingKeys ?? Array.Empty<VectorKeyData>();
        if (keys.Length == 0)
        {
            channel ??= AddChannel(node);
            channel.ScalingKeys = new[] { new VectorKeyData { Time = 0, Value = _refScale[node] * factor } };
            return;
        }
        var updated = new VectorKeyData[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            var copy = AnimationCloner.CloneKey(keys[i]);
            copy.Value *= factor;
            copy.InTangent *= factor;
            copy.OutTangent *= factor;
            updated[i] = copy;
        }
        channel!.ScalingKeys = updated;
    }

    private Vector3 WorldToLocalDelta(int node, Vector3 worldDelta)
    {
        int parent = _scene.Nodes[node].Parent;
        Matrix4x4 pw = parent >= 0 && parent < _refWorld.Length ? _refWorld[parent] : Matrix4x4.CreateScale(_scene.RescaleFactor);
        if (!Matrix4x4.Decompose(pw, out Vector3 scale, out Quaternion rot, out _))
        {
            scale = Vector3.One;
            rot = Quaternion.Identity;
        }
        float sx = MathF.Abs(scale.X) > 1e-8f ? scale.X : 1f;
        float sy = MathF.Abs(scale.Y) > 1e-8f ? scale.Y : 1f;
        float sz = MathF.Abs(scale.Z) > 1e-8f ? scale.Z : 1f;
        Vector3 v = new(worldDelta.X / sx, worldDelta.Y / sy, worldDelta.Z / sz);
        return Vector3.Transform(v, Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(SafeQuat(rot))));
    }

    private static Vector3 UnwrapEuler(Vector3 euler, Vector3 reference) => new(
        UnwrapAngle(euler.X, reference.X), UnwrapAngle(euler.Y, reference.Y), UnwrapAngle(euler.Z, reference.Z));

    private static float UnwrapAngle(float angle, float reference)
    {
        double turns = Math.Round((reference - angle) / 360.0);
        return (float)(angle + turns * 360.0);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static Quaternion SafeQuat(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }

    private static Matrix4x4 RotationPart(Matrix4x4 m)
    {
        if (Matrix4x4.Decompose(m, out _, out Quaternion q, out _)) return Matrix4x4.CreateFromQuaternion(SafeQuat(q));
        return Matrix4x4.Identity;
    }

    private static Quaternion QuatFromMatrix(Matrix4x4 m)
    {
        if (Matrix4x4.Decompose(m, out _, out Quaternion q, out _)) return SafeQuat(q);
        return Quaternion.Identity;
    }

    /// <summary>World rotation matrix that turns direction <paramref name="from"/> into <paramref name="to"/>.</summary>
    private static Matrix4x4 RotationBetween(Vector3 from, Vector3 to)
    {
        Vector3 a = Vector3.Normalize(from);
        Vector3 b = Vector3.Normalize(to);
        float dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        Vector3 cross = Vector3.Cross(a, b);
        float sin = cross.Length();
        if (sin < 1e-7f)
        {
            if (dot > 0f) return Matrix4x4.Identity;
            Vector3 axis = MathF.Abs(a.X) < 0.9f ? Vector3.Cross(a, Vector3.UnitX) : Vector3.Cross(a, Vector3.UnitY);
            if (axis.LengthSquared() < 1e-12f) axis = Vector3.UnitZ;
            return Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        return Matrix4x4.CreateFromAxisAngle(cross / sin, MathF.Atan2(sin, dot));
    }

}
