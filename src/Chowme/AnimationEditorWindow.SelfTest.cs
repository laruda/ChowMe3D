using System.Numerics;
using System.Windows;
using Chowme.Core;
using Chowme.Rendering;

namespace Chowme;

/// <summary>Invisible self-tests started by the automated UI run (--ui-test). They drive the real editor
/// window in a minimized transparent state and never write settings, rigs or autosave files.</summary>
public sealed partial class AnimationEditorWindow
{
    internal bool PreviewReady => _preview != null && _preview.IsRendererReady;

    private static int SelfTestKeyCount(AnimationEditSession session)
    {
        int count = 0;
        foreach (var ch in session.Animation.Channels)
        {
            count += ch.PositionKeys.Length + ch.ScalingKeys.Length;
            count += ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                ? ch.EulerKeys.Length : ch.RotationKeys.Length;
        }
        return count;
    }

    /// <summary>Checks that opening the editor with a right-foot Spline IK rig whose saved curve came from an old
    /// chain that included the hip neither rotates the hip nor deforms the right leg.</summary>
    internal void CheckRightFootSplineOnOpen(Action<string, bool, string> check, Vector3 expectedFootWorld, Vector3 expectedLeftFootWorld)
    {
        if (_session == null || _previewScene == null)
        {
            check("editor-right-spline-setup", false, "");
            return;
        }
        int hips = -1, upLeg = -1, leg = -1, foot = -1;
        int leftUpLeg = -1, leftLeg = -1, leftFoot = -1;
        for (int i = 0; i < _previewScene.Nodes.Count; i++)
        {
            string name = _previewScene.Nodes[i].Name ?? "";
            if (name.EndsWith(":Hips", StringComparison.OrdinalIgnoreCase) || name.Equals("Hips", StringComparison.OrdinalIgnoreCase)) hips = i;
            else if (name.EndsWith(":RightUpLeg", StringComparison.OrdinalIgnoreCase)) upLeg = i;
            else if (name.EndsWith(":RightLeg", StringComparison.OrdinalIgnoreCase)) leg = i;
            else if (name.EndsWith(":RightFoot", StringComparison.OrdinalIgnoreCase)) foot = i;
            else if (name.EndsWith(":LeftUpLeg", StringComparison.OrdinalIgnoreCase)) leftUpLeg = i;
            else if (name.EndsWith(":LeftLeg", StringComparison.OrdinalIgnoreCase)) leftLeg = i;
            else if (name.EndsWith(":LeftFoot", StringComparison.OrdinalIgnoreCase)) leftFoot = i;
        }
        if (hips < 0 || upLeg < 0 || leg < 0 || foot < 0)
        {
            check("editor-right-spline-bones", false, $"hips={hips} upLeg={upLeg} leg={leg} foot={foot}");
            return;
        }

        bool hasLimb = _session.TryGetIkLimb(foot, out var setup) && setup.UseSpline;
        check("editor-right-spline-rig-loaded", hasLimb, hasLimb ? "" : "right foot spline IK missing");

        float hipAngleDeg = 0f;
        bool hipPosOk = false;
        if (_session.TryGetReferenceLocal(hips, out var refPos, out var refRot, out _) &&
            _session.TryGetWorkingLocal(hips, out var workPos, out var workRot, out _))
        {
            float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(workRot), Quaternion.Normalize(refRot))), 0f, 1f);
            hipAngleDeg = 2f * MathF.Acos(dot) * 180f / MathF.PI;
            hipPosOk = Vector3.Distance(workPos, refPos) < 1e-4f;
        }
        check("editor-right-spline-hip-not-rotated", hipAngleDeg < 0.05f && hipPosOk,
            $"angle={hipAngleDeg:0.###}deg posOk={hipPosOk}");
        bool hipModified = _session.ModifiedBones.Contains(hips);
        check("editor-right-spline-hip-not-modified", !hipModified,
            hipModified ? "hip marked as modified" : "");

        bool legRotationsOk = true;
        foreach (int bone in new[] { upLeg, leg, foot })
        {
            if (!_session.TryGetReferenceLocal(bone, out _, out var rr, out _) ||
                !_session.TryGetWorkingLocal(bone, out _, out var wr, out _)) { legRotationsOk = false; break; }
            float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(wr), Quaternion.Normalize(rr))), 0f, 1f);
            if (2f * MathF.Acos(dot) * 180f / MathF.PI > 0.1f) { legRotationsOk = false; break; }
        }
        bool footOk = _session.TryGetWorkingWorldPosition(foot, out var footNow) &&
                      Vector3.Distance(footNow, expectedFootWorld) < 0.05f;
        check("editor-right-spline-leg-not-deformed", legRotationsOk && footOk,
            $"rotationsOk={legRotationsOk} footDist={(_session.TryGetWorkingWorldPosition(foot, out var fp) ? Vector3.Distance(fp, expectedFootWorld) : -1f):0.###}");

        // The rebuilt spline starts at the upper leg, not at the hip.
        bool splineOk = hasLimb && setup.SplinePoints.Length == 4;
        if (splineOk && _session.TryGetWorkingWorldPosition(upLeg, out var upLegPos))
            splineOk = Vector3.Distance(setup.SplinePoints[0], upLegPos) < 0.05f &&
                       Vector3.Distance(setup.SplinePoints[3], footNow) < 0.05f;
        check("editor-right-spline-curve-starts-at-upper-leg", splineOk,
            splineOk ? "" : "spline curve still starts at the hip or misses the foot");

        // Frame 0 must show the animation pose for both feet: opening the editor must not apply the saved
        // world-space IK targets (the Yoink preview does not apply them either).
        bool leftOk = leftUpLeg >= 0 && leftLeg >= 0 && leftFoot >= 0;
        if (leftOk)
        {
            foreach (int bone in new[] { leftUpLeg, leftLeg, leftFoot })
            {
                if (!_session.TryGetReferenceLocal(bone, out _, out var rr, out _) ||
                    !_session.TryGetWorkingLocal(bone, out _, out var wr, out _)) { leftOk = false; break; }
                float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(wr), Quaternion.Normalize(rr))), 0f, 1f);
                if (2f * MathF.Acos(dot) * 180f / MathF.PI > 0.1f) { leftOk = false; break; }
            }
            if (leftOk)
                leftOk = _session.TryGetWorkingWorldPosition(leftFoot, out var leftNow) &&
                         Vector3.Distance(leftNow, expectedLeftFootWorld) < 0.05f;
        }
        check("editor-open-both-feet-keep-animation-pose", leftOk,
            leftOk ? "" : "left foot or left leg moved at frame 0 on open");
        check("editor-open-right-foot-not-pulled-to-target", footOk,
            footOk ? "" : "right foot moved at frame 0 on open");

        // Saved handles must sit on the animated limbs: both foot targets on both feet, the left pole on
        // the left knee and the right spline tail on the right foot.
        AnimationEditSession.IkLimbSetup? rightSetup = null, leftSetup = null;
        bool handlesOk = _session.TryGetIkLimb(foot, out rightSetup) && _ikTargetAligned(rightSetup.Target, expectedFootWorld) &&
                         _session.TryGetIkLimb(leftFoot, out leftSetup) && _ikTargetAligned(leftSetup.Target, expectedLeftFootWorld) &&
                         rightSetup.SplinePoints.Length == 4 && _ikTargetAligned(rightSetup.SplinePoints[3], expectedFootWorld);
        Vector3 leftKnee = default;
        if (handlesOk) _session.TryGetWorkingWorldPosition(leftLeg, out leftKnee);
        if (handlesOk && leftSetup != null && leftSetup.HasPole) handlesOk = _ikTargetAligned(leftSetup.Pole, leftKnee);
        check("editor-open-handles-match-animation", handlesOk,
            handlesOk ? "" : "saved IK targets or poles are not on the animated limbs");

        // Dragging the right foot target (Spline IK) must move the foot along with the curve.
        Vector3 movedTarget = new(-16f, 16f, 0f);
        _session.IkBlend = 1f;
        _session.SetIkLimbTarget(foot, movedTarget);
        bool moved = _session.SolveIk(foot, movedTarget);
        _session.TryGetWorkingWorldPosition(foot, out var movedFoot);
        bool rightMovedOk = moved && Vector3.Distance(movedFoot, movedTarget) < 0.5f;
        check("editor-right-spline-target-drag-moves-foot", rightMovedOk,
            rightMovedOk ? "" : $"solved={moved} foot=({movedFoot.X:0.0},{movedFoot.Y:0.0},{movedFoot.Z:0.0}) target=({movedTarget.X:0.0},{movedTarget.Y:0.0},{movedTarget.Z:0.0}) splineTail=({rightSetup!.SplinePoints[3].X:0.0},{rightSetup.SplinePoints[3].Y:0.0},{rightSetup.SplinePoints[3].Z:0.0})");

        static bool _ikTargetAligned(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.05f;
    }

    /// <summary>Checks the IK bone hide toggle (on by default) and the humanoid joint limits (on by default,
    /// clamping extreme rotations and allowing them only when the toggle is off).</summary>
    internal void CheckIkBoneVisibilityAndHumanLimits(Action<string, bool, string> check, int hipsNode, int leftLegNode, int leftFootNode)
    {
        if (_session == null || _previewScene == null || hipsNode < 0 || leftLegNode < 0 || leftFootNode < 0)
        {
            check("editor-ik-hide-limits-setup", false, "");
            return;
        }
        bool defaultOn = IkHideBonesToggle?.IsChecked == true && _ikHideDrivenBones &&
                         IkHumanLimitsToggle?.IsChecked == true && _session.HumanoidJointLimitsEnabled;
        check("editor-ik-hide-bones-default-on", defaultOn, defaultOn ? "" : "hide IK bones or human limits are not on by default");
        bool driven = _session.IsIkDrivenBone(leftFootNode, _session.CurrentFrame) &&
                      _session.IsIkDrivenBone(leftLegNode, _session.CurrentFrame) &&
                      !_session.IsIkDrivenBone(hipsNode, _session.CurrentFrame);
        IkHideBonesToggle!.IsChecked = false;
        OnIkHideIkBonesToggle(IkHideBonesToggle, new RoutedEventArgs());
        bool hiddenOff = !_ikHideDrivenBones;
        IkHideBonesToggle.IsChecked = true;
        OnIkHideIkBonesToggle(IkHideBonesToggle, new RoutedEventArgs());
        bool hiddenOn = _ikHideDrivenBones;
        check("editor-ik-hide-bones-toggle", driven && hiddenOff && hiddenOn,
            driven && hiddenOff && hiddenOn ? "" : $"driven={driven} off={hiddenOff} on={hiddenOn}");

        // Humanoid limits clamp a 172 degree rotation to the knee swing limit (150 degrees); turning the
        // toggle off allows the full broken-bone rotation.
        _session.AutoKey = AutoKeyMode.Off;
        _session.HumanoidJointLimitsEnabled = true;
        _session.ResetPose();
        bool rotOn = _session.RotateBone(leftLegNode, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 3.0f));
        _session.TryGetWorkingLocal(leftLegNode, out _, out var onRot, out _);
        float onDeg = AngleDeg(_previewScene.Nodes[leftLegNode].BaseRotation, onRot);
        IkHumanLimitsToggle!.IsChecked = false;
        OnIkHumanLimitsToggle(IkHumanLimitsToggle, new RoutedEventArgs());
        _session.ResetPose();
        bool rotOff = _session.RotateBone(leftLegNode, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 3.0f));
        _session.TryGetWorkingLocal(leftLegNode, out _, out var offRot, out _);
        float offDeg = AngleDeg(_previewScene.Nodes[leftLegNode].BaseRotation, offRot);
        bool limitsOk = rotOn && onDeg > 140f && onDeg < 151f && rotOff && offDeg > 165f;
        check("editor-human-limits-clamp-angle", limitsOk, limitsOk ? "" : $"on={onDeg:0.0}deg off={offDeg:0.0}deg");
        // Directional limit: knees and elbows must not bend backwards while the human limits are on.
        _session.HumanoidJointLimitsEnabled = true;
        _session.ResetPose();
        _session.RotateBone(leftLegNode, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -1.5708f));
        _session.TryGetWorkingLocal(leftLegNode, out _, out var hyperRot, out _);
        float hyperOn = AngleDeg(_previewScene.Nodes[leftLegNode].BaseRotation, hyperRot);
        _session.HumanoidJointLimitsEnabled = false;
        _session.ResetPose();
        _session.RotateBone(leftLegNode, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -1.5708f));
        _session.TryGetWorkingLocal(leftLegNode, out _, out var hyperOffRot, out _);
        float hyperOff = AngleDeg(_previewScene.Nodes[leftLegNode].BaseRotation, hyperOffRot);
        bool directionOk = hyperOn < 8f && hyperOff > 80f;
        check("editor-human-limits-no-hyperextension", directionOk, directionOk ? "" : $"on={hyperOn:0.0}deg off={hyperOff:0.0}deg");
        IkHumanLimitsToggle!.IsChecked = true;
        OnIkHumanLimitsToggle(IkHumanLimitsToggle, new RoutedEventArgs());
        _session.ResetPose();
        _session.AutoKey = AutoKeyMode.Generate;

        // Automatic pole: after solving, the limb pole sits on the knee (middle joint) and stays there.
        _session.AutoKey = AutoKeyMode.Off;
        _session.ResetPose();
        _session.SetIkLimbPole(leftFootNode, new Vector3(0f, 60f, 30f));
        _session.SolveIk(leftFootNode, new Vector3(14f, 30f, 10f));
        bool hasPoleWorld = _session.TryGetIkLimbPoleWorld(leftFootNode, out var poleWorld);
        bool hasKneeWorld = _session.TryGetWorkingWorldPosition(leftLegNode, out var kneeWorld);
        bool poleOk = _session.TryGetIkLimb(leftFootNode, out var poleSetup) && poleSetup.HasPole &&
                      hasPoleWorld && hasKneeWorld && Vector3.Distance(poleWorld, kneeWorld) < 0.05f;
        check("editor-ik-auto-pole-follows-knee", poleOk,
            poleOk ? "" : $"pole=({(hasPoleWorld ? poleWorld.X : 0f):0.0},{(hasPoleWorld ? poleWorld.Y : 0f):0.0},{(hasPoleWorld ? poleWorld.Z : 0f):0.0}) knee=({(hasKneeWorld ? kneeWorld.X : 0f):0.0},{(hasKneeWorld ? kneeWorld.Y : 0f):0.0},{(hasKneeWorld ? kneeWorld.Z : 0f):0.0})");
        _session.AutoKey = AutoKeyMode.Generate;
        _session.ResetPose();
        _session.AlignIkHandlesToPose(leftFootNode);

        // Real Spline IK: editing the middle curve handles reshapes the limb while the foot follows the curve end
        // and the bone lengths do not change.
        _session.AutoKey = AutoKeyMode.Off;
        _session.ResetPose();
        int rightFoot = 4;
        bool splineOk = _session.TryGetIkLimb(rightFoot, out var rightSplineSetup) && rightSplineSetup.UseSpline &&
                        rightSplineSetup.SplinePoints.Length == 4 && _session.TryGetIkLimb(leftFootNode, out var leftKeySetup);
        if (splineOk)
        {
            Vector3[] savedCurve = (Vector3[])rightSplineSetup.SplinePoints.Clone();
            Vector3 end = rightSplineSetup.SplinePoints[3];
            float before = _session.TryGetWorkingWorldPosition(3, out var kneeBefore) && _session.TryGetWorkingWorldPosition(2, out var hipBefore)
                ? Vector3.Distance(hipBefore, kneeBefore) : 0f;
            rightSplineSetup.SplinePoints[1] += new Vector3(0f, 0f, 25f);
            rightSplineSetup.SplinePoints[2] += new Vector3(0f, 0f, 12f);
            _session.SolveIk(rightFoot, end);
            bool footAtCurve = _session.TryGetWorkingWorldPosition(rightFoot, out var footSolved) && Vector3.Distance(footSolved, end) < 0.75f;
            float after = _session.TryGetWorkingWorldPosition(3, out var kneeAfter) && _session.TryGetWorkingWorldPosition(2, out var hipAfter)
                ? Vector3.Distance(hipAfter, kneeAfter) : 0f;
            bool lengthsOk = before > 1f && MathF.Abs(after - before) < 0.5f;
            splineOk = footAtCurve && lengthsOk;
            check("editor-spline-curve-handles-bend-limb", splineOk,
                splineOk ? "" : $"footAtCurve={footAtCurve} before={before:0.0} after={after:0.0}");
            Array.Copy(savedCurve, rightSplineSetup.SplinePoints, 4);
            _session.ResetPose();
        }
        else check("editor-spline-curve-handles-bend-limb", false, "right spline setup missing");
        _session.AutoKey = AutoKeyMode.Generate;

        static float AngleDeg(Quaternion a, Quaternion b)
        {
            float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))), 0f, 1f);
            return 2f * MathF.Acos(dot) * 180f / MathF.PI;
        }
    }

    /// <summary>Hidden tests for Foot Roll with a toe bone (heel, flat and toe zones), Foot Plant on an airborne
    /// foot and playback of a keyed IK target through the real play tick.</summary>
    internal void CheckFootRollPlantAndPlayback(Action<string, bool, string> check, int leftFootNode)
    {
        // Dedicated rig with a bent rest leg (so the ankle can go down and up), a foot and a toe bone.
        var scene = new ModelScene { FileName = "FootRollTest", FilePath = "FootRollTest" };
        scene.Nodes.Add(new NodeData { Name = "Root" });
        scene.Nodes.Add(new NodeData { Name = "mixamorig:Hips", Parent = 0, BasePosition = new Vector3(0, 100, 0) });
        scene.Nodes.Add(new NodeData { Name = "mixamorig:LeftUpLeg", Parent = 1 });
        scene.Nodes.Add(new NodeData { Name = "mixamorig:LeftLeg", Parent = 2, BasePosition = new Vector3(0, -42.43f, 15) });
        scene.Nodes.Add(new NodeData { Name = "mixamorig:LeftFoot", Parent = 3, BasePosition = new Vector3(0, -42.43f, -15) });
        scene.Nodes.Add(new NodeData { Name = "mixamorig:LeftToeBase", Parent = 4, BasePosition = new Vector3(0, -2, 10) });
        scene.Nodes[0].Children.Add(1);
        scene.Nodes[1].Children.Add(2);
        scene.Nodes[2].Children.Add(3);
        scene.Nodes[3].Children.Add(4);
        scene.Nodes[4].Children.Add(5);
        var anim = new AnimationData { Name = "FootRoll", Duration = 1.0, TicksPerSecond = 30, Fps = 30 };
        var rig = new AnimationEditSession(scene, anim) { AutoKey = AutoKeyMode.Off, HumanoidJointLimitsEnabled = false };
        const int foot = 4, toe = 5;
        rig.ResetPose();
        bool toeFound = rig.IkAutoToeNode(foot) == toe;
        rig.TryGetWorkingWorldPosition(foot, out var restFoot);
        rig.TryGetWorkingWorldPosition(3, out var restKnee);
        rig.TryGetReferenceLocal(foot, out _, out var refFootRot, out _);
        rig.SetIkLimb(foot, restFoot, 1f);
        rig.SetIkLimbFootRoll(foot, true);
        rig.SetIkLimbToeNode(foot, toe);
        if (rig.TryGetIkLimb(foot, out var rollSetup)) { rollSetup.HasPole = true; rollSetup.Pole = restKnee; rollSetup.FootPlant = false; rollSetup.HasGroundPlane = false; }
        float SolveFootY(Vector3 target, out float tiltDeg, out float tiltX)
        {
            rig.ResetPose();
            rig.SetIkLimb(foot, target, 1f);
            rig.SolveIkLimbs(false);
            rig.TryGetWorkingWorldPosition(foot, out var solved);
            rig.TryGetWorkingLocal(foot, out _, out var workRot, out _);
            Quaternion delta = Quaternion.Normalize(Quaternion.Inverse(Quaternion.Normalize(refFootRot)) * Quaternion.Normalize(workRot));
            Vector3 e = AnimationSampler.ToEuler(delta);
            tiltX = e.X;
            float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(refFootRot), Quaternion.Normalize(workRot))), 0f, 1f);
            tiltDeg = 2f * MathF.Acos(dot) * 180f / MathF.PI;
            return solved.Y;
        }
        float flatY = SolveFootY(restFoot, out float flatTilt, out float flatX);
        bool flatOk = toeFound && MathF.Abs(flatY - restFoot.Y) < 0.05f && flatTilt < 1.5f;
        check("editor-foot-roll-flat", flatOk, flatOk ? "" : $"toe={toeFound} y={flatY:0.00} tilt={flatTilt:0.0}deg");
        // Heel support: ankle below rest, foot pivots on the ball (heel/back of the foot takes the weight).
        float lowY = SolveFootY(new Vector3(0, restFoot.Y - 4f, 0), out float lowTilt, out float lowX);
        bool lowOk = MathF.Abs(lowY - (restFoot.Y - 4f)) < 0.15f && lowTilt > 2.0f;
        check("editor-foot-roll-heel-support", lowOk, lowOk ? "" : $"y={lowY:0.00} tilt={lowTilt:0.0}deg");
        // Toe support: ankle above rest, foot pivots on the heel (toes take the weight).
        float highY = SolveFootY(new Vector3(0, restFoot.Y + 6f, 0), out float highTilt, out float highX);
        bool highOk = MathF.Abs(highY - (restFoot.Y + 6f)) < 0.15f && highTilt > 2.0f && MathF.Sign(lowX) != MathF.Sign(highX);
        check("editor-foot-roll-toe-support", highOk, highOk ? "" : $"y={highY:0.00} tilt={highTilt:0.0}deg x={lowX:0.0}/{highX:0.0}");

        // Foot Plant must keep a foot that is already in the air at its height, and only stop sinking below ground.
        rig.ResetPose();
        rig.SetIkLimbFootRoll(foot, false);
        if (rig.TryGetIkLimb(foot, out var plantSetup)) { plantSetup.FootPlant = true; plantSetup.HasGroundPlane = true; plantSetup.GroundY = 12f; }
        Vector3 airTarget = new(0, 25f, 0);
        rig.SetIkLimb(foot, airTarget, 1f);
        rig.SolveIkLimbs(false);
        rig.TryGetWorkingWorldPosition(foot, out var airFoot);
        bool airOk = airFoot.Y > 24.5f;
        check("editor-foot-plant-keeps-air-foot-up", airOk, airOk ? "" : $"air foot lowered to y={airFoot.Y:0.00} (target {airTarget.Y:0.00})");
        Vector3 nearGround = new(0, 12.029f, 0);
        rig.ResetPose();
        rig.SetIkLimb(foot, nearGround, 1f);
        rig.SolveIkLimbs(false);
        rig.TryGetWorkingWorldPosition(foot, out var nearFoot);
        bool nearOk = nearFoot.Y > 12.02f;
        check("editor-foot-plant-no-snap-from-above", nearOk, nearOk ? "" : $"foot snapped down to y={nearFoot.Y:0.000} from target {nearGround.Y:0.000}");
        Vector3 belowGround = new(0, 11f, 0);
        rig.ResetPose();
        rig.SetIkLimb(foot, belowGround, 1f);
        rig.SolveIkLimbs(false);
        rig.TryGetWorkingWorldPosition(foot, out var groundFoot);
        bool groundOk = groundFoot.Y >= 11.95f;
        check("editor-foot-plant-stops-at-ground", groundOk, groundOk ? "" : $"foot went below ground to y={groundFoot.Y:0.00}");

        // Playback: a keyed IK target drives the limb at its key frame through the real play tick.
        if (_session == null || leftFootNode < 0)
        {
            check("editor-ik-playback-keyed-target", false, "editor session missing");
            return;
        }
        _session.AutoKey = AutoKeyMode.Generate;
        _session.ClearIkTargetKeys(leftFootNode);
        _session.SetCurrentFrame(0);
        _session.ResetPose();
        _lastIkFrameSync = int.MinValue;
        SyncIkHandlesToFrame();
        Vector3 playTarget = new(10f, 20f, 0f);
        _session.SetIkTargetKey(leftFootNode, 3, playTarget);
        int keysBeforePlay = SelfTestKeyCount(_session);
        _session.SetCurrentFrame(0);
        _lastIkFrameSync = int.MinValue;
        _playing = true;
        try
        {
            OnPlayTick();
            OnPlayTick();
            OnPlayTick();
        }
        finally
        {
            _playing = false;
            _playTimer?.Stop();
        }
        bool frameOk = _session.CurrentFrame == 3;
        bool footOk = _session.TryGetWorkingWorldPosition(leftFootNode, out var playFoot) &&
                      Vector3.Distance(playFoot, playTarget) < 0.5f;
        bool keysOk = SelfTestKeyCount(_session) == keysBeforePlay;
        bool playOk = frameOk && footOk && keysOk;
        check("editor-ik-playback-keyed-target", playOk,
            playOk ? "" : $"frame={_session.CurrentFrame} foot=({(_session.TryGetWorkingWorldPosition(leftFootNode, out var pf) ? pf.X : 0f):0.0},{(_session.TryGetWorkingWorldPosition(leftFootNode, out var pf2) ? pf2.Y : 0f):0.0},{(_session.TryGetWorkingWorldPosition(leftFootNode, out var pf3) ? pf3.Z : 0f):0.0}) keysChanged={!keysOk}");
        _session.ClearIkTargetKeys(leftFootNode);
        _session.SetCurrentFrame(0);
        _lastIkFrameSync = int.MinValue;
        SyncIkHandlesToFrame();
    }

    /// <summary>Hidden tests for the bone display styles and the hide-bones toggle of the preview.</summary>
    internal void CheckBoneDisplayStylesAndHide(Action<string, bool, string> check)
    {
        var renderer = _preview?.Renderer;
        if (renderer == null || BoneStyleCombo == null || ShowBonesToggle == null)
        {
            check("editor-bones-ui-setup", false, "preview or bone controls missing");
            return;
        }
        bool defaultOk = ShowBonesToggle.IsChecked == true && _showBones &&
                         BoneStyleCombo.SelectedIndex == (int)BoneDisplayStyle.Octahedral &&
                         renderer.PoseBoneStyle == BoneDisplayStyle.Octahedral && renderer.HasPoseHandles;
        check("editor-bones-default-octahedral", defaultOk,
            defaultOk ? "" : $"checked={ShowBonesToggle.IsChecked} index={BoneStyleCombo.SelectedIndex} style={renderer.PoseBoneStyle} handles={renderer.HasPoseHandles}");
        bool stylesOk = true;
        string styleDetail = "";
        for (int i = 0; i < 6; i++)
        {
            BoneStyleCombo.SelectedIndex = i;
            var expected = (BoneDisplayStyle)i;
            if (_boneStyle != expected || renderer.PoseBoneStyle != expected || !renderer.HasPoseHandles)
            {
                stylesOk = false;
                styleDetail = $"index={i} editor={_boneStyle} renderer={renderer.PoseBoneStyle} handles={renderer.HasPoseHandles}";
                break;
            }
        }
        check("editor-bones-styles-switch", stylesOk, styleDetail);
        BoneStyleCombo.SelectedIndex = 0;
        ShowBonesToggle.IsChecked = false;
        OnShowBonesToggle(ShowBonesToggle, new RoutedEventArgs());
        bool hiddenOk = !_showBones && !renderer.HasPoseHandles;
        ShowBonesToggle.IsChecked = true;
        OnShowBonesToggle(ShowBonesToggle, new RoutedEventArgs());
        bool shownOk = _showBones && renderer.HasPoseHandles;
        check("editor-bones-hide-toggle", hiddenOk && shownOk,
            hiddenOk && shownOk ? "" : $"hiddenOk={hiddenOk} shownOk={shownOk} showBones={_showBones} handles={renderer.HasPoseHandles}");
    }

    /// <summary>Checks target keys per frame and that frame changes attach the IK handles to the animated
    /// pose without deforming it; keyed targets only drive the limb inside their keyed frame span.</summary>
    internal void CheckIkTargetKeysAndFrameSync(Action<string, bool, string> check, int rightFootNode, int leftFootNode)
    {
        if (_session == null || _previewScene == null || rightFootNode < 0 || leftFootNode < 0)
        {
            check("editor-ik-key-sync-setup", false, "");
            return;
        }
        _session.AutoKey = AutoKeyMode.Generate;
        _lastIkFrameSync = int.MinValue;
        _session.SetCurrentFrame(0);
        SyncIkHandlesToFrame();

        // Move to a frame where the animation moves the right leg. Handles must follow that pose and the
        // working pose must stay exactly the animation pose (no solve, no keys, no undo).
        _session.SetCurrentFrame(10);
        _session.TryGetWorkingWorldPosition(rightFootNode, out var animatedRight10);
        int keysBefore = SelfTestKeyCount(_session);
        int undoBefore = _session.UndoHistoryKinds.Count;
        SyncIkHandlesToFrame();
        bool followsOk = _session.TryGetIkLimb(rightFootNode, out var rightSetup) &&
                         _ikAligned(rightSetup.Target, animatedRight10) &&
                         rightSetup.SplinePoints.Length == 4 && _ikAligned(rightSetup.SplinePoints[3], animatedRight10) &&
                         _session.TryGetWorkingWorldPosition(rightFootNode, out var rightNow) && _ikAligned(rightNow, animatedRight10) &&
                         SelfTestKeyCount(_session) == keysBefore && _session.UndoHistoryKinds.Count == undoBefore;
        check("editor-frame-sync-handles-follow-animation", followsOk,
            followsOk ? "" : $"rightFoot=({animatedRight10.X:0.0},{animatedRight10.Y:0.0},{animatedRight10.Z:0.0}) keys {keysBefore}->{SelfTestKeyCount(_session)}");
        bool leftFollowsOk = _session.TryGetIkLimb(leftFootNode, out var leftSetup) &&
                             _session.TryGetWorkingWorldPosition(leftFootNode, out var leftNow) &&
                             _ikAligned(leftSetup.Target, leftNow);
        check("editor-frame-sync-pole-follows-leg", leftFollowsOk,
            leftFollowsOk ? "" : "left foot handle does not follow the animation on frame change");

        // Target keys: linear interpolation between first and last key; outside that span the limb is free.
        Vector3 keyA = new(5f, 20f, 0f), keyB = new(15f, 20f, 0f);
        _session.SetIkTargetKey(leftFootNode, 5, keyA);
        _session.SetIkTargetKey(leftFootNode, 15, keyB);
        bool evalOk = _session.TryGetIkTargetKeyAtFrame(leftFootNode, 5, out var atA) && _ikAligned(atA, keyA) &&
                      _session.TryGetIkTargetKeyAtFrame(leftFootNode, 10, out var mid) && _ikAligned(mid, new Vector3(10f, 20f, 0f)) &&
                      _session.TryGetIkTargetKeyAtFrame(leftFootNode, 15, out var atB) && _ikAligned(atB, keyB) &&
                      !_session.TryGetIkTargetKeyAtFrame(leftFootNode, 4, out _) &&
                      !_session.TryGetIkTargetKeyAtFrame(leftFootNode, 16, out _);
        check("editor-ik-target-keys-interpolate", evalOk, evalOk ? "" : "target key interpolation or keyed span is wrong");

        // At frame 10 (inside the keyed span) the keyed target drives the limb display-only; no keys are written.
        _lastIkFrameSync = int.MinValue;
        int keysKeyed = SelfTestKeyCount(_session);
        int undoKeyed = _session.UndoHistoryKinds.Count;
        SyncIkHandlesToFrame();
        bool keyedDriveOk = _session.TryGetIkLimb(leftFootNode, out var keyedSetup) &&
                            _ikAligned(keyedSetup.Target, new Vector3(10f, 20f, 0f)) &&
                            _session.TryGetWorkingWorldPosition(leftFootNode, out var keyedFoot) &&
                            Vector3.Distance(keyedFoot, new Vector3(10f, 20f, 0f)) < 0.5f &&
                            SelfTestKeyCount(_session) == keysKeyed && _session.UndoHistoryKinds.Count == undoKeyed;
        check("editor-ik-target-key-drives-limb", keyedDriveOk,
            keyedDriveOk ? "" : $"foot=({(_session.TryGetWorkingWorldPosition(leftFootNode, out var kf) ? kf.X : 0f):0.0},{(_session.TryGetWorkingWorldPosition(leftFootNode, out var kf2) ? kf2.Y : 0f):0.0})");

        // Outside the keyed span the handle follows the animation again and the limb is not driven.
        _session.SetCurrentFrame(20);
        SyncIkHandlesToFrame();
        bool outsideOk = _session.TryGetIkLimb(leftFootNode, out var freeSetup) &&
                         _session.TryGetWorkingWorldPosition(leftFootNode, out var freeFoot) &&
                         _ikAligned(freeSetup.Target, freeFoot) && _ikAligned(freeFoot, new Vector3(10f, 10f, 0f));
        check("editor-ik-target-key-free-outside-span", outsideOk,
            outsideOk ? "" : "limb is still driven outside the keyed target span");

        // Back to frame 0 for the next hidden test.
        _session.ClearIkTargetKeys(leftFootNode);
        _session.SetCurrentFrame(0);
        _lastIkFrameSync = int.MinValue;
        SyncIkHandlesToFrame();
        static bool _ikAligned(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.05f;
    }

    internal void RunAutomatedSelfTests(Action<string, bool, string> check)
    {
        if (_session == null || _previewScene == null || _previewScene.Nodes.Count == 0)
        {
            check("editor-self-setup", false, "");
            return;
        }

        int bone = -1;
        foreach (int n in _poseHandleNodes)
        {
            if (n > 0 && n < _previewScene.Nodes.Count && _previewScene.Nodes[n].Parent >= 0) { bone = n; break; }
        }
        if (bone < 0)
            for (int i = 1; i < _previewScene.Nodes.Count; i++)
                if (_previewScene.Nodes[i].Parent >= 0) { bone = i; break; }
        if (bone < 0) { check("editor-self-bone", false, ""); return; }

        // 1. Selecting a bone must not change keys, undo history or modified bones.
        _session.AutoKey = AutoKeyMode.Generate;
        int keysSelect = SelfTestKeyCount(_session);
        int undoSelect = _session.UndoHistoryKinds.Count;
        int modifiedSelect = _session.ModifiedBones.Count;
        SelectPreviewBone(bone);
        check("editor-select-no-edit",
            SelfTestKeyCount(_session) == keysSelect && _session.UndoHistoryKinds.Count == undoSelect &&
            _session.ModifiedBones.Count == modifiedSelect,
            $"keys {keysSelect}->{SelfTestKeyCount(_session)} undo {undoSelect}->{_session.UndoHistoryKinds.Count}");

        // 2. Pressing a bone handle and moving 1 px (mouse jitter) must not rotate or key it.
        SelectPreviewBone(bone);
        int keysJitter = SelfTestKeyCount(_session);
        int undoJitter = _session.UndoHistoryKinds.Count;
        bool begun = BeginDirectPoseDrag(bone, 100f, 100f);
        if (begun)
        {
            OnPreviewPoseDrag(101f, 101f, 1f, 1f);
            OnPreviewPoseEnd();
        }
        check("editor-click-jitter-no-edit",
            begun && SelfTestKeyCount(_session) == keysJitter && _session.UndoHistoryKinds.Count == undoJitter,
            $"keys {keysJitter}->{SelfTestKeyCount(_session)} undo {undoJitter}->{_session.UndoHistoryKinds.Count}");

        // 3. Pressing empty space keeps the selected bone while orbiting; only a click release deselects.
        SelectPreviewBone(bone);
        bool emptyStart = OnPreviewPoseStart(-100000f, -100000f);
        check("editor-empty-press-keeps-selection", !emptyStart && _pickedBone == bone, $"picked={_pickedBone}");
        OnPreviewPoseClick();
        check("editor-empty-click-deselects", _pickedBone == -1, $"picked={_pickedBone}");

        // Find a two-bone limb end in the preview rig.
        int endNode = -1;
        foreach (var pair in _humanoid)
        {
            if (pair.Key is not (HumanBoneId.LeftFoot or HumanBoneId.RightFoot or HumanBoneId.LeftHand or HumanBoneId.RightHand)) continue;
            if (pair.Value >= 0 && pair.Value < _previewScene.Nodes.Count && _session.IkChainNodes(pair.Value, 2).Count >= 2)
            {
                endNode = pair.Value;
                break;
            }
        }
        if (endNode < 0)
        {
            for (int i = 1; i < _previewScene.Nodes.Count; i++)
                if (_session.IkChainNodes(i, 2).Count >= 2) { endNode = i; break; }
        }
        if (endNode < 0) { check("editor-self-ik-limb", false, ""); return; }

        // 4. Loading a rig with stale world-space spline points rebuilds the spline on the current pose.
        _session.ResetPose();
        _session.AutoKey = AutoKeyMode.Generate;
        if (_session.TryGetWorkingWorldPosition(endNode, out var endPos))
        {
            var record = new IkRigRecord();
            var far = new[] { new Vector3(500, 500, 500), new Vector3(600, 500, 500) };
            record.Limbs.Add(new IkRigLimbRecord
            {
                Bone = _previewScene.Nodes[endNode].Name ?? "",
                Target = IkRigStore.ToArray(endPos),
                Blend = 1f,
                UseSpline = true,
                SplineBones = 4,
                SplinePoints = new[] { IkRigStore.ToArray(far[0]), IkRigStore.ToArray(far[0]), IkRigStore.ToArray(far[1]), IkRigStore.ToArray(far[1]) }
            });
            ApplyIkRigRecordFull(record);
            bool rebuilt = _session.TryGetIkLimb(endNode, out var loaded) && loaded.UseSpline &&
                          loaded.SplinePoints.Length == 4 &&
                          Vector3.Distance(loaded.SplinePoints[3], endPos) < 0.5f;
            check("editor-rig-load-rebuilds-spline", rebuilt,
                rebuilt ? "" : "saved spline points were not rebuilt from the current pose");
        }

        // 5. Refreshing the IK panel (toggle states updated by code) must not solve for real nor write keys.
        _session.ResetPose();
        _session.IkChainLength = 2;
        if (_session.TryGetWorkingWorldPosition(endNode, out var endNow))
        {
            _session.SetIkLimb(endNode, endNow, 1f);
            _session.CreateIkSplineFromPose(endNode);
            if (_session.TryGetIkLimb(endNode, out var setup) && setup.SplinePoints.Length == 4)
            {
                var points = (Vector3[])setup.SplinePoints.Clone();
                points[1] += new Vector3(0.2f, 0.1f, 0f);
                points[2] += new Vector3(0.1f, 0.2f, 0f);
                _session.SetIkSplinePoints(endNode, points);
            }
            int keysIk = SelfTestKeyCount(_session);
            int undoIk = _session.UndoHistoryKinds.Count;
            SelectPreviewBone(endNode);
            check("editor-ik-panel-refresh-no-keys",
                SelfTestKeyCount(_session) == keysIk && _session.UndoHistoryKinds.Count == undoIk,
                $"keys {keysIk}->{SelfTestKeyCount(_session)} undo {undoIk}->{_session.UndoHistoryKinds.Count}");
        }
    }
}
