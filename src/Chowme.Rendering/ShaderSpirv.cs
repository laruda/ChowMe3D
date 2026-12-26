namespace Chowme.Rendering;

/// <summary>Precompiled SPIR-V shaders used by the Vulkan backend (see Shaders/Spirv).</summary>
internal static class ShaderSpirv
{
    public static byte[] Load(string shaderName, string entryPoint)
        => LoadById($"{shaderName}.{entryPoint}");

    public static byte[] LoadById(string variantId)
    {
        string resource = $"Chowme.Rendering.Shaders.Spirv.{variantId}.spv";
        using var stream = typeof(ShaderSpirv).Assembly.GetManifestResourceStream(resource)
            ?? throw new ShaderContractException(variantId, $"SPIR-V embebido {resource}", "no encontrado");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
