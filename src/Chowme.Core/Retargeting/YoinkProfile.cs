using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chowme.Core;

/// <summary>Node names used by one humanoid bone in a Yoink mapping profile.</summary>
public sealed class YoinkBoneMapping
{
    public string Target { get; set; } = "";
    public string Source { get; set; } = "";
    /// <summary>Optional bones may be absent from a model without a missing-bone warning.</summary>
    public bool Optional { get; set; }
}

/// <summary>One animation created in Yoink and saved inside a full profile.</summary>
public sealed class YoinkProfileAnimation
{
    public string Name { get; set; } = "";
    public bool Loop { get; set; } = true;
    public AnimationAutosave.ClipDto? Clip { get; set; }
    public string RawJson { get; set; } = "";

    public static YoinkProfileAnimation FromAnimation(AnimationData anim) => new()
    {
        Name = anim.Name,
        Loop = anim.Loop,
        RawJson = AnimationAutosave.Serialize(anim)
    };

    public AnimationData? ToAnimation()
    {
        var anim = AnimationAutosave.Deserialize(RawJson);
        if (anim == null) return null;
        if (!string.IsNullOrWhiteSpace(Name)) anim.Name = Name;
        anim.Loop = Loop;
        return anim;
    }
}

/// <summary>Bones the profile could not map and extra humanoid bones found in the models.</summary>
public sealed class YoinkProfileApplyResult
{
    public int TargetMapped { get; set; }
    public int SourceMapped { get; set; }
    public int Pairs { get; set; }
    public List<string> MissingTarget { get; } = new();
    public List<string> MissingSource { get; } = new();
    public List<string> MissingOptionalTarget { get; } = new();
    public List<string> MissingOptionalSource { get; } = new();
    public List<string> ExtraTarget { get; } = new();
    public List<string> ExtraSource { get; } = new();
    public int MissingCount => MissingTarget.Count + MissingSource.Count;
    public int MissingOptionalCount => MissingOptionalTarget.Count + MissingOptionalSource.Count;
    public int ExtraCount => ExtraTarget.Count + ExtraSource.Count;
    public bool HasDifferences => MissingCount > 0 || MissingOptionalCount > 0 || ExtraCount > 0;
}

/// <summary>
/// Reusable bone mapping profile for the Yoink window. Node indices are not stored: each bone keeps
/// the target and source node names, so the profile can be applied to other models that use the same rig names.
/// </summary>
public sealed class YoinkProfile
{
    /// <summary>Profile format version: version 2 adds Optional bones and version checks. Version 1 files still load.</summary>
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; } = "";
    public string TargetModel { get; set; } = "";
    public string SourceModel { get; set; } = "";
    public Dictionary<string, YoinkBoneMapping> Bones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Hand items (file or template, parent bone and local transform) saved with the profile.</summary>
    public List<HandItemConfig> HandItems { get; set; } = new();
    /// <summary>Added animations created in Yoink (pose, empty, blend, join) saved with the profile.</summary>
    public List<YoinkProfileAnimation> AddedAnimations { get; set; } = new();

    /// <summary>True when the file was written by a newer app version than this one.</summary>
    [JsonIgnore]
    public bool VersionTooNew { get; set; }

    /// <summary>Finger bones are optional because many rigs do not have them.</summary>
    public static bool IsOptionalBone(HumanBoneId id) =>
        id >= HumanBoneId.LeftThumbProximal && id <= HumanBoneId.RightLittleDistal;

    public static YoinkProfile FromMapping(
        ModelScene? target,
        ModelScene? source,
        IReadOnlyDictionary<HumanBoneId, int> targetMap,
        IReadOnlyDictionary<HumanBoneId, int> sourceMap)
    {
        var profile = new YoinkProfile
        {
            Version = CurrentVersion,
            TargetModel = target?.FileName ?? "",
            SourceModel = source?.FileName ?? ""
        };
        foreach (var def in HumanoidRigDetector.AllBones)
        {
            string targetName = NodeName(target, targetMap.GetValueOrDefault(def.Id, -1));
            string sourceName = NodeName(source, sourceMap.GetValueOrDefault(def.Id, -1));
            if (targetName.Length == 0 && sourceName.Length == 0) continue;
            profile.Bones[def.Id.ToString()] = new YoinkBoneMapping
            {
                Target = targetName,
                Source = sourceName,
                Optional = IsOptionalBone(def.Id)
            };
        }
        return profile;
    }

    /// <summary>Replaces both mappings with the profile contents resolved by node name. Returns the number of bones mapped on both sides.</summary>
    public int Apply(
        ModelScene? target,
        ModelScene? source,
        Dictionary<HumanBoneId, int> targetMap,
        Dictionary<HumanBoneId, int> sourceMap)
        => ApplyWithReport(target, source, targetMap, sourceMap).Pairs;

    /// <summary>Replaces both mappings and reports missing required bones, missing optional bones and extra model bones.</summary>
    public YoinkProfileApplyResult ApplyWithReport(
        ModelScene? target,
        ModelScene? source,
        Dictionary<HumanBoneId, int> targetMap,
        Dictionary<HumanBoneId, int> sourceMap)
    {
        targetMap.Clear();
        sourceMap.Clear();
        var result = new YoinkProfileApplyResult();
        if (target != null) ApplySide(target, targetMap, isTarget: true, result);
        if (source != null) ApplySide(source, sourceMap, isTarget: false, result);
        result.Pairs = CountPairs(targetMap, sourceMap);
        return result;
    }

    /// <summary>Replaces only the target mapping with the profile target names.</summary>
    public YoinkProfileApplyResult ApplyToTarget(ModelScene target, Dictionary<HumanBoneId, int> targetMap)
    {
        targetMap.Clear();
        var result = new YoinkProfileApplyResult();
        ApplySide(target, targetMap, isTarget: true, result);
        return result;
    }

    /// <summary>Replaces only the source mapping with the profile source names.</summary>
    public YoinkProfileApplyResult ApplyToSource(ModelScene source, Dictionary<HumanBoneId, int> sourceMap)
    {
        sourceMap.Clear();
        var result = new YoinkProfileApplyResult();
        ApplySide(source, sourceMap, isTarget: false, result);
        return result;
    }

    public static int CountPairs(IReadOnlyDictionary<HumanBoneId, int> targetMap, IReadOnlyDictionary<HumanBoneId, int> sourceMap)
    {
        int pairs = 0;
        foreach (var id in Enum.GetValues<HumanBoneId>())
            if (targetMap.ContainsKey(id) && sourceMap.ContainsKey(id)) pairs++;
        return pairs;
    }

    private void ApplySide(ModelScene scene, Dictionary<HumanBoneId, int> map, bool isTarget, YoinkProfileApplyResult result)
    {
        if (Bones == null) return;
        foreach (var (key, mapping) in Bones)
        {
            if (mapping == null || !Enum.TryParse<HumanBoneId>(key, ignoreCase: true, out var bone)) continue;
            string nodeName = isTarget ? mapping.Target : mapping.Source;
            if (string.IsNullOrWhiteSpace(nodeName)) continue;
            int index = FindNode(scene, nodeName);
            if (index >= 0)
            {
                map[bone] = index;
                if (isTarget) result.TargetMapped++;
                else result.SourceMapped++;
            }
            else if (isTarget)
            {
                (mapping.Optional ? result.MissingOptionalTarget : result.MissingTarget).Add(nodeName);
            }
            else
            {
                (mapping.Optional ? result.MissingOptionalSource : result.MissingSource).Add(nodeName);
            }
        }
        // Humanoid bones detected in the model that the profile does not map are extra bones.
        foreach (var (bone, node) in HumanoidRigDetector.Detect(scene))
        {
            if (map.ContainsKey(bone)) continue;
            string name = NodeName(scene, node);
            if (name.Length == 0) continue;
            (isTarget ? result.ExtraTarget : result.ExtraSource).Add(name);
        }
    }

    public void Save(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static YoinkProfile? Load(string path)
    {
        try
        {
            string text = File.ReadAllText(path);
            var profile = JsonSerializer.Deserialize<YoinkProfile>(text);
            if (profile == null || profile.Bones == null) return null;
            // Profiles saved before versioning have no Version property: treat them as version 1.
            if (!HasVersionProperty(text)) profile.Version = 1;
            if (profile.Version < 1) return null;
            profile.VersionTooNew = profile.Version > CurrentVersion;
            profile.Bones = new Dictionary<string, YoinkBoneMapping>(profile.Bones, StringComparer.OrdinalIgnoreCase);
            return profile;
        }
        catch
        {
            return null;
        }
    }

    private static bool HasVersionProperty(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var prop in doc.RootElement.EnumerateObject())
                if (string.Equals(prop.Name, "Version", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Name to show in messages: stored name, or the file name without the ".yoink.json" / ".json" suffix.</summary>
    public string DisplayName(string path)
    {
        if (!string.IsNullOrWhiteSpace(Name)) return Name;
        string name = Path.GetFileName(path);
        if (name.EndsWith(".yoink.json", StringComparison.OrdinalIgnoreCase)) name = name[..^".yoink.json".Length];
        else if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name = name[..^".json".Length];
        return name;
    }

    private static string NodeName(ModelScene? scene, int index) =>
        scene != null && index >= 0 && index < scene.Nodes.Count ? scene.Nodes[index].Name ?? "" : "";

    private static int FindNode(ModelScene? scene, string? name)
    {
        if (scene == null || string.IsNullOrWhiteSpace(name)) return -1;
        for (int i = 1; i < scene.Nodes.Count; i++) // node 0 is the model root
            if (string.Equals(scene.Nodes[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// <summary>One recently used profile, stored in the profile index.</summary>
public sealed class YoinkProfileIndexEntry
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string TargetModel { get; set; } = "";
    public string SourceModel { get; set; } = "";
    public DateTime LastUsedUtc { get; set; }
}

/// <summary>
/// Index of recently used profiles (kept next to the user settings). It also finds the profile that matches
/// a loaded target and/or source model by file name so the mapping can be applied automatically.
/// </summary>
public static class YoinkProfileStore
{
    public const int MaxEntries = 20;

    public static List<YoinkProfileIndexEntry> LoadIndex(string indexPath)
    {
        try
        {
            if (!File.Exists(indexPath)) return new List<YoinkProfileIndexEntry>();
            var entries = JsonSerializer.Deserialize<List<YoinkProfileIndexEntry>>(File.ReadAllText(indexPath));
            if (entries == null) return new List<YoinkProfileIndexEntry>();
            entries.RemoveAll(e => e == null || string.IsNullOrWhiteSpace(e.Path));
            return entries;
        }
        catch
        {
            return new List<YoinkProfileIndexEntry>();
        }
    }

    public static void SaveIndex(string indexPath, List<YoinkProfileIndexEntry> entries)
    {
        try
        {
            string? directory = Path.GetDirectoryName(indexPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(indexPath, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            /* recent profiles are best effort */
        }
    }

    /// <summary>Adds or updates a profile in the index and moves it to the top of the recent list.</summary>
    public static void Remember(string indexPath, string profilePath, YoinkProfile? profile = null)
    {
        try
        {
            string fullPath = Path.GetFullPath(profilePath);
            var entries = LoadIndex(indexPath);
            entries.RemoveAll(e => SamePath(e.Path, fullPath));
            entries.RemoveAll(e => !File.Exists(e.Path));
            profile ??= YoinkProfile.Load(fullPath);
            var entry = new YoinkProfileIndexEntry
            {
                Path = fullPath,
                LastUsedUtc = DateTime.UtcNow
            };
            if (profile != null)
            {
                entry.Name = profile.DisplayName(fullPath);
                entry.TargetModel = profile.TargetModel ?? "";
                entry.SourceModel = profile.SourceModel ?? "";
            }
            else
            {
                entry.Name = Path.GetFileNameWithoutExtension(fullPath);
            }
            entries.Insert(0, entry);
            if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            SaveIndex(indexPath, entries);
        }
        catch
        {
            /* recent profiles are best effort */
        }
    }

    /// <summary>Existing profiles ordered from most to least recently used.</summary>
    public static List<YoinkProfileIndexEntry> Recent(string indexPath, int max = 8)
    {
        var entries = LoadIndex(indexPath)
            .Where(e => File.Exists(e.Path))
            .OrderByDescending(e => e.LastUsedUtc)
            .ToList();
        if (max >= 0 && entries.Count > max) entries.RemoveRange(max, entries.Count - max);
        return entries;
    }

    /// <summary>Best profile for the loaded models: a target+source match wins over a single-side match; ties go to the most recent.</summary>
    public static YoinkProfileIndexEntry? FindForRig(string indexPath, string? targetFileName, string? sourceFileName)
    {
        YoinkProfileIndexEntry? best = null;
        int bestScore = 0;
        foreach (var entry in Recent(indexPath, 200))
        {
            bool targetMatch = MatchesModel(entry.TargetModel, targetFileName);
            bool sourceMatch = MatchesModel(entry.SourceModel, sourceFileName);
            if (!targetMatch && !sourceMatch) continue;
            int score = (targetMatch ? 1 : 0) + (sourceMatch ? 1 : 0);
            if (score > bestScore)
            {
                best = entry;
                bestScore = score;
                if (score == 2) break; // ordered by most recent
            }
        }
        return best;
    }

    /// <summary>True when a model stored in a profile has the same file name (or base name) as the given file.</summary>
    public static bool MatchesModel(string? profileModel, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(profileModel) || string.IsNullOrWhiteSpace(fileName)) return false;
        string a = Path.GetFileName(profileModel.Trim());
        string b = Path.GetFileName(fileName.Trim());
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(Path.GetFileNameWithoutExtension(a), Path.GetFileNameWithoutExtension(b), StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
