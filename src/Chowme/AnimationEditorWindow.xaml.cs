using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme;

/// <summary>Row of the Animation Editor property list. Modified bones are drawn in red. The selection and
/// current flags notify the list so box select can update rows without rebuilding the whole item source.</summary>
public sealed class AnimationEditorPropertyItem : INotifyPropertyChanged
{
    private bool _isCurrent;
    private bool _isSelected;
    private string _value = "";
    public int Index { get; init; }
    public int NodeIndex { get; init; }
    public string Label { get; init; } = "";
    public string KindKey { get; init; } = "";
    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        }
    }
    public bool Modified { get; init; }
    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
        }
    }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Animation Editor window: property list, frame ruler and dopesheet, curve and tangent view and a live 3D
/// preview. Edits happen in an <see cref="AnimationEditSession"/>; Yoink reads the result from the session after
/// the window closes.
/// </summary>
public partial class AnimationEditorWindow : Window
{
    private readonly AnimationEditSession _session;
    private readonly PoseLibrary _poseLibrary;
    private readonly IkRigStore _ikRigStore;
    private string _ikRigKey = "";
    private bool _previewMaximized;
    private readonly List<int> _ikPoleNodes = new();
    private bool _updatingLocks;
    private bool _updatingIk;
    private bool _syncingIkToggle;
    private bool _updatingPoseLib;
    private int _curveDragAxis;
    private AnimationEditSession.IkLimbSetup? _ikRigClipboard;
    private int _ikBlendRowsShown;
    private readonly ModelScene? _previewScene;
    private readonly ViewportHost? _preview;
    private IReadOnlyList<AnimationPropertyRow> _rows = Array.Empty<AnimationPropertyRow>();
    private bool _updatingFrameBox;
    private bool _updatingRangeBoxes;
    private bool _updatingClipFps;
    private bool _updatingCurveCombos;
    private bool _updatingWeightBoxes;
    private bool _updatingTangentBoxes;
    private bool _updatingAnimSettings;
    private bool _updatingStation;
    private bool _boxSelectMode;
    private bool _snapEnabled = true;
    private double _snapPixels = 6;
    private bool _auxHidden = true;
    private bool _ikHideDrivenBones = true;
    private bool _showBones = true;
    private BoneDisplayStyle _boneStyle = BoneDisplayStyle.Octahedral;
    private bool _updatingBoneStyle;
    private bool _simplifyProtectFeet = true;
    private bool _hideToeRows;
    private bool _hideHandRows;
    private bool _hideRotRows;
    private bool _hidePosRows;
    private bool _hideScaleRows;
    private EditorHistoryWindow? _historyWindow;
    private bool _hasGhosts;
    private bool _poseMirrorLive;
    private DispatcherTimer? _autosaveTimer;
    private DateTime _lastAutosave = DateTime.MinValue;
    private int _motionKeyDragBone = -1;
    private int _motionKeyDragFrame = -1;
    private Vector3 _motionKeyDragPlanePoint;
    private Vector3 _motionKeyLastWorld;
    private readonly Dictionary<HumanBoneId, int> _humanoid = new();
    private readonly List<MuscleSliderUi> _muscleSliders = new();
    private readonly Dictionary<string, float> _muscleSliderValues = new();
    private readonly Dictionary<int, Vector3> _musclePinTargets = new();
    private MuscleGroupDriver? _muscleDriver;
    private bool _updatingMuscles;
    private bool _muscleDragActive;
    private int _muscleTab;
    private sealed class MuscleSliderUi
    {
        public MuscleControlDef Def = null!;
        public Slider Slider = null!;
        public TextBlock Label = null!;
        public TextBlock Value = null!;
    }
    private int _referenceIndex;
    private string _stationMessage = "";
    private readonly List<AnimationData> _referenceClips = new();
    private readonly AppSettings _appSettings;
    private readonly bool _automationMode;
    private readonly HashSet<int> _selectedPropertyRows = new();
    private bool _propertyMarqueeActive;
    private bool _propertyMarqueeMoved;
    private bool _propertyMarqueeAdditive;
    private Point _propertyMarqueeStart;
    private Point _propertyMarqueeEnd;
    private List<AnimationEditorPropertyItem> _propertyItems = new();
    private int _curveRowIndex = -1;
    private int _curveAxis;
    private bool _previewAttached;
    private bool _previewDirty;
    private bool _previewFailed;
    private bool _updatingAutoKey;
    private readonly List<int> _poseHandleNodes = new();
    private PoseData? _poseClipboard;
    private int _activeBone = -1;
    private int _pickedBone = -1;
    private int _gizmoMode;
    private bool _updatingPoseTool;
    private int _gizmoDragAxis = -1;
    private int _gizmoDragBone = -1;
    private Vector3 _gizmoOrigin;
    private Vector3 _gizmoAxisWorld;
    private Vector3 _gizmoPlanePoint;
    private Vector3 _gizmoStartWorld;
    private Vector3 _gizmoStartPerp;
    private float _gizmoLastDist;
    private float _gizmoLastAngle;
    private float _gizmoLastFactor = 1f;
    private Vector2 _gizmoAxisPx = new(0, -1);
    private Point _gizmoStartPixel;
    private bool _gizmoWorldSpace;
    private bool _updatingGizmoSpace;
    private bool _gizmoDragIkTarget;
    private bool _ikTargetSelected;
    private bool _gizmoRotateUseScreen;
    private Vector2 _gizmoRotateOriginPx;
    private Vector2 _gizmoRotatePrevPx;
    private Vector2 _gizmoRotateTangentPx = new(1f, 0f);
    private float _gizmoRotateRadiusPx;
    private float _gizmoRotateSign = 1f;
    private float _gizmoRotateAnglePerPx = 1f / 140f;
    private float _gizmoRotateRawAngle;
    private int _directDragBone = -1;
    private Point _directLastPixel;
    private Point _directStartPixel;
    private Vector3 _directDragPlanePoint;
    private Vector3 _directStartWorld;
    private Vector3 _directAppliedDelta;
    private float _directAppliedScale = 1f;
    private Vector3 _directLastWorld;
    private bool _ikTargetDrag;
    private int _ikTargetDragEnd = -1;
    private int _ikTargetDragSelectEnd = -1;
    private bool _ikDragCursorValid;
    private bool _ikTargetMultiDrag;
    private bool _ikLegacyShiftAll;
    private bool _ikMultiRotateMode;
    private bool _ikTargetToggleOnEnd;
    private bool _ikTargetDragMoved;
    private readonly HashSet<int> _ikMultiSelection = new();
    private readonly Dictionary<int, Vector3> _ikMultiStartTargets = new();
    private Vector3 _ikMultiPivot;
    private float _ikMultiAccumAngle;
    private float _ikMultiPrevAngle;
    private Vector3 _ikMultiRotateU;
    private Vector3 _ikMultiRotateV;
    private Vector3 _ikMultiRotateAxis;
    private bool _gizmoRingDrag;
    private Vector3 _gizmoRingU;
    private Vector3 _gizmoRingV;
    private Vector3 _gizmoRingAxis;
    private float _gizmoRingRadius;
    private float _gizmoRingPrevAngle;
    private float _gizmoRingAccumAngle;
    private Vector3 _ikTargetMultiLastWorld;
    private long _ikNudgeLastTick;
    private int _ikNudgeRepeat;
    private Vector3 _ikTargetDragPlanePoint;
    private Vector3 _ikTargetLastWorld;
    private Vector3 _ikTargetDragValue;
    private bool _ikPoleDrag;
    private bool _ikSplineDrag;
    private int _ikSplineHoverIndex = -1;
    private int _ikSplineDragIndex = -1;
    private int _ikSplineDragEnd = -1;
    private Vector3 _ikSplineDragPlanePoint;
    private Vector3 _ikSplineDragLastWorld;
    private Vector3 _ikPoleDragPlanePoint;
    private Vector3 _ikPoleLastWorld;
    private Vector3 _ikPoleWorld;
    private bool _ikPoleWorldSet;
    private int _ikPoleEndForWorld = -1;
    private bool _poseDragChanged;
    private bool _poseDragStarted;
    private bool _pendingEmptyClick;
    private bool _directDragActive;
    private bool _playing;
    private DispatcherTimer? _playTimer;

    public AnimationEditorWindow(AnimationEditSession session, ModelScene? previewSource, RenderBackend backend, AppSettings appSettings, bool automation = false, IkRigRecord? automationRig = null)
    {
        _session = session;
        _appSettings = appSettings;
        _automationMode = automation;
        _session.IkPlaneAuto = true;
        _session.IkMinFlexionDeg = 5f;
        InitializeComponent();
        SetupStationCardCollapse();
        _curveDragAxis = Math.Clamp(_appSettings.AnimationEditorCurveDragAxis, 0, 2);
        ApplyCurveDragAxis();
        _boxSelectMode = _appSettings.AnimationEditorBoxSelectMode;
        _snapEnabled = _appSettings.AnimationEditorKeySnap;
        _snapPixels = Math.Clamp(_appSettings.AnimationEditorKeySnapPixels, 0, 40);
        _hideToeRows = _appSettings.AnimationEditorHideToeRows;
        _hideHandRows = _appSettings.AnimationEditorHideHandRows;
        _hideRotRows = _appSettings.AnimationEditorHideRotationRows;
        _hidePosRows = _appSettings.AnimationEditorHidePositionRows;
        _hideScaleRows = _appSettings.AnimationEditorHideScaleRows;
        _auxHidden = _appSettings.AnimationEditorHideAuxBones;
        _session.HideAuxHelperBones = _auxHidden;
        _ikHideDrivenBones = true;
        _session.HumanoidJointLimitsEnabled = true;
        _showBones = _appSettings.AnimationEditorShowBones;
        _boneStyle = (BoneDisplayStyle)Math.Clamp(_appSettings.AnimationEditorBoneStyle, 0, 5);
        _simplifyProtectFeet = _appSettings.AnimationEditorSimplifyProtectFeet;
        ApplyEditingModes();
        if (!_automationMode) Sheet.ClipboardCopied += (_, _) => SaveKeyClipboard();
        if (!_automationMode) LoadKeyClipboard();
        if (!_automationMode) StartAutosaveTimer();
        BuildMuscleAssistant();
        var placement = WindowPlacement.Resolve(_appSettings.AnimationEditorWindowLeft, _appSettings.AnimationEditorWindowTop,
            _appSettings.AnimationEditorWindowWidth, _appSettings.AnimationEditorWindowHeight, MinWidth, MinHeight, 1340, 740);
        Width = placement.Width;
        Height = placement.Height;
        if (placement.HasPosition)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = placement.Left;
            Top = placement.Top;
        }
        if (_appSettings.AnimationEditorWindowMaximized) WindowState = WindowState.Maximized;
        // Dockable panels: properties/dopesheet, curves, 3D preview and animation assistant (separate from the preview).
        Dock.RegisterPanel(DockLayout.Sheet, PanelSheet);
        Dock.RegisterPanel(DockLayout.Curves, PanelCurves);
        Dock.RegisterPanel(DockLayout.Preview, PanelPreview, PreviewMaxButton);
        Dock.RegisterPanel(DockLayout.Assistant, PanelAssistant, StationContextText);
        Dock.RegisterPanel(DockLayout.Ik, IkPanel);
        Dock.LayoutChanged += OnDockLayoutChanged;
        if (!Dock.TryLoadLayout(_appSettings.AnimationEditorDockLayout)) Dock.SetLayout(DockLayout.CreateDefault());
        SyncIkPanelWithLayout();
        SourceInitialized += OnSourceInitialized;
        StateChanged += (_, _) => UpdateWindowButtons();
        _poseLibrary = new PoseLibrary(AppSettings.YoinkPoseLibraryPath);
        _ikRigStore = new IkRigStore(AppSettings.YoinkIkRigPath);

        if (previewSource != null)
        {
            foreach (var pair in HumanoidRigDetector.Detect(previewSource)) _humanoid[pair.Key] = pair.Value;
            _ikPoleNodes.Add(-1);
            var bones = new SortedSet<int>();
            foreach (var pair in _humanoid)
                if (pair.Value >= 0 && pair.Value < previewSource.Nodes.Count) bones.Add(pair.Value);
            foreach (var anim in previewSource.Animations)
                foreach (var ch in anim.Channels)
                    if (ch.NodeIndex >= 0 && ch.NodeIndex < previewSource.Nodes.Count) bones.Add(ch.NodeIndex);
            foreach (var mesh in previewSource.Meshes)
            {
                if (mesh.Skin == null) continue;
                foreach (int bone in mesh.Skin.BoneNodes)
                    if (bone >= 0 && bone < previewSource.Nodes.Count) bones.Add(bone);
            }
            foreach (int bone in bones)
            {
                if (bone < previewSource.Nodes.Count && !IsIkHelperName(previewSource.Nodes[bone].Name))
                    _ikPoleNodes.Add(bone);
            }
            _poseHandleNodes.AddRange(bones);
            _previewScene = SceneCloner.Clone(previewSource);
            _previewScene.Animations.Clear();
            _previewScene.Animations.Add(session.Animation);
            var settings = new SceneSettings { ShowGrid = true, ShowLights = false, DoubleSided = true };
            settings.ApplyPreset("studio");
            _preview = new ViewportHost(settings, backend) { Loop = session.Loop, PoseEditMode = true };
            _preview.PoseEditStart = OnPreviewPoseStart;
            _preview.PoseEditDrag = OnPreviewPoseDrag;
            _preview.PoseEditEnd = OnPreviewPoseEnd;
            _preview.PoseHover = OnPreviewPoseHover;
            _preview.PoseEditClick = OnPreviewPoseClick;
            _preview.ShortcutPressed += OnPreviewShortcut;
            _preview.InitializationFailed += (_, message) =>
            {
                _previewFailed = true;
                PreviewEmptyPanel.Visibility = Visibility.Visible;
                PreviewEmptyText.Text = message;
            };
            _preview.FrameRendered += OnPreviewFrameRendered;
        }

        _session.ShowAllBoneProperties = true;
        _session.ExtraBoneRows = _poseHandleNodes.Count > 0 ? _poseHandleNodes : null;
        Sheet.SetSession(session);
        Curve.SetSession(session);
        Sheet.FrameChanged += (_, _) =>
        {
            UpdateFrameBox();
            UpdatePreviewTime();
            UpdateGhosts();
        };
        Sheet.SelectionChanged += (_, _) => OnSelectionChanged();
        Sheet.SelectionPreview += (_, _) => OnSelectionPreview();
        Sheet.RangeChanged += (start, end) =>
        {
            _session.SetPlaybackRange(start, end);
            _session.PlaybackRangeEnabled = true;
            UpdateRangeUi();
            Sheet.Refresh();
            Curve.Refresh();
            UpdateFrameBox();
            UpdatePreviewTime();
            UpdateGhosts();
        };
        Sheet.SessionChanged += (_, _) => RefreshAfterSheetEdit();
        Curve.SelectionChanged += (_, _) => OnSelectionChanged();
        Curve.SelectionPreview += (_, _) => OnSelectionPreview();
        Curve.KeyDoubleClicked += OnCurveKeyDoubleClicked;
        Curve.Changed += (_, _) =>
        {
            Sheet.Refresh();
            UpdateWeightBoxes();
            UpdateTangentBoxes();
            UpdateButtons();
            UpdateGhosts();
            UpdateMotionPath();
            MarkPreviewDirty();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        Activated += (_, _) =>
        {
            _preview?.ResumeRendering();
            _compareViewport?.ResumeRendering();
        };
        Deactivated += (_, _) =>
        {
            // Another window (Yoink or a dialog) is in front: keep only the last frame in the editor previews.
            _preview?.SuspendRendering();
            _compareViewport?.SuspendRendering();
        };
        SizeChanged += (_, _) => UpdateFrameWidth();
        if (SheetScroll != null) SheetScroll.SizeChanged += (_, _) => UpdateFrameWidth();
        Loaded += (_, _) =>
        {
            if (_preview != null && !EditorPreviewHost.Children.Contains(_preview))
                EditorPreviewHost.Children.Add(_preview);
            Dock.RefreshFloatingWindows();
            RefreshAll();
            UpdateFootContacts();
            UpdateFrameWidth();
            Sheet.Focus();
        };
        RefreshLanguage();
        LoadIkRigForCurrentClip();
        if (automationRig != null) ApplyIkRigRecordFull(automationRig);
        if (!_automationMode) TryRecoverAutosave();
        RefreshAll();
        RefreshPoseLibraryUi();
        InitializeExtras(backend);
    }

    // ------------------------------------------------------------------ Editing modes, clipboard and autosave

    /// <summary>Applies box select, key snap and helper visibility to the sheet and curve views.</summary>
    private void ApplyEditingModes()
    {
        if (Sheet != null)
        {
            Sheet.BoxSelectMode = _boxSelectMode;
            Sheet.SnapEnabled = _snapEnabled;
            Sheet.SnapPixels = _snapPixels;
        }
        if (Curve != null)
        {
            Curve.BoxSelectMode = _boxSelectMode;
            Curve.SnapEnabled = _snapEnabled;
            Curve.SnapPixels = _snapPixels;
        }
        if (BoxSelectToggle != null) BoxSelectToggle.IsChecked = _boxSelectMode;
        if (KeySnapCheck != null) KeySnapCheck.IsChecked = _snapEnabled;
        if (KeySnapPixelsBox != null) KeySnapPixelsBox.Text = _snapPixels.ToString("0.#", CultureInfo.InvariantCulture);
        if (HideAuxCheck != null) HideAuxCheck.IsChecked = _auxHidden;
    }

    private void OnBoxSelectToggle(object sender, RoutedEventArgs e)
    {
        if (BoxSelectToggle == null) return;
        bool on = BoxSelectToggle.IsChecked == true;
        if (on == _boxSelectMode) return;
        _boxSelectMode = on;
        _appSettings.AnimationEditorBoxSelectMode = _boxSelectMode;
        ApplyEditingModes();
        if (IsLoaded) Sheet.Focus();
    }

    private void ToggleBoxSelectMode()
    {
        _boxSelectMode = !_boxSelectMode;
        _appSettings.AnimationEditorBoxSelectMode = _boxSelectMode;
        ApplyEditingModes();
    }

    private void OnKeySnapChanged(object sender, RoutedEventArgs e)
    {
        _snapEnabled = KeySnapCheck.IsChecked == true;
        _appSettings.AnimationEditorKeySnap = _snapEnabled;
        ApplyEditingModes();
    }

    private void CommitKeySnapPixels()
    {
        if (float.TryParse(KeySnapPixelsBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float px) && float.IsFinite(px))
        {
            _snapPixels = Math.Clamp(px, 0, 40);
            _appSettings.AnimationEditorKeySnapPixels = _snapPixels;
        }
        ApplyEditingModes();
    }

    private void OnKeySnapLostFocus(object sender, RoutedEventArgs e) => CommitKeySnapPixels();

    private void OnKeySnapKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitKeySnapPixels();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ApplyEditingModes();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnHideAuxClick(object sender, RoutedEventArgs e)
    {
        _auxHidden = HideAuxCheck.IsChecked == true;
        _session.HideAuxHelperBones = _auxHidden;
        _appSettings.AnimationEditorHideAuxBones = _auxHidden;
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void LoadKeyClipboard()
    {
        try
        {
            if (File.Exists(AppSettings.YoinkKeyClipboardPath))
                _session.ImportClipboardJson(File.ReadAllText(AppSettings.YoinkKeyClipboardPath));
        }
        catch (Exception) { /* a broken clipboard file must not block the editor */ }
    }

    private void SaveKeyClipboard()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);
            File.WriteAllText(AppSettings.YoinkKeyClipboardPath, _session.ExportClipboardJson());
        }
        catch (Exception) { /* clipboard persistence is best effort */ }
    }

    private void StartAutosaveTimer()
    {
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _autosaveTimer.Tick += (_, _) => SaveAutosave();
        _autosaveTimer.Start();
    }

    private void SaveAutosave()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);
            File.WriteAllText(AppSettings.YoinkAutosavePath, AnimationAutosave.Serialize(_session.Animation));
            _lastAutosave = DateTime.UtcNow;
        }
        catch (Exception) { /* autosave is best effort */ }
    }

    private void ClearAutosave()
    {
        try { if (File.Exists(AppSettings.YoinkAutosavePath)) File.Delete(AppSettings.YoinkAutosavePath); }
        catch (Exception) { /* ignore */ }
    }

    /// <summary>Offers to recover the clip of a session that closed without saving.</summary>
    private void TryRecoverAutosave()
    {
        try
        {
            if (!File.Exists(AppSettings.YoinkAutosavePath)) return;
            var clip = AnimationAutosave.Deserialize(File.ReadAllText(AppSettings.YoinkAutosavePath));
            if (clip == null || clip.Channels.Count == 0)
            {
                ClearAutosave();
                return;
            }
            var answer = System.Windows.MessageBox.Show(this, Loc.T("yoink.editor.autosave.recover"), Loc.T("yoink.editor.autosave.title"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes) _session.RestoreAnimation(clip);
            ClearAutosave();
        }
        catch (Exception) { /* ignore a broken autosave file */ }
    }

    /// <summary>Name shown in the property list and curve list; FBX helper bones get a readable name.</summary>
    private string DisplayNodeName(int nodeIndex, string fallback)
    {
        string name = _previewScene != null && nodeIndex >= 0 && nodeIndex < _previewScene.Nodes.Count
            ? _previewScene.Nodes[nodeIndex].Name ?? fallback : fallback;
        if (IsIkHelperName(name)) return Loc.F("yoink.editor.auxNode", name.Replace("$AssimpFbx$", "", StringComparison.OrdinalIgnoreCase).Trim('_', ' '));
        return name;
    }

    // ------------------------------------------------------------------ Saved rig IK per model clip

    private string IkRigKey()
    {
        string model = _previewScene?.FilePath ?? "";
        string clip = _session.Animation?.Name ?? "";
        return model + "|" + clip;
    }

    private void LoadIkRigForCurrentClip()
    {
        _ikRigKey = IkRigKey();
        var record = _ikRigStore.Find(_ikRigKey);
        if (record == null || _previewScene == null) return;
        ApplyIkRigRecordFull(record);
        return;
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _previewScene.Nodes.Count; i++)
        {
            string name = _previewScene.Nodes[i].Name ?? "";
            if (name.Length > 0) lookup.TryAdd(name, i);
        }
        var setups = new Dictionary<int, AnimationEditSession.IkLimbSetup>();
        foreach (var limb in record.Limbs)
        {
            if (limb == null || !lookup.TryGetValue(limb.Bone ?? "", out int node)) continue;
            if (!IkRigStore.TryToVector(limb.Target, out var target)) continue;
            var setup = new AnimationEditSession.IkLimbSetup
            {
                Enabled = true,
                Target = target,
                Blend = Math.Clamp(limb.Blend, 0f, 1f),
                StretchMax = Math.Clamp(limb.StretchMax, 0f, 1f),
                CompressMax = Math.Clamp(limb.CompressMax, 0f, 0.6f),
                TwistShare = Math.Clamp(limb.TwistShare, 0f, 0.5f),
                FootRoll = limb.FootRoll,
                FollowRootMotion = limb.FollowRootMotion,
                ChainLengthOverride = Math.Clamp(limb.ChainLengthOverride, 0, 4),
                AvoidBodyCollision = limb.AvoidCollision,
                SoftLimitDeg = Math.Clamp(limb.SoftLimitDeg, 0f, 30f),
                HasGroundPlane = limb.HasGroundPlane,
                GroundY = limb.GroundY,
                HasEndOrientation = limb.HasEndOrientation,
                EndOrientationWeight = Math.Clamp(limb.EndOrientationWeight, 0f, 1f),
                ClavicleAssist = Math.Clamp(limb.ClavicleAssist, 0f, 1f),
                ClavicleThreshold = Math.Clamp(limb.ClavicleThreshold, 0f, 1f),
                HipCompensation = Math.Clamp(limb.HipCompensation, 0f, 1f)
            };
            if (limb.HasEndOrientation && limb.EndOrientation != null && limb.EndOrientation.Length >= 4 &&
                float.IsFinite(limb.EndOrientation[0]) && float.IsFinite(limb.EndOrientation[1]) &&
                float.IsFinite(limb.EndOrientation[2]) && float.IsFinite(limb.EndOrientation[3]))
                setup.EndOrientation = Quaternion.Normalize(new Quaternion(limb.EndOrientation[0], limb.EndOrientation[1], limb.EndOrientation[2], limb.EndOrientation[3]));
            if (!string.IsNullOrEmpty(limb.PoleBone) && lookup.TryGetValue(limb.PoleBone, out int poleNode)) setup.PoleNode = poleNode;
            if (!string.IsNullOrEmpty(limb.ToeBone) && lookup.TryGetValue(limb.ToeBone, out int toeNode)) setup.ToeNode = toeNode;
            if (limb.HasPole && IkRigStore.TryToVector(limb.Pole, out var pole))
            {
                setup.HasPole = true;
                setup.Pole = pole;
            }
            if (limb.BlendKeys != null)
                foreach (var key in limb.BlendKeys) setup.BlendKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
            setups[node] = setup;
        }
        _session.ReplaceIkLimbs(setups);
        foreach (var limb in record.Limbs)
        {
            if (limb == null || !limb.PoleFollowsBody || string.IsNullOrEmpty(limb.PoleAnchor)) continue;
            if (!lookup.TryGetValue(limb.Bone ?? "", out int node) || !lookup.TryGetValue(limb.PoleAnchor, out int anchorNode)) continue;
            if (!IkRigStore.TryToVector(limb.PoleLocal, out var poleLocal)) continue;
            if (!_session.TryGetIkLimb(node, out var setup)) continue;
            setup.PoleFollowsBody = true;
            setup.PoleAnchorNode = anchorNode;
            setup.PoleLocal = poleLocal;
        }
        foreach (var limb in record.Limbs)
        {
            if (limb == null || !limb.TargetFollowsBody || string.IsNullOrEmpty(limb.TargetAnchor)) continue;
            if (!lookup.TryGetValue(limb.Bone ?? "", out int node) || !lookup.TryGetValue(limb.TargetAnchor, out int anchorNode)) continue;
            if (!IkRigStore.TryToVector(limb.TargetLocal, out var targetLocal)) continue;
            if (!_session.TryGetIkLimb(node, out var setup)) continue;
            setup.TargetFollowsBody = true;
            setup.TargetAnchorNode = anchorNode;
            setup.TargetLocal = targetLocal;
        }
        foreach (var limit in record.Limits)
        {
            if (limit == null || !lookup.TryGetValue(limit.Bone ?? "", out int node)) continue;
            if (IkRigStore.TryToVector(limit.MinDegrees, out var min) && IkRigStore.TryToVector(limit.MaxDegrees, out var max))
                _session.SetJointLimit(node, min, max);
            if (limit.HingeAxis >= 0) _session.SetJointHinge(node, limit.HingeAxis);
        }
    }

    private void SaveIkRigForCurrentClip()
    {
        if (_previewScene == null || string.IsNullOrEmpty(_ikRigKey)) return;
        var record = new IkRigRecord();
        foreach (var pair in _session.IkLimbs)
        {
            if (pair.Key < 0 || pair.Key >= _previewScene.Nodes.Count || pair.Value == null) continue;
            var setup = pair.Value;
            var limb = new IkRigLimbRecord
            {
                Bone = _previewScene.Nodes[pair.Key].Name ?? "",
                Target = IkRigStore.ToArray(setup.Target),
                HasPole = setup.HasPole,
                Pole = IkRigStore.ToArray(setup.Pole),
                PoleFollowsBody = setup.PoleFollowsBody,
                PoleAnchor = setup.PoleFollowsBody && setup.PoleAnchorNode >= 0 && setup.PoleAnchorNode < _previewScene.Nodes.Count
                    ? _previewScene.Nodes[setup.PoleAnchorNode].Name ?? "" : "",
                PoleLocal = IkRigStore.ToArray(setup.PoleLocal),
                Blend = setup.Blend,
                StretchMax = setup.StretchMax,
                CompressMax = setup.CompressMax,
                TwistShare = setup.TwistShare,
                FootRoll = setup.FootRoll,
                FollowRootMotion = setup.FollowRootMotion,
                ToeBone = setup.ToeNode >= 0 && setup.ToeNode < _previewScene.Nodes.Count ? _previewScene.Nodes[setup.ToeNode].Name ?? "" : "",
                ChainLengthOverride = setup.ChainLengthOverride,
                PoleBone = setup.PoleNode >= 0 && setup.PoleNode < _previewScene.Nodes.Count ? _previewScene.Nodes[setup.PoleNode].Name ?? "" : "",
                TargetFollowsBody = setup.TargetFollowsBody,
                TargetAnchor = setup.TargetFollowsBody && setup.TargetAnchorNode >= 0 && setup.TargetAnchorNode < _previewScene.Nodes.Count
                    ? _previewScene.Nodes[setup.TargetAnchorNode].Name ?? "" : "",
                TargetLocal = IkRigStore.ToArray(setup.TargetLocal),
                AvoidCollision = setup.AvoidBodyCollision,
                SoftLimitDeg = setup.SoftLimitDeg,
                HasGroundPlane = setup.HasGroundPlane,
                GroundY = setup.GroundY,
                HasEndOrientation = setup.HasEndOrientation,
                EndOrientation = new[] { setup.EndOrientation.X, setup.EndOrientation.Y, setup.EndOrientation.Z, setup.EndOrientation.W },
                EndOrientationWeight = setup.EndOrientationWeight,
                ClavicleAssist = setup.ClavicleAssist,
                ClavicleThreshold = setup.ClavicleThreshold,
                HipCompensation = setup.HipCompensation,
                UseSpline = setup.UseSpline,
                SplineStretch = setup.SplineStretch,
                SplineBones = setup.SplineBones,
                SplinePoints = setup.SplinePoints != null ? setup.SplinePoints.Select(IkRigStore.ToArray).ToArray() : Array.Empty<float[]>(),
                TargetKeys = setup.TargetKeys.ToDictionary(p => p.Key, p => IkRigStore.ToArray(p.Value)),
                HasGrab = setup.HasGrab,
                GrabBone = setup.GrabNode >= 0 && setup.GrabNode < _previewScene.Nodes.Count ? _previewScene.Nodes[setup.GrabNode].Name ?? "" : "",
                GrabLocal = IkRigStore.ToArray(setup.GrabLocal),
                GrabOrientation = setup.GrabOrientation,
                GrabRotation = new[] { setup.GrabRotation.X, setup.GrabRotation.Y, setup.GrabRotation.Z, setup.GrabRotation.W },
                AvoidMeshCollision = setup.AvoidMeshCollision,
                UsePoleNumeric = setup.UsePoleNumeric,
                PoleAngleDeg = setup.PoleAngleDeg,
                PoleDistance = setup.PoleDistance,
                AutoGroundPlane = setup.AutoGroundPlane,
                GroundPlaneIndex = setup.GroundPlaneIndex,
                HasAim = setup.HasAim,
                AimTarget = IkRigStore.ToArray(setup.AimTarget),
                AimWeight = setup.AimWeight,
                RollDeg = setup.RollDeg,
                FootPlant = setup.FootPlant,
                BlendCurve = setup.BlendCurve.Select(p => new IkCurveKeyRecord { Frame = p.Key, Value = p.Value.Value, Mode = p.Value.Mode, InTangent = p.Value.InTangent, OutTangent = p.Value.OutTangent }).ToList(),
                StretchKeys = setup.StretchKeys.Select(p => new IkStretchKeyRecord { Frame = p.Key, Value = p.Value }).ToList()
            };
            foreach (var key in setup.BlendKeys) limb.BlendKeys[key.Key] = key.Value;
            record.Limbs.Add(limb);
        }
        record.GroundPlanes = _session.IkGroundPlanes.ToList();
        record.Iterations = _session.IkIterations;
        record.Tolerance = _session.IkTolerance;
        foreach (var c in _session.IkConstraints)
        {
            if (c == null || c.Node < 0 || c.Node >= _previewScene.Nodes.Count || c.TargetNode < 0 || c.TargetNode >= _previewScene.Nodes.Count) continue;
            var rec = new IkConstraintRecord
            {
                Kind = (int)c.Kind,
                Bone = _previewScene.Nodes[c.Node].Name ?? "",
                TargetBone = _previewScene.Nodes[c.TargetNode].Name ?? "",
                Weight = c.Weight,
                Enabled = c.Enabled,
                HasChildOffset = c.HasChildOffset,
                ChildOffsetPosition = IkRigStore.ToArray(c.ChildOffsetPosition),
                ChildOffsetRotation = new[] { c.ChildOffsetRotation.X, c.ChildOffsetRotation.Y, c.ChildOffsetRotation.Z, c.ChildOffsetRotation.W }
            };
            foreach (var key in c.WeightKeys) rec.WeightKeys[key.Key] = key.Value;
            record.Constraints.Add(rec);
        }
        foreach (int node in _session.JointLimitNodes.Union(_session.JointHingeNodes))
        {
            if (node < 0 || node >= _previewScene.Nodes.Count) continue;
            bool hasLimit = _session.TryGetJointLimit(node, out var min, out var max);
            int hinge = _session.TryGetJointHinge(node, out int hingeAxis) ? hingeAxis : -1;
            if (!hasLimit && hinge < 0) continue;
            record.Limits.Add(new IkJointLimitRecord
            {
                Bone = _previewScene.Nodes[node].Name ?? "",
                MinDegrees = hasLimit ? IkRigStore.ToArray(min) : Array.Empty<float>(),
                MaxDegrees = hasLimit ? IkRigStore.ToArray(max) : Array.Empty<float>(),
                HingeAxis = hinge
            });
        }
        foreach (int node in _session.JointSwingTwistNodes)
        {
            if (node < 0 || node >= _previewScene.Nodes.Count) continue;
            if (!_session.TryGetJointSwingTwist(node, out float swing, out float twistMin, out float twistMax)) continue;
            record.SwingTwists.Add(new IkSwingTwistRecord
            {
                Bone = _previewScene.Nodes[node].Name ?? "",
                SwingDeg = swing,
                TwistMinDeg = twistMin,
                TwistMaxDeg = twistMax
            });
        }
        _ikRigStore.SaveRecord(_ikRigKey, record);
    }

    // ------------------------------------------------------------------ Language

    private void RefreshLanguage()
    {
        Title = $"{Loc.T("yoink.editor.title")} — Chowme 3D";
        TitleText.Text = Loc.T("yoink.editor.title");
        PropertiesHeader.Text = Loc.T("yoink.editor.properties");
        TimelineHint.Text = Loc.T("yoink.editor.hint");
        FrameLabel.Text = Loc.T("yoink.editor.frame");
        ClipFpsLabel.Text = Loc.T("yoink.editor.clip.fps");
        ToolTipService.SetToolTip(ClipFpsBox, Loc.T("yoink.editor.clip.fps.tip"));
        LoopCheckText.Text = Loc.T("yoink.editor.clip.loop");
        ToolTipService.SetToolTip(LoopCheck, Loc.T("yoink.editor.clip.loop.tip"));
        RangeCheckText.Text = Loc.T("yoink.editor.range");
        ToolTipService.SetToolTip(RangeCheck, Loc.T("yoink.editor.range.tip"));
        RangeInLabel.Text = Loc.T("yoink.editor.range.in");
        ToolTipService.SetToolTip(RangeInBox, Loc.T("yoink.editor.range.in.tip"));
        RangeOutLabel.Text = Loc.T("yoink.editor.range.out");
        ToolTipService.SetToolTip(RangeOutBox, Loc.T("yoink.editor.range.out.tip"));
        SetInText.Text = Loc.T("yoink.editor.range.setIn");
        ToolTipService.SetToolTip(SetInButton, Loc.T("yoink.editor.range.setIn.tip"));
        SetOutText.Text = Loc.T("yoink.editor.range.setOut");
        ToolTipService.SetToolTip(SetOutButton, Loc.T("yoink.editor.range.setOut.tip"));
        ClipFpsBox.Text = _session.Fps.ToString("0.##", CultureInfo.InvariantCulture);
        LoopCheck.IsChecked = _session.Loop;
        AddKeyText.Text = Loc.T("yoink.editor.addKey");
        ToolTipService.SetToolTip(AddKeyButton, Loc.T("yoink.editor.addKey.tip"));
        DeleteKeyText.Text = Loc.T("yoink.editor.deleteKey");
        ToolTipService.SetToolTip(DeleteKeyButton, Loc.T("yoink.editor.deleteKey.tip"));
        CopyKeyText.Text = Loc.T("yoink.editor.copyKeys");
        ToolTipService.SetToolTip(CopyKeyButton, Loc.T("yoink.editor.copyKeys.tip"));
        PasteKeyText.Text = Loc.T("yoink.editor.pasteKeys");
        ToolTipService.SetToolTip(PasteKeyButton, Loc.T("yoink.editor.pasteKeys.tip"));
        PasteRowText.Text = Loc.T("yoink.editor.pasteRow");
        ToolTipService.SetToolTip(PasteRowButton, Loc.T("yoink.editor.pasteRow.tip"));
        MirrorKeysText.Text = Loc.T("yoink.editor.mirrorKeys");
        ToolTipService.SetToolTip(MirrorKeysButton, Loc.T("yoink.editor.mirrorKeys.tip"));
        UndoText.Text = Loc.T("yoink.editor.undo");
        RedoText.Text = Loc.T("yoink.editor.redo");
        UndoHistoryText.Text = Loc.T("yoink.editor.undo.history");
        ToolTipService.SetToolTip(UndoHistoryButton, Loc.T("yoink.editor.undo.history.tip"));
        UpdatePropertyHideUi();
        BoxSelectText.Text = Loc.T("yoink.editor.boxSelect");
        ToolTipService.SetToolTip(BoxSelectToggle, Loc.T("yoink.editor.boxSelect.tip"));
        ToolTipService.SetToolTip(CurveAxisXToggle, Loc.T("yoink.editor.curve.axes.tip"));
        ToolTipService.SetToolTip(CurveAxisYToggle, Loc.T("yoink.editor.curve.axes.tip"));
        ToolTipService.SetToolTip(CurveAxisZToggle, Loc.T("yoink.editor.curve.axes.tip"));
        CloseFooterText.Text = Loc.T("yoink.close");
        UpdateWindowButtons();
        UpdatePlayButton();
        OnionToggleText.Text = Loc.T("yoink.editor.onion");
        ToolTipService.SetToolTip(OnionToggle, Loc.T("yoink.editor.onion.tip"));
        MotionPathToggleText.Text = Loc.T("yoink.editor.motionpath");
        ToolTipService.SetToolTip(MotionPathToggle, Loc.T("yoink.editor.motionpath.tip"));
        ShowBonesText.Text = Loc.T("yoink.editor.bones.show");
        ToolTipService.SetToolTip(ShowBonesToggle, Loc.T("yoink.editor.bones.show.tip"));
        BoneStyleLabel.Text = Loc.T("yoink.editor.bones.style");
        ToolTipService.SetToolTip(BoneStyleCombo, Loc.T("yoink.editor.bones.style.tip"));
        _updatingBoneStyle = true;
        try
        {
            ShowBonesToggle.IsChecked = _showBones;
            BoneStyleCombo.ItemsSource = new[]
            {
                Loc.T("yoink.editor.bones.style.octahedral"),
                Loc.T("yoink.editor.bones.style.stick"),
                Loc.T("yoink.editor.bones.style.pyramid"),
                Loc.T("yoink.editor.bones.style.box"),
                Loc.T("yoink.editor.bones.style.bbone"),
                Loc.T("yoink.editor.bones.style.envelope")
            };
            BoneStyleCombo.SelectedIndex = (int)_boneStyle;
        }
        finally { _updatingBoneStyle = false; }
        ToolTipService.SetToolTip(FilterBox, Loc.T("yoink.editor.filter.tip"));
        ScaleLabel.Text = "XYZ";
        ScaleText.Text = Loc.T("yoink.editor.pose.scale");
        ToolTipService.SetToolTip(ScaleButton, Loc.T("yoink.editor.pose.scale.tip"));
        CurveLabel.Text = Loc.T("yoink.editor.curves");
        ToolTipService.SetToolTip(Curve, new TextBlock
        {
            Text = Loc.T("yoink.editor.curve.hint"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 460
        });
        TangentAutoText.Text = Loc.T("yoink.editor.tangent.auto");
        TangentFreeText.Text = Loc.T("yoink.editor.tangent.free");
        TangentLinearText.Text = Loc.T("yoink.editor.tangent.linear");
        TangentStepText.Text = Loc.T("yoink.editor.tangent.step");
        TangentWeightText.Text = Loc.T("yoink.editor.tangent.weight");
        foreach (var button in new[] { TangentAutoButton, TangentFreeButton, TangentLinearButton, TangentStepButton, TangentWeightButton })
            ToolTipService.SetToolTip(button, Loc.T("yoink.editor.tangent.tip"));
        CurveSnapText.Text = Loc.T("yoink.editor.curve.snap");
        ToolTipService.SetToolTip(CurveSnapCheck, Loc.T("yoink.editor.anims.snap.tip"));
        WeightLabel.Text = Loc.T("yoink.editor.weight");
        ToolTipService.SetToolTip(InWeightBox, Loc.T("yoink.editor.weight.in.tip"));
        ToolTipService.SetToolTip(OutWeightBox, Loc.T("yoink.editor.weight.out.tip"));
        TangentValueLabel.Text = Loc.T("yoink.editor.tangent.value");
        ToolTipService.SetToolTip(InTangentBox, Loc.T("yoink.editor.tangent.in.tip"));
        ToolTipService.SetToolTip(OutTangentBox, Loc.T("yoink.editor.tangent.out.tip"));
        AnimSettingsToggleText.Text = Loc.T("yoink.editor.anims.settings");
        AnimSettingsTitle.Text = Loc.T("yoink.editor.anims.settings");
        SnapTangentsText.Text = Loc.T("yoink.editor.anims.snap");
        ToolTipService.SetToolTip(SnapTangentsCheck, Loc.T("yoink.editor.anims.snap.tip"));
        TangentSnapLabel.Text = Loc.T("yoink.editor.anims.step");
        ToolTipService.SetToolTip(TangentSnapBox, Loc.T("yoink.editor.anims.step.tip"));
        KeySnapText.Text = Loc.T("yoink.editor.snap.key");
        ToolTipService.SetToolTip(KeySnapCheck, Loc.T("yoink.editor.snap.key.tip"));
        ToolTipService.SetToolTip(KeySnapPixelsBox, Loc.T("yoink.editor.snap.pixels.tip"));
        HideAuxText.Text = Loc.T("yoink.editor.hideAux");
        ToolTipService.SetToolTip(HideAuxCheck, Loc.T("yoink.editor.hideAux.tip"));
        _updatingAnimSettings = true;
        try
        {
            SnapTangentsCheck.IsChecked = _appSettings.TangentSnapEnabled;
            CurveSnapCheck.IsChecked = _appSettings.TangentSnapEnabled;
            TangentSnapBox.Text = _appSettings.TangentSnapStep.ToString("0.###", CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingAnimSettings = false;
        }
        ApplySnapSettings();
        PreviewTitle.Text = Loc.T("yoink.editor.preview");
        Dock.SetPanelTitle(DockLayout.Sheet, Loc.T("yoink.editor.properties"));
        Dock.SetPanelTitle(DockLayout.Curves, Loc.T("yoink.editor.curves"));
        Dock.SetPanelTitle(DockLayout.Preview, Loc.T("yoink.editor.preview"));
        Dock.SetPanelTitle(DockLayout.Assistant, Loc.T("yoink.editor.station.title"));
        Dock.SetPanelTitle(DockLayout.Ik, Loc.T("yoink.editor.ik"));
        LayoutButtonText.Text = Loc.T("yoink.editor.layout.button");
        ToolTipService.SetToolTip(LayoutButton, Loc.T("yoink.editor.layout.tip"));
        PreviewEmptyText.Text = Loc.T(_previewScene == null ? "yoink.editor.preview.unavailable" : "yoink.editor.preview.loading");
        PoseLabel.Text = Loc.T("yoink.editor.pose");
        PoseBoneLabel.Text = Loc.T("yoink.editor.pose.bone");
        RotateLabel.Text = "XYZ";
        MoveLabel.Text = "XYZ";
        RotateText.Text = Loc.T("yoink.editor.pose.rotate");
        ToolTipService.SetToolTip(RotateButton, Loc.T("yoink.editor.pose.rotate.tip"));
        MoveText.Text = Loc.T("yoink.editor.pose.move");
        ToolTipService.SetToolTip(MoveButton, Loc.T("yoink.editor.pose.move.tip"));
        SetReferenceText.Text = Loc.T("yoink.editor.pose.reference");
        ToolTipService.SetToolTip(SetReferenceButton, Loc.T("yoink.editor.pose.reference.tip"));
        ResetPoseText.Text = Loc.T("yoink.editor.pose.reset");
        ToolTipService.SetToolTip(ResetPoseButton, Loc.T("yoink.editor.pose.reset.tip"));
        CopyPoseText.Text = Loc.T("yoink.editor.pose.copy");
        ToolTipService.SetToolTip(CopyPoseButton, Loc.T("yoink.editor.pose.copy.tip"));
        PastePoseText.Text = Loc.T("yoink.editor.pose.paste");
        ToolTipService.SetToolTip(PastePoseButton, Loc.T("yoink.editor.pose.paste.tip"));
        MirrorPoseText.Text = Loc.T("yoink.editor.pose.mirror");
        ToolTipService.SetToolTip(MirrorPoseButton, Loc.T("yoink.editor.pose.mirror.tip"));
        foreach (var lockButton in new[] { RotLockX, RotLockY, RotLockZ })
            ToolTipService.SetToolTip(lockButton, Loc.T("yoink.editor.lock.rotate.tip"));
        foreach (var lockButton in new[] { PosLockX, PosLockY, PosLockZ })
            ToolTipService.SetToolTip(lockButton, Loc.T("yoink.editor.lock.move.tip"));
        TransformToggleText.Text = Loc.T("yoink.editor.transform");
        ToolTipService.SetToolTip(TransformToggle, Loc.T("yoink.editor.transform.tip"));
        IkToggleText.Text = Loc.T("yoink.editor.ik");
        ToolTipService.SetToolTip(IkToggle, Loc.T("yoink.editor.ik.tip"));
        IkGroupTarget.Header = Loc.T("yoink.editor.ik.group.target");
        IkGroupLimits.Header = Loc.T("yoink.editor.ik.group.limits");
        IkGroupOverlays.Header = Loc.T("yoink.editor.ik.group.overlays");
        IkGroupFine.Header = Loc.T("yoink.editor.ik.group.fine");
        IkGroupCapture.Header = Loc.T("yoink.editor.ik.group.capture");
        IkGroupGround.Header = Loc.T("yoink.editor.ik.group.ground");
        IkGroupConstraints.Header = Loc.T("yoink.editor.ik.group.constraints");
        PoseLibToggleText.Text = Loc.T("yoink.editor.poselib");
        ToolTipService.SetToolTip(PoseLibToggle, Loc.T("yoink.editor.poselib.tip"));
        IkChainLabel.Text = Loc.T("yoink.editor.ik.chain");
        ToolTipService.SetToolTip(IkChainBox, Loc.T("yoink.editor.ik.chain.tip"));
        IkPlaneLabel.Text = Loc.T("yoink.editor.ik.plane");
        ToolTipService.SetToolTip(IkPlaneCombo, Loc.T("yoink.editor.ik.plane.tip"));
        IkPoleLabel.Text = Loc.T("yoink.editor.ik.pole");
        ToolTipService.SetToolTip(IkPoleCombo, Loc.T("yoink.editor.ik.pole.tip"));
        IkHandlesHint.Text = Loc.T("yoink.editor.ik.handles.tip");
        IkLimbText.Text = Loc.T("yoink.editor.ik.limb");
        ToolTipService.SetToolTip(IkLimbToggle, Loc.T("yoink.editor.ik.limb.tip"));
        IkLimbKeyText.Text = Loc.T("yoink.editor.ik.limb.key");
        ToolTipService.SetToolTip(IkLimbKeyButton, Loc.T("yoink.editor.ik.limb.key.tip"));
        IkHideBonesText.Text = Loc.T("yoink.editor.ik.hideBones");
        ToolTipService.SetToolTip(IkHideBonesToggle, Loc.T("yoink.editor.ik.hideBones.tip"));
        IkHumanLimitsText.Text = Loc.T("yoink.editor.ik.humanLimits");
        ToolTipService.SetToolTip(IkHumanLimitsToggle, Loc.T("yoink.editor.ik.humanLimits.tip"));
        IkTargetKeyText.Text = Loc.T("yoink.editor.ik.targetKey");
        ToolTipService.SetToolTip(IkTargetKeyButton, Loc.T("yoink.editor.ik.targetKey.tip"));
        IkTargetKeyDeleteText.Text = Loc.T("yoink.editor.ik.targetKeyDelete");
        ToolTipService.SetToolTip(IkTargetKeyDeleteButton, Loc.T("yoink.editor.ik.targetKeyDelete.tip"));
        IkFeetText.Text = Loc.T("yoink.editor.ik.feet");
        ToolTipService.SetToolTip(IkFeetButton, Loc.T("yoink.editor.ik.feet.tip"));
        IkPoleBodyText.Text = Loc.T("yoink.editor.ik.poleBody");
        ToolTipService.SetToolTip(IkPoleBodyToggle, Loc.T("yoink.editor.ik.poleBody.tip"));
        IkCopyRigText.Text = Loc.T("yoink.editor.ik.copyRig");
        ToolTipService.SetToolTip(IkCopyRigButton, Loc.T("yoink.editor.ik.copyRig.tip"));
        IkPasteRigText.Text = Loc.T("yoink.editor.ik.pasteRig");
        ToolTipService.SetToolTip(IkPasteRigButton, Loc.T("yoink.editor.ik.pasteRig.tip"));
        IkMirrorRigText.Text = Loc.T("yoink.editor.ik.mirror");
        ToolTipService.SetToolTip(IkMirrorRigButton, Loc.T("yoink.editor.ik.mirror.tip"));
        IkBakeText.Text = Loc.T("yoink.editor.ik.bake");
        ToolTipService.SetToolTip(IkBakeButton, Loc.T("yoink.editor.ik.bake.tip"));
        IkConvertFkText.Text = Loc.T("yoink.editor.ik.convertFk");
        ToolTipService.SetToolTip(IkConvertFkButton, Loc.T("yoink.editor.ik.convertFk.tip"));
        IkStretchLabel.Text = Loc.T("yoink.editor.ik.stretch");
        ToolTipService.SetToolTip(IkStretchBox, Loc.T("yoink.editor.ik.stretch.tip"));
        if (IkCompressLabel != null) IkCompressLabel.Text = Loc.T("yoink.editor.ik.compress");
        if (IkCompressBox != null) ToolTipService.SetToolTip(IkCompressBox, Loc.T("yoink.editor.ik.compress.tip"));
        IkTwistLabel.Text = Loc.T("yoink.editor.ik.twist");
        ToolTipService.SetToolTip(IkTwistBox, Loc.T("yoink.editor.ik.twist.tip"));
        IkFootRollText.Text = Loc.T("yoink.editor.ik.footRoll");
        ToolTipService.SetToolTip(IkFootRollToggle, Loc.T("yoink.editor.ik.footRoll.tip"));
        IkElasticText.Text = Loc.T("yoink.editor.ik.elastic");
        ToolTipService.SetToolTip(IkElasticToggle, Loc.T("yoink.editor.ik.elastic.tip"));
        IkRootMotionText.Text = Loc.T("yoink.editor.ik.rootMotion");
        ToolTipService.SetToolTip(IkRootMotionToggle, Loc.T("yoink.editor.ik.rootMotion.tip"));
        IkHingeLabel.Text = Loc.T("yoink.editor.ik.hinge");
        ToolTipService.SetToolTip(IkHingeCombo, Loc.T("yoink.editor.ik.hinge.tip"));
        IkLimitsLabel.Text = Loc.T("yoink.editor.ik.limits");
        ToolTipService.SetToolTip(IkLimitsLabel, Loc.T("yoink.editor.ik.limits.tip"));
        foreach (var limitBox in new[] { IkMinXBox, IkMinYBox, IkMinZBox, IkMaxXBox, IkMaxYBox, IkMaxZBox })
            ToolTipService.SetToolTip(limitBox, Loc.T("yoink.editor.ik.limits.tip"));
        IkLimitApplyText.Text = Loc.T("yoink.editor.ik.limits.apply");
        IkLimitClearText.Text = Loc.T("yoink.editor.ik.limits.clear");
        CurveDragLabel.Text = Loc.T("yoink.editor.curve.drag");
        ToolTipService.SetToolTip(CurveDragLabel, Loc.T("yoink.editor.curve.drag.tip"));
        CurveDragFreeText.Text = Loc.T("yoink.editor.curve.drag.free");
        ToolTipService.SetToolTip(CurveDragFreeButton, Loc.T("yoink.editor.curve.drag.free.tip"));
        CurveDragHorizontalText.Text = Loc.T("yoink.editor.curve.drag.horizontal");
        ToolTipService.SetToolTip(CurveDragHorizontalButton, Loc.T("yoink.editor.curve.drag.horizontal.tip"));
        CurveDragVerticalText.Text = Loc.T("yoink.editor.curve.drag.vertical");
        ToolTipService.SetToolTip(CurveDragVerticalButton, Loc.T("yoink.editor.curve.drag.vertical.tip"));
        CurveEasingLabel.Text = Loc.T("yoink.editor.curve.easing");
        ToolTipService.SetToolTip(CurveEasingLabel, Loc.T("yoink.editor.curve.easing.tip"));
        EasingSmoothText.Text = Loc.T("yoink.editor.curve.easing.smooth");
        EasingBounceText.Text = Loc.T("yoink.editor.curve.easing.bounce");
        EasingElasticText.Text = Loc.T("yoink.editor.curve.easing.elastic");
        ToolTipService.SetToolTip(EasingSmoothButton, Loc.T("yoink.editor.curve.easing.smooth.tip"));
        ToolTipService.SetToolTip(EasingBounceButton, Loc.T("yoink.editor.curve.easing.bounce.tip"));
        ToolTipService.SetToolTip(EasingElasticButton, Loc.T("yoink.editor.curve.easing.elastic.tip"));
        UpdatePreviewMaxButton();
        IkBlendLabel.Text = Loc.T("yoink.editor.ik.blend");
        ToolTipService.SetToolTip(IkBlendBox, Loc.T("yoink.editor.ik.blend.tip"));
        IkPinText.Text = Loc.T("yoink.editor.ik.pin");
        ToolTipService.SetToolTip(IkPinToggle, Loc.T("yoink.editor.ik.pin.tip"));
        IkTargetLabel.Text = Loc.T("yoink.editor.ik.target");
        foreach (var targetBox in new[] { IkXBox, IkYBox, IkZBox })
            ToolTipService.SetToolTip(targetBox, Loc.T("yoink.editor.ik.target.tip"));
        IkApplyText.Text = Loc.T("yoink.editor.ik.apply");
        ToolTipService.SetToolTip(IkApplyButton, Loc.T("yoink.editor.ik.apply.tip"));
        RefreshIkExtraLanguage();
        RefreshIkProLanguage();
        PoseLibNameLabel.Text = Loc.T("yoink.editor.poselib.name");
        ToolTipService.SetToolTip(PoseLibNameBox, Loc.T("yoink.editor.poselib.name"));
        PoseLibSaveText.Text = Loc.T("yoink.editor.poselib.save");
        ToolTipService.SetToolTip(PoseLibSaveButton, Loc.T("yoink.editor.poselib.save.tip"));
        PoseLibLoadText.Text = Loc.T("yoink.editor.poselib.load");
        ToolTipService.SetToolTip(PoseLibLoadButton, Loc.T("yoink.editor.poselib.load.tip"));
        PoseLibDeleteText.Text = Loc.T("yoink.editor.poselib.delete");
        ToolTipService.SetToolTip(PoseLibDeleteButton, Loc.T("yoink.editor.poselib.delete.tip"));
        ToolTipService.SetToolTip(PoseLibCombo, Loc.T("yoink.editor.poselib.load.tip"));
        PoseMirrorLiveText.Text = Loc.T("yoink.editor.pose.mirrorLive");
        ToolTipService.SetToolTip(PoseMirrorLiveCheck, Loc.T("yoink.editor.pose.mirrorLive.tip"));
        DiagText.Text = Loc.T("yoink.editor.station.diag");
        ToolTipService.SetToolTip(DiagButton, Loc.T("yoink.editor.station.diag.tip"));
        VerifyText.Text = Loc.T("yoink.editor.station.verify");
        ToolTipService.SetToolTip(VerifyButton, Loc.T("yoink.editor.station.verify.tip"));
        _updatingIk = true;
        try
        {
            IkChainBox.Text = _session.IkChainLength.ToString(CultureInfo.InvariantCulture);
            IkBlendBox.Text = _session.IkBlend.ToString("0.##", CultureInfo.InvariantCulture);
            IkPlaneCombo.ItemsSource = new[] { Loc.T("yoink.editor.ik.plane.auto"), "XY", "XZ", "YZ" };
            IkPlaneCombo.SelectedIndex = _session.IkPlaneAuto ? 0 : (int)_session.IkPlane + 1;
            var poleItems = new List<string> { Loc.T("yoink.editor.ik.pole.none") };
            foreach (int nodeIndex in _ikPoleNodes)
            {
                if (nodeIndex >= 0 && _previewScene != null && nodeIndex < _previewScene.Nodes.Count)
                    poleItems.Add(_previewScene.Nodes[nodeIndex].Name);
            }
            IkPoleCombo.ItemsSource = poleItems;
            int poleIndex = _ikPoleNodes.IndexOf(_session.IkPoleNode);
            IkPoleCombo.SelectedIndex = poleIndex >= 0 ? poleIndex : 0;
            IkPinToggle.IsChecked = _session.IkPinning;
            IkHingeCombo.ItemsSource = new[] { Loc.T("yoink.editor.ik.hinge.free"), "X", "Y", "Z" };
            IkHingeCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingIk = false;
        }
        _updatingAutoKey = true;
        try
        {
            AutoKeyCombo.ItemsSource = new[]
            {
                Loc.T("yoink.editor.autokey.off"),
                Loc.T("yoink.editor.autokey.update"),
                Loc.T("yoink.editor.autokey.generate")
            };
            AutoKeyCombo.SelectedIndex = (int)_session.AutoKey;
        }
        finally
        {
            _updatingAutoKey = false;
        }
        ToolTipService.SetToolTip(AutoKeyCombo, Loc.T("yoink.editor.autokey.tip"));
        PoseToolLabel.Text = Loc.T("yoink.editor.pose.gizmo");
        ToolTipService.SetToolTip(PoseToolCombo, Loc.T("yoink.editor.pose.gizmo.tip"));
        RefreshGizmoSpaceUi();
        _updatingPoseTool = true;
        try
        {
            PoseToolCombo.ItemsSource = new[]
            {
                Loc.T("yoink.editor.pose.rotate"),
                Loc.T("yoink.editor.pose.move"),
                Loc.T("yoink.editor.pose.scale")
            };
            PoseToolCombo.SelectedIndex = _gizmoMode;
        }
        finally
        {
            _updatingPoseTool = false;
        }
        RefreshStationLanguage();
        RefreshExtrasLanguage();
    }

    // ------------------------------------------------------------------ Refresh

    private void RefreshAll()
    {
        // Do not solve the saved IK rig on open or on panel refreshes: that moved the limbs at frame 0
        // even when the animation keys were unchanged (the Yoink preview does not apply that rig).
        // IK solves only when the user edits handles, controls or pose.
        _rows = _session.Rows();
        if (_rows.Count == 0)
        {
            _curveRowIndex = -1;
        }
        else if (_pickedBone >= 0)
        {
            _curveRowIndex = IndexOfRowForNode(_pickedBone);
        }
        else
        {
            int selectedRow = -1;
            foreach (var key in _session.SelectedKeys)
            {
                selectedRow = IndexOfRow(key.NodeIndex, key.Kind);
                if (selectedRow >= 0) break;
            }
            if (selectedRow >= 0) _curveRowIndex = selectedRow;
            if (_curveRowIndex < 0 || _curveRowIndex >= _rows.Count) _curveRowIndex = 0;
        }
        PropertyList.ItemsSource = BuildPropertyItems();
        RebuildCurveCombos();
        UpdateCurveView();
        Sheet.Refresh();
        UpdateInfo();
        UpdateFrameBox();
        UpdateClipFpsBox();
        LoopCheck.IsChecked = _session.Loop;
        UpdateRangeUi();
        UpdateSelection();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        UpdateFrameWidth();
        RefreshStationUi();
        MarkPreviewDirty();
    }

    private static string KindLabel(AnimationPropertyKind kind) => kind switch
    {
        AnimationPropertyKind.Position => Loc.T("yoink.editor.property.position"),
        AnimationPropertyKind.Rotation => Loc.T("yoink.editor.property.rotation"),
        AnimationPropertyKind.Scale => Loc.T("yoink.editor.property.scale"),
        _ => kind.ToString()
    };

    private int IndexOfRow(int nodeIndex, AnimationPropertyKind kind)
    {
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].NodeIndex == nodeIndex && _rows[i].Kind == kind) return i;
        return -1;
    }

    private int IndexOfRowForNode(int nodeIndex)
    {
        if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count && _rows[_curveRowIndex].NodeIndex == nodeIndex &&
            !IsPropertyRowHiddenByToggle(_rows[_curveRowIndex]))
            return _curveRowIndex;
        int fallback = -1, visibleFallback = -1, rotation = -1;
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].NodeIndex != nodeIndex) continue;
            if (fallback < 0) fallback = i;
            if (IsPropertyRowHiddenByToggle(_rows[i])) continue;
            if (visibleFallback < 0) visibleFallback = i;
            if (_rows[i].Kind == AnimationPropertyKind.Rotation) rotation = i;
        }
        if (rotation >= 0) return rotation;
        if (visibleFallback >= 0) return visibleFallback;
        return fallback;
    }

    private void OnPropertyPaneMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        // The preview handler runs before the controls get the click. Let the hide toggles (and any other
        // pane button or field) receive their own mouse events instead of capturing the mouse for a marquee.
        if (e.OriginalSource is DependencyObject origin)
        {
            for (DependencyObject? cur = origin; cur != null; cur = VisualTreeHelper.GetParent(cur))
            {
                if (cur is System.Windows.Controls.Primitives.ToggleButton or Button or TextBox or ComboBox or ScrollBar) return;
            }
        }
        AnimationEditorPropertyItem? item = null;
        if (e.OriginalSource is DependencyObject source)
        {
            while (source != null)
            {
                if (source is FrameworkElement fe && fe.DataContext is AnimationEditorPropertyItem found)
                {
                    item = found;
                    break;
                }
                source = VisualTreeHelper.GetParent(source);
            }
        }
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (item != null && item.Index >= 0 && item.Index < _rows.Count)
        {
            if (ctrl)
            {
                if (!_selectedPropertyRows.Add(item.Index)) _selectedPropertyRows.Remove(item.Index);
            }
            else
            {
                _selectedPropertyRows.Clear();
                _selectedPropertyRows.Add(item.Index);
            }
            SelectCurveRow(item.Index);
            SyncPropertyItemStates();
        }
        else if (!ctrl)
        {
            _selectedPropertyRows.Clear();
            RefreshPropertyListCurrent();
        }
        _propertyMarqueeActive = true;
        _propertyMarqueeMoved = false;
        _propertyMarqueeAdditive = ctrl;
        _propertyMarqueeStart = _propertyMarqueeEnd = e.GetPosition(PropertyPane);
        PropertyPane.CaptureMouse();
        e.Handled = true;
    }

    private void SelectCurveRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _rows.Count) return;
        _ikTargetSelected = false;
        _pickedBone = -1;
        _curveRowIndex = rowIndex;
        _updatingCurveCombos = true;
        try { CurveRowCombo.SelectedIndex = _curveRowIndex; }
        finally { _updatingCurveCombos = false; }
        UpdateCurveView();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateButtons();
        SyncPropertyItemStates();
    }

    private void OnPropertyPaneMouseMove(object sender, MouseEventArgs e)
    {
        if (!_propertyMarqueeActive) return;
        var p = e.GetPosition(PropertyPane);
        if (!_propertyMarqueeMoved)
        {
            if (Math.Abs(p.X - _propertyMarqueeStart.X) < 3 && Math.Abs(p.Y - _propertyMarqueeStart.Y) < 3) return;
            _propertyMarqueeMoved = true;
        }
        _propertyMarqueeEnd = p;
        UpdatePropertyMarqueeVisual();
        ApplyPropertyMarqueeSelection();
        ApplySheetMarqueeFromPropertyPane();
    }

    /// <summary>While a box is dragged from the Properties panel the mouse is captured by the panel, so the
    /// sheet never receives the drag. The same rectangle is translated to sheet coordinates and applied to the
    /// sheet, which selects the keys and master node keys inside it.</summary>
    private void ApplySheetMarqueeFromPropertyPane()
    {
        if (Sheet == null || PropertyPane == null || !_propertyMarqueeMoved) return;
        Point start = PropertyPane.TranslatePoint(_propertyMarqueeStart, Sheet);
        Point end = PropertyPane.TranslatePoint(_propertyMarqueeEnd, Sheet);
        var rect = new Rect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Abs(start.X - end.X), Math.Abs(start.Y - end.Y));
        Sheet.SetExternalMarquee(rect);
        Sheet.SelectInRegion(rect, _propertyMarqueeAdditive);
    }

    private void OnPropertyPaneMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_propertyMarqueeActive) return;
        _propertyMarqueeActive = false;
        _propertyMarqueeEnd = e.GetPosition(PropertyPane);
        PropertyMarqueeRect.Visibility = Visibility.Collapsed;
        if (PropertyPane.IsMouseCaptured) PropertyPane.ReleaseMouseCapture();
        if (_propertyMarqueeMoved)
        {
            ApplyPropertyMarqueeSelection();
            ApplySheetMarqueeFromPropertyPane();
            Sheet.SetExternalMarquee(null);
            Sheet.Refresh();
            UpdateSelection();
            UpdateButtons();
            var first = _propertyItems.FirstOrDefault(i => _selectedPropertyRows.Contains(i.Index));
            if (first != null) SelectCurveRow(first.Index);
        }
        else
        {
            Sheet.SetExternalMarquee(null);
        }
        e.Handled = true;
    }

    private void UpdatePropertyMarqueeVisual()
    {
        double x = Math.Min(_propertyMarqueeStart.X, _propertyMarqueeEnd.X);
        double y = Math.Min(_propertyMarqueeStart.Y, _propertyMarqueeEnd.Y);
        double w = Math.Abs(_propertyMarqueeStart.X - _propertyMarqueeEnd.X);
        double h = Math.Abs(_propertyMarqueeStart.Y - _propertyMarqueeEnd.Y);
        Canvas.SetLeft(PropertyMarqueeRect, x);
        Canvas.SetTop(PropertyMarqueeRect, y);
        PropertyMarqueeRect.Width = w;
        PropertyMarqueeRect.Height = h;
        PropertyMarqueeRect.Visibility = Visibility.Visible;
    }

    private void ApplyPropertyMarqueeSelection()
    {
        var rect = new Rect(
            Math.Min(_propertyMarqueeStart.X, _propertyMarqueeEnd.X),
            Math.Min(_propertyMarqueeStart.Y, _propertyMarqueeEnd.Y),
            Math.Abs(_propertyMarqueeStart.X - _propertyMarqueeEnd.X),
            Math.Abs(_propertyMarqueeStart.Y - _propertyMarqueeEnd.Y));
        if (!_propertyMarqueeAdditive) _selectedPropertyRows.Clear();
        for (int i = 0; i < _propertyItems.Count; i++)
        {
            double y = 48 + i * 22;
            if (rect.Top > y + 22 || rect.Bottom < y) continue;
            var item = _propertyItems[i];
            if (item.Index >= 0 && item.Index < _rows.Count) _selectedPropertyRows.Add(item.Index);
        }
        SyncPropertyItemStates();
    }

    /// <summary>Updates the selection and current flags of the displayed property rows in place. The list is not
    /// rebuilt, so dragging a box over a long property list stays fast.</summary>
    private void SyncPropertyItemStates()
    {
        foreach (var item in _propertyItems)
        {
            item.IsSelected = _selectedPropertyRows.Contains(item.Index);
            item.IsCurrent = item.Index == _curveRowIndex;
        }
    }

    /// <summary>Scrolls the property list so the row of the active bone is visible.</summary>
    private void ScrollPropertyRowIntoView(int rowIndex)
    {
        if (rowIndex < 0 || SheetScroll == null) return;
        int displayIndex = -1;
        for (int i = 0; i < _propertyItems.Count; i++)
        {
            if (_propertyItems[i].Index != rowIndex) continue;
            displayIndex = i;
            break;
        }
        if (displayIndex < 0) return;
        SheetScroll.UpdateLayout();
        double top = 48 + displayIndex * 22;
        double bottom = top + 22;
        double offset = SheetScroll.VerticalOffset;
        double viewport = SheetScroll.ViewportHeight;
        if (viewport > 0 && top >= offset + 4 && bottom <= offset + viewport - 4) return;
        // Bring the row container itself into view: this works after the list has been rebuilt and with
        // filtered lists, where the fixed row-height math can be slightly off.
        if (PropertyList.ItemContainerGenerator.ContainerFromIndex(displayIndex) is FrameworkElement container)
        {
            container.BringIntoView();
            return;
        }
        if (viewport <= 0) return;
        if (top < offset + 4) SheetScroll.ScrollToVerticalOffset(Math.Max(0, top - 4));
        else if (bottom > offset + viewport - 4) SheetScroll.ScrollToVerticalOffset(bottom - viewport + 4);
    }

    private List<AnimationEditorPropertyItem> BuildPropertyItems()
    {
        var modified = _session.ModifiedBones.ToHashSet();
        string filter = FilterBox?.Text?.Trim() ?? "";
        var items = new List<AnimationEditorPropertyItem>();
        for (int index = 0; index < _rows.Count; index++)
        {
            var r = _rows[index];
            string displayName = DisplayNodeName(r.NodeIndex, r.NodeName);
            string label = $"{displayName} · {KindLabel(r.Kind)}";
            if (filter.Length > 0 &&
                !displayName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !r.NodeName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !KindLabel(r.Kind).Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (IsPropertyRowHiddenByToggle(r)) continue;
            items.Add(new AnimationEditorPropertyItem
            {
                Index = index,
                NodeIndex = r.NodeIndex,
                Label = label,
                KindKey = r.Kind.ToString(),
                Value = FormatPropertyValue(r.NodeIndex, r.Kind),
                Modified = modified.Contains(r.NodeIndex),
                IsCurrent = index == _curveRowIndex,
                IsSelected = _selectedPropertyRows.Contains(index)
            });
        }
        // One extra row per rig IK limb with its FK/IK blend keys; the dopesheet draws these rows below the
        // property rows at the same height.
        var blendNodes = _session.IkBlendRowNodes();
        _ikBlendRowsShown = blendNodes.Count;
        foreach (int endNode in blendNodes)
        {
            string bone = _previewScene != null && endNode >= 0 && endNode < _previewScene.Nodes.Count
                ? _previewScene.Nodes[endNode].Name : $"#{endNode}";
            items.Add(new AnimationEditorPropertyItem
            {
                Index = -1,
                NodeIndex = endNode,
                Label = $"{bone} · {Loc.T("yoink.editor.ik.blendRow")}"
            });
        }
        _propertyItems = items;
        return items;
    }

    /// <summary>Refresh used while keys are dragged in the dopesheet: when the row structure did not change only
    /// the sheet, the curve and the value boxes are repainted, without rebuilding the property list or the pose.</summary>
    private void RefreshAfterSheetEdit()
    {
        var rows = _session.Rows();
        bool sameRows = rows.Count == _rows.Count;
        if (sameRows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].NodeIndex == _rows[i].NodeIndex && rows[i].Kind == _rows[i].Kind) continue;
                sameRows = false;
                break;
            }
        }
        bool sameBlend = _session.IkBlendRowNodes().Count == _ikBlendRowsShown;
        if (!sameRows || !sameBlend)
        {
            _rows = rows;
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            return;
        }
        _rows = rows;
        Sheet.Refresh();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        UpdateGhosts();
        UpdateMotionPath();
        MarkPreviewDirty();
    }

    private void ApplyCurveDragAxis()
    {
        _curveDragAxis = Math.Clamp(_curveDragAxis, 0, 2);
        if (Curve != null) Curve.DragAxis = (CurveDragAxis)_curveDragAxis;
        if (CurveDragFreeButton == null) return;
        _updatingCurveCombos = true;
        try
        {
            CurveDragFreeButton.IsChecked = _curveDragAxis == 0;
            CurveDragHorizontalButton.IsChecked = _curveDragAxis == 1;
            CurveDragVerticalButton.IsChecked = _curveDragAxis == 2;
        }
        finally { _updatingCurveCombos = false; }
    }

    private void OnCurveDragModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || !int.TryParse(tag, out int mode)) return;
        _curveDragAxis = Math.Clamp(mode, 0, 2);
        ApplyCurveDragAxis();
        _appSettings.AnimationEditorCurveDragAxis = _curveDragAxis;
    }

    private void RefreshPropertyListCurrent()
    {
        PropertyList.ItemsSource = BuildPropertyItems();
    }

    // ------------------------------------------------------------------ Properties quick hide toggles

    private void OnPropertyHideToggle(object sender, RoutedEventArgs e)
    {
        _hideToeRows = HideToesToggle.IsChecked == true;
        _hideHandRows = HideHandsToggle.IsChecked == true;
        _hideRotRows = HideRotToggle.IsChecked == true;
        _hidePosRows = HidePosToggle.IsChecked == true;
        _hideScaleRows = HideScaleToggle.IsChecked == true;
        _appSettings.AnimationEditorHideToeRows = _hideToeRows;
        _appSettings.AnimationEditorHideHandRows = _hideHandRows;
        _appSettings.AnimationEditorHideRotationRows = _hideRotRows;
        _appSettings.AnimationEditorHidePositionRows = _hidePosRows;
        _appSettings.AnimationEditorHideScaleRows = _hideScaleRows;
        RefreshPropertyListCurrent();
        // If the active row was hidden, move to the nearest visible row of the same bone.
        if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count && IsPropertyRowHiddenByToggle(_rows[_curveRowIndex]))
        {
            int visible = IndexOfRowForNode(_rows[_curveRowIndex].NodeIndex);
            if (visible >= 0)
            {
                _curveRowIndex = visible;
                UpdateCurveView();
                RebuildCurveCombos();
                Curve.Refresh();
            }
            else
            {
                _curveRowIndex = -1;
                UpdateCurveView();
                RebuildCurveCombos();
                Curve.Refresh();
            }
        }
        SyncPropertyItemStates();
        RefreshPropertyListCurrent();
    }

    private bool IsPropertyRowHiddenByToggle(AnimationPropertyRow row)
    {
        if (_ikHideDrivenBones && _session.IsIkDrivenBone(row.NodeIndex, _session.CurrentFrame)) return true;
        if (_hideRotRows && row.Kind == AnimationPropertyKind.Rotation) return true;
        if (_hidePosRows && row.Kind == AnimationPropertyKind.Position) return true;
        if (_hideScaleRows && row.Kind == AnimationPropertyKind.Scale) return true;
        if (_hideToeRows && IsToeBoneName(row.NodeName)) return true;
        if (_hideHandRows && IsFingerBoneName(row.NodeName)) return true;
        return false;
    }

    private static IEnumerable<string> BoneNameTokens(string? name)
    {
        if (string.IsNullOrEmpty(name)) yield break;
        var sb = new System.Text.StringBuilder();
        foreach (char ch in name)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); continue; }
            if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    private static bool IsFingerBoneName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string lower = name.ToLowerInvariant();
        if (lower.Contains("finger") || lower.Contains("thumb") || lower.Contains("pinky") ||
            lower.Contains("指") || lower.Contains("pulgar") || lower.Contains("meñique") ||
            lower.Contains("menique") || lower.Contains("dedo") || lower.Contains("handindex") ||
            lower.Contains("handmiddle") || lower.Contains("handring") || lower.Contains("handpinky") ||
            lower.Contains("handthumb") || lower.Contains("handlittle")) return true;
        foreach (string token in BoneNameTokens(name))
            if (token is "index" or "middle" or "ring" or "little" or "thumb" or "pinky" or "indice" or "índice" or "corazon" or "corazón" or "anular") return true;
        return false;
    }

    private static bool IsToeBoneName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string lower = name.ToLowerInvariant();
        if (lower.Contains("toe") || lower.Contains("足先") || lower.Contains("つま先") || lower.Contains("足指") || lower.Contains("足の指")) return true;
        if (lower.Contains("dedo") && (lower.Contains("pie") || lower.Contains("foot") || lower.Contains("toe"))) return true;
        return false;
    }

    private string FormatPropertyValue(int nodeIndex, AnimationPropertyKind kind)
    {
        if (!_session.TryGetWorkingLocal(nodeIndex, out var position, out var rotation, out var scale)) return "";
        if (kind == AnimationPropertyKind.Position)
            return $"{position.X.ToString("0.##", CultureInfo.InvariantCulture)}, {position.Y.ToString("0.##", CultureInfo.InvariantCulture)}, {position.Z.ToString("0.##", CultureInfo.InvariantCulture)}";
        if (kind == AnimationPropertyKind.Scale)
            return $"{scale.X.ToString("0.##", CultureInfo.InvariantCulture)}, {scale.Y.ToString("0.##", CultureInfo.InvariantCulture)}, {scale.Z.ToString("0.##", CultureInfo.InvariantCulture)}";
        Vector3 euler = AnimationSampler.ToEuler(rotation) * (180f / MathF.PI);
        return $"{euler.X.ToString("0", CultureInfo.InvariantCulture)}°, {euler.Y.ToString("0", CultureInfo.InvariantCulture)}°, {euler.Z.ToString("0", CultureInfo.InvariantCulture)}°";
    }

    /// <summary>Updates the live values of the selected and current property rows without rebuilding the list.</summary>
    private void SyncPropertyRowValues()
    {
        foreach (var item in _propertyItems)
        {
            if (item.Index < 0 || item.Index >= _rows.Count) continue;
            if (!_selectedPropertyRows.Contains(item.Index) && item.Index != _curveRowIndex) continue;
            item.Value = FormatPropertyValue(_rows[item.Index].NodeIndex, _rows[item.Index].Kind);
        }
    }

    private void UpdatePropertyHideUi()
    {
        if (HideToesToggle == null) return;
        HideToesToggle.IsChecked = _hideToeRows;
        HideHandsToggle.IsChecked = _hideHandRows;
        HideRotToggle.IsChecked = _hideRotRows;
        HidePosToggle.IsChecked = _hidePosRows;
        HideScaleToggle.IsChecked = _hideScaleRows;
        HideToesText.Text = Loc.T("yoink.editor.props.hideToes");
        ToolTipService.SetToolTip(HideToesToggle, Loc.T("yoink.editor.props.hideToes.tip"));
        HideHandsText.Text = Loc.T("yoink.editor.props.hideHands");
        ToolTipService.SetToolTip(HideHandsToggle, Loc.T("yoink.editor.props.hideHands.tip"));
        HideRotText.Text = Loc.T("yoink.editor.props.hideRot");
        ToolTipService.SetToolTip(HideRotToggle, Loc.T("yoink.editor.props.hideRot.tip"));
        HidePosText.Text = Loc.T("yoink.editor.props.hidePos");
        ToolTipService.SetToolTip(HidePosToggle, Loc.T("yoink.editor.props.hidePos.tip"));
        HideScaleText.Text = Loc.T("yoink.editor.props.hideScale");
        ToolTipService.SetToolTip(HideScaleToggle, Loc.T("yoink.editor.props.hideScale.tip"));
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (Sheet != null) Sheet.Filter = FilterBox.Text;
        RefreshPropertyListCurrent();
    }

    private void RebuildCurveCombos()
    {
        _updatingCurveCombos = true;
        try
        {
            var items = _rows.Select(r => $"{DisplayNodeName(r.NodeIndex, r.NodeName)} · {KindLabel(r.Kind)}").ToList();
            var current = CurveRowCombo.ItemsSource as IList<string>;
            if (current == null || !current.SequenceEqual(items))
                CurveRowCombo.ItemsSource = items;
            CurveRowCombo.SelectedIndex = _curveRowIndex;
            if (CurveAxisCombo.Items.Count == 0)
                CurveAxisCombo.ItemsSource = new[] { "X", "Y", "Z" };
            CurveAxisCombo.SelectedIndex = _curveAxis;
        }
        finally
        {
            _updatingCurveCombos = false;
        }
    }

    private void UpdateCurveView()
    {
        if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count)
        {
            var row = _rows[_curveRowIndex];
            // Do not create or convert curves just by selecting a bone: that changed the clip (and marked
            // bones red) without any edit. Editable curves are created lazily on the first real edit.
            Curve.SetRow(row.NodeIndex, row.Kind, _curveAxis);
        }
        else
        {
            Curve.ClearRow();
        }
        UpdatePoseControls();
        UpdateGhosts();
        UpdateMotionPath();
    }

    private void UpdatePoseControls()
    {
        int rowNode = _curveRowIndex >= 0 && _curveRowIndex < _rows.Count ? _rows[_curveRowIndex].NodeIndex : -1;
        int node = _pickedBone >= 0 ? _pickedBone : rowNode;
        bool changed = node != _activeBone;
        _activeBone = node;
        if (node >= 0) SyncIkPoleForActive();
        string boneName = Loc.T("yoink.editor.pose.nobone");
        if (node >= 0)
        {
            if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count && _rows[_curveRowIndex].NodeIndex == node)
                boneName = _rows[_curveRowIndex].NodeName;
            else if (_previewScene != null && node < _previewScene.Nodes.Count && !string.IsNullOrWhiteSpace(_previewScene.Nodes[node].Name))
                boneName = _previewScene.Nodes[node].Name;
            else
                boneName = $"#{node}";
        }
        PoseBoneText.Text = boneName;
        bool enabled = node >= 0;
        RotateButton.IsEnabled = enabled;
        MoveButton.IsEnabled = enabled;
        SetReferenceButton.IsEnabled = enabled;
        ResetPoseButton.IsEnabled = enabled;
        CopyPoseButton.IsEnabled = enabled;
        PastePoseButton.IsEnabled = enabled && _poseClipboard != null;
        MirrorPoseButton.IsEnabled = enabled;
        IkApplyButton.IsEnabled = enabled;
        _updatingLocks = true;
        try
        {
            RotLockX.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Rotation, 0);
            RotLockY.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Rotation, 1);
            RotLockZ.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Rotation, 2);
            PosLockX.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Position, 0);
            PosLockY.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Position, 1);
            PosLockZ.IsChecked = _session.IsAxisLocked(AnimationPropertyKind.Position, 2);
        }
        finally
        {
            _updatingLocks = false;
        }
        if (changed && node >= 0 && IkPanel.Visibility == Visibility.Visible)
        {
            ResolveIkTarget(out int ikEnd, out _);
            if (ikEnd >= 0)
            {
                if (_session.IkPinning)
                {
                    if (_session.TryGetIkPin(ikEnd, out var pinnedPos)) SetIkTargetBoxes(pinnedPos);
                }
                else if (_session.TryGetWorkingWorldPosition(ikEnd, out var worldPos))
                {
                    SetIkTargetBoxes(worldPos);
                }
            }
        }
        if (changed) UpdatePreviewHandles();
    }

    /// <summary>Light update while a selection rectangle moves: keys highlight live in both views, without
    /// changing the curve row or rebuilding the panel on every mouse move.</summary>
    private void OnSelectionPreview()
    {
        Sheet.InvalidateVisual();
        Curve.InvalidateVisual();
        UpdateSelection();
    }

    private void OnSelectionChanged()
    {
        if (_session.SelectedKeys.Count > 0)
        {
            _ikTargetSelected = false;
            _pickedBone = -1;
            foreach (var key in _session.SelectedKeys)
            {
                int rowIndex = IndexOfRow(key.NodeIndex, key.Kind);
                if (rowIndex < 0 || rowIndex == _curveRowIndex) continue;
                _curveRowIndex = rowIndex;
                _updatingCurveCombos = true;
                try { CurveRowCombo.SelectedIndex = _curveRowIndex; }
                finally { _updatingCurveCombos = false; }
                UpdateCurveView();
                break;
            }
        }
        Sheet.Refresh();
        Curve.Refresh();
        UpdateSelection();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
    }

    private void UpdateInfo()
    {
        AnimationNameText.Text = _session.Animation.Name;
        double overlayMs = 0;
        if (_preview != null && _preview.IsRendererReady && _preview.Renderer != null) overlayMs = _preview.Renderer.LastPoseBuildMs;
        EditorInfoText.Text = Loc.F("yoink.editor.info", _session.Fps.ToString("0.##", CultureInfo.InvariantCulture), _session.LastFrame)
            + " · " + Loc.F("yoink.editor.info.ms", overlayMs);
    }

    private double _lastShownOverlayMs = -1;

    /// <summary>Updates the info line with the last preview overlay build time, only when it changed visibly.</summary>
    private void UpdatePreviewMsText()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null) return;
        double ms = renderer.LastPoseBuildMs;
        if (Math.Abs(ms - _lastShownOverlayMs) < 0.05) return;
        _lastShownOverlayMs = ms;
        UpdateInfo();
    }

    private void UpdateFrameBox()
    {
        _updatingFrameBox = true;
        try
        {
            FrameBox.Text = _session.CurrentFrame.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingFrameBox = false;
        }
    }

    private void UpdateSelection()
    {
        int count = _session.SelectedKeys.Count;
        SelectionText.Text = count > 0 ? Loc.F("yoink.editor.selection", count) : Loc.T("yoink.editor.none");
    }

    private void UpdateButtons()
    {
        bool hasSelection = _session.SelectedKeys.Count > 0;
        bool hasCurveSelection = _session.SelectedKeys.Any(k => _session.GetTangentMode(k) != null);
        bool hasActiveRowSelection = ActiveRowTangentKeys().Count > 0;
        DeleteKeyButton.IsEnabled = hasSelection;
        CopyKeyButton.IsEnabled = hasSelection;
        PasteKeyButton.IsEnabled = _session.CanPaste;
        PasteRowButton.IsEnabled = _session.HasClipboard && _curveRowIndex >= 0 && _curveRowIndex < _rows.Count;
        MirrorKeysButton.IsEnabled = hasSelection;
        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;
        RefreshHistoryWindowIfOpen();
        AddKeyButton.IsEnabled = _rows.Count > 0;
        TangentAutoButton.IsEnabled = hasCurveSelection;
        TangentFreeButton.IsEnabled = hasCurveSelection;
        TangentLinearButton.IsEnabled = hasCurveSelection;
        TangentStepButton.IsEnabled = hasCurveSelection;
        TangentWeightButton.IsEnabled = hasCurveSelection;
        InWeightBox.IsEnabled = hasCurveSelection;
        OutWeightBox.IsEnabled = hasCurveSelection;
        InTangentBox.IsEnabled = hasActiveRowSelection;
        OutTangentBox.IsEnabled = hasActiveRowSelection;
        WeightLabel.Opacity = hasCurveSelection ? 1 : 0.5;
        TangentValueLabel.Opacity = hasActiveRowSelection ? 1 : 0.5;
        UpdatePoseControls();
    }

    private void UpdateWeightBoxes()
    {
        _updatingWeightBoxes = true;
        try
        {
            float inWeight = AnimationEditSession.DefaultWeight, outWeight = AnimationEditSession.DefaultWeight;
            bool hasCurveSelection = false;
            foreach (var keyRef in _session.SelectedKeys)
            {
                if (_session.GetTangentMode(keyRef) == null) continue;
                var keys = _session.GetCurveKeys(keyRef.NodeIndex, keyRef.Kind);
                var key = keys?.FirstOrDefault(k => _session.FrameOfTime(k.Time) == keyRef.Frame);
                if (key == null) continue;
                // Linear and step keys do not use a weight: show the default of the Weight type (0.5).
                if (_session.GetTangentMode(keyRef) is CurveTangentMode.Linear or CurveTangentMode.Step)
                {
                    inWeight = AnimationEditSession.DefaultWeight;
                    outWeight = AnimationEditSession.DefaultWeight;
                }
                else
                {
                    inWeight = float.IsFinite(key.InWeight) ? key.InWeight : AnimationEditSession.DefaultWeight;
                    outWeight = float.IsFinite(key.OutWeight) ? key.OutWeight : AnimationEditSession.DefaultWeight;
                }
                hasCurveSelection = true;
                break;
            }
            InWeightBox.Text = hasCurveSelection ? inWeight.ToString("0.###", CultureInfo.InvariantCulture) : "";
            OutWeightBox.Text = hasCurveSelection ? outWeight.ToString("0.###", CultureInfo.InvariantCulture) : "";
        }
        finally
        {
            _updatingWeightBoxes = false;
        }
    }

    private void UpdateFrameWidth()
    {
        if (SheetScroll == null || Sheet == null) return;
        double available = Math.Max(200, SheetScroll.ActualWidth - 260 - 28);
        double fitted = available / Math.Max(1, _session.LastFrame + 1);
        Sheet.FrameWidth = Math.Clamp(fitted, 6, 30);
    }

    // ------------------------------------------------------------------ Frame box

    private void UpdateClipFpsBox()
    {
        _updatingClipFps = true;
        try
        {
            ClipFpsBox.Text = _session.Fps.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingClipFps = false;
        }
    }

    private void CommitClipFps()
    {
        if (_updatingClipFps) return;
        string text = ClipFpsBox.Text.Trim().Replace(',', '.');
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) && double.IsFinite(fps) && fps > 0)
        {
            _session.SetClipFps(fps);
            RefreshAll();
        }
        UpdateClipFpsBox();
    }

    private void OnClipFpsGotFocus(object sender, RoutedEventArgs e) => ClipFpsBox.SelectAll();

    private void OnClipFpsLostFocus(object sender, RoutedEventArgs e) => CommitClipFps();

    private void OnClipFpsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitClipFps();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateClipFpsBox();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnLoopChanged(object sender, RoutedEventArgs e)
    {
        _session.Loop = LoopCheck.IsChecked == true;
        if (_preview != null) _preview.Loop = _session.Loop;
    }

    private void UpdateRangeUi()
    {
        _updatingRangeBoxes = true;
        try
        {
            RangeCheck.IsChecked = _session.PlaybackRangeEnabled;
            RangeInBox.Text = _session.PlaybackRangeStart.ToString(CultureInfo.InvariantCulture);
            RangeOutBox.Text = _session.PlaybackRangeEnd.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingRangeBoxes = false;
        }
        Sheet.SetPlaybackRange(_session.PlaybackRangeEnabled, _session.PlaybackRangeStart, _session.PlaybackRangeEnd);
        Curve.SetPlaybackRange(_session.PlaybackRangeEnabled, _session.PlaybackRangeStart, _session.PlaybackRangeEnd);
    }

    private void OnRangeCheckChanged(object sender, RoutedEventArgs e)
    {
        _session.PlaybackRangeEnabled = RangeCheck.IsChecked == true;
        ApplyRangeChange();
    }

    private void CommitRangeBoxes()
    {
        if (_updatingRangeBoxes) return;
        bool hasIn = int.TryParse(RangeInBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int inFrame);
        bool hasOut = int.TryParse(RangeOutBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int outFrame);
        if (hasIn || hasOut)
        {
            int start = hasIn ? inFrame : _session.PlaybackRangeStart;
            int end = hasOut ? outFrame : _session.PlaybackRangeEnd;
            _session.SetPlaybackRange(start, end);
            _session.PlaybackRangeEnabled = true;
        }
        ApplyRangeChange();
    }

    private void ApplyRangeChange()
    {
        UpdateRangeUi();
        Sheet.Refresh();
        Curve.Refresh();
        UpdateFrameBox();
        UpdatePreviewTime();
        UpdateGhosts();
    }

    private void OnRangeBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void OnRangeBoxLostFocus(object sender, RoutedEventArgs e) => CommitRangeBoxes();

    private void OnRangeBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitRangeBoxes();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateRangeUi();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnSetInClick(object sender, RoutedEventArgs e)
    {
        int frame = _session.CurrentFrame;
        int end = Math.Max(_session.PlaybackRangeEnd, frame);
        _session.SetPlaybackRange(frame, end);
        _session.PlaybackRangeEnabled = true;
        ApplyRangeChange();
    }

    private void OnSetOutClick(object sender, RoutedEventArgs e)
    {
        int frame = _session.CurrentFrame;
        int start = Math.Min(_session.PlaybackRangeStart, frame);
        _session.SetPlaybackRange(start, frame);
        _session.PlaybackRangeEnabled = true;
        ApplyRangeChange();
    }

    private void CommitFrameBox()
    {
        if (_updatingFrameBox) return;
        if (int.TryParse(FrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int frame))
        {
            _session.SetCurrentFrame(frame);
            Sheet.Refresh();
            UpdatePreviewTime();
        }
        UpdateFrameBox();
    }

    private void OnFrameBoxGotFocus(object sender, RoutedEventArgs e) => FrameBox.SelectAll();

    private void OnFrameBoxLostFocus(object sender, RoutedEventArgs e) => CommitFrameBox();

    private void OnFrameBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitFrameBox();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateFrameBox();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ Key edits

    private void OnAddKeyClick(object sender, RoutedEventArgs e) => AddKeyAtCursor();

    private void AddKeyAtCursor()
    {
        if (_rows.Count == 0) return;
        var targets = _session.SelectedKeys.Select(k => (k.NodeIndex, k.Kind)).Distinct().ToList();
        if (_selectedPropertyRows.Count > 0)
        {
            targets.Clear();
            foreach (int index in _selectedPropertyRows)
                if (index >= 0 && index < _rows.Count) targets.Add((_rows[index].NodeIndex, _rows[index].Kind));
        }
        bool changed = false;
        foreach (var row in _rows)
        {
            if (targets.Count > 0 && !targets.Contains((row.NodeIndex, row.Kind))) continue;
            changed |= _session.AddKey(row.NodeIndex, row.Kind, _session.CurrentFrame);
        }
        if (changed) RefreshAll();
    }

    private void OnDeleteKeyClick(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (_session.DeleteSelectedKeys() > 0) RefreshAll();
    }

    private void OnCopyKeyClick(object sender, RoutedEventArgs e) => CopySelected();

    private void CopySelected()
    {
        _session.CopySelectedKeys();
        SaveKeyClipboard();
        UpdateSelection();
        UpdateButtons();
    }

    private void OnPasteKeyClick(object sender, RoutedEventArgs e) => PasteAtCursor();

    private void PasteAtCursor()
    {
        if (_session.PasteAtCursor() > 0) RefreshAll();
    }

    private void OnPasteRowClick(object sender, RoutedEventArgs e) => PasteToActiveRow();

    private void PasteToActiveRow()
    {
        if (_curveRowIndex < 0 || _curveRowIndex >= _rows.Count) return;
        var row = _rows[_curveRowIndex];
        if (_session.PasteKeysToRow(row.NodeIndex, row.Kind, _session.CurrentFrame) > 0) RefreshAll();
    }

    private void OnMirrorKeysClick(object sender, RoutedEventArgs e) => MirrorSelectedKeys();

    private void MirrorSelectedKeys()
    {
        if (_session.MirrorSelectedKeys(_mirrorOffsetFrames) > 0) RefreshAll();
    }

    /// <summary>Opens the History window: every undo and redo step with its order number and the current state.</summary>
    private void OnUndoHistoryClick(object sender, RoutedEventArgs e) => ShowHistoryWindow();

    private void ShowHistoryWindow()
    {
        if (_historyWindow != null && _historyWindow.IsLoaded)
        {
            _historyWindow.RefreshHistory();
            _historyWindow.Activate();
            return;
        }
        _historyWindow = new EditorHistoryWindow(this, _session);
        _historyWindow.Closed += (_, _) => _historyWindow = null;
        _historyWindow.Show();
        _historyWindow.RefreshHistory();
    }

    /// <summary>Called by the History window after it undoes or redoes to a step.</summary>
    internal void OnHistoryWindowChanged()
    {
        AfterHistoryChange();
        UpdatePreviewHandles();
    }

    private void RefreshHistoryWindowIfOpen()
    {
        if (_historyWindow != null && _historyWindow.IsLoaded) _historyWindow.RefreshHistory();
    }

    /// <summary>Idea 10: show or hide the X, Y and Z curves of the active row.</summary>
    private void OnCurveAxisToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || !int.TryParse(tag, out int axis)) return;
        if (axis < 0 || axis > 2) return;
        bool on = fe is System.Windows.Controls.Primitives.ToggleButton tb && tb.IsChecked == true;
        Curve.SetAxisVisible(axis, on);
        Curve.Refresh();
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        EndMuscleDrag();
        if (!_session.Undo()) return;
        AfterHistoryChange();
    }

    private void OnRedoClick(object sender, RoutedEventArgs e) => Redo();

    private void Redo()
    {
        EndMuscleDrag();
        if (!_session.Redo()) return;
        AfterHistoryChange();
    }

    private void AfterHistoryChange()
    {
        // Muscle sliders are pending deltas from the keyed pose. Undo/Redo restores the pose, so clear them and
        // capture the restored foot positions again.
        ResetMuscleSliders();
        if (_humanoid.Count > 0) CaptureMusclePins(true);
        _ikPoleWorldSet = false;
        RefreshAll();
        RefreshHistoryWindowIfOpen();
    }

    // ------------------------------------------------------------------ Curves and tangents

    private void OnCurveRowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingCurveCombos) return;
        _ikTargetSelected = false;
        _pickedBone = -1;
        _curveRowIndex = CurveRowCombo.SelectedIndex;
        UpdateCurveView();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        SyncPropertyItemStates();
    }

    private void OnCurveAxisChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingCurveCombos) return;
        _curveAxis = Math.Clamp(CurveAxisCombo.SelectedIndex, 0, 2);
        UpdateCurveView();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
    }

    private void OnEasingPresetClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || !Enum.TryParse<EasingPreset>(tag, out var preset)) return;
        var targets = _session.SelectedKeys.ToList();
        if (targets.Count == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.curve.easing.needKeys"));
            return;
        }
        int shaped = _session.ApplyEasingPreset(targets, preset);
        if (shaped <= 0)
        {
            SetStationMessage(Loc.T("yoink.editor.curve.easing.none"));
            return;
        }
        SetStationMessage(Loc.F("yoink.editor.curve.easing.done", shaped));
        Sheet.Refresh();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        UpdateGhosts();
        UpdateMotionPath();
        MarkPreviewDirty();
    }

    private void OnTransformToggle(object sender, RoutedEventArgs e)
    {
        if (TransformPanel == null) return;
        TransformPanel.Visibility = TransformToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Adds a collapse chevron to the cards of the tool station so long groups can be folded.</summary>
    private void SetupStationCardCollapse()
    {
        foreach (var title in new FrameworkElement[]
                 {
                     StationClipTitle, StationEventTitle, StationFootTitle, StationConstraintTitle,
                     StationToolsTitle, IdeaCardTitle, StationLayerTitle
                 })
            CardCollapse.AttachFromTitle(title);
    }

    private void OnTangentModeClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || !Enum.TryParse<CurveTangentMode>(tag, out var mode)) return;
        var targets = _session.SelectedKeys.Where(k => _session.GetTangentMode(k) != null).ToList();
        if (targets.Count == 0) return;
        if (_session.SetTangentMode(targets, mode) <= 0) return;
        Sheet.Refresh();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        MarkPreviewDirty();
    }

    private void OnWeightBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void OnWeightBoxLostFocus(object sender, RoutedEventArgs e) => CommitWeightBoxes();

    private void OnWeightBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitWeightBoxes();
            Curve.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateWeightBoxes();
            Curve.Focus();
            e.Handled = true;
        }
    }

    private void CommitWeightBoxes()
    {
        if (_updatingWeightBoxes) return;
        var targets = _session.SelectedKeys.Where(k => _session.GetTangentMode(k) != null).ToList();
        if (targets.Count == 0) return;
        float inWeight = ParseWeight(InWeightBox.Text);
        float outWeight = ParseWeight(OutWeightBox.Text);
        bool changed = false;
        _session.BeginEditGroup();
        foreach (var keyRef in targets)
            changed |= _session.SetKeyWeights(keyRef, inWeight, outWeight);
        _session.EndEditGroup();
        if (changed)
        {
            Sheet.Refresh();
            Curve.Refresh();
            UpdateTangentBoxes();
            UpdateButtons();
            MarkPreviewDirty();
        }
        UpdateWeightBoxes();
    }

    private static float ParseWeight(string text)
    {
        if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value))
            return Math.Clamp(value, 0f, AnimationEditSession.MaxWeight);
        return AnimationEditSession.DefaultWeight;
    }

    private List<AnimationKeyRef> ActiveRowTangentKeys()
    {
        var targets = new List<AnimationKeyRef>();
        if (_curveRowIndex < 0 || _curveRowIndex >= _rows.Count) return targets;
        var row = _rows[_curveRowIndex];
        foreach (var keyRef in _session.SelectedKeys)
            if (keyRef.NodeIndex == row.NodeIndex && keyRef.Kind == row.Kind && _session.GetTangentMode(keyRef) != null)
                targets.Add(keyRef);
        return targets;
    }

    private VectorKeyData? ActiveRowKeyData(AnimationKeyRef keyRef)
    {
        var keys = _session.GetCurveKeys(keyRef.NodeIndex, keyRef.Kind);
        return keys?.FirstOrDefault(k => _session.FrameOfTime(k.Time) == keyRef.Frame);
    }

    private static float EffectiveTangent(VectorKeyData key, bool outgoing, int axis)
    {
        float weight = outgoing ? key.OutWeight : key.InWeight;
        float safeWeight = float.IsFinite(weight) ? Math.Clamp(weight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : AnimationEditSession.DefaultWeight;
        return Axis(outgoing ? key.OutTangent : key.InTangent, axis) * safeWeight;
    }

    private static float SafeWeight(float weight) =>
        float.IsFinite(weight) ? Math.Clamp(weight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : AnimationEditSession.DefaultWeight;

    private void UpdateTangentBoxes()
    {
        _updatingTangentBoxes = true;
        try
        {
            float inTangent = 0f, outTangent = 0f;
            bool has = false;
            double tps = Math.Max(1e-9, _session.TicksPerSecond);
            foreach (var keyRef in ActiveRowTangentKeys())
            {
                var key = ActiveRowKeyData(keyRef);
                if (key == null) continue;
                inTangent = EffectiveTangent(key, false, _curveAxis) * (float)tps;
                outTangent = EffectiveTangent(key, true, _curveAxis) * (float)tps;
                has = true;
                break;
            }
            InTangentBox.Text = has ? inTangent.ToString("0.###", CultureInfo.InvariantCulture) : "";
            OutTangentBox.Text = has ? outTangent.ToString("0.###", CultureInfo.InvariantCulture) : "";
        }
        finally
        {
            _updatingTangentBoxes = false;
        }
    }

    private static float Axis(Vector3 value, int axis) => axis switch { 0 => value.X, 1 => value.Y, _ => value.Z };

    private void OnTangentBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void OnTangentBoxLostFocus(object sender, RoutedEventArgs e) => CommitTangentBoxes();

    private void OnTangentBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTangentBoxes();
            Curve.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateTangentBoxes();
            Curve.Focus();
            e.Handled = true;
        }
    }

    private void CommitTangentBoxes()
    {
        if (_updatingTangentBoxes) return;
        var targets = ActiveRowTangentKeys();
        if (targets.Count == 0) return;
        double tps = Math.Max(1e-9, _session.TicksPerSecond);
        bool hasIn = float.TryParse(InTangentBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float inPerSecond) && float.IsFinite(inPerSecond);
        bool hasOut = float.TryParse(OutTangentBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float outPerSecond) && float.IsFinite(outPerSecond);
        bool changed = false;
        _session.BeginEditGroup();
        foreach (var keyRef in targets)
        {
            var key = ActiveRowKeyData(keyRef);
            if (key == null) continue;
            float inWeight = SafeWeight(key.InWeight);
            float outWeight = SafeWeight(key.OutWeight);
            if (hasIn)
            {
                float raw = inPerSecond / ((float)tps * inWeight);
                if (float.IsFinite(raw)) changed |= _session.SetKeyTangent(keyRef, _curveAxis, false, raw);
            }
            if (hasOut)
            {
                float raw = outPerSecond / ((float)tps * outWeight);
                if (float.IsFinite(raw)) changed |= _session.SetKeyTangent(keyRef, _curveAxis, true, raw);
            }
        }
        _session.EndEditGroup();
        if (changed)
        {
            Sheet.Refresh();
            Curve.Refresh();
            UpdateWeightBoxes();
            UpdateButtons();
            MarkPreviewDirty();
        }
        UpdateTangentBoxes();
    }

    // ------------------------------------------------------------------ Animation settings (tangent snap)

    private void OnAnimSettingsToggle(object sender, RoutedEventArgs e)
    {
        if (AnimSettingsPanel == null) return;
        AnimSettingsPanel.Visibility = AnimSettingsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAnimSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingAnimSettings) return;
        CommitAnimSettings();
    }

    private void OnCurveSnapChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingAnimSettings) return;
        _appSettings.TangentSnapEnabled = CurveSnapCheck.IsChecked == true;
        _appSettings.Save();
        ApplySnapSettings();
        UpdateAnimSettingsUi();
    }

    private void OnTangentSnapGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void OnTangentSnapLostFocus(object sender, RoutedEventArgs e) => CommitAnimSettings();

    private void OnTangentSnapKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitAnimSettings();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateAnimSettingsUi();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void CommitAnimSettings()
    {
        if (_updatingAnimSettings) return;
        _appSettings.TangentSnapEnabled = SnapTangentsCheck.IsChecked == true;
        if (float.TryParse(TangentSnapBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float step) && float.IsFinite(step) && step > 0)
            _appSettings.TangentSnapStep = Math.Clamp(step, 0.001, 100000.0);
        _appSettings.Save();
        ApplySnapSettings();
        UpdateAnimSettingsUi();
    }

    private void UpdateAnimSettingsUi()
    {
        _updatingAnimSettings = true;
        try
        {
            SnapTangentsCheck.IsChecked = _appSettings.TangentSnapEnabled;
            CurveSnapCheck.IsChecked = _appSettings.TangentSnapEnabled;
            TangentSnapBox.Text = _appSettings.TangentSnapStep.ToString("0.###", CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingAnimSettings = false;
        }
    }

    private void ApplySnapSettings()
    {
        Curve.SetTangentSnap(_appSettings.TangentSnapEnabled, _appSettings.TangentSnapStep);
    }

    // ------------------------------------------------------------------ 3D preview

    private double PreviewTimeSeconds()
    {
        double duration = _session.Animation.Duration;
        if (duration <= 0) return 0;
        return Math.Clamp(_session.CurrentFrame / _session.Fps, 0, duration);
    }

    private void MarkPreviewDirty()
    {
        _previewDirty = true;
        if (_preview != null && _previewAttached && _preview.IsRendererReady)
        {
            _previewDirty = false;
            ApplyPreviewPose();
        }
    }

    private void UpdatePreviewTime()
    {
        SyncIkHandlesToFrame();
        if (_preview == null || _previewFailed) return;
        if (!_previewAttached || !_preview.IsRendererReady)
        {
            _previewDirty = true;
            return;
        }
        _preview.SetAnimationTime(PreviewTimeSeconds());
        SyncComparePreview();
    }

    private void ApplyPreviewPose()
    {
        if (_preview == null || _previewScene == null || !_preview.IsRendererReady)
        {
            _previewDirty = true;
            return;
        }
        _preview.Loop = _session.Loop;
        _preview.SetPreviewAnimation(_session.BuildPreviewAnimation(), PreviewTimeSeconds());
        UpdatePreviewHandles();
        UpdateGhosts();
        SyncComparePreview();
    }

    private void OnOnionToggle(object sender, RoutedEventArgs e) => UpdateGhosts();

    // Onion skin: draws the previous and next key pose of the active bone as ghost skeletons in the preview.
    private void UpdateGhosts()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _preview == null || !_preview.IsRendererReady) return;
        bool anyGhostToggle = OnionToggle.IsChecked == true || IkTrailToggle?.IsChecked == true || ReferenceToggle.IsChecked == true;
        if (!anyGhostToggle && !_hasGhosts) return;
        var ghosts = new List<(Vector3[] Positions, Vector4 Color)>();
        if (_previewScene != null && OnionToggle.IsChecked == true && _activeBone >= 0)
        {
            int current = _session.CurrentFrame;
            int prev = -1, next = -1;
            foreach (var row in _rows)
            {
                if (row.NodeIndex != _activeBone) continue;
                foreach (int frame in row.Frames)
                {
                    if (frame < current && frame > prev) prev = frame;
                    if (frame > current && (next < 0 || frame < next)) next = frame;
                }
            }
            if (prev < 0 && current > 0) prev = current - 1;
            if (next < 0 && current < _session.LastFrame) next = current + 1;
            int n = _previewScene.Nodes.Count;
            if (prev >= 0 && prev != current)
            {
                var pos = new Vector3[n];
                if (_session.TryGetWorldPositionsAtFrame(prev, pos))
                    ghosts.Add((pos, new Vector4(0.30f, 0.80f, 1f, 0.55f)));
            }
            if (next >= 0 && next != current && next != prev)
            {
                var pos = new Vector3[n];
                if (_session.TryGetWorldPositionsAtFrame(next, pos))
                    ghosts.Add((pos, new Vector4(1f, 0.50f, 0.30f, 0.55f)));
            }
        }
        if (_previewScene != null && IkTrailToggle?.IsChecked == true)
        {
            ResolveIkTarget(out int trailEnd, out _);
            if (trailEnd >= 0)
            {
                var trailPositions = new Vector3[_previewScene.Nodes.Count];
                if (_session.CurrentFrame > 0 && _session.TryGetWorldPositionsAtFrame(_session.CurrentFrame - 1, trailPositions))
                    ghosts.Add((trailPositions, new Vector4(0.90f, 0.45f, 1f, 0.45f)));
                var nextPositions = new Vector3[_previewScene.Nodes.Count];
                if (_session.CurrentFrame < _session.LastFrame &&
                    _session.TryGetWorldPositionsAtFrame(_session.CurrentFrame + 1, nextPositions))
                    ghosts.Add((nextPositions, new Vector4(1f, 0.65f, 0.25f, 0.40f)));
            }
        }
        if (_previewScene != null && ReferenceToggle.IsChecked == true)
        {
            var reference = SelectedReferenceClip();
            if (reference != null)
            {
                var pos = new Vector3[_previewScene.Nodes.Count];
                double time = _session.CurrentFrame / Math.Max(1.0, _session.Fps);
                if (AnimationStudio.TryGetWorldPositions(_previewScene, reference, time, pos))
                    ghosts.Add((pos, new Vector4(0.55f, 0.95f, 0.45f, 0.55f)));
            }
        }
        renderer.SetGhostSkeletons(ghosts.Count > 0 ? ghosts : null);
        _hasGhosts = ghosts.Count > 0;
    }

    private void OnMotionPathToggle(object sender, RoutedEventArgs e) => UpdateMotionPath();

    // Motion path of the active bone: polyline sampled over the clip plus spheres at its key frames.
    private void UpdateMotionPath()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _preview == null || !_preview.IsRendererReady) return;
        if (MotionPathToggle.IsChecked != true || _activeBone < 0)
        {
            renderer.SetMotionPath(null, null);
            return;
        }
        if (_session.TryGetMotionPath(_activeBone, 240, out var path, out var keyPoints))
            renderer.SetMotionPath(path, keyPoints);
        else
            renderer.SetMotionPath(null, null);
    }

    private void UpdatePreviewHandles()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _preview == null || !_preview.IsRendererReady) return;
        IReadOnlyList<int>? poseHandles = _showBones && _poseHandleNodes.Count > 0 ? _poseHandleNodes : null;
        if (_showBones && _ikHideDrivenBones && _session.HasIkLimbs && _poseHandleNodes.Count > 0)
        {
            // IK-driven bones are moved by the solver. Hiding their handles avoids editing them as FK by mistake;
            // the IK target, the pole and the bones outside every IK chain stay visible.
            var filtered = new List<int>(_poseHandleNodes.Count);
            foreach (int n in _poseHandleNodes)
                if (!_session.IsIkDrivenBone(n, _session.CurrentFrame)) filtered.Add(n);
            poseHandles = filtered;
        }
        renderer.SetPoseBoneStyle(_boneStyle);
        renderer.SetPoseHandles(poseHandles, _showBones ? _activeBone : -1, -1, _showBones ? _session.ModifiedBones : null);
        renderer.SetBoneGizmoSpace(_gizmoWorldSpace);
        UpdateIkLimbUi();
        ResolveIkTarget(out int ikEnd, out int ikMid);
        bool ikActive = IkPanel.Visibility == Visibility.Visible && _activeBone >= 0 && IkHandleAvailable(ikEnd, ikMid);
        if (!ikActive) _ikTargetSelected = false;
        bool ikGizmo = IkGizmoActive() && ikEnd >= 0;
        bool activeHidden = !_showBones || (_ikHideDrivenBones && _activeBone >= 0 && _session.IsIkDrivenBone(_activeBone, _session.CurrentFrame));
        renderer.SetBoneGizmo(ikGizmo || activeHidden ? -1 : _activeBone, _gizmoMode);
        if (ikActive)
        {
            Vector3 ikTarget = CurrentIkTargetWorld();
            renderer.SetIkTarget(true, ikTarget);
            if (ikEnd >= 0 && _session.TryGetIkLimb(ikEnd, out var splineLimb) && splineLimb.Enabled &&
                splineLimb.UseSpline && splineLimb.SplinePoints.Length == 4)
                renderer.SetIkSplineHandles(splineLimb.SplinePoints, _ikSplineHoverIndex);
            else renderer.SetIkSplineHandles(null, -1);
            if (ikMid >= 0) renderer.SetIkPole(true, CurrentIkPoleWorld());
            else renderer.SetIkPole(false, default);
            if (ikGizmo) renderer.SetIkTargetGizmo(true, ikTarget, IkTargetGizmoAxes());
            else renderer.SetIkTargetGizmo(false, default, null);
        }
        else
        {
            renderer.SetIkTarget(false, default);
            renderer.SetIkSplineHandles(null, -1);
            renderer.SetIkPole(false, default);
            renderer.SetIkTargetGizmo(false, default, null);
        }
        UpdateIkMultiOverlay(renderer, ikActive ? ikEnd : -1);
        UpdateIkProOverlay(renderer);
    }

    /// <summary>Shows selected extra IK targets and the pivot of the multi-target selection.</summary>
    private void UpdateIkMultiOverlay(Renderer renderer, int activeEnd)
    {
        if (_ikMultiSelection.Count == 0)
        {
            renderer.SetIkMultiTargets(null, false, default);
            return;
        }
        var points = new List<Vector3>();
        Vector3 sum = Vector3.Zero;
        int count = 0;
        foreach (int end in _ikMultiSelection)
        {
            if (end == activeEnd) continue;
            if (!_session.TryGetIkLimb(end, out var setup) || !setup.Enabled) continue;
            points.Add(setup.Target);
            sum += setup.Target;
            count++;
        }
        if (count == 0)
        {
            renderer.SetIkMultiTargets(null, false, default);
            return;
        }
        if (activeEnd >= 0 && _session.TryGetIkLimb(activeEnd, out var activeSetup) && activeSetup.Enabled)
        {
            sum += activeSetup.Target;
            count++;
        }
        Vector3 pivot = sum / MathF.Max(1, count);
        renderer.SetIkMultiTargets(points, count >= 2, pivot);
    }

    private void RefreshGizmoSpaceUi()
    {
        if (GizmoSpaceText != null) GizmoSpaceText.Text = Loc.T(_gizmoWorldSpace ? "yoink.editor.gizmo.space.world" : "yoink.editor.gizmo.space.local");
        if (GizmoSpaceButton != null)
        {
            _updatingGizmoSpace = true;
            try { GizmoSpaceButton.IsChecked = _gizmoWorldSpace; }
            finally { _updatingGizmoSpace = false; }
            ToolTipService.SetToolTip(GizmoSpaceButton, Loc.T("yoink.editor.gizmo.space.tip"));
        }
    }

    private void OnGizmoSpaceToggle(object sender, RoutedEventArgs e)
    {
        if (_updatingGizmoSpace) return;
        _gizmoWorldSpace = GizmoSpaceButton.IsChecked == true;
        RefreshGizmoSpaceUi();
        UpdatePreviewHandles();
    }

    private bool IkGizmoActive()
    {
        if (!_ikTargetSelected || _activeBone < 0 || IkPanel.Visibility != Visibility.Visible) return false;
        ResolveIkTarget(out int ikEnd, out int ikMid);
        return IkHandleAvailable(ikEnd, ikMid);
    }

    /// <summary>True when the end bone is a humanoid foot or hand: limb ends that can show and drag an IK
    /// target even before Rig IK is turned on.</summary>
    private bool IkEndIsHumanoidLimb(int endNode)
    {
        if (endNode < 0 || _humanoid.Count == 0) return false;
        foreach (var pair in _humanoid)
        {
            if ((pair.Key is HumanBoneId.LeftFoot or HumanBoneId.RightFoot or HumanBoneId.LeftHand or HumanBoneId.RightHand) &&
                pair.Value == endNode) return true;
        }
        return false;
    }

    /// <summary>True when the active bone owns a real IK target handle: an enabled IK limb covers it, it is a
    /// humanoid foot or hand end, or a non-humanoid rig has a parent chain for it. Other bones (for example
    /// the spine without its own IK limb) keep their normal FK handles instead of a fake IK target drawn on
    /// top of them that steals the drag and moves the bone away.</summary>
    private bool IkHandleAvailable(int endNode, int midNode)
    {
        if (_activeBone < 0 || endNode < 0) return false;
        if (TryGetActiveIkLimbEndForBone(_activeBone, out _)) return true;
        if (midNode < 0) return false;
        if (_humanoid.Count == 0) return true;
        return IkEndIsHumanoidLimb(endNode);
    }

    private void SelectIkTargetHandle(bool selectBone = false)
    {
        if (_gizmoMode != 1) SetGizmoMode(1);
        if (selectBone)
        {
            ResolveIkTarget(out int ikEnd, out _);
            if (ikEnd >= 0) SelectPreviewBone(ikEnd);
        }
        _ikTargetSelected = true;
        UpdatePreviewHandles();
    }

    private Vector3[] IkTargetGizmoAxes()
    {
        Vector3[] axes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        if (_gizmoWorldSpace) return axes;
        var renderer = _preview?.Renderer;
        if (renderer == null || _previewScene == null || _previewScene.Nodes.Count == 0) return axes;
        if (!renderer.TryGetNodeWorldRotation(0, out var rootRotation)) return axes;
        var m = Matrix4x4.CreateFromQuaternion(rootRotation);
        for (int i = 0; i < 3; i++)
        {
            Vector3 d = Vector3.TransformNormal(axes[i], m);
            if (d.LengthSquared() > 1e-12f) axes[i] = Vector3.Normalize(d);
        }
        return axes;
    }

    private bool TryGetActiveIkLimbEndForBone(int node, out int endNode)
    {
        endNode = -1;
        return node >= 0 && _session.TryGetActiveIkLimbForBone(node, _session.CurrentFrame, out endNode);
    }

    private Vector3 CurrentIkTargetWorld()
    {
        ResolveIkTarget(out int ikEnd, out _);
        return IkTargetWorldFor(ikEnd);
    }

    private Vector3 IkTargetWorldFor(int ikEnd)
    {
        if (_session.IkPinning && ikEnd >= 0 && _session.TryGetIkPin(ikEnd, out var pin)) return pin;
        if (ikEnd >= 0 && _session.TryGetIkLimb(ikEnd, out var limb) && limb.Enabled) return limb.Target;
        if (TryReadVector3(IkXBox, IkYBox, IkZBox, out var target)) return target;
        if (ikEnd >= 0 && _session.TryGetWorkingWorldPosition(ikEnd, out var pos)) return pos;
        return Vector3.Zero;
    }

    private Vector3 CurrentIkPoleWorld()
    {
        ResolveIkTarget(out int ikEnd, out int ikMid);
        Vector3 pole;
        bool explicitPole = true;
        if (_ikPoleWorldSet) pole = _ikPoleWorld;
        else if (ikEnd >= 0 && _session.TryGetIkLimbPoleWorld(ikEnd, out var limbPole)) pole = limbPole;
        else if (_session.IkPoleNode >= 0 && _session.TryGetWorkingWorldPosition(_session.IkPoleNode, out var poleNode)) pole = poleNode;
        else if (ikMid >= 0 && _session.TryGetWorkingWorldPosition(ikMid, out var knee)) { pole = knee; explicitPole = false; }
        else return default;
        if (explicitPole && ikEnd >= 0 && _session.TryClampIkPole(ikEnd, pole, out var clamped)) pole = clamped;
        return pole;
    }

    /// <summary>Returns the end bone of the active limb and its saved IK setup, when the limb has rig IK on.</summary>
    private bool TryGetActiveLimb(out int endNode, out AnimationEditSession.IkLimbSetup setup)
    {
        setup = null!;
        ResolveIkTarget(out endNode, out int mid);
        return mid >= 0 && endNode >= 0 && _session.TryGetIkLimb(endNode, out setup) && setup.Enabled;
    }

    private void UpdateIkLimbUi()
    {
        if (IkLimbToggle == null) return;
        AnimationEditSession.IkLimbSetup? setup = null;
        bool active = _activeBone >= 0 && TryGetActiveLimb(out _, out setup);
        _updatingIk = true;
        try
        {
            if (IkLimbToggle.IsChecked != active) IkLimbToggle.IsChecked = active;
            IkPoleBodyToggle.IsEnabled = active;
            bool follow = active && setup != null && setup.PoleFollowsBody;
            if (IkPoleBodyToggle.IsChecked != follow) IkPoleBodyToggle.IsChecked = follow;
        }
        finally { _updatingIk = false; }
        UpdateIkLimitBoxes();
        UpdateIkFeatureUi();
        UpdateIkExtraUi();
        UpdateIkProUi();
    }

    /// <summary>Shows stretch, twist, foot roll, root motion and hinge values of the active limb and bone.</summary>
    private void UpdateIkFeatureUi()
    {
        if (IkStretchBox == null) return;
        ResolveIkTarget(out int endNode, out int mid);
        bool has = _activeBone >= 0 && mid >= 0 && endNode >= 0 && _session.TryGetIkLimb(endNode, out _);
        _updatingIk = true;
        try
        {
            if (has && _session.TryGetIkLimb(endNode, out var setup))
            {
                IkStretchBox.Text = (setup.StretchMax * 100f).ToString("0.#", CultureInfo.InvariantCulture);
                if (IkCompressBox != null) IkCompressBox.Text = (setup.CompressMax * 100f).ToString("0.#", CultureInfo.InvariantCulture);
                IkTwistBox.Text = (setup.TwistShare * 100f).ToString("0.#", CultureInfo.InvariantCulture);
                IkFootRollToggle.IsChecked = setup.FootRoll;
                IkRootMotionToggle.IsChecked = setup.FollowRootMotion;
                IkElasticToggle.IsChecked = setup.Elastic;
            }
            else
            {
                IkStretchBox.Text = "0";
                if (IkCompressBox != null) IkCompressBox.Text = "0";
                IkTwistBox.Text = "0";
                IkFootRollToggle.IsChecked = false;
                IkRootMotionToggle.IsChecked = false;
                IkElasticToggle.IsChecked = false;
            }
            IkStretchBox.IsEnabled = has;
            if (IkCompressBox != null) IkCompressBox.IsEnabled = has;
            IkTwistBox.IsEnabled = has;
            IkFootRollToggle.IsEnabled = has;
            IkRootMotionToggle.IsEnabled = has;
            IkElasticToggle.IsEnabled = has;
            int hingeNode = IkLimitTargetNode();
            int axis = hingeNode >= 0 && _session.TryGetJointHinge(hingeNode, out int hingeAxis) ? hingeAxis : -1;
            if (IkHingeCombo.Items.Count > 0 && IkHingeCombo.SelectedIndex != axis + 1) IkHingeCombo.SelectedIndex = axis + 1;
        }
        finally { _updatingIk = false; }
    }

    private void OnIkFeatureLostFocus(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        UpdateIkFeatureUi();
    }

    private void OnIkFeatureKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ReadIkControls();
            UpdateIkFeatureUi();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateIkFeatureUi();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Bone used by the IK limit fields: the knee or elbow of the active limb, or the active bone.</summary>
    private int IkLimitTargetNode()
    {
        ResolveIkTarget(out _, out int mid);
        if (_activeBone >= 0 && mid >= 0) return mid;
        return StationActiveNode();
    }

    private void UpdateIkLimitBoxes()
    {
        if (IkMinXBox == null || _updatingIk) return;
        if (IkMinXBox.IsKeyboardFocusWithin || IkMinYBox.IsKeyboardFocusWithin || IkMinZBox.IsKeyboardFocusWithin ||
            IkMaxXBox.IsKeyboardFocusWithin || IkMaxYBox.IsKeyboardFocusWithin || IkMaxZBox.IsKeyboardFocusWithin) return;
        int node = IkLimitTargetNode();
        Vector3 min = default, max = default;
        bool has = node >= 0 && _session.TryGetJointLimit(node, out min, out max);
        _updatingIk = true;
        try
        {
            SetLimitBox(IkMinXBox, has ? min.X : (float?)null);
            SetLimitBox(IkMinYBox, has ? min.Y : (float?)null);
            SetLimitBox(IkMinZBox, has ? min.Z : (float?)null);
            SetLimitBox(IkMaxXBox, has ? max.X : (float?)null);
            SetLimitBox(IkMaxYBox, has ? max.Y : (float?)null);
            SetLimitBox(IkMaxZBox, has ? max.Z : (float?)null);
        }
        finally { _updatingIk = false; }
    }

    private static void SetLimitBox(TextBox box, float? value)
    {
        string text = value is float v ? v.ToString("0.#", CultureInfo.InvariantCulture) : "";
        if (box.Text != text) box.Text = text;
    }

    private void SetIkStatus(string message)
    {
        if (IkStatusText != null) IkStatusText.Text = message;
    }

    /// <summary>Resets the free pole handle when the IK chain end changes (for example when selecting the other
    /// leg or arm).</summary>
    private void SyncIkPoleForActive()
    {
        ResolveIkTarget(out int ikEnd, out _);
        if (ikEnd == _ikPoleEndForWorld) return;
        _ikPoleEndForWorld = ikEnd;
        _ikPoleWorldSet = false;
        _session.IkPoleWorld = null;
    }

    /// <summary>Returns the IK end effector and the knee/elbow joint for the active bone. On a humanoid rig,
    /// selecting a leg or arm bone (or one of its FBX helper nodes) maps to the foot or hand, so IK never uses a
    /// knee or elbow as end effector.</summary>
    private void ResolveIkTarget(out int endNode, out int midNode)
    {
        endNode = _activeBone;
        midNode = -1;
        if (_activeBone < 0 || _previewScene == null) return;
        // An enabled IK limb owns all of its bones: the IK handle always targets the limb end.
        if (TryGetActiveIkLimbEndForBone(_activeBone, out int activeLimbEnd))
        {
            endNode = activeLimbEnd;
            FillIkMidFallback(ref endNode, ref midNode);
            return;
        }
        if (_humanoid.Count == 0) { FillIkMidFallback(ref endNode, ref midNode); return; }
        string name = _activeBone < _previewScene.Nodes.Count ? _previewScene.Nodes[_activeBone].Name ?? "" : "";
        int suffix = name.IndexOf("_$AssimpFbx$", StringComparison.OrdinalIgnoreCase);
        if (suffix > 0) name = name[..suffix];
        HumanBoneId? id = null;
        foreach (var pair in _humanoid)
        {
            if (pair.Value < 0 || pair.Value >= _previewScene.Nodes.Count) continue;
            if (string.Equals(_previewScene.Nodes[pair.Value].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                id = pair.Key;
                break;
            }
        }
        if (id == null) { FillIkMidFallback(ref endNode, ref midNode); return; }
        int Get(HumanBoneId bone) => _humanoid.TryGetValue(bone, out int found) ? found : -1;
        switch (id.Value)
        {
            case HumanBoneId.LeftUpperLeg:
            case HumanBoneId.LeftLowerLeg:
            case HumanBoneId.LeftFoot:
            case HumanBoneId.LeftToes:
            {
                int e = Get(HumanBoneId.LeftFoot), m = Get(HumanBoneId.LeftLowerLeg);
                if (e >= 0) { endNode = e; midNode = m; }
                break;
            }
            case HumanBoneId.RightUpperLeg:
            case HumanBoneId.RightLowerLeg:
            case HumanBoneId.RightFoot:
            case HumanBoneId.RightToes:
            {
                int e = Get(HumanBoneId.RightFoot), m = Get(HumanBoneId.RightLowerLeg);
                if (e >= 0) { endNode = e; midNode = m; }
                break;
            }
            case HumanBoneId.LeftUpperArm:
            case HumanBoneId.LeftLowerArm:
            case HumanBoneId.LeftHand:
            {
                int e = Get(HumanBoneId.LeftHand), m = Get(HumanBoneId.LeftLowerArm);
                if (e >= 0) { endNode = e; midNode = m; }
                break;
            }
            case HumanBoneId.RightUpperArm:
            case HumanBoneId.RightLowerArm:
            case HumanBoneId.RightHand:
            {
                int e = Get(HumanBoneId.RightHand), m = Get(HumanBoneId.RightLowerArm);
                if (e >= 0) { endNode = e; midNode = m; }
                break;
            }
        }
        FillIkMidFallback(ref endNode, ref midNode);
    }

    private void FillIkMidFallback(ref int endNode, ref int midNode)
    {
        if (midNode >= 0 || endNode < 0) return;
        var chain = _session.IkChainNodes(endNode);
        if (chain.Count > 0) midNode = chain[0];
    }

    private void OnPoseToolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPoseTool) return;
        _gizmoMode = Math.Clamp(PoseToolCombo.SelectedIndex, 0, 2);
        if (_gizmoMode != 1) _ikTargetSelected = false;
        UpdatePreviewHandles();
    }

    /// <summary>Selects the bone handle tool (0 rotate, 1 move, 2 scale), like Unity's E, W and R keys.</summary>
    private void SetGizmoMode(int mode)
    {
        _gizmoMode = Math.Clamp(mode, 0, 2);
        if (_gizmoMode != 1) _ikTargetSelected = false;
        _updatingPoseTool = true;
        try { PoseToolCombo.SelectedIndex = _gizmoMode; }
        finally { _updatingPoseTool = false; }
        UpdatePreviewHandles();
    }

    private bool OnPreviewPoseStart(float x, float y)
    {
        _poseDragStarted = false;
        _pendingEmptyClick = false;
        var renderer = _preview?.Renderer;
        if (renderer == null) return false;
        if (_activeBone >= 0 && IkPanel.Visibility == Visibility.Visible)
        {
            ResolveIkTarget(out int handleEnd, out int handleMid);
            // Bones without a real IK handle keep their FK handles: the IK target must not be picked on top.
            if (IkHandleAvailable(handleEnd, handleMid))
            {
            if (renderer.TryPickIkTarget(x, y, 16f))
            {
                // Start the drag first. Selecting the bone rebuilds Properties and could consume the press,
                // so the bone rows are selected when the drag ends (see OnPreviewPoseEnd).
                if (_gizmoMode != 1) SetGizmoMode(1);
                ResolveIkTarget(out int pickedEnd, out _);
                _ikTargetSelected = true;
                _ikTargetDragSelectEnd = pickedEnd;
                _ikTargetToggleOnEnd = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                UpdatePreviewHandles();
                if (BeginIkTargetDrag(x, y, pickedEnd))
                {
                    renderer.SetIkTargetHover(true);
                    renderer.SetIkPoleHover(false);
                    renderer.SetBoneGizmoHover(-1);
                    return true;
                }
                _ikTargetSelected = false;
                _ikTargetDragSelectEnd = -1;
                UpdatePreviewHandles();
            }
            if (renderer.TryPickIkPole(x, y) && BeginIkPoleDrag(x, y))
            {
                if (_ikTargetSelected)
                {
                    _ikTargetSelected = false;
                    UpdatePreviewHandles();
                }
                renderer.SetIkPoleHover(true);
                renderer.SetIkTargetHover(false);
                return true;
            }
            if (renderer.TryPickIkSplineHandle(x, y, out int splineHandle) && BeginIkSplineDrag(x, y, splineHandle))
            {
                _ikSplineHoverIndex = splineHandle;
                renderer.SetIkPoleHover(false);
                renderer.SetIkTargetHover(false);
                UpdatePreviewHandles();
                return true;
            }
            }
        }
        if (_activeBone >= 0 && IkGizmoActive() && renderer.TryPickIkGizmoRing(x, y, out int ringAxis))
        {
            if (BeginGizmoDrag(ringAxis, x, y, true))
            {
                renderer.SetBoneGizmoHover(ringAxis);
                return true;
            }
        }
        if (_activeBone >= 0 && renderer.TryPickBoneGizmo(x, y, out int axis))
        {
            if (TryGetActiveIkLimbEndForBone(_activeBone, out int activeIkEnd))
            {
                // IK drives this limb: its handle is the IK target, never a FK rotate or scale of the bone.
                if (IkPanel.Visibility == Visibility.Visible)
                {
                    if (!_ikTargetSelected) SelectIkTargetHandle();
                    if (renderer.TryPickBoneGizmo(x, y, out axis) && BeginGizmoDrag(axis, x, y))
                    {
                        renderer.SetBoneGizmoHover(axis);
                        return true;
                    }
                }
                if (BeginActiveIkLimbDrag(activeIkEnd, x, y)) return true;
            }
            else if (BeginGizmoDrag(axis, x, y))
            {
                renderer.SetBoneGizmoHover(axis);
                return true;
            }
        }
        if (_activeBone >= 0 && MotionPathToggle.IsChecked == true && BeginMotionPathKeyDrag(x, y)) return true;
        int node = renderer.PickPoseHandle(x, y);
        if (node < 0)
        {
            // Idea 6: clicking the mesh selects the bone with the most skin weight on the nearest vertex.
            int meshBone = renderer.PickMeshBone(x, y);
            if (meshBone >= 0 && _showBones && !(_ikHideDrivenBones && _session.IsIkDrivenBone(meshBone, _session.CurrentFrame))) SelectPreviewBone(meshBone);
            else _pendingEmptyClick = true;
            return false;
        }
        SelectPreviewBone(node);
        if (TryGetActiveIkLimbEndForBone(node, out int pickedIkEnd))
            return BeginActiveIkLimbDrag(pickedIkEnd, x, y);
        return BeginDirectPoseDrag(node, x, y);
    }

    /// <summary>Starts moving the IK target of an active limb from any of its bones, so grabbing the limb
    /// never rotates, moves or scales it as FK while IK drives it.</summary>
    private bool BeginActiveIkLimbDrag(int ikEnd, float x, float y)
    {
        var renderer = _preview?.Renderer;
        if (IkPanel.Visibility == Visibility.Visible && !_ikTargetSelected) SelectIkTargetHandle();
        if (!BeginIkTargetDrag(x, y, ikEnd)) return false;
        renderer?.SetIkTargetHover(IkPanel.Visibility == Visibility.Visible);
        renderer?.SetIkPoleHover(false);
        renderer?.SetBoneGizmoHover(-1);
        return true;
    }

    /// <summary>Idea 9: starts dragging a motion path key point of the active bone in the preview.</summary>
    private bool BeginMotionPathKeyDrag(float x, float y)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0) return false;
        if (!_session.TryGetMotionPathKeys(_activeBone, out var keys)) return false;
        foreach (var key in keys)
        {
            if (!renderer.TryProjectToScreen(key.World, out float sx, out float sy)) continue;
            if (MathF.Abs(sx - x) > 10f || MathF.Abs(sy - y) > 10f) continue;
            if (!renderer.TryRayPlane(x, y, key.World, renderer.Camera.Forward, out var world)) return false;
            _motionKeyDragBone = _activeBone;
            _motionKeyDragFrame = key.Frame;
            _motionKeyDragPlanePoint = key.World;
            _motionKeyLastWorld = world;
            _session.BeginEditGroup();
            return true;
        }
        return false;
    }

    private bool BeginDirectPoseDrag(int node, float x, float y)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || node < 0) return false;
        if (!renderer.TryGetNodeWorldPosition(node, out var pos)) return false;
        _directDragBone = node;
        _directDragActive = false;
        _directLastPixel = new Point(x, y);
        _directStartPixel = new Point(x, y);
        _directDragPlanePoint = pos;
        _directLastWorld = renderer.TryRayPlane(x, y, pos, renderer.Camera.Forward, out var startWorld) ? startWorld : pos;
        _directStartWorld = _directLastWorld;
        _directAppliedDelta = Vector3.Zero;
        _directAppliedScale = 1f;
        _session.BeginEditGroup();
        return true;
    }

    private bool BeginIkTargetDrag(float x, float y, int endNode = -1)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0) return false;
        if (endNode < 0) ResolveIkTarget(out endNode, out _);
        if (endNode < 0) return false;
        // Only a real IK limb (feet, hands, or any bone with Rig IK on) owns a draggable target.
        bool hasDragLimb = _session.TryGetIkLimb(endNode, out var dragLimb) && dragLimb.Enabled;
        if (!hasDragLimb && _humanoid.Count > 0 && !IkEndIsHumanoidLimb(endNode)) return false;
        Vector3 target = IkTargetWorldFor(endNode);
        if (!renderer.TryRayPlane(x, y, target, renderer.Camera.Forward, out var world)) return false;
        _ikTargetDrag = true;
        _ikTargetDragEnd = endNode;
        _ikTargetDragPlanePoint = target;
        // Grab offset: the drag starts exactly where the cursor hit, so the handle never jumps.
        _ikTargetGrabOffset = world - target;
        _ikTargetLastWorld = target;
        _ikTargetDragValue = target;
        _ikDragCursorValid = false;
        _ikTargetDragMoved = false;
        _ikMultiStartTargets.Clear();
        _ikMultiStartTargets[endNode] = target;
        bool shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        int extraCount = 0;
        foreach (int selected in _ikMultiSelection)
        {
            if (selected == endNode) continue;
            if (!_session.TryGetIkLimb(selected, out var selectedSetup) || !selectedSetup.Enabled) continue;
            _ikMultiStartTargets[selected] = selectedSetup.Target;
            extraCount++;
        }
        _ikTargetMultiDrag = extraCount > 0;
        _ikLegacyShiftAll = shiftHeld && extraCount == 0;
        _ikMultiRotateMode = shiftHeld && extraCount > 0;
        _ikMultiAccumAngle = 0f;
        if (_ikTargetMultiDrag)
        {
            Vector3 sum = Vector3.Zero;
            foreach (var pair in _ikMultiStartTargets) sum += pair.Value;
            _ikMultiPivot = sum / _ikMultiStartTargets.Count;
            if (_ikMultiRotateMode && renderer != null)
            {
                _ikMultiRotateAxis = Vector3.Normalize(renderer.Camera.Forward);
                Vector3 right = renderer.Camera.Right - _ikMultiRotateAxis * Vector3.Dot(renderer.Camera.Right, _ikMultiRotateAxis);
                if (right.LengthSquared() < 1e-8f)
                    right = Vector3.Cross(_ikMultiRotateAxis, Vector3.UnitY);
                if (right.LengthSquared() < 1e-8f) right = Vector3.UnitX;
                _ikMultiRotateU = Vector3.Normalize(right);
                _ikMultiRotateV = Vector3.Cross(_ikMultiRotateAxis, _ikMultiRotateU);
                _ikMultiPrevAngle = IkMultiPointerAngle(renderer, x, y);
            }
        }
        _ikTargetMultiLastWorld = target;
        _session.BeginEditGroup();
        return true;
    }

    private float IkMultiPointerAngle(Renderer renderer, float x, float y)
    {
        if (!renderer.TryRayPlane(x, y, _ikMultiPivot, _ikMultiRotateAxis, out var hit)) return _ikMultiPrevAngle;
        Vector3 rel = hit - _ikMultiPivot;
        return MathF.Atan2(Vector3.Dot(rel, _ikMultiRotateV), Vector3.Dot(rel, _ikMultiRotateU));
    }

    /// <summary>Point under the cursor on the preview mesh, or on the limb ground plane / world floor when the
    /// ray does not hit a mesh. Used by Alt+drag to snap an IK target to a surface.</summary>
    private bool TryGetIkSurfacePoint(Renderer renderer, float x, float y, int ikEnd, out Vector3 point)
    {
        if (renderer.PickMesh(x, y, out _, out var meshHit))
        {
            point = meshHit;
            return true;
        }
        float groundY = 0f;
        if (_session.TryGetIkLimb(ikEnd, out var setup) && setup.HasGroundPlane) groundY = setup.GroundY;
        else
        {
            var contact = _session.GetIkGroundContact(ikEnd);
            if (contact.HasGround) groundY = contact.GroundY;
        }
        if (renderer.TryRayPlane(x, y, new Vector3(0f, groundY, 0f), Vector3.UnitY, out var floorHit))
        {
            point = floorHit;
            return true;
        }
        point = default;
        return false;
    }

    private bool BeginIkSplineDrag(float x, float y, int handleIndex)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0 || handleIndex < 1 || handleIndex > 2) return false;
        if (!TryGetActiveLimb(out int ikEnd, out var setup) || !setup.UseSpline || setup.SplinePoints.Length != 4) return false;
        Vector3 point = setup.SplinePoints[handleIndex];
        if (!renderer.TryRayPlane(x, y, point, renderer.Camera.Forward, out var world)) return false;
        _ikSplineDrag = true;
        _ikSplineDragIndex = handleIndex;
        _ikSplineDragEnd = ikEnd;
        _ikSplineDragPlanePoint = point;
        _ikSplineDragLastWorld = world;
        _session.BeginEditGroup();
        return true;
    }

    /// <summary>Starts dragging the green pole handle (knee or elbow direction) for the active IK chain.
    /// The handle orbits around the limb bone axis, which rotates the bend plane without jumps.</summary>
    private bool BeginIkPoleDrag(float x, float y)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0) return false;
        ResolveIkTarget(out int ikEnd, out int mid);
        if (mid < 0) return false;
        Vector3 pole = CurrentIkPoleWorld();
        _ikPoleOrbitValid = false;
        if (_session.TryGetWorkingWorldPosition(mid, out var center))
        {
            Vector3 axis = IkChainAxis(ikEnd, mid);
            Vector3 rel = pole - center;
            Vector3 perp = rel - axis * Vector3.Dot(rel, axis);
            float radius = perp.Length();
            if (radius > 1e-4f)
            {
                _ikPoleOrbitValid = true;
                _ikPoleOrbitUpper = center;
                _ikPoleOrbitAxis = axis;
                _ikPoleOrbitRadius = radius;
                _ikPoleOrbitAxial = Vector3.Dot(rel, axis);
                _ikPoleOrbitRef = Vector3.Normalize(perp);
                Vector3 tangent = Vector3.Cross(axis, _ikPoleOrbitRef);
                if (tangent.LengthSquared() < 1e-8f) tangent = Vector3.Cross(axis, Vector3.UnitY);
                if (tangent.LengthSquared() < 1e-8f) tangent = Vector3.Cross(axis, Vector3.UnitZ);
                _ikPoleOrbitTangent = Vector3.Normalize(tangent);
                _ikPoleLastAngle = 0f;
            }
        }
        if (!_ikPoleOrbitValid)
        {
            if (!renderer.TryRayPlane(x, y, pole, renderer.Camera.Forward, out var world)) return false;
            _ikPoleDragPlanePoint = pole;
            _ikPoleLastWorld = world;
        }
        _ikPoleDrag = true;
        _ikPoleWorld = pole;
        _ikPoleWorldSet = true;
        _ikPoleEndForWorld = _activeBone;
        _session.IkPoleWorld = pole;
        if (_session.TryGetIkLimb(ikEnd, out var draggedPoleLimb)) draggedPoleLimb.UsePoleNumeric = false;
        if (_session.IkPoleNode >= 0)
        {
            _session.IkPoleNode = -1;
            _updatingIk = true;
            try { IkPoleCombo.SelectedIndex = 0; }
            finally { _updatingIk = false; }
        }
        _session.BeginEditGroup();
        return true;
    }

    private bool BeginGizmoDrag(int axis, float x, float y, bool ring = false)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0) return false;
        if (!renderer.TryGetBoneGizmoAxis(_activeBone, axis, out var origin, out var axisWorld, out float length)) return false;
        _gizmoDragAxis = axis;
        _gizmoDragBone = _activeBone;
        _gizmoDragIkTarget = IkGizmoActive();
        _gizmoRingDrag = ring && _gizmoDragIkTarget && _gizmoMode == 1;
        if (_gizmoRingDrag)
        {
            _gizmoRingAxis = Vector3.Normalize(axisWorld);
            Vector3 ringRight = MathF.Abs(_gizmoRingAxis.Y) < 0.9f
                ? Vector3.Normalize(Vector3.Cross(_gizmoRingAxis, Vector3.UnitY))
                : Vector3.Normalize(Vector3.Cross(_gizmoRingAxis, Vector3.UnitX));
            _gizmoRingU = ringRight;
            _gizmoRingV = Vector3.Cross(_gizmoRingAxis, _gizmoRingU);
            _gizmoRingRadius = length * 0.8f;
            _gizmoRingAccumAngle = 0f;
            _gizmoRingPrevAngle = 0f;
            if (renderer.TryRayPlane(x, y, origin, _gizmoRingAxis, out var ringStart))
            {
                Vector3 relRing = ringStart - origin;
                _gizmoRingPrevAngle = MathF.Atan2(Vector3.Dot(relRing, _gizmoRingV), Vector3.Dot(relRing, _gizmoRingU));
            }
        }
        _gizmoOrigin = origin;
        _gizmoAxisWorld = axisWorld;
        _gizmoPlanePoint = origin;
        _gizmoStartPixel = new Point(x, y);
        _gizmoLastDist = 0f;
        _gizmoLastAngle = 0f;
        _gizmoLastFactor = 1f;
        _session.BeginEditGroup();
        if (!renderer.TryRayPlane(x, y, origin, renderer.Camera.Forward, out var startWorld)) startWorld = origin;
        _gizmoStartWorld = startWorld;
        Vector3 rel = startWorld - origin;
        _gizmoStartPerp = rel - axisWorld * Vector3.Dot(rel, axisWorld);
        _gizmoAxisPx = new Vector2(0, -1);
        if (renderer.TryProjectToScreen(origin, out float ox, out float oy) &&
            renderer.TryProjectToScreen(origin + axisWorld * length, out float tx, out float ty))
        {
            var dir = new Vector2(tx - ox, ty - oy);
            if (dir.LengthSquared() > 1f) _gizmoAxisPx = Vector2.Normalize(dir);
        }
        if (_gizmoDragIkTarget) _ikTargetDragValue = CurrentIkTargetWorld();
        if (_gizmoMode == 0) InitGizmoRotationDrag(renderer, x, y, origin, axisWorld, length);
        return true;
    }

    /// <summary>Prepares the rotation ring drag. When the ring faces the camera the angle follows the pointer
    /// angle around the projected center (steady, linear speed). When the ring is seen edge-on it uses a linear
    /// tangent drag, so oblique rings no longer spin fast or jump.</summary>
    private void InitGizmoRotationDrag(Renderer renderer, float x, float y, Vector3 origin, Vector3 axisWorld, float length)
    {
        _gizmoRotateUseScreen = false;
        _gizmoRotateRawAngle = 0f;
        _gizmoLastAngle = 0f;
        _gizmoRotateOriginPx = default;
        _gizmoRotatePrevPx = default;
        _gizmoRotateTangentPx = new Vector2(1f, 0f);
        _gizmoRotateAnglePerPx = 1f / 140f;
        _gizmoRotateSign = 1f;
        _gizmoRotateRadiusPx = 0f;
        if (!renderer.TryProjectToScreen(origin, out float ox, out float oy)) return;
        _gizmoRotateOriginPx = new Vector2(ox, oy);
        float ring = length * 0.8f;
        Vector3 u = MathF.Abs(axisWorld.Y) < 0.9f
            ? Vector3.Normalize(Vector3.Cross(axisWorld, Vector3.UnitY))
            : Vector3.Normalize(Vector3.Cross(axisWorld, Vector3.UnitX));
        Vector3 v = Vector3.Normalize(Vector3.Cross(axisWorld, u));
        float radiusPx = 0f;
        if (renderer.TryProjectToScreen(origin + u * ring, out float ux, out float uy))
            radiusPx = MathF.Max(radiusPx, MathF.Sqrt((ux - ox) * (ux - ox) + (uy - oy) * (uy - oy)));
        if (renderer.TryProjectToScreen(origin + v * ring, out float vx, out float vy))
            radiusPx = MathF.Max(radiusPx, MathF.Sqrt((vx - ox) * (vx - ox) + (vy - oy) * (vy - oy)));
        _gizmoRotateRadiusPx = radiusPx;
        Vector3 forward = Vector3.Normalize(renderer.Camera.Forward);
        float facing = Vector3.Dot(forward, axisWorld);
        var pointer = new Vector2(x - ox, y - oy);
        if (MathF.Abs(facing) > 0.3f && radiusPx > 16f && pointer.Length() > radiusPx * 0.15f)
        {
            _gizmoRotateUseScreen = true;
            _gizmoRotatePrevPx = pointer;
            _gizmoRotateSign = facing > 0f ? 1f : -1f;
            return;
        }
        // Edge-on ring: linear drag along the screen direction of the ring tangent at the click point.
        Vector3 rel = _gizmoStartWorld - origin;
        Vector3 perp = rel - axisWorld * Vector3.Dot(rel, axisWorld);
        if (perp.LengthSquared() < 1e-10f) perp = u;
        Vector3 tangent = Vector3.Normalize(Vector3.Cross(axisWorld, Vector3.Normalize(perp)));
        if (renderer.TryProjectToScreen(origin + tangent * ring, out float tx, out float ty))
        {
            var dir = new Vector2(tx - ox, ty - oy);
            if (dir.LengthSquared() > 1f) _gizmoRotateTangentPx = Vector2.Normalize(dir);
        }
        _gizmoRotateAnglePerPx = 1f / MathF.Max(radiusPx, 120f);
    }

    private float NextGizmoRotationStep(float x, float y)
    {
        if (_gizmoRotateUseScreen)
        {
            var cur = new Vector2(x - _gizmoRotateOriginPx.X, y - _gizmoRotateOriginPx.Y);
            float deadZone = _gizmoRotateRadiusPx * 0.15f;
            if (cur.LengthSquared() < deadZone * deadZone) return 0f;
            float a0 = MathF.Atan2(_gizmoRotatePrevPx.Y, _gizmoRotatePrevPx.X);
            float a1 = MathF.Atan2(cur.Y, cur.X);
            float d = a1 - a0;
            if (d > MathF.PI) d -= MathF.PI * 2f;
            else if (d < -MathF.PI) d += MathF.PI * 2f;
            _gizmoRotatePrevPx = cur;
            d *= _gizmoRotateSign;
            return Math.Clamp(d, -0.35f, 0.35f);
        }
        float dx = x - (float)_gizmoStartPixel.X;
        float dy = y - (float)_gizmoStartPixel.Y;
        _gizmoRotateRawAngle = (dx * _gizmoRotateTangentPx.X + dy * _gizmoRotateTangentPx.Y) * _gizmoRotateAnglePerPx;
        return 0f;
    }

    private void ApplyIkTargetWorld(int ikEnd, Vector3 value)
    {
        if (ikEnd < 0) return;
        bool targetClamped = _session.TryClampIkTarget(ikEnd, value, out var clamped);
        if (targetClamped) value = clamped;
        _ikTargetDragValue = value;
        SetIkTargetBoxes(value);
        if (_session.IkPinning) _session.SetIkPin(ikEnd, value);
        if (_ikTargetMultiDrag && !_ikMultiRotateMode)
        {
            // Multi selection: move the selected IK targets by the same delta (the pivot moves with them).
            Vector3 multiDelta = value - _ikTargetMultiLastWorld;
            if (multiDelta.LengthSquared() > 1e-12f)
            {
                foreach (int other in _ikMultiSelection)
                {
                    if (other == ikEnd) continue;
                    if (!_session.TryGetIkLimb(other, out var otherSetup) || !otherSetup.Enabled) continue;
                    Vector3 nextOther = otherSetup.Target + multiDelta;
                    if (_session.TryClampIkTarget(other, nextOther, out var otherClamped)) nextOther = otherClamped;
                    _session.SetIkLimbTarget(other, nextOther);
                }
                _ikTargetMultiLastWorld = value;
                _ikTargetDragMoved = true;
            }
        }
        else if (_ikLegacyShiftAll)
        {
            // No multi selection: Shift drag keeps moving every other enabled IK limb by the same delta.
            Vector3 multiDelta = value - _ikTargetMultiLastWorld;
            if (multiDelta.LengthSquared() > 1e-12f)
            {
                var others = new List<int>();
                foreach (var pair in _session.IkLimbs)
                    if (pair.Key != ikEnd && pair.Value.Enabled) others.Add(pair.Key);
                foreach (int other in others)
                {
                    if (!_session.TryGetIkLimb(other, out var otherSetup)) continue;
                    Vector3 nextOther = otherSetup.Target + multiDelta;
                    if (_session.TryClampIkTarget(other, nextOther, out var otherClamped)) nextOther = otherClamped;
                    _session.SetIkLimbTarget(other, nextOther);
                }
                _ikTargetMultiLastWorld = value;
                _ikTargetDragMoved = true;
            }
        }
        if (_session.TryGetIkLimb(ikEnd, out var limb))
        {
            _session.SetIkLimbTarget(ikEnd, value);
            if (limb.HasPole) _session.IkPoleWorld = limb.Pole;
            _session.IkBlend = _session.EvaluateIkLimbBlend(limb, _session.CurrentFrame);
        }
        bool solved = _session.SolveIk(ikEnd, value);
        if (solved && !targetClamped && _ikDragCursorValid && _preview?.Renderer is { } refineRenderer)
        {
            // Handle follows the cursor in screen space: correct the small perspective and reach error so the
            // visible handle stays under the pointer while dragging. Only do it when the limb really reaches
            // the target: a limb held back by a joint limit or by a short chain must leave the handle on the
            // target, never chase the cursor (that made the spine handle run away to the sky).
            float refineTolerance = _session.IkTargetRefineTolerance(ikEnd);
            for (int pass = 0; pass < 2; pass++)
            {
                if (!_session.TryGetWorkingWorldPosition(ikEnd, out var endPos) ||
                    !refineRenderer.TryProjectToScreen(endPos, out float px, out float py)) break;
                if (Vector3.Distance(endPos, value) > refineTolerance) break;
                float dx = _ikDragCursorX - px, dy = _ikDragCursorY - py;
                if (dx * dx + dy * dy < 0.6f) break;
                float pixelsPerUnit = 0f;
                if (refineRenderer.TryProjectToScreen(endPos + refineRenderer.Camera.Right * 0.1f, out float sx, out float sy))
                    pixelsPerUnit = MathF.Sqrt((sx - px) * (sx - px) + (sy - py) * (sy - py)) / 0.1f;
                if (pixelsPerUnit < 1f) break;
                Vector3 oldValue = value;
                Vector3 refined = value + refineRenderer.Camera.Right * (dx / pixelsPerUnit)
                    - refineRenderer.Camera.Up * (dy / pixelsPerUnit);
                // A refinement that needs a clamp is out of reach: keep the handle where it is.
                if (_session.TryClampIkTarget(ikEnd, refined, out _)) break;
                if (Vector3.DistanceSquared(refined, value) < 1e-12f) break;
                value = refined;
                _ikTargetDragValue = value;
                _session.SetIkLimbTarget(ikEnd, value);
                bool reached = _session.SolveIk(ikEnd, value) &&
                    _session.TryGetWorkingWorldPosition(ikEnd, out endPos) &&
                    Vector3.Distance(endPos, value) <= refineTolerance;
                if (!reached)
                {
                    // The refined target is out of reach: keep the handle on the previous target.
                    value = oldValue;
                    _ikTargetDragValue = value;
                    _session.SetIkLimbTarget(ikEnd, value);
                    _session.SolveIk(ikEnd, value);
                    break;
                }
            }
            SetIkTargetBoxes(value);
        }
        if (solved) RefreshPoseFast();
        UpdatePreviewHandles();
    }

    private float _ikDragCursorX;
    private float _ikDragCursorY;

    private void OnPreviewPoseDrag(float x, float y, float totalDx, float totalDy)
    {
        if (_preview?.Renderer == null) return;
        var renderer = _preview.Renderer;
        if (!_poseDragStarted)
        {
            // Dead zone: a click with tiny mouse jitter must not move or rotate a bone, handle or gizmo.
            if (MathF.Abs(totalDx) + MathF.Abs(totalDy) <= 3f) return;
            _poseDragStarted = true;
            if (_directDragBone >= 0)
            {
                _directDragActive = true;
                _directLastPixel = new Point(x, y);
                _directStartPixel = new Point(x, y);
                if (renderer.TryRayPlane(x, y, _directDragPlanePoint, renderer.Camera.Forward, out var startNow))
                {
                    _directStartWorld = startNow;
                    _directLastWorld = startNow;
                }
            }
        }
        if (_motionKeyDragBone >= 0)
        {
            if (!renderer.TryRayPlane(x, y, _motionKeyDragPlanePoint, renderer.Camera.Forward, out var pathWorld)) return;
            Vector3 pathDelta = pathWorld - _motionKeyLastWorld;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                Vector3 next = _motionKeyDragPlanePoint + pathDelta;
                next = new Vector3(MathF.Round(next.X / 0.1f) * 0.1f, MathF.Round(next.Y / 0.1f) * 0.1f, MathF.Round(next.Z / 0.1f) * 0.1f);
                pathDelta = next - _motionKeyDragPlanePoint;
            }
            if (pathDelta.LengthSquared() < 1e-14f) return;
            _motionKeyDragPlanePoint += pathDelta;
            _motionKeyLastWorld = pathWorld;
            if (_session.SetPositionKeyWorld(_motionKeyDragBone, _motionKeyDragFrame, _motionKeyDragPlanePoint, true))
            {
                _poseDragChanged = true;
                _session.SetCurrentFrame(_session.CurrentFrame);
                RefreshPoseFast();
                UpdateMotionPath();
                UpdatePreviewHandles();
            }
            return;
        }
        if (_ikSplineDrag)
        {
            int ikEnd = _ikSplineDragEnd;
            if (ikEnd < 0) return;
            if (!renderer.TryRayPlane(x, y, _ikSplineDragPlanePoint, renderer.Camera.Forward, out var splineHit)) return;
            Vector3 splineDelta = splineHit - _ikSplineDragLastWorld;
            if (splineDelta.LengthSquared() < 1e-14f) return;
            _ikSplineDragLastWorld = splineHit;
            if (_session.TryGetIkLimb(ikEnd, out var splineSetup) && splineSetup.UseSpline && splineSetup.SplinePoints.Length == 4)
            {
                Vector3 nextPoint = splineSetup.SplinePoints[_ikSplineDragIndex] + splineDelta;
                splineSetup.SplinePoints[_ikSplineDragIndex] = nextPoint;
                if (_ikSplineDragIndex == 3) splineSetup.Target = nextPoint;
                _session.SolveIk(ikEnd, splineSetup.SplinePoints[3]);
                _ikSplineDragPlanePoint += splineDelta;
                _poseDragChanged = true;
                RefreshPoseFast();
                UpdatePreviewHandles();
            }
            return;
        }
        if (_ikTargetDrag)
        {
            int ikEnd = _ikTargetDragEnd;
            if (ikEnd < 0) ResolveIkTarget(out ikEnd, out _);
            if (ikEnd < 0) return;
            if (_ikMultiRotateMode)
            {
                // Shift drag with a multi selection: rotate every selected target around the pivot.
                float angle = IkMultiPointerAngle(renderer, x, y);
                float d = angle - _ikMultiPrevAngle;
                if (d > MathF.PI) d -= MathF.PI * 2f;
                else if (d < -MathF.PI) d += MathF.PI * 2f;
                _ikMultiPrevAngle = angle;
                if (MathF.Abs(d) < 1e-6f) return;
                _ikMultiAccumAngle += d;
                float useAngle = _ikMultiAccumAngle;
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    useAngle = MathF.Round(useAngle / (MathF.PI / 12f)) * (MathF.PI / 12f);
                Quaternion rot = Quaternion.CreateFromAxisAngle(_ikMultiRotateAxis, useAngle);
                Vector3 activeNew = _ikTargetDragValue;
                foreach (var pair in _ikMultiStartTargets)
                {
                    Vector3 offset = pair.Value - _ikMultiPivot;
                    Vector3 next = _ikMultiPivot + Vector3.Transform(offset, rot);
                    if (_session.TryClampIkTarget(pair.Key, next, out var clampedNext)) next = clampedNext;
                    if (pair.Key == ikEnd) activeNew = next;
                    else _session.SetIkLimbTarget(pair.Key, next);
                }
                _ikTargetDragValue = activeNew;
                _ikTargetMultiLastWorld = activeNew;
                _ikTargetDragMoved = true;
                _ikDragCursorValid = false;
                ApplyIkTargetWorld(ikEnd, activeNew);
                return;
            }
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && TryGetIkSurfacePoint(renderer, x, y, ikEnd, out var surfacePoint))
            {
                // Alt drag: snap the target to the preview mesh under the cursor, or to the ground plane.
                if (Vector3.DistanceSquared(surfacePoint, _ikTargetDragValue) < 1e-12f) return;
                _ikTargetDragValue = surfacePoint;
                _ikTargetLastWorld = surfacePoint;
                _ikDragCursorValid = false;
                _ikTargetDragMoved = true;
                ApplyIkTargetWorld(ikEnd, surfacePoint);
                return;
            }
            if (!renderer.TryRayPlane(x, y, _ikTargetDragPlanePoint, renderer.Camera.Forward, out var hitWorld)) return;
            Vector3 targetWorld = hitWorld - _ikTargetGrabOffset;
            Vector3 targetDelta = targetWorld - _ikTargetLastWorld;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                // Ctrl: 10 cm grid; Ctrl+Shift: fine 1 cm grid.
                float snapStep = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.01f : 0.1f;
                Vector3 next = _ikTargetDragValue + targetDelta;
                next = new Vector3(MathF.Round(next.X / snapStep) * snapStep, MathF.Round(next.Y / snapStep) * snapStep, MathF.Round(next.Z / snapStep) * snapStep);
                targetDelta = next - _ikTargetDragValue;
            }
            if (targetDelta.LengthSquared() < 1e-14f) return;
            _ikTargetDragValue += targetDelta;
            _ikTargetLastWorld = targetWorld;
            _ikDragCursorX = x;
            _ikDragCursorY = y;
            _ikDragCursorValid = true;
            _ikTargetDragMoved = true;
            ApplyIkTargetWorld(ikEnd, _ikTargetDragValue);
            return;
        }
        if (_ikPoleDrag)
        {
            ResolveIkTarget(out int ikEnd, out _);
            if (ikEnd < 0) return;
            if (_ikPoleOrbitValid)
            {
                // Orbit the pole around the limb axis with the pointer angle, snapping with Ctrl.
                if (!renderer.TryRayPlane(x, y, _ikPoleOrbitUpper, _ikPoleOrbitAxis, out var orbitHit)) return;
                Vector3 rel = orbitHit - _ikPoleOrbitUpper;
                Vector3 perp = rel - _ikPoleOrbitAxis * Vector3.Dot(rel, _ikPoleOrbitAxis);
                if (perp.LengthSquared() < 1e-10f) return;
                float angle = MathF.Atan2(Vector3.Dot(perp, _ikPoleOrbitTangent), Vector3.Dot(perp, _ikPoleOrbitRef));
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    float snap = MathF.PI / 12f;
                    angle = MathF.Round(angle / snap) * snap;
                }
                if (MathF.Abs(angle - _ikPoleLastAngle) < 1e-5f) return;
                _ikPoleLastAngle = angle;
                Vector3 radial = (_ikPoleOrbitRef * MathF.Cos(angle) + _ikPoleOrbitTangent * MathF.Sin(angle)) * _ikPoleOrbitRadius;
                _ikPoleWorld = _ikPoleOrbitUpper + _ikPoleOrbitAxis * _ikPoleOrbitAxial + radial;
                _ikPoleWorldSet = true;
                Vector3 orbitUse = _ikPoleWorld;
                if (_session.TryClampIkPole(ikEnd, orbitUse, out var orbitClamped)) orbitUse = orbitClamped;
                _session.IkPoleWorld = orbitUse;
                _session.SetIkLimbPole(ikEnd, orbitUse);
                if (_session.TryGetIkLimb(ikEnd, out var orbitLimbTarget) && !orbitLimbTarget.HasPole)
                {
                    orbitLimbTarget.HasPole = true;
                    orbitLimbTarget.Pole = orbitUse;
                }
                Vector3 orbitTarget = _session.TryGetIkLimb(ikEnd, out var orbitLimbTarget2) ? orbitLimbTarget2.Target : CurrentIkTargetWorld();
                if (_session.SolveIk(ikEnd, orbitTarget)) RefreshPoseFast();
                UpdatePreviewHandles();
                return;
            }
            if (!renderer.TryRayPlane(x, y, _ikPoleDragPlanePoint, renderer.Camera.Forward, out var poleWorld)) return;
            Vector3 poleDelta = poleWorld - _ikPoleLastWorld;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                Vector3 next = _ikPoleWorld + poleDelta;
                next = new Vector3(MathF.Round(next.X / 0.1f) * 0.1f, MathF.Round(next.Y / 0.1f) * 0.1f, MathF.Round(next.Z / 0.1f) * 0.1f);
                poleDelta = next - _ikPoleWorld;
            }
            if (poleDelta.LengthSquared() < 1e-14f) return;
            _ikPoleWorld += poleDelta;
            _ikPoleLastWorld = poleWorld;
            _ikPoleWorldSet = true;
            Vector3 poleUse = _ikPoleWorld;
            if (_session.TryClampIkPole(ikEnd, poleUse, out var poleClamped)) poleUse = poleClamped;
            _session.IkPoleWorld = poleUse;
            _session.SetIkLimbPole(ikEnd, poleUse);
            if (_session.TryGetIkLimb(ikEnd, out var poleLimbTarget) && !poleLimbTarget.HasPole)
            {
                poleLimbTarget.HasPole = true;
                poleLimbTarget.Pole = poleUse;
            }
            Vector3 poleTarget = _session.TryGetIkLimb(ikEnd, out var poleLimbTarget2) ? poleLimbTarget2.Target : CurrentIkTargetWorld();
            if (_session.SolveIk(ikEnd, poleTarget)) RefreshPoseFast();
            UpdatePreviewHandles();
            return;
        }
        if (_directDragBone >= 0)
        {
            int directNode = _directDragBone;
            if (!_directDragActive) return;
            bool directChanged = false;
            if (_gizmoMode == 0)
            {
                float dxPx = x - (float)_directLastPixel.X;
                float dyPx = y - (float)_directLastPixel.Y;
                float dxAngle = dxPx * 0.01f, dyAngle = dyPx * 0.01f;
                if (MathF.Abs(dxAngle) > 0.0001f)
                {
                    bool rotated = _session.RotateBoneWorldAxis(directNode, renderer.Camera.Up, dxAngle);
                    if (rotated && _poseMirrorLive) _session.MirrorRotateBoneWorldAxis(directNode, renderer.Camera.Up, dxAngle);
                    directChanged |= rotated;
                }
                if (MathF.Abs(dyAngle) > 0.0001f)
                {
                    bool rotated = _session.RotateBoneWorldAxis(directNode, renderer.Camera.Right, dyAngle);
                    if (rotated && _poseMirrorLive) _session.MirrorRotateBoneWorldAxis(directNode, renderer.Camera.Right, dyAngle);
                    directChanged |= rotated;
                }
                _directLastPixel = new Point(x, y);
            }
            else if (_gizmoMode == 1)
            {
                if (!renderer.TryRayPlane(x, y, _directDragPlanePoint, renderer.Camera.Forward, out var world)) return;
                // Snap the total offset from the grab point, not each mouse step.
                Vector3 delta = world - _directStartWorld;
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    delta = new Vector3(MathF.Round(delta.X / 0.1f) * 0.1f, MathF.Round(delta.Y / 0.1f) * 0.1f, MathF.Round(delta.Z / 0.1f) * 0.1f);
                Vector3 stepDelta = delta - _directAppliedDelta;
                if (stepDelta.LengthSquared() < 1e-14f) return;
                directChanged = _session.MoveBoneWorldDelta(directNode, stepDelta);
                if (directChanged) _directAppliedDelta = delta;
            }
            else
            {
                // Scale from the grab point so Ctrl always snaps to clean 10 % steps.
                float scaleDragDy = y - (float)_directStartPixel.Y;
                float factor = MathF.Exp(-scaleDragDy / 150f);
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    const float logStep = 0.09531018f; // ln(1.1)
                    factor = MathF.Exp(MathF.Round(MathF.Log(factor) / logStep) * logStep);
                }
                float ratio = factor / _directAppliedScale;
                if (MathF.Abs(ratio - 1f) < 1e-4f) return;
                directChanged = _session.ScaleBone(directNode, new Vector3(ratio, ratio, ratio));
                if (directChanged) _directAppliedScale = factor;
            }
            if (directChanged) RefreshPoseFast();
            return;
        }
        if (_gizmoDragAxis < 0 || _gizmoDragBone < 0) return;
        int node = _gizmoDragBone;
        int axis = _gizmoDragAxis;
        if (_gizmoDragIkTarget)
        {
            // The IK target only has a move handle. Axis lines project the pointer on a camera plane; trackball
            // rings turn the pointer angle around the axis into distance along that axis.
            float targetDist;
            if (_gizmoRingDrag && renderer.TryRayPlane(x, y, _gizmoOrigin, _gizmoRingAxis, out var ringHit))
            {
                Vector3 relRing = ringHit - _gizmoOrigin;
                float ringAngle = MathF.Atan2(Vector3.Dot(relRing, _gizmoRingV), Vector3.Dot(relRing, _gizmoRingU));
                float ringDelta = ringAngle - _gizmoRingPrevAngle;
                if (ringDelta > MathF.PI) ringDelta -= MathF.PI * 2f;
                else if (ringDelta < -MathF.PI) ringDelta += MathF.PI * 2f;
                _gizmoRingPrevAngle = ringAngle;
                _gizmoRingAccumAngle += ringDelta;
                float accum = (Keyboard.Modifiers & ModifierKeys.Control) != 0
                    ? MathF.Round(_gizmoRingAccumAngle / (MathF.PI / 12f)) * (MathF.PI / 12f)
                    : _gizmoRingAccumAngle;
                targetDist = accum * _gizmoRingRadius * 0.5f;
            }
            else
            {
                if (!renderer.TryRayPlane(x, y, _gizmoPlanePoint, renderer.Camera.Forward, out var targetWorld)) return;
                targetDist = Vector3.Dot(targetWorld - _gizmoStartWorld, _gizmoAxisWorld);
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) targetDist = MathF.Round(targetDist / 0.1f) * 0.1f;
            }
            float targetDelta = targetDist - _gizmoLastDist;
            if (MathF.Abs(targetDelta) <= 1e-5f) return;
            ResolveIkTarget(out int ikEnd, out _);
            if (ikEnd < 0) return;
            _gizmoLastDist = targetDist;
            Vector3 desired = _ikTargetDragValue + _gizmoAxisWorld * targetDelta;
            if (_session.TryClampIkTarget(ikEnd, desired, out var clamped)) desired = clamped;
            if (Vector3.DistanceSquared(desired, _ikTargetDragValue) > 1e-14f)
            {
                _ikTargetDragValue = desired;
                _ikDragCursorValid = false;
                _ikTargetDragMoved = true;
                ApplyIkTargetWorld(ikEnd, desired);
            }
            return;
        }
        bool changed = false;
        if (_gizmoMode == 0)
        {
            float step = NextGizmoRotationStep(x, y);
            if (_gizmoRotateUseScreen)
            {
                if (MathF.Abs(step) < 1e-7f) return;
                _gizmoRotateRawAngle += step;
            }
            float angle = _gizmoRotateRawAngle;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                float snap = MathF.PI / 12f;
                angle = MathF.Round(angle / snap) * snap;
            }
            float delta = angle - _gizmoLastAngle;
            if (MathF.Abs(delta) > 1e-5f)
            {
                changed = _gizmoWorldSpace
                    ? _session.RotateBoneWorldAxis(node, _gizmoAxisWorld, delta)
                    : _session.RotateBoneAlongAxis(node, axis, delta);
                if (changed)
                {
                    if (_poseMirrorLive) _session.MirrorRotateBoneWorldAxis(node, _gizmoAxisWorld, delta);
                    _gizmoLastAngle = angle;
                }
            }
        }
        else if (_gizmoMode == 1)
        {
            if (!renderer.TryRayPlane(x, y, _gizmoPlanePoint, renderer.Camera.Forward, out var world)) return;
            float dist = Vector3.Dot(world - _gizmoStartWorld, _gizmoAxisWorld);
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) dist = MathF.Round(dist / 0.1f) * 0.1f;
            float delta = dist - _gizmoLastDist;
            if (MathF.Abs(delta) > 1e-5f)
            {
                changed = _gizmoWorldSpace
                    ? _session.MoveBoneWorldDelta(node, _gizmoAxisWorld * delta)
                    : _session.MoveBoneAlongAxis(node, axis, delta);
                if (changed) _gizmoLastDist = dist;
            }
        }
        else
        {
            float moved = (x - (float)_gizmoStartPixel.X) * _gizmoAxisPx.X + (y - (float)_gizmoStartPixel.Y) * _gizmoAxisPx.Y;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                const float step = 14f; // 10% scale change per step
                moved = MathF.Round(moved / step) * step;
            }
            float factor = MathF.Exp(moved / 140f);
            float ratio = factor / _gizmoLastFactor;
            if (MathF.Abs(ratio - 1f) > 1e-4f)
            {
                Vector3 f = axis == 0 ? new Vector3(ratio, 1f, 1f) : axis == 1 ? new Vector3(1f, ratio, 1f) : new Vector3(1f, 1f, ratio);
                changed = _session.ScaleBone(node, f);
                if (changed) _gizmoLastFactor = factor;
            }
        }
        if (changed) RefreshPoseFast();
    }

    /// <summary>During a pose drag only marks the preview dirty; the full property/key refresh runs once on
    /// release, which keeps dragging bones and IK handles fast.</summary>
    private void RefreshPoseFast()
    {
        if (_session.HasIkLimbs) _session.SolveIkLimbs(true);
        _poseDragChanged = true;
        SyncPropertyRowValues();
        MarkPreviewDirty();
    }

    private void OnPreviewPoseEnd()
    {
        bool grouped = false;
        if (_motionKeyDragBone >= 0)
        {
            _motionKeyDragBone = -1;
            _motionKeyDragFrame = -1;
            grouped = true;
        }
        bool targetDragEnded = false;
        if (_ikTargetDrag)
        {
            _ikTargetDrag = false;
            _ikTargetDragEnd = -1;
            targetDragEnded = true;
            grouped = true;
        }
        if (_ikPoleDrag)
        {
            _ikPoleDrag = false;
            _ikPoleWorldSet = false;
            grouped = true;
        }
        if (_ikSplineDrag)
        {
            _ikSplineDrag = false;
            _ikSplineDragIndex = -1;
            _ikSplineDragEnd = -1;
            _ikSplineHoverIndex = -1;
            grouped = true;
        }
        if (_directDragBone >= 0)
        {
            _directDragBone = -1;
            _directDragActive = false;
            grouped = true;
        }
        _poseDragStarted = false;
        _pendingEmptyClick = false;
        if (_gizmoDragAxis >= 0 || _gizmoDragBone >= 0)
        {
            _gizmoDragAxis = -1;
            _gizmoDragBone = -1;
            _gizmoDragIkTarget = false;
            _gizmoRingDrag = false;
            grouped = true;
        }
        if (grouped) _session.EndEditGroup();
        if (targetDragEnded) ApplyIkLiveMirrorAfterDrag();
        if (targetDragEnded)
        {
            // Ctrl+click (without moving) toggles this target in the multi-target selection.
            if (_ikTargetToggleOnEnd && !_ikTargetDragMoved && _ikTargetDragSelectEnd >= 0)
            {
                if (!_ikMultiSelection.Add(_ikTargetDragSelectEnd)) _ikMultiSelection.Remove(_ikTargetDragSelectEnd);
            }
            _ikTargetToggleOnEnd = false;
            _ikTargetDragMoved = false;
            _ikMultiRotateMode = false;
            _ikLegacyShiftAll = false;
        }
        if (targetDragEnded && _ikTargetDragSelectEnd >= 0)
        {
            // A click on the IK handle selects its limb end in Properties and Curves, as it did before.
            int pickedEnd = _ikTargetDragSelectEnd;
            _ikTargetDragSelectEnd = -1;
            SelectPreviewBone(pickedEnd);
            _ikTargetSelected = true;
        }
        else _ikTargetDragSelectEnd = -1;
        if (_poseDragChanged)
        {
            _poseDragChanged = false;
            if (_session.HasIkLimbs) SaveIkRigForCurrentClip();
            RefreshAll();
        }
        UpdatePreviewHandles();
    }

    private void OnPreviewPoseHover(float x, float y)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null) return;
        if (_activeBone >= 0 && IkPanel.Visibility == Visibility.Visible && renderer.TryPickIkTarget(x, y, 16f))
        {
            renderer.SetIkTargetHover(true);
            renderer.SetIkPoleHover(false);
            renderer.SetBoneGizmoHover(-1);
            renderer.SetPoseHover(-1);
            return;
        }
        renderer.SetIkTargetHover(false);
        if (_activeBone >= 0 && IkPanel.Visibility == Visibility.Visible && renderer.TryPickIkPole(x, y))
        {
            renderer.SetIkPoleHover(true);
            renderer.SetBoneGizmoHover(-1);
            renderer.SetPoseHover(-1);
            return;
        }
        renderer.SetIkPoleHover(false);
        if (_activeBone >= 0 && renderer.TryPickBoneGizmo(x, y, out int axis))
        {
            renderer.SetBoneGizmoHover(axis);
            renderer.SetPoseHover(-1);
            return;
        }
        renderer.SetBoneGizmoHover(-1);
        renderer.SetPoseHover(renderer.PickPoseHandle(x, y));
    }

    private static bool IsIkHelperName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase);

    private void SelectPreviewBone(int node)
    {
        if (_previewScene == null || node < 0 || node >= _previewScene.Nodes.Count) return;
        _ikTargetSelected = false;
        _pickedBone = node;
        // If the Properties filter hides this bone, clear it so the selected rows are shown.
        string? filter = FilterBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(filter))
        {
            string name = _previewScene.Nodes[node].Name ?? $"Bone {node}";
            string display = DisplayNodeName(node, name);
            if (!display.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                if (FilterBox != null) FilterBox.Text = "";
                else if (Sheet != null) Sheet.Filter = "";
            }
        }
        _curveRowIndex = IndexOfRowForNode(node);
        // Select the bone rows in the Properties list too, and bring them into view.
        _selectedPropertyRows.Clear();
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].NodeIndex == node) _selectedPropertyRows.Add(i);
        RefreshAll();
        _curveRowIndex = IndexOfRowForNode(node);
        Dock.BringPanelToFront(DockLayout.Sheet);
        RefreshPropertyListCurrent();
        SyncPropertyItemStates();
        ScrollPropertyRowIntoView(_curveRowIndex);
        Curve.Refresh();
        UpdatePreviewHandles();
        // Re-apply the selection highlight and scroll after the dock has reparented the panel.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_pickedBone != node || _previewScene == null || node >= _previewScene.Nodes.Count) return;
            _selectedPropertyRows.Clear();
            for (int i = 0; i < _rows.Count; i++)
                if (_rows[i].NodeIndex == node) _selectedPropertyRows.Add(i);
            _curveRowIndex = IndexOfRowForNode(node);
            SyncPropertyItemStates();
            SyncPropertyRowValues();
            ScrollPropertyRowIntoView(_curveRowIndex);
        }));
    }

    /// <summary>Clears the bone, key and IK selection when the user clicks empty space in the preview.</summary>
    /// <summary>Left click released on empty space without orbiting: clears the selection.</summary>
    private void OnPreviewPoseClick()
    {
        if (!_pendingEmptyClick) return;
        _pendingEmptyClick = false;
        DeselectPreviewSelection();
    }

    private void DeselectPreviewSelection()
    {
        _pendingEmptyClick = false;
        bool hadSelection = _pickedBone >= 0 || _selectedPropertyRows.Count > 0 || _session.SelectedKeys.Count > 0 ||
                            _curveRowIndex >= 0 || _ikTargetSelected || _ikMultiSelection.Count > 0;
        if (!hadSelection) return;
        _pickedBone = -1;
        _ikTargetSelected = false;
        _ikMultiSelection.Clear();
        _selectedPropertyRows.Clear();
        _session.ClearSelection();
        _curveRowIndex = -1;
        UpdateCurveView();
        RebuildCurveCombos();
        RefreshPropertyListCurrent();
        Sheet.Refresh();
        Curve.Refresh();
        UpdateSelection();
        UpdateButtons();
        UpdatePreviewHandles();
        MarkPreviewDirty();
    }

    private void OnPreviewFrameRendered(ViewportHost viewport)
    {
        if (_previewFailed || _previewScene == null || !viewport.IsRendererReady) return;
        if (!_previewAttached)
        {
            _previewAttached = true;
            viewport.SetScene(_previewScene);
            viewport.FitView();
            PreviewEmptyPanel.Visibility = Visibility.Collapsed;
            _previewDirty = true;
        }
        if (_previewDirty)
        {
            _previewDirty = false;
            ApplyPreviewPose();
        }
        UpdateIdeaFollowCamera();
        UpdatePreviewMsText();
    }

    // ------------------------------------------------------------------ Pose and auto-key

    private void OnAutoKeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAutoKey) return;
        _session.AutoKey = (AutoKeyMode)Math.Clamp(AutoKeyCombo.SelectedIndex, 0, 2);
    }

    private static bool TryReadVector3(TextBox x, TextBox y, TextBox z, out Vector3 value)
    {
        value = default;
        if (!float.TryParse(x.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float vx) ||
            !float.TryParse(y.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float vy) ||
            !float.TryParse(z.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float vz)) return false;
        if (!float.IsFinite(vx) || !float.IsFinite(vy) || !float.IsFinite(vz)) return false;
        value = new Vector3(vx, vy, vz);
        return true;
    }

    private static void ResetVectorBoxes(TextBox x, TextBox y, TextBox z)
    {
        x.Text = "0";
        y.Text = "0";
        z.Text = "0";
    }

    private static void ResetScaleBoxes(TextBox x, TextBox y, TextBox z)
    {
        x.Text = "1";
        y.Text = "1";
        z.Text = "1";
    }

    private void OnRotateClick(object sender, RoutedEventArgs e) => ApplyRotate();

    private void ApplyRotate()
    {
        if (_activeBone < 0 || !TryReadVector3(RotateXBox, RotateYBox, RotateZBox, out var euler)) return;
        if (euler.LengthSquared() < 1e-12f) return;
        _session.RotateBone(_activeBone, AnimationSampler.FromEuler(euler));
        ResetVectorBoxes(RotateXBox, RotateYBox, RotateZBox);
        RefreshAll();
    }

    private void OnMoveClick(object sender, RoutedEventArgs e) => ApplyMove();

    private void ApplyMove()
    {
        if (_activeBone < 0 || !TryReadVector3(MoveXBox, MoveYBox, MoveZBox, out var offset)) return;
        if (offset.LengthSquared() < 1e-12f) return;
        _session.MoveBone(_activeBone, offset);
        ResetVectorBoxes(MoveXBox, MoveYBox, MoveZBox);
        RefreshAll();
    }

    private void OnScaleClick(object sender, RoutedEventArgs e) => ApplyScale();

    private void ApplyScale()
    {
        if (_activeBone < 0 || !TryReadVector3(ScaleXBox, ScaleYBox, ScaleZBox, out var factor)) return;
        if (factor.LengthSquared() < 1e-12f) return;
        _session.ScaleBone(_activeBone, factor);
        ResetScaleBoxes(ScaleXBox, ScaleYBox, ScaleZBox);
        RefreshAll();
    }

    private void OnVectorBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void OnVectorBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        string tag = box.Tag as string ?? "";
        if (e.Key == Key.Enter)
        {
            if (tag == "Rotate") ApplyRotate();
            else if (tag == "Move") ApplyMove();
            else if (tag == "Scale") ApplyScale();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (tag == "Rotate") ResetVectorBoxes(RotateXBox, RotateYBox, RotateZBox);
            else if (tag == "Move") ResetVectorBoxes(MoveXBox, MoveYBox, MoveZBox);
            else if (tag == "Scale") ResetScaleBoxes(ScaleXBox, ScaleYBox, ScaleZBox);
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnSetReferenceClick(object sender, RoutedEventArgs e)
    {
        _session.SetReferencePose();
        RefreshAll();
    }

    private void OnResetPoseClick(object sender, RoutedEventArgs e)
    {
        _session.ResetPose();
        RefreshAll();
    }

    private void OnCopyPoseClick(object sender, RoutedEventArgs e)
    {
        _poseClipboard = _session.CapturePose();
        UpdatePoseControls();
    }

    private void OnPastePoseClick(object sender, RoutedEventArgs e)
    {
        if (_poseClipboard == null) return;
        _session.PastePose(_poseClipboard);
        RefreshAll();
    }

    private void OnMirrorPoseClick(object sender, RoutedEventArgs e)
    {
        if (_poseClipboard != null)
        {
            _session.PastePose(_poseClipboard, true);
        }
        else
        {
            var mirrored = _session.MirrorPose(_session.CapturePose());
            _session.PastePose(mirrored);
        }
        RefreshAll();
    }

    // ------------------------------------------------------------------ Axis locks, IK and pose library

    private void OnAxisLockToggle(object sender, RoutedEventArgs e)
    {
        if (_updatingLocks) return;
        if (sender is not ToggleButton button || button.Tag is not string tag) return;
        var parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int axis)) return;
        AnimationPropertyKind kind = parts[0] switch
        {
            "Rotation" => AnimationPropertyKind.Rotation,
            "Position" => AnimationPropertyKind.Position,
            _ => AnimationPropertyKind.Scale
        };
        _session.SetAxisLock(kind, axis, button.IsChecked == true);
    }

    private void OnIkToggle(object sender, RoutedEventArgs e)
    {
        if (IkPanel == null || _syncingIkToggle) return;
        bool open = IkToggle.IsChecked == true;
        if (open)
        {
            IkPanel.Visibility = Visibility.Visible;
            Dock.ShowPanelFloating(DockLayout.Ik);
        }
        else
        {
            Dock.ClosePanel(DockLayout.Ik);
            IkPanel.Visibility = Visibility.Collapsed;
            _ikTargetSelected = false;
        }
        if (!open || _activeBone < 0)
        {
            UpdatePreviewHandles();
            return;
        }
        ResolveIkTarget(out int ikEnd, out _);
        if (_session.IkPinning && ikEnd >= 0 && _session.TryGetIkPin(ikEnd, out var pinPos))
            SetIkTargetBoxes(pinPos);
        else if (ikEnd >= 0 && _session.TryGetWorkingWorldPosition(ikEnd, out var worldPos))
            SetIkTargetBoxes(worldPos);
        UpdatePreviewHandles();
    }

    private void OnDockLayoutChanged(object? sender, EventArgs e)
    {
        SaveDockLayout();
        SyncIkPanelWithLayout();
    }

    /// <summary>Keeps the IK button and the IK panel in step with the dock layout: the panel is open while
    /// the layout holds it, either docked, grouped as a tab or in its own floating window.</summary>
    private void SyncIkPanelWithLayout()
    {
        if (IkPanel == null || IkToggle == null) return;
        bool open = Dock.Layout.FindTabs(DockLayout.Ik) != null;
        _syncingIkToggle = true;
        try { IkToggle.IsChecked = open; }
        finally { _syncingIkToggle = false; }
        IkPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open)
        {
            _ikTargetSelected = false;
            UpdatePreviewHandles();
        }
    }

    private void OnIkLimbToggleClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out int mid);
        if (endNode < 0 || mid < 0)
        {
            _updatingIk = true;
            try { IkLimbToggle.IsChecked = false; }
            finally { _updatingIk = false; }
            return;
        }
        if (IkLimbToggle.IsChecked == true)
        {
            Vector3 target = CurrentIkTargetWorld();
            if (_session.TryClampIkTarget(endNode, target, out var clamped)) target = clamped;
            _session.SetIkLimb(endNode, target, _session.IkBlend);
            if (_ikPoleWorldSet) _session.SetIkLimbPole(endNode, _ikPoleWorld);
            else if (_session.IkPoleNode >= 0 && _session.TryGetWorkingWorldPosition(_session.IkPoleNode, out var polePos))
                _session.SetIkLimbPole(endNode, polePos);
            _session.BeginEditGroup();
            _session.SolveIkLimbs();
            _session.EndEditGroup();
        }
        else
        {
            _session.ClearIkLimb(endNode);
        }
        SaveIkRigForCurrentClip();
        RefreshAll();
        SetIkTargetBoxes(CurrentIkTargetWorld());
        UpdatePreviewHandles();
    }

    private void OnIkLimbKeyClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out int mid);
        if (endNode < 0 || mid < 0) return;
        if (!_session.TryGetIkLimb(endNode, out _))
        {
            Vector3 target = CurrentIkTargetWorld();
            if (_session.TryClampIkTarget(endNode, target, out var clamped)) target = clamped;
            _session.SetIkLimb(endNode, target, _session.IkBlend);
        }
        _session.KeyIkLimbBlend(endNode, _session.CurrentFrame);
        SaveIkRigForCurrentClip();
        RefreshAll();
    }

    private void OnIkFeetClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        bool any = false;
        foreach (var pair in _humanoid)
        {
            if (pair.Key != HumanBoneId.LeftFoot && pair.Key != HumanBoneId.RightFoot) continue;
            int foot = pair.Value;
            if (foot < 0 || foot >= _previewScene?.Nodes.Count || !_session.TryGetWorkingWorldPosition(foot, out var pos)) continue;
            _session.SetIkLimb(foot, pos, 1f);
            any = true;
        }
        if (!any) return;
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        SaveIkRigForCurrentClip();
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkCopyRigClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out int mid);
        if (mid < 0 || endNode < 0 || !_session.TryGetIkLimb(endNode, out var setup))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.rigCopyNone"));
            return;
        }
        var copy = new AnimationEditSession.IkLimbSetup
        {
            Enabled = true,
            Target = setup.Target,
            Blend = setup.Blend,
            HasPole = setup.HasPole,
            Pole = setup.Pole,
            PoleFollowsBody = setup.PoleFollowsBody,
            PoleAnchorNode = setup.PoleAnchorNode,
            PoleLocal = setup.PoleLocal,
            StretchMax = setup.StretchMax,
            CompressMax = setup.CompressMax,
            TwistShare = setup.TwistShare,
            FootRoll = setup.FootRoll,
            FollowRootMotion = setup.FollowRootMotion,
            Elastic = setup.Elastic,
            ToeNode = setup.ToeNode,
            ChainLengthOverride = setup.ChainLengthOverride,
            PoleNode = setup.PoleNode,
            TargetFollowsBody = setup.TargetFollowsBody,
            TargetAnchorNode = setup.TargetAnchorNode,
            TargetLocal = setup.TargetLocal,
            AvoidBodyCollision = setup.AvoidBodyCollision,
            SoftLimitDeg = setup.SoftLimitDeg,
            HasGroundPlane = setup.HasGroundPlane,
            GroundY = setup.GroundY,
            HasEndOrientation = setup.HasEndOrientation,
            EndOrientation = setup.EndOrientation,
            EndOrientationWeight = setup.EndOrientationWeight,
            ClavicleAssist = setup.ClavicleAssist,
            ClavicleThreshold = setup.ClavicleThreshold,
            HipCompensation = setup.HipCompensation
        };
        foreach (var key in setup.BlendKeys) copy.BlendKeys[key.Key] = key.Value;
        foreach (var key in setup.TargetKeys) copy.TargetKeys[key.Key] = key.Value;
        _ikRigClipboard = copy;
        SetIkStatus(Loc.T("yoink.editor.ik.status.rigCopied"));
    }

    private void OnIkPasteRigClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        if (_ikRigClipboard == null)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.rigCopyNone"));
            return;
        }
        ResolveIkTarget(out int endNode, out int mid);
        if (mid < 0 || endNode < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        var source = _ikRigClipboard;
        _session.SetIkLimb(endNode, source.Target, source.Blend);
        if (_session.TryGetIkLimb(endNode, out var target))
        {
            target.BlendKeys.Clear();
            foreach (var key in source.BlendKeys) target.BlendKeys[key.Key] = key.Value;
            target.TargetKeys.Clear();
            foreach (var key in source.TargetKeys) target.TargetKeys[key.Key] = key.Value;
            _session.SetIkLimbPole(endNode, source.HasPole ? source.Pole : null);
            if (source.HasPole && source.PoleFollowsBody) _session.SetIkLimbPoleFollowsBody(endNode, true);
            _session.SetIkLimbStretchMax(endNode, source.StretchMax);
            _session.SetIkLimbCompressMax(endNode, source.CompressMax);
            _session.SetIkLimbTwistShare(endNode, source.TwistShare);
            _session.SetIkLimbFootRoll(endNode, source.FootRoll);
            _session.SetIkLimbElastic(endNode, source.Elastic);
            _session.SetIkLimbFollowRootMotion(endNode, source.FollowRootMotion);
            if (source.ToeNode >= 0) target.ToeNode = source.ToeNode;
        }
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        _ikPoleWorldSet = false;
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.rigPasted"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkMirrorRigClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out int mid);
        if (mid < 0 || endNode < 0 || !_session.MirrorIkLimb(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.rigMirrorNone"));
            return;
        }
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        _ikPoleWorldSet = false;
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.rigMirrored"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkBakeClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        if (!_session.HasIkLimbs)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.bakeNone"));
            return;
        }
        int bakeFrom = -1, bakeTo = -1;
        if (int.TryParse((IkBakeFromBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedFrom)) bakeFrom = parsedFrom;
        if (int.TryParse((IkBakeToBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTo)) bakeTo = parsedTo;
        int baked = _session.BakeIkLimbs(bakeFrom, bakeTo);
        if (baked > 0)
        {
            _session.SetCurrentFrame(_session.CurrentFrame);
            SaveIkRigForCurrentClip();
            SetIkStatus(Loc.F("yoink.editor.ik.status.baked", baked));
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.bakeNone"));
        }
    }

    /// <summary>Converter: bakes all IK limbs to FK keys over the clip and turns the IK rig off.</summary>
    private void OnIkConvertToFkClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        int convertFrom = -1, convertTo = -1;
        if (int.TryParse((IkBakeFromBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedFrom)) convertFrom = parsedFrom;
        if (int.TryParse((IkBakeToBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTo)) convertTo = parsedTo;
        int converted = _session.ConvertIkToFk(convertFrom, convertTo);
        if (converted > 0)
        {
            SaveIkRigForCurrentClip();
            SetIkStatus(Loc.F("yoink.editor.ik.status.converted", converted));
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.convertNone"));
        }
    }

    private void OnIkLimitApplyClick(object sender, RoutedEventArgs e)
    {
        int node = IkLimitTargetNode();
        if (node < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        if (!TryReadVector3(IkMinXBox, IkMinYBox, IkMinZBox, out var min) ||
            !TryReadVector3(IkMaxXBox, IkMaxYBox, IkMaxZBox, out var max))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.limitBad"));
            return;
        }
        _session.SetJointLimit(node, min, max);
        if (_session.HasIkLimbs)
        {
            _session.BeginEditGroup();
            _session.SolveIkLimbs();
            _session.EndEditGroup();
        }
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.limitApplied"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkLimitClearClick(object sender, RoutedEventArgs e)
    {
        int node = IkLimitTargetNode();
        if (node < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        _session.ClearJointLimit(node);
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.limitCleared"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void ToggleActiveIkLimbShortcut()
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out int mid);
        if (endNode < 0 || mid < 0) return;
        IkLimbToggle.IsChecked = !(IkLimbToggle.IsChecked == true);
        OnIkLimbToggleClick(IkLimbToggle, new RoutedEventArgs());
    }

    private void OnPreviewMaxClick(object sender, RoutedEventArgs e)
    {
        _previewMaximized = Dock.ToggleMaximize(DockLayout.Preview);
        UpdatePreviewMaxButton();
        if (IsLoaded)
        {
            Dispatcher.BeginInvoke(new Action(UpdateFrameWidth));
            Sheet.Focus();
        }
    }

    private void UpdatePreviewMaxButton()
    {
        if (PreviewMaxText == null) return;
        PreviewMaxText.Text = Loc.T(_previewMaximized ? "yoink.editor.preview.restore" : "yoink.editor.preview.max");
        ToolTipService.SetToolTip(PreviewMaxButton, Loc.T(_previewMaximized ? "yoink.editor.preview.restore.tip" : "yoink.editor.preview.max.tip"));
    }

    private void OnIkHideIkBonesToggle(object sender, RoutedEventArgs e)
    {
        if (IkHideBonesToggle == null || _session == null) return;
        _ikHideDrivenBones = IkHideBonesToggle.IsChecked == true;
        if (!IsLoaded) return;
        if (_ikHideDrivenBones && _pickedBone >= 0 && _session.IsIkDrivenBone(_pickedBone, _session.CurrentFrame))
        {
            _pickedBone = -1;
            _curveRowIndex = -1;
            _selectedPropertyRows.Clear();
        }
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
        UpdatePreviewHandles();
    }

    private void OnShowBonesToggle(object sender, RoutedEventArgs e)
    {
        if (ShowBonesToggle == null || _session == null) return;
        _showBones = ShowBonesToggle.IsChecked == true;
        _appSettings.AnimationEditorShowBones = _showBones;
        UpdatePreviewHandles();
    }

    private void OnBoneStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingBoneStyle || BoneStyleCombo == null) return;
        _boneStyle = (BoneDisplayStyle)Math.Clamp(BoneStyleCombo.SelectedIndex, 0, 5);
        _appSettings.AnimationEditorBoneStyle = (int)_boneStyle;
        UpdatePreviewHandles();
    }

    private void OnIkHumanLimitsToggle(object sender, RoutedEventArgs e)
    {
        if (IkHumanLimitsToggle == null || _session == null) return;
        _session.HumanoidJointLimitsEnabled = IkHumanLimitsToggle.IsChecked == true;
    }

    private void OnIkConfigChanged(object sender, RoutedEventArgs e) => ReadIkControls();

    private void OnIkComboChanged(object sender, SelectionChangedEventArgs e) => ReadIkControls();

    private void SetIkTargetBoxes(Vector3 position)
    {
        IkXBox.Text = position.X.ToString("0.###", CultureInfo.InvariantCulture);
        IkYBox.Text = position.Y.ToString("0.###", CultureInfo.InvariantCulture);
        IkZBox.Text = position.Z.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private void ReadIkControls()
    {
        if (_updatingIk) return;
        if (int.TryParse(IkChainBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int chain))
            _session.IkChainLength = chain;
        if (float.TryParse(IkBlendBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float blend) && float.IsFinite(blend))
            _session.IkBlend = blend;
        ResolveIkTarget(out int limbEnd, out int limbMid);
        if (limbMid >= 0 && limbEnd >= 0 && _session.TryGetIkLimb(limbEnd, out var limbSetup))
        {
            if (float.TryParse(IkBlendBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float limbBlend) && float.IsFinite(limbBlend))
                _session.SetIkLimbBlend(limbEnd, limbBlend);
            if (!_session.IkPinning && TryReadVector3(IkXBox, IkYBox, IkZBox, out var limbTarget)) limbSetup.Target = limbTarget;
            if (_ikPoleWorldSet) _session.SetIkLimbPole(limbEnd, _ikPoleWorld);
            else if (_session.IkPoleNode >= 0 && _session.TryGetWorkingWorldPosition(_session.IkPoleNode, out var poleNodePos))
                _session.SetIkLimbPole(limbEnd, poleNodePos);
            bool poleFollowsBody = IkPoleBodyToggle.IsChecked == true;
            if (limbSetup.PoleFollowsBody != poleFollowsBody) _session.SetIkLimbPoleFollowsBody(limbEnd, poleFollowsBody);
            float stretch = 0f;
            if (float.TryParse(IkStretchBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float stretchVal) && float.IsFinite(stretchVal))
                stretch = Math.Clamp(stretchVal / 100f, 0f, 1f);
            if (MathF.Abs(limbSetup.StretchMax - stretch) > 1e-4f) _session.SetIkLimbStretchMax(limbEnd, stretch);
            float compress = 0f;
            if (float.TryParse(IkCompressBox?.Text?.Trim() ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out float compressVal) && float.IsFinite(compressVal))
                compress = Math.Clamp(compressVal / 100f, 0f, 0.6f);
            if (MathF.Abs(limbSetup.CompressMax - compress) > 1e-4f) _session.SetIkLimbCompressMax(limbEnd, compress);
            float twist = 0f;
            if (float.TryParse(IkTwistBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float twistVal) && float.IsFinite(twistVal))
                twist = Math.Clamp(twistVal / 100f, 0f, 0.5f);
            if (MathF.Abs(limbSetup.TwistShare - twist) > 1e-4f) _session.SetIkLimbTwistShare(limbEnd, twist);
            bool footRoll = IkFootRollToggle.IsChecked == true;
            if (limbSetup.FootRoll != footRoll) _session.SetIkLimbFootRoll(limbEnd, footRoll);
            bool elastic = IkElasticToggle.IsChecked == true;
            if (limbSetup.Elastic != elastic) _session.SetIkLimbElastic(limbEnd, elastic);
            bool followRoot = IkRootMotionToggle.IsChecked == true;
            if (limbSetup.FollowRootMotion != followRoot) _session.SetIkLimbFollowRootMotion(limbEnd, followRoot);
            ReadIkExtraControls(limbEnd);
            ReadIkProControls(limbEnd);
        }
        if (IkPlaneCombo.SelectedIndex >= 0)
        {
            if (IkPlaneCombo.SelectedIndex == 0) _session.IkPlaneAuto = true;
            else
            {
                _session.IkPlaneAuto = false;
                _session.IkPlane = (IkPlane)Math.Clamp(IkPlaneCombo.SelectedIndex - 1, 0, 2);
            }
        }
        int poleSelected = IkPoleCombo.SelectedIndex;
        if (poleSelected >= 0 && poleSelected < _ikPoleNodes.Count)
        {
            int poleNode = _ikPoleNodes[poleSelected];
            if (poleNode != _session.IkPoleNode)
            {
                _session.IkPoleNode = poleNode;
                if (poleNode >= 0)
                {
                    _ikPoleWorldSet = false;
                    _session.IkPoleWorld = null;
                }
            }
            if (limbEnd >= 0 && _session.TryGetIkLimb(limbEnd, out var poleLimb))
            {
                int wantedPoleNode = _session.IkPoleNode;
                if (wantedPoleNode != poleLimb.PoleNode) _session.SetIkLimbPoleNode(limbEnd, wantedPoleNode);
            }
        }
        bool pin = IkPinToggle.IsChecked == true;
        if (pin != _session.IkPinning)
        {
            _session.IkPinning = pin;
            if (pin)
            {
                ResolveIkTarget(out int pinEnd, out _);
                if (pinEnd >= 0)
                {
                    _session.PinIk(pinEnd);
                    if (_session.TryGetIkPin(pinEnd, out var pinPos)) SetIkTargetBoxes(pinPos);
                }
            }
            else
            {
                _session.ClearIkPins();
            }
        }
        int hingeNode = IkLimitTargetNode();
        if (hingeNode >= 0 && IkHingeCombo.SelectedIndex >= 0)
        {
            int hingeAxis = IkHingeCombo.SelectedIndex - 1;
            int currentAxis = _session.TryGetJointHinge(hingeNode, out int existingHinge) ? existingHinge : -1;
            if (hingeAxis != currentAxis) _session.SetJointHinge(hingeNode, hingeAxis);
        }
        UpdatePreviewHandles();
    }

    private void OnIkApplyClick(object sender, RoutedEventArgs e) => ApplyIk();

    private void ApplyIk()
    {
        _session.BeginEditGroup();
        try
        {
            ReadIkControls();
            ResolveIkTarget(out int ikEnd, out _);
            if (ikEnd < 0 || !TryReadVector3(IkXBox, IkYBox, IkZBox, out var target)) return;
            Vector3 solveTarget = target;
            if (_session.TryClampIkTarget(ikEnd, target, out var clamped)) solveTarget = clamped;
            _session.SolveIk(ikEnd, solveTarget);
            if (_session.TryGetWorkingWorldPosition(ikEnd, out var reached)) SetIkTargetBoxes(reached);
        }
        finally
        {
            _session.EndEditGroup();
        }
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkFieldLostFocus(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        _updatingIk = true;
        try
        {
            IkChainBox.Text = _session.IkChainLength.ToString(CultureInfo.InvariantCulture);
            IkBlendBox.Text = _session.IkBlend.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingIk = false;
        }
    }

    private void OnIkFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyIk();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            OnIkFieldLostFocus(sender, e);
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnPoseLibToggle(object sender, RoutedEventArgs e)
    {
        if (PoseLibPanel == null) return;
        bool open = PoseLibToggle.IsChecked == true;
        PoseLibPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) RefreshPoseLibraryUi();
    }

    private void OnPoseLibSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingPoseLib) return;
        UpdatePoseLibraryButtons();
    }

    private void UpdatePoseLibraryButtons()
    {
        bool has = PoseLibCombo.SelectedIndex >= 0 && PoseLibCombo.SelectedIndex < _poseLibrary.Entries.Count;
        PoseLibLoadButton.IsEnabled = has;
        PoseLibDeleteButton.IsEnabled = has;
    }

    private void RefreshPoseLibraryUi(string? selectName = null)
    {
        _updatingPoseLib = true;
        try
        {
            string? wanted = selectName;
            if (wanted == null && PoseLibCombo.SelectedIndex >= 0 && PoseLibCombo.SelectedIndex < _poseLibrary.Entries.Count)
                wanted = _poseLibrary.Entries[PoseLibCombo.SelectedIndex].Name;
            var names = _poseLibrary.Entries.Select(entry => entry.Name).ToList();
            PoseLibCombo.ItemsSource = names;
            int index = wanted != null
                ? names.FindIndex(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase))
                : -1;
            PoseLibCombo.SelectedIndex = index;
        }
        finally
        {
            _updatingPoseLib = false;
        }
        UpdatePoseLibraryButtons();
        RebuildPoseThumbnails();
    }

    /// <summary>Idea 7: small stick-figure previews of the saved poses; a click pastes that pose.</summary>
    private void RebuildPoseThumbnails()
    {
        if (PoseLibThumbs == null) return;
        PoseLibThumbs.Children.Clear();
        if (_previewScene == null) return;
        for (int i = 0; i < _poseLibrary.Entries.Count; i++)
        {
            int index = i;
            var entry = _poseLibrary.Entries[i];
            var image = new Image
            {
                Width = 46,
                Height = 46,
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                Source = BuildPoseThumbnail(entry.Pose)
            };
            ToolTipService.SetToolTip(image, entry.Name);
            image.MouseLeftButtonDown += (_, _) =>
            {
                if (index < 0 || index >= _poseLibrary.Entries.Count) return;
                _session.PastePose(_poseLibrary.Entries[index].Pose);
                RefreshAll();
                UpdatePreviewHandles();
            };
            PoseLibThumbs.Children.Add(image);
        }
    }

    private ImageSource BuildPoseThumbnail(PoseData pose)
    {
        const double size = 46;
        var group = new DrawingGroup();
        var background = new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x26)), null, new RectangleGeometry(new Rect(0, 0, size, size)));
        group.Children.Add(background);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x8E, 0xC5, 0xFF)), 1.6);
        pen.Freeze();
        if (_previewScene != null)
        {
            foreach (var segment in PoseThumbnails.Build(_previewScene, pose))
            {
                var line = new LineGeometry(new Point(segment.X1 * size, segment.Y1 * size), new Point(segment.X2 * size, segment.Y2 * size));
                line.Freeze();
                group.Children.Add(new GeometryDrawing(null, pen, line));
            }
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private void OnPoseMirrorLiveChanged(object sender, RoutedEventArgs e) => _poseMirrorLive = PoseMirrorLiveCheck.IsChecked == true;

    private void OnPoseLibSaveClick(object sender, RoutedEventArgs e) => SavePoseFromUi();

    private void SavePoseFromUi()
    {
        string name = PoseLibNameBox.Text.Trim();
        if (name.Length == 0) name = Loc.T("yoink.editor.poselib.untitled");
        if (!_poseLibrary.SavePose(name, _session.CapturePose())) return;
        PoseLibNameBox.Text = name;
        RefreshPoseLibraryUi(name);
    }

    private void OnPoseLibNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SavePoseFromUi();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnPoseLibLoadClick(object sender, RoutedEventArgs e) => LoadSelectedPose();

    private void LoadSelectedPose()
    {
        if (PoseLibCombo.SelectedIndex < 0 || PoseLibCombo.SelectedIndex >= _poseLibrary.Entries.Count) return;
        _session.PastePose(_poseLibrary.Entries[PoseLibCombo.SelectedIndex].Pose, false, PoseBlendWeight());
        RefreshAll();
    }

    private void OnPoseLibDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PoseLibCombo.SelectedIndex < 0) return;
        LoadSelectedPose();
        e.Handled = true;
    }

    private void OnPoseLibDeleteClick(object sender, RoutedEventArgs e)
    {
        if (PoseLibCombo.SelectedIndex < 0 || PoseLibCombo.SelectedIndex >= _poseLibrary.Entries.Count) return;
        if (_poseLibrary.Remove(_poseLibrary.Entries[PoseLibCombo.SelectedIndex].Name)) RefreshPoseLibraryUi();
    }

    // ------------------------------------------------------------------ Keyboard

    /// <summary>Alt+arrows nudge the IK target (Shift: pole) in the camera plane; Ctrl uses a 10 cm step
    /// and holding the key accelerates the step. The change is one undo group per key press.</summary>
    private bool TryNudgeIkWithKey(Key key)
    {
        if (_activeBone < 0 || IkPanel.Visibility != Visibility.Visible) return false;
        int dx = 0, dy = 0;
        switch (key)
        {
            case Key.Left: dx = -1; break;
            case Key.Right: dx = 1; break;
            case Key.Up: dy = 1; break;
            case Key.Down: dy = -1; break;
            default: return false;
        }
        ModifierKeys mods = Keyboard.Modifiers;
        bool pole = (mods & ModifierKeys.Shift) != 0;
        bool fast = (mods & ModifierKeys.Control) != 0;
        long now = Environment.TickCount64;
        if (now - _ikNudgeLastTick <= 400) _ikNudgeRepeat = Math.Min(_ikNudgeRepeat + 1, 12);
        else _ikNudgeRepeat = 0;
        _ikNudgeLastTick = now;
        float step = (fast ? 0.1f : 0.01f) * (1f + _ikNudgeRepeat * 0.2f);
        ResolveIkTarget(out int end, out int mid);
        if (end < 0 || (pole && mid < 0)) return false;
        var renderer = _preview?.Renderer;
        Vector3 right = renderer != null ? renderer.Camera.Right : Vector3.UnitX;
        Vector3 up = renderer != null ? renderer.Camera.Up : Vector3.UnitY;
        if (right.LengthSquared() < 1e-8f) right = Vector3.UnitX;
        if (up.LengthSquared() < 1e-8f) up = Vector3.UnitY;
        Vector3 delta = Vector3.Normalize(right) * (dx * step) + Vector3.Normalize(up) * (dy * step);
        _session.BeginEditGroup();
        try
        {
            if (pole)
            {
                Vector3 nextPole = CurrentIkPoleWorld() + delta;
                if (_session.TryClampIkPole(end, nextPole, out var poleClamped)) nextPole = poleClamped;
                _ikPoleWorld = nextPole;
                _ikPoleWorldSet = true;
                _ikPoleEndForWorld = end;
                _session.IkPoleWorld = nextPole;
                _session.SetIkLimbPole(end, nextPole);
                Vector3 solveTarget = _session.TryGetIkLimb(end, out var poleLimb) ? poleLimb.Target : CurrentIkTargetWorld();
                _session.SolveIk(end, solveTarget);
            }
            else
            {
                Vector3 nextTarget = IkTargetWorldFor(end) + delta;
                if (_session.TryClampIkTarget(end, nextTarget, out var targetClamped)) nextTarget = targetClamped;
                _session.SetIkLimbTarget(end, nextTarget);
                _ikTargetDragValue = nextTarget;
                SetIkTargetBoxes(nextTarget);
                _session.SolveIk(end, nextTarget);
            }
            RefreshPoseFast();
        }
        finally { _session.EndEditGroup(); }
        UpdatePreviewHandles();
        return true;
    }

    private void MoveCursor(int delta)
    {
        _session.SetCurrentFrame(_session.CurrentFrame + delta);
        // Only repaint the sheet: a full layout pass would re-measure the long Properties list on every step.
        Sheet.RefreshVisual();
        UpdateFrameBox();
        UpdatePreviewTime();
        UpdateGhosts();
        SyncPropertyRowValues();
    }

    /// <summary>Arrow keys pressed while the 3D preview has the native keyboard focus still step frames.</summary>
    private void OnPreviewShortcut(ViewportHost viewport, Key key, ModifierKeys mods)
    {
        if ((mods & ModifierKeys.Alt) != 0)
        {
            if ((mods & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt)) == mods)
                TryNudgeIkWithKey(key);
            return;
        }
        if (mods != ModifierKeys.None) return;
        switch (key)
        {
            case Key.Left:
                MoveCursor(-1);
                break;
            case Key.Right:
                MoveCursor(1);
                break;
            case Key.Home:
                _session.SetCurrentFrame(0);
                Sheet.RefreshVisual();
                UpdateFrameBox();
                UpdatePreviewTime();
                UpdateGhosts();
                SyncPropertyRowValues();
                break;
            case Key.End:
                _session.SetCurrentFrame(_session.LastFrame);
                Sheet.RefreshVisual();
                UpdateFrameBox();
                UpdatePreviewTime();
                UpdateGhosts();
                SyncPropertyRowValues();
                break;
        }
    }

    // ------------------------------------------------------------------ Playback

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => TogglePlayback();

    private void TogglePlayback()
    {
        if (_playing) StopPlayback();
        else StartPlayback();
    }

    private void StartPlayback()
    {
        if (_session.LastFrame <= 0) return;
        int start = _session.PlaybackRangeEnabled ? _session.PlaybackRangeStart : 0;
        int end = _session.PlaybackRangeEnabled ? _session.PlaybackRangeEnd : _session.LastFrame;
        if (end <= start) return;
        if (_session.CurrentFrame >= end || _session.CurrentFrame < start) _session.SetCurrentFrame(start);
        _playing = true;
        if (_playTimer == null)
        {
            _playTimer = new DispatcherTimer(DispatcherPriority.Render);
            _playTimer.Tick += (_, _) => OnPlayTick();
        }
        _playTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(1000.0 / Math.Max(1.0, _session.Fps), 8, 1000));
        _playTimer.Start();
        StartAudioAt(start);
        UpdatePlayButton();
        Sheet.Refresh();
        UpdateFrameBox();
        UpdatePreviewTime();
    }

    private void StopPlayback()
    {
        _playing = false;
        _playTimer?.Stop();
        StopAudio();
        UpdatePlayButton();
    }

    private void OnPlayTick()
    {
        if (!_playing) return;
        RecordLivePoseBeforeAdvance();
        bool continuing = _session.AdvancePlaybackFrame(_session.Loop);
        if (!continuing) StopPlayback();
        SyncAudioToFrame(_session.CurrentFrame);
        Sheet.RefreshVisual();
        UpdateFrameBox();
        UpdatePreviewTime();
        UpdateGhosts();
        SyncPropertyRowValues();
    }

    private void UpdatePlayButton()
    {
        if (PlayPauseText == null) return;
        PlayPauseText.Text = Loc.T(_playing ? "yoink.editor.pause" : "yoink.editor.play");
        ToolTipService.SetToolTip(PlayPauseButton, Loc.T("yoink.editor.play.tip"));
    }

    private void FocusActiveBone()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _activeBone < 0 || _preview == null || !_preview.IsRendererReady) return;
        renderer.FocusNode(_activeBone);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_automationMode)
        {
            Dock.CloseFloatingWindows();
            _autosaveTimer?.Stop();
            base.OnClosing(e);
            return;
        }
        if (WindowPlacement.TryCapture(this, out double left, out double top, out double width, out double height, out bool maximized))
        {
            _appSettings.AnimationEditorWindowLeft = left;
            _appSettings.AnimationEditorWindowTop = top;
            _appSettings.AnimationEditorWindowWidth = width;
            _appSettings.AnimationEditorWindowHeight = height;
            _appSettings.AnimationEditorWindowMaximized = maximized;
        }
        _appSettings.AnimationEditorDockLayout = Dock.Layout.ToJson();
        Dock.CloseFloatingWindows();
        if (_session.HasIkLimbs || _session.JointLimitNodes.Any() || _session.JointHingeNodes.Any()) SaveIkRigForCurrentClip();
        _autosaveTimer?.Stop();
        ClearAutosave();
        _appSettings.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        try { _historyWindow?.Close(); } catch { /* history window already closed */ }
        StopPlayback();
        _clipThumbTimer?.Stop();
        try { CloseAllAudioTracks(); } catch { /* ignore audio close errors */ }
        DisposeCompareViewport();
        try { _preview?.Dispose(); } catch { /* preview already closed with the window */ }
        base.OnClosed(e);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.FocusedElement is TextBox)
        {
            if (key == Key.Escape)
            {
                UpdateFrameBox();
                Sheet.Focus();
                e.Handled = true;
            }
            return;
        }
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && TryNudgeIkWithKey(key))
        {
            e.Handled = true;
            return;
        }
        if (TryHandleEditorShortcut(key, e)) return;
        if (ctrl && shift)
        {
            switch (key)
            {
                case Key.F:
                    OnIkFeetClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.R:
                    ToggleActiveIkLimbShortcut();
                    e.Handled = true;
                    return;
                case Key.K:
                    OnIkLimbKeyClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.M:
                    OnPreviewMaxClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
            }
        }
        switch (key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Delete:
                DeleteSelected();
                e.Handled = true;
                break;
            case Key.Space:
                TogglePlayback();
                e.Handled = true;
                break;
            case Key.B when !ctrl:
                ToggleBoxSelectMode();
                e.Handled = true;
                break;
            case Key.W when !ctrl:
                SetGizmoMode(1);
                e.Handled = true;
                break;
            case Key.E when !ctrl:
                SetGizmoMode(0);
                e.Handled = true;
                break;
            case Key.R when !ctrl:
                SetGizmoMode(2);
                e.Handled = true;
                break;
            case Key.F:
                FocusActiveBone();
                e.Handled = true;
                break;
            case Key.D when ctrl:
                if (_session.DuplicateSelectedKeys() > 0) RefreshAll();
                e.Handled = true;
                break;
            case Key.A when ctrl:
                if (_session.SelectAllKeys() > 0) OnSelectionChanged();
                e.Handled = true;
                break;
            case Key.C when ctrl:
                CopySelected();
                e.Handled = true;
                break;
            case Key.V when ctrl:
                if (shift) PasteToActiveRow();
                else PasteAtCursor();
                e.Handled = true;
                break;
            case Key.Z when ctrl:
                if (shift) Redo();
                else Undo();
                e.Handled = true;
                break;
            case Key.Y when ctrl:
                Redo();
                e.Handled = true;
                break;
            case Key.Left:
                MoveCursor(-1);
                e.Handled = true;
                break;
            case Key.Right:
                MoveCursor(1);
                e.Handled = true;
                break;
            case Key.Home:
                _session.SetCurrentFrame(0);
                Sheet.RefreshVisual();
                UpdateFrameBox();
                UpdatePreviewTime();
                UpdateGhosts();
                SyncPropertyRowValues();
                e.Handled = true;
                break;
            case Key.End:
                _session.SetCurrentFrame(_session.LastFrame);
                Sheet.RefreshVisual();
                UpdateFrameBox();
                UpdatePreviewTime();
                UpdateGhosts();
                SyncPropertyRowValues();
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ Muscle Groups Assistant

    private void BuildMuscleAssistant()
    {
        var sliderStyle = (Style)FindResource("SliderStyle");
        foreach (var def in MuscleGroups.Controls)
        {
            StackPanel parent = def.Group == MuscleGroups.Upper ? MuscleUpperList
                : def.Group == MuscleGroups.Lower ? MuscleLowerList
                : MuscleHandsList;
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            var label = new TextBlock
            {
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            var slider = new Slider
            {
                Style = sliderStyle,
                Minimum = -2,
                Maximum = 2,
                Value = 0,
                SmallChange = 0.1,
                LargeChange = 0.5,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T("yoink.editor.muscle.range.tip")
            };
            ToolTipService.SetInitialShowDelay(slider, 500);
            Grid.SetColumn(slider, 1);
            var valueText = new TextBlock
            {
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
                Text = "0°"
            };
            valueText.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
            Grid.SetColumn(valueText, 2);
            var captured = def;
            slider.ValueChanged += (_, e) => OnMuscleSliderChanged(captured, slider, valueText, e.NewValue);
            slider.PreviewMouseLeftButtonDown += (_, _) => BeginMuscleDrag();
            slider.PreviewMouseLeftButtonUp += (_, _) => EndMuscleDrag();
            slider.LostMouseCapture += (_, _) => EndMuscleDrag();
            grid.Children.Add(label);
            grid.Children.Add(slider);
            grid.Children.Add(valueText);
            parent.Children.Add(grid);
            _muscleSliders.Add(new MuscleSliderUi { Def = def, Slider = slider, Label = label, Value = valueText });
            _muscleSliderValues[def.Key] = 0f;
        }
    }

    private string CurrentMuscleGroup() => _muscleTab == 0 ? MuscleGroups.Upper : _muscleTab == 1 ? MuscleGroups.Lower : MuscleGroups.Hands;

    private void OnMuscleTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && int.TryParse(element.Tag?.ToString(), out int tab))
            _muscleTab = Math.Clamp(tab, 0, 3);
        UpdateMuscleTabUi();
    }

    private void UpdateMuscleTabUi()
    {
        if (MuscleUpperPanel == null) return;
        MuscleUpperPanel.Visibility = _muscleTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        MuscleLowerPanel.Visibility = _muscleTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        MuscleHandsPanel.Visibility = _muscleTab == 2 ? Visibility.Visible : Visibility.Collapsed;
        StationToolsPanel.Visibility = _muscleTab == 3 ? Visibility.Visible : Visibility.Collapsed;
        MuscleResetPanel.Visibility = _muscleTab == 3 ? Visibility.Collapsed : Visibility.Visible;
        MuscleNoHumanoidText.Visibility = _muscleTab != 3 && _humanoid.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MuscleTabUpper.IsChecked = _muscleTab == 0;
        MuscleTabLower.IsChecked = _muscleTab == 1;
        MuscleTabHands.IsChecked = _muscleTab == 2;
        MuscleTabTools.IsChecked = _muscleTab == 3;
    }

    private void RefreshMuscleUi()
    {
        UpdateMuscleTabUi();
        foreach (var ui in _muscleSliders)
        {
            bool enabled = _humanoid.Count > 0 && MuscleGroups.MappedNodes(ui.Def, _humanoid).Any();
            ui.Slider.IsEnabled = enabled;
            ui.Label.Opacity = enabled ? 1 : 0.45;
        }
        bool hasHumanoid = _humanoid.Count > 0;
        MuscleUntwistButton.IsEnabled = hasHumanoid;
        MuscleAnklePinCheck.IsEnabled = hasHumanoid;
        MuscleToesPinCheck.IsEnabled = hasHumanoid;
        MuscleResetKeyedButton.IsEnabled = hasHumanoid && _muscleTab != 3;
        MuscleResetReferenceButton.IsEnabled = hasHumanoid && _muscleTab != 3;
    }

    private void BeginMuscleDrag()
    {
        if (_muscleDragActive) return;
        _muscleDragActive = true;
        CaptureMusclePins(false);
        _session.BeginEditGroup();
    }

    private void EndMuscleDrag()
    {
        if (!_muscleDragActive) return;
        _muscleDragActive = false;
        _session.EndEditGroup();
    }

    private void OnMuscleSliderChanged(MuscleControlDef def, Slider slider, TextBlock valueText, double newValue)
    {
        if (_updatingMuscles) return;
        float now = (float)Math.Clamp(newValue, -2.0, 2.0);
        float old = _muscleSliderValues.TryGetValue(def.Key, out float previous) ? previous : 0f;
        _muscleSliderValues[def.Key] = now;
        valueText.Text = $"{now * def.MaxDegrees:0}°";
        if (MathF.Abs(now - old) < 1e-5f) return;
        bool ownGroup = !_muscleDragActive;
        if (ownGroup)
        {
            _session.BeginEditGroup();
            CaptureMusclePins(false);
        }
        ApplyMuscleDelta(def, now - old);
        if (ownGroup) _session.EndEditGroup();
    }

    private MuscleGroupDriver MuscleDriver => _muscleDriver ??= new MuscleGroupDriver(_session, _humanoid);

    private void SyncMusclePinFlags()
    {
        MuscleDriver.PinAnkles = MuscleAnklePinCheck.IsChecked == true;
        MuscleDriver.PinToes = MuscleToesPinCheck.IsChecked == true;
    }

    private void ApplyMuscleDelta(MuscleControlDef def, float delta)
    {
        if (MathF.Abs(delta) < 1e-5f || _humanoid.Count == 0) return;
        SyncMusclePinFlags();
        if (MuscleDriver.Apply(def, delta)) RefreshAll();
    }

    private void CaptureMusclePins(bool clear)
    {
        SyncMusclePinFlags();
        MuscleDriver.CapturePins(clear);
    }

    private void OnMusclePinChanged(object sender, RoutedEventArgs e) => CaptureMusclePins(true);

    private void ResetMuscleSliders(string? group = null)
    {
        _updatingMuscles = true;
        try
        {
            foreach (var ui in _muscleSliders)
            {
                if (group != null && ui.Def.Group != group) continue;
                ui.Slider.Value = 0;
                ui.Value.Text = "0°";
                _muscleSliderValues[ui.Def.Key] = 0f;
            }
        }
        finally
        {
            _updatingMuscles = false;
        }
    }

    private IEnumerable<int> ActiveMuscleBones()
    {
        string group = CurrentMuscleGroup();
        return MuscleGroups.Controls.Where(c => c.Group == group)
            .SelectMany(c => MuscleGroups.MappedNodes(c, _humanoid)).Distinct();
    }

    private void OnMuscleResetKeyedClick(object sender, RoutedEventArgs e) => ResetMusclePose(false);
    private void OnMuscleResetReferenceClick(object sender, RoutedEventArgs e) => ResetMusclePose(true);

    private void ResetMusclePose(bool referencePose)
    {
        if (_muscleTab == 3 || _humanoid.Count == 0) return;
        string group = CurrentMuscleGroup();
        _session.ResetPoseBones(ActiveMuscleBones(), referencePose);
        ResetMuscleSliders(group);
        if (group == MuscleGroups.Lower) CaptureMusclePins(true);
        SetStationMessage(Loc.T(referencePose ? "yoink.editor.muscle.reset.reference.done" : "yoink.editor.muscle.reset.keyed.done"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnMuscleUntwistClick(object sender, RoutedEventArgs e)
    {
        int Get(HumanBoneId id) => _humanoid.TryGetValue(id, out int node) ? node : -1;
        int changed = _session.UntwistLowerLegs(Get(HumanBoneId.LeftUpperLeg), Get(HumanBoneId.LeftLowerLeg),
            Get(HumanBoneId.RightUpperLeg), Get(HumanBoneId.RightLowerLeg));
        SetStationMessage(Loc.T(changed > 0 ? "yoink.editor.muscle.untwist.done" : "yoink.editor.muscle.untwist.none"));
        if (changed > 0)
        {
            ResetMuscleSliders(MuscleGroups.Lower);
            CaptureMusclePins(true);
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ Curve key double click

    private void OnCurveKeyDoubleClicked(AnimationKeyRef keyRef)
    {
        var keys = _session.GetCurveKeys(keyRef.NodeIndex, keyRef.Kind);
        var key = keys?.FirstOrDefault(k => _session.FrameOfTime(k.Time) == keyRef.Frame);
        if (key == null) return;
        var row = _rows.FirstOrDefault(r => r.NodeIndex == keyRef.NodeIndex && r.Kind == keyRef.Kind);
        string bone = row?.NodeName ?? (_previewScene != null && keyRef.NodeIndex >= 0 && keyRef.NodeIndex < _previewScene.Nodes.Count
            ? _previewScene.Nodes[keyRef.NodeIndex].Name : $"#{keyRef.NodeIndex}");
        char axisChar = _curveAxis == 0 ? 'X' : _curveAxis == 1 ? 'Y' : 'Z';
        string header = $"{bone} · {KindLabel(keyRef.Kind)} · {axisChar}";
        bool editTangents = _session.GetTangentMode(keyRef) != null;
        double tps = Math.Max(1e-9, _session.TicksPerSecond);
        float inTangent = editTangents ? EffectiveTangent(key, false, _curveAxis) * (float)tps : 0f;
        float outTangent = editTangents ? EffectiveTangent(key, true, _curveAxis) * (float)tps : 0f;
        var occupied = keys!.Select(k => _session.FrameOfTime(k.Time)).Where(f => f != keyRef.Frame).ToList();
        bool defaultWeights = _session.GetTangentMode(keyRef) is CurveTangentMode.Linear or CurveTangentMode.Step;
        float inWeight = defaultWeights ? AnimationEditSession.DefaultWeight : SafeWeight(key.InWeight);
        float outWeight = defaultWeights ? AnimationEditSession.DefaultWeight : SafeWeight(key.OutWeight);
        var window = new CurveKeyWindow(header, keyRef.Frame, Axis(key.Value, _curveAxis), inTangent, outTangent,
            inWeight, outWeight, editTangents, _session.LastFrame, occupied) { Owner = this };
        if (window.ShowDialog() != true || window.Result is not { } result) return;
        if (!_session.TryApplyKeyEdit(keyRef, result.Frame, _curveAxis, result.Value,
            result.InTangent, result.OutTangent, result.InWeight, result.OutWeight, editTangents, out _))
        {
            RefreshStationUi();
            return;
        }
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    // ------------------------------------------------------------------ Tool station

    private void RefreshStationLanguage()
    {
        StationTitleText.Text = Loc.T("yoink.editor.station.title");
        MuscleTabUpperText.Text = Loc.T("yoink.editor.muscle.tab.upper");
        MuscleTabLowerText.Text = Loc.T("yoink.editor.muscle.tab.lower");
        MuscleTabHandsText.Text = Loc.T("yoink.editor.muscle.tab.hands");
        MuscleTabToolsText.Text = Loc.T("yoink.editor.muscle.tab.tools");
        MuscleNoHumanoidText.Text = Loc.T("yoink.editor.muscle.noHumanoid");
        MuscleUntwistText.Text = Loc.T("yoink.editor.muscle.untwist");
        ToolTipService.SetToolTip(MuscleUntwistButton, Loc.T("yoink.editor.muscle.untwist.tip"));
        MuscleAnklePinText.Text = Loc.T("yoink.editor.muscle.pin.ankle");
        ToolTipService.SetToolTip(MuscleAnklePinCheck, Loc.T("yoink.editor.muscle.pin.ankle.tip"));
        MuscleToesPinText.Text = Loc.T("yoink.editor.muscle.pin.toes");
        ToolTipService.SetToolTip(MuscleToesPinCheck, Loc.T("yoink.editor.muscle.pin.toes.tip"));
        MuscleResetKeyedText.Text = Loc.T("yoink.editor.muscle.reset.keyed");
        ToolTipService.SetToolTip(MuscleResetKeyedButton, Loc.T("yoink.editor.muscle.reset.keyed.tip"));
        MuscleResetReferenceText.Text = Loc.T("yoink.editor.muscle.reset.reference");
        ToolTipService.SetToolTip(MuscleResetReferenceButton, Loc.T("yoink.editor.muscle.reset.reference.tip"));
        foreach (var ui in _muscleSliders)
        {
            ui.Label.Text = Loc.T(ui.Def.LocKey);
            ToolTipService.SetToolTip(ui.Slider, $"{Loc.T(ui.Def.LocKey)} · {Loc.T("yoink.editor.muscle.range.tip")}");
        }
        StationClipTitle.Text = Loc.T("yoink.editor.station.clip");
        StationClipHint.Text = Loc.T("yoink.editor.station.clip.hint");
        ClipNewText.Text = Loc.T("yoink.editor.station.new");
        ClipDupText.Text = Loc.T("yoink.editor.station.duplicate");
        ClipDeleteText.Text = Loc.T("yoink.editor.station.delete");
        ClipRenameText.Text = Loc.T("yoink.editor.station.rename");
        ToolTipService.SetToolTip(ClipNameBox, Loc.T("yoink.editor.station.name.tip"));
        StationLayerTitle.Text = Loc.T("yoink.editor.station.layers");
        StationLayerHint.Text = Loc.T("yoink.editor.station.layer.hint");
        LayerOverlayText.Text = Loc.T("yoink.editor.station.layer.overlay");
        ToolTipService.SetToolTip(LayerOverlayButton, Loc.T("yoink.editor.station.layer.overlay.tip"));
        LayerAdditiveText.Text = Loc.T("yoink.editor.station.layer.additive");
        ToolTipService.SetToolTip(LayerAdditiveButton, Loc.T("yoink.editor.station.layer.additive.tip"));
        LayerDeleteText.Text = Loc.T("yoink.editor.station.delete");
        ToolTipService.SetToolTip(LayerDeleteButton, Loc.T("yoink.editor.station.layer.delete.tip"));
        LayerWeightLabel.Text = Loc.T("yoink.editor.station.weight");
        LayerAdditiveText2.Text = Loc.T("yoink.editor.station.layer.additiveMode");
        LayerEnabledText.Text = Loc.T("yoink.editor.station.layer.enabled");
        LayerMaskText.Text = Loc.T("yoink.editor.station.layer.mask");
        ToolTipService.SetToolTip(LayerMaskButton, Loc.T("yoink.editor.station.layer.mask.tip"));
        LayerMaskClearText.Text = Loc.T("yoink.editor.station.layer.maskClear");
        ToolTipService.SetToolTip(LayerMaskClearButton, Loc.T("yoink.editor.station.layer.maskClear.tip"));
        StationEventTitle.Text = Loc.T("yoink.editor.station.events");
        StationEventsHint.Text = Loc.T("yoink.editor.station.events.hint");
        EventFieldsLabel.Text = Loc.T("yoink.editor.station.event.fields");
        EventListLabel.Text = Loc.T("yoink.editor.station.event.list");
        EventAddText.Text = Loc.T("yoink.editor.station.event.add");
        EventGoText.Text = Loc.T("yoink.editor.station.go");
        EventDeleteText.Text = Loc.T("yoink.editor.station.delete");
        ToolTipService.SetToolTip(EventNameBox, Loc.T("yoink.editor.station.event.name.tip"));
        ToolTipService.SetToolTip(EventDataBox, Loc.T("yoink.editor.station.event.data.tip"));
        MarkerAddText.Text = Loc.T("yoink.editor.station.marker.add");
        MarkerFieldsLabel.Text = Loc.T("yoink.editor.station.marker.fields");
        MarkerListLabel.Text = Loc.T("yoink.editor.station.marker.list");
        MarkerGoText.Text = Loc.T("yoink.editor.station.go");
        MarkerDeleteText.Text = Loc.T("yoink.editor.station.delete");
        ToolTipService.SetToolTip(MarkerNameBox, Loc.T("yoink.editor.station.marker.name.tip"));
        ToolTipService.SetToolTip(MarkerNoteBox, Loc.T("yoink.editor.station.marker.note.tip"));
        StationFootTitle.Text = Loc.T("yoink.editor.station.foot");
        StationFootHint.Text = Loc.T("yoink.editor.station.foot.hint");
        GroundYLabel.Text = Loc.T("yoink.editor.station.groundY");
        FootPinText.Text = Loc.T("yoink.editor.station.foot.pin");
        FootApplyText.Text = Loc.T("yoink.editor.station.foot.apply");
        ToolTipService.SetToolTip(FootApplyButton, Loc.T("yoink.editor.station.foot.apply.tip"));
        FootClearText.Text = Loc.T("yoink.editor.station.foot.clear");
        StationConstraintTitle.Text = Loc.T("yoink.editor.station.constraints");
        StationConstraintHint.Text = Loc.T("yoink.editor.station.constraints.hint");
        ConstraintNewLabel.Text = Loc.T("yoink.editor.station.constraint.new");
        ConstraintListLabel.Text = Loc.T("yoink.editor.station.constraint.list");
        ConstraintAddText.Text = Loc.T("yoink.editor.station.add");
        ConstraintToggleText.Text = Loc.T("yoink.editor.station.toggle");
        ConstraintDeleteText.Text = Loc.T("yoink.editor.station.delete");
        StationToolsTitle.Text = Loc.T("yoink.editor.station.tools");
        StationToolsHint.Text = Loc.T("yoink.editor.station.tools.hint");
        RootLabel.Text = Loc.T("yoink.editor.station.root");
        RootExtractText.Text = Loc.T("yoink.editor.station.root.extract");
        ToolTipService.SetToolTip(RootExtractButton, Loc.T("yoink.editor.station.root.extract.tip"));
        SimplifyLevelLabel.Text = Loc.T("yoink.editor.station.simplify.level");
        ToolTipService.SetToolTip(SimplifyLevelSlider, Loc.T("yoink.editor.station.simplify.level.tip"));
        SimplifyPercentText.Text = $"{Math.Round(SimplifyLevelSlider.Value):0}%";
        SimplifyText.Text = Loc.T("yoink.editor.station.simplify");
        ToolTipService.SetToolTip(SimplifyButton, Loc.T("yoink.editor.station.simplify.tip"));
        SimplifyProtectFeetText.Text = Loc.T("yoink.editor.station.simplify.protectFeet");
        ToolTipService.SetToolTip(SimplifyProtectFeetCheck, Loc.T("yoink.editor.station.simplify.protectFeet.tip"));
        SimplifyProtectFeetCheck.IsChecked = _simplifyProtectFeet;
        SimplifyIkNote.Text = Loc.T("yoink.editor.station.simplify.ikNote");
        ToolTipService.SetToolTip(SimplifyIkNote, Loc.T("yoink.editor.station.simplify.ikNote.tip"));
        ResampleText.Text = Loc.T("yoink.editor.station.resample");
        ToolTipService.SetToolTip(ResampleButton, Loc.T("yoink.editor.station.resample.tip"));
        ReferenceLabel.Text = Loc.T("yoink.editor.station.reference");
        ReferenceToggleText.Text = Loc.T("yoink.editor.station.reference.show");
        ToolTipService.SetToolTip(ReferenceToggle, Loc.T("yoink.editor.station.reference.show.tip"));
        HideNonDeformText.Text = Loc.T("yoink.editor.station.hideNonDeform");
        ToolTipService.SetToolTip(HideNonDeformCheck, Loc.T("yoink.editor.station.hideNonDeform.tip"));
    }

    private int StationActiveNode()
    {
        if (_pickedBone >= 0) return _pickedBone;
        if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count) return _rows[_curveRowIndex].NodeIndex;
        return _rows.Count > 0 ? _rows[0].NodeIndex : -1;
    }

    private AnimationData? SelectedReferenceClip()
    {
        int index = _referenceIndex - 1;
        return index >= 0 && index < _referenceClips.Count ? _referenceClips[index] : null;
    }

    private void RefreshStationUi()
    {
        if (StationTitleText == null) return;
        _updatingStation = true;
        try
        {
            ClipCombo.ItemsSource = _session.Clips.Select((c, i) => $"{i + 1}. {c.Name}").ToList();
            ClipCombo.SelectedIndex = _session.ActiveClipIndex;
            ClipNameBox.Text = _session.Animation.Name;
            ClipDeleteButton.IsEnabled = _session.Clips.Count > 1;

            var layerItems = new List<string> { Loc.T("yoink.editor.station.layer.base") };
            foreach (var layer in _session.Layers)
            {
                string suffix = layer.Blend == AnimationLayerBlend.Additive ? " +" : "";
                if (!layer.Enabled) suffix += " (off)";
                layerItems.Add(layer.Name + suffix);
            }
            LayerCombo.ItemsSource = layerItems;
            LayerCombo.SelectedIndex = _session.ActiveLayerIndex + 1;
            bool hasLayer = _session.ActiveLayerIndex >= 0 && _session.ActiveLayerIndex < _session.Layers.Count;
            var activeLayer = hasLayer ? _session.Layers[_session.ActiveLayerIndex] : null;
            LayerWeightBox.IsEnabled = hasLayer;
            LayerAdditiveCheck.IsEnabled = hasLayer;
            LayerEnabledCheck.IsEnabled = hasLayer;
            LayerDeleteButton.IsEnabled = hasLayer;
            LayerMaskButton.IsEnabled = hasLayer;
            LayerMaskClearButton.IsEnabled = hasLayer && activeLayer!.MaskNodes.Count > 0;
            LayerWeightBox.Text = activeLayer == null ? "" : activeLayer.Weight.ToString("0.##", CultureInfo.InvariantCulture);
            LayerAdditiveCheck.IsChecked = activeLayer?.Blend == AnimationLayerBlend.Additive;
            LayerEnabledCheck.IsChecked = activeLayer?.Enabled ?? true;
            LayerMaskInfoText.Text = activeLayer == null
                ? ""
                : activeLayer.MaskNodes.Count == 0
                    ? Loc.T("yoink.editor.station.layer.maskAll")
                    : Loc.F("yoink.editor.station.layer.maskCount", activeLayer.MaskNodes.Count);

            int eventIndex = EventCombo.SelectedIndex;
            EventCombo.ItemsSource = _session.Events
                .Select(e => $"{e.Time:0.##}s · {e.Name}{(e.Data.Length > 0 ? " · " + e.Data : "")}").ToList();
            EventCombo.SelectedIndex = _session.Events.Count == 0 ? -1 : Math.Clamp(eventIndex, 0, _session.Events.Count - 1);
            int markerIndex = MarkerCombo.SelectedIndex;
            MarkerCombo.ItemsSource = _session.Markers
                .Select(m => $"{m.Time:0.##}s · {m.Name}{(m.Note.Length > 0 ? " · " + m.Note : "")}").ToList();
            MarkerCombo.SelectedIndex = _session.Markers.Count == 0 ? -1 : Math.Clamp(markerIndex, 0, _session.Markers.Count - 1);

            if (ConstraintKindCombo.ItemsSource == null)
            {
                ConstraintKindCombo.ItemsSource = new[]
                {
                    Loc.T("yoink.editor.station.constraint.lookAt"),
                    Loc.T("yoink.editor.station.constraint.copyRot"),
                    Loc.T("yoink.editor.station.constraint.twoBone")
                };
                ConstraintKindCombo.SelectedIndex = 0;
            }
            if (_previewScene != null && (ConstraintTargetCombo.ItemsSource == null || ((IList<string>)ConstraintTargetCombo.ItemsSource).Count != _previewScene.Nodes.Count))
            {
                ConstraintTargetCombo.ItemsSource = _previewScene.Nodes.Select((n, i) => string.IsNullOrWhiteSpace(n.Name) ? $"#{i}" : n.Name).ToList();
                int active = StationActiveNode();
                ConstraintTargetCombo.SelectedIndex = active >= 0 && active < _previewScene.Nodes.Count ? active : 0;
            }
            int constraintIndex = ConstraintCombo.SelectedIndex;
            ConstraintCombo.ItemsSource = _session.Constraints.Select(ConstraintLabel).ToList();
            ConstraintCombo.SelectedIndex = _session.Constraints.Count == 0 ? -1 : Math.Clamp(constraintIndex, 0, _session.Constraints.Count - 1);
            ConstraintToggleButton.IsEnabled = _session.Constraints.Count > 0;
            ConstraintDeleteButton.IsEnabled = _session.Constraints.Count > 0;

            _referenceClips.Clear();
            _referenceClips.AddRange(_session.Clips);
            foreach (var clip in _session.GeneratedClips) _referenceClips.Add(clip);
            var refItems = new List<string> { Loc.T("yoink.editor.station.reference.none") };
            refItems.AddRange(_referenceClips.Select(c => c.Name));
            ReferenceCombo.ItemsSource = refItems;
            _referenceIndex = Math.Clamp(_referenceIndex, 0, _referenceClips.Count);
            ReferenceCombo.SelectedIndex = _referenceIndex;

            HideNonDeformCheck.IsChecked = _session.HideNonDeformBones;
            RootInfoText.Text = Loc.F("yoink.editor.station.root.info", _session.GeneratedClips.Count);
            if (SimplifyProtectFeetCheck != null) SimplifyProtectFeetCheck.IsChecked = _simplifyProtectFeet;
            SimplifyIkNote.Visibility = _session.HasIkSimplifyDrivenBones ? Visibility.Visible : Visibility.Collapsed;
            int node = StationActiveNode();
            string bone = node >= 0 && _previewScene != null && node < _previewScene.Nodes.Count ? _previewScene.Nodes[node].Name : Loc.T("yoink.editor.pose.nobone");
            StationContextText.Text = _session.SelectedKeys.Count > 0
                ? $"{bone} · {Loc.F("yoink.editor.selection", _session.SelectedKeys.Count)}"
                : bone;
            RefreshMuscleUi();
            StationStatusText.Text = _stationMessage;
        }
        finally
        {
            _updatingStation = false;
        }
        RefreshExtrasUi();
    }

    private string ConstraintLabel(AnimationConstraintData c)
    {
        string kind = c.Kind switch
        {
            AnimationConstraintKind.LookAt => Loc.T("yoink.editor.station.constraint.lookAt"),
            AnimationConstraintKind.CopyRotation => Loc.T("yoink.editor.station.constraint.copyRot"),
            _ => Loc.T("yoink.editor.station.constraint.twoBone")
        };
        string node = _previewScene != null && c.NodeIndex >= 0 && c.NodeIndex < _previewScene.Nodes.Count ? _previewScene.Nodes[c.NodeIndex].Name : $"#{c.NodeIndex}";
        string target = c.TargetNode >= 0 && _previewScene != null && c.TargetNode < _previewScene.Nodes.Count ? _previewScene.Nodes[c.TargetNode].Name : $"({c.TargetPosition.X:0.#},{c.TargetPosition.Y:0.#},{c.TargetPosition.Z:0.#})";
        return $"{(c.Enabled ? "●" : "○")} {kind} · {node} → {target} · {c.Weight:0.##}";
    }

    private void SetStationMessage(string message) => _stationMessage = message;

    private void OnClipComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingStation) return;
        int index = ClipCombo.SelectedIndex;
        if (index < 0 || index == _session.ActiveClipIndex) return;
        _session.SelectClip(index);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage("");
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private string NewClipName(string prefix)
    {
        int n = _session.Clips.Count + 1;
        string name;
        do name = $"{prefix} {n++}";
        while (_session.Clips.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)));
        return name;
    }

    private void OnClipNewClick(object sender, RoutedEventArgs e)
    {
        _session.AddClip(NewClipName(Loc.T("yoink.editor.station.newName")), true);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.T("yoink.editor.station.clip.added"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnClipDupClick(object sender, RoutedEventArgs e)
    {
        _session.AddClip(NewClipName(Loc.T("yoink.editor.station.dupName")), true);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.T("yoink.editor.station.clip.added"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnClipRenameClick(object sender, RoutedEventArgs e)
    {
        if (_session.RenameClip(_session.ActiveClipIndex, ClipNameBox.Text))
        {
            SetStationMessage(Loc.T("yoink.editor.station.clip.renamed"));
            RefreshAll();
        }
    }

    private void OnClipDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.DeleteClip(_session.ActiveClipIndex)) return;
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.T("yoink.editor.station.clip.deleted"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnLayerComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingStation) return;
        int index = LayerCombo.SelectedIndex - 1;
        if (index == _session.ActiveLayerIndex) return;
        _session.SetActiveLayer(index);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage("");
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void AddLayer(bool additive)
    {
        string prefix = Loc.T(additive ? "yoink.editor.station.layer.additiveName" : "yoink.editor.station.layer.overlayName");
        int n = _session.Layers.Count + 1;
        string name;
        do name = $"{prefix} {n++}";
        while (_session.Layers.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)));
        _session.AddLayer(name, additive, true);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.T("yoink.editor.station.layer.added"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnLayerOverlayClick(object sender, RoutedEventArgs e) => AddLayer(false);
    private void OnLayerAdditiveClick(object sender, RoutedEventArgs e) => AddLayer(true);

    private void OnLayerDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.RemoveLayer(_session.ActiveLayerIndex)) return;
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.T("yoink.editor.station.layer.deleted"));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnLayerOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingStation) return;
        int index = _session.ActiveLayerIndex;
        if (index < 0) return;
        _session.SetLayerAdditive(index, LayerAdditiveCheck.IsChecked == true);
        _session.SetLayerEnabled(index, LayerEnabledCheck.IsChecked == true);
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnLayerWeightGotFocus(object sender, RoutedEventArgs e) => LayerWeightBox.SelectAll();
    private void OnLayerWeightLostFocus(object sender, RoutedEventArgs e) => CommitLayerWeight();
    private void OnLayerWeightKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitLayerWeight(); e.Handled = true; }
        else if (e.Key == Key.Escape) { RefreshStationUi(); e.Handled = true; }
    }

    private void CommitLayerWeight()
    {
        if (_updatingStation) return;
        int index = _session.ActiveLayerIndex;
        if (index < 0) return;
        if (float.TryParse(LayerWeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float weight) && float.IsFinite(weight))
            _session.SetLayerWeight(index, weight);
        RefreshAll();
    }

    private void OnLayerMaskClick(object sender, RoutedEventArgs e)
    {
        int index = _session.ActiveLayerIndex;
        if (index < 0) return;
        var nodes = new HashSet<int>();
        foreach (int rowIndex in _selectedPropertyRows)
            if (rowIndex >= 0 && rowIndex < _rows.Count) nodes.Add(_rows[rowIndex].NodeIndex);
        if (nodes.Count == 0)
        {
            int node = StationActiveNode();
            if (node >= 0) nodes.Add(node);
        }
        _session.SetLayerMask(index, nodes);
        SetStationMessage(Loc.F("yoink.editor.station.layer.maskSet", nodes.Count));
        RefreshAll();
    }

    private void OnLayerMaskClearClick(object sender, RoutedEventArgs e)
    {
        int index = _session.ActiveLayerIndex;
        if (index < 0) return;
        _session.SetLayerMask(index, Array.Empty<int>());
        SetStationMessage(Loc.T("yoink.editor.station.layer.maskCleared"));
        RefreshAll();
    }

    private void OnEventAddClick(object sender, RoutedEventArgs e)
    {
        double time = _session.CurrentFrame / Math.Max(1.0, _session.Fps);
        _session.AddEvent(EventNameBox.Text, time, EventDataBox.Text);
        SetStationMessage(Loc.T("yoink.editor.station.event.added"));
        RefreshAll();
        Sheet.Refresh();
    }

    private void OnEventGoClick(object sender, RoutedEventArgs e)
    {
        int index = EventCombo.SelectedIndex;
        if (index < 0 || index >= _session.Events.Count) return;
        _session.SetCurrentFrame((int)Math.Round(_session.Events[index].Time * _session.Fps));
        Sheet.Refresh();
        UpdateFrameBox();
        UpdatePreviewTime();
        UpdateGhosts();
    }

    private void OnEventDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.RemoveEvent(EventCombo.SelectedIndex)) return;
        SetStationMessage(Loc.T("yoink.editor.station.event.deleted"));
        RefreshAll();
        Sheet.Refresh();
    }

    private void OnMarkerAddClick(object sender, RoutedEventArgs e)
    {
        double time = _session.CurrentFrame / Math.Max(1.0, _session.Fps);
        _session.AddMarker(MarkerNameBox.Text, time, MarkerNoteBox.Text);
        SetStationMessage(Loc.T("yoink.editor.station.marker.added"));
        RefreshAll();
        Sheet.Refresh();
    }

    private void OnMarkerGoClick(object sender, RoutedEventArgs e)
    {
        int index = MarkerCombo.SelectedIndex;
        if (index < 0 || index >= _session.Markers.Count) return;
        _session.SetCurrentFrame((int)Math.Round(_session.Markers[index].Time * _session.Fps));
        Sheet.Refresh();
        UpdateFrameBox();
        UpdatePreviewTime();
        UpdateGhosts();
    }

    private void OnMarkerDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.RemoveMarker(MarkerCombo.SelectedIndex)) return;
        SetStationMessage(Loc.T("yoink.editor.station.marker.deleted"));
        RefreshAll();
        Sheet.Refresh();
    }

    private void OnRootExtractClick(object sender, RoutedEventArgs e)
    {
        int preferred = -1;
        int node = StationActiveNode();
        if (node >= 0)
        {
            var channel = _session.Animation.Channels.FirstOrDefault(c => c.NodeIndex == node);
            if (channel != null && channel.PositionKeys.Length > 0) preferred = node;
        }
        var clip = _session.ExtractRootMotion(preferred);
        SetStationMessage(clip == null ? Loc.T("yoink.editor.station.root.none") : Loc.F("yoink.editor.station.root.done", clip.Name));
        if (clip != null)
        {
            _selectedPropertyRows.Clear();
            _curveRowIndex = -1;
            _pickedBone = -1;
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
        }
        else RefreshStationUi();
    }

    private void OnFootApplyClick(object sender, RoutedEventArgs e)
    {
        float groundY = 0f;
        if (float.TryParse(GroundYBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed)) groundY = parsed;
        int solved = _session.PutFeetOnGround(groundY, FootPinCheck.IsChecked == true);
        SetStationMessage(solved > 0 ? Loc.F("yoink.editor.station.foot.done", solved) : Loc.T("yoink.editor.station.foot.none"));
        UpdateFootContacts();
        RefreshAll();
        Sheet.Refresh();
    }

    private void OnFootClearClick(object sender, RoutedEventArgs e)
    {
        int cleared = _session.ClearPins();
        SetStationMessage(Loc.F("yoink.editor.station.foot.cleared", cleared));
        UpdateFootContacts();
        RefreshStationUi();
    }

    private void OnConstraintAddClick(object sender, RoutedEventArgs e)
    {
        int node = StationActiveNode();
        if (node < 0)
        {
            SetStationMessage(Loc.T("yoink.editor.station.constraint.needBone"));
            RefreshStationUi();
            return;
        }
        var kind = (AnimationConstraintKind)Math.Clamp(ConstraintKindCombo.SelectedIndex, 0, 2);
        int target = ConstraintTargetCombo.SelectedIndex;
        float weight = 1f;
        if (float.TryParse(ConstraintWeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed)) weight = parsed;
        string name = _previewScene != null && node < _previewScene.Nodes.Count ? _previewScene.Nodes[node].Name : $"#{node}";
        int index = _session.AddConstraint(kind, node, name);
        if (index >= 0) _session.UpdateConstraint(index, kind, node, target, Vector3.Zero, weight, true);
        SetStationMessage(Loc.T("yoink.editor.station.constraint.added"));
        RefreshAll();
    }

    private void OnConstraintToggleClick(object sender, RoutedEventArgs e)
    {
        int index = ConstraintCombo.SelectedIndex;
        if (index < 0 || index >= _session.Constraints.Count) return;
        var c = _session.Constraints[index];
        bool nowEnabled = !c.Enabled;
        _session.UpdateConstraint(index, c.Kind, c.NodeIndex, c.TargetNode, c.TargetPosition, c.Weight, nowEnabled);
        SetStationMessage(Loc.T(nowEnabled ? "yoink.editor.station.constraint.on" : "yoink.editor.station.constraint.off"));
        RefreshAll();
    }

    private void OnConstraintDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.RemoveConstraint(ConstraintCombo.SelectedIndex)) return;
        SetStationMessage(Loc.T("yoink.editor.station.constraint.deleted"));
        RefreshAll();
    }

    private void OnSimplifyLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SimplifyPercentText != null) SimplifyPercentText.Text = $"{Math.Round(e.NewValue):0}%";
    }

    private void OnSimplifyProtectFeetClick(object sender, RoutedEventArgs e)
    {
        _simplifyProtectFeet = SimplifyProtectFeetCheck.IsChecked == true;
        _appSettings.AnimationEditorSimplifyProtectFeet = _simplifyProtectFeet;
    }

    /// <summary>Humanoid bones whose keys are kept untouched when feet protection is on.</summary>
    private List<int> SimplifyFeetNodes()
    {
        var nodes = new List<int>();
        HumanBoneId[] ids =
        {
            HumanBoneId.Hips,
            HumanBoneId.LeftUpperLeg, HumanBoneId.LeftLowerLeg, HumanBoneId.LeftFoot, HumanBoneId.LeftToes,
            HumanBoneId.RightUpperLeg, HumanBoneId.RightLowerLeg, HumanBoneId.RightFoot, HumanBoneId.RightToes
        };
        foreach (var id in ids)
            if (_humanoid.TryGetValue(id, out int n) && n >= 0) nodes.Add(n);
        return nodes;
    }

    private void OnSimplifyClick(object sender, RoutedEventArgs e)
    {
        float strength = (float)Math.Clamp(SimplifyLevelSlider.Value / 100.0, 0.0, 1.0);
        bool ikBoost = _session.HasIkSimplifyDrivenBones;
        bool protectFeet = _simplifyProtectFeet;
        List<int>? feetNodes = protectFeet ? SimplifyFeetNodes() : null;
        int preview = _session.PreviewSimplifyCurvesSmart(strength, protectFeet, feetNodes);
        if (preview <= 0)
        {
            SetStationMessage(Loc.T("yoink.editor.station.simplify.none"));
            RefreshStationUi();
            return;
        }
        // Ask before changing the curves and explain what the tooltip says, with the key count.
        int levelPercent = (int)Math.Round(Math.Clamp(SimplifyLevelSlider.Value, 0.0, 100.0));
        string warning = Loc.F("yoink.editor.station.simplify.confirm", levelPercent, preview) + "\n\n" +
            Loc.T("yoink.editor.station.simplify.tip");
        if (protectFeet) warning += "\n\n" + Loc.T("yoink.editor.station.simplify.protectFeet.note");
        if (ikBoost) warning += "\n\n" + Loc.T("yoink.editor.station.simplify.ikNote");
        var answer = MessageBox.Show(this, warning, Loc.T("yoink.editor.station.simplify"),
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
        {
            SetStationMessage(Loc.T("yoink.editor.station.simplify.cancel"));
            RefreshStationUi();
            return;
        }
        int removed = _session.SimplifyCurvesSmart(strength, protectFeet, feetNodes);
        SetStationMessage(Loc.F(ikBoost ? "yoink.editor.station.simplify.done.ik" : "yoink.editor.station.simplify.done", removed));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnResampleClick(object sender, RoutedEventArgs e)
    {
        bool ok = _session.BakeLayers((float)_session.Fps);
        SetStationMessage(Loc.T(ok ? "yoink.editor.station.resample.done" : "yoink.editor.station.resample.none"));
        if (ok)
        {
            _selectedPropertyRows.Clear();
            _curveRowIndex = -1;
            _pickedBone = -1;
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
        }
        else RefreshStationUi();
    }

    private void OnReferenceComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingStation) return;
        _referenceIndex = Math.Clamp(ReferenceCombo.SelectedIndex, 0, _referenceClips.Count);
        UpdateGhosts();
        RefreshCompareScene();
    }

    private void OnReferenceToggle(object sender, RoutedEventArgs e)
    {
        UpdateGhosts();
        RefreshCompareScene();
    }

    private void OnHideNonDeformClick(object sender, RoutedEventArgs e)
    {
        _session.HideNonDeformBones = HideNonDeformCheck.IsChecked == true;
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>Idea 16: diagnostic report of the current clip in a message box.</summary>
    private void OnDiagClick(object sender, RoutedEventArgs e)
    {
        string report = AnimationExportDiagnostics.BuildReport(_session.Animation, _previewScene);
        SetStationMessage(Loc.T("yoink.editor.station.diag.done"));
        RefreshStationUi();
        System.Windows.MessageBox.Show(this, report, Loc.T("yoink.editor.station.diag"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Idea 17: reloads an exported file and compares its poses with the current clip.</summary>
    private void OnVerifyClick(object sender, RoutedEventArgs e)
    {
        if (_previewScene == null)
        {
            SetStationMessage(Loc.T("yoink.editor.station.verify.none"));
            RefreshStationUi();
            return;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("yoink.editor.station.verify"),
            Filter = "FBX (*.fbx)|*.fbx|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var exportedScene = ModelLoader.Load(dlg.FileName);
            var exported = exportedScene.Animations.FirstOrDefault(a => string.Equals(a.Name, _session.Animation.Name, StringComparison.OrdinalIgnoreCase))
                ?? exportedScene.Animations.FirstOrDefault();
            if (exported == null)
            {
                SetStationMessage(Loc.T("yoink.editor.station.verify.noAnim"));
                RefreshStationUi();
                return;
            }
            var result = AnimationExportVerifier.Compare(_session.Animation, _previewScene, exported, exportedScene);
            string message = result.Ok
                ? Loc.F("yoink.editor.station.verify.ok", result.MaxError)
                : Loc.F("yoink.editor.station.verify.bad", result.MaxError, result.WorstBone);
            SetStationMessage(message);
            RefreshStationUi();
            System.Windows.MessageBox.Show(this, message, Loc.T("yoink.editor.station.verify"), MessageBoxButton.OK,
                result.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetStationMessage(Loc.F("yoink.editor.station.verify.error", ex.Message));
            RefreshStationUi();
        }
    }

    // ------------------------------------------------------------------ Window chrome (resize and maximize)

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    private const int WM_GETMINMAXINFO = 0x0024;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
    }

    /// <summary>Constrains the maximized window to the monitor work area so it never covers the taskbar.</summary>
    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            IntPtr monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
                mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
                mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
                mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
                Marshal.StructureToPtr(mmi, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    private void UpdateWindowButtons()
    {
        if (MaxGlyph == null) return;
        MaxGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        ToolTipService.SetToolTip(MinBtn, Loc.T("titlebar.minimize"));
        ToolTipService.SetToolTip(MaxBtn, Loc.T(WindowState == WindowState.Maximized ? "titlebar.restore" : "titlebar.maximize"));
        ToolTipService.SetToolTip(CloseBtn, Loc.T("yoink.close"));
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
