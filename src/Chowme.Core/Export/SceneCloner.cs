using System.Numerics;

namespace Chowme.Core;

/// <summary>Deep copy of a model scene used before export so the loaded model is never modified.</summary>
public static class SceneCloner
{
    public static ModelScene Clone(ModelScene source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var clone = new ModelScene
        {
            FilePath = source.FilePath,
            FileName = source.FileName,
            FormatName = source.FormatName,
            Bounds = source.Bounds,
            OriginalBounds = source.OriginalBounds,
            RescaleFactor = source.RescaleFactor,
            ImportSeconds = source.ImportSeconds,
            FileSizeBytes = source.FileSizeBytes
        };
        foreach (var node in source.Nodes)
        {
            clone.Nodes.Add(new NodeData
            {
                Name = node.Name,
                Parent = node.Parent,
                BaseLocal = node.BaseLocal,
                BasePosition = node.BasePosition,
                BaseRotation = node.BaseRotation,
                BaseScale = node.BaseScale
            });
        }
        foreach (var n in clone.Nodes)
        {
            // Children are rebuilt from Parent below.
            if (n.Parent >= 0 && n.Parent < clone.Nodes.Count) continue;
        }
        for (int i = 0; i < clone.Nodes.Count; i++)
        {
            int parent = clone.Nodes[i].Parent;
            if (parent >= 0 && parent < clone.Nodes.Count) clone.Nodes[parent].Children.Add(i);
        }

        foreach (var mat in source.Materials)
        {
            // Textures are immutable and shared; material fields are copied.
            clone.Materials.Add(mat.Clone());
        }
        foreach (var mesh in source.Meshes) clone.Meshes.Add(CloneMesh(mesh));
        foreach (var anim in source.Animations) clone.Animations.Add(CloneAnimation(anim));
        foreach (var tex in source.Textures) clone.Textures.Add(tex);
        foreach (var w in source.Warnings) clone.Warnings.Add(w);
        foreach (int hiddenNode in source.HiddenNodes) clone.HiddenNodes.Add(hiddenNode);
        foreach (int hiddenMesh in source.HiddenMeshes) clone.HiddenMeshes.Add(hiddenMesh);
        if (source.Vrm != null)
        {
            var v = source.Vrm;
            clone.Vrm = new VrmMetadata
            {
                SpecVersion = v.SpecVersion, Title = v.Title, Version = v.Version,
                License = v.License, Contact = v.Contact, Copyright = v.Copyright,
                AllowedUsage = v.AllowedUsage, CommercialUsage = v.CommercialUsage,
                HumanoidBones = v.HumanoidBones, ToonMaterialCount = v.ToonMaterialCount
            };
            clone.Vrm.Authors.AddRange(v.Authors);
        }
        return clone;
    }

    public static MeshData CloneMesh(MeshData mesh)
    {
        var copy = new MeshData
        {
            Name = mesh.Name,
            MaterialIndex = mesh.MaterialIndex,
            NodeIndex = mesh.NodeIndex,
            Vertices = (VertexData[])mesh.Vertices.Clone(),
            Indices = (uint[])mesh.Indices.Clone(),
            FaceIndices = (uint[])mesh.FaceIndices.Clone(),
            FaceSizes = (int[])mesh.FaceSizes.Clone(),
            WorldVertices = (VertexData[])mesh.WorldVertices.Clone(),
            IsSkinned = mesh.IsSkinned,
            Animated = mesh.Animated,
            MorphWeights = (float[])mesh.MorphWeights.Clone(),
            Dirty = mesh.Dirty
        };
        if (mesh.Skin != null)
        {
            copy.Skin = new SkinData
            {
                BoneNodes = (int[])mesh.Skin.BoneNodes.Clone(),
                BoneOffsets = (Matrix4x4[])mesh.Skin.BoneOffsets.Clone(),
                VertexBoneSlots = (int[])mesh.Skin.VertexBoneSlots.Clone(),
                VertexBoneWeights = (float[])mesh.Skin.VertexBoneWeights.Clone()
            };
        }
        foreach (var mt in mesh.MorphTargets)
        {
            copy.MorphTargets.Add(new MorphTargetData
            {
                Name = mt.Name,
                Vertices = (VertexData[])mt.Vertices.Clone()
            });
        }
        return copy;
    }

    public static AnimationData CloneAnimation(AnimationData anim)
    {
        var copy = new AnimationData
        {
            Name = anim.Name,
            Duration = anim.Duration,
            TicksPerSecond = anim.TicksPerSecond,
            Fps = anim.Fps,
            Loop = anim.Loop
        };
        foreach (var ch in anim.Channels)
            copy.Channels.Add(AnimationCloner.CloneChannel(ch));
        foreach (var mc in anim.MorphChannels)
        {
            copy.MorphChannels.Add(new MorphChannelData
            {
                MeshIndex = mc.MeshIndex,
                TargetIndex = mc.TargetIndex,
                Keys = mc.Keys.Select(AnimationCloner.CloneKey).ToArray()
            });
        }
        foreach (var ev in anim.Events)
            copy.Events.Add(new AnimationEventData { Name = ev.Name, Time = ev.Time, Data = ev.Data });
        foreach (var marker in anim.Markers)
            copy.Markers.Add(new AnimationMarkerData { Name = marker.Name, Time = marker.Time, Note = marker.Note });
        foreach (var constraint in anim.Constraints)
            copy.Constraints.Add(new AnimationConstraintData
            {
                Name = constraint.Name,
                Kind = constraint.Kind,
                NodeIndex = constraint.NodeIndex,
                TargetNode = constraint.TargetNode,
                TargetPosition = constraint.TargetPosition,
                Weight = constraint.Weight,
                Enabled = constraint.Enabled
            });
        foreach (var layer in anim.Layers)
        {
            var layerCopy = new AnimationLayerData
            {
                Name = layer.Name,
                Weight = layer.Weight,
                Blend = layer.Blend,
                Enabled = layer.Enabled,
                MaskNodes = new HashSet<int>(layer.MaskNodes),
                Animation = AnimationCloner.Clone(layer.Animation)
            };
            layerCopy.Animation.Layers.Clear();
            layerCopy.Animation.Events.Clear();
            layerCopy.Animation.Markers.Clear();
            layerCopy.Animation.Constraints.Clear();
            copy.Layers.Add(layerCopy);
        }
        return copy;
    }
}
