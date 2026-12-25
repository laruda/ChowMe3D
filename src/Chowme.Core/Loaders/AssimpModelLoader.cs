using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Assimp;
using Assimp.Configs;

namespace Chowme.Core;

/// <summary>Loads all formats supported by the native Assimp library and normalizes them into <see cref="ModelScene"/>.</summary>
public static class AssimpModelLoader
{
    // Formats whose source data is Z-up and are rotated to the viewer's Y-up convention.
    private static readonly HashSet<string> ZUpFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        ".stl", ".3mf", ".3ds", ".md2", ".md3", ".md5mesh"
    };

    private sealed class RawMesh
    {
        public string Name = "Mesh";
        public int MaterialIndex;
        public VertexData[] Vertices = Array.Empty<VertexData>();
        public uint[] Indices = Array.Empty<uint>();
        public uint[] FaceIndices = Array.Empty<uint>();
        public int[] FaceSizes = Array.Empty<int>();
        public List<MorphTargetData> MorphTargets = new();
        public int SourceMeshIndex = -1;
    }

    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var scene = new ModelScene
        {
            FilePath = Path.GetFullPath(path),
            FileName = Path.GetFileName(path)
        };

        Assimp.Scene ai;
        try
        {
            using var ctx = new AssimpContext();
            ctx.SetConfig(new NormalSmoothingAngleConfig(80f));

            // No Triangulate step: polygons keep their original shape (quads stay quads) and are
            // fan-triangulated only for drawing, so wireframes, stats and edits see the real mesh.
            const PostProcessSteps steps =
                PostProcessSteps.SortByPrimitiveType |
                PostProcessSteps.GenerateSmoothNormals |
                PostProcessSteps.JoinIdenticalVertices |
                PostProcessSteps.LimitBoneWeights |
                PostProcessSteps.ValidateDataStructure |
                PostProcessSteps.ImproveCacheLocality;

            ct.ThrowIfCancellationRequested();
            ai = ctx.ImportFile(path, steps) ?? throw new ModelLoadException($"Assimp returned no data for '{Path.GetFileName(path)}'.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ModelLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ModelLoadException($"Could not read '{Path.GetFileName(path)}': {ex.Message}", ex);
        }

        if (ai.RootNode == null || ai.Meshes == null || ai.MeshCount == 0)
            throw new ModelLoadException($"'{Path.GetFileName(path)}' contains no 3D geometry.");

        ct.ThrowIfCancellationRequested();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        var rootCorrection = ZUpFormats.Contains(ext)
            ? Matrix4x4.CreateRotationX(-MathF.PI / 2f)
            : Matrix4x4.Identity;

        var warnings = scene.Warnings;
        var warningSet = new HashSet<string>(StringComparer.Ordinal);
        void Warn(string message)
        {
            if (warningSet.Add(message)) warnings.Add(message);
        }

        // ---------- Nodes ----------
        var nodes = scene.Nodes;
        var root = MakeNode(Path.GetFileNameWithoutExtension(path), -1, rootCorrection);
        nodes.Add(root);

        var nameToNode = new Dictionary<string, int>(StringComparer.Ordinal);
        var nodeHasAnimatedAncestor = new List<bool> { false };
        var ownAnimated = new List<bool> { false };

        void AddChildNodes(Node aiNode, int parentIndex, SceneTreeNode uiParent)
        {
            ct.ThrowIfCancellationRequested();
            var local = ToNumerics(aiNode.Transform);
            int idx = nodes.Count;
            var node = MakeNode(string.IsNullOrWhiteSpace(aiNode.Name) ? $"Node {idx}" : aiNode.Name, parentIndex, local);
            nodes.Add(node);
            nodes[parentIndex].Children.Add(idx);
            nodeHasAnimatedAncestor.Add(false);
            ownAnimated.Add(false);
            if (!string.IsNullOrEmpty(aiNode.Name)) nameToNode.TryAdd(aiNode.Name, idx);

            var ui = new SceneTreeNode
            {
                Name = node.Name,
                Kind = aiNode.HasMeshes ? "group-mesh" : "group",
                Detail = aiNode.HasMeshes ? aiNode.MeshCount.ToString(CultureInfo.InvariantCulture) : null,
                NodeIndex = idx
            };
            uiParent.Children.Add(ui);

            foreach (int meshIndex in aiNode.MeshIndices)
            {
                if (meshIndex >= 0 && meshIndex < ai.MeshCount)
                {
                    var am = ai.Meshes[meshIndex];
                    ui.Children.Add(new SceneTreeNode
                    {
                        Name = string.IsNullOrWhiteSpace(am.Name) ? $"Mesh {meshIndex}" : am.Name,
                        Kind = "mesh",
                        Detail = (am.FaceCount).ToString(CultureInfo.InvariantCulture)
                    });
                }
            }

            foreach (var child in aiNode.Children)
                AddChildNodes(child, idx, ui);
        }

        var rootUi = new SceneTreeNode { Name = scene.FileName, Kind = "root", NodeIndex = 0 };
        scene.Tree.Add(rootUi);

        foreach (int meshIndex in ai.RootNode.MeshIndices)
        {
            var am = ai.Meshes[meshIndex];
            rootUi.Children.Add(new SceneTreeNode
            {
                Name = string.IsNullOrWhiteSpace(am.Name) ? $"Mesh {meshIndex}" : am.Name,
                Kind = "mesh",
                Detail = am.FaceCount.ToString(CultureInfo.InvariantCulture)
            });
        }
        foreach (var child in ai.RootNode.Children)
            AddChildNodes(child, 0, rootUi);

        // Map each mesh index to the first node that references it (for non-skinned mesh transforms).
        var meshOwnerNode = new int[ai.MeshCount];
        Array.Fill(meshOwnerNode, -1);
        for (int n = 0; n < nodes.Count; n++)
        {
            // Mesh lists are collected again by walking the node tree in order; keep a helper list.
        }
        var nodeMeshIndices = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) nodeMeshIndices[i] = new List<int>();
        foreach (int mi in ai.RootNode.MeshIndices) if (mi >= 0 && mi < ai.MeshCount) { nodeMeshIndices[0].Add(mi); meshOwnerNode[mi] = 0; }
        // AddChildNodes created nodes in pre-order starting at index 1. Walk the Assimp tree again in the same order.
        int walkIndex = 1;
        void AttachMeshes(Node aiNode)
        {
            foreach (var child in aiNode.Children)
            {
                int idx = walkIndex++;
                foreach (int mi in child.MeshIndices)
                {
                    if (mi < 0 || mi >= ai.MeshCount) continue;
                    nodeMeshIndices[idx].Add(mi);
                    if (meshOwnerNode[mi] < 0) meshOwnerNode[mi] = idx;
                }
                AttachMeshes(child);
            }
        }
        AttachMeshes(ai.RootNode);

        // ---------- Textures & materials ----------
        var embeddedCache = new Dictionary<string, TextureData?>(StringComparer.Ordinal);
        var externalCache = new Dictionary<string, TextureData?>(StringComparer.OrdinalIgnoreCase);
        var textureList = scene.Textures;
        var baseDir = Path.GetDirectoryName(scene.FilePath) ?? "";

        TextureData? ResolveTexture(string? filePath, string materialName)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;
            filePath = filePath.Trim();
            if (filePath.StartsWith('*'))
            {
                if (embeddedCache.TryGetValue(filePath, out var cached)) return cached;
                EmbeddedTexture? embedded = null;
                try { embedded = ai.GetEmbeddedTexture(filePath); } catch { /* fall back to index lookup */ }
                if (embedded == null && int.TryParse(filePath.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)
                    && idx >= 0 && idx < ai.TextureCount)
                {
                    embedded = ai.Textures[idx];
                }

                TextureData? td = null;
                if (embedded != null)
                {
                    string label = $"Embedded texture {filePath} ({materialName})";
                    if (embedded.IsCompressed && embedded.CompressedData is { Length: > 0 })
                    {
                        td = TextureDecoder.TryDecode(embedded.CompressedData, label, null, warnings);
                    }
                    else if (embedded.HasNonCompressedData && embedded.Width > 0 && embedded.Height > 0)
                    {
                        var texels = embedded.NonCompressedData;
                        if (texels != null && texels.Length >= embedded.Width * embedded.Height)
                        {
                            int count = embedded.Width * embedded.Height;
                            var bgra = new byte[count * 4];
                            bool anyAlpha = false;
                            for (int i = 0; i < count; i++)
                            {
                                var t = texels[i];
                                bgra[i * 4] = t.B;
                                bgra[i * 4 + 1] = t.G;
                                bgra[i * 4 + 2] = t.R;
                                bgra[i * 4 + 3] = t.A;
                                if (t.A != 0) anyAlpha = true;
                            }
                            if (!anyAlpha)
                                for (int i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
                            td = TextureDecoder.FromBgra(bgra, embedded.Width, embedded.Height, label, warnings);
                        }
                    }
                }
                if (td == null) Warn($"Could not load embedded texture '{filePath}'.");
                else textureList.Add(td);
                embeddedCache[filePath] = td;
                return td;
            }

            if (externalCache.TryGetValue(filePath, out var extCached)) return extCached;
            string? resolved = ResolveExternalPath(baseDir, filePath);
            TextureData? result = null;
            if (resolved != null)
            {
                result = TextureDecoder.TryDecodeFile(resolved, warnings);
                if (result == null) Warn($"Could not decode texture '{Path.GetFileName(resolved)}'.");
            }
            else
            {
                Warn($"Texture not found: {filePath}");
            }

            if (result != null) textureList.Add(result);
            externalCache[filePath] = result;
            return result;
        }

        string? TryPbrTexture(Material mat, int kind)
        {
            // Some importers (glTF/GLB) fill the PBR block without reporting Material.IsPBRMaterial.
            try
            {
                var pbr = mat.PBR;
                if (pbr == null) return null;
                return kind switch
                {
                    0 when pbr.HasTextureBaseColor => pbr.TextureBaseColor.FilePath,
                    1 when pbr.HasTextureNormalCamera => pbr.TextureNormalCamera.FilePath,
                    2 when pbr.HasTextureMetalness => pbr.TextureMetalness.FilePath,
                    3 when pbr.HasTextureRoughness => pbr.TextureRoughness.FilePath,
                    4 when pbr.HasTextureEmissionColor => pbr.TextureEmissionColor.FilePath,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        string? SlotPath(TextureSlot slot) => string.IsNullOrWhiteSpace(slot.FilePath) ? null : slot.FilePath;

        float GetFloat(Material mat, string baseName, float fallback)
        {
            try
            {
                var p = mat.GetNonTextureProperty(baseName);
                return p != null ? p.GetFloatValue() : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        bool HasProperty(Material mat, string baseName)
        {
            try { return mat.GetNonTextureProperty(baseName) != null; }
            catch { return false; }
        }

        string? GetString(Material mat, string baseName)
        {
            try
            {
                var p = mat.GetNonTextureProperty(baseName);
                return p != null ? p.GetStringValue() : null;
            }
            catch
            {
                return null;
            }
        }

        MaterialData ConvertMaterial(Material mat, string fallbackName)
        {
            string name = string.IsNullOrWhiteSpace(mat.Name) ? fallbackName : mat.Name;
            var md = new MaterialData { Name = name };
            bool hasGltfAlpha = false;
            string? alphaModeString = GetString(mat, "$mat.gltf.alphaMode");
            if (!string.IsNullOrEmpty(alphaModeString))
            {
                hasGltfAlpha = true;
                if (alphaModeString.Equals("MASK", StringComparison.OrdinalIgnoreCase)) md.AlphaMode = AlphaMode.Mask;
                else if (alphaModeString.Equals("BLEND", StringComparison.OrdinalIgnoreCase)) md.AlphaMode = AlphaMode.Blend;
                else md.AlphaMode = AlphaMode.Opaque;
            }

            var diffuse = mat.ColorDiffuse;
            var emissive = mat.ColorEmissive;
            md.DoubleSided = mat.IsTwoSided;
            md.BaseColor = new Vector4(Clamp01(diffuse.X), Clamp01(diffuse.Y), Clamp01(diffuse.Z), 1f);
            md.Emissive = new Vector4(MathF.Max(0, emissive.X), MathF.Max(0, emissive.Y), MathF.Max(0, emissive.Z), 1f);
            md.AlphaCutoff = Math.Clamp(GetFloat(mat, "$mat.gltf.alphaCutoff", 0.5f), 0.001f, 1f);

            // glTF/GLB materials store metallicFactor / roughnessFactor even when Assimp does
            // not report IsPBRMaterial, so check the PBR properties directly too.
            bool pbrMaterial = mat.IsPBRMaterial || HasProperty(mat, "$mat.metallicFactor") || HasProperty(mat, "$mat.roughnessFactor");
            if (pbrMaterial)
            {
                md.Metallic = Math.Clamp(GetFloat(mat, "$mat.metallicFactor", 1f), 0f, 1f);
                md.Roughness = Math.Clamp(GetFloat(mat, "$mat.roughnessFactor", 1f), 0.03f, 1f);
            }
            else
            {
                md.Metallic = 0f;
                float shininess = mat.HasShininess ? mat.Shininess : 16f;
                md.Roughness = Math.Clamp(MathF.Sqrt(2f / (MathF.Max(0.01f, shininess) + 2f)), 0.08f, 1f);
            }

            // Base color texture
            string? baseColorPath = TryPbrTexture(mat, 0);
            if (string.IsNullOrWhiteSpace(baseColorPath) && mat.HasTextureDiffuse) baseColorPath = SlotPath(mat.TextureDiffuse);
            md.BaseColorTexture = ResolveTexture(baseColorPath, name);
            if (md.BaseColorTexture != null && md.BaseColor.X <= 0.0001f && md.BaseColor.Y <= 0.0001f && md.BaseColor.Z <= 0.0001f)
                md.BaseColor = Vector4.One;

            // Normal texture
            string? normalPath = TryPbrTexture(mat, 1);
            if (string.IsNullOrWhiteSpace(normalPath) && mat.HasTextureNormal) normalPath = SlotPath(mat.TextureNormal);
            md.NormalTexture = ResolveTexture(normalPath, name);
            if (mat.HasBumpScaling) md.NormalScale = Math.Clamp(mat.BumpScaling, 0.01f, 4f);

            // Metallic-roughness texture (packed: G = roughness, B = metallic)
            string? mrPath = TryPbrTexture(mat, 2);
            if (string.IsNullOrWhiteSpace(mrPath)) mrPath = TryPbrTexture(mat, 3);
            if (string.IsNullOrWhiteSpace(mrPath) && !mat.IsPBRMaterial && mat.HasTextureSpecular) mrPath = null;
            md.MetalRoughTexture = ResolveTexture(mrPath, name);

            // Occlusion
            string? occPath = null;
            if (mat.HasTextureAmbientOcclusion) occPath = SlotPath(mat.TextureAmbientOcclusion);
            md.OcclusionTexture = ResolveTexture(occPath, name);

            // Emissive
            string? emissivePath = TryPbrTexture(mat, 4);
            if (string.IsNullOrWhiteSpace(emissivePath) && mat.HasTextureEmissive) emissivePath = SlotPath(mat.TextureEmissive);
            md.EmissiveTexture = ResolveTexture(emissivePath, name);

            // Opacity / blending
            float opacity = mat.HasOpacity ? Math.Clamp(mat.Opacity, 0f, 1f) : 1f;
            md.BaseColor = new Vector4(md.BaseColor.X, md.BaseColor.Y, md.BaseColor.Z, opacity);
            if (!hasGltfAlpha)
            {
                if (opacity < 0.999f || mat.BlendMode != BlendMode.Default)
                    md.AlphaMode = AlphaMode.Blend;
            }

            if (md.Emissive.LengthSquared() < 1e-8f && md.EmissiveTexture == null)
                md.Emissive = Vector4.Zero;
            else
                md.Emissive = new Vector4(md.Emissive.X, md.Emissive.Y, md.Emissive.Z, 1f);

            return md;
        }

        for (int i = 0; i < ai.MaterialCount; i++)
        {
            MaterialData md;
            try { md = ConvertMaterial(ai.Materials[i], $"Material {i + 1}"); }
            catch (Exception ex)
            {
                Warn($"Could not fully read material {i + 1}: {ex.Message}");
                md = new MaterialData { Name = string.IsNullOrWhiteSpace(ai.Materials[i].Name) ? $"Material {i + 1}" : ai.Materials[i].Name, BaseColor = new Vector4(0.75f, 0.75f, 0.78f, 1f), Roughness = 0.7f };
            }
            scene.Materials.Add(md);
        }
        if (scene.Materials.Count == 0)
            scene.Materials.Add(new MaterialData { Name = "Default", BaseColor = new Vector4(0.78f, 0.79f, 0.82f, 1f), Roughness = 0.65f });

        // ---------- Geometry ----------
        var rawMeshes = new RawMesh?[ai.MeshCount];
        for (int mi = 0; mi < ai.MeshCount; mi++)
        {
            ct.ThrowIfCancellationRequested();
            var am = ai.Meshes[mi];
            if (am.VertexCount == 0 || am.FaceCount == 0) continue;
            // Primitive types differ between Assimp versions/exporters (FBX often reports flag combinations),
            // so rely on the triangulated face list instead of rejecting by enum value.

            var verts = new VertexData[am.VertexCount];
            bool hasNormals = am.HasNormals && am.Normals.Count >= am.VertexCount;
            bool hasUv = am.TextureCoordinateChannelCount > 0 && am.TextureCoordinateChannels[0].Count >= am.VertexCount;
            bool hasColor = am.VertexColorChannelCount > 0 && am.VertexColorChannels[0].Count >= am.VertexCount;
            var uvChannel = hasUv ? am.TextureCoordinateChannels[0] : null;

            for (int vi = 0; vi < am.VertexCount; vi++)
            {
                var p = ToNumerics(am.Vertices[vi]);
                if (!IsFinite(p)) p = Vector3.Zero;
                Vector3 n = hasNormals ? ToNumerics(am.Normals[vi]) : Vector3.UnitY;
                if (!IsFinite(n) || n.LengthSquared() < 1e-12f) n = Vector3.UnitY; else n = Vector3.Normalize(n);
                Vector2 uv = Vector2.Zero;
                if (uvChannel != null)
                {
                    var t = uvChannel[vi];
                    if (float.IsFinite(t.X) && float.IsFinite(t.Y)) uv = new Vector2(t.X, 1f - t.Y);
                }
                Vector4 color = Vector4.One;
                if (hasColor)
                {
                    var c = am.VertexColorChannels[0][vi];
                    if (float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z))
                        color = new Vector4(Clamp01(c.X), Clamp01(c.Y), Clamp01(c.Z), float.IsFinite(c.W) ? Clamp01(c.W) : 1f);
                }
                verts[vi] = new VertexData(p, n, uv, color);
            }

            var idx = new List<uint>(am.FaceCount * 3);
            var faceIndices = new List<uint>(am.FaceCount * 4);
            var faceSizes = new List<int>(am.FaceCount);
            foreach (var face in am.Faces)
            {
                var fi = face.Indices;
                if (fi.Count < 3) continue;
                bool valid = true;
                for (int k = 0; k < fi.Count; k++)
                {
                    if ((uint)fi[k] >= (uint)am.VertexCount) { valid = false; break; }
                }
                if (!valid) continue;
                faceSizes.Add(fi.Count);
                for (int k = 0; k < fi.Count; k++) faceIndices.Add((uint)fi[k]);
                for (int k = 1; k + 1 < fi.Count; k++)
                {
                    int a = fi[0], b = fi[k], c = fi[k + 1];
                    idx.Add((uint)a); idx.Add((uint)b); idx.Add((uint)c);
                }
            }
            if (idx.Count == 0) continue;

            var morphTargets = new List<MorphTargetData>();
            if (am.HasMeshAnimationAttachments)
            {
                int ti = 0;
                foreach (var att in am.MeshAnimationAttachments)
                {
                    ti++;
                    if (att.VertexCount != am.VertexCount || !att.HasVertices) continue;
                    bool attNormals = att.HasNormals && att.Normals.Count >= att.VertexCount;
                    var targetVerts = new VertexData[am.VertexCount];
                    for (int vi = 0; vi < am.VertexCount; vi++)
                    {
                        var p = ToNumerics(att.Vertices[vi]);
                        if (!IsFinite(p)) p = verts[vi].Position;
                        var n = attNormals ? ToNumerics(att.Normals[vi]) : verts[vi].Normal;
                        if (!IsFinite(n) || n.LengthSquared() < 1e-12f) n = verts[vi].Normal;
                        else n = Vector3.Normalize(n);
                        targetVerts[vi] = new VertexData(p, n, verts[vi].TexCoord, verts[vi].Color);
                    }
                    morphTargets.Add(new MorphTargetData
                    {
                        Name = string.IsNullOrWhiteSpace(att.Name) ? $"Shape {ti}" : att.Name,
                        Vertices = targetVerts
                    });
                }
            }

            rawMeshes[mi] = new RawMesh
            {
                Name = string.IsNullOrWhiteSpace(am.Name) ? $"Mesh {mi}" : am.Name,
                MaterialIndex = Math.Clamp(am.MaterialIndex, 0, scene.Materials.Count - 1),
                Vertices = verts,
                Indices = idx.ToArray(),
                FaceIndices = faceIndices.ToArray(),
                FaceSizes = faceSizes.ToArray(),
                MorphTargets = morphTargets,
                SourceMeshIndex = mi
            };
        }

        // Create drawable mesh instances in node order. Unreferenced meshes are attached to the root so nothing is lost.
        var created = new bool[ai.MeshCount];
        for (int nodeIdx = 0; nodeIdx < nodes.Count; nodeIdx++)
        {
            foreach (int mi in nodeMeshIndices[nodeIdx])
            {
                if (mi < 0 || mi >= rawMeshes.Length) continue;
                var raw = rawMeshes[mi];
                if (raw == null) continue;
                created[mi] = true;
                var meshData = new MeshData
                {
                    Name = raw.Name,
                    MaterialIndex = raw.MaterialIndex,
                    NodeIndex = nodeIdx,
                    Vertices = raw.Vertices,
                    Indices = raw.Indices,
                    FaceIndices = raw.FaceIndices,
                    FaceSizes = raw.FaceSizes,
                    WorldVertices = new VertexData[raw.Vertices.Length]
                };
                meshData.MorphTargets.AddRange(raw.MorphTargets);
                meshData.MorphWeights = new float[meshData.MorphTargets.Count];
                scene.Meshes.Add(meshData);
            }
        }
        for (int mi = 0; mi < rawMeshes.Length; mi++)
        {
            var raw = rawMeshes[mi];
            if (raw == null || created[mi]) continue;
            var meshData = new MeshData
            {
                Name = raw.Name,
                MaterialIndex = raw.MaterialIndex,
                NodeIndex = 0,
                Vertices = raw.Vertices,
                Indices = raw.Indices,
                FaceIndices = raw.FaceIndices,
                FaceSizes = raw.FaceSizes,
                WorldVertices = new VertexData[raw.Vertices.Length]
            };
            meshData.MorphTargets.AddRange(raw.MorphTargets);
            meshData.MorphWeights = new float[meshData.MorphTargets.Count];
            scene.Meshes.Add(meshData);
        }

        // Link the mesh entries of the UI hierarchy with drawable scene.Meshes indices so the
        // hierarchy panel can hide and show individual objects.
        var meshQueues = new Dictionary<int, Queue<int>>();
        for (int mi = 0; mi < scene.Meshes.Count; mi++)
        {
            int owner = scene.Meshes[mi].NodeIndex;
            if (!meshQueues.TryGetValue(owner, out var queue)) meshQueues[owner] = queue = new Queue<int>();
            queue.Enqueue(mi);
        }
        void AssignUiMeshIndices(SceneTreeNode uiNode)
        {
            int owner = uiNode.NodeIndex >= 0 ? uiNode.NodeIndex : 0;
            foreach (var child in uiNode.Children)
            {
                if (child.Kind == "mesh")
                {
                    if (child.MeshIndex < 0 && meshQueues.TryGetValue(owner, out var queue) && queue.Count > 0)
                        child.MeshIndex = queue.Dequeue();
                }
                else
                {
                    AssignUiMeshIndices(child);
                }
            }
        }
        foreach (var treeRoot in scene.Tree) AssignUiMeshIndices(treeRoot);

        // Skinning data. Build once per mesh instance (raw mesh bone names are mapped to node indices).
        foreach (var mesh in scene.Meshes)
        {
            int srcMeshIdx = -1;
            // Locate the Assimp mesh by matching the raw data arrays (all instances of a mesh share the same vertices array).
            for (int mi = 0; mi < rawMeshes.Length; mi++)
            {
                if (rawMeshes[mi] != null && ReferenceEquals(rawMeshes[mi]!.Vertices, mesh.Vertices))
                {
                    srcMeshIdx = mi;
                    break;
                }
            }
            if (srcMeshIdx < 0) continue;
            var am = ai.Meshes[srcMeshIdx];
            if (!am.HasBones || am.BoneCount == 0) continue;

            var boneNodes = new List<int>();
            var boneOffsets = new List<Matrix4x4>();
            var boneSlotByName = new Dictionary<string, int>(StringComparer.Ordinal);
            var vSlots = new int[am.VertexCount * 4];
            var vWeights = new float[am.VertexCount * 4];
            Array.Fill(vSlots, -1);

            foreach (var bone in am.Bones)
            {
                if (string.IsNullOrEmpty(bone.Name) || !nameToNode.TryGetValue(bone.Name, out int boneNode))
                    continue;
                string key = bone.Name;
                if (!boneSlotByName.TryGetValue(key, out int slot))
                {
                    slot = boneNodes.Count;
                    boneSlotByName[key] = slot;
                    boneNodes.Add(boneNode);
                    boneOffsets.Add(ToNumerics(bone.OffsetMatrix));
                }

                foreach (var vw in bone.VertexWeights)
                {
                    int vi = vw.VertexID;
                    float w = vw.Weight;
                    if (vi < 0 || vi >= am.VertexCount || w <= 0f || !float.IsFinite(w)) continue;
                    int b4 = vi * 4;
                    // Limit to 4 influences by keeping the strongest ones.
                    int lightest = -1;
                    float lightestW = float.MaxValue;
                    for (int k = 0; k < 4; k++)
                    {
                        if (vSlots[b4 + k] < 0) { lightest = k; lightestW = -1; break; }
                        if (vWeights[b4 + k] < lightestW) { lightestW = vWeights[b4 + k]; lightest = k; }
                    }
                    if (lightest >= 0 && (lightestW < 0 || w > lightestW))
                    {
                        vSlots[b4 + lightest] = slot;
                        vWeights[b4 + lightest] = w;
                    }
                }
            }

            if (boneNodes.Count == 0) continue;

            bool any = false;
            for (int vi = 0; vi < am.VertexCount; vi++)
            {
                float sum = 0;
                int b4 = vi * 4;
                for (int k = 0; k < 4; k++) if (vSlots[b4 + k] >= 0) sum += vWeights[b4 + k];
                if (sum > 0.00001f)
                {
                    any = true;
                    for (int k = 0; k < 4; k++)
                    {
                        if (vSlots[b4 + k] < 0) { vWeights[b4 + k] = 0; continue; }
                        vWeights[b4 + k] /= sum;
                    }
                }
                else
                {
                    for (int k = 0; k < 4; k++) { vSlots[b4 + k] = -1; vWeights[b4 + k] = 0; }
                }
            }

            if (!any) continue;
            mesh.IsSkinned = true;
            mesh.Animated = true;
            mesh.Skin = new SkinData
            {
                BoneNodes = boneNodes.ToArray(),
                BoneOffsets = boneOffsets.ToArray(),
                VertexBoneSlots = vSlots,
                VertexBoneWeights = vWeights
            };
        }

        // ---------- Animations ----------
        foreach (var aiAnim in ai.Animations)
        {
            ct.ThrowIfCancellationRequested();
            double tps = aiAnim.TicksPerSecond > 0 ? aiAnim.TicksPerSecond : 25.0;
            var ad = new AnimationData
            {
                Name = string.IsNullOrWhiteSpace(aiAnim.Name) ? $"Animation {scene.Animations.Count + 1}" : aiAnim.Name,
                TicksPerSecond = tps
            };

            double maxKeyTime = 0;
            foreach (var aiCh in aiAnim.NodeAnimationChannels)
            {
                if (string.IsNullOrEmpty(aiCh.NodeName)) continue;
                if (!nameToNode.TryGetValue(aiCh.NodeName, out int nodeIndex)) continue;

                var ch = new AnimationChannelData { NodeIndex = nodeIndex };
                if (aiCh.HasPositionKeys && aiCh.PositionKeys.Count > 0)
                {
                    ch.PositionKeys = aiCh.PositionKeys.Select(k =>
                    {
                        if (k.Time > maxKeyTime) maxKeyTime = k.Time;
                        return new VectorKeyData { Time = k.Time, Value = ToNumerics(k.Value) };
                    }).ToArray();
                }
                if (aiCh.HasRotationKeys && aiCh.RotationKeys.Count > 0)
                {
                    ch.RotationKeys = aiCh.RotationKeys.Select(k =>
                    {
                        if (k.Time > maxKeyTime) maxKeyTime = k.Time;
                        return new QuaternionKeyData
                        {
                            Time = k.Time,
                            Value = new Quaternion(k.Value.X, k.Value.Y, k.Value.Z, k.Value.W)
                        };
                    }).ToArray();
                }
                if (aiCh.HasScalingKeys && aiCh.ScalingKeys.Count > 0)
                {
                    ch.ScalingKeys = aiCh.ScalingKeys.Select(k =>
                    {
                        if (k.Time > maxKeyTime) maxKeyTime = k.Time;
                        return new VectorKeyData { Time = k.Time, Value = ToNumerics(k.Value) };
                    }).ToArray();
                }

                if (ch.PositionKeys.Length == 0 && ch.RotationKeys.Length == 0 && ch.ScalingKeys.Length == 0) continue;
                ad.Channels.Add(ch);
                ownAnimated[nodeIndex] = true;
            }

            double durationTicks = Math.Max(aiAnim.DurationInTicks, maxKeyTime);
            ad.Duration = durationTicks / tps;
            if (ad.Channels.Count > 0 && ad.Duration > 0.00001)
                scene.Animations.Add(ad);
        }

        // Mark meshes that are affected by animations (own node or any ancestor).
        var affected = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            int parent = nodes[i].Parent;
            affected[i] = ownAnimated[i] || (parent >= 0 && affected[parent]);
        }
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.NodeIndex >= 0 && mesh.NodeIndex < affected.Length && affected[mesh.NodeIndex])
                mesh.Animated = true;
            if (mesh.IsSkinned) mesh.Animated = true;
        }

        // Bake base pose and bounds.
        _ = new SceneAnimator(scene);
        scene.RecalculateBounds();
        scene.ImportSeconds = sw.Elapsed.TotalSeconds;

        if (scene.Meshes.Count == 0)
            throw new ModelLoadException($"'{scene.FileName}' contains no renderable triangles.");

        return scene;
    }

    private static NodeData MakeNode(string name, int parent, Matrix4x4 local)
    {
        var node = new NodeData { Name = name, Parent = parent, BaseLocal = local };
        if (Matrix4x4.Decompose(local, out var s, out var r, out var t))
        {
            node.BaseScale = s;
            node.BaseRotation = r;
            node.BasePosition = t;
        }
        else
        {
            node.BaseScale = Vector3.One;
            node.BaseRotation = Quaternion.Identity;
            node.BasePosition = local.Translation;
        }
        return node;
    }

    private static string? ResolveExternalPath(string baseDir, string rawPath)
    {
        string normalized = rawPath.Replace('\\', '/').Trim();
        if (normalized.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            normalized = normalized[7..];
        try { normalized = Uri.UnescapeDataString(normalized); } catch { /* keep raw */ }

        var candidates = new List<string>();
        try
        {
            if (Path.IsPathRooted(normalized)) candidates.Add(normalized);
            candidates.Add(Path.Combine(baseDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
            string fileName = Path.GetFileName(normalized);
            if (!string.IsNullOrEmpty(fileName))
            {
                candidates.Add(Path.Combine(baseDir, fileName));
                foreach (var sub in new[] { "textures", "Textures", "tex", "maps", "materials" })
                {
                    candidates.Add(Path.Combine(baseDir, sub, fileName));
                    candidates.Add(Path.Combine(baseDir, sub, normalized.Replace('/', Path.DirectorySeparatorChar)));
                }
            }
        }
        catch
        {
            return null;
        }

        foreach (var c in candidates)
        {
            try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { /* ignore invalid path */ }
        }

        // Limited recursive search for texture folders referenced with unusual relative paths.
        try
        {
            string fileName = Path.GetFileName(normalized);
            if (!string.IsNullOrEmpty(fileName) && Directory.Exists(baseDir))
            {
                foreach (var file in Directory.EnumerateFiles(baseDir, "*", new EnumerationOptions
                         {
                             RecurseSubdirectories = true,
                             IgnoreInaccessible = true,
                             MaxRecursionDepth = 3,
                             MatchCasing = MatchCasing.CaseInsensitive
                         }))
                {
                    if (string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(file);
                }
            }
        }
        catch { /* ignore enumeration errors */ }

        return null;
    }

    private static Vector3 ToNumerics(Vector3 v) => v;

    // Assimp stores transformation matrices in column-vector form (translation in the fourth column),
    // while System.Numerics uses row vectors (translation in the fourth row). Transpose on conversion.
    private static Matrix4x4 ToNumerics(Matrix4x4 m) => Matrix4x4.Transpose(m);

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 1f;
}
