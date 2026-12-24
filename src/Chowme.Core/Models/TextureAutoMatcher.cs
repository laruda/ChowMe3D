using System.Text;
using System.Text.RegularExpressions;

namespace Chowme.Core;

/// <summary>One texture found on disk for an object, with the map slot it should fill.</summary>
public sealed record AutoTextureAssignment(string Slot, string Path, bool Invert = false, bool OpenGL = true);

/// <summary>
/// Finds texture files next to a model and assigns them to map slots by matching file names
/// (channel words like BaseColor, Normal, Roughness, Smoothness, Metallic, AO, Emissive)
/// against the mesh, node, material and model names.
/// </summary>
public static class TextureAutoMatcher
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp", ".exr"
    };

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "material", "materialmr", "main", "default", "defaultmaterial", "mat", "mesh", "object",
        "texture", "tex", "none", "fallback", "lambert", "phong", "principled", "pbr", "standard", "surface"
    };

    // Longest keywords first so "basecolor" wins over "color" and "normalgl" over "normal".
    private static readonly (string Keyword, string Slot, bool Invert, bool? OpenGl)[] ChannelKeywords =
    {
        ("ambientocclusion", "ao", false, null),
        ("normalopengl", "normal", false, true),
        ("normaldirectx", "normal", false, false),
        ("normalgl", "normal", false, true),
        ("normaldx", "normal", false, false),
        ("glossiness", "roughness", true, null),
        ("smoothness", "roughness", true, null),
        ("roughness", "roughness", false, null),
        ("basecolor", "base", false, null),
        ("basecolour", "base", false, null),
        ("metalness", "metallic", false, null),
        ("metallic", "metallic", false, null),
        ("emissive", "emissive", false, null),
        ("emission", "emissive", false, null),
        ("normalmap", "normal", false, null),
        ("occlusion", "ao", false, null),
        ("albedo", "base", false, null),
        ("diffuse", "base", false, null),
        ("colour", "base", false, null),
        ("color", "base", false, null),
        ("normal", "normal", false, null),
        ("smooth", "roughness", true, null),
        ("rough", "roughness", false, null),
        ("gloss", "roughness", true, null),
        ("metal", "metallic", false, null),
        ("emit", "emissive", false, null),
        ("glow", "emissive", false, null),
        ("diff", "base", false, null),
        ("norm", "normal", false, null),
        ("nrm", "normal", false, null),
        ("nor", "normal", false, null),
        ("rgh", "roughness", false, null),
        ("gls", "roughness", true, null),
        ("occ", "ao", false, null),
        ("ao", "ao", false, null),
        ("met", "metallic", false, null),
        ("col", "base", false, null),
        ("bc", "base", false, null)
    };

    private static readonly string[] ResolutionTokens =
    {
        "16k", "8192", "4096", "2048", "1024", "8k", "4k", "2k", "1k", "512"
    };

    private sealed record Candidate(string Path, bool Invert, bool OpenGL, int Score, int OwnerLength);

    public static List<AutoTextureAssignment> Find(string directory, IEnumerable<string> nameCandidates)
    {
        var result = new List<AutoTextureAssignment>();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return result;
        var candidates = BuildCandidates(nameCandidates);
        var best = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        foreach (string file in EnumerateImages(directory, 2, 4000))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            if (!TryClassify(stem, out string slot, out string owner, out bool invert, out bool openGl)) continue;
            int score = ScoreOwner(owner, candidates);
            if (score < 0) continue;
            var cand = new Candidate(file, invert, openGl, score, owner.Length);
            if (!best.TryGetValue(slot, out var old) || IsBetter(cand, old)) best[slot] = cand;
        }
        string[] order = { "base", "normal", "ao", "metallic", "roughness", "emissive" };
        foreach (string slot in order)
        {
            if (best.TryGetValue(slot, out var c))
                result.Add(new AutoTextureAssignment(slot, c.Path, c.Invert, c.OpenGL));
        }
        return result;
    }

    private static bool IsBetter(Candidate a, Candidate b)
    {
        if (a.Score != b.Score) return a.Score > b.Score;
        if (a.OwnerLength != b.OwnerLength) return a.OwnerLength < b.OwnerLength;
        if (a.Invert != b.Invert) return !a.Invert;
        return string.CompareOrdinal(a.Path, b.Path) < 0;
    }

    private static List<string> BuildCandidates(IEnumerable<string> names)
    {
        var list = new List<string>();
        foreach (string raw in names)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            Add(raw);
            string stripped = Regex.Replace(raw, @"([._\-\s]\d{1,4})$", "");
            if (!string.Equals(stripped, raw, StringComparison.Ordinal)) Add(stripped);
            string noMesh = raw.Replace("mesh", "", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(noMesh, raw, StringComparison.Ordinal)) Add(noMesh);
        }
        return list;

        void Add(string s)
        {
            string compact = Compact(s);
            if (compact.Length < 3 || GenericNames.Contains(compact) || list.Contains(compact)) return;
            list.Add(compact);
        }
    }

    private static int ScoreOwner(string owner, List<string> candidates)
    {
        // A file named only after the channel (for example "normal.png") is a fallback.
        if (owner.Length == 0) return 10;
        int best = -1;
        foreach (string candidate in candidates)
        {
            if (candidate.Length < 3) continue;
            int score;
            if (owner == candidate) score = 100;
            else if (owner.StartsWith(candidate, StringComparison.Ordinal) || candidate.StartsWith(owner, StringComparison.Ordinal))
                score = 75 + Math.Min(owner.Length, candidate.Length);
            else if (owner.Contains(candidate, StringComparison.Ordinal) || candidate.Contains(owner, StringComparison.Ordinal))
                score = 45 + Math.Min(owner.Length, candidate.Length);
            else continue;
            if (score > best) best = score;
        }
        return best;
    }

    private static bool TryClassify(string stem, out string slot, out string owner, out bool invert, out bool openGl)
    {
        slot = "";
        owner = "";
        invert = false;
        openGl = true;
        string compact = Compact(stem);
        if (compact.Length == 0) return false;
        var tokens = Tokenize(stem);
        foreach (var kw in ChannelKeywords)
        {
            int index;
            if (kw.Keyword.Length <= 3)
            {
                if (!tokens.Contains(kw.Keyword)) continue;
                index = compact.LastIndexOf(kw.Keyword, StringComparison.Ordinal);
            }
            else
            {
                index = compact.IndexOf(kw.Keyword, StringComparison.Ordinal);
                if (index < 0) continue;
            }
            slot = kw.Slot;
            invert = kw.Invert;
            if (kw.OpenGl.HasValue) openGl = kw.OpenGl.Value;
            else if (slot == "normal")
                openGl = !(tokens.Contains("dx") || tokens.Contains("directx") || tokens.Contains("d3d"));
            owner = index >= 0 ? compact.Remove(index, kw.Keyword.Length) : compact;
            foreach (string res in ResolutionTokens)
                owner = owner.Replace(res, "", StringComparison.Ordinal);
            return true;
        }
        return false;
    }

    private static HashSet<string> Tokenize(string stem)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        for (int i = 0; i < stem.Length; i++)
        {
            char c = stem[i];
            if (!char.IsLetterOrDigit(c))
            {
                Flush();
                continue;
            }
            if (char.IsUpper(c) && sb.Length > 0 && char.IsLower(stem[i - 1])) Flush();
            sb.Append(char.ToLowerInvariant(c));
        }
        Flush();
        return tokens;

        void Flush()
        {
            if (sb.Length == 0) return;
            tokens.Add(sb.ToString());
            sb.Clear();
        }
    }

    private static string Compact(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static IEnumerable<string> EnumerateImages(string root, int maxDepth, int maxFiles)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        int count = 0;
        while (queue.Count > 0 && count < maxFiles)
        {
            var (dir, depth) = queue.Dequeue();
            string[] files;
            try { files = Directory.GetFiles(dir); } catch { continue; }
            foreach (string file in files)
            {
                if (!ImageExtensions.Contains(Path.GetExtension(file))) continue;
                count++;
                yield return file;
                if (count >= maxFiles) yield break;
            }
            if (depth >= maxDepth) continue;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { continue; }
            foreach (string sub in subs)
            {
                string name = Path.GetFileName(sub);
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    continue;
                queue.Enqueue((sub, depth + 1));
            }
        }
    }
}
