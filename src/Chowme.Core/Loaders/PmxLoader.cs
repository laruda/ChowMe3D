using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Chowme.Core;

/// <summary>
/// Native reader for MikuMikuDance PMX models (PMX 2.0 / 2.1). Reads vertices, faces, textures,
/// materials and the bone hierarchy. PMX is left-handed, so Z is flipped and winding is reversed
/// to match Chowme's right-handed renderer.
/// </summary>
public static class PmxLoader
{
    private sealed class Reader
    {
        private readonly byte[] _d;
        private int _p;
        public Reader(byte[] data) { _d = data; }

        public int Position { get => _p; set => _p = value; }
        public int Remaining => _d.Length - _p;

        private void Need(int n)
        {
            if (n < 0 || _p + n > _d.Length) throw new EndOfStreamException();
        }

        public byte U8() { Need(1); return _d[_p++]; }
        public sbyte S8() { Need(1); return (sbyte)_d[_p++]; }
        public ushort U16() { Need(2); ushort v = BitConverter.ToUInt16(_d, _p); _p += 2; return v; }
        public short S16() { Need(2); short v = unchecked((short)(_d[_p] | (_d[_p + 1] << 8))); _p += 2; return v; }
        public int I32() { Need(4); int v = BitConverter.ToInt32(_d, _p); _p += 4; return v; }
        public uint U32() { Need(4); uint v = BitConverter.ToUInt32(_d, _p); _p += 4; return v; }
        public float F32() { Need(4); float v = BitConverter.ToSingle(_d, _p); _p += 4; return v; }
        public Vector2 V2() => new(F32(), F32());
        public Vector3 V3() => new(F32(), F32(), F32());
        public Vector4 V4() => new(F32(), F32(), F32(), F32());
        public void Skip(int n) { Need(n); _p += n; }

        public int VertexIndex(int size) => size switch
        {
            1 => U8(),
            2 => U16(),
            3 => (int)(U32() & 0xFFFFFF),
            _ => I32()
        };

        public int SignedIndex(int size) => size switch
        {
            1 => S8(),
            2 => S16(),
            3 => (int)(I32() << 8 >> 8),
            _ => I32()
        };
    }

    private sealed class PmxMaterial
    {
        public string Name = "";
        public Vector4 Diffuse = Vector4.One;
        public Vector3 Specular;
        public float Specularity;
        public Vector3 Ambient;
        public byte Flags;
        public int TextureIndex = -1;
        public int FaceIndexCount;
    }

    private sealed class PmxBone
    {
        public string Name = "";
        public int Parent = -1;
        public Vector3 Position;
        public int AppendParent = -1;
        public float AppendWeight;
        public bool AppendRotation;
    }

    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string fullPath = Path.GetFullPath(path);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(fullPath); }
        catch (Exception ex) { throw new ModelLoadException($"Could not read '{Path.GetFileName(fullPath)}': {ex.Message}", ex); }

        ct.ThrowIfCancellationRequested();
        if (bytes.Length < 16 || bytes[0] != 'P' || bytes[1] != 'M' || bytes[2] != 'X' || bytes[3] != ' ')
            throw new ModelLoadException($"'{Path.GetFileName(fullPath)}' is not a valid PMX file (missing PMX header).");

        var r = new Reader(bytes);
        r.Skip(4);
        float version = r.F32();
        if (version < 1.99f || version > 2.2f)
            throw new ModelLoadException($"Unsupported PMX version {version.ToString("0.0", CultureInfo.InvariantCulture)}.");
        int globalsCount = r.U8();
        if (globalsCount < 8) throw new ModelLoadException("The PMX header is incomplete.");
        byte[] g = new byte[globalsCount];
        for (int i = 0; i < globalsCount; i++) g[i] = r.U8();
        int encoding = g[0];          // 0 = UTF-16LE, 1 = UTF-8
        int additionalUv = g[1];
        int vertexIndexSize = ClampIndexSize(g[2]);
        int textureIndexSize = ClampIndexSize(g[3]);
        int materialIndexSize = ClampIndexSize(g[4]);
        int boneIndexSize = ClampIndexSize(g[5]);
        int morphIndexSize = ClampIndexSize(g[6]);
        int rigidIndexSize = ClampIndexSize(g[7]);

        string ReadText()
        {
            int len = r.I32();
            if (len < 0 || len > r.Remaining) throw new EndOfStreamException();
            if (len == 0) return "";
            string s = encoding == 1
                ? Encoding.UTF8.GetString(bytes, r.Position, len)
                : Encoding.Unicode.GetString(bytes, r.Position, len);
            r.Skip(len);
            return s.TrimEnd('\0');
        }

        string modelName = ReadText();
        string modelNameEn = ReadText();
        ReadText(); // comment
        ReadText(); // comment (english)

        if (string.IsNullOrWhiteSpace(modelName)) modelName = string.IsNullOrWhiteSpace(modelNameEn) ? Path.GetFileNameWithoutExtension(fullPath) : modelNameEn;

        // ---- Vertices ----
        int vertexCount = r.I32();
        if (vertexCount < 0) throw new ModelLoadException("The PMX file has an invalid vertex count.");
        var positions = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var uvs = new Vector2[vertexCount];
        // Up to 4 weighted bones per vertex (PMX bone indices, resolved to node indices below).
        var vertexBones = new int[vertexCount * 4];
        var vertexWeights = new float[vertexCount * 4];
        Array.Fill(vertexBones, -1);
        for (int i = 0; i < vertexCount; i++)
        {
            if ((i & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
            var p = r.V3();
            var n = r.V3();
            var uv = r.V2();
            positions[i] = new Vector3(p.X, p.Y, -p.Z);
            normals[i] = new Vector3(n.X, n.Y, -n.Z);
            uvs[i] = uv;
            if (additionalUv > 0) r.Skip(additionalUv * 16);
            byte weightType = r.U8();
            int b4 = i * 4;
            switch (weightType)
            {
                case 0: // BDEF1
                {
                    int b0 = r.SignedIndex(boneIndexSize);
                    if (b0 >= 0) { vertexBones[b4] = b0; vertexWeights[b4] = 1f; }
                    break;
                }
                case 1: // BDEF2
                {
                    int b0 = r.SignedIndex(boneIndexSize);
                    int b1 = r.SignedIndex(boneIndexSize);
                    float w0 = r.F32();
                    if (b0 >= 0 && w0 > 0f) { vertexBones[b4] = b0; vertexWeights[b4] = w0; }
                    if (b1 >= 0 && 1f - w0 > 0f) { vertexBones[b4 + 1] = b1; vertexWeights[b4 + 1] = 1f - w0; }
                    break;
                }
                case 2: // BDEF4
                case 4: // QDEF
                {
                    Span<int> bs = stackalloc int[4];
                    for (int k = 0; k < 4; k++) bs[k] = r.SignedIndex(boneIndexSize);
                    for (int k = 0; k < 4; k++)
                    {
                        float w = r.F32();
                        if (bs[k] >= 0 && w > 0f && float.IsFinite(w)) { vertexBones[b4 + k] = bs[k]; vertexWeights[b4 + k] = w; }
                    }
                    break;
                }
                case 3: // SDEF
                {
                    int b0 = r.SignedIndex(boneIndexSize);
                    int b1 = r.SignedIndex(boneIndexSize);
                    float w0 = r.F32();
                    r.Skip(36); // C, R0, R1
                    if (b0 >= 0 && w0 > 0f) { vertexBones[b4] = b0; vertexWeights[b4] = w0; }
                    if (b1 >= 0 && 1f - w0 > 0f) { vertexBones[b4 + 1] = b1; vertexWeights[b4 + 1] = 1f - w0; }
                    break;
                }
                default:
                    throw new ModelLoadException($"Unsupported PMX vertex weight type {weightType}.");
            }
            r.Skip(4); // edge scale
        }

        // ---- Faces ----
        int indexCount = r.I32();
        if (indexCount < 0) throw new ModelLoadException("The PMX file has an invalid face count.");
        var indices = new int[indexCount];
        for (int i = 0; i < indexCount; i++) indices[i] = r.VertexIndex(vertexIndexSize);

        // ---- Textures ----
        int textureCount = r.I32();
        if (textureCount < 0) throw new ModelLoadException("The PMX file has an invalid texture count.");
        var textureNames = new string[textureCount];
        for (int i = 0; i < textureCount; i++) textureNames[i] = ReadText();

        // ---- Materials ----
        int materialCount = r.I32();
        if (materialCount < 0) throw new ModelLoadException("The PMX file has an invalid material count.");
        var materials = new List<PmxMaterial>(materialCount);
        for (int i = 0; i < materialCount; i++)
        {
            var m = new PmxMaterial { Name = ReadText() };
            ReadText(); // english name
            m.Diffuse = r.V4();
            m.Specular = r.V3();
            m.Specularity = r.F32();
            m.Ambient = r.V3();
            m.Flags = r.U8();
            r.Skip(16); // edge color
            r.Skip(4);  // edge size
            m.TextureIndex = r.SignedIndex(textureIndexSize);
            r.Skip(textureIndexSize); // sphere / environment texture
            r.Skip(1);  // environment blend mode
            byte toonReference = r.U8();
            if (toonReference == 0) r.Skip(textureIndexSize);
            else r.Skip(1);
            ReadText(); // memo
            m.FaceIndexCount = r.I32();
            if (string.IsNullOrWhiteSpace(m.Name)) m.Name = $"Material {i + 1}";
            materials.Add(m);
        }

        // ---- Bones (optional: parsed defensively, rendering only needs the header/geometry/materials) ----
        var bones = new List<PmxBone>();
        try
        {
            int boneCount = r.I32();
            if (boneCount > 0 && boneCount < 1_000_000)
            {
                for (int i = 0; i < boneCount; i++)
                {
                    string name = ReadText();
                    ReadText();
                    Vector3 pos = r.V3();
                    int parent = r.SignedIndex(boneIndexSize);
                    r.I32(); // layer
                    ushort flags = r.U16();
                    if ((flags & 0x0001) != 0) r.Skip(boneIndexSize);
                    else r.Skip(12);
                    int appendParent = -1;
                    float appendWeight = 0f;
                    bool appendRotation = (flags & 0x0100) != 0;
                    if ((flags & 0x0300) != 0)
                    {
                        appendParent = r.SignedIndex(boneIndexSize);
                        appendWeight = r.F32();
                    }
                    if ((flags & 0x0400) != 0) r.Skip(12);                 // fixed axis
                    if ((flags & 0x0800) != 0) r.Skip(24);                 // local axis (X and Z)
                    if ((flags & 0x2000) != 0) r.Skip(4);                  // external parent deform
                    if ((flags & 0x0020) != 0)
                    {
                        r.Skip(boneIndexSize); // IK target
                        r.Skip(8);             // loop count + limit angle
                        int links = r.I32();
                        if (links < 0 || links > 100_000) throw new EndOfStreamException();
                        for (int l = 0; l < links; l++)
                        {
                            r.Skip(boneIndexSize);
                            byte hasLimit = r.U8();
                            if (hasLimit != 0) r.Skip(24);
                        }
                    }
                    bones.Add(new PmxBone
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? $"Bone {i + 1}" : name,
                        Parent = parent,
                        Position = new Vector3(pos.X, pos.Y, -pos.Z),
                        AppendParent = appendParent,
                        AppendWeight = appendWeight,
                        AppendRotation = appendRotation
                    });
                }
            }
        }
        catch
        {
            bones.Clear(); // truncated or non-standard bone section: keep the geometry
        }

        // ---- Build scene ----
        var scene = new ModelScene
        {
            FilePath = fullPath,
            FileName = Path.GetFileName(fullPath),
            FormatName = "PMX"
        };

        string baseDir = Path.GetDirectoryName(fullPath) ?? "";
        var textureCache = new Dictionary<int, TextureData?>();
        TextureData? GetTexture(int index)
        {
            if (index < 0 || index >= textureNames.Length) return null;
            if (textureCache.TryGetValue(index, out var cached)) return cached;
            TextureData? td = LoadTexture(baseDir, textureNames[index], scene.Warnings);
            textureCache[index] = td;
            if (td != null && !scene.Textures.Contains(td)) scene.Textures.Add(td);
            return td;
        }

        static float SrgbToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);

        // MMD "付与回転" (append rotation) with weight 1: deform bones such as 左足D copy the local rotation
        // of their source bone (左足). When both bones share the same rest position (the usual MMD rig), making
        // the deform bone a child of the source reproduces that rotation exactly in preview and exports.
        var deformParent = new int[bones.Count];
        for (int i = 0; i < bones.Count; i++) deformParent[i] = bones[i].Parent;
        for (int i = 0; i < bones.Count; i++)
        {
            var bone = bones[i];
            int src = bone.AppendParent;
            if (!bone.AppendRotation || MathF.Abs(bone.AppendWeight - 1f) > 1e-4f) continue;
            if (src < 0 || src >= bones.Count || src == i) continue;
            if (Vector3.DistanceSquared(bone.Position, bones[src].Position) > 1e-8f) continue;
            int guard = 0;
            for (int p = src; p >= 0 && p < bones.Count && guard < 64; p = bones[p].AppendParent, guard++)
                if (p == i) { src = -1; break; }
            if (src >= 0) deformParent[i] = src;
        }

        // Root node 0 + bone nodes 1..N. PMX stores absolute bone positions, so each node gets its local offset.
        scene.Nodes.Add(new NodeData { Name = modelName, Parent = -1, BaseLocal = Matrix4x4.Identity });
        for (int i = 0; i < bones.Count; i++)
        {
            int boneParent = deformParent[i];
            int parentNode = boneParent >= 0 && boneParent < bones.Count ? boneParent + 1 : 0;
            if (parentNode == i + 1) parentNode = 0;
            Vector3 parentPos = parentNode > 0 && parentNode - 1 < bones.Count ? bones[parentNode - 1].Position : Vector3.Zero;
            Vector3 localPos = bones[i].Position - parentPos;
            scene.Nodes.Add(new NodeData
            {
                Name = bones[i].Name,
                Parent = parentNode,
                BaseLocal = Matrix4x4.CreateTranslation(localPos),
                BasePosition = localPos,
                BaseRotation = Quaternion.Identity,
                BaseScale = Vector3.One
            });
        }

        var uiRoot = new SceneTreeNode { Name = scene.FileName, Kind = "root", NodeIndex = 0 };
        scene.Tree.Add(uiRoot);
        var uiMeshes = new SceneTreeNode { Name = "PMX model", Kind = "group" };
        uiRoot.Children.Add(uiMeshes);

        // Faces are shared across materials; each material gets its own index range.
        int faceCursor = 0;
        for (int mi = 0; mi < materials.Count; mi++)
        {
            ct.ThrowIfCancellationRequested();
            var pm = materials[mi];
            int count = pm.FaceIndexCount;
            if (count <= 0) continue;
            if (faceCursor >= indexCount) break;
            count = Math.Min(count, indexCount - faceCursor);
            int start = faceCursor;
            faceCursor += count;

            var md = new MaterialData
            {
                Name = pm.Name,
                BaseColor = new Vector4(
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.X, 0f, 1f)), 0f, 1f),
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.Y, 0f, 1f)), 0f, 1f),
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.Z, 0f, 1f)), 0f, 1f),
                    Math.Clamp(pm.Diffuse.W, 0f, 1f)),
                Roughness = Math.Clamp(1f - pm.Specularity / 40f, 0.25f, 0.9f),
                Metallic = 0f,
                DoubleSided = (pm.Flags & 0x01) != 0,
                AlphaMode = pm.Diffuse.W < 0.999f ? AlphaMode.Blend : AlphaMode.Opaque,
                Toon = true,
                ShadeColor = new Vector3(
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.X, 0f, 1f)) * 0.55f + SrgbToLinear(Math.Clamp(pm.Ambient.X, 0f, 1f)) * 0.25f, 0f, 1f),
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.Y, 0f, 1f)) * 0.55f + SrgbToLinear(Math.Clamp(pm.Ambient.Y, 0f, 1f)) * 0.25f, 0f, 1f),
                    Math.Clamp(SrgbToLinear(Math.Clamp(pm.Diffuse.Z, 0f, 1f)) * 0.55f + SrgbToLinear(Math.Clamp(pm.Ambient.Z, 0f, 1f)) * 0.25f, 0f, 1f)),
                ShadingToony = 0.85f,
                ShadingShift = 0f
            };
            md.BaseColorTexture = GetTexture(pm.TextureIndex);
            int materialIndex = scene.Materials.Count;
            scene.Materials.Add(md);

            // Remap the material's faces to a compact vertex buffer.
            var remap = new Dictionary<int, uint>();
            var localVerts = new List<VertexData>();
            var localOriginal = new List<int>();
            var localIndices = new List<uint>(count);
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = indices[start + i];
                int b = indices[start + i + 1];
                int c = indices[start + i + 2];
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount) continue;

                uint Add(int vi)
                {
                    if (remap.TryGetValue(vi, out uint existing)) return existing;
                    Vector3 n = normals[vi];
                    if (!float.IsFinite(n.X) || !float.IsFinite(n.Y) || !float.IsFinite(n.Z) || n.LengthSquared() < 1e-10f) n = Vector3.UnitY;
                    else n = Vector3.Normalize(n);
                    Vector2 uv = uvs[vi];
                    if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) uv = Vector2.Zero;
                    uint ni = (uint)localVerts.Count;
                    localVerts.Add(new VertexData(positions[vi], n, uv));
                    localOriginal.Add(vi);
                    remap[vi] = ni;
                    return ni;
                }

                uint ia = Add(a);
                uint ib = Add(b);
                uint ic = Add(c);
                // Flipping Z mirrors the model, so reverse the winding to keep front faces outward.
                localIndices.Add(ia);
                localIndices.Add(ic);
                localIndices.Add(ib);
            }
            if (localIndices.Count == 0) continue;

            var mesh = new MeshData
            {
                Name = pm.Name,
                MaterialIndex = materialIndex,
                NodeIndex = 0,
                Vertices = localVerts.ToArray(),
                Indices = localIndices.ToArray(),
                WorldVertices = localVerts.ToArray(),
                Animated = false
            };

            // Skin weights: PMX vertices are stored in model space, so each bone offset is the inverse
            // of its rest translation. With the animator, vertices then follow the bone pose.
            if (bones.Count > 0 && localOriginal.Count > 0)
            {
                int localCount = localOriginal.Count;
                var slots = new int[localCount * 4];
                var weights = new float[localCount * 4];
                Array.Fill(slots, -1);
                bool anyWeight = false;
                for (int li = 0; li < localCount; li++)
                {
                    int vi = localOriginal[li];
                    int srcBase = vi * 4;
                    int dstBase = li * 4;
                    for (int k = 0; k < 4; k++)
                    {
                        int bone = vertexBones[srcBase + k];
                        float w = vertexWeights[srcBase + k];
                        if (bone < 0 || bone >= bones.Count || !(w > 0f) || !float.IsFinite(w)) continue;
                        slots[dstBase + k] = bone;
                        weights[dstBase + k] = w;
                        anyWeight = true;
                    }
                }
                if (anyWeight)
                {
                    var boneNodes = new int[bones.Count];
                    var boneOffsets = new Matrix4x4[bones.Count];
                    for (int bi = 0; bi < bones.Count; bi++)
                    {
                        boneNodes[bi] = bi + 1;
                        boneOffsets[bi] = Matrix4x4.CreateTranslation(-bones[bi].Position);
                    }
                    mesh.IsSkinned = true;
                    mesh.Animated = true;
                    mesh.Skin = new SkinData
                    {
                        BoneNodes = boneNodes,
                        BoneOffsets = boneOffsets,
                        VertexBoneSlots = slots,
                        VertexBoneWeights = weights
                    };
                }
            }

            scene.Meshes.Add(mesh);
            uiMeshes.Children.Add(new SceneTreeNode
            {
                Name = pm.Name,
                Kind = "mesh",
                Detail = (localIndices.Count / 3).ToString(CultureInfo.InvariantCulture),
                MeshIndex = scene.Meshes.Count - 1,
                NodeIndex = 0
            });
        }

        if (scene.Meshes.Count == 0)
            throw new ModelLoadException("The PMX model contains no drawable geometry.");

        // Bone hierarchy in the UI tree (grouped, so models with many bones stay readable).
        if (bones.Count > 0)
        {
            var uiBones = new SceneTreeNode { Name = $"Bones ({bones.Count})", Kind = "group" };
            uiRoot.Children.Add(uiBones);
            var boneChildren = new List<int>[bones.Count];
            for (int i = 0; i < bones.Count; i++) boneChildren[i] = new List<int>();
            var roots = new List<int>();
            for (int i = 0; i < bones.Count; i++)
            {
                int p = deformParent[i];
                if (p >= 0 && p < bones.Count && p != i) boneChildren[p].Add(i);
                else roots.Add(i);
            }
            SceneTreeNode BuildBone(int index, int depth)
            {
                var node = new SceneTreeNode { Name = bones[index].Name, Kind = "group", NodeIndex = index + 1 };
                if (depth < 24)
                    foreach (int child in boneChildren[index]) node.Children.Add(BuildBone(child, depth + 1));
                return node;
            }
            foreach (int rootBone in roots) uiBones.Children.Add(BuildBone(rootBone, 0));
        }

        try { _ = new SceneAnimator(scene); } catch { /* static geometry works without the animator */ }
        scene.RecalculateBounds();
        scene.ImportSeconds = sw.Elapsed.TotalSeconds;
        return scene;
    }

    private static int ClampIndexSize(byte size) => size is 1 or 2 or 4 ? size : 4;

    private static TextureData? LoadTexture(string baseDir, string rawName, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        string name = rawName.Trim().Trim('"');
        string normalized = name.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        string candidate = Path.IsPathRooted(normalized) ? normalized : Path.Combine(baseDir, normalized);
        try
        {
            if (!File.Exists(candidate))
            {
                string fileName = Path.GetFileName(normalized);
                string alt = Path.Combine(baseDir, fileName);
                if (File.Exists(alt)) candidate = alt;
                else
                {
                    // Windows paths are case-insensitive; match by file name ignoring case as a fallback.
                    string? found = null;
                    if (Directory.Exists(baseDir))
                    {
                        foreach (string f in Directory.EnumerateFiles(baseDir))
                        {
                            if (string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase)) { found = f; break; }
                        }
                    }
                    if (found == null)
                    {
                        warnings.Add($"Texture not found: {rawName}");
                        return null;
                    }
                    candidate = found;
                }
            }
            return TextureDecoder.TryDecodeFile(candidate, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not read texture '{rawName}': {ex.Message}");
            return null;
        }
    }
}
