using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Shared animation evaluation for preview, layers, constraints and baking. Base channels are sampled first,
/// then enabled layers are combined, then enabled constraints are solved.
/// </summary>
public static class AnimationStudio
{
    public static void SampleLocals(ModelScene scene, AnimationData? anim, double timeSeconds,
        Vector3[] pos, Quaternion[] rot, Vector3[] scale, Dictionary<(int Mesh, int Target), float>? morphs = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        int n = scene.Nodes.Count;
        for (int i = 0; i < n; i++)
        {
            var node = scene.Nodes[i];
            pos[i] = node.BasePosition;
            rot[i] = SafeQuat(node.BaseRotation);
            scale[i] = node.BaseScale;
        }
        morphs?.Clear();
        if (anim == null) return;

        double ticks = timeSeconds * (anim.TicksPerSecond > 1e-9 ? anim.TicksPerSecond : 1);
        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < 0 || ch.NodeIndex >= n) continue;
            if (ch.PositionKeys.Length > 0) pos[ch.NodeIndex] = AnimationSampler.SampleVector(ch.PositionKeys, ticks);
            if (AnimationSampler.HasRotation(ch)) rot[ch.NodeIndex] = SafeQuat(AnimationSampler.SampleRotation(ch, ticks));
            if (ch.ScalingKeys.Length > 0) scale[ch.NodeIndex] = AnimationSampler.SampleVector(ch.ScalingKeys, ticks);
        }
        if (morphs != null)
        {
            foreach (var mc in anim.MorphChannels)
                if (mc.Keys.Length > 0)
                    morphs[(mc.MeshIndex, mc.TargetIndex)] = AnimationSampler.SampleMorph(mc.Keys, ticks);
        }

        foreach (var layer in anim.Layers)
        {
            if (!layer.Enabled || layer.Animation == null) continue;
            float weight = Math.Clamp(float.IsFinite(layer.Weight) ? layer.Weight : 0f, 0f, 4f);
            if (weight <= 1e-6f) continue;
            double layerTicks = timeSeconds * (layer.Animation.TicksPerSecond > 1e-9 ? layer.Animation.TicksPerSecond : 1);
            bool additive = layer.Blend == AnimationLayerBlend.Additive;
            var layerMap = new Dictionary<int, AnimationChannelData>();
            foreach (var ch in layer.Animation.Channels)
                if (ch.NodeIndex >= 0 && ch.NodeIndex < n) layerMap.TryAdd(ch.NodeIndex, ch);
            foreach (var (nodeIndex, ch) in layerMap)
            {
                if (layer.MaskNodes.Count > 0 && !layer.MaskNodes.Contains(nodeIndex)) continue;
                var node = scene.Nodes[nodeIndex];
                if (ch.PositionKeys.Length > 0)
                {
                    Vector3 lp = AnimationSampler.SampleVector(ch.PositionKeys, layerTicks);
                    if (additive) pos[nodeIndex] += (lp - node.BasePosition) * weight;
                    else pos[nodeIndex] = Vector3.Lerp(pos[nodeIndex], lp, weight);
                }
                if (AnimationSampler.HasRotation(ch))
                {
                    Quaternion lr = SafeQuat(AnimationSampler.SampleRotation(ch, layerTicks));
                    if (additive)
                    {
                        Quaternion delta = Quaternion.Normalize(lr * Quaternion.Conjugate(SafeQuat(node.BaseRotation)));
                        rot[nodeIndex] = SafeQuat(rot[nodeIndex] * Quaternion.Slerp(Quaternion.Identity, delta, weight));
                    }
                    else
                    {
                        rot[nodeIndex] = SafeQuat(Quaternion.Slerp(rot[nodeIndex], lr, weight));
                    }
                }
                if (ch.ScalingKeys.Length > 0)
                {
                    Vector3 ls = AnimationSampler.SampleVector(ch.ScalingKeys, layerTicks);
                    if (additive)
                    {
                        Vector3 baseScale = new(
                            MathF.Abs(node.BaseScale.X) > 1e-8f ? node.BaseScale.X : 1f,
                            MathF.Abs(node.BaseScale.Y) > 1e-8f ? node.BaseScale.Y : 1f,
                            MathF.Abs(node.BaseScale.Z) > 1e-8f ? node.BaseScale.Z : 1f);
                        Vector3 factor = new(ls.X / baseScale.X, ls.Y / baseScale.Y, ls.Z / baseScale.Z);
                        scale[nodeIndex] *= Vector3.Lerp(Vector3.One, factor, weight);
                    }
                    else scale[nodeIndex] = Vector3.Lerp(scale[nodeIndex], ls, weight);
                }
            }
            if (morphs != null)
            {
                foreach (var mc in layer.Animation.MorphChannels)
                {
                    if (mc.Keys.Length == 0) continue;
                    float lv = AnimationSampler.SampleMorph(mc.Keys, layerTicks);
                    var key = (mc.MeshIndex, mc.TargetIndex);
                    morphs.TryGetValue(key, out float current);
                    morphs[key] = additive ? current + lv * weight : current + (lv - current) * weight;
                }
            }
        }

        if (anim.Constraints.Count > 0)
            SolveConstraints(scene, anim.Constraints, pos, rot, scale);
    }

    public static bool TryGetWorldPositions(ModelScene scene, AnimationData? anim, double timeSeconds, Vector3[] positions)
    {
        if (positions.Length < scene.Nodes.Count) return false;
        int n = scene.Nodes.Count;
        var pos = new Vector3[n];
        var rot = new Quaternion[n];
        var scale = new Vector3[n];
        SampleLocals(scene, anim, timeSeconds, pos, rot, scale);
        var world = new Matrix4x4[n];
        ComputeWorld(scene, pos, rot, scale, world);
        for (int i = 0; i < n; i++) positions[i] = world[i].Translation;
        return true;
    }

    private static void SolveConstraints(ModelScene scene, IReadOnlyList<AnimationConstraintData> constraints,
        Vector3[] pos, Quaternion[] rot, Vector3[] scale)
    {
        int n = scene.Nodes.Count;
        var world = new Matrix4x4[n];
        foreach (var constraint in constraints)
        {
            if (!constraint.Enabled || constraint.NodeIndex < 0 || constraint.NodeIndex >= n) continue;
            float weight = Math.Clamp(float.IsFinite(constraint.Weight) ? constraint.Weight : 0f, 0f, 1f);
            if (weight <= 1e-6f) continue;
            int node = constraint.NodeIndex;
            ComputeWorld(scene, pos, rot, scale, world);
            Vector3 targetPos = constraint.TargetNode >= 0 && constraint.TargetNode < n
                ? world[constraint.TargetNode].Translation
                : constraint.TargetPosition;
            if (constraint.Kind == AnimationConstraintKind.LookAt)
            {
                Vector3 forward = Vector3.UnitZ;
                if (constraint.TargetNode >= 0 && constraint.TargetNode < n)
                    forward = Vector3.UnitZ;
                var currentWorldRot = WorldRotation(world[node]);
                Vector3 currentDir = Vector3.Transform(forward, currentWorldRot);
                Vector3 want = targetPos - world[node].Translation;
                if (currentDir.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
                Quaternion delta = RotationBetween(currentDir, want);
                Quaternion desiredWorld = SafeQuat(delta * currentWorldRot);
                if (weight < 1f) desiredWorld = SafeQuat(Quaternion.Slerp(currentWorldRot, desiredWorld, weight));
                int parent = scene.Nodes[node].Parent;
                Quaternion parentWorld = parent >= 0 && parent < n ? WorldRotation(world[parent]) : Quaternion.Identity;
                rot[node] = SafeQuat(Quaternion.Conjugate(parentWorld) * desiredWorld);
            }
            else if (constraint.Kind == AnimationConstraintKind.CopyRotation && constraint.TargetNode >= 0 && constraint.TargetNode < n)
            {
                Quaternion targetRot = WorldRotation(world[constraint.TargetNode]);
                Quaternion currentWorld = WorldRotation(world[node]);
                Quaternion desiredWorld = SafeQuat(Quaternion.Slerp(currentWorld, targetRot, weight));
                int parent = scene.Nodes[node].Parent;
                Quaternion parentWorld = parent >= 0 && parent < n ? WorldRotation(world[parent]) : Quaternion.Identity;
                rot[node] = SafeQuat(Quaternion.Conjugate(parentWorld) * desiredWorld);
            }
            else if (constraint.Kind == AnimationConstraintKind.TwoBoneIk)
            {
                int mid = scene.Nodes[node].Parent;
                int upper = mid >= 0 ? scene.Nodes[mid].Parent : -1;
                if (mid < 0 || upper < 0) continue;
                var startMid = rot[mid];
                var startUpper = rot[upper];
                int iterations = 16;
                for (int iter = 0; iter < iterations; iter++)
                {
                    bool moved = false;
                    foreach (int joint in new[] { mid, upper })
                    {
                        ComputeWorld(scene, pos, rot, scale, world);
                        Vector3 endPos = world[node].Translation;
                        Vector3 jointPos = world[joint].Translation;
                        Vector3 v0 = endPos - jointPos;
                        Vector3 v1 = targetPos - jointPos;
                        if (v0.LengthSquared() < 1e-10f || v1.LengthSquared() < 1e-10f) continue;
                        Quaternion worldRotJoint = WorldRotation(world[joint]);
                        Quaternion delta = RotationBetween(v0, v1);
                        Quaternion desiredWorld = SafeQuat(delta * worldRotJoint);
                        int parent = scene.Nodes[joint].Parent;
                        Quaternion parentWorld = parent >= 0 && parent < n ? WorldRotation(world[parent]) : Quaternion.Identity;
                        Quaternion desiredLocal = SafeQuat(Quaternion.Conjugate(parentWorld) * desiredWorld);
                        if (MathF.Abs(Quaternion.Dot(desiredLocal, rot[joint])) > 0.999999f) continue;
                        rot[joint] = desiredLocal;
                        moved = true;
                    }
                    ComputeWorld(scene, pos, rot, scale, world);
                    if (!moved || Vector3.DistanceSquared(world[node].Translation, targetPos) < 1e-6f) break;
                }
                if (weight < 1f)
                {
                    rot[mid] = SafeQuat(Quaternion.Slerp(startMid, rot[mid], weight));
                    rot[upper] = SafeQuat(Quaternion.Slerp(startUpper, rot[upper], weight));
                }
            }
        }
    }

    public static void ComputeWorld(ModelScene scene, Vector3[] pos, Quaternion[] rot, Vector3[] scale, Matrix4x4[] world)
    {
        int n = scene.Nodes.Count;
        foreach (int i in AnimationRetargeter.TopologicalOrder(scene))
        {
            var local = Matrix4x4.CreateScale(scale[i]) * Matrix4x4.CreateFromQuaternion(SafeQuat(rot[i])) * Matrix4x4.CreateTranslation(pos[i]);
            int parent = scene.Nodes[i].Parent;
            world[i] = parent >= 0 && parent < n
                ? local * world[parent]
                : Matrix4x4.CreateScale(scene.RescaleFactor) * local;
        }
    }

    private static Quaternion WorldRotation(Matrix4x4 world)
    {
        if (Matrix4x4.Decompose(world, out _, out Quaternion q, out _)) return SafeQuat(q);
        return Quaternion.Identity;
    }

    private static Quaternion RotationBetween(Vector3 from, Vector3 to)
    {
        Vector3 a = Vector3.Normalize(from);
        Vector3 b = Vector3.Normalize(to);
        float dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        Vector3 cross = Vector3.Cross(a, b);
        float sin = cross.Length();
        if (sin < 1e-7f) return dot >= 0 ? Quaternion.Identity : new Quaternion(1f, 0f, 0f, 0f);
        float half = 0.5f * MathF.Atan2(sin, dot);
        return Quaternion.Normalize(new Quaternion(cross / sin * MathF.Sin(half), MathF.Cos(half)));
    }

    private static Quaternion SafeQuat(Quaternion q)
    {
        if (!float.IsFinite(q.X) || !float.IsFinite(q.Y) || !float.IsFinite(q.Z) || !float.IsFinite(q.W)
            || q.LengthSquared() < 1e-12f) return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    /// <summary>Bakes layers and constraints into plain frame keys, removing them from the result.</summary>
    public static AnimationData Bake(ModelScene scene, AnimationData source, double? fpsOverride = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(source);
        double fps = fpsOverride ?? (source.Fps > 0 ? source.Fps : source.TicksPerSecond >= 1 ? Math.Round(source.TicksPerSecond) : 30);
        fps = double.IsFinite(fps) && fps > 0 ? Math.Clamp(Math.Round(fps), 1, 240) : 30;
        double duration = Math.Max(source.Duration, 0.0001);
        int frames = Math.Max(1, (int)Math.Ceiling(duration * fps));
        var result = new AnimationData
        {
            Name = source.Name,
            Duration = frames / fps,
            TicksPerSecond = fps,
            Fps = fps,
            Loop = source.Loop
        };
        foreach (var ev in source.Events)
            result.Events.Add(new AnimationEventData { Name = ev.Name, Time = ev.Time, Data = ev.Data });
        foreach (var marker in source.Markers)
            result.Markers.Add(new AnimationMarkerData { Name = marker.Name, Time = marker.Time, Note = marker.Note });

        var affected = new HashSet<int>();
        foreach (var ch in source.Channels) if (ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count) affected.Add(ch.NodeIndex);
        foreach (var layer in source.Layers)
        {
            if (!layer.Enabled || layer.Weight <= 1e-6f) continue;
            foreach (var ch in layer.Animation.Channels)
                if (ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count) affected.Add(ch.NodeIndex);
        }
        foreach (var c in source.Constraints)
        {
            if (!c.Enabled || c.NodeIndex < 0 || c.NodeIndex >= scene.Nodes.Count) continue;
            affected.Add(c.NodeIndex);
            if (c.Kind == AnimationConstraintKind.TwoBoneIk)
            {
                int mid = scene.Nodes[c.NodeIndex].Parent;
                if (mid >= 0) affected.Add(mid);
                int upper = mid >= 0 ? scene.Nodes[mid].Parent : -1;
                if (upper >= 0) affected.Add(upper);
            }
        }
        var morphKeys = new HashSet<(int Mesh, int Target)>();
        foreach (var mc in source.MorphChannels) morphKeys.Add((mc.MeshIndex, mc.TargetIndex));
        foreach (var layer in source.Layers)
        {
            if (!layer.Enabled || layer.Weight <= 1e-6f) continue;
            foreach (var mc in layer.Animation.MorphChannels) morphKeys.Add((mc.MeshIndex, mc.TargetIndex));
        }

        int n = scene.Nodes.Count;
        var pos = new Vector3[n];
        var rot = new Quaternion[n];
        var scale = new Vector3[n];
        var morphs = new Dictionary<(int Mesh, int Target), float>();
        var channels = new Dictionary<int, AnimationChannelData>();
        foreach (int node in affected.OrderBy(i => i))
        {
            channels[node] = new AnimationChannelData
            {
                NodeIndex = node,
                PositionKeys = new VectorKeyData[frames + 1],
                RotationKeys = new QuaternionKeyData[frames + 1],
                ScalingKeys = new VectorKeyData[frames + 1]
            };
        }
        var morphOut = new Dictionary<(int Mesh, int Target), MorphKeyData[]>();
        foreach (var key in morphKeys)
            morphOut[key] = new MorphKeyData[frames + 1];

        for (int f = 0; f <= frames; f++)
        {
            double t = f / fps;
            SampleLocals(scene, source, t, pos, rot, scale, morphs);
            foreach (var (node, channel) in channels)
            {
                channel.PositionKeys[f] = new VectorKeyData { Time = f, Value = pos[node] };
                channel.RotationKeys[f] = new QuaternionKeyData { Time = f, Value = SafeQuat(rot[node]) };
                channel.ScalingKeys[f] = new VectorKeyData { Time = f, Value = scale[node] };
            }
            foreach (var key in morphOut.Keys)
            {
                morphs.TryGetValue(key, out float value);
                morphOut[key][f] = new MorphKeyData { Time = f, Value = value };
            }
        }
        foreach (var channel in channels.Values) result.Channels.Add(channel);
        foreach (var (key, keys) in morphOut.OrderBy(k => k.Key.Mesh).ThenBy(k => k.Key.Target))
            result.MorphChannels.Add(new MorphChannelData { MeshIndex = key.Mesh, TargetIndex = key.Target, Keys = keys });
        return result;
    }

    /// <summary>Removes redundant linear keys within the tolerance and returns the number of removed keys.</summary>
    public static int SimplifyCurves(AnimationData anim, float tolerance)
    {
        if (anim == null) return 0;
        tolerance = float.IsFinite(tolerance) ? Math.Clamp(tolerance, 0f, 1000f) : 0.001f;
        int removed = 0;
        foreach (var ch in anim.Channels)
        {
            if (ch.PositionKeys.Length > 2) { var (k, n) = SimplifyVector(ch.PositionKeys, tolerance); ch.PositionKeys = k; removed += n; }
            if (ch.ScalingKeys.Length > 2) { var (k, n) = SimplifyVector(ch.ScalingKeys, tolerance); ch.ScalingKeys = k; removed += n; }
            if (ch.EulerKeys.Length > 2) { var (k, n) = SimplifyVector(ch.EulerKeys, tolerance); ch.EulerKeys = k; removed += n; }
            if (ch.RotationKeys.Length > 2) { var (k, n) = SimplifyQuat(ch.RotationKeys, tolerance); ch.RotationKeys = k; removed += n; }
            if (ch.ProgressionKeys.Length > 2) { var (k, n) = SimplifyScalar(ch.ProgressionKeys, tolerance); ch.ProgressionKeys = k; removed += n; }
        }
        foreach (var mc in anim.MorphChannels)
        {
            if (mc.Keys.Length <= 2) continue;
            var (k, n) = SimplifyMorph(mc.Keys, tolerance);
            mc.Keys = k;
            removed += n;
        }
        return removed;
    }

    private static (VectorKeyData[] Keys, int Removed) SimplifyVector(VectorKeyData[] keys, float tolerance)
    {
        var keep = new List<VectorKeyData> { keys[0] };
        int removed = 0;
        for (int i = 1; i < keys.Length - 1; i++)
        {
            var prev = keep[^1];
            var next = keys[i + 1];
            if (keys[i].Interpolation == KeyInterpolation.Step || keys[i].Interpolation == KeyInterpolation.Cubic
                || keys[i].AutoTangent || keys[i].WeightedTangent)
            {
                keep.Add(keys[i]);
                continue;
            }
            double span = next.Time - prev.Time;
            float f = span > 1e-9 ? (float)((keys[i].Time - prev.Time) / span) : 0f;
            Vector3 expected = prev.Interpolation == KeyInterpolation.Step ? prev.Value : Vector3.Lerp(prev.Value, next.Value, f);
            if (Vector3.Distance(keys[i].Value, expected) <= tolerance) removed++;
            else keep.Add(keys[i]);
        }
        if (keys.Length > 1) keep.Add(keys[^1]);
        return (keep.ToArray(), removed);
    }

    private static (QuaternionKeyData[] Keys, int Removed) SimplifyQuat(QuaternionKeyData[] keys, float tolerance)
    {
        double toleranceDeg = Math.Max(0.001, tolerance);
        var keep = new List<QuaternionKeyData> { keys[0] };
        int removed = 0;
        for (int i = 1; i < keys.Length - 1; i++)
        {
            var prev = keep[^1];
            var next = keys[i + 1];
            if (keys[i].Interpolation == KeyInterpolation.Step)
            {
                keep.Add(keys[i]);
                continue;
            }
            double span = next.Time - prev.Time;
            float f = span > 1e-9 ? (float)((keys[i].Time - prev.Time) / span) : 0f;
            Quaternion expected = Quaternion.Normalize(Quaternion.Slerp(prev.Value, next.Value, f));
            double dot = Math.Min(1.0, Math.Abs(Quaternion.Dot(Quaternion.Normalize(keys[i].Value), expected)));
            double angle = 2.0 * Math.Acos(dot) * 180.0 / Math.PI;
            if (angle <= toleranceDeg) removed++;
            else keep.Add(keys[i]);
        }
        if (keys.Length > 1) keep.Add(keys[^1]);
        return (keep.ToArray(), removed);
    }

    private static (ScalarKeyData[] Keys, int Removed) SimplifyScalar(ScalarKeyData[] keys, float tolerance)
    {
        var keep = new List<ScalarKeyData> { keys[0] };
        int removed = 0;
        for (int i = 1; i < keys.Length - 1; i++)
        {
            var prev = keep[^1];
            var next = keys[i + 1];
            if (keys[i].Interpolation == KeyInterpolation.Step || keys[i].Interpolation == KeyInterpolation.Cubic)
            {
                keep.Add(keys[i]);
                continue;
            }
            double span = next.Time - prev.Time;
            float f = span > 1e-9 ? (float)((keys[i].Time - prev.Time) / span) : 0f;
            float expected = prev.Interpolation == KeyInterpolation.Step ? prev.Value : prev.Value + (next.Value - prev.Value) * f;
            if (MathF.Abs(keys[i].Value - expected) <= tolerance) removed++;
            else keep.Add(keys[i]);
        }
        if (keys.Length > 1) keep.Add(keys[^1]);
        return (keep.ToArray(), removed);
    }

    private static (MorphKeyData[] Keys, int Removed) SimplifyMorph(MorphKeyData[] keys, float tolerance)
    {
        var keep = new List<MorphKeyData> { keys[0] };
        int removed = 0;
        for (int i = 1; i < keys.Length - 1; i++)
        {
            var prev = keep[^1];
            var next = keys[i + 1];
            if (keys[i].Interpolation == KeyInterpolation.Step || keys[i].Interpolation == KeyInterpolation.Cubic)
            {
                keep.Add(keys[i]);
                continue;
            }
            double span = next.Time - prev.Time;
            float f = span > 1e-9 ? (float)((keys[i].Time - prev.Time) / span) : 0f;
            float expected = prev.Interpolation == KeyInterpolation.Step ? prev.Value : prev.Value + (next.Value - prev.Value) * f;
            if (MathF.Abs(keys[i].Value - expected) <= tolerance) removed++;
            else keep.Add(keys[i]);
        }
        if (keys.Length > 1) keep.Add(keys[^1]);
        return (keep.ToArray(), removed);
    }

    public static int TotalKeys(AnimationData anim)
    {
        int total = 0;
        foreach (var ch in anim.Channels)
        {
            total += ch.PositionKeys.Length + ch.RotationKeys.Length + ch.ScalingKeys.Length + ch.EulerKeys.Length + ch.ProgressionKeys.Length;
        }
        foreach (var mc in anim.MorphChannels) total += mc.Keys.Length;
        return total;
    }
}
