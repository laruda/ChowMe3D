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
public sealed partial class AnimationEditSession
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
    private AnimationData _rootAnimation;
    private double _tps;
    private readonly List<AnimationData> _clips = new();
    private int _activeClipIndex;
    private int _activeLayerIndex = -1;
    private readonly List<AnimationData> _generatedClips = new();
    private readonly HashSet<int> _deformNodes = new();
    private bool _hideNonDeform;
    private bool _ikPinningBeforeFeet;
    private sealed class UndoState
    {
        public AnimationData? Animation;
        public PoseData? Pose;
        public int Frame;
        public AnimationUndoKind Kind = AnimationUndoKind.Edit;
        /// <summary>IK rig (limbs, pins, limits) before the edit, so undo and redo also restore IK handles.</summary>
        public Dictionary<int, IkLimbSetup>? IkLimbs;
        public Dictionary<int, Vector3>? IkPins;
        public Dictionary<int, Vector3>? JointMin;
        public Dictionary<int, Vector3>? JointMax;
        public Dictionary<int, int>? JointHinge;
        public int? IkChainLength;
        public float? IkBlend;
    }

    private readonly Stack<UndoState> _undo = new();
    private readonly Stack<UndoState> _redo = new();
    private UndoState? _editGroupSnapshot;
    private int _suppressUndo;
    private readonly List<AnimationKeyRef> _selection = new();
    private readonly List<ClipKey> _clipboard = new();
    private int _editGroupDepth;
    private bool _editGroupSnapshotTaken;

    /// <summary>Keys of the channels touched by the current drag, saved so a preview drag never deletes keys
    /// that only collide on the way. Overwritten keys stay gone only when the drag ends (drop).</summary>
    private sealed class ChannelKeySnapshot
    {
        public VectorKeyData[]? Position, Scaling, Euler;
        public QuaternionKeyData[]? Rotation;
        public ScalarKeyData[]? Progression;
    }
    private sealed class KeyMoveOrigin
    {
        public List<AnimationKeyRef> Keys = new();
        public Dictionary<(int NodeIndex, AnimationPropertyKind Kind), ChannelKeySnapshot> Channels = new();
        public bool UndoPushed;
        public int AppliedDelta;
    }
    private KeyMoveOrigin? _keyMove;
    /// <summary>Largest tangent weight the editor accepts.</summary>
    public const float MaxWeight = 4f;
    /// <summary>Smallest tangent weight used while dragging a handle (keeps the handle usable).</summary>
    public const float MinWeight = 0.01f;
    /// <summary>Default weight of a key in Weight tangent mode.</summary>
    public const float DefaultWeight = 0.5f;
    private Vector3[] _refPos = Array.Empty<Vector3>(), _refScale = Array.Empty<Vector3>();
    private Quaternion[] _refRot = Array.Empty<Quaternion>();
    private Vector3[] _workPos = Array.Empty<Vector3>(), _workScale = Array.Empty<Vector3>();
    private Quaternion[] _workRot = Array.Empty<Quaternion>();
    private bool _hasPose;
    private readonly bool[] _posLocks = new bool[3];
    private readonly bool[] _rotLocks = new bool[3];
    private readonly bool[] _scaleLocks = new bool[3];
    private readonly Dictionary<int, Vector3> _ikPins = new();
    private readonly Dictionary<int, IkLimbSetup> _ikLimbs = new();
    private readonly Dictionary<int, Vector3> _lastIkBend = new();
    private ModelScene? _limbBendHintScene;
    private readonly Dictionary<int, Vector3> _limbBendHints = new();
    private readonly Dictionary<int, IkSolveCacheEntry> _ikSolveCache = new();
    private readonly Dictionary<int, IkWarmStart> _ikWarmStart = new();
    private sealed class IkSolveCacheEntry
    {
        public long Key;
        public Dictionary<int, Quaternion> Rot = new();
    }
    private sealed class IkWarmStart
    {
        public int Frame;
        public Vector3 Target;
        public Dictionary<int, Quaternion> Rot = new();
    }
    private readonly Dictionary<int, Vector3> _jointMinDeg = new();
    private readonly Dictionary<int, Vector3> _jointMaxDeg = new();
    private int _ikChainLength = 2;
    private bool _bypassSplineSolver;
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
    public AnimationData Animation => _rootAnimation;
    public AnimationData RootAnimation => _rootAnimation;
    public IReadOnlyList<AnimationData> Clips => _clips;
    public IReadOnlyList<AnimationData> GeneratedClips => _generatedClips;
    public int ActiveClipIndex => _activeClipIndex;
    public IReadOnlyList<AnimationLayerData> Layers => _rootAnimation.Layers;
    public int ActiveLayerIndex => _activeLayerIndex;
    public IReadOnlyList<AnimationEventData> Events => _rootAnimation.Events;
    public IReadOnlyList<AnimationMarkerData> Markers => _rootAnimation.Markers;
    public IReadOnlyList<AnimationConstraintData> Constraints => _rootAnimation.Constraints;

    /// <summary>Hides rows of nodes that are neither skinned bones nor ancestors of one.</summary>
    public bool HideNonDeformBones
    {
        get => _hideNonDeform;
        set { _hideNonDeform = value; }
    }

    /// <summary>When true the property rows of FBX transform helper bones ($AssimpFbx$) are hidden.</summary>
    public bool HideAuxHelperBones { get; set; }

    /// <summary>When true the property list shows Position, Rotation and Scale rows of every pose bone,
    /// even when the clip has no keys for that property yet (editor view, off by default).</summary>
    public bool ShowAllBoneProperties { get; set; }

    /// <summary>Extra bone nodes listed by the editor when <see cref="ShowAllBoneProperties"/> is on
    /// (humanoid, animated and skinned bones). Null lists every node of the scene.</summary>
    public IReadOnlyCollection<int>? ExtraBoneRows { get; set; }
    public IReadOnlyList<AnimationKeyRef> SelectedKeys => _selection;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool CanPaste => _clipboard.Count > 0;

    public AnimationEditSession(ModelScene? scene, AnimationData animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        _scene = scene;
        _rootAnimation = AnimationCloner.Clone(animation);
        _animation = _rootAnimation;
        _clips.Add(_rootAnimation);
        Fps = ResolveFps(animation);
        _tps = animation.TicksPerSecond > 1e-9 ? animation.TicksPerSecond : Fps;
        LastFrame = Math.Max(1, (int)Math.Ceiling(_animation.Duration * Fps - 1e-6));
        BuildDeformSet();
        ResetPose();
    }

    private static double ResolveFps(AnimationData animation)
    {
        double fps = animation.Fps > 0 ? animation.Fps : animation.TicksPerSecond >= 1 ? Math.Round(animation.TicksPerSecond) : 30;
        return double.IsFinite(fps) && fps > 0 ? Math.Clamp(Math.Round(fps), 1, 240) : 30;
    }

    /// <summary>Loop flag of the clip, used by the Animation Editor preview.</summary>
    private bool _rangeEnabled;
    private int _rangeStart;
    private int _rangeEnd = int.MaxValue;

    /// <summary>When true, the timeline cursor, playback and preview stay inside the playback range.</summary>
    public bool PlaybackRangeEnabled
    {
        get => _rangeEnabled;
        set
        {
            if (_rangeEnabled == value) return;
            _rangeEnabled = value;
            ClampCurrentToRange();
        }
    }

    /// <summary>First frame of the playback range (inside the clip).</summary>
    public int PlaybackRangeStart
    {
        get => Math.Clamp(_rangeStart, 0, LastFrame);
        set
        {
            int start = Math.Clamp(value, 0, LastFrame);
            int end = PlaybackRangeEnd;
            if (end < start) end = start;
            _rangeStart = start;
            _rangeEnd = end;
            ClampCurrentToRange();
        }
    }

    /// <summary>Last frame of the playback range (inside the clip, not before the start).</summary>
    public int PlaybackRangeEnd
    {
        get => _rangeEnd == int.MaxValue ? LastFrame : Math.Clamp(_rangeEnd, 0, LastFrame);
        set
        {
            int end = Math.Clamp(value, 0, LastFrame);
            int start = PlaybackRangeStart;
            if (end < start) end = start;
            _rangeStart = start;
            _rangeEnd = end;
            ClampCurrentToRange();
        }
    }

    /// <summary>Sets both range frames inside the clip; if they are reversed they are swapped.</summary>
    public void SetPlaybackRange(int start, int end)
    {
        int a = Math.Clamp(start, 0, LastFrame);
        int b = Math.Clamp(end, 0, LastFrame);
        if (a > b) (a, b) = (b, a);
        _rangeStart = a;
        _rangeEnd = b;
        ClampCurrentToRange();
    }

    private void ClampCurrentToRange()
    {
        if (!_rangeEnabled) return;
        int start = PlaybackRangeStart;
        int end = PlaybackRangeEnd;
        int clamped = Math.Clamp(CurrentFrame, start, end);
        if (clamped == CurrentFrame) return;
        CurrentFrame = clamped;
        ResetPose();
    }

    /// <summary>Advances the frame cursor one frame for playback, staying inside the playback range when enabled.
    /// Wraps to the start with loop; otherwise stops at the end and returns false.</summary>
    public bool AdvancePlaybackFrame(bool loop)
    {
        int start = _rangeEnabled ? PlaybackRangeStart : 0;
        int end = _rangeEnabled ? PlaybackRangeEnd : LastFrame;
        int current = Math.Clamp(CurrentFrame, start, end);
        if (current >= end)
        {
            if (!loop)
            {
                SetCurrentFrame(end);
                return false;
            }
            SetCurrentFrame(start);
            return true;
        }
        SetCurrentFrame(current + 1);
        return true;
    }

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
        _rangeStart = Math.Clamp(_rangeStart, 0, LastFrame);
        if (_rangeEnd != int.MaxValue) _rangeEnd = Math.Clamp(Math.Max(_rangeEnd, _rangeStart), 0, LastFrame);
        CurrentFrame = Math.Clamp((int)Math.Round(seconds * Fps), 0, LastFrame);
        if (_rangeEnabled) CurrentFrame = Math.Clamp(CurrentFrame, PlaybackRangeStart, PlaybackRangeEnd);
        _selection.Clear();
        HasChanges = true;
        ResetPose();
    }

    /// <summary>Reloads the clip timing (FPS and last frame) after undo or redo restored another animation state.</summary>
    private void SyncClipTiming()
    {
        Fps = ResolveFps(_rootAnimation);
        _tps = _rootAnimation.TicksPerSecond > 1e-9 ? _rootAnimation.TicksPerSecond : Fps;
        LastFrame = Math.Max(1, (int)Math.Ceiling(_rootAnimation.Duration * Fps - 1e-6));
        _rangeStart = Math.Clamp(_rangeStart, 0, LastFrame);
        if (_rangeEnd != int.MaxValue) _rangeEnd = Math.Clamp(Math.Max(_rangeEnd, _rangeStart), 0, LastFrame);
        CurrentFrame = Math.Clamp(CurrentFrame, 0, LastFrame);
        if (_rangeEnabled) CurrentFrame = Math.Clamp(CurrentFrame, PlaybackRangeStart, PlaybackRangeEnd);
    }

    public void SetCurrentFrame(int frame)
    {
        int lo = 0, hi = LastFrame;
        if (_rangeEnabled)
        {
            lo = PlaybackRangeStart;
            hi = PlaybackRangeEnd;
        }
        int clamped = Math.Clamp(frame, lo, hi);
        if (clamped == CurrentFrame) return;
        CurrentFrame = clamped;
        ResetPose();
    }

    /// <summary>Frame number of a key time in animation ticks.</summary>
    public int FrameOfTime(double timeTicks) => (int)Math.Round(timeTicks * Fps / _tps);

    /// <summary>Animation tick time of a frame position (also valid for fractional frames).</summary>
    public double TickAtFrame(double frame) => frame * _tps / Fps;

    private double TickOfFrame(int frame) => TickAtFrame(frame);

    /// <summary>Returns one row per animated property, in channel order and Position, Rotation, Scale order.
    /// With <see cref="ShowAllBoneProperties"/> it lists Position, Rotation and Scale for every pose bone,
    /// including properties that have no keys yet.</summary>
    public IReadOnlyList<AnimationPropertyRow> Rows()
    {
        var rows = new List<AnimationPropertyRow>();
        if (!ShowAllBoneProperties)
        {
            foreach (var ch in _animation.Channels)
            {
                if (ch.NodeIndex < 0) continue;
                if (_hideNonDeform && _deformNodes.Count > 0 && !_deformNodes.Contains(ch.NodeIndex)) continue;
                if (HideAuxHelperBones && _scene != null && ch.NodeIndex < _scene.Nodes.Count && IsTransformHelperNode(_scene.Nodes[ch.NodeIndex])) continue;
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
        var nodeOrder = new List<int>();
        var seenNodes = new HashSet<int>();
        var channels = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in _animation.Channels)
        {
            if (ch.NodeIndex < 0 || !channels.TryAdd(ch.NodeIndex, ch)) continue;
            if (seenNodes.Add(ch.NodeIndex)) nodeOrder.Add(ch.NodeIndex);
        }
        IEnumerable<int> extras = ExtraBoneRows ?? (_scene != null
            ? Enumerable.Range(0, _scene.Nodes.Count)
            : Enumerable.Empty<int>());
        foreach (int nodeIndex in extras)
        {
            if (nodeIndex < 0) continue;
            if (_scene != null && nodeIndex >= _scene.Nodes.Count) continue;
            if (!seenNodes.Add(nodeIndex)) continue;
            nodeOrder.Add(nodeIndex);
        }
        foreach (int nodeIndex in nodeOrder)
        {
            if (_scene != null && nodeIndex >= _scene.Nodes.Count) continue;
            if (_scene != null && HideAuxHelperBones && IsTransformHelperNode(_scene.Nodes[nodeIndex])) continue;
            if (_scene != null && _hideNonDeform && _deformNodes.Count > 0 && !_deformNodes.Contains(nodeIndex)) continue;
            string name = _scene != null ? _scene.Nodes[nodeIndex].Name : $"Bone {nodeIndex}";
            channels.TryGetValue(nodeIndex, out var ch);
            rows.Add(new AnimationPropertyRow
            {
                NodeIndex = nodeIndex,
                NodeName = name,
                Kind = AnimationPropertyKind.Position,
                Frames = ch != null && ch.PositionKeys.Length > 0 ? FramesOf(ch.PositionKeys) : Array.Empty<int>()
            });
            rows.Add(new AnimationPropertyRow
            {
                NodeIndex = nodeIndex,
                NodeName = name,
                Kind = AnimationPropertyKind.Rotation,
                Frames = ch != null && AnimationSampler.HasRotation(ch)
                    ? (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                        ? FramesOf(ch.EulerKeys)
                        : FramesOfTimes(ch.RotationKeys))
                    : Array.Empty<int>()
            });
            rows.Add(new AnimationPropertyRow
            {
                NodeIndex = nodeIndex,
                NodeName = name,
                Kind = AnimationPropertyKind.Scale,
                Frames = ch != null && ch.ScalingKeys.Length > 0 ? FramesOf(ch.ScalingKeys) : Array.Empty<int>()
            });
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

    /// <summary>Replaces the selection with the given existing keys.</summary>
    public void SetSelection(IEnumerable<AnimationKeyRef> keys)
    {
        _selection.Clear();
        foreach (var key in keys)
            if (KeyExists(key) && !_selection.Contains(key)) _selection.Add(key);
    }

    /// <summary>Starts one undo group (for example a mouse drag). All edits until <see cref="EndEditGroup"/> share
    /// one undo entry; the snapshot is taken only when the first edit happens. Groups can be nested.</summary>
    public void BeginEditGroup()
    {
        _editGroupDepth++;
        if (_editGroupDepth != 1) return;
        _editGroupSnapshotTaken = false;
        // Capture the full state at the start of the gesture: IK handles change the limb target before the
        // solver writes its first key, so a lazy snapshot would store the already moved target.
        _editGroupSnapshot = CaptureCompleteUndoState();
    }

    /// <summary>Ends one undo group.</summary>
    public void EndEditGroup()
    {
        if (_editGroupDepth <= 0) return;
        _editGroupDepth--;
        if (_editGroupDepth == 0)
        {
            _editGroupSnapshotTaken = false;
            _editGroupSnapshot = null;
        }
    }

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

    /// <summary>Selects every key at one frame across all rows (master key). With add, keeps the current
    /// selection. Returns the number of keys at that frame.</summary>
    public int SelectKeysAtFrame(int frame, bool add)
    {
        if (!add) _selection.Clear();
        int count = 0;
        foreach (var row in Rows())
        {
            if (Array.BinarySearch(row.Frames, frame) < 0) continue;
            var key = new AnimationKeyRef(row.NodeIndex, row.Kind, frame);
            if (!_selection.Contains(key)) _selection.Add(key);
            count++;
        }
        return count;
    }

    /// <summary>Selects every key of one curve between two keys of the same row (inclusive). With add, keeps the
    /// current selection. Returns the number of selected keys.</summary>
    public int SelectKeyRange(AnimationKeyRef anchor, AnimationKeyRef target, bool add)
    {
        if (!KeyExists(target)) return _selection.Count;
        if (anchor.NodeIndex != target.NodeIndex || anchor.Kind != target.Kind || !KeyExists(anchor))
        {
            SelectKey(target, add);
            return _selection.Count;
        }
        if (!add) _selection.Clear();
        int lo = Math.Min(anchor.Frame, target.Frame);
        int hi = Math.Max(anchor.Frame, target.Frame);
        var row = Rows().FirstOrDefault(r => r.NodeIndex == target.NodeIndex && r.Kind == target.Kind);
        if (row != null)
        {
            foreach (int frame in row.Frames)
            {
                if (frame < lo || frame > hi) continue;
                var key = new AnimationKeyRef(target.NodeIndex, target.Kind, frame);
                if (!_selection.Contains(key)) _selection.Add(key);
            }
        }
        return _selection.Count;
    }

    /// <summary>Selects every key of every row and returns the number of selected keys.</summary>
    public int SelectAllKeys()
    {
        _selection.Clear();
        foreach (var row in Rows())
            foreach (int frame in row.Frames)
                _selection.Add(new AnimationKeyRef(row.NodeIndex, row.Kind, frame));
        return _selection.Count;
    }

    // ------------------------------------------------------------------ Edits

    /// <summary>Adds a key at the given frame with the value sampled from the current curve. When the
    /// property has no channel or no keys yet, a channel is created with the rest value at that frame.</summary>
    public bool AddKey(int nodeIndex, AnimationPropertyKind kind, int frame)
    {
        if (frame < 0 || frame > LastFrame) return false;
        if (_scene != null && (nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count)) return false;
        var ch = FindChannel(nodeIndex);
        var node = _scene != null ? _scene.Nodes[nodeIndex] : null;
        if (ch == null && node == null) return false;
        double tick = TickOfFrame(frame);
        switch (kind)
        {
            case AnimationPropertyKind.Position:
            {
                if (ch == null) { ch = new AnimationChannelData { NodeIndex = nodeIndex }; _animation.Channels.Add(ch); }
                if (HasVectorFrame(ch.PositionKeys, frame)) return false;
                if (ch.PositionKeys.Length == 0)
                {
                    Vector3 value = _hasPose && nodeIndex >= 0 && nodeIndex < _workPos.Length
                        ? _workPos[nodeIndex]
                        : node?.BasePosition ?? Vector3.Zero;
                    PushUndo();
                    ch.PositionKeys = new[] { new VectorKeyData { Time = tick, Value = value } };
                    break;
                }
                Vector3 sampled = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                var key = MakeVectorKey(ch.PositionKeys, tick, sampled, t => AnimationSampler.SampleVector(ch.PositionKeys, t));
                PushUndo();
                ch.PositionKeys = InsertSorted(ch.PositionKeys, key);
                break;
            }
            case AnimationPropertyKind.Scale:
            {
                if (ch == null) { ch = new AnimationChannelData { NodeIndex = nodeIndex }; _animation.Channels.Add(ch); }
                if (HasVectorFrame(ch.ScalingKeys, frame)) return false;
                if (ch.ScalingKeys.Length == 0)
                {
                    Vector3 value = _hasPose && nodeIndex >= 0 && nodeIndex < _workScale.Length
                        ? _workScale[nodeIndex]
                        : node?.BaseScale ?? Vector3.One;
                    PushUndo();
                    ch.ScalingKeys = new[] { new VectorKeyData { Time = tick, Value = value } };
                    break;
                }
                Vector3 sampled = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
                var key = MakeVectorKey(ch.ScalingKeys, tick, sampled, t => AnimationSampler.SampleVector(ch.ScalingKeys, t));
                PushUndo();
                ch.ScalingKeys = InsertSorted(ch.ScalingKeys, key);
                break;
            }
            case AnimationPropertyKind.Rotation:
            {
                if (ch == null) { ch = new AnimationChannelData { NodeIndex = nodeIndex }; _animation.Channels.Add(ch); }
                if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                {
                    if (HasVectorFrame(ch.EulerKeys, frame)) return false;
                    Vector3 value = AnimationSampler.SampleVector(ch.EulerKeys, tick);
                    var key = MakeVectorKey(ch.EulerKeys, tick, value, t => AnimationSampler.SampleVector(ch.EulerKeys, t));
                    PushUndo();
                    ch.EulerKeys = InsertSorted(ch.EulerKeys, key);
                }
                else if (!AnimationSampler.HasRotation(ch))
                {
                    Quaternion value = _hasPose && nodeIndex >= 0 && nodeIndex < _workRot.Length
                        ? _workRot[nodeIndex]
                        : node?.BaseRotation ?? Quaternion.Identity;
                    PushUndo();
                    ch.RotationMode = RotationMode.Euler;
                    ch.EulerKeys = new[] { new VectorKeyData { Time = tick, Value = AnimationSampler.ToEuler(value) } };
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

    /// <summary>Starts a drag of the selected keys. While the drag is active, <see cref="PreviewMoveSelectedKeys"/> moves
    /// keys without losing the keys they pass over: only a key under the mouse at drop stays overwritten.</summary>
    public void BeginKeyMove()
    {
        var origin = new KeyMoveOrigin();
        foreach (var key in _selection)
            if (KeyExists(key)) origin.Keys.Add(key);
        if (origin.Keys.Count == 0)
        {
            _keyMove = null;
            return;
        }
        foreach (var group in origin.Keys.GroupBy(k => (k.NodeIndex, k.Kind)))
        {
            var ch = FindChannel(group.Key.NodeIndex);
            if (ch == null) continue;
            origin.Channels[group.Key] = SnapshotChannelKeys(ch, group.Key.Kind);
        }
        _keyMove = origin;
    }

    /// <summary>Moves the dragged keys to their original frame plus <paramref name="deltaFrames"/> frames. Every call
    /// restores the channels from the drag start first, so keys passed over during the drag come back. Returns the
    /// applied delta (clamped to the clip).</summary>
    public int PreviewMoveSelectedKeys(int deltaFrames)
    {
        var origin = _keyMove;
        if (origin == null || origin.Keys.Count == 0) return 0;
        foreach (var pair in origin.Channels)
        {
            var ch = FindChannel(pair.Key.NodeIndex);
            if (ch != null) RestoreChannelKeys(ch, pair.Key.Kind, pair.Value);
        }
        int min = origin.Keys.Min(k => k.Frame);
        int max = origin.Keys.Max(k => k.Frame);
        int delta = deltaFrames;
        if (min + delta < 0) delta = -min;
        if (max + delta > LastFrame) delta = LastFrame - max;
        if (delta == 0)
        {
            RestoreKeyMoveSelection(origin, 0);
            origin.AppliedDelta = 0;
            AfterEdit();
            return 0;
        }
        if (!origin.UndoPushed)
        {
            PushUndo();
            origin.UndoPushed = true;
        }
        foreach (var group in origin.Keys.GroupBy(k => (k.NodeIndex, k.Kind)))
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
                        ch.EulerKeys = MoveVectorFrames(ch.EulerKeys, frames, delta);
                    else
                    {
                        ch.RotationKeys = MoveQuaternionFrames(ch.RotationKeys, frames, delta);
                        if (ch.ProgressionKeys.Length > 0)
                            ch.ProgressionKeys = MoveScalarFrames(ch.ProgressionKeys, frames, delta);
                    }
                    break;
            }
        }
        RestoreKeyMoveSelection(origin, delta);
        origin.AppliedDelta = delta;
        AfterEdit();
        return delta;
    }

    private void RestoreKeyMoveSelection(KeyMoveOrigin origin, int delta)
    {
        _selection.Clear();
        foreach (var key in origin.Keys)
        {
            var moved = key with { Frame = key.Frame + delta };
            if (KeyExists(moved)) _selection.Add(moved);
        }
    }

    /// <summary>Number of frames the selected keys are away from their drag start (0 when no drag is active).</summary>
    public int KeyMoveDelta => _keyMove?.AppliedDelta ?? 0;

    public bool IsKeyMoveActive => _keyMove != null;

    /// <summary>Ends the key drag and keeps the result: keys under the drop point are overwritten, every key passed
    /// over during the drag stays in the clip.</summary>
    public void EndKeyMove() => _keyMove = null;

    /// <summary>Cancels the key drag and puts every key back where it was.</summary>
    public void CancelKeyMove()
    {
        var origin = _keyMove;
        if (origin == null) return;
        foreach (var pair in origin.Channels)
        {
            var ch = FindChannel(pair.Key.NodeIndex);
            if (ch != null) RestoreChannelKeys(ch, pair.Key.Kind, pair.Value);
        }
        _selection.Clear();
        foreach (var key in origin.Keys)
            if (KeyExists(key)) _selection.Add(key);
        _keyMove = null;
        AfterEdit();
    }

    private static ChannelKeySnapshot SnapshotChannelKeys(AnimationChannelData ch, AnimationPropertyKind kind)
    {
        var snapshot = new ChannelKeySnapshot();
        switch (kind)
        {
            case AnimationPropertyKind.Position:
                snapshot.Position = ch.PositionKeys.Select(AnimationCloner.CloneKey).ToArray();
                break;
            case AnimationPropertyKind.Scale:
                snapshot.Scaling = ch.ScalingKeys.Select(AnimationCloner.CloneKey).ToArray();
                break;
            case AnimationPropertyKind.Rotation:
                // A rotation edit can touch the quaternion curve, the Euler curve or the progression curve.
                snapshot.Rotation = ch.RotationKeys.Select(AnimationCloner.CloneKey).ToArray();
                snapshot.Euler = ch.EulerKeys.Select(AnimationCloner.CloneKey).ToArray();
                snapshot.Progression = ch.ProgressionKeys.Select(AnimationCloner.CloneKey).ToArray();
                break;
        }
        return snapshot;
    }

    private static void RestoreChannelKeys(AnimationChannelData ch, AnimationPropertyKind kind, ChannelKeySnapshot snapshot)
    {
        switch (kind)
        {
            case AnimationPropertyKind.Position:
                if (snapshot.Position != null) ch.PositionKeys = snapshot.Position.Select(AnimationCloner.CloneKey).ToArray();
                break;
            case AnimationPropertyKind.Scale:
                if (snapshot.Scaling != null) ch.ScalingKeys = snapshot.Scaling.Select(AnimationCloner.CloneKey).ToArray();
                break;
            case AnimationPropertyKind.Rotation:
                if (snapshot.Rotation != null) ch.RotationKeys = snapshot.Rotation.Select(AnimationCloner.CloneKey).ToArray();
                if (snapshot.Euler != null) ch.EulerKeys = snapshot.Euler.Select(AnimationCloner.CloneKey).ToArray();
                if (snapshot.Progression != null) ch.ProgressionKeys = snapshot.Progression.Select(AnimationCloner.CloneKey).ToArray();
                break;
        }
    }

    /// <summary>Copies the selected keys to the clipboard with times relative to the first selected frame.</summary>
    public int CopySelectedKeys()
    {
        var existing = _selection.Where(KeyExists).ToList();
        _clipboard.Clear();
        if (existing.Count == 0) return 0;
        _clipboard.AddRange(BuildClipKeys(existing));
        return _clipboard.Count;
    }

    /// <summary>Duplicates the selected keys shifted by <paramref name="deltaFrames"/> frames (when 0 or negative,
    /// the copy starts right after the last selected frame) and selects the new keys. Returns how many were added.</summary>
    public int DuplicateSelectedKeys(int deltaFrames = 0)
    {
        var existing = _selection.Where(KeyExists).ToList();
        if (existing.Count == 0) return 0;
        int min = existing.Min(k => k.Frame);
        int max = existing.Max(k => k.Frame);
        int delta = deltaFrames > 0 ? deltaFrames : max - min + 1;
        var clips = BuildClipKeys(existing);
        int baseFrame = min + delta;
        bool possible = clips.Any(c => baseFrame + c.RelativeFrame >= 0 && baseFrame + c.RelativeFrame <= LastFrame &&
                                        FindChannel(c.NodeIndex) != null);
        if (!possible) return 0;
        PushUndo();
        var pasted = InsertClipKeys(clips, baseFrame);
        if (pasted.Count == 0)
        {
            // Nothing landed inside the clip: undo the empty snapshot.
            if (_undo.Count > 0) _undo.Pop();
            return 0;
        }
        _selection.Clear();
        _selection.AddRange(pasted);
        AfterEdit();
        return pasted.Count;
    }

    private List<ClipKey> BuildClipKeys(List<AnimationKeyRef> existing)
    {
        var clips = new List<ClipKey>();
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
                    if (key != null) clips.Add(ClipFromVector(keyRef, key, min));
                    break;
                }
                case AnimationPropertyKind.Scale:
                {
                    var key = FindVectorKeyAtFrame(ch.ScalingKeys, keyRef.Frame);
                    if (key != null) clips.Add(ClipFromVector(keyRef, key, min));
                    break;
                }
                case AnimationPropertyKind.Rotation:
                    if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0)
                    {
                        var key = FindVectorKeyAtFrame(ch.EulerKeys, keyRef.Frame);
                        if (key != null) clips.Add(ClipFromVector(keyRef, key, min));
                    }
                    else
                    {
                        var key = FindQuaternionKeyAtFrame(ch.RotationKeys, keyRef.Frame);
                        if (key != null)
                        {
                            clips.Add(new ClipKey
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
        return clips;
    }

    /// <summary>True when there are copied keys to paste.</summary>
    public bool HasClipboard => _clipboard.Count > 0;

    /// <summary>Pastes the copied keys into another row or bone at <paramref name="baseFrame"/> (current frame by
    /// default), keeping their relative frames. Position and Scale copy between each other; rotation keys convert
    /// between Euler and quaternion to match the target channel. Missing channels are created. Selects the pasted
    /// keys and returns how many were added.</summary>
    public int PasteKeysToRow(int nodeIndex, AnimationPropertyKind kind, int baseFrame = int.MinValue)
    {
        if (_clipboard.Count == 0 || _scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return 0;
        if (baseFrame == int.MinValue) baseFrame = CurrentFrame;
        if (baseFrame < 0 || baseFrame > LastFrame) return 0;
        bool targetRotation = kind == AnimationPropertyKind.Rotation;
        var clips = new List<ClipKey>();
        foreach (var clip in _clipboard)
        {
            int frame = baseFrame + clip.RelativeFrame;
            if (frame < 0 || frame > LastFrame) continue;
            if (clip.Kind == AnimationPropertyKind.Rotation)
            {
                if (!targetRotation) continue;
            }
            else if (targetRotation)
            {
                continue;
            }
            var copy = CloneClip(clip);
            copy.NodeIndex = nodeIndex;
            copy.Kind = kind;
            clips.Add(copy);
        }
        if (clips.Count == 0) return 0;
        var existing = FindChannel(nodeIndex);
        bool targetEuler = false;
        if (targetRotation)
        {
            bool hasEuler = existing != null && (existing.RotationMode == RotationMode.Euler || existing.EulerKeys.Length > 0);
            bool hasQuat = existing != null && existing.RotationKeys.Length > 0;
            bool sourceEuler = clips.Any(c => !c.IsQuaternion);
            targetEuler = hasEuler || (!hasQuat && sourceEuler);
            foreach (var clip in clips) ConvertClipRotation(clip, targetEuler);
        }
        PushUndo();
        var ch = FindChannel(nodeIndex);
        if (ch == null)
        {
            ch = new AnimationChannelData { NodeIndex = nodeIndex };
            _animation.Channels.Add(ch);
        }
        if (targetRotation && targetEuler) ch.RotationMode = RotationMode.Euler;
        var pasted = InsertClipKeys(clips, baseFrame);
        if (pasted.Count == 0)
        {
            if (_undo.Count > 0) _undo.Pop();
            return 0;
        }
        _selection.Clear();
        _selection.AddRange(pasted);
        AfterEdit();
        return pasted.Count;
    }

    /// <summary>Mirrors the selected keys onto the paired left/right bones (by name or rest symmetry) at the same
    /// frames. Each key takes its value from the model-space mirrored pose at that frame; unpaired and center
    /// bones are mirrored in place. Missing target keys and channels are created. Selects the new keys and returns
    /// how many were written.</summary>
    public int MirrorSelectedKeys(int frameOffset = 0)
    {
        if (_scene == null) return 0;
        var existing = _selection.Where(KeyExists).ToList();
        if (existing.Count == 0) return 0;
        int n = _scene.Nodes.Count;
        var order = AnimationRetargeter.TopologicalOrder(_scene);
        var restLocal = new Matrix4x4[n];
        foreach (int i in order)
        {
            var node = _scene.Nodes[i];
            restLocal[i] = Matrix4x4.CreateScale(node.BaseScale) * Matrix4x4.CreateFromQuaternion(QuatSafe(node.BaseRotation)) * Matrix4x4.CreateTranslation(node.BasePosition);
        }
        var restWorld = new Matrix4x4[n];
        foreach (int i in order)
        {
            int parent = _scene.Nodes[i].Parent;
            restWorld[i] = parent >= 0 && parent < n ? restLocal[i] * restWorld[parent] : restLocal[i];
        }
        var partners = BuildMirrorPartners(restWorld);
        var channels = new AnimationChannelData?[n];
        foreach (var ch in _animation.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < n) channels[ch.NodeIndex] = ch;
        var clips = new List<ClipKey>();
        foreach (var group in existing.GroupBy(k => k.Frame))
        {
            int frame = group.Key;
            double tick = TickOfFrame(frame);
            var pose = new PoseData();
            for (int i = 0; i < n; i++)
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
                pose.Bones[i] = new BoneLocalPose { Position = p, Rotation = QuatSafe(r), Scale = s };
            }
            var mirrored = MirrorPose(pose);
            foreach (var keyRef in group)
            {
                int targetNode = partners[keyRef.NodeIndex];
                if (targetNode < 0 || targetNode >= n) continue;
                if (!mirrored.Bones.TryGetValue(targetNode, out var targetPose)) continue;
                var one = BuildClipKeys(new List<AnimationKeyRef> { keyRef });
                if (one.Count == 0) continue;
                var clip = CloneClip(one[0]);
                clip.NodeIndex = targetNode;
                clip.Kind = keyRef.Kind;
                clip.RelativeFrame = frame + frameOffset;
                if (keyRef.Kind == AnimationPropertyKind.Position)
                {
                    clip.Vector = targetPose.Position;
                    clip.InTangent = MirrorLocalTangent(clip.InTangent);
                    clip.OutTangent = MirrorLocalTangent(clip.OutTangent);
                }
                else if (keyRef.Kind == AnimationPropertyKind.Scale)
                {
                    clip.Vector = targetPose.Scale;
                }
                else
                {
                    var targetCh = FindChannel(targetNode);
                    bool hasEuler = targetCh != null && (targetCh.RotationMode == RotationMode.Euler || targetCh.EulerKeys.Length > 0);
                    bool hasQuat = targetCh != null && targetCh.RotationKeys.Length > 0;
                    bool sourceEuler = !clip.IsQuaternion;
                    bool targetEuler = hasEuler || (!hasQuat && sourceEuler);
                    Quaternion q = QuatSafe(targetPose.Rotation);
                    if (targetEuler)
                    {
                        clip.IsQuaternion = false;
                        clip.Vector = AnimationSampler.ToEuler(q);
                        if (sourceEuler)
                        {
                            clip.InTangent = new Vector3(clip.InTangent.X, -clip.InTangent.Y, -clip.InTangent.Z);
                            clip.OutTangent = new Vector3(clip.OutTangent.X, -clip.OutTangent.Y, -clip.OutTangent.Z);
                        }
                        else
                        {
                            clip.InTangent = Vector3.Zero;
                            clip.OutTangent = Vector3.Zero;
                            clip.InWeight = clip.OutWeight = 1f;
                            if (clip.Interpolation == KeyInterpolation.Cubic) clip.Interpolation = KeyInterpolation.Linear;
                        }
                    }
                    else
                    {
                        clip.IsQuaternion = true;
                        clip.Rotation = q;
                        clip.InTangent = Vector3.Zero;
                        clip.OutTangent = Vector3.Zero;
                        clip.InWeight = clip.OutWeight = 1f;
                        if (clip.Interpolation == KeyInterpolation.Cubic) clip.Interpolation = KeyInterpolation.Linear;
                    }
                }
                clips.Add(clip);
            }
        }
        if (clips.Count == 0) return 0;
        PushUndo();
        foreach (var clip in clips)
        {
            var ch = FindChannel(clip.NodeIndex);
            if (ch == null)
            {
                ch = new AnimationChannelData { NodeIndex = clip.NodeIndex };
                _animation.Channels.Add(ch);
            }
            if (clip.Kind == AnimationPropertyKind.Rotation && !clip.IsQuaternion) ch.RotationMode = RotationMode.Euler;
        }
        var inserted = InsertClipKeys(clips, 0);
        if (inserted.Count == 0)
        {
            if (_undo.Count > 0) _undo.Pop();
            return 0;
        }
        _selection.Clear();
        _selection.AddRange(inserted);
        AfterEdit();
        return inserted.Count;
    }

    private static ClipKey CloneClip(ClipKey c) => new()
    {
        NodeIndex = c.NodeIndex,
        Kind = c.Kind,
        RelativeFrame = c.RelativeFrame,
        IsQuaternion = c.IsQuaternion,
        Vector = c.Vector,
        Rotation = c.Rotation,
        Interpolation = c.Interpolation,
        InTangent = c.InTangent,
        OutTangent = c.OutTangent,
        InWeight = c.InWeight,
        OutWeight = c.OutWeight
    };

    private static void ConvertClipRotation(ClipKey clip, bool targetEuler)
    {
        if (targetEuler)
        {
            if (!clip.IsQuaternion) return;
            clip.IsQuaternion = false;
            clip.Vector = AnimationSampler.ToEuler(QuatSafe(clip.Rotation));
            clip.InTangent = Vector3.Zero;
            clip.OutTangent = Vector3.Zero;
            clip.InWeight = clip.OutWeight = 1f;
            if (clip.Interpolation == KeyInterpolation.Cubic) clip.Interpolation = KeyInterpolation.Linear;
        }
        else
        {
            if (clip.IsQuaternion) return;
            clip.IsQuaternion = true;
            clip.Rotation = QuatSafe(AnimationSampler.FromEuler(clip.Vector));
            clip.InTangent = Vector3.Zero;
            clip.OutTangent = Vector3.Zero;
            clip.InWeight = clip.OutWeight = 1f;
            if (clip.Interpolation == KeyInterpolation.Cubic) clip.Interpolation = KeyInterpolation.Linear;
        }
    }

    private static Vector3 MirrorLocalTangent(Vector3 t) => new(-t.X, t.Y, t.Z);

    /// <summary>Pastes the clipboard at the current frame and selects the pasted keys.</summary>
    public int PasteAtCursor()
    {
        if (_clipboard.Count == 0) return 0;
        int frame = CurrentFrame;
        bool possible = _clipboard.Any(c => frame + c.RelativeFrame >= 0 && frame + c.RelativeFrame <= LastFrame &&
                                            FindChannel(c.NodeIndex) != null);
        if (!possible) return 0;
        PushUndo();
        var pasted = InsertClipKeys(_clipboard, frame);
        _selection.Clear();
        _selection.AddRange(pasted);
        AfterEdit();
        return pasted.Count;
    }

    private List<AnimationKeyRef> InsertClipKeys(List<ClipKey> clips, int frame)
    {
        var pasted = new List<AnimationKeyRef>();
        foreach (var clip in clips)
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
                    if (ch.RotationMode == RotationMode.Euler)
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
        return pasted;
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

    /// <summary>Converts a quaternion rotation channel of one bone to Euler keys so the curve view can show and
    /// edit it. The pose stays the same at every key time. Returns true when the bone has a rotation curve.</summary>
    public bool EnsureEditableRotationCurve(int nodeIndex)
    {
        var ch = FindChannel(nodeIndex);
        if (ch == null) return false;
        if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0) return true;
        if (ch.RotationKeys.Length == 0) return false;
        var euler = new VectorKeyData[ch.RotationKeys.Length];
        bool hasPrev = false;
        Vector3 prevEuler = default;
        for (int i = 0; i < ch.RotationKeys.Length; i++)
        {
            var source = ch.RotationKeys[i];
            Vector3 value = AnimationSampler.ToEuler(source.Value);
            if (hasPrev) value = UnwrapEuler(value, prevEuler);
            prevEuler = value;
            hasPrev = true;
            var key = new VectorKeyData { Time = source.Time, Value = value };
            switch (source.Interpolation)
            {
                case KeyInterpolation.Step:
                    key.Interpolation = KeyInterpolation.Step;
                    break;
                case KeyInterpolation.Cubic:
                    key.Interpolation = KeyInterpolation.Cubic;
                    key.AutoTangent = true;
                    break;
                default:
                    key.Interpolation = KeyInterpolation.Linear;
                    break;
            }
            euler[i] = key;
        }
        ch.RotationMode = RotationMode.Euler;
        ch.EulerKeys = euler;
        return true;
    }

    /// <summary>Makes the curve of one bone property editable in the curve view. Existing keys are kept
    /// (quaternion rotation is converted to Euler keys as in <see cref="EnsureEditableRotationCurve"/>);
    /// when the property has no keys yet, a pose-neutral flat curve is created with the rest value at the
    /// first and last frame so later edits stay local to the edited frame. Does not mark changes or undo.</summary>
    public bool EnsureEditableCurve(int nodeIndex, AnimationPropertyKind kind)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        var ch = FindChannel(nodeIndex);
        if (kind == AnimationPropertyKind.Rotation && EnsureEditableRotationCurve(nodeIndex)) return true;
        if (ch != null)
        {
            if (kind == AnimationPropertyKind.Position && ch.PositionKeys.Length > 0) return true;
            if (kind == AnimationPropertyKind.Scale && ch.ScalingKeys.Length > 0) return true;
        }
        var node = _scene.Nodes[nodeIndex];
        if (ch == null)
        {
            ch = new AnimationChannelData { NodeIndex = nodeIndex };
            _animation.Channels.Add(ch);
        }
        double endTick = TickOfFrame(Math.Max(1, LastFrame));
        VectorKeyData[] FirstLast(Vector3 value) => new[]
        {
            new VectorKeyData { Time = 0, Value = value },
            new VectorKeyData { Time = endTick, Value = value }
        };
        switch (kind)
        {
            case AnimationPropertyKind.Position:
                if (ch.PositionKeys.Length == 0) ch.PositionKeys = FirstLast(node.BasePosition);
                return true;
            case AnimationPropertyKind.Scale:
                if (ch.ScalingKeys.Length == 0) ch.ScalingKeys = FirstLast(node.BaseScale);
                return true;
            case AnimationPropertyKind.Rotation:
                if (ch.RotationMode != RotationMode.Euler || ch.EulerKeys.Length == 0)
                {
                    ch.RotationMode = RotationMode.Euler;
                    ch.EulerKeys = FirstLast(AnimationSampler.ToEuler(node.BaseRotation));
                }
                return true;
            default:
                return false;
        }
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
                    if (!key.WeightedTangent)
                    {
                        key.InWeight = DefaultWeight;
                        key.OutWeight = DefaultWeight;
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

    /// <summary>Sets one tangent component and its weight (curve view handle drag in both axes). The key becomes
    /// cubic; it switches to Weight type when its weight changes. Returns false when nothing changed.</summary>
    public bool SetKeyTangentHandle(AnimationKeyRef keyRef, int axis, bool outgoing, float tangent, float weight)
    {
        if (axis < 0 || axis > 2 || !float.IsFinite(tangent) || !float.IsFinite(weight)) return false;
        weight = Math.Clamp(weight, MinWeight, MaxWeight);
        if (!TryGetCurveKey(keyRef, out var arr, out int index)) return false;
        var key = arr[index];
        bool needsCubic = key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent;
        float oldWeight = outgoing ? key.OutWeight : key.InWeight;
        float safeOld = float.IsFinite(oldWeight) ? Math.Clamp(oldWeight, MinWeight, MaxWeight) : DefaultWeight;
        float oldTangent = GetAxis(outgoing ? key.OutTangent : key.InTangent, axis);
        bool weightChanged = MathF.Abs(safeOld - weight) > 1e-4f;
        bool tangentChanged = MathF.Abs(oldTangent - tangent) > 1e-6f;
        if (!needsCubic && !tangentChanged && !weightChanged) return false;
        PushUndo();
        if (needsCubic)
        {
            Vector3 auto = AnimationSampler.AutoTangent(arr, index);
            key.InTangent = auto;
            key.OutTangent = auto;
            key.Interpolation = KeyInterpolation.Cubic;
            key.AutoTangent = false;
            key.InWeight = DefaultWeight;
            key.OutWeight = DefaultWeight;
            key.WeightedTangent = true;
        }
        if (tangentChanged || needsCubic)
        {
            if (outgoing) key.OutTangent = SetAxis(key.OutTangent, axis, tangent);
            else key.InTangent = SetAxis(key.InTangent, axis, tangent);
        }
        if (weightChanged || needsCubic)
        {
            if (outgoing) key.OutWeight = weight;
            else key.InWeight = weight;
            if (MathF.Abs(weight - 1f) > 1e-4f) key.WeightedTangent = true;
        }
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

    /// <summary>Sets the incoming and outgoing tangent weights of a key (0 to MaxWeight). The key switches to Weight type.</summary>
    public bool SetKeyWeights(AnimationKeyRef keyRef, float inWeight, float outWeight)
    {
        float iw = float.IsFinite(inWeight) ? Math.Clamp(inWeight, 0f, MaxWeight) : DefaultWeight;
        float ow = float.IsFinite(outWeight) ? Math.Clamp(outWeight, 0f, MaxWeight) : DefaultWeight;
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
            key.InWeight = DefaultWeight;
            key.OutWeight = DefaultWeight;
        }
        key.WeightedTangent = true;
        key.InWeight = iw;
        key.OutWeight = ow;
        AfterEdit();
        return true;
    }

    /// <summary>Moves one curve key to another frame, keeping its value, interpolation, tangents and weights.
    /// Returns false when the key does not exist, the frame is out of range, or another key already uses that frame.</summary>
    public bool SetKeyFrame(AnimationKeyRef keyRef, int newFrame)
    {
        if (newFrame < 0 || newFrame > LastFrame || newFrame == keyRef.Frame) return false;
        if (!TryGetCurveKey(keyRef, out var keys, out int index)) return false;
        if (keys.Any(k => FrameOfTime(k.Time) == newFrame)) return false;
        PushUndo();
        var moved = keys[index];
        moved.Time = TickOfFrame(newFrame);
        var list = keys.ToList();
        list.RemoveAt(index);
        list.Add(moved);
        list.Sort((a, b) => a.Time.CompareTo(b.Time));
        SetCurveKeys(keyRef, list.ToArray());
        int selected = _selection.IndexOf(keyRef);
        if (selected >= 0) _selection[selected] = keyRef with { Frame = newFrame };
        AfterEdit();
        return true;
    }

    /// <summary>Applies the values of the curve key window in one undo group: frame, axis value, tangents (in value
    /// units per second, already multiplied by the weight) and weights. Returns false without changing anything
    /// when the key does not exist, the frame is out of range or occupied, or a number is not valid. Tangents are
    /// only converted to Weight/Free when one of their values or weights actually changes, so a Linear, Step or
    /// Auto key keeps its type when only the frame or the value changes.</summary>
    public bool TryApplyKeyEdit(AnimationKeyRef keyRef, int newFrame, int axis, float value,
        float inTangentPerSecond, float outTangentPerSecond, float inWeight, float outWeight,
        bool editTangents, out AnimationKeyRef updatedKey)
    {
        updatedKey = keyRef;
        if (axis < 0 || axis > 2 || newFrame < 0 || newFrame > LastFrame || !float.IsFinite(value)) return false;
        if (!TryGetCurveKey(keyRef, out var keys, out int index)) return false;
        if (newFrame != keyRef.Frame && keys.Any(k => FrameOfTime(k.Time) == newFrame)) return false;
        if (editTangents && (!float.IsFinite(inTangentPerSecond) || !float.IsFinite(outTangentPerSecond) ||
            !float.IsFinite(inWeight) || !float.IsFinite(outWeight))) return false;
        var original = keys[index];
        double tps = Math.Max(1e-9, _tps);
        float origInWeight = SafeCurveWeight(original.InWeight);
        float origOutWeight = SafeCurveWeight(original.OutWeight);
        float origInPerSecond = GetAxis(original.InTangent, axis) * origInWeight * (float)tps;
        float origOutPerSecond = GetAxis(original.OutTangent, axis) * origOutWeight * (float)tps;
        float nextInWeight = editTangents ? Math.Clamp(inWeight, MinWeight, MaxWeight) : origInWeight;
        float nextOutWeight = editTangents ? Math.Clamp(outWeight, MinWeight, MaxWeight) : origOutWeight;
        bool frameChanged = newFrame != keyRef.Frame;
        bool valueChanged = MathF.Abs(GetAxis(original.Value, axis) - value) > 1e-6f;
        bool tangentsChanged = editTangents &&
            (MathF.Abs(origInPerSecond - inTangentPerSecond) > 1e-4f ||
             MathF.Abs(origOutPerSecond - outTangentPerSecond) > 1e-4f ||
             MathF.Abs(origInWeight - nextInWeight) > 1e-4f ||
             MathF.Abs(origOutWeight - nextOutWeight) > 1e-4f);
        if (!frameChanged && !valueChanged && !tangentsChanged)
        {
            SetSelection(new[] { keyRef });
            return true;
        }
        BeginEditGroup();
        try
        {
            if (frameChanged)
            {
                if (!SetKeyFrame(keyRef, newFrame)) return false;
                updatedKey = keyRef with { Frame = newFrame };
            }
            if (valueChanged) SetKeyValue(updatedKey, axis, value);
            if (tangentsChanged)
            {
                float rawIn = inTangentPerSecond / ((float)tps * nextInWeight);
                float rawOut = outTangentPerSecond / ((float)tps * nextOutWeight);
                SetKeyTangentHandle(updatedKey, axis, false, rawIn, nextInWeight);
                SetKeyTangentHandle(updatedKey, axis, true, rawOut, nextOutWeight);
            }
        }
        finally
        {
            EndEditGroup();
        }
        SetSelection(new[] { updatedKey });
        return true;
    }

    private static float SafeCurveWeight(float weight) =>
        float.IsFinite(weight) ? Math.Clamp(weight, MinWeight, MaxWeight) : DefaultWeight;

    private void SetCurveKeys(AnimationKeyRef keyRef, VectorKeyData[] keys)
    {
        var ch = FindChannel(keyRef.NodeIndex);
        if (ch == null) return;
        switch (keyRef.Kind)
        {
            case AnimationPropertyKind.Position:
                ch.PositionKeys = keys;
                break;
            case AnimationPropertyKind.Scale:
                ch.ScalingKeys = keys;
                break;
            case AnimationPropertyKind.Rotation:
                if (ch.RotationMode == RotationMode.Euler) ch.EulerKeys = keys;
                break;
        }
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

    /// <summary>Sets the given bones to the rest pose (reference pose) or to the keyed pose at the current frame,
    /// auto-keying according to <see cref="AutoKey"/>. Returns how many bones changed.</summary>
    public int ResetPoseBones(IEnumerable<int> nodeIndices, bool referencePose)
    {
        if (!_hasPose || _scene == null) return 0;
        var channels = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in _animation.Channels)
            if (ch.NodeIndex >= 0 && ch.NodeIndex < _scene.Nodes.Count) channels[ch.NodeIndex] = ch;
        double tick = TickOfFrame(CurrentFrame);
        var pose = new PoseData();
        foreach (int node in nodeIndices.Distinct())
        {
            if (node < 0 || node >= _scene.Nodes.Count) continue;
            var data = _scene.Nodes[node];
            Vector3 p = data.BasePosition;
            Quaternion r = data.BaseRotation;
            Vector3 s = data.BaseScale;
            if (!referencePose && channels.TryGetValue(node, out var ch))
            {
                if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
                if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);
            }
            pose.Bones[node] = new BoneLocalPose { Position = p, Rotation = r, Scale = s };
        }
        return PastePose(pose);
    }

    /// <summary>Removes the twist around the leg axis from both lower legs so the legs bend cleanly.
    /// Returns how many bones changed.</summary>
    public int UntwistLowerLegs(int leftUpper, int leftLower, int rightUpper, int rightLower)
    {
        if (!_hasPose || _scene == null) return 0;
        var world = ComputeWorkingWorld();
        var pose = new PoseData();
        void Add(int upper, int lower)
        {
            if (upper < 0 || upper >= _scene.Nodes.Count || lower < 0 || lower >= _scene.Nodes.Count) return;
            Vector3 axisWorld = world[lower].Translation - world[upper].Translation;
            if (axisWorld.LengthSquared() < 1e-10f) return;
            axisWorld = Vector3.Normalize(axisWorld);
            Matrix4x4 parentWorld = ParentWorldRotation(world, lower);
            Matrix4x4.Invert(parentWorld, out var inverseParent);
            Vector3 axisLocal = Vector3.TransformNormal(axisWorld, Matrix4x4.Transpose(inverseParent));
            if (axisLocal.LengthSquared() < 1e-10f) return;
            axisLocal = Vector3.Normalize(axisLocal);
            Quaternion q = Quaternion.Normalize(_workRot[lower]);
            var v = new Vector3(q.X, q.Y, q.Z);
            float d = Vector3.Dot(v, axisLocal);
            var twist = new Quaternion(axisLocal * d, q.W);
            if (twist.LengthSquared() < 1e-10f) return;
            twist = Quaternion.Normalize(twist);
            Quaternion target = Quaternion.Normalize(q * Quaternion.Inverse(twist));
            if (QuaternionsClose(target, _workRot[lower])) return;
            pose.Bones[lower] = new BoneLocalPose { Position = _workPos[lower], Rotation = target, Scale = _workScale[lower] };
        }
        Add(leftUpper, leftLower);
        Add(rightUpper, rightLower);
        return pose.Bones.Count == 0 ? 0 : PastePose(pose);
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
        if (IsLockedForEdit(nodeIndex, AnimationPropertyKind.Rotation)) return false;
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
        // Local deltas compose on the right: the bone's own axes, applied after its current rotation.
        var next = ApplyJointLimit(nodeIndex, Quaternion.Normalize(_workRot[nodeIndex] * localDelta));
        if (QuaternionsClose(next, _workRot[nodeIndex])) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Rotation);
        if (write) PushUndo();
        else PushPoseUndo();
        _workRot[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Rotation, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Moves one bone in local space by a position delta.</summary>
    public bool MoveBone(int nodeIndex, Vector3 localDelta)
    {
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workPos.Length) return false;
        if (IsLockedForEdit(nodeIndex, AnimationPropertyKind.Position)) return false;
        if (!IsFinite(localDelta)) return false;
        if (_posLocks[0]) localDelta.X = 0f;
        if (_posLocks[1]) localDelta.Y = 0f;
        if (_posLocks[2]) localDelta.Z = 0f;
        if (localDelta.LengthSquared() < 1e-12f) return false;
        var next = _workPos[nodeIndex] + localDelta;
        if (Vector3.DistanceSquared(next, _workPos[nodeIndex]) < 1e-12f) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Position);
        if (write) PushUndo();
        else PushPoseUndo();
        _workPos[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Position, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Rotates one bone around one of its own local axes (0=X, 1=Y, 2=Z) by an angle in radians.</summary>
    public bool RotateBoneAlongAxis(int nodeIndex, int axis, float radians)
    {
        if (!_hasPose || _scene == null || axis < 0 || axis > 2) return false;
        if (!float.IsFinite(radians) || MathF.Abs(radians) < 1e-7f) return false;
        if (nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workRot.Length) return false;
        var world = ComputeWorkingWorld();
        var boneRot = RotationPart(world[nodeIndex]);
        Vector3 unit = axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
        Vector3 worldAxis = Vector3.TransformNormal(unit, boneRot);
        if (worldAxis.LengthSquared() < 1e-12f) return false;
        return RotateBoneWorldAxis(nodeIndex, Vector3.Normalize(worldAxis), radians);
    }

    /// <summary>Rotates one bone around a world-space axis through its origin by an angle in radians.</summary>
    public bool RotateBoneWorldAxis(int nodeIndex, Vector3 worldAxis, float radians)
    {
        if (!_hasPose || _scene == null) return false;
        if (nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workRot.Length) return false;
        if (IsLockedForEdit(nodeIndex, AnimationPropertyKind.Rotation)) return false;
        if (!IsFinite(worldAxis) || worldAxis.LengthSquared() < 1e-12f) return false;
        if (!float.IsFinite(radians) || MathF.Abs(radians) < 1e-7f) return false;
        var world = ComputeWorkingWorld();
        var rp = ParentWorldRotation(world, nodeIndex);
        var dWorld = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(worldAxis), radians);
        var localM = Matrix4x4.CreateFromQuaternion(_workRot[nodeIndex]) * rp * dWorld * Matrix4x4.Transpose(rp);
        var next = ApplyRotationLocks(nodeIndex, _workRot[nodeIndex], QuatFromMatrix(localM));
        if (QuaternionsClose(next, _workRot[nodeIndex])) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Rotation);
        if (write) PushUndo();
        else PushPoseUndo();
        _workRot[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Rotation, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Moves one bone along one of its own local axes (0=X, 1=Y, 2=Z) by a distance in world units.</summary>
    public bool MoveBoneAlongAxis(int nodeIndex, int axis, float distance)
    {
        if (!_hasPose || _scene == null || axis < 0 || axis > 2) return false;
        if (!float.IsFinite(distance) || MathF.Abs(distance) < 1e-7f) return false;
        if (nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workPos.Length) return false;
        var world = ComputeWorkingWorld();
        var boneRot = RotationPart(world[nodeIndex]);
        Vector3 unit = axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
        Vector3 worldDir = Vector3.TransformNormal(unit, boneRot);
        if (worldDir.LengthSquared() < 1e-12f) return false;
        worldDir = Vector3.Normalize(worldDir) * distance;
        int parent = _scene.Nodes[nodeIndex].Parent;
        Vector3 localDelta;
        if (parent >= 0 && parent < world.Length)
        {
            localDelta = WorldDeltaToLocal(world[parent], worldDir);
        }
        else
        {
            float rescale = _scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f;
            localDelta = worldDir / rescale;
        }
        return MoveBone(nodeIndex, localDelta);
    }

    /// <summary>Moves one bone by a world-space delta (direct bone drag in the preview).</summary>
    public bool MoveBoneWorldDelta(int nodeIndex, Vector3 worldDelta)
    {
        if (!_hasPose || _scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workPos.Length) return false;
        if (!IsFinite(worldDelta) || worldDelta.LengthSquared() < 1e-16f) return false;
        int parent = _scene.Nodes[nodeIndex].Parent;
        Vector3 localDelta;
        if (parent >= 0 && parent < _workPos.Length)
        {
            var world = ComputeWorkingWorld();
            localDelta = WorldDeltaToLocal(world[parent], worldDelta);
        }
        else
        {
            float rescale = _scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f;
            localDelta = worldDelta / rescale;
        }
        return MoveBone(nodeIndex, localDelta);
    }

    /// <summary>Scales one bone in local space by a component factor.</summary>
    public bool ScaleBone(int nodeIndex, Vector3 factor)
    {
        if (!_hasPose || nodeIndex < 0 || nodeIndex >= _workScale.Length) return false;
        if (IsLockedForEdit(nodeIndex, AnimationPropertyKind.Scale)) return false;
        if (!IsFinite(factor)) return false;
        if (_scaleLocks[0]) factor.X = 1f;
        if (_scaleLocks[1]) factor.Y = 1f;
        if (_scaleLocks[2]) factor.Z = 1f;
        factor = new Vector3(ClampScaleFactor(factor.X), ClampScaleFactor(factor.Y), ClampScaleFactor(factor.Z));
        if (Vector3.DistanceSquared(factor, Vector3.One) < 1e-12f) return false;
        var next = new Vector3(_workScale[nodeIndex].X * factor.X, _workScale[nodeIndex].Y * factor.Y, _workScale[nodeIndex].Z * factor.Z);
        if (!IsFinite(next) || Vector3.DistanceSquared(next, _workScale[nodeIndex]) < 1e-12f) return false;
        bool write = ShouldWriteKey(nodeIndex, AnimationPropertyKind.Scale);
        if (write) PushUndo();
        else PushPoseUndo();
        _workScale[nodeIndex] = next;
        if (write && WritePoseProperty(_animation, nodeIndex, AnimationPropertyKind.Scale, LocalPoseAt(nodeIndex), AutoKey == AutoKeyMode.Update))
            MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Keeps scale factors finite and away from zero so bones never collapse and IK never divides by zero.</summary>
    private static float ClampScaleFactor(float factor)
    {
        if (!float.IsFinite(factor)) return 1f;
        float magnitude = Math.Clamp(MathF.Abs(factor), 0.01f, 100f);
        return factor < 0f ? -magnitude : magnitude;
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

    /// <summary>Mirrors a pose across the character's sagittal plane. Bones are paired left/right by name
    /// (Left/Right, _L/_R, L_/R_, 左/右...) or, when names do not pair, by their rest pose position mirrored across
    /// the plane. The reflection is done in skeleton (model) space and converted back to each bone's local axes,
    /// so paired bones with different local orientations (roll or non-symmetric rest frames) mirror correctly.
    /// Unpaired bones are reflected in place.</summary>
    public PoseData MirrorPose(PoseData pose)
    {
        var result = new PoseData();
        if (_scene == null || pose == null || pose.Bones.Count == 0) return result;
        int n = _scene.Nodes.Count;
        if (n == 0) return result;
        var order = AnimationRetargeter.TopologicalOrder(_scene);
        var restLocal = new Matrix4x4[n];
        foreach (int i in order)
        {
            var node = _scene.Nodes[i];
            restLocal[i] = Matrix4x4.CreateScale(node.BaseScale) * Matrix4x4.CreateFromQuaternion(QuatSafe(node.BaseRotation)) * Matrix4x4.CreateTranslation(node.BasePosition);
        }
        // Rest world transforms in model space (no global rescale: it cancels in the reflection).
        var restWorld = new Matrix4x4[n];
        foreach (int i in order)
        {
            int parent = _scene.Nodes[i].Parent;
            restWorld[i] = parent >= 0 && parent < n ? restLocal[i] * restWorld[parent] : restLocal[i];
        }
        // Effective local transforms of the source pose (bones missing from the pose use their rest transform).
        var effectiveLocal = new Matrix4x4[n];
        for (int i = 0; i < n; i++)
        {
            if (pose.Bones.TryGetValue(i, out var local) && IsFinitePose(local))
                effectiveLocal[i] = Matrix4x4.CreateScale(local.Scale) * Matrix4x4.CreateFromQuaternion(QuatSafe(local.Rotation)) * Matrix4x4.CreateTranslation(local.Position);
            else
                effectiveLocal[i] = restLocal[i];
        }
        var srcWorld = new Matrix4x4[n];
        foreach (int i in order)
        {
            int parent = _scene.Nodes[i].Parent;
            srcWorld[i] = parent >= 0 && parent < n ? effectiveLocal[i] * srcWorld[parent] : effectiveLocal[i];
        }
        var partner = BuildMirrorPartners(restWorld);
        float planeX = MirrorPlaneX(restWorld, partner, RestCenterX(restWorld));
        var reflect = Matrix4x4.Identity;
        reflect.M11 = -1f;
        var mirrorWorld = new Matrix4x4[n];
        for (int i = 0; i < n; i++)
        {
            // Linear reflection S R S handles the orientation; the translation is mirrored across the plane
            // (x' = 2*planeX - x), so an offset skeleton stays centered on its own plane.
            var mirrored = reflect * srcWorld[partner[i]] * reflect;
            mirrored.M41 += 2f * planeX;
            mirrorWorld[i] = mirrored;
        }
        // Local transforms of the mirrored skeleton, converted with each bone's own parent world axes.
        foreach (int i in order)
        {
            int parent = _scene.Nodes[i].Parent;
            var parentWorld = parent >= 0 && parent < n ? mirrorWorld[parent] : Matrix4x4.Identity;
            Matrix4x4.Invert(parentWorld, out var invParent);
            var local = mirrorWorld[i] * invParent;
            if (!pose.Bones.ContainsKey(i)) continue;
            result.Bones[i] = DecomposeLocalPose(local);
        }
        return result;
    }

    private int[] BuildMirrorPartners(Matrix4x4[] restWorld)
    {
        int n = _scene!.Nodes.Count;
        var partner = new int[n];
        for (int i = 0; i < n; i++) partner[i] = i;
        var nameToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < n; i++)
        {
            string name = _scene.Nodes[i].Name;
            if (!string.IsNullOrEmpty(name) && !nameToIndex.ContainsKey(name)) nameToIndex[name] = i;
        }
        // 1) Name pairs (Left/Right, _L/_R, .L/.R, L_/R_, 左/右...).
        for (int i = 0; i < n; i++)
        {
            if (partner[i] != i) continue;
            string? swapped = MirrorName(_scene.Nodes[i].Name);
            if (swapped != null && nameToIndex.TryGetValue(swapped, out int j) && j != i && partner[j] == j)
            {
                partner[i] = j;
                partner[j] = i;
            }
        }
        // 2) Geometric pairs for unnamed / non-standard names: match rest positions mirrored across the plane.
        if (n == 0) return partner;
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            var p = restWorld[i].Translation;
            minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
            minY = MathF.Min(minY, p.Y); maxY = MathF.Max(maxY, p.Y);
            minZ = MathF.Min(minZ, p.Z); maxZ = MathF.Max(maxZ, p.Z);
        }
        if (!float.IsFinite(minX)) return partner;
        float planeX = MirrorPlaneX(restWorld, partner, (minX + maxX) * 0.5f);
        float size = Vector3.Distance(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
        float tolerance = MathF.Max(1e-5f, size * 0.02f);
        var pairs = new List<(int A, int B, float Dist)>();
        for (int i = 0; i < n; i++)
        {
            if (partner[i] != i) continue;
            Vector3 pi = restWorld[i].Translation;
            Vector3 reflected = new(2f * planeX - pi.X, pi.Y, pi.Z);
            if (Vector3.Distance(pi, reflected) <= tolerance) continue; // center bone stays on itself
            for (int j = i + 1; j < n; j++)
            {
                if (partner[j] != j) continue;
                Vector3 pj = restWorld[j].Translation;
                float d = Vector3.Distance(reflected, pj);
                if (d > tolerance) continue;
                Vector3 pjReflected = new(2f * planeX - pj.X, pj.Y, pj.Z);
                if (Vector3.Distance(pjReflected, pi) > tolerance) continue;
                pairs.Add((i, j, d));
            }
        }
        pairs.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        foreach (var (a, b, _) in pairs)
        {
            if (partner[a] != a || partner[b] != b) continue;
            partner[a] = b;
            partner[b] = a;
        }
        return partner;
    }

    private static float MirrorPlaneX(Matrix4x4[] restWorld, int[] partner, float fallback)
    {
        var mids = new List<float>();
        for (int i = 0; i < partner.Length; i++)
        {
            int j = partner[i];
            if (j <= i || j >= partner.Length) continue;
            mids.Add((restWorld[i].Translation.X + restWorld[j].Translation.X) * 0.5f);
        }
        if (mids.Count == 0) return fallback;
        mids.Sort();
        return mids[mids.Count / 2];
    }

    private static float RestCenterX(Matrix4x4[] restWorld)
    {
        if (restWorld.Length == 0) return 0f;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var m in restWorld)
        {
            float x = m.Translation.X;
            if (!float.IsFinite(x)) continue;
            min = MathF.Min(min, x);
            max = MathF.Max(max, x);
        }
        return float.IsFinite(min) ? (min + max) * 0.5f : 0f;
    }

    private static BoneLocalPose DecomposeLocalPose(Matrix4x4 m)
    {
        Vector3 position = new(m.M41, m.M42, m.M43);
        if (Matrix4x4.Decompose(m, out var scale, out var rotation, out _) && IsFinite(scale) && IsFinite(rotation))
        {
            if (MathF.Abs(scale.X) < 1e-7f) scale.X = 1e-7f;
            if (MathF.Abs(scale.Y) < 1e-7f) scale.Y = 1e-7f;
            if (MathF.Abs(scale.Z) < 1e-7f) scale.Z = 1e-7f;
            return new BoneLocalPose { Position = position, Rotation = QuatSafe(rotation), Scale = scale };
        }
        Vector3 c0 = new(m.M11, m.M21, m.M31);
        Vector3 c1 = new(m.M12, m.M22, m.M32);
        Vector3 c2 = new(m.M13, m.M23, m.M33);
        Vector3 sc = new(c0.Length(), c1.Length(), c2.Length());
        if (sc.X < 1e-7f) sc.X = 1f;
        if (sc.Y < 1e-7f) sc.Y = 1f;
        if (sc.Z < 1e-7f) sc.Z = 1f;
        var rotM = new Matrix4x4(
            c0.X / sc.X, c1.X / sc.Y, c2.X / sc.Z, 0,
            c0.Y / sc.X, c1.Y / sc.Y, c2.Y / sc.Z, 0,
            c0.Z / sc.X, c1.Z / sc.Y, c2.Z / sc.Z, 0,
            0, 0, 0, 1);
        return new BoneLocalPose { Position = position, Rotation = QuatFromMatrix(rotM), Scale = sc };
    }

    /// <summary>Applies a copied pose to the working pose and auto-keys the changed properties according to
    /// <see cref="AutoKey"/>. With mirror it applies the mirrored pose. Returns how many bones changed.</summary>
    public int PastePose(PoseData pose, bool mirror = false, float weight = 1f)
    {
        if (!_hasPose || _scene == null || pose == null) return 0;
        var applied = mirror ? MirrorPose(pose) : pose;
        float blendWeight = float.IsFinite(weight) ? Math.Clamp(weight, 0f, 1f) : 1f;
        if (blendWeight <= 1e-5f) return 0;
        int count = Math.Min(_scene.Nodes.Count, _workPos.Length);
        var changes = new List<(int Node, BoneLocalPose Target, bool Pos, bool Rot, bool Scale)>();
        for (int i = 0; i < count; i++)
        {
            if (!applied.Bones.TryGetValue(i, out var target) || !IsFinitePose(target)) continue;
            if (IsLockedForEdit(i, AnimationPropertyKind.Position) && IsLockedForEdit(i, AnimationPropertyKind.Rotation) && IsLockedForEdit(i, AnimationPropertyKind.Scale)) continue;
            if (blendWeight < 0.9999f)
            {
                target = new BoneLocalPose
                {
                    Position = Vector3.Lerp(_workPos[i], target.Position, blendWeight),
                    Rotation = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Normalize(_workRot[i]), Quaternion.Normalize(target.Rotation), blendWeight)),
                    Scale = Vector3.Lerp(_workScale[i], target.Scale, blendWeight)
                };
            }
            target = ApplyAxisLocksToLocal(i, target);
            Quaternion targetRot = Quaternion.Normalize(target.Rotation);
            bool dp = !IsLockedForEdit(i, AnimationPropertyKind.Position) && Vector3.DistanceSquared(target.Position, _workPos[i]) > 1e-10f;
            bool dr = !IsLockedForEdit(i, AnimationPropertyKind.Rotation) && !QuaternionsClose(targetRot, _workRot[i]);
            bool ds = !IsLockedForEdit(i, AnimationPropertyKind.Scale) && Vector3.DistanceSquared(target.Scale, _workScale[i]) > 1e-10f;
            if (dp || dr || ds) changes.Add((i, target, dp, dr, ds));
        }
        if (changes.Count == 0) return 0;
        bool willWrite = AutoKey == AutoKeyMode.Generate ||
            (AutoKey == AutoKeyMode.Update && changes.Any(c =>
                (c.Pos && ShouldWriteKey(c.Node, AnimationPropertyKind.Position)) ||
                (c.Rot && ShouldWriteKey(c.Node, AnimationPropertyKind.Rotation)) ||
                (c.Scale && ShouldWriteKey(c.Node, AnimationPropertyKind.Scale))));
        if (willWrite) PushUndo();
        else PushPoseUndo();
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
        if (!_hasPose || _scene == null) return _rootAnimation;
        if (_animation != _rootAnimation) return _rootAnimation;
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

    /// <summary>When true (the editor default), IK keeps the current bend of the limb and only uses
    /// <see cref="IkPlane"/> when the limb is straight.</summary>
    public bool IkPlaneAuto { get; set; }

    /// <summary>Pole target node index for IK, or -1 to use <see cref="IkPlane"/>.</summary>
    public int IkPoleNode { get; set; } = -1;

    /// <summary>Free world position of the pole (knee or elbow) handle dragged in the preview. When set it
    /// overrides <see cref="IkPoleNode"/> and <see cref="IkPlane"/>.</summary>
    public Vector3? IkPoleWorld { get; set; }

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

    /// <summary>Minimum flexion of a two-bone IK limb in degrees (0 allows a fully straight limb). Keeps knees and
    /// elbows from hyperextending during IK.</summary>
    public float IkMinFlexionDeg
    {
        get => _ikMinFlexionDeg;
        set => _ikMinFlexionDeg = float.IsFinite(value) ? Math.Clamp(value, 0f, 170f) : 0f;
    }
    private float _ikMinFlexionDeg;

    /// <summary>Maximum flexion of a two-bone IK limb in degrees (180 = fully folded, the default). Joint limits
    /// and this value are applied inside the analytic solver, so the handle shows the real reachable distance.</summary>
    public float IkMaxFlexionDeg
    {
        get => _ikMaxFlexionDeg;
        set => _ikMaxFlexionDeg = float.IsFinite(value) ? Math.Clamp(value, MathF.Max(0f, _ikMinFlexionDeg), 180f) : 180f;
    }
    private float _ikMaxFlexionDeg = 180f;

    /// <summary>Live solver statistics for the IK diagnostics panel.</summary>
    public long IkCacheHits { get; private set; }
    public long IkCacheMisses { get; private set; }
    public int LastIkIterations { get; private set; }
    public double LastIkSolveMs { get; private set; }
    public float LastIkResidual { get; private set; }

    /// <summary>Forgets cached and warm-start IK solutions (called after large pose or clip changes).</summary>
    public void ResetIkSolverCache()
    {
        _ikSolveCache.Clear();
        _ikWarmStart.Clear();
        IkCacheHits = 0;
        IkCacheMisses = 0;
    }

    /// <summary>Persistent IK target setup for one limb end bone (foot or hand): world target, optional free
    /// pole, blend and blend keys.</summary>
    public sealed partial class IkLimbSetup
    {
        public bool Enabled { get; set; } = true;
        public Vector3 Target { get; set; }
        public bool HasPole { get; set; }
        public Vector3 Pole { get; set; }
        /// <summary>When true the saved pole moves with the body bone that holds the limb (hip or shoulder),
        /// so the knee or elbow keeps pointing the same way when the character turns or moves.</summary>
        public bool PoleFollowsBody { get; set; }
        /// <summary>Body bone that carries the pole while <see cref="PoleFollowsBody"/> is on.</summary>
        public int PoleAnchorNode { get; set; } = -1;
        /// <summary>Pole position in the local space of <see cref="PoleAnchorNode"/>.</summary>
        public Vector3 PoleLocal { get; set; }
        public float Blend { get; set; } = 1f;
        public SortedDictionary<int, float> BlendKeys { get; } = new();
        /// <summary>Maximum stretch fraction of the chain when the target is out of reach (0 = off).</summary>
        public float StretchMax { get; set; }
        /// <summary>Maximum compression fraction of the chain when the target is closer than the fold limit
        /// (0 = off). The bones get wider while they shorten to keep their volume.</summary>
        public float CompressMax { get; set; }
        /// <summary>Part of the lower bone roll moved to the upper bone (0 to 0.5).</summary>
        public float TwistShare { get; set; }
        /// <summary>Foot roll: rotate the foot around the toe or the heel when the ankle height changes.</summary>
        public bool FootRoll { get; set; }
        /// <summary>Toe bone used as foot roll pivot (-1 = first real child of the end bone).</summary>
        public int ToeNode { get; set; } = -1;
        /// <summary>Keep the target planted in the world while the root moves (subtracts the root motion).</summary>
        public bool FollowRootMotion { get; set; }
        /// <summary>Elastic stretch: the chain gets thinner (volume preserved) while it stretches along its length.</summary>
        public bool Elastic { get; set; }
        /// <summary>Per-limb chain length (1-4). 0 uses the global <see cref="IkChainLength"/>.</summary>
        public int ChainLengthOverride { get; set; }
        /// <summary>Optional bone used as pole target for this limb (-1 = none).</summary>
        public int PoleNode { get; set; } = -1;
        /// <summary>When true the target moves with the body bone that carries the limb.</summary>
        public bool TargetFollowsBody { get; set; }
        public int TargetAnchorNode { get; set; } = -1;
        public Vector3 TargetLocal { get; set; }
        /// <summary>Pushes the elbow or knee pole out of simple body capsules.</summary>
        public bool AvoidBodyCollision { get; set; }
        /// <summary>Width in degrees of the soft damping band before a joint limit (0 = hard limit).</summary>
        public float SoftLimitDeg { get; set; }
        /// <summary>Optional ground plane: the target never goes below <see cref="GroundY"/>.</summary>
        public bool HasGroundPlane { get; set; }
        public float GroundY { get; set; }
        /// <summary>Rotates the end bone (hand or foot) toward <see cref="EndOrientation"/>.</summary>
        public bool HasEndOrientation { get; set; }
        public Quaternion EndOrientation { get; set; } = Quaternion.Identity;
        public float EndOrientationWeight { get; set; } = 1f;
        /// <summary>Share of the shoulder or clavicle rotation that helps the limb reach its target (0 to 1).</summary>
        public float ClavicleAssist { get; set; }
        /// <summary>Extension fraction (0 to 1) where the clavicle assist starts.</summary>
        public float ClavicleThreshold { get; set; } = 0.85f;
        /// <summary>Share of the torso or hip shift toward an out-of-reach target (0 to 1).</summary>
        public float HipCompensation { get; set; }
    }

    public bool HasIkLimbs => _ikLimbs.Count > 0 || _ikConstraints.Count > 0;
    public IReadOnlyDictionary<int, IkLimbSetup> IkLimbs => _ikLimbs;

    /// <summary>Creates or updates the persistent IK target of a limb. The limb is solved automatically by
    /// <see cref="SolveIkLimbs"/> after any pose edit.</summary>
    public void SetIkLimb(int endNode, Vector3 target, float blend = 1f)
    {
        if (endNode < 0 || !IsFinite(target)) return;
        if (!_ikLimbs.TryGetValue(endNode, out var setup))
        {
            setup = new IkLimbSetup();
            _ikLimbs[endNode] = setup;
        }
        setup.Enabled = true;
        setup.Target = target;
        setup.Blend = float.IsFinite(blend) ? Math.Clamp(blend, 0f, 1f) : 1f;
    }

    public bool TryGetIkLimb(int endNode, out IkLimbSetup setup) => _ikLimbs.TryGetValue(endNode, out setup!);

    /// <summary>Returns the end bone of an enabled IK limb that contains the given bone (the limb end, one of
    /// its chain joints or a close child of the end, such as toes) when its blend at the frame is above zero.
    /// Returns false when IK does not drive that bone, so FK editing keeps working.</summary>
    public bool TryGetActiveIkLimbForBone(int nodeIndex, int frame, out int endNode)
    {
        endNode = -1;
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        foreach (var pair in _ikLimbs)
        {
            var setup = pair.Value;
            if (setup == null || !setup.Enabled) continue;
            int end = pair.Key;
            if (end < 0 || end >= _scene.Nodes.Count) continue;
            bool inLimb = end == nodeIndex;
            if (!inLimb) inLimb = IkChainNodes(end).Contains(nodeIndex);
            if (!inLimb)
            {
                int parent = _scene.Nodes[nodeIndex].Parent;
                for (int depth = 0; depth < 3 && parent >= 0 && parent < _scene.Nodes.Count; depth++)
                {
                    if (parent == end) { inLimb = true; break; }
                    parent = _scene.Nodes[parent].Parent;
                }
            }
            if (!inLimb) continue;
            if (EvaluateIkLimbBlend(setup, frame) <= 1e-4f) continue;
            endNode = end;
            return true;
        }
        return false;
    }

    public void SetIkLimbPole(int endNode, Vector3? pole)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        if (pole is Vector3 p && IsFinite(p))
        {
            setup.HasPole = true;
            setup.Pole = p;
            if (setup.PoleFollowsBody) TryStoreIkPoleLocal(endNode, setup, p);
        }
        else
        {
            setup.HasPole = false;
        }
    }

    /// <summary>Turns on (or off) a pole that follows the body bone of the limb. The pole keeps its offset from
    /// the hip or shoulder, so it moves and turns together with the character.</summary>
    public void SetIkLimbPoleFollowsBody(int endNode, bool follow)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return;
        setup.PoleFollowsBody = follow;
        if (follow && setup.HasPole) TryStoreIkPoleLocal(endNode, setup, setup.Pole);
    }

    /// <summary>Body bone that carries the pole of a limb: the parent of the top joint of its IK chain.</summary>
    public int IkPoleAnchorNode(int endNode)
    {
        if (_scene == null) return -1;
        var chain = CollectIkChain(endNode, IkChainLength);
        int top = chain.Count > 0 ? chain[chain.Count - 1] : endNode;
        if (top < 0 || top >= _scene.Nodes.Count) return -1;
        int parent = _scene.Nodes[top].Parent;
        return parent >= 0 && parent < _scene.Nodes.Count ? parent : -1;
    }

    private bool TryStoreIkPoleLocal(int endNode, IkLimbSetup setup, Vector3 poleWorld)
    {
        if (!_hasPose || _scene == null) return false;
        int anchor = IkPoleAnchorNode(endNode);
        if (anchor < 0) return false;
        var world = ComputeWorkingWorld();
        if (anchor >= world.Length || !Matrix4x4.Invert(world[anchor], out var inverse)) return false;
        Vector3 local = Vector3.Transform(poleWorld, inverse);
        if (!IsFinite(local)) return false;
        setup.PoleAnchorNode = anchor;
        setup.PoleLocal = local;
        return true;
    }

    /// <summary>World position of the saved pole of a limb at the current pose (follows its body bone when the
    /// limb has a body-relative pole).</summary>
    public bool TryGetIkLimbPoleWorld(int endNode, out Vector3 poleWorld)
    {
        poleWorld = default;
        if (_scene == null || !_ikLimbs.TryGetValue(endNode, out var setup) || !setup.HasPole) return false;
        if (setup.PoleFollowsBody && setup.PoleAnchorNode >= 0 && setup.PoleAnchorNode < _scene.Nodes.Count && _hasPose)
        {
            var world = ComputeWorkingWorld();
            poleWorld = Vector3.Transform(setup.PoleLocal, world[setup.PoleAnchorNode]);
            return IsFinite(poleWorld);
        }
        poleWorld = setup.Pole;
        return IsFinite(poleWorld);
    }

    public void SetIkLimbBlend(int endNode, float blend)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !float.IsFinite(blend)) return;
        setup.Blend = Math.Clamp(blend, 0f, 1f);
    }

    public void ClearIkLimb(int endNode) => _ikLimbs.Remove(endNode);

    /// <summary>Replaces all limb IK setups (used when loading a saved rig IK preset).</summary>
    public void ReplaceIkLimbs(IEnumerable<KeyValuePair<int, IkLimbSetup>> setups)
    {
        _ikLimbs.Clear();
        if (setups == null) return;
        foreach (var pair in setups)
        {
            if (pair.Key < 0 || pair.Value == null || !IsFinite(pair.Value.Target)) continue;
            var copy = new IkLimbSetup
            {
                Enabled = pair.Value.Enabled,
                Target = pair.Value.Target,
                HasPole = pair.Value.HasPole,
                Pole = pair.Value.Pole,
                PoleFollowsBody = pair.Value.PoleFollowsBody,
                PoleAnchorNode = pair.Value.PoleAnchorNode,
                PoleLocal = pair.Value.PoleLocal,
                Blend = Math.Clamp(pair.Value.Blend, 0f, 1f),
                StretchMax = Math.Clamp(pair.Value.StretchMax, 0f, 1f),
                CompressMax = Math.Clamp(pair.Value.CompressMax, 0f, 0.6f),
                TwistShare = Math.Clamp(pair.Value.TwistShare, 0f, 0.5f),
                FootRoll = pair.Value.FootRoll,
                ToeNode = pair.Value.ToeNode,
                FollowRootMotion = pair.Value.FollowRootMotion,
                Elastic = pair.Value.Elastic,
                ChainLengthOverride = Math.Clamp(pair.Value.ChainLengthOverride, 0, 4),
                PoleNode = pair.Value.PoleNode,
                TargetFollowsBody = pair.Value.TargetFollowsBody,
                TargetAnchorNode = pair.Value.TargetAnchorNode,
                TargetLocal = pair.Value.TargetLocal,
                AvoidBodyCollision = pair.Value.AvoidBodyCollision,
                SoftLimitDeg = Math.Clamp(pair.Value.SoftLimitDeg, 0f, 30f),
                HasGroundPlane = pair.Value.HasGroundPlane,
                GroundY = pair.Value.GroundY,
                HasEndOrientation = pair.Value.HasEndOrientation,
                EndOrientation = pair.Value.EndOrientation,
                EndOrientationWeight = Math.Clamp(pair.Value.EndOrientationWeight, 0f, 1f),
                ClavicleAssist = Math.Clamp(pair.Value.ClavicleAssist, 0f, 1f),
                ClavicleThreshold = Math.Clamp(pair.Value.ClavicleThreshold, 0f, 1f),
                HipCompensation = Math.Clamp(pair.Value.HipCompensation, 0f, 1f)
            };
            foreach (var key in pair.Value.BlendKeys) copy.BlendKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
            CopyIkLimbProFields(pair.Value, copy);
            _ikLimbs[pair.Key] = copy;
        }
    }

    /// <summary>Deep copy of one limb IK setup (used for undo snapshots and mirroring).</summary>
    private IkLimbSetup CloneIkLimbSetup(IkLimbSetup source)
    {
        var copy = new IkLimbSetup
        {
            Enabled = source.Enabled,
            Target = source.Target,
            HasPole = source.HasPole,
            Pole = source.Pole,
            PoleFollowsBody = source.PoleFollowsBody,
            PoleAnchorNode = source.PoleAnchorNode,
            PoleLocal = source.PoleLocal,
            Blend = Math.Clamp(source.Blend, 0f, 1f),
            StretchMax = Math.Clamp(source.StretchMax, 0f, 1f),
            CompressMax = Math.Clamp(source.CompressMax, 0f, 0.6f),
            TwistShare = Math.Clamp(source.TwistShare, 0f, 0.5f),
            FootRoll = source.FootRoll,
            ToeNode = source.ToeNode,
            FollowRootMotion = source.FollowRootMotion,
            Elastic = source.Elastic,
            ChainLengthOverride = Math.Clamp(source.ChainLengthOverride, 0, 4),
            PoleNode = source.PoleNode,
            TargetFollowsBody = source.TargetFollowsBody,
            TargetAnchorNode = source.TargetAnchorNode,
            TargetLocal = source.TargetLocal,
            AvoidBodyCollision = source.AvoidBodyCollision,
            SoftLimitDeg = Math.Clamp(source.SoftLimitDeg, 0f, 30f),
            HasGroundPlane = source.HasGroundPlane,
            GroundY = source.GroundY,
            HasEndOrientation = source.HasEndOrientation,
            EndOrientation = source.EndOrientation,
            EndOrientationWeight = Math.Clamp(source.EndOrientationWeight, 0f, 1f),
            ClavicleAssist = Math.Clamp(source.ClavicleAssist, 0f, 1f),
            ClavicleThreshold = Math.Clamp(source.ClavicleThreshold, 0f, 1f),
            HipCompensation = Math.Clamp(source.HipCompensation, 0f, 1f)
        };
        foreach (var key in source.BlendKeys) copy.BlendKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
        CopyIkLimbProFields(source, copy);
        return copy;
    }

    /// <summary>True when the bone is driven by an enabled IK limb at the frame: either the limb end or a joint
    /// of its chain. Used by the editor to hide those bones so they cannot be edited by mistake.</summary>
    public bool IsIkDrivenBone(int nodeIndex, int frame)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        if (_ikLimbs.TryGetValue(nodeIndex, out var own) && own != null && own.Enabled && EvaluateIkLimbBlend(own, frame) > 1e-5f) return true;
        return IsIkDrivenChainJoint(nodeIndex, frame);
    }

    /// <summary>True when the bone is a chain joint rotated by an enabled IK limb at the frame (the limb end
    /// and bones outside every IK chain return false). The editor hides these bones in IK mode.</summary>
    public bool IsIkDrivenChainJoint(int nodeIndex, int frame)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        int savedChain = _ikChainLength;
        try
        {
            foreach (var pair in _ikLimbs)
            {
                var setup = pair.Value;
                if (setup == null || !setup.Enabled) continue;
                int end = pair.Key;
                if (end < 0 || end >= _scene.Nodes.Count || end == nodeIndex) continue;
                if (EvaluateIkLimbBlend(setup, frame) <= 1e-4f) continue;
                _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
                var chain = CollectIkChain(end, _ikChainLength);
                if (chain.Contains(nodeIndex)) return true;
            }
            return false;
        }
        finally
        {
            _ikChainLength = savedChain;
        }
    }

    /// <summary>Converts the IK animation of the clip to plain FK: bakes every enabled limb IK rig into FK keys
    /// over the whole clip (or the frame range) and turns the IK rig off, so the clip plays without IK, like the
    /// IK-to-FK converter of the reference editor. The whole change is one undo step.</summary>
    public int ConvertIkToFk(int fromFrame = -1, int toFrame = -1)
    {
        if (!_hasPose || _scene == null || _ikLimbs.Count == 0) return 0;
        bool any = false;
        foreach (var setup in _ikLimbs.Values)
            if (setup != null && setup.Enabled) { any = true; break; }
        if (!any) return 0;
        int baked = BakeIkLimbs(fromFrame, toFrame);
        if (baked <= 0) return 0;
        foreach (var setup in _ikLimbs.Values)
        {
            if (setup == null) continue;
            setup.Enabled = false;
            setup.Blend = 0f;
            setup.BlendKeys.Clear();
            setup.BlendCurve.Clear();
        }
        HasChanges = true;
        return baked;
    }

    /// <summary>Keys the blend of a limb at a frame (FK/IK switch animated in time).</summary>
    public bool KeyIkLimbBlend(int endNode, int frame)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        frame = Math.Clamp(frame, 0, Math.Max(0, LastFrame));
        setup.BlendKeys[frame] = Math.Clamp(setup.Blend, 0f, 1f);
        return true;
    }

    public bool RemoveIkLimbBlendKey(int endNode, int frame)
    {
        return _ikLimbs.TryGetValue(endNode, out var setup) && setup.BlendKeys.Remove(frame);
    }

    /// <summary>Moves one blend key of a limb to another frame. A blend key already at the destination frame is
    /// overwritten.</summary>
    public bool MoveIkLimbBlendKey(int endNode, int fromFrame, int toFrame)
    {
        if (!_ikLimbs.TryGetValue(endNode, out var setup) || !setup.BlendKeys.ContainsKey(fromFrame)) return false;
        toFrame = Math.Clamp(toFrame, 0, Math.Max(0, LastFrame));
        if (toFrame == fromFrame) return true;
        float value = setup.BlendKeys[fromFrame];
        setup.BlendKeys.Remove(fromFrame);
        setup.BlendKeys[toFrame] = Math.Clamp(value, 0f, 1f);
        return true;
    }

    /// <summary>End bones of the IK limbs that have their own blend row in the dopesheet (sorted).</summary>
    public IReadOnlyList<int> IkBlendRowNodes()
    {
        var list = new List<int>();
        foreach (var pair in _ikLimbs)
            if (pair.Value != null && pair.Value.Enabled) list.Add(pair.Key);
        list.Sort();
        return list;
    }

    /// <summary>Creates or updates the IK rig of the mirrored limb (left to right or right to left). The target
    /// and the pole are mirrored on the X plane through the model root; blend, blend keys and joint limits of
    /// the limb bones are copied too. Returns false when the limb has no mirrored partner.</summary>
    public bool MirrorIkLimb(int endNode)
    {
        if (_scene == null || !_ikLimbs.TryGetValue(endNode, out var setup)) return false;
        if (endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        string? mirroredName = MirrorName(_scene.Nodes[endNode].Name ?? "");
        if (string.IsNullOrEmpty(mirroredName)) return false;
        int other = -1;
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (string.Equals(_scene.Nodes[i].Name, mirroredName, StringComparison.OrdinalIgnoreCase)) { other = i; break; }
        }
        if (other < 0 || other == endNode) return false;
        float centerX = 0f;
        if (_hasPose)
        {
            var world = ComputeWorkingWorld();
            int root = 0;
            int guard = 0;
            while (root >= 0 && root < _scene.Nodes.Count && _scene.Nodes[root].Parent >= 0 && guard++ < _scene.Nodes.Count)
                root = _scene.Nodes[root].Parent;
            if (root >= 0 && root < world.Length) centerX = world[root].Translation.X;
        }
        Vector3 Mirror(Vector3 v) => new(2f * centerX - v.X, v.Y, v.Z);
        var copy = new IkLimbSetup
        {
            Enabled = setup.Enabled,
            Target = Mirror(setup.Target),
            Blend = setup.Blend,
            StretchMax = setup.StretchMax,
            CompressMax = setup.CompressMax,
            TwistShare = setup.TwistShare,
            FootRoll = setup.FootRoll,
            FollowRootMotion = setup.FollowRootMotion,
            Elastic = setup.Elastic,
            ChainLengthOverride = setup.ChainLengthOverride,
            AvoidBodyCollision = setup.AvoidBodyCollision,
            SoftLimitDeg = setup.SoftLimitDeg,
            HasGroundPlane = setup.HasGroundPlane,
            GroundY = setup.GroundY,
            HasEndOrientation = setup.HasEndOrientation,
            EndOrientation = new Quaternion(setup.EndOrientation.X, -setup.EndOrientation.Y, -setup.EndOrientation.Z, setup.EndOrientation.W),
            EndOrientationWeight = setup.EndOrientationWeight,
            ClavicleAssist = setup.ClavicleAssist,
            ClavicleThreshold = setup.ClavicleThreshold,
            HipCompensation = setup.HipCompensation,
            PoleNode = setup.PoleNode < 0 ? -1 : FindMirroredBone(setup.PoleNode),
            ToeNode = setup.ToeNode < 0 ? -1 : FindMirroredBone(setup.ToeNode)
        };
        foreach (var key in setup.BlendKeys) copy.BlendKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
        CopyIkLimbProFields(setup, copy);
        copy.TargetKeys.Clear();
        foreach (var key in setup.TargetKeys) copy.TargetKeys[key.Key] = Mirror(key.Value);
        _ikLimbs[other] = copy;
        if (setup.HasPole)
        {
            SetIkLimbPole(other, Mirror(setup.Pole));
            if (setup.PoleFollowsBody) SetIkLimbPoleFollowsBody(other, true);
        }
        // Copy the joint limits of the two chain bones onto their mirrored partners.
        var chain = CollectIkChain(endNode, IkChainLength);
        foreach (int bone in chain)
        {
            if (bone < 0 || bone >= _scene.Nodes.Count) continue;
            if (!TryGetJointLimit(bone, out var min, out var max)) continue;
            string? partnerName = MirrorName(_scene.Nodes[bone].Name ?? "");
            if (string.IsNullOrEmpty(partnerName)) continue;
            for (int i = 0; i < _scene.Nodes.Count; i++)
            {
                if (!string.Equals(_scene.Nodes[i].Name, partnerName, StringComparison.OrdinalIgnoreCase)) continue;
                SetJointLimit(i, min, max);
                break;
            }
        }
        return true;
    }

    public void ClearIkLimbBlendKeys(int endNode)
    {
        if (_ikLimbs.TryGetValue(endNode, out var setup)) setup.BlendKeys.Clear();
    }

    /// <summary>Blend of a limb at a frame: sampled linearly from its blend keys, or the fixed blend when the
    /// limb has no blend keys.</summary>
    public float EvaluateIkLimbBlend(IkLimbSetup setup, int frame)
    {
        if (setup == null) return 1f;
        if (setup.BlendCurve.Count > 0 && TryEvaluateIkBlendCurve(setup, frame, out float curvedBlend)) return curvedBlend;
        if (setup.BlendKeys.Count == 0) return Math.Clamp(setup.Blend, 0f, 1f);
        float? before = null, after = null;
        int beforeFrame = int.MinValue, afterFrame = int.MaxValue;
        foreach (var pair in setup.BlendKeys)
        {
            if (pair.Key <= frame && pair.Key >= beforeFrame) { before = pair.Value; beforeFrame = pair.Key; }
            if (pair.Key >= frame && pair.Key <= afterFrame) { after = pair.Value; afterFrame = pair.Key; }
        }
        if (before == null) return Math.Clamp(after ?? 1f, 0f, 1f);
        if (after == null || beforeFrame == afterFrame) return Math.Clamp(before.Value, 0f, 1f);
        float t = (frame - beforeFrame) / (float)(afterFrame - beforeFrame);
        return Math.Clamp(before.Value + (after.Value - before.Value) * t, 0f, 1f);
    }

    /// <summary>Keeps a dragged free pole away from the shoulder-target line so the knee or elbow never flips
    /// to the other side.</summary>
    public bool TryClampIkPole(int endNode, Vector3 poleWorld, out Vector3 clamped)
    {
        clamped = poleWorld;
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !IsFinite(poleWorld)) return false;
        var chain = CollectIkChain(endNode, IkChainLength);
        if (chain.Count != 2) return false;
        var world = ComputeWorkingWorld();
        int mid = chain[0], upper = chain[1];
        Vector3 s = world[upper].Translation, e = world[mid].Translation, h = world[endNode].Translation;
        float l1 = Vector3.Distance(s, e), l2 = Vector3.Distance(e, h);
        if (l1 < 1e-5f || l2 < 1e-5f) return false;
        float minDist = MathF.Max(1e-4f, (l1 + l2) * 0.12f);
        Vector3 axis = h - s;
        if (axis.LengthSquared() < 1e-10f) axis = e - s;
        if (axis.LengthSquared() < 1e-10f) return false;
        axis = Vector3.Normalize(axis);
        Vector3 rel = poleWorld - s;
        Vector3 perp = rel - axis * Vector3.Dot(rel, axis);
        if (perp.Length() >= minDist) return false;
        Vector3 dir;
        if (perp.LengthSquared() > 1e-10f) dir = Vector3.Normalize(perp);
        else if (_lastIkBend.TryGetValue(endNode, out var lastBend) && lastBend.LengthSquared() > 1e-10f) dir = Vector3.Normalize(lastBend);
        else if (TryGetHumanoidLimbBendDir(endNode, out var naturalDir) && (naturalDir - axis * Vector3.Dot(naturalDir, axis)).LengthSquared() > 1e-8f)
            dir = Vector3.Normalize(naturalDir - axis * Vector3.Dot(naturalDir, axis));
        else
        {
            Vector3 bend = Vector3.Cross(axis, Vector3.UnitY);
            if (bend.LengthSquared() < 1e-8f) bend = Vector3.Cross(axis, Vector3.UnitZ);
            if (bend.LengthSquared() < 1e-8f) return false;
            dir = Vector3.Normalize(bend);
        }
        clamped = s + axis * Vector3.Dot(rel, axis) + dir * minDist;
        return true;
    }

    public bool TryGetLastIkBend(int endNode, out Vector3 direction) => _lastIkBend.TryGetValue(endNode, out direction);

    /// <summary>Sets local Euler limits (degrees) for a bone. Every rotation edit and IK solve clamps to them.</summary>
    public void SetJointLimit(int nodeIndex, Vector3 minDegrees, Vector3 maxDegrees)
    {
        if (nodeIndex < 0 || !IsFinite(minDegrees) || !IsFinite(maxDegrees)) return;
        Vector3 min = new(MathF.Min(minDegrees.X, maxDegrees.X), MathF.Min(minDegrees.Y, maxDegrees.Y), MathF.Min(minDegrees.Z, maxDegrees.Z));
        Vector3 max = new(MathF.Max(minDegrees.X, maxDegrees.X), MathF.Max(minDegrees.Y, maxDegrees.Y), MathF.Max(minDegrees.Z, maxDegrees.Z));
        _jointMinDeg[nodeIndex] = min;
        _jointMaxDeg[nodeIndex] = max;
    }

    public void ClearJointLimit(int nodeIndex)
    {
        _jointMinDeg.Remove(nodeIndex);
        _jointMaxDeg.Remove(nodeIndex);
    }

    public IEnumerable<int> JointLimitNodes => _jointMinDeg.Keys;

    public bool TryGetJointLimit(int nodeIndex, out Vector3 minDegrees, out Vector3 maxDegrees)
    {
        bool hasMin = _jointMinDeg.TryGetValue(nodeIndex, out minDegrees);
        bool hasMax = _jointMaxDeg.TryGetValue(nodeIndex, out maxDegrees);
        if (!hasMin || !hasMax)
        {
            minDegrees = default;
            maxDegrees = default;
            return false;
        }
        return true;
    }

    private Quaternion ApplyJointLimit(int nodeIndex, Quaternion rot) => ApplyHingeAndLimit(nodeIndex, rot);

    /// <summary>Solves every enabled persistent limb IK target (feet, hands) toward its world target using its
    /// pole and its blend at the current frame. Runs after pose edits so feet stay pinned when hips or the body
    /// move; with Auto-key it writes keys in one undo group.</summary>
    public bool SolveIkLimbs(bool writeKeys = true, ICollection<int>? onlyEnds = null)
    {
        if (!_hasPose || _scene == null || (_ikLimbs.Count == 0 && _ikConstraints.Count == 0)) return false;
        // Display-only solves (after undo, frame changes or refreshes) must never write keys, undo steps or
        // snapshots; they also do not open an undo group.
        bool ownGroup = writeKeys && _editGroupDepth == 0;
        if (ownGroup) BeginEditGroup();
        AutoKeyMode savedAutoKeyMode = AutoKey;
        if (!writeKeys)
        {
            AutoKey = AutoKeyMode.Off;
            _suppressUndo++;
        }
        bool savedPin = IkPinning;
        int savedPoleNode = IkPoleNode;
        Vector3? savedPoleWorld = IkPoleWorld;
        float savedBlend = IkBlend;
        bool savedAuto = IkPlaneAuto;
        int savedChain = _ikChainLength;
        float savedSoft = _ikSoftLimitDeg;
        bool any = false;
        try
        {
            IkPinning = false;
            IkPlaneAuto = true;
            IkPoleNode = -1;
            foreach (var pair in _ikLimbs)
            {
                var setup = pair.Value;
                if (setup == null || !setup.Enabled) continue;
                int end = pair.Key;
                if (end < 0 || end >= _scene.Nodes.Count) continue;
                if (onlyEnds != null && !onlyEnds.Contains(end)) continue;
                float blend = EvaluateIkLimbBlend(setup, CurrentFrame);
                if (blend <= 1e-5f) continue;
                _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
                _ikSoftLimitDeg = Math.Clamp(setup.SoftLimitDeg, 0f, 30f);
                if (setup.UseSpline && setup.SplinePoints.Length == 4)
                {
                    // The dragged target moves the end of the curve; the middle handles keep their shape.
                    Vector3 splineTarget = setup.Target;
                    float splineStretch = EvaluateIkLimbStretch(setup, CurrentFrame);
                    if (TryClampIkTarget(end, splineTarget, out var splineClamped, splineStretch)) splineTarget = splineClamped;
                    if (IsFinite(splineTarget))
                    {
                        setup.Target = splineTarget;
                        SyncIkSplineEnd(end, setup, splineTarget);
                    }
                    if (SolveSplineIkLimb(end, setup, blend)) any = true;
                    continue;
                }
                Vector3 target = ResolveIkLimbTargetWorld(end, setup, out var rootOffset);
                bool extraMoved = ApplyIkHipCompensationPre(end, setup, target);
                float stretchNow = EvaluateIkLimbStretch(setup, CurrentFrame);
                if (TryClampIkTarget(end, target, out var targetClamped, stretchNow)) target = targetClamped;
                setup.Target = target + rootOffset;
                IkBlend = blend;
                Vector3? poleWorld = ResolveIkLimbPoleWorld(end, setup);
                if (poleWorld is Vector3 poleCandidate && setup.AvoidBodyCollision && AdjustIkPoleForBody(end, poleCandidate, out var pushedPole))
                    poleWorld = pushedPole;
                if (poleWorld is Vector3 meshPoleCandidate && setup.AvoidMeshCollision && AdjustIkPoleForMesh(end, meshPoleCandidate, out var meshPushedPole))
                    poleWorld = meshPushedPole;
                IkPoleWorld = poleWorld;
                float savedStretch = _ikStretchMax, savedTwist = _ikTwistShare, savedCompress = _ikCompressMax;
                bool savedElastic = _ikElasticStretch;
                _ikStretchMax = stretchNow;
                _ikCompressMax = Math.Clamp(setup.CompressMax, 0f, 0.6f);
                _ikTwistShare = setup.TwistShare;
                _ikElasticStretch = setup.Elastic;
                bool solved;
                try { solved = SolveIk(end, target); }
                finally
                {
                    _ikStretchMax = savedStretch;
                    _ikTwistShare = savedTwist;
                    _ikCompressMax = savedCompress;
                    _ikElasticStretch = savedElastic;
                }
                if (setup.FootRoll && ApplyFootRoll(end, setup)) solved = true;
                if (ApplyIkClavicleAssist(end, setup, target)) solved = true;
                if (ApplyIkEndOrientation(end, setup, blend)) solved = true;
                if (ApplyIkEndAimRoll(end, setup, blend)) solved = true;
                if (setup.HasGrab && setup.GrabOrientation && _scene != null && setup.GrabNode >= 0 && setup.GrabNode < _scene.Nodes.Count)
                {
                    var grabWorld = ComputeWorkingWorld();
                    if (setup.GrabNode < grabWorld.Length)
                    {
                        Quaternion grabRot = Quaternion.Normalize(QuatFromMatrix(RotationPart(grabWorld[setup.GrabNode])) * setup.GrabRotation);
                        if (ApplyIkEndWorldRotation(end, grabRot, 1f, blend)) solved = true;
                    }
                }
                if (extraMoved) solved = true;
                if (solved) any = true;
            }
            if (SolveIkConstraints()) any = true;
        }
        finally
        {
            _ikChainLength = savedChain;
            _ikSoftLimitDeg = savedSoft;
            IkPinning = savedPin;
            IkPoleNode = savedPoleNode;
            IkPoleWorld = savedPoleWorld;
            IkBlend = savedBlend;
            IkPlaneAuto = savedAuto;
            if (!writeKeys)
            {
                AutoKey = savedAutoKeyMode;
                _suppressUndo = Math.Max(0, _suppressUndo - 1);
            }
            if (ownGroup) EndEditGroup();
        }
        return any;
    }

    /// <summary>Bakes every enabled limb IK rig into rotation keys of the clip for all frames, so exported clips
    /// keep the IK result without the rig. Uses the blend and blend keys of each limb at every frame. Returns the
    /// number of limb solutions written.</summary>
    public int BakeIkLimbs(int fromFrame = -1, int toFrame = -1, int fps = 0)
    {
        if (!_hasPose || _scene == null || _ikLimbs.Count == 0) return 0;
        int savedFrame = CurrentFrame;
        var savedAuto = AutoKey;
        double savedFps = _animation.Fps;
        int start = fromFrame >= 0 ? Math.Clamp(fromFrame, 0, LastFrame) : 0;
        int finish = toFrame >= 0 ? Math.Clamp(toFrame, 0, LastFrame) : LastFrame;
        if (finish < start) (start, finish) = (finish, start);
        int baked = 0;
        BeginEditGroup();
        try
        {
            AutoKey = AutoKeyMode.Generate;
            if (fps > 0) _animation.Fps = Math.Clamp(fps, 1, 240);
            int savedChain = _ikChainLength;
            float savedSoft = _ikSoftLimitDeg;
            for (int frame = start; frame <= finish; frame++)
            {
                SetCurrentFrame(frame);
                ResetPose();
                foreach (var pair in _ikLimbs)
                {
                    var setup = pair.Value;
                    if (setup == null || !setup.Enabled) continue;
                    int end = pair.Key;
                    if (end < 0 || end >= _scene.Nodes.Count) continue;
                    float blend = EvaluateIkLimbBlend(setup, frame);
                    if (blend <= 1e-5f) continue;
                    _ikChainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : savedChain;
                    _ikSoftLimitDeg = Math.Clamp(setup.SoftLimitDeg, 0f, 30f);
                    if (setup.UseSpline && setup.SplinePoints.Length == 4)
                    {
                        Vector3 bakeSplineTarget = setup.Target;
                        float bakeSplineStretch = EvaluateIkLimbStretch(setup, frame);
                        if (TryClampIkTarget(end, bakeSplineTarget, out var bakeSplineClamped, bakeSplineStretch)) bakeSplineTarget = bakeSplineClamped;
                        if (IsFinite(bakeSplineTarget))
                        {
                            setup.Target = bakeSplineTarget;
                            SyncIkSplineEnd(end, setup, bakeSplineTarget);
                        }
                        if (SolveSplineIkLimb(end, setup, blend)) baked++;
                        continue;
                    }
                    Vector3 target = ResolveIkLimbTargetWorld(end, setup, out var rootOffset);
                    bool extraMoved = ApplyIkHipCompensationPre(end, setup, target);
                    float bakeStretch = EvaluateIkLimbStretch(setup, frame);
                    if (TryClampIkTarget(end, target, out var targetClamped, bakeStretch)) target = targetClamped;
                    setup.Target = target + rootOffset;
                    bool savedPlaneAuto = IkPlaneAuto;
                    int savedPoleNode = IkPoleNode;
                    float savedBlend = IkBlend;
                    Vector3? savedPole = IkPoleWorld;
                    float savedStretch = _ikStretchMax, savedTwist = _ikTwistShare, savedCompress = _ikCompressMax;
                    bool savedElastic = _ikElasticStretch;
                    IkPlaneAuto = true;
                    IkPoleNode = -1;
                    IkBlend = blend;
                    _ikCompressMax = Math.Clamp(setup.CompressMax, 0f, 0.6f);
                    var poleWorld = ResolveIkLimbPoleWorld(end, setup);
                    if (poleWorld is Vector3 bakePole && setup.AvoidBodyCollision && AdjustIkPoleForBody(end, bakePole, out var pushed)) poleWorld = pushed;
                    if (poleWorld is Vector3 bakeMeshPole && setup.AvoidMeshCollision && AdjustIkPoleForMesh(end, bakeMeshPole, out var meshPushed)) poleWorld = meshPushed;
                    IkPoleWorld = poleWorld;
                    _ikStretchMax = bakeStretch;
                    _ikTwistShare = setup.TwistShare;
                    _ikElasticStretch = setup.Elastic;
                    bool solved;
                    try { solved = SolveIk(end, target); }
                    finally
                    {
                        IkPlaneAuto = savedPlaneAuto;
                        IkPoleNode = savedPoleNode;
                        IkBlend = savedBlend;
                        IkPoleWorld = savedPole;
                        _ikStretchMax = savedStretch;
                        _ikTwistShare = savedTwist;
                        _ikCompressMax = savedCompress;
                        _ikElasticStretch = savedElastic;
                    }
                    if (setup.FootRoll && ApplyFootRoll(end, setup)) solved = true;
                    if (ApplyIkClavicleAssist(end, setup, target)) solved = true;
                    if (ApplyIkEndOrientation(end, setup, blend)) solved = true;
                    if (ApplyIkEndAimRoll(end, setup, blend)) solved = true;
                    if (setup.HasGrab && setup.GrabOrientation && setup.GrabNode >= 0 && setup.GrabNode < _scene.Nodes.Count)
                    {
                        var grabWorld = ComputeWorkingWorld();
                        if (setup.GrabNode < grabWorld.Length)
                        {
                            Quaternion grabRot = Quaternion.Normalize(QuatFromMatrix(RotationPart(grabWorld[setup.GrabNode])) * setup.GrabRotation);
                            if (ApplyIkEndWorldRotation(end, grabRot, 1f, blend)) solved = true;
                        }
                    }
                    if (extraMoved) solved = true;
                    if (solved) baked++;
                }
            }
            _ikChainLength = savedChain;
            _ikSoftLimitDeg = savedSoft;
        }
        finally
        {
            AutoKey = savedAuto;
            _animation.Fps = savedFps;
            EndEditGroup();
            SetCurrentFrame(savedFrame);
            ResetPose();
        }
        if (baked > 0)
        {
            HasChanges = true;
            AfterEdit();
        }
        return baked;
    }

    /// <summary>Moves an existing or new IK pin to a world position (dragging the IK target handle in the preview).</summary>
    public void SetIkPin(int endNode, Vector3 position)
    {
        if (IsFinite(position)) _ikPins[endNode] = position;
    }

    /// <summary>World position of a node in the model rest pose (base transforms, no animation or working pose).</summary>
    public bool TryGetRestWorldPosition(int nodeIndex, out Vector3 position)
    {
        position = default;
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
        position = world[nodeIndex].Translation;
        return IsFinite(position);
    }

    public bool TryGetWorkingWorldPosition(int nodeIndex, out Vector3 position)
    {
        position = default;
        if (!_hasPose || _scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count || nodeIndex >= _workPos.Length)
            return false;
        var world = ComputeWorkingWorld();
        position = world[nodeIndex].Translation;
        return IsFinite(position);
    }

    /// <summary>World positions of all nodes at a frame, sampled from the animation curves (used for onion skin
    /// ghosts). Does not change the working pose or mark changes.</summary>
    public bool TryGetWorldPositionsAtFrame(int frame, Vector3[] positions)
    {
        if (_scene == null || positions == null) return false;
        int n = _scene.Nodes.Count;
        if (positions.Length < n) return false;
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
            positions[i] = world[i].Translation;
        }
        return true;
    }

    /// <summary>World-space motion path of one bone over the whole clip. The path is sampled from the animation
    /// curves (at most <paramref name="maxSamples"/> points); keyPoints are the bone positions at every key frame
    /// of the bone. Does not change the working pose.</summary>
    public bool TryGetMotionPath(int nodeIndex, int maxSamples, out Vector3[] path, out Vector3[] keyPoints)
    {
        path = Array.Empty<Vector3>();
        keyPoints = Array.Empty<Vector3>();
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return false;
        int scratchCount = _scene.Nodes.Count;
        var scratch = new Vector3[scratchCount];
        int last = Math.Max(1, LastFrame);
        int limit = Math.Clamp(maxSamples, 2, 4096);
        int step = Math.Max(1, (int)Math.Ceiling((last + 1.0) / limit));
        var points = new List<Vector3>();
        for (int frame = 0; frame <= last; frame += step)
        {
            if (TryGetWorldPositionsAtFrame(frame, scratch)) points.Add(scratch[nodeIndex]);
        }
        if (points.Count == 0 || (last % step) != 0)
        {
            if (TryGetWorldPositionsAtFrame(last, scratch)) points.Add(scratch[nodeIndex]);
        }
        path = points.ToArray();
        var keyFrames = new SortedSet<int>();
        foreach (var row in Rows())
        {
            if (row.NodeIndex != nodeIndex) continue;
            foreach (int frame in row.Frames) keyFrames.Add(Math.Clamp(frame, 0, last));
        }
        var keys = new List<Vector3>();
        foreach (int frame in keyFrames)
            if (TryGetWorldPositionsAtFrame(frame, scratch)) keys.Add(scratch[nodeIndex]);
        keyPoints = keys.ToArray();
        return path.Length > 0;
    }

    /// <summary>Transform helper nodes inserted by FBX importers (Assimp) between real rig bones. IK must rotate
    /// the real bones instead of these helpers, which only carry axis conversions and offsets.</summary>
    private static bool IsTransformHelperNode(NodeData node) =>
        !string.IsNullOrEmpty(node.Name) && node.Name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase);

    /// <summary>Collects the real ancestor bones that IK rotates for <paramref name="endNode"/>. Skips FBX
    /// transform helper nodes, the model root and branching joints (hips, chest) so a limb solve never rotates
    /// the whole body.</summary>
    private List<int> CollectIkChain(int endNode, int maxJoints)
    {
        var chain = new List<int>();
        int n = _scene!.Nodes.Count;
        if (endNode < 0 || endNode >= n) return chain;
        int cur = _scene.Nodes[endNode].Parent;
        int guard = 0;
        while (cur >= 0 && cur < n && chain.Count < maxJoints && guard++ < n)
        {
            var node = _scene.Nodes[cur];
            if (!IsTransformHelperNode(node) && node.Parent >= 0 && !IsBranchingJoint(cur)) chain.Add(cur);
            cur = node.Parent;
        }
        return chain;
    }

    /// <summary>True for joints that split the skeleton into several bone branches (hips, chest or a shoulder
    /// with two arms). Rotating them with a limb IK chain moves unrelated parts of the model.</summary>
    private bool IsBranchingJoint(int nodeIndex)
    {
        var nodes = _scene!.Nodes;
        if (nodeIndex < 0 || nodeIndex >= nodes.Count) return false;
        int branches = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Parent != nodeIndex) continue;
            int real = i;
            int guard = 0;
            // Walk through FBX transform helper wrappers to find the real child bone.
            while (real >= 0 && IsTransformHelperNode(nodes[real]) && guard++ < 8)
            {
                int next = -1, count = 0;
                for (int j = 0; j < nodes.Count; j++)
                    if (nodes[j].Parent == real) { next = j; count++; }
                real = count == 1 ? next : -1;
            }
            if (real < 0 || IsTransformHelperNode(nodes[real])) continue;
            if (++branches > 1) return true;
        }
        return false;
    }

    /// <summary>Forward direction of the rig on the ground plane, averaged from both foot-to-toe directions of
    /// the rest pose. Both feet are used so splayed feet (toes pointing outward) keep the body forward in the
    /// middle instead of tilting every knee or elbow bend toward one side.</summary>
    private bool TryGetHumanoidForward(out Vector3 forward)
    {
        forward = Vector3.UnitZ;
        if (_scene == null) return false;
        var rig = HumanoidRigDetector.Detect(_scene);
        int Find(HumanBoneId id) => rig.TryGetValue(id, out int n) ? n : -1;
        Vector3 sum = Vector3.Zero;
        int count = 0;
        foreach (var (footId, toeId) in new[] { (HumanBoneId.LeftFoot, HumanBoneId.LeftToes), (HumanBoneId.RightFoot, HumanBoneId.RightToes) })
        {
            int foot = Find(footId), toe = Find(toeId);
            if (foot < 0 || toe < 0 || foot == toe) continue;
            if (!TryGetRestWorldPosition(foot, out var footPos) || !TryGetRestWorldPosition(toe, out var toePos)) continue;
            Vector3 f = toePos - footPos;
            f.Y = 0f;
            if (f.LengthSquared() <= 1e-8f) continue;
            sum += Vector3.Normalize(f);
            count++;
        }
        if (count == 0 || sum.LengthSquared() <= 1e-8f) return false;
        forward = Vector3.Normalize(sum);
        return true;
    }

    /// <summary>Natural bend direction of humanoid knees (forward) and elbows (backward), taken from the rest
    /// pose foot-to-toe direction. Cached per scene.</summary>
    private bool TryGetHumanoidLimbBendDir(int endNode, out Vector3 bendDir)
    {
        bendDir = default;
        if (_scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return false;
        if (!ReferenceEquals(_limbBendHintScene, _scene))
        {
            _limbBendHintScene = _scene;
            _limbBendHints.Clear();
            var rig = HumanoidRigDetector.Detect(_scene);
            int Find(HumanBoneId id) => rig.TryGetValue(id, out int n) ? n : -1;
            Vector3 forward = TryGetHumanoidForward(out var fwd) ? fwd : Vector3.UnitZ;
            foreach (var (id, sign) in new[]
            {
                (HumanBoneId.LeftFoot, 1f), (HumanBoneId.RightFoot, 1f),
                (HumanBoneId.LeftHand, -1f), (HumanBoneId.RightHand, -1f)
            })
            {
                int n = Find(id);
                if (n >= 0) _limbBendHints[n] = forward * sign;
            }
        }
        return _limbBendHints.TryGetValue(endNode, out bendDir);
    }

    /// <summary>Fallback bend direction for a straight limb when there is no pole or the plane is automatic.</summary>
    private Vector3 IkPlaneDirection(Vector3 axis)
    {
        if (IkPlaneAuto)
        {
            // Straight legs point down: bend them forward (+Z). Any other straight limb bends up (+Y).
            if (MathF.Abs(axis.Y) > 0.9f) return MathF.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
            return Vector3.UnitY;
        }
        return IkPlane switch
        {
            IkPlane.XY => Vector3.UnitY,
            IkPlane.XZ => Vector3.UnitZ,
            _ => Vector3.Normalize(new Vector3(0f, 1f, 1f))
        };
    }

    /// <summary>Bend direction perpendicular to the chain axis: the pole handle or pole node when one is set,
    /// the current bend of the limb in automatic mode, or the selected plane as a fallback.</summary>
    private Vector3 IkPerpendicular(int endNode, Vector3 targetDir, Vector3 upperPos, Vector3 midPos, Vector3 endPos, float upperLength,
        Matrix4x4[] world, out bool hasHint)
    {
        Vector3 hint;
        bool explicitPole = false;
        bool naturalBend = false;
        bool hasNatural = TryGetHumanoidLimbBendDir(endNode, out var naturalDir);
        Vector3? poleHint = null;
        if (IkPoleWorld is Vector3 poleWorld && IsFinite(poleWorld)) poleHint = poleWorld - upperPos;
        else if (IkPoleNode >= 0 && IkPoleNode < world.Length) poleHint = world[IkPoleNode].Translation - upperPos;
        if (poleHint is Vector3 poleVec)
        {
            // A pole that sits on the straight limb line (the automatic pole is the knee of a straight
            // T-pose leg) does not define a bend side: a target that tilts away projects the pole to the
            // other side and flips the knee or elbow backwards, where the directional limit blocks it and the
            // limb cannot reach the target. Only while the pole is on the line do humanoid limbs bend toward
            // their natural direction; a pole dragged away from the limb stays in the user's control.
            Vector3 limbLine = endPos - upperPos;
            float offAxis = limbLine.LengthSquared() > 1e-10f
                ? (poleVec - limbLine * (Vector3.Dot(poleVec, limbLine) / limbLine.LengthSquared())).Length()
                : poleVec.Length();
            if (hasNatural && offAxis < upperLength * 0.05f)
            {
                hint = naturalDir;
                naturalBend = true;
            }
            else if (hasNatural && HumanoidJointLimitsEnabled)
            {
                // With human limits on, a knee or elbow can only bend near its natural hinge (18 degrees of
                // sideways). Use the pole, but keep its direction inside the allowed hinge cone and never
                // on the hyperextension side: the user keeps the pole control and the solve still reaches
                // the target without fighting the directional limit.
                Vector3 polePerp = poleVec - targetDir * Vector3.Dot(poleVec, targetDir);
                Vector3 natPerp = naturalDir - targetDir * Vector3.Dot(naturalDir, targetDir);
                if (polePerp.LengthSquared() <= 1e-10f || natPerp.LengthSquared() <= 1e-10f ||
                    Vector3.Dot(polePerp, natPerp) <= 0f)
                {
                    hint = naturalDir;
                    naturalBend = true;
                }
                else
                {
                    natPerp = Vector3.Normalize(natPerp);
                    polePerp = Vector3.Normalize(polePerp);
                    float angle = MathF.Acos(Math.Clamp(Vector3.Dot(natPerp, polePerp), -1f, 1f));
                    const float maxSide = 12f * MathF.PI / 180f;
                    if (angle > maxSide)
                    {
                        Vector3 side = Vector3.Cross(natPerp, polePerp);
                        if (side.LengthSquared() > 1e-10f)
                            polePerp = Vector3.Normalize(natPerp * MathF.Cos(maxSide) +
                                Vector3.Cross(Vector3.Normalize(side), natPerp) * MathF.Sin(maxSide));
                    }
                    hint = polePerp;
                    explicitPole = true;
                }
            }
            else
            {
                hint = poleVec;
                explicitPole = true;
            }
        }
        else if (hasNatural)
        {
            // Knees bend forward and elbows bend back, whatever the target height or reach. Without this a
            // straight T-pose limb can pick a plane that makes the joint hyperextend.
            hint = naturalDir;
            naturalBend = true;
        }
        else
        {
            hint = IkPlaneDirection(targetDir);
        }
        Vector3 perp = hint - targetDir * Vector3.Dot(hint, targetDir);
        if (!explicitPole && !naturalBend && IkPlaneAuto)
        {
            // Keep the current bend only when the limb is really bent. A straight rest limb (T-pose) must use
            // the fallback bend direction instead of the tiny off-axis angle to the target.
            Vector3 upperVec = midPos - upperPos;
            Vector3 lowerVec = endPos - midPos;
            float lowerLength = lowerVec.Length();
            Vector3 currentBend = Vector3.Cross(upperVec, lowerVec);
            if (upperLength > 1e-5f && lowerLength > 1e-5f && currentBend.Length() > upperLength * lowerLength * 0.05f)
            {
                Vector3 currentPerp = upperVec - targetDir * Vector3.Dot(upperVec, targetDir);
                if (currentPerp.LengthSquared() > 1e-8f) perp = currentPerp;
            }
        }
        hasHint = true;
        return perp;
    }

    /// <summary>Maximum flexion the solver may use for the joint <paramref name="midNode"/>: the configured
    /// maximum, capped by the humanoid swing limit of a knee or elbow when the human limits are on, so the
    /// handle stops at the reach the limit really allows instead of letting the joint clamp the result.</summary>
    private float EffectiveIkMaxFlexionDeg(int midNode)
    {
        float maxFlex = Math.Clamp(IkMaxFlexionDeg, MathF.Max(0f, IkMinFlexionDeg), 180f);
        if (!HumanoidJointLimitsEnabled) return maxFlex;
        if (TryGetHumanoidJointLimits(midNode, out float swing, out _, out _))
            maxFlex = MathF.Min(maxFlex, Math.Clamp(swing, 0f, 180f));
        return maxFlex;
    }

    /// <summary>Clamps a desired IK target to the reach of a chain so the preview handle stays on the limb
    /// instead of floating away. Two-bone limbs use their knee or elbow flexion limit; longer chains, splines
    /// and single joints keep the target inside the real length of the bones.</summary>
    public bool TryClampIkTarget(int endNode, Vector3 targetWorld, out Vector3 clamped, float stretchMax = 0f)
    {
        clamped = targetWorld;
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count || !IsFinite(targetWorld)) return false;
        var chain = CollectIkChain(endNode, IkChainLength);
        if (chain.Count == 2)
        {
            var world2 = ComputeWorkingWorld();
            int mid = chain[0], upper = chain[1];
            Vector3 s2 = world2[upper].Translation, e2 = world2[mid].Translation, h2 = world2[endNode].Translation;
            float l1 = Vector3.Distance(s2, e2), l2 = Vector3.Distance(e2, h2);
            if (l1 < 1e-5f || l2 < 1e-5f) return false;
            Vector3 offset = targetWorld - s2;
            float dist = offset.Length();
            if (dist < 1e-6f) return false;
            float margin = MathF.Max(1e-4f, (l1 + l2) * 5e-4f);
            float minFlex = Math.Clamp(IkMinFlexionDeg, 0f, 170f) * MathF.PI / 180f;
            float maxFlex = EffectiveIkMaxFlexionDeg(mid) * MathF.PI / 180f;
            float maxReach = MathF.Sqrt(MathF.Max(0f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * MathF.Cos(minFlex)));
            float minFlexReach = MathF.Sqrt(MathF.Max(0f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * MathF.Cos(maxFlex)));
            float compressMax = _ikLimbs.TryGetValue(endNode, out var clampSetup) ? Math.Clamp(clampSetup.CompressMax, 0f, 0.6f) : 0f;
            float nearest = MathF.Max(MathF.Abs(l1 - l2), minFlexReach) * (1f - compressMax) + margin;
            float farthest = stretchMax > 1e-4f
                ? MathF.Max(nearest + margin, (l1 + l2) * (1f + Math.Clamp(stretchMax, 0f, 1f)) - margin)
                : MathF.Min(l1 + l2 - margin, MathF.Max(nearest + margin, maxReach - margin));
            float clampedDist = Math.Clamp(dist, nearest, farthest);
            if (MathF.Abs(clampedDist - dist) < 1e-5f) return false;
            clamped = s2 + offset / dist * clampedDist;
            return true;
        }
        // One joint, three or four joints, or a spline: clamp around the top bone of the chain.
        List<int> nodes;
        bool splineLimb = _ikLimbs.TryGetValue(endNode, out var splineClampSetup) && splineClampSetup.Enabled &&
                          splineClampSetup.UseSpline && splineClampSetup.SplinePoints.Length == 4;
        if (splineLimb)
        {
            int requested = splineClampSetup!.SplineBones >= 2 ? splineClampSetup.SplineBones :
                (splineClampSetup.ChainLengthOverride > 0 ? splineClampSetup.ChainLengthOverride : 4);
            nodes = CollectSplineBones(endNode, Math.Clamp(requested, 2, 8));
        }
        else
        {
            nodes = new List<int>(chain.Count + 1);
            for (int i = chain.Count - 1; i >= 0; i--) nodes.Add(chain[i]);
            nodes.Add(endNode);
        }
        if (nodes.Count < 2) return false;
        var world = ComputeWorkingWorld();
        if (nodes.Any(n => n < 0 || n >= world.Length)) return false;
        float reach = 0f;
        for (int i = 0; i + 1 < nodes.Count; i++)
            reach += Vector3.Distance(world[nodes[i]].Translation, world[nodes[i + 1]].Translation);
        if (reach < 1e-5f) return false;
        Vector3 root = world[nodes[0]].Translation;
        Vector3 offsetChain = targetWorld - root;
        float distChain = offsetChain.Length();
        if (distChain < 1e-6f) return false;
        float chainMargin = MathF.Max(1e-4f, reach * 5e-4f);
        float chainFarthest = stretchMax > 1e-4f
            ? MathF.Max(chainMargin, reach * (1f + Math.Clamp(stretchMax, 0f, 1f)) - chainMargin)
            : MathF.Max(chainMargin, reach - chainMargin);
        // A chain of one joint rotates its child at a fixed distance from the joint.
        float chainNearest = nodes.Count == 2 ? chainFarthest : chainMargin;
        float chainDist = Math.Clamp(distChain, chainNearest, chainFarthest);
        if (MathF.Abs(chainDist - distChain) < 1e-5f) return false;
        clamped = root + offsetChain / distChain * chainDist;
        return true;
    }

    /// <summary>Distance from the limb end to its target under which the IK target handle may refine itself to
    /// the pointer (small perspective and scale error). A limb held back by a joint limit or by a short chain
    /// stays farther away, and its handle must stay on the target instead of chasing the cursor.</summary>
    public float IkTargetRefineTolerance(int endNode)
    {
        if (!_hasPose || _scene == null || endNode < 0 || endNode >= _scene.Nodes.Count) return 1e-3f;
        var world = ComputeWorkingWorld();
        List<int> nodes;
        bool splineLimb = _ikLimbs.TryGetValue(endNode, out var setup) && setup.Enabled &&
                          setup.UseSpline && setup.SplinePoints.Length == 4;
        if (splineLimb)
        {
            int requested = setup!.SplineBones >= 2 ? setup.SplineBones :
                (setup.ChainLengthOverride > 0 ? setup.ChainLengthOverride : 4);
            nodes = CollectSplineBones(endNode, Math.Clamp(requested, 2, 8));
        }
        else
        {
            var chain = CollectIkChain(endNode, IkChainLength);
            nodes = new List<int>(chain.Count + 1);
            for (int i = chain.Count - 1; i >= 0; i--) nodes.Add(chain[i]);
            nodes.Add(endNode);
        }
        if (nodes.Count < 2 || nodes.Any(n => n < 0 || n >= world.Length)) return 1e-3f;
        float reach = 0f;
        for (int i = 0; i + 1 < nodes.Count; i++)
            reach += Vector3.Distance(world[nodes[i]].Translation, world[nodes[i + 1]].Translation);
        if (reach < 1e-4f) return 1e-3f;
        return MathF.Max(reach * 0.002f, 1e-3f);
    }

    /// <summary>Solves IK for the end bone so it reaches <paramref name="targetWorld"/>. With IK pinning on, an existing
    /// pin is used instead of the given point; without a pin, the given point becomes the pin. The chain counts
    /// real parent bones and skips transform helper nodes. Root bones (hips, model root) move toward the target.</summary>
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
        // Spline IK limbs (feet, hands, tails, ropes) follow their Bezier curve. The dragged target moves
        // the curve end; the root control point stays on the limb root and the middle handles keep their shape.
        bool splineSolve = _ikLimbs.TryGetValue(endNode, out var splineSetup) && splineSetup.Enabled &&
            splineSetup.UseSpline && splineSetup.SplinePoints.Length == 4 && !_bypassSplineSolver;
        if (splineSolve && splineSetup != null)
        {
            Vector3 splineTarget = targetWorld;
            if (TryClampIkTarget(endNode, splineTarget, out var splineClamped, _ikStretchMax)) splineTarget = splineClamped;
            SyncIkSplineEnd(endNode, splineSetup, splineTarget);
            return SolveSplineIkLimb(endNode, splineSetup, IkBlend);
        }
        var chain = CollectIkChain(endNode, IkChainLength);
        // No real parent bone to rotate (hips or scene root): move the bone itself to the target.
        if (chain.Count == 0 || (chain.Count == 1 && _scene.Nodes[chain[0]].Parent < 0))
            return TranslateIkEnd(endNode, targetWorld);
        // Locked bones are never moved by IK.
        if (chain.Any(j => IsLockedForEdit(j, AnimationPropertyKind.Rotation))) return false;
        var oldRot = new Dictionary<int, Quaternion>();
        var newRot = new Dictionary<int, Quaternion>();
        foreach (int joint in chain)
        {
            var q = Quaternion.Normalize(_workRot[joint]);
            oldRot[joint] = q;
            newRot[joint] = q;
        }
        // Stretch: when the target is out of reach and the limb allows it, scale the chain bones along their
        // length (local Y) up to the stretch limit. The scales go back to the base scale when the target returns
        // inside the normal reach.
        bool scaleChanged = false;
        if (chain.Count == 2 && (_ikStretchMax > 1e-4f || _ikCompressMax > 1e-4f))
        {
            foreach (int joint in chain)
            {
                Vector3 baseScale = _scene.Nodes[joint].BaseScale;
                if (Vector3.DistanceSquared(baseScale, _workScale[joint]) > 1e-10f)
                {
                    _workScale[joint] = baseScale;
                    scaleChanged = true;
                }
            }
            var scaleWorld = ComputeWorkingWorld();
            Vector3 rootPos = scaleWorld[chain[1]].Translation;
            float l1s = Vector3.Distance(rootPos, scaleWorld[chain[0]].Translation);
            float l2s = Vector3.Distance(scaleWorld[chain[0]].Translation, scaleWorld[endNode].Translation);
            float reach = l1s + l2s;
            float want = Vector3.Distance(rootPos, targetWorld);
            if (reach > 1e-5f && want > reach && _ikStretchMax > 1e-4f)
            {
                float stretch = MathF.Min(want / reach, 1f + Math.Clamp(_ikStretchMax, 0f, 1f));
                // Elastic mode keeps the bone volume: thinner cross-section while the chain stretches.
                float thin = _ikElasticStretch && stretch > 1e-4f ? 1f / MathF.Sqrt(stretch) : 1f;
                foreach (int joint in chain)
                {
                    Vector3 baseScale = _scene.Nodes[joint].BaseScale;
                    _workScale[joint] = new Vector3(baseScale.X * thin, baseScale.Y * stretch, baseScale.Z * thin);
                }
                scaleChanged = true;
            }
            else if (_ikCompressMax > 1e-4f)
            {
                // Compression: when the target is closer than the minimum fold distance, shorten both bones and
                // widen them by 1/sqrt(k) so the limb keeps its volume (k = length factor).
                float maxFlexC = Math.Clamp(IkMaxFlexionDeg, MathF.Max(0f, IkMinFlexionDeg), 180f) * MathF.PI / 180f;
                float minReachNatural = MathF.Sqrt(MathF.Max(0f, l1s * l1s + l2s * l2s + 2f * l1s * l2s * MathF.Cos(maxFlexC)));
                if (minReachNatural > 1e-5f && want < minReachNatural)
                {
                    float k = Math.Clamp(want / minReachNatural, 1f - Math.Clamp(_ikCompressMax, 0f, 0.6f), 1f);
                    float widen = 1f / MathF.Sqrt(MathF.Max(k, 1e-4f));
                    foreach (int joint in chain)
                    {
                        Vector3 baseScale = _scene.Nodes[joint].BaseScale;
                        _workScale[joint] = new Vector3(baseScale.X * widen, baseScale.Y * k, baseScale.Z * widen);
                    }
                    scaleChanged = true;
                }
            }
        }
        var world = ComputeWorkingWorld();
        bool ok = false;
        long cacheKey = 0;
        bool useCache = !scaleChanged;
        if (useCache)
        {
            cacheKey = IkSolveKey(endNode, chain, world, targetWorld);
            if (_ikSolveCache.TryGetValue(endNode, out var cached) && cached.Key == cacheKey)
            {
                bool applied = false;
                foreach (int joint in chain)
                    if (cached.Rot.TryGetValue(joint, out var cq) && !QuatClose(cq, _workRot[joint]))
                    {
                        _workRot[joint] = cq;
                        applied = true;
                    }
                IkCacheHits++;
                LastIkSolveMs = 0;
                LastIkIterations = 0;
                if (applied) LastIkResidual = 0f;
                UpdateAutoPoleAfterSolve(endNode);
                return applied;
            }
            IkCacheMisses++;
        }
        var solveWatch = System.Diagnostics.Stopwatch.StartNew();
        LastIkIterations = 0;
        if (chain.Count == 2)
        {
            LastIkIterations = 1;
            ok = SolveTwoBoneIk(chain[0], chain[1], endNode, targetWorld, world, newRot, oldRot);
            if (!ok)
                foreach (int joint in chain) newRot[joint] = oldRot[joint];
        }
        if (!ok)
        {
            // Warm start: chains of 3 or 4 bones start from the previous frame solution when it is close in time.
            if (_ikWarmStart.TryGetValue(endNode, out var warm) && warm.Rot.Count > 0 && Math.Abs(warm.Frame - CurrentFrame) <= 1)
                foreach (int joint in chain)
                    if (warm.Rot.TryGetValue(joint, out var warmRot)) newRot[joint] = warmRot;
            SolveCcdIk(chain, endNode, targetWorld, newRot);
        }
        if (ok && chain.Count == 2 && _ikTwistShare > 1e-4f)
            ApplyTwistShare(chain[0], chain[1], endNode, targetWorld, world, newRot);
        bool changed = scaleChanged;
        foreach (int joint in chain)
        {
            Quaternion target = Quaternion.Normalize(newRot[joint]);
            if (IkBlend < 1f) target = Quaternion.Normalize(Quaternion.Slerp(oldRot[joint], target, IkBlend));
            target = ApplyRotationLocks(joint, oldRot[joint], target);
            newRot[joint] = target;
            if (!QuatClose(target, oldRot[joint])) changed = true;
        }
        if (!changed)
        {
            UpdateAutoPoleAfterSolve(endNode);
            return false;
        }
        if (useCache)
        {
            // Store the final (limited and twisted) rotations keyed by the solved joint positions, so the
            // many display refreshes at the same frame reuse the solution without touching keys or undo.
            var solvedWorld = new Matrix4x4[world.Length];
            ComputeWorldWith(newRot, solvedWorld);
            long solvedKey = IkSolveKey(endNode, chain, solvedWorld, targetWorld);
            var entry = new IkSolveCacheEntry { Key = solvedKey };
            foreach (int joint in chain) entry.Rot[joint] = newRot[joint];
            _ikSolveCache[endNode] = entry;
            var warmEntry = new IkWarmStart { Frame = CurrentFrame, Target = targetWorld };
            foreach (int joint in chain) warmEntry.Rot[joint] = newRot[joint];
            _ikWarmStart[endNode] = warmEntry;
            LastIkResidual = Vector3.Distance(solvedWorld[endNode].Translation, targetWorld);
        }
        LastIkSolveMs = solveWatch.Elapsed.TotalMilliseconds;
        bool willWrite = AutoKey != AutoKeyMode.Off && chain.Any(j =>
            (!QuatClose(newRot[j], oldRot[j]) && IkKeyDeltaAllowed(newRot[j], oldRot[j]) && ShouldWriteKey(j, AnimationPropertyKind.Rotation)) ||
            (scaleChanged && ShouldWriteKey(j, AnimationPropertyKind.Scale)));
        if (willWrite) PushUndo(AnimationUndoKind.Ik);
        else PushPoseUndo();
        bool anyKey = false;
        foreach (int joint in chain)
        {
            if (QuatClose(newRot[joint], oldRot[joint])) continue;
            _workRot[joint] = newRot[joint];
            if (AutoKey != AutoKeyMode.Off && IkKeyDeltaAllowed(newRot[joint], oldRot[joint]) &&
                WritePoseProperty(_animation, joint, AnimationPropertyKind.Rotation,
                    LocalPoseAt(joint), AutoKey == AutoKeyMode.Update))
                anyKey = true;
        }
        if (scaleChanged && AutoKey != AutoKeyMode.Off)
        {
            foreach (int joint in chain)
            {
                if (WritePoseProperty(_animation, joint, AnimationPropertyKind.Scale, LocalPoseAt(joint), AutoKey == AutoKeyMode.Update))
                    anyKey = true;
            }
        }
        if (anyKey) MarkAnimationChangedFromPose();
        UpdateAutoPoleAfterSolve(endNode);
        return true;
    }

    /// <summary>Automatic pole: the pole handle of a limb stays on its current knee or elbow bend, so dragging
    /// the target keeps bending the joint the same way without moving the pole by hand.</summary>
    private void UpdateAutoPoleAfterSolve(int endNode)
    {
        if (!_hasPose || _scene == null || !_ikLimbs.TryGetValue(endNode, out var setup) || setup == null || !setup.Enabled) return;
        if (!setup.HasPole || setup.UsePoleNumeric || setup.PoleNode >= 0) return;
        var chain = CollectIkChain(endNode, IkChainLength);
        if (chain.Count == 0) return;
        int joint = chain[0];
        if (joint < 0 || joint >= _scene.Nodes.Count) return;
        var world = ComputeWorkingWorld();
        if (world == null || joint >= world.Length) return;
        Vector3 knee = world[joint].Translation;
        if (!IsFinite(knee)) return;
        setup.Pole = knee;
        if (setup.PoleFollowsBody) TryStoreIkPoleLocal(endNode, setup, knee);
    }

    /// <summary>IK fallback for root bones: moves the bone toward the target in world space, respecting position
    /// locks and Auto-key. It uses the same undo grouping as the rotation IK.</summary>
    private bool TranslateIkEnd(int endNode, Vector3 targetWorld)
    {
        if (IsLockedForEdit(endNode, AnimationPropertyKind.Position)) return false;
        int n = _scene!.Nodes.Count;
        if (endNode < 0 || endNode >= n || _workPos.Length < n) return false;
        var world = ComputeWorkingWorld();
        Vector3 current = world[endNode].Translation;
        Vector3 delta = (targetWorld - current) * IkBlend;
        if (!IsFinite(delta) || delta.LengthSquared() < 1e-14f) return false;
        int parent = _scene.Nodes[endNode].Parent;
        Vector3 localDelta = parent >= 0 && parent < n
            ? WorldDeltaToLocal(world[parent], delta)
            : delta / (_scene.RescaleFactor > 1e-8f ? _scene.RescaleFactor : 1f);
        if (_posLocks[0]) localDelta.X = 0f;
        if (_posLocks[1]) localDelta.Y = 0f;
        if (_posLocks[2]) localDelta.Z = 0f;
        if (!IsFinite(localDelta) || localDelta.LengthSquared() < 1e-16f) return false;
        Vector3 next = _workPos[endNode] + localDelta;
        if (!IsFinite(next)) return false;
        bool write = AutoKey != AutoKeyMode.Off && ShouldWriteKey(endNode, AnimationPropertyKind.Position);
        if (write) PushUndo();
        else PushPoseUndo();
        _workPos[endNode] = next;
        bool anyKey = false;
        if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, endNode, AnimationPropertyKind.Position,
                LocalPoseAt(endNode), AutoKey == AutoKeyMode.Update))
            anyKey = true;
        if (anyKey) MarkAnimationChangedFromPose();
        return true;
    }

    /// <summary>Solves two-bone IK for an explicit upper/middle leg hierarchy. This is needed for FBX rigs that
    /// insert transform helper nodes between the real bones, where walking the parent chain skips the bones that
    /// actually move the limb. The end bone is not rotated.</summary>
    public bool SolveTwoBoneIkByNodes(int upperNode, int midNode, int endNode, Vector3 targetWorld)
    {
        if (!_hasPose || _scene == null || !IsFinite(targetWorld)) return false;
        int n = _scene.Nodes.Count;
        if (upperNode < 0 || midNode < 0 || endNode < 0 || upperNode >= n || midNode >= n || endNode >= n) return false;
        if (_workRot.Length < n || upperNode == midNode || midNode == endNode) return false;
        var joints = new[] { midNode, upperNode };
        var oldRot = new Dictionary<int, Quaternion>();
        var newRot = new Dictionary<int, Quaternion>();
        foreach (int joint in joints)
        {
            var q = Quaternion.Normalize(_workRot[joint]);
            oldRot[joint] = q;
            newRot[joint] = q;
        }
        var world = ComputeWorkingWorld();
        if (!SolveTwoBoneIk(midNode, upperNode, endNode, targetWorld, world, newRot, oldRot)) return false;
        bool changed = false;
        foreach (int joint in joints)
        {
            Quaternion target = Quaternion.Normalize(newRot[joint]);
            target = ApplyRotationLocks(joint, oldRot[joint], target);
            newRot[joint] = target;
            if (QuatDifferent(target, oldRot[joint])) changed = true;
        }
        if (!changed) return false;
        bool willWrite = AutoKey != AutoKeyMode.Off && joints.Any(j =>
            QuatDifferent(newRot[j], oldRot[j]) && ShouldWriteKey(j, AnimationPropertyKind.Rotation));
        if (willWrite) PushUndo();
        else PushPoseUndo();
        bool anyKey = false;
        foreach (int joint in joints)
        {
            if (!QuatDifferent(newRot[joint], oldRot[joint])) continue;
            _workRot[joint] = newRot[joint];
            if (AutoKey != AutoKeyMode.Off && WritePoseProperty(_animation, joint, AnimationPropertyKind.Rotation,
                    LocalPoseAt(joint), AutoKey == AutoKeyMode.Update))
                anyKey = true;
        }
        if (anyKey) MarkAnimationChangedFromPose();
        return true;
    }

    private long IkSolveKey(int endNode, List<int> chain, Matrix4x4[] world, Vector3 target)
    {
        var h = new HashCode();
        h.Add(endNode);
        h.Add(CurrentFrame);
        h.Add(_ikChainLength);
        h.Add(_ikBlend);
        h.Add(_ikStretchMax);
        h.Add(_ikCompressMax);
        h.Add(_ikTwistShare);
        h.Add(_ikMinFlexionDeg);
        h.Add(_ikMaxFlexionDeg);
        h.Add(_ikSoftLimitDeg);
        h.Add(target);
        h.Add(IkPoleWorld);
        h.Add(IkPoleNode);
        foreach (int joint in chain)
        {
            h.Add(world[joint].Translation);
            int parent = _scene!.Nodes[joint].Parent;
            if (parent >= 0 && parent < world.Length && Matrix4x4.Decompose(world[parent], out _, out var pq, out _))
            {
                h.Add(pq.X); h.Add(pq.Y); h.Add(pq.Z); h.Add(pq.W);
            }
        }
        h.Add(world[endNode].Translation);
        return h.ToHashCode();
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
        float minFlex = Math.Clamp(IkMinFlexionDeg, 0f, 170f) * MathF.PI / 180f;
        float maxFlex = EffectiveIkMaxFlexionDeg(mid) * MathF.PI / 180f;
        float maxReach = MathF.Sqrt(MathF.Max(0f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * MathF.Cos(minFlex)));
        float minFlexReach = MathF.Sqrt(MathF.Max(0f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * MathF.Cos(maxFlex)));
        float farLimit = MathF.Max(MathF.Abs(l1 - l2) + 2e-4f, maxReach - 1e-4f);
        float nearLimit = MathF.Max(MathF.Abs(l1 - l2) + 1e-4f, MathF.Min(farLimit, minFlexReach + 1e-4f));
        float d = Math.Clamp(MathF.Max(dist, 1e-6f), nearLimit, farLimit);
        Vector3 aimTarget = s + targetDir * d;
        Vector3 perp = IkPerpendicular(endNode, targetDir, s, world[mid].Translation, h, l1, world, out _);
        if (perp.LengthSquared() < 1e-8f && _lastIkBend.TryGetValue(endNode, out var lastBend) && lastBend.LengthSquared() > 1e-10f)
        {
            Vector3 lp = lastBend - targetDir * Vector3.Dot(lastBend, targetDir);
            if (lp.LengthSquared() > 1e-10f) perp = lp;
        }
        if (perp.LengthSquared() < 1e-8f)
        {
            Vector3 alt = MathF.Abs(targetDir.Y) < 0.9f ? Vector3.UnitY
                : MathF.Abs(targetDir.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
            perp = alt - targetDir * Vector3.Dot(alt, targetDir);
        }
        if (perp.LengthSquared() < 1e-10f) return false;
        perp = Vector3.Normalize(perp);
        // Remember the side the limb bends to so a pole close to the chain line never flips the knee.
        _lastIkBend[endNode] = perp;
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
        Vector3 v1 = aimTarget - e1;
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
        ComputeWorldWith(newRot, world);
        // If the chain is straight, bend the middle joint slightly toward the pole/plane hint first. Without this,
        // every CCD rotation of a target on the chain axis is zero and the chain stays straight.
        if (chain.Count > 0)
        {
            Vector3 rootPos = world[chain[0]].Translation;
            Vector3 endPos = world[endNode].Translation;
            Vector3 chainVec = endPos - rootPos;
            float chainLen = chainVec.Length();
            if (chainLen > 1e-6f)
            {
                Vector3 chainDir = chainVec / chainLen;
                float maxPerp = 0f;
                foreach (int joint in chain)
                {
                    Vector3 offset = world[joint].Translation - rootPos;
                    Vector3 perpOffset = offset - chainDir * Vector3.Dot(offset, chainDir);
                    maxPerp = MathF.Max(maxPerp, perpOffset.Length());
                }
                if (maxPerp < MathF.Max(1e-5f, chainLen * 1e-3f))
                {
                    Vector3 hint;
                    if (IkPoleWorld is Vector3 poleWorld && IsFinite(poleWorld))
                        hint = poleWorld - rootPos;
                    else if (IkPoleNode >= 0 && IkPoleNode < n)
                        hint = world[IkPoleNode].Translation - rootPos;
                    else
                        hint = IkPlaneDirection(chainDir);
                    Vector3 bendPerp = hint - chainDir * Vector3.Dot(hint, chainDir);
                    if (bendPerp.LengthSquared() < 1e-8f)
                    {
                        Vector3 alt = MathF.Abs(chainDir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                        bendPerp = alt - chainDir * Vector3.Dot(alt, chainDir);
                    }
                    if (bendPerp.LengthSquared() > 1e-10f)
                    {
                        Vector3 bendAxis = Vector3.Cross(chainDir, Vector3.Normalize(bendPerp));
                        if (bendAxis.LengthSquared() > 1e-10f)
                        {
                            int joint = chain[chain.Count / 2];
                            Matrix4x4 bendWorld = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(bendAxis), 0.12f);
                            Matrix4x4 rpBend = ParentWorldRotation(world, joint);
                            Matrix4x4 localBend = Matrix4x4.CreateFromQuaternion(newRot[joint]) * rpBend * bendWorld * Matrix4x4.Transpose(rpBend);
                            newRot[joint] = QuatFromMatrix(localBend);
                        }
                    }
                }
            }
        }
        _ikOscillation.Remove(endNode);
        float chainLength = 1f;
        {
            float sum = 0f;
            Vector3 rootP = world[chain.Count > 0 ? chain[^1] : endNode].Translation;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                Vector3 p = world[chain[i]].Translation;
                sum += Vector3.Distance(rootP, p);
                rootP = p;
            }
            if (chain.Count > 0) sum += Vector3.Distance(rootP, world[endNode].Translation);
            if (sum > 1e-4f) chainLength = sum;
        }
        float ccdTol = MathF.Max(1e-6f, IkTolerance * chainLength);
        float ccdTolSq = ccdTol * ccdTol;
        float bestError = float.MaxValue;
        int stall = 0;
        int maxIter = Math.Clamp(_ikIterations, 1, 64);
        for (int iter = 0; iter < maxIter; iter++)
        {
            LastIkIterations++;
            ComputeWorldWith(newRot, world);
            float errNow = Vector3.Distance(world[endNode].Translation, target);
            if (errNow < ccdTol) break;
            if (errNow < bestError - ccdTol * 0.05f) { bestError = errNow; stall = 0; }
            else if (++stall >= 3) { _ikOscillation.Add(endNode); break; }
            foreach (int joint in chain)
            {
                Vector3 jp = world[joint].Translation;
                Vector3 ep = world[endNode].Translation;
                if (Vector3.DistanceSquared(ep, target) < ccdTolSq) break;
                Vector3 v0 = ep - jp;
                Vector3 v1 = target - jp;
                if (v0.LengthSquared() < 1e-12f || v1.LengthSquared() < 1e-12f) continue;
                Matrix4x4 dWorld = RotationBetween(v0, v1);
                Matrix4x4 rp = ParentWorldRotation(world, joint);
                Matrix4x4 localM = Matrix4x4.CreateFromQuaternion(newRot[joint]) * rp * dWorld * Matrix4x4.Transpose(rp);
                newRot[joint] = QuatFromMatrix(localM);
                ComputeWorldWith(newRot, world);
            }
            if (Vector3.DistanceSquared(world[endNode].Translation, target) < ccdTolSq) break;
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

    private static Vector3 WorldDeltaToLocal(Matrix4x4 parentWorld, Vector3 worldDelta)
    {
        // Invert the whole parent transform so rotated, scaled or sheared roots stay exact.
        if (Matrix4x4.Invert(parentWorld, out var inverse)) return Vector3.TransformNormal(worldDelta, inverse);
        if (!Matrix4x4.Decompose(parentWorld, out var scale, out var rot, out _))
        {
            scale = Vector3.One;
            rot = Quaternion.Identity;
        }
        float sx = MathF.Abs(scale.X) > 1e-8f ? scale.X : 1f;
        float sy = MathF.Abs(scale.Y) > 1e-8f ? scale.Y : 1f;
        float sz = MathF.Abs(scale.Z) > 1e-8f ? scale.Z : 1f;
        Vector3 v = new(worldDelta.X / sx, worldDelta.Y / sy, worldDelta.Z / sz);
        return Vector3.Transform(v, Quaternion.Conjugate(QuatSafe(rot)));
    }

    private static Vector3 UnwrapEuler(Vector3 euler, Vector3 reference) => new(
        UnwrapAngle(euler.X, reference.X), UnwrapAngle(euler.Y, reference.Y), UnwrapAngle(euler.Z, reference.Z));

    private static float UnwrapAngle(float angle, float reference)
    {
        double turns = Math.Round((reference - angle) / 360.0);
        return (float)(angle + turns * 360.0);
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

    // Fine comparison for small IK corrections: the coarse QuatClose can ignore a correction that still leaves
    // a noticeable foot offset on long legs.
    private static bool QuatDifferent(Quaternion a, Quaternion b) =>
        MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))) < 1f - 1e-12f;

    private Quaternion ApplyRotationLocks(int nodeIndex, Quaternion oldRot, Quaternion newRot)
    {
        if (HasRotationLocks)
        {
            Vector3 oldE = AnimationSampler.ToEuler(oldRot);
            Vector3 newE = AnimationSampler.ToEuler(newRot);
            if (_rotLocks[0]) newE.X = oldE.X;
            if (_rotLocks[1]) newE.Y = oldE.Y;
            if (_rotLocks[2]) newE.Z = oldE.Z;
            newRot = QuatSafe(AnimationSampler.FromEuler(newE));
        }
        return ApplyJointLimit(nodeIndex, newRot);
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
        var state = _undo.Pop();
        var redoState = CaptureUndoState(state.Animation != null);
        redoState.Kind = state.Kind;
        _redo.Push(redoState);
        RestoreUndoState(state);
        _selection.Clear();
        SyncClipTiming();
        HasChanges = true;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var state = _redo.Pop();
        var undoState = CaptureUndoState(state.Animation != null);
        undoState.Kind = state.Kind;
        _undo.Push(undoState);
        RestoreUndoState(state);
        _selection.Clear();
        SyncClipTiming();
        HasChanges = true;
        return true;
    }

    private UndoState CaptureUndoState(bool includeAnimation)
    {
        var state = CaptureCompleteUndoState();
        if (!includeAnimation) state.Animation = null;
        return state;
    }

    private UndoState CaptureCompleteUndoState()
    {
        var state = new UndoState
        {
            Frame = CurrentFrame,
            Animation = AnimationCloner.Clone(_animation),
            IkPins = new Dictionary<int, Vector3>(_ikPins),
            JointMin = new Dictionary<int, Vector3>(_jointMinDeg),
            JointMax = new Dictionary<int, Vector3>(_jointMaxDeg),
            JointHinge = new Dictionary<int, int>(_jointHinge),
            IkChainLength = _ikChainLength,
            IkBlend = _ikBlend
        };
        if (_hasPose) state.Pose = CapturePose();
        if (_ikLimbs.Count > 0)
        {
            state.IkLimbs = new Dictionary<int, IkLimbSetup>(_ikLimbs.Count);
            foreach (var pair in _ikLimbs)
                if (pair.Value != null) state.IkLimbs[pair.Key] = CloneIkLimbSetup(pair.Value);
        }
        return state;
    }

    private void RestoreUndoState(UndoState state)
    {
        if (state.Animation != null) RestoreActiveAnimation(state.Animation);
        if (state.IkLimbs != null)
        {
            _ikLimbs.Clear();
            foreach (var pair in state.IkLimbs)
                _ikLimbs[pair.Key] = CloneIkLimbSetup(pair.Value);
        }
        if (state.IkPins != null)
        {
            _ikPins.Clear();
            foreach (var pair in state.IkPins) _ikPins[pair.Key] = pair.Value;
        }
        if (state.JointMin != null)
        {
            _jointMinDeg.Clear();
            foreach (var pair in state.JointMin) _jointMinDeg[pair.Key] = pair.Value;
        }
        if (state.JointMax != null)
        {
            _jointMaxDeg.Clear();
            foreach (var pair in state.JointMax) _jointMaxDeg[pair.Key] = pair.Value;
        }
        if (state.JointHinge != null)
        {
            _jointHinge.Clear();
            foreach (var pair in state.JointHinge) _jointHinge[pair.Key] = pair.Value;
        }
        if (state.IkChainLength.HasValue) _ikChainLength = state.IkChainLength.Value;
        if (state.IkBlend.HasValue) _ikBlend = state.IkBlend.Value;
        if (state.Pose != null && state.Frame == CurrentFrame) RestoreWorkingPose(state.Pose);
        else ResetPose();
    }

    private void RestoreWorkingPose(PoseData pose)
    {
        if (_scene == null) return;
        int n = _scene.Nodes.Count;
        EnsurePoseArrays(n);
        foreach (var (node, local) in pose.Bones)
        {
            if (node < 0 || node >= n || !IsFinitePose(local)) continue;
            _workPos[node] = local.Position;
            _workRot[node] = Quaternion.Normalize(local.Rotation);
            _workScale[node] = local.Scale;
        }
        _hasPose = true;
    }

    private void RestoreActiveAnimation(AnimationData restored)
    {
        if (_activeLayerIndex >= 0 && _activeLayerIndex < _rootAnimation.Layers.Count)
        {
            _animation = restored;
            _rootAnimation.Layers[_activeLayerIndex].Animation = restored;
        }
        else
        {
            _rootAnimation = restored;
            _animation = _rootAnimation;
            if (_activeClipIndex >= 0 && _activeClipIndex < _clips.Count) _clips[_activeClipIndex] = _rootAnimation;
        }
    }

    // ------------------------------------------------------------------ Clips, layers, events and tools

    private void BuildDeformSet()
    {
        _deformNodes.Clear();
        if (_scene == null) return;
        foreach (var mesh in _scene.Meshes)
        {
            if (mesh.Skin == null) continue;
            foreach (int bone in mesh.Skin.BoneNodes)
            {
                int cur = bone;
                while (cur >= 0 && cur < _scene.Nodes.Count && _deformNodes.Add(cur))
                    cur = _scene.Nodes[cur].Parent;
            }
        }
    }

    private void ReplaceRoot(AnimationData next)
    {
        _rootAnimation = next;
        _animation = next;
        _activeLayerIndex = -1;
        if (_activeClipIndex >= 0 && _activeClipIndex < _clips.Count) _clips[_activeClipIndex] = next;
    }

    public void SelectClip(int index)
    {
        if (index < 0 || index >= _clips.Count || index == _activeClipIndex) return;
        SaveActiveLayerAnimation();
        _activeClipIndex = index;
        _rootAnimation = _clips[index];
        _animation = _rootAnimation;
        _activeLayerIndex = -1;
        _selection.Clear();
        _undo.Clear();
        _redo.Clear();
        SyncClipTiming();
        ResetPose();
    }

    public int AddClip(string name, bool duplicateCurrent)
    {
        AnimationData clip;
        if (duplicateCurrent)
        {
            clip = AnimationCloner.Clone(_rootAnimation);
            clip.Name = name;
        }
        else
        {
            clip = new AnimationData
            {
                Name = name,
                Duration = _rootAnimation.Duration,
                TicksPerSecond = _rootAnimation.TicksPerSecond,
                Fps = _rootAnimation.Fps,
                Loop = _rootAnimation.Loop
            };
        }
        _clips.Add(clip);
        HasChanges = true;
        SelectClip(_clips.Count - 1);
        return _clips.Count - 1;
    }

    public bool RenameClip(int index, string name)
    {
        if (index < 0 || index >= _clips.Count) return false;
        name = string.IsNullOrWhiteSpace(name) ? _clips[index].Name : name.Trim();
        if (_clips[index].Name == name) return false;
        _clips[index].Name = name;
        HasChanges = true;
        return true;
    }

    public bool DeleteClip(int index)
    {
        if (_clips.Count <= 1 || index < 0 || index >= _clips.Count) return false;
        if (index == _activeClipIndex)
        {
            _activeLayerIndex = -1;
            _activeClipIndex = Math.Min(index, _clips.Count - 2);
            _clips.RemoveAt(index);
            _rootAnimation = _clips[_activeClipIndex];
            _animation = _rootAnimation;
            _selection.Clear();
            _undo.Clear();
            _redo.Clear();
            SyncClipTiming();
            ResetPose();
        }
        else
        {
            _clips.RemoveAt(index);
            if (index < _activeClipIndex) _activeClipIndex--;
        }
        HasChanges = true;
        return true;
    }

    private void SaveActiveLayerAnimation()
    {
        if (_activeLayerIndex >= 0 && _activeLayerIndex < _rootAnimation.Layers.Count)
            _rootAnimation.Layers[_activeLayerIndex].Animation = _animation;
    }

    public void SetActiveLayer(int index)
    {
        if (index >= _rootAnimation.Layers.Count) index = _rootAnimation.Layers.Count - 1;
        if (index < -1) index = -1;
        if (index == _activeLayerIndex) return;
        SaveActiveLayerAnimation();
        _activeLayerIndex = index;
        _animation = index < 0 ? _rootAnimation : _rootAnimation.Layers[index].Animation;
        _selection.Clear();
        _undo.Clear();
        _redo.Clear();
        SyncClipTiming();
        ResetPose();
    }

    public int AddLayer(string name, bool additive, bool fromCurrent)
    {
        SaveActiveLayerAnimation();
        AnimationData anim;
        if (fromCurrent)
        {
            anim = AnimationCloner.Clone(_rootAnimation);
            anim.Layers.Clear();
            anim.Events.Clear();
            anim.Markers.Clear();
            anim.Constraints.Clear();
            if (additive) ResetLayerToRest(anim);
        }
        else
        {
            anim = new AnimationData
            {
                Name = name,
                Duration = _rootAnimation.Duration,
                TicksPerSecond = _rootAnimation.TicksPerSecond,
                Fps = _rootAnimation.Fps,
                Loop = _rootAnimation.Loop
            };
        }
        anim.Name = _rootAnimation.Name;
        _rootAnimation.Layers.Add(new AnimationLayerData
        {
            Name = name,
            Blend = additive ? AnimationLayerBlend.Additive : AnimationLayerBlend.Override,
            Weight = 1f,
            Enabled = true,
            Animation = anim
        });
        HasChanges = true;
        _activeLayerIndex = -2;
        SetActiveLayer(_rootAnimation.Layers.Count - 1);
        return _rootAnimation.Layers.Count - 1;
    }

    private void ResetLayerToRest(AnimationData anim)
    {
        if (_scene == null) return;
        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < 0 || ch.NodeIndex >= _scene.Nodes.Count) continue;
            var node = _scene.Nodes[ch.NodeIndex];
            foreach (var key in ch.PositionKeys) { key.Value = node.BasePosition; key.InTangent = Vector3.Zero; key.OutTangent = Vector3.Zero; }
            foreach (var key in ch.ScalingKeys) { key.Value = node.BaseScale; key.InTangent = Vector3.Zero; key.OutTangent = Vector3.Zero; }
            foreach (var key in ch.RotationKeys) key.Value = Quaternion.Identity;
            foreach (var key in ch.EulerKeys) { key.Value = Vector3.Zero; key.InTangent = Vector3.Zero; key.OutTangent = Vector3.Zero; }
            foreach (var key in ch.ProgressionKeys) { key.Value = 0f; key.InTangent = 0f; key.OutTangent = 0f; }
        }
        foreach (var mc in anim.MorphChannels)
            foreach (var key in mc.Keys) { key.Value = 0f; key.InTangent = 0f; key.OutTangent = 0f; }
    }

    public int DuplicateLayer(int index)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return -1;
        SaveActiveLayerAnimation();
        var source = _rootAnimation.Layers[index];
        var copy = new AnimationLayerData
        {
            Name = source.Name + " 2",
            Weight = source.Weight,
            Blend = source.Blend,
            Enabled = source.Enabled,
            MaskNodes = new HashSet<int>(source.MaskNodes),
            Animation = AnimationCloner.Clone(source.Animation)
        };
        _rootAnimation.Layers.Insert(index + 1, copy);
        HasChanges = true;
        _activeLayerIndex = index + 1;
        _animation = copy.Animation;
        _selection.Clear();
        _undo.Clear();
        _redo.Clear();
        SyncClipTiming();
        ResetPose();
        return index + 1;
    }

    public bool RemoveLayer(int index)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return false;
        if (_activeLayerIndex == index)
        {
            _activeLayerIndex = -1;
            _animation = _rootAnimation;
        }
        else if (_activeLayerIndex > index) _activeLayerIndex--;
        _rootAnimation.Layers.RemoveAt(index);
        HasChanges = true;
        _selection.Clear();
        _undo.Clear();
        _redo.Clear();
        SyncClipTiming();
        ResetPose();
        return true;
    }

    public void SetLayerWeight(int index, float weight)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return;
        _rootAnimation.Layers[index].Weight = float.IsFinite(weight) ? Math.Clamp(weight, 0f, 4f) : 1f;
        HasChanges = true;
    }

    public void SetLayerAdditive(int index, bool additive)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return;
        _rootAnimation.Layers[index].Blend = additive ? AnimationLayerBlend.Additive : AnimationLayerBlend.Override;
        HasChanges = true;
    }

    public void SetLayerEnabled(int index, bool enabled)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return;
        _rootAnimation.Layers[index].Enabled = enabled;
        HasChanges = true;
    }

    public void SetLayerMask(int index, IEnumerable<int> nodeIndices)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return;
        _rootAnimation.Layers[index].MaskNodes = new HashSet<int>(nodeIndices);
        HasChanges = true;
    }

    public void RenameLayer(int index, string name)
    {
        if (index < 0 || index >= _rootAnimation.Layers.Count) return;
        _rootAnimation.Layers[index].Name = string.IsNullOrWhiteSpace(name) ? _rootAnimation.Layers[index].Name : name.Trim();
        HasChanges = true;
    }

    public void AddEvent(string name, double timeSeconds, string data)
    {
        if (_activeLayerIndex < 0) PushUndo();
        name = string.IsNullOrWhiteSpace(name) ? LocFallback("Event") : name.Trim();
        double time = double.IsFinite(timeSeconds) ? Math.Clamp(timeSeconds, 0, _rootAnimation.Duration) : 0;
        _rootAnimation.Events.Add(new AnimationEventData { Name = name, Time = time, Data = data ?? "" });
        _rootAnimation.Events.Sort((a, b) => a.Time.CompareTo(b.Time));
        HasChanges = true;
    }

    public bool RemoveEvent(int index)
    {
        if (index < 0 || index >= _rootAnimation.Events.Count) return false;
        if (_activeLayerIndex < 0) PushUndo();
        _rootAnimation.Events.RemoveAt(index);
        HasChanges = true;
        return true;
    }

    public void AddMarker(string name, double timeSeconds, string note)
    {
        if (_activeLayerIndex < 0) PushUndo();
        name = string.IsNullOrWhiteSpace(name) ? LocFallback("Marker") : name.Trim();
        double time = double.IsFinite(timeSeconds) ? Math.Clamp(timeSeconds, 0, _rootAnimation.Duration) : 0;
        _rootAnimation.Markers.Add(new AnimationMarkerData { Name = name, Time = time, Note = note ?? "" });
        _rootAnimation.Markers.Sort((a, b) => a.Time.CompareTo(b.Time));
        HasChanges = true;
    }

    public bool RemoveMarker(int index)
    {
        if (index < 0 || index >= _rootAnimation.Markers.Count) return false;
        if (_activeLayerIndex < 0) PushUndo();
        _rootAnimation.Markers.RemoveAt(index);
        HasChanges = true;
        return true;
    }

    public int AddConstraint(AnimationConstraintKind kind, int nodeIndex, string name)
    {
        if (_scene == null || nodeIndex < 0 || nodeIndex >= _scene.Nodes.Count) return -1;
        if (_activeLayerIndex < 0) PushUndo();
        var constraint = new AnimationConstraintData
        {
            Kind = kind,
            NodeIndex = nodeIndex,
            Name = string.IsNullOrWhiteSpace(name) ? kind.ToString() : name.Trim(),
            TargetPosition = _scene.Nodes[nodeIndex].BasePosition
        };
        _rootAnimation.Constraints.Add(constraint);
        HasChanges = true;
        return _rootAnimation.Constraints.Count - 1;
    }

    public bool RemoveConstraint(int index)
    {
        if (index < 0 || index >= _rootAnimation.Constraints.Count) return false;
        if (_activeLayerIndex < 0) PushUndo();
        _rootAnimation.Constraints.RemoveAt(index);
        HasChanges = true;
        return true;
    }

    public void UpdateConstraint(int index, AnimationConstraintKind kind, int nodeIndex, int targetNode,
        Vector3 targetPosition, float weight, bool enabled)
    {
        if (index < 0 || index >= _rootAnimation.Constraints.Count) return;
        var c = _rootAnimation.Constraints[index];
        c.Kind = kind;
        c.NodeIndex = nodeIndex;
        c.TargetNode = targetNode;
        c.TargetPosition = targetPosition;
        c.Weight = float.IsFinite(weight) ? Math.Clamp(weight, 0f, 1f) : 1f;
        c.Enabled = enabled;
        HasChanges = true;
    }

    public int SimplifyCurves(float tolerance)
    {
        PushUndo();
        int removed = AnimationStudio.SimplifyCurves(_animation, tolerance);
        if (removed > 0)
        {
            _selection.Clear();
            HasChanges = true;
            AfterEdit();
        }
        else
        {
            _undo.Pop();
        }
        return removed;
    }

    /// <summary>Counts how many keys a simplification with this tolerance would remove, without changing the clip.</summary>
    public int PreviewSimplifyCurves(float tolerance)
    {
        var clone = AnimationCloner.Clone(_animation);
        int before = CountAnimationKeys(clone);
        AnimationStudio.SimplifyCurves(clone, tolerance);
        return Math.Max(0, before - CountAnimationKeys(clone));
    }

    /// <summary>Blend of each active IK limb over the clip: the maximum value of its fixed blend, blend keys or
    /// blend curve. Nodes whose rotation an active IK limb drives get a tolerance boost in smart mode.</summary>
    private Dictionary<int, float> IkSimplifyWeights()
    {
        var weights = new Dictionary<int, float>();
        if (_scene == null || _ikLimbs.Count == 0) return weights;
        foreach (var pair in _ikLimbs)
        {
            var setup = pair.Value;
            if (setup == null || !setup.Enabled) continue;
            int endNode = pair.Key;
            if (endNode < 0 || endNode >= _scene.Nodes.Count) continue;
            float maxBlend;
            if (setup.BlendCurve.Count > 0)
            {
                maxBlend = 0f;
                foreach (var key in setup.BlendCurve.Values) maxBlend = MathF.Max(maxBlend, key.Value);
            }
            else if (setup.BlendKeys.Count > 0)
            {
                maxBlend = 0f;
                foreach (float value in setup.BlendKeys.Values) maxBlend = MathF.Max(maxBlend, value);
            }
            else maxBlend = setup.Blend;
            maxBlend = Math.Clamp(maxBlend, 0f, 1f);
            if (maxBlend <= 1e-4f) continue;
            int chainLength = setup.ChainLengthOverride > 0 ? Math.Clamp(setup.ChainLengthOverride, 1, 4) : IkChainLength;
            foreach (int bone in CollectIkChain(endNode, chainLength))
            {
                if (bone < 0) continue;
                weights[bone] = weights.TryGetValue(bone, out float old) ? MathF.Max(old, maxBlend) : maxBlend;
            }
        }
        return weights;
    }

    /// <summary>True when at least one active IK limb drives bones of the model, so smart simplification treats
    /// their stored rotation curves with a higher tolerance.</summary>
    public bool HasIkSimplifyDrivenBones => IkSimplifyWeights().Count > 0;

    private static readonly string[] FootProtectKeywords =
    {
        "foot", "toe", "ankle", "heel", "leg", "knee", "thigh", "calf", "shin", "hip", "pelvis", "root",
        "pierna", "rodilla", "tobillo", "talon", "talón", "cadera", "pie",
        "足", "脚", "腿", "膝", "腰", "骨盤", "つま先", "かかと", "足首", "足先", "太もも", "ふともも", "もも",
        "ひざ", "すね", "ふくらはぎ", "かんせつ", "ももした"
    };

    /// <summary>Bones kept untouched by smart simplification when feet protection is on: the scene roots plus
    /// hips, legs, feet and toes found by name, the lowest branches of the rest pose (feet and legs even with
    /// generic bone names), and any extra nodes passed by the editor's humanoid map.</summary>
    private HashSet<int> FootSimplifyNodes(IEnumerable<int>? extraNodes)
    {
        var nodes = new HashSet<int>();
        if (_scene == null) return nodes;
        int count = _scene.Nodes.Count;
        if (extraNodes != null)
            foreach (int n in extraNodes)
                if (n >= 0 && n < count) nodes.Add(n);
        for (int i = 0; i < count; i++)
        {
            if (_scene.Nodes[i].Parent < 0) nodes.Add(i);
            string name = (_scene.Nodes[i].Name ?? "").ToLowerInvariant();
            if (name.Length == 0) continue;
            foreach (string keyword in FootProtectKeywords)
            {
                if (name.Contains(keyword, StringComparison.Ordinal)) { nodes.Add(i); break; }
            }
        }
        // Geometric fallback for rigs with unknown bone names: the bones closest to the ground in the rest
        // pose are the feet and toes; keep them, their toes/children and their ancestor leg chain untouched.
        var restWorld = new Matrix4x4[count];
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            var node = _scene.Nodes[i];
            if (i < 0 || i >= count) continue;
            var local = Matrix4x4.CreateScale(node.BaseScale) * Matrix4x4.CreateFromQuaternion(QuatSafe(node.BaseRotation)) * Matrix4x4.CreateTranslation(node.BasePosition);
            int parent = node.Parent;
            restWorld[i] = parent >= 0 && parent < count
                ? local * restWorld[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * local;
        }
        var restY = new float[count];
        float minY = float.MaxValue, maxY = float.MinValue;
        int valid = 0;
        for (int i = 0; i < count; i++)
        {
            float y = restWorld[i].Translation.Y;
            if (!float.IsFinite(y)) { restY[i] = float.NaN; continue; }
            restY[i] = y;
            valid++;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        float height = maxY - minY;
        if (valid > 0 && height > 1e-4f)
        {
            float threshold = minY + height * 0.12f;
            for (int seed = 0; seed < count; seed++)
            {
                if (float.IsNaN(restY[seed]) || restY[seed] > threshold) continue;
                if (_scene.Nodes[seed].Parent < 0) continue;
                nodes.Add(seed);
                // Toes and close children of a foot bone.
                for (int child = 0; child < count; child++)
                {
                    if (_scene.Nodes[child].Parent == seed) nodes.Add(child);
                }
                // Ankle, knee, thigh and hip chain above the foot (up to six levels).
                int cur = _scene.Nodes[seed].Parent;
                for (int depth = 0; depth < 6 && cur >= 0 && cur < count; depth++)
                {
                    nodes.Add(cur);
                    cur = _scene.Nodes[cur].Parent;
                }
            }
        }
        return nodes;
    }

    /// <summary>Simplifies every curve with Ramer–Douglas–Peucker. Strength 0 to 1 picks how much error is
    /// allowed relative to each curve range. Bones driven by active IK limbs use up to twice the tolerance.
    /// When <paramref name="protectFeet"/> is true, root, hips, leg, foot and toe curves keep all their keys so
    /// the feet do not slide. Returns the number of removed keys.</summary>
    public int SimplifyCurvesSmart(float strength, bool protectFeet = false, IReadOnlyCollection<int>? extraProtectedNodes = null)
    {
        var weights = IkSimplifyWeights();
        var protect = protectFeet ? FootSimplifyNodes(extraProtectedNodes) : null;
        PushUndo();
        int removed = AnimationStudio.SimplifyCurvesSmart(_animation, strength, weights, protect);
        if (removed > 0)
        {
            _selection.Clear();
            HasChanges = true;
            AfterEdit();
        }
        else
        {
            _undo.Pop();
        }
        return removed;
    }

    /// <summary>Counts how many keys a smart simplification would remove, without changing the clip.</summary>
    public int PreviewSimplifyCurvesSmart(float strength, bool protectFeet = false, IReadOnlyCollection<int>? extraProtectedNodes = null)
    {
        var weights = IkSimplifyWeights();
        var protect = protectFeet ? FootSimplifyNodes(extraProtectedNodes) : null;
        var clone = AnimationCloner.Clone(_animation);
        int before = CountAnimationKeys(clone);
        AnimationStudio.SimplifyCurvesSmart(clone, strength, weights, protect);
        return Math.Max(0, before - CountAnimationKeys(clone));
    }

    private static int CountAnimationKeys(AnimationData anim)
    {
        int count = 0;
        foreach (var ch in anim.Channels)
        {
            if (ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0) count += ch.EulerKeys.Length;
            else count += ch.RotationKeys.Length;
            count += ch.PositionKeys.Length + ch.ScalingKeys.Length;
        }
        return count;
    }

    public bool BakeLayers(float fps)
    {
        if (_scene == null) return false;
        var baked = AnimationStudio.Bake(_scene, _rootAnimation, fps);
        _undo.Push(new UndoState { Animation = AnimationCloner.Clone(_rootAnimation), Frame = CurrentFrame });
        _redo.Clear();
        ReplaceRoot(baked);
        _selection.Clear();
        HasChanges = true;
        SyncClipTiming();
        ResetPose();
        return true;
    }

    public AnimationData? ExtractRootMotion(int preferredRootNode = -1)
    {
        if (_scene == null) return null;
        SaveActiveLayerAnimation();
        int rootNode = preferredRootNode >= 0 ? preferredRootNode : RootMotion.FindRootNode(_scene, null, _rootAnimation);
        if (rootNode < 0 || rootNode >= _scene.Nodes.Count) return null;
        var rootChannel = _rootAnimation.Channels.FirstOrDefault(c => c.NodeIndex == rootNode && c.PositionKeys.Length > 1);
        if (rootChannel == null) return null;
        Vector3 first = rootChannel.PositionKeys[0].Value;
        if (!rootChannel.PositionKeys.Any(k => MathF.Abs(k.Value.X - first.X) > 1e-4f || MathF.Abs(k.Value.Z - first.Z) > 1e-4f)) return null;
        var (inPlace, rootClip) = RootMotion.Split(_rootAnimation, rootNode);
        if (!inPlace.Playable) return null;
        _undo.Push(new UndoState { Animation = AnimationCloner.Clone(_rootAnimation), Frame = CurrentFrame });
        _redo.Clear();
        ReplaceRoot(inPlace);
        _generatedClips.Add(rootClip);
        _selection.Clear();
        HasChanges = true;
        SyncClipTiming();
        ResetPose();
        return rootClip;
    }

    public int PutFeetOnGround(float groundY, bool pinFeet)
    {
        if (!_hasPose || _scene == null) return 0;
        var feet = new List<int>();
        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            if (_scene.Nodes[i].Children.Count > 0) continue;
            string name = _scene.Nodes[i].Name.ToLowerInvariant();
            if (name.Contains("foot") || name.Contains("toe") || name.Contains("ankle") || name.Contains("pie") || name.Contains("足"))
                feet.Add(i);
        }
        if (feet.Count == 0)
        {
            for (int i = 0; i < _scene.Nodes.Count; i++)
                if (_scene.Nodes[i].Children.Count == 0 && _scene.Nodes[i].Parent >= 0) feet.Add(i);
            feet = feet.OrderByDescending(i => _workPos[i].Y).Take(2).ToList();
        }
        if (feet.Count == 0) return 0;
        var world = ComputeWorkingWorld();
        var targets = new List<(int Node, Vector3 Target)>();
        foreach (int foot in feet)
        {
            Vector3 p = world[foot].Translation;
            targets.Add((foot, new Vector3(p.X, groundY, p.Z)));
        }
        var oldAuto = AutoKey;
        bool oldPinning = IkPinning;
        float oldBlend = IkBlend;
        AutoKey = AutoKeyMode.Generate;
        IkBlend = 1f;
        IkPinning = pinFeet;
        if (pinFeet) foreach (var (node, target) in targets) _ikPins[node] = target;
        int solved = 0;
        try
        {
            foreach (var (node, target) in targets)
                if (SolveIk(node, target)) solved++;
        }
        finally
        {
            AutoKey = oldAuto;
            IkBlend = oldBlend;
            IkPinning = oldPinning;
        }
        return solved;
    }

    public int ClearPins()
    {
        int count = _ikPins.Count;
        _ikPins.Clear();
        return count;
    }

    private static string LocFallback(string fallback) => fallback;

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

    private void PushUndo(AnimationUndoKind kind = AnimationUndoKind.Edit) => PushUndoState(true, kind);

    /// <summary>Stores a pose snapshot for edits made with Auto-key Off, where the animation curves do not change.</summary>
    private void PushPoseUndo() => PushUndoState(false, AnimationUndoKind.Pose);

    private void PushUndoState(bool includeAnimation, AnimationUndoKind kind = AnimationUndoKind.Edit)
    {
        if (_suppressUndo > 0) return;
        UndoState captured;
        if (_editGroupDepth > 0)
        {
            if (_editGroupSnapshotTaken) return;
            _editGroupSnapshotTaken = true;
            captured = _editGroupSnapshot ?? CaptureUndoState(includeAnimation);
            if (!includeAnimation) captured.Animation = null;
        }
        else
        {
            captured = CaptureUndoState(includeAnimation);
        }
        captured.Kind = kind;
        _undo.Push(captured);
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
        ("_left", "_right"), ("_LEFT", "_RIGHT"), ("_Left", "_Right"),
        (".left", ".right"), (".LEFT", ".RIGHT"), (".Left", ".Right"),
        ("_L", "_R"), (".L", ".R"), ("-L", "-R"), (" L", " R"),
        ("_l", "_r"), (".l", ".r"), ("-l", "-r"), (" l", " r"),
        ("L_", "R_"), ("l_", "r_"), ("L-", "R-"), ("l-", "r-"),
        ("左", "右")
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
        if (IsLockedForEdit(nodeIndex, kind)) return false;
        var ch = FindChannelIn(anim, nodeIndex);
        int frame = CurrentFrame;
        double tick = TickOfFrame(frame);
        // Smart auto-key: only channels whose value really changes at this frame are keyed.
        if (!PoseValueChanged(anim, nodeIndex, kind, local, tick)) return false;
        // Auto-key thresholds: ignore changes below the configured angle or distance.
        if (!MeetsAutoKeyThreshold(nodeIndex, kind, local, tick)) return false;
        bool newChannel = ch == null;
        if (ch == null)
        {
            if (onlyIfExisting) return false;
            ch = new AnimationChannelData { NodeIndex = nodeIndex };
            anim.Channels.Add(ch);
        }
        var sceneNode = _scene != null && nodeIndex >= 0 && nodeIndex < _scene.Nodes.Count ? _scene.Nodes[nodeIndex] : null;
        double lastTick = TickOfFrame(Math.Max(1, LastFrame));
        switch (kind)
        {
            case AnimationPropertyKind.Position:
            {
                if (onlyIfExisting && !HasVectorFrame(ch.PositionKeys, frame)) return false;
                // A brand new position curve gets the rest value at both ends so moving a bone in FK only
                // changes the current frame instead of shifting the bone for the whole clip.
                if (newChannel || ch.PositionKeys.Length == 0)
                {
                    Vector3 rest = sceneNode?.BasePosition ?? Vector3.Zero;
                    ch.PositionKeys = new[]
                    {
                        new VectorKeyData { Time = 0, Value = rest },
                        new VectorKeyData { Time = lastTick, Value = rest }
                    };
                }
                ch.PositionKeys = UpsertVectorValue(ch.PositionKeys, tick, frame, local.Position);
                return true;
            }
            case AnimationPropertyKind.Scale:
            {
                if (onlyIfExisting && !HasVectorFrame(ch.ScalingKeys, frame)) return false;
                if (newChannel || ch.ScalingKeys.Length == 0)
                {
                    Vector3 rest = sceneNode?.BaseScale ?? Vector3.One;
                    ch.ScalingKeys = new[]
                    {
                        new VectorKeyData { Time = 0, Value = rest },
                        new VectorKeyData { Time = lastTick, Value = rest }
                    };
                }
                ch.ScalingKeys = UpsertVectorValue(ch.ScalingKeys, tick, frame, local.Scale);
                return true;
            }
            case AnimationPropertyKind.Rotation:
                if (UsesEulerKeys(ch))
                {
                    if (onlyIfExisting && !HasVectorFrame(ch.EulerKeys, frame)) return false;
                    Vector3 euler = AnimationSampler.ToEuler(local.Rotation);
                    if (ch.EulerKeys.Length > 0)
                    {
                        int nearest = 0;
                        double best = double.MaxValue;
                        for (int i = 0; i < ch.EulerKeys.Length; i++)
                        {
                            double d = Math.Abs(ch.EulerKeys[i].Time - tick);
                            if (d < best) { best = d; nearest = i; }
                        }
                        euler = UnwrapEuler(euler, ch.EulerKeys[nearest].Value);
                    }
                    ch.EulerKeys = UpsertVectorValue(ch.EulerKeys, tick, frame, euler);
                    return true;
                }
                if (onlyIfExisting && !HasQuaternionFrame(ch.RotationKeys, frame)) return false;
                if (newChannel || ch.RotationKeys.Length == 0)
                {
                    Quaternion rest = sceneNode?.BaseRotation ?? Quaternion.Identity;
                    ch.RotationKeys = new[]
                    {
                        new QuaternionKeyData { Time = 0, Value = Quaternion.Normalize(rest) },
                        new QuaternionKeyData { Time = lastTick, Value = Quaternion.Normalize(rest) }
                    };
                }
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

    /// <summary>True when the edited local pose differs from the value the animation already has at the frame
    /// (or from the rest pose when the channel or key does not exist).</summary>
    private bool PoseValueChanged(AnimationData anim, int nodeIndex, AnimationPropertyKind kind, BoneLocalPose local, double tick)
    {
        var ch = FindChannelIn(anim, nodeIndex);
        var node = _scene != null && nodeIndex >= 0 && nodeIndex < _scene.Nodes.Count ? _scene.Nodes[nodeIndex] : null;
        switch (kind)
        {
            case AnimationPropertyKind.Position:
            {
                Vector3 current = ch != null && ch.PositionKeys.Length > 0
                    ? AnimationSampler.SampleVector(ch.PositionKeys, tick)
                    : node?.BasePosition ?? Vector3.Zero;
                return Vector3.DistanceSquared(current, local.Position) > 1e-9f;
            }
            case AnimationPropertyKind.Scale:
            {
                Vector3 current = ch != null && ch.ScalingKeys.Length > 0
                    ? AnimationSampler.SampleVector(ch.ScalingKeys, tick)
                    : node?.BaseScale ?? Vector3.One;
                return Vector3.DistanceSquared(current, local.Scale) > 1e-9f;
            }
            case AnimationPropertyKind.Rotation:
            {
                if (ch != null && UsesEulerKeys(ch))
                {
                    Vector3 current = ch.EulerKeys.Length > 0
                        ? AnimationSampler.SampleVector(ch.EulerKeys, tick)
                        : AnimationSampler.ToEuler(node?.BaseRotation ?? local.Rotation);
                    return Vector3.DistanceSquared(current, AnimationSampler.ToEuler(local.Rotation)) > 1e-7f;
                }
                Quaternion currentRot = ch != null && ch.RotationKeys.Length > 0
                    ? AnimationSampler.SampleRotation(ch, tick)
                    : (node?.BaseRotation ?? Quaternion.Identity);
                return !QuaternionsClose(currentRot, local.Rotation, 1e-9f);
            }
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
