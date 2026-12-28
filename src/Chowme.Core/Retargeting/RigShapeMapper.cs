using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Fills humanoid bones that name detection missed by comparing the rest skeleton shape with a canonical
/// humanoid layout: hierarchy depth (canonical parent), normalized height (hips to head) and left/right side.
/// Only assigns a bone when the best candidate is close enough to the expected place.
/// </summary>
public static class RigShapeMapper
{
    public const float DefaultThreshold = 0.30f;

    private sealed record Slot(HumanBoneId Id, HumanBoneId[] Parents, float Side, float Height);

    // Canonical humanoid layout: Side > 0 is left, Height is measured from the hips in units of hips->head.
    private static readonly Slot[] Layout =
    {
        new(HumanBoneId.Spine, new[] { HumanBoneId.Hips }, 0f, 0.14f),
        new(HumanBoneId.Chest, new[] { HumanBoneId.Spine, HumanBoneId.Hips }, 0f, 0.29f),
        new(HumanBoneId.UpperChest, new[] { HumanBoneId.Chest, HumanBoneId.Spine }, 0f, 0.43f),
        new(HumanBoneId.Neck, new[] { HumanBoneId.UpperChest, HumanBoneId.Chest, HumanBoneId.Spine }, 0f, 0.71f),
        new(HumanBoneId.Head, new[] { HumanBoneId.Neck, HumanBoneId.UpperChest, HumanBoneId.Chest }, 0f, 1.00f),
        new(HumanBoneId.LeftShoulder, new[] { HumanBoneId.UpperChest, HumanBoneId.Chest }, 0.21f, 0.64f),
        new(HumanBoneId.LeftUpperArm, new[] { HumanBoneId.LeftShoulder, HumanBoneId.UpperChest, HumanBoneId.Chest }, 0.36f, 0.64f),
        new(HumanBoneId.LeftLowerArm, new[] { HumanBoneId.LeftUpperArm }, 0.57f, 0.64f),
        new(HumanBoneId.LeftHand, new[] { HumanBoneId.LeftLowerArm }, 0.79f, 0.64f),
        new(HumanBoneId.RightShoulder, new[] { HumanBoneId.UpperChest, HumanBoneId.Chest }, -0.21f, 0.64f),
        new(HumanBoneId.RightUpperArm, new[] { HumanBoneId.RightShoulder, HumanBoneId.UpperChest, HumanBoneId.Chest }, -0.36f, 0.64f),
        new(HumanBoneId.RightLowerArm, new[] { HumanBoneId.RightUpperArm }, -0.57f, 0.64f),
        new(HumanBoneId.RightHand, new[] { HumanBoneId.RightLowerArm }, -0.79f, 0.64f),
        new(HumanBoneId.LeftUpperLeg, new[] { HumanBoneId.Hips }, 0.11f, -0.07f),
        new(HumanBoneId.LeftLowerLeg, new[] { HumanBoneId.LeftUpperLeg }, 0.11f, -0.57f),
        new(HumanBoneId.LeftFoot, new[] { HumanBoneId.LeftLowerLeg }, 0.11f, -1.29f),
        new(HumanBoneId.LeftToes, new[] { HumanBoneId.LeftFoot }, 0.11f, -1.36f),
        new(HumanBoneId.RightUpperLeg, new[] { HumanBoneId.Hips }, -0.11f, -0.07f),
        new(HumanBoneId.RightLowerLeg, new[] { HumanBoneId.RightUpperLeg }, -0.11f, -0.57f),
        new(HumanBoneId.RightFoot, new[] { HumanBoneId.RightLowerLeg }, -0.11f, -1.29f),
        new(HumanBoneId.RightToes, new[] { HumanBoneId.RightFoot }, -0.11f, -1.36f)
    };

    /// <summary>Assigns missing bones into <paramref name="map"/>. Returns how many bones were assigned by shape.</summary>
    public static int Assign(ModelScene scene, Dictionary<HumanBoneId, int> map, float threshold = DefaultThreshold)
    {
        if (scene == null || scene.Nodes.Count < 4 || map == null) return 0;
        int n = scene.Nodes.Count;
        var rest = RestGlobals(scene);
        var used = new HashSet<int>(map.Values);
        int assigned = 0;

        // Hips: the skeleton branch that contains most bones.
        if (!map.ContainsKey(HumanBoneId.Hips))
        {
            var subtree = new int[n];
            for (int i = 0; i < n; i++) subtree[i] = 1;
            var order = AnimationRetargeter.TopologicalOrder(scene);
            for (int k = order.Length - 1; k >= 0; k--)
            {
                int i = order[k];
                int p = scene.Nodes[i].Parent;
                if (p >= 0 && p < n && p != i) subtree[p] += subtree[i];
            }
            int best = -1, bestCount = 0;
            for (int i = 1; i < n; i++)
            {
                if (used.Contains(i)) continue;
                if (subtree[i] > bestCount) { best = i; bestCount = subtree[i]; }
            }
            if (best < 0 || bestCount < Math.Max(3, n / 3)) return 0;
            map[HumanBoneId.Hips] = best;
            used.Add(best);
            assigned++;
        }

        int hips = map[HumanBoneId.Hips];
        // Head: highest node above the hips (fallback up axis is +Y).
        if (!map.ContainsKey(HumanBoneId.Head))
        {
            int best = -1;
            float bestHeight = rest[hips].Translation.Y;
            for (int i = 1; i < n; i++)
            {
                if (used.Contains(i)) continue;
                float y = rest[i].Translation.Y;
                if (y > bestHeight + 1e-5f)
                {
                    bestHeight = y;
                    best = i;
                }
            }
            if (best < 0) return assigned;
            map[HumanBoneId.Head] = best;
            used.Add(best);
            assigned++;
        }

        int head = map[HumanBoneId.Head];
        Vector3 hipsPos = rest[hips].Translation;
        Vector3 headPos = rest[head].Translation;
        Vector3 headVec = headPos - hipsPos;
        float height = headVec.Length();
        if (height < 1e-5f) return assigned;
        Vector3 up = headVec / height;

        // Left direction from bones already mapped by name, otherwise world +X.
        Vector3 leftDir = default;
        bool hasLeft = false;
        foreach (var (l, r) in new[]
                 {
                     (HumanBoneId.LeftUpperArm, HumanBoneId.RightUpperArm),
                     (HumanBoneId.LeftUpperLeg, HumanBoneId.RightUpperLeg),
                     (HumanBoneId.LeftHand, HumanBoneId.RightHand),
                     (HumanBoneId.LeftFoot, HumanBoneId.RightFoot),
                     (HumanBoneId.LeftShoulder, HumanBoneId.RightShoulder)
                 })
        {
            if (!map.TryGetValue(l, out int ln) || !map.TryGetValue(r, out int rn)) continue;
            Vector3 candidate = rest[ln].Translation - rest[rn].Translation;
            candidate -= up * Vector3.Dot(candidate, up);
            if (candidate.LengthSquared() > 1e-8f)
            {
                leftDir = Vector3.Normalize(candidate);
                hasLeft = true;
                break;
            }
        }
        if (!hasLeft)
        {
            Vector3 candidate = Vector3.UnitX - up * Vector3.Dot(Vector3.UnitX, up);
            if (candidate.LengthSquared() < 1e-8f) candidate = Vector3.UnitZ - up * Vector3.Dot(Vector3.UnitZ, up);
            if (candidate.LengthSquared() < 1e-8f) return assigned;
            leftDir = Vector3.Normalize(candidate);
        }

        foreach (var slot in Layout)
        {
            if (map.ContainsKey(slot.Id)) continue;
            var allowedParents = new HashSet<int>();
            foreach (var parentId in slot.Parents)
                if (map.TryGetValue(parentId, out int parentNode)) allowedParents.Add(parentNode);
            if (allowedParents.Count == 0) continue;

            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 1; i < n; i++)
            {
                if (used.Contains(i)) continue;
                if (!allowedParents.Contains(scene.Nodes[i].Parent)) continue;
                Vector3 offset = rest[i].Translation - hipsPos;
                float side = Vector3.Dot(offset, leftDir) / height;
                float y = Vector3.Dot(offset, up) / height;
                if (MathF.Abs(slot.Side) > 1e-4f)
                {
                    if (slot.Side > 0 && side < 0.02f) continue;
                    if (slot.Side < 0 && side > -0.02f) continue;
                }
                float distance = MathF.Sqrt((side - slot.Side) * (side - slot.Side) + (y - slot.Height) * (y - slot.Height));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }
            if (best < 0 || bestDistance > threshold) continue;
            map[slot.Id] = best;
            used.Add(best);
            assigned++;
        }
        return assigned;
    }

    private static Matrix4x4[] RestGlobals(ModelScene scene)
    {
        int n = scene.Nodes.Count;
        var globals = new Matrix4x4[n];
        foreach (int i in AnimationRetargeter.TopologicalOrder(scene))
        {
            int parent = scene.Nodes[i].Parent;
            globals[i] = parent >= 0 && parent < n && parent != i
                ? scene.Nodes[i].BaseLocal * globals[parent]
                : scene.Nodes[i].BaseLocal;
        }
        return globals;
    }
}
