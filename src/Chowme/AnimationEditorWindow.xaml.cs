using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme;

/// <summary>Row of the Animation Editor property list. Modified bones are drawn in red.</summary>
public sealed class AnimationEditorPropertyItem
{
    public string Label { get; init; } = "";
    public bool Modified { get; init; }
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
    private readonly List<int> _ikPoleNodes = new();
    private bool _updatingLocks;
    private bool _updatingIk;
    private bool _updatingPoseLib;
    private readonly ModelScene? _previewScene;
    private readonly ViewportHost? _preview;
    private IReadOnlyList<AnimationPropertyRow> _rows = Array.Empty<AnimationPropertyRow>();
    private bool _updatingFrameBox;
    private bool _updatingClipFps;
    private bool _updatingCurveCombos;
    private bool _updatingWeightBoxes;
    private int _curveRowIndex = -1;
    private int _curveAxis;
    private bool _previewAttached;
    private bool _previewDirty;
    private bool _previewFailed;
    private bool _updatingAutoKey;
    private readonly List<int> _poseHandleNodes = new();
    private PoseData? _poseClipboard;
    private int _activeBone = -1;

    public AnimationEditorWindow(AnimationEditSession session, ModelScene? previewSource, RenderBackend backend)
    {
        _session = session;
        InitializeComponent();
        _poseLibrary = new PoseLibrary(AppSettings.YoinkPoseLibraryPath);

        if (previewSource != null)
        {
            _ikPoleNodes.Add(-1);
            for (int i = 0; i < previewSource.Nodes.Count; i++) _ikPoleNodes.Add(i);
            var bones = new SortedSet<int>();
            foreach (var anim in previewSource.Animations)
                foreach (var ch in anim.Channels)
                    if (ch.NodeIndex >= 0 && ch.NodeIndex < previewSource.Nodes.Count) bones.Add(ch.NodeIndex);
            foreach (var mesh in previewSource.Meshes)
            {
                if (mesh.Skin == null) continue;
                foreach (int bone in mesh.Skin.BoneNodes)
                    if (bone >= 0 && bone < previewSource.Nodes.Count) bones.Add(bone);
            }
            _poseHandleNodes.AddRange(bones);
            _previewScene = SceneCloner.Clone(previewSource);
            _previewScene.Animations.Clear();
            _previewScene.Animations.Add(session.Animation);
            var settings = new SceneSettings { ShowGrid = true, ShowLights = false, DoubleSided = true };
            settings.ApplyPreset("studio");
            _preview = new ViewportHost(settings, backend) { Loop = session.Loop };
            _preview.InitializationFailed += (_, message) =>
            {
                _previewFailed = true;
                PreviewEmptyPanel.Visibility = Visibility.Visible;
                PreviewEmptyText.Text = message;
            };
            _preview.FrameRendered += OnPreviewFrameRendered;
        }

        Sheet.SetSession(session);
        Curve.SetSession(session);
        Sheet.FrameChanged += (_, _) =>
        {
            UpdateFrameBox();
            UpdatePreviewTime();
        };
        Sheet.SelectionChanged += (_, _) => OnSelectionChanged();
        Sheet.SessionChanged += (_, _) => RefreshAll();
        Curve.SelectionChanged += (_, _) => OnSelectionChanged();
        Curve.Changed += (_, _) =>
        {
            Sheet.Refresh();
            UpdateWeightBoxes();
            UpdateButtons();
            MarkPreviewDirty();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        SizeChanged += (_, _) => UpdateFrameWidth();
        Loaded += (_, _) =>
        {
            if (_preview != null && !EditorPreviewHost.Children.Contains(_preview))
                EditorPreviewHost.Children.Add(_preview);
            RefreshAll();
            UpdateFrameWidth();
            Sheet.Focus();
        };
        RefreshLanguage();
        RefreshAll();
        RefreshPoseLibraryUi();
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
        UndoText.Text = Loc.T("yoink.editor.undo");
        RedoText.Text = Loc.T("yoink.editor.redo");
        CloseFooterText.Text = Loc.T("yoink.close");
        CurveLabel.Text = Loc.T("yoink.editor.curves");
        ToolTipService.SetToolTip(Curve, Loc.T("yoink.editor.curve.hint"));
        TangentAutoText.Text = Loc.T("yoink.editor.tangent.auto");
        TangentFreeText.Text = Loc.T("yoink.editor.tangent.free");
        TangentLinearText.Text = Loc.T("yoink.editor.tangent.linear");
        TangentStepText.Text = Loc.T("yoink.editor.tangent.step");
        TangentWeightText.Text = Loc.T("yoink.editor.tangent.weight");
        foreach (var button in new[] { TangentAutoButton, TangentFreeButton, TangentLinearButton, TangentStepButton, TangentWeightButton })
            ToolTipService.SetToolTip(button, Loc.T("yoink.editor.tangent.tip"));
        WeightLabel.Text = Loc.T("yoink.editor.weight");
        ToolTipService.SetToolTip(InWeightBox, Loc.T("yoink.editor.weight.in.tip"));
        ToolTipService.SetToolTip(OutWeightBox, Loc.T("yoink.editor.weight.out.tip"));
        PreviewTitle.Text = Loc.T("yoink.editor.preview");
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
        IkToggleText.Text = Loc.T("yoink.editor.ik");
        ToolTipService.SetToolTip(IkToggle, Loc.T("yoink.editor.ik.tip"));
        PoseLibToggleText.Text = Loc.T("yoink.editor.poselib");
        ToolTipService.SetToolTip(PoseLibToggle, Loc.T("yoink.editor.poselib.tip"));
        IkChainLabel.Text = Loc.T("yoink.editor.ik.chain");
        ToolTipService.SetToolTip(IkChainBox, Loc.T("yoink.editor.ik.chain.tip"));
        IkPlaneLabel.Text = Loc.T("yoink.editor.ik.plane");
        ToolTipService.SetToolTip(IkPlaneCombo, Loc.T("yoink.editor.ik.plane.tip"));
        IkPoleLabel.Text = Loc.T("yoink.editor.ik.pole");
        ToolTipService.SetToolTip(IkPoleCombo, Loc.T("yoink.editor.ik.pole.tip"));
        IkBlendLabel.Text = Loc.T("yoink.editor.ik.blend");
        ToolTipService.SetToolTip(IkBlendBox, Loc.T("yoink.editor.ik.blend.tip"));
        IkPinText.Text = Loc.T("yoink.editor.ik.pin");
        ToolTipService.SetToolTip(IkPinToggle, Loc.T("yoink.editor.ik.pin.tip"));
        IkTargetLabel.Text = Loc.T("yoink.editor.ik.target");
        foreach (var targetBox in new[] { IkXBox, IkYBox, IkZBox })
            ToolTipService.SetToolTip(targetBox, Loc.T("yoink.editor.ik.target.tip"));
        IkApplyText.Text = Loc.T("yoink.editor.ik.apply");
        ToolTipService.SetToolTip(IkApplyButton, Loc.T("yoink.editor.ik.apply.tip"));
        PoseLibNameLabel.Text = Loc.T("yoink.editor.poselib.name");
        ToolTipService.SetToolTip(PoseLibNameBox, Loc.T("yoink.editor.poselib.name"));
        PoseLibSaveText.Text = Loc.T("yoink.editor.poselib.save");
        ToolTipService.SetToolTip(PoseLibSaveButton, Loc.T("yoink.editor.poselib.save.tip"));
        PoseLibLoadText.Text = Loc.T("yoink.editor.poselib.load");
        ToolTipService.SetToolTip(PoseLibLoadButton, Loc.T("yoink.editor.poselib.load.tip"));
        PoseLibDeleteText.Text = Loc.T("yoink.editor.poselib.delete");
        ToolTipService.SetToolTip(PoseLibDeleteButton, Loc.T("yoink.editor.poselib.delete.tip"));
        ToolTipService.SetToolTip(PoseLibCombo, Loc.T("yoink.editor.poselib.load.tip"));
        _updatingIk = true;
        try
        {
            IkChainBox.Text = _session.IkChainLength.ToString(CultureInfo.InvariantCulture);
            IkBlendBox.Text = _session.IkBlend.ToString("0.##", CultureInfo.InvariantCulture);
            IkPlaneCombo.ItemsSource = new[] { "XY", "XZ", "YZ" };
            IkPlaneCombo.SelectedIndex = (int)_session.IkPlane;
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
    }

    // ------------------------------------------------------------------ Refresh

    private void RefreshAll()
    {
        _rows = _session.Rows();
        if (_rows.Count == 0)
        {
            _curveRowIndex = -1;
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
        var modified = _session.ModifiedBones.ToHashSet();
        PropertyList.ItemsSource = _rows.Select(r => new AnimationEditorPropertyItem
        {
            Label = $"{r.NodeName} · {KindLabel(r.Kind)}",
            Modified = modified.Contains(r.NodeIndex)
        }).ToList();
        RebuildCurveCombos();
        UpdateCurveView();
        Sheet.Refresh();
        UpdateInfo();
        UpdateFrameBox();
        UpdateClipFpsBox();
        LoopCheck.IsChecked = _session.Loop;
        UpdateSelection();
        UpdateWeightBoxes();
        UpdateButtons();
        UpdateFrameWidth();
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

    private void RebuildCurveCombos()
    {
        _updatingCurveCombos = true;
        try
        {
            var items = _rows.Select(r => $"{r.NodeName} · {KindLabel(r.Kind)}").ToList();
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
            Curve.SetRow(row.NodeIndex, row.Kind, _curveAxis);
        }
        else
        {
            Curve.ClearRow();
        }
        UpdatePoseControls();
    }

    private void UpdatePoseControls()
    {
        int node = _curveRowIndex >= 0 && _curveRowIndex < _rows.Count ? _rows[_curveRowIndex].NodeIndex : -1;
        bool changed = node != _activeBone;
        _activeBone = node;
        PoseBoneText.Text = node >= 0 && _curveRowIndex < _rows.Count ? _rows[_curveRowIndex].NodeName : Loc.T("yoink.editor.pose.nobone");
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
            if (_session.IkPinning)
            {
                if (_session.TryGetIkPin(node, out var pinnedPos)) SetIkTargetBoxes(pinnedPos);
            }
            else if (_session.TryGetWorkingWorldPosition(node, out var worldPos))
            {
                SetIkTargetBoxes(worldPos);
            }
        }
        if (changed) UpdatePreviewHandles();
    }

    private void OnSelectionChanged()
    {
        if (_session.SelectedKeys.Count > 0)
        {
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
        UpdateButtons();
    }

    private void UpdateInfo()
    {
        AnimationNameText.Text = _session.Animation.Name;
        EditorInfoText.Text = Loc.F("yoink.editor.info", _session.Fps.ToString("0.##", CultureInfo.InvariantCulture), _session.LastFrame);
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
        DeleteKeyButton.IsEnabled = hasSelection;
        CopyKeyButton.IsEnabled = hasSelection;
        PasteKeyButton.IsEnabled = _session.CanPaste;
        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;
        AddKeyButton.IsEnabled = _rows.Count > 0;
        TangentAutoButton.IsEnabled = hasCurveSelection;
        TangentFreeButton.IsEnabled = hasCurveSelection;
        TangentLinearButton.IsEnabled = hasCurveSelection;
        TangentStepButton.IsEnabled = hasCurveSelection;
        TangentWeightButton.IsEnabled = hasCurveSelection;
        InWeightBox.IsEnabled = hasCurveSelection;
        OutWeightBox.IsEnabled = hasCurveSelection;
        WeightLabel.Opacity = hasCurveSelection ? 1 : 0.5;
        UpdatePoseControls();
    }

    private void UpdateWeightBoxes()
    {
        _updatingWeightBoxes = true;
        try
        {
            float inWeight = 1f, outWeight = 1f;
            bool hasCurveSelection = false;
            foreach (var keyRef in _session.SelectedKeys)
            {
                if (_session.GetTangentMode(keyRef) == null) continue;
                var keys = _session.GetCurveKeys(keyRef.NodeIndex, keyRef.Kind);
                var key = keys?.FirstOrDefault(k => _session.FrameOfTime(k.Time) == keyRef.Frame);
                if (key == null) continue;
                inWeight = key.InWeight;
                outWeight = key.OutWeight;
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
        UpdateSelection();
        UpdateButtons();
    }

    private void OnPasteKeyClick(object sender, RoutedEventArgs e) => PasteAtCursor();

    private void PasteAtCursor()
    {
        if (_session.PasteAtCursor() > 0) RefreshAll();
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        if (_session.Undo()) RefreshAll();
    }

    private void OnRedoClick(object sender, RoutedEventArgs e) => Redo();

    private void Redo()
    {
        if (_session.Redo()) RefreshAll();
    }

    // ------------------------------------------------------------------ Curves and tangents

    private void OnCurveRowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingCurveCombos) return;
        _curveRowIndex = CurveRowCombo.SelectedIndex;
        UpdateCurveView();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateButtons();
    }

    private void OnCurveAxisChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingCurveCombos) return;
        _curveAxis = Math.Clamp(CurveAxisCombo.SelectedIndex, 0, 2);
        UpdateCurveView();
        Curve.Refresh();
        UpdateWeightBoxes();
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
        foreach (var keyRef in targets)
            changed |= _session.SetKeyWeights(keyRef, inWeight, outWeight);
        if (changed)
        {
            Sheet.Refresh();
            Curve.Refresh();
            UpdateButtons();
            MarkPreviewDirty();
        }
        UpdateWeightBoxes();
    }

    private static float ParseWeight(string text)
    {
        if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value))
            return Math.Clamp(value, 0f, 1f);
        return 1f;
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
        if (_preview == null || _previewFailed) return;
        if (!_previewAttached || !_preview.IsRendererReady)
        {
            _previewDirty = true;
            return;
        }
        _preview.SetAnimationTime(PreviewTimeSeconds());
    }

    private void ApplyPreviewPose()
    {
        if (_preview == null || _previewScene == null || !_preview.IsRendererReady)
        {
            _previewDirty = true;
            return;
        }
        _preview.Loop = _session.Loop;
        _previewScene.Animations.Clear();
        _previewScene.Animations.Add(_session.BuildPreviewAnimation());
        _preview.RefreshAnimations(0, false);
        _preview.SetAnimationTime(PreviewTimeSeconds());
        UpdatePreviewHandles();
    }

    private void UpdatePreviewHandles()
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || _preview == null || !_preview.IsRendererReady) return;
        renderer.SetPoseHandles(_poseHandleNodes.Count > 0 ? _poseHandleNodes : null, _activeBone, -1, _session.ModifiedBones);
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
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (tag == "Rotate") ResetVectorBoxes(RotateXBox, RotateYBox, RotateZBox);
            else if (tag == "Move") ResetVectorBoxes(MoveXBox, MoveYBox, MoveZBox);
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
        if (IkPanel == null) return;
        bool open = IkToggle.IsChecked == true;
        IkPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open || _activeBone < 0) return;
        if (_session.IkPinning && _session.TryGetIkPin(_activeBone, out var pinPos))
            SetIkTargetBoxes(pinPos);
        else if (_session.TryGetWorkingWorldPosition(_activeBone, out var worldPos))
            SetIkTargetBoxes(worldPos);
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
        if (IkPlaneCombo.SelectedIndex >= 0)
            _session.IkPlane = (IkPlane)Math.Clamp(IkPlaneCombo.SelectedIndex, 0, 2);
        int poleSelected = IkPoleCombo.SelectedIndex;
        if (poleSelected >= 0 && poleSelected < _ikPoleNodes.Count)
            _session.IkPoleNode = _ikPoleNodes[poleSelected];
        bool pin = IkPinToggle.IsChecked == true;
        if (pin != _session.IkPinning)
        {
            _session.IkPinning = pin;
            if (pin)
            {
                if (_activeBone >= 0)
                {
                    _session.PinIk(_activeBone);
                    if (_session.TryGetIkPin(_activeBone, out var pinPos)) SetIkTargetBoxes(pinPos);
                }
            }
            else
            {
                _session.ClearIkPins();
            }
        }
    }

    private void OnIkApplyClick(object sender, RoutedEventArgs e) => ApplyIk();

    private void ApplyIk()
    {
        ReadIkControls();
        if (_activeBone < 0 || !TryReadVector3(IkXBox, IkYBox, IkZBox, out var target)) return;
        _session.SolveIk(_activeBone, target);
        if (_session.TryGetWorkingWorldPosition(_activeBone, out var reached)) SetIkTargetBoxes(reached);
        RefreshAll();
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
    }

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
        _session.PastePose(_poseLibrary.Entries[PoseLibCombo.SelectedIndex].Pose);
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

    private void MoveCursor(int delta)
    {
        _session.SetCurrentFrame(_session.CurrentFrame + delta);
        Sheet.Refresh();
        UpdateFrameBox();
        UpdatePreviewTime();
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
            case Key.C when ctrl:
                CopySelected();
                e.Handled = true;
                break;
            case Key.V when ctrl:
                PasteAtCursor();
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
                Sheet.Refresh();
                UpdateFrameBox();
                UpdatePreviewTime();
                e.Handled = true;
                break;
            case Key.End:
                _session.SetCurrentFrame(_session.LastFrame);
                Sheet.Refresh();
                UpdateFrameBox();
                UpdatePreviewTime();
                e.Handled = true;
                break;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
