using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Chowme.Core;

/// <summary>
/// Writes a model scene as a glTF 2.0 binary (.glb) file: nodes, meshes, materials, embedded textures,
/// skinning, animations and morph targets. With <c>vrm</c> it adds the VRMC_vrm 1.0 extension
/// (avatar metadata and humanoid bone mapping).
/// </summary>
public static class GlbExporter
{
    public static void Export(ModelScene scene, string path, IReadOnlyList<AnimationData>? animations = null, bool vrm = false,
        IReadOnlyDictionary<HumanBoneId, int>? humanoid = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("No output path was given.", nameof(path));
        if (scene.Nodes.Count == 0) throw new InvalidOperationException("The model has no nodes to export.");

        path = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var exportAnims = (animations ?? scene.Animations).Where(a => a.Playable).ToList();
        byte[] bytes = new Builder(scene, exportAnims, vrm, humanoid).Build(ct);
        File.WriteAllBytes(path, bytes);
    }

    private sealed class Builder
    {
        private const uint GlbMagic = 0x46546C67;   // "glTF"
        private const uint ChunkJson = 0x4E4F534A;  // "JSON"
        private const uint ChunkBin = 0x004E4942;   // "BIN\0"

        private const int ArrayBuffer = 34962;
        private const int ElementArrayBuffer = 34963;
        private const int FloatType = 5126;
        private const int UShortType = 5123;
        private const int UIntType = 5125;

        private readonly ModelScene _scene;
        private readonly List<AnimationData> _animations;
        private readonly bool _vrm;
        private readonly IReadOnlyDictionary<HumanBoneId, int>? _humanoid;

        private readonly MemoryStream _bin = new();
        private readonly JsonArray _bufferViews = new();
        private readonly JsonArray _accessors = new();
        private readonly List<JsonObject> _nodeObjects = new();
        private readonly List<List<int>> _children = new();
        private readonly List<int> _roots = new();
        private readonly JsonArray _meshes = new();
        private readonly JsonArray _skins = new();
        private readonly JsonArray _materials = new();
        private readonly JsonArray _textures = new();
        private readonly JsonArray _images = new();
        private readonly JsonArray _samplers = new();
        private readonly JsonArray _animationsJson = new();
        private readonly Dictionary<TextureData, int> _textureIndex = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<int> _meshAttachedNodes = new();
        private readonly Dictionary<int, int> _meshGltfNode = new();
        private readonly Dictionary<int, List<int>> _meshMorphTargets = new();

        public Builder(ModelScene scene, List<AnimationData> animations, bool vrm, IReadOnlyDictionary<HumanBoneId, int>? humanoid)
        {
            _scene = scene;
            _animations = animations;
            _vrm = vrm;
            _humanoid = humanoid;
        }

        public byte[] Build(CancellationToken ct)
        {
            BuildNodes();
            BuildMeshesAndSkins(ct);
            BuildMaterials();
            BuildAnimations(ct);

            for (int i = 0; i < _nodeObjects.Count && i < _children.Count; i++)
            {
                if (_children[i].Count == 0) continue;
                var arr = new JsonArray();
                foreach (int c in _children[i]) arr.Add(JsonValue.Create(c));
                _nodeObjects[i]["children"] = arr;
            }

            var nodesArr = new JsonArray();
            foreach (var n in _nodeObjects) nodesArr.Add(n);
            var rootsArr = new JsonArray();
            foreach (int r in _roots) rootsArr.Add(JsonValue.Create(r));

            string sceneName = string.IsNullOrWhiteSpace(_scene.FileName) ? "Scene" : Path.GetFileNameWithoutExtension(_scene.FileName);
            var root = new JsonObject
            {
                ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Chowme 3D" },
                ["scene"] = 0,
                ["scenes"] = new JsonArray(new JsonObject { ["name"] = sceneName, ["nodes"] = rootsArr }),
                ["nodes"] = nodesArr
            };

            byte[] bin = _bin.ToArray();
            if (bin.Length > 0)
            {
                root["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length });
                root["bufferViews"] = _bufferViews;
                root["accessors"] = _accessors;
            }
            if (_meshes.Count > 0) root["meshes"] = _meshes;
            if (_skins.Count > 0) root["skins"] = _skins;
            if (_materials.Count > 0) root["materials"] = _materials;
            if (_textures.Count > 0) root["textures"] = _textures;
            if (_images.Count > 0) root["images"] = _images;
            if (_samplers.Count > 0) root["samplers"] = _samplers;
            if (_animationsJson.Count > 0) root["animations"] = _animationsJson;

            if (_vrm) WriteVrmExtension(root);

            byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
            return ToGlb(json, bin);
        }

        // ------------------------------------------------------------------ Nodes

        private void BuildNodes()
        {
            var scene = _scene;
            for (int i = 0; i < scene.Nodes.Count; i++)
            {
                var node = scene.Nodes[i];
                var obj = new JsonObject
                {
                    ["name"] = string.IsNullOrWhiteSpace(node.Name) ? $"Node_{i}" : node.Name
                };

                Matrix4x4 local = node.BaseLocal;
                if (!Matrix4x4.Decompose(local, out var scale, out var rot, out var pos) || !Finite(pos) || !Finite(rot) || !Finite(scale))
                {
                    scale = Vector3.One;
                    rot = Quaternion.Identity;
                    pos = Finite(local.Translation) ? local.Translation : Vector3.Zero;
                }
                float len = rot.LengthSquared();
                rot = len > 1e-12f && float.IsFinite(len) ? Quaternion.Normalize(rot) : Quaternion.Identity;

                if (!Near(pos, Vector3.Zero)) obj["translation"] = Floats(pos.X, pos.Y, pos.Z);
                if (!Near(rot, Quaternion.Identity)) obj["rotation"] = Floats(rot.X, rot.Y, rot.Z, rot.W);
                if (!Near(scale, Vector3.One)) obj["scale"] = Floats(scale.X, scale.Y, scale.Z);

                _nodeObjects.Add(obj);
                _children.Add(new List<int>());
            }
            // Second pass: the export wrapper root can be appended after its children.
            for (int i = 0; i < scene.Nodes.Count; i++)
            {
                int parent = scene.Nodes[i].Parent;
                if (parent >= 0 && parent < scene.Nodes.Count && parent != i)
                    _children[parent].Add(i);
                else
                    _roots.Add(i);
            }
        }

        private string NodeName(int index) =>
            index >= 0 && index < _nodeObjects.Count ? _nodeObjects[index]["name"]?.GetValue<string>() ?? "Node" : "Node";

        // ------------------------------------------------------------------ Meshes, skins, morph targets

        private void BuildMeshesAndSkins(CancellationToken ct)
        {
            var scene = _scene;
            for (int mi = 0; mi < scene.Meshes.Count; mi++)
            {
                ct.ThrowIfCancellationRequested();
                var mesh = scene.Meshes[mi];
                int vcount = mesh.Vertices.Length;
                if (vcount == 0 || mesh.Indices.Length == 0) continue;

                // Keep only complete triangles with valid vertex indices.
                var tris = new List<uint>(mesh.Indices.Length);
                for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                {
                    uint a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
                    if (a >= (uint)vcount || b >= (uint)vcount || c >= (uint)vcount) continue;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                }
                if (tris.Count == 0) continue;

                int skinIndex = -1;
                int[]? slotToJoint = null;
                if (mesh.IsSkinned && mesh.Skin != null && mesh.Skin.BoneNodes.Length > 0)
                    skinIndex = BuildSkin(mesh, out slotToJoint);

                var pos = new float[vcount * 3];
                var nrm = new float[vcount * 3];
                var uv = new float[vcount * 2];
                for (int i = 0; i < vcount; i++)
                {
                    var v = mesh.Vertices[i];
                    Vector3 p = Finite(v.Position) ? v.Position : Vector3.Zero;
                    Vector3 n = Finite(v.Normal) ? v.Normal : Vector3.Zero;
                    Vector2 t = v.TexCoord;
                    if (!float.IsFinite(t.X) || !float.IsFinite(t.Y)) t = Vector2.Zero;
                    pos[i * 3] = p.X; pos[i * 3 + 1] = p.Y; pos[i * 3 + 2] = p.Z;
                    nrm[i * 3] = n.X; nrm[i * 3 + 1] = n.Y; nrm[i * 3 + 2] = n.Z;
                    uv[i * 2] = t.X; uv[i * 2 + 1] = t.Y;
                }

                var attributes = new JsonObject
                {
                    ["POSITION"] = AddFloatAccessor(pos, "VEC3", 3, bounds: true, ArrayBuffer),
                    ["NORMAL"] = AddFloatAccessor(nrm, "VEC3", 3, bounds: false, ArrayBuffer),
                    ["TEXCOORD_0"] = AddFloatAccessor(uv, "VEC2", 2, bounds: false, ArrayBuffer)
                };

                if (skinIndex >= 0 && slotToJoint != null && mesh.Skin != null)
                {
                    var skin = mesh.Skin;
                    var joints = new ushort[vcount * 4];
                    var weights = new float[vcount * 4];
                    for (int vi = 0; vi < vcount; vi++)
                    {
                        int b4 = vi * 4;
                        float sum = 0f;
                        for (int k = 0; k < 4; k++)
                        {
                            int slot = b4 + k < skin.VertexBoneSlots.Length ? skin.VertexBoneSlots[b4 + k] : -1;
                            float w = b4 + k < skin.VertexBoneWeights.Length ? skin.VertexBoneWeights[b4 + k] : 0f;
                            int joint = slot >= 0 && slot < slotToJoint.Length ? slotToJoint[slot] : -1;
                            if (joint < 0 || !float.IsFinite(w) || w <= 0f)
                            {
                                joints[b4 + k] = 0;
                                weights[b4 + k] = 0f;
                                continue;
                            }
                            joints[b4 + k] = (ushort)joint;
                            weights[b4 + k] = w;
                            sum += w;
                        }
                        if (sum > 1e-6f)
                        {
                            for (int k = 0; k < 4; k++) weights[b4 + k] /= sum;
                        }
                        else
                        {
                            joints[b4] = 0;
                            weights[b4] = 1f;
                            for (int k = 1; k < 4; k++) { joints[b4 + k] = 0; weights[b4 + k] = 0f; }
                        }
                    }
                    attributes["JOINTS_0"] = AddJointsAccessor(joints);
                    attributes["WEIGHTS_0"] = AddFloatAccessor(weights, "VEC4", 4, bounds: false, ArrayBuffer);
                }

                var targets = new JsonArray();
                var targetNames = new JsonArray();
                var targetWeights = new JsonArray();
                var morphTargetOrder = new List<int>();
                for (int t = 0; t < mesh.MorphTargets.Count; t++)
                {
                    var mt = mesh.MorphTargets[t];
                    if (mt.Vertices.Length == 0 || !mesh.MorphTargetModifiesMesh(t)) continue;
                    morphTargetOrder.Add(t);
                    int count = Math.Min(vcount, mt.Vertices.Length);
                    var dpos = new float[vcount * 3];
                    var dnrm = new float[vcount * 3];
                    for (int i = 0; i < vcount; i++)
                    {
                        var baseV = mesh.Vertices[i];
                        Vector3 p = baseV.Position;
                        Vector3 n = baseV.Normal;
                        if (i < count && Finite(mt.Vertices[i].Position)) p = mt.Vertices[i].Position;
                        if (i < count && Finite(mt.Vertices[i].Normal)) n = mt.Vertices[i].Normal;
                        Vector3 dp = p - baseV.Position;
                        Vector3 dn = n - baseV.Normal;
                        dpos[i * 3] = dp.X; dpos[i * 3 + 1] = dp.Y; dpos[i * 3 + 2] = dp.Z;
                        dnrm[i * 3] = dn.X; dnrm[i * 3 + 1] = dn.Y; dnrm[i * 3 + 2] = dn.Z;
                    }
                    targets.Add(new JsonObject
                    {
                        ["POSITION"] = AddFloatAccessor(dpos, "VEC3", 3, bounds: true),
                        ["NORMAL"] = AddFloatAccessor(dnrm, "VEC3", 3, bounds: false)
                    });
                    targetNames.Add(JsonValue.Create(string.IsNullOrWhiteSpace(mt.Name) ? $"Shape {t + 1}" : mt.Name));
                    float w = t < mesh.MorphWeights.Length && float.IsFinite(mesh.MorphWeights[t]) ? mesh.MorphWeights[t] : 0f;
                    targetWeights.Add(JsonValue.Create(w));
                }

                var primitive = new JsonObject
                {
                    ["attributes"] = attributes,
                    ["indices"] = AddIndexAccessor(tris.ToArray()),
                    ["mode"] = 4
                };
                int materialIndex = scene.Materials.Count > 0 ? Math.Clamp(mesh.MaterialIndex, 0, scene.Materials.Count - 1) : -1;
                if (materialIndex >= 0) primitive["material"] = materialIndex;
                if (targets.Count > 0) primitive["targets"] = targets;

                string meshName = string.IsNullOrWhiteSpace(mesh.Name) ? $"Mesh_{mi}" : mesh.Name;
                int gltfMeshIndex = _meshes.Count;
                var meshObj = new JsonObject
                {
                    ["name"] = meshName,
                    ["primitives"] = new JsonArray(primitive)
                };
                if (skinIndex >= 0) meshObj["skin"] = skinIndex;
                if (targets.Count > 0)
                {
                    meshObj["weights"] = targetWeights;
                    meshObj["extras"] = new JsonObject { ["targetNames"] = targetNames };
                }
                _meshes.Add(meshObj);

                // Attach to the owner node, or to a child node when the owner already has a mesh.
                int owner = mesh.NodeIndex >= 0 && mesh.NodeIndex < scene.Nodes.Count ? mesh.NodeIndex : 0;
                if (_meshAttachedNodes.Add(owner))
                {
                    _nodeObjects[owner]["mesh"] = gltfMeshIndex;
                    if (skinIndex >= 0) _nodeObjects[owner]["skin"] = skinIndex;
                    _meshGltfNode[mi] = owner;
                }
                else
                {
                    var extra = new JsonObject
                    {
                        ["name"] = NodeName(owner) + "_" + meshName,
                        ["mesh"] = gltfMeshIndex
                    };
                    if (skinIndex >= 0) extra["skin"] = skinIndex;
                    int extraIndex = _nodeObjects.Count;
                    _nodeObjects.Add(extra);
                    _children.Add(new List<int>());
                    _children[owner].Add(extraIndex);
                    _meshGltfNode[mi] = extraIndex;
                }
                if (morphTargetOrder.Count > 0) _meshMorphTargets[mi] = morphTargetOrder;
            }
        }

        private int BuildSkin(MeshData mesh, out int[] slotToJoint)
        {
            var scene = _scene;
            var skin = mesh.Skin!;
            int n = skin.BoneNodes.Length;
            slotToJoint = new int[n];
            var joints = new JsonArray();
            var inverseBind = new List<float>(n * 16);
            int jointCount = 0;
            for (int slot = 0; slot < n; slot++)
            {
                int boneNode = skin.BoneNodes[slot];
                if (boneNode < 0 || boneNode >= scene.Nodes.Count)
                {
                    slotToJoint[slot] = -1;
                    continue;
                }
                slotToJoint[slot] = jointCount++;
                joints.Add(JsonValue.Create(boneNode));
                Matrix4x4 ibm = slot < skin.BoneOffsets.Length ? skin.BoneOffsets[slot] : Matrix4x4.Identity;
                AppendMatrixRowMajor(ibm, inverseBind);
            }
            if (jointCount == 0) return -1;

            int bv = AddBufferView(FloatBytes(inverseBind.ToArray()));
            int acc = AddRawAccessor(bv, FloatType, jointCount, "MAT4");
            _skins.Add(new JsonObject
            {
                ["name"] = (string.IsNullOrWhiteSpace(mesh.Name) ? "Mesh" : mesh.Name) + "_skin",
                ["joints"] = joints,
                ["inverseBindMatrices"] = acc
            });
            return _skins.Count - 1;
        }

        // <summary>Writes a row-vector System.Numerics matrix in the column-major order glTF expects.</summary>
        private static void AppendMatrixRowMajor(Matrix4x4 m, List<float> list)
        {
            list.Add(m.M11); list.Add(m.M12); list.Add(m.M13); list.Add(m.M14);
            list.Add(m.M21); list.Add(m.M22); list.Add(m.M23); list.Add(m.M24);
            list.Add(m.M31); list.Add(m.M32); list.Add(m.M33); list.Add(m.M34);
            list.Add(m.M41); list.Add(m.M42); list.Add(m.M43); list.Add(m.M44);
        }

        // ------------------------------------------------------------------ Materials and textures

        private void BuildMaterials()
        {
            foreach (var md in _scene.Materials)
            {
                var pbr = new JsonObject
                {
                    ["baseColorFactor"] = Floats(Clamp01(md.BaseColor.X), Clamp01(md.BaseColor.Y), Clamp01(md.BaseColor.Z), Clamp01(md.BaseColor.W)),
                    ["metallicFactor"] = Clamp01(md.Metallic),
                    ["roughnessFactor"] = Clamp01(md.Roughness)
                };
                int baseTex = md.BaseColorTexture != null ? TextureIndex(md.BaseColorTexture) : -1;
                if (baseTex >= 0) pbr["baseColorTexture"] = new JsonObject { ["index"] = baseTex };
                int mrTex = md.MetalRoughTexture != null ? TextureIndex(md.MetalRoughTexture) : -1;
                if (mrTex >= 0) pbr["metallicRoughnessTexture"] = new JsonObject { ["index"] = mrTex };

                var mat = new JsonObject
                {
                    ["name"] = string.IsNullOrWhiteSpace(md.Name) ? "Material" : md.Name,
                    ["pbrMetallicRoughness"] = pbr
                };
                int normalTex = md.NormalTexture != null ? TextureIndex(md.NormalTexture) : -1;
                if (normalTex >= 0)
                    mat["normalTexture"] = new JsonObject { ["index"] = normalTex, ["scale"] = float.IsFinite(md.NormalScale) ? md.NormalScale : 1f };
                int emissiveTex = md.EmissiveTexture != null ? TextureIndex(md.EmissiveTexture) : -1;
                if (emissiveTex >= 0) mat["emissiveTexture"] = new JsonObject { ["index"] = emissiveTex };
                int occTex = md.OcclusionTexture != null ? TextureIndex(md.OcclusionTexture) : -1;
                if (occTex >= 0)
                    mat["occlusionTexture"] = new JsonObject { ["index"] = occTex, ["strength"] = Clamp01(md.OcclusionStrength) };

                float er = Clamp01(md.Emissive.X), eg = Clamp01(md.Emissive.Y), eb = Clamp01(md.Emissive.Z);
                if (er > 0f || eg > 0f || eb > 0f) mat["emissiveFactor"] = Floats(er, eg, eb);

                if (md.AlphaMode == AlphaMode.Mask)
                {
                    mat["alphaMode"] = "MASK";
                    mat["alphaCutoff"] = float.IsFinite(md.AlphaCutoff) ? Math.Clamp(md.AlphaCutoff, 0f, 1f) : 0.5f;
                }
                else if (md.AlphaMode == AlphaMode.Blend)
                {
                    mat["alphaMode"] = "BLEND";
                }
                mat["doubleSided"] = md.DoubleSided;
                _materials.Add(mat);
            }
        }

        private int TextureIndex(TextureData td)
        {
            if (_textureIndex.TryGetValue(td, out int existing)) return existing;
            if (td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) return -1;
            int index = _textures.Count;
            try
            {
                var rgba = new Rgba32[td.Width * td.Height];
                for (int i = 0; i < rgba.Length; i++)
                {
                    int o = i * 4;
                    rgba[i] = new Rgba32(td.Rgba[o], td.Rgba[o + 1], td.Rgba[o + 2], td.Rgba[o + 3]);
                }
                using var img = Image.LoadPixelData<Rgba32>(rgba, td.Width, td.Height);
                using var ms = new MemoryStream();
                img.SaveAsPng(ms);
                int bv = AddBufferView(ms.ToArray());
                _images.Add(new JsonObject
                {
                    ["name"] = string.IsNullOrWhiteSpace(td.Name) ? $"Texture_{_images.Count}" : td.Name,
                    ["mimeType"] = "image/png",
                    ["bufferView"] = bv
                });
                if (_samplers.Count == 0)
                {
                    _samplers.Add(new JsonObject
                    {
                        ["magFilter"] = 9729,
                        ["minFilter"] = 9987,
                        ["wrapS"] = 10497,
                        ["wrapT"] = 10497
                    });
                }
                _textures.Add(new JsonObject
                {
                    ["source"] = _images.Count - 1,
                    ["sampler"] = 0
                });
                _textureIndex[td] = index;
                return index;
            }
            catch
            {
                return -1; // texture export is best effort
            }
        }

        // ------------------------------------------------------------------ Animations

        private void BuildAnimations(CancellationToken ct)
        {
            foreach (var anim in _animations)
            {
                ct.ThrowIfCancellationRequested();
                var channels = new JsonArray();
                var samplers = new JsonArray();
                double tps = anim.TicksPerSecond > 1e-9 ? anim.TicksPerSecond : 1.0;
                int sceneNodeCount = _scene.Nodes.Count;

                foreach (var ch in anim.Channels)
                {
                    if (ch.NodeIndex < 0 || ch.NodeIndex >= sceneNodeCount) continue;

                    if (ch.RotationKeys.Length > 0)
                    {
                        int count = ch.RotationKeys.Length;
                        var times = new float[count];
                        var vals = new float[count * 4];
                        bool allStep = ch.RotationKeys.All(k => k.Interpolation == KeyInterpolation.Step);
                        for (int i = 0; i < count; i++)
                        {
                            var key = ch.RotationKeys[i];
                            times[i] = (float)(key.Time / tps);
                            Quaternion q = key.Value;
                            float len = q.LengthSquared();
                            if (!float.IsFinite(len) || len < 1e-12f) q = Quaternion.Identity;
                            else q = Quaternion.Normalize(q);
                            vals[i * 4] = q.X; vals[i * 4 + 1] = q.Y; vals[i * 4 + 2] = q.Z; vals[i * 4 + 3] = q.W;
                        }
                        AddAnimationChannel(channels, samplers, ch.NodeIndex, "rotation", times, vals, 4, "VEC4", allStep ? "STEP" : "LINEAR");
                    }

                    if (ch.PositionKeys.Length > 0)
                        AddVectorChannel(channels, samplers, ch.NodeIndex, "translation", ch.PositionKeys, tps);

                    if (ch.ScalingKeys.Length > 0)
                        AddVectorChannel(channels, samplers, ch.NodeIndex, "scale", ch.ScalingKeys, tps);
                }

                // Morph target weights: one glTF channel per mesh with path "weights".
                foreach (var group in anim.MorphChannels.Where(m => m.Keys.Length > 0).GroupBy(m => m.MeshIndex))
                {
                    if (!_meshGltfNode.TryGetValue(group.Key, out int morphNode)) continue;
                    if (!_meshMorphTargets.TryGetValue(group.Key, out var order) || order.Count == 0) continue;
                    if (group.Key < 0 || group.Key >= _scene.Meshes.Count) continue;
                    int targetCount = order.Count;
                    var byTarget = new Dictionary<int, MorphChannelData>();
                    foreach (var mc in group)
                    {
                        if (mc.TargetIndex >= 0 && mc.TargetIndex < _scene.Meshes[group.Key].MorphTargets.Count)
                            byTarget[mc.TargetIndex] = mc;
                    }
                    if (byTarget.Count == 0) continue;
                    var timeList = group.SelectMany(m => m.Keys.Select(k => (float)(k.Time / tps))).Distinct().OrderBy(t => t).ToList();
                    if (timeList.Count == 0) continue;
                    var times = timeList.ToArray();
                    var vals = new float[times.Length * targetCount];
                    for (int ti = 0; ti < targetCount; ti++)
                    {
                        int morphTarget = order[ti];
                        for (int ki = 0; ki < times.Length; ki++)
                        {
                            float w = 0f;
                            if (byTarget.TryGetValue(morphTarget, out var mc))
                            {
                                float tick = times[ki] * (float)tps;
                                w = SampleMorph(mc.Keys, tick);
                            }
                            vals[ki * targetCount + ti] = w;
                        }
                    }
                    AddAnimationChannel(channels, samplers, morphNode, "weights", times, vals, 1, "SCALAR");
                }

                if (channels.Count == 0) continue;
                _animationsJson.Add(new JsonObject
                {
                    ["name"] = string.IsNullOrWhiteSpace(anim.Name) ? "Animation" : anim.Name,
                    ["channels"] = channels,
                    ["samplers"] = samplers
                });
            }
        }

        private static float SampleMorph(MorphKeyData[] keys, float t)
        {
            if (keys.Length == 0) return 0f;
            if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
            if (t >= keys[^1].Time) return keys[^1].Value;
            for (int i = 1; i < keys.Length; i++)
            {
                if (t <= keys[i].Time)
                {
                    var a = keys[i - 1];
                    var b = keys[i];
                    double span = b.Time - a.Time;
                    float f = span > 1e-12 ? (float)((t - a.Time) / span) : 0f;
                    return a.Value + (b.Value - a.Value) * f;
                }
            }
            return keys[^1].Value;
        }

        private void AddVectorChannel(JsonArray channels, JsonArray samplers, int node, string path, VectorKeyData[] keys, double tps)
        {
            int count = keys.Length;
            if (count == 0) return;
            var times = new float[count];
            for (int i = 0; i < count; i++) times[i] = (float)(keys[i].Time / tps);
            if (AnimationCurveExport.AllStep(keys))
            {
                var stepVals = new float[count * 3];
                for (int i = 0; i < count; i++)
                {
                    stepVals[i * 3] = keys[i].Value.X;
                    stepVals[i * 3 + 1] = keys[i].Value.Y;
                    stepVals[i * 3 + 2] = keys[i].Value.Z;
                }
                AddAnimationChannel(channels, samplers, node, path, times, stepVals, 3, "VEC3", "STEP");
                return;
            }
            if (AnimationCurveExport.HasCubic(keys))
            {
                var ins = new double[3][];
                var outs = new double[3][];
                for (int axis = 0; axis < 3; axis++)
                    AnimationCurveExport.VectorTangents(keys, tps, axis, out ins[axis], out outs[axis]);
                var cubicVals = new float[count * 9];
                for (int i = 0; i < count; i++)
                {
                    int b = i * 9;
                    cubicVals[b] = (float)ins[0][i];
                    cubicVals[b + 1] = (float)ins[1][i];
                    cubicVals[b + 2] = (float)ins[2][i];
                    cubicVals[b + 3] = keys[i].Value.X;
                    cubicVals[b + 4] = keys[i].Value.Y;
                    cubicVals[b + 5] = keys[i].Value.Z;
                    cubicVals[b + 6] = (float)outs[0][i];
                    cubicVals[b + 7] = (float)outs[1][i];
                    cubicVals[b + 8] = (float)outs[2][i];
                }
                AddAnimationChannel(channels, samplers, node, path, times, cubicVals, 3, "VEC3", "CUBICSPLINE");
                return;
            }
            var vals = new float[count * 3];
            for (int i = 0; i < count; i++)
            {
                vals[i * 3] = keys[i].Value.X;
                vals[i * 3 + 1] = keys[i].Value.Y;
                vals[i * 3 + 2] = keys[i].Value.Z;
            }
            AddAnimationChannel(channels, samplers, node, path, times, vals, 3, "VEC3", "LINEAR");
        }

        private void AddAnimationChannel(JsonArray channels, JsonArray samplers, int node, string path, float[] times, float[] values, int components, string valueType, string interpolation = "LINEAR")
        {
            if (times.Length == 0) return;
            var cleanTimes = new float[times.Length];
            float prev = float.NegativeInfinity;
            for (int i = 0; i < times.Length; i++)
            {
                float t = float.IsFinite(times[i]) ? Math.Max(0f, times[i]) : 0f;
                if (i > 0 && t <= prev) t = prev + 1e-5f;
                cleanTimes[i] = t;
                prev = t;
            }
            int input = AddFloatAccessor(cleanTimes, "SCALAR", 1, bounds: true);
            int output = AddFloatAccessor(values, valueType, components, bounds: false);
            samplers.Add(new JsonObject
            {
                ["input"] = input,
                ["output"] = output,
                ["interpolation"] = interpolation
            });
            channels.Add(new JsonObject
            {
                ["sampler"] = samplers.Count - 1,
                ["target"] = new JsonObject { ["node"] = node, ["path"] = path }
            });
        }

        // ------------------------------------------------------------------ VRM extension

        private void WriteVrmExtension(JsonObject root)
        {
            var bones = new JsonObject();
            if (_humanoid != null)
            {
                foreach (var (id, node) in _humanoid)
                {
                    if (node < 0 || node >= _scene.Nodes.Count) continue;
                    if (!VrmBoneNames.TryGetValue(id, out string? vrmName)) continue;
                    bones[vrmName] = new JsonObject { ["node"] = node };
                }
            }

            var meta = _scene.Vrm;
            var authors = new JsonArray();
            if (meta != null)
            {
                foreach (string author in meta.Authors)
                    if (!string.IsNullOrWhiteSpace(author)) authors.Add(JsonValue.Create(author));
            }
            if (authors.Count == 0) authors.Add(JsonValue.Create("Chowme 3D"));
            string title = meta != null && !string.IsNullOrWhiteSpace(meta.Title) ? meta.Title : Path.GetFileNameWithoutExtension(_scene.FileName);
            if (string.IsNullOrWhiteSpace(title)) title = "Avatar";
            string version = meta != null && !string.IsNullOrWhiteSpace(meta.Version) ? meta.Version : "1.0";

            var vrmExt = new JsonObject
            {
                ["specVersion"] = "1.0",
                ["meta"] = new JsonObject
                {
                    ["name"] = title,
                    ["version"] = version,
                    ["authors"] = authors,
                    ["licenseUrl"] = "https://vrm.dev/licenses/1.0/",
                    ["avatarPermission"] = "onlyAuthor",
                    ["allowExcessivelyViolentUsage"] = false,
                    ["allowExcessivelySexualUsage"] = false,
                    ["commercialUsage"] = "personalNonProfit",
                    ["allowPoliticalOrReligiousUsage"] = false,
                    ["allowAntisocialOrHateUsage"] = false,
                    ["creditNotation"] = "required",
                    ["allowRedistribution"] = false,
                    ["modify"] = "prohibited"
                },
                ["humanoid"] = new JsonObject { ["humanBones"] = bones }
            };

            root["extensionsUsed"] = new JsonArray(JsonValue.Create("VRMC_vrm"));
            root["extensions"] = new JsonObject { ["VRMC_vrm"] = vrmExt };
        }

        private static readonly Dictionary<HumanBoneId, string> VrmBoneNames = new()
        {
            [HumanBoneId.Hips] = "hips",
            [HumanBoneId.Spine] = "spine",
            [HumanBoneId.Chest] = "chest",
            [HumanBoneId.UpperChest] = "upperChest",
            [HumanBoneId.Neck] = "neck",
            [HumanBoneId.Head] = "head",
            [HumanBoneId.LeftShoulder] = "leftShoulder",
            [HumanBoneId.LeftUpperArm] = "leftUpperArm",
            [HumanBoneId.LeftLowerArm] = "leftLowerArm",
            [HumanBoneId.LeftHand] = "leftHand",
            [HumanBoneId.RightShoulder] = "rightShoulder",
            [HumanBoneId.RightUpperArm] = "rightUpperArm",
            [HumanBoneId.RightLowerArm] = "rightLowerArm",
            [HumanBoneId.RightHand] = "rightHand",
            [HumanBoneId.LeftUpperLeg] = "leftUpperLeg",
            [HumanBoneId.LeftLowerLeg] = "leftLowerLeg",
            [HumanBoneId.LeftFoot] = "leftFoot",
            [HumanBoneId.LeftToes] = "leftToes",
            [HumanBoneId.RightUpperLeg] = "rightUpperLeg",
            [HumanBoneId.RightLowerLeg] = "rightLowerLeg",
            [HumanBoneId.RightFoot] = "rightFoot",
            [HumanBoneId.RightToes] = "rightToes",
            [HumanBoneId.LeftThumbProximal] = "leftThumbMetacarpal",
            [HumanBoneId.LeftThumbIntermediate] = "leftThumbProximal",
            [HumanBoneId.LeftThumbDistal] = "leftThumbDistal",
            [HumanBoneId.LeftIndexProximal] = "leftIndexProximal",
            [HumanBoneId.LeftIndexIntermediate] = "leftIndexIntermediate",
            [HumanBoneId.LeftIndexDistal] = "leftIndexDistal",
            [HumanBoneId.LeftMiddleProximal] = "leftMiddleProximal",
            [HumanBoneId.LeftMiddleIntermediate] = "leftMiddleIntermediate",
            [HumanBoneId.LeftMiddleDistal] = "leftMiddleDistal",
            [HumanBoneId.LeftRingProximal] = "leftRingProximal",
            [HumanBoneId.LeftRingIntermediate] = "leftRingIntermediate",
            [HumanBoneId.LeftRingDistal] = "leftRingDistal",
            [HumanBoneId.LeftLittleProximal] = "leftLittleProximal",
            [HumanBoneId.LeftLittleIntermediate] = "leftLittleIntermediate",
            [HumanBoneId.LeftLittleDistal] = "leftLittleDistal",
            [HumanBoneId.RightThumbProximal] = "rightThumbMetacarpal",
            [HumanBoneId.RightThumbIntermediate] = "rightThumbProximal",
            [HumanBoneId.RightThumbDistal] = "rightThumbDistal",
            [HumanBoneId.RightIndexProximal] = "rightIndexProximal",
            [HumanBoneId.RightIndexIntermediate] = "rightIndexIntermediate",
            [HumanBoneId.RightIndexDistal] = "rightIndexDistal",
            [HumanBoneId.RightMiddleProximal] = "rightMiddleProximal",
            [HumanBoneId.RightMiddleIntermediate] = "rightMiddleIntermediate",
            [HumanBoneId.RightMiddleDistal] = "rightMiddleDistal",
            [HumanBoneId.RightRingProximal] = "rightRingProximal",
            [HumanBoneId.RightRingIntermediate] = "rightRingIntermediate",
            [HumanBoneId.RightRingDistal] = "rightRingDistal",
            [HumanBoneId.RightLittleProximal] = "rightLittleProximal",
            [HumanBoneId.RightLittleIntermediate] = "rightLittleIntermediate",
            [HumanBoneId.RightLittleDistal] = "rightLittleDistal"
        };

        // ------------------------------------------------------------------ Buffers and accessors

        private void Align4()
        {
            while (_bin.Position % 4 != 0) _bin.WriteByte(0);
        }

        private int AddBufferView(byte[] data, int target = 0)
        {
            Align4();
            int offset = (int)_bin.Position;
            _bin.Write(data, 0, data.Length);
            int pad = (4 - (data.Length % 4)) % 4;
            for (int i = 0; i < pad; i++) _bin.WriteByte(0);
            var view = new JsonObject
            {
                ["buffer"] = 0,
                ["byteOffset"] = offset,
                ["byteLength"] = data.Length
            };
            if (target != 0) view["target"] = target;
            _bufferViews.Add(view);
            return _bufferViews.Count - 1;
        }

        private static byte[] FloatBytes(float[] values)
        {
            var clean = new float[values.Length];
            for (int i = 0; i < values.Length; i++) clean[i] = float.IsFinite(values[i]) ? values[i] : 0f;
            var bytes = new byte[clean.Length * 4];
            MemoryMarshal.AsBytes(clean.AsSpan()).CopyTo(bytes);
            return bytes;
        }

        private int AddRawAccessor(int bufferView, int componentType, int count, string type)
        {
            var acc = new JsonObject
            {
                ["bufferView"] = bufferView,
                ["componentType"] = componentType,
                ["count"] = count,
                ["type"] = type
            };
            _accessors.Add(acc);
            return _accessors.Count - 1;
        }

        private int AddFloatAccessor(float[] values, string type, int components, bool bounds, int target = 0)
        {
            var clean = new float[values.Length];
            for (int i = 0; i < values.Length; i++) clean[i] = float.IsFinite(values[i]) ? values[i] : 0f;
            var bytes = new byte[clean.Length * 4];
            MemoryMarshal.AsBytes(clean.AsSpan()).CopyTo(bytes);
            int bufferView = AddBufferView(bytes, target);
            int count = components > 0 ? clean.Length / components : 0;
            var acc = new JsonObject
            {
                ["bufferView"] = bufferView,
                ["componentType"] = FloatType,
                ["count"] = count,
                ["type"] = type
            };
            if (bounds && count > 0)
            {
                var min = new float[components];
                var max = new float[components];
                Array.Fill(min, float.PositiveInfinity);
                Array.Fill(max, float.NegativeInfinity);
                for (int i = 0; i < count; i++)
                {
                    for (int c = 0; c < components; c++)
                    {
                        float v = clean[i * components + c];
                        if (v < min[c]) min[c] = v;
                        if (v > max[c]) max[c] = v;
                    }
                }
                var minArr = new JsonArray();
                var maxArr = new JsonArray();
                for (int c = 0; c < components; c++)
                {
                    minArr.Add(JsonValue.Create(min[c]));
                    maxArr.Add(JsonValue.Create(max[c]));
                }
                acc["min"] = minArr;
                acc["max"] = maxArr;
            }
            _accessors.Add(acc);
            return _accessors.Count - 1;
        }

        private int AddIndexAccessor(uint[] indices)
        {
            var bytes = new byte[indices.Length * 4];
            MemoryMarshal.AsBytes(indices.AsSpan()).CopyTo(bytes);
            int bv = AddBufferView(bytes, ElementArrayBuffer);
            return AddRawAccessor(bv, UIntType, indices.Length, "SCALAR");
        }

        private int AddJointsAccessor(ushort[] joints)
        {
            var bytes = new byte[joints.Length * 2];
            MemoryMarshal.AsBytes(joints.AsSpan()).CopyTo(bytes);
            int bv = AddBufferView(bytes, ArrayBuffer);
            return AddRawAccessor(bv, UShortType, joints.Length / 4, "VEC4");
        }

        // ------------------------------------------------------------------ Helpers

        private static JsonArray Floats(params float[] values)
        {
            var arr = new JsonArray();
            foreach (float v in values) arr.Add(JsonValue.Create(float.IsFinite(v) ? v : 0f));
            return arr;
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        private static bool Finite(Quaternion q) => float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

        private static bool Near(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b) < 1e-12f;

        private static bool Near(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > 0.9999995f;

        private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;

        private static byte[] ToGlb(byte[] json, byte[] bin)
        {
            int jsonPadded = (json.Length + 3) & ~3;
            int binPadded = (bin.Length + 3) & ~3;
            int total = 12 + 8 + jsonPadded + (bin.Length > 0 ? 8 + binPadded : 0);
            using var ms = new MemoryStream(total);
            using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            w.Write(GlbMagic);
            w.Write(2u);
            w.Write((uint)total);
            w.Write((uint)jsonPadded);
            w.Write(ChunkJson);
            w.Write(json);
            for (int i = json.Length; i < jsonPadded; i++) w.Write((byte)0x20);
            if (bin.Length > 0)
            {
                w.Write((uint)binPadded);
                w.Write(ChunkBin);
                w.Write(bin);
                for (int i = bin.Length; i < binPadded; i++) w.Write((byte)0);
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
