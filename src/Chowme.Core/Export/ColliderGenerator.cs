using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chowme.Core;

public enum ColliderKind
{
    Box,
    Capsule
}

/// <summary>Simple physics shape: a box or a capsule (sphere when Start == End).</summary>
public sealed class ColliderShape
{
    public string Name { get; set; } = "COL_Shape";
    public ColliderKind Kind { get; set; }
    public Vector3 Center { get; set; }
    public Vector3 Size { get; set; }
    public Vector3 Start { get; set; }
    public Vector3 End { get; set; }
    public float Radius { get; set; }
}

/// <summary>Generates simple colliders for humanoid characters (or a bounds box as fallback).</summary>
public static class ColliderGenerator
{
    public static List<ColliderShape> Generate(ModelScene scene, IReadOnlyDictionary<HumanBoneId, int>? humanoid)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var shapes = new List<ColliderShape>();
        var bounds = SceneBounds(scene);
        if (bounds.IsEmpty) return shapes;
        float height = MathF.Max(bounds.Size.Y, 0.001f);

        var globals = BaseGlobals(scene);
        Vector3? Pos(HumanBoneId id)
        {
            if (humanoid == null || !humanoid.TryGetValue(id, out int node)) return null;
            if (node < 0 || node >= scene.Nodes.Count) return null;
            var p = globals[node].Translation;
            return float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z) ? p : null;
        }

        if (humanoid != null && humanoid.Count > 0)
        {
            var hips = Pos(HumanBoneId.Hips);
            var chest = Pos(HumanBoneId.UpperChest) ?? Pos(HumanBoneId.Chest) ?? Pos(HumanBoneId.Spine) ?? Pos(HumanBoneId.Neck);
            if (hips.HasValue && chest.HasValue && Vector3.Distance(hips.Value, chest.Value) > 1e-4f)
                AddCapsule(shapes, "COL_Spine", hips.Value, chest.Value, MathF.Max(height * 0.085f, 0.01f));

            if (Pos(HumanBoneId.Head) is { } head)
                AddCapsule(shapes, "COL_Head", head, head, MathF.Max(height * 0.07f, 0.01f));

            AddChain(shapes, "L", "UpperArm", Pos(HumanBoneId.LeftShoulder) ?? Pos(HumanBoneId.LeftUpperArm), Pos(HumanBoneId.LeftUpperArm),
                Pos(HumanBoneId.LeftLowerArm), Pos(HumanBoneId.LeftHand), MathF.Max(height * 0.032f, 0.005f));
            AddChain(shapes, "R", "UpperArm", Pos(HumanBoneId.RightShoulder) ?? Pos(HumanBoneId.RightUpperArm), Pos(HumanBoneId.RightUpperArm),
                Pos(HumanBoneId.RightLowerArm), Pos(HumanBoneId.RightHand), MathF.Max(height * 0.032f, 0.005f));
            AddChain(shapes, "L", "Leg", null, Pos(HumanBoneId.LeftUpperLeg), Pos(HumanBoneId.LeftLowerLeg),
                Pos(HumanBoneId.LeftFoot), MathF.Max(height * 0.05f, 0.008f));
            AddChain(shapes, "R", "Leg", null, Pos(HumanBoneId.RightUpperLeg), Pos(HumanBoneId.RightLowerLeg),
                Pos(HumanBoneId.RightFoot), MathF.Max(height * 0.05f, 0.008f));
        }

        if (shapes.Count == 0)
        {
            shapes.Add(new ColliderShape
            {
                Name = "COL_Body",
                Kind = ColliderKind.Box,
                Center = bounds.Center,
                Size = bounds.Size
            });
        }
        return shapes;
    }

    private static void AddChain(List<ColliderShape> shapes, string side, string kind, Vector3? first, Vector3? second, Vector3? third, Vector3? fourth, float radius)
    {
        // Arms: UpperArm -> LowerArm -> Hand. Legs: UpperLeg -> LowerLeg -> Foot.
        var points = new List<Vector3>();
        if (first.HasValue) points.Add(first.Value);
        if (second.HasValue) points.Add(second.Value);
        if (third.HasValue) points.Add(third.Value);
        if (fourth.HasValue) points.Add(fourth.Value);
        if (kind == "Arm" && points.Count >= 3)
        {
            AddCapsule(shapes, $"COL_UpperArm_{side}", points[^3], points[^2], radius);
            AddCapsule(shapes, $"COL_LowerArm_{side}", points[^2], points[^1], radius * 0.85f);
        }
        else if (kind == "Leg" && points.Count >= 3)
        {
            AddCapsule(shapes, $"COL_UpperLeg_{side}", points[^3], points[^2], radius);
            AddCapsule(shapes, $"COL_LowerLeg_{side}", points[^2], points[^1], radius * 0.8f);
        }
    }

    private static void AddCapsule(List<ColliderShape> shapes, string name, Vector3 start, Vector3 end, float radius)
    {
        shapes.Add(new ColliderShape
        {
            Name = name,
            Kind = ColliderKind.Capsule,
            Start = start,
            End = end,
            Center = (start + end) * 0.5f,
            Radius = radius
        });
    }

    private static Matrix4x4[] BaseGlobals(ModelScene scene)
    {
        int n = scene.Nodes.Count;
        var result = new Matrix4x4[n];
        var done = new bool[n];
        Matrix4x4 Resolve(int i, int depth)
        {
            if (i < 0 || i >= n || depth > 10000) return Matrix4x4.Identity;
            if (done[i]) return result[i];
            int parent = scene.Nodes[i].Parent;
            result[i] = parent >= 0 && parent < n
                ? scene.Nodes[i].BaseLocal * Resolve(parent, depth + 1)
                : scene.Nodes[i].BaseLocal;
            done[i] = true;
            return result[i];
        }
        for (int i = 0; i < n; i++) Resolve(i, 0);
        return result;
    }

    private static Bounds3 SceneBounds(ModelScene scene)
    {
        var b = Bounds3.Empty;
        foreach (var mesh in scene.Meshes)
        {
            var source = mesh.WorldVertices.Length > 0 ? mesh.WorldVertices : mesh.Vertices;
            foreach (var v in source)
                if (float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Position.Z)) b.Expand(v.Position);
        }
        return b;
    }

    /// <summary>Appends COL_ nodes, meshes and a collider material to the scene.</summary>
    public static void AddToScene(ModelScene scene, IReadOnlyList<ColliderShape> shapes)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (shapes.Count == 0) return;
        int materialIndex = scene.Materials.Count;
        scene.Materials.Add(new MaterialData
        {
            Name = "COL_Collider",
            BaseColor = new Vector4(0.2f, 0.85f, 0.4f, 1f),
            Roughness = 0.9f,
            DoubleSided = true
        });
        var used = new HashSet<string>(scene.Nodes.Select(n => n.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var shape in shapes)
        {
            string name = shape.Name;
            int suffix = 2;
            while (!used.Add(name)) name = $"{shape.Name}_{suffix++}";
            int nodeIndex = scene.Nodes.Count;
            scene.Nodes.Add(new NodeData { Name = name, Parent = -1, BaseLocal = Matrix4x4.Identity });
            var mesh = shape.Kind == ColliderKind.Box ? BuildBox(shape, name) : BuildCapsule(shape, name);
            mesh.NodeIndex = nodeIndex;
            mesh.MaterialIndex = materialIndex;
            scene.Meshes.Add(mesh);
        }
    }

    public static string ToJson(IReadOnlyList<ColliderShape> shapes)
    {
        var arr = new JsonArray();
        foreach (var s in shapes)
        {
            var obj = new JsonObject
            {
                ["name"] = s.Name,
                ["type"] = s.Kind == ColliderKind.Box ? "box" : "capsule"
            };
            if (s.Kind == ColliderKind.Box)
            {
                obj["center"] = Vec(s.Center);
                obj["size"] = Vec(s.Size);
            }
            else
            {
                obj["start"] = Vec(s.Start);
                obj["end"] = Vec(s.End);
                obj["radius"] = Math.Round(s.Radius, 5);
            }
            arr.Add(obj);
        }
        return new JsonObject { ["colliders"] = arr }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static void WriteJson(IReadOnlyList<ColliderShape> shapes, string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson(shapes));
        }
        catch { /* best effort */ }
    }

    private static JsonArray Vec(Vector3 v) => new(JsonValue.Create(Math.Round(v.X, 5)), JsonValue.Create(Math.Round(v.Y, 5)), JsonValue.Create(Math.Round(v.Z, 5)));

    private static MeshData BuildBox(ColliderShape s, string name)
    {
        var mesh = new MeshData { Name = name };
        Vector3 half = s.Size * 0.5f;
        var verts = new List<VertexData>(24);
        var indices = new List<uint>(36);
        void Face(Vector3 normal, Vector3 u, Vector3 v)
        {
            uint baseIndex = (uint)verts.Count;
            Vector3 c = s.Center + new Vector3(normal.X * half.X, normal.Y * half.Y, normal.Z * half.Z);
            Vector3 uu = new(u.X * half.X, u.Y * half.Y, u.Z * half.Z);
            Vector3 vv = new(v.X * half.X, v.Y * half.Y, v.Z * half.Z);
            verts.Add(new VertexData(c - uu - vv, normal, new Vector2(0, 0)));
            verts.Add(new VertexData(c + uu - vv, normal, new Vector2(1, 0)));
            verts.Add(new VertexData(c + uu + vv, normal, new Vector2(1, 1)));
            verts.Add(new VertexData(c - uu + vv, normal, new Vector2(0, 1)));
            indices.AddRange(new[] { baseIndex, baseIndex + 1, baseIndex + 2, baseIndex, baseIndex + 2, baseIndex + 3 });
        }
        Face(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        Face(-Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        Face(Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX);
        Face(-Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX);
        Face(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
        Face(-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY);
        mesh.Vertices = verts.ToArray();
        mesh.WorldVertices = (VertexData[])mesh.Vertices.Clone();
        mesh.Indices = indices.ToArray();
        return mesh;
    }

    private static MeshData BuildCapsule(ColliderShape s, string name)
    {
        var mesh = new MeshData { Name = name };
        Vector3 axis = s.End - s.Start;
        float length = axis.Length();
        Vector3 dir = length > 1e-6f ? axis / length : Vector3.UnitY;
        Vector3 helper = MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        Vector3 u = Vector3.Normalize(Vector3.Cross(dir, helper));
        Vector3 v = Vector3.Normalize(Vector3.Cross(dir, u));
        const int sides = 10;
        float[] lat = { -90f, -60f, -30f, 0f, 30f, 60f, 90f };
        var verts = new List<VertexData>();
        var indices = new List<uint>();
        foreach (float deg in lat)
        {
            float a = deg * MathF.PI / 180f;
            float sin = MathF.Sin(a), cos = MathF.Cos(a);
            Vector3 center = deg < 0 ? s.Start : s.End;
            float t = deg < 0 ? sin * s.Radius : length + sin * s.Radius;
            for (int i = 0; i < sides; i++)
            {
                float phi = i * MathF.PI * 2f / sides;
                Vector3 radial = u * MathF.Cos(phi) + v * MathF.Sin(phi);
                Vector3 normal = Vector3.Normalize(radial * cos + dir * sin);
                Vector3 pos = s.Start + dir * t + radial * (s.Radius * cos);
                verts.Add(new VertexData(pos, normal, new Vector2((float)i / sides, (deg + 90f) / 180f)));
            }
        }
        for (int ring = 0; ring < lat.Length - 1; ring++)
        {
            for (int i = 0; i < sides; i++)
            {
                int i2 = (i + 1) % sides;
                uint a = (uint)(ring * sides + i), b = (uint)(ring * sides + i2);
                uint c = (uint)((ring + 1) * sides + i), d = (uint)((ring + 1) * sides + i2);
                indices.AddRange(new[] { a, b, d, a, d, c });
            }
        }
        mesh.Vertices = verts.ToArray();
        mesh.WorldVertices = (VertexData[])mesh.Vertices.Clone();
        mesh.Indices = indices.ToArray();
        return mesh;
    }
}
