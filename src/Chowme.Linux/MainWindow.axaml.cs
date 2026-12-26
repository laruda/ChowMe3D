using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Vector = Avalonia.Vector;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rgba32 = SixLabors.ImageSharp.PixelFormats.Rgba32;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Chowme.Core;
using Chowme.Linux.Controls;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme.Linux;

/// <summary>One visible row of the flattened hierarchy list.</summary>
public sealed class HierarchyRow
{
    public string Glyph { get; init; } = "";
    public string Label { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool HasChildren { get; init; }
    public Thickness Indent { get; init; }
    public SceneTreeNode Node { get; init; } = null!;
}

public partial class MainWindow : Window
{
    private sealed class RecentEntry
    {
        public string Path { get; init; } = "";
        public override string ToString() => System.IO.Path.GetFileName(Path);
    }

    private sealed class LinuxSettings
    {
        public string Shading { get; set; } = "pbr";
        public bool ShowGrid { get; set; } = true;
        public bool Wireframe { get; set; }
        public bool Shadows { get; set; } = true;
        public bool FaceOrientation { get; set; }
        public bool DoubleSided { get; set; } = true;
        public bool MatCap { get; set; }
        public string MatCapPreset { get; set; } = "neutral";
        public bool Parallax { get; set; }
        public bool Tessellation { get; set; }
        public bool OnionEnabled { get; set; }
        public bool OnionOnlyWhenPaused { get; set; }
        public bool OnionHideWhenLooping { get; set; }
        public bool OnionReferenceEnabled { get; set; }
        public double OnionReferenceTime { get; set; }
        public bool OnionSilhouette { get; set; }
        public string OnionReferenceColor { get; set; } = "#8CF28C";
        public bool AutoReloadModels { get; set; } = true;
        public Dictionary<string, string> Shortcuts { get; set; } = new();
        public Dictionary<string, List<string>> CollapsedMaterials { get; set; } = new();
        public Dictionary<string, JsonElement> SceneLook { get; set; } = new();
        public string OnionPastColor { get; set; } = "#FF525C";
        public string OnionFutureColor { get; set; } = "#52A6FF";
        public int OnionFrames { get; set; } = 1;
        public int OnionOffsetFrames { get; set; } = 2;
        public string OnionOffsetUnit { get; set; } = "frames";
        public double OnionOffsetSeconds { get; set; } = 0.1;
        public double OnionOffsetDistance { get; set; } = 0.0;
        public double OnionOpacity { get; set; } = 0.45;
        public string QualityProfile { get; set; } = "high";
        public bool CustomShadows { get; set; } = true;
        public int CustomTessellation { get; set; } = 2;
        public string CustomCompression { get; set; } = "rgba";
        public double FlyLookSensitivity { get; set; } = 0.5;
        public bool FlyInvertY { get; set; }
        public bool FlySmoothing { get; set; } = true;
        public bool ShowPerfOverlay { get; set; }
        public bool SyncCamera { get; set; } = true;
        public bool SyncAnim { get; set; } = true;
        public string Language { get; set; } = "es";
    }

    private sealed class UnixOnionProfile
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
    }

    private sealed class LinuxSnapshot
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
        public bool OnionEnabled { get; set; }
        public string OnionPastColor { get; set; } = "#FF525C";
        public string OnionFutureColor { get; set; } = "#52A6FF";
        public double OnionOpacity { get; set; } = 0.45;
        public int OnionFrames { get; set; } = 1;
        public int OnionOffsetFrames { get; set; } = 2;
        public string OnionOffsetUnit { get; set; } = "frames";
        public double OnionOffsetSeconds { get; set; } = 0.1;
        public double OnionOffsetDistance { get; set; } = 0.0;
        public bool OnionOnlyWhenPaused { get; set; }
        public bool OnionHideWhenLooping { get; set; }
        public string Signature { get; set; } = "";

        private static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true };

        private static MapOverrideConfig CloneMap(MapOverrideConfig s) => new()
        {
            BaseColorMap = s.BaseColorMap, BaseColorCleared = s.BaseColorCleared, BaseColorScale = s.BaseColorScale,
            BaseColorTint = s.BaseColorTint, BaseColorTintEnabled = s.BaseColorTintEnabled,
            NormalMap = s.NormalMap, NormalCleared = s.NormalCleared, NormalScale = s.NormalScale, NormalOpenGL = s.NormalOpenGL,
            AoMap = s.AoMap, AoCleared = s.AoCleared, AoInvert = s.AoInvert, AoScale = s.AoScale,
            MetallicMap = s.MetallicMap, MetallicCleared = s.MetallicCleared, MetallicInvert = s.MetallicInvert, MetallicScale = s.MetallicScale,
            RoughnessMap = s.RoughnessMap, RoughnessCleared = s.RoughnessCleared, RoughnessInvert = s.RoughnessInvert, RoughnessScale = s.RoughnessScale,
            EmissiveMap = s.EmissiveMap, EmissiveCleared = s.EmissiveCleared, EmissiveScale = s.EmissiveScale,
            HeightMap = s.HeightMap, HeightScale = s.HeightScale, MatCapMap = s.MatCapMap, MatCapScale = s.MatCapScale,
            OutlineScale = s.OutlineScale, FaceMap = s.FaceMap, PatternMap = s.PatternMap
        };

        private static Dictionary<int, MapOverrideConfig> CloneMaps(Dictionary<int, MapOverrideConfig> src)
        {
            var shared = new Dictionary<MapOverrideConfig, MapOverrideConfig>();
            var dst = new Dictionary<int, MapOverrideConfig>();
            foreach (var (key, cfg) in src)
            {
                if (!shared.TryGetValue(cfg, out var clone)) { clone = CloneMap(cfg); shared[cfg] = clone; }
                dst[key] = clone;
            }
            return dst;
        }

        private static ObjectShaderOverride CloneShader(ObjectShaderOverride o) =>
            JsonSerializer.Deserialize<ObjectShaderOverride>(JsonSerializer.Serialize(o, JsonOpts), JsonOpts)!;

        public static LinuxSnapshot Capture(ModelScene scene, LinuxSettings s)
        {
            var snap = new LinuxSnapshot
            {
                OnionEnabled = s.OnionEnabled, OnionPastColor = s.OnionPastColor, OnionFutureColor = s.OnionFutureColor,
                OnionOpacity = s.OnionOpacity, OnionFrames = s.OnionFrames, OnionOffsetFrames = s.OnionOffsetFrames,
                OnionOffsetUnit = s.OnionOffsetUnit, OnionOffsetSeconds = s.OnionOffsetSeconds,
                OnionOffsetDistance = s.OnionOffsetDistance,
                OnionOnlyWhenPaused = s.OnionOnlyWhenPaused, OnionHideWhenLooping = s.OnionHideWhenLooping,
                Signature = ComputeSignature(scene, s)
            };
            foreach (var (k, v) in CloneMaps(scene.NodeMaps)) snap.NodeMaps[k] = v;
            foreach (var (k, v) in CloneMaps(scene.MeshMaps)) snap.MeshMaps[k] = v;
            foreach (var (k, v) in scene.NodeShaderOverrides) snap.NodeShader[k] = CloneShader(v);
            foreach (var (k, v) in scene.MeshShaderOverrides) snap.MeshShader[k] = CloneShader(v);
            foreach (var (k, v) in scene.NodeShading) snap.NodeShading[k] = v;
            foreach (var (k, v) in scene.MeshShading) snap.MeshShading[k] = v;
            foreach (int n in scene.HiddenNodes) snap.HiddenNodes.Add(n);
            foreach (int m in scene.HiddenMeshes) snap.HiddenMeshes.Add(m);
            foreach (var mesh in scene.Meshes) snap.MorphWeights.Add((float[])mesh.MorphWeights.Clone());
            return snap;
        }

        public void Apply(ModelScene scene, LinuxSettings s)
        {
            var nodeMaps = CloneMaps(NodeMaps);
            var meshMaps = CloneMaps(MeshMaps);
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
            s.OnionEnabled = OnionEnabled;
            s.OnionPastColor = OnionPastColor;
            s.OnionFutureColor = OnionFutureColor;
            s.OnionOpacity = OnionOpacity;
            s.OnionFrames = OnionFrames;
            s.OnionOffsetFrames = OnionOffsetFrames;
            s.OnionOffsetUnit = OnionOffsetUnit;
            s.OnionOffsetSeconds = OnionOffsetSeconds;
            s.OnionOffsetDistance = OnionOffsetDistance;
            s.OnionOnlyWhenPaused = OnionOnlyWhenPaused;
            s.OnionHideWhenLooping = OnionHideWhenLooping;
        }

        public static string ComputeSignature(ModelScene scene, LinuxSettings s)
        {
            var sb = new StringBuilder();
            sb.Append("on:").Append(s.OnionEnabled ? 1 : 0).Append(':').Append(s.OnionPastColor).Append(':').Append(s.OnionFutureColor)
              .Append(':').Append(s.OnionOpacity.ToString("R", CultureInfo.InvariantCulture))
              .Append(':').Append(s.OnionFrames).Append(':').Append(s.OnionOffsetFrames).Append(':').Append(s.OnionOffsetUnit)
              .Append(':').Append(s.OnionOffsetSeconds.ToString("R", CultureInfo.InvariantCulture))
              .Append(':').Append(s.OnionOffsetDistance.ToString("R", CultureInfo.InvariantCulture))
              .Append(':').Append(s.OnionOnlyWhenPaused ? 1 : 0).Append(':').Append(s.OnionHideWhenLooping ? 1 : 0).Append(';');
            void AddMaps(string tag, Dictionary<int, MapOverrideConfig> d)
            {
                foreach (var (k, c) in d.OrderBy(p => p.Key))
                    sb.Append(tag).Append(k).Append(':').Append(c.BaseColorScale).Append(',').Append(c.NormalScale).Append(',')
                      .Append(c.AoScale).Append(',').Append(c.MetallicScale).Append(',').Append(c.RoughnessScale).Append(',')
                      .Append(c.EmissiveScale).Append(',').Append(c.HeightScale).Append(',').Append(c.MatCapScale).Append(',')
                      .Append(c.OutlineScale).Append(',').Append(c.BaseColorCleared ? 1 : 0).Append(c.NormalCleared ? 1 : 0)
                      .Append(c.AoCleared ? 1 : 0).Append(c.MetallicCleared ? 1 : 0).Append(c.RoughnessCleared ? 1 : 0)
                      .Append(c.EmissiveCleared ? 1 : 0).Append(c.NormalOpenGL ? 1 : 0).Append(c.BaseColorTint).Append(';');
            }
            AddMaps("nm", scene.NodeMaps);
            AddMaps("mm", scene.MeshMaps);
            foreach (var (k, c) in scene.NodeShaderOverrides.OrderBy(p => p.Key)) sb.Append("ns").Append(k).Append(':').Append(JsonSerializer.Serialize(c, JsonOpts)).Append(';');
            foreach (var (k, c) in scene.MeshShaderOverrides.OrderBy(p => p.Key)) sb.Append("ms").Append(k).Append(':').Append(JsonSerializer.Serialize(c, JsonOpts)).Append(';');
            foreach (var (k, v) in scene.NodeShading.OrderBy(p => p.Key)) sb.Append("nsh").Append(k).Append(':').Append(v).Append(';');
            foreach (var (k, v) in scene.MeshShading.OrderBy(p => p.Key)) sb.Append("msh").Append(k).Append(':').Append(v).Append(';');
            sb.Append("hn{").Append(string.Join(",", scene.HiddenNodes.OrderBy(v => v))).Append('}');
            sb.Append("hm{").Append(string.Join(",", scene.HiddenMeshes.OrderBy(v => v))).Append('}');
            foreach (var mesh in scene.Meshes) sb.Append(string.Join(",", mesh.MorphWeights.Select(w => w.ToString("R", CultureInfo.InvariantCulture)))).Append(';');
            return sb.ToString();
        }
    }

    /// <summary>Debounced undo/redo history per compare pane. Changes within 0.45 s merge into one step.</summary>
    private sealed class LinuxHistory
    {
        private const int MaxSteps = 50;
        private const long CoalesceMs = 450;
        private ModelScene? _scene;
        private LinuxSnapshot _current = new();
        private readonly List<LinuxSnapshot> _undo = new();
        private readonly List<LinuxSnapshot> _redo = new();
        private long _lastObserveTicks;
        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        public void Reset(ModelScene scene, LinuxSettings settings)
        {
            _scene = scene;
            _current = LinuxSnapshot.Capture(scene, settings);
            _undo.Clear();
            _redo.Clear();
            _lastObserveTicks = 0;
        }

        public void Observe(ModelScene? scene, LinuxSettings settings)
        {
            if (scene == null) return;
            if (!ReferenceEquals(scene, _scene)) { Reset(scene, settings); return; }
            string sig = LinuxSnapshot.ComputeSignature(scene, settings);
            if (sig == _current.Signature) return;
            long now = Environment.TickCount64;
            if (_lastObserveTicks == 0 || now - _lastObserveTicks > CoalesceMs)
            {
                _undo.Add(_current);
                if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
                _redo.Clear();
            }
            _current = LinuxSnapshot.Capture(scene, settings);
            _lastObserveTicks = now;
        }

        public LinuxSnapshot? Undo(ModelScene scene, LinuxSettings settings)
        {
            Observe(scene, settings);
            if (!ReferenceEquals(scene, _scene) || _undo.Count == 0) return null;
            _redo.Add(_current);
            var target = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            target.Apply(scene, settings);
            _current = LinuxSnapshot.Capture(scene, settings);
            _lastObserveTicks = 0;
            return _current;
        }

        public LinuxSnapshot? Redo(ModelScene scene, LinuxSettings settings)
        {
            if (!ReferenceEquals(scene, _scene) || _redo.Count == 0) return null;
            _undo.Add(_current);
            var target = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            target.Apply(scene, settings);
            _current = LinuxSnapshot.Capture(scene, settings);
            _lastObserveTicks = 0;
            return _current;
        }
    }

    private readonly string? _initialFile;
    private readonly SceneSettings _sceneSettings = new();
    private readonly Stopwatch _clock = new();
    private readonly List<RecentEntry> _recent = new();

    private Renderer? _renderer;
    private ModelScene? _scene;
    private string? _currentPath;
    private DispatcherTimer? _timer;
    private readonly Renderer?[] _renderers = new Renderer?[2];
    private readonly ModelScene?[] _scenes = new ModelScene?[2];
    private readonly string?[] _paths = new string?[2];
    private readonly WriteableBitmap?[] _bitmaps = new WriteableBitmap?[2];
    private readonly byte[]?[] _pixelsBySlot = new byte[]?[2];
    private readonly int[] _bmpWBySlot = new int[2];
    private readonly int[] _bmpHBySlot = new int[2];
    private readonly int[] _selectedAnim = { -1, -1 };
    private readonly SceneTreeNode?[] _selectedNodes = new SceneTreeNode?[2];
    private readonly HashSet<SceneTreeNode>[] _expandedBySlot = { new(), new() };
    private readonly LinuxHistory[] _histories = { new(), new() };
    private bool _compareMode;
    private bool _syncCamera = true;
    private bool _syncAnim = true;
    private int _activeSlot;
    private bool _switchingSlot;
    private double _lastTime;
    private bool _suppressUi;
    private HashSet<SceneTreeNode> _expandedNodes = new();
    private readonly HashSet<Key> _flyKeys = new();
    private SceneTreeNode? _selectedTreeNode;
    private readonly FileSystemWatcher?[] _watchers = new FileSystemWatcher?[2];
    private readonly List<FileSystemWatcher>?[] _textureWatchers = { null, null };
    private readonly HashSet<string>?[] _watchedTexturePaths = { null, null };
    private readonly bool[] _pendingReload = new bool[2];
    private bool _reloading;
    private string _compareViewMode = "side";
    private float _curtainFraction = 0.5f;
    private double _lastDiffPercent = -1;
    private readonly Dictionary<string, bool> _collapsedShaderGroups = new();
    private CollapsibleSection? _activeShaderGroup;

    private Point _lastPoint, _pressPoint;
    private bool _orbiting, _panning, _dragMoved;
    private bool _initializing = true;
    private LinuxSettings _settings = new();
    private float _pendingLookX, _pendingLookY, _flySmoothF, _flySmoothR, _flySmoothU;
    private double _fpsStart, _fpsWindowStart;
    private int _fpsFrames;
    private float _displayFps, _displayMs;

    public MainWindow() : this(null) { }

    public MainWindow(string? initialFile)
    {
        _initialFile = initialFile;
        LoadSettings();
        Loc.SetLanguage(_settings.Language);
        InitializeComponent();
        LocalizeComboItems();
        if (LangButton != null) LangButton.Content = Loc.Other.ToUpperInvariant();

        ViewportSurface.PointerPressed += OnViewportPointerPressed;
        ViewportSurface.PointerMoved += OnViewportPointerMoved;
        ViewportSurface.PointerReleased += OnViewportPointerReleased;
        ViewportSurface.PointerWheelChanged += OnViewportPointerWheel;
        ViewportSurface.PointerExited += (_, _) => _renderer?.ClearGizmoHover();
        ViewportSurface.PointerCaptureLost += (_, _) => { _orbiting = false; _panning = false; };
        ViewportSurface.DoubleTapped += (_, _) => FrameModel(resetAngles: false);
        ViewportSurfaceB.PointerPressed += OnViewportPointerPressed;
        ViewportSurfaceB.PointerMoved += OnViewportPointerMoved;
        ViewportSurfaceB.PointerReleased += OnViewportPointerReleased;
        ViewportSurfaceB.PointerWheelChanged += OnViewportPointerWheel;
        ViewportSurfaceB.PointerExited += (_, _) => _renderer?.ClearGizmoHover();
        ViewportSurfaceB.PointerCaptureLost += (_, _) => { _orbiting = false; _panning = false; };
        ViewportSurfaceB.DoubleTapped += (_, _) => FrameModel(resetAngles: false);
        AddHandler(DragDrop.DropEvent, OnFileDrop);
        KeyDown += OnWindowKeyDown;
        KeyUp += OnWindowKeyUp;
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;

        LoadRecent();
        ApplySettingsToScene();
        SyncUiFromSettings();
        BuildSceneInspectorColors();
        _initializing = false;
        _clock.Start();
    }

    private static string DataDirectory => ChowmePaths.AppDataRoot;

    private static string RecentPath => System.IO.Path.Combine(DataDirectory, "linux-recent.txt");
    private static string SettingsPath => System.IO.Path.Combine(DataDirectory, "linux-settings.json");
    private static string OnionProfileDirectory => System.IO.Path.Combine(DataDirectory, "onion-profiles");

    private void LocalizeComboItems()
    {
        _suppressUi = true;
        try
        {
            PresetCombo.ItemsSource = new[] { Loc.T("insp.scene.preset.studio"), Loc.T("insp.scene.preset.sunset"), Loc.T("insp.scene.preset.ocean"), Loc.T("insp.scene.preset.night") };
            EnginePresetCombo.ItemsSource = new[] { Loc.T("linux.preset.default"), Loc.T("insp.scene.engine.unity"), Loc.T("insp.scene.engine.unreal"), Loc.T("insp.scene.engine.godot") };
            CompareViewCombo.ItemsSource = new[] { Loc.T("linux.compare.side"), Loc.T("compare.curtain"), Loc.T("compare.diff") };
            TonemapCombo.ItemsSource = new[] { Loc.T("insp.scene.tonemap.aces"), Loc.T("insp.scene.tonemap.reinhard"), Loc.T("insp.scene.tonemap.neutral"), Loc.T("insp.scene.tonemap.agx") };
            QualityCombo.ItemsSource = new[] { Loc.T("settings.quality.fast"), Loc.T("settings.quality.balanced"), Loc.T("settings.quality.high"), Loc.T("settings.quality.custom") };
            CompressionCombo.ItemsSource = new[] { Loc.T("settings.quality.comp.rgba"), Loc.T("settings.quality.comp.bc7"), Loc.T("settings.quality.comp.bc7hq") };
            ShadingCombo.ItemsSource = new[] { Loc.T("insp.scene.shading.pbr"), Loc.T("insp.scene.shading.toon"), Loc.T("insp.scene.shading.anime") };
            MatCapPresetCombo.ItemsSource = new[] { Loc.T("fx.shaders.matcap.preset.neutral"), Loc.T("fx.shaders.matcap.preset.warm"), Loc.T("fx.shaders.matcap.preset.metal"), Loc.T("fx.shaders.matcap.preset.toon") };
        }
        finally { _suppressUi = false; }
    }

    private void OnLangClick(object? sender, RoutedEventArgs e)
    {
        _settings.Language = Loc.Other;
        SaveSettings();
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe))
            {
                var info = new ProcessStartInfo(exe) { UseShellExecute = false };
                if (!string.IsNullOrWhiteSpace(_currentPath)) info.ArgumentList.Add(_currentPath!);
                Process.Start(info);
            }
        }
        catch { /* restart is best effort */ }
        Close();
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                _settings = JsonSerializer.Deserialize<LinuxSettings>(File.ReadAllText(SettingsPath)) ?? new LinuxSettings();
        }
        catch { _settings = new LinuxSettings(); }
        if (_settings.QualityProfile is not ("fast" or "balanced" or "high" or "custom")) _settings.QualityProfile = "high";
        if (_settings.CustomCompression is not ("rgba" or "bc7" or "bc7hq")) _settings.CustomCompression = "rgba";
        if (_settings.OnionOffsetUnit != "seconds") _settings.OnionOffsetUnit = "frames";
        _settings.OnionFrames = Math.Clamp(_settings.OnionFrames, 1, 5);
        _settings.OnionOffsetFrames = Math.Clamp(_settings.OnionOffsetFrames, 1, 20);
        _settings.OnionOffsetSeconds = Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0);
        _settings.OnionOffsetDistance = Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5);
        _settings.OnionOpacity = Math.Clamp(_settings.OnionOpacity, 0.05, 1.0);
        // Onion skin always starts off so ghosts do not appear unexpectedly; the user turns it on when needed.
        _settings.OnionEnabled = false;
        _settings.CustomTessellation = Math.Clamp(_settings.CustomTessellation, 1, 6);
        _settings.Language = string.Equals(_settings.Language, Loc.English, StringComparison.OrdinalIgnoreCase) ? Loc.English : Loc.Spanish;
        _settings.CollapsedMaterials ??= new Dictionary<string, List<string>>();
        _settings.SceneLook ??= new Dictionary<string, JsonElement>();
        _settings.FlyLookSensitivity = Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0);
        _syncCamera = _settings.SyncCamera;
        _syncAnim = _settings.SyncAnim;
    }

    private void SaveSettings()
    {
        try
        {
            _settings.SceneLook = SceneLookSnapshot.Capture(_sceneSettings);
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings));
        }
        catch { /* settings are best effort */ }
    }

    private void LoadCollapsedForScene(ModelScene scene)
    {
        try
        {
            string key = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
            if (_settings.CollapsedMaterials == null || !_settings.CollapsedMaterials.TryGetValue(key, out var names)) return;
            scene.CollapsedMaterials.Clear();
            foreach (string name in names) scene.CollapsedMaterials.Add(name);
        }
        catch { /* best effort */ }
    }

    private void SyncCollapsedMaterialsForScene()
    {
        var scene = _scene;
        if (scene == null) return;
        string key = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
        _settings.CollapsedMaterials ??= new Dictionary<string, List<string>>();
        _settings.CollapsedMaterials[key] = scene.CollapsedMaterials.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        SaveSettings();
    }

    private static bool ProfileShadows(LinuxSettings s) => s.QualityProfile switch { "fast" => false, "custom" => s.CustomShadows, _ => true };
    private static int ProfileTessellation(LinuxSettings s) => s.QualityProfile switch
    {
        "fast" => 1,
        "balanced" => 2,
        "custom" => Math.Clamp(s.CustomTessellation, 1, 6),
        _ => 4
    };
    private static string ProfileCompression(LinuxSettings s) => s.QualityProfile switch
    {
        "fast" or "balanced" => "bc7",
        "custom" => s.CustomCompression is "bc7" or "bc7hq" ? s.CustomCompression : "rgba",
        _ => "rgba"
    };

    private void ApplySettingsToScene()
    {
        _sceneSettings.Shading = _settings.Shading;
        _sceneSettings.ShowGrid = _settings.ShowGrid;
        _sceneSettings.Wireframe = _settings.Wireframe;
        _sceneSettings.Shadows = ProfileShadows(_settings);
        _sceneSettings.FaceOrientation = _settings.FaceOrientation;
        _sceneSettings.DoubleSided = _settings.DoubleSided;
        _sceneSettings.MatCapEnabled = _settings.MatCap;
        _sceneSettings.MatCapPreset = _settings.MatCapPreset is "warm" or "metal" or "toon" ? _settings.MatCapPreset : "neutral";
        _sceneSettings.ParallaxEnabled = _settings.Parallax;
        _sceneSettings.TessellationEnabled = _settings.Tessellation;
        _sceneSettings.TessellationLevel = ProfileTessellation(_settings);
        _sceneSettings.TextureCompression = ProfileCompression(_settings);
        _sceneSettings.CompressTexturesBc7 = _sceneSettings.TextureCompression is "bc7" or "bc7hq";
        _sceneSettings.OnionSkinEnabled = _settings.OnionEnabled;
        _sceneSettings.OnionSkinOnlyWhenPaused = _settings.OnionOnlyWhenPaused;
        _sceneSettings.OnionSkinHideWhenLooping = _settings.OnionHideWhenLooping;
        _sceneSettings.OnionSkinReferenceEnabled = _settings.OnionReferenceEnabled;
        _sceneSettings.OnionSkinReferenceTime = _settings.OnionReferenceTime;
        _sceneSettings.OnionSkinSilhouette = _settings.OnionSilhouette;
        if (TryParseHex(_settings.OnionReferenceColor, out var refColor)) _sceneSettings.OnionSkinReferenceColor = refColor;
        if (TryParseHex(_settings.OnionPastColor, out var past)) _sceneSettings.OnionSkinPastColor = past;
        if (TryParseHex(_settings.OnionFutureColor, out var future)) _sceneSettings.OnionSkinFutureColor = future;
        _sceneSettings.OnionSkinReferenceEnabled = _settings.OnionReferenceEnabled;
        _sceneSettings.OnionSkinReferenceTime = _settings.OnionReferenceTime;
        _sceneSettings.OnionSkinSilhouette = _settings.OnionSilhouette;
        _sceneSettings.OnionSkinOpacity = (float)Math.Clamp(_settings.OnionOpacity, 0.05, 1.0);
        _sceneSettings.OnionSkinFrames = Math.Clamp(_settings.OnionFrames, 1, 5);
        _sceneSettings.OnionSkinOffsetFrames = Math.Clamp(_settings.OnionOffsetFrames, 1, 20);
        _sceneSettings.OnionSkinOffsetUnit = _settings.OnionOffsetUnit;
        _sceneSettings.OnionSkinOffsetSeconds = (float)Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0);
        _sceneSettings.OnionSkinOffsetDistance = (float)Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5);
        _sceneSettings.FlyLookSensitivity = (float)Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0);
        _sceneSettings.FlyInvertY = _settings.FlyInvertY;
        _sceneSettings.FlySmoothing = _settings.FlySmoothing;
        if (_settings.SceneLook != null && _settings.SceneLook.Count > 0)
        {
            try { SceneLookSnapshot.Apply(_sceneSettings, _settings.SceneLook); } catch { }
        }
    }

    private void LoadRecent()
    {
        _recent.Clear();
        try
        {
            if (File.Exists(RecentPath))
            {
                foreach (string line in File.ReadAllLines(RecentPath))
                {
                    if (string.IsNullOrWhiteSpace(line) || !File.Exists(line)) continue;
                    if (_recent.Any(r => string.Equals(r.Path, line, StringComparison.OrdinalIgnoreCase))) continue;
                    _recent.Add(new RecentEntry { Path = line });
                    if (_recent.Count >= 8) break;
                }
            }
        }
        catch { /* recent list is optional */ }
        RefreshRecent();
    }

    private void SaveRecent()
    {
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(RecentPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(RecentPath, _recent.Select(r => r.Path));
        }
        catch { /* best effort */ }
    }

    private void AddRecent(string path)
    {
        _recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        _recent.Insert(0, new RecentEntry { Path = path });
        if (_recent.Count > 8) _recent.RemoveRange(8, _recent.Count - 8);
        RefreshRecent();
    }

    private void RefreshRecent() => RecentList.ItemsSource = _recent.Select(r => r.ToString()).ToList();

    /// <summary>Deletes the old session file left by older versions; sessions are not restored.</summary>
    private static void ClearLegacySession()
    {
        try
        {
            string sessionFile = System.IO.Path.Combine(DataDirectory, "session.json");
            if (File.Exists(sessionFile)) File.Delete(sessionFile);
        }
        catch { /* best effort */ }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        CreateRenderer();
        ClearLegacySession();
        if (!string.IsNullOrWhiteSpace(_initialFile)) _ = LoadModelAsync(_initialFile);
    }

    private void CreateRenderer()
    {
        try
        {
            double w = ViewportSurface.Bounds.Width > 8 ? ViewportSurface.Bounds.Width : 900;
            double h = ViewportSurface.Bounds.Height > 8 ? ViewportSurface.Bounds.Height : 600;
            _renderers[0] = new Renderer((uint)Math.Max(1, (int)w), (uint)Math.Max(1, (int)h), _sceneSettings);
            _renderers[0].MarkDirty();
            _renderer = _renderers[0];
            try
            {
                _renderers[1] = new Renderer((uint)Math.Max(1, (int)w / 2), (uint)Math.Max(1, (int)h), _sceneSettings);
                _renderers[1].MarkDirty();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not start the compare viewport: " + ex);
                _renderers[1] = null;
            }
            _lastTime = _clock.Elapsed.TotalSeconds;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnRenderTick;
            _timer.Start();
            Title = Loc.T("linux.title");
            StatusText.Text = Loc.T("linux.status.ready");
            UpdateCompareUi();
        }
        catch (Exception ex)
        {
            _renderer = null;
            Console.Error.WriteLine("Could not start the Vulkan viewport: " + ex);
            StatusText.Text = Loc.F("linux.vulkanFail", ex.Message);
            Title = Loc.T("linux.vulkanUnavailable");
        }
    }

    private void EnsureBitmap(int slot, int w, int h)
    {
        if (_bitmaps[slot] != null && _bmpWBySlot[slot] == w && _bmpHBySlot[slot] == h) return;
        _bmpWBySlot[slot] = w;
        _bmpHBySlot[slot] = h;
        _bitmaps[slot] = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        _pixelsBySlot[slot] = new byte[w * h * 4];
        if (slot == 0) ViewportImage.Source = _bitmaps[slot];
        else ViewportImageB.Source = _bitmaps[slot];
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        var active = _renderer;
        if (active == null) return;
        if (_settings.AutoReloadModels && !_reloading)
        {
            for (int slot = 0; slot < 2 && !_reloading; slot++)
            {
                if (!_pendingReload[slot] || string.IsNullOrWhiteSpace(_paths[slot])) continue;
                _pendingReload[slot] = false;
                _ = ReloadSlotAsync(slot, _paths[slot]!);
            }
        }

        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTime, 0, 0.1);
        _lastTime = now;
        UpdateFlyCamera(dt);
        if (_fpsWindowStart == 0) { _fpsWindowStart = now; _fpsStart = now; }
        _fpsFrames++;
        if (now - _fpsWindowStart >= 0.5)
        {
            _displayFps = (float)(_fpsFrames / (now - _fpsWindowStart));
            _displayMs = active.LastFrameMs > 0 ? (float)active.LastFrameMs : (float)((now - _fpsStart) * 1000 / Math.Max(1, _fpsFrames));
            _fpsFrames = 0;
            _fpsWindowStart = now;
            _fpsStart = now;
        }

        bool compositeMode = _compareMode && _compareViewMode != "side" && _renderers[1] != null && _scenes[1] != null;
        int[] order = _compareMode ? new[] { _activeSlot, 1 - _activeSlot } : new[] { 0 };
        bool activeChanged = false;
        bool slot0Changed = false, slot1Changed = false;
        for (int oi = 0; oi < order.Length; oi++)
        {
            int slot = order[oi];
            var renderer = _renderers[slot];
            if (renderer == null) continue;
            if (!_compareMode && slot != 0) continue;
            if (slot != _activeSlot && _scenes[slot] == null) continue;
            var surface = compositeMode || slot == 0 ? ViewportSurface : ViewportSurfaceB;
            int w = (int)Math.Round(surface.Bounds.Width);
            int h = (int)Math.Round(surface.Bounds.Height);
            if (w < 2 || h < 2) continue;
            if (w != _bmpWBySlot[slot] || h != _bmpHBySlot[slot] || _bitmaps[slot] == null)
            {
                EnsureBitmap(slot, w, h);
                renderer.Resize((uint)w, (uint)h);
                renderer.MarkDirty();
            }
            if (slot != _activeSlot)
            {
                if (_syncCamera && _scenes[_activeSlot] != null) CopyCamera(active.Camera, renderer.Camera);
                if (_syncAnim && _scenes[_activeSlot] != null) CopyAnimationState(active, renderer, dt);
            }
            var pixels = _pixelsBySlot[slot];
            var bitmap = _bitmaps[slot];
            if (pixels == null || bitmap == null) continue;
            bool changed;
            try
            {
                changed = renderer.RenderOffscreenFrame(dt, pixels, w * 4);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Vulkan render error: " + ex.Message;
                return;
            }
            if (!changed) continue;
            using (var fb = bitmap.Lock())
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(pixels, y * w * 4, IntPtr.Add(fb.Address, y * fb.RowBytes), w * 4);
            }
            if (slot == 0) { ViewportImage.InvalidateVisual(); slot0Changed = true; }
            else { ViewportImageB.InvalidateVisual(); slot1Changed = true; }
            if (slot == _activeSlot) activeChanged = true;
        }
        if (compositeMode && (slot0Changed || slot1Changed) && _bitmaps[0] != null && _bitmaps[1] != null
            && _pixelsBySlot[0] != null && _pixelsBySlot[1] != null
            && _bmpWBySlot[0] == _bmpWBySlot[1] && _bmpHBySlot[0] == _bmpHBySlot[1])
        {
            int cw = _bmpWBySlot[0], ch = _bmpHBySlot[0];
            var bufA = _pixelsBySlot[0]!;
            var bufB = _pixelsBySlot[1]!;
            var temp = new byte[bufA.Length];
            Buffer.BlockCopy(bufA, 0, temp, 0, bufA.Length);
            if (_compareViewMode == "curtain")
            {
                int cut = (int)Math.Round(_curtainFraction * cw);
                for (int y = 0; y < ch; y++)
                {
                    int row = y * cw * 4;
                    int split = row + Math.Clamp(cut, 0, cw) * 4;
                    Buffer.BlockCopy(bufB, split, bufA, split, cw * 4 - (split - row));
                }
            }
            else
            {
                int changedPx = 0;
                for (int i = 0; i < cw * ch; i++)
                {
                    int off = i * 4;
                    int dr = Math.Abs(temp[off] - bufB[off]);
                    int dg = Math.Abs(temp[off + 1] - bufB[off + 1]);
                    int db = Math.Abs(temp[off + 2] - bufB[off + 2]);
                    int d = Math.Max(dr, Math.Max(dg, db));
                    if (d > 12) changedPx++;
                    byte r = (byte)Math.Clamp(d * 4, 0, 255);
                    byte g = (byte)(d > 12 ? Math.Clamp(180 - d, 0, 180) : 0);
                    bufA[off] = r; bufA[off + 1] = g; bufA[off + 2] = d > 12 ? (byte)Math.Clamp(80 - d / 2, 0, 80) : (byte)(bufB[off + 2] / 3);
                    bufA[off + 3] = 255;
                }
                _lastDiffPercent = changedPx * 100.0 / Math.Max(1, cw * ch);
                if (CompareInfoText != null) CompareInfoText.Text = Loc.F("linux.diff", _lastDiffPercent.ToString("0.00", Loc.Culture));
            }
            var bmp0 = _bitmaps[0]!;
            using (var fb = bmp0.Lock())
            {
                for (int y = 0; y < ch; y++)
                    Marshal.Copy(bufA, y * cw * 4, IntPtr.Add(fb.Address, y * fb.RowBytes), cw * 4);
            }
            ViewportImage.InvalidateVisual();
            activeChanged = true;
        }
        if (activeChanged)
        {
            UpdateAnimationUi();
            UpdatePerfOverlay();
            if (_compareMode)
            {
                var otherRenderer = _renderers[1 - _activeSlot];
                if (otherRenderer != null && _scenes[1 - _activeSlot] != null) otherRenderer.MarkDirty();
            }
        }
    }

    private static void CopyCamera(OrbitCamera source, OrbitCamera dest)
    {
        dest.Target = source.Target;
        dest.Distance = source.Distance;
        dest.Yaw = source.Yaw;
        dest.Pitch = source.Pitch;
        dest.FieldOfViewDeg = source.FieldOfViewDeg;
        dest.Orthographic = source.Orthographic;
        dest.SetFlyMode(source.FlyMode);
        if (source.FlyMode) dest.CopyFlyState(source.FlyPosition, source.Target);
    }

    private void SyncCameraToOther()
    {
        if (!_compareMode || !_syncCamera) return;
        int other = 1 - _activeSlot;
        var src = _renderers[_activeSlot];
        var dst = _renderers[other];
        if (src == null || dst == null || _scenes[other] == null) return;
        CopyCamera(src.Camera, dst.Camera);
        dst.MarkDirty();
    }

    private void CopyAnimationState(Renderer source, Renderer dest, double dt)
    {
        if (source.AnimationIndex < 0) return;
        int srcSlot = ReferenceEquals(source, _renderers[0]) ? 0 : 1;
        var otherScene = _scenes[1 - srcSlot];
        if (otherScene == null) return;
        int srcIdx = source.AnimationIndex;
        if (srcIdx < otherScene.Animations.Count && otherScene.Animations[srcIdx].Playable && dest.AnimationIndex != srcIdx)
            dest.SelectAnimation(srcIdx);
        if (dest.AnimationIndex < 0) return;
        bool playing = source.IsAnimationPlaying;
        double target = source.AnimationTime;
        if (playing) target = Math.Max(0, target - dt);
        if (playing) { if (!dest.IsAnimationPlaying) dest.PlayAnimation(); }
        else dest.PauseAnimation();
        dest.SetAnimationTime(target);
        dest.MarkDirty();
    }

    private void SyncActiveAnimationToOther(bool includePlayState)
    {
        if (!_compareMode || !_syncAnim || _renderer == null) return;
        int otherSlot = 1 - _activeSlot;
        var other = _renderers[otherSlot];
        var otherScene = _scenes[otherSlot];
        if (other == null || otherScene == null || _renderer.AnimationIndex < 0) return;
        int idx = _renderer.AnimationIndex;
        if (idx < otherScene.Animations.Count && otherScene.Animations[idx].Playable && other.AnimationIndex != idx)
            other.SelectAnimation(idx);
        if (other.AnimationIndex < 0) return;
        if (includePlayState)
        {
            if (_renderer.IsAnimationPlaying) { if (!other.IsAnimationPlaying) other.PlayAnimation(); }
            else other.PauseAnimation();
        }
        other.SetAnimationTime(_renderer.AnimationTime);
        other.MarkDirty();
    }

    private void UpdatePerfOverlay()
    {
        if (_renderer == null || PerfOverlay == null || PerfText == null) return;
        if (!_settings.ShowPerfOverlay)
        {
            if (PerfOverlay.IsVisible) PerfOverlay.IsVisible = false;
            return;
        }
        PerfOverlay.IsVisible = true;
        var sb = new StringBuilder();
        sb.Append(_displayFps.ToString("0.0", CultureInfo.InvariantCulture)).Append(" FPS · ")
          .Append(_displayMs.ToString("0.0", CultureInfo.InvariantCulture)).Append(" ms · ")
          .Append(_renderer.LastTriangles.ToString("N0")).Append(" tris");
        int shown = 0;
        foreach (var stat in _renderer.LastVisibleMeshStats)
        {
            if (shown >= 4) break;
            string name = string.IsNullOrWhiteSpace(stat.Name) ? Loc.T("linux.mesh") : stat.Name;
            if (name.Length > 18) name = name[..18] + "…";
            sb.Append('\n').Append(name).Append(" · ").Append(stat.Triangles.ToString("N0"));
            shown++;
        }
        string text = sb.ToString();
        if (PerfText.Text != text) PerfText.Text = text;
    }

    private void OnPerfOverlayClick(object? sender, RoutedEventArgs e)
    {
        _settings.ShowPerfOverlay = PerfOverlayCheck.IsChecked == true;
        if (PerfOverlay != null) PerfOverlay.IsVisible = _settings.ShowPerfOverlay;
        UpdatePerfOverlay();
        SaveSettings();
        _renderer?.MarkDirty();
    }

    private void UpdateAnimationUi()
    {
        if (_renderer == null || _renderer.AnimationIndex < 0) return;
        double duration = _renderer.SelectedAnimationDurationMs / 1000.0;
        _suppressUi = true;
        AnimationSlider.Maximum = Math.Max(0.001, duration);
        AnimationSlider.Value = Math.Clamp(_renderer.AnimationTime, 0, AnimationSlider.Maximum);
        _suppressUi = false;
        AnimationTimeText.Text = $"{FormatTime(_renderer.AnimationTime)} / {FormatTime(duration)}";
        PlayButton.Content = Loc.T(_renderer.IsAnimationPlaying ? "insp.model.anim.pause" : "insp.model.anim.play");
    }

    private static string FormatTime(double seconds)
    {
        if (seconds < 0) seconds = 0;
        return string.Format(CultureInfo.InvariantCulture, "{0:0}:{1:00.0}", (int)(seconds / 60), seconds % 60);
    }

    // ------------------------------------------------------------------ Model loading

    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await OpenPickerAsync();

    private async Task OpenPickerAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.T("dlg.open.title"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType(Loc.T("linux.fileType3d"))
                    {
                        Patterns = new[]
                        {
                            "*.glb", "*.gltf", "*.fbx", "*.obj", "*.dae", "*.stl", "*.ply", "*.3ds",
                            "*.vrm", "*.pmx", "*.pmd", "*.vrml", "*.wrl", "*.usd", "*.usda", "*.usdc", "*.usdz", "*.blend", "*.md5mesh"
                        }
                    },
                    FilePickerFileTypes.All
                }
            });
            var file = files.FirstOrDefault();
            string? path = file?.TryGetLocalPath() ?? file?.Path.LocalPath;
            if (!string.IsNullOrWhiteSpace(path)) await LoadModelAsync(path);
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.F("linux.pickerFail", ex.Message);
        }
    }

    private async void OnRecentDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RecentList.SelectedIndex < 0 || RecentList.SelectedIndex >= _recent.Count) return;
        await LoadModelAsync(_recent[RecentList.SelectedIndex].Path);
    }

    private void OnFileDrop(object? sender, DragEventArgs e)
    {
        var files = e.Data.GetFiles();
        string? path = files?.Select(f => f.TryGetLocalPath() ?? f.Path.LocalPath)
            .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (!string.IsNullOrWhiteSpace(path)) _ = LoadModelAsync(path);
    }

    private async Task LoadModelAsync(string path)
    {
        int slot = _compareMode ? _activeSlot : 0;
        var renderer = _renderers[slot];
        if (renderer == null)
        {
            StatusText.Text = Loc.T("linux.vulkanNotAvailable");
            return;
        }
        try
        {
            Title = Loc.F("linux.loadingTitle", System.IO.Path.GetFileName(path));
            StatusText.Text = Loc.F("linux.loadingStatus", System.IO.Path.GetFileName(path));
            SaveOnionProfileForCurrent();
            var scene = await Task.Run(() => ModelLoader.Load(path));
            _scenes[slot] = scene;
            _paths[slot] = path;
            LoadCollapsedForScene(scene);
            _scene = scene;
            _currentPath = path;
            renderer.SetScene(scene);
            renderer.MarkDirty();
            ResetHierarchy(scene);
            AddRecent(path);
            ShowModelInfo(scene);
            PopulateAnimations(scene);
            LoadOnionProfileForScene(scene);
            ApplySettingsToScene();
            var matcapProfile = MatCapProfileStore.Load(scene);
            if (matcapProfile != null)
            {
                matcapProfile.ApplyTo(_sceneSettings);
                _settings.MatCap = _sceneSettings.MatCapEnabled;
                _settings.MatCapPreset = _sceneSettings.MatCapPreset;
            }
            if (_compareMode && _syncCamera)
            {
                int otherSlot = 1 - slot;
                var other = _renderers[otherSlot];
                if (other != null && _scenes[otherSlot] != null)
                {
                    // Keep the newly loaded model aligned with the other pane.
                    renderer.Camera.Fit(scene.Bounds, resetAngles: true);
                    CopyCamera(other.Camera, renderer.Camera);
                }
            }
            if (_compareMode && _syncAnim)
            {
                int otherSlot = 1 - slot;
                var other = _renderers[otherSlot];
                if (other != null && other.AnimationIndex >= 0 && renderer.AnimationIndex >= 0)
                {
                    if (other.IsAnimationPlaying) renderer.PlayAnimation(); else renderer.PauseAnimation();
                    renderer.SetAnimationTime(other.AnimationTime);
                }
            }
            ApplyQualitySettings(reload: false);
            Title = Loc.F("title.file", scene.FileName);
            StatusText.Text = BuildSummary(scene);
            SyncUiFromSettings();
            _histories[slot].Reset(scene, _settings);
            UpdateCompareUi();
            UpdateHistoryUi();
            StartModelWatcher(slot, path);
            renderer.MarkDirty();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not open {path}: {ex}");
            StatusText.Text = Loc.F("linux.openFail", System.IO.Path.GetFileName(path), ex.Message);
            Title = Loc.T("linux.title");
        }
    }

    private static string BuildSummary(ModelScene scene)
    {
        long triangles = scene.Meshes.Sum(m => (long)(m.Indices.Length / 3));
        return Loc.F("status.summary", scene.FileName, scene.FormatName, triangles, scene.Materials.Count, scene.Textures.Count);
    }

    private void ShowModelInfo(ModelScene scene)
    {
        long vertices = scene.Meshes.Sum(m => (long)m.Vertices.Length);
        long triangles = scene.Meshes.Sum(m => (long)(m.Indices.Length / 3));
        int bones = scene.Meshes.Sum(m => m.Skin?.BoneNodes?.Length ?? 0);
        int morphs = scene.Meshes.Sum(m => m.MorphTargets.Count);
        long rgbaBytes = 0, bc7Bytes = 0;
        foreach (var tex in scene.Textures)
        {
            if (tex.Width <= 0 || tex.Height <= 0) continue;
            rgbaBytes += (long)tex.Width * tex.Height * 4;
            bc7Bytes += (long)((tex.Width + 3) / 4) * ((tex.Height + 3) / 4) * 16;
        }
        ModelInfoText.Text = Loc.F("info.head", scene.FileName, scene.FormatName, triangles, scene.Materials.Count, scene.Textures.Count);
        string extra = Loc.F(scene.Meshes.Count == 1 ? "info.meshes1" : "info.meshes", scene.Meshes.Count, vertices) + "\n"
            + Loc.F("info.anim", scene.Animations.Count, bones, morphs) + "\n"
            + Loc.F("info.textures", FormatBytes(rgbaBytes), FormatBytes(bc7Bytes)) + "\n"
            + Loc.F("info.file", FormatBytes(scene.FileSizeBytes), scene.ImportSeconds);
        if (ModelStatsText != null) ModelStatsText.Text = extra;
        string? activeCompression = _renderer != null ? _sceneSettings.TextureCompression : null;
        if (activeCompression is "bc7" or "bc7hq" && StatusText != null)
            StatusText.Text = BuildSummary(scene) + $" · textures {FormatBytes(bc7Bytes)} BC7";
        else if (rgbaBytes > 0 && StatusText != null)
            StatusText.Text = BuildSummary(scene) + $" · textures {FormatBytes(rgbaBytes)} RGBA";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return bytes + " B";
    }

    private void PopulateAnimations(ModelScene scene)
    {
        _selectedAnim[_activeSlot] = scene.Animations.Count > 0 ? 0 : -1;
        _suppressUi = true;
        AnimationCombo.ItemsSource = scene.Animations.Select(a => a.Name).ToList();
        AnimationCombo.SelectedIndex = scene.Animations.Count > 0 ? 0 : -1;
        _suppressUi = false;
        if (scene.Animations.Count > 0) SelectAnimation(0);
        else
        {
            PlayButton.IsEnabled = false;
            AnimationSlider.IsEnabled = false;
            AnimationSlider.Value = 0;
            AnimationTimeText.Text = Loc.T("linux.noAnim");
            PlayButton.Content = Loc.T("insp.model.anim.play");
        }
    }

    private void OnAnimationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        SelectAnimation(AnimationCombo.SelectedIndex);
    }

    private void SelectAnimation(int index)
    {
        if (_renderer == null || _scene == null) return;
        _selectedAnim[_activeSlot] = index;
        _renderer.SelectAnimation(index);
        _renderer.MarkDirty();
        bool valid = index >= 0 && index < _scene.Animations.Count;
        var anim = valid ? _scene.Animations[index] : null;
        bool playable = anim?.Playable == true;
        PlayButton.IsEnabled = playable;
        PlayButton.Content = Loc.T("insp.model.anim.play");
        AnimationSlider.IsEnabled = valid && anim!.Duration > 0.00001;
        _suppressUi = true;
        AnimationSlider.Maximum = valid ? Math.Max(0.001, anim!.Duration) : 1;
        AnimationSlider.Value = 0;
        _suppressUi = false;
        AnimationTimeText.Text = valid ? $"0:00.0 / {FormatTime(anim!.Duration)}" : Loc.T("linux.noAnim");
        if (_compareMode && _syncAnim && !_switchingSlot)
        {
            int otherSlot = 1 - _activeSlot;
            var other = _renderers[otherSlot];
            var otherScene = _scenes[otherSlot];
            if (other != null && otherScene != null && index >= 0 && index < otherScene.Animations.Count && otherScene.Animations[index].Playable)
            {
                other.SelectAnimation(index);
                other.SetAnimationTime(0);
                other.PauseAnimation();
                other.MarkDirty();
            }
        }
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer == null || _scene == null || AnimationCombo.SelectedIndex < 0) return;
        if (_renderer.IsAnimationPlaying) _renderer.PauseAnimation();
        else _renderer.PlayAnimation();
        _renderer.MarkDirty();
        SyncActiveAnimationToOther(includePlayState: true);
        PlayButton.Content = Loc.T(_renderer.IsAnimationPlaying ? "insp.model.anim.pause" : "insp.model.anim.play");
    }

    private void OnOnionPinClick(object? sender, RoutedEventArgs e)
    {
        _settings.OnionReferenceTime = _renderer?.AnimationTime ?? 0;
        _settings.OnionReferenceEnabled = true;
        _sceneSettings.OnionSkinReferenceEnabled = true;
        _sceneSettings.OnionSkinReferenceTime = _settings.OnionReferenceTime;
        ApplyOnionSettings();
        SaveOnionProfileForCurrent();
        SaveSettings();
        UpdateOnionUi();
        _renderer?.MarkDirty();
        StatusText.Text = Loc.F("toast.onion.pinned", _settings.OnionReferenceTime.ToString("0.00", Loc.Culture) + " s");
    }

    private void OnOnionClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _settings.OnionEnabled = OnionToggle.IsChecked == true;
        _settings.OnionOnlyWhenPaused = OnionPausedCheck?.IsChecked == true;
        _settings.OnionHideWhenLooping = OnionHideLoopCheck?.IsChecked == true;
        _settings.OnionReferenceEnabled = OnionReferenceCheck?.IsChecked == true;
        _settings.OnionSilhouette = OnionSilhouetteCheck?.IsChecked == true;
        ApplyOnionSettings();
        SaveOnionProfileForCurrent();
        SaveSettings();
        ObserveHistory();
        _renderer?.MarkDirty();
    }

    private void ApplyOnionSettings()
    {
        _sceneSettings.OnionSkinEnabled = _settings.OnionEnabled;
        _sceneSettings.OnionSkinOnlyWhenPaused = _settings.OnionOnlyWhenPaused;
        _sceneSettings.OnionSkinHideWhenLooping = _settings.OnionHideWhenLooping;
        _sceneSettings.OnionSkinReferenceEnabled = _settings.OnionReferenceEnabled;
        _sceneSettings.OnionSkinReferenceTime = _settings.OnionReferenceTime;
        _sceneSettings.OnionSkinSilhouette = _settings.OnionSilhouette;
        if (TryParseHex(_settings.OnionReferenceColor, out var refColor)) _sceneSettings.OnionSkinReferenceColor = refColor;
        if (TryParseHex(_settings.OnionPastColor, out var past)) _sceneSettings.OnionSkinPastColor = past;
        if (TryParseHex(_settings.OnionFutureColor, out var future)) _sceneSettings.OnionSkinFutureColor = future;
        _sceneSettings.OnionSkinReferenceEnabled = _settings.OnionReferenceEnabled;
        _sceneSettings.OnionSkinReferenceTime = _settings.OnionReferenceTime;
        _sceneSettings.OnionSkinSilhouette = _settings.OnionSilhouette;
        _sceneSettings.OnionSkinOpacity = (float)Math.Clamp(_settings.OnionOpacity, 0.05, 1.0);
        _sceneSettings.OnionSkinFrames = Math.Clamp(_settings.OnionFrames, 1, 5);
        _sceneSettings.OnionSkinOffsetFrames = Math.Clamp(_settings.OnionOffsetFrames, 1, 20);
        _sceneSettings.OnionSkinOffsetUnit = _settings.OnionOffsetUnit == "seconds" ? "seconds" : "frames";
        _sceneSettings.OnionSkinOffsetSeconds = (float)Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0);
        _sceneSettings.OnionSkinOffsetDistance = (float)Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5);
        UpdateOnionUi();
    }

    private void UpdateOnionUi()
    {
        bool oldSuppress = _suppressUi;
        _suppressUi = true;
        try
        {
            if (OnionModelOptions != null) OnionModelOptions.IsVisible = _settings.OnionEnabled;
            if (OnionToggle != null) OnionToggle.IsChecked = _settings.OnionEnabled;
            if (OnionPausedCheck != null) OnionPausedCheck.IsChecked = _settings.OnionOnlyWhenPaused;
            if (OnionHideLoopCheck != null) OnionHideLoopCheck.IsChecked = _settings.OnionHideWhenLooping;
            if (OnionReferenceCheck != null) OnionReferenceCheck.IsChecked = _settings.OnionReferenceEnabled;
            if (OnionSilhouetteCheck != null) OnionSilhouetteCheck.IsChecked = _settings.OnionSilhouette;
            if (OnionPastBox != null) OnionPastBox.Text = _settings.OnionPastColor;
            if (OnionPastValue != null) OnionPastValue.Text = _settings.OnionPastColor.ToUpperInvariant();
            if (OnionFutureBox != null) OnionFutureBox.Text = _settings.OnionFutureColor;
            if (OnionFutureValue != null) OnionFutureValue.Text = _settings.OnionFutureColor.ToUpperInvariant();
            bool seconds = _settings.OnionOffsetUnit == "seconds";
            if (OnionUnitFramesToggle != null) OnionUnitFramesToggle.IsChecked = !seconds;
            if (OnionUnitSecondsToggle != null) OnionUnitSecondsToggle.IsChecked = seconds;
            if (OnionSpacingFramesPanel != null) OnionSpacingFramesPanel.IsVisible = !seconds;
            if (OnionSpacingSecondsPanel != null) OnionSpacingSecondsPanel.IsVisible = seconds;
            if (OnionOffsetSlider != null)
            {
                OnionOffsetSlider.IsEnabled = !seconds;
                OnionOffsetSlider.Value = Math.Clamp(_settings.OnionOffsetFrames, 1, 20);
            }
            if (OnionOffsetValue != null) OnionOffsetValue.Text = Math.Clamp(_settings.OnionOffsetFrames, 1, 20).ToString();
            if (OnionOffsetSecondsSlider != null)
            {
                OnionOffsetSecondsSlider.IsEnabled = seconds;
                OnionOffsetSecondsSlider.Value = Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0);
            }
            if (OnionOffsetSecondsValue != null) OnionOffsetSecondsValue.Text = Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0).ToString("0.00", CultureInfo.InvariantCulture);
            if (OnionOffsetDistanceSlider != null) OnionOffsetDistanceSlider.Value = Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5);
            if (OnionOffsetDistanceValue != null) OnionOffsetDistanceValue.Text = Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5).ToString("0.00", CultureInfo.InvariantCulture);
            if (OnionLayersSlider != null) OnionLayersSlider.Value = Math.Clamp(_settings.OnionFrames, 1, 5);
            if (OnionLayersValue != null) OnionLayersValue.Text = Math.Clamp(_settings.OnionFrames, 1, 5).ToString();
            if (OnionOpacitySlider != null) OnionOpacitySlider.Value = Math.Clamp(_settings.OnionOpacity, 0.05, 1.0);
            if (OnionOpacityValue != null) OnionOpacityValue.Text = Math.Clamp(_settings.OnionOpacity, 0.05, 1.0).ToString("0.00", CultureInfo.InvariantCulture);
        }
        finally { _suppressUi = oldSuppress; }
    }

    private void OnOnionUnitClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _settings.OnionOffsetUnit = ReferenceEquals(sender, OnionUnitSecondsToggle) ? "seconds" : "frames";
        ApplyOnionSettings();
        SaveOnionProfileForCurrent();
        SaveSettings();
        ObserveHistory();
        _renderer?.MarkDirty();
    }

    private static string OnionProfilePath(ModelScene scene)
    {
        string source = !string.IsNullOrWhiteSpace(scene.FilePath) ? scene.FilePath : scene.FileName;
        string name = System.IO.Path.GetFileNameWithoutExtension(source);
        foreach (char ch in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        if (name.Length > 40) name = name[..40];
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant()));
        string tag = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        return System.IO.Path.Combine(OnionProfileDirectory, $"{name}_{tag}.json");
    }

    private void SaveOnionProfileForCurrent()
    {
        if (_scene == null) return;
        try
        {
            Directory.CreateDirectory(OnionProfileDirectory);
            var profile = new UnixOnionProfile
            {
                Enabled = _settings.OnionEnabled,
                PastColor = _settings.OnionPastColor,
                FutureColor = _settings.OnionFutureColor,
                Opacity = Math.Clamp(_settings.OnionOpacity, 0.05, 1.0),
                Frames = Math.Clamp(_settings.OnionFrames, 1, 5),
                OffsetFrames = Math.Clamp(_settings.OnionOffsetFrames, 1, 20),
                OffsetUnit = _settings.OnionOffsetUnit == "seconds" ? "seconds" : "frames",
                OffsetSeconds = Math.Clamp(_settings.OnionOffsetSeconds, 0.01, 5.0),
                OffsetDistance = Math.Clamp(_settings.OnionOffsetDistance, 0.0, 1.5),
                OnlyWhenPaused = _settings.OnionOnlyWhenPaused,
                HideWhenLooping = _settings.OnionHideWhenLooping
            };
            File.WriteAllText(OnionProfilePath(_scene), JsonSerializer.Serialize(profile));
        }
        catch { /* profile is best effort */ }
    }

    private void LoadOnionProfileForScene(ModelScene scene)
    {
        try
        {
            string path = OnionProfilePath(scene);
            if (!File.Exists(path)) return;
            var profile = JsonSerializer.Deserialize<UnixOnionProfile>(File.ReadAllText(path));
            if (profile == null) return;
            // Keep the saved look (colours, spacing) but onion skin starts off in every session.
            _settings.OnionEnabled = false;
            _settings.OnionPastColor = string.IsNullOrWhiteSpace(profile.PastColor) ? "#FF525C" : profile.PastColor;
            _settings.OnionFutureColor = string.IsNullOrWhiteSpace(profile.FutureColor) ? "#52A6FF" : profile.FutureColor;
            _settings.OnionOpacity = Math.Clamp(profile.Opacity, 0.05, 1.0);
            _settings.OnionFrames = Math.Clamp(profile.Frames, 1, 5);
            _settings.OnionOffsetFrames = Math.Clamp(profile.OffsetFrames, 1, 20);
            _settings.OnionOffsetUnit = profile.OffsetUnit == "seconds" ? "seconds" : "frames";
            _settings.OnionOffsetSeconds = Math.Clamp(profile.OffsetSeconds, 0.01, 5.0);
            _settings.OnionOffsetDistance = Math.Clamp(profile.OffsetDistance, 0.0, 1.5);
            _settings.OnionOnlyWhenPaused = profile.OnlyWhenPaused;
            _settings.OnionHideWhenLooping = profile.HideWhenLooping;
        }
        catch { /* fall back to current onion settings */ }
    }

    private static bool TryParseHex(string? text, out System.Numerics.Vector3 color)
    {
        color = System.Numerics.Vector3.One;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string hex = text.Trim();
        if (hex.Length != 7 || hex[0] != '#') return false;
        if (!int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return false;
        color = new System.Numerics.Vector3(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);
        return true;
    }

    private void OnOnionColorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (TryParseHex(OnionPastBox.Text, out var past))
        {
            _settings.OnionPastColor = OnionPastBox.Text.Trim().ToUpperInvariant();
            _sceneSettings.OnionSkinPastColor = past;
            if (OnionPastValue != null) OnionPastValue.Text = _settings.OnionPastColor;
        }
        if (TryParseHex(OnionFutureBox.Text, out var future))
        {
            _settings.OnionFutureColor = OnionFutureBox.Text.Trim().ToUpperInvariant();
            _sceneSettings.OnionSkinFutureColor = future;
            if (OnionFutureValue != null) OnionFutureValue.Text = _settings.OnionFutureColor;
        }
        SaveOnionProfileForCurrent();
        SaveSettings();
        ObserveHistory();
        _renderer?.MarkDirty();
    }

    private void OnOnionSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (OnionLayersSlider != null)
        {
            int layers = Math.Clamp((int)Math.Round(OnionLayersSlider.Value), 1, 5);
            _settings.OnionFrames = layers;
            _sceneSettings.OnionSkinFrames = layers;
            if (OnionLayersValue != null) OnionLayersValue.Text = layers.ToString();
        }
        if (OnionOffsetSlider != null)
        {
            int offset = Math.Clamp((int)Math.Round(OnionOffsetSlider.Value), 1, 20);
            _settings.OnionOffsetFrames = offset;
            _sceneSettings.OnionSkinOffsetFrames = offset;
            if (OnionOffsetValue != null) OnionOffsetValue.Text = offset.ToString();
        }
        if (OnionOffsetSecondsSlider != null)
        {
            double seconds = Math.Clamp(OnionOffsetSecondsSlider.Value, 0.01, 5.0);
            _settings.OnionOffsetSeconds = seconds;
            _sceneSettings.OnionSkinOffsetSeconds = (float)seconds;
            if (OnionOffsetSecondsValue != null) OnionOffsetSecondsValue.Text = seconds.ToString("0.00", CultureInfo.InvariantCulture);
        }
        if (OnionOffsetDistanceSlider != null)
        {
            double distance = Math.Clamp(OnionOffsetDistanceSlider.Value, 0.0, 1.5);
            _settings.OnionOffsetDistance = distance;
            _sceneSettings.OnionSkinOffsetDistance = (float)distance;
            if (OnionOffsetDistanceValue != null) OnionOffsetDistanceValue.Text = distance.ToString("0.00", CultureInfo.InvariantCulture);
        }
        if (OnionOpacitySlider != null)
        {
            double opacity = Math.Clamp(OnionOpacitySlider.Value, 0.05, 1.0);
            _settings.OnionOpacity = opacity;
            _sceneSettings.OnionSkinOpacity = (float)opacity;
            if (OnionOpacityValue != null) OnionOpacityValue.Text = opacity.ToString("0.00", CultureInfo.InvariantCulture);
        }
        SaveOnionProfileForCurrent();
        SaveSettings();
        ObserveHistory();
        _renderer?.MarkDirty();
    }

    private void OnQualityChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        _settings.QualityProfile = QualityCombo.SelectedIndex switch { 0 => "fast", 1 => "balanced", 2 => "high", _ => "custom" };
        ApplyQualitySettings(reload: true);
        SaveSettings();
    }

    private void OnCompressionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        string compression = CompressionCombo.SelectedIndex switch { 1 => "bc7", 2 => "bc7hq", _ => "rgba" };
        if (_settings.QualityProfile != "custom")
        {
            _settings.CustomShadows = ProfileShadows(_settings);
            _settings.CustomTessellation = ProfileTessellation(_settings);
            _settings.QualityProfile = "custom";
        }
        _settings.CustomCompression = compression;
        ApplyQualitySettings(reload: true);
        SaveSettings();
    }

    private void OnCustomQualityClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        EnsureCustomQuality();
        _settings.CustomShadows = CustomShadowsCheck.IsChecked == true;
        ApplyQualitySettings(reload: false);
        SaveSettings();
    }

    private void OnCustomQualitySlider(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        EnsureCustomQuality();
        _settings.CustomTessellation = Math.Clamp((int)Math.Round(CustomTessSlider.Value), 1, 6);
        if (CustomTessValue != null) CustomTessValue.Text = _settings.CustomTessellation.ToString();
        ApplyQualitySettings(reload: false);
        SaveSettings();
    }

    private void EnsureCustomQuality()
    {
        if (_settings.QualityProfile == "custom") return;
        _settings.CustomShadows = ProfileShadows(_settings);
        _settings.CustomTessellation = ProfileTessellation(_settings);
        _settings.CustomCompression = ProfileCompression(_settings);
        _settings.QualityProfile = "custom";
    }

    private void ApplyQualitySettings(bool reload)
    {
        string oldCompression = _sceneSettings.TextureCompression;
        _sceneSettings.Shadows = ProfileShadows(_settings);
        _sceneSettings.TessellationLevel = ProfileTessellation(_settings);
        _sceneSettings.TextureCompression = ProfileCompression(_settings);
        _sceneSettings.CompressTexturesBc7 = _sceneSettings.TextureCompression is "bc7" or "bc7hq";
        UpdateQualityUi();
        if (reload && oldCompression != _sceneSettings.TextureCompression && _scene != null)
        {
            _renderer?.ReloadSceneResources();
            if (_selectedTreeNode != null)
            {
                int meshIndex = FindMeshForNode(_selectedTreeNode, out _);
                if (meshIndex >= 0) _renderer?.SetSelectedMesh(meshIndex);
            }
            if (_scene != null) ShowModelInfo(_scene);
        }
        _renderer?.MarkDirty();
    }

    private void UpdateQualityUi()
    {
        bool oldSuppress = _suppressUi;
        _suppressUi = true;
        try
        {
            if (QualityCombo != null)
                QualityCombo.SelectedIndex = _settings.QualityProfile switch { "fast" => 0, "balanced" => 1, "high" => 2, _ => 3 };
            string compression = ProfileCompression(_settings);
            if (CompressionCombo != null)
                CompressionCombo.SelectedIndex = compression switch { "bc7" => 1, "bc7hq" => 2, _ => 0 };
            if (CompressionValue != null)
                CompressionValue.Text = Loc.T(compression switch { "bc7" => "settings.quality.comp.bc7", "bc7hq" => "settings.quality.comp.bc7hq", _ => "settings.quality.comp.rgba" });
            if (CustomQualityPanel != null) CustomQualityPanel.IsVisible = _settings.QualityProfile == "custom";
            if (CustomShadowsCheck != null) CustomShadowsCheck.IsChecked = _settings.CustomShadows;
            if (CustomTessSlider != null) CustomTessSlider.Value = Math.Clamp(_settings.CustomTessellation, 1, 6);
            if (CustomTessValue != null) CustomTessValue.Text = Math.Clamp(_settings.CustomTessellation, 1, 6).ToString();
            if (ShadowToggle != null) ShadowToggle.IsChecked = _sceneSettings.Shadows;
        }
        finally { _suppressUi = oldSuppress; }
    }

    private void OnFlySettingsChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _settings.FlyLookSensitivity = Math.Clamp(FlySensitivitySlider.Value, 0.1, 2.0);
        _settings.FlyInvertY = FlyInvertCheck.IsChecked == true;
        _settings.FlySmoothing = FlySmoothCheck.IsChecked == true;
        _sceneSettings.FlyLookSensitivity = (float)_settings.FlyLookSensitivity;
        _sceneSettings.FlyInvertY = _settings.FlyInvertY;
        _sceneSettings.FlySmoothing = _settings.FlySmoothing;
        if (FlySensitivityValue != null) FlySensitivityValue.Text = _settings.FlyLookSensitivity.ToString("0.00", CultureInfo.InvariantCulture);
        if (!_settings.FlySmoothing) { _pendingLookX = _pendingLookY = 0f; _flySmoothF = _flySmoothR = _flySmoothU = 0f; }
        SaveSettings();
        _renderer?.MarkDirty();
    }

    private void OnAnimationSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi || _renderer == null) return;
        _renderer.SetAnimationTime(e.NewValue);
        _renderer.MarkDirty();
        SyncActiveAnimationToOther(includePlayState: false);
        if (_scene != null && AnimationCombo.SelectedIndex >= 0 && AnimationCombo.SelectedIndex < _scene.Animations.Count)
            AnimationTimeText.Text = $"{FormatTime(e.NewValue)} / {FormatTime(_scene.Animations[AnimationCombo.SelectedIndex].Duration)}";
    }

    // ------------------------------------------------------------------ Hierarchy and mesh selection

    private void ResetHierarchy(ModelScene scene)
    {
        _selectedTreeNode = null;
        _selectedNodes[_activeSlot] = null;
        _expandedNodes.Clear();
        foreach (var top in scene.Tree) _expandedNodes.Add(top);
        _renderer?.SetSelectedMesh(-1);
        RefreshHierarchy();
        SelectionText.Text = scene.Tree.Count > 0
            ? Loc.T("sel.none")
            : Loc.T("insp.model.hierarchy.empty");
    }

    private void RefreshHierarchy()
    {
        var rows = new List<HierarchyRow>();
        if (_scene != null)
        {
            void Add(IEnumerable<SceneTreeNode> nodes, int depth)
            {
                if (depth > 60) return;
                foreach (var node in nodes)
                {
                    bool hasChildren = node.Children.Count > 0;
                    bool expanded = hasChildren && _expandedNodes.Contains(node);
                    rows.Add(new HierarchyRow
                    {
                        Glyph = hasChildren ? (expanded ? "▾" : "▸") : "",
                        HasChildren = hasChildren,
                        Label = string.IsNullOrWhiteSpace(node.Name) ? "—" : node.Name,
                        Detail = node.Detail ?? "",
                        Indent = new Thickness(depth * 12, 0, 0, 0),
                        Node = node
                    });
                    if (expanded) Add(node.Children, depth + 1);
                }
            }
            Add(_scene.Tree, 0);
        }

        _suppressUi = true;
        HierarchyList.ItemsSource = rows;
        HierarchyList.SelectedItem = _selectedTreeNode != null
            ? rows.FirstOrDefault(r => ReferenceEquals(r.Node, _selectedTreeNode))
            : null;
        _suppressUi = false;
    }

    private void OnHierarchyToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: HierarchyRow row })
        {
            if (!_expandedNodes.Add(row.Node)) _expandedNodes.Remove(row.Node);
            RefreshHierarchy();
        }
        e.Handled = true;
    }

    private void OnHierarchySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (HierarchyList.SelectedItem is not HierarchyRow row) return;
        SelectHierarchyNode(row.Node);
    }

    private void SelectHierarchyNode(SceneTreeNode node)
    {
        if (_scene == null) return;
        _selectedTreeNode = node;
        _selectedNodes[_activeSlot] = node;
        int meshIndex = FindMeshForNode(node, out int meshCount);
        _renderer?.SetSelectedMesh(meshIndex);
        SyncMeshSelection(meshIndex);
        UpdateSelectionText(node, meshIndex, meshCount);
        _renderer?.MarkDirty();
    }

    private void SyncMeshSelection(int meshIndex)
    {
        if (!_compareMode || !_syncAnim) return;
        int otherSlot = 1 - _activeSlot;
        var other = _renderers[otherSlot];
        var otherScene = _scenes[otherSlot];
        if (other == null || otherScene == null) return;
        int target = meshIndex >= 0 && meshIndex < otherScene.Meshes.Count ? meshIndex : -1;
        other.SetSelectedMesh(target);
        other.MarkDirty();
    }

    private int FindMeshForNode(SceneTreeNode node, out int meshCount)
    {
        meshCount = 0;
        if (_scene == null) return -1;
        var found = new List<int>();
        var nodeIds = new HashSet<int>();
        void Walk(SceneTreeNode n)
        {
            if (n.MeshIndex >= 0 && n.MeshIndex < _scene.Meshes.Count && !found.Contains(n.MeshIndex)) found.Add(n.MeshIndex);
            if (n.NodeIndex >= 0) nodeIds.Add(n.NodeIndex);
            foreach (var child in n.Children) Walk(child);
        }
        Walk(node);
        if (nodeIds.Count > 0)
        {
            for (int mi = 0; mi < _scene.Meshes.Count; mi++)
            {
                if (found.Contains(mi)) continue;
                int n = _scene.Meshes[mi].NodeIndex;
                for (int guard = 0; n >= 0 && n < _scene.Nodes.Count && guard < 10000; guard++)
                {
                    if (nodeIds.Contains(n)) { found.Add(mi); break; }
                    n = _scene.Nodes[n].Parent;
                }
            }
        }
        meshCount = found.Count;
        return found.Count > 0 ? found[0] : -1;
    }

    private void UpdateSelectionText(SceneTreeNode? node, int meshIndex, int meshCount)
    {
        if (_scene == null || meshIndex < 0 || meshIndex >= _scene.Meshes.Count)
        {
            SelectionText.Text = Loc.T("sel.none");
            return;
        }
        var mesh = _scene.Meshes[meshIndex];
        string meshName = string.IsNullOrWhiteSpace(mesh.Name) ? Loc.F("linux.meshName", meshIndex + 1) : mesh.Name;
        string material = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < _scene.Materials.Count ? _scene.Materials[mesh.MaterialIndex].Name : "";
        string info = Loc.F("sel.info", mesh.Indices.Length / 3, mesh.Vertices.Length)
            + (string.IsNullOrWhiteSpace(material) ? "" : $" · {material}");
        if (node != null && node.MeshIndex != meshIndex)
        {
            string groupName = string.IsNullOrWhiteSpace(node.Name) ? Loc.T("sel.group") : node.Name;
            SelectionText.Text = Loc.F(meshCount == 1 ? "sel.group1" : "sel.groupN", groupName, meshCount, meshName, info);
        }
        else
        {
            SelectionText.Text = Loc.F("sel.mesh", meshName, info);
        }
    }

    private void SelectMeshAtViewport(float x, float y)
    {
        if (_renderer == null || _scene == null) return;
        if (!_renderer.PickMesh(x, y, out int meshIndex, out _))
        {
            ClearSelection();
            return;
        }
        SelectMeshFromViewport(meshIndex);
    }

    private void ClearSelection()
    {
        if (_selectedTreeNode == null && (_renderer?.SelectedMeshIndex ?? -1) < 0) return;
        _selectedTreeNode = null;
        _selectedNodes[_activeSlot] = null;
        _renderer?.SetSelectedMesh(-1);
        SyncMeshSelection(-1);
        _suppressUi = true;
        HierarchyList.SelectedItem = null;
        _suppressUi = false;
        SelectionText.Text = Loc.T("sel.none");
        _renderer?.MarkDirty();
    }

    private void SelectMeshFromViewport(int meshIndex)
    {
        if (_scene == null || meshIndex < 0 || meshIndex >= _scene.Meshes.Count) return;
        SceneTreeNode? target = null;
        var parents = new Dictionary<SceneTreeNode, SceneTreeNode>();
        void Walk(SceneTreeNode n, SceneTreeNode? parent)
        {
            if (parent != null) parents[n] = parent;
            if (n.MeshIndex == meshIndex) target ??= n;
            foreach (var child in n.Children) Walk(child, n);
        }
        foreach (var root in _scene.Tree) Walk(root, null);

        _selectedTreeNode = target;
        _selectedNodes[_activeSlot] = target;
        _renderer?.SetSelectedMesh(meshIndex);
        SyncMeshSelection(meshIndex);
        if (target != null)
        {
            for (var p = target; parents.TryGetValue(p, out var parent); p = parent)
                _expandedNodes.Add(parent);
            RefreshHierarchy();
            UpdateSelectionText(target, meshIndex, 1);
        }
        else
        {
            _suppressUi = true;
            HierarchyList.SelectedItem = null;
            _suppressUi = false;
            UpdateSelectionText(null, meshIndex, 1);
        }
        _renderer?.MarkDirty();
    }

    // ------------------------------------------------------------------ Viewport input

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var surface = sender as Border ?? ViewportSurface;
        int slot = ReferenceEquals(surface, ViewportSurfaceB) ? 1 : 0;
        if (_compareMode && slot != _activeSlot) SwitchSlot(slot);
        var point = e.GetCurrentPoint(surface);
        if (point.Properties.IsLeftButtonPressed && _renderer != null
            && _renderer.TryPickGizmoAxis((float)point.Position.X, (float)point.Position.Y, out int gizmoAxis, out int gizmoSign))
        {
            ApplyGizmoAxisView(gizmoAxis, gizmoSign);
            e.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed) _orbiting = true;
        else if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) _panning = true;
        else return;
        _lastPoint = point.Position;
        _pressPoint = point.Position;
        _dragMoved = false;
        e.Pointer.Capture(surface);
        surface.Focus();
        e.Handled = true;
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_renderer == null) return;
        var surface = sender as Border ?? ViewportSurface;
        var point = e.GetCurrentPoint(surface);
        var pos = point.Position;
        if (!_orbiting && !_panning)
        {
            _renderer.UpdateGizmoHover((float)pos.X, (float)pos.Y);
            return;
        }
        double dx = pos.X - _lastPoint.X;
        double dy = pos.Y - _lastPoint.Y;
        _lastPoint = pos;
        if (Math.Abs(pos.X - _pressPoint.X) + Math.Abs(pos.Y - _pressPoint.Y) > 4) _dragMoved = true;

        if (_orbiting)
        {
            bool fly = _renderer.Camera.FlyMode;
            float sign = _sceneSettings.InvertCamera ? -1f : 1f;
            float lookScale = fly ? Math.Clamp(_sceneSettings.FlyLookSensitivity, 0.1f, 2.0f) : 1f;
            float ddy = (float)dy * sign * (fly && _sceneSettings.FlyInvertY ? -1f : 1f);
            if (fly && _sceneSettings.FlySmoothing)
            {
                _pendingLookX += (float)dx * sign;
                _pendingLookY += ddy;
            }
            else
            {
                _renderer.Camera.Orbit((float)dx * sign, ddy, lookScale);
            }
        }
        else
        {
            _renderer.Camera.Pan((float)dx, (float)dy, Math.Max(1f, (float)surface.Bounds.Height));
        }
        _renderer.MarkDirty();
        SyncCameraToOther();
        e.Handled = true;
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        bool wasLeftClick = _orbiting && !_dragMoved;
        _orbiting = false;
        _panning = false;
        e.Pointer.Capture(null);
        if (wasLeftClick && _scene != null && _renderer != null)
            SelectMeshAtViewport((float)_pressPoint.X, (float)_pressPoint.Y);
    }

    private void OnViewportPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_renderer == null) return;
        _renderer.Camera.Zoom((float)e.Delta.Y * 120f);
        _renderer.MarkDirty();
        SyncCameraToOther();
        e.Handled = true;
    }

    private void ApplyGizmoAxisView(int axis, int sign)
    {
        if (_renderer == null) return;
        float maxPitch = OrbitCamera.MaxPitch * 180f / MathF.PI;
        float yaw, pitch = 0f;
        switch (axis)
        {
            case 0: yaw = sign > 0 ? 90f : -90f; break;
            case 1: yaw = 0f; pitch = sign > 0 ? maxPitch : -maxPitch; break;
            default: yaw = sign > 0 ? 180f : 0f; break; // unity +Z = world -Z
        }
        _renderer.Camera.Orthographic = true;
        _renderer.Camera.SetAngles(yaw * MathF.PI / 180f, pitch * MathF.PI / 180f);
        if (OrthoToggle != null) OrthoToggle.IsChecked = true;
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        SyncCameraToOther();
    }

    // ------------------------------------------------------------------ Toolbar and inspector

    private void FrameModel(bool resetAngles)
    {
        if (_renderer == null || _scene == null) return;
        _renderer.Camera.Fit(_scene.Bounds, resetAngles);
        _renderer.MarkDirty();
        SyncCameraToOther();
    }

    private void OnFrameClick(object? sender, RoutedEventArgs e) => FrameModel(resetAngles: false);
    private void OnResetClick(object? sender, RoutedEventArgs e) => FrameModel(resetAngles: true);

    private void OnSceneTabClick(object? sender, RoutedEventArgs e) => ShowInspectorTab(scene: true);
    private void OnModelTabClick(object? sender, RoutedEventArgs e) => ShowInspectorTab(scene: false);

    private void ShowInspectorTab(bool scene)
    {
        if (ScenePanel != null) ScenePanel.IsVisible = scene;
        if (ModelPanel != null) ModelPanel.IsVisible = !scene;
        if (SceneTab != null) SceneTab.IsChecked = scene;
        if (ModelTab != null) ModelTab.IsChecked = !scene;
    }

    // ------------------------------------------------------------------ Compare A/B

    private void OnCompareClick(object? sender, RoutedEventArgs e)
    {
        SetCompareMode(CompareToggle.IsChecked == true);
    }

    private void SetCompareMode(bool enabled)
    {
        if (enabled && _renderers[1] == null)
        {
            StatusText.Text = Loc.T("compare.unavailable");
            UpdateCompareUi();
            return;
        }
        if (_compareMode == enabled)
        {
            UpdateCompareUi();
            return;
        }
        ObserveHistory();
        if (!enabled)
        {
            if (_activeSlot != 0) SwitchSlotCore(0);
            _compareMode = false;
        }
        else
        {
            _compareMode = true;
        }
        UpdateCompareUi();
        if (_compareMode && _syncCamera)
        {
            int otherSlot = 1 - _activeSlot;
            var other = _renderers[otherSlot];
            if (_renderer != null && other != null && _scenes[_activeSlot] != null && _scenes[otherSlot] != null)
            {
                CopyCamera(_renderer.Camera, other.Camera);
                other.MarkDirty();
            }
        }
        for (int i = 0; i < 2; i++) { var r = _renderers[i]; if (r != null) { _bmpWBySlot[i] = 0; r.MarkDirty(); } }
        UpdateCompareUi();
        UpdateHistoryUi();
    }

    private void UpdateCompareUi()
    {
        bool sideMode = _compareMode && _compareViewMode == "side";
        if (CompareToggle != null) CompareToggle.IsChecked = _compareMode;
        if (CompareBar != null) CompareBar.IsVisible = _compareMode;
        if (CompareSplitter != null) CompareSplitter.IsVisible = sideMode;
        if (ViewportSurfaceB != null) ViewportSurfaceB.IsVisible = sideMode;
        if (ViewportPanes != null)
        {
            ViewportPanes.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ViewportPanes.ColumnDefinitions[1].Width = new GridLength(sideMode ? 2 : 0, GridUnitType.Pixel);
            ViewportPanes.ColumnDefinitions[2].Width = new GridLength(sideMode ? 1 : 0, GridUnitType.Star);
        }
        if (SyncCameraCheck != null)
        {
            _suppressUi = true;
            SyncCameraCheck.IsChecked = _syncCamera;
            SyncAnimCheck.IsChecked = _syncAnim;
            _suppressUi = false;
        }
        string nameA = _scenes[0] != null ? _scenes[0]!.FileName : Loc.T("compare.empty");
        string nameB = _scenes[1] != null ? _scenes[1]!.FileName : Loc.T("compare.empty");
        if (SlotAButton != null) SlotAButton.Content = "A: " + nameA;
        if (SlotBButton != null) SlotBButton.Content = "B: " + nameB;
        var activeBrush = new SolidColorBrush(Avalonia.Media.Color.Parse("#6C55FF"));
        var idleBrush = new SolidColorBrush(Avalonia.Media.Color.Parse("#2B3352"));
        if (ViewportSurface != null) ViewportSurface.BorderBrush = _compareMode && _activeSlot == 0 ? activeBrush : idleBrush;
        if (ViewportSurfaceB != null) ViewportSurfaceB.BorderBrush = _compareMode && _activeSlot == 1 ? activeBrush : idleBrush;
        if (CompareInfoText != null)
        {
            string active = _activeSlot == 0 ? "A" : "B";
            CompareInfoText.Text = _scenes[1] == null
                ? Loc.F("compare.active1", active)
                : Loc.F("compare.active2", active, nameA, nameB);
        }
    }

    private void OnSlotAClick(object? sender, RoutedEventArgs e) => SwitchSlot(0);
    private void OnSlotBClick(object? sender, RoutedEventArgs e) => SwitchSlot(1);

    private void SwitchSlot(int slot)
    {
        if (!_compareMode || slot == _activeSlot || slot < 0 || slot > 1 || _renderers[slot] == null) return;
        ObserveHistory();
        SwitchSlotCore(slot);
    }

    private void SwitchSlotCore(int slot)
    {
        if (slot == _activeSlot || slot < 0 || slot > 1 || _renderers[slot] == null) return;
        _selectedNodes[_activeSlot] = _selectedTreeNode;
        _expandedBySlot[_activeSlot] = _expandedNodes;
        _activeSlot = slot;
        _renderer = _renderers[slot];
        _scene = _scenes[slot];
        _currentPath = _paths[slot];
        _selectedTreeNode = _selectedNodes[slot];
        _expandedNodes = _expandedBySlot[slot];
        _flyKeys.Clear();
        _pendingLookX = _pendingLookY = _flySmoothF = _flySmoothR = _flySmoothU = 0f;
        _switchingSlot = true;
        try
        {
            if (_scene != null)
            {
                RefreshHierarchy();
                ShowModelInfo(_scene);
                LoadOnionProfileForScene(_scene);
                ApplyOnionSettings();
                _suppressUi = true;
                AnimationCombo.ItemsSource = _scene.Animations.Select(a => a.Name).ToList();
                int animIndex = _selectedAnim[slot];
                if (animIndex < 0 && _scene.Animations.Count > 0) animIndex = 0;
                AnimationCombo.SelectedIndex = animIndex >= 0 && animIndex < _scene.Animations.Count ? animIndex : -1;
                _suppressUi = false;
                if (animIndex >= 0 && animIndex < _scene.Animations.Count) SelectAnimation(animIndex);
                else
                {
                    PlayButton.IsEnabled = false;
                    AnimationSlider.IsEnabled = false;
                    AnimationTimeText.Text = Loc.T("linux.noAnim");
                }
                _renderer?.SetSelectedMesh(-1);
                if (_selectedTreeNode != null)
                {
                    int meshIndex = FindMeshForNode(_selectedTreeNode, out int meshCount);
                    _renderer?.SetSelectedMesh(meshIndex);
                    UpdateSelectionText(_selectedTreeNode, meshIndex, meshCount);
                }
                else UpdateSelectionText(null, -1, 0);
                Title = Loc.F("title.file", _scene.FileName);
            }
            else
            {
                _suppressUi = true;
                HierarchyList.ItemsSource = new List<HierarchyRow>();
                AnimationCombo.ItemsSource = new List<string>();
                AnimationCombo.SelectedIndex = -1;
                AnimationSlider.Value = 0;
                AnimationSlider.IsEnabled = false;
                PlayButton.IsEnabled = false;
                PlayButton.Content = Loc.T("insp.model.anim.play");
                _suppressUi = false;
                AnimationTimeText.Text = Loc.T("linux.noAnim");
                ModelInfoText.Text = Loc.F("compare.paneEmpty", slot == 0 ? "A" : "B");
                if (ModelStatsText != null) ModelStatsText.Text = "";
                SelectionText.Text = Loc.T("sel.none");
                Title = Loc.T("linux.title");
            }
            SyncUiFromSettings();
            UpdateCompareUi();
            UpdateHistoryUi();
        }
        finally { _switchingSlot = false; }
        _renderer?.MarkDirty();
        _renderers[0]?.MarkDirty();
        _renderers[1]?.MarkDirty();
    }

    private void OnSyncCameraClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _syncCamera = SyncCameraCheck.IsChecked == true;
        _settings.SyncCamera = _syncCamera;
        if (_syncCamera)
        {
            int otherSlot = 1 - _activeSlot;
            var other = _renderers[otherSlot];
            if (_renderer != null && other != null && _scenes[_activeSlot] != null && _scenes[otherSlot] != null)
            {
                CopyCamera(_renderer.Camera, other.Camera);
                other.MarkDirty();
            }
        }
        SaveSettings();
    }

    private void OnSyncAnimClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _syncAnim = SyncAnimCheck.IsChecked == true;
        _settings.SyncAnim = _syncAnim;
        if (_syncAnim)
        {
            SyncActiveAnimationToOther(includePlayState: true);
            if (_renderer != null) SyncMeshSelection(_renderer.SelectedMeshIndex);
        }
        SaveSettings();
    }

    private async void OnExportCompareClick(object? sender, RoutedEventArgs e)
    {
        if (!_compareMode || _renderers[0] == null || _renderers[1] == null || _scenes[0] == null || _scenes[1] == null)
        {
            StatusText.Text = Loc.T("compare.exportNeedBoth");
            return;
        }
        try
        {
            string suggested = System.IO.Path.GetFileNameWithoutExtension(_scenes[0]!.FileName) + "_vs_"
                + System.IO.Path.GetFileNameWithoutExtension(_scenes[1]!.FileName) + "_AB.png";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("dlg.saveab.title"),
                SuggestedFileName = suggested,
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType(Loc.T("dlg.pngImage")) { Patterns = new[] { "*.png" } } }
            });
            string? path = file?.TryGetLocalPath() ?? file?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            ExportCompareToFile(path);
            StatusText.Text = Loc.F("compare.exported", path);
            _renderers[0]!.MarkDirty();
            _renderers[1]!.MarkDirty();
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.F("toast.exportab.fail", ex.Message);
        }
    }

    /// <summary>Renders both compare panes and saves them side by side as one PNG.</summary>
    private void ExportCompareToFile(string path)
    {
        string tmpA = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chowme_linux_ab_a.png");
        string tmpB = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chowme_linux_ab_b.png");
        try
        {
            _renderers[0]!.SaveScreenshot(tmpA);
            _renderers[1]!.SaveScreenshot(tmpB);
            using var a = SixLabors.ImageSharp.Image.Load<Rgba32>(tmpA);
            using var b = SixLabors.ImageSharp.Image.Load<Rgba32>(tmpB);
            int gap = 6;
            int width = a.Width + b.Width + gap;
            int height = Math.Max(a.Height, b.Height);
            using var result = new SixLabors.ImageSharp.Image<Rgba32>(width, height);
            var bg = new Rgba32(28, 22, 20, 255);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) result[x, y] = bg;
            void Blit(SixLabors.ImageSharp.Image<Rgba32> src, int offsetX)
            {
                int offsetY = (height - src.Height) / 2;
                for (int y = 0; y < src.Height; y++)
                    for (int x = 0; x < src.Width; x++)
                        result[x + offsetX, y + offsetY] = src[x, y];
            }
            Blit(a, 0);
            Blit(b, a.Width + gap);
            SixLabors.ImageSharp.ImageExtensions.SaveAsPng(result, path);
        }
        finally
        {
            try { if (File.Exists(tmpA)) File.Delete(tmpA); } catch { /* best effort */ }
            try { if (File.Exists(tmpB)) File.Delete(tmpB); } catch { /* best effort */ }
        }
    }

    private void OnGridClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.ShowGrid = GridToggle.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnWireClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.Wireframe = WireToggle.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnShadowClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.Shadows = ShadowToggle.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnFaceClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.FaceOrientation = FaceToggle.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnFlyClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer == null) return;
        bool fly = FlyToggle.IsChecked == true;
        if (fly && OrthoToggle.IsChecked == true)
        {
            OrthoToggle.IsChecked = false;
            _renderer.Camera.Orthographic = false;
        }
        _flyKeys.Clear();
        _pendingLookX = _pendingLookY = 0f;
        _flySmoothF = _flySmoothR = _flySmoothU = 0f;
        _renderer.Camera.SetFlyMode(fly);
        _renderer.MarkDirty();
        SyncCameraToOther();
    }

    private static bool IsFlyKey(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E
        or Key.Up or Key.Down or Key.Left or Key.Right;

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        _flyKeys.Remove(e.Key);
    }

    private void UpdateFlyCamera(double dt)
    {
        if (_renderer == null || !_renderer.Camera.FlyMode)
        {
            if (_flyKeys.Count > 0) _flyKeys.Clear();
            _pendingLookX = _pendingLookY = _flySmoothF = _flySmoothR = _flySmoothU = 0f;
            return;
        }
        float forward = 0f, right = 0f, up = 0f;
        if (_flyKeys.Contains(Key.W) || _flyKeys.Contains(Key.Up)) forward += 1f;
        if (_flyKeys.Contains(Key.S) || _flyKeys.Contains(Key.Down)) forward -= 1f;
        if (_flyKeys.Contains(Key.D) || _flyKeys.Contains(Key.Right)) right += 1f;
        if (_flyKeys.Contains(Key.A) || _flyKeys.Contains(Key.Left)) right -= 1f;
        if (_flyKeys.Contains(Key.Q)) up += 1f;
        if (_flyKeys.Contains(Key.E)) up -= 1f;
        bool fast = _flyKeys.Contains(Key.LeftShift) || _flyKeys.Contains(Key.RightShift);
        bool smoothed = _sceneSettings.FlySmoothing;
        if (smoothed)
        {
            const float rate = 12f;
            float blend = 1f - MathF.Exp(-(float)dt * rate);
            _flySmoothF += (forward - _flySmoothF) * blend;
            _flySmoothR += (right - _flySmoothR) * blend;
            _flySmoothU += (up - _flySmoothU) * blend;
            forward = _flySmoothF; right = _flySmoothR; up = _flySmoothU;
        }
        if (smoothed || MathF.Abs(forward) > 0.001f || MathF.Abs(right) > 0.001f || MathF.Abs(up) > 0.001f)
        {
            if (_renderer.Camera.MoveFly(forward, right, up, (float)dt, fast, _sceneSettings.FlySpeed, _sceneSettings.FlyFastMultiplier)) { _renderer.MarkDirty(); SyncCameraToOther(); }
        }
        if (smoothed && (MathF.Abs(_pendingLookX) > 0.0001f || MathF.Abs(_pendingLookY) > 0.0001f))
        {
            float lookBlend = 1f - MathF.Exp(-(float)dt * 18f);
            float lx = _pendingLookX * lookBlend;
            float ly = _pendingLookY * lookBlend;
            _pendingLookX -= lx;
            _pendingLookY -= ly;
            _renderer.Camera.Orbit(lx, ly, Math.Clamp(_sceneSettings.FlyLookSensitivity, 0.1f, 2.0f));
            _renderer.MarkDirty();
            SyncCameraToOther();
        }
    }

    private void OnOrthoClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer != null) _renderer.Camera.Orthographic = OrthoToggle.IsChecked == true;
        _renderer?.MarkDirty();
        SyncCameraToOther();
    }

    private void OnDoubleSidedClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.DoubleSided = DoubleSidedToggle.IsChecked == true;
        _renderer?.RefreshDoubleSided();
        _renderer?.MarkDirty();
    }

    private void OnMatCapClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.MatCapEnabled = MatCapToggle.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnMatCapChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (sender == MatCapIntensitySlider)
        {
            _sceneSettings.MatCapIntensity = (float)MatCapIntensitySlider.Value;
            if (MatCapIntensityValue != null) MatCapIntensityValue.Text = MatCapIntensitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else if (sender == MatCapRotationSlider)
        {
            _sceneSettings.MatCapRotationDeg = (float)MatCapRotationSlider.Value;
            if (MatCapRotationValue != null) MatCapRotationValue.Text = ((int)MatCapRotationSlider.Value) + "°";
        }
        _renderer?.MarkDirty();
    }

    private void OnMatCapPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || _initializing) return;
        var combo = sender as ComboBox ?? MatCapPresetCombo;
        if (combo == null) return;
        string preset = combo.SelectedIndex switch { 1 => "warm", 2 => "metal", 3 => "toon", _ => "neutral" };
        _sceneSettings.MatCapPreset = preset;
        _settings.MatCapPreset = preset;
        SaveSettings();
        _renderer?.MarkDirty();
    }

    private void OnAutoReloadClick(object? sender, RoutedEventArgs e)
    {
        _settings.AutoReloadModels = AutoReloadCheck.IsChecked == true;
        SaveSettings();
        if (_settings.AutoReloadModels)
        {
            for (int i = 0; i < 2; i++) if (!string.IsNullOrWhiteSpace(_paths[i])) StartModelWatcher(i, _paths[i]!);
        }
        else
        {
            for (int i = 0; i < 2; i++) DisposeModelWatcher(i);
        }
    }

    private void OnMaterialsClick(object? sender, RoutedEventArgs e) => OpenMaterialsWindow();
    private void OnEffectsClick(object? sender, RoutedEventArgs e) => OpenEffectsWindow();
    private void OnStatsClick(object? sender, RoutedEventArgs e) => OpenStatsWindow();
    private void OnShortcutsClick(object? sender, RoutedEventArgs e) => OpenShortcutsWindow();

    private static bool IsShortcutFor(Key key, string id, string fallback, Dictionary<string, string> shortcuts)
    {
        string name = shortcuts.TryGetValue(id, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
        return Enum.TryParse<Key>(name, true, out var parsed) && parsed == key;
    }

    private void OpenMaterialsWindow()
    {
        if (_scene == null || _renderer == null)
        {
            StatusText.Text = Loc.T("materials.needModel");
            return;
        }
        int selected = _renderer.SelectedMeshIndex >= 0 ? _renderer.SelectedMeshIndex : -1;
        var targetScene = _scene;
        Action collapsedChanged = () =>
        {
            string key = !string.IsNullOrWhiteSpace(targetScene.FilePath) ? targetScene.FilePath : targetScene.FileName;
            _settings.CollapsedMaterials ??= new Dictionary<string, List<string>>();
            _settings.CollapsedMaterials[key] = targetScene.CollapsedMaterials.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            SaveSettings();
        };
        var window = new MaterialEditorWindow(targetScene, _renderer, () => { ObserveHistory(); _renderer?.MarkDirty(); }, selected, collapsedChanged);
        window.Closed += (_, _) => SaveSettings();
        window.Show();
    }

    private void OpenEffectsWindow()
    {
        var window = new EffectsWindow(_sceneSettings, () =>
        {
            _settings.Shading = _sceneSettings.Shading;
            _settings.MatCap = _sceneSettings.MatCapEnabled;
            _settings.MatCapPreset = _sceneSettings.MatCapPreset;
            _settings.Parallax = _sceneSettings.ParallaxEnabled;
            _settings.Tessellation = _sceneSettings.TessellationEnabled;
            _renderer?.RefreshObjectShaders();
            _renderer?.MarkDirty();
            SyncUiFromSettings();
            SaveSettings();
        });
        window.Show();
    }

    private void OpenStatsWindow()
    {
        var window = new StatsWindow(BuildStatsText);
        window.Show();
    }

    private string BuildStatsText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Loc.F("stats.fps", _displayFps, _displayMs));
        var r = _renderer;
        if (r != null)
        {
            sb.AppendLine(Loc.F("stats.trisLine", r.LastTriangles, r.LastVisibleMeshStats.Count));
            sb.AppendLine(Loc.F("stats.cache", RenderCache.Bc7Hits, RenderCache.Bc7Misses, RenderCache.TessHits, RenderCache.TessMisses));
        }
        var scene = _scene;
        if (scene != null)
        {
            long vertices = scene.Meshes.Sum(m => (long)m.Vertices.Length);
            long triangles = scene.Meshes.Sum(m => (long)(m.Indices.Length / 3));
            int bones = scene.Meshes.Sum(m => m.Skin?.BoneNodes?.Length ?? 0);
            int morphs = scene.Meshes.Sum(m => m.MorphTargets.Count);
            sb.AppendLine();
            sb.AppendLine(scene.FileName);
            sb.AppendLine(Loc.F("stats.scene1", scene.FormatName, scene.Meshes.Count, triangles, vertices));
            sb.AppendLine(Loc.F("stats.scene2", scene.Materials.Count, scene.Textures.Count, scene.Animations.Count));
            sb.AppendLine(Loc.F("stats.scene3", bones, morphs));
            sb.AppendLine(Loc.F("stats.importLine", FormatBytes(scene.FileSizeBytes), scene.ImportSeconds));
            if (r != null)
            {
                sb.AppendLine();
                foreach (var stat in r.LastVisibleMeshStats.Take(12))
                    sb.AppendLine($"{stat.Name}: {stat.Triangles:N0} tris");
            }
        }
        return sb.ToString();
    }

    private void OpenShortcutsWindow()
    {
        var copy = new Dictionary<string, string>(_settings.Shortcuts);
        var window = new ShortcutsWindow(copy, map =>
        {
            _settings.Shortcuts = map;
            SaveSettings();
            StatusText.Text = Loc.T("toast.shortcuts");
        });
        window.Show();
    }

    private void OnCompareViewChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || _initializing) return;
        var combo = sender as ComboBox ?? CompareViewCombo;
        _compareViewMode = combo?.SelectedIndex switch { 1 => "curtain", 2 => "diff", _ => "side" };
        _lastDiffPercent = -1;
        UpdateCompareUi();
        _renderers[0]?.MarkDirty();
        _renderers[1]?.MarkDirty();
    }

    private void OnCurtainSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        _curtainFraction = (float)Math.Clamp(CurtainSlider?.Value ?? 0.5, 0.0, 1.0);
        if (_compareMode && _compareViewMode == "curtain") { _renderers[0]?.MarkDirty(); _renderers[1]?.MarkDirty(); }
    }

    private void OnParallaxClick(object? sender, RoutedEventArgs e)
    {
        bool on = ParallaxToggle.IsChecked == true;
        _sceneSettings.ParallaxEnabled = on;
        if (on && _sceneSettings.TessellationEnabled)
        {
            _sceneSettings.TessellationEnabled = false;
            if (TessellationToggle != null) TessellationToggle.IsChecked = false;
        }
        _renderer?.RefreshObjectShaders();
        _renderer?.MarkDirty();
    }

    private void OnParallaxChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (sender == ParallaxDepthSlider)
        {
            _sceneSettings.ParallaxDepth = (float)ParallaxDepthSlider.Value;
            if (ParallaxDepthValue != null) ParallaxDepthValue.Text = ParallaxDepthSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }
        _renderer?.MarkDirty();
    }

    private void OnTessellationClick(object? sender, RoutedEventArgs e)
    {
        bool on = TessellationToggle.IsChecked == true;
        _sceneSettings.TessellationEnabled = on;
        if (on && _sceneSettings.ParallaxEnabled)
        {
            _sceneSettings.ParallaxEnabled = false;
            if (ParallaxToggle != null) ParallaxToggle.IsChecked = false;
        }
        _renderer?.RefreshObjectShaders();
        _renderer?.MarkDirty();
    }

    private void OnShadingChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.Shading = ShadingCombo.SelectedIndex switch { 1 => "toon", 2 => "anime", _ => "pbr" };
        BuildShaderTweaksPanel();
        _renderer?.MarkDirty();
    }

    // ------------------------------------------------------------------ Model tab: shader tweaks

    private StackPanel ShaderTargetPanel => _activeShaderGroup?.Content as StackPanel ?? ShaderTweaksPanel;

    private void BuildShaderTweaksPanel()
    {
        if (ShaderTweaksPanel == null) return;
        bool previousSuppress = _suppressUi;
        _suppressUi = true;
        ShaderTweaksPanel.Children.Clear();
        _activeShaderGroup = null;
        var s = _sceneSettings;
        bool stylized = s.Shading is "toon" or "anime";
        bool anime = s.Shading == "anime";

        AddShaderGroup("common", Loc.T("fx.shaders.section.common"));
        AddShaderSlider("shadowstrength", Loc.T("fx.shaders.shadowstrength"), 0, 1, s.ShadowStrength, "0.00", v => s.ShadowStrength = (float)v);
        AddShaderSlider("normalstrength", Loc.T("fx.shaders.normalstrength"), 0, 2, s.NormalStrength, "0.00", v => s.NormalStrength = (float)v);

        if (stylized)
        {
            AddShaderGroup("toon", Loc.T(anime ? "fx.shaders.section.toonAnime" : "fx.shaders.toon"));
            AddShaderSlider("cutoff", Loc.T("insp.model.tweaks.cutoff"), -0.5, 0.5, s.ToonCutoff, "+0.00;-0.00;0.00", v => s.ToonCutoff = (float)v);
            AddShaderSlider("softness", Loc.T("insp.model.tweaks.softness"), 0, 1, s.ToonSoftness, "0.00", v => s.ToonSoftness = (float)v);
            AddShaderSlider("shadow", Loc.T("insp.model.tweaks.shadow"), 0, 1.5, s.ToonShadow, "0.00", v => s.ToonShadow = (float)v);
            AddShaderSlider("rim", Loc.T("fx.shaders.rim"), 0, 2, s.ToonRim, "0.00", v => s.ToonRim = (float)v);
            AddShaderSlider("rimpower", Loc.T("fx.shaders.rimpower"), 1, 12, s.ToonRimPower, "0.0", v => s.ToonRimPower = (float)v);
            AddShaderSlider("rimmix", Loc.T("fx.shaders.rimmix"), 0, 1, s.ToonRimLightingMix, "0.00", v => s.ToonRimLightingMix = (float)v);
            if (anime) AddShaderColorRow(Loc.T("fx.shaders.rimcolor"), () => s.ToonRimColor, v => s.ToonRimColor = v);
            AddShaderSlider("lightmix", Loc.T("fx.shaders.lightmix"), 0, 1, s.ToonLightMix, "0.00", v => s.ToonLightMix = (float)v);
            if (anime)
            {
                AddShaderSlider("highlight", Loc.T("fx.shaders.highlight"), 0, 2, s.ToonHighlight, "0.00", v => s.ToonHighlight = (float)v);
                AddShaderSlider("highlightsize", Loc.T("fx.shaders.highlightsize"), 0, 1, s.ToonHighlightSize, "0.00", v => s.ToonHighlightSize = (float)v);
                AddShaderSlider("highlightsharp", Loc.T("fx.shaders.highlightsharp"), 2, 128, s.ToonHighlightSharpness, "0", v => s.ToonHighlightSharpness = (float)v);
                AddShaderColorRow(Loc.T("fx.shaders.highlightcolor"), () => s.ToonHighlightColor, v => s.ToonHighlightColor = v);
            }
            AddShaderSlider("emissive", Loc.T("fx.shaders.emissive"), 0, 8, s.EmissiveBoost, "0.00", v => s.EmissiveBoost = (float)v);
            AddShaderColorRow(Loc.T("fx.shaders.shadecolor"), () => s.ToonShadeColor, v => s.ToonShadeColor = v);
            if (anime)
            {
                AddShaderSlider("outlinewidth", Loc.T("insp.model.tweaks.outline.width"), 0, 0.5, s.OutlineWidth, "0.00", v => s.OutlineWidth = (float)v);
                AddShaderColorRow(Loc.T("insp.model.tweaks.outline.color"), () => s.OutlineColor, v => s.OutlineColor = v);

                AddShaderGroup("anime", Loc.T("fx.shaders.section.anime"));
                AddShaderSlider("texbright", Loc.T("fx.shaders.animetexbright"), 0, 3, s.AnimeTextureBrightness, "0.00", v => s.AnimeTextureBrightness = (float)v);
                AddShaderSlider("shadowsoftness", Loc.T("fx.shaders.shadowsoftness"), 0, 1, s.AnimeShadowSoftness, "0.00", v => s.AnimeShadowSoftness = (float)v);
                AddShaderCheck("receiveshadow", Loc.T("fx.shaders.receiveshadow"), s.AnimeReceiveShadow, v => s.AnimeReceiveShadow = v);
                AddShaderCheck("shadowedge", Loc.T("fx.shaders.shadowedge"), s.ShadowEdge, v => s.ShadowEdge = v, rebuild: true);
                if (s.ShadowEdge)
                {
                    AddShaderSlider("shadowedgeintensity", Loc.T("fx.shaders.shadowedge.intensity"), 0, 2, s.ShadowEdgeIntensity, "0.00", v => s.ShadowEdgeIntensity = (float)v);
                    AddShaderSlider("shadowedgewidth", Loc.T("fx.shaders.shadowedge.width"), 0, 4, s.ShadowEdgeWidth, "0.00", v => s.ShadowEdgeWidth = (float)v);
                    AddShaderColorRow(Loc.T("fx.shaders.shadowedge.color"), () => s.ShadowEdgeColor, v => s.ShadowEdgeColor = v);
                }
                AddShaderCheck("threeshade", Loc.T("fx.shaders.threeshade"), s.ThreeShade, v => s.ThreeShade = v, rebuild: true);
                if (s.ThreeShade)
                {
                    AddShaderSlider("secondshade", Loc.T("fx.shaders.secondshade"), -1, 1, s.SecondShadeThreshold, "0.00", v => s.SecondShadeThreshold = (float)v);
                    AddShaderSlider("secondshadesmooth", Loc.T("fx.shaders.secondshade.smooth"), 0, 1, s.SecondShadeSmooth, "0.00", v => s.SecondShadeSmooth = (float)v);
                    AddShaderColorRow(Loc.T("fx.shaders.secondshade.color"), () => s.SecondShadeColor, v => s.SecondShadeColor = v);
                }
                AddShaderCheck("softgradient", Loc.T("fx.shaders.softgradient"), s.SoftGradient, v => s.SoftGradient = v, rebuild: true);
                if (s.SoftGradient)
                {
                    AddShaderSlider("softgradientintensity", Loc.T("fx.shaders.softgradient.intensity"), 0, 3, s.SoftGradientIntensity, "0.00", v => s.SoftGradientIntensity = (float)v);
                    AddShaderSlider("softgradientrange", Loc.T("fx.shaders.softgradient.range"), 0, 3, s.SoftGradientRange, "0.00", v => s.SoftGradientRange = (float)v);
                    AddShaderColorRow(Loc.T("fx.shaders.softgradient.color"), () => s.SoftGradientColor, v => s.SoftGradientColor = v);
                }
                AddShaderSlider("hairhighlight", Loc.T("fx.shaders.hairhighlight"), 0, 1, s.HairHighlightValue, "0.00", v => s.HairHighlightValue = (float)v);
                AddShaderColorRow(Loc.T("fx.shaders.haircolor"), () => s.HairColor, v => s.HairColor = v);
                AddShaderSlider("animeemissive", Loc.T("fx.shaders.animeemissive"), 0, 4, s.AnimeEmissiveIntensity, "0.00", v => s.AnimeEmissiveIntensity = (float)v);
                AddShaderColorRow(Loc.T("fx.shaders.animeemissive.color"), () => s.AnimeEmissiveColor, v => s.AnimeEmissiveColor = v);
                AddShaderSlider("metalintensity", Loc.T("fx.shaders.metalintensity"), 0, 2, s.MetalIntensity, "0.00", v => s.MetalIntensity = (float)v);
                AddShaderCheck("softlight", Loc.T("fx.shaders.softlight"), s.SoftLight, v => s.SoftLight = v, rebuild: true);
                if (s.SoftLight)
                    AddShaderSlider("softlighthighlight", Loc.T("fx.shaders.softlight.highlight"), 0, 1, s.SoftLightHighlight, "0.00", v => s.SoftLightHighlight = (float)v);
                AddShaderCheck("rimlightcolor", Loc.T("fx.shaders.rimlightcolor"), s.AnimeRimUseLightColor, v => s.AnimeRimUseLightColor = v);
                AddShaderSlider("animealpha", Loc.T("fx.shaders.animealpha"), 0, 1, s.AnimeAlphaValue, "0.00", v => s.AnimeAlphaValue = (float)v);

                AddShaderGroup("halftone", Loc.T("fx.shaders.section.halftone"));
                AddShaderCheck("halftone", Loc.T("fx.shaders.halftone.enabled"), s.Halftone, v => s.Halftone = v, rebuild: true);
                if (s.Halftone)
                {
                    AddShaderChoice(Loc.T("fx.shaders.halftone.type"), new[] { Loc.T("fx.shaders.halftone.type.dots"), Loc.T("fx.shaders.halftone.type.lines"), Loc.T("fx.shaders.halftone.type.cross") }, s.PatternType, i => s.PatternType = i);
                    AddShaderChoice(Loc.T("fx.shaders.halftone.apply"), new[] { Loc.T("fx.shaders.halftone.apply.shadow"), Loc.T("fx.shaders.halftone.apply.second"), Loc.T("fx.shaders.halftone.apply.all") }, s.PatternApply, i => s.PatternApply = i);
                    AddShaderChoice(Loc.T("fx.shaders.halftone.source"), new[] { Loc.T("fx.shaders.halftone.source.math"), Loc.T("fx.shaders.halftone.source.texture") }, s.PatternSource, i => s.PatternSource = i);
                    AddShaderChoice(Loc.T("fx.shaders.halftone.space"), new[] { Loc.T("fx.shaders.halftone.space.surface"), Loc.T("fx.shaders.halftone.space.screen") }, s.PatternSpace, i => s.PatternSpace = i);
                    AddShaderSlider("halftonedensity", Loc.T("fx.shaders.halftone.density"), 4, 200, s.PatternDensity, "0", v => s.PatternDensity = (float)v);
                    AddShaderSlider("halftoneminpx", Loc.T("fx.shaders.halftone.minpx"), 0.5, 16, s.PatternMinPx, "0.0", v => s.PatternMinPx = (float)v);
                    AddShaderSlider("halftonescreencells", Loc.T("fx.shaders.halftone.screencells"), 4, 160, s.PatternScreenCells, "0", v => s.PatternScreenCells = (float)v);
                    AddShaderSlider("halftonerefdistance", Loc.T("fx.shaders.halftone.refdistance"), 0.5, 10, s.PatternRefDistance, "0.0", v => s.PatternRefDistance = (float)v);
                    AddShaderSlider("halftonedistancescale", Loc.T("fx.shaders.halftone.distancescale"), 0, 1, s.PatternDistanceScale, "0.00", v => s.PatternDistanceScale = (float)v);
                    AddShaderSlider("halftoneangle", Loc.T("fx.shaders.halftone.angle"), 0, 180, s.PatternAngle, "0", v => s.PatternAngle = (float)v);
                    AddShaderSlider("halftonerange", Loc.T("fx.shaders.halftone.range"), 0, 1, s.PatternRangeStart, "0.00", v => s.PatternRangeStart = (float)v);
                    AddShaderSlider("halftonerangeend", Loc.T("fx.shaders.halftone.rangeend"), 0, 1, s.PatternRangeEnd, "0.00", v => s.PatternRangeEnd = (float)v);
                    AddShaderSlider("halftonesoftness", Loc.T("fx.shaders.halftone.softness"), 0, 0.5, s.PatternSoftness, "0.00", v => s.PatternSoftness = (float)v);
                    AddShaderSlider("halftonestrength", Loc.T("fx.shaders.halftone.strength"), 0, 1, s.PatternStrength, "0.00", v => s.PatternStrength = (float)v);
                    AddShaderColorRow(Loc.T("fx.shaders.halftone.color"), () => s.PatternColor, v => s.PatternColor = v);
                }

                AddShaderGroup("face", Loc.T("fx.shaders.section.face"));
                AddShaderCheck("facemode", Loc.T("fx.shaders.face.mode"), s.FaceMode, v => s.FaceMode = v, rebuild: true);
                if (s.FaceMode)
                {
                    AddShaderSlider("faceuvscale", Loc.T("fx.shaders.face.uvscale"), 0.1, 4, s.FaceShadowUVScale, "0.00", v => s.FaceShadowUVScale = (float)v);
                    AddShaderSlider("faceoffsetx", Loc.T("fx.shaders.face.offsetx"), -2, 2, s.FaceShadowUVOffsetX, "0.00", v => s.FaceShadowUVOffsetX = (float)v);
                    AddShaderSlider("faceoffsety", Loc.T("fx.shaders.face.offsety"), -2, 2, s.FaceShadowUVOffsetY, "0.00", v => s.FaceShadowUVOffsetY = (float)v);
                    AddShaderCheck("faceflip", Loc.T("fx.shaders.face.flip"), s.FlipUvFace, v => s.FlipUvFace = v);
                }
            }
        }
        else
        {
            AddShaderGroup("pbr", Loc.T("fx.shaders.section.pbr"));
            AddShaderSlider("specular", Loc.T("fx.shaders.specularscale"), 0, 2, s.SpecularScale, "0.00", v => s.SpecularScale = (float)v);
            AddShaderSlider("emissive", Loc.T("fx.shaders.emissive"), 0, 8, s.EmissiveBoost, "0.00", v => s.EmissiveBoost = (float)v);
        }

        _activeShaderGroup = null;
        var reset = new Button
        {
            Content = Loc.T("insp.model.tweaks.reset"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 4),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0)
        };
        reset.Click += (_, _) =>
        {
            _sceneSettings.ResetShaderTweaks();
            BuildShaderTweaksPanel();
            _renderer?.MarkDirty();
        };
        ShaderTweaksPanel.Children.Add(reset);
        _suppressUi = previousSuppress;
    }

    private void AddShaderGroup(string key, string title)
    {
        bool expanded = !_collapsedShaderGroups.TryGetValue(key, out bool saved) || saved;
        var body = new StackPanel { Spacing = 4 };
        var section = new CollapsibleSection { Title = title, IsExpanded = expanded, Content = body };
        section.ExpandedChanged += (_, _) => _collapsedShaderGroups[key] = section.IsExpanded;
        _activeShaderGroup = section;
        ShaderTweaksPanel.Children.Add(section);
    }

    private void AddShaderSlider(string id, string label, double min, double max, double value, string format, Action<double> apply)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#C9CEE8")),
            VerticalAlignment = VerticalAlignment.Center
        });
        var valueText = new TextBlock
        {
            Text = value.ToString(format, CultureInfo.InvariantCulture),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#9EA7CC")),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(valueText, 1);
        row.Children.Add(valueText);
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Margin = new Thickness(0, 0, 0, 2)
        };
        slider.ValueChanged += (_, e) =>
        {
            if (_suppressUi) return;
            apply(e.NewValue);
            valueText.Text = e.NewValue.ToString(format, CultureInfo.InvariantCulture);
            _renderer?.MarkDirty();
        };
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
        stack.Children.Add(row);
        stack.Children.Add(slider);
        ShaderTargetPanel.Children.Add(stack);
    }

    private void AddShaderCheck(string id, string label, bool value, Action<bool> apply, bool rebuild = false)
    {
        var check = new CheckBox { Content = label, IsChecked = value, FontSize = 12 };
        check.Click += (_, _) =>
        {
            if (_suppressUi) return;
            apply(check.IsChecked == true);
            _renderer?.MarkDirty();
            if (rebuild) BuildShaderTweaksPanel();
        };
        ShaderTargetPanel.Children.Add(check);
    }

    private void AddShaderChoice(string label, string[] options, int selected, Action<int> apply)
    {
        var combo = new ComboBox { ItemsSource = options, HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 11.5 };
        combo.SelectedIndex = Math.Clamp(selected, 0, options.Length - 1);
        combo.SelectionChanged += (_, _) =>
        {
            if (_suppressUi || combo.SelectedIndex < 0) return;
            apply(combo.SelectedIndex);
            _renderer?.MarkDirty();
        };
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#C9CEE8")),
            Margin = new Thickness(0, 0, 0, 2)
        });
        stack.Children.Add(combo);
        ShaderTargetPanel.Children.Add(stack);
    }

    private void AddShaderColorRow(string label, Func<Vector3> get, Action<Vector3> apply)
    {
        static string Hex(Vector3 c) => $"#{ToByte(c.X):X2}{ToByte(c.Y):X2}{ToByte(c.Z):X2}";
        var box = new TextBox { Text = Hex(get()), Height = 28, FontSize = 11.5 };
        var button = new Button { Content = Loc.T("btn.apply"), Padding = new Thickness(9, 3), FontSize = 11, Margin = new Thickness(5, 0, 0, 0) };
        button.Click += (_, _) =>
        {
            if (_suppressUi) return;
            if (!TryParseHex(box.Text, out var color)) return;
            apply(color);
            box.Text = Hex(color);
            _renderer?.MarkDirty();
        };
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        line.Children.Add(box);
        Grid.SetColumn(button, 1);
        line.Children.Add(button);
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
        wrap.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#C9CEE8")),
            Margin = new Thickness(0, 0, 0, 3)
        });
        wrap.Children.Add(line);
        ShaderTargetPanel.Children.Add(wrap);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);

    private void OnPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        string id = PresetCombo.SelectedIndex switch { 1 => "sunset", 2 => "ocean", 3 => "night", _ => "studio" };
        _sceneSettings.ApplyPreset(id);
        SyncUiFromSettings();
        _renderer?.MarkDirty();
        SaveSettings();
    }

    private void OnEnginePresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        string id = EnginePresetCombo.SelectedIndex switch { 1 => "unity", 2 => "unreal", 3 => "godot", _ => "none" };
        _sceneSettings.ApplyEnginePreset(id);
        SyncUiFromSettings();
        _renderer?.MarkDirty();
        SaveSettings();
    }

    private void OnTonemapChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.Tonemap = TonemapCombo.SelectedIndex switch { 1 => "reinhard", 2 => "neutral", 3 => "agx", _ => "aces" };
        _renderer?.MarkDirty();
    }

    private void OnUseEnvClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.UseEnvironment = UseEnvCheck.IsChecked == true;
        _renderer?.MarkDirty();
    }

    private void OnResetGradingClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.ResetGrading();
        SyncUiFromSettings();
        _renderer?.MarkDirty();
    }

    private void OnSceneInspectorSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        float v = (float)e.NewValue;
        var ci = CultureInfo.InvariantCulture;
        if (sender == KeyAzimuthSlider)
        {
            _sceneSettings.KeyAzimuthDeg = v;
            KeyAzimuthValue.Text = v.ToString("0", ci) + "°";
        }
        else if (sender == KeyElevationSlider)
        {
            _sceneSettings.KeyElevationDeg = v;
            KeyElevationValue.Text = v.ToString("0", ci) + "°";
        }
        else if (sender == FillIntensitySlider)
        {
            _sceneSettings.FillIntensity = v;
            FillIntensityValue.Text = v.ToString("0.00", ci);
        }
        else if (sender == RimIntensitySlider)
        {
            _sceneSettings.RimIntensity = v;
            RimIntensityValue.Text = v.ToString("0.00", ci);
        }
        else if (sender == EnvRotationSlider)
        {
            _sceneSettings.EnvironmentRotationDeg = v;
            EnvRotationValue.Text = v.ToString("0", ci) + "°";
        }
        else if (sender == EnvBackgroundSlider)
        {
            _sceneSettings.EnvironmentBackground = v;
            EnvBackgroundValue.Text = v.ToString("0.00", ci);
        }
        else if (sender == ContrastSlider)
        {
            _sceneSettings.Contrast = v;
            ContrastValue.Text = v.ToString("0.00", ci);
        }
        else if (sender == SaturationSlider)
        {
            _sceneSettings.Saturation = v;
            SaturationValue.Text = v.ToString("0.00", ci);
        }
        else return;
        _renderer?.MarkDirty();
    }

    private void BuildSceneInspectorColors()
    {
        if (SceneColorsPanel == null) return;
        SceneColorsPanel.Children.Clear();
        string[] lightPalette = { "#FFFFFF", "#FFEDD2", "#FFA45C", "#FF7AC8", "#A98CFF", "#6EE7F9", "#C9F26B" };
        string[] skyPalette = { "#576FB0", "#7C5CFF", "#3F8FD8", "#F08A5D", "#E86FA6", "#4FC3B5", "#D9C97A" };
        string[] groundPalette = { "#1C1A22", "#3A2A1A", "#12222E", "#1E1636", "#2B1B2B", "#243528", "#2E2E38" };
        string[] backgroundPalette = { "#1B2237", "#0B0E18", "#2A1B4D", "#4B1F52", "#0F2E3A", "#3A2A1A", "#1B2440" };

        void SwatchRow(string label, string[] palette, Action<Vector3> apply)
        {
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (string hex in palette)
            {
                var color = Color.Parse(hex);
                var btn = new Button
                {
                    Width = 20, Height = 20, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 3),
                    Background = new SolidColorBrush(color), BorderBrush = new SolidColorBrush(Color.Parse("#2B3352")), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4)
                };
                ToolTip.SetTip(btn, hex);
                var vec = new Vector3(color.R / 255f, color.G / 255f, color.B / 255f);
                btn.Click += (_, _) => { apply(vec); _renderer?.MarkDirty(); SaveSettings(); };
                wrap.Children.Add(btn);
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
            row.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(wrap, 1); row.Children.Add(wrap);
            SceneColorsPanel.Children.Add(row);
        }
        SwatchRow(Loc.T("light.key"), lightPalette, v => _sceneSettings.KeyColor = v);
        SwatchRow(Loc.T("light.fill"), lightPalette, v => _sceneSettings.FillColor = v);
        SwatchRow(Loc.T("light.rim"), lightPalette, v => _sceneSettings.RimColor = v);
        SwatchRow(Loc.T("light.sky"), skyPalette, v => _sceneSettings.AmbientSky = v);
        SwatchRow(Loc.T("light.ground"), groundPalette, v => _sceneSettings.AmbientGround = v);
        SwatchRow(Loc.T("light.bgTop"), backgroundPalette, v => _sceneSettings.BackgroundTop = v);
        SwatchRow(Loc.T("light.bgBottom"), backgroundPalette, v => _sceneSettings.BackgroundBottom = v);
    }

    private void OnKeyChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.KeyIntensity = (float)e.NewValue;
        KeyValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        _renderer?.MarkDirty();
    }

    private void OnAmbientChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.AmbientIntensity = (float)e.NewValue;
        AmbientValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        _renderer?.MarkDirty();
    }

    private void OnEnvChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.EnvironmentIntensity = (float)e.NewValue;
        EnvValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        _renderer?.MarkDirty();
    }

    private void OnExposureChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        _sceneSettings.Exposure = (float)e.NewValue;
        ExposureValue.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        _renderer?.MarkDirty();
    }

    private void OnFovChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (_renderer != null) _renderer.Camera.FieldOfViewDeg = Math.Clamp((float)e.NewValue, 14f, 80f);
        FovValue.Text = e.NewValue.ToString("0", CultureInfo.InvariantCulture) + "°";
        _renderer?.MarkDirty();
        SyncCameraToOther();
    }

    private void OnPostChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        float v = (float)e.NewValue;
        if (sender == BloomSlider)
        {
            _sceneSettings.BloomIntensity = v;
            BloomValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else if (sender == BloomThresholdSlider)
        {
            _sceneSettings.BloomThreshold = v;
            BloomThresholdValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else if (sender == VignetteSlider)
        {
            _sceneSettings.Vignette = v;
            VignetteValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else if (sender == ChromaticSlider)
        {
            _sceneSettings.ChromaticAberration = v;
            ChromaticValue.Text = v.ToString("0.000", CultureInfo.InvariantCulture);
        }
        else if (sender == GrainSlider)
        {
            _sceneSettings.Grain = v;
            GrainValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else if (sender == SharpenSlider)
        {
            _sceneSettings.Sharpen = v;
            SharpenValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else return;
        _renderer?.MarkDirty();
    }

    private void OnResetPostClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.ResetPostProcessing();
        SyncUiFromSettings();
        _renderer?.MarkDirty();
    }

    // ------------------------------------------------------------------ History

    private void ObserveHistory()
    {
        _histories[_activeSlot].Observe(_scenes[_activeSlot], _settings);
        UpdateHistoryUi();
    }

    private void UpdateHistoryUi()
    {
        if (UndoButton == null) return;
        var history = _histories[_activeSlot];
        UndoButton.IsEnabled = _scene != null && history.CanUndo;
        RedoButton.IsEnabled = _scene != null && history.CanRedo;
        if (HistoryInfoText == null) return;
        HistoryInfoText.Text = _scene == null
            ? Loc.T("linux.noModel")
            : history.CanUndo || history.CanRedo
                ? Loc.F("history.steps", history.UndoCount, history.RedoCount)
                : Loc.T("history.none");
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => UndoHistory();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => RedoHistory();

    private void UndoHistory()
    {
        var scene = _scene;
        if (scene == null) return;
        var snapshot = _histories[_activeSlot].Undo(scene, _settings);
        if (snapshot == null) { UpdateHistoryUi(); return; }
        RestoreHistoryState();
    }

    private void RedoHistory()
    {
        var scene = _scene;
        if (scene == null) return;
        var snapshot = _histories[_activeSlot].Redo(scene, _settings);
        if (snapshot == null) { UpdateHistoryUi(); return; }
        RestoreHistoryState();
    }

    private void RestoreHistoryState()
    {
        ApplyOnionSettings();
        SaveOnionProfileForCurrent();
        SaveSettings();
        _renderer?.ReloadSceneResources();
        if (_selectedTreeNode != null)
        {
            int meshIndex = FindMeshForNode(_selectedTreeNode, out int meshCount);
            if (meshIndex >= 0)
            {
                _renderer?.SetSelectedMesh(meshIndex);
                UpdateSelectionText(_selectedTreeNode, meshIndex, meshCount);
            }
        }
        _renderer?.MarkDirty();
        UpdateHistoryUi();
    }

    private void SyncUiFromSettings()
    {
        _suppressUi = true;
        _sceneSettings.KeyIntensity = Math.Clamp(_sceneSettings.KeyIntensity, 0f, 6f);
        KeySlider.Value = _sceneSettings.KeyIntensity;
        KeyValue.Text = _sceneSettings.KeyIntensity.ToString("0.00", CultureInfo.InvariantCulture);
        KeyAzimuthSlider.Value = Math.Clamp(_sceneSettings.KeyAzimuthDeg, -180f, 180f);
        KeyAzimuthValue.Text = _sceneSettings.KeyAzimuthDeg.ToString("0", CultureInfo.InvariantCulture) + "°";
        KeyElevationSlider.Value = Math.Clamp(_sceneSettings.KeyElevationDeg, 2f, 88f);
        KeyElevationValue.Text = _sceneSettings.KeyElevationDeg.ToString("0", CultureInfo.InvariantCulture) + "°";
        FillIntensitySlider.Value = Math.Clamp(_sceneSettings.FillIntensity, 0f, 2.5f);
        FillIntensityValue.Text = _sceneSettings.FillIntensity.ToString("0.00", CultureInfo.InvariantCulture);
        RimIntensitySlider.Value = Math.Clamp(_sceneSettings.RimIntensity, 0f, 3f);
        RimIntensityValue.Text = _sceneSettings.RimIntensity.ToString("0.00", CultureInfo.InvariantCulture);
        AmbientSlider.Value = Math.Clamp(_sceneSettings.AmbientIntensity, 0f, 2f);
        AmbientValue.Text = AmbientSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        EnvSlider.Value = Math.Clamp(_sceneSettings.EnvironmentIntensity, 0f, 2f);
        EnvValue.Text = EnvSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        UseEnvCheck.IsChecked = _sceneSettings.UseEnvironment;
        EnvRotationSlider.Value = Math.Clamp(_sceneSettings.EnvironmentRotationDeg, 0f, 360f);
        EnvRotationValue.Text = _sceneSettings.EnvironmentRotationDeg.ToString("0", CultureInfo.InvariantCulture) + "°";
        EnvBackgroundSlider.Value = Math.Clamp(_sceneSettings.EnvironmentBackground, 0f, 1f);
        EnvBackgroundValue.Text = _sceneSettings.EnvironmentBackground.ToString("0.00", CultureInfo.InvariantCulture);
        ExposureSlider.Value = Math.Clamp(_sceneSettings.Exposure, 0.2f, 2.5f);
        ExposureValue.Text = ExposureSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        ContrastSlider.Value = Math.Clamp(_sceneSettings.Contrast, 0.5f, 1.5f);
        ContrastValue.Text = ContrastSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        SaturationSlider.Value = Math.Clamp(_sceneSettings.Saturation, 0f, 1.5f);
        SaturationValue.Text = SaturationSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        if (TonemapCombo != null)
            TonemapCombo.SelectedIndex = _sceneSettings.Tonemap switch { "reinhard" => 1, "neutral" => 2, "agx" => 3, _ => 0 };
        float fov = _renderer?.Camera.FieldOfViewDeg ?? 36f;
        FovSlider.Value = Math.Clamp(fov, 14f, 80f);
        FovValue.Text = FovSlider.Value.ToString("0", CultureInfo.InvariantCulture) + "°";
        ShadingCombo.SelectedIndex = _sceneSettings.Shading switch { "toon" => 1, "anime" => 2, _ => 0 };
        PresetCombo.SelectedIndex = _sceneSettings.PresetId switch { "sunset" => 1, "ocean" => 2, "night" => 3, _ => 0 };
        if (EnginePresetCombo != null)
            EnginePresetCombo.SelectedIndex = _sceneSettings.EnginePreset switch { "unity" => 1, "unreal" => 2, "godot" => 3, _ => 0 };
        GridToggle.IsChecked = _sceneSettings.ShowGrid;
        WireToggle.IsChecked = _sceneSettings.Wireframe;
        ShadowToggle.IsChecked = _sceneSettings.Shadows;
        FaceToggle.IsChecked = _sceneSettings.FaceOrientation;
        DoubleSidedToggle.IsChecked = _sceneSettings.DoubleSided;
        MatCapToggle.IsChecked = _sceneSettings.MatCapEnabled;
        if (MatCapPresetCombo != null)
            MatCapPresetCombo.SelectedIndex = _sceneSettings.MatCapPreset switch { "warm" => 1, "metal" => 2, "toon" => 3, _ => 0 };
        MatCapIntensitySlider.Value = Math.Clamp(_sceneSettings.MatCapIntensity, 0f, 3f);
        MatCapIntensityValue.Text = MatCapIntensitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        MatCapRotationSlider.Value = Math.Clamp(_sceneSettings.MatCapRotationDeg, 0f, 360f);
        MatCapRotationValue.Text = ((int)MatCapRotationSlider.Value) + "°";
        ParallaxToggle.IsChecked = _sceneSettings.ParallaxEnabled;
        ParallaxDepthSlider.Value = Math.Clamp(_sceneSettings.ParallaxDepth, 0f, 0.25f);
        ParallaxDepthValue.Text = ParallaxDepthSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        TessellationToggle.IsChecked = _sceneSettings.TessellationEnabled;
        OrthoToggle.IsChecked = _renderer?.Camera.Orthographic == true;
        if (FlyToggle != null) FlyToggle.IsChecked = _renderer?.Camera.FlyMode == true;
        BloomSlider.Value = Math.Clamp(_sceneSettings.BloomIntensity, 0f, 2f);
        BloomValue.Text = BloomSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        BloomThresholdSlider.Value = Math.Clamp(_sceneSettings.BloomThreshold, 0.2f, 1.5f);
        BloomThresholdValue.Text = BloomThresholdSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        VignetteSlider.Value = Math.Clamp(_sceneSettings.Vignette, 0f, 1f);
        VignetteValue.Text = VignetteSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        ChromaticSlider.Value = Math.Clamp(_sceneSettings.ChromaticAberration, 0f, 0.03f);
        ChromaticValue.Text = ChromaticSlider.Value.ToString("0.000", CultureInfo.InvariantCulture);
        GrainSlider.Value = Math.Clamp(_sceneSettings.Grain, 0f, 0.5f);
        GrainValue.Text = GrainSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        SharpenSlider.Value = Math.Clamp(_sceneSettings.Sharpen, 0f, 1.5f);
        SharpenValue.Text = SharpenSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        UpdateOnionUi();
        UpdateQualityUi();
        if (FlySensitivitySlider != null)
        {
            FlySensitivitySlider.Value = Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0);
            FlySensitivityValue.Text = FlySensitivitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }
        if (FlyInvertCheck != null) FlyInvertCheck.IsChecked = _settings.FlyInvertY;
        if (FlySmoothCheck != null) FlySmoothCheck.IsChecked = _settings.FlySmoothing;
        if (AutoReloadCheck != null) AutoReloadCheck.IsChecked = _settings.AutoReloadModels;
        if (PerfOverlayCheck != null) PerfOverlayCheck.IsChecked = _settings.ShowPerfOverlay;
        if (PerfOverlay != null) PerfOverlay.IsVisible = _settings.ShowPerfOverlay;
        BuildShaderTweaksPanel();
        _suppressUi = false;
    }

    private async void OnCaptureClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer == null) return;
        try
        {
            string suggested = string.IsNullOrWhiteSpace(_scene?.FileName)
                ? "chowme.png"
                : System.IO.Path.GetFileNameWithoutExtension(_scene!.FileName) + ".png";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("dlg.saveShot.title"),
                SuggestedFileName = suggested,
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType(Loc.T("dlg.pngImage")) { Patterns = new[] { "*.png" } } }
            });
            string? path = file?.TryGetLocalPath() ?? file?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            _renderer.SaveScreenshot(path);
            StatusText.Text = Loc.F("toast.screenshot", path);
            _renderer.MarkDirty();
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.F("toast.screenshot.fail", ex.Message);
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.Z)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) RedoHistory(); else UndoHistory();
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Key.Y)
        {
            RedoHistory();
            e.Handled = true;
            return;
        }
        if (_renderer?.Camera.FlyMode == true)
        {
            if (IsFlyKey(e.Key))
            {
                _flyKeys.Add(e.Key);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.LeftShift || e.Key == Key.RightShift)
            {
                _flyKeys.Add(e.Key);
                return;
            }
        }
        var sc = _settings.Shortcuts;
        if (IsShortcutFor(e.Key, "frame", "F", sc)) FrameModel(resetAngles: false);
        else if (IsShortcutFor(e.Key, "reset", "R", sc)) FrameModel(resetAngles: true);
        else if (IsShortcutFor(e.Key, "grid", "G", sc)) { GridToggle.IsChecked = !(GridToggle.IsChecked == true); OnGridClick(this, new RoutedEventArgs()); }
        else if (IsShortcutFor(e.Key, "wire", "W", sc)) { WireToggle.IsChecked = !(WireToggle.IsChecked == true); OnWireClick(this, new RoutedEventArgs()); }
        else if (IsShortcutFor(e.Key, "ortho", "O", sc)) { OrthoToggle.IsChecked = !(OrthoToggle.IsChecked == true); OnOrthoClick(this, new RoutedEventArgs()); }
        else if (IsShortcutFor(e.Key, "screenshot", "F12", sc)) OnCaptureClick(this, new RoutedEventArgs());
        else if (IsShortcutFor(e.Key, "play", "Space", sc)) OnPlayClick(this, new RoutedEventArgs());
        else if (IsShortcutFor(e.Key, "compare", "C", sc)) { CompareToggle.IsChecked = !(CompareToggle.IsChecked == true); OnCompareClick(this, new RoutedEventArgs()); }
        else return;
        e.Handled = true;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        for (int i = 0; i < 2; i++) DisposeModelWatcher(i);
        SaveOnionProfileForCurrent();
        for (int i = 0; i < 2; i++)
        {
            if (_scenes[i] != null && _renderers[i] != null)
                MatCapProfileStore.Save(_scenes[i]!, MatCapProfile.Capture(_sceneSettings));
        }
        ClearLegacySession();
        try { _renderer?.Dispose(); } catch { /* shutdown best effort */ }
        _renderer = null;
        SaveSettings();
        SaveRecent();
    }

    // ------------------------------------------------------------------ Watchers, auto reload, session, helpers

    private void StartModelWatcher(int slot, string path)
    {
        DisposeModelWatcher(slot);
        if (!_settings.AutoReloadModels || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string dir = System.IO.Path.GetDirectoryName(path) ?? "";
            string file = System.IO.Path.GetFileName(path);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file) || !Directory.Exists(dir)) return;
            var watcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
                EnableRaisingEvents = false
            };
            watcher.Changed += (_, _) => _pendingReload[slot] = true;
            watcher.Created += (_, _) => _pendingReload[slot] = true;
            watcher.Renamed += (_, _) => _pendingReload[slot] = true;
            watcher.EnableRaisingEvents = true;
            _watchers[slot] = watcher;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Auto reload watcher failed: {ex.Message}"); }
        StartTextureWatchers(slot);
    }

    private void DisposeTextureWatchers(int slot)
    {
        var list = _textureWatchers[slot];
        if (list != null)
        {
            foreach (var watcher in list)
            {
                try { watcher.Dispose(); } catch { }
            }
            list.Clear();
        }
        _textureWatchers[slot] = null;
        _watchedTexturePaths[slot] = null;
    }

    private void OnWatchedTextureEvent(int slot, string? fullPath, string? oldFullPath = null)
    {
        var watched = _watchedTexturePaths[slot];
        if (watched == null) return;
        bool match = false;
        try
        {
            if (!string.IsNullOrEmpty(fullPath) && watched.Contains(System.IO.Path.GetFullPath(fullPath))) match = true;
            if (!match && !string.IsNullOrEmpty(oldFullPath) && watched.Contains(System.IO.Path.GetFullPath(oldFullPath))) match = true;
        }
        catch { }
        if (match) _pendingReload[slot] = true;
    }

    private void StartTextureWatchers(int slot)
    {
        DisposeTextureWatchers(slot);
        var scene = _scenes[slot];
        if (scene == null || !_settings.AutoReloadModels) return;
        try
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddPath(string? p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                try { if (File.Exists(p)) paths.Add(System.IO.Path.GetFullPath(p)); } catch { }
            }
            foreach (var td in scene.Textures) AddPath(td.SourcePath);
            void AddMaps(Dictionary<int, MapOverrideConfig> maps)
            {
                foreach (var cfg in maps.Values)
                {
                    AddPath(cfg.BaseColorMap?.SourcePath); AddPath(cfg.NormalMap?.SourcePath); AddPath(cfg.AoMap?.SourcePath);
                    AddPath(cfg.MetallicMap?.SourcePath); AddPath(cfg.RoughnessMap?.SourcePath); AddPath(cfg.EmissiveMap?.SourcePath);
                    AddPath(cfg.HeightMap?.SourcePath); AddPath(cfg.MatCapMap?.SourcePath); AddPath(cfg.FaceMap?.SourcePath); AddPath(cfg.PatternMap?.SourcePath);
                }
            }
            AddMaps(scene.MeshMaps); AddMaps(scene.NodeMaps);
            if (paths.Count == 0) return;
            _watchedTexturePaths[slot] = paths;
            var dirs = paths.Select(p => System.IO.Path.GetDirectoryName(p))
                .Where(d => !string.IsNullOrEmpty(d)).Select(d => d!)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var watchers = new List<FileSystemWatcher>();
            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    var watcher = new FileSystemWatcher(dir)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = false
                    };
                    watcher.Changed += (_, e) => OnWatchedTextureEvent(slot, e.FullPath);
                    watcher.Created += (_, e) => OnWatchedTextureEvent(slot, e.FullPath);
                    watcher.Renamed += (_, e) => OnWatchedTextureEvent(slot, e.FullPath, e.OldFullPath);
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(watcher);
                }
                catch (Exception ex) { Console.Error.WriteLine($"Texture watcher failed: {ex.Message}"); }
            }
            _textureWatchers[slot] = watchers;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Texture watchers failed: {ex.Message}"); }
    }

    private void DisposeModelWatcher(int slot)
    {
        DisposeTextureWatchers(slot);
        try { _watchers[slot]?.Dispose(); } catch { }
        _watchers[slot] = null;
    }

    private static CameraState CaptureCameraState(OrbitCamera c) => new()
    {
        Target = c.Target, Distance = c.Distance, Yaw = c.Yaw, Pitch = c.Pitch,
        FieldOfViewDeg = c.FieldOfViewDeg, Orthographic = c.Orthographic,
        FlyMode = c.FlyMode, FlyPosition = c.FlyPosition
    };

    private static void ApplyCameraState(OrbitCamera c, CameraState s)
    {
        c.Target = s.Target; c.Distance = s.Distance; c.Yaw = s.Yaw; c.Pitch = s.Pitch;
        c.FieldOfViewDeg = s.FieldOfViewDeg; c.Orthographic = s.Orthographic;
        c.SetFlyMode(s.FlyMode);
        if (s.FlyMode) c.CopyFlyState(s.FlyPosition, s.Target);
    }

    private static string ComputeStructureFingerprint(ModelScene scene)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void AddInt(int v) => hash.AppendData(BitConverter.GetBytes(v));
        void AddStr(string? s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? "");
            AddInt(b.Length);
            hash.AppendData(b);
        }
        void AddBytes(ReadOnlySpan<byte> data)
        {
            AddInt(data.Length);
            hash.AppendData(data);
        }
        AddInt(scene.Meshes.Count);
        AddInt(scene.Materials.Count);
        AddInt(scene.Animations.Count);
        AddInt(scene.Nodes.Count);
        foreach (var mesh in scene.Meshes)
        {
            AddStr(mesh.Name);
            AddInt(mesh.MaterialIndex);
            AddInt(mesh.NodeIndex);
            AddInt(mesh.IsSkinned ? 1 : 0);
            AddInt(mesh.Animated ? 1 : 0);
            AddInt(mesh.MorphTargets.Count);
            AddBytes(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));
            AddBytes(MemoryMarshal.AsBytes(mesh.WorldVertices.AsSpan()));
            AddBytes(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));
        }
        foreach (var node in scene.Nodes)
        {
            AddStr(node.Name);
            AddInt(node.Parent);
            AddInt(node.Children.Count);
            foreach (int child in node.Children) AddInt(child);
        }
        foreach (var anim in scene.Animations)
        {
            AddStr(anim.Name);
            AddBytes(BitConverter.GetBytes(anim.Duration));
            AddBytes(BitConverter.GetBytes(anim.TicksPerSecond));
            AddInt(anim.Channels.Count);
            foreach (var ch in anim.Channels)
            {
                AddInt(ch.NodeIndex);
                void AddVectorKeys(VectorKeyData[] keys)
                {
                    AddInt(keys.Length);
                    foreach (var k in keys)
                    {
                        AddBytes(BitConverter.GetBytes(k.Time));
                        AddInt(BitConverter.SingleToInt32Bits(k.Value.X));
                        AddInt(BitConverter.SingleToInt32Bits(k.Value.Y));
                        AddInt(BitConverter.SingleToInt32Bits(k.Value.Z));
                    }
                }
                AddVectorKeys(ch.PositionKeys);
                AddVectorKeys(ch.ScalingKeys);
                AddInt(ch.RotationKeys.Length);
                foreach (var k in ch.RotationKeys)
                {
                    AddBytes(BitConverter.GetBytes(k.Time));
                    AddInt(BitConverter.SingleToInt32Bits(k.Value.X));
                    AddInt(BitConverter.SingleToInt32Bits(k.Value.Y));
                    AddInt(BitConverter.SingleToInt32Bits(k.Value.Z));
                    AddInt(BitConverter.SingleToInt32Bits(k.Value.W));
                }
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static bool CanHotReloadTextures(ModelScene current, ModelScene fresh)
    {
        if (current.Meshes.Count != fresh.Meshes.Count || current.Materials.Count != fresh.Materials.Count
            || current.Animations.Count != fresh.Animations.Count || current.Nodes.Count != fresh.Nodes.Count) return false;
        return string.Equals(ComputeStructureFingerprint(current), ComputeStructureFingerprint(fresh), StringComparison.Ordinal);
    }

    private static void ApplyHotReloadTextures(ModelScene current, ModelScene fresh)
    {
        // Keep the same scene object so selection, camera, animation and custom maps stay valid.
        current.Textures.Clear();
        current.Textures.AddRange(fresh.Textures);
        for (int i = 0; i < current.Materials.Count; i++) current.Materials[i] = fresh.Materials[i];
        current.Warnings.Clear();
        current.Warnings.AddRange(fresh.Warnings);
        current.FileSizeBytes = fresh.FileSizeBytes;
        current.ImportSeconds = fresh.ImportSeconds;
    }

    private async Task ReloadSlotAsync(int slot, string path)
    {
        var renderer = _renderers[slot];
        if (renderer == null || _reloading || string.IsNullOrWhiteSpace(path)) return;
        _reloading = true;
        try
        {
            var cam = CaptureCameraState(renderer.Camera);
            int anim = renderer.AnimationIndex;
            double time = renderer.AnimationTime;
            bool playing = renderer.IsAnimationPlaying;
            int selected = renderer.SelectedMeshIndex;
            var current = _scenes[slot];
            string fileName = System.IO.Path.GetFileName(path);

            ModelScene fresh;
            try { fresh = await Task.Run(() => ModelLoader.Load(path)); }
            catch (Exception ex) { Console.Error.WriteLine($"Auto reload load failed ({fileName}): {ex.Message}"); return; }

            // Fast path: only textures, materials or external maps changed. Keep all mesh GPU buffers and UI state.
            if (current != null && CanHotReloadTextures(current, fresh))
            {
                ApplyHotReloadTextures(current, fresh);
                renderer.ReloadTexturesAndMaterials();
                StartTextureWatchers(slot);
                if (slot == _activeSlot)
                {
                    ShowModelInfo(current);
                    StatusText.Text = Loc.F("toast.reloadedTextures", fileName);
                }
                else
                {
                    StatusText.Text = Loc.F("toast.reloadedTexturesPane", slot == 0 ? "A" : "B", fileName);
                }
                renderer.MarkDirty();
                return;
            }

            // Full reload: geometry/animation/structure changed.
            if (slot == _activeSlot)
            {
                await LoadModelAsync(path);
                var nr = _renderer;
                if (nr != null)
                {
                    ApplyCameraState(nr.Camera, cam);
                    if (anim >= 0 && _scene != null && anim < _scene.Animations.Count)
                    {
                        SelectAnimation(anim);
                        nr.SetAnimationTime(time);
                        if (playing) nr.PlayAnimation(); else nr.PauseAnimation();
                        PlayButton.Content = Loc.T(playing ? "insp.model.anim.pause" : "insp.model.anim.play");
                    }
                    nr.MarkDirty();
                }
                StatusText.Text = Loc.F("toast.reloadedFile", fileName);
            }
            else
            {
                // Reload the other compare pane without touching the active pane's UI or history.
                _scenes[slot] = fresh;
                _paths[slot] = path;
                renderer.SetScene(fresh);
                ApplyCameraState(renderer.Camera, cam);
                if (anim >= 0 && anim < fresh.Animations.Count && fresh.Animations[anim].Playable)
                {
                    renderer.SelectAnimation(anim);
                    renderer.SetAnimationTime(time);
                    if (playing) renderer.PlayAnimation(); else renderer.PauseAnimation();
                }
                if (selected >= 0 && selected < fresh.Meshes.Count) renderer.SetSelectedMesh(selected);
                StartModelWatcher(slot, path);
                renderer.MarkDirty();
                StatusText.Text = Loc.F("toast.reloadedPane", slot == 0 ? "A" : "B", fileName);
            }
        }
        catch (Exception ex) { Console.Error.WriteLine("Auto reload failed: " + ex); }
        finally { _reloading = false; }
    }

}
