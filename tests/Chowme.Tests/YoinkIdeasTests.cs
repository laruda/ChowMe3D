using System.Numerics;
using System.Windows;
using Chowme.Controls;
using Chowme.Core;

namespace Chowme.Tests;

/// <summary>Tests of the Yoink Animation Editor improvements: logic in Core plus UI selection tests of the
/// dopesheet and curve views (box select over master keys, external marquee, F fit, zoom rectangle).
/// Run with --yoink-test.</summary>
public static class YoinkIdeasTests
{
    public static int Run()
    {
        int fail = 0;
        void Check(string name, bool ok, string detail = "")
        {
            if (!ok) fail++;
            Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
        }

        // Key snap: moves the whole selection so one key lines up with a nearby target.
        Check("KeySnap snaps within threshold", KeySnap.SnapDelta(3, new[] { 10, 20 }, new[] { 25 }, 2, 100) == 5, "delta=5");
        Check("KeySnap keeps raw delta when far", KeySnap.SnapDelta(1, new[] { 10 }, new[] { 40 }, 2, 100) == 1);
        Check("KeySnap clamps to clip bounds", KeySnap.SnapDelta(-5, new[] { 2, 8 }, Array.Empty<int>(), 0, 100) == -2);

        // Clipboard between sessions: JSON round trip.
        {
            var s1 = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            s1.SetSelection(new[] { new AnimationKeyRef(3, AnimationPropertyKind.Position, 10) });
            s1.CopySelectedKeys();
            string json = s1.ExportClipboardJson();
            var s2 = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            int imported = s2.ImportClipboardJson(json);
            s2.SetCurrentFrame(5);
            int pasted = s2.PasteAtCursor();
            Check("Clipboard JSON round trip", imported > 0 && pasted > 0 && s2.HasClipboard, $"imported={imported} pasted={pasted}");
        }

        // Undo history labels and UndoTo.
        {
            var s = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            s.AddKey(4, AnimationPropertyKind.Position, 5);
            s.AddKey(4, AnimationPropertyKind.Position, 10);
            int steps = s.UndoHistoryKinds.Count;
            int undone = s.UndoTo(2);
            Check("Undo history steps and UndoTo", steps >= 2 && undone == 2, $"steps={steps} undone={undone}");
            Check("UndoTo refreshes redo", s.CanRedo && s.RedoHistoryKinds.Count == 2);
        }

        // Autosave round trip and RestoreAnimation.
        {
            var s = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            string json = AnimationAutosave.Serialize(s.Animation);
            var clip = AnimationAutosave.Deserialize(json);
            bool ok = clip != null && clip.Channels.Count == s.Animation.Channels.Count;
            int posKeys = clip?.Channels.FirstOrDefault(c => c.NodeIndex == 3)?.PositionKeys.Length ?? 0;
            var target = new AnimationEditSession(BuildScene(), new AnimationData { Name = "Other", Duration = 0.5, TicksPerSecond = 30, Fps = 30 });
            target.RestoreAnimation(clip!);
            Check("Autosave round trip", ok && posKeys == 3, $"keys={posKeys}");
            Check("RestoreAnimation replaces clip", target.Animation.Channels.Count == s.Animation.Channels.Count && target.Animation.Name == "Test");
        }

        // World position key edit.
        {
            var s = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            bool read = s.TryGetPositionKeyWorld(3, 10, out var before);
            var wanted = before + new Vector3(0.5f, 0.25f, -0.5f);
            bool written = s.SetPositionKeyWorld(3, 10, wanted, true);
            bool readBack = s.TryGetPositionKeyWorld(3, 10, out var after);
            Check("SetPositionKeyWorld moves the key in world space", read && written && readBack && Vector3.Distance(after, wanted) < 1e-3f, $"err={Vector3.Distance(after, wanted):0.###}");
        }

        // Auxiliary FBX helper node rows hidden.
        {
            var s = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            s.HideAuxHelperBones = false;
            bool shown = s.Rows().Any(r => r.NodeIndex == 5);
            s.HideAuxHelperBones = true;
            bool hidden = !s.Rows().Any(r => r.NodeIndex == 5);
            Check("HideAuxHelperBones filters helper rows", shown && hidden);
        }

        // IK new options and hinge.
        {
            var s = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
            s.SetIkLimb(3, new Vector3(0.2f, 0.8f, 0f));
            s.SetIkLimbStretchMax(3, 0.25f);
            s.SetIkLimbTwistShare(3, 0.2f);
            s.SetIkLimbFootRoll(3, true);
            s.SetIkLimbFollowRootMotion(3, true);
            bool limb = s.TryGetIkLimb(3, out var setup) &&
                MathF.Abs(setup.StretchMax - 0.25f) < 1e-4f && MathF.Abs(setup.TwistShare - 0.2f) < 1e-4f && setup.FootRoll && setup.FollowRootMotion;
            s.SetJointHinge(2, 1);
            bool hingeSet = s.TryGetJointHinge(2, out int axis) && axis == 1;
            s.ClearJointHinge(2);
            bool hingeCleared = !s.TryGetJointHinge(2, out _);
            Check("IK stretch, twist, foot roll and root motion", limb);
            Check("Joint hinge set and clear", hingeSet && hingeCleared);
        }

        // Pose thumbnails, diagnostics and export verifier.
        {
            var scene = BuildScene();
            var pose = new PoseData();
            pose.Bones[2] = new BoneLocalPose { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f) };
            pose.Bones[3] = new BoneLocalPose { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.7f) };
            var segments = PoseThumbnails.Build(scene, pose);
            bool inUnit = segments.All(seg => seg.X1 >= -0.01f && seg.X1 <= 1.01f && seg.Y1 >= -0.01f && seg.Y1 <= 1.01f && seg.X2 >= -0.01f && seg.X2 <= 1.01f && seg.Y2 >= -0.01f && seg.Y2 <= 1.01f);
            Check("Pose thumbnails build segments", segments.Count >= 2 && inUnit, $"segments={segments.Count}");
            string report = AnimationExportDiagnostics.BuildReport(BuildAnim(), scene);
            Check("Diagnostics report names the clip", report.Contains("Clip: Test") && report.Contains("Total keys"));
            var anim = BuildAnim();
            var verify = AnimationExportVerifier.Compare(anim, scene, anim, scene);
            Check("Verifier accepts an identical clip", verify.Ok && verify.MaxError < 1e-4f, verify.Message);
        }

        // Dock layout of the Animation Editor: default layout, snapping to edges, tab groups and JSON round trip.
        {
            var layout = DockLayout.CreateDefault();
            Check("Dock default keeps assistant separate from preview",
                DockLayout.Validate(layout) && layout.FindTabs(DockLayout.Assistant) != layout.FindTabs(DockLayout.Preview), "");
            bool split = layout.MovePanel(DockLayout.Assistant, DockLayout.Preview, DockZone.Left);
            var previewTabs = layout.FindTabs(DockLayout.Preview);
            var assistantTabs = layout.FindTabs(DockLayout.Assistant);
            Check("Dock assistant left of preview splits the preview pane",
                split && previewTabs != null && assistantTabs != null && previewTabs != assistantTabs && DockLayout.Validate(layout), "");
            bool tabbed = layout.MovePanel(DockLayout.Curves, DockLayout.Sheet, DockZone.Center);
            var sheetTabs = layout.FindTabs(DockLayout.Sheet);
            Check("Dock center groups panels as tabs",
                tabbed && sheetTabs != null && sheetTabs.Panels.Contains(DockLayout.Curves) && sheetTabs.Active == DockLayout.Curves && DockLayout.Validate(layout), "");
            bool rejected = layout.MovePanel(DockLayout.Sheet, DockLayout.Curves, DockZone.Center) ||
                layout.MovePanel(DockLayout.Sheet, DockLayout.Sheet, DockZone.Left);
            Check("Dock rejects moving a panel into its own tab group", !rejected, "");
            string json = layout.ToJson();
            var parsed = DockLayout.TryParse(json);
            Check("Dock layout JSON round trip", parsed != null && parsed.ToJson() == json && DockLayout.Validate(parsed), "");
            bool back = layout.MovePanel(DockLayout.Assistant, DockLayout.Sheet, DockZone.Bottom);
            Check("Dock panel to an edge keeps every panel once",
                back && DockLayout.Validate(layout) && layout.FindTabs(DockLayout.Assistant)!.Panels.Count == 1, "");
            Check("Dock rejects corrupt or incomplete JSON",
                DockLayout.TryParse("{\"root\":{\"type\":\"tabs\",\"panels\":[\"sheet\"]}}") == null &&
                DockLayout.TryParse("nope") == null &&
                DockLayout.TryParse(json.Replace("\"curves\"", "\"ghost\"")) == null, "");
        }

        // UI tests run on an STA thread (WPF views).
        Exception? uiError = null;
        var thread = new Thread(() =>
        {
            try { RunUiTests((n, ok, d) => Check(n, ok, d)); }
            catch (Exception ex) { uiError = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (uiError != null) Check("UI tests run without exception", false, uiError.Message);
        return fail;
    }

    private static void RunUiTests(Action<string, bool, string> check)
    {
        var session = new AnimationEditSession(BuildScene(), BuildAnim()) { AutoKey = AutoKeyMode.Off };
        var sheet = new DopesheetView { BoxSelectMode = true, FrameWidth = 14 };
        sheet.SetSession(session);

        // 1. Rectangle dragged from the Properties panel, translated to sheet coordinates over the master row.
        session.ClearSelection();
        double cx = DopesheetView.LeftPad + 10 * sheet.FrameWidth;
        double masterCy = DopesheetView.RulerHeight + DopesheetView.MasterRowHeight / 2;
        var fromProperties = new Rect(cx - 12, masterCy - 10, 24, 20);
        sheet.SetExternalMarquee(fromProperties);
        int selected = sheet.SelectInRegion(fromProperties, false);
        sheet.SetExternalMarquee(null);
        check("Properties marquee selects yellow master keys", selected > 0 && session.SelectedKeys.All(k => k.Frame == 10),
            $"selected={selected}");

        // 2. Box mode marquee over master key and key row.
        session.ClearSelection();
        var boxRect = new Rect(cx - 12, masterCy - 12, 24, DopesheetView.HeaderHeight + DopesheetView.RowHeight - masterCy);
        int boxSelected = sheet.TestMarquee(new Point(boxRect.Left, boxRect.Top), new Point(boxRect.Right, boxRect.Bottom), false);
        check("Box mode marquee selects master and row keys",
            boxSelected > 0 && session.SelectedKeys.Any(k => k.NodeIndex == 3 && k.Frame == 10) && session.SelectedKeys.Any(k => k.Frame == 10),
            $"selected={boxSelected}");

        // 2b. A flat horizontal drag along the master row (zero height) must still select, and in normal mode a
        // rectangle that starts on a key cell must select keys instead of moving them.
        sheet.BoxSelectMode = false;
        session.ClearSelection();
        int horizontal = sheet.TestMarquee(sheet.MasterKeyPoint(10), sheet.MasterKeyPoint(20), false);
        check("Flat master-row drag selects frames",
            horizontal >= 3 && session.SelectedKeys.All(k => k.Frame >= 10 && k.Frame <= 20) &&
            session.SelectedKeys.Any(k => k.Frame == 10) && session.SelectedKeys.Any(k => k.Frame == 20),
            $"selected={horizontal}");
        session.ClearSelection();
        var startKey = sheet.KeyPoint(0, 10);
        int fromKey = sheet.TestMarquee(startKey, new Point(startKey.X + 14, startKey.Y + DopesheetView.RowHeight * 2), false);
        check("Normal mode rectangle starting on a key cell selects keys",
            fromKey >= 1 && session.SelectedKeys.Contains(new AnimationKeyRef(3, AnimationPropertyKind.Position, 10)),
            $"selected={fromKey}");
        // 2c. Live preview while the rectangle moves: keys inside highlight before release, keys left outside
        // unhighlight when the box shrinks, and the base selection is kept.
        var baseKey = new AnimationKeyRef(3, AnimationPropertyKind.Position, 0);
        session.ClearSelection();
        session.SelectKey(baseKey, false);
        int liveBig = sheet.TestMarqueePreview(sheet.MasterKeyPoint(10), sheet.MasterKeyPoint(20), new List<AnimationKeyRef> { baseKey });
        int liveSmall = sheet.TestMarqueePreview(sheet.MasterKeyPoint(10), sheet.MasterKeyPoint(10), new List<AnimationKeyRef> { baseKey });
        check("Live rectangle preview highlights inside keys only",
            liveBig >= 4 && liveSmall >= 2 && liveSmall < liveBig &&
            session.SelectedKeys.Contains(baseKey) && session.SelectedKeys.Contains(new AnimationKeyRef(3, AnimationPropertyKind.Position, 10)) &&
            !session.SelectedKeys.Any(k => k.Frame == 20),
            $"big={liveBig} small={liveSmall}");
        sheet.BoxSelectMode = true;

        // 3. Click in box mode selects the master key at its frame (all keys there) and a single key.
        session.ClearSelection();
        bool masterClick = sheet.TestClick(sheet.MasterKeyPoint(15), false, false);
        check("Box mode click on master key selects its frame", masterClick && session.SelectedKeys.Count > 0 && session.SelectedKeys.All(k => k.Frame == 15),
            $"selected={session.SelectedKeys.Count}");
        session.ClearSelection();
        bool keyClick = sheet.TestClick(sheet.KeyPoint(0, 10), false, false);
        check("Box mode click selects a single key", keyClick && session.SelectedKeys.Contains(new AnimationKeyRef(3, AnimationPropertyKind.Position, 10)),
            $"selected={session.SelectedKeys.Count}");

        // 4. Curve view: layout, marquee, F fit to selection, right-drag zoom rectangle and axis toggles.
        var curve = new CurveView { BoxSelectMode = true };
        curve.SetSession(session);
        curve.SetRow(3, AnimationPropertyKind.Position, 0);
        curve.TestLayout(600, 300);
        session.ClearSelection();
        var kp = curve.TestKeyPoint(10);
        int curveSelected = curve.TestMarquee(new Point(kp.X - 7, kp.Y - 7), new Point(kp.X + 7, kp.Y + 7), false);
        check("Curve marquee selects the key", curveSelected >= 1 && session.SelectedKeys.Any(k => k.NodeIndex == 3 && k.Frame == 10),
            $"selected={curveSelected}");
        session.ClearSelection();
        var baseCurveKey = new AnimationKeyRef(3, AnimationPropertyKind.Position, 0);
        session.SelectKey(baseCurveKey, false);
        int curveLive = curve.TestMarqueePreview(kp, kp, new List<AnimationKeyRef> { baseCurveKey });
        int curveEmpty = curve.TestMarqueePreview(new Point(2, 2), new Point(2, 2), new List<AnimationKeyRef> { baseCurveKey });
        check("Curve live preview highlights inside keys only",
            curveLive >= 2 && curveEmpty == 1 && session.SelectedKeys.Contains(baseCurveKey) &&
            !session.SelectedKeys.Any(k => k.Frame == 10),
            $"live={curveLive} empty={curveEmpty}");
        session.ClearSelection();
        session.SelectKey(new AnimationKeyRef(3, AnimationPropertyKind.Position, 10), false);
        double spanBefore = curve.ViewEndFrame - curve.ViewStartFrame;
        curve.TestLayout(600, 300);
        bool fit = curve.FitToSelection();
        double spanAfter = curve.ViewEndFrame - curve.ViewStartFrame;
        check("Curve F fits the selected keys", fit && spanAfter < spanBefore && curve.ViewStartFrame >= 8 && curve.ViewEndFrame <= 12.01,
            $"span {spanBefore} -> {spanAfter}");
        curve.ResetView();
        curve.TestLayout(600, 300);
        curve.TestZoomRect(new Rect(60, 20, 300, 150));
        double zoomSpan = curve.ViewEndFrame - curve.ViewStartFrame;
        check("Curve right-drag zoom rectangle zooms", zoomSpan < 30 && curve.ViewEndFrame > curve.ViewStartFrame, $"span={zoomSpan}");
        curve.SetAxisVisible(1, false);
        check("Curve axis toggle hides Y", !curve.IsAxisVisible(1) && curve.IsAxisVisible(0), "");
        curve.SetAxisVisible(1, true);
        check("Curve axis toggle shows Y again", curve.IsAxisVisible(1), "");
    }

    private static ModelScene BuildScene()
    {
        var scene = new ModelScene { FileName = "test", FilePath = "test" };
        scene.Nodes.Add(new NodeData { Name = "Root" });
        scene.Nodes.Add(new NodeData { Name = "Hips", Parent = 0, BasePosition = new Vector3(0, 1, 0) });
        scene.Nodes.Add(new NodeData { Name = "Spine", Parent = 1, BasePosition = new Vector3(0, 1, 0) });
        scene.Nodes.Add(new NodeData { Name = "LeftArm", Parent = 2, BasePosition = new Vector3(0.3f, 0.4f, 0) });
        scene.Nodes.Add(new NodeData { Name = "RightArm", Parent = 2, BasePosition = new Vector3(-0.3f, 0.4f, 0) });
        scene.Nodes.Add(new NodeData { Name = "Hips_$AssimpFbx$_Translation", Parent = 1 });
        scene.Nodes[0].Children.Add(1);
        scene.Nodes[1].Children.Add(2);
        scene.Nodes[1].Children.Add(5);
        scene.Nodes[2].Children.Add(3);
        scene.Nodes[2].Children.Add(4);
        return scene;
    }

    private static AnimationData BuildAnim()
    {
        var anim = new AnimationData { Name = "Test", Duration = 1.0, TicksPerSecond = 30, Fps = 30 };
        var left = new AnimationChannelData { NodeIndex = 3 };
        left.PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(1, 2, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(2, 0, 0) }
        };
        anim.Channels.Add(left);
        var right = new AnimationChannelData { NodeIndex = 4 };
        right.PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 15, Value = new Vector3(1, 0, 0) }
        };
        anim.Channels.Add(right);
        var helper = new AnimationChannelData { NodeIndex = 5 };
        helper.PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 5, Value = new Vector3(0, 0.1f, 0) }
        };
        anim.Channels.Add(helper);
        return anim;
    }
}
