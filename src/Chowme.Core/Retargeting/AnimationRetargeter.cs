using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Transfers animations between humanoid rigs. Each mapped bone copies the source rotation delta relative to
/// its rest pose, expressed in the character frame, and the hips copy a scaled world-space position delta.
/// </summary>
public static class AnimationRetargeter
{
    public const double DefaultFps = 30;

    private static readonly HumanBoneId[] AllIds = Enum.GetValues<HumanBoneId>();

    public static AnimationData? Retarget(
        ModelScene target, ModelScene source, AnimationData sourceAnim,
        IReadOnlyDictionary<HumanBoneId, int> targetNodes, IReadOnlyDictionary<HumanBoneId, int> sourceNodes,
        double fps = DefaultFps)
    {
        if (!sourceAnim.Playable || target.Nodes.Count == 0 || source.Nodes.Count == 0) return null;
        fps = Math.Clamp(fps, 1, 240);

        // Resolve mapped node pairs.
        var pairs = new Dictionary<HumanBoneId, (int Target, int Source)>();
        foreach (var id in AllIds)
        {
            if (targetNodes.TryGetValue(id, out int t) && sourceNodes.TryGetValue(id, out int s)
                && t >= 0 && t < target.Nodes.Count && s >= 0 && s < source.Nodes.Count)
                pairs[id] = (t, s);
        }
        if (pairs.Count == 0) return null;

        // Only one bone id can own a target node.
        var targetNodeToBone = new Dictionary<int, HumanBoneId>();
        var sourceNodeToBone = new Dictionary<int, HumanBoneId>();
        foreach (var (id, pair) in pairs)
        {
            targetNodeToBone.TryAdd(pair.Target, id);
            sourceNodeToBone.TryAdd(pair.Source, id);
        }

        int targetCount = target.Nodes.Count;
        int sourceCount = source.Nodes.Count;
        var targetOrder = TopologicalOrder(target);
        var sourceOrder = TopologicalOrder(source);
        var targetRest = RestGlobals(target, targetOrder);
        var sourceRest = RestGlobals(source, sourceOrder);

        // Rotation of each node in its rest pose.
        var targetRestRot = RotationMatrices(targetRest);
        var sourceRestRot = RotationMatrices(sourceRest);

        // Character alignment: maps source world directions into the target character frame
        // (inv(R_source_hips_rest) * R_target_hips_rest, row-vector matrices).
        Matrix4x4 align = Matrix4x4.Identity;
        if (pairs.TryGetValue(HumanBoneId.Hips, out var hipsPair))
            align = Transpose(sourceRestRot[hipsPair.Source]) * targetRestRot[hipsPair.Target];
        Matrix4x4 alignInv = Transpose(align);

        // Size ratio from hips-to-foot (or hips-to-head) rest distance.
        float scaleFactor = 1f;
        if (pairs.TryGetValue(HumanBoneId.Hips, out hipsPair))
        {
            float sourceSize = CharacterSize(sourceRest, pairs, false);
            float targetSize = CharacterSize(targetRest, pairs, true);
            if (sourceSize > 1e-6f && targetSize > 1e-6f)
                scaleFactor = targetSize / sourceSize;
        }

        int frames = Math.Max(1, (int)Math.Ceiling(sourceAnim.Duration * fps));
        var result = new AnimationData
        {
            Name = sourceAnim.Name,
            TicksPerSecond = fps,
            Duration = frames / fps
        };

        // Channel builders keyed by target node.
        var rotKeys = new Dictionary<int, List<QuaternionKeyData>>();
        var posKeys = new Dictionary<int, List<VectorKeyData>>();
        var prevRot = new Dictionary<int, Quaternion>();
        foreach (var (id, pair) in pairs)
        {
            // Several bone ids can share one target node (for example Toes falling back to Foot): keep one channel per node.
            if (!rotKeys.ContainsKey(pair.Target))
                rotKeys[pair.Target] = new List<QuaternionKeyData>(frames + 1);
            if (id == HumanBoneId.Hips && !posKeys.ContainsKey(pair.Target))
                posKeys[pair.Target] = new List<VectorKeyData>(frames + 1);
        }

        var sourceChannels = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in sourceAnim.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < sourceCount) sourceChannels.TryAdd(ch.NodeIndex, ch);

        var srcWorld = new Matrix4x4[sourceCount];
        var tgtWorld = new Matrix4x4[targetCount];
        var srcLocal = new Matrix4x4[sourceCount];

        for (int frame = 0; frame <= frames; frame++)
        {
            double time = frame / fps;
            double srcTick = time * sourceAnim.TicksPerSecond;

            // Evaluate source world matrices at this time.
            foreach (int i in sourceOrder)
            {
                var node = source.Nodes[i];
                Matrix4x4 local;
                if (sourceChannels.TryGetValue(i, out var ch))
                {
                    Vector3 p = node.BasePosition;
                    Quaternion r = node.BaseRotation;
                    Vector3 s = node.BaseScale;
                    if (ch.PositionKeys.Length > 0) p = SampleVector(ch.PositionKeys, srcTick);
                    if (ch.RotationKeys.Length > 0) r = SampleRotation(ch.RotationKeys, srcTick);
                    if (ch.ScalingKeys.Length > 0) s = SampleVector(ch.ScalingKeys, srcTick);
                    local = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(SafeQuat(r)) * Matrix4x4.CreateTranslation(p);
                }
                else
                {
                    local = node.BaseLocal;
                }
                srcLocal[i] = local;
                int parent = node.Parent;
                srcWorld[i] = parent >= 0 && parent < sourceCount ? local * srcWorld[parent] : local;
            }

            // Build retargeted target world matrices in hierarchy order.
            foreach (int i in targetOrder)
            {
                var node = target.Nodes[i];
                Quaternion rot = node.BaseRotation;
                Vector3 pos = node.BasePosition;
                Vector3 scl = node.BaseScale;

                if (targetNodeToBone.TryGetValue(i, out var bone) && pairs.TryGetValue(bone, out var pair))
                {
                    int sNode = pair.Source;
                    Matrix4x4 srcRotNow = RotationOf(srcWorld[sNode]);
                    Matrix4x4 delta = Transpose(sourceRestRot[sNode]) * srcRotNow;      // inv(RsRest) * Rs(t)
                    Matrix4x4 mappedDelta = alignInv * delta * align;
                    Matrix4x4 worldRot = targetRestRot[i] * mappedDelta;

                    Matrix4x4 parentWorld = node.Parent >= 0 && node.Parent < targetCount
                        ? tgtWorld[node.Parent]
                        : Matrix4x4.Identity;
                    Matrix4x4 parentRot = RotationOf(parentWorld);
                    Matrix4x4 localRot = worldRot * Transpose(parentRot);
                    rot = Quaternion.CreateFromRotationMatrix(localRot);
                    if (!IsFinite(rot)) rot = node.BaseRotation;
                    else rot = Quaternion.Normalize(rot);

                    if (bone == HumanBoneId.Hips)
                    {
                        Vector3 srcDelta = srcWorld[sNode].Translation - sourceRest[sNode].Translation;
                        Vector3 worldDelta = Vector3.TransformNormal(srcDelta, align) * scaleFactor;
                        Vector3 targetWorldPos = targetRest[i].Translation + worldDelta;
                        if (Matrix4x4.Invert(parentWorld, out var invParent))
                            pos = Vector3.Transform(targetWorldPos, invParent);
                    }
                }

                Matrix4x4 localMatrix = Matrix4x4.CreateScale(scl) * Matrix4x4.CreateFromQuaternion(SafeQuat(rot)) * Matrix4x4.CreateTranslation(pos);
                int tParent = node.Parent;
                tgtWorld[i] = tParent >= 0 && tParent < targetCount ? localMatrix * tgtWorld[tParent] : localMatrix;

                if (rotKeys.TryGetValue(i, out var rotations))
                {
                    Quaternion q = rot;
                    if (prevRot.TryGetValue(i, out var prev) && Quaternion.Dot(prev, q) < 0f) q = Quaternion.Negate(q);
                    prevRot[i] = q;
                    rotations.Add(new QuaternionKeyData { Time = frame, Value = q });
                }
                if (posKeys.TryGetValue(i, out var positions))
                    positions.Add(new VectorKeyData { Time = frame, Value = pos });
            }
        }

        foreach (var (targetNode, keys) in rotKeys)
        {
            var channel = new AnimationChannelData { NodeIndex = targetNode, RotationKeys = keys.ToArray() };
            if (posKeys.TryGetValue(targetNode, out var positions))
                channel.PositionKeys = positions.ToArray();
            result.Channels.Add(channel);
        }
        return result;
    }

    /// <summary>
    /// Trims a take to [trimStart, trimEnd] seconds (trimEnd 0 = to the end), scales time by speed, repeats it
    /// (loop) and shifts it by timeOffset seconds (positive delays, negative advances). Keys are resampled.
    /// </summary>
    public static AnimationData? AdjustTime(AnimationData anim, double speed, double trimStart, double trimEnd, int repetitions, double timeOffset)
    {
        if (!anim.Playable) return null;
        speed = Math.Clamp(double.IsFinite(speed) && speed > 0 ? speed : 1, 0.05, 10);
        double duration = anim.Duration;
        double start = Math.Clamp(double.IsFinite(trimStart) ? trimStart : 0, 0, Math.Max(0, duration - 1e-4));
        double end = !double.IsFinite(trimEnd) || trimEnd <= 0 ? duration : Math.Clamp(trimEnd, 0, duration);
        if (end <= start + 1e-5) return null;
        double segment = end - start;
        double segmentOut = segment / speed;
        int reps = Math.Clamp(repetitions, 1, 100);
        double total = segmentOut * reps;
        double offset = double.IsFinite(timeOffset) ? timeOffset : 0;
        double delay = Math.Max(0, offset);
        double advance = Math.Max(0, -offset);
        double outDuration = total + delay - advance;
        if (outDuration <= 1e-4) return null;

        double tps = anim.TicksPerSecond > 0 ? anim.TicksPerSecond : DefaultFps;
        int frames = Math.Max(1, (int)Math.Ceiling(outDuration * tps));
        var result = new AnimationData { Name = anim.Name, TicksPerSecond = tps, Duration = frames / tps };

        double SourceTime(double outTime)
        {
            if (outTime < delay) return start;
            double eff = outTime - delay + advance;
            if (eff < 0) eff = 0;
            if (eff > total) eff = total;
            double local = eff * speed;
            if (local >= segment * reps) local = Math.Max(0, segment * reps - 1e-6);
            return start + (local % segment);
        }

        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < 0) continue;
            var newChannel = new AnimationChannelData { NodeIndex = ch.NodeIndex };
            if (ch.PositionKeys.Length > 0)
            {
                var keys = new VectorKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                {
                    double outTime = f / tps;
                    double srcTick = SourceTime(outTime) * anim.TicksPerSecond;
                    keys[f] = new VectorKeyData { Time = f, Value = SampleVector(ch.PositionKeys, srcTick) };
                }
                newChannel.PositionKeys = keys;
            }
            if (ch.RotationKeys.Length > 0)
            {
                var keys = new QuaternionKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                {
                    double outTime = f / tps;
                    double srcTick = SourceTime(outTime) * anim.TicksPerSecond;
                    keys[f] = new QuaternionKeyData { Time = f, Value = SampleRotation(ch.RotationKeys, srcTick) };
                }
                newChannel.RotationKeys = keys;
            }
            if (ch.ScalingKeys.Length > 0)
            {
                var keys = new VectorKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                {
                    double outTime = f / tps;
                    double srcTick = SourceTime(outTime) * anim.TicksPerSecond;
                    keys[f] = new VectorKeyData { Time = f, Value = SampleVector(ch.ScalingKeys, srcTick) };
                }
                newChannel.ScalingKeys = keys;
            }
            if (newChannel.PositionKeys.Length > 0 || newChannel.RotationKeys.Length > 0 || newChannel.ScalingKeys.Length > 0)
                result.Channels.Add(newChannel);
        }
        return result.Channels.Count > 0 ? result : null;
    }

    /// <summary>
    /// Bakes a take to a frame range at the given fps: startFrame and endFrame are counted at fps (0-based);
    /// endFrame 0 means the end of the take. Keys are resampled at 1/fps. An empty or inverted range bakes the whole take.
    /// </summary>
    public static AnimationData? Resample(AnimationData anim, double startFrame, double endFrame, double fps)
    {
        if (!anim.Playable) return null;
        fps = double.IsFinite(fps) && fps > 0 ? fps : DefaultFps;
        fps = Math.Clamp(fps, 1, 240);
        double duration = anim.Duration;
        double start = double.IsFinite(startFrame) && startFrame > 0 ? startFrame / fps : 0;
        double end = double.IsFinite(endFrame) && endFrame > 0 ? endFrame / fps : duration;
        start = Math.Clamp(start, 0, Math.Max(0, duration - 1e-4));
        end = Math.Clamp(end, 0, duration);
        if (end <= start + 1e-5) { start = 0; end = duration; }
        double span = end - start;
        int frames = Math.Max(1, (int)Math.Ceiling(span * fps - 1e-6));
        var result = new AnimationData { Name = anim.Name, TicksPerSecond = fps, Duration = frames / fps };
        double tps = anim.TicksPerSecond > 0 ? anim.TicksPerSecond : DefaultFps;
        double TimeAt(int frame) => Math.Min(duration, start + frame / fps);

        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < 0) continue;
            var newChannel = new AnimationChannelData { NodeIndex = ch.NodeIndex };
            if (ch.PositionKeys.Length > 0)
            {
                var keys = new VectorKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                    keys[f] = new VectorKeyData { Time = f, Value = SampleVector(ch.PositionKeys, TimeAt(f) * tps) };
                newChannel.PositionKeys = keys;
            }
            if (ch.RotationKeys.Length > 0)
            {
                var keys = new QuaternionKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                    keys[f] = new QuaternionKeyData { Time = f, Value = SampleRotation(ch.RotationKeys, TimeAt(f) * tps) };
                newChannel.RotationKeys = keys;
            }
            if (ch.ScalingKeys.Length > 0)
            {
                var keys = new VectorKeyData[frames + 1];
                for (int f = 0; f <= frames; f++)
                    keys[f] = new VectorKeyData { Time = f, Value = SampleVector(ch.ScalingKeys, TimeAt(f) * tps) };
                newChannel.ScalingKeys = keys;
            }
            if (newChannel.PositionKeys.Length > 0 || newChannel.RotationKeys.Length > 0 || newChannel.ScalingKeys.Length > 0)
                result.Channels.Add(newChannel);
        }
        return result.Channels.Count > 0 ? result : null;
    }

    /// <summary>Adds a constant offset to the Hips (root) position keys of an animation.</summary>
    public static void OffsetRoot(AnimationData anim, int hipsNode, Vector3 offset)
    {
        if (hipsNode < 0 || offset == Vector3.Zero) return;
        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex != hipsNode) continue;
            foreach (var key in ch.PositionKeys) key.Value += offset;
            return;
        }
    }

    /// <summary>Returns the node indices in parent-before-child order.</summary>
    public static int[] TopologicalOrder(ModelScene scene)
    {
        int n = scene.Nodes.Count;
        var order = new List<int>(n);
        var state = new byte[n]; // 0 unvisited, 1 visiting, 2 done
        void Visit(int i)
        {
            if (i < 0 || i >= n || state[i] != 0) return;
            state[i] = 1;
            int parent = scene.Nodes[i].Parent;
            if (parent >= 0 && parent != i) Visit(parent);
            state[i] = 2;
            order.Add(i);
        }
        for (int i = 0; i < n; i++) Visit(i);
        return order.ToArray();
    }

    private static Matrix4x4[] RestGlobals(ModelScene scene, int[] order)
    {
        int n = scene.Nodes.Count;
        var globals = new Matrix4x4[n];
        foreach (int i in order)
        {
            int parent = scene.Nodes[i].Parent;
            globals[i] = parent >= 0 && parent < n
                ? scene.Nodes[i].BaseLocal * globals[parent]
                : scene.Nodes[i].BaseLocal;
        }
        return globals;
    }

    private static Matrix4x4[] RotationMatrices(Matrix4x4[] globals)
    {
        var rotations = new Matrix4x4[globals.Length];
        for (int i = 0; i < globals.Length; i++)
            rotations[i] = RotationOf(globals[i]);
        return rotations;
    }

    /// <summary>Pure rotation part of a transform as a finite row-vector rotation matrix.</summary>
    private static Matrix4x4 RotationOf(Matrix4x4 matrix)
    {
        if (!Matrix4x4.Decompose(matrix, out _, out var q, out _) || !IsFinite(q))
            return Matrix4x4.Identity;
        q = Quaternion.Normalize(q);
        var rotation = Matrix4x4.CreateFromQuaternion(q);
        rotation.Translation = Vector3.Zero;
        rotation.M41 = rotation.M42 = rotation.M43 = 0f;
        return rotation;
    }

    private static Matrix4x4 Transpose(Matrix4x4 m) => Matrix4x4.Transpose(m);

    private static float CharacterSize(Matrix4x4[] restGlobals, Dictionary<HumanBoneId, (int Target, int Source)> pairs, bool targetSide)
    {
        if (!pairs.TryGetValue(HumanBoneId.Hips, out var hips)) return 0f;
        int hipsNode = targetSide ? hips.Target : hips.Source;
        Vector3 hipsPos = restGlobals[hipsNode].Translation;

        float footSum = 0f;
        int footCount = 0;
        foreach (var id in new[] { HumanBoneId.LeftFoot, HumanBoneId.RightFoot })
        {
            if (!pairs.TryGetValue(id, out var pair)) continue;
            int node = targetSide ? pair.Target : pair.Source;
            footSum += Vector3.Distance(hipsPos, restGlobals[node].Translation);
            footCount++;
        }
        if (footCount > 0) return footSum / footCount;

        if (pairs.TryGetValue(HumanBoneId.Head, out var headPair))
        {
            int headNode = targetSide ? headPair.Target : headPair.Source;
            return Vector3.Distance(hipsPos, restGlobals[headNode].Translation);
        }
        return 0f;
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
        var a = keys[lo];
        var b = keys[hi];
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((t - a.Time) / span) : 0f;
        return Vector3.Lerp(a.Value, b.Value, f);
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
        var a = keys[lo];
        var b = keys[hi];
        double span = b.Time - a.Time;
        float f = span > 1e-12 ? (float)((t - a.Time) / span) : 0f;
        return Quaternion.Normalize(Quaternion.Slerp(SafeQuat(a.Value), SafeQuat(b.Value), f));
    }

    private static Quaternion SafeQuat(Quaternion q)
    {
        float len = q.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }

    private static bool IsFinite(Quaternion q) => float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);
}
