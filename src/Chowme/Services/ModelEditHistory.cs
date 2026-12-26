using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chowme.Core;

namespace Chowme.Services;

/// <summary>In-memory snapshot of the editable per-model state (maps, shader overrides, shading, hidden objects, shape keys).</summary>
public sealed class ModelSnapshot
{
    public Dictionary<int, MapOverrideConfig> NodeMaps { get; } = new();
    public Dictionary<int, MapOverrideConfig> MeshMaps { get; } = new();
    public Dictionary<int, ObjectShaderOverride> NodeShader { get; } = new();
    public Dictionary<int, ObjectShaderOverride> MeshShader { get; } = new();
    public Dictionary<int, int> NodeShading { get; } = new();
    public Dictionary<int, int> MeshShading { get; } = new();
    public HashSet<int> HiddenNodes { get; } = new();
    public HashSet<int> HiddenMeshes { get; } = new();
    public List<float[]> MorphWeights { get; } = new();
    public string Signature { get; internal set; } = "";

    internal static MapOverrideConfig CloneMap(MapOverrideConfig s) => new()
    {
        BaseColorMap = s.BaseColorMap,
        BaseColorCleared = s.BaseColorCleared,
        BaseColorScale = s.BaseColorScale,
        BaseColorTint = s.BaseColorTint,
        BaseColorTintEnabled = s.BaseColorTintEnabled,
        NormalMap = s.NormalMap,
        NormalCleared = s.NormalCleared,
        NormalScale = s.NormalScale,
        NormalOpenGL = s.NormalOpenGL,
        AoMap = s.AoMap,
        AoCleared = s.AoCleared,
        AoInvert = s.AoInvert,
        AoScale = s.AoScale,
        MetallicMap = s.MetallicMap,
        MetallicCleared = s.MetallicCleared,
        MetallicInvert = s.MetallicInvert,
        MetallicScale = s.MetallicScale,
        RoughnessMap = s.RoughnessMap,
        RoughnessCleared = s.RoughnessCleared,
        RoughnessInvert = s.RoughnessInvert,
        RoughnessScale = s.RoughnessScale,
        EmissiveMap = s.EmissiveMap,
        EmissiveCleared = s.EmissiveCleared,
        EmissiveScale = s.EmissiveScale,
        HeightMap = s.HeightMap,
        HeightScale = s.HeightScale,
        MatCapMap = s.MatCapMap,
        MatCapScale = s.MatCapScale,
        OutlineScale = s.OutlineScale,
        FaceMap = s.FaceMap,
        PatternMap = s.PatternMap
    };

    private static Dictionary<int, MapOverrideConfig> CloneMapDict(Dictionary<int, MapOverrideConfig> src)
    {
        var shared = new Dictionary<MapOverrideConfig, MapOverrideConfig>();
        var dst = new Dictionary<int, MapOverrideConfig>();
        foreach (var (key, cfg) in src)
        {
            if (!shared.TryGetValue(cfg, out var clone))
            {
                clone = CloneMap(cfg);
                shared[cfg] = clone;
            }
            dst[key] = clone;
        }
        return dst;
    }

    internal static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true, WriteIndented = true };

    internal static ObjectShaderOverride CloneShader(ObjectShaderOverride o) =>
        JsonSerializer.Deserialize<ObjectShaderOverride>(JsonSerializer.Serialize(o, JsonOpts), JsonOpts)!;

    private static Dictionary<int, ObjectShaderOverride> CloneShaderDict(Dictionary<int, ObjectShaderOverride> src)
    {
        var dst = new Dictionary<int, ObjectShaderOverride>();
        foreach (var (key, cfg) in src) dst[key] = CloneShader(cfg);
        return dst;
    }

    public static ModelSnapshot Capture(ModelScene scene)
    {
        var snap = new ModelSnapshot { Signature = ComputeSignature(scene) };
        foreach (var (k, v) in CloneMapDict(scene.NodeMaps)) snap.NodeMaps[k] = v;
        foreach (var (k, v) in CloneMapDict(scene.MeshMaps)) snap.MeshMaps[k] = v;
        foreach (var (k, v) in CloneShaderDict(scene.NodeShaderOverrides)) snap.NodeShader[k] = v;
        foreach (var (k, v) in CloneShaderDict(scene.MeshShaderOverrides)) snap.MeshShader[k] = v;
        foreach (var (k, v) in scene.NodeShading) snap.NodeShading[k] = v;
        foreach (var (k, v) in scene.MeshShading) snap.MeshShading[k] = v;
        foreach (int n in scene.HiddenNodes) snap.HiddenNodes.Add(n);
        foreach (int m in scene.HiddenMeshes) snap.HiddenMeshes.Add(m);
        foreach (var mesh in scene.Meshes)
            snap.MorphWeights.Add((float[])mesh.MorphWeights.Clone());
        return snap;
    }

    public void Apply(ModelScene scene)
    {
        var nodeMaps = CloneMapDict(NodeMaps);
        var meshMaps = CloneMapDict(MeshMaps);
        scene.NodeMaps.Clear();
        foreach (var (k, v) in nodeMaps) scene.NodeMaps[k] = v;
        scene.MeshMaps.Clear();
        foreach (var (k, v) in meshMaps) scene.MeshMaps[k] = v;
        scene.NodeShaderOverrides.Clear();
        foreach (var (k, v) in NodeShader) scene.NodeShaderOverrides[k] = CloneShader(v);
        scene.MeshShaderOverrides.Clear();
        foreach (var (k, v) in MeshShader) scene.MeshShaderOverrides[k] = CloneShader(v);
        scene.NodeShading.Clear();
        foreach (var (k, v) in NodeShading) scene.NodeShading[k] = v;
        scene.MeshShading.Clear();
        foreach (var (k, v) in MeshShading) scene.MeshShading[k] = v;
        scene.HiddenNodes.Clear();
        foreach (int n in HiddenNodes) scene.HiddenNodes.Add(n);
        scene.HiddenMeshes.Clear();
        foreach (int m in HiddenMeshes) scene.HiddenMeshes.Add(m);
        for (int i = 0; i < scene.Meshes.Count && i < MorphWeights.Count; i++)
        {
            var mesh = scene.Meshes[i];
            var weights = MorphWeights[i];
            if (mesh.MorphWeights.Length == weights.Length) Array.Copy(weights, mesh.MorphWeights, weights.Length);
        }
    }

    private static float ScaleHash(TextureData? t) => t == null ? 0f : 1f + (RuntimeHelpers.GetHashCode(t) % 997);

    private static float MapHash(MapOverrideConfig c) =>
        c.BaseColorScale * 3 + c.NormalScale * 5 + c.AoScale * 7 + c.MetallicScale * 11 + c.RoughnessScale * 13
        + c.EmissiveScale * 17 + c.HeightScale * 19 + c.MatCapScale * 23 + c.OutlineScale * 29
        + (c.BaseColorCleared ? 31 : 0) + (c.NormalCleared ? 37 : 0) + (c.AoCleared ? 41 : 0)
        + (c.MetallicCleared ? 43 : 0) + (c.RoughnessCleared ? 47 : 0) + (c.EmissiveCleared ? 53 : 0)
        + (c.AoInvert ? 59 : 0) + (c.MetallicInvert ? 61 : 0) + (c.RoughnessInvert ? 67 : 0)
        + (c.NormalOpenGL ? 0 : 71) + (c.BaseColorTintEnabled ? c.BaseColorTint.X * 73 + c.BaseColorTint.Y * 79 + c.BaseColorTint.Z * 83 : 0)
        + ScaleHash(c.BaseColorMap) + ScaleHash(c.NormalMap) * 3 + ScaleHash(c.AoMap) * 5 + ScaleHash(c.MetallicMap) * 7
        + ScaleHash(c.RoughnessMap) * 11 + ScaleHash(c.EmissiveMap) * 13 + ScaleHash(c.HeightMap) * 17
        + ScaleHash(c.MatCapMap) * 19 + ScaleHash(c.FaceMap) * 23 + ScaleHash(c.PatternMap) * 29;

    public static string ComputeSignature(ModelScene scene)
    {
        var sb = new StringBuilder();
        void AddMaps(string tag, Dictionary<int, MapOverrideConfig> d)
        {
            sb.Append(tag).Append('{');
            foreach (var (k, c) in d.OrderBy(p => p.Key))
                sb.Append(k).Append(':').Append(MapHash(c).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            sb.Append('}');
        }
        void AddShaders(string tag, Dictionary<int, ObjectShaderOverride> d)
        {
            sb.Append(tag).Append('{');
            foreach (var (k, c) in d.OrderBy(p => p.Key))
                sb.Append(k).Append(':').Append(JsonSerializer.Serialize(c, JsonOpts)).Append(';');
            sb.Append('}');
        }
        void AddInts(string tag, Dictionary<int, int> d)
        {
            sb.Append(tag).Append('{');
            foreach (var (k, v) in d.OrderBy(p => p.Key)) sb.Append(k).Append(':').Append(v).Append(';');
            sb.Append('}');
        }
        AddMaps("nm", scene.NodeMaps);
        AddMaps("mm", scene.MeshMaps);
        AddShaders("ns", scene.NodeShaderOverrides);
        AddShaders("ms", scene.MeshShaderOverrides);
        AddInts("nsh", scene.NodeShading);
        AddInts("msh", scene.MeshShading);
        sb.Append("hn{").Append(string.Join(",", scene.HiddenNodes.OrderBy(v => v))).Append('}');
        sb.Append("hm{").Append(string.Join(",", scene.HiddenMeshes.OrderBy(v => v))).Append('}');
        sb.Append("mw{");
        foreach (var mesh in scene.Meshes)
            sb.Append(string.Join(",", mesh.MorphWeights.Select(w => w.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))).Append(';');
        sb.Append('}');
        return sb.ToString();
    }
}

/// <summary>Debounced undo/redo history for model edits. Consecutive changes within 0.45 s merge into one step.</summary>
public sealed class ModelHistory
{
    private const int MaxSteps = 50;
    private const long CoalesceMs = 450;
    private ModelScene? _scene;
    private ModelSnapshot _current = new();
    private readonly List<ModelSnapshot> _undo = new();
    private readonly List<ModelSnapshot> _redo = new();
    private long _lastObserveTicks;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Reset(ModelScene scene)
    {
        _scene = scene;
        _current = ModelSnapshot.Capture(scene);
        _undo.Clear();
        _redo.Clear();
        _lastObserveTicks = 0;
    }

    /// <summary>Checks the scene for changes since the last observation and records an undo step when needed.</summary>
    public void Observe(ModelScene? scene)
    {
        if (scene == null) return;
        if (!ReferenceEquals(scene, _scene)) { Reset(scene); return; }
        string sig = ModelSnapshot.ComputeSignature(scene);
        if (sig == _current.Signature) return;
        long now = Environment.TickCount64;
        if (_lastObserveTicks == 0 || now - _lastObserveTicks > CoalesceMs)
        {
            _undo.Add(_current);
            if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
            _redo.Clear();
        }
        _current = ModelSnapshot.Capture(scene);
        _lastObserveTicks = now;
    }

    public ModelSnapshot? Undo(ModelScene scene)
    {
        Observe(scene);
        if (!ReferenceEquals(scene, _scene) || _undo.Count == 0) return null;
        _redo.Add(_current);
        var target = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        target.Apply(scene);
        _current = ModelSnapshot.Capture(scene);
        _lastObserveTicks = 0;
        return _current;
    }

    public ModelSnapshot? Redo(ModelScene scene)
    {
        if (!ReferenceEquals(scene, _scene) || _redo.Count == 0) return null;
        _undo.Add(_current);
        var target = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        target.Apply(scene);
        _current = ModelSnapshot.Capture(scene);
        _lastObserveTicks = 0;
        return _current;
    }
}

/// <summary>Saves and restores per-model presets (maps, shader overrides, shading, hidden objects, shape keys) under %APPDATA%\Chowme\presets.</summary>
public static class ModelPresetStore
{
    private static string PresetDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme", "presets");

    private static string PresetPath(ModelScene scene)
    {
        string source = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
        string name = Path.GetFileNameWithoutExtension(source);
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        if (name.Length > 40) name = name[..40];
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant()));
        string tag = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        return Path.Combine(PresetDirectory, $"{name}_{tag}.json");
    }

    private sealed class MapPreset
    {
        public bool BaseColorCleared { get; set; }
        public float BaseColorScale { get; set; } = 1f;
        public Vector3 BaseColorTint { get; set; } = Vector3.One;
        public bool BaseColorTintEnabled { get; set; } = true;
        public bool NormalCleared { get; set; }
        public float NormalScale { get; set; } = 1f;
        public bool NormalOpenGL { get; set; } = true;
        public bool AoCleared { get; set; }
        public bool AoInvert { get; set; }
        public float AoScale { get; set; } = 1f;
        public bool MetallicCleared { get; set; }
        public bool MetallicInvert { get; set; }
        public float MetallicScale { get; set; } = 1f;
        public bool RoughnessCleared { get; set; }
        public bool RoughnessInvert { get; set; }
        public float RoughnessScale { get; set; } = 1f;
        public bool EmissiveCleared { get; set; }
        public float EmissiveScale { get; set; } = 1f;
        public float HeightScale { get; set; } = 1f;
        public float MatCapScale { get; set; } = 1f;
        public float OutlineScale { get; set; } = 1f;
        public string? BaseColorMap { get; set; }
        public string? NormalMap { get; set; }
        public string? AoMap { get; set; }
        public string? MetallicMap { get; set; }
        public string? RoughnessMap { get; set; }
        public string? EmissiveMap { get; set; }
        public string? HeightMap { get; set; }
        public string? MatCapMap { get; set; }
        public string? FaceMap { get; set; }
        public string? PatternMap { get; set; }

        public static MapPreset From(MapOverrideConfig c) => new()
        {
            BaseColorCleared = c.BaseColorCleared, BaseColorScale = c.BaseColorScale, BaseColorTint = c.BaseColorTint,
            BaseColorTintEnabled = c.BaseColorTintEnabled, NormalCleared = c.NormalCleared, NormalScale = c.NormalScale,
            NormalOpenGL = c.NormalOpenGL, AoCleared = c.AoCleared, AoInvert = c.AoInvert, AoScale = c.AoScale,
            MetallicCleared = c.MetallicCleared, MetallicInvert = c.MetallicInvert, MetallicScale = c.MetallicScale,
            RoughnessCleared = c.RoughnessCleared, RoughnessInvert = c.RoughnessInvert, RoughnessScale = c.RoughnessScale,
            EmissiveCleared = c.EmissiveCleared, EmissiveScale = c.EmissiveScale, HeightScale = c.HeightScale,
            MatCapScale = c.MatCapScale, OutlineScale = c.OutlineScale,
            BaseColorMap = c.BaseColorMap?.SourcePath, NormalMap = c.NormalMap?.SourcePath, AoMap = c.AoMap?.SourcePath,
            MetallicMap = c.MetallicMap?.SourcePath, RoughnessMap = c.RoughnessMap?.SourcePath,
            EmissiveMap = c.EmissiveMap?.SourcePath, HeightMap = c.HeightMap?.SourcePath,
            MatCapMap = c.MatCapMap?.SourcePath, FaceMap = c.FaceMap?.SourcePath, PatternMap = c.PatternMap?.SourcePath
        };

        public MapOverrideConfig ToConfig()
        {
            static TextureData? Tex(string? path)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                try { return TextureDecoder.TryDecode(File.ReadAllBytes(path), Path.GetFileName(path), path, null); }
                catch { return null; }
            }
            return new MapOverrideConfig
            {
                BaseColorCleared = BaseColorCleared, BaseColorScale = BaseColorScale, BaseColorTint = BaseColorTint,
                BaseColorTintEnabled = BaseColorTintEnabled, NormalCleared = NormalCleared, NormalScale = NormalScale,
                NormalOpenGL = NormalOpenGL, AoCleared = AoCleared, AoInvert = AoInvert, AoScale = AoScale,
                MetallicCleared = MetallicCleared, MetallicInvert = MetallicInvert, MetallicScale = MetallicScale,
                RoughnessCleared = RoughnessCleared, RoughnessInvert = RoughnessInvert, RoughnessScale = RoughnessScale,
                EmissiveCleared = EmissiveCleared, EmissiveScale = EmissiveScale, HeightScale = HeightScale,
                MatCapScale = MatCapScale, OutlineScale = OutlineScale,
                BaseColorMap = Tex(BaseColorMap), NormalMap = Tex(NormalMap), AoMap = Tex(AoMap),
                MetallicMap = Tex(MetallicMap), RoughnessMap = Tex(RoughnessMap), EmissiveMap = Tex(EmissiveMap),
                HeightMap = Tex(HeightMap), MatCapMap = Tex(MatCapMap), FaceMap = Tex(FaceMap), PatternMap = Tex(PatternMap)
            };
        }
    }

    private sealed class Preset
    {
        public Dictionary<int, MapPreset> NodeMaps { get; set; } = new();
        public Dictionary<int, MapPreset> MeshMaps { get; set; } = new();
        public Dictionary<int, ObjectShaderOverride> NodeShader { get; set; } = new();
        public Dictionary<int, ObjectShaderOverride> MeshShader { get; set; } = new();
        public Dictionary<int, int> NodeShading { get; set; } = new();
        public Dictionary<int, int> MeshShading { get; set; } = new();
        public List<int> HiddenNodes { get; set; } = new();
        public List<int> HiddenMeshes { get; set; } = new();
        public List<float[]> MorphWeights { get; set; } = new();
        public List<string> CollapsedMaterials { get; set; } = new();
    }

    public static bool Save(ModelScene scene)
    {
        try
        {
            var preset = new Preset();
            foreach (var (k, c) in scene.NodeMaps) preset.NodeMaps[k] = MapPreset.From(c);
            foreach (var (k, c) in scene.MeshMaps) preset.MeshMaps[k] = MapPreset.From(c);
            foreach (var (k, c) in scene.NodeShaderOverrides) preset.NodeShader[k] = ModelSnapshot.CloneShader(c);
            foreach (var (k, c) in scene.MeshShaderOverrides) preset.MeshShader[k] = ModelSnapshot.CloneShader(c);
            foreach (var (k, v) in scene.NodeShading) preset.NodeShading[k] = v;
            foreach (var (k, v) in scene.MeshShading) preset.MeshShading[k] = v;
            preset.HiddenNodes.AddRange(scene.HiddenNodes);
            preset.HiddenMeshes.AddRange(scene.HiddenMeshes);
            foreach (var mesh in scene.Meshes) preset.MorphWeights.Add((float[])mesh.MorphWeights.Clone());
            preset.CollapsedMaterials.AddRange(scene.CollapsedMaterials);
            Directory.CreateDirectory(PresetDirectory);
            File.WriteAllText(PresetPath(scene), JsonSerializer.Serialize(preset, ModelSnapshot.JsonOpts));
            return true;
        }
        catch { return false; }
    }

    public static bool Load(ModelScene scene)
    {
        try
        {
            string path = PresetPath(scene);
            if (!File.Exists(path)) return false;
            var preset = JsonSerializer.Deserialize<Preset>(File.ReadAllText(path), ModelSnapshot.JsonOpts);
            if (preset == null) return false;
            scene.NodeMaps.Clear();
            foreach (var (k, c) in preset.NodeMaps) scene.NodeMaps[k] = c.ToConfig();
            scene.MeshMaps.Clear();
            foreach (var (k, c) in preset.MeshMaps) scene.MeshMaps[k] = c.ToConfig();
            scene.NodeShaderOverrides.Clear();
            foreach (var (k, c) in preset.NodeShader) scene.NodeShaderOverrides[k] = c;
            scene.MeshShaderOverrides.Clear();
            foreach (var (k, c) in preset.MeshShader) scene.MeshShaderOverrides[k] = c;
            scene.NodeShading.Clear();
            foreach (var (k, v) in preset.NodeShading) scene.NodeShading[k] = v;
            scene.MeshShading.Clear();
            foreach (var (k, v) in preset.MeshShading) scene.MeshShading[k] = v;
            scene.HiddenNodes.Clear();
            foreach (int n in preset.HiddenNodes) scene.HiddenNodes.Add(n);
            scene.HiddenMeshes.Clear();
            foreach (int m in preset.HiddenMeshes) scene.HiddenMeshes.Add(m);
            for (int i = 0; i < scene.Meshes.Count && i < preset.MorphWeights.Count; i++)
            {
                var mesh = scene.Meshes[i];
                var weights = preset.MorphWeights[i];
                if (mesh.MorphWeights.Length == weights.Length) Array.Copy(weights, mesh.MorphWeights, weights.Length);
            }
            scene.CollapsedMaterials.Clear();
            foreach (string name in preset.CollapsedMaterials) scene.CollapsedMaterials.Add(name);
            return true;
        }
        catch { return false; }
    }
}

/// <summary>Saved onion-skin settings for one model.</summary>
public sealed class OnionSettingsSnapshot
{
    public bool Enabled { get; set; }
    public string PastColor { get; set; } = "#FF525C";
    public string FutureColor { get; set; } = "#52A6FF";
    public double Opacity { get; set; } = 0.45;
    public int Frames { get; set; } = 1;
    public int OffsetFrames { get; set; } = 2;
    public string OffsetUnit { get; set; } = "frames";
    public double OffsetSeconds { get; set; } = 0.1;
    public double OffsetDistance { get; set; } = 0.0;
    public bool OnlyWhenPaused { get; set; }
    public bool HideWhenLooping { get; set; }
    public bool ReferenceEnabled { get; set; }
    public double ReferenceTime { get; set; }
    public string ReferenceColor { get; set; } = "#8CF28C";
    public bool Silhouette { get; set; }
}

/// <summary>Stores and restores the onion-skin profile per model under %APPDATA%\Chowme\onion-profiles.</summary>
public static class OnionProfileStore
{
    private static string DirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme", "onion-profiles");

    private static string ProfilePath(ModelScene scene)
    {
        string source = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
        string name = Path.GetFileNameWithoutExtension(source);
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        if (name.Length > 40) name = name[..40];
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant()));
        string tag = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        return Path.Combine(DirectoryPath, $"{name}_{tag}.json");
    }

    public static void Save(ModelScene scene, OnionSettingsSnapshot profile)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(ProfilePath(scene), JsonSerializer.Serialize(profile));
        }
        catch { /* best effort */ }
    }

    public static OnionSettingsSnapshot? Load(ModelScene scene)
    {
        try
        {
            string path = ProfilePath(scene);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<OnionSettingsSnapshot>(File.ReadAllText(path));
        }
        catch { return null; }
    }
}
