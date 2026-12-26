using System.Text.Json;

namespace Chowme.Rendering;

/// <summary>Etapa de shader tal como la describe el manifiesto generado en build.</summary>
public enum ShaderStageMask
{
    Vertex = 1,
    Fragment = 2
}

/// <summary>Recurso que un pipeline espera en un set/binding concreto.</summary>
public sealed record ShaderLayoutBinding(int Set, int Binding, string Name, string Kind, ShaderStageMask Stages)
{
    public const string UniformBuffer = "uniformBuffer";
    public const string Texture = "texture";
    public const string Sampler = "sampler";
}

public sealed record ShaderBindingContract(int Set, int Binding, string Name, string Kind, string Stage);

public sealed class ShaderVariantContract
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Stage { get; init; }
    public required string Entry { get; init; }
    public required string Profile { get; init; }
    public required string File { get; init; }
    public required string Sha256 { get; init; }
    public required int Size { get; init; }
    public required IReadOnlyList<ShaderBindingContract> Bindings { get; init; }
}

/// <summary>Error de contrato entre CPU, manifiesto y GPU. Incluye qué se esperaba y qué se encontró.</summary>
public sealed class ShaderContractException : Exception
{
    public string ShaderId { get; }
    public string Expected { get; }
    public string Actual { get; }

    public ShaderContractException(string shaderId, string expected, string actual)
        : base($"Contrato de shader inválido en '{shaderId}'. Esperado: {expected}. Encontrado: {actual}. " +
               "Regenera los shaders con tools/compile_shaders.py o corrige el ResourceLayout.")
    {
        ShaderId = shaderId;
        Expected = expected;
        Actual = actual;
    }
}

/// <summary>
/// Catálogo de shaders compilados. Lee shader_manifest.json (generado por
/// tools/compile_shaders.py) y valida el bytecode y los bindings antes de crear
/// cualquier pipeline. Un cambio en un shader que rompa su contrato falla aquí,
/// con el nombre del shader, no en el primer dibujo.
/// </summary>
public static class ShaderRegistry
{
    private const string ManifestResource = "Chowme.Rendering.Shaders.Spirv.shader_manifest.json";
    private const uint SpirvMagic = 0x07230203;

    private sealed class ManifestData
    {
        public int SchemaVersion;
        public required string SourceHash;
        public required IReadOnlyDictionary<string, int> Buffers;
        public required IReadOnlyDictionary<string, ShaderVariantContract> Variants;
    }

    private static readonly Lazy<ManifestData> LazyManifest = new(LoadManifest, isThreadSafe: true);

    public static int SchemaVersion => LazyManifest.Value.SchemaVersion;
    public static string SourceHash => LazyManifest.Value.SourceHash;
    public static IReadOnlyDictionary<string, int> BufferSizes => LazyManifest.Value.Buffers;
    public static IEnumerable<ShaderVariantContract> Variants => LazyManifest.Value.Variants.Values;

    public static ShaderVariantContract Resolve(string shaderId)
    {
        if (!LazyManifest.Value.Variants.TryGetValue(shaderId, out var variant))
            throw new ShaderContractException(shaderId, "variante registrada en shader_manifest.json", "no encontrada");
        return variant;
    }

    /// <summary>Comprueba que el tamaño del struct C# coincide con el cbuffer HLSL compilado.</summary>
    public static void ValidateBuffer(string cbufferName, int cpuSize)
    {
        if (!LazyManifest.Value.Buffers.TryGetValue(cbufferName, out int shaderSize))
            throw new ShaderContractException(cbufferName, "cbuffer declarado en el shader", "no aparece en el manifiesto");
        if (shaderSize != cpuSize)
            throw new ShaderContractException(cbufferName, $"{shaderSize} bytes en HLSL", $"{cpuSize} bytes en C#");
    }

    /// <summary>
    /// Valida que las variantes existen, su stage/entry coinciden, su bytecode
    /// SPIR-V es válido y cada binding que usa el shader existe en el pipeline
    /// con el mismo set, binding, nombre y tipo.
    /// </summary>
    public static ShaderVariantContract ValidateShader(
        string shaderId, string entry, string expectedStage,
        params IReadOnlyList<ShaderLayoutBinding>[] pipelineLayouts)
    {
        var variant = Resolve(shaderId);
        if (!string.Equals(variant.Entry, entry, StringComparison.Ordinal))
            throw new ShaderContractException(shaderId, $"entry point '{entry}'", $"entry point '{variant.Entry}'");
        if (!string.Equals(variant.Stage, expectedStage, StringComparison.OrdinalIgnoreCase))
            throw new ShaderContractException(shaderId, $"etapa {expectedStage}", $"etapa {variant.Stage}");

        var bindings = pipelineLayouts.SelectMany(l => l).ToList();
        var stageMask = expectedStage.Equals("vertex", StringComparison.OrdinalIgnoreCase)
            ? ShaderStageMask.Vertex
            : ShaderStageMask.Fragment;

        foreach (var used in variant.Bindings)
        {
            var offered = bindings.FirstOrDefault(b =>
                b.Set == used.Set && b.Binding == used.Binding &&
                b.Name == used.Name && b.Kind == used.Kind);
            if (offered is null)
            {
                var atSlot = bindings.Where(b => b.Set == used.Set && b.Binding == used.Binding)
                    .Select(b => $"{b.Name} ({b.Kind})").FirstOrDefault() ?? "vacío";
                throw new ShaderContractException(shaderId,
                    $"set {used.Set} binding {used.Binding}: {used.Name} ({used.Kind})",
                    atSlot == "vacío" ? "binding no ofrecido por el pipeline" : $"el pipeline ofrece {atSlot}");
            }
            if ((offered.Stages & stageMask) == 0)
                throw new ShaderContractException(shaderId,
                    $"{used.Name} accesible en {expectedStage}",
                    $"el layout solo lo declara para {offered.Stages}");
        }

        // El binario embebido se valida también en D3D11: el manifiesto describe
        // el mismo código fuente que se compila en runtime en ese backend.
        var bytecode = LoadSpirv(variant);
        if (bytecode.Length != variant.Size)
            throw new ShaderContractException(shaderId, $"{variant.Size} bytes de SPIR-V", $"{bytecode.Length} bytes");
        if (BitConverter.ToUInt32(bytecode, 0) != SpirvMagic)
            throw new ShaderContractException(shaderId, "cabecera SPIR-V 0x07230203", "cabecera inválida");
        return variant;
    }

    public static byte[] LoadSpirv(ShaderVariantContract variant)
    {
        byte[] bytes = ShaderSpirv.LoadById(variant.Id);
        if (bytes.Length < 4 || BitConverter.ToUInt32(bytes, 0) != SpirvMagic)
            throw new ShaderContractException(variant.Id, "SPIR-V válido", "cabecera inválida");
        string actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actual, variant.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ShaderContractException(variant.Id, $"hash {variant.Sha256}", $"hash {actual}");
        return bytes;
    }

    private static ManifestData LoadManifest()
    {
        byte[] raw;
        using (var stream = typeof(ShaderRegistry).Assembly.GetManifestResourceStream(ManifestResource)
            ?? throw new ShaderContractException("manifest", $"recurso {ManifestResource}", "no embebido en el ensamblado"))
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            raw = ms.ToArray();
        }

        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        int schema = root.TryGetProperty("schemaVersion", out var schemaEl) ? schemaEl.GetInt32() : 0;
        if (schema != 1)
            throw new ShaderContractException("manifest", "schemaVersion 1", $"schemaVersion {schema}");

        string sourceHash = root.TryGetProperty("sourceHash", out var hashEl) ? hashEl.GetString() ?? "" : "";
        var buffers = new Dictionary<string, int>(StringComparer.Ordinal);
        if (root.TryGetProperty("buffers", out var buffersEl))
        {
            foreach (var prop in buffersEl.EnumerateObject())
                buffers[prop.Name] = prop.Value.GetInt32();
        }

        var variants = new Dictionary<string, ShaderVariantContract>(StringComparer.Ordinal);
        if (root.TryGetProperty("variants", out var variantsEl))
        {
            foreach (var item in variantsEl.EnumerateArray())
            {
                var bindings = new List<ShaderBindingContract>();
                if (item.TryGetProperty("bindings", out var bindingsEl))
                {
                    foreach (var b in bindingsEl.EnumerateArray())
                    {
                        bindings.Add(new ShaderBindingContract(
                            b.GetProperty("set").GetInt32(),
                            b.GetProperty("binding").GetInt32(),
                            b.GetProperty("name").GetString() ?? "",
                            b.GetProperty("kind").GetString() ?? "",
                            b.TryGetProperty("stage", out var st) ? st.GetString() ?? "" : ""));
                    }
                }
                var variant = new ShaderVariantContract
                {
                    Id = item.GetProperty("id").GetString() ?? "",
                    Group = item.GetProperty("group").GetString() ?? "",
                    Stage = item.GetProperty("stage").GetString() ?? "",
                    Entry = item.GetProperty("entry").GetString() ?? "",
                    Profile = item.GetProperty("profile").GetString() ?? "",
                    File = item.GetProperty("file").GetString() ?? "",
                    Sha256 = item.GetProperty("sha256").GetString() ?? "",
                    Size = item.GetProperty("size").GetInt32(),
                    Bindings = bindings
                };
                if (variant.Id.Length == 0)
                    throw new ShaderContractException("manifest", "variante con id", "id vacío");
                if (!variants.TryAdd(variant.Id, variant))
                    throw new ShaderContractException(variant.Id, "id de variante único", "id duplicado");
            }
        }

        if (variants.Count == 0)
            throw new ShaderContractException("manifest", "al menos una variante", "lista vacía");

        return new ManifestData { SchemaVersion = schema, SourceHash = sourceHash, Buffers = buffers, Variants = variants };
    }
}
