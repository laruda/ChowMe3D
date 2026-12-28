using System.Numerics;

namespace Chowme.Core;

/// <summary>Applies Muscle Groups Assistant sliders to a session and keeps pinned ankles or toes in place by moving the hips.</summary>
public sealed class MuscleGroupDriver
{
    private readonly AnimationEditSession _session;
    private readonly IReadOnlyDictionary<HumanBoneId, int> _map;
    private Vector3 _left = Vector3.UnitX, _up = Vector3.UnitY, _forward = Vector3.UnitZ;

    public bool PinAnkles { get; set; }
    public bool PinToes { get; set; }
    public Dictionary<int, Vector3> PinTargets { get; } = new();

    public MuscleGroupDriver(AnimationEditSession session, IReadOnlyDictionary<HumanBoneId, int> map)
    {
        _session = session;
        _map = map;
        BuildAxes();
    }

    // Character orientation from the model rest pose, so rotated models still bend in their own axes.
    private void BuildAxes()
    {
        if (!TryRest(HumanBoneId.Hips, out var hips) || !TryRest(HumanBoneId.Head, out var head) ||
            !TryRest(HumanBoneId.LeftUpperArm, out var leftArm) || !TryRest(HumanBoneId.RightUpperArm, out var rightArm)) return;
        Vector3 up = head - hips;
        if (up.LengthSquared() < 1e-10f) return;
        up = Vector3.Normalize(up);
        Vector3 left = leftArm - rightArm;
        left -= up * Vector3.Dot(left, up);
        if (left.LengthSquared() < 1e-10f) return;
        left = Vector3.Normalize(left);
        Vector3 forward = Vector3.Cross(left, up);
        if (forward.LengthSquared() < 1e-10f) return;
        forward = Vector3.Normalize(forward);
        if (TryRest(HumanBoneId.LeftToes, out var toes) && TryRest(HumanBoneId.LeftFoot, out var foot))
        {
            Vector3 toeDir = toes - foot;
            toeDir -= up * Vector3.Dot(toeDir, up);
            if (toeDir.LengthSquared() > 1e-10f && Vector3.Dot(Vector3.Normalize(toeDir), forward) < 0f) forward = -forward;
        }
        _left = left;
        _up = up;
        _forward = forward;
    }

    private bool TryRest(HumanBoneId id, out Vector3 position)
    {
        position = default;
        return _map.TryGetValue(id, out int node) && _session.TryGetRestWorldPosition(node, out position);
    }

    private Vector3 AxisVector(int axis) => axis == 0 ? _left : axis == 1 ? _up : _forward;

    public bool HasHumanoid => _map.Count > 0;

    public IEnumerable<int> MappedNodes(MuscleControlDef control) => MuscleGroups.MappedNodes(control, _map);

    /// <summary>Stores the world positions of the parts to pin. With clear, old targets are discarded.</summary>
    public void CapturePins(bool clear)
    {
        if (clear) PinTargets.Clear();
        if (_map.Count == 0) return;
        void Add(HumanBoneId id)
        {
            if (!_map.TryGetValue(id, out int node) || PinTargets.ContainsKey(node)) return;
            if (_session.TryGetWorkingWorldPosition(node, out var position)) PinTargets[node] = position;
        }
        if (PinAnkles)
        {
            Add(HumanBoneId.LeftFoot);
            Add(HumanBoneId.RightFoot);
        }
        if (PinToes)
        {
            Add(HumanBoneId.LeftToes);
            Add(HumanBoneId.RightToes);
        }
    }

    /// <summary>Applies one slider delta in the range -2..2. Returns true when any bone changed.</summary>
    public bool Apply(MuscleControlDef def, float delta)
    {
        if (MathF.Abs(delta) < 1e-5f || _map.Count == 0) return false;
        float scale = delta * def.MaxDegrees * (MathF.PI / 180f);
        bool any = false;
        foreach (var rotation in def.Rotations)
        {
            if (!_map.TryGetValue(rotation.Bone, out int node)) continue;
            if (_session.RotateBoneWorldAxis(node, AxisVector(rotation.Axis), scale * rotation.Factor)) any = true;
        }
        if (any && def.Group == MuscleGroups.Lower) RestorePins();
        return any;
    }

    /// <summary>Moves the hips so the pinned parts return to their stored world positions, then uses a two-bone
    /// IK correction on each leg so every pinned part stays exact even when the pose is not symmetric.</summary>
    public void RestorePins()
    {
        if (PinTargets.Count == 0 || !_map.TryGetValue(HumanBoneId.Hips, out int hips)) return;
        // With both pins on, ankles have priority.
        var active = new List<int>();
        if (PinAnkles)
        {
            if (_map.TryGetValue(HumanBoneId.LeftFoot, out int lf) && PinTargets.ContainsKey(lf)) active.Add(lf);
            if (_map.TryGetValue(HumanBoneId.RightFoot, out int rf) && PinTargets.ContainsKey(rf)) active.Add(rf);
        }
        if (active.Count == 0 && PinToes)
        {
            if (_map.TryGetValue(HumanBoneId.LeftToes, out int lt) && PinTargets.ContainsKey(lt)) active.Add(lt);
            if (_map.TryGetValue(HumanBoneId.RightToes, out int rt) && PinTargets.ContainsKey(rt)) active.Add(rt);
        }
        if (active.Count == 0) return;
        Vector3 sum = Vector3.Zero;
        int count = 0;
        foreach (int node in active)
        {
            if (!_session.TryGetWorkingWorldPosition(node, out var current)) continue;
            sum += PinTargets[node] - current;
            count++;
        }
        if (count == 0) return;
        if (sum.LengthSquared() > 1e-14f) _session.MoveBoneWorldDelta(hips, sum / count);
        // Moving the hips keeps the midpoint of both feet. The IK pass removes the remaining difference per leg
        // using the real humanoid leg bones, not the transform helper nodes some FBX rigs insert between them.
        // If one foot target is briefly out of reach, move the hips toward it and solve both legs again.
        int oldPole = _session.IkPoleNode;
        try
        {
            for (int pass = 0; pass < 12; pass++)
            {
                Vector3 remaining = Vector3.Zero;
                int remainingCount = 0;
                float maxDriftSq = 0f;
                foreach (int node in active)
                {
                    if (!_session.TryGetWorkingWorldPosition(node, out var current)) continue;
                    Vector3 target = PinTargets[node];
                    if (Vector3.DistanceSquared(current, target) > 1e-12f && TryLegChain(node, out int upper, out int mid))
                    {
                        // The current knee (or foot, for toes) gives the bend direction so the correction keeps the leg plane.
                        _session.IkPoleNode = mid;
                        _session.SolveTwoBoneIkByNodes(upper, mid, node, target);
                        _session.TryGetWorkingWorldPosition(node, out current);
                    }
                    Vector3 residual = target - current;
                    float driftSq = residual.LengthSquared();
                    if (driftSq < 1e-10f) continue;
                    remaining += residual;
                    remainingCount++;
                    if (driftSq > maxDriftSq) maxDriftSq = driftSq;
                }
                if (remainingCount == 0 || maxDriftSq < 1e-10f || remaining.LengthSquared() < 1e-16f) break;
                _session.MoveBoneWorldDelta(hips, remaining / remainingCount);
            }
        }
        finally
        {
            _session.IkPoleNode = oldPole;
        }
    }

    private bool TryLegChain(int pinnedNode, out int upper, out int mid)
    {
        upper = -1;
        mid = -1;
        if (_map.TryGetValue(HumanBoneId.LeftFoot, out int lf) && pinnedNode == lf &&
            _map.TryGetValue(HumanBoneId.LeftUpperLeg, out int lu) && _map.TryGetValue(HumanBoneId.LeftLowerLeg, out int ll))
        { upper = lu; mid = ll; return true; }
        if (_map.TryGetValue(HumanBoneId.RightFoot, out int rf) && pinnedNode == rf &&
            _map.TryGetValue(HumanBoneId.RightUpperLeg, out int ru) && _map.TryGetValue(HumanBoneId.RightLowerLeg, out int rl))
        { upper = ru; mid = rl; return true; }
        if (_map.TryGetValue(HumanBoneId.LeftToes, out int lt) && pinnedNode == lt &&
            _map.TryGetValue(HumanBoneId.LeftLowerLeg, out int ll2) && _map.TryGetValue(HumanBoneId.LeftFoot, out int lf2))
        { upper = ll2; mid = lf2; return true; }
        if (_map.TryGetValue(HumanBoneId.RightToes, out int rt) && pinnedNode == rt &&
            _map.TryGetValue(HumanBoneId.RightLowerLeg, out int rl2) && _map.TryGetValue(HumanBoneId.RightFoot, out int rf2))
        { upper = rl2; mid = rf2; return true; }
        return false;
    }
}
