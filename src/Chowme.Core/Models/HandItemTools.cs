using System.Numerics;

namespace Chowme.Core;

/// <summary>One item or weapon model attached to a hand (or any other node) of the target scene.</summary>
public sealed class HandItemInfo
{
    public string Name { get; set; } = "Item";
    public string SourcePath { get; set; } = "";
    /// <summary>Node that acts as the parent (usually a hand bone), like a Unity child GameObject.</summary>
    public int ParentNode { get; set; } = -1;
    /// <summary>Root node of the item (child of <see cref="ParentNode"/>). Its local transform is what animations key.</summary>
    public int RootNode { get; set; } = -1;
    public Vector3 LocalPosition { get; set; }
    public Quaternion LocalRotation { get; set; } = Quaternion.Identity;
    public Vector3 LocalScale { get; set; } = Vector3.One;
    /// <summary>Scale factor of the item model itself (display rescale); the node scale is LocalScale times this.</summary>
    public float SourceScaleFactor { get; set; } = 1f;

    public int NodeStart { get; set; }
    public int NodeCount { get; set; }
    public int MeshStart { get; set; }
    public int MeshCount { get; set; }
    public int MaterialStart { get; set; }
    public int MaterialCount { get; set; }
    public int TextureStart { get; set; }
    public int TextureCount { get; set; }
    /// <summary>Hidden in the view only (the item is still exported).</summary>
    public bool Hidden { get; set; }
    /// <summary>Locked items can still be selected from the list but are not picked by clicking them in the view.</summary>
    public bool Locked { get; set; }
    /// <summary>Built-in template kind, or -1 for an imported file.</summary>
    public int TemplateKind { get; set; } = -1;
}

/// <summary>Serializable hand item description (file or template, parent bone, local transform and view flags).</summary>
public sealed class HandItemConfig
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string ParentBone { get; set; } = "";
    public string ParentName { get; set; } = "";
    public float[] Position { get; set; } = new[] { 0f, 0f, 0f };
    public float[] Rotation { get; set; } = new[] { 0f, 0f, 0f, 1f };
    public float[] Scale { get; set; } = new[] { 1f, 1f, 1f };
    public bool Hidden { get; set; }
    public bool Locked { get; set; }
    public int TemplateKind { get; set; } = -1;
}

/// <summary>
/// Attaches an external 3D model to a node of a rig (for example the right hand) as a child object, like Unity does with
/// an item or weapon: the item follows the parent bone and can have its own local transform keys.
/// Also builds empty animations (rest pose keys) so clips can be created from scratch.
/// </summary>
public static class HandItemTools
{
    /// <summary>
    /// Merges <paramref name="item"/> into <paramref name="target"/> as a child of <paramref name="parentNode"/>.
    /// The item gets a wrapper root node with the given local position, rotation and scale, and its meshes, materials,
    /// textures and nodes are appended without changing existing node indices.
    /// </summary>
    public static HandItemInfo Attach(ModelScene target, ModelScene item, int parentNode, string name,
        Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(item);
        if (parentNode < 0 || parentNode >= target.Nodes.Count)
            throw new ArgumentOutOfRangeException(nameof(parentNode), "Parent node is not valid.");
        if (item.Nodes.Count == 0)
            throw new ModelLoadException("The item model has no nodes.");

        string unique = MakeUniqueNodeName(target, name);
        if (!IsFinite(localRotation) || localRotation.LengthSquared() < 1e-12f) localRotation = Quaternion.Identity;
        localRotation = Quaternion.Normalize(localRotation);
        if (localScale.LengthSquared() < 1e-12f) localScale = Vector3.One;

        var info = new HandItemInfo
        {
            Name = unique,
            ParentNode = parentNode,
            LocalPosition = localPosition,
            LocalRotation = localRotation,
            LocalScale = localScale,
            NodeStart = target.Nodes.Count,
            MeshStart = target.Meshes.Count,
            MaterialStart = target.Materials.Count,
            TextureStart = target.Textures.Count
        };

        float itemRescale = float.IsFinite(item.RescaleFactor) && item.RescaleFactor > 0f ? item.RescaleFactor : 1f;
        info.SourcePath = item.FilePath ?? "";
        info.SourceScaleFactor = itemRescale;
        info.Name = unique;
        int root = info.NodeStart;
        info.RootNode = root;
        var wrapper = new NodeData
        {
            Name = unique,
            Parent = parentNode,
            BasePosition = localPosition,
            BaseRotation = localRotation,
            BaseScale = localScale * itemRescale
        };
        wrapper.BaseLocal = LocalMatrix(wrapper.BaseScale, wrapper.BaseRotation, wrapper.BasePosition);
        target.Nodes.Add(wrapper);
        target.Nodes[parentNode].Children.Add(root);

        // Copy the item nodes after the wrapper. Item roots become children of the wrapper.
        for (int i = 0; i < item.Nodes.Count; i++)
        {
            var src = item.Nodes[i];
            target.Nodes.Add(new NodeData
            {
                Name = src.Name,
                Parent = src.Parent >= 0 && src.Parent < item.Nodes.Count ? root + 1 + src.Parent : root,
                BaseLocal = src.BaseLocal,
                BasePosition = src.BasePosition,
                BaseRotation = src.BaseRotation,
                BaseScale = src.BaseScale
            });
        }
        info.NodeCount = 1 + item.Nodes.Count;
        for (int i = 0; i < item.Nodes.Count; i++)
        {
            int nodeIndex = root + 1 + i;
            int parent = target.Nodes[nodeIndex].Parent;
            target.Nodes[parent].Children.Add(nodeIndex);
        }

        // Textures and materials (shared texture references are kept; the material entries are copies).
        foreach (var tex in item.Textures) target.Textures.Add(tex);
        info.TextureCount = item.Textures.Count;
        foreach (var mat in item.Materials) target.Materials.Add(mat.Clone());
        info.MaterialCount = item.Materials.Count;

        // Meshes: node indices and skin bone indices are shifted to the appended nodes.
        foreach (var srcMesh in item.Meshes)
        {
            var mesh = SceneCloner.CloneMesh(srcMesh);
            mesh.NodeIndex = srcMesh.NodeIndex >= 0 && srcMesh.NodeIndex < item.Nodes.Count
                ? root + 1 + srcMesh.NodeIndex
                : root;
            if (info.MaterialCount > 0)
            {
                int mat = srcMesh.MaterialIndex;
                if (mat < 0 || mat >= info.MaterialCount) mat = 0;
                mesh.MaterialIndex = info.MaterialStart + mat;
            }
            if (mesh.Skin != null)
            {
                var bones = mesh.Skin.BoneNodes;
                for (int b = 0; b < bones.Length; b++)
                    if (bones[b] >= 0 && bones[b] < item.Nodes.Count) bones[b] = root + 1 + bones[b];
            }
            // The item follows an animated parent, so its vertices must be re-baked during playback.
            mesh.Animated = true;
            mesh.Dirty = true;
            target.Meshes.Add(mesh);
        }
        info.MeshCount = item.Meshes.Count;

        RecomputeBasePose(target);
        return info;
    }

    /// <summary>Removes the most recently attached item (only the last block can be removed).</summary>
    public static bool RemoveLast(ModelScene target, HandItemInfo info)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (info.NodeStart + info.NodeCount != target.Nodes.Count) return false;
        if (info.MeshStart + info.MeshCount != target.Meshes.Count) return false;

        if (info.ParentNode >= 0 && info.ParentNode < target.Nodes.Count)
            target.Nodes[info.ParentNode].Children.Remove(info.RootNode);
        target.Nodes.RemoveRange(info.NodeStart, info.NodeCount);
        target.Meshes.RemoveRange(info.MeshStart, info.MeshCount);
        target.Materials.RemoveRange(info.MaterialStart, info.MaterialCount);
        target.Textures.RemoveRange(info.TextureStart, info.TextureCount);
        foreach (var anim in target.Animations) StripNodeChannels(anim, info.NodeStart);
        RecomputeBasePose(target);
        return true;
    }

    /// <summary>Adds a channel for the item root to a clip (constant at frame 0), so it gets its own handle and keys.</summary>
    public static void AddItemChannel(AnimationData anim, HandItemInfo info, double tick = 0)
    {
        if (anim == null || info.RootNode < 0) return;
        if (anim.Channels.Exists(c => c.NodeIndex == info.RootNode)) return;
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = info.RootNode,
            PositionKeys = new[] { new VectorKeyData { Time = tick, Value = info.LocalPosition } },
            RotationKeys = new[] { new QuaternionKeyData { Time = tick, Value = info.LocalRotation } }
        });
    }

    /// <summary>
    /// Moves the item channel keys when the local transform changes in the Yoink edit view. Keys are only changed
    /// when that curve is constant (a single key or all keys equal to the previous value), so real animation keys
    /// authored in the Animation Editor stay untouched.
    /// </summary>
    public static void UpdateConstantItemChannel(AnimationData anim, HandItemInfo info, Vector3 oldPosition, Quaternion oldRotation, Vector3? oldScale = null)
    {
        if (anim == null) return;
        var ch = anim.Channels.Find(c => c.NodeIndex == info.RootNode);
        if (ch == null) return;
        if (ch.PositionKeys.Length > 0 && ch.PositionKeys.All(k => Vector3.DistanceSquared(k.Value, oldPosition) < 1e-8f))
        {
            foreach (var key in ch.PositionKeys) key.Value = info.LocalPosition;
        }
        if (ch.RotationKeys.Length > 0 && ch.RotationKeys.All(k => MathF.Abs(Quaternion.Dot(SafeQuat(k.Value), SafeQuat(oldRotation))) > 0.99999f))
        {
            foreach (var key in ch.RotationKeys) key.Value = info.LocalRotation;
        }
        if (oldScale is { } previousScale && ch.ScalingKeys.Length > 0
            && ch.ScalingKeys.All(k => Vector3.DistanceSquared(k.Value, previousScale) < 1e-8f))
        {
            foreach (var key in ch.ScalingKeys) key.Value = info.LocalScale;
        }
    }

    /// <summary>Writes a key for the item root position and rotation at the given tick.</summary>
    public static void SetItemKey(AnimationData anim, HandItemInfo info, double tick, Vector3 position, Quaternion rotation)
    {
        if (anim == null || info.RootNode < 0) return;
        var ch = anim.Channels.Find(c => c.NodeIndex == info.RootNode);
        if (ch == null)
        {
            ch = new AnimationChannelData
            {
                NodeIndex = info.RootNode,
                PositionKeys = new[] { new VectorKeyData { Time = tick, Value = position } },
                RotationKeys = new[] { new QuaternionKeyData { Time = tick, Value = SafeQuat(rotation) } }
            };
            anim.Channels.Add(ch);
            return;
        }
        var pos = new List<VectorKeyData>(ch.PositionKeys);
        int pIndex = pos.FindIndex(k => MathF.Abs((float)(k.Time - tick)) < 1e-4f);
        if (pIndex >= 0) pos[pIndex].Value = position;
        else { pos.Add(new VectorKeyData { Time = tick, Value = position }); pos.Sort((a, b) => a.Time.CompareTo(b.Time)); }
        ch.PositionKeys = pos.ToArray();
        var rot = new List<QuaternionKeyData>(ch.RotationKeys);
        int rIndex = rot.FindIndex(k => MathF.Abs((float)(k.Time - tick)) < 1e-4f);
        if (rIndex >= 0) rot[rIndex].Value = SafeQuat(rotation);
        else { rot.Add(new QuaternionKeyData { Time = tick, Value = SafeQuat(rotation) }); rot.Sort((a, b) => a.Time.CompareTo(b.Time)); }
        ch.RotationKeys = rot.ToArray();
    }

    /// <summary>Changes the parent of an attached item without moving it; rejects parents inside the item subtree.</summary>
    public static bool Reparent(ModelScene target, HandItemInfo info, int newParent)
    {
        if (target == null || info.RootNode < 0 || info.RootNode >= target.Nodes.Count) return false;
        if (newParent < 0 || newParent >= target.Nodes.Count || newParent == info.RootNode) return false;
        for (int p = newParent; p >= 0 && p < target.Nodes.Count; p = target.Nodes[p].Parent)
            if (p == info.RootNode) return false;
        var node = target.Nodes[info.RootNode];
        if (node.Parent >= 0 && node.Parent < target.Nodes.Count) target.Nodes[node.Parent].Children.Remove(info.RootNode);
        node.Parent = newParent;
        target.Nodes[newParent].Children.Add(info.RootNode);
        info.ParentNode = newParent;
        RecomputeBasePose(target);
        return true;
    }

    /// <summary>Finds the left or right hand node by common rig names (Mixamo, VRM, PMX, Unreal and similar).</summary>
    public static int GuessHandNode(ModelScene scene, bool right)
    {
        if (scene == null) return -1;
        string[] patterns = right
            ? new[] { "righthand", "handr", "rhand", "handright", "mirhand", "右手" }
            : new[] { "lefthand", "handl", "lhand", "handleft", "左手" };
        for (int i = 0; i < scene.Nodes.Count; i++)
        {
            string norm = NormalizeName(scene.Nodes[i].Name);
            foreach (string pattern in patterns)
                if (norm == pattern || norm.EndsWith(pattern, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (char c in name.ToLowerInvariant())
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Adds a key on frame 0 to every item channel missing one and rebuilds the item's root channels.</summary>
    public static List<string> DetectItemOverlap(ModelScene scene, IReadOnlyList<HandItemInfo> items)
    {
        var result = new List<string>();
        if (scene == null || items == null || items.Count == 0 || scene.Bounds.IsEmpty) return result;
        float cell = MathF.Max(scene.Bounds.Radius * 0.005f, 1e-4f);
        float thresholdSq = cell * cell;
        var itemMesh = new bool[scene.Meshes.Count];
        foreach (var info in items)
            for (int m = info.MeshStart; m < info.MeshStart + info.MeshCount && m < scene.Meshes.Count; m++)
                itemMesh[m] = true;
        var grid = new Dictionary<(int, int, int), List<Vector3>>();
        for (int m = 0; m < scene.Meshes.Count; m++)
        {
            if (itemMesh[m]) continue;
            var mesh = scene.Meshes[m];
            var verts = mesh.WorldVertices.Length == mesh.Vertices.Length ? mesh.WorldVertices : mesh.Vertices;
            int step = Math.Max(1, verts.Length / 4000);
            for (int vi = 0; vi < verts.Length; vi += step)
            {
                Vector3 p = verts[vi].Position;
                var key = CellKey(p, cell);
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<Vector3>();
                list.Add(p);
            }
        }
        if (grid.Count == 0) return result;
        foreach (var info in items)
        {
            if (info.MeshStart < 0 || info.MeshCount <= 0) continue;
            int hits = 0;
            for (int m = info.MeshStart; m < info.MeshStart + info.MeshCount && m < scene.Meshes.Count && hits < 4; m++)
            {
                var mesh = scene.Meshes[m];
                var verts = mesh.WorldVertices.Length == mesh.Vertices.Length ? mesh.WorldVertices : mesh.Vertices;
                int step = Math.Max(1, verts.Length / 500);
                for (int vi = 0; vi < verts.Length && hits < 4; vi += step)
                {
                    if (HasNearPoint(grid, verts[vi].Position, cell, thresholdSq)) hits++;
                }
            }
            if (hits >= 3) result.Add(info.Name);
        }
        return result;
    }

    private static (int, int, int) CellKey(Vector3 p, float cell) =>
        ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));

    private static bool HasNearPoint(Dictionary<(int, int, int), List<Vector3>> grid, Vector3 p, float cell, float thresholdSq)
    {
        var (cx, cy, cz) = CellKey(p, cell);
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                    foreach (var q in list)
                        if (Vector3.DistanceSquared(p, q) <= thresholdSq) return true;
                }
        return false;
    }

    /// <summary>Builds a simple placeholder weapon or item model: 0 sword, 1 pistol, 2 shield, 3 lantern.</summary>
    public static ModelScene BuildTemplate(int kind, string name)
    {
        var boxes = new List<(Vector3 Center, Vector3 Size, Vector4 Color, float Metallic)>
        {
            kind switch
            {
                1 => (new Vector3(0, -0.05f, 0), new Vector3(0.032f, 0.10f, 0.05f), new Vector4(0.16f, 0.16f, 0.18f, 1f), 0.6f),
                2 => (new Vector3(0, 0, 0), new Vector3(0.30f, 0.36f, 0.025f), new Vector4(0.55f, 0.36f, 0.18f, 1f), 0.1f),
                3 => (new Vector3(0, 0.02f, 0), new Vector3(0.08f, 0.12f, 0.08f), new Vector4(1.0f, 0.78f, 0.32f, 1f), 0.2f),
                _ => (new Vector3(0, -0.02f, 0), new Vector3(0.026f, 0.12f, 0.026f), new Vector4(0.32f, 0.20f, 0.12f, 1f), 0.0f)
            }
        };
        switch (kind)
        {
            case 1:
                boxes.Add((new Vector3(0, 0.03f, 0.06f), new Vector3(0.036f, 0.045f, 0.17f), new Vector4(0.24f, 0.24f, 0.26f, 1f), 0.7f));
                break;
            case 2:
                boxes.Add((new Vector3(0, 0, 0.02f), new Vector3(0.12f, 0.12f, 0.03f), new Vector4(0.72f, 0.72f, 0.76f, 1f), 0.8f));
                break;
            case 3:
                boxes.Add((new Vector3(0, 0.09f, 0), new Vector3(0.10f, 0.02f, 0.10f), new Vector4(0.18f, 0.18f, 0.20f, 1f), 0.6f));
                boxes.Add((new Vector3(0, 0.15f, 0), new Vector3(0.018f, 0.09f, 0.018f), new Vector4(0.3f, 0.3f, 0.32f, 1f), 0.7f));
                break;
            case 0:
            default:
                boxes.Add((new Vector3(0, 0.055f, 0), new Vector3(0.15f, 0.022f, 0.03f), new Vector4(0.62f, 0.62f, 0.66f, 1f), 0.8f));
                boxes.Add((new Vector3(0, 0.24f, 0), new Vector3(0.045f, 0.36f, 0.012f), new Vector4(0.78f, 0.80f, 0.86f, 1f), 0.9f));
                break;
        }
        var scene = new ModelScene
        {
            FileName = name,
            FormatName = "TEMPLATE",
            RescaleFactor = 1f
        };
        scene.Nodes.Add(new NodeData { Name = name });
        for (int b = 0; b < boxes.Count; b++)
        {
            var (center, size, color, metallic) = boxes[b];
            scene.Materials.Add(new MaterialData
            {
                Name = $"{name}_{b}",
                BaseColor = color,
                Metallic = metallic,
                Roughness = 0.55f
            });
            var (verts, indices) = BoxGeometry(center, size);
            scene.Meshes.Add(new MeshData
            {
                Name = $"{name}_{b}",
                MaterialIndex = b,
                NodeIndex = 0,
                Vertices = verts,
                Indices = indices,
                FaceIndices = (uint[])indices.Clone(),
                FaceSizes = Enumerable.Repeat(3, indices.Length / 3).ToArray(),
                WorldVertices = (VertexData[])verts.Clone(),
                Animated = false,
                Dirty = true
            });
        }
        var bounds = Bounds3.Empty;
        foreach (var mesh in scene.Meshes)
            foreach (var v in mesh.Vertices) bounds.Expand(v.Position);
        scene.Bounds = bounds;
        scene.OriginalBounds = bounds;
        return scene;
    }

    private static (VertexData[], uint[]) BoxGeometry(Vector3 center, Vector3 size)
    {
        Vector3 h = size * 0.5f;
        var verts = new List<VertexData>(24);
        var idx = new List<uint>(36);
        void Face(Vector3 normal, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            uint start = (uint)verts.Count;
            verts.Add(new VertexData(center + a, normal, new Vector2(0, 0)));
            verts.Add(new VertexData(center + b, normal, new Vector2(1, 0)));
            verts.Add(new VertexData(center + c, normal, new Vector2(1, 1)));
            verts.Add(new VertexData(center + d, normal, new Vector2(0, 1)));
            idx.Add(start); idx.Add(start + 1); idx.Add(start + 2);
            idx.Add(start); idx.Add(start + 2); idx.Add(start + 3);
        }
        Face(Vector3.UnitZ, new Vector3(-h.X, -h.Y, h.Z), new Vector3(-h.X, h.Y, h.Z), new Vector3(h.X, h.Y, h.Z), new Vector3(h.X, -h.Y, h.Z));
        Face(-Vector3.UnitZ, new Vector3(h.X, -h.Y, -h.Z), new Vector3(h.X, h.Y, -h.Z), new Vector3(-h.X, h.Y, -h.Z), new Vector3(-h.X, -h.Y, -h.Z));
        Face(Vector3.UnitX, new Vector3(h.X, -h.Y, h.Z), new Vector3(h.X, h.Y, h.Z), new Vector3(h.X, h.Y, -h.Z), new Vector3(h.X, -h.Y, -h.Z));
        Face(-Vector3.UnitX, new Vector3(-h.X, -h.Y, -h.Z), new Vector3(-h.X, h.Y, -h.Z), new Vector3(-h.X, h.Y, h.Z), new Vector3(-h.X, -h.Y, h.Z));
        Face(Vector3.UnitY, new Vector3(-h.X, h.Y, h.Z), new Vector3(-h.X, h.Y, -h.Z), new Vector3(h.X, h.Y, -h.Z), new Vector3(h.X, h.Y, h.Z));
        Face(-Vector3.UnitY, new Vector3(-h.X, -h.Y, -h.Z), new Vector3(-h.X, -h.Y, h.Z), new Vector3(h.X, -h.Y, h.Z), new Vector3(h.X, -h.Y, -h.Z));
        return (verts.ToArray(), idx.ToArray());
    }

    /// <summary>Removes every channel that points to the item's nodes or to nodes appended after it.</summary>
    public static void StripNodeChannels(AnimationData anim, int fromNodeIndex)
    {
        if (anim == null) return;
        anim.Channels.RemoveAll(c => c.NodeIndex >= fromNodeIndex);
    }

    /// <summary>
    /// Creates an empty clip ready to be animated in the Animation Editor: rest-pose rotation keys on frame 0 for
    /// every skeleton bone and position keys for the root nodes. Items added to the rig are included.
    /// </summary>
    public static AnimationData CreateEmptyAnimation(ModelScene scene, string name, double durationSeconds = 1.0,
        double fps = 30, IReadOnlyList<HandItemInfo>? items = null, IReadOnlyCollection<int>? onlyBones = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (string.IsNullOrWhiteSpace(name)) name = "New Animation";
        if (!double.IsFinite(fps) || fps < 1) fps = 30;
        fps = Math.Clamp(Math.Round(fps), 1, 240);
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0) durationSeconds = 1.0;
        double frames = Math.Max(1, Math.Round(durationSeconds * fps));
        var anim = new AnimationData
        {
            Name = name,
            Duration = frames / fps,
            TicksPerSecond = fps,
            Fps = fps,
            Loop = true
        };

        var bones = new SortedSet<int>();
        if (onlyBones != null && onlyBones.Any(i => i >= 0 && i < scene.Nodes.Count))
        {
            foreach (int bone in onlyBones)
                if (bone >= 0 && bone < scene.Nodes.Count) bones.Add(bone);
        }
        else
        {
            foreach (var mesh in scene.Meshes)
            {
                if (mesh.Skin == null) continue;
                foreach (int bone in mesh.Skin.BoneNodes)
                    if (bone >= 0 && bone < scene.Nodes.Count) bones.Add(bone);
            }
            if (bones.Count == 0)
            {
                for (int i = 0; i < scene.Nodes.Count; i++) bones.Add(i);
            }
        }
        if (onlyBones == null)
        {
            // Include parents of deform bones (for example a rig root without weights) so the hierarchy is complete.
            var add = new List<int>();
            foreach (int bone in bones)
            {
                int parent = scene.Nodes[bone].Parent;
                while (parent >= 0 && parent < scene.Nodes.Count && !bones.Contains(parent))
                {
                    add.Add(parent);
                    parent = scene.Nodes[parent].Parent;
                }
            }
            foreach (int node in add) bones.Add(node);
        }

        foreach (int nodeIndex in bones)
        {
            var node = scene.Nodes[nodeIndex];
            var channel = new AnimationChannelData { NodeIndex = nodeIndex };
            channel.RotationKeys = new[]
            {
                new QuaternionKeyData { Time = 0, Value = SafeQuat(node.BaseRotation) }
            };
            if (node.Parent < 0)
            {
                channel.PositionKeys = new[]
                {
                    new VectorKeyData { Time = 0, Value = node.BasePosition }
                };
            }
            anim.Channels.Add(channel);
        }

        if (items != null)
            foreach (var item in items) AddItemChannel(anim, item);
        return anim;
    }

    /// <summary>Recomputes the world-space vertices of every mesh with the base pose.</summary>
    public static void RecomputeBasePose(ModelScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        _ = new SceneAnimator(scene);
    }

    private static string MakeUniqueNodeName(ModelScene scene, string baseName)
    {
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "Item";
        bool Exists(string candidate) => scene.Nodes.Any(n => string.Equals(n.Name, candidate, StringComparison.OrdinalIgnoreCase));
        if (!Exists(baseName)) return baseName;
        for (int n = 2; ; n++)
        {
            string candidate = $"{baseName} ({n})";
            if (!Exists(candidate)) return candidate;
        }
    }

    private static Matrix4x4 LocalMatrix(Vector3 scale, Quaternion rotation, Vector3 position) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    private static bool IsFinite(Quaternion q) =>
        float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

    private static Quaternion SafeQuat(Quaternion q)
    {
        if (!IsFinite(q) || q.LengthSquared() < 1e-12f) return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }
}
