using System.Numerics;

namespace Chowme.Core;

/// <summary>Builds simple LOD meshes by clustering vertices in a grid and collapsing degenerate triangles.</summary>
public static class MeshLodGenerator
{
    public const float Lod1Ratio = 0.5f;
    public const float Lod2Ratio = 0.25f;

    /// <summary>Total triangle count after simplifying each mesh with the given ratio (for previews).</summary>
    public static int EstimateTriangles(ModelScene scene, float ratio)
    {
        ArgumentNullException.ThrowIfNull(scene);
        long total = 0;
        foreach (var mesh in scene.Meshes)
        {
            int original = mesh.Indices.Length / 3;
            if (original == 0) continue;
            var sim = Simplify(mesh, ratio, "");
            total += sim != null ? sim.Indices.Length / 3 : original;
        }
        return (int)Math.Min(int.MaxValue, total);
    }

    /// <summary>Creates LOD1/LOD2 copies of every mesh that can be simplified (meshes are appended to the scene).</summary>
    public static void AddLods(ModelScene scene, int levels)
    {
        ArgumentNullException.ThrowIfNull(scene);
        levels = Math.Clamp(levels, 0, 2);
        if (levels == 0) return;
        var original = scene.Meshes.ToList();
        for (int level = 1; level <= levels; level++)
        {
            float ratio = level == 1 ? Lod1Ratio : Lod2Ratio;
            foreach (var mesh in original)
            {
                var lod = Simplify(mesh, ratio, $"_LOD{level}");
                if (lod != null) scene.Meshes.Add(lod);
            }
        }
    }

    /// <summary>Returns a simplified copy of the mesh (no morph targets) or null when it cannot be simplified.</summary>
    public static MeshData? Simplify(MeshData mesh, float ratio, string nameSuffix)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        int vcount = mesh.Vertices.Length;
        if (vcount < 4 || mesh.Indices.Length < 24) return null;
        var tris = new List<(int A, int B, int C)>();
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            int a = (int)mesh.Indices[i], b = (int)mesh.Indices[i + 1], c = (int)mesh.Indices[i + 2];
            if (a >= vcount || b >= vcount || c >= vcount || a == b || b == c || a == c) continue;
            tris.Add((a, b, c));
        }
        if (tris.Count < 8) return null;
        int target = Math.Max(2, (int)MathF.Round(tris.Count * Math.Clamp(ratio, 0.05f, 0.95f)));

        var bounds = Bounds3.Empty;
        foreach (var v in mesh.Vertices)
            if (float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Position.Z)) bounds.Expand(v.Position);
        if (bounds.IsEmpty) return null;
        Vector3 size = bounds.Size;
        float maxExtent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (maxExtent <= 1e-9f) return null;

        // Find the grid resolution whose triangle count is closest to the target without going to zero.
        int lo = 1, hi = 64;
        (int N, List<int> Reps, List<int> Indices)? best = null;
        int bestDiff = int.MaxValue;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var candidate = Cluster(tris, mesh.Vertices, bounds, mid);
            int count = candidate.Indices.Count / 3;
            if (count == 0)
            {
                lo = mid + 1;
                continue;
            }
            int diff = Math.Abs(count - target);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = candidate;
            }
            if (count > target) hi = mid - 1;
            else lo = mid + 1;
        }
        if (best == null || best.Value.Indices.Count == 0) return null;

        var (_, reps, indices) = best.Value;
        int nv = reps.Count;
        var vertices = new VertexData[nv];
        var world = new VertexData[nv];
        for (int i = 0; i < nv; i++)
        {
            int src = reps[i];
            vertices[i] = mesh.Vertices[src];
            world[i] = src < mesh.WorldVertices.Length ? mesh.WorldVertices[src] : mesh.Vertices[src];
        }
        var lod = new MeshData
        {
            Name = mesh.Name + nameSuffix,
            MaterialIndex = mesh.MaterialIndex,
            NodeIndex = mesh.NodeIndex,
            Vertices = vertices,
            Indices = indices.Select(i => (uint)i).ToArray(),
            WorldVertices = world,
            IsSkinned = mesh.IsSkinned,
            Animated = mesh.Animated
        };
        if (mesh.IsSkinned && mesh.Skin != null)
        {
            var src = mesh.Skin;
            var skin = new SkinData
            {
                BoneNodes = (int[])src.BoneNodes.Clone(),
                BoneOffsets = (Matrix4x4[])src.BoneOffsets.Clone(),
                VertexBoneSlots = new int[nv * 4],
                VertexBoneWeights = new float[nv * 4]
            };
            for (int i = 0; i < nv; i++)
            {
                int from = reps[i] * 4, to = i * 4;
                for (int k = 0; k < 4; k++)
                {
                    if (from + k < src.VertexBoneSlots.Length) skin.VertexBoneSlots[to + k] = src.VertexBoneSlots[from + k];
                    if (from + k < src.VertexBoneWeights.Length) skin.VertexBoneWeights[to + k] = src.VertexBoneWeights[from + k];
                }
            }
            lod.Skin = skin;
        }
        return lod;
    }

    private static (int N, List<int> Reps, List<int> Indices) Cluster(List<(int A, int B, int C)> tris, VertexData[] verts,
        Bounds3 bounds, int n)
    {
        var cells = new Dictionary<long, int>();
        var reps = new List<int>();
        var map = new Dictionary<int, int>();
        Vector3 size = bounds.Size;
        int CellOf(int vi, out int cx, out int cy, out int cz)
        {
            var p = verts[vi].Position;
            float fx = size.X > 1e-9f ? (p.X - bounds.Min.X) / size.X : 0f;
            float fy = size.Y > 1e-9f ? (p.Y - bounds.Min.Y) / size.Y : 0f;
            float fz = size.Z > 1e-9f ? (p.Z - bounds.Min.Z) / size.Z : 0f;
            cx = Math.Clamp((int)(fx * n), 0, n - 1);
            cy = Math.Clamp((int)(fy * n), 0, n - 1);
            cz = Math.Clamp((int)(fz * n), 0, n - 1);
            long key = ((long)cx * 1000L + cy) * 1000L + cz;
            if (!cells.TryGetValue(key, out int cluster))
            {
                cluster = reps.Count;
                cells[key] = cluster;
                reps.Add(vi);
            }
            map[vi] = cluster;
            return cluster;
        }

        var indices = new List<int>(tris.Count * 3);
        var seen = new HashSet<(int, int, int)>();
        foreach (var (a, b, c) in tris)
        {
            int ca = MapVertex(a), cb = MapVertex(b), cc = MapVertex(c);
            if (ca == cb || cb == cc || ca == cc) continue;
            int x = ca, y = cb, z = cc;
            if (x > y) (x, y) = (y, x);
            if (y > z) (y, z) = (z, y);
            if (x > y) (x, y) = (y, x);
            if (!seen.Add((x, y, z))) continue;
            indices.Add(ca); indices.Add(cb); indices.Add(cc);
        }
        return (n, reps, indices);

        int MapVertex(int vi)
        {
            if (map.TryGetValue(vi, out int existing)) return existing;
            return CellOf(vi, out _, out _, out _);
        }
    }
}
