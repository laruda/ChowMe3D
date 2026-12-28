using System.Numerics;

namespace Chowme.Core;

/// <summary>Scene and animations ready to be written by an exporter.</summary>
public sealed class ExportPrepared
{
    public ModelScene Scene { get; set; } = null!;
    public List<AnimationData> Animations { get; set; } = new();
    public List<ColliderShape> Colliders { get; set; } = new();
}

/// <summary>Applies the game export options to a copy of the scene.</summary>
public static class ExportProcessor
{
    public static ExportPrepared Prepare(ModelScene source, ExportOptions options, IReadOnlyList<AnimationData>? animations,
        IReadOnlyDictionary<HumanBoneId, int>? humanoid)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new ExportOptions();
        options = options.Clone();
        options.Normalize();

        var scene = SceneCloner.Clone(source);
        var anims = (animations ?? source.Animations).Where(a => a.Playable).Select(SceneCloner.CloneAnimation).ToList();
        for (int i = 0; i < anims.Count; i++)
        {
            bool hasLayers = anims[i].Layers.Any(l => l.Enabled && l.Weight > 1e-6f);
            bool hasConstraints = anims[i].Constraints.Any(c => c.Enabled && c.Weight > 1e-6f);
            if (hasLayers || hasConstraints)
                anims[i] = AnimationStudio.Bake(source, anims[i]);
        }

        if (options.StripBonePrefixes) StripBonePrefixes(scene);
        if (options.PruneWeights) PruneWeights(scene);
        if (options.LodLevels > 0) MeshLodGenerator.AddLods(scene, options.LodLevels);

        var colliders = new List<ColliderShape>();
        if (options.Colliders)
        {
            colliders = ColliderGenerator.Generate(scene, humanoid);
            ColliderGenerator.AddToScene(scene, colliders);
        }

        Matrix4x4 transform = BuildTransform(options);
        if (!IsIdentity(transform))
        {
            var root = new NodeData { Name = "ChowmeExportRoot", Parent = -1, BaseLocal = transform };
            if (Matrix4x4.Decompose(transform, out var scale, out var rot, out var pos)
                && float.IsFinite(scale.X) && float.IsFinite(rot.X) && float.IsFinite(pos.X))
            {
                root.BasePosition = pos;
                root.BaseRotation = rot;
                root.BaseScale = scale;
            }
            int rootIndex = scene.Nodes.Count;
            scene.Nodes.Add(root);
            for (int i = 0; i < rootIndex; i++)
            {
                int parent = scene.Nodes[i].Parent;
                if (parent < 0 || parent >= rootIndex || parent == i)
                {
                    scene.Nodes[i].Parent = rootIndex;
                    root.Children.Add(i);
                }
            }
        }

        var exported = new List<AnimationData>();
        foreach (var anim in anims)
        {
            string name = FormatAnimationName(anim.Name, options.Naming);
            if (options.SeparateRootMotion)
            {
                int rootNode = RootMotion.FindRootNode(scene, humanoid, anim);
                if (rootNode >= 0)
                {
                    var (inPlace, root) = RootMotion.Split(anim, rootNode);
                    inPlace.Name = name + "_InPlace";
                    root.Name = name + "_RootMotion";
                    exported.Add(inPlace);
                    exported.Add(root);
                    continue;
                }
            }
            anim.Name = name;
            exported.Add(anim);
        }
        scene.Animations.Clear();
        scene.Animations.AddRange(exported);
        return new ExportPrepared { Scene = scene, Animations = exported, Colliders = colliders };
    }

    public static string FormatAnimationName(string name, ExportNaming naming)
    {
        string clean = string.IsNullOrWhiteSpace(name) ? "Animation" : name.Trim();
        return naming == ExportNaming.Unity ? $"Armature|{clean}" : clean;
    }

    private static Matrix4x4 BuildTransform(ExportOptions options)
    {
        Matrix4x4 m = Matrix4x4.CreateScale(options.Scale);
        if (options.Axis == ExportAxis.ZUp) m *= Matrix4x4.CreateRotationX(MathF.PI / 2f);
        switch (options.Forward)
        {
            case ExportForward.PosZ: m *= Matrix4x4.CreateRotationY(MathF.PI); break;
            case ExportForward.PosX: m *= Matrix4x4.CreateRotationY(-MathF.PI / 2f); break;
        }
        return m;
    }

    private static bool IsIdentity(Matrix4x4 m) =>
        MathF.Abs(m.M11 - 1f) < 1e-6f && MathF.Abs(m.M22 - 1f) < 1e-6f && MathF.Abs(m.M33 - 1f) < 1e-6f
        && MathF.Abs(m.M41) < 1e-7f && MathF.Abs(m.M42) < 1e-7f && MathF.Abs(m.M43) < 1e-7f
        && MathF.Abs(m.M12) < 1e-7f && MathF.Abs(m.M13) < 1e-7f
        && MathF.Abs(m.M21) < 1e-7f && MathF.Abs(m.M23) < 1e-7f
        && MathF.Abs(m.M31) < 1e-7f && MathF.Abs(m.M32) < 1e-7f;

    private static void StripBonePrefixes(ModelScene scene)
    {
        foreach (var node in scene.Nodes)
        {
            string name = node.Name ?? "";
            int cut = Math.Max(name.LastIndexOf(':'), name.LastIndexOf('|'));
            if (cut >= 0 && cut + 1 < name.Length) name = name[(cut + 1)..];
            else
            {
                foreach (string prefix in new[] { "mixamorig", "Armature", "Bip01", "Bip001" })
                {
                    if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length
                        && (name[prefix.Length] == '_' || name[prefix.Length] == '-' || name[prefix.Length] == ' '))
                    {
                        name = name[(prefix.Length + 1)..];
                        break;
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(name)) node.Name = name.Trim();
        }
    }

    /// <summary>Drops tiny weights, normalizes every vertex and removes skin bones without weight.</summary>
    private static void PruneWeights(ModelScene scene)
    {
        foreach (var mesh in scene.Meshes)
        {
            if (!mesh.IsSkinned || mesh.Skin == null) continue;
            var skin = mesh.Skin;
            int vcount = mesh.Vertices.Length;
            int slots = skin.BoneNodes.Length;
            if (slots == 0 || skin.VertexBoneSlots.Length < vcount * 4 || skin.VertexBoneWeights.Length < vcount * 4) continue;

            var total = new float[slots];
            for (int vi = 0; vi < vcount; vi++)
            {
                int b4 = vi * 4;
                float sum = 0f;
                for (int k = 0; k < 4; k++)
                {
                    float w = skin.VertexBoneWeights[b4 + k];
                    int slot = skin.VertexBoneSlots[b4 + k];
                    if (!float.IsFinite(w) || w <= 0f || slot < 0 || slot >= slots)
                    {
                        skin.VertexBoneWeights[b4 + k] = 0f;
                        continue;
                    }
                    if (w < 0.001f)
                    {
                        skin.VertexBoneWeights[b4 + k] = 0f;
                        continue;
                    }
                    sum += w;
                }
                if (sum <= 1e-6f)
                {
                    for (int k = 0; k < 4; k++) skin.VertexBoneWeights[b4 + k] = 0f;
                    continue;
                }
                for (int k = 0; k < 4; k++)
                {
                    float w = skin.VertexBoneWeights[b4 + k] / sum;
                    skin.VertexBoneWeights[b4 + k] = w;
                    int slot = skin.VertexBoneSlots[b4 + k];
                    if (w > 0f && slot >= 0 && slot < slots) total[slot] += w;
                }
            }

            var remap = new int[slots];
            var newBones = new List<int>();
            var newOffsets = new List<Matrix4x4>();
            for (int s = 0; s < slots; s++)
            {
                if (total[s] <= 1e-6f)
                {
                    remap[s] = -1;
                    continue;
                }
                remap[s] = newBones.Count;
                newBones.Add(skin.BoneNodes[s]);
                newOffsets.Add(s < skin.BoneOffsets.Length ? skin.BoneOffsets[s] : Matrix4x4.Identity);
            }
            if (newBones.Count == 0)
            {
                mesh.IsSkinned = false;
                mesh.Skin = null;
                continue;
            }
            for (int vi = 0; vi < vcount; vi++)
            {
                int b4 = vi * 4;
                for (int k = 0; k < 4; k++)
                {
                    float w = skin.VertexBoneWeights[b4 + k];
                    int slot = skin.VertexBoneSlots[b4 + k];
                    int mapped = w > 0f && slot >= 0 && slot < slots ? remap[slot] : -1;
                    if (mapped < 0)
                    {
                        skin.VertexBoneWeights[b4 + k] = 0f;
                        skin.VertexBoneSlots[b4 + k] = 0;
                    }
                    else
                    {
                        skin.VertexBoneSlots[b4 + k] = mapped;
                    }
                }
            }
            skin.BoneNodes = newBones.ToArray();
            skin.BoneOffsets = newOffsets.ToArray();
        }
    }
}
