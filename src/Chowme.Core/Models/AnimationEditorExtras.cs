using System.Numerics;
using System.Text;

namespace Chowme.Core;

/// <summary>Easing shapes that can be applied to the selected curve keys.</summary>
public enum EasingPreset
{
    Smooth = 0,
    Bounce = 1,
    Elastic = 2
}

/// <summary>Commands of the Animation Editor that can be bound to a shortcut and pinned to the favorites bar.</summary>
public enum EditorCommand
{
    PlayPause = 0,
    FitTimeline,
    ToggleBoxSelect,
    Undo,
    Redo,
    DeleteKeys,
    CopyKeys,
    PasteKeys,
    AddKey,
    MirrorKeys,
    GizmoRotate,
    GizmoMove,
    GizmoScale
}

/// <summary>Default shortcut texts and labels of the configurable Animation Editor commands.</summary>
public static class EditorCommandDefaults
{
    public static readonly IReadOnlyDictionary<EditorCommand, string> Shortcuts = new Dictionary<EditorCommand, string>
    {
        [EditorCommand.PlayPause] = "Space",
        [EditorCommand.FitTimeline] = "T",
        [EditorCommand.ToggleBoxSelect] = "B",
        [EditorCommand.Undo] = "Ctrl+Z",
        [EditorCommand.Redo] = "Ctrl+Y",
        [EditorCommand.DeleteKeys] = "Delete",
        [EditorCommand.CopyKeys] = "Ctrl+C",
        [EditorCommand.PasteKeys] = "Ctrl+V",
        [EditorCommand.AddKey] = "K",
        [EditorCommand.MirrorKeys] = "M",
        [EditorCommand.GizmoRotate] = "E",
        [EditorCommand.GizmoMove] = "W",
        [EditorCommand.GizmoScale] = "R"
    };

    public static readonly IReadOnlyList<EditorCommand> Favorites = new[]
    {
        EditorCommand.PlayPause, EditorCommand.FitTimeline, EditorCommand.Undo, EditorCommand.Redo,
        EditorCommand.CopyKeys, EditorCommand.PasteKeys, EditorCommand.MirrorKeys, EditorCommand.ToggleBoxSelect
    };

    public static readonly IReadOnlyDictionary<EditorCommand, string> LocKeys = new Dictionary<EditorCommand, string>
    {
        [EditorCommand.PlayPause] = "yoink.editor.command.play",
        [EditorCommand.FitTimeline] = "yoink.editor.command.fit",
        [EditorCommand.ToggleBoxSelect] = "yoink.editor.command.box",
        [EditorCommand.Undo] = "yoink.editor.command.undo",
        [EditorCommand.Redo] = "yoink.editor.command.redo",
        [EditorCommand.DeleteKeys] = "yoink.editor.command.delete",
        [EditorCommand.CopyKeys] = "yoink.editor.command.copy",
        [EditorCommand.PasteKeys] = "yoink.editor.command.paste",
        [EditorCommand.AddKey] = "yoink.editor.command.addKey",
        [EditorCommand.MirrorKeys] = "yoink.editor.command.mirror",
        [EditorCommand.GizmoRotate] = "yoink.editor.command.rotate",
        [EditorCommand.GizmoMove] = "yoink.editor.command.move",
        [EditorCommand.GizmoScale] = "yoink.editor.command.scale"
    };
}

/// <summary>A run of frames where a foot is planted on the ground and slides horizontally.</summary>
public sealed class FootSlideInfo
{
    public int Node { get; set; }
    public string Name { get; set; } = "";
    public int StartFrame { get; set; }
    public int EndFrame { get; set; }
    public float MaxSlide { get; set; }
    public Vector3 PlantPoint { get; set; }
}

/// <summary>Result of the seamless loop and root motion validation.</summary>
public sealed class LoopValidationResult
{
    public bool Seamless { get; set; }
    public double MaxRotationDeg { get; set; }
    public double MaxPosition { get; set; }
    public double RootHorizontalDrift { get; set; }
    public double RootVerticalDrift { get; set; }
    public string Summary { get; set; } = "";
}

/// <summary>Stick figure segments built from world positions of a clip frame (animated clip thumbnails).</summary>
public static class ClipThumbnail
{
    public static IReadOnlyList<PoseThumbnails.Segment> Build(ModelScene? scene, IReadOnlyList<Vector3> world)
    {
        var result = new List<PoseThumbnails.Segment>();
        if (scene == null || world.Count < scene.Nodes.Count || scene.Nodes.Count == 0) return result;
        int n = scene.Nodes.Count;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            Vector3 w = world[i];
            if (!float.IsFinite(w.X) || !float.IsFinite(w.Y)) continue;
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
            int parent = scene.Nodes[i].Parent;
            if (parent < 0 || parent >= n) continue;
            Vector3 a = world[parent], b = world[i];
            if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y)) continue;
            result.Add(new PoseThumbnails.Segment(U(a.X), V(a.Y), U(b.X), V(b.Y)));
        }
        return result;
    }
}

/// <summary>A decoded mono peak waveform of a WAV file shown in the timeline.</summary>
public sealed class WavWaveform
{
    public double Duration { get; init; }
    public float[] Peaks { get; init; } = Array.Empty<float>();
}

/// <summary>Offline WAV reader used by the timeline audio track. Supports PCM 8/16/24/32 bit and 32 bit float.</summary>
public static class WavLoader
{
    public static WavWaveform? Load(string path, int buckets = 2000)
    {
        try
        {
            if (!File.Exists(path)) return null;
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 44 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF" || Encoding.ASCII.GetString(data, 8, 4) != "WAVE") return null;
            int channels = 0, sampleRate = 0, bits = 0, format = 1;
            int dataStart = -1, dataLength = 0;
            int pos = 12;
            while (pos + 8 <= data.Length)
            {
                string id = Encoding.ASCII.GetString(data, pos, 4);
                int size = BitConverter.ToInt32(data, pos + 4);
                int body = pos + 8;
                if (size < 0) break;
                if (id == "fmt " && body + 16 <= data.Length)
                {
                    format = BitConverter.ToInt16(data, body);
                    channels = BitConverter.ToInt16(data, body + 2);
                    sampleRate = BitConverter.ToInt32(data, body + 4);
                    bits = BitConverter.ToInt16(data, body + 14);
                    if (format == 0xFFFE && size >= 26 && body + 26 <= data.Length) format = BitConverter.ToInt16(data, body + 24);
                }
                else if (id == "data")
                {
                    dataStart = body;
                    dataLength = Math.Min(size, data.Length - body);
                    break;
                }
                pos = body + size + (size & 1);
            }
            if (dataStart < 0 || channels <= 0 || sampleRate <= 0 || bits <= 0) return null;
            int bytesPerSample = bits / 8;
            if (bytesPerSample <= 0 || (format != 1 && format != 3)) return null;
            int frameSize = bytesPerSample * channels;
            if (frameSize <= 0) return null;
            int frames = dataLength / frameSize;
            if (frames <= 0) return null;
            double duration = frames / (double)sampleRate;
            buckets = Math.Clamp(buckets, 16, 8000);
            var peaks = new float[buckets];
            double framesPerBucket = frames / (double)buckets;
            for (int b = 0; b < buckets; b++)
            {
                int f0 = (int)(b * framesPerBucket);
                int f1 = Math.Max(f0 + 1, (int)((b + 1) * framesPerBucket));
                if (f1 > frames) f1 = frames;
                float peak = 0f;
                for (int f = f0; f < f1; f++)
                {
                    int offset = dataStart + f * frameSize;
                    for (int c = 0; c < channels; c++)
                    {
                        int p = offset + c * bytesPerSample;
                        if (p + bytesPerSample > data.Length) break;
                        float value;
                        if (format == 3 && bits == 32) value = BitConverter.ToSingle(data, p);
                        else if (format == 1 && bits == 8) value = (data[p] - 128) / 128f;
                        else if (format == 1 && bits == 16) value = BitConverter.ToInt16(data, p) / 32768f;
                        else if (format == 1 && bits == 24)
                        {
                            int v = data[p] | (data[p + 1] << 8) | ((sbyte)data[p + 2] << 16);
                            value = v / 8388608f;
                        }
                        else if (format == 1 && bits == 32) value = BitConverter.ToInt32(data, p) / 2147483648f;
                        else continue;
                        float a = MathF.Abs(value);
                        if (a > peak) peak = a;
                    }
                }
                peaks[b] = Math.Clamp(peak, 0f, 1f);
            }
            return new WavWaveform { Duration = duration, Peaks = peaks };
        }
        catch (Exception)
        {
            return null;
        }
    }
}

public sealed partial class AnimationEditSession
{
    /// <summary>Extra frames where dragged keys snap (foot contacts, for example).</summary>
    public int[] ExtraSnapFrames { get; set; } = Array.Empty<int>();

    // ------------------------------------------------------------------ Curve copy / paste between channels

    private static bool IsCurveKind(AnimationPropertyKind kind) => kind != AnimationPropertyKind.Rotation || true;

    private List<AnimationKeyRef> AllRowKeyRefs(int nodeIndex, AnimationPropertyKind kind)
    {
        var list = new List<AnimationKeyRef>();
        var keys = GetCurveKeys(nodeIndex, kind);
        if (keys == null) return list;
        foreach (var key in keys)
        {
            int frame = FrameOfTime(key.Time);
            list.Add(new AnimationKeyRef(nodeIndex, kind, frame));
        }
        return list;
    }

    /// <summary>Copies the whole editable curve of one channel (all keys with tangents and weights) to the clipboard.</summary>
    public int CopyCurveChannel(int nodeIndex, AnimationPropertyKind kind)
    {
        var refs = AllRowKeyRefs(nodeIndex, kind).Distinct().ToList();
        _clipboard.Clear();
        if (refs.Count == 0) return 0;
        _clipboard.AddRange(BuildClipKeys(refs));
        return _clipboard.Count;
    }

    /// <summary>Pastes the copied curve into another channel at <paramref name="baseFrame"/>, keeping tangents and weights.</summary>
    public int PasteCurveChannel(int nodeIndex, AnimationPropertyKind kind, int baseFrame)
    {
        if (_clipboard.Count == 0) return 0;
        return PasteKeysToRow(nodeIndex, kind, baseFrame);
    }

    // ------------------------------------------------------------------ Easing templates

    /// <summary>Applies a smooth, bounce or elastic easing to every curve segment that starts at a selected key.
    /// Returns the number of segments shaped.</summary>
    public int ApplyEasingPreset(IReadOnlyCollection<AnimationKeyRef> selected, EasingPreset preset)
    {
        if (selected == null || selected.Count == 0) return 0;
        var selectedSet = new HashSet<AnimationKeyRef>(selected.Where(KeyExists));
        if (selectedSet.Count == 0) return 0;
        var channels = new List<(AnimationChannelData Channel, AnimationPropertyKind Kind, bool Euler)>();
        var seen = new HashSet<(int, AnimationPropertyKind)>();
        foreach (var keyRef in selectedSet)
        {
            if (!seen.Add((keyRef.NodeIndex, keyRef.Kind))) continue;
            var ch = FindChannel(keyRef.NodeIndex);
            if (ch == null) continue;
            if (keyRef.Kind == AnimationPropertyKind.Rotation)
            {
                if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0) channels.Add((ch, keyRef.Kind, true));
                else if (ch.RotationKeys.Length > 0) channels.Add((ch, keyRef.Kind, false));
            }
            else channels.Add((ch, keyRef.Kind, false));
        }
        if (channels.Count == 0) return 0;
        PushUndo(AnimationUndoKind.Tools);
        int shaped = 0;
        foreach (var (ch, kind, euler) in channels)
        {
            if (kind == AnimationPropertyKind.Rotation && !euler)
            {
                // Quaternion rotation has no tangents: resample the segment along slerp with eased timing.
                var qkeys = ch.RotationKeys.ToList();
                if (qkeys.Count < 2) continue;
                bool qchanged = false;
                var qresult = new List<QuaternionKeyData>(qkeys.Count);
                for (int i = 0; i < qkeys.Count; i++)
                {
                    var a = qkeys[i];
                    int frame = FrameOfTime(a.Time);
                    bool firstSelected = selectedSet.Contains(new AnimationKeyRef(ch.NodeIndex, kind, frame));
                    if (!firstSelected || i + 1 >= qkeys.Count)
                    {
                        qresult.Add(a);
                        continue;
                    }
                    var b = qkeys[i + 1];
                    int nextFrame = FrameOfTime(b.Time);
                    int frames = nextFrame - frame;
                    // A one-frame segment has no room for easing keys; leave it untouched.
                    if (frames < 2)
                    {
                        qresult.Add(a);
                        continue;
                    }
                    qresult.Add(new QuaternionKeyData
                    {
                        Time = a.Time,
                        Value = Quaternion.Normalize(a.Value),
                        Interpolation = KeyInterpolation.Linear
                    });
                    for (int f = frame + 1; f < nextFrame; f++)
                    {
                        float t = (f - frame) / (float)frames;
                        float e = Ease(preset, t);
                        qresult.Add(new QuaternionKeyData
                        {
                            Time = TickOfFrame(f),
                            Value = Quaternion.Normalize(Quaternion.Slerp(a.Value, b.Value, e)),
                            Interpolation = KeyInterpolation.Linear
                        });
                    }
                    qchanged = true;
                    shaped++;
                }
                if (qchanged) ch.RotationKeys = qresult.ToArray();
                continue;
            }
            var keys = kind switch
            {
                AnimationPropertyKind.Position => ch.PositionKeys.ToList(),
                AnimationPropertyKind.Scale => ch.ScalingKeys.ToList(),
                _ => ch.EulerKeys.ToList()
            };
            if (keys.Count < 2) continue;
            bool vchanged = false;
            var result = new List<VectorKeyData>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                var a = keys[i];
                int frame = FrameOfTime(a.Time);
                bool firstSelected = selectedSet.Contains(new AnimationKeyRef(ch.NodeIndex, kind, frame));
                if (!firstSelected || i + 1 >= keys.Count)
                {
                    result.Add(keys[i]);
                    continue;
                }
                var b = keys[i + 1];
                if (preset == EasingPreset.Smooth)
                {
                    a.Interpolation = KeyInterpolation.Cubic;
                    a.AutoTangent = false;
                    a.WeightedTangent = false;
                    a.OutTangent = Vector3.Zero;
                    a.OutWeight = 1f;
                    // Flat incoming tangent too, so Auto keys do not override the smooth S shape.
                    b.AutoTangent = false;
                    b.WeightedTangent = false;
                    b.InTangent = Vector3.Zero;
                    b.InWeight = 1f;
                    result.Add(a);
                    vchanged = true;
                    shaped++;
                    continue;
                }
                int nextFrame = FrameOfTime(b.Time);
                int frames = nextFrame - frame;
                // A one-frame segment has no room for easing keys; leave it untouched.
                if (frames < 2)
                {
                    result.Add(a);
                    continue;
                }
                a.Interpolation = KeyInterpolation.Linear;
                a.AutoTangent = false;
                a.WeightedTangent = false;
                a.InTangent = Vector3.Zero;
                a.OutTangent = Vector3.Zero;
                result.Add(a);
                for (int f = frame + 1; f < nextFrame; f++)
                {
                    float t = (f - frame) / (float)frames;
                    float e = Ease(preset, t);
                    result.Add(new VectorKeyData
                    {
                        Time = TickOfFrame(f),
                        Value = Vector3.Lerp(a.Value, b.Value, e),
                        Interpolation = KeyInterpolation.Linear
                    });
                }
                vchanged = true;
                shaped++;
            }
            if (!vchanged) continue;
            switch (kind)
            {
                case AnimationPropertyKind.Position:
                    ch.PositionKeys = result.ToArray();
                    break;
                case AnimationPropertyKind.Scale:
                    ch.ScalingKeys = result.ToArray();
                    break;
                default:
                    ch.EulerKeys = result.ToArray();
                    break;
            }
        }
        if (shaped > 0) AfterEdit();
        else if (_undo.Count > 0) _undo.Pop();
        return shaped;
    }

    private static float Ease(EasingPreset preset, double t)
    {
        float x = (float)Math.Clamp(t, 0, 1);
        if (preset == EasingPreset.Smooth) return x * x * (3f - 2f * x);
        if (preset == EasingPreset.Bounce)
        {
            // Bounce out: reaches the end, bounces with decreasing height and settles at 1.
            const float n = 7.5625f, d = 2.75f;
            if (x < 1f / d) return n * x * x;
            if (x < 2f / d) { float v = x - 1.5f / d; return n * v * v + 0.75f; }
            if (x < 2.5f / d) { float v = x - 2.25f / d; return n * v * v + 0.9375f; }
            { float v = x - 2.625f / d; return n * v * v + 0.984375f; }
        }
        // Elastic out: damped oscillation that ends at 1.
        if (x <= 0f) return 0f;
        if (x >= 1f) return 1f;
        float g(float u) => 1f - MathF.Exp(-7f * u) * MathF.Cos(5.5f * MathF.PI * u);
        float g0 = 1f - 1f;
        float g1 = g(1f);
        return (g(x) - g0) / MathF.Max(1e-5f, g1 - g0);
    }

    // ------------------------------------------------------------------ Automatic clip transition

    /// <summary>Creates a new clip that plays <paramref name="fromIndex"/> then <paramref name="toIndex"/> with a
    /// crossfade of <paramref name="fadeFrames"/> frames and selects it. Returns the new clip index or -1.</summary>
    public int AddTransitionClip(int fromIndex, int toIndex, int fadeFrames, string name)
    {
        if (_clips.Count < 2 || fromIndex < 0 || toIndex < 0 || fromIndex >= _clips.Count || toIndex >= _clips.Count) return -1;
        if (fromIndex == toIndex) return -1;
        var a = _clips[fromIndex];
        var b = _clips[toIndex];
        double fadeSeconds = Math.Clamp(fadeFrames, 0, 100000) / Math.Max(1.0, Fps);
        var joined = AnimationComposer.JoinWithCrossfade(_scene, a, b, fadeSeconds, name, Fps);
        if (joined == null) return -1;
        joined.Name = string.IsNullOrWhiteSpace(name) ? a.Name + " → " + b.Name : name;
        joined.Fps = Fps;
        joined.Loop = false;
        _clips.Add(joined);
        HasChanges = true;
        SelectClip(_clips.Count - 1);
        return _clips.Count - 1;
    }

    // ------------------------------------------------------------------ Clip import at a timeline frame

    /// <summary>Pastes every key of another clip into the active clip so the source frame 0 lands on
    /// <paramref name="baseFrame"/>. Selects the pasted keys and returns how many were written.</summary>
    public int ImportClipAtFrame(int sourceClipIndex, int baseFrame)
    {
        if (sourceClipIndex < 0 || sourceClipIndex >= _clips.Count) return 0;
        var source = _clips[sourceClipIndex];
        if (ReferenceEquals(source, _animation)) return 0;
        var clips = new List<ClipKey>();
        var sourceTps = source.TicksPerSecond > 1e-9 ? source.TicksPerSecond : Fps;
        foreach (var ch in source.Channels)
        {
            if (ch.NodeIndex < 0) continue;
            foreach (var key in ch.PositionKeys)
                clips.Add(new ClipKey { NodeIndex = ch.NodeIndex, Kind = AnimationPropertyKind.Position, RelativeFrame = (int)Math.Round(key.Time * Fps / sourceTps), Vector = key.Value, Interpolation = key.Interpolation, InTangent = key.InTangent, OutTangent = key.OutTangent, InWeight = key.InWeight, OutWeight = key.OutWeight });
            foreach (var key in ch.ScalingKeys)
                clips.Add(new ClipKey { NodeIndex = ch.NodeIndex, Kind = AnimationPropertyKind.Scale, RelativeFrame = (int)Math.Round(key.Time * Fps / sourceTps), Vector = key.Value, Interpolation = key.Interpolation, InTangent = key.InTangent, OutTangent = key.OutTangent, InWeight = key.InWeight, OutWeight = key.OutWeight });
            if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
            {
                foreach (var key in ch.EulerKeys)
                    clips.Add(new ClipKey { NodeIndex = ch.NodeIndex, Kind = AnimationPropertyKind.Rotation, RelativeFrame = (int)Math.Round(key.Time * Fps / sourceTps), IsQuaternion = false, Vector = key.Value, Interpolation = key.Interpolation, InTangent = key.InTangent, OutTangent = key.OutTangent, InWeight = key.InWeight, OutWeight = key.OutWeight });
            }
            else
            {
                foreach (var key in ch.RotationKeys)
                    clips.Add(new ClipKey { NodeIndex = ch.NodeIndex, Kind = AnimationPropertyKind.Rotation, RelativeFrame = (int)Math.Round(key.Time * Fps / sourceTps), IsQuaternion = true, Rotation = key.Value, Interpolation = key.Interpolation });
            }
        }
        if (clips.Count == 0) return 0;
        PushUndo(AnimationUndoKind.Paste);
        int count = 0;
        foreach (var clip in clips)
        {
            int targetFrame = baseFrame + clip.RelativeFrame;
            if (targetFrame < 0 || targetFrame > LastFrame) continue;
            var ch = FindChannel(clip.NodeIndex);
            if (ch == null)
            {
                ch = new AnimationChannelData { NodeIndex = clip.NodeIndex };
                _animation.Channels.Add(ch);
            }
            if (clip.Kind == AnimationPropertyKind.Rotation)
            {
                bool targetEuler = ch.RotationMode == RotationMode.Euler;
                if (targetEuler != !clip.IsQuaternion) ConvertClipRotation(clip, targetEuler);
            }
            count += InsertClipKeys(new List<ClipKey> { clip }, baseFrame).Count;
        }
        if (count == 0)
        {
            if (_undo.Count > 0) _undo.Pop();
            return 0;
        }
        AfterEdit();
        return count;
    }

    // ------------------------------------------------------------------ Feet: contacts and sliding

    private List<int> FindFootBones()
    {
        var feet = new List<int>();
        if (_scene == null) return feet;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (_scene.Nodes[i].Children.Count > 0) continue;
            string name = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            if (name.Contains("foot") || name.Contains("toe") || name.Contains("ankle") || name.Contains("pie") || name.Contains("足"))
                feet.Add(i);
        }
        if (feet.Count == 0)
        {
            for (int i = 0; i < _scene.Nodes.Count; i++)
                if (_scene.Nodes[i].Children.Count == 0 && _scene.Nodes[i].Parent >= 0) feet.Add(i);
            feet = feet.OrderByDescending(i => _restFootHeight(i)).Take(2).ToList();
        }
        return feet;
    }

    private float _restFootHeight(int node)
    {
        if (_scene == null || node < 0 || node >= _scene.Nodes.Count) return 0f;
        return _scene.Nodes[node].BasePosition.Y;
    }

    private Vector3[] SampleAllWorldPositions(int frame, out Vector3[] positions)
    {
        int n = _scene?.Nodes.Count ?? 0;
        positions = new Vector3[n];
        int f = Math.Clamp(frame, 0, LastFrame);
        TryGetWorldPositionsAtFrame(f, positions);
        return positions;
    }

    /// <summary>Frames where a foot bone is on or below ground level plus the tolerance.</summary>
    public int[] FootContactFrames(float groundY, float heightTolerance = 0.06f)
    {
        if (_scene == null || _scene.Nodes.Count == 0) return Array.Empty<int>();
        var feet = FindFootBones();
        if (feet.Count == 0) return Array.Empty<int>();
        var frames = new SortedSet<int>();
        var positions = new Vector3[_scene.Nodes.Count];
        for (int f = 0; f <= LastFrame; f++)
        {
            if (!TryGetWorldPositionsAtFrame(f, positions)) continue;
            foreach (int foot in feet)
            {
                if (foot < 0 || foot >= positions.Length) continue;
                if (positions[foot].Y <= groundY + heightTolerance) { frames.Add(f); break; }
            }
        }
        return frames.ToArray();
    }

    /// <summary>Finds runs of frames where a foot is planted but moves sideways more than <paramref name="slideThreshold"/>.</summary>
    public IReadOnlyList<FootSlideInfo> DetectFootSliding(float groundY, float heightTolerance = 0.06f, float slideThreshold = 0.02f)
    {
        var result = new List<FootSlideInfo>();
        if (_scene == null || _scene.Nodes.Count == 0) return result;
        var feet = FindFootBones();
        if (feet.Count == 0) return result;
        var positions = new Vector3[_scene.Nodes.Count];
        foreach (int foot in feet)
        {
            int runStart = -1;
            var run = new List<Vector3>();
            void Flush(int endFrame)
            {
                if (runStart < 0 || run.Count < 2) { runStart = -1; run.Clear(); return; }
                Vector3 origin = run[0];
                float maxSlide = 0f;
                for (int i = 0; i < run.Count; i++)
                {
                    float dx = run[i].X - origin.X, dz = run[i].Z - origin.Z;
                    float d = MathF.Sqrt(dx * dx + dz * dz);
                    if (d > maxSlide) maxSlide = d;
                }
                if (maxSlide > slideThreshold)
                {
                    Vector3 center = Vector3.Zero;
                    foreach (var p in run) center += p;
                    center /= run.Count;
                    result.Add(new FootSlideInfo
                    {
                        Node = foot,
                        Name = _scene.Nodes[foot].Name ?? $"#{foot}",
                        StartFrame = runStart,
                        EndFrame = endFrame,
                        MaxSlide = maxSlide,
                        PlantPoint = new Vector3(center.X, origin.Y, center.Z)
                    });
                }
                runStart = -1;
                run.Clear();
            }
            for (int f = 0; f <= LastFrame; f++)
            {
                bool planted = false;
                Vector3 p = default;
                if (TryGetWorldPositionsAtFrame(f, positions) && foot < positions.Length)
                {
                    p = positions[foot];
                    planted = p.Y <= groundY + heightTolerance;
                }
                if (planted)
                {
                    if (runStart < 0) runStart = f;
                    run.Add(p);
                }
                else Flush(f - 1);
            }
            Flush(LastFrame);
        }
        return result;
    }

    /// <summary>Corrects foot sliding: on every planted run that slides, solves IK to keep the foot over one
    /// contact point and keys the result. Returns the number of corrected frames.</summary>
    public int CorrectFootSliding(float groundY, float heightTolerance = 0.06f, float slideThreshold = 0.02f)
    {
        if (_scene == null || !_hasPose) return 0;
        var slides = DetectFootSliding(groundY, heightTolerance, slideThreshold);
        if (slides.Count == 0) return 0;
        int oldFrame = CurrentFrame;
        var oldAuto = AutoKey;
        bool oldRange = PlaybackRangeEnabled;
        if (oldRange) PlaybackRangeEnabled = false;
        if (oldAuto == AutoKeyMode.Off) AutoKey = AutoKeyMode.Generate;
        BeginEditGroup();
        int fixedFrames = 0;
        try
        {
            foreach (var slide in slides)
            {
                for (int f = slide.StartFrame; f <= slide.EndFrame; f++)
                {
                    SetCurrentFrame(f);
                    if (!TryGetWorkingWorldPosition(slide.Node, out var current)) continue;
                    Vector3 target = new(slide.PlantPoint.X, current.Y, slide.PlantPoint.Z);
                    if (SolveIk(slide.Node, target)) fixedFrames++;
                }
            }
        }
        finally
        {
            EndEditGroup();
            AutoKey = oldAuto;
            if (oldRange) PlaybackRangeEnabled = true;
            SetCurrentFrame(oldFrame);
        }
        return fixedFrames;
    }

    // ------------------------------------------------------------------ Export of the active clip or selection

    /// <summary>Returns a copy of the active clip for export. With <paramref name="selectionOnly"/> and a key
    /// selection, only the keys of the selected channels and frames stay in the copy.</summary>
    public AnimationData BuildExportClip(bool selectionOnly)
    {
        var result = AnimationCloner.Clone(_animation);
        if (!selectionOnly || _selection.Count == 0) return result;
        var selected = new HashSet<AnimationKeyRef>(_selection);
        foreach (var ch in result.Channels)
        {
            int node = ch.NodeIndex;
            bool Keep(AnimationPropertyKind kind, double time)
            {
                int frame = FrameOfTime(time);
                return selected.Contains(new AnimationKeyRef(node, kind, frame));
            }
            if (ch.PositionKeys.Length > 0)
                ch.PositionKeys = ch.PositionKeys.Where(k => Keep(AnimationPropertyKind.Position, k.Time)).ToArray();
            if (ch.ScalingKeys.Length > 0)
                ch.ScalingKeys = ch.ScalingKeys.Where(k => Keep(AnimationPropertyKind.Scale, k.Time)).ToArray();
            if (ch.EulerKeys.Length > 0)
                ch.EulerKeys = ch.EulerKeys.Where(k => Keep(AnimationPropertyKind.Rotation, k.Time)).ToArray();
            if (ch.RotationKeys.Length > 0)
                ch.RotationKeys = ch.RotationKeys.Where(k => Keep(AnimationPropertyKind.Rotation, k.Time)).ToArray();
            if (ch.ProgressionKeys.Length > 0)
                ch.ProgressionKeys = ch.ProgressionKeys.Where(k => Keep(AnimationPropertyKind.Rotation, k.Time)).ToArray();
        }
        result.Name = _animation.Name + " (selection)";
        result.Layers.Clear();
        return result;
    }

    // ------------------------------------------------------------------ Loop and root motion validation

    /// <summary>Checks that the first and last poses match and measures the horizontal drift of the root bone
    /// (first node, or <paramref name="rootNode"/>).</summary>
    public LoopValidationResult ValidateLoop(int rootNode = -1)
    {
        var result = new LoopValidationResult();
        if (_scene == null || _scene.Nodes.Count == 0 || _animation.Duration <= 1e-6)
        {
            result.Summary = "no data";
            return result;
        }
        var loop = LoopCloser.Check(_animation);
        if (loop != null)
        {
            result.MaxRotationDeg = loop.MaxRotationDeg;
            result.MaxPosition = loop.MaxPosition;
        }
        int root = rootNode >= 0 && rootNode < _scene.Nodes.Count ? rootNode : 0;
        var start = new Vector3[_scene.Nodes.Count];
        var end = new Vector3[_scene.Nodes.Count];
        if (AnimationStudio.TryGetWorldPositions(_scene, _animation, 0, start) &&
            AnimationStudio.TryGetWorldPositions(_scene, _animation, _animation.Duration, end) &&
            root >= 0 && root < start.Length)
        {
            Vector3 d = end[root] - start[root];
            result.RootHorizontalDrift = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            result.RootVerticalDrift = Math.Abs(d.Y);
        }
        bool poseCloses = loop?.Closes ?? false;
        result.Seamless = poseCloses && result.RootHorizontalDrift <= 0.02 && result.RootVerticalDrift <= 0.02;
        result.Summary = $"rot {result.MaxRotationDeg:0.##}°, pos {result.MaxPosition:0.###}, root XZ {result.RootHorizontalDrift:0.###}, Y {result.RootVerticalDrift:0.###}";
        return result;
    }
}
