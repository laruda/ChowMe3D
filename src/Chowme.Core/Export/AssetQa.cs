using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace Chowme.Core;

public enum QaStatus
{
    Ok,
    Warn
}

public sealed class QaCheck
{
    public string Id { get; set; } = "";
    public QaStatus Status { get; set; }
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>Game-readiness review: budgets and common import problems of a model.</summary>
public sealed class QaReport
{
    public List<QaCheck> Checks { get; } = new();
    public int Triangles { get; set; }
    public int Vertices { get; set; }
    public int Bones { get; set; }
    public int Materials { get; set; }
    public int Textures { get; set; }
    public int Morphs { get; set; }
    public int Lod1Triangles { get; set; }
    public int Lod2Triangles { get; set; }
    public bool HasWarnings => Checks.Any(c => c.Status == QaStatus.Warn);

    public string ToText(Func<string, string> label, string okText, string warnText)
    {
        var sb = new StringBuilder();
        foreach (var check in Checks)
        {
            sb.Append(label(check.Id)).Append(": ")
              .Append(check.Status == QaStatus.Warn ? warnText : okText);
            if (!string.IsNullOrEmpty(check.Value)) sb.Append(" · ").Append(check.Value);
            if (!string.IsNullOrEmpty(check.Detail)) sb.Append(" — ").Append(check.Detail);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public string ToJson()
    {
        var arr = new JsonArray();
        foreach (var c in Checks)
        {
            arr.Add(new JsonObject
            {
                ["id"] = c.Id,
                ["status"] = c.Status == QaStatus.Warn ? "warn" : "ok",
                ["value"] = c.Value,
                ["detail"] = c.Detail
            });
        }
        var root = new JsonObject
        {
            ["triangles"] = Triangles,
            ["vertices"] = Vertices,
            ["bones"] = Bones,
            ["materials"] = Materials,
            ["textures"] = Textures,
            ["morphs"] = Morphs,
            ["lod1Triangles"] = Lod1Triangles,
            ["lod2Triangles"] = Lod2Triangles,
            ["hasWarnings"] = HasWarnings,
            ["checks"] = arr
        };
        return root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }
}

public static class AssetQa
{
    public static QaReport Analyze(ModelScene scene, int maxTriangles = 100000, int maxBones = 256,
        int maxTextureSize = 4096, int maxMaterials = 16, int maxMorphsPerMesh = 8)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var inv = CultureInfo.InvariantCulture;
        var report = new QaReport
        {
            Triangles = scene.TotalTriangles,
            Vertices = scene.TotalVertices,
            Materials = scene.MaterialCount,
            Textures = scene.TextureCount,
            Bones = scene.Meshes.Where(m => m.Skin != null).SelectMany(m => m.Skin!.BoneNodes).Where(n => n >= 0).Distinct().Count(),
            Morphs = scene.Meshes.Sum(m => m.MorphTargets.Count)
        };

        // Triangles
        report.Checks.Add(new QaCheck
        {
            Id = "triangles",
            Status = report.Triangles > maxTriangles ? QaStatus.Warn : QaStatus.Ok,
            Value = report.Triangles.ToString("N0", inv),
            Detail = $"<= {maxTriangles.ToString("N0", inv)}"
        });

        // Bones
        report.Checks.Add(new QaCheck
        {
            Id = "bones",
            Status = report.Bones > maxBones ? QaStatus.Warn : QaStatus.Ok,
            Value = report.Bones.ToString("N0", inv),
            Detail = $"<= {maxBones.ToString("N0", inv)}"
        });

        // Skinning weights
        int unweighted = 0, maxInfluences = 0;
        var usedBones = new HashSet<int>();
        foreach (var mesh in scene.Meshes)
        {
            if (!mesh.IsSkinned || mesh.Skin == null) continue;
            var skin = mesh.Skin;
            int vcount = Math.Min(mesh.Vertices.Length, Math.Max(skin.VertexBoneSlots.Length, skin.VertexBoneWeights.Length) / 4);
            for (int vi = 0; vi < mesh.Vertices.Length; vi++)
            {
                float sum = 0f;
                int influences = 0;
                for (int k = 0; k < 4; k++)
                {
                    int idx = vi * 4 + k;
                    if (idx >= skin.VertexBoneSlots.Length || idx >= skin.VertexBoneWeights.Length) break;
                    float w = skin.VertexBoneWeights[idx];
                    int slot = skin.VertexBoneSlots[idx];
                    if (w <= 0f || !float.IsFinite(w) || slot < 0 || slot >= skin.BoneNodes.Length) continue;
                    sum += w;
                    influences++;
                    int boneNode = skin.BoneNodes[slot];
                    if (boneNode >= 0) usedBones.Add(boneNode);
                }
                if (sum <= 1e-6f) unweighted++;
                if (influences > maxInfluences) maxInfluences = influences;
            }
        }
        report.Checks.Add(new QaCheck
        {
            Id = "weights",
            Status = unweighted > 0 || maxInfluences > 4 ? QaStatus.Warn : QaStatus.Ok,
            Value = $"max {maxInfluences} · {unweighted.ToString("N0", inv)} unweighted",
            Detail = "<= 4 influences"
        });

        // Bones without any vertex weight
        int unusedBones = 0;
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.Skin == null) continue;
            unusedBones += mesh.Skin.BoneNodes.Where(n => n >= 0).Distinct().Count(n => !usedBones.Contains(n));
        }
        report.Checks.Add(new QaCheck
        {
            Id = "unusedBones",
            Status = unusedBones > 0 ? QaStatus.Warn : QaStatus.Ok,
            Value = unusedBones.ToString("N0", inv)
        });

        // Normals
        int badNormals = 0;
        foreach (var mesh in scene.Meshes)
        {
            foreach (var v in mesh.Vertices)
            {
                float len = v.Normal.LengthSquared();
                if (!float.IsFinite(len) || len < 0.25f) badNormals++;
            }
        }
        report.Checks.Add(new QaCheck
        {
            Id = "normals",
            Status = badNormals > 0 ? QaStatus.Warn : QaStatus.Ok,
            Value = badNormals.ToString("N0", inv)
        });

        // Degenerate triangles
        long degenerate = 0;
        foreach (var mesh in scene.Meshes)
        {
            int vc = mesh.Vertices.Length;
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                uint ia = mesh.Indices[i], ib = mesh.Indices[i + 1], ic = mesh.Indices[i + 2];
                if (ia == ib || ib == ic || ia == ic || ia >= vc || ib >= vc || ic >= vc) { degenerate++; continue; }
                Vector3 a = mesh.Vertices[ia].Position, b = mesh.Vertices[ib].Position, c = mesh.Vertices[ic].Position;
                if (Vector3.Cross(b - a, c - a).LengthSquared() < 1e-18f) degenerate++;
            }
        }
        report.Checks.Add(new QaCheck
        {
            Id = "degenerate",
            Status = degenerate > 0 ? QaStatus.Warn : QaStatus.Ok,
            Value = degenerate.ToString("N0", inv)
        });

        // Textures: power of two and maximum size (scene list plus textures referenced by materials)
        int nonPot = 0, maxDim = 0, tooBig = 0;
        var materialTextures = scene.Materials.SelectMany(m => new TextureData?[]
        {
            m.BaseColorTexture, m.NormalTexture, m.MetalRoughTexture, m.OcclusionTexture, m.EmissiveTexture
        });
        foreach (var tex in scene.Textures.Concat(materialTextures).OfType<TextureData>().Distinct())
        {
            if (tex.Width <= 0 || tex.Height <= 0) continue;
            maxDim = Math.Max(maxDim, Math.Max(tex.Width, tex.Height));
            if (!IsPowerOfTwo(tex.Width) || !IsPowerOfTwo(tex.Height)) nonPot++;
            if (tex.Width > maxTextureSize || tex.Height > maxTextureSize) tooBig++;
        }
        report.Checks.Add(new QaCheck
        {
            Id = "texturesPot",
            Status = nonPot > 0 ? QaStatus.Warn : QaStatus.Ok,
            Value = nonPot.ToString("N0", inv)
        });
        report.Checks.Add(new QaCheck
        {
            Id = "textureSize",
            Status = tooBig > 0 ? QaStatus.Warn : QaStatus.Ok,
            Value = $"{maxDim.ToString("N0", inv)} px",
            Detail = $"<= {maxTextureSize.ToString("N0", inv)}"
        });

        // Materials
        report.Checks.Add(new QaCheck
        {
            Id = "materials",
            Status = report.Materials > maxMaterials ? QaStatus.Warn : QaStatus.Ok,
            Value = report.Materials.ToString("N0", inv),
            Detail = $"<= {maxMaterials}"
        });

        // Morph targets per mesh
        int maxMorphs = scene.Meshes.Count > 0 ? scene.Meshes.Max(m => m.MorphTargets.Count) : 0;
        report.Checks.Add(new QaCheck
        {
            Id = "morphs",
            Status = maxMorphs > maxMorphsPerMesh ? QaStatus.Warn : QaStatus.Ok,
            Value = maxMorphs.ToString("N0", inv),
            Detail = $"max <= {maxMorphsPerMesh}"
        });

        // Height and pivot (assumes 1 unit = 1 m)
        var bounds = scene.Bounds.IsEmpty ? scene.OriginalBounds : scene.Bounds;
        double height = bounds.IsEmpty ? 0 : bounds.Size.Y;
        double xz = bounds.IsEmpty ? 0 : MathF.Sqrt(bounds.Center.X * bounds.Center.X + bounds.Center.Z * bounds.Center.Z);
        report.Checks.Add(new QaCheck
        {
            Id = "height",
            Status = height > 0 && (height < 0.05 || height > 10.0) ? QaStatus.Warn : QaStatus.Ok,
            Value = height.ToString("0.###", inv) + " m"
        });
        double pivotRatio = height > 1e-6 ? xz / height : 0;
        report.Checks.Add(new QaCheck
        {
            Id = "pivot",
            Status = pivotRatio > 0.25 ? QaStatus.Warn : QaStatus.Ok,
            Value = (xz * 100.0 / Math.Max(height, 1e-6)).ToString("0", inv) + "%"
        });

        // LOD preview
        if (report.Triangles <= 300000)
        {
            report.Lod1Triangles = MeshLodGenerator.EstimateTriangles(scene, MeshLodGenerator.Lod1Ratio);
            report.Lod2Triangles = MeshLodGenerator.EstimateTriangles(scene, MeshLodGenerator.Lod2Ratio);
        }
        else
        {
            report.Lod1Triangles = (int)(report.Triangles * MeshLodGenerator.Lod1Ratio);
            report.Lod2Triangles = (int)(report.Triangles * MeshLodGenerator.Lod2Ratio);
        }
        report.Checks.Add(new QaCheck
        {
            Id = "lods",
            Status = QaStatus.Ok,
            Value = $"LOD1 {report.Lod1Triangles.ToString("N0", inv)} · LOD2 {report.Lod2Triangles.ToString("N0", inv)}"
        });

        return report;
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}
