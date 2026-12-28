using System.Numerics;

namespace Chowme.Core;

/// <summary>Animated property of one bone shown as one row of the Animation Editor.</summary>
public enum AnimationPropertyKind
{
    Position = 0,
    Rotation = 1,
    Scale = 2
}

/// <summary>Identifies one key in the Animation Editor: bone, property and frame.</summary>
public readonly record struct AnimationKeyRef(int NodeIndex, AnimationPropertyKind Kind, int Frame);

/// <summary>One row of the Animation Editor property list and its key frames.</summary>
public sealed class AnimationPropertyRow
{
    public int NodeIndex { get; init; }
    public string NodeName { get; init; } = "";
    public AnimationPropertyKind Kind { get; init; }
    public int[] Frames { get; init; } = Array.Empty<int>();
}

/// <summary>
/// Edits the keys of one animation for the Animation Editor window: property rows, frame cursor, key selection and
/// key edits (add, delete, move, copy, paste) with undo and redo. The session works on a deep copy of the animation;
/// read <see cref="Animation"/> to get the edited result.
/// </summary>
public sealed class AnimationEditSession
{
    private sealed class ClipKey
    {
        public int NodeIndex;
        public AnimationPropertyKind Kind;
        public int RelativeFrame;
        public bool IsQuaternion;
        public Vector3 Vector;
        public Quaternion Rotation;
        public KeyInterpolation Interpolation;
        public Vector3 InTangent;
        public Vector3 OutTangent;
        public float InWeight = 1f;
        public float OutWeight = 1f;
    }

    private readonly ModelScene? _scene;
    private AnimationData _animation;
    private readonly double _tps;
    private readonly Stack<AnimationData> _undo = new();
    private readonly Stack<AnimationData> _redo = new();
    private readonly List<AnimationKeyRef> _selection = new();
    private readonly List<ClipKey> _clipboard = new();
    private Vector3[] _refPos = Array.Empty<Vector3>(), _refScale = Array.Empty<Vector3>();
    private Quaternion[] _refRot = Array.Empty<Quaternion>();
    private Vector3[] _workPos = Array.Empty<Vector3>(), _workScale = Array.Empty<Vector3>();
    private Quaternion[] _workRot = Array.Empty<Quaternion>();
    private bool _hasPose;
    private readonly bool[] _posLocks = new bool[3];
    private readonly bool[] _rotLocks = new bool[3];
    private readonly bool[] _scaleLocks = new bool[3];
    private readonly Dictionary<int, Vector3> _ikPins = new();
    private int _ikChainLength = 2;
    private float _ikBlend = 1f;

    /// <summary>Auto-key mode for pose edits.</summary>
    public AutoKeyMode AutoKey { get; set; } = AutoKeyMode.Generate;

    /// <summary>Frames per second used by the editor grid and frame numbers.</summary>
    public double Fps { get; private set; }
    /// <summary>Animation ticks per second (time unit of the keys).</summary>
    public double TicksPerSecond => _tps;
    /// <summary>Last frame of the clip (inclusive).</summary>
    public int LastFrame { get; private set; }
    /// <summary>Frame of the timeline cursor.</summary>
    public int CurrentFrame { get; private set; }
    public bool HasChanges { get; private set; }
    public AnimationData Animation => _animation;
    public IReadOnlyList<AnimationKeyRef> SelectedKeys => _selection;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool CanPaste => _clipboard.Count > 0;

    public AnimationEditSession(ModelScene? scene, AnimationData animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        _scene = scene;
        _animation = AnimationCloner.Clone(animation);
        Fps = ResolveFps(animation);
        _tps = animation.TicksPerSecond > 1e-9 ? animation.TicksPerSecond : Fps;
        LastFrame = Math.Max(1, (int)Math.Ceiling(_animation.Duration * Fps - 1e-6));
        ResetPose();
    }

    private static double ResolveFps(AnimationData animation)
    {
        double fps = animation.Fps > 0 ? animation.Fps : animation.TicksPerSecond >= 1 ? Math.Round(animation.TicksPerSecond) : 30;
        return double.IsFinite(fps) && fps > 0 ? Math.Clamp(Math.Round(fps), 1, 240) : 30;
    }

    /// <summary>Loop flag of the clip, used by the Animation Editor preview.</summary>
    public bool Loop
    {
        get => _animation.Loop;
        set
        {
            if (_animation.Loop == value) return;
            PushUndo();
            _animation.Loop = value;
            HasChanges = true;
        }
    }

    /// <summary>Changes the frame rate of the clip, keeping the current time position and the key times (in seconds).</summary>
    public void SetClipFps(double fps)
    {
        if (!double.IsFinite(fps)) return;
        fps = Math.Clamp(Math.Round(fps), 1, 240);
        if (Math.Abs(fps - Fps) < 1e-9) return;
        double seconds = TickOfFrame(CurrentFrame) / _tps;
        PushUndo();
        _animation.Fps = fps;
        Fps = fps;
        LastFrame = Math.Max(1, (int)Math.Ceiling(_animation.Duration * Fps - 1e-6));
        CurrentFrame = Math.Clamp((int)Math.Round(seconds * Fps), 0, LastFrame);
        _selection.Clear();
        HasChanges = true;
        ResetPose();
    }

    /// <summary>Reloads the clip timing (FPS and last frame) after undo or redo restored another animation state.</summary>
    private void SyncClipTiming()
    {
        Fps = ResolveFps(_animation);
        LastFrame = Math.Max(1, (int)Math.Ceiling(_animation.Duration * Fps - 1e-6));
        CurrentFrame = Math.Clamp(CurrentFrame, 0, LastFrame);
    }

    public void SetCurrentFrame(int frame)
    {
        int clamped = Math.Clamp(frame, 0, LastFrame);
        if (clamped == CurrentFrame) return;
        CurrentFrame = clamped;
        ResetPose();
    }

    /// <summary>Frame number of a key time in animation ticks.</summary>
    public int FrameOfTime(double timeTicks) => (int)Math.Round(timeTicks * Fps / _tps);

    /// <summary>Animation tick time of a frame position (also valid for fractional frames).</summary>
    public double TickAtFrame(double frame) => frame * _tps / Fps;

    private double TickOfFrame(int frame) => TickAtFrame(frame);

    /// <summary>Returns one row per animated property, in channel order and Position, Rotation, Scale order.</summary>
    public IReadOnlyList<AnimationPropertyRow> Rows()
    {
        var rows = new List<AnimationPropertyRow>();
        foreach (var ch in _animation.Channels)
        {
            if (ch.NodeIndex < 0) continue;
            string name = _scene != null && ch.NodeIndex < _scene.Nodes.Count ? _scene.Nodes[ch.NodeIndex].Name : $"Bone {ch.NodeIndex}";
            if (ch.PositionKeys.Length > 0)
            {
                rows.Add(new AnimationPropertyRow
                {
                    NodeIndex = ch.NodeIndex,
                    NodeName = name,
                    Kind = AnimationPropertyKind.Position,
                    Frames = FramesOf(ch.PositionKeys)
                });
            }
            if (AnimationSampler.HasRotation(ch))
            {
                rows.Add(new AnimationPropertyRow
                {
                    NodeIndex = ch.NodeIndex,
                    NodeName = name,
                    Kind = AnimationPropertyKind.Rotation,
                    Frames = ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                        ? FramesOf(ch.EulerKeys)
                        : FramesOfTimes(ch.RotationKeys)
                });
            }
            if (ch.ScalingKeys.Length > 0)
            {
                rows.Add(new AnimationPropertyRow
                {
                    NodeIndex = ch.NodeIndex,
                    NodeName = name,
                    Kind = AnimationPropertyKind.Scale,
                    Frames = FramesOf(ch.ScalingKeys)
                });
            }
        }
        return rows;
    }

    // ------------------------------------------------------------------ Selection

    public bool KeyExists(AnimationKeyRef key)
    {
        var ch = FindChannel(key.NodeIndex);
        if (ch == null) return false;
        return key.Kind switch
        {
            AnimationPropertyKind.Position => HasVectorFrame(ch.PositionKeys, key.Frame),
            AnimationPropertyKind.Scale => HasVectorFrame(ch.ScalingKeys, key.Frame),
            AnimationPropertyKind.Rotation => ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                ? HasVectorFrame(ch.EulerKeys, key.Frame)
                : HasQuaternionFrame(ch.RotationKeys, key.Frame),
            _ => false
        };
    }

    public void ClearSelection() => _selection.Clear();

    /// <summary>Selects one key. With toggle it adds or removes the key; without toggle it replaces the selection,
    /// but keeps a multi-key group when the key is already part of it so the group can be dragged.</summary>
    public void SelectKey(AnimationKeyRef key, bool toggle)
    {
        if (!KeyExists(key)) return;
        int index = _selection.IndexOf(key);
        if (toggle)
        {
            if (index >= 0) _selection.RemoveAt(index);
            else _selection.Add(key);
            return;
        }
        if (index >= 0 && _selection.Count > 1) return;
        _selection.Clear();
        _selection.Add(key);
    }

    // ------------------------------------------------------------------ Edits

    /// <summary>Adds a key at the given frame with the value sampled from the current curve.</summary>
    public bool AddKey(int nodeIndex, AnimationPropertyKind kind, int frame)
    {
        if (frame < 0 || frame > LastFrame) return false;
        var ch = FindChannel(nodeIndex);
        if (ch == null) return false;
        switch (kind)
        {
            case AnimationPropertyKind.Position:
            {
                if (ch.PositionKeys.Length == 0 || HasVectorFrame(ch.PositionKeys, frame)) return false;
                double tick = TickOfFrame(frame);
                Vector3 value = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                var key = MakeVectorKey(ch.PositionKeys, tick, value, t => AnimationSampler.SampleVector(ch.PositionKeys, t));
                PushUndo();
                ch.PositionKeys = InsertSorted(ch.PositionKeys, key);
                break;
            }
            case AnimationPropertyKind.Scale:
            {
                if (ch.ScalingKeys.Length == 0 || HasVectorFrame(ch.ScalingKeys, frame)) return false;
                double tick = TickOfFrame(frame);
                Vector3 value = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
                var key = MakeVectorKey(ch.ScalingKeys, tick, value, t => AnimationSampler.SampleVector(ch.ScalingKeys, t));
                PushUndo();
                ch.ScalingKeys = InsertSorted(ch.ScalingKeys, key);
                break;
            }
            case AnimationPropertyKind.Rotation:
            {
                if (!AnimationSampler.HasRotation(ch)) return false;
                double tick = TickOfFrame(frame);
                if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                {
                    if (HasVectorFrame(ch.EulerKeys, frame)) return false;
                    Vector3 value = AnimationSampler.SampleVector(ch.EulerKeys, tick);
                    var key = MakeVectorKey(ch.EulerKeys, tick, value, t => AnimationSampler.SampleVector(ch.EulerKeys, t));
                    PushUndo();
                    ch.EulerKeys = InsertSorted(ch.EulerKeys, key);
                }
                else
                {
                    if (HasQuaternionFrame(ch.RotationKeys, frame)) return false;
                    Quaternion value = AnimationSampler.SampleRotation(ch, tick);
                    PushUndo();
                    ch.RotationKeys = InsertSorted(ch.RotationKeys, new QuaternionKeyData { Time = tick, Value = value });
                    if (ch.RotationMode == RotationMode.ProgressiveQuaternion && ch.ProgressionKeys.Length > 0 &&
                        !HasScalarFrame(ch.ProgressionKeys, frame))
                    {
                        float progression = AnimationSampler.SampleProgression(ch.ProgressionKeys, tick);
                        ch.ProgressionKeys = InsertSorted(ch.ProgressionKeys, new ScalarKeyData { Time = tick, Value = progression });
                    }
                }
                break;
            }
            default:
                return false;
        }
        AfterEdit();
        return true;
    }

    /// <summary>Deletes the selected keys and returns how many keys were removed.</summary>
    public int DeleteSelectedKeys()
    {
        if (_selection.Count == 0) return 0;
        if (!_selection.Any(KeyExists)) return 0;
        PushUndo();
        int removed = 0;
        foreach (var group in _selection.GroupBy(k => (k.NodeIndex, k.Kind)))
        {
            var ch = FindChannel(group.Key.NodeIndex);
            if (ch == null) continue;
            var frames = group.Select(k => k.Frame).ToHashSet();
            switch (group.Key.Kind)
            {
                case AnimationPropertyKind.Position:
                {
                    var result = RemoveVectorFrames(ch.PositionKeys, frames);
                    ch.PositionKeys = result.Keys;
                    removed += result.Removed;
                    break;
                }
                case AnimationPropertyKind.Scale:
                {
                    var result = RemoveVectorFrames(ch.ScalingKeys, frames);
                    ch.ScalingKeys = result.Keys;
                    removed += result.Removed;
                    break;
                }
                case AnimationPropertyKind.Rotation:
                {
                    if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                    {
                        var result = RemoveVectorFrames(ch.EulerKeys, frames);
                        ch.EulerKeys = result.Keys;
                        removed += result.Removed;
                    }
                    else
                    {
                        var result = RemoveQuaternionFrames(ch.RotationKeys, frames);
                        ch.RotationKeys = result.Keys;
                        removed += result.Removed;
                        if (ch.ProgressionKeys.Length > 0)
                            ch.ProgressionKeys = RemoveScalarFrames(ch.ProgressionKeys, frames).Keys;
                    }
                    break;
                }
            }
        }
        _selection.Clear();
        AfterEdit();
        return removed;
    }

    /// <summary>Moves the selected keys by a frame delta. The delta is clamped so keys stay inside the clip;
    /// returns the delta that was applied (0 when nothing moved).</summary>
    public int MoveSelectedKeys(int deltaFrames)
    {
        if (_selection.Count == 0 || deltaFrames == 0) return 0;
        var existing = _selection.Where(KeyExists).ToList();
        if (existing.Count == 0)
        {
            _selection.Clear();
            return 0;
        }
        int min = existing.Min(k => k.Frame);
        int max = existing.Max(k => k.Frame);
        int delta = deltaFrames;
        if (min + delta < 0) delta = -min;
        if (max + delta > LastFrame) delta = LastFrame - max;
        if (delta == 0) return 0;
        PushUndo();
        foreach (var group in existing.GroupBy(k => (k.NodeIndex, k.Kind)))
        {
            var ch = FindChannel(group.Key.NodeIndex);
            if (ch == null) continue;
            var frames = group.Select(k => k.Frame).ToHashSet();
            switch (group.Key.Kind)
            {
                case AnimationPropertyKind.Position:
                    ch.PositionKeys = MoveVectorFrames(ch.PositionKeys, frames, delta);
                    break;
                case AnimationPropertyKind.Scale:
                    ch.ScalingKeys = MoveVectorFrames(ch.ScalingKeys, frames, delta);
                    break;
                case AnimationPropertyKind.Rotation:
                    if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                    {
                        ch.EulerKeys = MoveVectorFrames(ch.EulerKeys, frames, delta);
                    }
                    else
                    {
                        ch.RotationKeys = MoveQuaternionFrames(ch.RotationKeys, frames, delta);
                        if (ch.ProgressionKeys.Length > 0)
                            ch.ProgressionKeys = MoveScalarFrames(ch.ProgressionKeys, frames, delta);
                    }
                    break;
            }
        }
        var updated = existing.Select(k => k with { Frame = k.Frame + delta }).ToList();
        _selection.Clear();
        _selection.AddRange(updated);
        AfterEdit();
        return delta;
    }

    /// <summary>Copies the selected keys to the clipboard with times relative to the first selected frame.</summary>
    public int CopySelectedKeys()
    {
        var existing = _selection.Where(KeyExists).ToList();
        _clipboard.Clear();
        if (existing.Count == 0) return 0;
        int min = existing.Min(k => k.Frame);
        foreach (var keyRef in existing)
        {
            var ch = FindChannel(keyRef.NodeIndex);
            if (ch == null) continue;
            switch (keyRef.Kind)
            {
                case AnimationPropertyKind.Position:
                {
                    var key = FindVectorKeyAtFrame(ch.PositionKeys, keyRef.Frame);
                    if (key != null) _clipboard.Add(ClipFromVector(keyRef, key, min));
                    break;
                }
                case AnimationPropertyKind.Scale:
                {
                    var key = FindVectorKeyAtFrame(ch.ScalingKeys, keyRef.Frame);
                    if (key != null) _clipboard.Add(ClipFromVector(keyRef, key, min));
                    break;
                }
                case AnimationPropertyKind.Rotation:
                    if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                    {
                        var key = FindVectorKeyAtFrame(ch.EulerKeys, keyRef.Frame);
                        if (key != null) _clipboard.Add(ClipFromVector(keyRef, key, min));
                    }
                    else
                    {
                        var key = FindQuaternionKeyAtFrame(ch.RotationKeys, keyRef.Frame);
                        if (key != null)
                        {
                            _clipboard.Add(new ClipKey
                            {
                                NodeIndex = keyRef.NodeIndex,
                                Kind = keyRef.Kind,
                                RelativeFrame = keyRef.Frame - min,
                                IsQuaternion = true,
                                Rotation = key.Value,
                                Interpolation = key.Interpolation
                            });
                        }
                    }
                    break;
            }
        }
        return _clipboard.Count;
    }

    /// <summary>Pastes the clipboard at the current frame and selects the pasted keys.</summary>
    public int PasteAtCursor()
    {
        if (_clipboard.Count == 0) return 0;
        int frame = CurrentFrame;
        bool possible = _clipboard.Any(c => frame + c.RelativeFrame >= 0 && frame + c.RelativeFrame <= LastFrame &&
                                            FindChannel(c.NodeIndex) != null);
        if (!possible) return 0;
        PushUndo();
        var pasted = new List<AnimationKeyRef>();
        foreach (var clip in _clipboard)
        {
            int targetFrame = frame + clip.RelativeFrame;
            if (targetFrame < 0 || targetFrame > LastFrame) continue;
            var ch = FindChannel(clip.NodeIndex);
            if (ch == null) continue;
            double tick = TickOfFrame(targetFrame);
            switch (clip.Kind)
            {
                case AnimationPropertyKind.Position:
                    ch.PositionKeys = UpsertVectorKey(ch.PositionKeys, targetFrame, clip, tick);
                    pasted.Add(new AnimationKeyRef(clip.NodeIndex, clip.Kind, targetFrame));
                    break;
                case AnimationPropertyKind.Scale:
                    ch.ScalingKeys = UpsertVectorKey(ch.ScalingKeys, targetFrame, clip, tick);
                    pasted.Add(new AnimationKeyRef(clip.NodeIndex, clip.Kind, targetFrame));
                    break;
                case AnimationPropertyKind.Rotation:
                    if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                    {
                        if (clip.IsQuaternion) continue;
                        ch.EulerKeys = UpsertVectorKey(ch.EulerKeys, targetFrame, clip, tick);
                    }
                    else
                    {
                        if (!clip.IsQuaternion) continue;
                        ch.RotationKeys = UpsertQuaternionKey(ch.RotationKeys, targetFrame, clip, tick);
                    }
                    pasted.Add(new AnimationKeyRef(clip.NodeIndex, clip.Kind, targetFrame));
                    break;
            }
        }
        _selection.Clear();
        _selection.AddRange(pasted);
        AfterEdit();
        return pasted.Count;
    }

    // ------------------------------------------------------------------ Curves and tangents

    /// <summary>Returns a copy of the editable vector keys of a property row, or null when the row has no curve
    /// (quaternion rotation or empty property).</summary>
    public VectorKeyData[]? GetCurveKeys(int nodeIndex, AnimationPropertyKind kind)
    {
        var ch = FindChannel(nodeIndex);
        if (ch == null) return null;
        VectorKeyData[]? keys = kind switch
        {
            AnimationPropertyKind.Position => ch.PositionKeys,
            AnimationPropertyKind.Scale => ch.ScalingKeys,
            AnimationPropertyKind.Rotation => ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0 ? ch.EulerKeys : null,
            _ => null
        };
        return keys == null || keys.Length == 0 ? null : keys.Select(AnimationCloner.CloneKey).ToArray();
    }

    /// <summary>Tangent type of a key, or null when the key has no editable curve.</summary>
    public CurveTangentMode? GetTangentMode(AnimationKeyRef keyRef) =>
        TryGetCurveKey(keyRef, out var keys, out int index) ? AnimationSampler.TangentModeOf(keys[index]) : null;

    /// <summary>Applies one tangent type to all given keys that have an editable curve. Returns how many changed.</summary>
    public int SetTangentMode(IEnumerable<AnimationKeyRef> keys, CurveTangentMode mode)
    {
        var targets = new List<(VectorKeyData[] Keys, int Index)>();
        foreach (var keyRef in keys)
        {
            if (TryGetCurveKey(keyRef, out var arr, out int index)) targets.Add((arr, index));
            else if (FindChannel(keyRef.NodeIndex) == null) continue;
        }
        if (targets.Count == 0) return 0;
        PushUndo();
        foreach (var (arr, index) in targets)
        {
            var key = arr[index];
            switch (mode)
            {
                case CurveTangentMode.Auto:
                    key.Interpolation = KeyInterpolation.Cubic;
                    key.AutoTangent = true;
                    key.WeightedTangent = false;
                    key.InTangent = Vector3.Zero;
                    key.OutTangent = Vector3.Zero;
                    key.InWeight = 1f;
                    key.OutWeight = 1f;
                    break;
                case CurveTangentMode.Free:
                    if (key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent)
                    {
                        Vector3 auto = AnimationSampler.AutoTangent(arr, index);
                        key.InTangent = auto;
                        key.OutTangent = auto;
                    }
                    key.Interpolation = KeyInterpolation.Cubic;
                    key.AutoTangent = false;
                    key.WeightedTangent = false;
                    key.InWeight = 1f;
                    key.OutWeight = 1f;
                    break;
                case CurveTangentMode.Linear:
                    key.Interpolation = KeyInterpolation.Linear;
                    key.AutoTangent = false;
                    key.WeightedTangent = false;
                    key.InWeight = 1f;
                    key.OutWeight = 1f;
                    break;
                case CurveTangentMode.Step:
                    key.Interpolation = KeyInterpolation.Step;
                    key.AutoTangent = false;
                    key.WeightedTangent = false;
                    key.InWeight = 1f;
                    key.OutWeight = 1f;
                    break;
                case CurveTangentMode.Weight:
                    if (key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent)
                    {
                        Vector3 auto = AnimationSampler.AutoTangent(arr, index);
                        key.InTangent = auto;
                        key.OutTangent = auto;
                    }
                    key.Interpolation = KeyInterpolation.Cubic;
                    key.AutoTangent = false;
                    key.WeightedTangent = true;
                    break;
            }
        }
        AfterEdit();
        return targets.Count;
    }

    /// <summary>Sets one tangent component of a key for one axis. A non-manual key becomes cubic Free (or stays Weight).</summary>
    public bool SetKeyTangent(AnimationKeyRef keyRef, int axis, bool outgoing, float tangent, bool switchToFree = true)
    {
        if (axis < 0 || axis > 2 || !float.IsFinite(tangent)) return false;
        if (!TryGetCurveKey(keyRef, out var arr, out int index)) return false;
        var key = arr[index];
        PushUndo();
        if (switchToFree && (key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent))
        {
            Vector3 auto = AnimationSampler.AutoTangent(arr, index);
            key.InTangent = auto;
            key.OutTangent = auto;
            key.Interpolation = KeyInterpolation.Cubic;
            key.AutoTangent = false;
            key.WeightedTangent = false;
        }
        if (outgoing) key.OutTangent = SetAxis(key.OutTangent, axis, tangent);
        else key.InTangent = SetAxis(key.InTangent, axis, tangent);
        AfterEdit();
        return true;
    }

    /// <summary>Sets the value of a key for one axis (curve view vertical drag).</summary>
    public bool SetKeyValue(AnimationKeyRef keyRef, int axis, float value)
    {
        if (axis < 0 || axis > 2 || !float.IsFinite(value)) return false;
        if (!TryGetCurveKey(keyRef, out var arr, out int index)) return false;
        var key = arr[index];
        if (MathF.Abs(GetAxis(key.Value, axis) - value) < 1e-6f) return false;
        PushUndo();
        key.Value = SetAxis(key.Value, axis, value);
        AfterEdit();
        return true;
    }

    /// <summary>Sets the incoming and outgoing tangent weights of a key (0 to 1). The key switches to Weight type.</summary>
    public bool SetKeyWeights(AnimationKeyRef keyRef, float inWeight, float outWeight)
    {
        float iw = float.IsFinite(inWeight) ? Math.Clamp(inWeight, 0f, 1f) : 1f;
        float ow = float.IsFinite(outWeight) ? Math.Clamp(outWeight, 0f, 1f) : 1f;
        if (!TryGetCurveKey(keyRef, out var arr, out int index)) return false;
        var key = arr[index];
        bool needsCubic = key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent;
        if (!needsCubic && key.WeightedTangent && key.InWeight == iw && key.OutWeight == ow) return false;
        PushUndo();
        if (needsCubic)
        {
            Vector3 auto = AnimationSampler.AutoTangent(arr, index);
            key.InTangent = auto;
            key.OutTangent = auto;
            key.Interpolation = KeyInterpolation.Cubic;
            key.AutoTangent = false;
        }
        key.WeightedTangent = true;
        key.InWeight = iw;
        key.OutWeight = ow;
        AfterEdit();
        return true;
    }

    // ------------------------------------------------------------------ Pose, reference pose and auto-key

    /// <summary>Bones whose working pose differs from the reference pose (shown in red in the editor).</summary>
    public IReadOnlyList<int> ModifiedBones
    {
        get
        {
            var result = new List<int>();
            if (!_hasPose || _scene == null) return result;
            for (int i = 0; i < _scene.Nodes.Count; i++)
                if (BoneDiffers(i)) result.Add(i);
            return result;
        }
    }

    public bool IsBoneModified(int nodeIndex) =>
        _hasPose && nodeIndex >= 0 && nodeIndex < _workPos.Length && BoneDiffers(nodeIndex);

    public bool TryGetWorkingLocal(int nodeIndex, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = default;
        rotation = Quaternion.Identity;
        scale = Vector3.One;
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workPos.Length) return false;
        position = _workPos[nodeIndex];
        rotation = _workRot[nodeIndex];
        scale = _workScale[nodeIndex];
        return true;
    }

    public bool TryGetReferenceLocal(int nodeIndex, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = default;
        rotation = Quaternion.Identity;
        scale = Vector3.One;
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _refPos.Length) return false;
        position = _refPos[nodeIndex];
        rotation = _refRot[nodeIndex];
        scale = _refScale[nodeIndex];
        return true;
    }

    /// <summary>Reloads the reference and working pose from the animation at the current frame, clearing pending pose changes.</summary>
    public void ResetPose()
    {
        if (_scene == null) return;
        int n = _scene.Nodes.Count;
        EnsurePoseArrays(n);
        var channels = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in _animation.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < n) channels[ch.NodeIndex] = ch;
        double tick = TickOfFrame(CurrentFrame);
        for (int i = 0; i < n; i++)
        {
            var node = _scene.Nodes[i];
            Vector3 p = node.BasePosition;
            Quaternion r = node.BaseRotation;
            Vector3 s = node.BaseScale;
            if (channels.TryGetValue(i, out var ch))
            {
                if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
                if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
            }
            _refPos[i] = _workPos[i] = p;
            _refRot[i] = _workRot[i] = r;
            _refScale[i] = _workScale[i] = s;
        }
        _hasPose = true;
    }

    /// <summary>Uses the current working pose as the reference pose; modified bones stop being marked as modified.</summary>
    public void SetReferencePose()
    {
        if (!_hasPose) return;
        Array.Copy(_workPos, _refPos, _workPos.Length);
        Array.Copy(_workRot, _refRot, _workRot.Length);
        Array.Copy(_workScale, _refScale, _workScale.Length);
    }

    /// <summary>Rotates one bone in local space by a delta rotation (applied after its current rotation).</summary>
    public bool RotateBone(int nodeIndex, Quaternion localDelta)
    {
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workRot.Length) return false;
        if (!IsFinite(localDelta)) return false;
        localDelta = Quaternion.Normalize(localDelta);
        if (HasRotationLocks)
        {
            Vector3 e = AnimationSampler.ToEuler(localDelta);
            if (_rotLocks[0]) e.X = 0f;
            if (_rotLocks[1]) e.Y = 0f;
            if (_rotLocks[2]) e.Z = 0f;
            localDelta = AnimationSampler.FromEuler(e);
        }
        if (MathF.Abs(localDelta.W) > 0.999999f) return false;
        var next = Quaternion.Normalize(localDelta * _workRot[nodeIndex]);
        if (QuaternionsClose(next, _workRot[nodeIndex])) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Rotation);
        if (write) PushUndo();
        _workRot[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Rotation, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Moves one bone in local space by a position delta.</summary>
    public bool MoveBone(int nodeIndex, Vector3 localDelta)
    {
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workPos.Length) return false;
        if (!IsFinite(localDelta)) return false;
        if (_posLocks[0]) localDelta.X = 0f;
        if (_posLocks[1]) localDelta.Y = 0f;
        if (_posLocks[2]) localDelta.Z = 0f;
        if (localDelta.LengthSquared() < 1e-12f) return false;
        var next = _workPos[nodeIndex] + localDelta;
        if (Vector3.DistanceSquared(next, _workPos[nodeIndex]) < 1e-12f) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Position);
        if (write) PushUndo();
        _workPos[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Position, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Scales one bone in local space by a component factor.</summary>
    public bool ScaleBone(int nodeIndex, Vector3 factor)
    {
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workScale.Length) return false;
        if (!IsFinite(factor)) return false;
        if (_scaleLocks[0]) factor.X = 1f;
        if (_scaleLocks[1]) factor.Y = 1f;
        if (_scaleLocks[2]) factor.Z = 1f;
        if (Vector3.DistanceSquared(factor, Vector3.One) < 1e-12f) return false;
        var next = new Vector3(_workScale[nodeIndex].X * factor.X, _workScale[nodeIndex].Y * factor.Y, _workScale[nodeIndex].Z * factor.Z);
        if (!IsFinite(next) || Vector3.DistanceSquared(next, _workScale[nodeIndex]) < 1e-12f) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Scale);
        if (write) PushUndo();
        _workScale[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Scale, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Copies the working local pose of all bones.</summary>
    public PoseData CapturePose()
    {
        var pose = new PoseData();
        if (!_hasPose || _scene == null) return pose;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            pose.Bones[i] = new BoneLocalPose
            {
                Position = _workPos[i],
                Rotation = _workRot[i],
                Scale = _workScale[i]
            };
        }
        return pose;
    }

    /// <summary>Mirrors a pose: swaps left/right bones by name (Left/Right, _L/_R, .L/.R...) and reflects X.
    /// Unpaired bones are reflected in place.</summary>
    public PoseData MirrorPose(PoseData pose)
    {
        var result = new PoseData();
        if (_scene == null || pose == null || pose.Bones.Count == 0) return result;
        var nameToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            string name = _scene.Nodes[i].Name;
            if (!string.IsNullOrEmpty(name) && !nameToIndex.ContainsKey(name)) nameToIndex[name] = i;
        }
        foreach (var (node, local) in pose.Bones)
        {
            if (node < 0 || node >= _scene.Nodes.Count) continue;
            int source = node;
            string? swapped = MirrorName(_scene.Nodes[node].Name);
            if (swapped != null && nameToIndex.TryGetValue(swapped, out int partner) && partner != node && pose.Bones.ContainsKey(partner))
                source = partner;
            var src = pose.Bones[source];
            result.Bones[node] = new BoneLocalPose
            {
                Position = new Vector3(-src.Position.X, src.Position.Y, src.Position.Z),
                Rotation = Quaternion.Normalize(new Quaternion(src.Rotation.X, -src.Rotation.Y, -src.Rotation.Z, src.Rotation.W)),
                Scale = src.Scale
            };
        }
        return result;
    }

    /// <summary>Applies a copied pose to the working pose and auto-keys the changed properties according to
    /// <see cref="AutoKey"/>. With mirror it applies the mirrored pose. Returns how many bones changed.</summary>
    public int PastePose(PoseData pose, bool mirror = false)
    {
        if (!_hasPose || _scene == null || pose == null) return 0;
        var applied = mirror ? MirrorPose(pose) : pose;
        int count = Math.Min(_scene.Nodes.Count, _workPos.Length);
        var changes = new List<(int Node, BoneLocalPose Target, bool Pos, bool Rot, bool Scale)>();
        for (int i = 0; i < count; i++)
        {
            if (!applied.Bones.TryGetValue(i, out var target) || !IsFinitePose(target)) continue;
            target = ApplyAxisLocksToLocal(i, target);
            Quaternion targetRot = Quaternion.Normalize(target.Rotation);
            bool dp = Vector3.DistanceSquared(target.Position, _workPos[i]) > 1e-10f;
            bool dr = !QuaternionsClose(targetRot, _workRot[i]);
            bool ds = Vector3.DistanceSquared(target.Scale, _workScale[i]) > 1e-10f;
            if (dp || dr || ds) changes.Add((i, target, dp, dr, ds));
        }
        if (changes.Count == 0) return 0;
        bool willWrite = AutoKey == AutoKeyMode.Generate ||
            (AutoKey == AutoKeyMode.Update && changes.Any(c =>
                (c.Pos && ShouldWriteKey(c.Node, AnimationPropertyKind.Position)) ||
                (c.Rot && ShouldWriteKey(c.Node, AnimationPropertyKind.Rotation)) ||
                (c.Scale && ShouldWriteKey(c.Node, AnimationPropertyKind.Scale))));
        if (willWrite) PushUndo();
        bool anyKey = false;
        foreach (var (node, target, dp, dr, ds) in changes)
        {
            if (dp) _workPos[node] = target.Position;
            if (dr) _workRot[node] = Quaternion.Normalize(target.Rotation);
            if (ds) _workScale[node] = target.Scale;
            if (AutoKey == AutoKeyMode.Off) continue;
            bool onlyExisting = AutoKey == AutoKeyMode.Update;
            var local = LocalPoseAt(node);
            if (dp && WritePoseProperty(_animation, node, AnimationPropertyKind.Position, local, onlyExisting)) anyKey = true;
            if (dr && WritePoseProperty(_animation, node, AnimationPropertyKind.Rotation, local, onlyExisting)) anyKey = true;
            if (ds && WritePoseProperty(_animation, node, AnimationPropertyKind.Scale, local, onlyExisting)) anyKey = true;
        }
        if (anyKey) MarkAnimationChangedFromPose();
        return changes.Count;
    }

    /// <summary>Animation used by the live preview: the edited animation plus the working pose at the current
    /// frame when it differs from the animation (pending pose with Auto-key Off or Update).</summary>
    public AnimationData BuildPreviewAnimation()
    {
        if (!_hasPose || _scene == null) return _animation;
        int n = Math.Min(_scene.Nodes.Count, Math.Min(_workPos.Length, _refPos.Length));
        double tick = TickOfFrame(CurrentFrame);
        AnimationData? preview = null;
        for (int i = 0; i < n; i++)
        {
            var (ap, ar, aScale) = EvaluateAnimationLocal(i, tick);
            bool dp = Vector3.DistanceSquared(_workPos[i], ap) > 1e-8f;
            bool dr = !QuaternionsClose(_workRot[i], ar);
            bool ds = Vector3.DistanceSquared(_workScale[i], aScale) > 1e-8f;
            if (!dp && !dr && !ds) continue;
            preview ??= AnimationCloner.Clone(_animation);
            var local = LocalPoseAt(i);
            if (dp) WritePoseProperty(preview, i, AnimationPropertyKind.Position, local, onlyIfExisting: false);
            if (dr) WritePoseProperty(preview, i, AnimationPropertyKind.Rotation, local, onlyIfExisting: false);
            if (ds) WritePoseProperty(preview, i, AnimationPropertyKind.Scale, local, onlyIfExisting: false);
        }
        return preview ?? _animation;
    }

    // ------------------------------------------------------------------ Axis locks, IK and IK pinning

    /// <summary>Locks one axis (0 = X, 1 = Y, 2 = Z) of a pose property so numeric edits, paste and IK keep it.</summary>
    public void SetAxisLock(AnimationPropertyKind kind, int axis, bool locked)
    {
        if (axis < 0 || axis > 2) return;
        var locks = LockArray(kind);
        locks[axis] = locked;
    }

    public bool IsAxisLocked(AnimationPropertyKind kind, int axis)
    {
        if (axis < 0 || axis > 2) return false;
        return LockArray(kind)[axis];
    }

    private bool[] LockArray(AnimationPropertyKind kind) => kind switch
    {
        AnimationPropertyKind.Position => _posLocks,
        AnimationPropertyKind.Rotation => _rotLocks,
        _ => _scaleLocks
    };

    private bool HasRotationLocks => _rotLocks[0] || _rotLocks[1] || _rotLocks[2];
    private bool HasPositionLocks => _posLocks[0] || _posLocks[1] || _posLocks[2];
    private bool HasScaleLocks => _scaleLocks[0] || _scaleLocks[1] || _scaleLocks[2];

    /// <summary>Number of ancestor bones rotated by IK (1 to 4); the end bone itself is not rotated.</summary>
    public int IkChainLength
    {
        get => _ikChainLength;
        set => _ikChainLength = Math.Clamp(value, 1, 4);
    }

    /// <summary>Bend plane used by the two-bone IK solver when there is no pole target.</summary>
    public IkPlane IkPlane { get; set; } = IkPlane.XY;

    /// <summary>Pole target node index for IK, or -1 to use <see cref="IkPlane"/>.</summary>
    public int IkPoleNode { get; set; } = -1;

    /// <summary>FK/IK blend: 0 keeps the FK pose, 1 applies the full IK solution.</summary>
    public float IkBlend
    {
        get => _ikBlend;
        set => _ikBlend = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }

    /// <summary>When true, IK keeps the end bone at its pinned world position (see <see cref="PinIk"/>).</summary>
    public bool IkPinning { get; set; }

    /// <summary>Pins the current working world position of a bone as IK target.</summary>
    public void PinIk(int endNode)
    {
        if (TryGetWorkingWorldPosition(endNode, out var position)) _ikPins[endNode] = position;
    }

    public void UnpinIk(int endNode) => _ikPins.Remove(endNode);

    public void ClearIkPins() => _ikPins.Clear();

    public bool TryGetIkPin(int endNode, out Vector3 position) => _ikPins.TryGetValue(endNode, out position);

    public bool TryGetWorkingWorldPosition(int nodeIndex, out Vector3 position)
    {
        position = default;
        if (!_hasPose || _scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workPos.Length)
            return false;
        var world = ComputeWorkingWorld();
        position = world[nodeIndex].Translation;
        return IsFinite(position);
    }

    /// <summary>Solves IK for the end bone so it reaches <paramref name="targetWorld"/>. With IK pinning on, an existing
    /// pin is used instead of the given point; without a pin, the given point becomes the pin.</summary>
    public bool SolveIk(int endNode, Vector3 targetWorld)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        if (!IsFinite(targetWorld) || _workRot.Length < _scene.Nodes.Count) return false;
        int n = _scene.Nodes.Count;
        if (IkPinning)
        {
            if (_ikPins.TryGetValue(endNode, out var pinned)) targetWorld = pinned;
            else _ikPins[endNode] = targetWorld;
        }
        if (IkBlend <= 1e-5f) return false;
        var chain = new List<int>();
        int cur = _scene.Nodes[endNode].Parent;
        while (cur >= 0 && cur < n && chain.Count < IkChainLength)
        {
            chain.Add(cur);
            cur = _scene.Nodes[cur].Parent;
        }
        if (chain.Count == 0) return false;
        var oldRot = new Dictionary<int, Quaternion>();
        var newRot = new Dictionary<int, Quaternion>();
        foreach (int joint in chain)
        {
            var q = Quaternion.Normalize(_workRot[joint]);
            oldRot[joint] = q;
            newRot[joint] = q;
        }
        var world = ComputeWorkingWorld();
        bool ok = false;
        if (chain.Count == 2)
        {
            ok = SolveTwoBoneIk(chain[0], chain[1], endNode, targetWorld, world, newRot, oldRot);
            if (!ok)
                foreach (int joint in chain) newRot[joint] = oldRot[joint];
        }
        if (!ok) SolveCcdIk(chain, endNode, targetWorld, newRot);
        bool changed = false;
        foreach (int joint in chain)
        {
            Quaternion target = Quaternion.Normalize(newRot[joint]);
            if (IkBlend < 1f) target = Quaternion.Normalize(Quaternion.Slerp(oldRot[joint], target, IkBlend));
            target = ApplyRotationLocks(joint, oldRot[joint], target);
            newRot[joint] = target;
            if (!QuatClose(target, oldRot[joint])) changed = true;
        }
        if (!changed) return false;
        bool willWrite = AutoKey != AutoKeyMode.Off && chain.Any(j =>
            !QuatClose(newRot[j], oldRot[j]) && ShouldWriteKey(j, AnimationPropertyKind.Rotation));
        if (willWrite) PushUndo();
        bool anyKey = false;
        foreach (int joint in chain)
        {
            if (QuatClose(newRot[joint], oldRot[joint])) continue;
            _workRot[joint] = newRot[joint];
            if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, joint, AnimationPropertyKind.Rotation,
                    LocalPoseAt(joint), AutoKey == AutoKeyMode.Update))
                anyKey = true;
        }
        if (anyKey) MarkAnimationChangedFromPose();
        return true;
    }

    private bool SolveTwoBoneIk(int mid, int upper, int endNode, Vector3 target, Matrix4x4[] world,
        Dictionary<int, Quaternion> newRot, Dictionary<int, Quaternion> oldRot)
    {
        Vector3 s = world[upper].Translation;
        Vector3 e = world[mid].Translation;
        Vector3 h = world[endNode].Translation;
        float l1 = Vector3.Distance(s, e);
        float l2 = Vector3.Distance(e, h);
        if (l1 < 1e-5f || l2 < 1e-5f || l1 + l2 < 1e-4f) return false;
        Vector3 toTarget = target - s;
        float dist = toTarget.Length();
        Vector3 targetDir = dist > 1e-6f ? toTarget / dist : Vector3.UnitX;
        float d = Math.Clamp(MathF.Max(dist, 1e-6f), MathF.Abs(l1 - l2) + 1e-4f, l1 + l2 - 1e-4f);
        Vector3 hint;
        if (IkPoleNode >= 0 && IkPoleNode < world.Length)
            hint = world[IkPoleNode].Translation - s;
        else
            hint = IkPlane switch
            {
                IkPlane.XY => Vector3.UnitY,
                IkPlane.XZ => Vector3.UnitZ,
                _ => Vector3.Normalize(new Vector3(0f, 1f, 1f))
            };
        Vector3 perp = hint - targetDir * Vector3.Dot(hint, targetDir);
        if (perp.LengthSquared() < 1e-8f)
        {
            Vector3 alt = MathF.Abs(targetDir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            perp = alt - targetDir * Vector3.Dot(alt, targetDir);
        }
        if (perp.LengthSquared() < 1e-10f) return false;
        perp = Vector3.Normalize(perp);
        float a = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
        float height = MathF.Sqrt(MathF.Max(0f, l1 * l1 - a * a));
        Vector3 eNew = s + targetDir * a + perp * height;
        Matrix4x4 dUpper = RotationBetween(e - s, eNew - s);
        Matrix4x4 rpUpper = ParentWorldRotation(world, upper);
        Matrix4x4 localUpper = Matrix4x4.CreateFromQuaternion(oldRot[upper]) * rpUpper * dUpper * Matrix4x4.Transpose(rpUpper);
        newRot[upper] = QuatFromMatrix(localUpper);
        var world1 = new Matrix4x4[world.Length];
        ComputeWorldWith(newRot, world1);
        Vector3 e1 = world1[mid].Translation;
        Vector3 h1 = world1[endNode].Translation;
        Vector3 v0 = h1 - e1;
        Vector3 v1 = target - e1;
        if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) return true;
        Matrix4x4 dMid = RotationBetween(v0, v1);
        Matrix4x4 rpMid = ParentWorldRotation(world1, mid);
        Matrix4x4 localMid = Matrix4x4.CreateFromQuaternion(oldRot[mid]) * rpMid * dMid * Matrix4x4.Transpose(rpMid);
        newRot[mid] = QuatFromMatrix(localMid);
        return true;
    }

    private void SolveCcdIk(List<int> chain, int endNode, Vector3 target, Dictionary<int, Quaternion> newRot)
    {
        int n = _scene!.Nodes.Count;
        var world = new Matrix4x4[n];
        for (int iter = 0; iter < 16; iter++)
        {
            ComputeWorldWith(newRot, world);
            foreach (int joint in chain)
            {
                Vector3 jp = world[joint].Translation;
                Vector3 ep = world[endNode].Translation;
                if (Vector3.DistanceSquared(ep, target) < 1e-9f) break;
                Vector3 v0 = ep - jp;
                Vector3 v1 = target - jp;
                if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) continue;
                Matrix4x4 dWorld = RotationBetween(v0, v1);
                Matrix4x4 rp = ParentWorldRotation(world, joint);
                Matrix4x4 localM = Matrix4x4.CreateFromQuaternion(newRot[joint]) * rp * dWorld * Matrix4x4.Transpose(rp);
                newRot[joint] = QuatFromMatrix(localM);
                ComputeWorldWith(newRot, world);
            }
            if (Vector3.DistanceSquared(world[endNode].Translation, target) < 1e-9f) break;
        }
    }

    private Matrix4x4[] ComputeWorkingWorld()
    {
        int n = _scene!.Nodes.Count;
        var world = new Matrix4x4[n];
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            var local = Matrix4x4.CreateScale(_workScale[i]) * Matrix4x4.CreateFromQuaternion(_workRot[i]) * Matrix4x4.CreateTranslation(_workPos[i]);
            int parent = _scene.Nodes[i].Parent;
            world[i] = parent >= 0 && parent < n
                ? local * world[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
        return world;
    }

    private void ComputeWorldWith(Dictionary<int, Quaternion> localRot, Matrix4x4[] world)
    {
        int n = _scene!.Nodes.Count;
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            Quaternion r = localRot.TryGetValue(i, out var q) ? q : _workRot[i];
            var local = Matrix4x4.CreateScale(_workScale[i]) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(_workPos[i]);
            int parent = _scene.Nodes[i].Parent;
            world[i] = parent >= 0 && parent < n
                ? local * world[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
    }

    private Matrix4x4 ParentWorldRotation(Matrix4x4[] world, int nodeIndex)
    {
        int parent = _scene!.Nodes[nodeIndex].Parent;
        if (parent >= 0 && parent < world.Length) return RotationPart(world[parent]);
        return Matrix4x4.Identity;
    }

    private static Matrix4x4 RotationPart(Matrix4x4 m)
    {
        if (Matrix4x4.Decompose(m, out _, out Quaternion q, out _)) return Matrix4x4.CreateFromQuaternion(QuatSafe(q));
        return Matrix4x4.Identity;
    }

    private static Quaternion QuatFromMatrix(Matrix4x4 m)
    {
        if (Matrix4x4.Decompose(m, out _, out Quaternion q, out _)) return QuatSafe(q);
        return Quaternion.Identity;
    }

    private static Quaternion QuatSafe(Quaternion q)
    {
        if (!IsFinite(q) || q.LengthSquared() < 1e-12f) return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    private static bool QuatClose(Quaternion a, Quaternion b) => QuaternionsClose(a, b, 1e-6f);

    private Quaternion ApplyRotationLocks(int nodeIndex, Quaternion oldRot, Quaternion newRot)
    {
        if (!HasRotationLocks) return newRot;
        Vector3 oldE = AnimationSampler.ToEuler(oldRot);
        Vector3 newE = AnimationSampler.ToEuler(newRot);
        if (_rotLocks[0]) newE.X = oldE.X;
        if (_rotLocks[1]) newE.Y = oldE.Y;
        if (_rotLocks[2]) newE.Z = oldE.Z;
        return QuatSafe(AnimationSampler.FromEuler(newE));
    }

    private BoneLocalPose ApplyAxisLocksToLocal(int nodeIndex, BoneLocalPose target)
    {
        Vector3 p = target.Position;
        Quaternion r = Quaternion.Normalize(target.Rotation);
        Vector3 s = target.Scale;
        if (HasPositionLocks)
        {
            if (_posLocks[0]) p.X = _workPos[nodeIndex].X;
            if (_posLocks[1]) p.Y = _workPos[nodeIndex].Y;
            if (_posLocks[2]) p.Z = _workPos[nodeIndex].Z;
        }
        if (HasRotationLocks)
        {
            Vector3 oldE = AnimationSampler.ToEuler(_workRot[nodeIndex]);
            Vector3 newE = AnimationSampler.ToEuler(r);
            if (_rotLocks[0]) newE.X = oldE.X;
            if (_rotLocks[1]) newE.Y = oldE.Y;
            if (_rotLocks[2]) newE.Z = oldE.Z;
            r = QuatSafe(AnimationSampler.FromEuler(newE));
        }
        if (HasScaleLocks)
        {
            if (_scaleLocks[0]) s.X = _workScale[nodeIndex].X;
            if (_scaleLocks[1]) s.Y = _workScale[nodeIndex].Y;
            if (_scaleLocks[2]) s.Z = _workScale[nodeIndex].Z;
        }
        return new BoneLocalPose { Position = p, Rotation = r, Scale = s };
    }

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

    // ------------------------------------------------------------------ Undo / redo

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        _redo.Push(AnimationCloner.Clone(_animation));
        _animation = _undo.Pop();
        _selection.Clear();
        SyncClipTiming();
        ResetPose();
        HasChanges = true;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        _undo.Push(AnimationCloner.Clone(_animation));
        _animation = _redo.Pop();
        _selection.Clear();
        SyncClipTiming();
        ResetPose();
        HasChanges = true;
        return true;
    }

    // ------------------------------------------------------------------ Helpers

    private AnimationChannelData? FindChannel(int nodeIndex) => FindChannelIn(_animation, nodeIndex);

    private static AnimationChannelData? FindChannelIn(AnimationData anim, int nodeIndex) =>
        anim.Channels.FirstOrDefault(c => c.NodeIndex == nodeIndex);

    private bool TryGetCurveKey(AnimationKeyRef keyRef, out VectorKeyData[] keys, out int index)
    {
        keys = Array.Empty<VectorKeyData>();
        index = -1;
        var ch = FindChannel(keyRef.NodeIndex);
        if (ch == null) return false;
        keys = keyRef.Kind switch
        {
            AnimationPropertyKind.Position => ch.PositionKeys,
            AnimationPropertyKind.Scale => ch.ScalingKeys,
            AnimationPropertyKind.Rotation => ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                ? ch.EulerKeys
                : Array.Empty<VectorKeyData>(),
            _ => Array.Empty<VectorKeyData>()
        };
        if (keys.Length == 0) return false;
        index = Array.FindIndex(keys, k => FrameOfTime(k.Time) == keyRef.Frame);
        return index >= 0;
    }

    private static Vector3 SetAxis(Vector3 v, int axis, float value) => axis switch
    {
        0 => new Vector3(value, v.Y, v.Z),
        1 => new Vector3(v.X, value, v.Z),
        _ => new Vector3(v.X, v.Y, value)
    };

    private static float GetAxis(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private int[] FramesOf(VectorKeyData[] keys) =>
        keys.Select(k => FrameOfTime(k.Time)).Distinct().OrderBy(f => f).ToArray();

    private int[] FramesOfTimes(QuaternionKeyData[] keys) =>
        keys.Select(k => FrameOfTime(k.Time)).Distinct().OrderBy(f => f).ToArray();

    private bool HasVectorFrame(VectorKeyData[] keys, int frame) =>
        keys.Any(k => FrameOfTime(k.Time) == frame);

    private bool HasQuaternionFrame(QuaternionKeyData[] keys, int frame) =>
        keys.Any(k => FrameOfTime(k.Time) == frame);

    private bool HasScalarFrame(ScalarKeyData[] keys, int frame) =>
        keys.Any(k => FrameOfTime(k.Time) == frame);

    private VectorKeyData? FindVectorKeyAtFrame(VectorKeyData[] keys, int frame) =>
        keys.FirstOrDefault(k => FrameOfTime(k.Time) == frame);

    private QuaternionKeyData? FindQuaternionKeyAtFrame(QuaternionKeyData[] keys, int frame) =>
        keys.FirstOrDefault(k => FrameOfTime(k.Time) == frame);

    private static ClipKey ClipFromVector(AnimationKeyRef keyRef, VectorKeyData key, int minFrame) => new()
    {
        NodeIndex = keyRef.NodeIndex,
        Kind = keyRef.Kind,
        RelativeFrame = keyRef.Frame - minFrame,
        IsQuaternion = false,
        Vector = key.Value,
        Interpolation = key.Interpolation,
        InTangent = key.InTangent,
        OutTangent = key.OutTangent,
        InWeight = key.InWeight,
        OutWeight = key.OutWeight
    };

    private void AfterEdit()
    {
        HasChanges = true;
        for (int i = _selection.Count - 1; i >= 0; i--)
            if (!KeyExists(_selection[i])) _selection.RemoveAt(i);
        ResetPose();
    }

    private void PushUndo()
    {
        _undo.Push(AnimationCloner.Clone(_animation));
        if (_undo.Count > 100)
        {
            var keep = _undo.ToArray().Take(100).Reverse().ToArray();
            _undo.Clear();
            foreach (var state in keep) _undo.Push(state);
        }
        _redo.Clear();
    }

    private static readonly (string A, string B)[] MirrorPairs =
    {
        ("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT"),
        ("_L", "_R"), (".L", ".R"), ("-L", "-R"), (" L", " R"),
        ("_l", "_r"), (".l", ".r")
    };

    private static string? MirrorName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (var (a, b) in MirrorPairs)
        {
            int ia = name.IndexOf(a, StringComparison.Ordinal);
            if (ia >= 0) return name[..ia] + b + name[(ia + a.Length)..];
            int ib = name.IndexOf(b, StringComparison.Ordinal);
            if (ib >= 0) return name[..ib] + a + name[(ib + b.Length)..];
        }
        return null;
    }

    private void EnsurePoseArrays(int count)
    {
        if (_refPos.Length == count) return;
        _refPos = new Vector3[count];
        _refRot = new Quaternion[count];
        _refScale = new Vector3[count];
        _workPos = new Vector3[count];
        _workRot = new Quaternion[count];
        _workScale = new Vector3[count];
    }

    private BoneLocalPose LocalPoseAt(int nodeIndex) => new()
    {
        Position = _workPos[nodeIndex],
        Rotation = _workRot[nodeIndex],
        Scale = _workScale[nodeIndex]
    };

    private bool BoneDiffers(int nodeIndex) =>
        Vector3.DistanceSquared(_workPos[nodeIndex], _refPos[nodeIndex]) > 1e-8f
        || !QuaternionsClose(_workRot[nodeIndex], _refRot[nodeIndex])
        || Vector3.DistanceSquared(_workScale[nodeIndex], _refScale[nodeIndex]) > 1e-8f;

    private static bool QuaternionsClose(Quaternion a, Quaternion b, float epsilon = 1e-6f)
    {
        float dot = Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b));
        return MathF.Abs(dot) >= 1f - epsilon;
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool IsFinite(Quaternion q) =>
        float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

    private static bool IsFinitePose(BoneLocalPose pose) =>
        IsFinite(pose.Position) && IsFinite(pose.Rotation) && IsFinite(pose.Scale);

    private void MarkAnimationChangedFromPose()
    {
        HasChanges = true;
        for (int i = _selection.Count - 1; i >= 0; i--)
            if (!KeyExists(_selection[i])) _selection.RemoveAt(i);
    }

    private bool ShouldWriteKey(int nodeIndex, AnimationPropertyKind kind)
    {
        if (AutoKey == AutoKeyMode.Off) return false;
        if (AutoKey == AutoKeyMode.Generate) return true;
        var ch = FindChannel(nodeIndex);
        if (ch == null) return false;
        int frame = CurrentFrame;
        return kind switch
        {
            AnimationPropertyKind.Position => HasVectorFrame(ch.PositionKeys, frame),
            AnimationPropertyKind.Scale => HasVectorFrame(ch.ScalingKeys, frame),
            AnimationPropertyKind.Rotation => UsesEulerKeys(ch)
                ? HasVectorFrame(ch.EulerKeys, frame)
                : HasQuaternionFrame(ch.RotationKeys, frame),
            _ => false
        };
    }

    private static bool UsesEulerKeys(AnimationChannelData ch) =>
        ch.RotationMode == RotationMode.Euler && (ch.EulerKeys.Length > 0 || ch.RotationKeys.Length == 0);

    private bool WritePoseProperty(AnimationData anim, int nodeIndex, AnimationPropertyKind kind, BoneLocalPose local, bool onlyIfExisting)
    {
        var ch = FindChannelIn(anim, nodeIndex);
        if (ch == null)
        {
            if (onlyIfExisting) return false;
            ch = new AnimationChannelData { NodeIndex = nodeIndex };
            anim.Channels.Add(ch);
        }
        int frame = CurrentFrame;
        double tick = TickOfFrame(frame);
        switch (kind)
        {
            case AnimationPropertyKind.Position:
                if (onlyIfExisting && !HasVectorFrame(ch.PositionKeys, frame)) return false;
                ch.PositionKeys = UpsertVectorValue(ch.PositionKeys, tick, frame, local.Position);
                return true;
            case AnimationPropertyKind.Scale:
                if (onlyIfExisting && !HasVectorFrame(ch.ScalingKeys, frame)) return false;
                ch.ScalingKeys = UpsertVectorValue(ch.ScalingKeys, tick, frame, local.Scale);
                return true;
            case AnimationPropertyKind.Rotation:
                if (UsesEulerKeys(ch))
                {
                    if (onlyIfExisting && !HasVectorFrame(ch.EulerKeys, frame)) return false;
                    ch.EulerKeys = UpsertVectorValue(ch.EulerKeys, tick, frame, AnimationSampler.ToEuler(local.Rotation));
                    return true;
                }
                if (onlyIfExisting && !HasQuaternionFrame(ch.RotationKeys, frame)) return false;
                ch.RotationKeys = UpsertQuaternionValue(ch.RotationKeys, tick, frame, local.Rotation);
                if (!onlyIfExisting && ch.RotationMode == RotationMode.ProgressiveQuaternion && ch.ProgressionKeys.Length > 0 &&
                    !HasScalarFrame(ch.ProgressionKeys, frame))
                {
                    float progression = AnimationSampler.SampleProgression(ch.ProgressionKeys, tick);
                    ch.ProgressionKeys = InsertSorted(ch.ProgressionKeys, new ScalarKeyData { Time = tick, Value = progression });
                }
                return true;
            default:
                return false;
        }
    }

    private VectorKeyData[] UpsertVectorValue(VectorKeyData[] keys, double tick, int frame, Vector3 value)
    {
        int index = Array.FindIndex(keys, k => FrameOfTime(k.Time) == frame);
        if (index >= 0) keys[index].Value = value;
        else return InsertSorted(keys, new VectorKeyData { Time = tick, Value = value });
        return keys;
    }

    private QuaternionKeyData[] UpsertQuaternionValue(QuaternionKeyData[] keys, double tick, int frame, Quaternion value)
    {
        int index = Array.FindIndex(keys, k => FrameOfTime(k.Time) == frame);
        Quaternion normalized = Quaternion.Normalize(value);
        if (index >= 0) keys[index].Value = normalized;
        else return InsertSorted(keys, new QuaternionKeyData { Time = tick, Value = normalized });
        return keys;
    }

    private (Vector3 Pos, Quaternion Rot, Vector3 Scale) EvaluateAnimationLocal(int nodeIndex, double tick)
    {
        var node = _scene!.Nodes[nodeIndex];
        Vector3 p = node.BasePosition;
        Quaternion r = node.BaseRotation;
        Vector3 s = node.BaseScale;
        var ch = FindChannelIn(_animation, nodeIndex);
        if (ch != null)
        {
            if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
            if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
            if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
        }
        return (p, r, s);
    }

    private VectorKeyData MakeVectorKey(VectorKeyData[] keys, double tick, Vector3 value, Func<double, Vector3> sample)
    {
        var key = new VectorKeyData { Time = tick, Value = value };
        int prev = -1;
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].Time <= tick) prev = i;
            else break;
        }
        if (prev >= 0 && keys[prev].Interpolation == KeyInterpolation.Cubic)
        {
            key.Interpolation = KeyInterpolation.Cubic;
            if (keys[prev].AutoTangent)
            {
                key.AutoTangent = true;
            }
            else
            {
                int next = prev + 1 < keys.Length ? prev + 1 : prev;
                double span = Math.Max(1e-6, keys[next].Time - keys[prev].Time);
                double h = Math.Max(1e-4, span * 0.01);
                Vector3 tangent = (sample(tick + h) - sample(tick - h)) / (float)(2 * h);
                key.InTangent = tangent;
                key.OutTangent = tangent;
                key.WeightedTangent = keys[prev].WeightedTangent;
                key.InWeight = keys[prev].InWeight;
                key.OutWeight = keys[prev].OutWeight;
            }
        }
        return key;
    }

    private static VectorKeyData[] InsertSorted(VectorKeyData[] keys, VectorKeyData key)
    {
        int index = 0;
        while (index < keys.Length && keys[index].Time <= key.Time) index++;
        var result = new VectorKeyData[keys.Length + 1];
        Array.Copy(keys, 0, result, 0, index);
        result[index] = key;
        Array.Copy(keys, index, result, index + 1, keys.Length - index);
        return result;
    }

    private static QuaternionKeyData[] InsertSorted(QuaternionKeyData[] keys, QuaternionKeyData key)
    {
        int index = 0;
        while (index < keys.Length && keys[index].Time <= key.Time) index++;
        var result = new QuaternionKeyData[keys.Length + 1];
        Array.Copy(keys, 0, result, 0, index);
        result[index] = key;
        Array.Copy(keys, index, result, index + 1, keys.Length - index);
        return result;
    }

    private static ScalarKeyData[] InsertSorted(ScalarKeyData[] keys, ScalarKeyData key)
    {
        int index = 0;
        while (index < keys.Length && keys[index].Time <= key.Time) index++;
        var result = new ScalarKeyData[keys.Length + 1];
        Array.Copy(keys, 0, result, 0, index);
        result[index] = key;
        Array.Copy(keys, index, result, index + 1, keys.Length - index);
        return result;
    }

    private (VectorKeyData[] Keys, int Removed) RemoveVectorFrames(VectorKeyData[] keys, HashSet<int> frames)
    {
        var kept = keys.Where(k => !frames.Contains(FrameOfTime(k.Time))).ToArray();
        return (kept, keys.Length - kept.Length);
    }

    private (QuaternionKeyData[] Keys, int Removed) RemoveQuaternionFrames(QuaternionKeyData[] keys, HashSet<int> frames)
    {
        var kept = keys.Where(k => !frames.Contains(FrameOfTime(k.Time))).ToArray();
        return (kept, keys.Length - kept.Length);
    }

    private (ScalarKeyData[] Keys, int Removed) RemoveScalarFrames(ScalarKeyData[] keys, HashSet<int> frames)
    {
        var kept = keys.Where(k => !frames.Contains(FrameOfTime(k.Time))).ToArray();
        return (kept, keys.Length - kept.Length);
    }

    private VectorKeyData[] MoveVectorFrames(VectorKeyData[] keys, HashSet<int> frames, int delta)
    {
        var kept = new List<VectorKeyData>();
        var moved = new List<VectorKeyData>();
        foreach (var key in keys)
        {
            if (frames.Contains(FrameOfTime(key.Time)))
            {
                var copy = AnimationCloner.CloneKey(key);
                copy.Time = TickOfFrame(FrameOfTime(key.Time) + delta);
                moved.Add(copy);
            }
            else
            {
                kept.Add(AnimationCloner.CloneKey(key));
            }
        }
        MergeMoved(kept, moved, k => FrameOfTime(k.Time));
        kept.Sort((a, b) => a.Time.CompareTo(b.Time));
        return kept.ToArray();
    }

    private QuaternionKeyData[] MoveQuaternionFrames(QuaternionKeyData[] keys, HashSet<int> frames, int delta)
    {
        var kept = new List<QuaternionKeyData>();
        var moved = new List<QuaternionKeyData>();
        foreach (var key in keys)
        {
            if (frames.Contains(FrameOfTime(key.Time)))
            {
                var copy = AnimationCloner.CloneKey(key);
                copy.Time = TickOfFrame(FrameOfTime(key.Time) + delta);
                moved.Add(copy);
            }
            else
            {
                kept.Add(AnimationCloner.CloneKey(key));
            }
        }
        MergeMoved(kept, moved, k => FrameOfTime(k.Time));
        kept.Sort((a, b) => a.Time.CompareTo(b.Time));
        return kept.ToArray();
    }

    private ScalarKeyData[] MoveScalarFrames(ScalarKeyData[] keys, HashSet<int> frames, int delta)
    {
        var kept = new List<ScalarKeyData>();
        var moved = new List<ScalarKeyData>();
        foreach (var key in keys)
        {
            if (frames.Contains(FrameOfTime(key.Time)))
            {
                var copy = AnimationCloner.CloneKey(key);
                copy.Time = TickOfFrame(FrameOfTime(key.Time) + delta);
                moved.Add(copy);
            }
            else
            {
                kept.Add(AnimationCloner.CloneKey(key));
            }
        }
        MergeMoved(kept, moved, k => FrameOfTime(k.Time));
        kept.Sort((a, b) => a.Time.CompareTo(b.Time));
        return kept.ToArray();
    }

    private static void MergeMoved<T>(List<T> kept, List<T> moved, Func<T, int> frameOf)
    {
        foreach (var item in moved)
        {
            int frame = frameOf(item);
            int existing = kept.FindIndex(k => frameOf(k) == frame);
            if (existing >= 0) kept[existing] = item;
            else kept.Add(item);
        }
    }

    private VectorKeyData[] UpsertVectorKey(VectorKeyData[] keys, int frame, ClipKey clip, double tick)
    {
        var list = keys.Select(AnimationCloner.CloneKey).ToList();
        var newKey = new VectorKeyData
        {
            Time = tick,
            Value = clip.Vector,
            Interpolation = clip.Interpolation,
            InTangent = clip.InTangent,
            OutTangent = clip.OutTangent,
            InWeight = clip.InWeight,
            OutWeight = clip.OutWeight
        };
        int index = list.FindIndex(k => FrameOfTime(k.Time) == frame);
        if (index >= 0) list[index] = newKey;
        else
        {
            list.Add(newKey);
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        return list.ToArray();
    }

    private QuaternionKeyData[] UpsertQuaternionKey(QuaternionKeyData[] keys, int frame, ClipKey clip, double tick)
    {
        var list = keys.Select(AnimationCloner.CloneKey).ToList();
        var newKey = new QuaternionKeyData { Time = tick, Value = clip.Rotation, Interpolation = clip.Interpolation };
        int index = list.FindIndex(k => FrameOfTime(k.Time) == frame);
        if (index >= 0) list[index] = newKey;
        else
        {
            list.Add(newKey);
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        return list.ToArray();
    }
}
