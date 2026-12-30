using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

/// <summary>Yoink window: retargets humanoid animations from a source model onto a target model, lets the user test and remove added takes, and exports the result as FBX.</summary>
public partial class YoinkWindow : Window
{
    private sealed class BoneOption
    {
        public int NodeIndex { get; init; } = -1;
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private sealed class AnimItem
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
        public double Duration { get; init; }
        public SourceEntry? Source { get; init; }
        public string SourceLabel { get; init; } = "";
        public override string ToString() => SourceLabel.Length == 0
            ? $"{Name} ({Duration:0.0}s)"
            : $"{Name} ({Duration:0.0}s) · {SourceLabel}";
    }

    /// <summary>One loaded source model with its animations and its own bone mapping to the target.</summary>
    private sealed class SourceEntry
    {
        public ModelScene Scene { get; init; } = null!;
        public string Path { get; init; } = "";
        public Dictionary<HumanBoneId, int> Map { get; } = new();
        public int ShapeAssigned { get; set; }
    }

    private sealed class SourceListItem
    {
        public SourceEntry Entry { get; init; } = null!;
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private sealed class TargetAnimItem
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
        public double Duration { get; init; }
        public bool Added { get; init; }
        /// <summary>True for an added take that changed since it was last exported.</summary>
        public bool NeedsExport { get; init; }
        public string? ToolTip { get; init; }
        public override string ToString()
        {
            string tag = Loc.T(Added ? "yoink.targetAnims.added" : "yoink.targetAnims.original");
            string mark = Added && NeedsExport ? "● " : "";
            return $"{mark}{Name} ({Duration:0.0}s) · {tag}";
        }
    }

    /// <summary>An animation taken from the source and retargeted onto the target. Can be removed at any time.</summary>
    private sealed class AddedTake
    {
        public SourceEntry? Source { get; init; }
        public int SourceIndex { get; init; }
        public string Name { get; set; } = "";
        public AnimationData Animation { get; set; } = null!;
        public double Speed { get; set; } = 1;
        public double TrimStart { get; set; }
        public double TrimEnd { get; set; }
        public bool Loop { get; set; }
        public int Repetitions { get; set; } = 1;
        public double TimeOffset { get; set; }
        public Vector3 RootOffset { get; set; } = Vector3.Zero;
        /// <summary>True until this take is exported completely.</summary>
        public bool NeedsExport { get; set; } = true;
    }

    private sealed class BlendItem
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private sealed class MappingRow
    {
        public HumanBoneId Bone;
        public ComboBox TargetCombo = null!;
        public ComboBox SourceCombo = null!;
        public Border RowBorder = null!;
    }

    /// <summary>Snapshot of the mapping and added takes, used by Ctrl+Z.</summary>
    private sealed class UndoState
    {
        public Dictionary<HumanBoneId, int> TargetMap = new();
        public Dictionary<HumanBoneId, int> SourceMap = new();
        public List<AddedTake> Takes = new();
        public int SelectedIndex = -1;
        public string? SelectedName;
        /// <summary>Deep copies of edited target animations (index in _originalAnims) restored by Ctrl+Z.</summary>
        public List<(int Index, AnimationData Copy)> OriginalClones = new();
    }

    internal sealed class ModeOption
    {
        public string Value { get; init; } = "all";
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private readonly AppSettings _appSettings;
    private readonly RenderBackend _backend;
    private readonly ViewportHost _preview;
    private ModelScene? _target;
    private readonly List<SourceEntry> _sources = new();
    private SourceEntry? _activeSource;
    private ModelScene? _source => _activeSource?.Scene;
    private readonly List<AnimationData> _originalAnims = new();
    private readonly List<AddedTake> _addedTakes = new();
    private AddedTake? _draft; // source take shown only in the preview; never added nor exported
    private AddedTake? _syncTake; // retargeted source animation shown on the target while Sync is on; never added nor exported
    private int _mappingVersion;
    private int _syncTakeVersion = -1;
    private readonly Dictionary<HumanBoneId, int> _targetMap = new();
    private readonly Dictionary<HumanBoneId, int> _emptySourceMap = new();
    private Dictionary<HumanBoneId, int> _sourceMap => _activeSource?.Map ?? _emptySourceMap;
    private readonly List<MappingRow> _rows = new();
    private List<BoneOption> _targetOptions = new();
    private List<BoneOption> _sourceOptions = new();
    private List<AnimItem> _animItems = new();
    private bool _updatingMapping;
    private bool _suppressBoneSelection;
    private bool _updatingTargetList;
    private bool _targetAttached;
    private bool _pendingPreview;
    private int _pendingPreviewIndex = -1;
    private bool _pendingPreviewPlay;
    private readonly ViewportHost _sourcePreview;
    private bool _sourceAttached;
    private bool _pendingSourcePreview;
    private int _pendingSourceIndex = -1;
    private bool _pendingSourcePlay;
    private int _shapeAssignedTarget;
    private const string SourceAnimFormat = "Chowme.Yoink.SourceAnimation";
    private const string TargetAnimMoveFormat = "Chowme.Yoink.TargetAnimMove";
    private static readonly Brush SoftRedBrush = CreateSoftRedBrush();
    private readonly List<UndoState> _undoStack = new();
    private bool _poseEditing;
    private PoseEditSession? _poseSession;
    private int _poseSelectedNode = -1;
    private bool _poseUndoTaken;
    private Point _dragStartPoint;
    private int _dragAnimIndex = -1;
    private string _animFilter = "";
    private string _targetFilter = "";
    private bool _mappingCollapsed;
    private Point _dragTargetStart;
    private int _dragTargetAdded = -1;

    private static Brush CreateSoftRedBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(42, 255, 82, 92));
        brush.Freeze();
        return brush;
    }
    private int _shapeAssignedSource
    {
        get => _activeSource?.ShapeAssigned ?? 0;
        set { if (_activeSource != null) _activeSource.ShapeAssigned = value; }
    }
    private bool _updatingSourceList;
    private SourceEntry? _dragAnimSource;
    private bool _loadingAdjust;
    private AddedTake? _panelTake;
    private bool _updatingTimeline;
    private bool _sourceNeedsFit;
    private bool _sourceNeedsOrientationSync;
    private bool _syncingCamera;
    private int _abMode; // target animation list filter: 0 all, 1 originals only, 2 added only
    private bool _updatingRecentProfiles;
    private YoinkShortcuts _shortcuts = YoinkShortcuts.Default();
    private List<string> _shortcutWarnings = new();
    private bool _exporting;
    private bool _skipClosePrompt;
    private bool _editingMode;
    /// <summary>Animation editing UI (mode switch, blend/join/loop/pose tools, adjust panel, Animation Editor button) is hidden for now. Set to true to show it again.</summary>
    private const bool AnimationEditingUiEnabled = false;
    private EngineExportWindow? _exportWindow;
    private int _exportStartFrame;
    private int _exportEndFrame;

    public YoinkWindow(AppSettings appSettings, RenderBackend backend)
    {
        _appSettings = appSettings;
        _backend = backend;
        InitializeComponent();
        SetupCardCollapse();
        _shortcuts = YoinkShortcuts.LoadOrCreate(AppSettings.YoinkShortcutsPath, out _shortcutWarnings);
        var placement = WindowPlacement.Resolve(_appSettings.YoinkWindowLeft, _appSettings.YoinkWindowTop,
            _appSettings.YoinkWindowWidth, _appSettings.YoinkWindowHeight, MinWidth, MinHeight, 1480, 920);
        Width = placement.Width;
        Height = placement.Height;
        if (placement.HasPosition)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = placement.Left;
            Top = placement.Top;
        }
        if (_appSettings.YoinkWindowMaximized) WindowState = WindowState.Maximized;
        ColLeft.Width = new GridLength(Math.Clamp(_appSettings.YoinkLeftPaneWidth, ColLeft.MinWidth, Math.Max(ColLeft.MinWidth, Width - 400)));

        var previewSettings = new SceneSettings
        {
            ShowGrid = true,
            ShowLights = false,
            DoubleSided = true
        };
        previewSettings.ApplyPreset("studio");
        _preview = new ViewportHost(previewSettings, _backend) { Loop = true };
        _preview.FrameRendered += OnPreviewFrameRendered;
        _preview.PlaybackStopped += _ => UpdatePlayButton();
        _preview.InitializationFailed += (_, message) =>
        {
            StatusText.Text = message;
            ErrorLog.Write("Yoink preview viewport failed", message);
        };

        _sourcePreview = new ViewportHost(previewSettings, _backend) { Loop = true };
        _sourcePreview.FrameRendered += OnSourcePreviewFrameRendered;
        _sourcePreview.PlaybackStopped += _ => UpdatePlayButton();
        _sourcePreview.InitializationFailed += (_, message) =>
        {
            StatusText.Text = message;
            ErrorLog.Write("Yoink source preview viewport failed", message);
        };
        _preview.SetTimeMaster(_sourcePreview);
        _preview.CameraMoved += OnPreviewCameraMoved;
        _sourcePreview.CameraMoved += OnPreviewCameraMoved;
        _preview.PoseEditStart = OnPoseEditStart;
        _preview.PoseEditDrag = OnPoseEditDrag;
        _preview.PoseEditEnd = OnPoseEditEnd;
        _preview.PoseHover = OnPoseHover;

        SourceInitialized += OnSourceInitialized;
        StateChanged += (_, _) => UpdateWindowButtons();
        Activated += (_, _) =>
        {
            _preview.ResumeRendering();
            _sourcePreview.ResumeRendering();
        };
        Deactivated += (_, _) =>
        {
            // The Animation Editor (or another window) is in front: stop playing and keep only the last frame.
            _preview.PauseAnimation();
            _sourcePreview.PauseAnimation();
            _preview.ResetInputState();
            _sourcePreview.ResetInputState();
            _preview.SuspendRendering();
            _sourcePreview.SuspendRendering();
            UpdatePlayButton();
        };
        PreviewKeyDown += OnWindowPreviewKeyDown;
        AnimList.PreviewMouseLeftButtonDown += OnAnimListMouseDown;
        AnimList.PreviewMouseMove += OnAnimListMouseMove;
        AnimList.KeyDown += OnAnimListKeyDown;
        TargetAnimList.AllowDrop = true;
        TargetAnimList.PreviewMouseLeftButtonDown += OnTargetAnimListMouseDown;
        TargetAnimList.PreviewMouseMove += OnTargetAnimListMouseMove;
        TargetAnimList.DragOver += OnTargetAnimListDragOver;
        TargetAnimList.Drop += OnTargetAnimListDrop;
        RefreshLanguage();
        UpdateInfo();
        UpdateStatus();
        RefreshTargetAnimList();
        RefreshBlendCombos();
        LoadAdjustPanel(null);
        UpdateTimeline();
        UpdateWindowButtons();
        Loaded += (_, _) => Activate();
    }

    private AnimItem? SelectedAnim => AnimList.SelectedItem as AnimItem;
    private int SelectedTargetIndex => (TargetAnimList.SelectedItem as TargetAnimItem)?.Index ?? -1;

    private void RefreshLanguage()
    {
        Title = Loc.T("yoink.title");
        TitleText.Text = Loc.T("yoink.heading");
        HeadingText.Text = Loc.T("yoink.heading");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("yoink.close"));
        TargetTitle.Text = Loc.T("yoink.target.title");
        TargetHint.Text = Loc.T("yoink.target.hint");
        ToolTipService.SetToolTip(TargetCard, Loc.T("yoink.drop.target"));
        SourceTitle.Text = Loc.T("yoink.source.title");
        SourceHint.Text = Loc.T("yoink.source.hint");
        ToolTipService.SetToolTip(SourceCard, Loc.T("yoink.drop.source"));
        MappingTitle.Text = Loc.T("yoink.mapping.title");
        AutoMapText.Text = Loc.T("yoink.mapping.auto");
        ApplyMappingCollapsed();
        LoadProfileText.Text = Loc.T("yoink.profile.load");
        LoadProfileButton.ToolTip = Loc.T("yoink.profile.load.tip");
        SaveProfileText.Text = Loc.T("yoink.profile.save");
        SaveProfileButton.ToolTip = Loc.T("yoink.profile.save.tip");
        RecentProfileLabel.Text = Loc.T("yoink.profile.recent");
        ToolTipService.SetToolTip(RecentProfileCombo, Loc.T("yoink.profile.recent.tip"));
        RefreshRecentProfiles();
        MapTargetHeader.Text = Loc.T("yoink.mapping.target");
        MapSourceHeader.Text = Loc.T("yoink.mapping.source");
        AnimsTitle.Text = Loc.T("yoink.anims.title");
        AnimsHint.Text = Loc.T("yoink.anims.hint");
        AnimsEmptyText.Text = Loc.T("yoink.anims.empty");
        AnimFilterLabel.Text = Loc.T("yoink.filter.label");
        ToolTipService.SetToolTip(AnimFilterBox, Loc.T("yoink.filter.tip"));
        ToolTipService.SetToolTip(AnimList, Loc.T("yoink.drag.source.tip"));
        TargetAnimFilterLabel.Text = Loc.T("yoink.filter.label");
        ToolTipService.SetToolTip(TargetAnimFilterBox, Loc.T("yoink.filter.tip"));
        ToolTipService.SetToolTip(TargetAnimList, Loc.T("yoink.drag.target.tip"));
        ToolTipService.SetToolTip(MapWarningText, Loc.T("yoink.mapping.missing.tip"));
        TestSelectedText.Text = Loc.T("yoink.test");
        TestSelectedButton.ToolTip = Loc.T("yoink.test.tip");
        AddSelectedText.Text = Loc.T("yoink.add");
        AddSelectedButton.ToolTip = Loc.T("yoink.add.tip");
        AddAllText.Text = Loc.T("yoink.addAll");
        AddAllButton.ToolTip = Loc.T("yoink.addAll.tip");
        RefreshItemLanguage();
        TargetAnimsTitle.Text = Loc.T("yoink.targetAnims.title");
        TargetAnimsEmptyText.Text = Loc.T("yoink.targetAnims.empty");
        RemoveAddedText.Text = Loc.T("yoink.targetAnims.remove");
        RemoveAddedButton.ToolTip = Loc.T("yoink.targetAnims.remove.tip");
        RemoveAllAddedText.Text = Loc.T("yoink.targetAnims.removeAll");
        RemoveAllAddedButton.ToolTip = Loc.T("yoink.targetAnims.removeAll.tip");
        PreviewTitle.Text = Loc.T("yoink.preview.title");
        PreviewEmptyText.Text = Loc.T("yoink.preview.empty");
        FitText.Text = Loc.T("yoink.preview.fit");
        CompareToggleText.Text = Loc.T("yoink.preview.compare");
        CompareToggle.ToolTip = Loc.T("yoink.preview.compare.tip");
        SyncToggleText.Text = Loc.T("yoink.preview.sync");
        SyncToggle.ToolTip = Loc.T("yoink.preview.sync.tip");
        TargetPreviewLabel.Text = Loc.T("yoink.preview.target");
        SourcePreviewLabel.Text = Loc.T("yoink.preview.source");
        OpenExportText.Text = Loc.T("yoink.export");
        OpenExportButton.ToolTip = Loc.T("yoink.export.tip");
        CompareAnimText.Text = Loc.T("yoink.compare");
        ToolTipService.SetToolTip(CompareAnimButton, Loc.T("yoink.compare.tip"));
        JoinBlendLabel.Text = Loc.T("yoink.join.blend");
        JoinText.Text = Loc.T("yoink.join.button");
        ToolTipService.SetToolTip(JoinButton, Loc.T("yoink.join.tip"));
        LoopCheckText.Text = Loc.T("yoink.loop.button");
        ToolTipService.SetToolTip(LoopCheckButton, Loc.T("yoink.loop.tip"));
        CloseLoopText.Text = Loc.T("yoink.loop.close");
        ToolTipService.SetToolTip(CloseLoopButton, Loc.T("yoink.loop.close.tip"));
        ModeSetupText.Text = Loc.T("yoink.mode.setup");
        ModeEditingText.Text = Loc.T("yoink.mode.editing");
        ToolTipService.SetToolTip(ModeSetupToggle, Loc.T("yoink.mode.tip"));
        ToolTipService.SetToolTip(ModeEditingToggle, Loc.T("yoink.mode.tip"));
        EditingTitle.Text = Loc.T("yoink.editing.title");
        EditingHint.Text = Loc.T("yoink.editing.hint");
        PoseToolLabel.Text = Loc.T("yoink.editing.tool");
        BlendLabel.Text = Loc.T("yoink.blend.ab");
        TransformText.Text = Loc.T("yoink.transform.button");
        ToolTipService.SetToolTip(TransformToggle, Loc.T("yoink.transform.tip"));
        ToolTipService.SetToolTip(PoseToolCombo, Loc.T("yoink.transform.mode.tip"));
        RebuildPoseTools();
        OpenAnimationEditorText.Text = Loc.T("yoink.editor.open");
        ToolTipService.SetToolTip(OpenAnimationEditorButton, Loc.T("yoink.editor.open.tip"));
        ToolTipService.SetToolTip(LoadSourceButton, Loc.T("yoink.source.add"));
        RemoveSourceText.Text = Loc.T("yoink.source.remove");
        ToolTipService.SetToolTip(RemoveSourceButton, Loc.T("yoink.source.remove.tip"));
        ToolTipService.SetToolTip(SourceList, Loc.T("yoink.source.list.tip"));
        AdjustTitle.Text = Loc.T("yoink.adjust.title");
        AdjustTitle.ToolTip = Loc.T("yoink.adjust.tip");
        SpeedLabel.Text = Loc.T("yoink.adjust.speed");
        TrimStartLabel.Text = Loc.T("yoink.adjust.start");
        TrimEndLabel.Text = Loc.T("yoink.adjust.end");
        LoopText.Text = Loc.T("yoink.adjust.loop");
        RepsLabel.Text = Loc.T("yoink.adjust.reps");
        OffsetLabel.Text = Loc.T("yoink.adjust.offset");
        RootXLabel.Text = Loc.T("yoink.adjust.rootx");
        RootYLabel.Text = Loc.T("yoink.adjust.rooty");
        RootZLabel.Text = Loc.T("yoink.adjust.rootz");
        RenameAddedText.Text = Loc.T("yoink.targetAnims.rename");
        RenameAddedButton.ToolTip = Loc.T("yoink.targetAnims.rename.tip");
        MoveUpAddedText.Text = Loc.T("yoink.targetAnims.up");
        MoveUpAddedButton.ToolTip = Loc.T("yoink.targetAnims.up.tip");
        MoveDownAddedText.Text = Loc.T("yoink.targetAnims.down");
        MoveDownAddedButton.ToolTip = Loc.T("yoink.targetAnims.down.tip");
        DuplicateAddedText.Text = Loc.T("yoink.targetAnims.duplicate");
        DuplicateAddedButton.ToolTip = Loc.T("yoink.targetAnims.duplicate.tip");
        ApplySettingsText.Text = Loc.T("yoink.targetAnims.applyAll");
        ApplySettingsButton.ToolTip = Loc.T("yoink.targetAnims.applyAll.tip");
        ResetAddedText.Text = Loc.T("yoink.targetAnims.reset");
        ResetAddedButton.ToolTip = Loc.T("yoink.targetAnims.reset.tip");
        ClearTargetText.Text = Loc.T("yoink.mapping.clearTarget");
        ClearTargetButton.ToolTip = Loc.T("yoink.mapping.clearTarget.tip");
        ClearSourceText.Text = Loc.T("yoink.mapping.clearSource");
        ClearSourceButton.ToolTip = Loc.T("yoink.mapping.clearSource.tip");
        HideOptionalText.Text = Loc.T("yoink.mapping.hideOptional");
        HideOptionalCheck.ToolTip = Loc.T("yoink.mapping.hideOptional.tip");
        PoseText.Text = Loc.T("yoink.pose.button");
        PoseButton.ToolTip = Loc.T("yoink.pose.tip");
        BlendText.Text = Loc.T("yoink.blend.button");
        BlendButton.ToolTip = Loc.T("yoink.blend.tip");
        BlendFactorLabel.Text = Loc.T("yoink.blend.factor");
        RestText.Text = Loc.T("yoink.timeline.rest");
        RestButton.ToolTip = Loc.T("yoink.timeline.rest.tip");
        ToolTipService.SetToolTip(AbButton, Loc.T("yoink.ab.tip"));
        UpdateAbButton();
        LoadTargetText.Text = Loc.T(_target == null ? "yoink.loadTarget" : "yoink.changeTarget");
        LoadSourceText.Text = Loc.T("yoink.source.add");
        UpdateMappingCount();
        UpdateTargetCount();
        UpdateInfo();
        UpdatePlayButton();
        UpdateTestButton();
        UpdateWindowButtons();
    }

    /// <summary>Folder used when the export dialog is skipped or as its starting folder: last used export folder, then the target model folder.</summary>
    private string DefaultExportDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_appSettings.YoinkExportDirectory) && Directory.Exists(_appSettings.YoinkExportDirectory))
            return _appSettings.YoinkExportDirectory;
        if (_target != null && !string.IsNullOrWhiteSpace(_target.FilePath))
        {
            string? targetDir = Path.GetDirectoryName(_target.FilePath);
            if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir)) return targetDir;
        }
        if (!string.IsNullOrWhiteSpace(_appSettings.LastDirectory) && Directory.Exists(_appSettings.LastDirectory))
            return _appSettings.LastDirectory;
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private void RememberExportDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        if (string.Equals(_appSettings.YoinkExportDirectory, directory, StringComparison.OrdinalIgnoreCase)) return;
        _appSettings.YoinkExportDirectory = directory;
        _appSettings.Save();
    }

    // ------------------------------------------------------------------ Export window and Yoink modes

    /// <summary>Reads the current engine export options saved by the export window.</summary>
    private ExportOptions BuildExportOptions() => ExportSettingsAdapter.Read(_appSettings);

    /// <summary>Opens the export window with the export settings and the engine export settings.</summary>
    private void OnOpenExportClick(object sender, RoutedEventArgs e)
    {
        if (_exporting) return;
        var window = new EngineExportWindow(_appSettings) { Owner = this };
        window.ExportRequested += onlySelected => { _ = onlySelected ? ExportSelectedAddedAsync() : ExportAsync(); };
        window.SetStatus(_target == null ? Loc.T("yoink.export.needTarget") : "");
        window.SetCanExportSelected(_target != null && SelectedAddedIndex() >= 0);
        _exportWindow = window;
        try
        {
            window.ShowDialog();
        }
        finally
        {
            _exportStartFrame = window.StartFrame;
            _exportEndFrame = window.EndFrame;
            _exportWindow = null;
        }
    }

    /// <summary>Shows an export status message in Yoink and, when open, in the export window.</summary>
    private void ReportExportStatus(string text)
    {
        StatusText.Text = text;
        _exportWindow?.SetStatus(text);
    }

    /// <summary>Switches the left column between setup (models, mapping, animations) and Animation Editing tools.
    /// Animation editing is hidden for now, so this always keeps the transfer setup visible.</summary>
    private void OnModeToggleClick(object sender, RoutedEventArgs e)
    {
        SetEditingMode(false);
    }

    private void SetEditingMode(bool editing)
    {
        editing = AnimationEditingUiEnabled && editing;
        _editingMode = editing;
        ModeSwitchGrid.Visibility = AnimationEditingUiEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (ModeSetupToggle.IsChecked != !editing) ModeSetupToggle.IsChecked = !editing;
        if (ModeEditingToggle.IsChecked != editing) ModeEditingToggle.IsChecked = editing;
        SetupPanel.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        EditingPanel.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        TargetManagePanel.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        if (!editing && _poseEditing)
        {
            TransformToggle.IsChecked = false;
            SetPoseEditMode(false, silent: true);
        }
        if (!editing && _itemAdjustMode) SetItemAdjustMode(false, silent: true);
    }

    private OpenFileDialog CreateOpenDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("dlg.open.title"),
            Filter = FileFormats.BuildDialogFilter(),
            CheckFileExists = true,
            Multiselect = false
        };
        if (!string.IsNullOrWhiteSpace(_appSettings.LastDirectory) && Directory.Exists(_appSettings.LastDirectory))
            dlg.InitialDirectory = _appSettings.LastDirectory;
        return dlg;
    }

    // ------------------------------------------------------------------ Title bar / window chrome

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

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------------ Loading

    private async void OnLoadTargetClick(object sender, RoutedEventArgs e)
    {
        var dlg = CreateOpenDialog();
        if (dlg.ShowDialog(this) != true) return;
        await LoadTargetAsync(dlg.FileName);
    }

    private async Task LoadTargetAsync(string path)
    {
        SetDropHighlight(TargetCard, false);
        StatusText.Text = Loc.F("yoink.status.loading", Path.GetFileName(path));
        try
        {
            var scene = await Task.Run(() => ModelLoader.Load(path));
            _target = scene;
            _pristineTarget = SceneCloner.Clone(scene);
            _originalAnims.Clear();
            _originalAnims.AddRange(scene.Animations);
            _addedTakes.Clear();
            _handItems.Clear();
            _itemModels.Clear();
            _itemAdjustSelected = null;
            _itemModel = null;
            _itemPath = "";
            _itemParentIndex = -1;
            _undoStack.Clear();
            _draft = null;
            _syncTake = null;
            _targetAttached = false;
            _pendingPreview = false;
            _preview.SetHighlightNode(-1);
            if (!PreviewHost.Children.Contains(_preview))
            {
                PreviewEmptyText.Visibility = Visibility.Collapsed;
                PreviewHost.Children.Add(_preview);
            }
            RememberDirectory(path);
            _abMode = 0;
            UpdateAbButton();
            AutoMap();
            string? autoProfileStatus = TryAutoApplyProfile();
            RefreshMappingRows();
            int reloadedItems = await ApplySavedHandItemsAsync();
            RefreshAnimList();
            RefreshTargetAnimList();
            RefreshItemUi();
            UpdateInfo();
            UpdateStatus();
            if (autoProfileStatus != null) StatusText.Text = autoProfileStatus;
            else if (reloadedItems > 0) StatusText.Text = Loc.F("yoink.item.reloaded", reloadedItems);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not load target model", ex);
            StatusText.Text = Loc.F("yoink.error.load", ex.Message);
        }
    }

    private async void OnLoadSourceClick(object sender, RoutedEventArgs e)
    {
        var dlg = CreateOpenDialog();
        dlg.Multiselect = true;
        dlg.Title = Loc.T("yoink.source.add");
        if (dlg.ShowDialog(this) != true) return;
        await LoadSourcesAsync(dlg.FileNames);
    }

    private static string SafeFullPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path); } catch { return path; }
    }

    /// <summary>Loads one or more source models. Files already loaded are skipped and the last new one becomes active.</summary>
    private async Task LoadSourcesAsync(IEnumerable<string> paths)
    {
        SetDropHighlight(SourceCard, false);
        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p) && FileFormats.IsSupported(p)).ToList();
        if (files.Count == 0) return;
        StatusText.Text = Loc.F("yoink.status.loading", Path.GetFileName(files[0]));
        SourceEntry? last = null;
        try
        {
            foreach (string path in files)
            {
                string full = SafeFullPath(path);
                var existing = _sources.FirstOrDefault(s => string.Equals(SafeFullPath(s.Path), full, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { last = existing; continue; }
                var scene = await Task.Run(() => ModelLoader.Load(path));
                var entry = new SourceEntry { Scene = scene, Path = path };
                foreach (var (bone, node) in HumanoidRigDetector.Detect(scene)) entry.Map[bone] = node;
                entry.ShapeAssigned = RigShapeMapper.Assign(scene, entry.Map);
                _sources.Add(entry);
                last = entry;
                RememberDirectory(path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not load source model", ex);
            StatusText.Text = Loc.F("yoink.error.load", ex.Message);
            if (_sources.Count == 0) return;
        }
        if (last != null) _activeSource = last;
        if (_abMode == 2 && _addedTakes.Count == 0) { _abMode = 0; UpdateAbButton(); }
        _draft = null;
        _syncTake = null;
        _panelTake = null;
        LoadAdjustPanel(null);
        _sourcePreview.SetHighlightNode(-1);
        RefreshSourceList();
        AttachSourcePreview();
        string? autoProfileStatus = TryAutoApplyProfile();
        RefreshMappingRows();
        RefreshAnimList();
        RefreshTargetAnimList(SelectedTargetIndex);
        UpdateInfo();
        UpdateStatus();
        if (autoProfileStatus != null) StatusText.Text = autoProfileStatus;
    }

    private void RefreshSourceList()
    {
        var items = new List<SourceListItem>();
        foreach (var entry in _sources)
        {
            int playable = entry.Scene.Animations.Count(a => a.Playable);
            string label = Loc.F("yoink.source.item", Path.GetFileName(entry.Scene.FileName), playable);
            if (ReferenceEquals(entry, _activeSource)) label = "● " + label;
            items.Add(new SourceListItem { Entry = entry, Label = label });
        }
        _updatingSourceList = true;
        try
        {
            SourceList.ItemsSource = items;
            SourceList.SelectedItem = items.FirstOrDefault(i => ReferenceEquals(i.Entry, _activeSource));
            SourceList.Visibility = _sources.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            RemoveSourceButton.IsEnabled = _activeSource != null;
        }
        finally
        {
            _updatingSourceList = false;
        }
    }

    private void OnSourceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSourceList) return;
        if (SourceList.SelectedItem is not SourceListItem item || ReferenceEquals(item.Entry, _activeSource)) return;
        SetActiveSource(item.Entry);
    }

    /// <summary>Switches the source used for the bone mapping, the mapping preview and the animation list highlight.</summary>
    private void SetActiveSource(SourceEntry entry)
    {
        ClearDraft();
        _activeSource = entry;
        _syncTake = null;
        _panelTake = null;
        LoadAdjustPanel(null);
        _preview.SetHighlightNode(-1);
        _sourcePreview.SetHighlightNode(-1);
        RefreshSourceList();
        AttachSourcePreview();
        RefreshMappingRows();
        RefreshAnimList();
        RefreshTargetAnimList(SelectedTargetIndex);
        UpdateInfo();
        UpdateStatus();
    }

    private void OnRemoveSourceClick(object sender, RoutedEventArgs e)
    {
        if (_activeSource == null) return;
        var entry = _activeSource;
        string name = entry.Scene.FileName;
        int removedTakes = _addedTakes.RemoveAll(t => ReferenceEquals(t.Source, entry));
        _sources.Remove(entry);
        _undoStack.Clear();
        _activeSource = _sources.Count > 0 ? _sources[^1] : null;
        _syncTake = null;
        _panelTake = null;
        LoadAdjustPanel(null);
        _preview.SetHighlightNode(-1);
        _sourcePreview.SetHighlightNode(-1);
        if (_abMode == 2 && _addedTakes.Count == 0) { _abMode = 0; UpdateAbButton(); }
        RebuildTargetAnimations();
        RefreshSourceList();
        AttachSourcePreview();
        RefreshMappingRows();
        RefreshAnimList();
        RefreshTargetAnimList(SelectedTargetIndex);
        UpdateInfo();
        UpdateStatus();
        StatusText.Text = Loc.F("yoink.source.removed", name, removedTakes);
    }

    // ------------------------------------------------------------------ Drag and drop on the model cards

    private static string? FirstSupportedFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return null;
        foreach (string file in files)
            if (!string.IsNullOrWhiteSpace(file) && File.Exists(file) && FileFormats.IsSupported(file)) return file;
        return null;
    }

    private void SetDropHighlight(Border card, bool on)
    {
        if (on)
        {
            card.BorderBrush = (Brush)FindResource("AccentBrush");
            card.Background = (Brush)FindResource("AccentSoftBrush");
            card.BorderThickness = new Thickness(2);
        }
        else
        {
            card.ClearValue(Border.BorderBrushProperty);
            card.ClearValue(Border.BackgroundProperty);
            card.ClearValue(Border.BorderThicknessProperty);
        }
    }

    private void OnDropDragEnter(object sender, DragEventArgs e) => UpdateCardDrag(sender, e);

    private void OnDropDragOver(object sender, DragEventArgs e) => UpdateCardDrag(sender, e);

    private void UpdateCardDrag(object sender, DragEventArgs e)
    {
        if (sender is not Border card) return;
        bool valid = (card == TargetCard && HasSourceAnim(e)) || FirstSupportedFile(e) != null;
        SetDropHighlight(card, valid);
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDropDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border card && !card.IsMouseOver) SetDropHighlight(card, false);
    }

    private async void OnTargetDrop(object sender, DragEventArgs e) => await HandleCardDropAsync(sender, e, true);

    private async void OnSourceDrop(object sender, DragEventArgs e) => await HandleCardDropAsync(sender, e, false);

    private static List<string> SupportedFiles(DragEventArgs e)
    {
        var result = new List<string>();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return result;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return result;
        foreach (string file in files)
            if (!string.IsNullOrWhiteSpace(file) && File.Exists(file) && FileFormats.IsSupported(file)) result.Add(file);
        return result;
    }

    private async Task HandleCardDropAsync(object sender, DragEventArgs e, bool isTarget)
    {
        if (sender is Border card) SetDropHighlight(card, false);
        if (isTarget) SetDropHighlight(TargetCard, false);
        e.Handled = true;
        if (isTarget && TryGetSourceAnim(e, out var droppedEntry, out int droppedIndex) && droppedEntry != null)
        {
            AddSourceAnim(droppedEntry, droppedIndex);
            return;
        }
        var supported = SupportedFiles(e);
        if (supported.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.drop.unsupported");
            return;
        }
        if (isTarget)
        {
            // First file becomes the target; extra dropped files load as animation sources.
            await LoadTargetAsync(supported[0]);
            if (supported.Count > 1) await LoadSourcesAsync(supported.Skip(1));
        }
        else
        {
            await LoadSourcesAsync(supported);
        }
    }

    // ------------------------------------------------------------------ Dragging a source animation onto the target

    private static bool HasSourceAnim(DragEventArgs e) => e.Data.GetDataPresent(SourceAnimFormat);

    /// <summary>Drag payload: index of the source in <see cref="_sources"/> and index of its animation, as "source:animation".</summary>
    private bool TryGetSourceAnim(DragEventArgs e, out SourceEntry? entry, out int index)
    {
        entry = null;
        index = -1;
        if (!e.Data.GetDataPresent(SourceAnimFormat)) return false;
        string? text = e.Data.GetData(SourceAnimFormat) as string;
        if (string.IsNullOrEmpty(text)) return false;
        int split = text.IndexOf(':');
        if (split <= 0) return false;
        if (!int.TryParse(text.AsSpan(0, split), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sourceIndex)) return false;
        if (!int.TryParse(text.AsSpan(split + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) return false;
        if (sourceIndex < 0 || sourceIndex >= _sources.Count || index < 0) return false;
        entry = _sources[sourceIndex];
        return true;
    }

    private void OnAnimListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(AnimList);
        var container = ItemsControl.ContainerFromElement(AnimList, e.OriginalSource as DependencyObject) as ListBoxItem;
        var item = container?.DataContext as AnimItem;
        _dragAnimIndex = item?.Index ?? -1;
        _dragAnimSource = item?.Source;
    }

    private void OnAnimListMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragAnimIndex < 0 || _dragAnimSource == null) return;
        Point position = e.GetPosition(AnimList);
        if (Math.Abs(position.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        int index = _dragAnimIndex;
        var entry = _dragAnimSource;
        _dragAnimIndex = -1;
        _dragAnimSource = null;
        if (_target == null || index < 0 || index >= entry.Scene.Animations.Count) return;
        if (!entry.Scene.Animations[index].Playable) return;
        int sourceIndex = _sources.IndexOf(entry);
        if (sourceIndex < 0) return;
        var data = new DataObject(SourceAnimFormat, FormattableString.Invariant($"{sourceIndex}:{index}"));
        DragDrop.DoDragDrop(AnimList, data, DragDropEffects.Copy);
    }

    private void OnTargetAnimListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragTargetStart = e.GetPosition(TargetAnimList);
        var container = ItemsControl.ContainerFromElement(TargetAnimList, e.OriginalSource as DependencyObject) as ListBoxItem;
        _dragTargetAdded = (container?.DataContext as TargetAnimItem) is { Added: true } hover
            ? hover.Index - _originalAnims.Count
            : -1;
    }

    private void OnTargetAnimListMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragTargetAdded < 0) return;
        Point position = e.GetPosition(TargetAnimList);
        if (Math.Abs(position.X - _dragTargetStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragTargetStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        int index = _dragTargetAdded;
        _dragTargetAdded = -1;
        if (_target == null || index < 0 || index >= _addedTakes.Count) return;
        var data = new DataObject(TargetAnimMoveFormat, index.ToString(CultureInfo.InvariantCulture));
        DragDrop.DoDragDrop(TargetAnimList, data, DragDropEffects.Move);
    }

    private void OnTargetAnimListDragOver(object sender, DragEventArgs e)
    {
        bool sourceAnim = _target != null && _sources.Count > 0 && HasSourceAnim(e);
        bool moveAdded = _target != null && e.Data.GetDataPresent(TargetAnimMoveFormat);
        e.Effects = sourceAnim ? DragDropEffects.Copy : moveAdded ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTargetAnimListDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (TryGetSourceAnim(e, out var droppedEntry, out int index) && droppedEntry != null)
        {
            AddSourceAnim(droppedEntry, index);
            return;
        }
        if (!e.Data.GetDataPresent(TargetAnimMoveFormat)) return;
        if (e.Data.GetData(TargetAnimMoveFormat) is not string text || !int.TryParse(text, out int from)) return;
        var container = ItemsControl.ContainerFromElement(TargetAnimList, e.OriginalSource as DependencyObject) as ListBoxItem;
        int to;
        if (container?.DataContext is TargetAnimItem hover)
            to = hover.Added ? hover.Index - _originalAnims.Count : 0;
        else
            to = _addedTakes.Count - 1;
        MoveAddedTake(from, to);
    }

    /// <summary>Adds a source animation dropped on the target card or target list.</summary>
    private void AddSourceAnim(SourceEntry entry, int index)
    {
        if (index < 0 || index >= entry.Scene.Animations.Count) return;
        var anim = entry.Scene.Animations[index];
        if (!anim.Playable) return;
        AddTakes(new[] { new AnimItem { Index = index, Name = anim.Name, Duration = anim.Duration, Source = entry } });
    }

    private void RememberDirectory(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory)) return;
        _appSettings.LastDirectory = directory;
        try { _appSettings.Save(); } catch { /* recent folder is best effort */ }
    }

    // ------------------------------------------------------------------ Bone mapping

    private void AutoMap()
    {
        _targetMap.Clear();
        _shapeAssignedTarget = 0;
        if (_target != null)
        {
            foreach (var (bone, node) in HumanoidRigDetector.Detect(_target)) _targetMap[bone] = node;
            _shapeAssignedTarget = RigShapeMapper.Assign(_target, _targetMap);
        }
        foreach (var entry in _sources)
        {
            entry.Map.Clear();
            foreach (var (bone, node) in HumanoidRigDetector.Detect(entry.Scene)) entry.Map[bone] = node;
            entry.ShapeAssigned = RigShapeMapper.Assign(entry.Scene, entry.Map);
        }
    }

    private static List<BoneOption> BuildOptions(ModelScene? scene, string noneLabel)
    {
        var options = new List<BoneOption> { new() { NodeIndex = -1, Label = noneLabel } };
        if (scene == null) return options;
        var nameCount = scene.Nodes
            .GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < scene.Nodes.Count; i++) // node 0 is the model root
        {
            string name = string.IsNullOrWhiteSpace(scene.Nodes[i].Name) ? $"Node {i}" : scene.Nodes[i].Name;
            bool duplicate = nameCount.TryGetValue(name, out int count) && count > 1;
            options.Add(new BoneOption { NodeIndex = i, Label = duplicate ? $"{name} #{i}" : name });
        }
        return options;
    }

    private void RefreshMappingRows()
    {
        _updatingMapping = true;
        try
        {
            MappingRows.Children.Clear();
            _rows.Clear();
            _targetOptions = BuildOptions(_target, Loc.T("yoink.mapping.none"));
            _sourceOptions = BuildOptions(_source, Loc.T("yoink.mapping.none"));

            foreach (var def in HumanoidRigDetector.AllBones)
            {
                // Rows without a pair list the closest name matches first in their drop-downs.
                var targetOptions = SuggestionOptions(def.Id, _targetOptions, _target != null && !_targetMap.ContainsKey(def.Id));
                var sourceOptions = SuggestionOptions(def.Id, _sourceOptions, _source != null && !_sourceMap.ContainsKey(def.Id));
                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(2, 1, 2, 1),
                    Margin = new Thickness(0, 1, 0, 1),
                    Background = Brushes.Transparent
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var label = new TextBlock
                {
                    Text = Loc.T(def.NameKey),
                    FontSize = 11.5,
                    Foreground = (Brush)FindResource("TextDimBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = Loc.T(def.NameKey)
                };
                grid.Children.Add(label);

                var targetCombo = new ComboBox
                {
                    Style = (Style)FindResource("DarkComboEdit"),
                    ItemsSource = targetOptions,
                    IsEnabled = _target != null,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(targetCombo, 1);
                grid.Children.Add(targetCombo);

                var sourceCombo = new ComboBox
                {
                    Style = (Style)FindResource("DarkComboEdit"),
                    ItemsSource = sourceOptions,
                    IsEnabled = _source != null,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(sourceCombo, 3);
                grid.Children.Add(sourceCombo);

                targetCombo.SelectedItem = FindOption(targetOptions, _targetMap.GetValueOrDefault(def.Id, -1));
                sourceCombo.SelectedItem = FindOption(sourceOptions, _sourceMap.GetValueOrDefault(def.Id, -1));
                targetCombo.Text = (targetCombo.SelectedItem as BoneOption)?.Label ?? targetOptions[0].Label;
                sourceCombo.Text = (sourceCombo.SelectedItem as BoneOption)?.Label ?? sourceOptions[0].Label;
                ToolTipService.SetToolTip(targetCombo, Loc.T("yoink.mapping.search"));
                ToolTipService.SetToolTip(sourceCombo, Loc.T("yoink.mapping.search"));
                var bone = def.Id;
                AttachBoneSearch(targetCombo, targetOptions, () =>
                {
                    OnRowSelectionChanged(bone, targetCombo, sourceCombo);
                    HighlightBone(_preview, targetCombo);
                });
                AttachBoneSearch(sourceCombo, sourceOptions, () =>
                {
                    OnRowSelectionChanged(bone, targetCombo, sourceCombo);
                    HighlightBone(_sourcePreview, sourceCombo);
                });
                targetCombo.SelectionChanged += (_, _) =>
                {
                    OnRowSelectionChanged(bone, targetCombo, sourceCombo);
                    if (!_updatingMapping && !_suppressBoneSelection) HighlightBone(_preview, targetCombo);
                };
                sourceCombo.SelectionChanged += (_, _) =>
                {
                    OnRowSelectionChanged(bone, targetCombo, sourceCombo);
                    if (!_updatingMapping && !_suppressBoneSelection) HighlightBone(_sourcePreview, sourceCombo);
                };

                rowBorder.Child = grid;
                _rows.Add(new MappingRow { Bone = bone, TargetCombo = targetCombo, SourceCombo = sourceCombo, RowBorder = rowBorder });
                MappingRows.Children.Add(rowBorder);
            }
        }
        finally
        {
            _updatingMapping = false;
        }
        UpdateMappingCount();
    }

    private static BoneOption FindOption(List<BoneOption> options, int nodeIndex)
    {
        foreach (var option in options)
            if (option.NodeIndex == nodeIndex) return option;
        return options[0];
    }

    /// <summary>Lets the user type in a bone drop-down to filter the node names, without losing the current selection.</summary>
    private void AttachBoneSearch(ComboBox combo, List<BoneOption> all, Action onCommitted)
    {
        combo.ApplyTemplate();
        if (combo.Template?.FindName("PART_EditableTextBox", combo) is not TextBox box) return;
        bool filtering = false;
        BoneOption? baseSelection = null;

        void RestoreSelection()
        {
            filtering = true;
            _suppressBoneSelection = true;
            try
            {
                var selected = combo.SelectedItem as BoneOption ?? baseSelection ?? all[0];
                if (!ReferenceEquals(combo.ItemsSource, all)) combo.ItemsSource = all;
                combo.SelectedItem = selected;
                combo.Text = selected.Label;
            }
            finally
            {
                _suppressBoneSelection = false;
                filtering = false;
                baseSelection = null;
            }
        }

        box.TextChanged += (_, _) =>
        {
            if (filtering) return;
            string typed = box.Text;
            if (combo.SelectedItem is BoneOption sel && string.Equals(sel.Label, typed, StringComparison.Ordinal)) return;
            string query = typed.Trim();
            if (query.Length == 0) baseSelection = null;
            var filtered = query.Length == 0
                ? all
                : all.Where(o => o.NodeIndex >= 0 && o.Label.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            filtering = true;
            _suppressBoneSelection = true;
            try
            {
                var selected = combo.SelectedItem as BoneOption;
                if (query.Length > 0 && baseSelection == null) baseSelection = selected ?? combo.SelectedItem as BoneOption;
                combo.ItemsSource = filtered;
                combo.SelectedItem = selected != null && filtered.Contains(selected) ? selected : null;
                combo.Text = typed;
                box.CaretIndex = typed.Length;
                if (query.Length > 0) combo.IsDropDownOpen = true;
            }
            finally
            {
                _suppressBoneSelection = false;
                filtering = false;
            }
        };

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                string typed = box.Text.Trim();
                var options = combo.Items.OfType<BoneOption>().ToList();
                BoneOption? pick = null;
                if (typed.Length > 0)
                    pick = options.FirstOrDefault(o => string.Equals(o.Label, typed, StringComparison.OrdinalIgnoreCase));
                pick ??= combo.IsDropDownOpen ? options.FirstOrDefault() : combo.SelectedItem as BoneOption;
                bool changed = pick != null && !ReferenceEquals(pick, baseSelection);
                if (pick != null)
                {
                    filtering = true;
                    _suppressBoneSelection = true;
                    try
                    {
                        combo.ItemsSource = all;
                        combo.SelectedItem = pick;
                        combo.Text = pick.Label;
                    }
                    finally
                    {
                        _suppressBoneSelection = false;
                        filtering = false;
                        baseSelection = null;
                    }
                }
                combo.IsDropDownOpen = false;
                if (changed) onCommitted();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                combo.IsDropDownOpen = false;
                RestoreSelection();
                e.Handled = true;
            }
        };

        combo.DropDownClosed += (_, _) =>
        {
            if (filtering) return;
            RestoreSelection();
        };
    }

    /// <summary>Highlights the selected bone in the matching preview, or clears the highlight on "(none)".</summary>
    private static void HighlightBone(ViewportHost viewport, ComboBox combo) =>
        viewport.SetHighlightNode(combo.SelectedItem is BoneOption option ? option.NodeIndex : -1);

    private void OnRowSelectionChanged(HumanBoneId bone, ComboBox targetCombo, ComboBox sourceCombo)
    {
        if (_updatingMapping || _suppressBoneSelection) return;
        PushUndo();
        SetMapEntry(_targetMap, bone, (targetCombo.SelectedItem as BoneOption)?.NodeIndex ?? -1);
        SetMapEntry(_sourceMap, bone, (sourceCombo.SelectedItem as BoneOption)?.NodeIndex ?? -1);
        RemapAddedTakes();
        UpdateMappingCount();
        UpdateStatus();
    }

    private static void SetMapEntry(Dictionary<HumanBoneId, int> map, HumanBoneId bone, int nodeIndex)
    {
        if (nodeIndex >= 0) map[bone] = nodeIndex;
        else map.Remove(bone);
    }

    private void OnAutoMapClick(object sender, RoutedEventArgs e)
    {
        _preview.SetHighlightNode(-1);
        _sourcePreview.SetHighlightNode(-1);
        PushUndo();
        AutoMap();
        RefreshMappingRows();
        RemapAddedTakes();
        UpdateInfo();
        UpdateStatus();
    }

    private void OnMappingToggleClick(object sender, RoutedEventArgs e)
    {
        _mappingCollapsed = !_mappingCollapsed;
        ApplyMappingCollapsed();
    }

    /// <summary>Shows or hides the body of the bone mapping card; the mapping itself is kept.</summary>
    /// <summary>Adds a collapse chevron to the left panel cards so long sections can be folded.</summary>
    private void SetupCardCollapse()
    {
        CardCollapse.Attach(TargetCard, TargetTitle);
        CardCollapse.Attach(ItemCard, ItemTitle);
        CardCollapse.Attach(SourceCard, SourceTitle);
        CardCollapse.Attach(AnimsCard, AnimsTitle);
        CardCollapse.Attach(TargetAnimsCard, TargetAnimsTitle);
        CardCollapse.Attach(EditingCard, EditingTitle);
    }

    private void ApplyMappingCollapsed()
    {
        if (MappingBody == null || MappingToggleText == null) return;
        MappingBody.Visibility = _mappingCollapsed ? Visibility.Collapsed : Visibility.Visible;
        MappingToggleText.Text = Loc.T(_mappingCollapsed ? "yoink.mapping.expand" : "yoink.mapping.collapse");
        ToolTipService.SetToolTip(MappingToggleButton, Loc.T(_mappingCollapsed ? "yoink.mapping.expand.tip" : "yoink.mapping.collapse.tip"));
    }

    private void OnClearTargetClick(object sender, RoutedEventArgs e) => ClearMappingSide(true);

    private void OnClearSourceClick(object sender, RoutedEventArgs e) => ClearMappingSide(false);

    /// <summary>Removes every bone assigned on one side of the mapping; the other side stays as it is.</summary>
    private void ClearMappingSide(bool isTarget)
    {
        if (isTarget ? _target == null : _source == null) return;
        var map = isTarget ? _targetMap : _sourceMap;
        if (map.Count == 0) return;
        PushUndo();
        map.Clear();
        if (isTarget) _shapeAssignedTarget = 0;
        else _shapeAssignedSource = 0;
        _preview.SetHighlightNode(-1);
        _sourcePreview.SetHighlightNode(-1);
        RefreshMappingRows();
        RemapAddedTakes();
        UpdateInfo();
        UpdateStatus();
        StatusText.Text = Loc.F("yoink.mapping.clearDone", Loc.T(isTarget ? "yoink.mapping.target" : "yoink.mapping.source"));
    }

    private void OnHideOptionalClick(object sender, RoutedEventArgs e) => UpdateMappingWarnings();

    private string? ProfileInitialDirectory()
    {
        try
        {
            string profiles = AppSettings.YoinkProfilesDirectory;
            if (!Directory.Exists(profiles)) Directory.CreateDirectory(profiles);
            return profiles;
        }
        catch { /* fall back to the model folder */ }
        string? targetDir = Path.GetDirectoryName(_target?.FilePath ?? "");
        if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir)) return targetDir;
        if (!string.IsNullOrWhiteSpace(_appSettings.LastDirectory) && Directory.Exists(_appSettings.LastDirectory))
            return _appSettings.LastDirectory;
        return null;
    }

    private string SuggestProfileFileName()
    {
        static string Clean(string value)
        {
            foreach (char ch in Path.GetInvalidFileNameChars()) value = value.Replace(ch, '_');
            return value.Trim();
        }
        string targetName = Clean(Path.GetFileNameWithoutExtension(_target?.FileName ?? ""));
        string sourceName = Clean(Path.GetFileNameWithoutExtension(_source?.FileName ?? ""));
        if (targetName.Length == 0 && sourceName.Length == 0) return "yoink-mapping.yoink.json";
        if (targetName.Length == 0) return sourceName + ".yoink.json";
        if (sourceName.Length == 0) return targetName + ".yoink.json";
        return $"{targetName}_to_{sourceName}.yoink.json";
    }

    // ------------------------------------------------------------------ Mapping profile save / load

    private void OnSaveProfileClick(object sender, RoutedEventArgs e)
    {
        bool hasExtras = (_target != null && _handItems.Count > 0) || _addedTakes.Any(t => t.Source == null && t.Animation.Playable);
        if ((MappedPairCount() == 0 && !hasExtras) || (_target == null && _source == null))
        {
            StatusText.Text = Loc.T("yoink.profile.needMapping");
            return;
        }
        var profile = YoinkProfile.FromMapping(_target, _source, _targetMap, _sourceMap);
        if (profile.Bones.Count == 0 && !hasExtras)
        {
            StatusText.Text = Loc.T("yoink.profile.needMapping");
            return;
        }
        PopulateProfileExtras(profile);
        var dlg = new SaveFileDialog
        {
            Title = Loc.T("yoink.profile.saveTitle"),
            Filter = Loc.T("yoink.profile.filter"),
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = SuggestProfileFileName()
        };
        string? initial = ProfileInitialDirectory();
        if (initial != null) dlg.InitialDirectory = initial;
        if (dlg.ShowDialog(this) != true) return;
        string path = dlg.FileName;
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".yoink.json";
        string profileName = Path.GetFileName(path);
        if (profileName.EndsWith(".yoink.json", StringComparison.OrdinalIgnoreCase)) profileName = profileName[..^".yoink.json".Length];
        else if (profileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) profileName = profileName[..^".json".Length];
        profile.Name = profileName;
        try
        {
            profile.Save(path);
            YoinkProfileStore.Remember(AppSettings.YoinkProfileIndexPath, path, profile);
            RefreshRecentProfiles();
            int extraItems = profile.HandItems.Count;
            int extraAnims = profile.AddedAnimations.Count;
            StatusText.Text = extraItems + extraAnims > 0
                ? Loc.F("yoink.profile.savedExtras", path, extraItems, extraAnims)
                : Loc.F("yoink.profile.saved", path);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not save mapping profile", ex);
            StatusText.Text = Loc.F("yoink.profile.saveFailed", ex.Message);
        }
    }

    private void OnLoadProfileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("yoink.profile.loadTitle"),
            Filter = Loc.T("yoink.profile.filter"),
            CheckFileExists = true,
            Multiselect = false
        };
        string? initial = ProfileInitialDirectory();
        if (initial != null) dlg.InitialDirectory = initial;
        if (dlg.ShowDialog(this) != true) return;
        LoadProfileFromPath(dlg.FileName);
    }

    private sealed class RecentProfileItem
    {
        public string Path { get; init; } = "";
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private void RefreshRecentProfiles()
    {
        _updatingRecentProfiles = true;
        try
        {
            var items = new List<RecentProfileItem>();
            var recents = YoinkProfileStore.Recent(AppSettings.YoinkProfileIndexPath, 8);
            if (recents.Count == 0)
            {
                items.Add(new RecentProfileItem { Label = Loc.T("yoink.profile.recent.none") });
            }
            else
            {
                items.Add(new RecentProfileItem { Label = Loc.T("yoink.profile.recent.pick") });
                foreach (var entry in recents)
                {
                    string label = string.IsNullOrWhiteSpace(entry.Name) ? Path.GetFileNameWithoutExtension(entry.Path) : entry.Name;
                    items.Add(new RecentProfileItem { Path = entry.Path, Label = label });
                }
            }
            RecentProfileCombo.ItemsSource = items;
            RecentProfileCombo.SelectedIndex = 0;
            RecentProfileCombo.IsEnabled = recents.Count > 0;
        }
        finally
        {
            _updatingRecentProfiles = false;
        }
    }

    private void OnRecentProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingRecentProfiles) return;
        if (RecentProfileCombo.SelectedItem is not RecentProfileItem item || item.Path.Length == 0) return;
        // Restore the placeholder so the same recent profile can be picked again.
        _updatingRecentProfiles = true;
        try { RecentProfileCombo.SelectedIndex = 0; }
        finally { _updatingRecentProfiles = false; }
        LoadProfileFromPath(item.Path);
    }

    /// <summary>Loads a profile file, applies it to the loaded models, updates recents and reports bone differences.</summary>
    private void LoadProfileFromPath(string path)
    {
        try
        {
            var profile = YoinkProfile.Load(path);
            if (profile == null)
            {
                StatusText.Text = Loc.T("yoink.profile.badFormat");
                return;
            }
            if (profile.VersionTooNew)
            {
                StatusText.Text = Loc.F("yoink.profile.tooNew", profile.Version, YoinkProfile.CurrentVersion);
                return;
            }
            PushUndo();
            var result = profile.ApplyWithReport(_target, _source, _targetMap, _sourceMap);
            YoinkProfileStore.Remember(AppSettings.YoinkProfileIndexPath, path, profile);
            RefreshRecentProfiles();
            RefreshMappingRows();
            RemapAddedTakes();
            var extras = ApplyProfileExtras(profile);
            UpdateInfo();
            UpdateStatus();
            string text = Loc.F("yoink.profile.loaded", profile.DisplayName(path), result.Pairs, HumanoidRigDetector.AllBones.Length);
            string diff = DescribeProfileResult(result);
            if (diff.Length > 0) text += "\n" + diff;
            if (extras.Items + extras.Animations > 0) text += "\n" + Loc.F("yoink.profile.extrasLoaded", extras.Items, extras.Animations);
            StatusText.Text = text;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not load mapping profile", ex);
            StatusText.Text = Loc.F("yoink.profile.loadFailed", ex.Message);
        }
    }

    /// <summary>Applies the most recent saved profile that matches the loaded target and/or source model by file name.</summary>
    private string? TryAutoApplyProfile()
    {
        if (_target == null && _source == null) return null;
        var entry = YoinkProfileStore.FindForRig(AppSettings.YoinkProfileIndexPath, _target?.FileName, _source?.FileName);
        if (entry == null) return null;
        var profile = YoinkProfile.Load(entry.Path);
        if (profile == null || profile.VersionTooNew) return null;
        bool targetMatch = _target != null && YoinkProfileStore.MatchesModel(entry.TargetModel, _target.FileName);
        bool sourceMatch = _source != null && YoinkProfileStore.MatchesModel(entry.SourceModel, _source.FileName);
        if (!targetMatch && !sourceMatch) return null;
        var snapshot = CaptureUndoState();
        var result = new YoinkProfileApplyResult();
        if (targetMatch && _target != null) MergeProfileResult(result, profile.ApplyToTarget(_target, _targetMap));
        if (sourceMatch && _source != null) MergeProfileResult(result, profile.ApplyToSource(_source, _sourceMap));
        result.Pairs = YoinkProfile.CountPairs(_targetMap, _sourceMap);
        if (result.TargetMapped == 0 && result.SourceMapped == 0) return null;
        PushUndoState(snapshot);
        YoinkProfileStore.Remember(AppSettings.YoinkProfileIndexPath, entry.Path, profile);
        RefreshRecentProfiles();
        string name = profile.DisplayName(entry.Path);
        if (_target != null && _source != null)
        {
            string text = Loc.F("yoink.profile.autoLoaded", name, result.Pairs, HumanoidRigDetector.AllBones.Length);
            string diff = DescribeProfileResult(result);
            if (diff.Length > 0) text += "\n" + diff;
            return text;
        }
        return Loc.F("yoink.profile.auto", name);
    }

    private static void MergeProfileResult(YoinkProfileApplyResult into, YoinkProfileApplyResult from)
    {
        into.TargetMapped += from.TargetMapped;
        into.SourceMapped += from.SourceMapped;
        into.MissingTarget.AddRange(from.MissingTarget);
        into.MissingSource.AddRange(from.MissingSource);
        into.MissingOptionalTarget.AddRange(from.MissingOptionalTarget);
        into.MissingOptionalSource.AddRange(from.MissingOptionalSource);
        into.ExtraTarget.AddRange(from.ExtraTarget);
        into.ExtraSource.AddRange(from.ExtraSource);
    }

    private static string JoinBoneNames(IEnumerable<string> names, int max = 5)
    {
        var distinct = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count == 0) return "";
        string text = string.Join(", ", distinct.Take(max));
        if (distinct.Count > max) text += "…";
        return text;
    }

    /// <summary>Summary of missing, optional and extra bones found when a profile was applied.</summary>
    private static string DescribeProfileResult(YoinkProfileApplyResult result)
    {
        if (!result.HasDifferences) return Loc.T("yoink.profile.diff.none");
        var lines = new List<string>();
        var missing = result.MissingTarget.Concat(result.MissingSource).ToList();
        if (missing.Count > 0)
            lines.Add(Loc.F("yoink.profile.diff.missing", missing.Distinct(StringComparer.OrdinalIgnoreCase).Count(), JoinBoneNames(missing)));
        var optional = result.MissingOptionalTarget.Concat(result.MissingOptionalSource).ToList();
        if (optional.Count > 0)
            lines.Add(Loc.F("yoink.profile.diff.optional", optional.Distinct(StringComparer.OrdinalIgnoreCase).Count(), JoinBoneNames(optional)));
        var extra = result.ExtraTarget.Concat(result.ExtraSource).ToList();
        if (extra.Count > 0)
            lines.Add(Loc.F("yoink.profile.diff.extra", extra.Distinct(StringComparer.OrdinalIgnoreCase).Count(), JoinBoneNames(extra)));
        return string.Join("\n", lines);
    }

    /// <summary>Re-applies the current bone mapping to the added takes and refreshes the target list and preview.</summary>
    private void RemapAddedTakes()
    {
        _mappingVersion++;
        _syncTake = null;
        if ((_addedTakes.Count > 0 || _draft != null) && _target != null && _sources.Count > 0)
            RegenerateAddedTakes();
        foreach (var take in _addedTakes) take.NeedsExport = true;
        if (_target != null && (_addedTakes.Count > 0 || _draft != null || SelectedTargetIndex >= 0))
            RefreshTargetAnimList(SelectedTargetIndex);
        else
            RefreshPreview();
    }

    /// <summary>Retargets a source animation with the take settings (speed, trim, loop, offset and root offset).</summary>
    private AnimationData? RetargetTake(AddedTake take, AnimationData sourceAnim)
    {
        var entry = take.Source;
        if (_target == null || entry == null) return null;
        var generated = AnimationRetargeter.Retarget(_target, entry.Scene, sourceAnim, _targetMap, entry.Map, AnimationRetargeter.DefaultFps);
        if (generated == null) return null;
        var result = AnimationRetargeter.AdjustTime(generated, take.Speed, take.TrimStart, take.TrimEnd,
            take.Loop ? Math.Max(1, take.Repetitions) : 1, take.TimeOffset) ?? generated;
        result.Name = take.Name;
        if (take.RootOffset != Vector3.Zero && _targetMap.TryGetValue(HumanBoneId.Hips, out int hipsNode))
            AnimationRetargeter.OffsetRoot(result, hipsNode, take.RootOffset);
        return result;
    }

    private void RegenerateAddedTakes()
    {
        if (_target == null) return;
        _syncTake = null;
        foreach (var take in _addedTakes)
        {
            var entry = take.Source;
            if (entry == null || take.SourceIndex < 0 || take.SourceIndex >= entry.Scene.Animations.Count) continue;
            var sourceAnim = entry.Scene.Animations[take.SourceIndex];
            if (!sourceAnim.Playable) continue;
            var generated = RetargetTake(take, sourceAnim);
            if (generated == null) continue;
            take.Animation = generated;
        }
        if (_draft?.Source != null && _draft.SourceIndex >= 0 && _draft.SourceIndex < _draft.Source.Scene.Animations.Count)
        {
            var draftSource = _draft.Source.Scene.Animations[_draft.SourceIndex];
            if (draftSource.Playable)
            {
                var generated = RetargetTake(_draft, draftSource);
                if (generated != null) _draft.Animation = generated;
            }
        }
        RebuildTargetAnimations();
    }

    private int MappedPairCount() => MappedPairCount(_activeSource);

    /// <summary>Number of humanoid bones mapped on both sides for one source model.</summary>
    private int MappedPairCount(SourceEntry? entry)
    {
        if (entry == null || _target == null) return 0;
        int count = 0;
        foreach (var id in Enum.GetValues<HumanBoneId>())
        {
            if (!_targetMap.TryGetValue(id, out int t) || !entry.Map.TryGetValue(id, out int s)) continue;
            if (t >= 0 && t < _target.Nodes.Count && s >= 0 && s < entry.Scene.Nodes.Count) count++;
        }
        return count;
    }

    private void UpdateMappingCount()
    {
        MappingCountText.Text = Loc.F("yoink.mapping.count", MappedPairCount(), HumanoidRigDetector.AllBones.Length);
        UpdateMappingWarnings();
    }

    /// <summary>Marks rows without a target or source bone and shows how many bones are still unpaired.</summary>
    private void UpdateMappingWarnings()
    {
        int targetMissing = 0, sourceMissing = 0;
        bool hideOptional = HideOptionalCheck?.IsChecked == true;
        foreach (var row in _rows)
        {
            bool missingTarget = _target != null && !_targetMap.ContainsKey(row.Bone);
            bool missingSource = _source != null && !_sourceMap.ContainsKey(row.Bone);
            if (missingTarget) targetMissing++;
            if (missingSource) sourceMissing++;
            row.RowBorder.Background = missingTarget || missingSource ? SoftRedBrush : Brushes.Transparent;
            bool mappedAnywhere = (_target != null && _targetMap.ContainsKey(row.Bone)) || (_source != null && _sourceMap.ContainsKey(row.Bone));
            bool hide = hideOptional && YoinkProfile.IsOptionalBone(row.Bone) && !mappedAnywhere;
            row.RowBorder.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        }
        if (MapWarningText != null)
        {
            bool any = targetMissing > 0 || sourceMissing > 0;
            MapWarningText.Text = any ? Loc.F("yoink.mapping.missing", targetMissing, sourceMissing) : "";
            MapWarningText.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
        if (ClearTargetButton != null)
        {
            ClearTargetButton.IsEnabled = _target != null && _targetMap.Count > 0;
            ClearSourceButton.IsEnabled = _source != null && _sourceMap.Count > 0;
        }
        UpdateRowSuggestions();
    }

    /// <summary>Rows without a pair list the closest name matches first in their drop-downs; complete mappings keep the node order.</summary>
    private void UpdateRowSuggestions()
    {
        foreach (var row in _rows)
        {
            if (!row.TargetCombo.IsDropDownOpen)
            {
                bool unpaired = _target != null && !_targetMap.ContainsKey(row.Bone);
                SetRowOptions(row.TargetCombo, SuggestionOptions(row.Bone, _targetOptions, unpaired));
            }
            if (!row.SourceCombo.IsDropDownOpen)
            {
                bool unpaired = _source != null && !_sourceMap.ContainsKey(row.Bone);
                SetRowOptions(row.SourceCombo, SuggestionOptions(row.Bone, _sourceOptions, unpaired));
            }
        }
    }

    private static List<BoneOption> SuggestionOptions(HumanBoneId bone, List<BoneOption> all, bool unpaired)
    {
        if (!unpaired || all.Count <= 2) return all;
        var result = new List<BoneOption>(all.Count) { all[0] };
        result.AddRange(BoneNameSuggestion.OrderBySuggestion(bone, all.Skip(1), o => o.Label));
        return result;
    }

    private void SetRowOptions(ComboBox combo, List<BoneOption> options)
    {
        if (ReferenceEquals(combo.ItemsSource, options)) return;
        int nodeIndex = (combo.SelectedItem as BoneOption)?.NodeIndex ?? -1;
        _suppressBoneSelection = true;
        try
        {
            combo.ItemsSource = options;
            combo.SelectedItem = FindOption(options, nodeIndex);
            combo.Text = (combo.SelectedItem as BoneOption)?.Label ?? options[0].Label;
        }
        finally
        {
            _suppressBoneSelection = false;
        }
    }

    // ------------------------------------------------------------------ Undo

    private UndoState CaptureUndoState() => new()
    {
        TargetMap = new Dictionary<HumanBoneId, int>(_targetMap),
        SourceMap = new Dictionary<HumanBoneId, int>(_sourceMap),
        Takes = _addedTakes.Select(CloneTake).ToList(),
        SelectedIndex = SelectedTargetIndex,
        SelectedName = (TargetAnimList.SelectedItem as TargetAnimItem)?.Name
    };

    private static AddedTake CloneTake(AddedTake take) => new()
    {
        Source = take.Source,
        SourceIndex = take.SourceIndex,
        Name = take.Name,
        Animation = take.Animation,
        Speed = take.Speed,
        TrimStart = take.TrimStart,
        TrimEnd = take.TrimEnd,
        Loop = take.Loop,
        Repetitions = take.Repetitions,
        TimeOffset = take.TimeOffset,
        RootOffset = take.RootOffset,
        NeedsExport = take.NeedsExport
    };

    private void PushUndo() => PushUndoState(CaptureUndoState());

    private void PushUndoState(UndoState state)
    {
        _undoStack.Add(state);
        if (_undoStack.Count > 50) _undoStack.RemoveAt(0);
    }

    /// <summary>Restores the mapping and the added takes of the last snapshot.</summary>
    private void Undo()
    {
        if (_undoStack.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.undo.empty");
            return;
        }
        var state = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        ClearDraft();
        _targetMap.Clear();
        foreach (var (bone, node) in state.TargetMap) _targetMap[bone] = node;
        _sourceMap.Clear();
        foreach (var (bone, node) in state.SourceMap) _sourceMap[bone] = node;
        _addedTakes.Clear();
        _addedTakes.AddRange(state.Takes.Select(CloneTake));
        foreach (var (idx, copy) in state.OriginalClones)
            if (idx >= 0 && idx < _originalAnims.Count) _originalAnims[idx] = copy;
        _panelTake = null;
        if (_abMode == 2 && _addedTakes.Count == 0) { _abMode = 0; UpdateAbButton(); }
        if (_abMode == 1 && _originalAnims.Count == 0) { _abMode = 0; UpdateAbButton(); }
        RefreshMappingRows();
        RebuildTargetAnimations();
        RefreshTargetAnimList(state.SelectedIndex, state.SelectedName);
        UpdateInfo();
        UpdateStatus();
        StatusText.Text = Loc.T("yoink.undo.done");
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (MatchShortcut(key, Keyboard.Modifiers) is not { } action) return;
        bool inText = Keyboard.FocusedElement is TextBox;
        bool inCombo = Keyboard.FocusedElement is ComboBox;
        switch (action)
        {
            case YoinkShortcutAction.Help:
                e.Handled = true;
                ShowShortcutHelp();
                return;
            case YoinkShortcutAction.Close:
                // The bone search fields and the drop-downs handle Escape themselves.
                if (inText || inCombo) return;
                e.Handled = true;
                Close();
                return;
            case YoinkShortcutAction.Undo:
                // Keep text undo inside the filter and search fields.
                if (inText) return;
                e.Handled = true;
                Undo();
                return;
            case YoinkShortcutAction.SaveProfile:
                e.Handled = true;
                OnSaveProfileClick(this, new RoutedEventArgs());
                return;
            case YoinkShortcutAction.Duplicate:
                if (inText || inCombo || SelectedAddedIndex() < 0) return;
                e.Handled = true;
                OnDuplicateAddedClick(this, new RoutedEventArgs());
                return;
            case YoinkShortcutAction.Rename:
                if (inText || inCombo || SelectedAddedIndex() < 0) return;
                e.Handled = true;
                RenameSelectedAdded();
                return;
            case YoinkShortcutAction.MoveUp:
                if (inText || inCombo || SelectedAddedIndex() < 0) return;
                e.Handled = true;
                MoveSelectedAdded(-1);
                return;
            case YoinkShortcutAction.MoveDown:
                if (inText || inCombo || SelectedAddedIndex() < 0) return;
                e.Handled = true;
                MoveSelectedAdded(1);
                return;
            case YoinkShortcutAction.Remove:
                if (inText || inCombo || SelectedAddedIndex() < 0) return;
                e.Handled = true;
                OnRemoveAddedClick(this, new RoutedEventArgs());
                return;
        }
    }

    /// <summary>Action bound to the key combination, or null when none matches the configured shortcuts.</summary>
    private YoinkShortcutAction? MatchShortcut(Key key, ModifierKeys modifiers)
    {
        ShortcutModifiers current = ShortcutModifiers.None;
        if ((modifiers & ModifierKeys.Control) != 0) current |= ShortcutModifiers.Control;
        if ((modifiers & ModifierKeys.Alt) != 0) current |= ShortcutModifiers.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) current |= ShortcutModifiers.Shift;
        if ((modifiers & ModifierKeys.Windows) != 0) current |= ShortcutModifiers.Windows;
        foreach (var pair in _shortcuts.Bindings)
        {
            if (pair.Value is not { } binding || binding.Modifiers != current) continue;
            if (Enum.TryParse<Key>(binding.Key, true, out Key boundKey) && boundKey == key) return pair.Key;
        }
        return null;
    }

    /// <summary>Shows the configured keyboard shortcuts, the drag-and-drop gestures and the shortcuts file path (F1).</summary>
    private void ShowShortcutHelp()
    {
        var lines = new List<string>();
        void Add(string locKey, YoinkShortcutAction action)
        {
            string text = _shortcuts.TextFor(action);
            if (text.Length > 0) lines.Add(Loc.F(locKey, text));
        }
        Add("yoink.help.line.undo", YoinkShortcutAction.Undo);
        Add("yoink.help.line.saveProfile", YoinkShortcutAction.SaveProfile);
        Add("yoink.help.line.duplicate", YoinkShortcutAction.Duplicate);
        Add("yoink.help.line.rename", YoinkShortcutAction.Rename);
        string up = _shortcuts.TextFor(YoinkShortcutAction.MoveUp);
        string down = _shortcuts.TextFor(YoinkShortcutAction.MoveDown);
        if (up.Length > 0 && down.Length > 0) lines.Add(Loc.F("yoink.help.line.move", up, down));
        else if (up.Length > 0) lines.Add(Loc.F("yoink.help.line.moveOne", up));
        else if (down.Length > 0) lines.Add(Loc.F("yoink.help.line.moveOne", down));
        Add("yoink.help.line.remove", YoinkShortcutAction.Remove);
        lines.Add(Loc.T("yoink.help.line.addSelected"));
        Add("yoink.help.line.help", YoinkShortcutAction.Help);
        Add("yoink.help.line.close", YoinkShortcutAction.Close);
        lines.Add("");
        lines.Add(Loc.T("yoink.help.body"));
        lines.Add("");
        lines.Add(Loc.F("yoink.help.config", AppSettings.YoinkShortcutsPath));
        if (_shortcutWarnings.Count > 0) lines.Add(Loc.F("yoink.help.configWarn", _shortcutWarnings.Count));
        MessageBox.Show(this, string.Join("\n", lines), Loc.T("yoink.help.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void UpdateTargetCount() =>
        TargetAnimsCountText.Text = Loc.F("yoink.targetAnims.count", _originalAnims.Count, _addedTakes.Count);

    // ------------------------------------------------------------------ Source animations

    private void RefreshAnimList()
    {
        int previous = SelectedAnim?.Index ?? -1;
        SourceEntry? previousSource = SelectedAnim?.Source;
        string? previousName = SelectedAnim?.Name;
        var playable = new List<AnimItem>();
        bool many = _sources.Count > 1;
        foreach (var entry in _sources)
        {
            string label = many ? Path.GetFileName(entry.Scene.FileName) : "";
            var anims = entry.Scene.Animations;
            for (int i = 0; i < anims.Count; i++)
            {
                if (!anims[i].Playable) continue;
                playable.Add(new AnimItem { Index = i, Name = anims[i].Name, Duration = anims[i].Duration, Source = entry, SourceLabel = label });
            }
        }
        string query = _animFilter.Trim();
        _animItems = query.Length == 0
            ? playable
            : playable.Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        AnimList.ItemsSource = _animItems;
        int select = _animItems.FindIndex(x => ReferenceEquals(x.Source, previousSource) && x.Index == previous);
        if (select < 0 && previousName != null)
            select = _animItems.FindIndex(x => ReferenceEquals(x.Source, previousSource) && string.Equals(x.Name, previousName, StringComparison.OrdinalIgnoreCase));
        AnimList.SelectedIndex = select >= 0 ? select : (_animItems.Count > 0 ? 0 : -1);
        if (_animItems.Count == 0)
            AnimsEmptyText.Text = Loc.T(playable.Count > 0 ? "yoink.filter.empty" : "yoink.anims.empty");
        AnimsEmptyText.Visibility = _animItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddSelectedButton.IsEnabled = _animItems.Count > 0;
        AddAllButton.IsEnabled = _animItems.Count > 0;
        UpdateTestButton();
    }

    private void OnAnimFilterChanged(object sender, TextChangedEventArgs e)
    {
        _animFilter = AnimFilterBox?.Text ?? "";
        RefreshAnimList();
    }

    private void OnTargetAnimFilterChanged(object sender, TextChangedEventArgs e)
    {
        _targetFilter = TargetAnimFilterBox?.Text ?? "";
        string? currentName = (TargetAnimList.SelectedItem as TargetAnimItem)?.Name;
        RefreshTargetAnimList(-1, currentName);
    }

    private void OnAnimListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || SelectedAnim is not { } item) return;
        e.Handled = true;
        AddTakes(new[] { item });
    }

    private void OnAnimSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateTestButton();
        // With Sync on, the target follows the selected source animation.
        if (SyncToggle.IsChecked != true) return;
        if (_draft != null) ClearDraft();
        RefreshPreview();
    }

    private void OnAddSelectedClick(object sender, RoutedEventArgs e)
    {
        if (SelectedAnim is { } item) AddTakes(new[] { item });
        else StatusText.Text = Loc.T("yoink.anims.empty");
    }

    /// <summary>Tests the selected source animation in the preview without adding it to the target. Click again to go back.</summary>
    private void OnTestSelectedClick(object sender, RoutedEventArgs e)
    {
        if (_draft != null)
        {
            ClearDraft();
            RefreshPreview();
            StatusText.Text = Loc.T("yoink.test.back");
            return;
        }
        if (_target == null || _sources.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.export.needBoth");
            return;
        }
        if (SelectedAnim is not { Source: not null } item)
        {
            StatusText.Text = Loc.T("yoink.anims.empty");
            return;
        }
        if (MappedPairCount(item.Source) == 0)
        {
            StatusText.Text = Loc.T("yoink.export.noBones");
            return;
        }
        if (item.Index < 0 || item.Index >= item.Source.Scene.Animations.Count) return;
        var sourceAnim = item.Source.Scene.Animations[item.Index];
        if (!sourceAnim.Playable) return;
        var draft = new AddedTake { Source = item.Source, SourceIndex = item.Index, Name = UniqueAnimName(sourceAnim.Name, null) };
        ReadPanelIntoTake(draft);
        var generated = RetargetTake(draft, sourceAnim);
        if (generated == null)
        {
            StatusText.Text = Loc.T("yoink.export.noAnim");
            return;
        }
        draft.Animation = generated;
        _draft = draft;
        _panelTake = draft;
        RebuildTargetAnimations();
        RefreshPreview();
        StatusText.Text = Loc.F("yoink.testing", sourceAnim.Name);
    }

    /// <summary>Discards the temporary preview take; the preview goes back to the selected target animation.</summary>
    private void ClearDraft()
    {
        if (_draft == null) return;
        if (ReferenceEquals(_panelTake, _draft)) _panelTake = null;
        _draft = null;
        RebuildTargetAnimations();
        UpdateTestButton();
    }

    private void UpdateTestButton()
    {
        bool testing = _draft != null;
        TestSelectedText.Text = Loc.T(testing ? "yoink.test.back" : "yoink.test");
        TestSelectedButton.ToolTip = Loc.T(testing ? "yoink.test.back.tip" : "yoink.test.tip");
        TestSelectedButton.IsEnabled = testing || _animItems.Count > 0;
    }

    private void OnAddAllClick(object sender, RoutedEventArgs e)
    {
        if (_animItems.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.anims.empty");
            return;
        }
        AddTakes(_animItems);
    }

    /// <summary>Retargets the given source animations and adds them to the target's animation list.</summary>
    private void AddTakes(IEnumerable<AnimItem> items)
    {
        if (_target == null || _sources.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.export.needBoth");
            return;
        }
        var snapshot = CaptureUndoState();
        ClearDraft();
        int selectAdded = -1;
        int addedCount = 0;
        bool anyNew = false;
        bool anyMapped = false;
        foreach (var item in items)
        {
            var entry = item.Source;
            if (entry == null || item.Index < 0 || item.Index >= entry.Scene.Animations.Count) continue;
            var sourceAnim = entry.Scene.Animations[item.Index];
            if (!sourceAnim.Playable) continue;
            if (MappedPairCount(entry) == 0) continue;
            anyMapped = true;
            int existing = _addedTakes.FindIndex(t => ReferenceEquals(t.Source, entry) && t.SourceIndex == item.Index);
            AddedTake take;
            if (existing >= 0)
            {
                take = _addedTakes[existing];
                selectAdded = Math.Max(selectAdded, existing);
            }
            else
            {
                take = new AddedTake { Source = entry, SourceIndex = item.Index, Name = UniqueAnimName(sourceAnim.Name, null) };
                ReadPanelIntoTake(take);
            }
            var generated = RetargetTake(take, sourceAnim);
            if (generated == null) continue;
            take.Animation = generated;
            take.NeedsExport = true;
            if (existing < 0)
            {
                _addedTakes.Add(take);
                anyNew = true;
                selectAdded = _addedTakes.Count - 1;
            }
            addedCount++;
        }
        if (addedCount == 0)
        {
            StatusText.Text = Loc.T(anyMapped ? "yoink.export.noAnim" : "yoink.export.noBones");
            return;
        }
        if (anyNew) PushUndoState(snapshot);
        RebuildTargetAnimations();
        if (_abMode != 0) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(_originalAnims.Count + Math.Max(selectAdded, 0));
        StatusText.Text = addedCount == 1
            ? Loc.F("yoink.added", _addedTakes[Math.Max(selectAdded, 0)].Name)
            : Loc.F("yoink.added.plural", addedCount);
    }

    private string UniqueAnimName(string baseName, AddedTake? replacing)
    {
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "Animation";
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var anim in _originalAnims) used.Add(anim.Name);
        foreach (var take in _addedTakes)
            if (!ReferenceEquals(take, replacing)) used.Add(take.Name);
        if (used.Add(baseName)) return baseName;
        for (int n = 2; ; n++)
        {
            string candidate = $"{baseName} ({n})";
            if (used.Add(candidate)) return candidate;
        }
    }

    // ------------------------------------------------------------------ Target animations (originals + added)

    private void RebuildTargetAnimations()
    {
        if (_target == null) return;
        _target.Animations.Clear();
        foreach (var anim in _originalAnims) _target.Animations.Add(anim);
        foreach (var take in _addedTakes) _target.Animations.Add(take.Animation);
        if (_draft != null) _target.Animations.Add(_draft.Animation);
        if (_syncTake != null) _target.Animations.Add(_syncTake.Animation);
    }

    private void RefreshTargetAnimList(int selectIndex = -1, string? preferName = null)
    {
        _updatingTargetList = true;
        try
        {
            var all = new List<TargetAnimItem>();
            for (int i = 0; i < _originalAnims.Count; i++)
                all.Add(new TargetAnimItem
                {
                    Index = i,
                    Name = _originalAnims[i].Name,
                    Duration = _originalAnims[i].Duration,
                    Added = false
                });
            int baseCount = _originalAnims.Count;
            for (int j = 0; j < _addedTakes.Count; j++)
            {
                var take = _addedTakes[j];
                string tip;
                var takeSource = take.Source;
                if (takeSource != null && take.SourceIndex >= 0 && take.SourceIndex < takeSource.Scene.Animations.Count)
                {
                    var srcAnim = takeSource.Scene.Animations[take.SourceIndex];
                    tip = Loc.F("yoink.targetAnims.tip.source", srcAnim.Name, srcAnim.Duration);
                    if (_sources.Count > 1) tip += "\n" + takeSource.Scene.FileName;
                }
                else
                {
                    tip = Loc.T("yoink.targetAnims.tip.generated");
                }
                if (take.NeedsExport) tip += "\n" + Loc.T("yoink.targetAnims.tip.unexported");
                all.Add(new TargetAnimItem
                {
                    Index = baseCount + j,
                    Name = take.Name,
                    Duration = take.Animation.Duration,
                    Added = true,
                    NeedsExport = take.NeedsExport,
                    ToolTip = tip
                });
            }

            // Name filter first, then the A/B filter (0 shows all, 1 originals only, 2 added animations only).
            string query = _targetFilter.Trim();
            var filtered = query.Length == 0 ? all : all.Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            var items = _abMode == 0 ? filtered : filtered.Where(x => _abMode == 2 ? x.Added : !x.Added).ToList();
            TargetAnimList.ItemsSource = items;
            int newSelection = -1;
            if (selectIndex >= 0) newSelection = items.FindIndex(x => x.Index == selectIndex);
            if (newSelection < 0 && preferName != null)
                newSelection = items.FindIndex(x => string.Equals(x.Name, preferName, StringComparison.OrdinalIgnoreCase));
            if (newSelection < 0 && items.Count > 0) newSelection = 0;
            TargetAnimList.SelectedIndex = newSelection;
            if (items.Count > 0)
            {
                TargetAnimList.UpdateLayout();
                for (int i = 0; i < items.Count; i++)
                    if (TargetAnimList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem row)
                        ToolTipService.SetToolTip(row, (row.DataContext as TargetAnimItem)?.ToolTip);
            }

            if (items.Count == 0)
            {
                TargetAnimsEmptyText.Text = all.Count == 0
                    ? Loc.T("yoink.targetAnims.empty")
                    : filtered.Count == 0
                        ? Loc.T("yoink.filter.empty")
                        : Loc.T(_abMode == 2 ? "yoink.ab.empty.added" : "yoink.ab.empty.originals");
            }
            TargetAnimsEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updatingTargetList = false;
        }
        UpdateTargetCount();
        RefreshBlendCombos();
        UpdateTargetButtons();
        UpdatePreviewInfo();
        RefreshPreview();
    }

    private void UpdateAbButton()
    {
        if (AbButtonText == null) return;
        AbButtonText.Text = _abMode switch
        {
            1 => Loc.T("yoink.ab.originals"),
            2 => Loc.T("yoink.ab.added"),
            _ => Loc.T("yoink.ab.button")
        };
    }

    /// <summary>A/B cycles the target list: all → originals only → added only → all, keeping an equivalent selection by name.</summary>
    private void OnAbClick(object sender, RoutedEventArgs e)
    {
        if (_target == null) return;
        string? currentName = (TargetAnimList.SelectedItem as TargetAnimItem)?.Name;
        int next = (_abMode + 1) % 3;
        if (next == 1 && _originalAnims.Count == 0) next = 2;
        if (next == 2 && _addedTakes.Count == 0) next = 1;
        if (next == 1 && _originalAnims.Count == 0) next = 0;
        if (next == 2 && _addedTakes.Count == 0) next = 0;
        _abMode = next;
        UpdateAbButton();
        int currentIndex = (TargetAnimList.SelectedItem as TargetAnimItem)?.Index ?? -1;
        RefreshTargetAnimList(currentIndex, currentName);
    }

    private void UpdateTargetButtons()
    {
        bool added = TargetAnimList.SelectedItem is TargetAnimItem { Added: true };
        int addedIndex = SelectedAddedIndex();
        RemoveAddedButton.IsEnabled = added;
        RenameAddedButton.IsEnabled = added && _target != null;
        RemoveAllAddedButton.IsEnabled = _addedTakes.Count > 0;
        MoveUpAddedButton.IsEnabled = addedIndex > 0;
        MoveDownAddedButton.IsEnabled = addedIndex >= 0 && addedIndex < _addedTakes.Count - 1;
        DuplicateAddedButton.IsEnabled = addedIndex >= 0;
        ApplySettingsButton.IsEnabled = addedIndex >= 0 && _addedTakes.Where((_, i) => i != addedIndex).Any(t => t.Source != null);
        ResetAddedButton.IsEnabled = addedIndex >= 0 && _addedTakes[addedIndex].Source != null;
        NewAnimButton.IsEnabled = _target != null && !_exporting;
    }

    /// <summary>Index of the selected added take in <see cref="_addedTakes"/>, or -1 when an original or nothing is selected.</summary>
    private int SelectedAddedIndex()
    {
        if (_target == null || TargetAnimList.SelectedItem is not TargetAnimItem { Added: true } item) return -1;
        int index = item.Index - _originalAnims.Count;
        return index >= 0 && index < _addedTakes.Count ? index : -1;
    }

    private void OnTargetAnimSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingTargetList) return;
        ClearDraft();
        if (TargetAnimList.SelectedItem is TargetAnimItem { Added: true } item)
        {
            int added = item.Index - _originalAnims.Count;
            _panelTake = added >= 0 && added < _addedTakes.Count ? _addedTakes[added] : null;
        }
        else
        {
            _panelTake = null;
        }
        LoadAdjustPanel(_panelTake);
        UpdateTargetButtons();
        RefreshPreview();
    }

    private void OnRemoveAddedClick(object sender, RoutedEventArgs e)
    {
        if (TargetAnimList.SelectedItem is not TargetAnimItem { Added: true } item || _target == null)
        {
            StatusText.Text = Loc.T("yoink.targetAnims.noneSelected");
            return;
        }
        int addedIndex = item.Index - _originalAnims.Count;
        if (addedIndex < 0 || addedIndex >= _addedTakes.Count) return;
        string name = _addedTakes[addedIndex].Name;
        PushUndo();
        ClearDraft();
        _addedTakes.RemoveAt(addedIndex);
        RebuildTargetAnimations();
        int next = _addedTakes.Count > 0
            ? _originalAnims.Count + Math.Min(addedIndex, _addedTakes.Count - 1)
            : (_originalAnims.Count > 0 ? 0 : -1);
        if (_addedTakes.Count == 0 && _abMode == 2) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(next);
        StatusText.Text = Loc.F("yoink.targetAnims.removed", name);
    }

    private void OnRemoveAllAddedClick(object sender, RoutedEventArgs e)
    {
        if (_addedTakes.Count == 0 || _target == null) return;
        int count = _addedTakes.Count;
        PushUndo();
        ClearDraft();
        _addedTakes.Clear();
        if (_abMode == 2) { _abMode = 0; UpdateAbButton(); }
        RebuildTargetAnimations();
        RefreshTargetAnimList();
        StatusText.Text = Loc.F("yoink.targetAnims.removeAllDone", count);
    }

    private void OnMoveAddedUpClick(object sender, RoutedEventArgs e) => MoveSelectedAdded(-1);

    private void OnMoveAddedDownClick(object sender, RoutedEventArgs e) => MoveSelectedAdded(1);

    /// <summary>Moves the selected added take one place earlier or later; the order is also the export order.</summary>
    private void MoveSelectedAdded(int direction)
    {
        int index = SelectedAddedIndex();
        if (index < 0) return;
        MoveAddedTake(index, index + direction);
    }

    /// <summary>Moves an added take to a new position; the order is also the export order.</summary>
    private void MoveAddedTake(int from, int to)
    {
        if (from < 0 || from >= _addedTakes.Count) return;
        to = Math.Clamp(to, 0, _addedTakes.Count - 1);
        if (from == to) return;
        PushUndo();
        var take = _addedTakes[from];
        _addedTakes.RemoveAt(from);
        _addedTakes.Insert(to, take);
        foreach (var t in _addedTakes) t.NeedsExport = true;
        RebuildTargetAnimations();
        RefreshTargetAnimList(_originalAnims.Count + to);
        StatusText.Text = Loc.F("yoink.targetAnims.moved", take.Name);
    }

    private void OnDuplicateAddedClick(object sender, RoutedEventArgs e)
    {
        int index = SelectedAddedIndex();
        if (index < 0 || _target == null) return;
        var source = _addedTakes[index];
        string name = UniqueAnimName($"{source.Name} {Loc.T("yoink.targetAnims.copySuffix")}", null);
        var copy = CloneTake(source);
        copy.Name = name;
        copy.Animation = CloneAnimation(source.Animation, name);
        PushUndo();
        copy.NeedsExport = true;
        _addedTakes.Insert(index + 1, copy);
        if (_abMode == 1) { _abMode = 0; UpdateAbButton(); }
        RebuildTargetAnimations();
        RefreshTargetAnimList(_originalAnims.Count + index + 1);
        StatusText.Text = Loc.F("yoink.targetAnims.copied", name);
    }

    private void OnApplySettingsToAllClick(object sender, RoutedEventArgs e)
    {
        int index = SelectedAddedIndex();
        if (index < 0 || _target == null || _sources.Count == 0) return;
        var from = _addedTakes[index];
        var targets = new List<AddedTake>();
        for (int i = 0; i < _addedTakes.Count; i++)
        {
            if (i == index) continue;
            // Pose, blend and join takes have no source animation, so retarget settings do not apply to them.
            if (_addedTakes[i].Source == null) continue;
            targets.Add(_addedTakes[i]);
        }
        if (targets.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.targetAnims.applyAllNone");
            return;
        }
        PushUndo();
        foreach (var take in targets)
        {
            take.Speed = from.Speed;
            take.TrimStart = from.TrimStart;
            take.TrimEnd = from.TrimEnd;
            take.Loop = from.Loop;
            take.Repetitions = from.Repetitions;
            take.TimeOffset = from.TimeOffset;
            take.RootOffset = from.RootOffset;
        }
        RegenerateAddedTakes();
        foreach (var take in targets) take.NeedsExport = true;
        RefreshTargetAnimList(_originalAnims.Count + index, from.Name);
        StatusText.Text = Loc.F("yoink.targetAnims.applyAllDone", targets.Count);
    }

    private void OnResetAddedClick(object sender, RoutedEventArgs e)
    {
        int index = SelectedAddedIndex();
        if (index < 0 || _target == null) return;
        var take = _addedTakes[index];
        if (take.Source == null) return;
        PushUndo();
        take.Speed = 1;
        take.TrimStart = 0;
        take.TrimEnd = 0;
        take.Loop = false;
        take.Repetitions = 1;
        take.TimeOffset = 0;
        take.RootOffset = Vector3.Zero;
        var resetEntry = take.Source;
        if (resetEntry != null && take.SourceIndex < resetEntry.Scene.Animations.Count && resetEntry.Scene.Animations[take.SourceIndex].Playable)
        {
            var generated = RetargetTake(take, resetEntry.Scene.Animations[take.SourceIndex]);
            if (generated != null) take.Animation = generated;
        }
        take.NeedsExport = true;
        LoadAdjustPanel(take);
        RebuildTargetAnimations();
        RefreshTargetAnimList(_originalAnims.Count + index, take.Name);
        StatusText.Text = Loc.F("yoink.targetAnims.resetDone", take.Name);
    }

    /// <summary>Deep copy of an animation with a new name, used when duplicating an added take.</summary>
    private static AnimationData CloneAnimation(AnimationData source, string name)
    {
        var copy = AnimationCloner.Clone(source);
        copy.Name = name;
        return copy;
    }

    // ------------------------------------------------------------------ Preview

    private void AttachSourcePreview()
    {
        if (_activeSource == null)
        {
            _sourceAttached = false;
            UpdatePreviewLayout();
            return;
        }
        if (!SourcePreviewHost.Children.Contains(_sourcePreview))
            SourcePreviewHost.Children.Add(_sourcePreview);
        _sourcePreview.SetScene(_activeSource.Scene);
        _sourceAttached = true;
        _sourceNeedsFit = true;
        _sourceNeedsOrientationSync = true;
        UpdatePreviewLayout();
    }

    /// <summary>Source shown beside the target: the tested/added take's source, or a source animation with the same name.</summary>
    private (SourceEntry? Entry, int Index) CompareSourceSelection()
    {
        if (_draft != null) return (_draft.Source, _draft.SourceIndex);
        if (TargetAnimList.SelectedItem is TargetAnimItem { Added: true } item)
        {
            int added = item.Index - _originalAnims.Count;
            if (added >= 0 && added < _addedTakes.Count)
            {
                var take = _addedTakes[added];
                var takeEntry = take.Source;
                if (takeEntry != null && take.SourceIndex >= 0 && take.SourceIndex < takeEntry.Scene.Animations.Count
                    && takeEntry.Scene.Animations[take.SourceIndex].Playable)
                    return (takeEntry, take.SourceIndex);
                return (null, -1);
            }
        }
        else if (TargetAnimList.SelectedItem is TargetAnimItem targetItem)
        {
            foreach (var entry in _sources)
            {
                int index = entry.Scene.Animations.FindIndex(a => a.Playable && string.Equals(a.Name, targetItem.Name, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) return (entry, index);
            }
        }
        return (null, -1);
    }

    /// <summary>True while the target must play the retargeted source animation, in step with the source.</summary>
    private bool SyncActive => SyncToggle.IsChecked == true && _sources.Count > 0;

    /// <summary>Source and animation that the target plays while Sync is on.</summary>
    private (SourceEntry? Entry, int Index) SyncSourceSelection()
    {
        if (_draft != null) return (_draft.Source, _draft.SourceIndex);
        if (TargetAnimList.SelectedItem is TargetAnimItem { Added: true } addedItem)
        {
            int added = addedItem.Index - _originalAnims.Count;
            if (added >= 0 && added < _addedTakes.Count) return (_addedTakes[added].Source, _addedTakes[added].SourceIndex);
        }
        if (AnimList.SelectedItem is AnimItem sourceItem) return (sourceItem.Source, sourceItem.Index);
        return (null, -1);
    }

    /// <summary>Builds the retargeted copy of the given source animation that the target shows during Sync.</summary>
    private void EnsureSyncTake(SourceEntry? entry, int sourceIndex)
    {
        if (_target == null || entry == null)
        {
            _syncTake = null;
            return;
        }
        if (_syncTake != null && ReferenceEquals(_syncTake.Source, entry) && _syncTake.SourceIndex == sourceIndex && _syncTakeVersion == _mappingVersion) return;
        _syncTake = null;
        if (sourceIndex < 0 || sourceIndex >= entry.Scene.Animations.Count) return;
        var sourceAnim = entry.Scene.Animations[sourceIndex];
        if (!sourceAnim.Playable) return;
        var generated = AnimationRetargeter.Retarget(_target, entry.Scene, sourceAnim, _targetMap, entry.Map, AnimationRetargeter.DefaultFps);
        if (generated == null) return;
        generated.Name = UniqueAnimName(sourceAnim.Name, null);
        _syncTake = new AddedTake { Source = entry, SourceIndex = sourceIndex, Name = generated.Name, Animation = generated };
        _syncTakeVersion = _mappingVersion;
        RebuildTargetAnimations();
    }

    /// <summary>In Sync the source drives playback time and the target copies it.</summary>
    private void ApplyTimeMaster()
    {
        _sourcePreview.SetTimeMaster(null);
        _preview.SetTimeMaster(SyncActive ? _sourcePreview : null);
    }

    /// <summary>Puts the target at the same moment of the source animation.</summary>
    private void AlignSyncedTime()
    {
        if (!SyncActive) return;
        if (_preview.AnimationIndex < 0 || _sourcePreview.AnimationIndex < 0) return;
        double time = _sourcePreview.AnimationTime;
        double duration = _preview.AnimationDuration;
        if (duration > 0) time %= duration;
        _preview.SetAnimationTime(time);
    }

    private void RefreshPreview()
    {
        UpdatePreviewLayout();
        ApplyTimeMaster();

        bool sync = SyncActive;
        var (syncEntry, syncSourceIndex) = sync ? SyncSourceSelection() : ((SourceEntry?)null, -1);
        bool syncReady = sync && syncEntry != null && syncSourceIndex >= 0 && _target != null && MappedPairCount(syncEntry) > 0;
        bool draftMatchesSync = syncReady && _draft != null && ReferenceEquals(_draft.Source, syncEntry) && _draft.SourceIndex == syncSourceIndex;
        if (syncReady && !draftMatchesSync)
            EnsureSyncTake(syncEntry, syncSourceIndex);
        // Drop the retargeted take whenever it is no longer valid (no mapping, no target, changed mapping or source).
        if (_syncTake != null && (!syncReady || draftMatchesSync || _syncTakeVersion != _mappingVersion
            || !ReferenceEquals(_syncTake.Source, syncEntry) || _syncTake.SourceIndex != syncSourceIndex))
        {
            _syncTake = null;
            RebuildTargetAnimations();
        }

        int previewIndex = -1;
        if (_target != null)
        {
            if (draftMatchesSync)
            {
                int draftIndex = _originalAnims.Count + _addedTakes.Count;
                if (draftIndex >= 0 && draftIndex < _target.Animations.Count && _target.Animations[draftIndex].Playable)
                    previewIndex = draftIndex;
            }
            else if (syncReady && _syncTake != null)
            {
                int syncIndex = _originalAnims.Count + _addedTakes.Count + (_draft != null ? 1 : 0);
                if (syncIndex >= 0 && syncIndex < _target.Animations.Count && _target.Animations[syncIndex].Playable)
                    previewIndex = syncIndex;
            }
            if (previewIndex < 0)
            {
                // Sync off, or Sync on without a valid retarget: show the selected target animation (never a stale retarget).
                if (!sync && _draft != null)
                {
                    int draftIndex = _originalAnims.Count + _addedTakes.Count;
                    if (draftIndex >= 0 && draftIndex < _target.Animations.Count && _target.Animations[draftIndex].Playable)
                        previewIndex = draftIndex;
                }
                else
                {
                    int selected = SelectedTargetIndex;
                    if (selected >= 0 && selected < _target.Animations.Count && _target.Animations[selected].Playable)
                        previewIndex = selected;
                }
            }
        }

        if (_target == null)
        {
            _preview.PauseAnimation();
            _preview.SetScene(null);
            _targetAttached = false;
            _pendingPreview = false;
            _pendingPreviewIndex = -1;
            _pendingPreviewPlay = false;
        }
        else
        {
            EnsureTargetSceneAttached();
            if (_preview.IsRendererReady)
            {
                _pendingPreview = false;
                _preview.Loop = true;
                _preview.RefreshAnimations(previewIndex, previewIndex >= 0);
            }
            else
            {
                _pendingPreview = true;
                _pendingPreviewIndex = previewIndex;
                _pendingPreviewPlay = previewIndex >= 0;
            }
        }

        if (_sourceAttached)
        {
            var (compareEntry, compareIndex) = sync ? (syncEntry, syncSourceIndex) : CompareSourceSelection();
            var displayEntry = compareEntry ?? _activeSource;
            int sourceIndex = compareEntry != null ? compareIndex : -1;
            bool playSource = sourceIndex >= 0 && (previewIndex >= 0 || sync);
            if (displayEntry != null)
            {
                bool sceneChanged = !ReferenceEquals(_sourcePreview.Scene, displayEntry.Scene);
                if (_sourcePreview.IsRendererReady && sceneChanged)
                {
                    _sourcePreview.SetScene(displayEntry.Scene);
                    _sourcePreview.FitView();
                    if (_preview.HasScene) _sourcePreview.SyncCameraOrientationFrom(_preview);
                }
                if (_sourcePreview.IsRendererReady)
                {
                    _pendingSourcePreview = false;
                    _sourcePreview.Loop = true;
                    _sourcePreview.RefreshAnimations(sourceIndex, playSource);
                    if (playSource && sync)
                        AlignSyncedTime();
                    else if (playSource && _preview.AnimationTime > 0)
                        _sourcePreview.SetAnimationTime(Math.Min(_preview.AnimationTime, _sourcePreview.AnimationDuration));
                }
                else
                {
                    _pendingSourcePreview = true;
                    _pendingSourceIndex = sourceIndex;
                    _pendingSourcePlay = playSource;
                    if (sceneChanged)
                    {
                        _sourceNeedsFit = true;
                        _sourceNeedsOrientationSync = true;
                    }
                }
            }
            else
            {
                _sourcePreview.SetScene(null);
            }
        }

        if (_poseEditing)
        {
            if (_poseSession == null && EditableTargetIndex() < 0) SetPoseEditMode(false, silent: true);
            else RefreshPoseHandles();
        }
        if (_itemAdjustMode) RefreshItemAdjustHandles();
        UpdatePlayButton();
        UpdatePreviewInfo();
        UpdateTimeline();
    }

    /// <summary>Attaches the target scene to the preview again when the renderer was lost, recreated or replaced.</summary>
    private void EnsureTargetSceneAttached()
    {
        if (_target == null) return;
        bool fresh = !_targetAttached;
        if (fresh || !ReferenceEquals(_preview.Scene, _target))
        {
            _targetAttached = true;
            _preview.SetScene(_target);
            _preview.FitView();
        }
    }

    private void OnPreviewFrameRendered(ViewportHost viewport)
    {
        if (_pendingPreview)
        {
            _pendingPreview = false;
            if (viewport.IsRendererReady)
            {
                if (_target != null)
                {
                    bool reattach = !ReferenceEquals(viewport.Scene, _target);
                    EnsureTargetSceneAttached();
                    if (reattach) viewport.FitView();
                }
                viewport.Loop = true;
                viewport.RefreshAnimations(_pendingPreviewIndex, _pendingPreviewPlay && _pendingPreviewIndex >= 0);
                UpdatePlayButton();
            }
        }
        if (!TimelineSlider.IsMouseCaptureWithin && !_updatingTimeline) UpdateTimeline();
    }

    private void OnSourcePreviewFrameRendered(ViewportHost viewport)
    {
        if (!viewport.IsRendererReady) return;
        if (_sourceNeedsFit)
        {
            _sourceNeedsFit = false;
            viewport.FitView();
        }
        if (_sourceNeedsOrientationSync)
        {
            _sourceNeedsOrientationSync = false;
            if (_preview.HasScene) viewport.SyncCameraOrientationFrom(_preview);
        }
        if (_pendingSourcePreview)
        {
            _pendingSourcePreview = false;
            viewport.Loop = true;
            viewport.RefreshAnimations(_pendingSourceIndex, _pendingSourcePlay && _pendingSourceIndex >= 0);
            UpdatePlayButton();
        }
    }

    private void OnPreviewCameraMoved(ViewportHost source)
    {
        if (_syncingCamera) return;
        var other = ReferenceEquals(source, _preview) ? _sourcePreview : _preview;
        if (!other.HasScene) return;
        _syncingCamera = true;
        try { other.SyncCameraOrientationFrom(source); }
        finally { _syncingCamera = false; }
    }

    private void UpdatePreviewLayout()
    {
        bool hasSource = _activeSource != null;
        bool showSource = hasSource && CompareToggle.IsChecked == true;
        CompareToggle.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
        SyncToggle.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
        SourcePane.Visibility = showSource ? Visibility.Visible : Visibility.Collapsed;
        PreviewSplitter.Visibility = showSource ? Visibility.Visible : Visibility.Collapsed;
        ColPreviewSplitter.Width = showSource ? new GridLength(5) : new GridLength(0);
        ColSource.Width = showSource ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PreviewEmptyText.Visibility = _target == null && !showSource ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCompareToggleClick(object sender, RoutedEventArgs e)
    {
        UpdatePreviewLayout();
        if (SourcePane.Visibility == Visibility.Visible)
        {
            _sourcePreview.MarkDirty();
            if (_preview.HasScene && _sourcePreview.HasScene) _sourcePreview.SyncCameraOrientationFrom(_preview);
        }
    }

    private void OnSyncToggleClick(object sender, RoutedEventArgs e)
    {
        bool wasPlaying = _preview.IsAnimationPlaying || _sourcePreview.IsAnimationPlaying;
        bool syncNow = SyncToggle.IsChecked == true;
        if (!syncNow)
        {
            _syncTake = null;
            RebuildTargetAnimations();
        }
        RefreshPreview();
        // Keep both visors in the same playback state after the toggle: both playing or both paused.
        if (wasPlaying)
        {
            if (_preview.AnimationIndex >= 0) _preview.PlayAnimation();
            if (_sourcePreview.AnimationIndex >= 0) _sourcePreview.PlayAnimation();
            if (_pendingPreview) _pendingPreviewPlay = _pendingPreviewIndex >= 0;
            if (_pendingSourcePreview) _pendingSourcePlay = _pendingSourceIndex >= 0;
            if (syncNow) AlignSyncedTime();
        }
        else
        {
            _preview.PauseAnimation();
            _sourcePreview.PauseAnimation();
            if (_pendingPreview) _pendingPreviewPlay = false;
            if (_pendingSourcePreview) _pendingSourcePlay = false;
        }
        UpdatePreviewInfo();
        UpdatePlayButton();
        UpdateTimeline();
    }

    private void UpdatePreviewInfo()
    {
        if (_target == null)
        {
            PreviewInfo.Text = "";
            return;
        }
        if (_draft != null)
            PreviewInfo.Text = $"{Loc.T("yoink.test.tag")}: {_draft.Name} · {_draft.Animation.Duration:0.0}s";
        else if (SyncActive && _syncTake != null)
            PreviewInfo.Text = $"{_syncTake.Name} · {_syncTake.Animation.Duration:0.0}s";
        else if (TargetAnimList.SelectedItem is TargetAnimItem item)
            PreviewInfo.Text = $"{item.Name} · {item.Duration:0.0}s";
        else
            PreviewInfo.Text = Loc.T("yoink.preview.noAnim");

        var (infoEntry, sourceIndex) = SyncActive ? SyncSourceSelection() : CompareSourceSelection();
        if (infoEntry != null && sourceIndex >= 0 && sourceIndex < infoEntry.Scene.Animations.Count)
        {
            var anim = infoEntry.Scene.Animations[sourceIndex];
            SourcePreviewInfo.Text = $"{anim.Name} · {anim.Duration:0.0}s";
        }
        else
        {
            SourcePreviewInfo.Text = Loc.T("yoink.preview.sourceNoAnim");
        }
        UpdateTestButton();
    }

    private void UpdatePlayButton()
    {
        bool playing = _preview.IsAnimationPlaying || _sourcePreview.IsAnimationPlaying;
        PlayPauseText.Text = Loc.T(playing ? "yoink.preview.pause" : "yoink.preview.play");
        PlayPauseButton.IsEnabled = _preview.AnimationIndex >= 0 || _sourcePreview.AnimationIndex >= 0;
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        bool targetHasAnim = _preview.AnimationIndex >= 0;
        bool sourceHasAnim = _sourcePreview.AnimationIndex >= 0;
        if (!targetHasAnim && !sourceHasAnim) return;
        bool playing = _preview.IsAnimationPlaying || _sourcePreview.IsAnimationPlaying;
        if (playing)
        {
            _preview.PauseAnimation();
            _sourcePreview.PauseAnimation();
            if (targetHasAnim && sourceHasAnim) AlignSyncedTime();
        }
        else if (SyncActive && targetHasAnim && sourceHasAnim)
        {
            _sourcePreview.PlayAnimation();
            _preview.PlayAnimation();
            AlignSyncedTime();
        }
        else
        {
            if (targetHasAnim) _preview.PlayAnimation();
            if (sourceHasAnim) _sourcePreview.PlayAnimation();
        }
        UpdatePlayButton();
        UpdateTimeline();
    }

    private void OnFitClick(object sender, RoutedEventArgs e)
    {
        if (_preview.HasScene) _preview.FitView();
        if (_sourcePreview.HasScene) _sourcePreview.FitView();
    }

    // ------------------------------------------------------------------ Animation settings panel

    private static double ParseField(TextBox box, double fallback)
    {
        string text = box.Text.Trim().Replace(',', '.');
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
            return value;
        return fallback;
    }

    private void LoadAdjustPanel(AddedTake? take)
    {
        _loadingAdjust = true;
        try
        {
            SpeedBox.Text = (take?.Speed ?? 1).ToString("0.##", CultureInfo.InvariantCulture);
            TrimStartBox.Text = (take?.TrimStart ?? 0).ToString("0.##", CultureInfo.InvariantCulture);
            TrimEndBox.Text = (take?.TrimEnd ?? 0).ToString("0.##", CultureInfo.InvariantCulture);
            LoopCheck.IsChecked = take?.Loop ?? false;
            RepsBox.Text = (take?.Repetitions ?? 1).ToString(CultureInfo.InvariantCulture);
            OffsetBox.Text = (take?.TimeOffset ?? 0).ToString("0.##", CultureInfo.InvariantCulture);
            var root = take?.RootOffset ?? Vector3.Zero;
            RootXBox.Text = root.X.ToString("0.##", CultureInfo.InvariantCulture);
            RootYBox.Text = root.Y.ToString("0.##", CultureInfo.InvariantCulture);
            RootZBox.Text = root.Z.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _loadingAdjust = false;
        }
    }

    private void ReadPanelIntoTake(AddedTake take)
    {
        take.Speed = Math.Clamp(ParseField(SpeedBox, 1), 0.25, 2);
        take.TrimStart = Math.Max(0, ParseField(TrimStartBox, 0));
        take.TrimEnd = Math.Max(0, ParseField(TrimEndBox, 0));
        take.Loop = LoopCheck.IsChecked == true;
        take.Repetitions = Math.Clamp((int)Math.Round(ParseField(RepsBox, 1)), 1, 100);
        take.TimeOffset = ParseField(OffsetBox, 0);
        take.RootOffset = new Vector3((float)ParseField(RootXBox, 0), (float)ParseField(RootYBox, 0), (float)ParseField(RootZBox, 0));
    }

    private void OnAdjustLostFocus(object sender, RoutedEventArgs e) => OnAdjustChanged();

    private void OnAdjustKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnAdjustChanged();
        e.Handled = true;
    }

    private void OnAdjustCheckClick(object sender, RoutedEventArgs e) => OnAdjustChanged();

    private void OnAdjustChanged()
    {
        if (_loadingAdjust || _panelTake == null) return;
        var take = _panelTake;
        ReadPanelIntoTake(take);
        var adjustEntry = take.Source;
        if (adjustEntry == null) return;
        if (take.SourceIndex >= 0 && take.SourceIndex < adjustEntry.Scene.Animations.Count)
        {
            var src = adjustEntry.Scene.Animations[take.SourceIndex];
            if (src.Playable)
            {
                var generated = RetargetTake(take, src);
                if (generated != null) take.Animation = generated;
            }
        }
        if (ReferenceEquals(take, _draft))
        {
            RebuildTargetAnimations();
            RefreshPreview();
            return;
        }
        int addedIndex = _addedTakes.IndexOf(take);
        if (addedIndex < 0) return;
        take.NeedsExport = true;
        RebuildTargetAnimations();
        RefreshTargetAnimList(_originalAnims.Count + addedIndex);
        StatusText.Text = Loc.F("yoink.added", take.Name);
    }

    // ------------------------------------------------------------------ Rename added animation

    private void OnRenameAddedClick(object sender, RoutedEventArgs e) => RenameSelectedAdded();

    private void OnTargetAnimDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TargetAnimList.SelectedItem is TargetAnimItem { Added: true }) RenameSelectedAdded();
    }

    private void RenameSelectedAdded()
    {
        if (TargetAnimList.SelectedItem is not TargetAnimItem { Added: true } item || _target == null)
        {
            StatusText.Text = Loc.T("yoink.targetAnims.renameOnly");
            return;
        }
        int addedIndex = item.Index - _originalAnims.Count;
        if (addedIndex < 0 || addedIndex >= _addedTakes.Count) return;
        var take = _addedTakes[addedIndex];
        string? entered = RenameDialog.Show(this, Loc.T("yoink.rename.title"), Loc.T("yoink.rename.label"), take.Name,
            Loc.T("yoink.rename.ok"), Loc.T("yoink.rename.cancel"));
        if (entered == null) return;
        string name = entered.Trim();
        if (name.Length == 0) return;
        string unique = UniqueAnimName(name, take);
        take.Name = unique;
        take.Animation.Name = unique;
        take.NeedsExport = true;
        RebuildTargetAnimations();
        RefreshTargetAnimList(item.Index);
        StatusText.Text = Loc.F("yoink.targetAnims.renamed", unique);
    }

    internal sealed class RenameDialog : Window
    {
        private readonly TextBox _box;
        public string? Result { get; private set; }

        private RenameDialog(Window owner, string title, string label, string initial, string ok, string cancel)
        {
            Owner = owner;
            Title = title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            var panel = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16) };
            panel.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            panel.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            var stack = new StackPanel();
            var labelBlock = new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 5) };
            labelBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            stack.Children.Add(labelBlock);
            _box = new TextBox { Text = initial, FontSize = 13, Height = 28, Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
            _box.SetResourceReference(TextBox.BackgroundProperty, "PanelAltBrush");
            _box.SetResourceReference(TextBox.ForegroundProperty, "TextBrush");
            _box.SetResourceReference(TextBox.BorderBrushProperty, "BorderBrush");
            _box.SetResourceReference(TextBox.CaretBrushProperty, "TextBrush");
            stack.Children.Add(_box);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var okButton = new Button { Content = ok, MinWidth = 84, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
            okButton.Click += (_, _) => { Result = _box.Text; DialogResult = true; };
            var cancelButton = new Button { Content = cancel, MinWidth = 84, Padding = new Thickness(10, 5, 10, 5), IsCancel = true };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);
            stack.Children.Add(buttons);
            panel.Child = stack;
            Content = panel;
            Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
        }

        public static string? Show(Window owner, string title, string label, string initial, string ok, string cancel)
        {
            var dialog = new RenameDialog(owner, title, label, initial, ok, cancel);
            return dialog.ShowDialog() == true ? dialog.Result : null;
        }
    }

    // ------------------------------------------------------------------ Fixed pose and blend

    private void RefreshBlendCombos()
    {
        var items = new List<BlendItem>();
        int index = 0;
        foreach (var anim in _originalAnims)
        {
            if (anim.Playable) items.Add(new BlendItem { Index = index, Name = anim.Name });
            index++;
        }
        foreach (var take in _addedTakes)
        {
            if (take.Animation.Playable) items.Add(new BlendItem { Index = index, Name = take.Name });
            index++;
        }
        int prevA = (BlendACombo.SelectedItem as BlendItem)?.Index ?? -1;
        int prevB = (BlendBCombo.SelectedItem as BlendItem)?.Index ?? -1;
        BlendACombo.ItemsSource = items;
        BlendBCombo.ItemsSource = items;
        BlendACombo.SelectedItem = items.FirstOrDefault(i => i.Index == prevA) ?? items.FirstOrDefault();
        BlendBCombo.SelectedItem = items.FirstOrDefault(i => i.Index == prevB) ?? (items.Count > 1 ? items[1] : items.FirstOrDefault());
    }

    private void OnPoseClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.export.needTarget");
            return;
        }
        if (!_preview.HasScene || _preview.AnimationIndex < 0 || _preview.AnimationIndex >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.pose.needAnim");
            return;
        }
        RebuildTargetAnimations();
        string name = UniqueAnimName(Loc.T("yoink.pose.name"), null);
        var pose = AnimationComposer.BuildPose(_target.Animations[_preview.AnimationIndex], _preview.AnimationTime, name);
        if (pose == null)
        {
            StatusText.Text = Loc.T("yoink.pose.needAnim");
            return;
        }
        PushUndo();
        ClearDraft();
        _addedTakes.Add(new AddedTake { SourceIndex = -1, Name = name, Animation = pose });
        RebuildTargetAnimations();
        if (_abMode != 0) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1);
        StatusText.Text = Loc.F("yoink.added", name);
    }

    private void OnBlendClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.export.needTarget");
            return;
        }
        int total = _originalAnims.Count + _addedTakes.Count;
        if (BlendACombo.SelectedItem is not BlendItem a || BlendBCombo.SelectedItem is not BlendItem b
            || a.Index < 0 || a.Index >= total || b.Index < 0 || b.Index >= total)
        {
            StatusText.Text = Loc.T("yoink.blend.need");
            return;
        }
        RebuildTargetAnimations();
        if (a.Index >= _target.Animations.Count || b.Index >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.blend.need");
            return;
        }
        double factor = ParseField(BlendFactorBox, 0.5);
        string name = UniqueAnimName(Loc.T("yoink.blend.name"), null);
        var blended = AnimationComposer.Blend(_target, _target.Animations[a.Index], _target.Animations[b.Index], factor, name);
        if (blended == null)
        {
            StatusText.Text = Loc.T("yoink.blend.need");
            return;
        }
        PushUndo();
        ClearDraft();
        _addedTakes.Add(new AddedTake { SourceIndex = -1, Name = name, Animation = blended });
        RebuildTargetAnimations();
        if (_abMode != 0) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1);
        StatusText.Text = Loc.F("yoink.added", name);
    }

    private void OnCompareAnimationsClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.export.needTarget");
            return;
        }
        int total = _originalAnims.Count + _addedTakes.Count;
        if (BlendACombo.SelectedItem is not BlendItem a || BlendBCombo.SelectedItem is not BlendItem b
            || a.Index < 0 || a.Index >= total || b.Index < 0 || b.Index >= total)
        {
            StatusText.Text = Loc.T("yoink.compare.need");
            return;
        }
        RebuildTargetAnimations();
        if (a.Index >= _target.Animations.Count || b.Index >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.compare.need");
            return;
        }
        var cmp = AnimationComparer.Compare(_target.Animations[a.Index], _target.Animations[b.Index]);
        StatusText.Text = Loc.F("yoink.compare.result", cmp.NodesCompared, cmp.MeanRotationDeg, cmp.MaxRotationDeg, cmp.MeanPosition, cmp.MaxPosition);
    }

    /// <summary>Checks whether the selected target animation loops: compares its first and last frame.</summary>
    private void OnLoopCheckClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || TargetAnimList.SelectedItem is not TargetAnimItem item)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        RebuildTargetAnimations();
        if (item.Index < 0 || item.Index >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        var check = LoopCloser.Check(_target.Animations[item.Index]);
        if (check == null)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        string verdict = Loc.T(check.Closes ? "yoink.loop.ok" : "yoink.loop.bad");
        StatusText.Text = Loc.F("yoink.loop.result", check.NodesChecked, check.MeanRotationDeg, check.MaxRotationDeg, check.MeanPosition, check.MaxPosition, verdict);
    }

    /// <summary>Adds a copy of the selected target animation with its last frame equal to the first one.</summary>
    private void OnCloseLoopClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || TargetAnimList.SelectedItem is not TargetAnimItem item)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        RebuildTargetAnimations();
        if (item.Index < 0 || item.Index >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        string name = UniqueAnimName(Loc.T("yoink.loop.name"), null);
        var closed = LoopCloser.CloseLoop(_target.Animations[item.Index], name);
        if (closed == null)
        {
            StatusText.Text = Loc.T("yoink.loop.need");
            return;
        }
        PushUndo();
        ClearDraft();
        _addedTakes.Add(new AddedTake { SourceIndex = -1, Name = name, Animation = closed });
        RebuildTargetAnimations();
        if (_abMode != 0) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1);
        StatusText.Text = Loc.F("yoink.loop.fixed", name);
    }

    /// <summary>Joins A and B into one added animation with a crossfade between them.</summary>
    private void OnJoinClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.export.needTarget");
            return;
        }
        int total = _originalAnims.Count + _addedTakes.Count;
        if (BlendACombo.SelectedItem is not BlendItem a || BlendBCombo.SelectedItem is not BlendItem b
            || a.Index < 0 || a.Index >= total || b.Index < 0 || b.Index >= total)
        {
            StatusText.Text = Loc.T("yoink.join.need");
            return;
        }
        RebuildTargetAnimations();
        if (a.Index >= _target.Animations.Count || b.Index >= _target.Animations.Count)
        {
            StatusText.Text = Loc.T("yoink.join.need");
            return;
        }
        double blendSeconds = Math.Max(0, ParseField(JoinBlendBox, 0.25));
        string name = UniqueAnimName(Loc.T("yoink.join.name"), null);
        var joined = AnimationComposer.JoinWithCrossfade(_target, _target.Animations[a.Index], _target.Animations[b.Index], blendSeconds, name);
        if (joined == null)
        {
            StatusText.Text = Loc.T("yoink.join.need");
            return;
        }
        PushUndo();
        ClearDraft();
        _addedTakes.Add(new AddedTake { SourceIndex = -1, Name = name, Animation = joined });
        RebuildTargetAnimations();
        if (_abMode != 0) { _abMode = 0; UpdateAbButton(); }
        RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1);
        StatusText.Text = Loc.F("yoink.added", name);
    }

    // ------------------------------------------------------------------ Transform mode (pose editing)

    private void RebuildPoseTools()
    {
        string current = PoseToolValue();
        var items = new List<ModeOption>
        {
            new() { Value = "ik", Label = Loc.T("yoink.transform.mode.ik") },
            new() { Value = "fk", Label = Loc.T("yoink.transform.mode.fk") },
            new() { Value = "move", Label = Loc.T("yoink.transform.mode.move") },
            new() { Value = "scale", Label = Loc.T("yoink.transform.mode.scale") }
        };
        PoseToolCombo.ItemsSource = items;
        PoseToolCombo.SelectedItem = items.FirstOrDefault(i => i.Value == current) ?? items[0];
    }

    /// <summary>Handle tool in Animation Editing: ik, fk, move or scale.</summary>
    private string PoseToolValue() => (PoseToolCombo?.SelectedItem as ModeOption)?.Value ?? "ik";

    private string PoseToolName() => Loc.T(PoseToolValue() switch
    {
        "fk" => "yoink.transform.mode.fk",
        "move" => "yoink.transform.mode.move",
        "scale" => "yoink.transform.mode.scale",
        _ => "yoink.transform.mode.ik"
    });

    private void OnPoseToolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PoseToolCombo?.SelectedItem == null) return;
        if (_poseEditing && _poseSelectedNode >= 0)
            StatusText.Text = Loc.F("yoink.transform.selected", BoneDisplayName(_poseSelectedNode), PoseToolName());
    }

    /// <summary>Target animation that Transform mode can edit now, or -1 when the preview shows something else
    /// (rest pose, test draft or a Sync retarget).</summary>
    private int EditableTargetIndex()
    {
        if (_target == null || _draft != null) return -1;
        int selected = SelectedTargetIndex;
        if (selected < 0 || selected >= _target.Animations.Count || !_target.Animations[selected].Playable) return -1;
        if (_preview.AnimationIndex != selected) return -1;
        return selected;
    }

    private void OnTransformToggleClick(object sender, RoutedEventArgs e)
    {
        if (TransformToggle.IsChecked != true)
        {
            SetPoseEditMode(false, silent: true);
            return;
        }
        if (_itemAdjustMode) SetItemAdjustMode(false, silent: true);
        if (EditableTargetIndex() < 0 || PoseHandleNodes().Count == 0)
        {
            TransformToggle.IsChecked = false;
            StatusText.Text = Loc.T("yoink.transform.need");
            return;
        }
        SetPoseEditMode(true);
    }

    private void SetPoseEditMode(bool enabled, bool silent = false)
    {
        _poseEditing = enabled;
        _poseSession = null;
        _poseSelectedNode = -1;
        _poseUndoTaken = false;
        _preview.PoseEditMode = enabled;
        if (TransformToggle.IsChecked != enabled) TransformToggle.IsChecked = enabled;
        if (enabled)
        {
            _preview.PauseAnimation();
            RefreshPoseHandles();
            UpdatePlayButton();
            if (!silent) StatusText.Text = Loc.T("yoink.transform.on");
        }
        else
        {
            _preview.Renderer?.SetPoseHandles(null);
            _preview.Renderer?.SetPoseHover(-1);
            if (!silent) StatusText.Text = Loc.T("yoink.transform.off");
        }
    }

    /// <summary>Bone handles shown in Transform mode: the mapped humanoid bones of the target, in rig-definition order.</summary>
    private List<int> PoseHandleNodes()
    {
        var nodes = new List<int>();
        if (_target == null) return nodes;
        var seen = new HashSet<int>();
        foreach (var def in HumanoidRigDetector.AllBones)
        {
            if (_targetMap.TryGetValue(def.Id, out int node) && node >= 0 && node < _target.Nodes.Count && seen.Add(node))
                nodes.Add(node);
        }
        return nodes;
    }

    private string BoneDisplayName(int node)
    {
        if (_target != null && node >= 0 && node < _target.Nodes.Count)
        {
            foreach (var def in HumanoidRigDetector.AllBones)
            {
                if (!_targetMap.TryGetValue(def.Id, out int mapped) || mapped != node) continue;
                string localized = Loc.T(def.NameKey);
                if (!string.IsNullOrEmpty(localized) && localized != def.NameKey) return localized;
                break;
            }
            string name = _target.Nodes[node].Name;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        return $"#{node}";
    }

    private void RefreshPoseHandles()
    {
        var renderer = _preview.Renderer;
        if (!_poseEditing || renderer == null)
        {
            renderer?.SetPoseHandles(null);
            return;
        }
        renderer.SetPoseHandles(PoseHandleNodes(), _poseSelectedNode, -1);
    }

    private void OnPoseHover(float x, float y)
    {
        if (_itemAdjustMode) { OnItemAdjustHover(x, y); return; }
        if (!_poseEditing || _preview.Renderer == null) return;
        int node = _preview.Renderer.PickPoseHandle(x, y);
        _preview.Renderer.SetPoseHover(node);
    }

    /// <summary>Transform mode press: grabs the bone handle under the cursor and starts a pose edit session.</summary>
    private bool OnPoseEditStart(float x, float y)
    {
        if (_itemAdjustMode) return ItemAdjustStart(x, y);
        if (!_poseEditing || _target == null || _preview.Renderer == null) return false;
        int index = EditableTargetIndex();
        if (index < 0)
        {
            StatusText.Text = Loc.T("yoink.transform.need");
            return false;
        }
        int node = _preview.Renderer.PickPoseHandle(x, y);
        if (node < 0) return false;
        _preview.PauseAnimation();
        _poseSelectedNode = node;
        _poseUndoTaken = false;
        double time = Math.Clamp(_preview.AnimationTime, 0, _target.Animations[index].Duration);
        _poseSession = new PoseEditSession(_target, _target.Animations[index], time, _targetMap, node);
        _preview.Renderer.SetPoseHandles(PoseHandleNodes(), node, node);
        StatusText.Text = Loc.F("yoink.transform.selected", BoneDisplayName(node), PoseToolName());
        UpdatePlayButton();
        UpdateTimeline();
        return true;
    }

    /// <summary>Transform mode drag: IK bends the chain to the mouse, FK rotates the grabbed bone,
    /// Move translates it and Scale resizes it.</summary>
    private void OnPoseEditDrag(float x, float y, float totalDx, float totalDy)
    {
        if (_itemAdjustMode) { ItemAdjustDrag(x, y, totalDx, totalDy); return; }
        if (!_poseEditing || _poseSession == null || _target == null || _preview.Renderer == null) return;
        int index = _preview.AnimationIndex;
        if (index < 0 || index >= _target.Animations.Count) return;
        if (!_poseUndoTaken)
        {
            _poseUndoTaken = true;
            PushPoseEditUndo(index);
        }
        var camera = _preview.Renderer.Camera;
        string tool = PoseToolValue();
        Vector3 planePoint = tool is "fk" or "scale" ? _poseSession.TipWorldPosition : _poseSession.NodeWorldPosition;
        if (!_preview.Renderer.TryRayPlane(x, y, planePoint, camera.Forward, out var target)) return;
        switch (tool)
        {
            case "fk": _poseSession.ApplyFk(target); break;
            case "move": _poseSession.ApplyMove(target); break;
            case "scale": _poseSession.ApplyScale(target); break;
            default: _poseSession.ApplyIk(target); break;
        }
        _preview.RefreshAnimations(index, false);
        _preview.SetAnimationTime(Math.Min(_poseSession.ReferenceTime, _preview.AnimationDuration));
        _preview.Renderer.SetPoseHandles(PoseHandleNodes(), _poseSelectedNode, _poseSelectedNode);
        UpdatePlayButton();
        UpdateTimeline();
    }

    private void OnPoseEditEnd()
    {
        if (_itemAdjustMode) { ItemAdjustEnd(); return; }
        if (_poseSession == null) return;
        bool edited = _poseUndoTaken;
        _poseSession = null;
        _poseUndoTaken = false;
        _preview.Renderer?.SetPoseHandles(PoseHandleNodes(), _poseSelectedNode, -1);
        if (edited && _poseSelectedNode >= 0)
            StatusText.Text = Loc.F("yoink.transform.selected", BoneDisplayName(_poseSelectedNode), PoseToolName());
    }

    /// <summary>Pushes an undo snapshot with a deep copy of the animation that Transform mode is about to edit.</summary>
    private void PushPoseEditUndo(int index)
    {
        if (_target == null || index < 0 || index >= _target.Animations.Count) return;
        var state = CaptureUndoState();
        if (index < _originalAnims.Count)
        {
            state.OriginalClones.Add((index, AnimationCloner.Clone(_target.Animations[index])));
        }
        else
        {
            int addedIndex = index - _originalAnims.Count;
            if (addedIndex >= 0 && addedIndex < _addedTakes.Count && addedIndex < state.Takes.Count)
            {
                _addedTakes[addedIndex].NeedsExport = true;
                var copy = CloneTake(_addedTakes[addedIndex]);
                copy.Animation = AnimationCloner.Clone(_addedTakes[addedIndex].Animation);
                state.Takes[addedIndex] = copy;
            }
        }
        PushUndoState(state);
    }

    // ------------------------------------------------------------------ Animation Editor

    /// <summary>Opens the Animation Editor for the selected target animation. Edits are applied on close with undo.</summary>
    private void OnOpenAnimationEditorClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedTargetIndex < 0 || SelectedTargetIndex >= _target.Animations.Count ||
            !_target.Animations[SelectedTargetIndex].Playable)
        {
            StatusText.Text = Loc.T("yoink.editor.needAnim");
            return;
        }
        if (_exporting) return;
        int index = SelectedTargetIndex;
        var session = new AnimationEditSession(_target, _target.Animations[index]);
        var window = new AnimationEditorWindow(session, _target, _backend, _appSettings) { Owner = this };
        window.ShowDialog();
        if (!session.HasChanges) return;
        var edited = session.Animation;
        PushPoseEditUndo(index);
        if (index < _originalAnims.Count)
        {
            _originalAnims[index] = edited;
        }
        else
        {
            int addedIndex = index - _originalAnims.Count;
            if (addedIndex < 0 || addedIndex >= _addedTakes.Count) return;
            _addedTakes[addedIndex].Animation = edited;
            _addedTakes[addedIndex].NeedsExport = true;
        }
        var newTakes = new List<AnimationData>();
        for (int ci = 0; ci < session.Clips.Count; ci++)
            if (ci != session.ActiveClipIndex) newTakes.Add(session.Clips[ci]);
        newTakes.AddRange(session.GeneratedClips);
        foreach (var extra in newTakes)
        {
            string extraName = UniqueAnimName(extra.Name, null);
            extra.Name = extraName;
            _addedTakes.Add(new AddedTake { Name = extraName, Animation = extra, Loop = extra.Loop, NeedsExport = true });
        }
        RebuildTargetAnimations();
        RefreshTargetAnimList(index, edited.Name);
        StatusText.Text = Loc.F("yoink.editor.applied", edited.Name);
    }

    // ------------------------------------------------------------------ Timeline

    private double TimelineDuration()
    {
        if (_preview.AnimationIndex >= 0) return _preview.AnimationDuration;
        if (_sourcePreview.AnimationIndex >= 0) return _sourcePreview.AnimationDuration;
        return 0;
    }

    private double CurrentTimelineTime() =>
        _preview.AnimationIndex >= 0 ? _preview.AnimationTime : _sourcePreview.AnimationTime;

    private void UpdateTimeline()
    {
        if (TimelineSlider == null || TimelineText == null) return;
        double duration = TimelineDuration();
        bool has = duration > 0.0001;
        RestButton.IsEnabled = _preview.HasScene;
        TimelineSlider.IsEnabled = has;
        double time = has ? Math.Clamp(CurrentTimelineTime(), 0, duration) : 0;
        _updatingTimeline = true;
        try
        {
            TimelineSlider.Maximum = has ? duration : 1;
            TimelineSlider.Value = time;
            TimelineText.Text = Loc.F("yoink.timeline.time", time, duration);
        }
        finally
        {
            _updatingTimeline = false;
        }
    }

    private void OnTimelineValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingTimeline) return;
        double t = TimelineSlider.Value;
        _preview.PauseAnimation();
        _sourcePreview.PauseAnimation();
        if (_preview.AnimationIndex >= 0)
            _preview.SetAnimationTime(Math.Min(t, _preview.AnimationDuration));
        if (_sourcePreview.AnimationIndex >= 0)
        {
            double sourceDuration = _sourcePreview.AnimationDuration;
            double sourceTime = sourceDuration > 0 ? t % sourceDuration : t;
            _sourcePreview.SetAnimationTime(Math.Min(sourceTime, sourceDuration));
        }
        UpdatePlayButton();
        UpdateTimeline();
    }

    private void OnRestClick(object sender, RoutedEventArgs e)
    {
        if (!_preview.HasScene) return;
        _preview.PauseAnimation();
        _preview.SelectAnimation(-1);
        UpdatePlayButton();
        UpdateTimeline();
    }

    // ------------------------------------------------------------------ Status and export

    private void UpdateInfo()
    {
        LoadTargetText.Text = Loc.T(_target == null ? "yoink.loadTarget" : "yoink.changeTarget");
        LoadSourceText.Text = Loc.T("yoink.source.add");

        if (_target == null)
        {
            TargetInfo.Text = Loc.T("yoink.target.empty");
        }
        else
        {
            string text = Loc.F("yoink.target.loaded", _target.FileName, _targetMap.Count);
            if (_targetMap.Count == 0) text += "\n" + Loc.T("yoink.target.noBones");
            TargetInfo.Text = text;
        }

        if (_sources.Count == 0)
        {
            SourceInfo.Text = Loc.T("yoink.source.empty");
        }
        else
        {
            int playable = _sources.Sum(s => s.Scene.Animations.Count(a => a.Playable));
            string text = _sources.Count == 1
                ? Loc.F("yoink.source.loaded", _sources[0].Scene.FileName, playable)
                : Loc.F("yoink.source.loadedMulti", _sources.Count, playable);
            if (playable == 0) text += "\n" + Loc.T("yoink.source.noAnims");
            SourceInfo.Text = text;
        }
    }

    private void UpdateStatus()
    {
        if (_target == null || _sources.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.status.ready");
            return;
        }
        if (!_sources.Any(s => s.Scene.Animations.Any(a => a.Playable)))
        {
            StatusText.Text = Loc.T("yoink.source.noAnims");
            return;
        }
        string status = Loc.F("yoink.mapping.count", MappedPairCount(), HumanoidRigDetector.AllBones.Length);
        int shapeCount = _shapeAssignedTarget + _sources.Sum(s => s.ShapeAssigned);
        if (shapeCount > 0) status += " · " + Loc.F("yoink.mapping.shape", shapeCount);
        StatusText.Text = status;
    }

    private async Task ExportAsync()
    {
        if (_exporting) return;
        var window = _exportWindow;
        if (_target == null)
        {
            ReportExportStatus(Loc.T("yoink.export.needTarget"));
            return;
        }

        // Export mode: all (originals + added), only added, or only the selected target animation.
        string mode = window?.ExportMode ?? _appSettings.YoinkExportMode;
        if (mode.Length == 0) mode = "all";
        var anims = new List<AnimationData>();
        var exportedTakes = new List<AddedTake>();
        if (mode == "added")
        {
            foreach (var take in _addedTakes)
                if (take.Animation.Playable) { anims.Add(take.Animation); exportedTakes.Add(take); }
            if (anims.Count == 0)
            {
                ReportExportStatus(Loc.T("yoink.export.noAdded"));
                return;
            }
        }
        else if (mode == "selected")
        {
            int selected = SelectedTargetIndex;
            if (selected < 0 || selected >= _target.Animations.Count || !_target.Animations[selected].Playable)
            {
                ReportExportStatus(Loc.T("yoink.export.noneSelected"));
                return;
            }
            anims.Add(_target.Animations[selected]);
            int selectedAdded = SelectedAddedIndex();
            if (selectedAdded >= 0) exportedTakes.Add(_addedTakes[selectedAdded]);
        }
        else
        {
            foreach (var anim in _originalAnims) if (anim.Playable) anims.Add(anim);
            foreach (var take in _addedTakes)
                if (take.Animation.Playable) { anims.Add(take.Animation); exportedTakes.Add(take); }
            if (anims.Count == 0)
            {
                ReportExportStatus(Loc.T("yoink.export.noAnim"));
                return;
            }
        }

        var format = ParseExportFormat(window?.ExportFormat ?? _appSettings.YoinkExportFormat);
        bool isVrm = format == ModelExportFormat.Vrm;
        bool hasHumanoid = _targetMap.Any(kv => kv.Value >= 0 && kv.Value < _target.Nodes.Count);
        if (isVrm && !hasHumanoid)
        {
            ReportExportStatus(Loc.T("yoink.export.needVrm"));
            return;
        }

        int startFrame = Math.Max(0, window?.StartFrame ?? _exportStartFrame);
        int endFrame = Math.Max(0, window?.EndFrame ?? _exportEndFrame);
        double fps = ParseExportFps(window?.ExportFps ?? _appSettings.YoinkExportFps);
        string ext = SceneExporter.Extension(format);
        string baseName = Path.GetFileNameWithoutExtension(_target.FileName);
        bool batch = window?.Batch ?? _appSettings.YoinkExportBatch;
        string initialDir = DefaultExportDirectory();
        Window owner = (Window?)window ?? this;
        var exportOptions = BuildExportOptions();
        if (window != null) exportOptions.RealTangents = window.RealTangents;

        string? outPath = null;
        string? outFolder = null;
        if (window?.NoPrompt ?? _appSettings.YoinkExportNoPrompt)
        {
            if (batch) outFolder = initialDir;
            else outPath = Path.Combine(initialDir, baseName + "_retarget" + ext);
        }
        else if (batch)
        {
            var folderDlg = new OpenFolderDialog
            {
                Title = Loc.T("yoink.export.folderTitle"),
                Multiselect = false,
                InitialDirectory = initialDir
            };
            if (folderDlg.ShowDialog(owner) != true) return;
            outFolder = folderDlg.FolderName;
        }
        else
        {
            var dlg = new SaveFileDialog
            {
                Title = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.dialogTitle.glb",
                    ModelExportFormat.Vrm => "yoink.export.dialogTitle.vrm",
                    _ => "yoink.export.dialogTitle"
                }),
                Filter = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.filter.glb",
                    ModelExportFormat.Vrm => "yoink.export.filter.vrm",
                    _ => "yoink.export.filter"
                }),
                DefaultExt = ext,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + "_retarget" + ext,
                InitialDirectory = initialDir
            };
            if (dlg.ShowDialog(owner) != true) return;
            outPath = dlg.FileName;
            if (!outPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) outPath += ext;
        }

        _exporting = true;
        window?.SetBusy(true);
        AutoMapButton.IsEnabled = false;
        ReportExportStatus(Loc.T("yoink.export.working"));
        try
        {
            var targetScene = _target;
            var humanoid = hasHumanoid ? new Dictionary<HumanBoneId, int>(_targetMap) : null;
            if (batch)
            {
                string folder = outFolder!;
                string modelName = _target.FileName;
                int count = await Task.Run(() =>
                {
                    var baked = BakeForExport(anims, startFrame, endFrame, fps, exportOptions.RealTangents);
                    return SceneExporter.ExportBatch(targetScene, folder, modelName, baked, format, humanoid, exportOptions).Count;
                });
                ReportExportStatus(Loc.F("yoink.export.doneCount", count, folder));
            }
            else
            {
                string path = outPath!;
                await Task.Run(() =>
                {
                    var baked = BakeForExport(anims, startFrame, endFrame, fps, exportOptions.RealTangents);
                    SceneExporter.Export(targetScene, path, format, baked, humanoid, exportOptions);
                });
                ReportExportStatus(Loc.F("yoink.export.success", path));
            }
            if (_appSettings.YoinkHandItemsSeparateFiles && _handItems.Count > 0)
            {
                string exportDir = batch ? (outFolder ?? "") : Path.GetDirectoryName(outPath ?? "") ?? "";
                if (exportDir.Length > 0)
                {
                    var itemsToExport = new List<(ModelScene Model, string Name)>();
                    foreach (var info in _handItems)
                        if (_itemModels.TryGetValue(info, out var itemModel) && itemModel != null) itemsToExport.Add((itemModel, info.Name));
                    if (itemsToExport.Count > 0)
                    {
                        string dir = exportDir;
                        string modelBase = Path.GetFileNameWithoutExtension(_target.FileName);
                        var itemFormat = format == ModelExportFormat.Vrm ? ModelExportFormat.Fbx : format;
                        string itemExt = SceneExporter.Extension(itemFormat);
                        int written = await Task.Run(() =>
                        {
                            int count = 0;
                            Directory.CreateDirectory(dir);
                            foreach (var (itemModel, itemName) in itemsToExport)
                            {
                                string safe = string.Concat(itemName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                                if (safe.Length == 0) safe = "Item";
                                string itemPath = Path.Combine(dir, $"{modelBase}_{safe}{itemExt}");
                                SceneExporter.Export(itemModel, itemPath, itemFormat, new List<AnimationData>(), null, exportOptions);
                                count++;
                            }
                            return count;
                        });
                        if (written > 0)
                            ReportExportStatus(StatusText.Text + "\n" + Loc.F("yoink.item.separateExported", written));
                    }
                }
            }
            if (startFrame == 0 && endFrame == 0 && exportedTakes.Count > 0)
            {
                foreach (var take in exportedTakes) take.NeedsExport = false;
                int keepIndex = SelectedTargetIndex;
                string? keepName = (TargetAnimList.SelectedItem as TargetAnimItem)?.Name;
                RefreshTargetAnimList(keepIndex, keepName);
            }
            RememberExportDirectory(batch ? outFolder : Path.GetDirectoryName(outPath ?? ""));
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not export model", ex);
            ReportExportStatus(Loc.F("yoink.export.failed", ex.Message));
        }
        finally
        {
            _exporting = false;
            window?.SetBusy(false);
            AutoMapButton.IsEnabled = true;
        }
    }

    /// <summary>Exports only the selected added take with the current format, FPS and range.</summary>
    private async Task ExportSelectedAddedAsync()
    {
        if (_exporting) return;
        var window = _exportWindow;
        int index = SelectedAddedIndex();
        if (_target == null || index < 0)
        {
            ReportExportStatus(Loc.T("yoink.export.selectedAddedNone"));
            return;
        }
        var take = _addedTakes[index];
        if (take.Animation == null || !take.Animation.Playable)
        {
            ReportExportStatus(Loc.T("yoink.export.noAnim"));
            return;
        }
        var format = ParseExportFormat(window?.ExportFormat ?? _appSettings.YoinkExportFormat);
        bool hasHumanoid = _targetMap.Any(kv => kv.Value >= 0 && kv.Value < _target.Nodes.Count);
        if (format == ModelExportFormat.Vrm && !hasHumanoid)
        {
            ReportExportStatus(Loc.T("yoink.export.needVrm"));
            return;
        }
        int startFrame = Math.Max(0, window?.StartFrame ?? _exportStartFrame);
        int endFrame = Math.Max(0, window?.EndFrame ?? _exportEndFrame);
        double fps = ParseExportFps(window?.ExportFps ?? _appSettings.YoinkExportFps);
        string ext = SceneExporter.Extension(format);
        Window owner = (Window?)window ?? this;
        string outPath;
        if (window?.NoPrompt ?? _appSettings.YoinkExportNoPrompt)
        {
            outPath = Path.Combine(DefaultExportDirectory(), SceneExporter.BatchFileName(_target.FileName, take.Name, format));
        }
        else
        {
            var dlg = new SaveFileDialog
            {
                Title = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.dialogTitle.glb",
                    ModelExportFormat.Vrm => "yoink.export.dialogTitle.vrm",
                    _ => "yoink.export.dialogTitle"
                }),
                Filter = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.filter.glb",
                    ModelExportFormat.Vrm => "yoink.export.filter.vrm",
                    _ => "yoink.export.filter"
                }),
                DefaultExt = ext,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = SceneExporter.BatchFileName(_target.FileName, take.Name, format),
                InitialDirectory = DefaultExportDirectory()
            };
            if (dlg.ShowDialog(owner) != true) return;
            outPath = dlg.FileName;
            if (!outPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) outPath += ext;
        }

        _exporting = true;
        window?.SetBusy(true);
        AutoMapButton.IsEnabled = false;
        ReportExportStatus(Loc.T("yoink.export.working"));
        try
        {
            var targetScene = _target;
            var humanoid = hasHumanoid ? new Dictionary<HumanBoneId, int>(_targetMap) : null;
            var anims = new List<AnimationData> { take.Animation };
            string path = outPath;
            var exportOptions = BuildExportOptions();
            if (window != null) exportOptions.RealTangents = window.RealTangents;
            await Task.Run(() =>
            {
                var baked = BakeForExport(anims, startFrame, endFrame, fps, exportOptions.RealTangents);
                SceneExporter.Export(targetScene, path, format, baked, humanoid, exportOptions);
            });
            if (startFrame == 0 && endFrame == 0)
            {
                take.NeedsExport = false;
                RefreshTargetAnimList(_originalAnims.Count + index, take.Name);
            }
            RememberExportDirectory(Path.GetDirectoryName(path));
            ReportExportStatus(Loc.F("yoink.export.success", path));
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not export model", ex);
            ReportExportStatus(Loc.F("yoink.export.failed", ex.Message));
        }
        finally
        {
            _exporting = false;
            window?.SetBusy(false);
            AutoMapButton.IsEnabled = true;
            UpdateTargetButtons();
        }
    }

    /// <summary>Exports all added animations with the current export settings, then closes the window.</summary>
    private async Task ExportAddedAndCloseAsync()
    {
        if (_target == null)
        {
            _skipClosePrompt = true;
            Close();
            return;
        }
        var takes = _addedTakes.Where(t => t.Animation != null && t.Animation.Playable).ToList();
        if (takes.Count == 0)
        {
            _skipClosePrompt = true;
            Close();
            return;
        }
        var format = ParseExportFormat(_appSettings.YoinkExportFormat);
        bool hasHumanoid = _targetMap.Any(kv => kv.Value >= 0 && kv.Value < _target.Nodes.Count);
        if (format == ModelExportFormat.Vrm && !hasHumanoid)
        {
            ReportExportStatus(Loc.T("yoink.export.needVrm"));
            return;
        }
        int startFrame = Math.Max(0, _exportStartFrame);
        int endFrame = Math.Max(0, _exportEndFrame);
        double fps = ParseExportFps(_appSettings.YoinkExportFps);
        string ext = SceneExporter.Extension(format);
        string baseName = Path.GetFileNameWithoutExtension(_target.FileName);
        bool batch = _appSettings.YoinkExportBatch;
        string initialDir = DefaultExportDirectory();
        Window owner = this;
        var exportOptions = BuildExportOptions();

        string? outPath = null;
        string? outFolder = null;
        if (_appSettings.YoinkExportNoPrompt)
        {
            if (batch) outFolder = initialDir;
            else outPath = Path.Combine(initialDir, baseName + "_retarget" + ext);
        }
        else if (batch)
        {
            var folderDlg = new OpenFolderDialog
            {
                Title = Loc.T("yoink.export.folderTitle"),
                Multiselect = false,
                InitialDirectory = initialDir
            };
            if (folderDlg.ShowDialog(owner) != true) return;
            outFolder = folderDlg.FolderName;
        }
        else
        {
            var dlg = new SaveFileDialog
            {
                Title = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.dialogTitle.glb",
                    ModelExportFormat.Vrm => "yoink.export.dialogTitle.vrm",
                    _ => "yoink.export.dialogTitle"
                }),
                Filter = Loc.T(format switch
                {
                    ModelExportFormat.Glb => "yoink.export.filter.glb",
                    ModelExportFormat.Vrm => "yoink.export.filter.vrm",
                    _ => "yoink.export.filter"
                }),
                DefaultExt = ext,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + "_retarget" + ext,
                InitialDirectory = initialDir
            };
            if (dlg.ShowDialog(owner) != true) return;
            outPath = dlg.FileName;
            if (!outPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) outPath += ext;
        }

        _exporting = true;
        AutoMapButton.IsEnabled = false;
        ReportExportStatus(Loc.T("yoink.export.working"));
        bool success = false;
        try
        {
            var targetScene = _target;
            var humanoid = hasHumanoid ? new Dictionary<HumanBoneId, int>(_targetMap) : null;
            var anims = takes.Select(t => t.Animation).ToList();
            if (batch)
            {
                string folder = outFolder!;
                string modelName = _target.FileName;
                await Task.Run(() =>
                {
                    var baked = BakeForExport(anims, startFrame, endFrame, fps, exportOptions.RealTangents);
                    SceneExporter.ExportBatch(targetScene, folder, modelName, baked, format, humanoid, exportOptions);
                });
            }
            else
            {
                string path = outPath!;
                await Task.Run(() =>
                {
                    var baked = BakeForExport(anims, startFrame, endFrame, fps, exportOptions.RealTangents);
                    SceneExporter.Export(targetScene, path, format, baked, humanoid, exportOptions);
                });
            }
            if (startFrame == 0 && endFrame == 0)
            {
                foreach (var take in takes) take.NeedsExport = false;
            }
            RememberExportDirectory(batch ? outFolder : Path.GetDirectoryName(outPath ?? ""));
            success = true;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not export model", ex);
            ReportExportStatus(Loc.F("yoink.export.failed", ex.Message));
        }
        finally
        {
            _exporting = false;
            AutoMapButton.IsEnabled = true;
            UpdateTargetButtons();
            UpdateTargetCount();
        }
        if (success)
        {
            _skipClosePrompt = true;
            Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_exporting)
        {
            e.Cancel = true;
            return;
        }
        if (!_skipClosePrompt)
        {
            int unexported = _addedTakes.Count(t => t.NeedsExport);
            if (unexported > 0)
            {
                var result = MessageBox.Show(this, Loc.F("yoink.close.unsaved", unexported), Loc.T("yoink.close.title"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (result == MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    _ = ExportAddedAndCloseAsync();
                    return;
                }
                if (result != MessageBoxResult.No)
                {
                    e.Cancel = true;
                    return;
                }
            }
        }
        SaveWindowPlacement();
        base.OnClosing(e);
    }

    private void SaveWindowPlacement()
    {
        if (WindowPlacement.TryCapture(this, out double left, out double top, out double width, out double height, out bool maximized))
        {
            _appSettings.YoinkWindowLeft = left;
            _appSettings.YoinkWindowTop = top;
            _appSettings.YoinkWindowWidth = width;
            _appSettings.YoinkWindowHeight = height;
            _appSettings.YoinkWindowMaximized = maximized;
        }
        if (ColLeft.ActualWidth > 0) _appSettings.YoinkLeftPaneWidth = ColLeft.ActualWidth;
        _appSettings.Save();
    }

    private static double ParseExportFps(string value)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) && double.IsFinite(fps) && fps > 0)
            return fps;
        return 30;
    }

    private static ModelExportFormat ParseExportFormat(string value) => value switch
    {
        "glb" => ModelExportFormat.Glb,
        "vrm" => ModelExportFormat.Vrm,
        _ => ModelExportFormat.Fbx
    };

    /// <summary>Bakes the animations to the export frame range and fps before writing them. With real tangents the
    /// curves are kept (and trimmed to the frame range without resampling) so SceneExporter writes them as tangents
    /// or CUBICSPLINE/STEP. Without real tangents every take is resampled to linear keys at the chosen fps.</summary>
    private static List<AnimationData> BakeForExport(IReadOnlyList<AnimationData> anims, int startFrame, int endFrame, double fps, bool realTangents)
    {
        var result = new List<AnimationData>();
        foreach (var anim in anims)
        {
            if (realTangents)
            {
                var kept = startFrame == 0 && endFrame == 0 ? anim : AnimationCurveExport.Trim(anim, startFrame, endFrame, fps);
                if (kept == null) continue;
                kept.Name = anim.Name;
                result.Add(kept);
                continue;
            }
            var baked = AnimationRetargeter.Resample(anim, startFrame, endFrame, fps);
            if (baked == null) continue;
            baked.Name = anim.Name;
            result.Add(baked);
        }
        return result;
    }
}
