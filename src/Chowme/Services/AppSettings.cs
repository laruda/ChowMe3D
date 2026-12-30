using System.IO;
using System.Text.Json;

namespace Chowme.Services;

/// <summary>User preferences persisted in %APPDATA%\Chowme\settings.json.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "";
    public List<string> RecentFiles { get; set; } = new();
    public string LastDirectory { get; set; } = "";
    public double WindowWidth { get; set; } = 1320;
    public double WindowHeight { get; set; } = 860;
    public bool WindowMaximized { get; set; }
    public double YoinkWindowLeft { get; set; } = -1;
    public double YoinkWindowTop { get; set; } = -1;
    public double YoinkWindowWidth { get; set; } = 1480;
    public double YoinkWindowHeight { get; set; } = 920;
    public bool YoinkWindowMaximized { get; set; }
    public double YoinkLeftPaneWidth { get; set; } = 470;
    public double AnimationEditorWindowLeft { get; set; } = -1;
    public double AnimationEditorWindowTop { get; set; } = -1;
    public double AnimationEditorWindowWidth { get; set; } = 1340;
    public double AnimationEditorWindowHeight { get; set; } = 740;
    public bool AnimationEditorWindowMaximized { get; set; }
    public double AnimationEditorPreviewWidth { get; set; } = 340;
    public double AnimationEditorCurveHeight { get; set; } = 230;
    public double AnimationEditorAssistantHeight { get; set; } = 300;
    /// <summary>JSON of the dock layout (panels of the Animation Editor) saved on close.</summary>
    public string AnimationEditorDockLayout { get; set; } = "";
    /// <summary>Curve key drag direction chosen in the Animation Editor: 0 free, 1 horizontal (time), 2 vertical (value).</summary>
    public int AnimationEditorCurveDragAxis { get; set; }
    /// <summary>Fixed box select mode of the Animation Editor (drag a rectangle over any key or master key).</summary>
    public bool AnimationEditorBoxSelectMode { get; set; }
    /// <summary>Snap dragged keys to keys, markers and events while the mouse is close.</summary>
    public bool AnimationEditorKeySnap { get; set; } = true;
    /// <summary>Snap distance in screen pixels.</summary>
    public double AnimationEditorKeySnapPixels { get; set; } = 6;
    /// <summary>Keep root, hips, leg, foot and toe keys when simplifying curves, so feet do not slide.</summary>
    public bool AnimationEditorSimplifyProtectFeet { get; set; } = true;
    /// <summary>Hide the rows of FBX transform helper bones ($AssimpFbx$) in the property list.</summary>
    public bool AnimationEditorHideAuxBones { get; set; } = true;
    public bool AnimationEditorShowBones { get; set; } = true;
    public int AnimationEditorBoneStyle { get; set; }
    /// <summary>Property list quick hide toggles: true hides that group of rows.</summary>
    public bool AnimationEditorHideToeRows { get; set; }
    public bool AnimationEditorHideHandRows { get; set; }
    public bool AnimationEditorHideRotationRows { get; set; }
    public bool AnimationEditorHidePositionRows { get; set; }
    public bool AnimationEditorHideScaleRows { get; set; }
    /// <summary>JSON map of Animation Editor command to shortcut text (empty = defaults).</summary>
    public string AnimationEditorShortcutsJson { get; set; } = "";
    /// <summary>JSON list of Animation Editor commands pinned to the favorites bar.</summary>
    public string AnimationEditorFavoritesJson { get; set; } = "";
    /// <summary>Frame offset used when mirroring keys to the other side (asymmetric editing).</summary>
    public int AnimationEditorMirrorOffsetFrames { get; set; }
    /// <summary>Named bone sets (JSON dictionary: set name → bone names) for the Animation Editor.</summary>
    public string AnimationEditorBoneSetsJson { get; set; } = "";
    /// <summary>JSON list of hand items (file, parent bone and local transform) reloaded when another target opens in Yoink.</summary>
    public string YoinkHandItemsJson { get; set; } = "";
    /// <summary>Named hand item profiles (JSON dictionary: profile name → list of hand items).</summary>
    public string YoinkHandItemProfilesJson { get; set; } = "";
    /// <summary>Hand item profile currently selected in Yoink.</summary>
    public string YoinkActiveHandItemProfile { get; set; } = "";
    /// <summary>When true the hand items are also written as separate model files during export.</summary>
    public bool YoinkHandItemsSeparateFiles { get; set; }
    /// <summary>Recently loaded item or weapon files.</summary>
    public List<string> YoinkRecentItemFiles { get; set; } = new();
    public string LightPreset { get; set; } = "studio";
    public string EnginePreset { get; set; } = "none";
    public string EnvironmentPath { get; set; } = "";
    public bool ShowGrid { get; set; } = true;
    public bool ShowLights { get; set; } = true;
    public bool Shadows { get; set; } = true;
    public bool InvertCamera { get; set; } = false;
    public bool ShowViewGizmo { get; set; } = true;
    public bool ShowRuler { get; set; } = true;
    public bool ShowPerformance { get; set; }
    public double FlySpeed { get; set; } = 1.0;
    public double FlyFastMultiplier { get; set; } = 3.0;
    public double FlyLookSensitivity { get; set; } = 0.5;
    public bool FlyInvertY { get; set; }
    public bool FlySmoothing { get; set; } = true;
    public string QualityProfile { get; set; } = "high";
    public bool CustomShadows { get; set; } = true;
    public int CustomTessellation { get; set; } = 4;
    public string CustomTextureCompression { get; set; } = "rgba";
    public bool CompressTexturesBc7 { get; set; }
    public string TextureCompression { get; set; } = "rgba";
    public bool SyncAnim { get; set; }
    public bool SyncAnimMesh { get; set; }
    public bool SyncAnimCamera { get; set; }
    public string RulerColor { get; set; } = "#FFFFFF";
    public string RulerStyle { get; set; } = "ticks";
    public string WireColor { get; set; } = "#FFFFFF";
    public double WireOpacity { get; set; } = 0.9;
    public bool DoubleSided { get; set; } = true;
    public int AnimationFpsCap { get; set; } = 60;
    public bool TangentSnapEnabled { get; set; } = true;
    public double TangentSnapStep { get; set; } = 1.0;
    public bool OnionSkinEnabled { get; set; }
    public string OnionSkinPastColor { get; set; } = "#FF525C";
    public string OnionSkinFutureColor { get; set; } = "#52A6FF";
    public double OnionSkinOpacity { get; set; } = 0.45;
    public int OnionSkinFrames { get; set; } = 1;
    public int OnionSkinOffsetFrames { get; set; } = 2;
    public string OnionSkinOffsetUnit { get; set; } = "frames";
    public double OnionSkinOffsetSeconds { get; set; } = 0.1;
    public double OnionSkinOffsetDistance { get; set; } = 0.0;
    public bool OnionSkinHideWhenLooping { get; set; }
    public bool OnionSkinOnlyWhenPaused { get; set; }
    public string Shading { get; set; } = "pbr";
    public string RenderBackend { get; set; } = "d3d11";
    public bool RecentExpanded { get; set; } = true;
    public string MeasureUnit { get; set; } = "cm";
    public string Theme { get; set; } = "default";
    public string BackgroundImagePath { get; set; } = "";
    public bool SyncCamera { get; set; }
    public bool AutoReloadModels { get; set; } = true;
    public bool OnionReferenceEnabled { get; set; }
    public double OnionReferenceTime { get; set; }
    public bool OnionSilhouette { get; set; }
    public string OnionReferenceColor { get; set; } = "#8CF28C";
    public string YoinkExportFormat { get; set; } = "fbx";
    public string YoinkExportFps { get; set; } = "30";
    public string YoinkExportMode { get; set; } = "all";
    public bool YoinkExportBatch { get; set; }
    public bool YoinkExportNoPrompt { get; set; }
    public string YoinkExportDirectory { get; set; } = "";
    public string ExportProfile { get; set; } = "Default";
    public string ExportAxis { get; set; } = "yup";
    public string ExportForward { get; set; } = "negz";
    public double ExportScale { get; set; } = 1.0;
    public string ExportNaming { get; set; } = "default";
    public bool ExportStripBonePrefixes { get; set; }
    public bool ExportPruneWeights { get; set; }
    public bool ExportTextures { get; set; }
    public string ExportTexturePack { get; set; } = "none";
    public bool ExportFlipNormalGreen { get; set; }
    public int ExportLods { get; set; }
    public bool ExportColliders { get; set; }
    public bool ExportSeparateRootMotion { get; set; }
    public bool ExportRealTangents { get; set; }
    public bool ExportUnityEventsScript { get; set; }
    public bool TransparentScreenshot { get; set; }
    public Dictionary<string, string> Shortcuts { get; set; } = new();
    public Dictionary<string, string> LinuxShortcuts { get; set; } = new();

    /// <summary>User data folder (%APPDATA%\Chowme), next to the settings file.</summary>
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme");

    /// <summary>Default folder for Yoink mapping profiles, next to the settings file.</summary>
    public static string YoinkProfilesDirectory => Path.Combine(DataDirectory, "yoink-profiles");

    /// <summary>Index of recently used Yoink profiles and their rig/model names.</summary>
    public static string YoinkProfileIndexPath => Path.Combine(DataDirectory, "yoink-profiles.index.json");

    /// <summary>JSON file with the Yoink keyboard shortcuts; created with the defaults when missing.</summary>
    public static string YoinkShortcutsPath => Path.Combine(DataDirectory, "yoink-shortcuts.json");

    /// <summary>JSON file with the saved Yoink editor poses (pose library).</summary>
    public static string YoinkPoseLibraryPath => Path.Combine(DataDirectory, "yoink-poses.json");
    public static string YoinkIkRigPath => Path.Combine(DataDirectory, "yoink-ik-rig.json");
    /// <summary>Named Animation Editor layout profiles.</summary>
    public static string YoinkEditorLayoutProfilesPath => Path.Combine(DataDirectory, "yoink-editor-layouts.json");
    /// <summary>JSON file with the copied editor keys, shared between clips and sessions.</summary>
    public static string YoinkKeyClipboardPath => Path.Combine(DataDirectory, "yoink-key-clipboard.json");
    /// <summary>Autosave file of the Animation Editor clip for recovery after an unexpected close.</summary>
    public static string YoinkAutosavePath => Path.Combine(DataDirectory, "yoink-autosave.json");

    /// <summary>JSON file with the custom game export profiles.</summary>
    public static string ExportProfilesPath => Path.Combine(DataDirectory, "export-profiles.json");

    private static string SettingsDirectory => DataDirectory;

    private static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static string DefaultScreenshotDirectory
    {
        get
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrWhiteSpace(pictures)) pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(pictures, "Chowme");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (loaded != null)
                {
                    loaded.RecentFiles ??= new();
                    loaded.Language ??= "";
                    loaded.LastDirectory ??= "";
                    loaded.LightPreset ??= "studio";
                    loaded.EnginePreset ??= "none";
                    if (loaded.EnginePreset != "unity" && loaded.EnginePreset != "unreal" && loaded.EnginePreset != "godot") loaded.EnginePreset = "none";
                    loaded.EnvironmentPath ??= "";
                    loaded.Shading ??= "pbr";
                    if (loaded.Shading != "toon" && loaded.Shading != "anime") loaded.Shading = "pbr";
                    // Onion skin always starts off so ghosts do not appear unexpectedly; the user turns it on when needed.
                    loaded.OnionSkinEnabled = false;
                    loaded.RenderBackend ??= "d3d11";
                    if (loaded.RenderBackend != "vulkan" && loaded.RenderBackend != "d3d11") loaded.RenderBackend = "d3d11";
                    loaded.RulerStyle ??= "ticks";
                    if (loaded.RulerStyle != "line" && loaded.RulerStyle != "dashed") loaded.RulerStyle = "ticks";
                    loaded.RulerColor ??= "#FFFFFF";
                    if (loaded.RulerColor.Length != 7 || loaded.RulerColor[0] != '#' ||
                        !int.TryParse(loaded.RulerColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.RulerColor = "#FFFFFF";
                    loaded.WireColor ??= "#FFFFFF";
                    if (loaded.WireColor.Length != 7 || loaded.WireColor[0] != '#' ||
                        !int.TryParse(loaded.WireColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.WireColor = "#FFFFFF";
                    loaded.WireOpacity = double.IsFinite(loaded.WireOpacity) ? Math.Clamp(loaded.WireOpacity, 0.0, 1.0) : 0.9;
                    loaded.YoinkWindowLeft = double.IsFinite(loaded.YoinkWindowLeft) ? loaded.YoinkWindowLeft : -1;
                    loaded.YoinkWindowTop = double.IsFinite(loaded.YoinkWindowTop) ? loaded.YoinkWindowTop : -1;
                    loaded.YoinkWindowWidth = double.IsFinite(loaded.YoinkWindowWidth) && loaded.YoinkWindowWidth > 0 ? Math.Clamp(loaded.YoinkWindowWidth, 200, 20000) : 1480;
                    loaded.YoinkWindowHeight = double.IsFinite(loaded.YoinkWindowHeight) && loaded.YoinkWindowHeight > 0 ? Math.Clamp(loaded.YoinkWindowHeight, 200, 20000) : 920;
                    loaded.YoinkLeftPaneWidth = double.IsFinite(loaded.YoinkLeftPaneWidth) && loaded.YoinkLeftPaneWidth > 0 ? Math.Clamp(loaded.YoinkLeftPaneWidth, 100, 20000) : 470;
                    loaded.AnimationEditorWindowLeft = double.IsFinite(loaded.AnimationEditorWindowLeft) ? loaded.AnimationEditorWindowLeft : -1;
                    loaded.AnimationEditorWindowTop = double.IsFinite(loaded.AnimationEditorWindowTop) ? loaded.AnimationEditorWindowTop : -1;
                    loaded.AnimationEditorWindowWidth = double.IsFinite(loaded.AnimationEditorWindowWidth) && loaded.AnimationEditorWindowWidth > 0 ? Math.Clamp(loaded.AnimationEditorWindowWidth, 200, 20000) : 1340;
                    loaded.AnimationEditorWindowHeight = double.IsFinite(loaded.AnimationEditorWindowHeight) && loaded.AnimationEditorWindowHeight > 0 ? Math.Clamp(loaded.AnimationEditorWindowHeight, 200, 20000) : 740;
                    loaded.AnimationEditorPreviewWidth = double.IsFinite(loaded.AnimationEditorPreviewWidth) && loaded.AnimationEditorPreviewWidth > 0 ? Math.Clamp(loaded.AnimationEditorPreviewWidth, 100, 20000) : 340;
                    loaded.AnimationEditorCurveHeight = double.IsFinite(loaded.AnimationEditorCurveHeight) && loaded.AnimationEditorCurveHeight > 0 ? Math.Clamp(loaded.AnimationEditorCurveHeight, 100, 20000) : 230;
                    loaded.AnimationEditorAssistantHeight = double.IsFinite(loaded.AnimationEditorAssistantHeight) && loaded.AnimationEditorAssistantHeight > 0 ? Math.Clamp(loaded.AnimationEditorAssistantHeight, 100, 20000) : 300;
                    loaded.AnimationEditorDockLayout ??= "";
                    loaded.AnimationEditorCurveDragAxis = Math.Clamp(loaded.AnimationEditorCurveDragAxis, 0, 2);
                    loaded.AnimationEditorKeySnapPixels = double.IsFinite(loaded.AnimationEditorKeySnapPixels) ? Math.Clamp(loaded.AnimationEditorKeySnapPixels, 0, 40) : 6;
                    loaded.AnimationFpsCap = Math.Clamp(loaded.AnimationFpsCap <= 0 ? 60 : loaded.AnimationFpsCap, 1, 240);
                    loaded.TangentSnapStep = double.IsFinite(loaded.TangentSnapStep) && loaded.TangentSnapStep > 0 ? Math.Clamp(loaded.TangentSnapStep, 0.001, 100000.0) : 1.0;
                    loaded.OnionSkinPastColor ??= "#FF525C";
                    if (loaded.OnionSkinPastColor.Length != 7 || loaded.OnionSkinPastColor[0] != '#' ||
                        !int.TryParse(loaded.OnionSkinPastColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.OnionSkinPastColor = "#FF525C";
                    loaded.OnionSkinFutureColor ??= "#52A6FF";
                    if (loaded.OnionSkinFutureColor.Length != 7 || loaded.OnionSkinFutureColor[0] != '#' ||
                        !int.TryParse(loaded.OnionSkinFutureColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out _))
                        loaded.OnionSkinFutureColor = "#52A6FF";
                    loaded.OnionSkinOpacity = double.IsFinite(loaded.OnionSkinOpacity) ? Math.Clamp(loaded.OnionSkinOpacity, 0.05, 1.0) : 0.45;
                    loaded.OnionSkinFrames = Math.Clamp(loaded.OnionSkinFrames <= 0 ? 1 : loaded.OnionSkinFrames, 1, 5);
                    loaded.OnionSkinOffsetFrames = Math.Clamp(loaded.OnionSkinOffsetFrames <= 0 ? 2 : loaded.OnionSkinOffsetFrames, 1, 20);
                    if (loaded.OnionSkinOffsetUnit != "frames" && loaded.OnionSkinOffsetUnit != "seconds") loaded.OnionSkinOffsetUnit = "frames";
                    loaded.OnionSkinOffsetSeconds = double.IsFinite(loaded.OnionSkinOffsetSeconds) && loaded.OnionSkinOffsetSeconds > 0 ? Math.Clamp(loaded.OnionSkinOffsetSeconds, 0.01, 5.0) : 0.1;
                    loaded.OnionSkinOffsetDistance = double.IsFinite(loaded.OnionSkinOffsetDistance) ? Math.Clamp(loaded.OnionSkinOffsetDistance, 0.0, 1.5) : 0.0;
                    loaded.FlySpeed = double.IsFinite(loaded.FlySpeed) && loaded.FlySpeed > 0 ? Math.Clamp(loaded.FlySpeed, 0.1, 5.0) : 1.0;
                    loaded.FlyFastMultiplier = double.IsFinite(loaded.FlyFastMultiplier) && loaded.FlyFastMultiplier >= 1 ? Math.Clamp(loaded.FlyFastMultiplier, 1.0, 10.0) : 3.0;
                    loaded.FlyLookSensitivity = double.IsFinite(loaded.FlyLookSensitivity) && loaded.FlyLookSensitivity > 0 ? Math.Clamp(loaded.FlyLookSensitivity, 0.1, 2.0) : 0.5;
                    loaded.QualityProfile ??= "high";
                    if (loaded.QualityProfile != "fast" && loaded.QualityProfile != "balanced" && loaded.QualityProfile != "high" && loaded.QualityProfile != "custom") loaded.QualityProfile = "high";
                    loaded.CustomTessellation = Math.Clamp(loaded.CustomTessellation <= 0 ? 4 : loaded.CustomTessellation, 1, 6);
                    if (loaded.CustomTextureCompression != "rgba" && loaded.CustomTextureCompression != "bc7" && loaded.CustomTextureCompression != "bc7hq") loaded.CustomTextureCompression = "rgba";
                    if (loaded.TextureCompression != "rgba" && loaded.TextureCompression != "bc7" && loaded.TextureCompression != "bc7hq") loaded.TextureCompression = loaded.CompressTexturesBc7 ? "bc7" : "rgba";
                    loaded.CompressTexturesBc7 = loaded.TextureCompression != "rgba";
                    loaded.Theme = ThemeManager.Normalize(loaded.Theme);
                    loaded.BackgroundImagePath ??= "";
                    loaded.Shortcuts ??= new();
                    if (loaded.YoinkExportFormat != "glb" && loaded.YoinkExportFormat != "vrm") loaded.YoinkExportFormat = "fbx";
                    if (loaded.YoinkExportFps != "60") loaded.YoinkExportFps = "30";
                    if (loaded.YoinkExportMode != "added" && loaded.YoinkExportMode != "selected") loaded.YoinkExportMode = "all";
                    loaded.YoinkExportDirectory ??= "";
                    loaded.ExportProfile ??= "Default";
                    if (string.IsNullOrWhiteSpace(loaded.ExportProfile)) loaded.ExportProfile = "Default";
                    if (loaded.ExportAxis != "zup") loaded.ExportAxis = "yup";
                    if (loaded.ExportForward != "posz" && loaded.ExportForward != "posx") loaded.ExportForward = "negz";
                    loaded.ExportScale = double.IsFinite(loaded.ExportScale) && loaded.ExportScale > 0 ? Math.Clamp(loaded.ExportScale, 0.0001, 10000.0) : 1.0;
                    if (loaded.ExportNaming != "unity") loaded.ExportNaming = "default";
                    if (loaded.ExportTexturePack != "orm" && loaded.ExportTexturePack != "metallic") loaded.ExportTexturePack = "none";
                    loaded.ExportLods = Math.Clamp(loaded.ExportLods, 0, 2);
                    if (loaded.MeasureUnit != "cm" && loaded.MeasureUnit != "ft") loaded.MeasureUnit = "cm";
                    return loaded;
                }
            }
        }
        catch { /* corrupt or inaccessible settings: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch { /* preferences are best effort */ }
    }

    public void AddRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 8) RecentFiles.RemoveRange(8, RecentFiles.Count - 8);
    }

    public void RemoveRecent(string path) =>
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
}
