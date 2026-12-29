using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>Accepted improvements 1 to 20 of the Animation Editor: auto-key thresholds, bone sets and locks,
/// cross-model pose paste, hand templates, elastic IK, foot roll, ground penetration, curve tools, curve mirror,
/// FPS resample, loop close, validation rules, X-ray and follow camera, live recording, several audio tracks and
/// preview export (contact sheet PNG and GIF).</summary>
public partial class AnimationEditorWindow
{
    private sealed class EditorAudioTrack
    {
        public string Path = "";
        public string Name = "";
        public double Duration;
        public float[] Peaks = Array.Empty<float>();
        public MediaPlayer? Player;
    }

    private readonly List<EditorAudioTrack> _audioTracks = new();
    private readonly Dictionary<string, List<string>> _ideaBoneSets = new(StringComparer.OrdinalIgnoreCase);
    private bool _ideaXRay = true;
    private bool _ideaFollowBone;
    private bool _ideaLiveRecord;
    private bool _ideaUpdating;
    private string _ideaNoisePending = "";

    private void InitializeIdeas()
    {
        LoadBoneSets();
        _ideaUpdating = true;
        try
        {
            if (IdeaHandCombo != null)
                IdeaHandCombo.ItemsSource = new[]
                {
                    Loc.T("yoink.editor.ideas.hand.open"), Loc.T("yoink.editor.ideas.hand.fist"),
                    Loc.T("yoink.editor.ideas.hand.relaxed"), Loc.T("yoink.editor.ideas.hand.point"),
                    Loc.T("yoink.editor.ideas.hand.peace")
                };
            if (IdeaHandCombo != null) IdeaHandCombo.SelectedIndex = 1;
            if (IdeaFpsCombo != null)
            {
                IdeaFpsCombo.ItemsSource = new[] { "24", "30", "60" };
                double fps = _session.Fps;
                IdeaFpsCombo.SelectedIndex = Math.Abs(fps - 24) < 0.5 ? 0 : Math.Abs(fps - 60) < 0.5 ? 2 : 1;
            }
            if (IdeaXRayToggle != null) IdeaXRayToggle.IsChecked = _ideaXRay;
        }
        finally { _ideaUpdating = false; }
        RefreshBoneSetCombo();
        RefreshIdeasLanguage();
        RefreshIdeasUi();
    }

    private void RefreshIdeasLanguage()
    {
        if (IdeaCardTitle == null) return;
        IdeaCardTitle.Text = Loc.T("yoink.editor.ideas.title");
        IdeaCardHint.Text = Loc.T("yoink.editor.ideas.hint");
        IdeaAutoKeyLabel.Text = Loc.T("yoink.editor.ideas.autokey");
        IdeaAutoKeyAngleLabel.Text = Loc.T("yoink.editor.ideas.autokey.angle");
        IdeaAutoKeyDistLabel.Text = Loc.T("yoink.editor.ideas.autokey.dist");
        IdeaApplyAutoKeyText.Text = Loc.T("yoink.editor.ideas.autokey.apply");
        ToolTipService.SetToolTip(IdeaAutoKeyAngleBox, Loc.T("yoink.editor.ideas.autokey.angle.tip"));
        ToolTipService.SetToolTip(IdeaAutoKeyDistBox, Loc.T("yoink.editor.ideas.autokey.dist.tip"));
        ToolTipService.SetToolTip(IdeaApplyAutoKeyButton, Loc.T("yoink.editor.ideas.autokey.apply.tip"));
        IdeaBoneSetLabel.Text = Loc.T("yoink.editor.ideas.sets");
        IdeaBoneSetSaveText.Text = Loc.T("yoink.editor.ideas.sets.save");
        IdeaBoneSetApplyText.Text = Loc.T("yoink.editor.ideas.sets.apply");
        IdeaBoneSetDeleteText.Text = Loc.T("yoink.editor.ideas.sets.delete");
        IdeaLockLabel.Text = Loc.T("yoink.editor.ideas.locks");
        IdeaLockBoneText.Text = Loc.T("yoink.editor.ideas.locks.bone");
        IdeaLockChannelText.Text = Loc.T("yoink.editor.ideas.locks.channel");
        IdeaClearLocksText.Text = Loc.T("yoink.editor.ideas.locks.clear");
        IdeaCopyPoseNameText.Text = Loc.T("yoink.editor.ideas.pose.copy");
        IdeaPastePoseNameText.Text = Loc.T("yoink.editor.ideas.pose.paste");
        Topic(IdeaCopyPoseNameButton, "yoink.editor.ideas.pose.copy.tip");
        Topic(IdeaPastePoseNameButton, "yoink.editor.ideas.pose.paste.tip");
        IdeaHandLabel.Text = Loc.T("yoink.editor.ideas.hand");
        IdeaHandApplyText.Text = Loc.T("yoink.editor.ideas.hand.apply");
        ToolTipService.SetToolTip(IdeaHandProgressBox, Loc.T("yoink.editor.ideas.hand.progress.tip"));
        ToolTipService.SetToolTip(IdeaHandApplyButton, Loc.T("yoink.editor.ideas.hand.apply.tip"));
        IdeaFootRollText.Text = Loc.T("yoink.editor.ideas.footRoll");
        Topic(IdeaFootRollButton, "yoink.editor.ideas.footRoll.tip");
        IdeaPenetrationText.Text = Loc.T("yoink.editor.ideas.penetration");
        Topic(IdeaPenetrationButton, "yoink.editor.ideas.penetration.tip");
        IdeaClampLabel.Text = Loc.T("yoink.editor.ideas.clamp");
        IdeaClampText.Text = Loc.T("yoink.editor.ideas.clamp.apply");
        IdeaSmoothLabel.Text = Loc.T("yoink.editor.ideas.smooth");
        IdeaSmoothText.Text = Loc.T("yoink.editor.ideas.smooth.apply");
        IdeaNoiseText.Text = Loc.T("yoink.editor.ideas.noise");
        IdeaMirrorCurveText.Text = Loc.T("yoink.editor.ideas.mirrorCurve");
        Topic(IdeaClampButton, "yoink.editor.ideas.clamp.tip");
        Topic(IdeaSmoothButton, "yoink.editor.ideas.smooth.tip");
        Topic(IdeaNoiseButton, "yoink.editor.ideas.noise.tip");
        Topic(IdeaMirrorCurveButton, "yoink.editor.ideas.mirrorCurve.tip");
        IdeaClipToolsLabel.Text = Loc.T("yoink.editor.ideas.clipTools");
        IdeaResampleFpsText.Text = Loc.T("yoink.editor.ideas.fps");
        Topic(IdeaResampleFpsButton, "yoink.editor.ideas.fps.tip");
        IdeaCloseLoopText.Text = Loc.T("yoink.editor.ideas.closeLoop");
        Topic(IdeaCloseLoopButton, "yoink.editor.ideas.closeLoop.tip");
        IdeaRuleDurationLabel.Text = Loc.T("yoink.editor.ideas.rule.duration");
        IdeaRuleKeysLabel.Text = Loc.T("yoink.editor.ideas.rule.keys");
        IdeaRuleJumpLabel.Text = Loc.T("yoink.editor.ideas.rule.jump");
        IdeaRuleDriftLabel.Text = Loc.T("yoink.editor.ideas.rule.drift");
        IdeaValidateText.Text = Loc.T("yoink.editor.ideas.validate");
        Topic(IdeaValidateButton, "yoink.editor.ideas.validate.tip");
        IdeaXRayText.Text = Loc.T("yoink.editor.ideas.xray");
        Topic(IdeaXRayToggle, "yoink.editor.ideas.xray.tip");
        IdeaFollowBoneText.Text = Loc.T("yoink.editor.ideas.follow");
        Topic(IdeaFollowBoneToggle, "yoink.editor.ideas.follow.tip");
        IdeaAutoFrameText.Text = Loc.T("yoink.editor.ideas.frame");
        Topic(IdeaAutoFrameButton, "yoink.editor.ideas.frame.tip");
        IdeaLiveRecordText.Text = Loc.T("yoink.editor.ideas.liveRecord");
        Topic(IdeaLiveRecordToggle, "yoink.editor.ideas.liveRecord.tip");
        IdeaContactSheetText.Text = Loc.T("yoink.editor.ideas.contactSheet");
        IdeaGifText.Text = Loc.T("yoink.editor.ideas.gif");
        Topic(IdeaContactSheetButton, "yoink.editor.ideas.contactSheet.tip");
        Topic(IdeaGifButton, "yoink.editor.ideas.gif.tip");
        RefreshAudioInfoText();
    }

    private static void Topic(DependencyObject element, string key)
    {
        if (element != null) ToolTipService.SetToolTip(element, Loc.T(key));
    }

    private void RefreshIdeasUi()
    {
        if (IdeaLockInfoText == null || _session == null) return;
        IdeaLockInfoText.Text = Loc.F("yoink.editor.ideas.locks.count", _session.LockedNodeCount, _session.LockedChannelCount);
        RefreshBoneSetCombo();
    }

    private static float IdeaFloat(TextBox? box, float fallback)
    {
        if (box != null && float.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value))
            return value;
        return fallback;
    }

    private static int IdeaInt(TextBox? box, int fallback)
    {
        if (box != null && int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            return value;
        return fallback;
    }

    // ------------------------------------------------------------------ 1. Auto-key thresholds

    private void OnIdeaApplyAutoKeyClick(object sender, RoutedEventArgs e)
    {
        float angle = Math.Clamp(IdeaFloat(IdeaAutoKeyAngleBox, 0f), 0f, 180f);
        float distance = Math.Max(0f, IdeaFloat(IdeaAutoKeyDistBox, 0f));
        _session.AutoKeyMinAngleDeg = angle;
        _session.AutoKeyMinDistance = distance;
        IdeaAutoKeyAngleBox.Text = angle.ToString("0.##", CultureInfo.InvariantCulture);
        IdeaAutoKeyDistBox.Text = distance.ToString("0.###", CultureInfo.InvariantCulture);
        SetStationMessage(Loc.F("yoink.editor.ideas.autokey.done", angle, distance));
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ 2. Named bone sets

    private void LoadBoneSets()
    {
        _ideaBoneSets.Clear();
        try
        {
            if (!string.IsNullOrWhiteSpace(_appSettings.AnimationEditorBoneSetsJson))
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(_appSettings.AnimationEditorBoneSetsJson);
                if (map != null)
                    foreach (var pair in map)
                        if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value != null)
                            _ideaBoneSets[pair.Key] = pair.Value.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
        catch (Exception) { /* corrupt settings fall back to empty sets */ }
    }

    private void SaveBoneSets()
    {
        try
        {
            _appSettings.AnimationEditorBoneSetsJson = JsonSerializer.Serialize(_ideaBoneSets);
            _appSettings.Save();
        }
        catch (Exception) { /* settings save is best effort */ }
    }

    private void RefreshBoneSetCombo()
    {
        if (IdeaBoneSetCombo == null) return;
        string? current = IdeaBoneSetCombo.SelectedItem as string;
        var names = _ideaBoneSets.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        bool updating = _ideaUpdating;
        _ideaUpdating = true;
        try
        {
            IdeaBoneSetCombo.ItemsSource = names;
            IdeaBoneSetCombo.SelectedIndex = current != null && names.Contains(current) ? names.IndexOf(current) : names.Count > 0 ? 0 : -1;
        }
        finally { _ideaUpdating = updating; }
    }

    private string? ActiveNodeName()
    {
        int node = StationActiveNode();
        if (_previewScene == null || node < 0 || node >= _previewScene.Nodes.Count) return null;
        string name = _previewScene.Nodes[node].Name ?? "";
        return name.Length > 0 ? name : null;
    }

    private void OnIdeaBoneSetSaveClick(object sender, RoutedEventArgs e)
    {
        string name = (IdeaBoneSetNameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.sets.noname"));
            RefreshStationUi();
            return;
        }
        var bones = new List<string>();
        if (_previewScene != null)
        {
            foreach (int rowIndex in _selectedPropertyRows)
            {
                if (rowIndex < 0 || rowIndex >= _rows.Count) continue;
                int node = _rows[rowIndex].NodeIndex;
                if (node < 0 || node >= _previewScene.Nodes.Count) continue;
                string boneName = _previewScene.Nodes[node].Name ?? "";
                if (boneName.Length > 0 && !bones.Contains(boneName, StringComparer.OrdinalIgnoreCase)) bones.Add(boneName);
            }
            if (bones.Count == 0)
            {
                int node = StationActiveNode();
                if (node >= 0 && node < _previewScene.Nodes.Count)
                {
                    string boneName = _previewScene.Nodes[node].Name ?? "";
                    if (boneName.Length > 0) bones.Add(boneName);
                }
            }
        }
        if (bones.Count == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.sets.nobones"));
            RefreshStationUi();
            return;
        }
        _ideaBoneSets[name] = bones;
        SaveBoneSets();
        RefreshBoneSetCombo();
        IdeaBoneSetCombo.SelectedItem = name;
        SetStationMessage(Loc.F("yoink.editor.ideas.sets.saved", name, bones.Count));
        RefreshStationUi();
    }

    private void OnIdeaBoneSetApplyClick(object sender, RoutedEventArgs e)
    {
        if (IdeaBoneSetCombo.SelectedItem is not string name || !_ideaBoneSets.TryGetValue(name, out var bones) || _previewScene == null)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.sets.none"));
            RefreshStationUi();
            return;
        }
        var wanted = new HashSet<string>(bones, StringComparer.OrdinalIgnoreCase);
        _selectedPropertyRows.Clear();
        _curveRowIndex = -1;
        int firstNode = -1;
        for (int i = 0; i < _rows.Count; i++)
        {
            int node = _rows[i].NodeIndex;
            if (node < 0 || node >= _previewScene.Nodes.Count) continue;
            string boneName = _previewScene.Nodes[node].Name ?? "";
            if (!wanted.Contains(boneName)) continue;
            if (_curveRowIndex < 0) _curveRowIndex = i;
            if (firstNode < 0) firstNode = node;
            _selectedPropertyRows.Add(i);
        }
        if (_selectedPropertyRows.Count == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.sets.noMatch"));
            RefreshStationUi();
            return;
        }
        _pickedBone = firstNode;
        _ikTargetSelected = false;
        RefreshAll();
        Sheet.Refresh();
        Curve.Refresh();
        UpdatePreviewHandles();
        SetStationMessage(Loc.F("yoink.editor.ideas.sets.applied", name, _selectedPropertyRows.Count));
        RefreshStationUi();
    }

    private void OnIdeaBoneSetDeleteClick(object sender, RoutedEventArgs e)
    {
        if (IdeaBoneSetCombo.SelectedItem is not string name || !_ideaBoneSets.Remove(name)) return;
        SaveBoneSets();
        RefreshBoneSetCombo();
        SetStationMessage(Loc.F("yoink.editor.ideas.sets.deleted", name));
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ 3. Locks

    private void OnIdeaLockBoneClick(object sender, RoutedEventArgs e)
    {
        int node = StationActiveNode();
        if (node < 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.locks.noBone"));
            RefreshStationUi();
            return;
        }
        _session.SetNodeLocked(node, true);
        string name = _previewScene != null && node < _previewScene.Nodes.Count ? _previewScene.Nodes[node].Name ?? "" : "#" + node;
        SetStationMessage(Loc.F("yoink.editor.ideas.locks.boneDone", name));
        RefreshIdeasUi();
        RefreshStationUi();
    }

    private void OnIdeaLockChannelClick(object sender, RoutedEventArgs e)
    {
        if (_curveRowIndex < 0 || _curveRowIndex >= _rows.Count)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.locks.noChannel"));
            RefreshStationUi();
            return;
        }
        var row = _rows[_curveRowIndex];
        _session.SetChannelLocked(row.NodeIndex, row.Kind, true);
        SetStationMessage(Loc.F("yoink.editor.ideas.locks.channelDone", row.NodeName));
        RefreshIdeasUi();
        RefreshStationUi();
    }

    private void OnIdeaClearLocksClick(object sender, RoutedEventArgs e)
    {
        int cleared = _session.ClearLocks();
        SetStationMessage(Loc.F("yoink.editor.ideas.locks.cleared", cleared));
        RefreshIdeasUi();
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ 4. Pose copy and paste between models

    private void OnIdeaCopyPoseNameClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string json = _session.ExportPoseByName();
            Clipboard.SetDataObject(json, true);
            SetStationMessage(Loc.T("yoink.editor.ideas.pose.copied"));
        }
        catch (Exception)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.pose.clipboardError"));
        }
        RefreshStationUi();
    }

    private void OnIdeaPastePoseNameClick(object sender, RoutedEventArgs e)
    {
        string json = "";
        try { json = Clipboard.GetText(); }
        catch (Exception) { json = ""; }
        int changed = _session.PastePoseByName(json, 1f, false);
        SetStationMessage(changed > 0 ? Loc.F("yoink.editor.ideas.pose.pasted", changed) : Loc.T("yoink.editor.ideas.pose.pasteNone"));
        if (changed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ 5. Hand pose templates

    private void OnIdeaHandApplyClick(object sender, RoutedEventArgs e)
    {
        int index = Math.Clamp(IdeaHandCombo.SelectedIndex, 0, 4);
        var template = (HandPoseTemplate)index;
        float progress = Math.Clamp(IdeaFloat(IdeaHandProgressBox, 1f), 0f, 1f);
        int handNode = -1;
        int active = StationActiveNode();
        if (_previewScene != null && active >= 0 && active < _previewScene.Nodes.Count)
        {
            string lower = (_previewScene.Nodes[active].Name ?? "").ToLowerInvariant();
            if (lower.Contains("hand") || lower.Contains("wrist") || lower.Contains("mano") || lower.Contains("手首")) handNode = active;
        }
        int changed = _session.ApplyHandPoseTemplate(template, progress, handNode);
        SetStationMessage(changed > 0 ? Loc.F("yoink.editor.ideas.hand.done", changed) : Loc.T("yoink.editor.ideas.hand.none"));
        if (changed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ 7. Foot roll and 8. penetration

    private void OnIdeaFootRollClick(object sender, RoutedEventArgs e)
    {
        int keyed = _session.AutoFootRoll(GroundYValue());
        UpdateFootContacts();
        SetStationMessage(keyed > 0 ? Loc.F("yoink.editor.ideas.footRoll.done", keyed) : Loc.T("yoink.editor.ideas.footRoll.none"));
        if (keyed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    private void OnIdeaPenetrationClick(object sender, RoutedEventArgs e)
    {
        float groundY = GroundYValue();
        var hits = _session.DetectGroundPenetration(groundY);
        if (hits.Count == 0)
        {
            _session.ClearValidationMarks();
            IdeaValidationInfoText.Text = "";
            SetStationMessage(Loc.T("yoink.editor.ideas.penetration.none"));
            Sheet.Refresh();
            RefreshStationUi();
            return;
        }
        var marks = new List<ValidationMark>();
        var seenFrames = new HashSet<int>();
        float worst = 0f;
        foreach (var hit in hits)
        {
            if (hit.Depth > worst) worst = hit.Depth;
            if (!seenFrames.Add(hit.Frame)) continue;
            var first = hits.First(h => h.Frame == hit.Frame);
            marks.Add(new ValidationMark { Frame = hit.Frame, Label = $"{first.Name} {first.Depth:0.###}" });
        }
        _session.SetValidationMarks(marks.Take(200));
        int frames = seenFrames.Count;
        string message = Loc.F("yoink.editor.ideas.penetration.found", frames, worst);
        IdeaValidationInfoText.Text = message;
        SetStationMessage(message);
        Sheet.Refresh();
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ 9 and 10. Curve tools

    private List<AnimationKeyRef> IdeaCurveTargets()
    {
        var targets = _session.SelectedKeys.ToList();
        if (targets.Count == 0 && _curveRowIndex >= 0 && _curveRowIndex < _rows.Count)
        {
            var row = _rows[_curveRowIndex];
            targets = _session.RowKeyRefs(row.NodeIndex, row.Kind).ToList();
        }
        return targets;
    }

    private void OnIdeaClampClick(object sender, RoutedEventArgs e)
    {
        float min = IdeaFloat(IdeaClampMinBox, -1f);
        float max = IdeaFloat(IdeaClampMaxBox, 1f);
        var targets = IdeaCurveTargets();
        int changed = _session.ClampKeys(targets, min, max);
        SetStationMessage(targets.Count == 0 ? Loc.T("yoink.editor.ideas.needKeys") : changed > 0 ? Loc.F("yoink.editor.ideas.clamp.done", changed) : Loc.T("yoink.editor.ideas.clamp.none"));
        if (changed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    private void OnIdeaSmoothClick(object sender, RoutedEventArgs e)
    {
        float strength = Math.Clamp(IdeaFloat(IdeaSmoothStrengthBox, 0.5f), 0f, 1f);
        var targets = IdeaCurveTargets();
        int changed = _session.SmoothKeys(targets, strength, 2);
        SetStationMessage(targets.Count == 0 ? Loc.T("yoink.editor.ideas.needKeys") : changed > 0 ? Loc.F("yoink.editor.ideas.smooth.done", changed) : Loc.T("yoink.editor.ideas.smooth.none"));
        if (changed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    private void OnIdeaNoiseClick(object sender, RoutedEventArgs e)
    {
        float strength = Math.Clamp(IdeaFloat(IdeaSmoothStrengthBox, 0.5f), 0f, 1f);
        var targets = IdeaCurveTargets();
        if (targets.Count == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.needKeys"));
            RefreshStationUi();
            return;
        }
        string token = $"{strength:0.###}|{targets.Count}|{_session.CurrentFrame}|{_session.Animation.Name}";
        if (token != _ideaNoisePending)
        {
            var (changed, maxDelta) = _session.PreviewNoiseFilter(targets, strength);
            if (changed == 0)
            {
                _ideaNoisePending = "";
                SetStationMessage(Loc.T("yoink.editor.ideas.noise.none"));
            }
            else
            {
                _ideaNoisePending = token;
                SetStationMessage(Loc.F("yoink.editor.ideas.noise.preview", changed, maxDelta));
            }
            RefreshStationUi();
            return;
        }
        _ideaNoisePending = "";
        int applied = _session.FilterNoiseKeys(targets, strength);
        SetStationMessage(applied > 0 ? Loc.F("yoink.editor.ideas.noise.done", applied) : Loc.T("yoink.editor.ideas.noise.none"));
        if (applied > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ 11. Mirror curve L/R

    private void OnIdeaMirrorCurveClick(object sender, RoutedEventArgs e)
    {
        int node = -1;
        AnimationPropertyKind kind = AnimationPropertyKind.Rotation;
        if (_curveRowIndex >= 0 && _curveRowIndex < _rows.Count)
        {
            node = _rows[_curveRowIndex].NodeIndex;
            kind = _rows[_curveRowIndex].Kind;
        }
        else if (_activeBone >= 0)
        {
            node = _activeBone;
        }
        if (node < 0)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.mirrorCurve.none"));
            RefreshStationUi();
            return;
        }
        int written = _session.MirrorCurveToPartner(node, kind);
        SetStationMessage(written > 0 ? Loc.F("yoink.editor.ideas.mirrorCurve.done", written) : Loc.T("yoink.editor.ideas.mirrorCurve.none"));
        if (written > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ 12. Resample FPS and 13. close loop

    private void OnIdeaResampleFpsClick(object sender, RoutedEventArgs e)
    {
        string text = IdeaFpsCombo.SelectedItem as string ?? "30";
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) || !double.IsFinite(fps))
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.fps.none"));
            RefreshStationUi();
            return;
        }
        bool ok = _session.ResampleClipFps(fps);
        SetStationMessage(ok ? Loc.F("yoink.editor.ideas.fps.done", fps) : Loc.T("yoink.editor.ideas.fps.none"));
        if (ok)
        {
            _selectedPropertyRows.Clear();
            _curveRowIndex = -1;
            _pickedBone = -1;
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    private void OnIdeaCloseLoopClick(object sender, RoutedEventArgs e)
    {
        int changed = _session.CloseLoop();
        var check = _session.ValidateLoop();
        string seam = Loc.T(check.Seamless ? "yoink.editor.station.loop.valid" : "yoink.editor.station.loop.invalid");
        string message = changed > 0 ? Loc.F("yoink.editor.ideas.closeLoop.done", changed) + " — " + seam : Loc.T("yoink.editor.ideas.closeLoop.none");
        IdeaValidationInfoText.Text = message;
        SetStationMessage(message);
        if (changed > 0)
        {
            RefreshAll();
            Sheet.Refresh();
            Curve.Refresh();
            UpdatePreviewHandles();
        }
        else RefreshStationUi();
    }

    // ------------------------------------------------------------------ 15. Validation rules

    private void OnIdeaValidateClick(object sender, RoutedEventArgs e)
    {
        var rules = new ValidationRuleSettings
        {
            MaxDurationSeconds = Math.Max(0f, IdeaFloat(IdeaRuleDurationBox, 0f)),
            MaxKeysPerBone = Math.Max(0, IdeaInt(IdeaRuleKeysBox, 0)),
            MaxAngleJumpDeg = Math.Max(0f, IdeaFloat(IdeaRuleJumpBox, 0f)),
            MaxRootDrift = Math.Max(0f, IdeaFloat(IdeaRuleDriftBox, 0f))
        };
        var report = _session.ValidateClip(rules);
        IdeaValidationInfoText.Text = report.Summary;
        SetStationMessage(report.Summary);
        Sheet.Refresh();
        RefreshStationUi();
    }

    // ------------------------------------------------------------------ 16, 17 and 18. View and live recording

    private void OnIdeaXRayToggle(object sender, RoutedEventArgs e)
    {
        if (_ideaUpdating) return;
        _ideaXRay = IdeaXRayToggle.IsChecked == true;
        _preview?.SetPoseXRay(_ideaXRay);
    }

    private void OnIdeaFollowBoneToggle(object sender, RoutedEventArgs e)
    {
        if (_ideaUpdating) return;
        _ideaFollowBone = IdeaFollowBoneToggle.IsChecked == true;
        UpdateIdeaFollowCamera();
    }

    private void UpdateIdeaFollowCamera()
    {
        if (!_ideaFollowBone || _preview == null || !_preview.IsRendererReady || _session == null) return;
        int node = _activeBone >= 0 ? _activeBone : _pickedBone;
        if (node < 0) return;
        if (_session.TryGetWorkingWorldPosition(node, out var position)) _preview.SetCameraTarget(position);
    }

    private void OnIdeaAutoFrameClick(object sender, RoutedEventArgs e)
    {
        if (_preview == null || !_preview.IsRendererReady)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.frame.none"));
            RefreshStationUi();
            return;
        }
        int node = _activeBone >= 0 ? _activeBone : StationActiveNode();
        if (node < 0 || !_session.TryGetWorkingWorldPosition(node, out var position))
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.frame.none"));
            RefreshStationUi();
            return;
        }
        float radius = 0.25f;
        if (_previewScene != null && node < _previewScene.Nodes.Count)
        {
            int parent = _previewScene.Nodes[node].Parent;
            if (parent >= 0 && _session.TryGetWorkingWorldPosition(parent, out var parentPos))
            {
                float length = Vector3.Distance(parentPos, position);
                if (length > 1e-4f) radius = length * 2.5f;
            }
        }
        _preview.FocusOn(position, radius);
        SetStationMessage(Loc.T("yoink.editor.ideas.frame.done"));
        RefreshStationUi();
    }

    private void OnIdeaLiveRecordToggle(object sender, RoutedEventArgs e)
    {
        if (_ideaUpdating) return;
        _ideaLiveRecord = IdeaLiveRecordToggle.IsChecked == true;
        SetStationMessage(Loc.T(_ideaLiveRecord ? "yoink.editor.ideas.liveRecord.on" : "yoink.editor.ideas.liveRecord.off"));
        RefreshStationUi();
    }

    /// <summary>Called on every playback tick: with live recording on, the pose differences made by dragging
    /// bones or IK are written as keys at the current frame before the cursor advances.</summary>
    private void RecordLivePoseBeforeAdvance()
    {
        if (!_ideaLiveRecord || _session == null) return;
        int written = _session.KeyWorkingPoseAtCurrentFrame();
        if (written <= 0) return;
        Sheet.Refresh();
        Curve.Refresh();
        UpdateWeightBoxes();
        UpdateTangentBoxes();
        UpdateButtons();
        UpdateGhosts();
    }

    // ------------------------------------------------------------------ 19. Several audio tracks

    private void SyncAudioTracksToSheet()
    {
        var waves = _audioTracks.Select(t => new AudioTrackWave
        {
            Name = t.Name,
            Peaks = t.Peaks,
            Duration = t.Duration,
            StartSeconds = 0
        }).ToList();
        Sheet.SetAudioTracks(waves);
    }

    private void CloseAllAudioTracks()
    {
        foreach (var track in _audioTracks)
        {
            try { track.Player?.Stop(); track.Player?.Close(); } catch (Exception) { /* ignore audio close errors */ }
        }
        _audioTracks.Clear();
    }

    private void OnAudioLoadClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("yoink.editor.station.audio.load"),
            Filter = "WAV (*.wav)|*.wav|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        var wav = WavLoader.Load(dlg.FileName);
        if (wav == null || wav.Peaks.Length == 0)
        {
            SetStationMessage(Loc.T("yoink.editor.station.audio.error"));
            RefreshStationUi();
            return;
        }
        var track = new EditorAudioTrack
        {
            Path = dlg.FileName,
            Name = Path.GetFileName(dlg.FileName),
            Duration = wav.Duration,
            Peaks = wav.Peaks
        };
        try
        {
            var player = new MediaPlayer();
            player.Open(new Uri(Path.GetFullPath(dlg.FileName)));
            player.Volume = 0.8;
            track.Player = player;
        }
        catch (Exception) { track.Player = null; }
        _audioTracks.Add(track);
        SyncAudioTracksToSheet();
        SetStationMessage(Loc.F("yoink.editor.ideas.audio.added", track.Name, wav.Duration, _audioTracks.Count));
        RefreshAudioInfoText();
        RefreshStationUi();
    }

    private void OnAudioClearClick(object sender, RoutedEventArgs e)
    {
        CloseAllAudioTracks();
        Sheet.SetAudioTracks(null);
        SetStationMessage(Loc.T("yoink.editor.station.audio.none"));
        RefreshAudioInfoText();
        RefreshStationUi();
    }

    private void RefreshAudioInfoText()
    {
        if (AudioInfoText == null) return;
        AudioInfoText.Text = _audioTracks.Count == 0
            ? Loc.T("yoink.editor.station.audio.none")
            : Loc.F("yoink.editor.ideas.audio.info", _audioTracks.Count, string.Join(", ", _audioTracks.Select(t => t.Name)));
        if (AudioClearButton != null) AudioClearButton.IsEnabled = _audioTracks.Count > 0;
    }

    private void StartAudioAt(int frame)
    {
        if (_audioTracks.Count == 0 || _previewScene == null) return;
        double time = Math.Max(0, frame / Math.Max(1.0, _session.Fps));
        foreach (var track in _audioTracks)
        {
            if (track.Player == null) continue;
            try
            {
                double position = time;
                if (position < 0 || position > track.Duration) continue;
                track.Player.Position = TimeSpan.FromSeconds(position);
                track.Player.Play();
            }
            catch (Exception) { /* audio playback is optional */ }
        }
    }

    private void StopAudio()
    {
        foreach (var track in _audioTracks)
        {
            try { track.Player?.Stop(); } catch (Exception) { /* ignore */ }
        }
    }

    private void SyncAudioToFrame(int frame)
    {
        if (_audioTracks.Count == 0 || !_playing) return;
        double time = Math.Max(0, frame / Math.Max(1.0, _session.Fps));
        foreach (var track in _audioTracks)
        {
            if (track.Player == null) continue;
            try
            {
                if (time > track.Duration) continue;
                if (Math.Abs(track.Player.Position.TotalSeconds - time) > 0.18)
                    track.Player.Position = TimeSpan.FromSeconds(time);
            }
            catch (Exception) { /* ignore */ }
        }
    }

    // ------------------------------------------------------------------ 20. Contact sheet and preview GIF

    private static readonly Pen IdeaPreviewPen = FrozenPreviewPen(Color.FromRgb(0x8E, 0xC5, 0xFF));

    private static Pen FrozenPreviewPen(Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 1.6);
        pen.Freeze();
        return pen;
    }

    private void DrawClipStickFigure(DrawingContext dc, AnimationData clip, int frame, double left, double top, double width, double height, double thickness)
    {
        if (_previewScene == null || _previewScene.Nodes.Count == 0) return;
        int n = _previewScene.Nodes.Count;
        var positions = new Vector3[n];
        double fps = Math.Max(1.0, clip.Fps > 0 ? clip.Fps : _session.Fps);
        double time = Math.Clamp(frame / fps, 0, Math.Max(0, clip.Duration));
        if (!AnimationStudio.TryGetWorldPositions(_previewScene, clip, time, positions)) return;
        var pen = thickness > 2 ? new Pen(new SolidColorBrush(Color.FromRgb(0x8E, 0xC5, 0xFF)), thickness) : IdeaPreviewPen;
        if (thickness > 2) pen.Freeze();
        foreach (var segment in ClipThumbnail.Build(_previewScene, positions))
        {
            var a = new Point(left + segment.X1 * width, top + segment.Y1 * height);
            var b = new Point(left + segment.X2 * width, top + segment.Y2 * height);
            dc.DrawLine(pen, a, b);
        }
    }

    private void OnIdeaContactSheetClick(object sender, RoutedEventArgs e)
    {
        if (_previewScene == null)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.export.none"));
            RefreshStationUi();
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("yoink.editor.ideas.contactSheet"),
            FileName = _session.Animation.Name + "_sheet",
            Filter = "PNG (*.png)|*.png|GIF (*.gif)|*.gif"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            bool gif = dlg.FilterIndex == 2 || dlg.FileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
            if (gif)
            {
                string path = dlg.FileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : dlg.FileName + ".gif";
                int frames = BuildPreviewGif(path);
                SetStationMessage(Loc.F("yoink.editor.ideas.gif.done", Path.GetFileName(path), frames));
            }
            else
            {
                string path = dlg.FileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : dlg.FileName + ".png";
                BuildContactSheetPng(path);
                SetStationMessage(Loc.F("yoink.editor.ideas.contactSheet.done", Path.GetFileName(path)));
            }
        }
        catch (Exception ex)
        {
            SetStationMessage(Loc.F("yoink.editor.ideas.export.error", ex.Message));
        }
        RefreshStationUi();
    }

    private void OnIdeaGifClick(object sender, RoutedEventArgs e)
    {
        if (_previewScene == null)
        {
            SetStationMessage(Loc.T("yoink.editor.ideas.export.none"));
            RefreshStationUi();
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("yoink.editor.ideas.gif"),
            FileName = _session.Animation.Name + "_preview",
            Filter = "GIF (*.gif)|*.gif"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            string path = dlg.FileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : dlg.FileName + ".gif";
            int frames = BuildPreviewGif(path);
            SetStationMessage(Loc.F("yoink.editor.ideas.gif.done", Path.GetFileName(path), frames));
        }
        catch (Exception ex)
        {
            SetStationMessage(Loc.F("yoink.editor.ideas.export.error", ex.Message));
        }
        RefreshStationUi();
    }

    private void BuildContactSheetPng(string path)
    {
        var clip = _session.Animation;
        int lastFrame = _session.LastFrame;
        int count = Math.Min(12, Math.Max(1, lastFrame + 1));
        const int columns = 4;
        int rows = (count + columns - 1) / columns;
        const double cell = 220;
        const double header = 30;
        const double padding = 8;
        double width = columns * cell;
        double height = header + rows * cell;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x17, 0x1E)), null, new Rect(0, 0, width, height));
            double fps = Math.Max(1.0, clip.Fps > 0 ? clip.Fps : _session.Fps);
            var title = new FormattedText($"{clip.Name} · {_session.Fps:0.##} fps · {_session.LastFrame} frame(s)",
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13,
                new SolidColorBrush(Color.FromRgb(0xE6, 0xEC, 0xF7)), 1.0);
            dc.DrawText(title, new Point(10, 6));
            var labelBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD3, 0xE6));
            for (int i = 0; i < count; i++)
            {
                int frame = count == 1 ? 0 : (int)Math.Round(i * lastFrame / (double)(count - 1));
                double x = (i % columns) * cell;
                double y = header + (i / columns) * cell;
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x26)),
                    new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0x33, 0x45)), 1), new Rect(x + 4, y + 4, cell - 8, cell - 8), 5, 5);
                DrawClipStickFigure(dc, clip, frame, x + padding + 6, y + padding + 6, cell - 2 * padding - 12, cell - 2 * padding - 28, 2.0);
                var label = new FormattedText($"#{frame}  {frame / fps:0.##}s", CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, labelBrush, 1.0);
                dc.DrawText(label, new Point(x + 12, y + cell - 24));
            }
        }
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private byte[] RenderPreviewFrameRgb(AnimationData clip, int frame, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x17, 0x1E)), null, new Rect(0, 0, size, size));
            DrawClipStickFigure(dc, clip, frame, 10, 10, size - 20, size - 20, 2.6);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        int stride = size * 3;
        var pixels = new byte[stride * size];
        converted.CopyPixels(pixels, stride, 0);
        // GifWriter expects R, G, B order.
        for (int i = 0; i + 2 < pixels.Length; i += 3)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        return pixels;
    }

    private int BuildPreviewGif(string path)
    {
        var clip = _session.Animation;
        int lastFrame = _session.LastFrame;
        int count = Math.Min(24, Math.Max(2, lastFrame + 1));
        const int size = 220;
        double fps = Math.Max(1.0, _session.Fps);
        int delay = (int)Math.Clamp(Math.Round(1000.0 / fps / 10.0), 2, 200);
        var frames = new List<byte[]>(count);
        for (int i = 0; i < count; i++)
        {
            int frame = count <= 1 ? 0 : (int)Math.Round(i * lastFrame / (double)(count - 1));
            frames.Add(RenderPreviewFrameRgb(clip, frame, size));
        }
        PreviewGifWriter.Write(path, size, size, delay, frames);
        return count;
    }
}
