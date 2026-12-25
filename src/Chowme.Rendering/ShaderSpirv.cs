namespace Chowme.Rendering;

/// <summary>Precompiled SPIR-V shaders used by the Vulkan backend (see Shaders/Spirv).</summary>
internal static class ShaderSpirv
{
    public static byte[] Load(string shaderName, string entryPoint)
    {
        string resource = $"Chowme.Rendering.Shaders.Spirv.{shaderName}.{entryPoint}.spv";
        using var stream = typeof(ShaderSpirv).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"SPIR-V shader not found: {resource}");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
