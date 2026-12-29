using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>Frame snapping while dragging keys: moves the whole selection to line up one of its keys with a
/// master key, marker or event near the mouse.</summary>
public static class KeySnap
{
    /// <summary>Returns the drag delta (in frames) snapped to the nearest target within the threshold, or the
    /// raw delta when no target is close. The result is clamped so the moving keys stay inside the clip.</summary>
    public static int SnapDelta(int rawDelta, IReadOnlyList<int> movingFrames, IReadOnlyList<int> targets, int thresholdFrames, int lastFrame)
    {
        if (movingFrames == null || movingFrames.Count == 0) return 0;
        int min = int.MaxValue, max = int.MinValue;
        foreach (int f in movingFrames)
        {
            if (f < min) min = f;
            if (f > max) max = f;
        }
        int clamped = Math.Clamp(rawDelta, -min, Math.Max(0, lastFrame) - max);
        if (thresholdFrames <= 0 || targets == null || targets.Count == 0) return clamped;
        int best = clamped;
        int bestDistance = int.MaxValue;
        foreach (int target in targets)
        {
            foreach (int frame in movingFrames)
            {
                int candidate = target - frame;
                int distance = Math.Abs(candidate - rawDelta);
                if (distance > thresholdFrames) continue;
                int candidateClamped = Math.Clamp(candidate, -min, Math.Max(0, lastFrame) - max);
                if (candidateClamped != candidate) continue;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }
        return best;
    }
}

/// <summary>Stick figure drawing of a saved pose: 2D segments in [0,1] x [0,1] (X right, Y down) for pose
/// thumbnails in the pose library.</summary>
public static class PoseThumbnails
{
    public readonly record struct Segment(float X1, float Y1, float X2, float Y2);

    public static IReadOnlyList<Segment> Build(ModelScene? scene, PoseData pose)
    {
        var result = new List<Segment>();
        if (scene == null || pose == null || scene.Nodes.Count == 0) return result;
        int n = scene.Nodes.Count;
        var include = new bool[n];
        foreach (int node in pose.Bones.Keys)
        {
            int cur = node;
            int guard = 0;
            while (cur >= 0 && cur < n && !include[cur] && guard++ <= n)
            {
                include[cur] = true;
                cur = scene.Nodes[cur].Parent;
            }
        }
        if (!include.Any(x => x)) return result;
        var world = new Matrix4x4[n];
        foreach (int i in AnimationRetargeter.TopologicalOrder(scene))
        {
            var node = scene.Nodes[i];
            Vector3 p = node.BasePosition;
            Quaternion r = node.BaseRotation;
            Vector3 s = node.BaseScale;
            if (pose.Bones.TryGetValue(i, out var local))
            {
                p = local.Position;
                r = local.Rotation;
                s = local.Scale;
            }
            var m = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
            int parent = node.Parent;
            world[i] = parent >= 0 && parent < n ? m * world[parent] : Matrix4x4.CreateScale(scene.RescaleFactor) * m;
        }
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            if (!include[i]) continue;
            Vector3 w = world[i].Translation;
            if (w.X < minX) minX = w.X;
            if (w.X > maxX) maxX = w.X;
            if (w.Y < minY) minY = w.Y;
            if (w.Y > maxY) maxY = w.Y;
        }
        if (!float.IsFinite(minX) || !float.IsFinite(maxX) || !float.IsFinite(minY) || !float.IsFinite(maxY)) return result;
        float spanX = MathF.Max(1e-5f, maxX - minX);
        float spanY = MathF.Max(1e-5f, maxY - minY);
        float scale = MathF.Min(0.9f / spanX, 0.9f / spanY);
        float offsetX = 0.5f - (minX + maxX) * 0.5f * scale;
        float offsetY = 0.5f + (minY + maxY) * 0.5f * scale;
        float U(float x) => x * scale + offsetX;
        float V(float y) => offsetY - y * scale;
        for (int i = 0; i < n; i++)
        {
            if (!include[i]) continue;
            int parent = scene.Nodes[i].Parent;
            if (parent < 0 || !include[parent]) continue;
            Vector3 a = world[parent].Translation, b = world[i].Translation;
            if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y)) continue;
            result.Add(new Segment(U(a.X), V(a.Y), U(b.X), V(b.Y)));
        }
        return result;
    }
}

/// <summary>Autosave of the edited clip in a small JSON file, so a session closed by mistake can be recovered.
/// Stores the clip timing and every transform channel with its keys.</summary>
public static class AnimationAutosave
{
    public sealed class ClipDto
    {
        public string Name { get; set; } = "Animation";
        public double Duration { get; set; }
        public double TicksPerSecond { get; set; } = 1;
        public double Fps { get; set; }
        public bool Loop { get; set; } = true;
        public List<ChannelDto> Channels { get; set; } = new();
    }

    public sealed class ChannelDto
    {
        public int NodeIndex { get; set; }
        public int RotationMode { get; set; }
        public List<VectorKeyDto> PositionKeys { get; set; } = new();
        public List<QuaternionKeyDto> RotationKeys { get; set; } = new();
        public List<VectorKeyDto> EulerKeys { get; set; } = new();
        public List<VectorKeyDto> ScalingKeys { get; set; } = new();
        public List<ScalarKeyDto> ProgressionKeys { get; set; } = new();
    }

    public sealed class VectorKeyDto
    {
        public double Time { get; set; }
        public float[] Value { get; set; } = new float[3];
        public int Interpolation { get; set; }
        public float[] InTangent { get; set; } = new float[3];
        public float[] OutTangent { get; set; } = new float[3];
        public float InWeight { get; set; } = 1f;
        public float OutWeight { get; set; } = 1f;
        public bool AutoTangent { get; set; }
        public bool WeightedTangent { get; set; }
    }

    public sealed class QuaternionKeyDto
    {
        public double Time { get; set; }
        public float[] Value { get; set; } = new float[4] { 0f, 0f, 0f, 1f };
        public int Interpolation { get; set; }
    }

    public sealed class ScalarKeyDto
    {
        public double Time { get; set; }
        public float Value { get; set; }
        public int Interpolation { get; set; }
    }

    public static string Serialize(AnimationData anim)
    {
        var dto = ToDto(anim);
        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = false });
    }

    public static ClipDto ToDto(AnimationData anim)
    {
        var dto = new ClipDto
        {
            Name = anim.Name ?? "Animation",
            Duration = anim.Duration,
            TicksPerSecond = anim.TicksPerSecond > 1e-9 ? anim.TicksPerSecond : 1,
            Fps = anim.Fps,
            Loop = anim.Loop
        };
        foreach (var ch in anim.Channels)
        {
            var c = new ChannelDto { NodeIndex = ch.NodeIndex, RotationMode = (int)ch.RotationMode };
            foreach (var k in ch.PositionKeys) c.PositionKeys.Add(VectorDto(k));
            foreach (var k in ch.EulerKeys) c.EulerKeys.Add(VectorDto(k));
            foreach (var k in ch.ScalingKeys) c.ScalingKeys.Add(VectorDto(k));
            foreach (var k in ch.RotationKeys)
                c.RotationKeys.Add(new QuaternionKeyDto
                {
                    Time = k.Time,
                    Value = new[] { k.Value.X, k.Value.Y, k.Value.Z, k.Value.W },
                    Interpolation = (int)k.Interpolation
                });
            foreach (var k in ch.ProgressionKeys)
                c.ProgressionKeys.Add(new ScalarKeyDto { Time = k.Time, Value = k.Value, Interpolation = (int)k.Interpolation });
            dto.Channels.Add(c);
        }
        return dto;
    }

    public static AnimationData? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var dto = JsonSerializer.Deserialize<ClipDto>(json);
            return dto == null ? null : FromDto(dto);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static AnimationData FromDto(ClipDto dto)
    {
        var anim = new AnimationData
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? "Animation" : dto.Name,
            Duration = float.IsFinite((float)dto.Duration) ? Math.Max(0, dto.Duration) : 0,
            TicksPerSecond = dto.TicksPerSecond > 1e-9 ? dto.TicksPerSecond : 1,
            Fps = dto.Fps > 1e-9 ? dto.Fps : 0,
            Loop = dto.Loop
        };
        foreach (var c in dto.Channels)
        {
            if (c == null || c.NodeIndex < 0) continue;
            var ch = new AnimationChannelData
            {
                NodeIndex = c.NodeIndex,
                RotationMode = (RotationMode)Math.Clamp(c.RotationMode, 0, 2),
                PositionKeys = c.PositionKeys.Where(Valid).Select(VectorKey).OrderBy(k => k.Time).ToArray(),
                EulerKeys = c.EulerKeys.Where(Valid).Select(VectorKey).OrderBy(k => k.Time).ToArray(),
                ScalingKeys = c.ScalingKeys.Where(Valid).Select(VectorKey).OrderBy(k => k.Time).ToArray(),
                RotationKeys = c.RotationKeys.Where(k => k != null && k.Value.Length >= 4 && double.IsFinite(k.Time))
                    .Select(k => new QuaternionKeyData
                    {
                        Time = k.Time,
                        Value = Quaternion.Normalize(new Quaternion(k.Value[0], k.Value[1], k.Value[2], k.Value[3])),
                        Interpolation = (KeyInterpolation)Math.Clamp(k.Interpolation, 0, 2)
                    }).OrderBy(k => k.Time).ToArray(),
                ProgressionKeys = c.ProgressionKeys.Where(k => k != null && double.IsFinite(k.Time))
                    .Select(k => new ScalarKeyData { Time = k.Time, Value = k.Value, Interpolation = (KeyInterpolation)Math.Clamp(k.Interpolation, 0, 2) })
                    .OrderBy(k => k.Time).ToArray()
            };
            anim.Channels.Add(ch);
        }
        return anim;
    }

    private static bool Valid(VectorKeyDto? k) => k != null && double.IsFinite(k.Time) && k.Value.Length >= 3 && k.InTangent.Length >= 3 && k.OutTangent.Length >= 3;

    private static VectorKeyDto VectorDto(VectorKeyData k) => new()
    {
        Time = k.Time,
        Value = new[] { k.Value.X, k.Value.Y, k.Value.Z },
        Interpolation = (int)k.Interpolation,
        InTangent = new[] { k.InTangent.X, k.InTangent.Y, k.InTangent.Z },
        OutTangent = new[] { k.OutTangent.X, k.OutTangent.Y, k.OutTangent.Z },
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    };

    private static VectorKeyData VectorKey(VectorKeyDto k) => new()
    {
        Time = k.Time,
        Value = new Vector3(k.Value[0], k.Value[1], k.Value[2]),
        Interpolation = (KeyInterpolation)Math.Clamp(k.Interpolation, 0, 2),
        InTangent = new Vector3(k.InTangent[0], k.InTangent[1], k.InTangent[2]),
        OutTangent = new Vector3(k.OutTangent[0], k.OutTangent[1], k.OutTangent[2]),
        InWeight = k.InWeight,
        OutWeight = k.OutWeight,
        AutoTangent = k.AutoTangent,
        WeightedTangent = k.WeightedTangent
    };
}

/// <summary>Text report of an animation before export: keys per bone, helper nodes, events, markers and
/// suspicious values (non-finite numbers, very large tangents).</summary>
public static class AnimationExportDiagnostics
{
    public static string BuildReport(AnimationData anim, ModelScene? scene)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("Clip: " + anim.Name);
        sb.AppendLine(string.Format(inv, "Duration: {0:0.###} s · FPS: {1:0.##} · Ticks/s: {2:0.##}", anim.Duration, anim.Fps, anim.TicksPerSecond));
        sb.AppendLine(string.Format(inv, "Channels: {0} · Morph channels: {1}", anim.Channels.Count, anim.MorphChannels.Count));
        int totalKeys = 0, helpers = 0, nonFinite = 0, bigT = 0, empty = 0;
        foreach (var ch in anim.Channels)
        {
            string name = scene != null && ch.NodeIndex >= 0 && ch.NodeIndex < scene.Nodes.Count ? scene.Nodes[ch.NodeIndex].Name ?? ("#" + ch.NodeIndex) : "#" + ch.NodeIndex;
            bool helper = name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase);
            if (helper) helpers++;
            int keys = ch.PositionKeys.Length + ch.RotationKeys.Length + ch.EulerKeys.Length + ch.ScalingKeys.Length + ch.ProgressionKeys.Length;
            if (keys == 0) { empty++; continue; }
            totalKeys += keys;
            foreach (var k in ch.PositionKeys) { if (!Finite(k.Value)) nonFinite++; if (BigTangent(k.InTangent) || BigTangent(k.OutTangent)) bigT++; }
            foreach (var k in ch.EulerKeys) { if (!Finite(k.Value)) nonFinite++; if (BigTangent(k.InTangent) || BigTangent(k.OutTangent)) bigT++; }
            foreach (var k in ch.ScalingKeys) { if (!Finite(k.Value)) nonFinite++; if (BigTangent(k.InTangent) || BigTangent(k.OutTangent)) bigT++; }
            foreach (var k in ch.RotationKeys)
                if (!float.IsFinite(k.Value.X) || !float.IsFinite(k.Value.Y) || !float.IsFinite(k.Value.Z) || !float.IsFinite(k.Value.W)) nonFinite++;
        }
        sb.AppendLine(string.Format(inv, "Total keys: {0} · Empty channels: {1}", totalKeys, empty));
        sb.AppendLine(string.Format(inv, "Helper bones ($AssimpFbx$) with keys: {0}", helpers));
        sb.AppendLine(string.Format(inv, "Events: {0} · Markers: {1}", anim.Events.Count, anim.Markers.Count));
        if (nonFinite > 0) sb.AppendLine("WARNING: non-finite values: " + nonFinite);
        if (bigT > 0) sb.AppendLine("WARNING: very large tangents: " + bigT);
        if (empty > 0) sb.AppendLine("WARNING: channels without keys: " + empty);
        if (totalKeys == 0) sb.AppendLine("WARNING: the clip has no keys.");
        if (nonFinite == 0 && bigT == 0 && empty == 0 && totalKeys > 0) sb.AppendLine("OK: no problems found.");
        return sb.ToString();
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool BigTangent(Vector3 t) => MathF.Abs(t.X) > 1e4f || MathF.Abs(t.Y) > 1e4f || MathF.Abs(t.Z) > 1e4f;
}

/// <summary>Result of comparing an exported animation with the original clip.</summary>
public sealed class ExportVerifyResult
{
    public bool Ok { get; set; }
    public float MaxError { get; set; }
    public string WorstBone { get; set; } = "";
    public int Frames { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>Compares an exported animation (reloaded from the exported file) with the editor clip by sampling
/// the world position of every bone at several frames.</summary>
public static class AnimationExportVerifier
{
    public static ExportVerifyResult Compare(AnimationData original, ModelScene originalScene, AnimationData exported, ModelScene exportedScene, int samples = 10)
    {
        var result = new ExportVerifyResult();
        if (originalScene == null || exportedScene == null) { result.Message = "Scene missing"; return result; }
        var exportedByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < exportedScene.Nodes.Count; i++)
        {
            string name = exportedScene.Nodes[i].Name ?? "";
            if (name.Length > 0) exportedByName.TryAdd(name, i);
        }
        int frames = Math.Max(2, samples);
        double duration = Math.Max(original.Duration, exported.Duration);
        float maxError = 0f;
        string worst = "";
        for (int s = 0; s < frames; s++)
        {
            double t = duration * s / (frames - 1.0);
            var a = WorldPositions(originalScene, original, t);
            var b = WorldPositions(exportedScene, exported, t);
            for (int i = 0; i < a.Length && i < originalScene.Nodes.Count; i++)
            {
                string name = originalScene.Nodes[i].Name ?? "";
                if (name.Length == 0 || !exportedByName.TryGetValue(name, out int other)) continue;
                if (other >= b.Length) continue;
                float error = Vector3.Distance(a[i], b[other]);
                if (error > maxError) { maxError = error; worst = name; }
            }
        }
        result.Frames = frames;
        result.MaxError = maxError;
        result.WorstBone = worst;
        result.Ok = maxError <= MathF.Max(1e-3f, 0.01f * MathF.Max(1e-6f, 1f));
        result.Message = result.Ok ? "OK" : "Difference in " + worst;
        return result;
    }

    private static Vector3[] WorldPositions(ModelScene scene, AnimationData anim, double seconds)
    {
        int n = scene.Nodes.Count;
        var world = new Matrix4x4[n];
        var pos = new Vector3[n];
        double tick = seconds * (anim.TicksPerSecond > 1e-9 ? anim.TicksPerSecond : 1);
        var channels = new AnimationChannelData?[n];
        foreach (var ch in anim.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < n) channels[ch.NodeIndex] = ch;
        foreach (int i in AnimationRetargeter.TopologicalOrder(scene))
        {
            var node = scene.Nodes[i];
            Vector3 p = node.BasePosition;
            Quaternion r = node.BaseRotation;
            Vector3 sc = node.BaseScale;
            if (channels[i] is { } chan)
            {
                if (chan.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(chan.PositionKeys, tick);
                if (AnimationSampler.HasRotation(chan)) r = AnimationSampler.SampleRotation(chan, tick);
                if (chan.ScalingKeys.Length > 0) sc = AnimationSampler.SampleVector(chan.ScalingKeys, tick);
            }
            var local = Matrix4x4.CreateScale(sc) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
            int parent = node.Parent;
            world[i] = parent >= 0 && parent < n ? local * world[parent] : Matrix4x4.CreateScale(scene.RescaleFactor) * local;
            pos[i] = world[i].Translation;
        }
        return pos;
    }
}
