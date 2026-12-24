using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>
/// Loads USD / USDA / USDC / USDZ through the bundled OpenUSD bridge (tools/chowme-usd.exe).
/// USDZ archives are extracted to a temporary folder so relative texture references resolve naturally.
/// </summary>
public static class UsdLoader
{
    public static string? ConverterPathOverride { get; set; }

    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string fullPath = Path.GetFullPath(path);
        string converter = FindConverter(fullPath)
                           ?? throw new ModelLoadException("The USD bridge (tools/chowme-usd.exe) was not found. Reinstall Chowme to restore it.");

        string? tempRoot = null;
        string inputForConverter = fullPath;
        string? zipRootDir = null;

        try
        {
            if (Path.GetExtension(fullPath).Equals(".usdz", StringComparison.OrdinalIgnoreCase))
            {
                tempRoot = Path.Combine(Path.GetTempPath(), "Chowme", "usd", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempRoot);
                ct.ThrowIfCancellationRequested();
                try
                {
                    ZipFile.ExtractToDirectory(fullPath, tempRoot);
                }
                catch (Exception ex)
                {
                    throw new ModelLoadException($"Could not extract USDZ archive: {ex.Message}", ex);
                }

                zipRootDir = tempRoot;
                string? stageFile = FindStageFile(tempRoot, Path.GetFileNameWithoutExtension(fullPath));
                if (stageFile == null)
                    throw new ModelLoadException("The USDZ archive does not contain a .usd, .usda or .usdc scene.");
                inputForConverter = stageFile;
            }

            string outJson = Path.Combine(tempRoot ?? Path.Combine(Path.GetTempPath(), "Chowme", "usd"), $"chowme-usd-{Guid.NewGuid():N}.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outJson)!);

            try
            {
                RunConverter(converter, inputForConverter, outJson, ct);
                var scene = ParseJson(outJson, fullPath, new List<string>(), ct);
                if (zipRootDir != null)
                {
                    foreach (var w in scene.Warnings) { /* warnings are already localized-neutral */ }
                }
                scene.ImportSeconds = sw.Elapsed.TotalSeconds;
                return scene;
            }
            finally
            {
                try { if (File.Exists(outJson)) File.Delete(outJson); } catch { /* ignore */ }
            }
        }
        finally
        {
            if (tempRoot != null)
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { /* ignore temp cleanup errors */ }
            }
        }
    }

    private static string? FindStageFile(string dir, string preferredBaseName)
    {
        var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".usd" or ".usda" or ".usdc")
            .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar))
            .ToList();
        if (files.Count == 0) return null;
        var preferred = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(preferredBaseName, StringComparison.OrdinalIgnoreCase));
        return preferred ?? files[0];
    }

    private static void RunConverter(string converter, string input, string outputJson, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = converter,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        psi.ArgumentList.Add(input);
        psi.ArgumentList.Add(outputJson);

        Process? proc;
        try { proc = Process.Start(psi); }
        catch (Exception ex) { throw new ModelLoadException($"Could not start the USD bridge: {ex.Message}", ex); }
        if (proc == null) throw new ModelLoadException("Could not start the USD bridge.");

        using (proc)
        {
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            while (!proc.WaitForExit(100))
            {
                if (ct.IsCancellationRequested)
                {
                    try { if (!proc.HasExited) proc.Kill(true); } catch { /* ignore */ }
                    ct.ThrowIfCancellationRequested();
                }
            }
            string err = "";
            try { err = stderr.GetAwaiter().GetResult().Trim(); } catch { /* ignore */ }
            if (proc.ExitCode != 0 || !File.Exists(outputJson))
            {
                string detail = string.IsNullOrWhiteSpace(err) ? $"exit code {proc.ExitCode}" : err;
                if (detail.Length > 500) detail = detail[^500..];
                throw new ModelLoadException($"USD conversion failed: {detail}");
            }
        }
    }

    private static string? FindConverter(string modelPath)
    {
        if (!string.IsNullOrWhiteSpace(ConverterPathOverride) && File.Exists(ConverterPathOverride))
            return ConverterPathOverride;
        string? env = Environment.GetEnvironmentVariable("CHOWME_USD_CONVERTER");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        var candidates = new List<string>();
        string baseDir = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(baseDir, "tools", "chowme-usd.exe"));
        candidates.Add(Path.Combine(baseDir, "chowme-usd.exe"));
        foreach (var start in new[] { baseDir, Path.GetDirectoryName(modelPath) ?? baseDir })
        {
            var dir = new DirectoryInfo(start);
            for (int depth = 0; depth < 7 && dir != null; depth++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "src", "Chowme", "tools", "chowme-usd.exe"));
                candidates.Add(Path.Combine(dir.FullName, "tools", "chowme-usd.exe"));
            }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    private static ModelScene ParseJson(string jsonPath, string originalPath, List<string> warnings, CancellationToken ct)
    {
        var scene = new ModelScene
        {
            FilePath = originalPath,
            FileName = Path.GetFileName(originalPath)
        };

        JsonDocument doc;
        try
        {
            using var stream = File.OpenRead(jsonPath);
            doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (Exception ex)
        {
            throw new ModelLoadException($"Could not read the USD bridge output: {ex.Message}", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            string baseDir = Path.GetDirectoryName(originalPath) ?? "";

            if (root.TryGetProperty("warnings", out var warnEl) && warnEl.ValueKind == JsonValueKind.Array)
                foreach (var w in warnEl.EnumerateArray()) if (w.ValueKind == JsonValueKind.String) scene.Warnings.Add(w.GetString()!);

            var textureCache = new Dictionary<string, TextureData?>(StringComparer.OrdinalIgnoreCase);
            TextureData? LoadTexture(string? path)
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                if (textureCache.TryGetValue(path, out var cached)) return cached;
                TextureData? td = null;
                if (File.Exists(path))
                {
                    td = TextureDecoder.TryDecodeFile(path, scene.Warnings);
                }
                else scene.Warnings.Add($"Texture not found: {Path.GetFileName(path)}");
                textureCache[path] = td;
                if (td != null) scene.Textures.Add(td);
                return td;
            }

            // Materials
            if (root.TryGetProperty("materials", out var matsEl) && matsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in matsEl.EnumerateArray())
                {
                    var md = new MaterialData
                    {
                        Name = GetString(m, "name", "Material"),
                        BaseColor = ReadVector4(m, "baseColor", Vector4.One),
                        Metallic = Math.Clamp(GetFloat(m, "metallic", 0), 0, 1),
                        Roughness = Math.Clamp(GetFloat(m, "roughness", 0.5f), 0.03f, 1f),
                        AlphaCutoff = Math.Clamp(GetFloat(m, "alphaCutoff", 0.5f), 0.001f, 1f),
                        DoubleSided = GetBool(m, "doubleSided", false)
                    };
                    var emissive = ReadVector3(m, "emissive", Vector3.Zero);
                    md.Emissive = new Vector4(MathF.Max(0, emissive.X), MathF.Max(0, emissive.Y), MathF.Max(0, emissive.Z), 1f);
                    md.Opacity(GetFloat(m, "opacity", 1f));

                    string alphaMode = GetString(m, "alphaMode", "OPAQUE").ToUpperInvariant();
                    md.AlphaMode = alphaMode switch
                    {
                        "MASK" => AlphaMode.Mask,
                        "BLEND" => AlphaMode.Blend,
                        _ => md.BaseColor.W < 0.999f ? AlphaMode.Blend : AlphaMode.Opaque
                    };

                    if (m.TryGetProperty("textures", out var texEl) && texEl.ValueKind == JsonValueKind.Object)
                    {
                        md.BaseColorTexture = LoadTexture(GetString(texEl, "baseColor", null));
                        md.NormalTexture = LoadTexture(GetString(texEl, "normal", null));
                        md.MetalRoughTexture = LoadTexture(GetString(texEl, "metalRough", null));
                        md.OcclusionTexture = LoadTexture(GetString(texEl, "occlusion", null));
                        md.EmissiveTexture = LoadTexture(GetString(texEl, "emissive", null));
                    }
                    scene.Materials.Add(md);
                }
            }
            if (scene.Materials.Count == 0)
                scene.Materials.Add(new MaterialData { Name = "Default", BaseColor = new Vector4(0.8f, 0.8f, 0.82f, 1f), Roughness = 0.65f });

            // Root node
            scene.Nodes.Add(new NodeData { Name = Path.GetFileNameWithoutExtension(originalPath), Parent = -1, BaseLocal = Matrix4x4.Identity });
            var uiRoot = new SceneTreeNode { Name = scene.FileName, Kind = "root" };
            scene.Tree.Add(uiRoot);
            var uiGroup = new SceneTreeNode { Name = "USD scene", Kind = "group" };
            uiRoot.Children.Add(uiGroup);

            if (root.TryGetProperty("meshes", out var meshesEl) && meshesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in meshesEl.EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    var pos = ReadFloatArray(m, "positions");
                    var idxRaw = ReadIntArray(m, "indices");
                    if (pos.Length < 9 || pos.Length % 3 != 0 || idxRaw.Length < 3) continue;
                    int vcount = pos.Length / 3;
                    var nrm = ReadFloatArray(m, "normals");
                    var uvs = ReadFloatArray(m, "uvs");
                    bool hasNormals = nrm.Length == pos.Length;
                    bool hasUvs = uvs.Length == vcount * 2;

                    var verts = new VertexData[vcount];
                    for (int i = 0; i < vcount; i++)
                    {
                        var p = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                        if (!IsFinite(p)) p = Vector3.Zero;
                        Vector3 n = hasNormals ? new Vector3(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]) : Vector3.UnitY;
                        if (!IsFinite(n) || n.LengthSquared() < 1e-12f) n = Vector3.UnitY; else n = Vector3.Normalize(n);
                        Vector2 uv = hasUvs ? new Vector2(uvs[i * 2], uvs[i * 2 + 1]) : Vector2.Zero;
                        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) uv = Vector2.Zero;
                        verts[i] = new VertexData(p, n, uv);
                    }

                    var idx = new List<uint>(idxRaw.Length);
                    for (int i = 0; i + 2 < idxRaw.Length; i += 3)
                    {
                        int a = idxRaw[i], b = idxRaw[i + 1], c = idxRaw[i + 2];
                        if ((uint)a >= (uint)vcount || (uint)b >= (uint)vcount || (uint)c >= (uint)vcount) continue;
                        if (a == b || b == c || a == c) continue;
                        idx.Add((uint)a); idx.Add((uint)b); idx.Add((uint)c);
                    }
                    if (idx.Count == 0) continue;

                    if (!hasNormals) ComputeSmoothNormals(verts, idx);

                    string name = GetString(m, "name", "Mesh");
                    scene.Meshes.Add(new MeshData
                    {
                        Name = name,
                        MaterialIndex = Math.Clamp(GetInt(m, "material", 0), 0, scene.Materials.Count - 1),
                        NodeIndex = 0,
                        Vertices = verts,
                        Indices = idx.ToArray(),
                        WorldVertices = (VertexData[])verts.Clone(),
                        Animated = false
                    });
                    uiGroup.Children.Add(new SceneTreeNode { Name = name, Kind = "mesh", Detail = (idx.Count / 3).ToString(CultureInfo.InvariantCulture), MeshIndex = scene.Meshes.Count - 1 });
                }
            }
        }

        if (scene.Meshes.Count == 0)
            throw new ModelLoadException("The USD scene contains no renderable polygon meshes.");

        _ = new SceneAnimator(scene);
        scene.RecalculateBounds();
        return scene;
    }

    private static void ComputeSmoothNormals(VertexData[] verts, List<uint> indices)
    {
        var acc = new Vector3[verts.Length];
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            int ia = (int)indices[i], ib = (int)indices[i + 1], ic = (int)indices[i + 2];
            var n = Vector3.Cross(verts[ib].Position - verts[ia].Position, verts[ic].Position - verts[ia].Position);
            if (!IsFinite(n)) continue;
            acc[ia] += n; acc[ib] += n; acc[ic] += n;
        }
        for (int i = 0; i < verts.Length; i++)
        {
            var n = acc[i].LengthSquared() > 1e-12f ? Vector3.Normalize(acc[i]) : Vector3.UnitY;
            verts[i].Normal = n;
        }
    }

    private static string GetString(JsonElement obj, string name, string? fallback)
    {
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String) return el.GetString() ?? fallback ?? "";
        return fallback ?? "";
    }

    private static float GetFloat(JsonElement obj, string name, float fallback)
    {
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double d) && double.IsFinite(d))
            return (float)d;
        return fallback;
    }

    private static int GetInt(JsonElement obj, string name, int fallback)
    {
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int i)) return i;
        return fallback;
    }

    private static bool GetBool(JsonElement obj, string name, bool fallback)
    {
        if (obj.TryGetProperty(name, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)) return el.GetBoolean();
        return fallback;
    }

    private static float[] ReadFloatArray(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array) return Array.Empty<float>();
        var list = new List<float>(el.GetArrayLength());
        foreach (var item in el.EnumerateArray())
            list.Add(item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out double d) && double.IsFinite(d) ? (float)d : 0f);
        return list.ToArray();
    }

    private static int[] ReadIntArray(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array) return Array.Empty<int>();
        var list = new List<int>(el.GetArrayLength());
        foreach (var item in el.EnumerateArray()) list.Add(item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int i) ? i : -1);
        return list.ToArray();
    }

    private static Vector4 ReadVector4(JsonElement obj, string name, Vector4 fallback)
    {
        var a = ReadFloatArray(obj, name);
        if (a.Length < 3) return fallback;
        return new Vector4(a[0], a[1], a[2], a.Length >= 4 ? a[3] : 1f);
    }

    private static Vector3 ReadVector3(JsonElement obj, string name, Vector3 fallback)
    {
        var a = ReadFloatArray(obj, name);
        if (a.Length < 3) return fallback;
        return new Vector3(a[0], a[1], a[2]);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

internal static class MaterialExtensions
{
    public static void Opacity(this MaterialData material, float opacity)
    {
        opacity = Math.Clamp(float.IsFinite(opacity) ? opacity : 1f, 0f, 1f);
        material.BaseColor = new Vector4(material.BaseColor.X, material.BaseColor.Y, material.BaseColor.Z, opacity);
    }
}
