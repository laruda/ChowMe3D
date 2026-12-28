using System.Numerics;

namespace Chowme.Core;

/// <summary>Splits an animation into an in-place clip and a root motion clip.</summary>
public static class RootMotion
{
    /// <summary>
    /// Removes the horizontal root movement (X/Z) from the animation and returns it as a separate clip.
    /// The in-place clip keeps the starting root X/Z and all vertical (Y) movement.
    /// </summary>
    public static (AnimationData InPlace, AnimationData Root) Split(AnimationData animation, int rootNodeIndex)
    {
        ArgumentNullException.ThrowIfNull(animation);
        var inPlace = SceneCloner.CloneAnimation(animation);
        var root = new AnimationData
        {
            Name = animation.Name + "_RootMotion",
            Duration = animation.Duration,
            TicksPerSecond = animation.TicksPerSecond
        };

        var sourceChannel = animation.Channels.FirstOrDefault(c => c.NodeIndex == rootNodeIndex);
        var posKeys = sourceChannel?.PositionKeys ?? Array.Empty<VectorKeyData>();
        VectorKeyData[] rootKeys;
        if (posKeys.Length == 0)
        {
            // No root translation to extract: keep a valid, playable clip with no movement.
            double duration = Math.Max(animation.Duration, 0.0001);
            rootKeys = new[]
            {
                new VectorKeyData { Time = 0, Value = Vector3.Zero },
                new VectorKeyData { Time = duration, Value = Vector3.Zero }
            };
        }
        else
        {
            Vector3 start = posKeys[0].Value;
            rootKeys = new VectorKeyData[posKeys.Length];
            for (int i = 0; i < posKeys.Length; i++)
            {
                // Keep interpolation and the tangents of the kept axes; the flat axis gets zero tangents.
                var k = posKeys[i];
                var copy = AnimationCloner.CloneKey(k);
                copy.Value = new Vector3(k.Value.X - start.X, 0f, k.Value.Z - start.Z);
                copy.InTangent = new Vector3(k.InTangent.X, 0f, k.InTangent.Z);
                copy.OutTangent = new Vector3(k.OutTangent.X, 0f, k.OutTangent.Z);
                rootKeys[i] = copy;
            }

            var inPlaceChannel = inPlace.Channels.First(c => c.NodeIndex == rootNodeIndex);
            var inPlaceKeys = new VectorKeyData[posKeys.Length];
            for (int i = 0; i < posKeys.Length; i++)
            {
                var k = posKeys[i];
                var copy = AnimationCloner.CloneKey(k);
                copy.Value = new Vector3(start.X, k.Value.Y, start.Z);
                copy.InTangent = new Vector3(0f, k.InTangent.Y, 0f);
                copy.OutTangent = new Vector3(0f, k.OutTangent.Y, 0f);
                inPlaceKeys[i] = copy;
            }
            inPlaceChannel.PositionKeys = inPlaceKeys;
        }

        root.Channels.Add(new AnimationChannelData
        {
            NodeIndex = rootNodeIndex,
            PositionKeys = rootKeys
        });
        return (inPlace, root);
    }

    /// <summary>Picks the best root bone: mapped Hips first, then the first root node with position keys.</summary>
    public static int FindRootNode(ModelScene scene, IReadOnlyDictionary<HumanBoneId, int>? humanoid, AnimationData animation)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(animation);
        if (humanoid != null && humanoid.TryGetValue(HumanBoneId.Hips, out int hips) && hips >= 0 && hips < scene.Nodes.Count)
            return hips;
        foreach (var ch in animation.Channels)
        {
            if (ch.PositionKeys.Length == 0 || ch.NodeIndex < 0 || ch.NodeIndex >= scene.Nodes.Count) continue;
            if (scene.Nodes[ch.NodeIndex].Parent < 0) return ch.NodeIndex;
        }
        var first = animation.Channels.FirstOrDefault(c => c.PositionKeys.Length > 0);
        return first?.NodeIndex ?? -1;
    }
}
