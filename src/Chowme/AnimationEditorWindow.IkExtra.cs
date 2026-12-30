using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>Advanced IK controls: diagnostics, clavicle and hip aids, end orientation, collision avoidance,
/// soft limits, live-record threshold, quick pole fix, automatic preset and hips squat.</summary>
public sealed partial class AnimationEditorWindow
{
    private void RefreshIkExtraLanguage()
    {
        if (IkCollisionToggle == null) return;
        IkCollisionText.Text = Loc.T("yoink.editor.ik.collision");
        ToolTipService.SetToolTip(IkCollisionToggle, Loc.T("yoink.editor.ik.collision.tip"));
        IkClavicleText.Text = Loc.T("yoink.editor.ik.clavicle");
        ToolTipService.SetToolTip(IkClavicleToggle, Loc.T("yoink.editor.ik.clavicle.tip"));
        IkHipCompText.Text = Loc.T("yoink.editor.ik.hipComp");
        ToolTipService.SetToolTip(IkHipCompToggle, Loc.T("yoink.editor.ik.hipComp.tip"));
        IkEndOrientText.Text = Loc.T("yoink.editor.ik.endOrient");
        ToolTipService.SetToolTip(IkEndOrientToggle, Loc.T("yoink.editor.ik.endOrient.tip"));
        IkGroundText.Text = Loc.T("yoink.editor.ik.ground");
        ToolTipService.SetToolTip(IkGroundToggle, Loc.T("yoink.editor.ik.ground.tip"));
        IkTargetBodyText.Text = Loc.T("yoink.editor.ik.targetBody");
        ToolTipService.SetToolTip(IkTargetBodyToggle, Loc.T("yoink.editor.ik.targetBody.tip"));
        IkBakeFromLabel.Text = Loc.T("yoink.editor.ik.bakeFrom");
        ToolTipService.SetToolTip(IkBakeFromBox, Loc.T("yoink.editor.ik.bakeFrom.tip"));
        IkBakeToLabel.Text = Loc.T("yoink.editor.ik.bakeTo");
        ToolTipService.SetToolTip(IkBakeToBox, Loc.T("yoink.editor.ik.bakeTo.tip"));
        IkLimbChainLabel.Text = Loc.T("yoink.editor.ik.limbChain");
        ToolTipService.SetToolTip(IkLimbChainBox, Loc.T("yoink.editor.ik.limbChain.tip"));
        IkSoftLabel.Text = Loc.T("yoink.editor.ik.soft");
        ToolTipService.SetToolTip(IkSoftBox, Loc.T("yoink.editor.ik.soft.tip"));
        IkRecordLabel.Text = Loc.T("yoink.editor.ik.record");
        ToolTipService.SetToolTip(IkRecordBox, Loc.T("yoink.editor.ik.record.tip"));
        IkAutoFixText.Text = Loc.T("yoink.editor.ik.autoFix");
        ToolTipService.SetToolTip(IkAutoFixButton, Loc.T("yoink.editor.ik.autoFix.tip"));
        IkAutoPresetText.Text = Loc.T("yoink.editor.ik.autoPreset");
        ToolTipService.SetToolTip(IkAutoPresetButton, Loc.T("yoink.editor.ik.autoPreset.tip"));
        IkHipDownText.Text = Loc.T("yoink.editor.ik.hipDown");
        ToolTipService.SetToolTip(IkHipDownButton, Loc.T("yoink.editor.ik.hipDown.tip"));
        IkHipUpText.Text = Loc.T("yoink.editor.ik.hipUp");
        ToolTipService.SetToolTip(IkHipUpButton, Loc.T("yoink.editor.ik.hipUp.tip"));
    }

    private static bool TryParseFloat(string? text, out float value)
    {
        value = 0f;
        return float.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    private void ReadIkExtraControls(int limbEnd)
    {
        if (_updatingIk) return;
        if (TryParseFloat(IkRecordBox?.Text, out float record)) _session.IkRecordThresholdDeg = record;
        if (limbEnd < 0 || !_session.TryGetIkLimb(limbEnd, out var setup)) return;
        if (int.TryParse((IkLimbChainBox?.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int chain))
            _session.SetIkLimbChainLength(limbEnd, chain);
        bool collision = IkCollisionToggle?.IsChecked == true;
        if (setup.AvoidBodyCollision != collision) _session.SetIkLimbAvoidCollision(limbEnd, collision);
        bool clavicle = IkClavicleToggle?.IsChecked == true;
        if (clavicle != (setup.ClavicleAssist > 1e-4f)) _session.SetIkLimbClavicleAssist(limbEnd, clavicle ? 0.6f : 0f, 0.85f);
        bool hipComp = IkHipCompToggle?.IsChecked == true;
        if (hipComp != (setup.HipCompensation > 1e-4f)) _session.SetIkLimbHipCompensation(limbEnd, hipComp ? 0.35f : 0f);
        bool endOrient = IkEndOrientToggle?.IsChecked == true;
        if (endOrient && !setup.HasEndOrientation) _session.SetIkLimbEndOrientation(limbEnd, true, null, 1f);
        else if (!endOrient && setup.HasEndOrientation) _session.SetIkLimbEndOrientation(limbEnd, false);
        bool targetBody = IkTargetBodyToggle?.IsChecked == true;
        if (targetBody != setup.TargetFollowsBody) _session.SetIkLimbTargetFollowsBody(limbEnd, targetBody);
        bool ground = IkGroundToggle?.IsChecked == true;
        if (ground && !setup.HasGroundPlane)
        {
            Vector3 groundY = setup.Target;
            if (_session.TryGetWorkingWorldPosition(limbEnd, out var endPos)) groundY = endPos;
            _session.SetIkLimbGroundPlane(limbEnd, true, groundY.Y);
        }
        else if (!ground && setup.HasGroundPlane) _session.SetIkLimbGroundPlane(limbEnd, false);
        if (TryParseFloat(IkSoftBox?.Text, out float soft) && MathF.Abs(setup.SoftLimitDeg - Math.Clamp(soft, 0f, 30f)) > 1e-3f)
            _session.SetIkLimbSoftLimit(limbEnd, soft);
    }

    private void UpdateIkExtraUi()
    {
        if (IkDiagText == null) return;
        ResolveIkTarget(out int endNode, out _);
        AnimationEditSession.IkLimbSetup? setup = null;
        bool has = endNode >= 0 && _session.TryGetIkLimb(endNode, out var found) && (setup = found) != null;
        _updatingIk = true;
        try
        {
            IkCollisionToggle.IsEnabled = has;
            IkClavicleToggle.IsEnabled = has;
            IkHipCompToggle.IsEnabled = has;
            IkEndOrientToggle.IsEnabled = has;
            IkGroundToggle.IsEnabled = has;
            IkTargetBodyToggle.IsEnabled = has;
            IkLimbChainBox.IsEnabled = has;
            IkSoftBox.IsEnabled = has;
            IkAutoFixButton.IsEnabled = has;
            IkCollisionToggle.IsChecked = has && setup!.AvoidBodyCollision;
            IkClavicleToggle.IsChecked = has && setup!.ClavicleAssist > 1e-4f;
            IkHipCompToggle.IsChecked = has && setup!.HipCompensation > 1e-4f;
            IkEndOrientToggle.IsChecked = has && setup!.HasEndOrientation;
            IkGroundToggle.IsChecked = has && setup!.HasGroundPlane;
            IkTargetBodyToggle.IsChecked = has && setup!.TargetFollowsBody;
            IkLimbChainBox.Text = has ? setup!.ChainLengthOverride.ToString(CultureInfo.InvariantCulture) : "0";
            IkSoftBox.Text = has ? setup!.SoftLimitDeg.ToString("0.#", CultureInfo.InvariantCulture) : "0";
            IkRecordBox.Text = _session.IkRecordThresholdDeg.ToString("0.#", CultureInfo.InvariantCulture);
        }
        finally { _updatingIk = false; }
        if (!has)
        {
            IkDiagText.Text = Loc.T("yoink.editor.ik.diag.none");
            return;
        }
        var diag = _session.GetIkLimbDiagnostics(endNode);
        string text = Loc.F("yoink.editor.ik.diag.summary",
            diag.ElbowFlexDeg, diag.Reach, diag.TargetDistance, diag.EndError, diag.StretchPercent);
        if (diag.Warnings.Count > 0)
        {
            var parts = new List<string>();
            foreach (string code in diag.Warnings) parts.Add(Loc.T("yoink.editor.ik.diag.warn." + code));
            text += " " + Loc.F("yoink.editor.ik.diag.warnings", string.Join(", ", parts));
        }
        text += " " + Loc.F("yoink.editor.ik.diag.solver", _session.LastIkIterations,
            _session.LastIkSolveMs, _session.IkCacheHits, _session.IkCacheMisses, _session.LastIkResidual);
        IkDiagText.Text = text;
    }

    private void SolveAndRefreshIk(string? status = null)
    {
        _session.BeginEditGroup();
        _session.SolveIkLimbs();
        _session.EndEditGroup();
        SaveIkRigForCurrentClip();
        RefreshAll();
        UpdatePreviewHandles();
        if (status != null) SetIkStatus(status);
    }

    private void OnIkAutoFixClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        if (endNode < 0 || !_session.AutoCorrectIkPole(endNode))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.fixNone"));
            return;
        }
        SolveAndRefreshIk(Loc.T("yoink.editor.ik.status.fixed"));
    }

    private void OnIkAutoPresetClick(object sender, RoutedEventArgs e)
    {
        ReadIkControls();
        if (_previewScene == null || _humanoid.Count == 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.presetNoRig"));
            return;
        }
        var record = new IkRigRecord();
        var setups = new Dictionary<int, AnimationEditSession.IkLimbSetup>();
        foreach (var pair in _humanoid)
        {
            bool isHand = pair.Key == HumanBoneId.LeftHand || pair.Key == HumanBoneId.RightHand;
            bool isFoot = pair.Key == HumanBoneId.LeftFoot || pair.Key == HumanBoneId.RightFoot;
            if (!isHand && !isFoot) continue;
            int node = pair.Value;
            if (node < 0 || node >= _previewScene.Nodes.Count) continue;
            if (!_session.TryGetWorkingWorldPosition(node, out var pos)) continue;
            string boneName = _previewScene.Nodes[node].Name ?? "";
            var limb = new IkRigLimbRecord
            {
                Bone = boneName,
                Target = IkRigStore.ToArray(pos),
                Blend = 1f,
                ChainLengthOverride = isFoot ? 2 : 2,
                AvoidCollision = isHand,
                SoftLimitDeg = 8f,
                ClavicleAssist = isHand ? 0.6f : 0f,
                ClavicleThreshold = 0.85f,
                HipCompensation = isHand ? 0.25f : 0f,
                FootRoll = isFoot,
                FollowRootMotion = isFoot,
                HasGroundPlane = isFoot,
                GroundY = pos.Y
            };
            record.Limbs.Add(limb);
            var setup = new AnimationEditSession.IkLimbSetup
            {
                Enabled = true,
                Target = pos,
                Blend = 1f,
                ChainLengthOverride = 2,
                AvoidBodyCollision = isHand,
                SoftLimitDeg = 8f,
                ClavicleAssist = isHand ? 0.6f : 0f,
                ClavicleThreshold = 0.85f,
                HipCompensation = isHand ? 0.25f : 0f,
                FootRoll = isFoot,
                FollowRootMotion = isFoot,
                HasGroundPlane = isFoot,
                GroundY = pos.Y
            };
            setups[node] = setup;
        }
        if (record.Limbs.Count == 0)
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.presetNoRig"));
            return;
        }
        _ikRigStore.SavePreset("Auto", record);
        _session.ReplaceIkLimbs(setups);
        SolveAndRefreshIk(Loc.F("yoink.editor.ik.status.presetCreated", record.Limbs.Count));
    }

    private void OnIkHipDownClick(object sender, RoutedEventArgs e) => ShiftHipsIk(-1f);

    private void OnIkHipUpClick(object sender, RoutedEventArgs e) => ShiftHipsIk(1f);

    private void ShiftHipsIk(float direction)
    {
        ReadIkControls();
        ResolveIkTarget(out int endNode, out _);
        float step = 0.03f;
        if (endNode >= 0)
        {
            var diag = _session.GetIkLimbDiagnostics(endNode);
            if (diag.HasLimb && diag.Reach > 1e-4f) step = diag.Reach * 0.05f;
        }
        if (!_session.ShiftHipsForIk(direction * step))
        {
            SetIkStatus(Loc.T("yoink.editor.ik.status.hipsNone"));
            return;
        }
        SaveIkRigForCurrentClip();
        RefreshAll();
        UpdatePreviewHandles();
        SetIkStatus(Loc.T(direction < 0 ? "yoink.editor.ik.status.hipsDown" : "yoink.editor.ik.status.hipsUp"));
    }
}
