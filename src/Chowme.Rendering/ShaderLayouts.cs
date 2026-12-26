namespace Chowme.Rendering;

/// <summary>
/// Descripción de los ResourceLayouts que el renderer ofrece a cada pipeline.
/// Es la única definición C# de sets y bindings; debe coincidir con los nombres
/// y bindings de shader_manifest.json (los tests de contrato lo comprueban).
/// </summary>
public static class ShaderLayouts
{
    private const ShaderStageMask Both = ShaderStageMask.Vertex | ShaderStageMask.Fragment;

    public static readonly IReadOnlyList<ShaderLayoutBinding> Scene = new[]
    {
        new ShaderLayoutBinding(0, 0, "SceneCB", ShaderLayoutBinding.UniformBuffer, Both)
    };

    public static readonly IReadOnlyList<ShaderLayoutBinding> Material = new[]
    {
        new ShaderLayoutBinding(1, 0, "MaterialCB", ShaderLayoutBinding.UniformBuffer, Both),
        new ShaderLayoutBinding(1, 1, "BaseColorTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 2, "NormalTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 3, "MetalRoughTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 4, "OcclusionTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 5, "EmissiveTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 6, "ShadowMap", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 7, "MatCapTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 8, "FaceTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 9, "PatternTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 10, "HeightTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 11, "MatSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 12, "ShadowSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment)
    };

    // En el pipeline PBR el entorno va en el set 2 (set 1 es material).
    public static readonly IReadOnlyList<ShaderLayoutBinding> EnvSet2 = new[]
    {
        new ShaderLayoutBinding(2, 0, "EnvTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(2, 1, "EnvSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment)
    };

    // En el pipeline de fondo el entorno va en el set 1 y la imagen de fondo en el set 2.
    public static readonly IReadOnlyList<ShaderLayoutBinding> EnvSet1 = new[]
    {
        new ShaderLayoutBinding(1, 0, "EnvTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 1, "EnvSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment)
    };

    public static readonly IReadOnlyList<ShaderLayoutBinding> BgImageSet2 = new[]
    {
        new ShaderLayoutBinding(2, 0, "BgImageTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(2, 1, "BgImageSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment)
    };

    public static readonly IReadOnlyList<ShaderLayoutBinding> PostSet1 = new[]
    {
        new ShaderLayoutBinding(1, 0, "PostTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 1, "PostSampler", ShaderLayoutBinding.Sampler, ShaderStageMask.Fragment),
        new ShaderLayoutBinding(1, 2, "FlareTex", ShaderLayoutBinding.Texture, ShaderStageMask.Fragment)
    };

    public static IReadOnlyList<ShaderLayoutBinding>[] Simple => new[] { Scene };
    public static IReadOnlyList<ShaderLayoutBinding>[] SceneMaterial => new[] { Scene, Material };
    public static IReadOnlyList<ShaderLayoutBinding>[] Pbr => new[] { Scene, Material, EnvSet2 };
    public static IReadOnlyList<ShaderLayoutBinding>[] Background => new[] { Scene, EnvSet1, BgImageSet2 };
    public static IReadOnlyList<ShaderLayoutBinding>[] Post => new[] { Scene, PostSet1 };
}
