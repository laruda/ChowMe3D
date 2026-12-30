using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme;

/// <summary>Animation Editor extras: timeline fit and audio, clip library and transitions, easing, feet,
/// loop checks, IK presets, export, side-by-side reference, shortcuts and favorites.</summary>
public partial class AnimationEditorWindow
{
    private RenderBackend _backend;
    private readonly Dictionary<EditorCommand, string> _commandTexts = new();
    private readonly HashSet<EditorCommand> _favoriteCommands = new();
    private readonly List<(Image Image, int Clip)> _clipThumbs = new();
    private DispatcherTimer? _clipThumbTimer;
    private int _clipThumbPhase;
    private int _clipDragIndex = -1;
    private Point _clipDragStart;
    private bool _clipDragMoved;
    // Audio tracks live in the Ideas partial (multiple tracks with their own waveform).
    private bool _compareActive;
    private Grid? _compareHost;
    private ViewportHost? _compareViewport;
    private ModelScene? _compareScene;
    private string _compareReferenceKey = "";
    private bool _compareReady;
    private int _mirrorOffsetFrames;
    private EditorShortcutsWindow? _shortcutsWindow;
    // Improved IK target/pole drag state.
    private Vector3 _ikTargetGrabOffset;
    private bool _ikPoleOrbitValid;
    private Vector3 _ikPoleOrbitUpper;
    private Vector3 _ikPoleOrbitAxis;
    private Vector3 _ikPoleOrbitRef;
    private Vector3 _ikPoleOrbitTangent;
    private float _ikPoleOrbitRadius;
    private float _ikPoleOrbitAxial;
    private float _ikPoleLastAngle;

    private void InitializeExtras(RenderBackend backend)
    {
        _backend = backend;
        LoadShortcutSettings();
        _mirrorOffsetFrames = Math.Clamp(_appSettings.AnimationEditorMirrorOffsetFrames, -240, 240);
        if (MirrorOffsetBox != null) MirrorOffsetBox.Text = _mirrorOffsetFrames.ToString(CultureInfo.InvariantCulture);
        BuildFavoritesBar();
        _clipThumbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _clipThumbTimer.Tick += (_, _) => OnClipThumbTick();
        _clipThumbTimer.Start();
        PanelPreview.SizeChanged += (_, _) => UpdateCompareLayout();
        RefreshExtrasLanguage();
        InitializeIdeas();
    }

    private void LoadShortcutSettings()
    {
        foreach (var command in Enum.GetValues<EditorCommand>())
            _commandTexts[command] = EditorCommandDefaults.Shortcuts[command];
        try
        {
            if (!string.IsNullOrWhiteSpace(_appSettings.AnimationEditorShortcutsJson))
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(_appSettings.AnimationEditorShortcutsJson);
                if (map != null)
                    foreach (var pair in map)
                        if (Enum.TryParse<EditorCommand>(pair.Key, true, out var command) && pair.Value != null)
                            _commandTexts[command] = pair.Value;
            }
        }
        catch (Exception) { /* corrupt settings fall back to defaults */ }
        _favoriteCommands.Clear();
        try
        {
            if (!string.IsNullOrWhiteSpace(_appSettings.AnimationEditorFavoritesJson))
            {
                var list = JsonSerializer.Deserialize<List<string>>(_appSettings.AnimationEditorFavoritesJson);
                if (list != null)
                    foreach (string name in list)
                        if (Enum.TryParse<EditorCommand>(name, true, out var command)) _favoriteCommands.Add(command);
            }
        }
        catch (Exception) { /* corrupt settings fall back to defaults */ }
        if (_favoriteCommands.Count == 0)
            foreach (var command in EditorCommandDefaults.Favorites) _favoriteCommands.Add(command);
    }

    private void SaveShortcutSettings()
    {
        try
        {
            var map = _commandTexts.ToDictionary(p => p.Key.ToString(), p => p.Value);
            _appSettings.AnimationEditorShortcutsJson = JsonSerializer.Serialize(map);
            _appSettings.AnimationEditorFavoritesJson = JsonSerializer.Serialize(_favoriteCommands.Select(c => c.ToString()).ToList());
            _appSettings.Save();
        }
        catch (Exception) { /* settings save is best effort */ }
    }

    private void RefreshExtrasLanguage()
    {
        if (SheetFitText != null)
        {
            SheetFitText.Text = Loc.T("yoink.editor.sheet.fit");
            ToolTipService.SetToolTip(SheetFitButton, Loc.T("yoink.editor.sheet.fit.tip"));
        }
        if (TransitionText != null) TransitionText.Text = Loc.T("yoink.editor.station.transition");
        if (TransitionToCombo != null) ToolTipService.SetToolTip(TransitionToCombo, Loc.T("yoink.editor.station.transition.tip"));
        if (TransitionFramesBox != null) ToolTipService.SetToolTip(TransitionFramesBox, Loc.T("yoink.editor.station.transition.frames.tip"));
        if (PoseBlendLabel != null)
        {
            PoseBlendLabel.Text = Loc.T("yoink.editor.poselib.blend");
            ToolTipService.SetToolTip(PoseBlendWeightBox, Loc.T("yoink.editor.poselib.blend.tip"));
        }
        if (IkPresetText != null)
        {
            IkPresetText.Text = Loc.T("yoink.editor.ik.preset");
            ToolTipService.SetToolTip(IkPresetButton, Loc.T("yoink.editor.ik.preset.tip"));
        }
        if (FootSlideCheckText != null)
        {
            FootSlideCheckText.Text = Loc.T("yoink.editor.station.foot.slide.check");
            FootSlideFixText.Text = Loc.T("yoink.editor.station.foot.slide.fix");
            ToolTipService.SetToolTip(FootSlideCheckButton, Loc.T("yoink.editor.station.foot.slide.check.tip"));
            ToolTipService.SetToolTip(FootSlideFixButton, Loc.T("yoink.editor.station.foot.slide.fix.tip"));
        }
        if (LoopValidateText != null)
        {
            LoopValidateText.Text = Loc.T("yoink.editor.station.loop.check");
            ToolTipService.SetToolTip(LoopCheckButton, Loc.T("yoink.editor.station.loop.tip"));
        }
        if (AudioLabel != null)
        {
            AudioLabel.Text = Loc.T("yoink.editor.station.audio");
            AudioLoadText.Text = Loc.T("yoink.editor.station.audio.load");
            AudioClearText.Text = Loc.T("yoink.editor.station.audio.clear");
            ToolTipService.SetToolTip(AudioLoadButton, Loc.T("yoink.editor.station.audio.load.tip"));
            ToolTipService.SetToolTip(AudioClearButton, Loc.T("yoink.editor.station.audio.clear.tip"));
        }
        if (CompareText != null)
        {
            CompareText.Text = Loc.T("yoink.editor.station.reference.compare");
            ToolTipService.SetToolTip(CompareCheck, Loc.T("yoink.editor.station.reference.compare.tip"));
        }
        if (MirrorOffsetLabel != null)
        {
            MirrorOffsetLabel.Text = Loc.T("yoink.editor.anim.mirrorOffset");
            ToolTipService.SetToolTip(MirrorOffsetBox, Loc.T("yoink.editor.anim.mirrorOffset.tip"));
        }
        if (ShortcutsText != null)
        {
            ShortcutsText.Text = Loc.T("yoink.editor.shortcuts");
            ToolTipService.SetToolTip(ShortcutsButton, Loc.T("yoink.editor.shortcuts.tip"));
        }
        if (ExportClipText != null)
        {
            ExportClipText.Text = Loc.T("yoink.editor.exportClip");
            ToolTipService.SetToolTip(ExportClipButton, Loc.T("yoink.editor.exportClip.tip"));
        }
        RefreshAudioInfoText();
        RefreshIdeasLanguage();
    }

    /// <summary>Refreshes the clip library, transition target list and reference comparison.</summary>
    private void RefreshExtrasUi()
    {
        RefreshClipLibrary();
        RefreshCompareScene();
        RefreshIdeasUi();
    }

    // ------------------------------------------------------------------ Timeline fit

    private void OnSheetFitClick(object sender, RoutedEventArgs e)
    {
        Sheet.FitToParent();
        UpdateFrameWidth();
    }

    // ------------------------------------------------------------------ Clip library, thumbnails and transitions

    private void RefreshClipLibrary()
    {
        if (ClipLibraryPanel == null) return;
        ClipLibraryPanel.Children.Clear();
        _clipThumbs.Clear();
        var clips = _session.Clips;
        var names = clips.Select((c, i) => $"{i + 1}. {c.Name}").ToList();
        if (TransitionToCombo != null)
        {
            int previous = TransitionToCombo.SelectedIndex;
            TransitionToCombo.ItemsSource = names;
            int target = previous >= 0 && previous < names.Count && previous != _session.ActiveClipIndex
                ? previous
                : clips.Count > 1 ? (_session.ActiveClipIndex + 1) % clips.Count : 0;
            TransitionToCombo.SelectedIndex = target;
        }
        for (int i = 0; i < clips.Count; i++)
        {
            int index = i;
            var clip = clips[i];
            var image = new Image
            {
                Width = 44,
                Height = 44,
                Margin = new Thickness(0, 0, 4, 4),
                Cursor = Cursors.Hand,
                Source = BuildClipThumbnail(clip, 0),
                ToolTip = clip.Name
            };
            image.MouseLeftButtonDown += (_, e) =>
            {
                _clipDragIndex = index;
                _clipDragStart = e.GetPosition(this);
                _clipDragMoved = false;
                image.CaptureMouse();
                e.Handled = true;
            };
            image.MouseMove += (_, e) =>
            {
                if (_clipDragIndex != index || !image.IsMouseCaptured) return;
                var pos = e.GetPosition(this);
                if (Math.Abs(pos.X - _clipDragStart.X) > 4 || Math.Abs(pos.Y - _clipDragStart.Y) > 4) _clipDragMoved = true;
            };
            image.MouseLeftButtonUp += (_, e) =>
            {
                if (_clipDragIndex == index && image.IsMouseCaptured) image.ReleaseMouseCapture();
                if (_clipDragIndex != index) return;
                _clipDragIndex = -1;
                if (_clipDragMoved)
                {
                    var pt = e.GetPosition(Sheet);
                    if (pt.X >= 0 && pt.Y >= 0 && pt.X <= Sheet.ActualWidth && pt.Y <= Sheet.ActualHeight)
                    {
                        int frame = Sheet.FrameFromPoint(pt.X);
                        int imported = _session.ImportClipAtFrame(index, frame);
                        if (imported > 0)
                        {
                            SetStationMessage(Loc.F("yoink.editor.clipLib.inserted", index + 1, frame, imported));
                            RefreshAll();
                            Sheet.Refresh();
                            Curve.Refresh();
                        }
                    }
                }
                else if (index != _session.ActiveClipIndex)
                {
                    _session.SelectClip(index);
                    _selectedPropertyRows.Clear();
                    _curveRowIndex = -1;
                    _pickedBone = -1;
                    SetStationMessage("");
                    RefreshAll();
                    Sheet.Refresh();
                    Curve.Refresh();
                }
                e.Handled = true;
            };
            _clipThumbs.Add((image, index));
            ClipLibraryPanel.Children.Add(image);
        }
    }

    private void OnClipThumbTick()
    {
        if (_clipThumbs.Count == 0) return;
        _clipThumbPhase++;
        foreach (var (image, clipIndex) in _clipThumbs)
        {
            if (clipIndex < 0 || clipIndex >= _session.Clips.Count) continue;
            var clip = _session.Clips[clipIndex];
            int last = Math.Max(1, (int)Math.Round(clip.Duration * Math.Max(1.0, _session.Fps)));
            int frame = (_clipThumbPhase * 2) % (last + 1);
            image.Source = BuildClipThumbnail(clip, frame);
        }
    }

    private ImageSource? BuildClipThumbnail(AnimationData clip, int frame)
    {
        if (_previewScene == null || _previewScene.Nodes.Count == 0) return null;
        const double size = 44;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x26)), null, new RectangleGeometry(new Rect(0, 0, size, size))));
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x8E, 0xC5, 0xFF)), 1.5);
        pen.Freeze();
        var positions = new Vector3[_previewScene.Nodes.Count];
        double fps = Math.Max(1.0, clip.Fps > 0 ? clip.Fps : _session.Fps);
        double time = Math.Clamp(frame / fps, 0, Math.Max(0, clip.Duration));
        if (AnimationStudio.TryGetWorldPositions(_previewScene, clip, time, positions))
        {
            foreach (var segment in ClipThumbnail.Build(_previewScene, positions))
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

    private void OnTransitionClick(object sender, RoutedEventArgs e)
    {
        int from = _session.ActiveClipIndex;
        int to = TransitionToCombo?.SelectedIndex ?? -1;
        if (to < 0 || to >= _session.Clips.Count || to == from)
        {
            SetStationMessage(Loc.T("yoink.editor.station.transition.none"));
            RefreshStationUi();
            return;
        }
        int fade = 8;
        if (int.TryParse(TransitionFramesBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            fade = Math.Clamp(parsed, 0, 240);
        string name = Loc.F("yoink.editor.station.transition.name", _session.Clips[from].Name, _session.Clips[to].Name);
        int index = _session.AddTransitionClip(from, to, fade, name);
        if (index < 0)
        {
            SetStationMessage(Loc.T("yoink.editor.station.transition.none"));
            RefreshStationUi();
            return;
        }
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        _pickedBone = -1;
        SetStationMessage(Loc.F("yoink.editor.station.transition.done", index + 1));
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
    }

    // ------------------------------------------------------------------ Pose library blend weight

    private float PoseBlendWeight()
    {
        if (PoseBlendWeightBox != null && float.TryParse(PoseBlendWeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value))
            return Math.Clamp(value, 0f, 1f);
        return 1f;
    }

    private void OnPoseBlendChanged(object sender, RoutedEventArgs e)
    {
        if (PoseBlendWeightBox != null) PoseBlendWeightBox.Text = PoseBlendWeight().ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void OnPoseBlendKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnPoseBlendChanged(sender, e);
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PoseBlendWeightBox.Text = "1";
            Sheet.Focus();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ Feet: contacts, sliding

    private float GroundYValue()
    {
        if (GroundYBox != null && float.TryParse(GroundYBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)) return value;
        return 0f;
    }

    private void UpdateFootContacts()
    {
        try
        {
            _session.ExtraSnapFrames = _session.FootContactFrames(GroundYValue());
        }
        catch (Exception)
        {
            _session.ExtraSnapFrames = Array.Empty<int>();
        }
    }

    private void OnFootSlideCheckClick(object sender, RoutedEventArgs e)
    {
        float groundY = GroundYValue();
        var slides = _session.DetectFootSliding(groundY);
        UpdateFootContacts();
        if (slides.Count == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.station.foot.slide.none"));
            RefreshStationUi();
            return;
        }
        float worst = slides.Max(s => s.MaxSlide);
        SetStationMessage(Loc.F("yoink.editor.station.foot.slide.found", slides.Count, worst));
        RefreshStationUi();
    }

    private void OnFootSlideFixClick(object sender, RoutedEventArgs e)
    {
        float groundY = GroundYValue();
        int fixedFrames = _session.CorrectFootSliding(groundY);
        UpdateFootContacts();
        SetStationMessage(fixedFrames > 0 ? Loc.F("yoink.editor.station.foot.slide.fixed", fixedFrames) : Loc.T("yoink.editor.station.foot.slide.none"));
        if (fixedFrames > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ Loop validation

    private void OnLoopCheckClick(object sender, RoutedEventArgs e)
    {
        int root = -1;
        int active = StationActiveNode();
        if (active >= 0 && _previewScene != null && active < _previewScene.Nodes.Count)
        {
            int parent = _previewScene.Nodes[active].Parent;
            if (parent < 0) root = active;
        }
        var result = _session.ValidateLoop(root);
        string status = result.Seamless ? Loc.T("yoink.editor.station.loop.valid") : Loc.T("yoink.editor.station.loop.invalid");
        string message = $"{status} — {result.Summary}";
        SetStationMessage(message);
        RefreshStationUi();
        MessageBox.Show(this, message, Loc.T("yoink.editor.station.loop.check"), MessageBoxButton.OK,
            result.Seamless ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    // ------------------------------------------------------------------ Audio track

    // Audio tracks: load adds a new track, clear removes every track (see AnimationEditorWindow.Ideas.cs).

    // ------------------------------------------------------------------ Side-by-side reference comparison

    private void OnCompareToggle(object sender, RoutedEventArgs e)
    {
        bool on = CompareCheck.IsChecked == true;
        if (on && SelectedReferenceClip() == null)
        {
            CompareCheck.IsChecked = false;
            SetStationMessage(Loc.T("yoink.editor.station.reference.compare.none"));
            RefreshStationUi();
            return;
        }
        SetCompareActive(on);
    }

    private void SetCompareActive(bool active)
    {
        if (active == _compareActive) return;
        _compareActive = active;
        if (active) CreateCompareViewport();
        else DisposeCompareViewport();
        if (CompareCheck != null) CompareCheck.IsChecked = active;
    }

    private void CreateCompareViewport()
    {
        if (_previewScene == null) { _compareActive = false; return; }
        try
        {
            var settings = new SceneSettings { ShowGrid = true, ShowLights = false, DoubleSided = true };
            settings.ApplyPreset("studio");
            var viewport = new ViewportHost(settings, _backend) { Loop = false };
            viewport.FrameRendered += OnCompareFrameRendered;
            var host = new Grid { HorizontalAlignment = HorizontalAlignment.Right, ClipToBounds = true };
            host.Children.Add(viewport);
            PanelPreview.Children.Add(host);
            _compareHost = host;
            _compareViewport = viewport;
            _compareScene = null;
            _compareReferenceKey = "";
            _compareReady = false;
            UpdateCompareLayout();
            RefreshCompareScene();
        }
        catch (Exception)
        {
            DisposeCompareViewport();
            _compareActive = false;
            if (CompareCheck != null) CompareCheck.IsChecked = false;
        }
    }

    private void OnCompareFrameRendered(ViewportHost viewport)
    {
        if (viewport != _compareViewport || !viewport.IsRendererReady || _compareScene == null) return;
        if (!ReferenceEquals(viewport.Scene, _compareScene))
        {
            viewport.SetScene(_compareScene);
            viewport.FitView();
        }
        if (_preview != null) viewport.SyncCameraOrientationFrom(_preview);
        _compareReady = true;
        SyncComparePreview();
    }

    private void RefreshCompareScene()
    {
        if (!_compareActive || _compareViewport == null || _previewScene == null) return;
        var reference = SelectedReferenceClip();
        if (reference == null)
        {
            SetCompareActive(false);
            return;
        }
        string key = $"{reference.Name}|{reference.Duration}|{_referenceIndex}";
        if (key == _compareReferenceKey && _compareScene != null) return;
        _compareReferenceKey = key;
        var clone = SceneCloner.Clone(_previewScene);
        clone.Animations.Clear();
        clone.Animations.Add(AnimationCloner.Clone(reference));
        _compareScene = clone;
        _compareReady = false;
        if (_compareViewport.IsRendererReady)
        {
            _compareViewport.SetScene(_compareScene);
            _compareViewport.FitView();
            if (_preview != null) _compareViewport.SyncCameraOrientationFrom(_preview);
        }
    }

    private void SyncComparePreview()
    {
        if (!_compareActive || _compareViewport == null || _compareScene == null) return;
        if (!_compareViewport.IsRendererReady) return;
        if (!ReferenceEquals(_compareViewport.Scene, _compareScene)) return;
        if (_compareScene.Animations.Count == 0) return;
        if (_preview != null) _compareViewport.SyncCameraOrientationFrom(_preview);
        _compareViewport.SetPreviewAnimation(_compareScene.Animations[0], PreviewTimeSeconds());
    }

    private void UpdateCompareLayout()
    {
        if (_compareHost == null) return;
        double width = PanelPreview.ActualWidth;
        if (width <= 10) return;
        double half = width / 2;
        EditorPreviewHost.HorizontalAlignment = HorizontalAlignment.Left;
        EditorPreviewHost.Width = half;
        _compareHost.HorizontalAlignment = HorizontalAlignment.Right;
        _compareHost.Width = width - half;
    }

    private void DisposeCompareViewport()
    {
        if (_compareHost != null)
        {
            PanelPreview.Children.Remove(_compareHost);
            _compareHost = null;
        }
        if (_compareViewport != null)
        {
            try { _compareViewport.FrameRendered -= OnCompareFrameRendered; _compareViewport.Dispose(); } catch (Exception) { /* ignore */ }
            _compareViewport = null;
        }
        _compareScene = null;
        _compareReferenceKey = "";
        _compareReady = false;
        EditorPreviewHost.Width = double.NaN;
        EditorPreviewHost.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    // ------------------------------------------------------------------ IK rig presets reusable across models

    private void OnIkPresetClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var save = new MenuItem { Header = Loc.T("yoink.editor.ik.preset.save") };
        save.Click += (_, _) => SaveIkPresetFromUi();
        menu.Items.Add(save);
        var names = _ikRigStore.PresetNames;
        if (names.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (string name in names)
            {
                var item = new MenuItem { Header = name };
                string presetName = name;
                item.Click += (_, _) =>
                {
                    var record = _ikRigStore.FindPreset(presetName);
                    if (record == null) return;
                    ApplyIkRigRecord(record);
                    SetIkStatus(Loc.F("yoink.editor.ik.preset.loaded", presetName));
                    RefreshAll();
                    UpdatePreviewHandles();
                };
                menu.Items.Add(item);
            }
        }
        menu.PlacementTarget = IkPresetButton;
        menu.IsOpen = true;
    }

    private void SaveIkPresetFromUi()
    {
        string? name = LayoutProfileDialog.AskName(this, Loc.T("yoink.editor.ik.preset"), Loc.T("yoink.editor.ik.preset.name"),
            Loc.T("yoink.editor.ik.preset.empty"), Loc.T("yoink.editor.ik.preset.save"));
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        ReadIkControls();
        SaveIkRigForCurrentClip();
        var record = _ikRigStore.Find(_ikRigKey);
        if (record == null)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.preset.none"));
            return;
        }
        _ikRigStore.SavePreset(name, record);
        SetIkStatus(Loc.F("yoink.editor.ik.preset.saved", name));
    }

    private void ApplyIkRigRecord(IkRigRecord record)
    {
        if (_previewScene == null || record == null) return;
        ApplyIkRigRecordFull(record);
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        SaveIkRigForCurrentClip();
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
                FollowRootMotion = limb.FollowRootMotion
            };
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
        foreach (var limit in record.Limits)
        {
            if (limit == null || !lookup.TryGetValue(limit.Bone ?? "", out int node)) continue;
            if (IkRigStore.TryToVector(limit.MinDegrees, out var min) && IkRigStore.TryToVector(limit.MaxDegrees, out var max))
                _session.SetJointLimit(node, min, max);
            if (limit.HingeAxis >= 0) _session.SetJointHinge(node, limit.HingeAxis);
        }
        _session.SolveIkLimbs();
        SaveIkRigForCurrentClip();
    }

    // ------------------------------------------------------------------ Mirror offset

    private void OnMirrorOffsetLostFocus(object sender, RoutedEventArgs e) => CommitMirrorOffset();

    private void OnMirrorOffsetKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitMirrorOffset();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            MirrorOffsetBox.Text = _mirrorOffsetFrames.ToString(CultureInfo.InvariantCulture);
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void CommitMirrorOffset()
    {
        if (MirrorOffsetBox == null) return;
        if (int.TryParse(MirrorOffsetBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            _mirrorOffsetFrames = Math.Clamp(value, -240, 240);
            _appSettings.AnimationEditorMirrorOffsetFrames = _mirrorOffsetFrames;
        }
        MirrorOffsetBox.Text = _mirrorOffsetFrames.ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ Shortcuts and favorites bar

    private void OnShortcutsClick(object sender, RoutedEventArgs e)
    {
        if (_shortcutsWindow != null && _shortcutsWindow.IsLoaded)
        {
            _shortcutsWindow.Activate();
            return;
        }
        var window = new EditorShortcutsWindow(_commandTexts, _favoriteCommands) { Owner = this };
        _shortcutsWindow = window;
        try
        {
            if (window.ShowDialog() == true)
            {
                foreach (var pair in window.ShortcutTexts) _commandTexts[pair.Key] = pair.Value;
                _favoriteCommands.Clear();
                foreach (var command in window.FavoriteCommands) _favoriteCommands.Add(command);
                SaveShortcutSettings();
                BuildFavoritesBar();
            }
        }
        finally
        {
            _shortcutsWindow = null;
        }
        Sheet.Focus();
    }

    private void BuildFavoritesBar()
    {
        if (FavoritesBar == null) return;
        FavoritesBar.Children.Clear();
        var style = TryFindResource("ActionButton") as Style;
        foreach (var command in Enum.GetValues<EditorCommand>())
        {
            if (!_favoriteCommands.Contains(command)) continue;
            var button = new Button
            {
                Style = style,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 4, 0),
                Content = new TextBlock
                {
                    Text = Loc.T(EditorCommandDefaults.LocKeys.TryGetValue(command, out var key) ? key : command.ToString()),
                    FontSize = 10.5
                }
            };
            var captured = command;
            button.Click += (_, _) => ExecuteEditorCommand(captured);
            ToolTipService.SetToolTip(button, _commandTexts.TryGetValue(command, out var text) && text.Length > 0 ? text : Loc.T("yoink.editor.shortcuts.none"));
            FavoritesBar.Children.Add(button);
        }
    }

    private bool TryHandleEditorShortcut(Key key, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var wanted = ShortcutModifiers.None;
        if ((mods & ModifierKeys.Control) != 0) wanted |= ShortcutModifiers.Control;
        if ((mods & ModifierKeys.Shift) != 0) wanted |= ShortcutModifiers.Shift;
        if ((mods & ModifierKeys.Alt) != 0) wanted |= ShortcutModifiers.Alt;
        string keyName = key.ToString();
        foreach (var pair in _commandTexts)
        {
            if (!YoinkShortcuts.TryParse(pair.Value, out var binding)) continue;
            if (binding.Modifiers != wanted) continue;
            if (!string.Equals(binding.Key, keyName, StringComparison.OrdinalIgnoreCase)) continue;
            ExecuteEditorCommand(pair.Key);
            e.Handled = true;
            return true;
        }
        return false;
    }

    private void ExecuteEditorCommand(EditorCommand command)
    {
        switch (command)
        {
            case EditorCommand.PlayPause:
                TogglePlayback();
                break;
            case EditorCommand.FitTimeline:
                OnSheetFitClick(this, new RoutedEventArgs());
                break;
            case EditorCommand.ToggleBoxSelect:
                ToggleBoxSelectMode();
                break;
            case EditorCommand.Undo:
                Undo();
                break;
            case EditorCommand.Redo:
                Redo();
                break;
            case EditorCommand.DeleteKeys:
                DeleteSelected();
                break;
            case EditorCommand.CopyKeys:
                CopySelected();
                break;
            case EditorCommand.PasteKeys:
                PasteAtCursor();
                break;
            case EditorCommand.AddKey:
                AddKeyAtCursor();
                break;
            case EditorCommand.MirrorKeys:
                MirrorSelectedKeys();
                break;
            case EditorCommand.GizmoRotate:
                SetGizmoMode(0);
                break;
            case EditorCommand.GizmoMove:
                SetGizmoMode(1);
                break;
            case EditorCommand.GizmoScale:
                SetGizmoMode(2);
                break;
        }
    }

    // ------------------------------------------------------------------ Export clip or selection

    private void OnExportClipClick(object sender, RoutedEventArgs e)
    {
        if (_previewScene == null)
        {
            SetStationMessage(Loc.T("yoink.editor.exportClip.none"));
            RefreshStationUi();
            return;
        }
        bool useSelection = false;
        if (_session.SelectedKeys.Count > 0)
        {
            var choice = MessageBox.Show(this, Loc.T("yoink.editor.exportClip.askSelection"), Loc.T("yoink.editor.exportClip"),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;
            useSelection = choice == MessageBoxResult.Yes;
        }
        var clip = _session.BuildExportClip(useSelection);
        string report = AnimationExportDiagnostics.BuildReport(clip, _previewScene);
        var loop = _session.ValidateLoop();
        string validation = Loc.F("yoink.editor.exportClip.validation", clip.Name, loop.Summary);
        if (MessageBox.Show(this, validation + "\n\n" + report, Loc.T("yoink.editor.exportClip"), MessageBoxButton.OKCancel,
                MessageBoxImage.Information) != MessageBoxResult.OK)
            return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("yoink.editor.exportClip"),
            FileName = clip.Name,
            Filter = Loc.T("yoink.editor.exportClip.filter")
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            bool glb = dlg.FilterIndex == 2 || dlg.FileName.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
            string path = dlg.FileName;
            string extension = glb ? ".glb" : ".fbx";
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) path += extension;
            var format = glb ? ModelExportFormat.Glb : ModelExportFormat.Fbx;
            var scene = SceneCloner.Clone(_previewScene);
            scene.Animations.Clear();
            scene.Animations.Add(clip);
            SceneExporter.Export(scene, path, format, new[] { clip }, _humanoid, new ExportOptions());
            SetStationMessage(Loc.F("yoink.editor.exportClip.done", Path.GetFileName(path)));
            MessageBox.Show(this, Loc.F("yoink.editor.exportClip.done", Path.GetFileName(path)), Loc.T("yoink.editor.exportClip"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetStationMessage(Loc.F("yoink.editor.exportClip.error", ex.Message));
            MessageBox.Show(this, Loc.F("yoink.editor.exportClip.error", ex.Message), Loc.T("yoink.editor.exportClip"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ Improved IK handle dragging

    private Vector3 IkChainAxis(int endNode, int midNode)
    {
        Vector3 axis = new(0, 1, 0);
        if (_session.TryGetWorkingWorldPosition(endNode, out var endPos) && _session.TryGetWorkingWorldPosition(midNode, out var midPos))
        {
            Vector3 upper = midPos;
            if (_previewScene != null && midNode >= 0 && midNode < _previewScene.Nodes.Count)
            {
                int parent = _previewScene.Nodes[midNode].Parent;
                int guard = 0;
                while (parent >= 0 && parent < _previewScene.Nodes.Count && IsIkHelperName(_previewScene.Nodes[parent].Name) && guard++ < 64)
                    parent = _previewScene.Nodes[parent].Parent;
                if (parent >= 0 && _session.TryGetWorkingWorldPosition(parent, out var upperPos)) upper = upperPos;
            }
            Vector3 delta = endPos - upper;
            if (delta.LengthSquared() > 1e-10f) axis = Vector3.Normalize(delta);
        }
        return axis;
    }
}
