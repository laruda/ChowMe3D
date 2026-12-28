using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Evaluates skeletal / node animations on the CPU and bakes final world-space vertices for rendering.
/// This keeps the renderer simple and makes ray picking work on the animated pose.
/// </summary>
public sealed class SceneAnimator
{
    private readonly ModelScene _scene;
    private readonly Matrix4x4[] _globals;
    private readonly Matrix4x4[] _local;
    private readonly Matrix4x4[] _normalMatrices;
    private readonly Matrix4x4[] _skinMatrices;
    private readonly Dictionary<int, AnimationChannelData>?[] _channelMaps;
    private readonly float[]?[] _baseMorphWeights;

    public int AnimationIndex { get; private set; } = -1;
    public double Time { get; private set; }

    /// <summary>World position of a node in the pose that was applied last (after rescale).</summary>
    public bool TryGetNodeWorldPosition(int nodeIndex, out Vector3 position)
    {
        if (nodeIndex < 0 || nodeIndex >= _globals.Length)
        {
            position = default;
            return false;
        }
        position = _globals[nodeIndex].Translation;
        return float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
    }

    public SceneAnimator(ModelScene scene)
    {
        _scene = scene;
        int n = scene.Nodes.Count;
        _globals = new Matrix4x4[n];
        _local = new Matrix4x4[n];
        _normalMatrices = new Matrix4x4[n];
        int maxBones = scene.Meshes.Where(m => m.Skin != null).Select(m => m.Skin!.BoneNodes.Length).DefaultIfEmpty(0).Max();
        _skinMatrices = new Matrix4x4[maxBones];
        _channelMaps = new Dictionary<int, AnimationChannelData>?[scene.Animations.Count];
        _baseMorphWeights = new float[]?[scene.Meshes.Count];
        for (int i = 0; i < scene.Meshes.Count; i++)
            _baseMorphWeights[i] = scene.Meshes[i].MorphTargets.Count > 0 ? (float[])scene.Meshes[i].MorphWeights.Clone() : null;
        Apply(-1, 0);
    }

    private Dictionary<int, AnimationChannelData> GetChannelMap(int animationIndex)
    {
        var existing = _channelMaps[animationIndex];
        if (existing != null) return existing;
        var map = new Dictionary<int, AnimationChannelData>();
        foreach (var ch in _scene.Animations[animationIndex].Channels)
        {
            if (ch.NodeIndex >= 0 && ch.NodeIndex < _scene.Nodes.Count)
                map[ch.NodeIndex] = ch;
        }
        _channelMaps[animationIndex] = map;
        return map;
    }

    /// <summary>Evaluates the base pose (index -1) or the given animation at the given time in seconds.</summary>
    public void Apply(int animationIndex, double timeSeconds)
    {
        if (animationIndex < 0 || animationIndex >= _scene.Animations.Count || !_scene.Animations[animationIndex].Playable)
        {
            animationIndex = -1;
            timeSeconds = 0;
        }

        AnimationIndex = animationIndex;
        Time = Math.Max(0, timeSeconds);

        Dictionary<int, AnimationChannelData>? map = animationIndex >= 0 ? GetChannelMap(animationIndex) : null;
        var anim = animationIndex >= 0 ? _scene.Animations[animationIndex] : null;
        double tick = anim != null ? Time * anim.TicksPerSecond : 0;

        for (int i = 0; i < _scene.Nodes.Count; i++)
        {
            var node = _scene.Nodes[i];
            if (map != null && map.TryGetValue(i, out var ch))
            {
                Vector3 p = node.BasePosition;
                Quaternion r = node.BaseRotation;
                Vector3 s = node.BaseScale;

                if (ch.PositionKeys.Length > 0) p = AnimationSampler.SampleVector(ch.PositionKeys, tick);
                if (AnimationSampler.HasRotation(ch)) r = AnimationSampler.SampleRotation(ch, tick);
                if (ch.ScalingKeys.Length > 0) s = AnimationSampler.SampleVector(ch.ScalingKeys, tick);

                _local[i] = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
            }
            else
            {
                _local[i] = node.BaseLocal;
            }
        }

        // Parents do not have to come before their children (export wrapper roots are appended last).
        foreach (int i in AnimationRetargeter.TopologicalOrder(_scene))
        {
            int parent = _scene.Nodes[i].Parent;
            _globals[i] = parent >= 0 && parent < _scene.Nodes.Count
                ? _local[i] * _globals[parent]
                : Matrix4x4.CreateScale(_scene.RescaleFactor) * _local[i];

            if (Matrix4x4.Invert(_globals[i], out var inv))
                _normalMatrices[i] = Matrix4x4.Transpose(inv);
            else
                _normalMatrices[i] = _globals[i];
        }

        // Restore the user morph weights, then apply the animation morph curves.
        for (int mi = 0; mi < _scene.Meshes.Count; mi++)
        {
            var mesh = _scene.Meshes[mi];
            if (mesh.MorphTargets.Count == 0) continue;
            if (mesh.MorphWeights.Length != mesh.MorphTargets.Count) mesh.MorphWeights = new float[mesh.MorphTargets.Count];
            var baseWeights = _baseMorphWeights[mi];
            if (baseWeights != null && baseWeights.Length == mesh.MorphWeights.Length)
                Array.Copy(baseWeights, mesh.MorphWeights, baseWeights.Length);
        }
        var morphMeshes = new HashSet<int>();
        if (anim != null && anim.MorphChannels.Count > 0)
        {
            foreach (var mc in anim.MorphChannels)
            {
                if (mc.MeshIndex < 0 || mc.MeshIndex >= _scene.Meshes.Count || mc.Keys.Length == 0) continue;
                var mesh = _scene.Meshes[mc.MeshIndex];
                if (mc.TargetIndex < 0 || mc.TargetIndex >= mesh.MorphTargets.Count) continue;
                if (mesh.MorphWeights.Length != mesh.MorphTargets.Count) mesh.MorphWeights = new float[mesh.MorphTargets.Count];
                mesh.MorphWeights[mc.TargetIndex] = AnimationSampler.SampleMorph(mc.Keys, tick);
                morphMeshes.Add(mc.MeshIndex);
            }
        }

        for (int mi = 0; mi < _scene.Meshes.Count; mi++)
        {
            var mesh = _scene.Meshes[mi];
            // The base pose bakes every mesh once; animation evaluation only touches skinned/rigidly animated meshes.
            if (animationIndex >= 0 && !mesh.IsSkinned && !mesh.Animated && !morphMeshes.Contains(mi)) continue;
            UpdateMesh(mesh);
            mesh.Dirty = true;
        }
    }

    /// <summary>Re-bakes one mesh after its shape key weights changed.</summary>
    public void RefreshMorph(int meshIndex)
    {
        if (meshIndex < 0 || meshIndex >= _scene.Meshes.Count) return;
        var mesh = _scene.Meshes[meshIndex];
        UpdateMesh(mesh);
        mesh.Dirty = true;
    }

    private void UpdateMesh(MeshData mesh)
    {
        var src = mesh.Vertices;
        var dst = mesh.WorldVertices;
        if (dst.Length != src.Length) dst = mesh.WorldVertices = new VertexData[src.Length];

        Matrix4x4 nodeGlobal = mesh.NodeIndex >= 0 && mesh.NodeIndex < _globals.Length
            ? _globals[mesh.NodeIndex]
            : Matrix4x4.Identity;
        Matrix4x4 normalMat = mesh.NodeIndex >= 0 && mesh.NodeIndex < _normalMatrices.Length
            ? _normalMatrices[mesh.NodeIndex]
            : Matrix4x4.Identity;

        var skin = mesh.Skin;
        int boneCount = skin?.BoneNodes.Length ?? 0;
        if (mesh.IsSkinned && skin != null)
        {
            for (int b = 0; b < boneCount; b++)
            {
                int boneNode = skin.BoneNodes[b];
                _skinMatrices[b] = skin.BoneOffsets[b] *
                                   (boneNode >= 0 && boneNode < _globals.Length ? _globals[boneNode] : Matrix4x4.Identity);
            }

            for (int vi = 0; vi < src.Length; vi++)
            {
                ref readonly var v = ref src[vi];
                Vector3 localPos = v.Position;
                Vector3 localNrm = v.Normal;
                if (mesh.MorphTargets.Count > 0 && mesh.MorphWeights.Length > 0)
                {
                    int mcount = Math.Min(mesh.MorphTargets.Count, mesh.MorphWeights.Length);
                    for (int t = 0; t < mcount; t++)
                    {
                        float w = mesh.MorphWeights[t];
                        if (w == 0f) continue;
                        var tv = mesh.MorphTargets[t].Vertices;
                        if (vi >= tv.Length) continue;
                        localPos += w * (tv[vi].Position - v.Position);
                        localNrm += w * (tv[vi].Normal - v.Normal);
                    }
                    if (localNrm.LengthSquared() > 1e-12f) localNrm = Vector3.Normalize(localNrm);
                    else localNrm = v.Normal;
                }
                Vector3 pos = Vector3.Zero;
                Vector3 nrm = Vector3.Zero;
                float weightSum = 0;
                int b4 = vi * 4;
                for (int k = 0; k < 4; k++)
                {
                    float w = skin.VertexBoneWeights[b4 + k];
                    if (w <= 0f) continue;
                    int slot = skin.VertexBoneSlots[b4 + k];
                    if (slot < 0 || slot >= boneCount) continue;
                    var m = _skinMatrices[slot];
                    pos += w * Vector3.Transform(localPos, m);
                    nrm += w * Vector3.TransformNormal(localNrm, m);
                    weightSum += w;
                }

                if (weightSum > 0.00001f)
                {
                    pos /= weightSum;
                    nrm = nrm.LengthSquared() > 1e-12f ? Vector3.Normalize(nrm) : Vector3.UnitY;
                }
                else
                {
                    pos = Vector3.Transform(localPos, nodeGlobal);
                    nrm = SafeNormalize(Vector3.TransformNormal(localNrm, normalMat), Vector3.UnitY);
                }

                dst[vi] = new VertexData(pos, nrm, v.TexCoord, v.Color);
            }
        }
        else
        {
            for (int vi = 0; vi < src.Length; vi++)
            {
                ref readonly var v = ref src[vi];
                Vector3 localPos = v.Position;
                Vector3 localNrm = v.Normal;
                if (mesh.MorphTargets.Count > 0 && mesh.MorphWeights.Length > 0)
                {
                    int mcount = Math.Min(mesh.MorphTargets.Count, mesh.MorphWeights.Length);
                    for (int t = 0; t < mcount; t++)
                    {
                        float w = mesh.MorphWeights[t];
                        if (w == 0f) continue;
                        var tv = mesh.MorphTargets[t].Vertices;
                        if (vi >= tv.Length) continue;
                        localPos += w * (tv[vi].Position - v.Position);
                        localNrm += w * (tv[vi].Normal - v.Normal);
                    }
                    if (localNrm.LengthSquared() > 1e-12f) localNrm = Vector3.Normalize(localNrm);
                    else localNrm = v.Normal;
                }
                var pos = Vector3.Transform(localPos, nodeGlobal);
                var nrm = SafeNormalize(Vector3.TransformNormal(localNrm, normalMat), Vector3.UnitY);
                dst[vi] = new VertexData(pos, nrm, v.TexCoord, v.Color);
            }
        }
    }

    private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        float len = v.LengthSquared();
        return len > 1e-12f && float.IsFinite(len) ? v / MathF.Sqrt(len) : fallback;
    }

}
