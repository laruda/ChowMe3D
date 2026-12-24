using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>
/// Loads VRM avatars (VRM 0.x and VRM 1.0). A VRM file is a GLB container with an extra JSON extension,
/// so geometry and textures are read through Assimp and the avatar metadata plus the MToon material
/// parameters are applied on top as an approximate toon shading.
/// </summary>
public static class VrmLoader
{
    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        string fullPath = Path.GetFullPath(path);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(fullPath); }
        catch (Exception ex) { throw new ModelLoadException($"Could not read '{Path.GetFileName(fullPath)}': {ex.Message}", ex); }

        string json = ReadGlbJson(bytes, Path.GetFileName(fullPath));

        // Assimp selects the importer from the extension, so load an identical temporary .glb copy.
        string tempDir = Path.Combine(Path.GetTempPath(), "Chowme", "vrm", Guid.NewGuid().ToString("N"));
        string tempFile = Path.Combine(tempDir, Path.GetFileNameWithoutExtension(fullPath) + ".glb");
        ModelScene scene;
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllBytes(tempFile, bytes);
            scene = AssimpModelLoader.Load(tempFile, ct);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* best effort */ }
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { /* best effort */ }
        }

        // Restore the real file identity (the root node and tree keep the original base name).
        scene.FilePath = fullPath;
        scene.FileName = Path.GetFileName(fullPath);
        ApplyVrm(scene, json);
        return scene;
    }

    private static string ReadGlbJson(byte[] bytes, string fileName)
    {
        if (bytes.Length < 20 || bytes[0] != (byte)'g' || bytes[1] != (byte)'l' || bytes[2] != (byte)'T' || bytes[3] != (byte)'F')
            throw new ModelLoadException($"'{fileName}' is not a valid VRM file (missing glTF binary header).");
        uint jsonLength = BitConverter.ToUInt32(bytes, 12);
        if (jsonLength == 0 || 20L + jsonLength > bytes.Length)
            throw new ModelLoadException($"'{fileName}' has a damaged VRM header.");
        return Encoding.UTF8.GetString(bytes, 20, (int)jsonLength).TrimEnd('\0', ' ');
    }

    private static void ApplyVrm(ModelScene scene, string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (Exception ex)
        {
            scene.Warnings.Add("VRM metadata could not be read: " + ex.Message);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("extensions", out var extensions) || extensions.ValueKind != JsonValueKind.Object)
            {
                scene.Warnings.Add("The file has no VRM extension.");
                return;
            }

            var meta = new VrmMetadata();
            scene.Vrm = meta;

            if (extensions.TryGetProperty("VRMC_vrm", out var vrm1) && vrm1.ValueKind == JsonValueKind.Object)
            {
                meta.SpecVersion = GetString(vrm1, "specVersion");
                if (meta.SpecVersion.Length == 0) meta.SpecVersion = "1.0";
                if (vrm1.TryGetProperty("meta", out var m) && m.ValueKind == JsonValueKind.Object)
                {
                    meta.Title = GetString(m, "name");
                    meta.Version = GetString(m, "version");
                    meta.Copyright = GetString(m, "copyrightInformation");
                    meta.Contact = GetString(m, "contactInformation");
                    string licenseUrl = GetString(m, "licenseUrl");
                    meta.License = licenseUrl.Length > 0 ? licenseUrl : LocLicenseFromUrl(licenseUrl);
                    meta.AllowedUsage = GetString(m, "avatarPermission");
                    meta.CommercialUsage = GetString(m, "commercialUsage");
                    if (m.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var a in authors.EnumerateArray())
                            if (a.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(a.GetString()))
                                meta.Authors.Add(a.GetString()!);
                    }
                }
                if (vrm1.TryGetProperty("humanoid", out var humanoid) && humanoid.ValueKind == JsonValueKind.Object &&
                    humanoid.TryGetProperty("humanBones", out var bones) && bones.ValueKind == JsonValueKind.Object)
                {
                    foreach (var _ in bones.EnumerateObject()) meta.HumanoidBones++;
                }

                // VRM 1.0: MToon parameters live in each glTF material extension.
                if (root.TryGetProperty("materials", out var materials1) && materials1.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (var gm in materials1.EnumerateArray())
                    {
                        if (gm.ValueKind == JsonValueKind.Object &&
                            gm.TryGetProperty("extensions", out var me) && me.ValueKind == JsonValueKind.Object &&
                            me.TryGetProperty("VRMC_materials_mtoon", out var mt) && mt.ValueKind == JsonValueKind.Object)
                        {
                            var target = FindMaterial(scene, GetString(gm, "name"), index);
                            if (target != null)
                            {
                                ApplyMToon1(target, mt);
                                meta.ToonMaterialCount++;
                            }
                        }
                        index++;
                    }
                }
            }
            else if (extensions.TryGetProperty("VRM", out var vrm0) && vrm0.ValueKind == JsonValueKind.Object)
            {
                meta.SpecVersion = "0.x";
                if (vrm0.TryGetProperty("meta", out var m) && m.ValueKind == JsonValueKind.Object)
                {
                    meta.Title = GetString(m, "title");
                    meta.Version = GetString(m, "version");
                    string author = GetString(m, "author");
                    if (author.Length > 0) meta.Authors.Add(author);
                    meta.Contact = GetString(m, "contactInformation");
                    meta.Copyright = GetString(m, "otherLicenseUrl");
                    meta.License = GetString(m, "licenseName");
                    meta.AllowedUsage = GetString(m, "allowedUserName");
                    // The VRM 0.x spec spells this property "commercialUssageName".
                    meta.CommercialUsage = GetString(m, "commercialUssageName");
                    if (meta.CommercialUsage.Length == 0) meta.CommercialUsage = GetString(m, "commercialUsageName");
                }
                if (vrm0.TryGetProperty("humanoid", out var humanoid) && humanoid.ValueKind == JsonValueKind.Object &&
                    humanoid.TryGetProperty("humanBones", out var bones) && bones.ValueKind == JsonValueKind.Array)
                {
                    meta.HumanoidBones = bones.GetArrayLength();
                }

                // VRM 0.x: MToon parameters live in a separate materialProperties array (Unity names).
                if (vrm0.TryGetProperty("materialProperties", out var props) && props.ValueKind == JsonValueKind.Array)
                {
                    foreach (var mp in props.EnumerateArray())
                    {
                        if (mp.ValueKind != JsonValueKind.Object) continue;
                        string name = GetString(mp, "name");
                        var target = FindMaterial(scene, name, -1);
                        if (target == null) continue;
                        ApplyMToon0(target, mp);
                        meta.ToonMaterialCount++;
                    }
                }
            }
            else
            {
                scene.Warnings.Add("The file has no VRM or VRMC_vrm extension.");
                return;
            }

            if (meta.Title.Length == 0) meta.Title = Path.GetFileNameWithoutExtension(scene.FileName);
            if (meta.SpecVersion.Length == 0) meta.SpecVersion = "unknown";
        }
    }

    private static string LocLicenseFromUrl(string url)
    {
        // VRM 1.0 public license URLs: keep a readable label, the full URL is still useful.
        return string.IsNullOrWhiteSpace(url) ? "" : url;
    }

    private static MaterialData? FindMaterial(ModelScene scene, string name, int index)
    {
        if (!string.IsNullOrEmpty(name))
        {
            foreach (var m in scene.Materials)
                if (string.Equals(m.Name, name, StringComparison.Ordinal)) return m;
        }
        if (index >= 0 && index < scene.Materials.Count) return scene.Materials[index];
        return null;
    }

    private static void ApplyMToon1(MaterialData md, JsonElement mt)
    {
        md.Toon = true;
        md.Metallic = 0f;
        md.Roughness = 1f;

        var shade = GetVector3(mt, "shadeColorFactor", new Vector3(0.6f, 0.6f, 0.7f));
        md.ShadeColor = Clamp01(shade);
        md.ShadingShift = Math.Clamp(GetFloat(mt, "shadingShiftFactor", 0f), -1f, 1f);
        md.ShadingToony = Math.Clamp(GetFloat(mt, "shadingToonyFactor", 0.9f), 0f, 1f);
        md.RimColor = Clamp01(GetVector3(mt, "rimColorFactor", Vector3.Zero));
        md.RimFresnelPower = Math.Clamp(GetFloat(mt, "rimFresnelPowerFactor", 5f), 0.1f, 100f);
        md.RimLift = Math.Clamp(GetFloat(mt, "rimLiftFactor", 0f), 0f, 1f);
        md.RimLightingMix = Math.Clamp(GetFloat(mt, "rimLightingMixFactor", 0f), 0f, 1f);

        var emissive = GetVector3(mt, "emissiveFactor", Vector3.Zero);
        if (emissive.LengthSquared() > 1e-8f && md.Emissive.LengthSquared() < emissive.LengthSquared())
            md.Emissive = new Vector4(MathF.Max(0, emissive.X), MathF.Max(0, emissive.Y), MathF.Max(0, emissive.Z), 1f);
    }

    private static void ApplyMToon0(MaterialData md, JsonElement mp)
    {
        md.Toon = true;
        md.Metallic = 0f;
        md.Roughness = 1f;

        if (mp.TryGetProperty("vectorProperties", out var vec) && vec.ValueKind == JsonValueKind.Object)
        {
            md.ShadeColor = Clamp01(SrgbToLinear(GetVector3(vec, "_ShadeColor", new Vector3(0.6f, 0.6f, 0.7f))));
            var rim = Clamp01(SrgbToLinear(GetVector3(vec, "_RimColor", Vector3.Zero)));
            md.RimColor = rim;
            var emissive = SrgbToLinear(GetVector3(vec, "_EmissiveColor", Vector3.Zero));
            if (emissive.LengthSquared() > 1e-8f && md.Emissive.LengthSquared() < emissive.LengthSquared())
                md.Emissive = new Vector4(MathF.Max(0, emissive.X), MathF.Max(0, emissive.Y), MathF.Max(0, emissive.Z), 1f);
        }
        if (mp.TryGetProperty("floatProperties", out var flt) && flt.ValueKind == JsonValueKind.Object)
        {
            md.ShadingShift = Math.Clamp(GetFloat(flt, "_ShadeShift", 0f), -1f, 1f);
            md.ShadingToony = Math.Clamp(GetFloat(flt, "_ShadeToony", 0.9f), 0f, 1f);
            md.RimFresnelPower = Math.Clamp(GetFloat(flt, "_RimFresnelPower", 5f), 0.1f, 100f);
            md.RimLift = Math.Clamp(GetFloat(flt, "_RimLift", 0f), 0f, 1f);
            md.RimLightingMix = Math.Clamp(GetFloat(flt, "_RimLightingMix", 0f), 0f, 1f);
        }
        // Rim color in VRM 0.x can carry its strength in alpha.
        if (md.RimColor.LengthSquared() > 0.01f)
        {
            md.RimColor = Clamp01(md.RimColor);
        }
    }

    private static string GetString(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String)
            return p.GetString() ?? "";
        return "";
    }

    private static float GetFloat(JsonElement obj, string name, float fallback)
    {
        if (obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out double d) && double.IsFinite(d))
            return (float)d;
        return fallback;
    }

    private static Vector3 GetVector3(JsonElement obj, string name, Vector3 fallback)
    {
        if (obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array)
        {
            var arr = p.EnumerateArray().ToArray();
            if (arr.Length >= 3)
            {
                float x = arr[0].ValueKind == JsonValueKind.Number ? (float)arr[0].GetDouble() : fallback.X;
                float y = arr[1].ValueKind == JsonValueKind.Number ? (float)arr[1].GetDouble() : fallback.Y;
                float z = arr[2].ValueKind == JsonValueKind.Number ? (float)arr[2].GetDouble() : fallback.Z;
                if (float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z)) return new Vector3(x, y, z);
            }
        }
        // Fallback for Unity-style serialized objects: { "x": 0.1, "y": 0.2, "z": 0.3 }.
        if (obj.TryGetProperty(name, out var o) && o.ValueKind == JsonValueKind.Object &&
            o.TryGetProperty("x", out var px) && o.TryGetProperty("y", out var py) && o.TryGetProperty("z", out var pz) &&
            px.ValueKind == JsonValueKind.Number && py.ValueKind == JsonValueKind.Number && pz.ValueKind == JsonValueKind.Number)
        {
            return new Vector3((float)px.GetDouble(), (float)py.GetDouble(), (float)pz.GetDouble());
        }
        return fallback;
    }

    private static Vector3 Clamp01(Vector3 v) => new(Math.Clamp(v.X, 0f, 1f), Math.Clamp(v.Y, 0f, 1f), Math.Clamp(v.Z, 0f, 1f));

    private static Vector3 SrgbToLinear(Vector3 c)
    {
        static float F(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        return new Vector3(F(c.X), F(c.Y), F(c.Z));
    }
}
