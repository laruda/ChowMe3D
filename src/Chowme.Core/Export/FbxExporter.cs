using System.Globalization;
using System.Numerics;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Chowme.Core;

/// <summary>
/// Writes a model scene (geometry, materials, skeleton, skinning, morph targets and animations) as a text FBX 7.4 file.
/// Morph targets (shape keys) are written as BlendShape deformers with one BlendShapeChannel per shape.
/// AnimationData.MorphChannels are written as DeformPercent curves on those BlendShapeChannels.
/// </summary>
public static class FbxExporter
{
    private const long FbxTicksPerSecond = 46186158000L;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Export(ModelScene scene, string path, IReadOnlyList<AnimationData>? animations = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("No output path was given.", nameof(path));
        if (scene.Nodes.Count == 0) throw new InvalidOperationException("The model has no nodes to export.");

        path = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var exportAnims = (animations ?? scene.Animations).Where(a => a.Playable).ToList();
        var writer = new Builder(scene, path, exportAnims);
        string content = writer.Build(ct);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        // Engines ignore custom animation stack properties, so the portable copy is a JSON sidecar.
        AnimationEventsExport.WriteSidecar(path, exportAnims);
    }

    private sealed class Builder
    {
        private readonly ModelScene _scene;
        private readonly string _path;
        private readonly List<AnimationData> _animations;
        private readonly CancellationToken _ct;
        private long _nextId = 1000000;

        private readonly List<ExportNode> _nodes = new();
        private readonly List<ExportMesh> _meshes = new();
        private readonly Dictionary<int, int> _ownerMeshCount = new();
        private readonly HashSet<int> _boneNodes = new();
        private readonly string _fbmFolderName;

        private readonly StringBuilder _objects = new();
        private readonly StringBuilder _connections = new();
        private readonly Dictionary<string, int> _typeCounts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _usedNodeNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedGeomNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedMatNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedTexNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedTexFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedStackNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _usedShapeNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Name, double Duration)> _takes = new();
        private readonly Dictionary<int, long> _materialIds = new();
        private readonly Dictionary<TextureData, string> _textureFiles = new();
        private readonly List<(long Id, long MaterialId, string Property, string File)> _textureConnections = new();
        private readonly Dictionary<int, Matrix4x4> _restGlobals = new();
        private readonly Dictionary<(int MeshIndex, int TargetIndex), long> _morphChannelIds = new();

        private sealed class ExportNode
        {
            public int Index;
            public long Id;
            public string Name = "";
            public string Type = "Null";
            public int Parent;
            public Matrix4x4 Local;
        }

        private sealed class ExportMesh
        {
            public int MeshIndex;
            public long GeometryId;
            public long ModelId;
            public string ModelName = "";
            public long MaterialId;
            public int OwnerNode;
        }

        public Builder(ModelScene scene, string path, List<AnimationData> animations)
        {
            _scene = scene;
            _path = path;
            _animations = animations;
            _ct = CancellationToken.None;
            _fbmFolderName = Path.GetFileNameWithoutExtension(path) + ".fbm";
        }

        public string Build(CancellationToken ct)
        {
            BuildNodes();
            BuildGeometryAndSkins(ct);
            BuildMaterials();
            BuildAnimations(ct);
            return Assemble();
        }

        // ------------------------------------------------------------------ Setup

        private long NewId() => _nextId++;

        private void Count(string type) => _typeCounts[type] = _typeCounts.GetValueOrDefault(type) + 1;

        private string Unique(HashSet<string> used, string baseName)
        {
            string name = baseName;
            int suffix = 2;
            while (!used.Add(name))
                name = $"{baseName}_{suffix++}";
            return name;
        }

        private static string SafeString(string? raw)
        {
            string text = raw ?? "";
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (ch == '"' || ch == '\\' || char.IsControl(ch)) sb.Append(' ');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string SafeName(string? raw, string fallback)
        {
            string name = (raw ?? "").Trim();
            if (name.Length == 0) name = fallback;
            var sb = new StringBuilder(name.Length);
            foreach (char ch in name)
            {
                if (char.IsControl(ch)) sb.Append(' ');
                else if (ch == '"') sb.Append('\'');
                else sb.Append(ch);
            }
            return sb.ToString().Replace("::", "__", StringComparison.Ordinal);
        }

        private void BuildNodes()
        {
            var scene = _scene;
            foreach (var mesh in scene.Meshes)
            {
                if (mesh.Skin == null) continue;
                foreach (int boneNode in mesh.Skin.BoneNodes)
                    if (boneNode >= 0 && boneNode < scene.Nodes.Count) _boneNodes.Add(boneNode);
            }

            // Rest global matrices (used by skin clusters).
            var order = AnimationRetargeter.TopologicalOrder(scene);
            var rest = new Matrix4x4[scene.Nodes.Count];
            foreach (int i in order)
            {
                int parent = scene.Nodes[i].Parent;
                rest[i] = parent >= 0 && parent < scene.Nodes.Count ? scene.Nodes[i].BaseLocal * rest[parent] : scene.Nodes[i].BaseLocal;
            }
            for (int i = 0; i < rest.Length; i++) _restGlobals[i] = rest[i];

            for (int i = 0; i < scene.Nodes.Count; i++)
            {
                var node = scene.Nodes[i];
                var en = new ExportNode
                {
                    Index = i,
                    Id = NewId(),
                    Name = Unique(_usedNodeNames, SafeName(node.Name, $"Node_{i}")),
                    Type = _boneNodes.Contains(i) ? "LimbNode" : "Null",
                    Parent = node.Parent,
                    Local = node.BaseLocal
                };
                _nodes.Add(en);
            }

            // One child model per mesh (identity local transform, geometry in mesh space).
            for (int mi = 0; mi < scene.Meshes.Count; mi++)
            {
                var mesh = scene.Meshes[mi];
                if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) continue;
                int owner = mesh.NodeIndex >= 0 && mesh.NodeIndex < scene.Nodes.Count ? mesh.NodeIndex : 0;
                _ownerMeshCount[owner] = _ownerMeshCount.GetValueOrDefault(owner) + 1;
                string ownerName = _nodes[owner].Name;
                string meshLabel = SafeName(mesh.Name, $"Mesh_{mi}");
                string modelName = Unique(_usedNodeNames, $"{ownerName}_{meshLabel}");
                var em = new ExportMesh
                {
                    MeshIndex = mi,
                    GeometryId = NewId(),
                    ModelId = NewId(),
                    ModelName = modelName,
                    MaterialId = 0,
                    OwnerNode = owner
                };
                _meshes.Add(em);
            }
        }

        private static string Num(float value)
        {
            if (!float.IsFinite(value)) value = 0f;
            return value.ToString("0.#########", Inv);
        }

        private static string Num(double value)
        {
            if (!double.IsFinite(value)) value = 0d;
            return value.ToString("0.#########", Inv);
        }

        private static string MatrixValues(Matrix4x4 m)
        {
            var sb = new StringBuilder(200);
            float[] v =
            {
                m.M11, m.M12, m.M13, m.M14,
                m.M21, m.M22, m.M23, m.M24,
                m.M31, m.M32, m.M33, m.M34,
                m.M41, m.M42, m.M43, m.M44
            };
            for (int i = 0; i < 16; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Num(v[i]));
            }
            return sb.ToString();
        }

        /// <summary>Row-vector (System.Numerics) rotation matrix to FBX XYZ Euler angles in degrees.</summary>
        private static Vector3 ToFbxEuler(Quaternion q)
        {
            var m = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q));
            double sy = -m.M13;
            double y, x, z;
            if (Math.Abs(sy) < 0.9999999)
            {
                y = Math.Asin(Math.Clamp(sy, -1.0, 1.0));
                x = Math.Atan2(m.M23, m.M33);
                z = Math.Atan2(m.M12, m.M11);
            }
            else
            {
                y = Math.Asin(Math.Clamp(sy, -1.0, 1.0));
                x = Math.Atan2(-m.M32, m.M22);
                z = 0;
            }
            double k = 180.0 / Math.PI;
            return new Vector3((float)(x * k), (float)(y * k), (float)(z * k));
        }

        private static Vector3 ContinuousEuler(Quaternion q, Vector3 previous, bool hasPrevious)
        {
            Vector3 e = ToFbxEuler(q);
            if (!hasPrevious) return e;
            // Two equivalent XYZ Euler solutions plus any number of full turns.
            Vector3[] candidates =
            {
                e,
                new Vector3(e.X + 180f, 180f - e.Y, e.Z + 180f)
            };
            Vector3 best = e;
            float bestDist = float.MaxValue;
            foreach (var c in candidates)
            {
                float dx = c.X, dy = c.Y, dz = c.Z;
                dx += 360f * MathF.Round((previous.X - dx) / 360f);
                dy += 360f * MathF.Round((previous.Y - dy) / 360f);
                dz += 360f * MathF.Round((previous.Z - dz) / 360f);
                float d = (dx - previous.X) * (dx - previous.X)
                          + (dy - previous.Y) * (dy - previous.Y)
                          + (dz - previous.Z) * (dz - previous.Z);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = new Vector3(dx, dy, dz);
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ Geometry & skin

        private void BuildGeometryAndSkins(CancellationToken ct)
        {
            var scene = _scene;
            foreach (var em in _meshes)
            {
                ct.ThrowIfCancellationRequested();
                var mesh = scene.Meshes[em.MeshIndex];
                long geomId = em.GeometryId;
                Count("Geometry");
                Line(_objects, 1, $"Geometry: {geomId}, \"Geometry::{SafeName(mesh.Name, "Geometry")}\", \"Mesh\" {{");
                Line(_objects, 2, $"GeometryVersion: 124");
                Line(_objects, 2, "Properties70:  {");
                Line(_objects, 3, "P: \"Color\", \"ColorRGB\", \"\", \"A\",0.8,0.8,0.8");
                Line(_objects, 2, "}");

                int vcount = mesh.Vertices.Length;
                var sb = new StringBuilder(vcount * 14);
                sb.Append("Vertices: *").Append(vcount * 3).Append(" {\n").Append("            a: ");
                for (int i = 0; i < vcount; i++)
                {
                    if (i > 0) sb.Append(',');
                    var p = mesh.Vertices[i].Position;
                    sb.Append(Num(p.X)).Append(',').Append(Num(p.Y)).Append(',').Append(Num(p.Z));
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());

                // Polygon list: last index per polygon is stored as -(index + 1).
                var poly = new List<int>(mesh.Indices.Length + 16);
                if (mesh.FaceIndices.Length > 0 && mesh.FaceSizes.Length > 0)
                {
                    int pos = 0;
                    foreach (int size in mesh.FaceSizes)
                    {
                        if (size < 3 || pos + size > mesh.FaceIndices.Length) { pos += Math.Max(0, size); continue; }
                        for (int k = 0; k < size; k++)
                        {
                            int idx = (int)Math.Min((uint)mesh.FaceIndices[pos + k], (uint)(vcount - 1));
                            poly.Add(k == size - 1 ? -(idx + 1) : idx);
                        }
                        pos += size;
                    }
                }
                if (poly.Count == 0)
                {
                    for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                    {
                        poly.Add((int)Math.Min(mesh.Indices[i], (uint)(vcount - 1)));
                        poly.Add((int)Math.Min(mesh.Indices[i + 1], (uint)(vcount - 1)));
                        poly.Add(-((int)Math.Min(mesh.Indices[i + 2], (uint)(vcount - 1)) + 1));
                    }
                }
                sb = new StringBuilder(poly.Count * 4 + 64);
                sb.Append("PolygonVertexIndex: *").Append(poly.Count).Append(" {\n            a: ");
                for (int i = 0; i < poly.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(poly[i]);
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());

                // Normals (per vertex, direct).
                sb = new StringBuilder(vcount * 14);
                sb.Append("LayerElementNormal: 0 {\n            Version: 101\n            Name: \"\"\n            MappingInformationType: \"ByVertice\"\n            ReferenceInformationType: \"Direct\"\n            Normals: *").Append(vcount * 3).Append(" {\n                a: ");
                for (int i = 0; i < vcount; i++)
                {
                    if (i > 0) sb.Append(',');
                    var n = mesh.Vertices[i].Normal;
                    sb.Append(Num(n.X)).Append(',').Append(Num(n.Y)).Append(',').Append(Num(n.Z));
                }
                sb.Append("\n            }\n        }");
                Line(_objects, 2, sb.ToString());

                // UVs (per vertex, direct); FBX V is flipped relative to the viewer convention.
                sb = new StringBuilder(vcount * 10);
                sb.Append("LayerElementUV: 0 {\n            Version: 101\n            Name: \"UVMap\"\n            MappingInformationType: \"ByVertice\"\n            ReferenceInformationType: \"Direct\"\n            UV: *").Append(vcount * 2).Append(" {\n                a: ");
                for (int i = 0; i < vcount; i++)
                {
                    if (i > 0) sb.Append(',');
                    var uv = mesh.Vertices[i].TexCoord;
                    sb.Append(Num(uv.X)).Append(',').Append(Num(1f - uv.Y));
                }
                sb.Append("\n            }\n        }");
                Line(_objects, 2, sb.ToString());

                Line(_objects, 2, "LayerElementMaterial: 0 {");
                Line(_objects, 3, "Version: 101");
                Line(_objects, 3, "Name: \"\"");
                Line(_objects, 3, "MappingInformationType: \"AllSame\"");
                Line(_objects, 3, "ReferenceInformationType: \"IndexToDirect\"");
                Line(_objects, 3, "Materials: *1 {");
                Line(_objects, 4, "a: 0");
                Line(_objects, 3, "}");
                Line(_objects, 2, "}");

                Line(_objects, 2, "Layer: 0 {");
                Line(_objects, 3, "Version: 100");
                foreach (string layerType in new[] { "LayerElementNormal", "LayerElementMaterial", "LayerElementUV" })
                {
                    Line(_objects, 3, "LayerElement:  {");
                    Line(_objects, 4, $"Type: \"{layerType}\"");
                    Line(_objects, 4, "TypedIndex: 0");
                    Line(_objects, 3, "}");
                }
                Line(_objects, 2, "}");
                Line(_objects, 1, "}");
                WriteMorphTargets(em, mesh);
                Count("Model");
                Line(_objects, 1, $"Model: {em.ModelId}, \"Model::{em.ModelName}\", \"Mesh\" {{");
                WriteNodeProperties(Matrix4x4.Identity);
                Line(_objects, 1, "}");

                Line(_connections, 1, $"C: \"OO\",{geomId},{em.ModelId}");
                Line(_connections, 1, $"C: \"OO\",{em.ModelId},{_nodes[em.OwnerNode].Id}");

                if (mesh.IsSkinned && mesh.Skin != null && mesh.Skin.BoneNodes.Length > 0)
                    WriteSkin(em, mesh);
            }

            // Skeleton / hierarchy models.
            foreach (var en in _nodes)
            {
                Count("Model");
                Line(_objects, 1, $"Model: {en.Id}, \"Model::{en.Name}\", \"{en.Type}\" {{");
                Line(_objects, 2, $"Version: 232");
                WriteNodeProperties(en.Local);
                Line(_objects, 2, "Shading: T");
                Line(_objects, 2, "Culling: \"CullingOff\"");
                Line(_objects, 1, "}");
                if (en.Parent >= 0 && en.Parent < _nodes.Count)
                    Line(_connections, 1, $"C: \"OO\",{en.Id},{_nodes[en.Parent].Id}");
                else
                    Line(_connections, 1, $"C: \"OO\",{en.Id},0");
            }
        }

        /// <summary>Writes one Shape geometry and BlendShapeChannel per morph target that changes the mesh.</summary>
        private void WriteMorphTargets(ExportMesh em, MeshData mesh)
        {
            if (mesh.MorphTargets.Count == 0) return;
            int vcount = mesh.Vertices.Length;
            long blendShapeId = 0;
            for (int ti = 0; ti < mesh.MorphTargets.Count; ti++)
            {
                var target = mesh.MorphTargets[ti];
                if (target.Vertices.Length == 0 || !mesh.MorphTargetModifiesMesh(ti)) continue;
                if (blendShapeId == 0)
                {
                    blendShapeId = NewId();
                    Count("Deformer");
                    Line(_objects, 1, $"Deformer: {blendShapeId}, \"Deformer::BlendShape_{em.ModelName}\", \"BlendShape\" {{");
                    Line(_objects, 2, "Version: 100");
                    Line(_objects, 2, "Link_DeformAcuracy: 50");
                    Line(_objects, 1, "}");
                    Line(_connections, 1, $"C: \"OO\",{blendShapeId},{em.GeometryId}");
                }

                int count = Math.Min(vcount, target.Vertices.Length);
                long shapeId = NewId();
                Count("Geometry");
                string shapeName = Unique(_usedShapeNames, SafeName(target.Name, $"Shape_{ti}"));
                Line(_objects, 1, $"Geometry: {shapeId}, \"Geometry::{shapeName}\", \"Shape\" {{");
                Line(_objects, 2, "GeometryVersion: 124");

                var sb = new StringBuilder(count * 14);
                sb.Append("Vertices: *").Append(count * 3).Append(" {\n            a: ");
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var p = target.Vertices[i].Position;
                    sb.Append(Num(p.X)).Append(',').Append(Num(p.Y)).Append(',').Append(Num(p.Z));
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());

                sb = new StringBuilder(count * 14);
                sb.Append("Normals: *").Append(count * 3).Append(" {\n            a: ");
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var n = target.Vertices[i].Normal;
                    sb.Append(Num(n.X)).Append(',').Append(Num(n.Y)).Append(',').Append(Num(n.Z));
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());

                sb = new StringBuilder(count * 4 + 64);
                sb.Append("Indexes: *").Append(count).Append(" {\n            a: ");
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(i);
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());

                sb = new StringBuilder(count * 4 + 64);
                sb.Append("NormalsIndex: *").Append(count).Append(" {\n            a: ");
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(i);
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());
                Line(_objects, 1, "}");

                long channelId = NewId();
                Count("Deformer");
                float percent = ti < mesh.MorphWeights.Length && float.IsFinite(mesh.MorphWeights[ti])
                    ? Math.Clamp(mesh.MorphWeights[ti], 0f, 1f) * 100f
                    : 0f;
                Line(_objects, 1, $"Deformer: {channelId}, \"SubDeformer::{shapeName}\", \"BlendShapeChannel\" {{");
                Line(_objects, 2, "Version: 100");
                Line(_objects, 2, $"DeformPercent: {Num(percent)}");
                Line(_objects, 2, "FullWeights: *1 {");
                Line(_objects, 3, "a: 100");
                Line(_objects, 2, "}");
                Line(_objects, 1, "}");
                Line(_connections, 1, $"C: \"OO\",{channelId},{blendShapeId}");
                Line(_connections, 1, $"C: \"OO\",{shapeId},{channelId}");
                _morphChannelIds[(em.MeshIndex, ti)] = channelId;
            }
        }

        private void WriteNodeProperties(Matrix4x4 local)
        {
            Matrix4x4.Decompose(local, out var scale, out var rot, out var pos);
            if (!float.IsFinite(scale.X) || !float.IsFinite(rot.X) || !float.IsFinite(pos.X))
            {
                scale = Vector3.One; rot = Quaternion.Identity; pos = local.Translation;
            }
            Vector3 euler = ToFbxEuler(rot);
            Line(_objects, 2, "Properties70:  {");
            Line(_objects, 3, "P: \"RotationActive\", \"bool\", \"\", \"\",1");
            Line(_objects, 3, "P: \"InheritType\", \"enum\", \"\", \"\",1");
            Line(_objects, 3, "P: \"ScalingMax\", \"Vector3D\", \"Vector\", \"\",0,0,0");
            Line(_objects, 3, "P: \"DefaultAttributeIndex\", \"int\", \"Integer\", \"\",0");
            Line(_objects, 3, $"P: \"Lcl Translation\", \"Lcl Translation\", \"\", \"A\",{Num(pos.X)},{Num(pos.Y)},{Num(pos.Z)}");
            Line(_objects, 3, $"P: \"Lcl Rotation\", \"Lcl Rotation\", \"\", \"A\",{Num(euler.X)},{Num(euler.Y)},{Num(euler.Z)}");
            Line(_objects, 3, $"P: \"Lcl Scaling\", \"Lcl Scaling\", \"\", \"A\",{Num(scale.X)},{Num(scale.Y)},{Num(scale.Z)}");
            Line(_objects, 2, "}");
        }

        private void WriteSkin(ExportMesh em, MeshData mesh)
        {
            var scene = _scene;
            var skin = mesh.Skin!;
            int vcount = mesh.Vertices.Length;
            int slots = vcount * 4;

            // Collect (vertex, weight) per bone node and the bind offset for each bone node.
            var clusters = new SortedDictionary<int, Dictionary<int, float>>();
            var boneOffsetByNode = new Dictionary<int, Matrix4x4>();
            for (int vi = 0; vi < vcount; vi++)
            {
                int b4 = vi * 4;
                if (b4 + 3 >= slots) break;
                for (int k = 0; k < 4; k++)
                {
                    float w = skin.VertexBoneWeights[b4 + k];
                    int slot = skin.VertexBoneSlots[b4 + k];
                    if (w <= 0f || !float.IsFinite(w)) continue;
                    if (slot < 0 || slot >= skin.BoneNodes.Length) continue;
                    int boneNode = skin.BoneNodes[slot];
                    if (boneNode < 0 || boneNode >= scene.Nodes.Count) continue;
                    if (!clusters.TryGetValue(boneNode, out var map))
                        clusters[boneNode] = map = new Dictionary<int, float>();
                    map[vi] = map.GetValueOrDefault(vi) + w;
                    if (!boneOffsetByNode.ContainsKey(boneNode) && slot < skin.BoneOffsets.Length)
                        boneOffsetByNode[boneNode] = skin.BoneOffsets[slot];
                }
            }

            long skinId = NewId();
            Count("Deformer");
            Line(_objects, 1, $"Deformer: {skinId}, \"Deformer::Skin_{em.ModelName}\", \"Skin\" {{");
            Line(_objects, 2, "Version: 101");
            Line(_objects, 2, "Link_DeformAcuracy: 50");
            Line(_objects, 1, "}");
            Line(_connections, 1, $"C: \"OO\",{skinId},{em.GeometryId}");

            Matrix4x4 meshGlobal = _restGlobals.GetValueOrDefault(em.OwnerNode, Matrix4x4.Identity);
            foreach (var (boneNode, weights) in clusters)
            {
                if (!_restGlobals.TryGetValue(boneNode, out _)) continue;
                // FBX skinning uses vertex * Transform * inverse(TransformLink) * boneGlobal.
                // Transform is the mesh world matrix at bind; TransformLink must encode the bind
                // offset (some importers ignore Transform and use the mesh node matrix instead).
                Matrix4x4 offset = boneOffsetByNode.GetValueOrDefault(boneNode, Matrix4x4.Identity);
                Matrix4x4 transformLink = Matrix4x4.Invert(offset, out var offsetInv)
                    ? offsetInv * meshGlobal
                    : Matrix4x4.Identity;
                var verts = weights.Keys.OrderBy(v => v).ToArray();
                long clusterId = NewId();
                Count("Deformer");
                Line(_objects, 1, $"Deformer: {clusterId}, \"SubDeformer::{_nodes[boneNode].Name}\", \"Cluster\" {{");
                Line(_objects, 2, "Version: 100");
                Line(_objects, 2, "UserData: \"\", \"\"");
                var sb = new StringBuilder();
                sb.Append("Indexes: *").Append(verts.Length).Append(" {\n            a: ");
                for (int i = 0; i < verts.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(verts[i]);
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());
                sb = new StringBuilder();
                sb.Append("Weights: *").Append(verts.Length).Append(" {\n            a: ");
                for (int i = 0; i < verts.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Num(weights[verts[i]]));
                }
                sb.Append("\n        }");
                Line(_objects, 2, sb.ToString());
                Line(_objects, 2, $"Transform: *16 {{\n            a: {MatrixValues(meshGlobal)}\n        }}");
                Line(_objects, 2, $"TransformLink: *16 {{\n            a: {MatrixValues(transformLink)}\n        }}");
                Line(_objects, 1, "}");
                Line(_connections, 1, $"C: \"OO\",{clusterId},{skinId}");
                Line(_connections, 1, $"C: \"OO\",{_nodes[boneNode].Id},{clusterId}");
            }
        }

        // ------------------------------------------------------------------ Materials

        private void BuildMaterials()
        {
            var scene = _scene;
            var meshMaterialIds = new Dictionary<int, long>();
            foreach (var em in _meshes)
            {
                int matIndex = Math.Clamp(scene.Meshes[em.MeshIndex].MaterialIndex, 0, Math.Max(scene.Materials.Count - 1, 0));
                MaterialData md = scene.Materials.Count > 0
                    ? scene.Materials[matIndex]
                    : new MaterialData { Name = "Default" };
                if (!_materialIds.TryGetValue(matIndex, out long matId))
                {
                    matId = WriteMaterial(md, matIndex);
                    _materialIds[matIndex] = matId;
                }
                em.MaterialId = matId;
                meshMaterialIds[em.MeshIndex] = matId;
                Line(_connections, 1, $"C: \"OO\",{matId},{em.ModelId}");
            }

            // Write textures and connect them to their materials.
            foreach (var (texId, matId, property, file) in _textureConnections)
                Line(_connections, 1, $"C: \"OP\",{texId},{matId},\"{property}\"");
        }

        private long WriteMaterial(MaterialData md, int index)
        {
            long matId = NewId();
            Count("Material");
            string name = Unique(_usedMatNames, SafeName(md.Name, $"Material_{index}"));
            Line(_objects, 1, $"Material: {matId}, \"Material::{name}\", \"\" {{");
            Line(_objects, 2, "Version: 102");
            Line(_objects, 2, "ShadingModel: \"phong\"");
            Line(_objects, 2, "MultiLayer: 0");
            Line(_objects, 2, "Properties70:  {");
            Line(_objects, 3, "P: \"ShadingModel\", \"KString\", \"\", \"\", \"Phong\"");
            var c = md.BaseColor;
            Line(_objects, 3, $"P: \"DiffuseColor\", \"Color\", \"\", \"A\",{Num(Clamp01(c.X))},{Num(Clamp01(c.Y))},{Num(Clamp01(c.Z))}");
            var e = md.Emissive;
            Line(_objects, 3, $"P: \"EmissiveColor\", \"Color\", \"\", \"A\",{Num(MathF.Max(0, e.X))},{Num(MathF.Max(0, e.Y))},{Num(MathF.Max(0, e.Z))}");
            Line(_objects, 3, $"P: \"Opacity\", \"double\", \"Number\", \"\",{Num(Clamp01(c.W))}");
            Line(_objects, 3, "P: \"SpecularColor\", \"Color\", \"\", \"A\",0.15,0.15,0.15");
            float shininess = Math.Clamp(2f / MathF.Max(0.01f, md.Roughness * md.Roughness) - 2f, 1f, 1000f);
            Line(_objects, 3, $"P: \"Shininess\", \"double\", \"Number\", \"\",{Num(shininess)}");
            Line(_objects, 3, "P: \"DiffuseFactor\", \"double\", \"Number\", \"\",1");
            Line(_objects, 2, "}");
            Line(_objects, 1, "}");

            if (md.BaseColorTexture != null) WriteTexture(md.BaseColorTexture, matId, name, "base", "DiffuseColor");
            if (md.NormalTexture != null) WriteTexture(md.NormalTexture, matId, name, "normal", "NormalMap");
            return matId;
        }

        private void WriteTexture(TextureData td, long matId, string materialName, string slot, string property)
        {
            if (td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) return;
            string? directory = Path.GetDirectoryName(_path);
            if (string.IsNullOrEmpty(directory)) return;
            string fbmDir = Path.Combine(directory, _fbmFolderName);
            string? exportedFile = null;
            try
            {
                if (!_textureFiles.TryGetValue(td, out string? fileName))
                {
                    Directory.CreateDirectory(fbmDir);
                    string baseName = $"{materialName}_{slot}";
                    string candidate = baseName + ".png";
                    int suffix = 2;
                    while (!_usedTexFiles.Add(candidate))
                        candidate = $"{baseName}_{suffix++}.png";
                    fileName = candidate;
                    var rgba = new Rgba32[td.Width * td.Height];
                    for (int i = 0; i < rgba.Length; i++)
                    {
                        int o = i * 4;
                        rgba[i] = new Rgba32(td.Rgba[o], td.Rgba[o + 1], td.Rgba[o + 2], td.Rgba[o + 3]);
                    }
                    using var img = Image.LoadPixelData<Rgba32>(rgba, td.Width, td.Height);
                    img.Save(Path.Combine(fbmDir, fileName));
                    _textureFiles[td] = fileName;
                    exportedFile = fileName;
                }
                else
                {
                    exportedFile = fileName;
                }
            }
            catch
            {
                return; // texture export is best effort
            }
            if (exportedFile == null) return;

            long texId = NewId();
            Count("Texture");
            string texName = Unique(_usedTexNames, SafeName($"{materialName}_{slot}", "Texture"));
            string relative = $"{_fbmFolderName}/{exportedFile}".Replace('\\', '/');
            Line(_objects, 1, $"Texture: {texId}, \"Texture::{texName}\", \"\" {{");
            Line(_objects, 2, "Type: \"TextureVideoClip\"");
            Line(_objects, 2, "Version: 202");
            Line(_objects, 2, $"TextureName: \"Texture::{texName}\"");
            Line(_objects, 2, "Media: \"Image\"");
            Line(_objects, 2, $"FileName: \"{relative}\"");
            Line(_objects, 2, $"RelativeFilename: \"{relative}\"");
            Line(_objects, 1, "}");
            _textureConnections.Add((texId, matId, property, relative));
        }

        // ------------------------------------------------------------------ Animations

        private void BuildAnimations(CancellationToken ct)
        {
            var scene = _scene;
            foreach (var anim in _animations)
            {
                ct.ThrowIfCancellationRequested();
                long stopTicks = (long)Math.Round(Math.Max(0, anim.Duration) * FbxTicksPerSecond);
                long stackId = NewId();
                long layerId = NewId();
                string takeName = Unique(_usedStackNames, SafeName(anim.Name, "Take"));
                _takes.Add((takeName, anim.Duration));

                Count("AnimationStack");
                Line(_objects, 1, $"AnimationStack: {stackId}, \"AnimStack::{takeName}\", \"\" {{");
                Line(_objects, 2, "Properties70:  {");
                Line(_objects, 3, "P: \"LocalStart\", \"KTime\", \"Time\", \"\",0");
                Line(_objects, 3, $"P: \"LocalStop\", \"KTime\", \"Time\", \"\",{stopTicks}");
                Line(_objects, 3, "P: \"ReferenceStart\", \"KTime\", \"Time\", \"\",0");
                Line(_objects, 3, $"P: \"ReferenceStop\", \"KTime\", \"Time\", \"\",{stopTicks}");
                for (int ei = 0; ei < anim.Events.Count; ei++)
                {
                    var ev = anim.Events[ei];
                    string timeText = AnimationEventsExport.FormatTime(ev.Time);
                    string payload = SafeString(timeText + "|" + ev.Name + "|" + ev.Data);
                    Line(_objects, 3, $"P: \"ChowmeEvent{ei}\", \"KString\", \"\", \"\",\"{payload}\"");
                }
                for (int mi = 0; mi < anim.Markers.Count; mi++)
                {
                    var marker = anim.Markers[mi];
                    string timeText = AnimationEventsExport.FormatTime(marker.Time);
                    string payload = SafeString(timeText + "|" + marker.Name + "|" + marker.Note);
                    Line(_objects, 3, $"P: \"ChowmeMarker{mi}\", \"KString\", \"\", \"\",\"{payload}\"");
                }
                Line(_objects, 2, "}");
                Line(_objects, 1, "}");

                Count("AnimationLayer");
                Line(_objects, 1, $"AnimationLayer: {layerId}, \"AnimLayer::BaseLayer\", \"\" {{");
                Line(_objects, 1, "}");
                Line(_connections, 1, $"C: \"OO\",{layerId},{stackId}");
                Line(_connections, 1, $"C: \"OO\",{stackId},0");

                foreach (var channel in anim.Channels)
                {
                    if (channel.NodeIndex < 0 || channel.NodeIndex >= _nodes.Count) continue;
                    long modelId = _nodes[channel.NodeIndex].Id;

                    if (channel.RotationKeys.Length > 0)
                    {
                        int count = channel.RotationKeys.Length;
                        var xs = new double[count];
                        var ys = new double[count];
                        var zs = new double[count];
                        var times = new long[count];
                        Vector3 prev = Vector3.Zero;
                        bool hasPrev = false;
                        for (int i = 0; i < count; i++)
                        {
                            var key = channel.RotationKeys[i];
                            Vector3 euler = ContinuousEuler(key.Value, prev, hasPrev);
                            prev = euler;
                            hasPrev = true;
                            xs[i] = euler.X; ys[i] = euler.Y; zs[i] = euler.Z;
                            times[i] = KeyTimeTicks(key.Time, anim.TicksPerSecond);
                        }
                        bool rotationStep = channel.RotationKeys.All(k => k.Interpolation == KeyInterpolation.Step);
                        WriteCurveNode(modelId, layerId, "R", "Lcl Rotation", times, xs, ys, zs, step: rotationStep);
                    }

                    if (channel.PositionKeys.Length > 0)
                    {
                        var keys = channel.PositionKeys;
                        int count = keys.Length;
                        var xs = new double[count];
                        var ys = new double[count];
                        var zs = new double[count];
                        var times = new long[count];
                        for (int i = 0; i < count; i++)
                        {
                            var key = keys[i];
                            xs[i] = key.Value.X; ys[i] = key.Value.Y; zs[i] = key.Value.Z;
                            times[i] = KeyTimeTicks(key.Time, anim.TicksPerSecond);
                        }
                        WriteVectorCurveNode(modelId, layerId, "T", "Lcl Translation", times, keys, anim.TicksPerSecond, xs, ys, zs);
                    }

                    if (channel.ScalingKeys.Length > 0)
                    {
                        var keys = channel.ScalingKeys;
                        int count = keys.Length;
                        var xs = new double[count];
                        var ys = new double[count];
                        var zs = new double[count];
                        var times = new long[count];
                        for (int i = 0; i < count; i++)
                        {
                            var key = keys[i];
                            xs[i] = key.Value.X; ys[i] = key.Value.Y; zs[i] = key.Value.Z;
                            times[i] = KeyTimeTicks(key.Time, anim.TicksPerSecond);
                        }
                        WriteVectorCurveNode(modelId, layerId, "S", "Lcl Scaling", times, keys, anim.TicksPerSecond, xs, ys, zs);
                    }
                }

                foreach (var morph in anim.MorphChannels)
                {
                    if (morph.Keys.Length == 0) continue;
                    if (!_morphChannelIds.TryGetValue((morph.MeshIndex, morph.TargetIndex), out long channelId)) continue;
                    int count = morph.Keys.Length;
                    var times = new long[count];
                    var values = new double[count];
                    for (int i = 0; i < count; i++)
                    {
                        times[i] = KeyTimeTicks(morph.Keys[i].Time, anim.TicksPerSecond);
                        values[i] = Math.Clamp(morph.Keys[i].Value, 0f, 1f) * 100.0;
                    }
                    WriteMorphCurve(channelId, layerId, times, values);
                }
            }
        }

        private void WriteMorphCurve(long channelId, long layerId, long[] times, double[] values)
        {
            long nodeId = NewId();
            Count("AnimationCurveNode");
            Line(_objects, 1, $"AnimationCurveNode: {nodeId}, \"AnimCurveNode::DeformPercent\", \"\" {{");
            Line(_objects, 2, "Properties70:  {");
            Line(_objects, 3, "P: \"d|X\", \"Number\", \"\", \"A\",0");
            Line(_objects, 3, "P: \"d|Y\", \"Number\", \"\", \"A\",0");
            Line(_objects, 3, "P: \"d|Z\", \"Number\", \"\", \"A\",0");
            Line(_objects, 2, "}");
            Line(_objects, 1, "}");
            Line(_connections, 1, $"C: \"OP\",{nodeId},{channelId},\"DeformPercent\"");
            Line(_connections, 1, $"C: \"OO\",{nodeId},{layerId}");
            WriteCurve(nodeId, "d|X", times, values);
        }

        private static long KeyTimeTicks(double keyTime, double ticksPerSecond)
        {
            double seconds = ticksPerSecond > 1e-9 ? keyTime / ticksPerSecond : keyTime;
            return (long)Math.Round(seconds * FbxTicksPerSecond);
        }

        private void WriteVectorCurveNode(long modelId, long layerId, string kind, string modelProperty, long[] times,
            VectorKeyData[] keys, double ticksPerSecond, double[] xs, double[] ys, double[] zs)
        {
            bool allStep = AnimationCurveExport.AllStep(keys);
            bool cubic = !allStep && AnimationCurveExport.HasCubic(keys);
            double[][]? ins = null;
            double[][]? outs = null;
            if (cubic)
            {
                ins = new double[3][];
                outs = new double[3][];
                for (int axis = 0; axis < 3; axis++)
                    AnimationCurveExport.VectorTangents(keys, ticksPerSecond, axis, out ins[axis], out outs[axis]);
            }
            WriteCurveNode(modelId, layerId, kind, modelProperty, times, xs, ys, zs, allStep, cubic, ins, outs);
        }

        private void WriteCurveNode(long modelId, long layerId, string kind, string modelProperty, long[] times, double[] xs, double[] ys, double[] zs,
            bool step = false, bool cubic = false, double[][]? inTangents = null, double[][]? outTangents = null)
        {
            long nodeId = NewId();
            Count("AnimationCurveNode");
            Line(_objects, 1, $"AnimationCurveNode: {nodeId}, \"AnimCurveNode::{kind}\", \"\" {{");
            Line(_objects, 2, "Properties70:  {");
            Line(_objects, 3, "P: \"d|X\", \"Number\", \"\", \"A\",0");
            Line(_objects, 3, "P: \"d|Y\", \"Number\", \"\", \"A\",0");
            Line(_objects, 3, "P: \"d|Z\", \"Number\", \"\", \"A\",0");
            Line(_objects, 2, "}");
            Line(_objects, 1, "}");
            Line(_connections, 1, $"C: \"OP\",{nodeId},{modelId},\"{modelProperty}\"");
            Line(_connections, 1, $"C: \"OO\",{nodeId},{layerId}");

            WriteCurve(nodeId, "d|X", times, xs, step, cubic, inTangents?[0], outTangents?[0]);
            WriteCurve(nodeId, "d|Y", times, ys, step, cubic, inTangents?[1], outTangents?[1]);
            WriteCurve(nodeId, "d|Z", times, zs, step, cubic, inTangents?[2], outTangents?[2]);
        }

        private const long CurveFlagLinear = 24836;
        private const long CurveFlagStep = 24834;
        private const long CurveFlagCubic = 24584;

        private void WriteCurve(long curveNodeId, string channel, long[] times, double[] values,
            bool step = false, bool cubic = false, double[]? inTangents = null, double[]? outTangents = null)
        {
            if (times.Length == 0) return;
            long curveId = NewId();
            Count("AnimationCurve");
            Line(_objects, 1, $"AnimationCurve: {curveId}, \"AnimCurve::\", \"\" {{");
            Line(_objects, 2, "Default: 0");
            Line(_objects, 2, "KeyVer: 4008");
            var sb = new StringBuilder(times.Length * 14 + 64);
            sb.Append("KeyTime: *").Append(times.Length).Append(" {\n            a: ");
            for (int i = 0; i < times.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(times[i].ToString(Inv));
            }
            sb.Append("\n        }");
            Line(_objects, 2, sb.ToString());
            sb = new StringBuilder(values.Length * 12 + 64);
            sb.Append("KeyValueFloat: *").Append(values.Length).Append(" {\n            a: ");
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Num(values[i]));
            }
            sb.Append("\n        }");
            Line(_objects, 2, sb.ToString());
            bool hasTangents = cubic && inTangents != null && outTangents != null
                && inTangents.Length == times.Length && outTangents.Length == times.Length;
            if (hasTangents)
            {
                // One attribute entry per key: explicit cubic tangents (out slope, in slope, weight 1, weight 1) in value units per second.
                var flags = new StringBuilder(times.Length * 8 + 32);
                flags.Append("KeyAttrFlags: *").Append(times.Length).Append(" {\n            a: ");
                var data = new StringBuilder(times.Length * 40 + 32);
                data.Append("KeyAttrDataFloat: *").Append(times.Length * 4).Append(" {\n            a: ");
                var refs = new StringBuilder(times.Length * 4 + 32);
                refs.Append("KeyAttrRefCount: *").Append(times.Length).Append(" {\n            a: ");
                for (int i = 0; i < times.Length; i++)
                {
                    if (i > 0) { flags.Append(','); data.Append(','); refs.Append(','); }
                    flags.Append(CurveFlagCubic.ToString(Inv));
                    data.Append(Num(outTangents![i])).Append(',').Append(Num(inTangents![i])).Append(",1,1");
                    refs.Append('1');
                }
                flags.Append("\n        }");
                data.Append("\n        }");
                refs.Append("\n        }");
                Line(_objects, 2, flags.ToString());
                Line(_objects, 2, data.ToString());
                Line(_objects, 2, refs.ToString());
            }
            else
            {
                long flag = step ? CurveFlagStep : CurveFlagLinear;
                Line(_objects, 2, "KeyAttrFlags: *1 {");
                Line(_objects, 3, $"a: {flag.ToString(Inv)}");
                Line(_objects, 2, "}");
                Line(_objects, 2, "KeyAttrDataFloat: *4 {");
                Line(_objects, 3, "a: 0,0,0,0");
                Line(_objects, 2, "}");
                Line(_objects, 2, "KeyAttrRefCount: *1 {");
                Line(_objects, 3, $"a: {times.Length}");
                Line(_objects, 2, "}");
            }
            Line(_objects, 1, "}");
            Line(_connections, 1, $"C: \"OP\",{curveId},{curveNodeId},\"{channel}\"");
        }

        // ------------------------------------------------------------------ Assembly

        private static void Line(StringBuilder sb, int indent, string text)
        {
            for (int i = 0; i < indent; i++) sb.Append('\t');
            sb.Append(text);
            sb.Append('\n');
        }

        private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 1f;

        private string Assemble()
        {
            var sb = new StringBuilder(_objects.Length + _connections.Length + 4096);
            Line(sb, 0, "; FBX 7.4.0 project file");
            Line(sb, 0, "; Created by Chowme 3D");
            Line(sb, 0, "");
            Line(sb, 0, "FBXHeaderExtension:  {");
            Line(sb, 1, "FBXHeaderVersion: 1003");
            Line(sb, 1, "FBXVersion: 7400");
            Line(sb, 1, "CreationTimeStamp:  {");
            Line(sb, 2, "Version: 1000");
            Line(sb, 2, $"Year: {DateTime.Now.Year}");
            Line(sb, 2, $"Month: {DateTime.Now.Month}");
            Line(sb, 2, $"Day: {DateTime.Now.Day}");
            Line(sb, 2, $"Hour: {DateTime.Now.Hour}");
            Line(sb, 2, $"Minute: {DateTime.Now.Minute}");
            Line(sb, 2, $"Second: {DateTime.Now.Second}");
            Line(sb, 2, $"Millisecond: {DateTime.Now.Millisecond}");
            Line(sb, 1, "}");
            Line(sb, 1, "Creator: \"Chowme 3D\"");
            Line(sb, 0, "}");
            Line(sb, 0, "GlobalSettings:  {");
            Line(sb, 1, "Version: 1000");
            Line(sb, 1, "Properties70:  {");
            Line(sb, 2, "P: \"UpAxis\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"UpAxisSign\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"FrontAxis\", \"int\", \"Integer\", \"\",2");
            Line(sb, 2, "P: \"FrontAxisSign\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"CoordAxis\", \"int\", \"Integer\", \"\",0");
            Line(sb, 2, "P: \"CoordAxisSign\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"OriginalUpAxis\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"OriginalUpAxisSign\", \"int\", \"Integer\", \"\",1");
            Line(sb, 2, "P: \"UnitScaleFactor\", \"double\", \"Number\", \"\",1");
            Line(sb, 2, "P: \"TimeMode\", \"enum\", \"\", \"\",11");
            Line(sb, 2, "P: \"TimeSpanStart\", \"KTime\", \"Time\", \"\",0");
            Line(sb, 2, "P: \"TimeSpanStop\", \"KTime\", \"Time\", \"\",46186158000");
            Line(sb, 1, "}");
            Line(sb, 0, "}");
            Line(sb, 0, "Documents:  {");
            Line(sb, 1, "Count: 1");
            Line(sb, 1, "Document: 100000, \"\", \"Scene\" {");
            Line(sb, 2, "Properties70:  {");
            Line(sb, 3, "P: \"SourceObject\", \"object\", \"\", \"\"");
            Line(sb, 3, "P: \"ActiveAnimStackName\", \"KString\", \"\", \"\", \"\"");
            Line(sb, 2, "}");
            Line(sb, 2, "RootNode: 0");
            Line(sb, 1, "}");
            Line(sb, 0, "}");
            Line(sb, 0, "References:  {");
            Line(sb, 0, "}");

            Line(sb, 0, "Definitions:  {");
            Line(sb, 1, "Version: 100");
            int objectCount = _typeCounts.Values.Sum() + 1;
            Line(sb, 1, $"Count: {objectCount}");
            Line(sb, 1, "ObjectType: \"GlobalSettings\" {");
            Line(sb, 2, "Count: 1");
            Line(sb, 1, "}");
            foreach (var (type, count) in _typeCounts.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                Line(sb, 1, $"ObjectType: \"{type}\" {{");
                Line(sb, 2, $"Count: {count}");
                Line(sb, 1, "}");
            }
            Line(sb, 0, "}");

            Line(sb, 0, "Objects:  {");
            sb.Append(_objects);
            Line(sb, 0, "}");
            Line(sb, 0, "Connections:  {");
            sb.Append(_connections);
            Line(sb, 0, "}");
            Line(sb, 0, "Takes:  {");
            Line(sb, 1, "Current: \"\"");
            foreach (var (name, duration) in _takes)
            {
                long stop = (long)Math.Round(Math.Max(0, duration) * FbxTicksPerSecond);
                Line(sb, 1, $"Take: \"{name}\" {{");
                Line(sb, 2, $"FileName: \"{name}.tak\"");
                Line(sb, 2, "LocalTime: 0," + stop.ToString(Inv));
                Line(sb, 2, "ReferenceTime: 0," + stop.ToString(Inv));
                Line(sb, 1, "}");
            }
            Line(sb, 0, "}");
            return sb.ToString();
        }
    }
}
