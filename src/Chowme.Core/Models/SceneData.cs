using System.Numerics;
using System.Runtime.InteropServices;

namespace Chowme.Core;

/// <summary>One vertex as uploaded to the GPU. 48 bytes, tightly packed.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct VertexData
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 TexCoord;
    public Vector4 Color;

    public const int SizeInBytes = 48;

    public VertexData(Vector3 position, Vector3 normal, Vector2 texCoord, Vector4? color = null)
    {
        Position = position;
        Normal = normal;
        TexCoord = texCoord;
        Color = color ?? Vector4.One;
    }
}

public enum AlphaMode
{
    Opaque = 0,
    Mask = 1,
    Blend = 2
}

public sealed class TextureData
{
    public string Name { get; set; } = "";
    public string? SourcePath { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public byte[] Rgba { get; set; } = Array.Empty<byte>();
}

public sealed class MaterialData
{
    public string Name { get; set; } = "Material";
    public Vector4 BaseColor { get; set; } = Vector4.One;
    public Vector4 Emissive { get; set; } = Vector4.Zero;
    public float Metallic { get; set; }
    public float Roughness { get; set; } = 0.7f;
    public float NormalScale { get; set; } = 1f;
    public float OcclusionStrength { get; set; } = 1f;
    public float AlphaCutoff { get; set; } = 0.5f;
    public AlphaMode AlphaMode { get; set; } = AlphaMode.Opaque;
    public bool DoubleSided { get; set; }
    public bool Unlit { get; set; }

    public TextureData? BaseColorTexture { get; set; }
    public TextureData? NormalTexture { get; set; }
    public TextureData? MetalRoughTexture { get; set; }
    public TextureData? OcclusionTexture { get; set; }
    public TextureData? EmissiveTexture { get; set; }

    // Approximate MToon (VRM avatars): two-tone toon shading with rim light.
    public bool Toon { get; set; }
    public Vector3 ShadeColor { get; set; } = new(0.55f, 0.55f, 0.65f);
    public float ShadingShift { get; set; }
    public float ShadingToony { get; set; } = 0.9f;
    public Vector3 RimColor { get; set; } = Vector3.Zero;
    public float RimFresnelPower { get; set; } = 5f;
    public float RimLift { get; set; }
    public float RimLightingMix { get; set; }

    public MaterialData Clone() => (MaterialData)MemberwiseClone();

    public bool HasAnyTexture => BaseColorTexture != null || NormalTexture != null || MetalRoughTexture != null
                                 || OcclusionTexture != null || EmissiveTexture != null;
}

public sealed class SkinData
{
    /// <summary>Node index for each bone slot.</summary>
    public int[] BoneNodes { get; set; } = Array.Empty<int>();
    public Matrix4x4[] BoneOffsets { get; set; } = Array.Empty<Matrix4x4>();

    /// <summary>4 bone slots per vertex.</summary>
    public int[] VertexBoneSlots { get; set; } = Array.Empty<int>();

    /// <summary>4 normalized weights per vertex.</summary>
    public float[] VertexBoneWeights { get; set; } = Array.Empty<float>();
}

/// <summary>One shape key (morph target) with absolute per-vertex positions and normals.</summary>
public sealed class MorphTargetData
{
    public string Name { get; set; } = "Shape";
    public VertexData[] Vertices { get; set; } = Array.Empty<VertexData>();
}

public sealed class MeshData
{
    public string Name { get; set; } = "Mesh";
    public int MaterialIndex { get; set; }
    public int NodeIndex { get; set; } = -1;

    /// <summary>Original local-space geometry.</summary>
    public VertexData[] Vertices { get; set; } = Array.Empty<VertexData>();
    public uint[] Indices { get; set; } = Array.Empty<uint>();

    /// <summary>Original source polygons (3+ vertex indices per face, in face order) so quads stay quads.</summary>
    public uint[] FaceIndices { get; set; } = Array.Empty<uint>();
    /// <summary>Vertex count of each original source face (3 triangle, 4 quad, ...).</summary>
    public int[] FaceSizes { get; set; } = Array.Empty<int>();

    /// <summary>Current world-space geometry (baked pose after load, animated pose during playback).</summary>
    public VertexData[] WorldVertices { get; set; } = Array.Empty<VertexData>();

    public bool IsSkinned { get; set; }
    public SkinData? Skin { get; set; }

    /// <summary>True when this mesh must be re-baked when an animation is evaluated.</summary>
    public bool Animated { get; set; }

    /// <summary>Shape keys (morph targets) of this mesh.</summary>
    public List<MorphTargetData> MorphTargets { get; } = new();

    /// <summary>User-controlled shape key weights, one per morph target.</summary>
    public float[] MorphWeights { get; set; } = Array.Empty<float>();

    private bool?[]? _morphModifies;

    /// <summary>True when the shape key changes at least one vertex position or normal.</summary>
    public bool MorphTargetModifiesMesh(int targetIndex)
    {
        if (targetIndex < 0 || targetIndex >= MorphTargets.Count) return false;
        if (_morphModifies == null || _morphModifies.Length != MorphTargets.Count) _morphModifies = new bool?[MorphTargets.Count];
        if (_morphModifies[targetIndex].HasValue) return _morphModifies[targetIndex]!.Value;
        bool changes = false;
        var tv = MorphTargets[targetIndex].Vertices;
        int count = Math.Min(Vertices.Length, tv.Length);
        for (int i = 0; i < count; i++)
        {
            if ((Vertices[i].Position - tv[i].Position).LengthSquared() > 1e-10f
                || (Vertices[i].Normal - tv[i].Normal).LengthSquared() > 1e-8f)
            {
                changes = true;
                break;
            }
        }
        _morphModifies[targetIndex] = changes;
        return changes;
    }

    /// <summary>Set by the animator when WorldVertices changed and the GPU copy must be refreshed.</summary>
    public bool Dirty { get; set; } = true;
}

public sealed class NodeData
{
    public string Name { get; set; } = "";
    public int Parent { get; set; } = -1;
    public Matrix4x4 BaseLocal { get; set; } = Matrix4x4.Identity;
    public Vector3 BasePosition { get; set; }
    public Quaternion BaseRotation { get; set; } = Quaternion.Identity;
    public Vector3 BaseScale { get; set; } = Vector3.One;
    public List<int> Children { get; } = new();
}

/// <summary>A vector key with its interpolation to the next key. Cubic uses the Hermite tangents (value units per tick).</summary>
public sealed class VectorKeyData
{
    public double Time { get; set; }
    public Vector3 Value { get; set; }
    public KeyInterpolation Interpolation { get; set; } = KeyInterpolation.Linear;
    /// <summary>Incoming tangent of cubic curves, in value units per tick. The key weight multiplies it.</summary>
    public Vector3 InTangent { get; set; }
    /// <summary>Outgoing tangent of cubic curves, in value units per tick. The key weight multiplies it.</summary>
    public Vector3 OutTangent { get; set; }
    public float InWeight { get; set; } = 1f;
    public float OutWeight { get; set; } = 1f;
    /// <summary>When true the cubic tangents come from the neighboring keys (Auto) instead of InTangent/OutTangent.</summary>
    public bool AutoTangent { get; set; }
    /// <summary>True when the key uses the Weight tangent type (weights are edited in the curve view).</summary>
    public bool WeightedTangent { get; set; }
}

/// <summary>A quaternion rotation key. Step holds the value until the next key; the other modes interpolate.</summary>
public sealed class QuaternionKeyData
{
    public double Time { get; set; }
    public Quaternion Value { get; set; }
    public KeyInterpolation Interpolation { get; set; } = KeyInterpolation.Linear;
}

/// <summary>A scalar curve key with interpolation and cubic Hermite tangents (value units per tick).</summary>
public sealed class ScalarKeyData
{
    public double Time { get; set; }
    public float Value { get; set; }
    public KeyInterpolation Interpolation { get; set; } = KeyInterpolation.Linear;
    public float InTangent { get; set; }
    public float OutTangent { get; set; }
    public float InWeight { get; set; } = 1f;
    public float OutWeight { get; set; } = 1f;
    public bool AutoTangent { get; set; }
    public bool WeightedTangent { get; set; }
}

public sealed class AnimationChannelData
{
    public int NodeIndex { get; set; } = -1;
    public VectorKeyData[] PositionKeys { get; set; } = Array.Empty<VectorKeyData>();
    public QuaternionKeyData[] RotationKeys { get; set; } = Array.Empty<QuaternionKeyData>();
    public VectorKeyData[] ScalingKeys { get; set; } = Array.Empty<VectorKeyData>();
    /// <summary>How rotation is stored and evaluated. Quaternion is the default and reads RotationKeys.</summary>
    public RotationMode RotationMode { get; set; } = RotationMode.Quaternion;
    /// <summary>Euler rotation curves in degrees (X, Y, Z) used when RotationMode is Euler.</summary>
    public VectorKeyData[] EulerKeys { get; set; } = Array.Empty<VectorKeyData>();
    /// <summary>Progression curve in degrees used when RotationMode is ProgressiveQuaternion.</summary>
    public ScalarKeyData[] ProgressionKeys { get; set; } = Array.Empty<ScalarKeyData>();
}

public sealed class MorphKeyData
{
    public double Time { get; set; }
    public float Value { get; set; }
    public KeyInterpolation Interpolation { get; set; } = KeyInterpolation.Linear;
    public float InTangent { get; set; }
    public float OutTangent { get; set; }
    public float InWeight { get; set; } = 1f;
    public float OutWeight { get; set; } = 1f;
    public bool AutoTangent { get; set; }
    public bool WeightedTangent { get; set; }
}

/// <summary>Animated morph target weight curve. MeshIndex points into <see cref="ModelScene.Meshes"/>.</summary>
public sealed class MorphChannelData
{
    public int MeshIndex { get; set; } = -1;
    public int TargetIndex { get; set; } = -1;
    public MorphKeyData[] Keys { get; set; } = Array.Empty<MorphKeyData>();
}

/// <summary>Named time point of a clip, used as a cue for gameplay or tools.</summary>
public sealed class AnimationEventData
{
    public string Name { get; set; } = "Event";
    public double Time { get; set; }
    public string Data { get; set; } = "";
}

/// <summary>Named time marker with an optional note for navigation and review.</summary>
public sealed class AnimationMarkerData
{
    public string Name { get; set; } = "Marker";
    public double Time { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>How an animation layer combines with the layers below it.</summary>
public enum AnimationLayerBlend
{
    /// <summary>Blends over the lower result, property by property.</summary>
    Override = 0,
    /// <summary>Adds the difference from the rest pose on top of the lower result.</summary>
    Additive = 1
}

/// <summary>Non-destructive animation layer with a weight, blend mode and optional bone mask.</summary>
public sealed class AnimationLayerData
{
    public string Name { get; set; } = "Layer";
    public float Weight { get; set; } = 1f;
    public AnimationLayerBlend Blend { get; set; } = AnimationLayerBlend.Override;
    public bool Enabled { get; set; } = true;
    /// <summary>Node indices affected by this layer; empty means all nodes.</summary>
    public HashSet<int> MaskNodes { get; set; } = new();
    public AnimationData Animation { get; set; } = new();
}

/// <summary>Reversible procedural constraint applied after animation layers.</summary>
public enum AnimationConstraintKind
{
    LookAt = 0,
    CopyRotation = 1,
    TwoBoneIk = 2
}

public sealed class AnimationConstraintData
{
    public string Name { get; set; } = "";
    public AnimationConstraintKind Kind { get; set; }
    public int NodeIndex { get; set; } = -1;
    /// <summary>Target node used by LookAt, CopyRotation and TwoBoneIk; -1 uses TargetPosition.</summary>
    public int TargetNode { get; set; } = -1;
    public Vector3 TargetPosition { get; set; }
    public float Weight { get; set; } = 1f;
    public bool Enabled { get; set; } = true;
}

public sealed class AnimationData
{
    public string Name { get; set; } = "Animation";
    /// <summary>Duration in seconds.</summary>
    public double Duration { get; set; }
    /// <summary>Keyframe time units per second. Kept for sampling.</summary>
    public double TicksPerSecond { get; set; } = 1;
    /// <summary>Frame rate of the clip for the editor timeline and crop/export settings; 0 uses TicksPerSecond.</summary>
    public double Fps { get; set; }
    /// <summary>True when the clip is meant to loop (used by the Animation Editor preview).</summary>
    public bool Loop { get; set; } = true;
    public List<AnimationChannelData> Channels { get; } = new();
    /// <summary>Animated morph target weights (blend shape animation).</summary>
    public List<MorphChannelData> MorphChannels { get; } = new();
    public List<AnimationEventData> Events { get; } = new();
    public List<AnimationMarkerData> Markers { get; } = new();
    public List<AnimationConstraintData> Constraints { get; } = new();
    public List<AnimationLayerData> Layers { get; } = new();
    public bool Playable => (Channels.Count > 0 || MorphChannels.Count > 0) && Duration > 0.00001;
}

/// <summary>Avatar metadata read from the VRM 0.x or VRMC_vrm 1.0 extension.</summary>
public sealed class VrmMetadata
{
    public string SpecVersion { get; set; } = "";
    public string Title { get; set; } = "";
    public string Version { get; set; } = "";
    public List<string> Authors { get; } = new();
    public string License { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Copyright { get; set; } = "";
    public string AllowedUsage { get; set; } = "";
    public string CommercialUsage { get; set; } = "";
    public int HumanoidBones { get; set; }
    public int ToonMaterialCount { get; set; }
}

public sealed class SceneTreeNode
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "group"; // root, group, mesh
    public string? Detail { get; set; }
    /// <summary>Index in <see cref="ModelScene.Nodes"/> when this item is a scene node, otherwise -1.</summary>
    public int NodeIndex { get; set; } = -1;
    /// <summary>Index in <see cref="ModelScene.Meshes"/> when this item is a drawable mesh, otherwise -1.</summary>
    public int MeshIndex { get; set; } = -1;
    public List<SceneTreeNode> Children { get; } = new();
}

public struct Bounds3
{
    public Vector3 Min;
    public Vector3 Max;

    public Vector3 Center => (Min + Max) * 0.5f;
    public Vector3 Size => Max - Min;
    public float Radius
    {
        get
        {
            var s = Size;
            return 0.5f * MathF.Sqrt(s.X * s.X + s.Y * s.Y + s.Z * s.Z);
        }
    }

    public bool IsEmpty => float.IsInfinity(Min.X) || Max.X < Min.X;

    public static Bounds3 Empty => new()
    {
        Min = new Vector3(float.PositiveInfinity),
        Max = new Vector3(float.NegativeInfinity)
    };

    public void Expand(Vector3 p)
    {
        Min = Vector3.Min(Min, p);
        Max = Vector3.Max(Max, p);
    }
}

/// <summary>Per-object custom texture maps with invert flags, normal convention and intensity multipliers.</summary>
public sealed class MapOverrideConfig
{
    public TextureData? BaseColorMap { get; set; }
    public bool BaseColorCleared { get; set; }
    public float BaseColorScale { get; set; } = 1f;
    /// <summary>Custom tint multiplied into the base color (map or material).</summary>
    public Vector3 BaseColorTint { get; set; } = Vector3.One;
    /// <summary>When false, the custom tint is ignored and the base color map/material stays unchanged.</summary>
    public bool BaseColorTintEnabled { get; set; } = true;

    public TextureData? NormalMap { get; set; }
    public bool NormalCleared { get; set; }
    public float NormalScale { get; set; } = 1f;
    /// <summary>True for OpenGL normal maps (green = Y+), false for DirectX maps (green = Y-).</summary>
    public bool NormalOpenGL { get; set; } = true;

    public TextureData? AoMap { get; set; }
    public bool AoCleared { get; set; }
    public bool AoInvert { get; set; }
    public float AoScale { get; set; } = 1f;

    public TextureData? MetallicMap { get; set; }
    public bool MetallicCleared { get; set; }
    public bool MetallicInvert { get; set; }
    public float MetallicScale { get; set; } = 1f;

    public TextureData? RoughnessMap { get; set; }
    public bool RoughnessCleared { get; set; }
    /// <summary>True reads the map as smoothness (inverts it to roughness).</summary>
    public bool RoughnessInvert { get; set; }
    public float RoughnessScale { get; set; } = 1f;

    public TextureData? EmissiveMap { get; set; }
    public bool EmissiveCleared { get; set; }
    public float EmissiveScale { get; set; } = 1f;

    public TextureData? HeightMap { get; set; }
    public float HeightScale { get; set; } = 1f;

    public TextureData? MatCapMap { get; set; }
    public float MatCapScale { get; set; } = 1f;
    /// <summary>Per-object outline width multiplier for the Anime outline pass.</summary>
    public float OutlineScale { get; set; } = 1f;

    // Anime style maps
    public TextureData? FaceMap { get; set; }

    public bool HasAnyMap => BaseColorMap != null || NormalMap != null || AoMap != null
                             || MetallicMap != null || RoughnessMap != null || EmissiveMap != null
                             || HeightMap != null || MatCapMap != null || FaceMap != null;

    /// <summary>True when the configuration has any texture, non-default multiplier, invert flag or tint.</summary>
    public bool HasAnySettings => HasAnyMap
        || BaseColorCleared || NormalCleared || AoCleared || MetallicCleared || RoughnessCleared || EmissiveCleared
        || BaseColorScale != 1f || NormalScale != 1f || AoScale != 1f || MetallicScale != 1f
        || RoughnessScale != 1f || EmissiveScale != 1f || HeightScale != 1f || MatCapScale != 1f || OutlineScale != 1f
        || AoInvert || MetallicInvert || RoughnessInvert || !NormalOpenGL
        || (BaseColorTintEnabled && BaseColorTint != Vector3.One);

    /// <summary>Deep copy of the map settings. Texture references are shared (textures are immutable).</summary>
    public MapOverrideConfig Clone() => new()
    {
        BaseColorMap = BaseColorMap, BaseColorCleared = BaseColorCleared, BaseColorScale = BaseColorScale,
        BaseColorTint = BaseColorTint, BaseColorTintEnabled = BaseColorTintEnabled,
        NormalMap = NormalMap, NormalCleared = NormalCleared, NormalScale = NormalScale, NormalOpenGL = NormalOpenGL,
        AoMap = AoMap, AoCleared = AoCleared, AoInvert = AoInvert, AoScale = AoScale,
        MetallicMap = MetallicMap, MetallicCleared = MetallicCleared, MetallicInvert = MetallicInvert, MetallicScale = MetallicScale,
        RoughnessMap = RoughnessMap, RoughnessCleared = RoughnessCleared, RoughnessInvert = RoughnessInvert, RoughnessScale = RoughnessScale,
        EmissiveMap = EmissiveMap, EmissiveCleared = EmissiveCleared, EmissiveScale = EmissiveScale,
        HeightMap = HeightMap, HeightScale = HeightScale, MatCapMap = MatCapMap, MatCapScale = MatCapScale,
        OutlineScale = OutlineScale, FaceMap = FaceMap
    };
}

/// <summary>Per-object shader settings that replace the global shader values while enabled.</summary>
public sealed class ObjectShaderOverride
{
    public bool Enabled { get; set; }
    /// <summary>0 PBR, 1 Toon, 2 Anime.</summary>
    public int ShadingMode { get; set; }
    public float ShadowStrength { get; set; } = 0.86f;
    public float NormalStrength { get; set; } = 1f;
    public float SpecularScale { get; set; } = 1f;
    public bool ParallaxEnabled { get; set; }
    public float ParallaxDepth { get; set; } = 0.05f;
    public float ParallaxMinLayers { get; set; } = 8f;
    public float ParallaxMaxLayers { get; set; } = 64f;
    public bool TessellationEnabled { get; set; }
    public int TessellationLevel { get; set; } = 2;
    public float TessellationHeight { get; set; } = 0.03f;
    public float ToonCutoff { get; set; }
    public float ToonSoftness { get; set; } = 0.5f;
    public float ToonShadow { get; set; } = 1f;
    public float ToonRim { get; set; } = 0.2f;
    public float ToonRimPower { get; set; } = 4f;
    public float ToonRimLightingMix { get; set; } = 1f;
    public Vector3 ToonRimColor { get; set; } = new(1f, 0.96f, 0.90f);
    public float ToonLightMix { get; set; } = 1f;
    public float EmissiveBoost { get; set; } = 1f;
    public Vector3 ToonShadeColor { get; set; } = new(0.52f, 0.56f, 0.70f);
    public float ToonHighlight { get; set; } = 0f;
    public float ToonHighlightSize { get; set; } = 0.5f;
    public float ToonHighlightSharpness { get; set; } = 48f;
    public Vector3 ToonHighlightColor { get; set; } = new(1f, 0.98f, 0.92f);
    public float OutlineWidth { get; set; } = 0.01f;
    public Vector3 OutlineColor { get; set; } = new(0.025f, 0.025f, 0.035f);

    // Anime style shader options
    public float AnimeTextureBrightness { get; set; } = 1.2f;
    public float AnimeShadowSoftness { get; set; } = 0.5f;
    public bool AnimeReceiveShadow { get; set; } = true;
    public bool ShadowEdge { get; set; }
    public float ShadowEdgeIntensity { get; set; } = 0.45f;
    public float ShadowEdgeWidth { get; set; } = 1.0f;
    public Vector3 ShadowEdgeColor { get; set; } = new(1.0f, 0.7098f, 0.4941f);
    public bool ThreeShade { get; set; }
    public float SecondShadeThreshold { get; set; } = 0.2f;
    public Vector3 SecondShadeColor { get; set; } = new(0.72f, 0.55f, 0.62f);
    public float SecondShadeSmooth { get; set; } = 0.05f;
    public bool SoftGradient { get; set; }
    public Vector3 SoftGradientColor { get; set; } = new(0.75f, 0.70f, 0.85f);
    public float SoftGradientIntensity { get; set; } = 1.0f;
    public float SoftGradientRange { get; set; } = 1.0f;
    public float HairHighlightValue { get; set; }
    public Vector3 HairColor { get; set; } = Vector3.One;
    public Vector3 AnimeEmissiveColor { get; set; } = Vector3.One;
    public float AnimeEmissiveIntensity { get; set; }
    public float MetalIntensity { get; set; } = 1.0f;
    public bool SoftLight { get; set; } = true;
    public float SoftLightHighlight { get; set; } = 0.5f;
    public bool AnimeRimUseLightColor { get; set; }
    public float AnimeAlphaValue { get; set; } = 1.0f;
    public bool MatCapEnabled { get; set; }
    public float MatCapIntensity { get; set; } = 1.0f;
    public float MatCapHue { get; set; }
    public float MatCapRotationDeg { get; set; }
    public bool MatCapMultiply { get; set; }
    public Vector3 MatCapColor { get; set; } = Vector3.One;
    public bool FaceMode { get; set; }
    public float FaceShadowUVScale { get; set; } = 1f;
    public float FaceShadowUVOffsetX { get; set; }
    public float FaceShadowUVOffsetY { get; set; }
    public bool FlipUvFace { get; set; }
    public bool Indicator { get; set; }
    public float IndicatorStrength { get; set; }
    public Vector3 IndicatorColor { get; set; } = Vector3.One;
    public float IndicatorFresnelPower { get; set; } = 1f;
    public bool Upgrade { get; set; }
    public float UpgradeActive { get; set; }
    public Vector3 UpgradeColor { get; set; } = new(1f, 0.75f, 0.5f);
    public float UpgradeIntensity { get; set; } = 5f;
    public float UpgradeMinBrightness { get; set; } = 0.5f;
}

public sealed class ModelScene
{
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FormatName { get; set; } = "";
    public List<MeshData> Meshes { get; } = new();
    public List<MaterialData> Materials { get; } = new();
    public List<TextureData> Textures { get; } = new();
    /// <summary>Material headers collapsed in the maps window, keyed by material name.</summary>
    public HashSet<string> CollapsedMaterials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<AnimationData> Animations { get; } = new();
    public List<NodeData> Nodes { get; } = new();
    public List<SceneTreeNode> Tree { get; } = new();
    public List<string> Warnings { get; } = new();
    public Bounds3 Bounds { get; set; } = Bounds3.Empty;
    /// <summary>Bounds of the model as loaded, before any rescale.</summary>
    public Bounds3 OriginalBounds { get; set; } = Bounds3.Empty;
    /// <summary>Uniform mesh from the original model size to the displayed size (1 = original).</summary>
    public float RescaleFactor { get; set; } = 1f;
    public double ImportSeconds { get; set; }
    public long FileSizeBytes { get; set; }
    public VrmMetadata? Vrm { get; set; }

    /// <summary>Hidden hierarchy nodes (their whole subtree is hidden).</summary>
    public HashSet<int> HiddenNodes { get; } = new();
    /// <summary>Hidden drawable meshes.</summary>
    public HashSet<int> HiddenMeshes { get; } = new();
    public bool HasHiddenObjects => HiddenNodes.Count > 0 || HiddenMeshes.Count > 0;

    /// <summary>Per-object shading overrides (0 PBR, 1 Toon, 2 Anime). Missing means the global shading mode.</summary>
    public Dictionary<int, int> NodeShading { get; } = new();
    public Dictionary<int, int> MeshShading { get; } = new();
    public bool HasShadingOverrides => NodeShading.Count > 0 || MeshShading.Count > 0;

    /// <summary>Per-object custom maps. Keyed by node index or mesh index.</summary>
    public Dictionary<int, MapOverrideConfig> NodeMaps { get; } = new();
    public Dictionary<int, MapOverrideConfig> MeshMaps { get; } = new();
    public bool HasCustomMaps => NodeMaps.Values.Any(c => c.HasAnyMap) || MeshMaps.Values.Any(c => c.HasAnyMap);

    /// <summary>Per-object shader overrides from the Object textures window. Keyed by node or mesh index.</summary>
    public Dictionary<int, ObjectShaderOverride> NodeShaderOverrides { get; } = new();
    public Dictionary<int, ObjectShaderOverride> MeshShaderOverrides { get; } = new();

    /// <summary>Applies the model-wide shading to every object: clears per-object shading overrides and turns off per-object shader overrides, so global Tweaks (including the outline width) control the whole model.</summary>
    public void SetGlobalShadingMode(int modeIndex)
    {
        NodeShading.Clear();
        MeshShading.Clear();
        foreach (var cfg in NodeShaderOverrides.Values)
        {
            cfg.ShadingMode = modeIndex;
            cfg.Enabled = false;
        }
        foreach (var cfg in MeshShaderOverrides.Values)
        {
            cfg.ShadingMode = modeIndex;
            cfg.Enabled = false;
        }
    }

    /// <summary>Enabled shader override for a mesh: its own, or the nearest node ancestor, or null.</summary>
    public ObjectShaderOverride? ResolveObjectShaderOverride(int meshIndex, int nodeIndex)
    {
        if (MeshShaderOverrides.TryGetValue(meshIndex, out var meshCfg) && meshCfg.Enabled) return meshCfg;
        int n = nodeIndex;
        for (int guard = 0; n >= 0 && n < Nodes.Count && guard < 10000; guard++)
        {
            if (NodeShaderOverrides.TryGetValue(n, out var nodeCfg) && nodeCfg.Enabled) return nodeCfg;
            n = Nodes[n].Parent;
        }
        return null;
    }

    /// <summary>Custom maps for a mesh: its own mesh override, or the nearest node ancestor override, or null.</summary>
    public MapOverrideConfig? ResolveMapOverride(int meshIndex, int nodeIndex)
    {
        if (MeshMaps.TryGetValue(meshIndex, out var meshCfg) && meshCfg.HasAnySettings) return meshCfg;
        int n = nodeIndex;
        for (int guard = 0; n >= 0 && n < Nodes.Count && guard < 10000; guard++)
        {
            if (NodeMaps.TryGetValue(n, out var nodeCfg) && nodeCfg.HasAnySettings) return nodeCfg;
            n = Nodes[n].Parent;
        }
        return null;
    }

    /// <summary>Shading override for a mesh: its own override, or the nearest node ancestor override, or null.</summary>
    public int? ResolveShadingOverride(int meshIndex, int nodeIndex)
    {
        if (MeshShading.TryGetValue(meshIndex, out int meshMode)) return meshMode;
        return ResolveNodeShading(nodeIndex);
    }

    /// <summary>Shading override for a node, including its ancestor nodes, or null.</summary>
    public int? ResolveNodeShading(int nodeIndex)
    {
        int n = nodeIndex;
        for (int guard = 0; n >= 0 && n < Nodes.Count && guard < 10000; guard++)
        {
            if (NodeShading.TryGetValue(n, out int nodeMode)) return nodeMode;
            n = Nodes[n].Parent;
        }
        return null;
    }

    /// <summary>True when the mesh itself, its node or any ancestor node is hidden.</summary>
    public bool IsMeshHidden(int meshIndex, int nodeIndex)
    {
        if (HiddenMeshes.Contains(meshIndex)) return true;
        int n = nodeIndex;
        for (int guard = 0; n >= 0 && n < Nodes.Count && guard < 10000; guard++)
        {
            if (HiddenNodes.Contains(n)) return true;
            n = Nodes[n].Parent;
        }
        return false;
    }

    public int TotalVertices => Meshes.Sum(m => m.Vertices.Length);
    public int TotalTriangles => Meshes.Sum(m => m.Indices.Length / 3);
    /// <summary>Total source polygons: quads count as one face. Falls back to triangles for triangle-only loaders.</summary>
    public long TotalFaces => Meshes.Sum(m => (long)(m.FaceSizes.Length > 0 ? m.FaceSizes.Length : m.Indices.Length / 3));
    public bool HasQuads => Meshes.Any(m => m.FaceSizes.Any(s => s == 4));
    public int MeshCount => Meshes.Count;
    public int MaterialCount => Materials.Count;
    public int TextureCount => Textures.Count;
    public bool HasPlayableAnimations => Animations.Any(a => a.Playable);

    public MaterialData? GetMaterial(int index)
    {
        if (index < 0 || index >= Materials.Count) return Materials.Count > 0 ? Materials[0] : null;
        return Materials[index];
    }

    public void RecalculateBounds()
    {
        var b = Bounds3.Empty;
        foreach (var mesh in Meshes)
        {
            foreach (var v in mesh.WorldVertices)
            {
                if (float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Position.Z))
                    b.Expand(v.Position);
            }
        }
        Bounds = b;
        if (OriginalBounds.IsEmpty && !b.IsEmpty) OriginalBounds = b;
    }
}

public sealed class ModelLoadException : Exception
{
    public ModelLoadException(string message) : base(message) { }
    public ModelLoadException(string message, Exception inner) : base(message, inner) { }
}
