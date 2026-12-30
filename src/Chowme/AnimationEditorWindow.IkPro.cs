using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme;

/// <summary>Professional IK panel: chain and limit overlay, swing-twist limits, numeric pole, IK/FK snap and keyed
/// switches, blend and stretch curves, grab to object, spline IK, foot plant, multi-height ground, live mirror,
/// mesh collision and IK pose library with search and thumbnails.</summary>
public sealed partial class AnimationEditorWindow
{
    private bool _ikProGrabInit;
    private int _ikGrabSelectedNode = -1;
    private int _ikConstraintTargetNode = -1;

    private void RefreshIkProLanguage()
    {
        if (IkShowChainToggle == null) return;
        IkShowChainText.Text = Loc.T("yoink.editor.ik.showChain");
        ToolTipService.SetToolTip(IkShowChainToggle, Loc.T("yoink.editor.ik.showChain.tip"));
        IkLimitConesText.Text = Loc.T("yoink.editor.ik.limitCones");
        ToolTipService.SetToolTip(IkLimitConesToggle, Loc.T("yoink.editor.ik.limitCones.tip"));
        IkTrailText.Text = Loc.T("yoink.editor.ik.trail");
        ToolTipService.SetToolTip(IkTrailToggle, Loc.T("yoink.editor.ik.trail.tip"));
        IkOnionIkText.Text = Loc.T("yoink.editor.ik.onionIk");
        ToolTipService.SetToolTip(IkOnionIkToggle, Loc.T("yoink.editor.ik.onionIk.tip"));
        IkContactText.Text = Loc.T("yoink.editor.ik.contact");
        ToolTipService.SetToolTip(IkContactToggle, Loc.T("yoink.editor.ik.contact.tip"));
        IkMeshAvoidText.Text = Loc.T("yoink.editor.ik.meshAvoid");
        ToolTipService.SetToolTip(IkMeshAvoidToggle, Loc.T("yoink.editor.ik.meshAvoid.tip"));
        IkSwingLabel.Text = Loc.T("yoink.editor.ik.swing");
        ToolTipService.SetToolTip(IkSwingBox, Loc.T("yoink.editor.ik.swing.tip"));
        ToolTipService.SetToolTip(IkTwistMinBox, Loc.T("yoink.editor.ik.twistMin.tip"));
        ToolTipService.SetToolTip(IkTwistMaxBox, Loc.T("yoink.editor.ik.twistMax.tip"));
        IkSwingApplyText.Text = Loc.T("yoink.editor.ik.swing.apply");
        ToolTipService.SetToolTip(IkSwingApplyButton, Loc.T("yoink.editor.ik.swing.apply.tip"));
        IkPoleAngleLabel.Text = Loc.T("yoink.editor.ik.poleAngle");
        ToolTipService.SetToolTip(IkPoleAngleBox, Loc.T("yoink.editor.ik.poleAngle.tip"));
        IkPoleDistLabel.Text = Loc.T("yoink.editor.ik.poleDist");
        ToolTipService.SetToolTip(IkPoleDistBox, Loc.T("yoink.editor.ik.poleDist.tip"));
        IkPoleNumText.Text = Loc.T("yoink.editor.ik.poleNumeric");
        ToolTipService.SetToolTip(IkPoleNumButton, Loc.T("yoink.editor.ik.poleNumeric.tip"));
        IkSnapToFkText.Text = Loc.T("yoink.editor.ik.snapToFk");
        ToolTipService.SetToolTip(IkSnapToFkButton, Loc.T("yoink.editor.ik.snapToFk.tip"));
        IkSnapToIkText.Text = Loc.T("yoink.editor.ik.snapToIk");
        ToolTipService.SetToolTip(IkSnapToIkButton, Loc.T("yoink.editor.ik.snapToIk.tip"));
        IkKeyFkText.Text = Loc.T("yoink.editor.ik.keyFk");
        ToolTipService.SetToolTip(IkKeyFkButton, Loc.T("yoink.editor.ik.keyFk.tip"));
        IkKeyIkText.Text = Loc.T("yoink.editor.ik.keyIk");
        ToolTipService.SetToolTip(IkKeyIkButton, Loc.T("yoink.editor.ik.keyIk.tip"));
        IkIterLabel.Text = Loc.T("yoink.editor.ik.iter");
        ToolTipService.SetToolTip(IkIterBox, Loc.T("yoink.editor.ik.iter.tip"));
        IkTolLabel.Text = Loc.T("yoink.editor.ik.tol");
        ToolTipService.SetToolTip(IkTolBox, Loc.T("yoink.editor.ik.tol.tip"));
        ToolTipService.SetToolTip(IkCurveModeCombo, Loc.T("yoink.editor.ik.curveMode.tip"));
        IkCurveInLabel.Text = Loc.T("yoink.editor.ik.curveIn");
        ToolTipService.SetToolTip(IkCurveInBox, Loc.T("yoink.editor.ik.curveIn.tip"));
        IkCurveOutLabel.Text = Loc.T("yoink.editor.ik.curveOut");
        ToolTipService.SetToolTip(IkCurveOutBox, Loc.T("yoink.editor.ik.curveOut.tip"));
        IkBlendCurveKeyText.Text = Loc.T("yoink.editor.ik.blendCurveKey");
        ToolTipService.SetToolTip(IkBlendCurveKeyButton, Loc.T("yoink.editor.ik.blendCurveKey.tip"));
        IkStretchKeyText.Text = Loc.T("yoink.editor.ik.stretchKey");
        ToolTipService.SetToolTip(IkStretchKeyButton, Loc.T("yoink.editor.ik.stretchKey.tip"));
        IkGrabLabel.Text = Loc.T("yoink.editor.ik.grab");
        ToolTipService.SetToolTip(IkGrabCombo, Loc.T("yoink.editor.ik.grab.tip"));
        IkGrabText.Text = Loc.T("yoink.editor.ik.grab.apply");
        ToolTipService.SetToolTip(IkGrabButton, Loc.T("yoink.editor.ik.grab.apply.tip"));
        IkGrabOrientText.Text = Loc.T("yoink.editor.ik.grab.orient");
        ToolTipService.SetToolTip(IkGrabOrientToggle, Loc.T("yoink.editor.ik.grab.orient.tip"));
        IkSplineText.Text = Loc.T("yoink.editor.ik.spline");
        ToolTipService.SetToolTip(IkSplineToggle, Loc.T("yoink.editor.ik.spline.tip"));
        IkSplineCreateText.Text = Loc.T("yoink.editor.ik.spline.create");
        ToolTipService.SetToolTip(IkSplineCreateButton, Loc.T("yoink.editor.ik.spline.create.tip"));
        IkSplineStretchText.Text = Loc.T("yoink.editor.ik.spline.stretch");
        ToolTipService.SetToolTip(IkSplineStretchToggle, Loc.T("yoink.editor.ik.spline.stretch.tip"));
        IkPlantText.Text = Loc.T("yoink.editor.ik.plant");
        ToolTipService.SetToolTip(IkPlantButton, Loc.T("yoink.editor.ik.plant.tip"));
        IkAddGroundText.Text = Loc.T("yoink.editor.ik.groundAdd");
        ToolTipService.SetToolTip(IkAddGroundButton, Loc.T("yoink.editor.ik.groundAdd.tip"));
        IkClearGroundText.Text = Loc.T("yoink.editor.ik.groundClear");
        ToolTipService.SetToolTip(IkClearGroundButton, Loc.T("yoink.editor.ik.groundClear.tip"));
        IkGroundAutoText.Text = Loc.T("yoink.editor.ik.groundAuto");
        ToolTipService.SetToolTip(IkGroundAutoToggle, Loc.T("yoink.editor.ik.groundAuto.tip"));
        IkMirrorLiveText.Text = Loc.T("yoink.editor.ik.mirrorLive");
        ToolTipService.SetToolTip(IkMirrorLiveToggle, Loc.T("yoink.editor.ik.mirrorLive.tip"));
        IkPoseNameLabel.Text = Loc.T("yoink.editor.ik.pose.name");
        ToolTipService.SetToolTip(IkPoseNameBox, Loc.T("yoink.editor.ik.pose.name.tip"));
        IkPoseTagsLabel.Text = Loc.T("yoink.editor.ik.pose.tags");
        ToolTipService.SetToolTip(IkPoseTagsBox, Loc.T("yoink.editor.ik.pose.tags.tip"));
        IkPoseSaveText.Text = Loc.T("yoink.editor.ik.pose.save");
        ToolTipService.SetToolTip(IkPoseSaveButton, Loc.T("yoink.editor.ik.pose.save.tip"));
        ToolTipService.SetToolTip(IkPoseSearchBox, Loc.T("yoink.editor.ik.pose.search.tip"));
        IkPoseLibText.Text = Loc.T("yoink.editor.ik.pose.lib");
        ToolTipService.SetToolTip(IkPoseLibButton, Loc.T("yoink.editor.ik.pose.lib.tip"));
        IkConstraintLabel.Text = Loc.T("yoink.editor.ik.constraint");
        ToolTipService.SetToolTip(IkConstraintKindCombo, Loc.T("yoink.editor.ik.constraint.kind.tip"));
        IkConstraintTargetLabel.Text = Loc.T("yoink.editor.ik.constraint.target");
        ToolTipService.SetToolTip(IkConstraintTargetCombo, Loc.T("yoink.editor.ik.constraint.target.tip"));
        IkConstraintWeightLabel.Text = Loc.T("yoink.editor.ik.constraint.weight");
        ToolTipService.SetToolTip(IkConstraintWeightBox, Loc.T("yoink.editor.ik.constraint.weight.tip"));
        IkConstraintAddText.Text = Loc.T("yoink.editor.ik.constraint.add");
        ToolTipService.SetToolTip(IkConstraintAddButton, Loc.T("yoink.editor.ik.constraint.add.tip"));
        IkConstraintRemoveText.Text = Loc.T("yoink.editor.ik.constraint.remove");
        ToolTipService.SetToolTip(IkConstraintRemoveButton, Loc.T("yoink.editor.ik.constraint.remove.tip"));
        IkConstraintKeyText.Text = Loc.T("yoink.editor.ik.constraint.key");
        ToolTipService.SetToolTip(IkConstraintKeyButton, Loc.T("yoink.editor.ik.constraint.key.tip"));
        IkConstraintOnText.Text = Loc.T("yoink.editor.ik.constraint.on");
        ToolTipService.SetToolTip(IkConstraintOnToggle, Loc.T("yoink.editor.ik.constraint.on.tip"));
        _updatingIk = true;
        try
        {
            IkConstraintKindCombo.ItemsSource = new[]
            {
                Loc.T("yoink.editor.ik.constraint.copyRotation"),
                Loc.T("yoink.editor.ik.constraint.dampedTrack"),
                Loc.T("yoink.editor.ik.constraint.lockedTrack"),
                Loc.T("yoink.editor.ik.constraint.childOf")
            };
            if (IkConstraintKindCombo.SelectedIndex < 0) IkConstraintKindCombo.SelectedIndex = 0;
            var targetItems = new List<string>();
            foreach (int node in _ikPoleNodes)
            {
                if (node < 0) { targetItems.Add(Loc.T("yoink.editor.ik.pole.none")); continue; }
                if (_previewScene != null && node >= 0 && node < _previewScene.Nodes.Count) targetItems.Add(_previewScene.Nodes[node].Name);
            }
            IkConstraintTargetCombo.ItemsSource = targetItems;
            IkConstraintTargetCombo.SelectedIndex = 0;
            IkCurveModeCombo.ItemsSource = new[]
            {
                Loc.T("yoink.editor.ik.curve.linear"),
                Loc.T("yoink.editor.ik.curve.smooth"),
                Loc.T("yoink.editor.ik.curve.auto"),
                Loc.T("yoink.editor.ik.curve.step")
            };
            if (IkCurveModeCombo.SelectedIndex < 0) IkCurveModeCombo.SelectedIndex = 0;
        }
        finally { _updatingIk = false; }
    }

    private void EnsureIkGrabItems()
    {
        if (_ikProGrabInit || IkGrabCombo == null) return;
        var items = new List<string>();
        foreach (int node in _ikPoleNodes)
        {
            if (node < 0) { items.Add(Loc.T("yoink.editor.ik.pole.none")); continue; }
            if (_previewScene != null && node >= 0 && node < _previewScene.Nodes.Count) items.Add(_previewScene.Nodes[node].Name);
        }
        _updatingIk = true;
        try
        {
            IkGrabCombo.ItemsSource = items;
            IkGrabCombo.SelectedIndex = 0;
        }
        finally { _updatingIk = false; }
        _ikProGrabInit = true;
    }

    private void ReadIkProControls(int limbEnd)
    {
        if (_updatingIk) return;
        if (TryParseFloat(IkIterBox?.Text, out float iter)) _session.IkIterations = (int)MathF.Round(iter);
        if (TryParseFloat(IkTolBox?.Text, out float tol)) _session.IkTolerance = tol;
        if (limbEnd < 0 || !_session.TryGetIkLimb(limbEnd, out var setup)) return;
        bool mesh = IkMeshAvoidToggle?.IsChecked == true;
        if (setup.AvoidMeshCollision != mesh) setup.AvoidMeshCollision = mesh;
        bool grabOrient = IkGrabOrientToggle?.IsChecked == true;
        if (setup.GrabOrientation != grabOrient) _session.SetIkLimbGrabOrientation(limbEnd, grabOrient);
        bool spline = IkSplineToggle?.IsChecked == true;
        if (spline != setup.UseSpline)
        {
            if (spline && setup.SplinePoints.Length != 4) _session.CreateIkSplineFromPose(limbEnd);
            _session.SetIkLimbSpline(limbEnd, spline);
        }
        bool splineStretch = IkSplineStretchToggle?.IsChecked == true;
        if (setup.SplineStretch != splineStretch) _session.SetIkLimbSplineStretch(limbEnd, splineStretch);
        bool groundAuto = IkGroundAutoToggle?.IsChecked == true;
        if (setup.AutoGroundPlane != groundAuto) _session.SetIkLimbAutoGroundPlane(limbEnd, groundAuto);
    }

    private void UpdateIkProUi()
    {
        if (IkShowChainToggle == null) return;
        EnsureIkGrabItems();
        ResolveIkTarget(out int endNode, out _);
        AnimationEditSession.IkLimbSetup? setup = null;
        bool has = endNode >= 0 && _session.TryGetIkLimb(endNode, out var found) && (setup = found) != null;
        int limitNode = IkLimitTargetNode();
        _updatingIk = true;
        try
        {
            IkMeshAvoidToggle.IsEnabled = has;
            IkGrabOrientToggle.IsEnabled = has;
            IkSplineToggle.IsEnabled = has;
            IkSplineStretchToggle.IsEnabled = has;
            IkSplineCreateButton.IsEnabled = has;
            IkPlantButton.IsEnabled = has;
            IkGroundAutoToggle.IsEnabled = has;
            IkPoleNumButton.IsEnabled = has;
            IkSnapToFkButton.IsEnabled = has;
            IkSnapToIkButton.IsEnabled = has;
            IkKeyFkButton.IsEnabled = has;
            IkKeyIkButton.IsEnabled = has;
            IkTargetKeyButton.IsEnabled = has;
            IkTargetKeyDeleteButton.IsEnabled = has;
            IkBlendCurveKeyButton.IsEnabled = has;
            IkStretchKeyButton.IsEnabled = has;
            IkGrabButton.IsEnabled = has;
            IkSwingApplyButton.IsEnabled = limitNode >= 0;
            IkMeshAvoidToggle.IsChecked = has && setup!.AvoidMeshCollision;
            IkGrabOrientToggle.IsChecked = has && setup!.GrabOrientation;
            IkSplineToggle.IsChecked = has && setup!.UseSpline;
            IkSplineStretchToggle.IsChecked = has && setup!.SplineStretch;
            IkGroundAutoToggle.IsChecked = has && setup!.AutoGroundPlane;
            if (has && setup != null)
            {
                IkPoleAngleBox.Text = setup.PoleAngleDeg.ToString("0.#", CultureInfo.InvariantCulture);
                IkPoleDistBox.Text = setup.PoleDistance.ToString("0.###", CultureInfo.InvariantCulture);
                if (setup.GrabNode >= 0 && _ikPoleNodes.IndexOf(setup.GrabNode) is int grabIndex && grabIndex >= 0 &&
                    IkGrabCombo.SelectedIndex != grabIndex)
                {
                    IkGrabCombo.SelectedIndex = grabIndex;
                    _ikGrabSelectedNode = setup.GrabNode;
                }
            }
            else
            {
                IkPoleAngleBox.Text = "0";
                IkPoleDistBox.Text = "0";
            }
            int constraintIndex = FindActiveIkConstraint();
            AnimationEditSession.IkConstraint? activeConstraint = constraintIndex >= 0 ? _session.IkConstraints[constraintIndex] : null;
            IkConstraintOnToggle.IsEnabled = activeConstraint != null;
            IkConstraintKeyButton.IsEnabled = activeConstraint != null;
            IkConstraintRemoveButton.IsEnabled = activeConstraint != null;
            IkConstraintAddButton.IsEnabled = _activeBone >= 0;
            IkConstraintOnToggle.IsChecked = activeConstraint == null || activeConstraint.Enabled;
            if (activeConstraint != null)
            {
                IkConstraintWeightBox.Text = activeConstraint.Weight.ToString("0.##", CultureInfo.InvariantCulture);
                if (_previewScene != null && _activeBone >= 0 && _activeBone < _previewScene.Nodes.Count)
                    IkConstraintInfo.Text = Loc.F("yoink.editor.ik.constraint.info", _session.IkConstraints.Count, _previewScene.Nodes[_activeBone].Name);
            }
            else IkConstraintInfo.Text = _session.IkConstraints.Count == 0 ? "" : _session.IkConstraints.Count.ToString(CultureInfo.InvariantCulture);
            IkIterBox.Text = _session.IkIterations.ToString(CultureInfo.InvariantCulture);
            IkTolBox.Text = _session.IkTolerance.ToString("0.#####", CultureInfo.InvariantCulture);
            float swing = 0f, twistMin = -180f, twistMax = 180f;
            bool hasSwing = limitNode >= 0 && _session.TryGetJointSwingTwist(limitNode, out swing, out twistMin, out twistMax);
            IkSwingBox.Text = hasSwing ? swing.ToString("0.#", CultureInfo.InvariantCulture) : "0";
            IkTwistMinBox.Text = (hasSwing ? twistMin : -180f).ToString("0.#", CultureInfo.InvariantCulture);
            IkTwistMaxBox.Text = (hasSwing ? twistMax : 180f).ToString("0.#", CultureInfo.InvariantCulture);
        }
        finally { _updatingIk = false; }
        if (!has) return;
        if (IkContactToggle?.IsChecked == true)
        {
            var contact = _session.GetIkGroundContact(endNode);
            if (contact.HasGround)
            {
                string zone = Loc.T("yoink.editor.ik.zone." + contact.Zone);
                string state = Loc.T("yoink.editor.ik.state." + contact.State);
                IkDiagText.Text += " " + Loc.F("yoink.editor.ik.contact.line", zone, state, contact.Clearance);
            }
        }
    }

    /// <summary>Updates all professional IK overlays in the preview (called from UpdatePreviewHandles).</summary>
    private void UpdateIkProOverlay(Renderer renderer)
    {
        if (IkShowChainToggle == null) return;
        bool ikActive = IkPanel.Visibility == Visibility.Visible && _activeBone >= 0;
        ResolveIkTarget(out int endNode, out int midNode);
        AnimationEditSession.IkLimbSetup? setup = null;
        bool has = ikActive && endNode >= 0 && _session.TryGetIkLimb(endNode, out var found) && (setup = found) != null;
        if (!has)
        {
            renderer.SetIkChainOverlay(null, false, default, false, default, 0f, null);
            renderer.SetIkTrail(null);
            renderer.SetIkOnion(null);
            renderer.SetIkMirror(null, false, default);
            renderer.SetIkMarkers(null);
            renderer.SetIkGroundMarker(false, 0f, default, 0);
            return;
        }
        var diag = _session.GetIkLimbDiagnostics(endNode);
        bool showChain = IkShowChainToggle.IsChecked == true;
        bool showCones = IkLimitConesToggle.IsChecked == true;
        List<(Vector3 Origin, Vector3 Ref, Vector3 Axis, float Radius, float MinDeg, float MaxDeg, Vector4 Color)>? arcs = null;
        if (showCones)
        {
            arcs = new();
            foreach (var arc in _session.GetIkLimitArcs(endNode))
            {
                float band = MathF.Max(5f, arc.BandDeg);
                Vector4 color = arc.CurrentDeg <= arc.MinDeg + 1.5f || arc.CurrentDeg >= arc.MaxDeg - 1.5f
                    ? new Vector4(1f, 0.25f, 0.25f, 0.95f)
                    : arc.CurrentDeg <= arc.MinDeg + band || arc.CurrentDeg >= arc.MaxDeg - band
                        ? new Vector4(1f, 0.80f, 0.25f, 0.95f)
                        : new Vector4(0.35f, 0.95f, 0.55f, 0.85f);
                arcs.Add((arc.Origin, arc.Ref, arc.Axis, arc.Radius, arc.MinDeg, arc.MaxDeg, color));
            }
            if (arcs.Count == 0) arcs = null;
        }
        if (showChain || showCones)
        {
            Vector3 target = CurrentIkTargetWorld();
            bool poleVisible = showChain && midNode >= 0;
            Vector3 pole = poleVisible ? CurrentIkPoleWorld() : default;
            renderer.SetIkChainOverlay(showChain ? diag.ChainPoints : null, showChain, target, poleVisible, pole, diag.Reach, arcs);
        }
        else renderer.SetIkChainOverlay(null, false, default, false, default, 0f, null);

        if (IkTrailToggle?.IsChecked == true && _session.TryGetIkTrail(endNode, 14, out var trail))
            renderer.SetIkTrail(trail);
        else renderer.SetIkTrail(null);

        if ((IkOnionIkToggle?.IsChecked == true || IkTrailToggle?.IsChecked == true) && _session.TryGetIkOnionKeyPoints(endNode, 2, out var onion))
            renderer.SetIkOnion(onion.Select(i => i.World).ToList());
        else renderer.SetIkOnion(null);

        if (IkMirrorLiveToggle?.IsChecked == true && _session.TryGetIkMirrorGhost(endNode, out var mirrorChain, out var mirrorTarget))
            renderer.SetIkMirror(mirrorChain, true, mirrorTarget);
        else renderer.SetIkMirror(null, false, default);

        var markers = new List<Vector3>();
        if (diag.CollisionPoint is Vector3 collision) markers.Add(collision);
        renderer.SetIkMarkers(markers.Count > 0 ? markers : null);

        if (IkContactToggle?.IsChecked == true)
        {
            var contact = _session.GetIkGroundContact(endNode);
            if (contact.HasGround && _session.TryGetWorkingWorldPosition(endNode, out var endPos))
            {
                int state = contact.State == "penetrating" ? 2 : contact.State == "float" ? 1 : 0;
                renderer.SetIkGroundMarker(true, contact.GroundY, endPos, state);
            }
            else renderer.SetIkGroundMarker(false, 0f, default, 0);
        }
        else renderer.SetIkGroundMarker(false, 0f, default, 0);
    }

    // ------------------------------------------------------------------ Handlers

    private void OnIkProChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingIk) return;
        if (ReferenceEquals(sender, IkTrailToggle)) UpdateGhosts();
        UpdatePreviewHandles();
    }

    private void OnIkProConfigChanged(object sender, RoutedEventArgs e)
    {
        // UpdateIkProUi sets the toggle states while refreshing the panel. Those events are not user edits:
        // do not solve, write keys or touch the rig from them.
        if (_updatingIk) return;
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode >= 0 && _session.TryGetIkLimb(endNode, out _) &&
            (ReferenceEquals(sender, IkSplineToggle) || ReferenceEquals(sender, IkSplineStretchToggle) ||
             ReferenceEquals(sender, IkMeshAvoidToggle) || ReferenceEquals(sender, IkGroundAutoToggle) ||
             ReferenceEquals(sender, IkGrabOrientToggle)))
        {
            SolveAndRefreshIk();
            UpdateIkProUi();
        }
    }

    private void OnIkProComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingIk) return;
        if (ReferenceEquals(sender, IkGrabCombo))
        {
            int index = IkGrabCombo.SelectedIndex;
            _ikGrabSelectedNode = index >= 0 && index < _ikPoleNodes.Count ? _ikPoleNodes[index] : -1;
            return;
        }
        if (ReferenceEquals(sender, IkConstraintTargetCombo))
        {
            int index = IkConstraintTargetCombo.SelectedIndex;
            _ikConstraintTargetNode = index >= 0 && index < _ikPoleNodes.Count ? _ikPoleNodes[index] : -1;
            return;
        }
        UpdatePreviewHandles();
    }

    private void OnIkProConfigLostFocus(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        UpdateIkProUi();
    }

    private void OnIkProConfigKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ReadIkControls();
            UpdateIkProUi();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateIkProUi();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    private void OnIkSwingApplyClick(object sender, RoutedEventArgs e)
    {
        int node = IkLimitTargetNode();
        if (node < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        if (!TryParseFloat(IkSwingBox.Text, out float swing) || !TryParseFloat(IkTwistMinBox.Text, out float twistMin) ||
            !TryParseFloat(IkTwistMaxBox.Text, out float twistMax))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.limitBad"));
            return;
        }
        _session.SetJointSwingTwist(node, swing, twistMin, twistMax);
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.swingApplied"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkPoleNumClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out _))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        if (!TryParseFloat(IkPoleAngleBox.Text, out float angle) || !TryParseFloat(IkPoleDistBox.Text, out float dist))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.limitBad"));
            return;
        }
        _session.SetIkLimbPoleNumeric(endNode, angle, dist, true);
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.poleNumeric"));
    }

    private void OnIkSnapToFkClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.SnapIkToFk(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.snapNone"));
            return;
        }
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.snapFk"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkSnapToIkClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.SnapFkToIk(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.snapNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.snapIk"));
    }

    private void OnIkKeyFkClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.KeyIkFkSwitch(endNode, false))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.snapNone"));
            return;
        }
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.keyFk"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkKeyIkClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.KeyIkFkSwitch(endNode, true))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.snapNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.keyIk"));
    }

    private void OnIkBlendCurveKeyClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out _))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        int mode = Math.Clamp(IkCurveModeCombo.SelectedIndex, 0, 3);
        TryParseFloat(IkCurveInBox.Text, out float inTan);
        TryParseFloat(IkCurveOutBox.Text, out float outTan);
        _session.KeyIkBlendCurve(endNode, mode, inTan, outTan);
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.curveKeyed"));
    }

    private void OnIkStretchKeyClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out var setup))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        _session.KeyIkLimbStretch(endNode, setup.StretchMax);
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.stretchKeyed"));
    }

    private void OnIkGrabClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out _))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        if (_ikGrabSelectedNode < 0)
        {
            _session.ClearIkLimbGrab(endNode);
            SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.grabCleared"));
            return;
        }
        bool orient = IkGrabOrientToggle.IsChecked == true;
        if (!_session.SetIkLimbGrabNode(endNode, _ikGrabSelectedNode, null, orient))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.grabNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.grabbed"));
    }

    private int _lastIkFrameSync = int.MinValue;

    /// <summary>On a frame change, attaches the IK handles to the animation: unkeyed targets, poles and splines
    /// follow the current bone pose without solving or writing keys; limbs with a keyed target at this frame
    /// are solved display-only toward the interpolated target.</summary>
    private void SyncIkHandlesToFrame()
    {
        if (_session == null || _previewScene == null) return;
        int frame = _session.CurrentFrame;
        if (frame == _lastIkFrameSync) return;
        _lastIkFrameSync = frame;
        if (!_session.HasIkLimbs) return;
        _ikPoleWorldSet = false;
        _session.IkPoleWorld = null;
        List<int>? keyedEnds = null;
        bool aligned = false;
        foreach (var pair in _session.IkLimbs.ToList())
        {
            if (pair.Value == null || !pair.Value.Enabled) continue;
            _session.AlignIkHandlesToPose(pair.Key);
            aligned = true;
            if (_session.TryGetIkTargetKeyAtFrame(pair.Key, frame, out _))
                (keyedEnds ??= new List<int>()).Add(pair.Key);
        }
        if (keyedEnds != null) _session.SolveIkLimbs(false, keyedEnds);
        if (!aligned) return;
        SetIkTargetBoxes(CurrentIkTargetWorld());
        MarkPreviewDirty();
        UpdatePreviewHandles();
    }

    private void OnIkTargetKeyClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out _))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.rigCopyNone"));
            return;
        }
        int frame = _session.CurrentFrame;
        Vector3 target = CurrentIkTargetWorld();
        if (!_session.SetIkTargetKey(endNode, frame, target))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.rigCopyNone"));
            return;
        }
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.F("yoink.editor.ik.status.targetKeyed", frame));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkTargetKeyDeleteClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        int frame = _session.CurrentFrame;
        if (endNode < 0 || !_session.RemoveIkTargetKey(endNode, frame))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.targetKeyNone"));
            return;
        }
        _lastIkFrameSync = int.MinValue;
        SyncIkHandlesToFrame();
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.F("yoink.editor.ik.status.targetKeyDeleted", frame));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkSplineCreateClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.CreateIkSplineFromPose(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.splineNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.splineCreated"));
    }

    private void OnIkPlantClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.PlantIkFoot(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.plantNone"));
            return;
        }
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.planted"));
        RefreshAll();
        UpdatePreviewHandles();
    }

    private void OnIkAddGroundClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        float groundY = 0f;
        if (endNode >= 0 && _session.TryGetWorkingWorldPosition(endNode, out var pos)) groundY = pos.Y;
        else if (_previewScene != null && !_previewScene.Bounds.IsEmpty) groundY = _previewScene.Bounds.Min.Y;
        _session.AddIkGroundPlane(groundY);
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.F("yoink.editor.ik.status.groundAdded", _session.IkGroundPlanes.Count, groundY));
        UpdatePreviewHandles();
    }

    private void OnIkClearGroundClick(object sender, RoutedEventArgs e)
    {
        _session.ClearIkGroundPlanes();
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.groundCleared"));
        UpdatePreviewHandles();
    }

    private void OnIkPoseSaveClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        SaveIkRigForCurrentClip();
        var record = _ikRigStore.Find(_ikRigKey);
        if (record == null)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.pose.none"));
            return;
        }
        string name = (IkPoseNameBox?.Text ?? "").Trim();
        if (name.Length == 0) name = "IK " + (_ikRigStore.PresetNames.Count + 1).ToString(CultureInfo.InvariantCulture);
        string tags = (IkPoseTagsBox?.Text ?? "").Trim();
        string thumb = BuildIkPoseThumbnail();
        _ikRigStore.SavePreset(name, record, tags, thumb);
        SetIkStatus(Loc.F("yoink.editor.ik.status.poseSaved", name));
    }

    private void OnIkPoseLibClick(object sender, RoutedEventArgs e)
    {
        var window = new IkPoseLibraryWindow(_ikRigStore, IkPoseSearchBox?.Text ?? "", name =>
        {
            var record = _ikRigStore.FindPreset(name);
            if (record == null) return;
            var report = ApplyIkRigRecordFull(record);
            _session.BeginEditGroup();
            _session.SolveIkLimbs();
            _session.EndEditGroup();
            SaveIkRigForCurrentClip();
            if (report.Missing.Count > 0)
            {
                string message = Loc.F("yoink.editor.ik.pose.missing", report.Missing.Count, string.Join(", ", report.Missing.Take(6)));
                SetIkStatus(message);
                MessageBox.Show(this, message, Loc.T("yoink.editor.ik.pose.lib.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else SetIkStatus(Loc.F("yoink.editor.ik.pose.loaded", name));
            RefreshAll();
            UpdatePreviewHandles();
        })
        { Owner = this };
        window.ShowDialog();
    }

    private sealed class IkRigApplyReport
    {
        public int Limbs { get; set; }
        public int Constraints { get; set; }
        public List<string> Missing { get; } = new();
    }

    private static string NormalizeIkBoneName(string? name)
    {
        string s = (name ?? "").Trim();
        int suffix = s.IndexOf("$AssimpFbx$", StringComparison.OrdinalIgnoreCase);
        if (suffix > 0) s = s[..suffix];
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char ch in s) if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    private static Vector3 IkVec3(float[]? a, Vector3 fallback) => IkRigStore.TryToVector(a, out var v) ? v : fallback;

    private static Quaternion IkQuat4(float[]? a, Quaternion fallback)
    {
        if (a == null || a.Length < 4) return fallback;
        if (!float.IsFinite(a[0]) || !float.IsFinite(a[1]) || !float.IsFinite(a[2]) || !float.IsFinite(a[3])) return fallback;
        var q = new Quaternion(a[0], a[1], a[2], a[3]);
        return q.LengthSquared() > 1e-10f ? Quaternion.Normalize(q) : fallback;
    }

    /// <summary>Applies a complete IK rig record (limbs, limits, swing-twist, constraints, ground planes and
    /// solver settings) to the session. Missing bones are mapped by normalized name (prefixes and separators
    /// ignored) and reported when no match exists.</summary>
    private IkRigApplyReport ApplyIkRigRecordFull(IkRigRecord record)
    {
        var report = new IkRigApplyReport();
        if (_previewScene == null || record == null) return report;
        int n = _previewScene.Nodes.Count;
        var exact = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var normalized = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < n; i++)
        {
            string name = _previewScene.Nodes[i].Name ?? "";
            if (name.Length > 0) exact.TryAdd(name, i);
            string norm = NormalizeIkBoneName(name);
            if (norm.Length > 0) normalized.TryAdd(norm, i);
        }
        int FindBone(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return -1;
            if (exact.TryGetValue(name, out int found)) return found;
            string norm = NormalizeIkBoneName(name);
            if (norm.Length == 0) return -1;
            if (normalized.TryGetValue(norm, out found)) return found;
            foreach (var pair in normalized)
            {
                if (pair.Key.EndsWith(norm, StringComparison.Ordinal) || norm.EndsWith(pair.Key, StringComparison.Ordinal) ||
                    pair.Key.Contains(norm, StringComparison.Ordinal) || norm.Contains(pair.Key, StringComparison.Ordinal))
                    return pair.Value;
            }
            return -1;
        }
        var setups = new Dictionary<int, AnimationEditSession.IkLimbSetup>();
        foreach (var limb in record.Limbs)
        {
            if (limb == null) continue;
            int node = FindBone(limb.Bone);
            if (node < 0)
            {
                if (!string.IsNullOrWhiteSpace(limb.Bone)) report.Missing.Add(limb.Bone);
                continue;
            }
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
                HipCompensation = Math.Clamp(limb.HipCompensation, 0f, 1f),
                PoleFollowsBody = limb.PoleFollowsBody,
                TargetFollowsBody = limb.TargetFollowsBody,
                PoleLocal = IkVec3(limb.PoleLocal, Vector3.Zero),
                TargetLocal = IkVec3(limb.TargetLocal, Vector3.Zero),
                UseSpline = limb.UseSpline,
                SplineStretch = limb.SplineStretch,
                SplineBones = Math.Clamp(limb.SplineBones <= 0 ? 4 : limb.SplineBones, 2, 8),
                HasGrab = limb.HasGrab,
                GrabLocal = IkVec3(limb.GrabLocal, Vector3.Zero),
                GrabOrientation = limb.GrabOrientation,
                GrabRotation = IkQuat4(limb.GrabRotation, Quaternion.Identity),
                AvoidMeshCollision = limb.AvoidMeshCollision,
                UsePoleNumeric = limb.UsePoleNumeric,
                PoleAngleDeg = limb.PoleAngleDeg,
                PoleDistance = limb.PoleDistance,
                AutoGroundPlane = limb.AutoGroundPlane,
                GroundPlaneIndex = limb.GroundPlaneIndex,
                HasAim = limb.HasAim,
                AimTarget = IkVec3(limb.AimTarget, Vector3.Zero),
                AimWeight = Math.Clamp(limb.AimWeight, 0f, 1f),
                RollDeg = limb.RollDeg,
                FootPlant = limb.FootPlant
            };
            if (limb.HasEndOrientation) setup.EndOrientation = IkQuat4(limb.EndOrientation, Quaternion.Identity);
            if (!string.IsNullOrEmpty(limb.PoleBone)) setup.PoleNode = FindBone(limb.PoleBone);
            if (!string.IsNullOrEmpty(limb.ToeBone)) setup.ToeNode = FindBone(limb.ToeBone);
            if (limb.HasGrab && !string.IsNullOrEmpty(limb.GrabBone))
            {
                int grabNode = FindBone(limb.GrabBone);
                if (grabNode >= 0) setup.GrabNode = grabNode;
                else { setup.HasGrab = false; report.Missing.Add(limb.GrabBone); }
            }
            if (limb.HasPole && IkRigStore.TryToVector(limb.Pole, out var pole))
            {
                setup.HasPole = true;
                setup.Pole = pole;
            }
            if (limb.SplinePoints != null && limb.SplinePoints.Length == 4)
            {
                var spline = new Vector3[4];
                bool splineOk = true;
                for (int i = 0; i < 4; i++)
                    if (!IkRigStore.TryToVector(limb.SplinePoints[i], out spline[i])) { splineOk = false; break; }
                if (splineOk) setup.SplinePoints = spline;
                else setup.UseSpline = false;
            }
            if (limb.BlendKeys != null)
                foreach (var key in limb.BlendKeys) setup.BlendKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
            if (limb.TargetKeys != null)
                foreach (var key in limb.TargetKeys)
                    if (IkRigStore.TryToVector(key.Value, out var keyTarget)) setup.TargetKeys[key.Key] = keyTarget;
            if (limb.BlendCurve != null)
                foreach (var key in limb.BlendCurve)
                    setup.BlendCurve[key.Frame] = new IkCurveKey { Value = Math.Clamp(key.Value, 0f, 1f), Mode = Math.Clamp(key.Mode, 0, 3), InTangent = key.InTangent, OutTangent = key.OutTangent };
            if (limb.StretchKeys != null)
                foreach (var key in limb.StretchKeys) setup.StretchKeys[key.Frame] = Math.Clamp(key.Value, 0f, 1f);
            if (!string.IsNullOrEmpty(limb.TargetAnchor) && limb.TargetFollowsBody)
            {
                int anchor = FindBone(limb.TargetAnchor);
                if (anchor >= 0) setup.TargetAnchorNode = anchor;
            }
            if (limb.PoleFollowsBody && !string.IsNullOrEmpty(limb.PoleAnchor))
            {
                int anchor = FindBone(limb.PoleAnchor);
                if (anchor >= 0) setup.PoleAnchorNode = anchor;
            }
            setups[node] = setup;
            report.Limbs++;
        }
        _session.ReplaceIkLimbs(setups);
        // Saved handles are world positions from another pose or frame. Put every target, pole and spline
        // control point on the current animation pose without moving bones, so handles match the limbs.
        foreach (var pair in _session.IkLimbs)
            if (pair.Value.Enabled) _session.AlignIkHandlesToPose(pair.Key, rebuildSpline: true);
        _lastIkFrameSync = int.MinValue;
        foreach (var limit in record.Limits)
        {
            if (limit == null) continue;
            int node = FindBone(limit.Bone);
            if (node < 0) { if (!string.IsNullOrWhiteSpace(limit.Bone)) report.Missing.Add(limit.Bone); continue; }
            if (IkRigStore.TryToVector(limit.MinDegrees, out var min) && IkRigStore.TryToVector(limit.MaxDegrees, out var max))
                _session.SetJointLimit(node, min, max);
            if (limit.HingeAxis >= 0) _session.SetJointHinge(node, limit.HingeAxis);
        }
        foreach (var st in record.SwingTwists)
        {
            if (st == null) continue;
            int node = FindBone(st.Bone);
            if (node < 0) { if (!string.IsNullOrWhiteSpace(st.Bone)) report.Missing.Add(st.Bone); continue; }
            _session.SetJointSwingTwist(node, st.SwingDeg, st.TwistMinDeg, st.TwistMaxDeg);
        }
        _session.SetIkGroundPlanes(record.GroundPlanes);
        _session.IkIterations = record.Iterations > 0 ? record.Iterations : 24;
        _session.IkTolerance = record.Tolerance > 0f ? record.Tolerance : 0.0005f;
        _session.ClearIkConstraints();
        foreach (var rec in record.Constraints)
        {
            if (rec == null) continue;
            int node = FindBone(rec.Bone);
            int targetNode = FindBone(rec.TargetBone);
            if (node < 0 || targetNode < 0)
            {
                if (node < 0 && !string.IsNullOrWhiteSpace(rec.Bone)) report.Missing.Add(rec.Bone);
                if (targetNode < 0 && !string.IsNullOrWhiteSpace(rec.TargetBone)) report.Missing.Add(rec.TargetBone);
                continue;
            }
            var kind = (IkConstraintKind)Math.Clamp(rec.Kind, 0, 3);
            if (!_session.AddIkConstraint(kind, node, targetNode, rec.Weight, out int index)) continue;
            var c = _session.IkConstraints[index];
            c.Enabled = rec.Enabled;
            c.HasChildOffset = rec.HasChildOffset;
            c.ChildOffsetPosition = IkVec3(rec.ChildOffsetPosition, Vector3.Zero);
            c.ChildOffsetRotation = IkQuat4(rec.ChildOffsetRotation, Quaternion.Identity);
            c.WeightKeys.Clear();
            if (rec.WeightKeys != null) foreach (var key in rec.WeightKeys) c.WeightKeys[key.Key] = Math.Clamp(key.Value, 0f, 1f);
            report.Constraints++;
        }
        return report;
    }

    /// <summary>Small stick-figure PNG (base64) of the current pose used as pose library thumbnail.</summary>
    private string BuildIkPoseThumbnail()
    {
        try
        {
            if (_previewScene == null || _session == null || _previewScene.Nodes.Count == 0) return "";
            int n = _previewScene.Nodes.Count;
            var pts = new Point[n];
            var ok = new bool[n];
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (!_session.TryGetWorkingWorldPosition(i, out var p)) continue;
                float y = -p.Y;
                pts[i] = new Point(p.X, y);
                ok[i] = true;
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            if (float.IsInfinity(minX)) return "";
            float w = MathF.Max(maxX - minX, 1e-4f), h = MathF.Max(maxY - minY, 1e-4f);
            const int size = 64;
            float scale = (size - 8f) / MathF.Max(w, h);
            float ox = 4f + (size - 8f - w * scale) * 0.5f, oy = 4f + (size - 8f - h * scale) * 0.5f;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x26)), null, new Rect(0, 0, size, size));
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x8E, 0xC5, 0xFF)), 1.4);
                pen.Freeze();
                Point Project(Point p) => new(ox + (p.X - minX) * scale, oy + (p.Y - minY) * scale);
                for (int i = 0; i < n; i++)
                {
                    if (!ok[i]) continue;
                    int parent = _previewScene.Nodes[i].Parent;
                    if (parent < 0 || parent >= n || !ok[parent]) continue;
                    dc.DrawLine(pen, Project(pts[parent]), Project(pts[i]));
                }
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return Convert.ToBase64String(stream.ToArray());
        }
        catch (Exception)
        {
            return "";
        }
    }

    // ------------------------------------------------------------------ Blender-style editor constraints

    private int FindActiveIkConstraint()
    {
        if (_activeBone < 0) return -1;
        for (int i = _session.IkConstraints.Count - 1; i >= 0; i--)
            if (_session.IkConstraints[i] is { } c && c.Node == _activeBone) return i;
        return -1;
    }

    private void OnIkConstraintAddClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        if (_activeBone < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.noBone"));
            return;
        }
        if (_ikConstraintTargetNode < 0 || _ikConstraintTargetNode == _activeBone)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.constraintNone"));
            return;
        }
        if (!TryParseFloat(IkConstraintWeightBox.Text, out float weight)) weight = 1f;
        var kind = (IkConstraintKind)Math.Clamp(IkConstraintKindCombo.SelectedIndex, 0, 3);
        if (!_session.AddIkConstraint(kind, _activeBone, _ikConstraintTargetNode, weight, out _))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.constraintNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.constraintAdded"));
    }

    private void OnIkConstraintRemoveClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        int index = FindActiveIkConstraint();
        if (index < 0 || !_session.RemoveIkConstraint(index))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.constraintNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.constraintRemoved"));
    }

    private void OnIkConstraintKeyClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        int index = FindActiveIkConstraint();
        if (index < 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.constraintNone"));
            return;
        }
        if (TryParseFloat(IkConstraintWeightBox.Text, out float weight)) _session.SetIkConstraintWeight(index, weight);
        _session.KeyIkConstraintWeight(index, _session.CurrentFrame);
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.constraintKeyed"));
    }

    private void OnIkConstraintOnChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingIk) return;
        int index = FindActiveIkConstraint();
        if (index < 0) return;
        _session.SetIkConstraintEnabled(index, IkConstraintOnToggle.IsChecked == true);
        SolveAndRefreshIk();
    }

    private void CommitIkConstraintWeight()
    {
        if (_updatingIk) return;
        int index = FindActiveIkConstraint();
        if (index < 0) return;
        if (!TryParseFloat(IkConstraintWeightBox.Text, out float weight)) return;
        _session.SetIkConstraintWeight(index, weight);
        SolveAndRefreshIk();
    }

    private void OnIkConstraintWeightCommit(object sender, RoutedEventArgs e) => CommitIkConstraintWeight();

    private void OnIkConstraintWeightKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitIkConstraintWeight();
            Sheet.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateIkProUi();
            Sheet.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Applies the mirrored IK rig after a target drag when the live mirror option is on.</summary>
    private void ApplyIkLiveMirrorAfterDrag()
    {
        if (IkMirrorLiveToggle?.IsChecked != true) return;
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.TryGetIkLimb(endNode, out _)) return;
        if (!_session.MirrorIkLimb(endNode)) return;
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        SaveIkRigForCurrentClip();
        SetIkStatus(Loc.T("yoink.editor.ik.status.rigMirrored"));
    }
}
