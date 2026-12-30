using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SceneSettings _sceneSettings = new();
    private readonly RenderBackend _renderBackend;
    private readonly ViewportHost _viewportA;
    private readonly ViewportHost _viewportB;

    private readonly ModelScene?[] _scenes = new ModelScene?[2];
    private readonly string?[] _scenePaths = new string?[2];
    private readonly bool[] _loading = new bool[2];
    private readonly string?[] _loadingName = new string?[2];
    private readonly string?[] _error = new string?[2];
    private readonly int[] _selectedAnim = { -1, -1 };
    private readonly double[] _playbackSpeeds = { 1.0, 1.0 };

    private Func<Task>? _slotPrimaryA;
    private Func<Task>? _slotPrimaryB;

    private int _activeSlot;
    private bool _compareMode;
    private string _compareViewMode = "side";
    private double _curtainFraction = 0.5;
    private Popup? _curtainPopup;
    private Border? _curtainHandle;
    private bool _updatingCurtainSlider;
    private WriteableBitmap? _compareDiffBitmap;
    private byte[]? _diffPixelsA, _diffPixelsB, _diffOut;
    private int _diffW, _diffH;
    private long _lastDiffTicks;
    private readonly List<System.Windows.Shapes.Rectangle> _onionMarks = new();
    private readonly FileSystemWatcher?[] _modelWatchers = new FileSystemWatcher?[2];
    private readonly bool[] _suppressWatcher = new bool[2];
    private readonly bool[] _reloadingSlot = new bool[2];
    private bool _presentation;
    private WindowState _prePresentationState = WindowState.Normal;
    private double _preLeft, _preTop, _preWidth, _preHeight;
    private bool _preTopmost;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    private const int WM_GETMINMAXINFO = 0x0024;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    private bool _inspectorOnModelTab;
    private bool _updatingInspector;
    private bool _updatingAnimationList;
    private bool _updatingTimeline;
    private bool _loop = true;
    private float _fovDeg = 36f;
    private bool _syncCamera;
    private bool _syncAnim;
    private bool _syncingCamera;
    private string _measureUnit = "cm";
    private EffectsWindow? _effectsWindow;
    private MeshTexturesWindow? _meshTexturesWindow;
    private DispatcherTimer? _perfTimer;
    private readonly ModelHistory _modelHistory = new();
    private readonly bool _uiTestMode = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--ui-test", StringComparison.OrdinalIgnoreCase));
    private readonly string _uiTestShotsDir = ResolveUiTestShotsDir();
    private bool _shaderTweaksExpanded;
    private readonly Dictionary<string, bool> _collapsedShaderGroups = new();
    private CollapsibleSection? _activeShaderGroup;
    private bool _animationExpanded = true;
    private bool _modelShadingExpanded = true;
    private bool _shapeKeysExpanded = true;
    private bool _scaleExpanded = true;
    private bool _azimuthAnimating;
    private long _lastAzimuthTicks;
    private DispatcherTimer? _azimuthAnimTimer;
    private bool _lightsExpanded = true;
    private bool _environmentExpanded = true;
    private SceneTreeNode? _selectedTreeNode;

    private string? _folderRoot;
    private bool _folderDragging;
    private string? _folderDragPath;
    private TreeViewItem? _folderDragItem;
    private string _hierarchyFilter = "";
    private Point _folderDragStart;
    private readonly HashSet<string> _folderExpandedPaths = new(StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _uiTimer;

    private static readonly double[] PlaybackSpeedCycle = { 0.25, 0.5, 1.0, 1.5, 2.0 };

    private static readonly string[] LightPalette =
    {
        "#FFFFFF", "#FFEDD2", "#FFA45C", "#FF7AC8", "#A98CFF", "#6EE7F9", "#C9F26B"
    };

    private static readonly string[] SkyPalette =
    {
        "#576FB0", "#7C5CFF", "#3F8FD8", "#F08A5D", "#E86FA6", "#4FC3B5", "#D9C97A"
    };

    private static readonly string[] GroundPalette =
    {
        "#1C1A22", "#3A2A1A", "#12222E", "#1E1636", "#2B1B2B", "#243528", "#2E2E38"
    };

    private static readonly string[] BackgroundPalette =
    {
        "#1B2237", "#0B0E18", "#2A1B4D", "#4B1F52", "#0F2E3A", "#3A2A1A", "#1B2440"
    };

    private static readonly string[] OutlinePalette =
    {
        "#060609", "#2A2A33", "#4A3226", "#1B2A52", "#3B1F4F", "#5B5B66", "#F2F2F2"
    };

    private static readonly string[] ShadePalette =
    {
        "#858FAD", "#6E7BA6", "#9C8FBF", "#C98A8A", "#7FA9C9", "#8FC9A0", "#D9C97A"
    };

    private static readonly string[] RimPalette =
    {
        "#FFFFFF", "#FFF1D6", "#FFD3A8", "#FFB3C7", "#C9D4FF", "#B8F1FF", "#FFE066"
    };

    private static readonly string[] HighlightPalette =
    {
        "#FFFFFF", "#FFF4DE", "#FFE2B8", "#FFD1DC", "#D9E2FF", "#C8FFF4", "#FFE066"
    };

    public MainWindow()
    {
        _settings = AppSettings.Load();
        string lang = Loc.Normalize(_settings.Language);
        if (lang.Length == 0) lang = Loc.DetectFromSystem();
        Loc.SetLanguage(lang);

        Shortcuts.Load(_settings);
        _syncCamera = _settings.SyncCamera;
        _syncAnim = _settings.SyncAnim;
        _measureUnit = _settings.MeasureUnit == "ft" ? "ft" : "cm";

        _sceneSettings.ApplyPreset(_settings.LightPreset);
        _sceneSettings.ShowGrid = _settings.ShowGrid;
        _sceneSettings.ShowLights = _settings.ShowLights;
        _sceneSettings.Shadows = ProfileShadows(_settings);
        _sceneSettings.InvertCamera = _settings.InvertCamera;
        _sceneSettings.ShowViewGizmo = _settings.ShowViewGizmo;
        _sceneSettings.ShowRuler = _settings.ShowRuler;
        _sceneSettings.TessellationLevel = ProfileTessellation(_settings);
        // Always start in PBR when the program opens; a shading change applies only to the current session.
        _sceneSettings.Shading = "pbr";
        _settings.Shading = "pbr";
        _sceneSettings.RulerStyle = _settings.RulerStyle;
        _sceneSettings.RulerColor = ParseHexColor(_settings.RulerColor);
        _sceneSettings.WireColor = ParseHexColor(_settings.WireColor);
        _sceneSettings.WireOpacity = (float)Math.Clamp(_settings.WireOpacity, 0.0, 1.0);
        ThemeManager.Apply(_settings.Theme);
        _sceneSettings.DoubleSided = _settings.DoubleSided;
        _sceneSettings.AnimationFpsCap = Math.Clamp(_settings.AnimationFpsCap, 1, 240);
        _sceneSettings.FlySpeed = (float)Math.Clamp(_settings.FlySpeed, 0.1, 5.0);
        _sceneSettings.FlyFastMultiplier = (float)Math.Clamp(_settings.FlyFastMultiplier, 1.0, 10.0);
        _sceneSettings.FlyLookSensitivity = (float)Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0);
        _sceneSettings.FlyInvertY = _settings.FlyInvertY;
        _sceneSettings.FlySmoothing = _settings.FlySmoothing;
        _sceneSettings.TextureCompression = ProfileCompression(_settings);
        _sceneSettings.CompressTexturesBc7 = _sceneSettings.TextureCompression != "rgba";
        ApplyOnionSettings();
        if (_settings.EnginePreset != "none") _sceneSettings.ApplyEnginePreset(_settings.EnginePreset);

        InitializeComponent();
        ToolbarInner.LayoutUpdated += (_, _) => UpdateToolbarLayout();
        WireSceneNumericFields();
        OnionTimelineMarks.SizeChanged += (_, _) => UpdatePlaybackUi();
        _perfTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _perfTimer.Tick += (_, _) => UpdatePerformanceText();
        UpdatePerformanceOverlay();
        if (_uiTestMode)
        {
            // Hidden test run: the window stays invisible and far off-screen, without activation, so the
            // tests never touch the desktop, while the WPF tree is still laid out for off-screen snapshots.
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            Top = -32000;
            Opacity = 0;
            var uiTestTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            uiTestTimer.Tick += async (_, _) => { uiTestTimer.Stop(); await RunUiAutomationTestsAsync(); };
            uiTestTimer.Start();
        }

        // Never open larger than the desktop work area (screen minus taskbar).
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Math.Max(MinWidth, _settings.WindowWidth), Math.Max(MinWidth, workArea.Width));
        Height = Math.Min(Math.Max(MinHeight, _settings.WindowHeight), Math.Max(MinHeight, workArea.Height));
        if (!_uiTestMode && _settings.WindowMaximized) WindowState = WindowState.Maximized;
        SourceInitialized += OnWindowSourceInitialized;

        _renderBackend = RenderBackendExtensions.Parse(_settings.RenderBackend);
        _viewportA = new ViewportHost(_sceneSettings, _renderBackend);
        _viewportB = new ViewportHost(_sceneSettings, _renderBackend);
        HostA.Children.Add(_viewportA);
        // Viewport B stays detached until compare mode: each viewport builds its own D3D11
        // device and compiles its shaders, which doubles startup time when done eagerly.
        // The UI smoke test drives both viewports from the start, so it attaches B immediately.
        if (_uiTestMode) HostB.Children.Add(_viewportB);
        WireViewport(_viewportA, 0);
        WireViewport(_viewportB, 1);
        UpdatePerformanceOverlay();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        _uiTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _uiTimer.Tick += OnUiTimerTick;
        _azimuthAnimTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _azimuthAnimTimer.Tick += OnAzimuthAnimTick;

        GridToggle.IsChecked = _sceneSettings.ShowGrid;
        LightsToggle.IsChecked = _sceneSettings.ShowLights;
        ShadowToggle.IsChecked = _sceneSettings.Shadows;

        BuildSwatches();
        ApplyInterfaceBackground();
        StageGrid.SizeChanged += (_, _) => UpdateCurtainLayout();
        HostB.SizeChanged += (_, _) => UpdateCurtainViewportClip();
        _viewportB.SizeChanged += (_, _) => UpdateCurtainViewportClip();

        Loc.LanguageChanged += OnLanguageChanged;
        StateChanged += (_, _) =>
        {
            UpdateMaxGlyph();
            if (WindowState == WindowState.Minimized) CloseCurtainPopup();
            else if (CompareCurtainActive) UpdateCurtainLayout();
        };
        DragOver += OnWindowDragOver;
        Drop += OnWindowDrop;
        PreviewMouseWheel += OnWindowPreviewMouseWheel;
        Activated += (_, _) =>
        {
            _viewportA.ResumeRendering();
            _viewportB.ResumeRendering();
            _viewportA.OnWindowActivated();
            _viewportB.OnWindowActivated();
            if (CompareCurtainActive) UpdateCurtainLayout();
        };
        Deactivated += (_, _) =>
        {
            _viewportA.ResetInputState();
            _viewportB.ResetInputState();
            // Keep only the last frame while another window is active (Yoink, the Animation Editor or another app).
            _viewportA.SuspendRendering();
            _viewportB.SuspendRendering();
            // The popup divider is a topmost window: hide it while Chowme is in the background.
            CloseCurtainPopup();
        };
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closed += OnWindowClosed;

        ApplyLanguage();
        Loaded += OnWindowLoaded;
    }

    // ------------------------------------------------------------------ Properties

    private int CurrentSlot
    {
        get
        {
            if (!_compareMode) return 0;
            if (_scenes[_activeSlot] != null) return _activeSlot;
            if (_scenes[1 - _activeSlot] != null) return 1 - _activeSlot;
            return _activeSlot;
        }
    }

    private ViewportHost CurrentViewport => CurrentSlot == 0 ? _viewportA : _viewportB;
    private ModelScene? CurrentScene => _scenes[CurrentSlot];
    private ModelScene? AnyScene => _scenes[0] ?? _scenes[1];

    // ------------------------------------------------------------------ Wiring

    private void WireViewport(ViewportHost vp, int slot)
    {
        vp.Activated += _ =>
        {
            if (_compareMode && _scenes[slot] != null && _activeSlot != slot)
                SetActiveSlot(slot);
        };
        vp.FilesDropped += (_, files, alt) => HandleDroppedFiles(files, slot, alt);
        vp.PlaybackStopped += _ =>
        {
            if (ReferenceEquals(vp, CurrentViewport))
            {
                UpdatePlaybackUi();
                UpdateUiTimerState();
            }
        };
        vp.MeasurementChanged += _ => UpdateStatusHint();
        vp.CameraMoved += OnViewportCameraMoved;
        vp.FrameRendered += OnViewportFrameRendered;
        vp.LightSettingsDragged += _ => SyncSlidersFromSettings();
        vp.ShortcutPressed += (_, key, mods) =>
        {
            if (mods == ModifierKeys.None && (key == Key.Left || key == Key.Right) && HandleAnimationArrow(key == Key.Right ? 1 : -1)) return;
            if (HandleShortcut(key, mods)) { /* handled inside viewport */ }
        };
        vp.InitializationFailed += (_, message) =>
        {
            ErrorLog.Write($"Viewport initialization failed ({_renderBackend})", message);
            if (_scenes[slot] == null)
            {
                _loading[slot] = false;
                _error[slot] = Loc.F("error.viewport", _renderBackend == RenderBackend.Vulkan ? "Vulkan" : "Direct3D 11", message);
                UpdateSlotOverlay(slot);
            }
            ShowToast(Loc.F("toast.failed", message));
        };
    }

    private void OnViewportCameraMoved(ViewportHost source)
    {
        if (OrthoToggle != null) OrthoToggle.IsChecked = CurrentViewport.IsOrthographic;
        if (FlyToggle != null) FlyToggle.IsChecked = CurrentViewport.IsFlyMode;
        if (!_compareMode || !_syncCamera || _syncingCamera) return;
        var other = ReferenceEquals(source, _viewportA) ? _viewportB : _viewportA;
        if (!other.HasScene) return;
        _syncingCamera = true;
        try { other.SyncCameraFrom(source); }
        finally { _syncingCamera = false; }
        ViewportHost.LogDiag($"sync-camera-copy srcYaw={source.CameraYawDeg:0.0} srcPitch={source.CameraPitchDeg:0.0} srcDist={source.CameraDistance:0.000} dstYaw={other.CameraYawDeg:0.0} dstPitch={other.CameraPitchDeg:0.0} dstDist={other.CameraDistance:0.000}");
    }

    // ------------------------------------------------------------------ Localization

    private void OnLanguageChanged() => ApplyLanguage();

    private void SwitchLanguage(string language)
    {
        if (Loc.Language == language) return;
        _settings.Language = language;
        Loc.SetLanguage(language);
    }

    private void OnLangEsClick(object sender, RoutedEventArgs e) => SwitchLanguage(Loc.Spanish);
    private void OnLangEnClick(object sender, RoutedEventArgs e) => SwitchLanguage(Loc.English);
    private void OnLangJaClick(object sender, RoutedEventArgs e) => SwitchLanguage(Loc.Japanese);

    private void ApplyLanguage()
    {
        bool spanish = Loc.Language == Loc.Spanish;
        bool english = Loc.Language == Loc.English;
        _meshTexturesWindow?.RefreshLanguage();
        void SetTip(DependencyObject el, string key) => ToolTipService.SetToolTip(el, Loc.T(key));

        // Title bar / sidebar
        TitleBar.ToolTip = null;
        ToolTipService.SetToolTip(MinButton, Loc.T("titlebar.minimize"));
        ToolTipService.SetToolTip(MaxButton, Loc.T("titlebar.maximize"));
        ToolTipService.SetToolTip(CloseButton, Loc.T("titlebar.close"));
        LangEs.IsChecked = spanish;
        LangEn.IsChecked = english;
        LangJa.IsChecked = Loc.Language == Loc.Japanese;
        ToolTipService.SetToolTip(LangEs, Loc.T("lang.tooltip"));
        ToolTipService.SetToolTip(LangEn, Loc.T("lang.tooltip"));
        ToolTipService.SetToolTip(LangJa, Loc.T("lang.tooltip"));

        TaglineText.Text = Loc.T("app.tagline");
        OpenButtonText.Text = Loc.T("sidebar.open");
        OpenSubText.Text = Loc.T("sidebar.open.sub");
        YoinkButtonText.Text = Loc.T("sidebar.yoink");
        YoinkSubText.Text = Loc.T("sidebar.yoink.sub");
        ToolTipService.SetToolTip(YoinkButton, Loc.T("yoink.heading"));
        AboutButtonText.Text = Loc.T("sidebar.about");
        ErrorLogButtonText.Text = Loc.T("sidebar.errorlog");
        ToolTipService.SetToolTip(RecentButton, Loc.T("sidebar.recent.files.tip"));
        UpdateRecentButtonText();

        // Welcome
        WelcomeTitle.Text = Loc.T("welcome.title");
        WelcomeSub.Text = Loc.T("welcome.sub");
        WelcomeOpenText.Text = Loc.T("welcome.open");
        WelcomeCompareText.Text = Loc.T("welcome.compare");
        FeaturePbrText.Text = Loc.T("welcome.feature.pbr");
        FeatureAnimText.Text = Loc.T("welcome.feature.anim");
        FeatureLocalText.Text = Loc.T("welcome.feature.local");
        WelcomeHintText.Text = Loc.T("welcome.hint");

        // Toolbar
        FitText.Text = Loc.T("tb.fit");
        ResetText.Text = Loc.T("tb.reset");
        GridText.Text = Loc.T("tb.grid");
        LightsText.Text = Loc.T("tb.lights");
        ToolTipService.SetToolTip(LightsToggle, Loc.T("tb.lights.tip"));
        WireText.Text = Loc.T("tb.wire");
        ShadowText.Text = Loc.T("tb.shadows");
        OrthoText.Text = Loc.T("tb.ortho");
        FlyText.Text = Loc.T("tb.fly");
        MeasureText.Text = Loc.T("tb.measure");
        MeasureClearText.Text = Loc.T("tb.measure.clear");
        FaceOrientationText.Text = Loc.T("tb.face");
        ToolTipService.SetToolTip(FaceOrientationToggle, Loc.T("tb.face.tip"));
        ExportCompareText.Text = Loc.T("tb.exportab");
        ToolTipService.SetToolTip(ExportCompareButton, Loc.T("tb.exportab.tip"));
        CompareSideText.Text = Loc.T("compare.side");
        CompareCurtainText.Text = Loc.T("compare.curtain");
        CompareDiffText.Text = Loc.T("compare.diff");
        SetTip(CompareSideButton, "compare.side.tip");
        SetTip(CompareCurtainButton, "compare.curtain.tip");
        SetTip(CompareDiffButton, "compare.diff.tip");
        OnionReferenceText.Text = Loc.T("insp.model.anim.onion.reference");
        OnionPinText.Text = Loc.T("insp.model.anim.onion.pin");
        OnionSilhouetteText.Text = Loc.T("insp.model.anim.onion.silhouette");
        SetTip(OnionPinButton, "insp.model.anim.onion.pin.tip");
        SetTip(OnionSilhouetteCheck, "insp.model.anim.onion.silhouette.tip");
        ScreenshotText.Text = Loc.T("tb.screenshot");
        TransparentText.Text = Loc.T("tb.transparent");
        ToolTipService.SetToolTip(TransparentToggle, Loc.T("tb.transparent.tip"));
        TurntableText.Text = Loc.T("tb.turntable");
        ToolTipService.SetToolTip(TurntableButton, Loc.T("tb.turntable.tip"));
        SheetText.Text = Loc.T("tb.sheet");
        ToolTipService.SetToolTip(SheetButton, Loc.T("tb.sheet.tip"));
        VideoText.Text = Loc.T("tb.video");
        ToolTipService.SetToolTip(VideoButton, Loc.T("tb.video.tip"));
        VideoTurntableItem.Header = Loc.T("tb.video.turntable");
        VideoAnimItem.Header = Loc.T("tb.video.anim");
        TransparentToggle.IsChecked = _settings.TransparentScreenshot;
        PresentText.Text = Loc.T("tb.present");
        StatsButtonText.Text = Loc.T("tb.stats");
        ToolTipService.SetToolTip(StatsButton, Loc.T("tb.stats.tip"));
        EffectsButtonText.Text = Loc.T("tb.fx");
        ToolTipService.SetToolTip(EffectsButton, Loc.T("tb.fx.tip"));
        ToolTipService.SetToolTip(FitButton, Loc.T("tb.fit.tip"));
        ToolTipService.SetToolTip(ResetButton, Loc.T("tb.reset.tip"));
        ToolTipService.SetToolTip(GridToggle, Loc.T("tb.grid.tip"));
        ToolTipService.SetToolTip(WireToggle, Loc.T("tb.wire.tip"));
        ToolTipService.SetToolTip(ShadowToggle, Loc.T("tb.shadows.tip"));
        ToolTipService.SetToolTip(OrthoToggle, Loc.T("tb.ortho.tip"));
        ToolTipService.SetToolTip(FlyToggle, Loc.T("tb.fly.tip"));
        ToolTipService.SetToolTip(MeasureToggle, Loc.T("tb.measure.tip"));
        ToolTipService.SetToolTip(MeasureClearButton, Loc.T("tb.measure.clear"));
        ToolTipService.SetToolTip(ScreenshotButton, Loc.T("tb.screenshot.tip"));
        ToolTipService.SetToolTip(PresentButton, Loc.T("tb.present.tip"));
        SettingsButtonText.Text = Loc.T("tb.settings");
        ToolTipService.SetToolTip(SettingsButton, Loc.T("tb.settings.tip"));
        SyncCameraText.Text = Loc.T("tb.sync");
        ToolTipService.SetToolTip(SyncCameraToggle, Loc.T("tb.sync.tip"));
        SyncAnimText.Text = Loc.T("tb.syncanim");
        ToolTipService.SetToolTip(SyncAnimToggle, Loc.T("tb.syncanim.tip"));
        OnionFramesLabel.Text = Loc.T("settings.onion.frames");
        OnionUnitLabel.Text = Loc.T("settings.onion.offset.unit");
        OnionUnitFramesText.Text = Loc.T("settings.onion.unit.frames");
        OnionUnitSecondsText.Text = Loc.T("settings.onion.unit.seconds");
        OnionSpacingFramesLabel.Text = Loc.T("settings.onion.offset");
        OnionSpacingSecondsLabel.Text = Loc.T("settings.onion.offsetSeconds");
        OnionSpacingDistanceLabel.Text = Loc.T("settings.onion.offsetDistance");
        UpdateMeasureUnitUi();
        UpdateSyncCameraUi();

        // Viewport headers
        ViewsAText.Text = Loc.T("tb.views");
        ViewsBText.Text = Loc.T("tb.views");
        ToolTipService.SetToolTip(ViewsAButton, Loc.T("tb.views.tip"));
        ToolTipService.SetToolTip(ViewsBButton, Loc.T("tb.views.tip"));
        ChangeAText.Text = Loc.T("vp.change");
        ChangeBText.Text = Loc.T("vp.change");
        CloseAText.Text = "✕";
        BadgeAText.Text = Loc.T("vp.a");
        BadgeBText.Text = Loc.T("vp.b");

        // Inspector
        InspectorEmptyTitle.Text = Loc.T("insp.empty.title");
        InspectorEmptySub.Text = Loc.T("insp.empty.sub");
        SceneTabText.Text = Loc.T("insp.tab.scene");
        ModelTabText.Text = Loc.T("insp.tab.model");
        PresetsHeader.Text = Loc.T("insp.scene.presets");
        PresetStudioText.Text = Loc.T("insp.scene.preset.studio");
        PresetSunsetText.Text = Loc.T("insp.scene.preset.sunset");
        PresetOceanText.Text = Loc.T("insp.scene.preset.ocean");
        PresetNightText.Text = Loc.T("insp.scene.preset.night");
        SetTip(PresetStudio, "insp.scene.preset.studio.tip");
        SetTip(PresetSunset, "insp.scene.preset.sunset.tip");
        SetTip(PresetOcean, "insp.scene.preset.ocean.tip");
        SetTip(PresetNight, "insp.scene.preset.night.tip");
        LightsHeaderText.Text = Loc.T("insp.scene.lights");
        ToolTipService.SetToolTip(LightsHeaderButton, Loc.T("insp.scene.lights.toggle"));
        ToolTipService.SetToolTip(ResetLightsButton, Loc.T("insp.scene.reset.lights"));
        KeyLightLabel.Text = Loc.T("insp.scene.key");
        KeyIntensityLabel.Text = Loc.T("insp.scene.intensity");
        KeyAzimuthLabel.Text = Loc.T("insp.scene.azimuth");
        ToolTipService.SetToolTip(KeyAzimuthAnimateButton, Loc.T(_azimuthAnimating ? "insp.scene.azimuth.anim.off" : "insp.scene.azimuth.anim.on"));
        KeyElevationLabel.Text = Loc.T("insp.scene.elevation");
        KeyColorLabel.Text = Loc.T("insp.scene.color");
        FillLightLabel.Text = Loc.T("insp.scene.fill");
        FillIntensityLabel.Text = Loc.T("insp.scene.intensity");
        FillColorLabel.Text = Loc.T("insp.scene.color");
        RimLightLabel.Text = Loc.T("insp.scene.rim");
        RimIntensityLabel.Text = Loc.T("insp.scene.intensity");
        RimColorLabel.Text = Loc.T("insp.scene.color");
        // Tooltips for every light control in the Scene tab.
        SetTip(KeyLightLabel, "insp.scene.key.tip");
        SetTip(KeyIntensityLabel, "insp.scene.intensity.tip");
        SetTip(KeyIntensitySlider, "insp.scene.intensity.tip");
        SetTip(KeyIntensityValue, "insp.scene.intensity.tip");
        SetTip(KeyAzimuthLabel, "insp.scene.azimuth.tip");
        SetTip(KeyAzimuthSlider, "insp.scene.azimuth.tip");
        SetTip(KeyAzimuthValue, "insp.scene.azimuth.tip");
        SetTip(KeyElevationLabel, "insp.scene.elevation.tip");
        SetTip(KeyElevationSlider, "insp.scene.elevation.tip");
        SetTip(KeyElevationValue, "insp.scene.elevation.tip");
        SetTip(KeyColorLabel, "insp.scene.color.tip");
        SetTip(KeySwatches, "insp.scene.color.tip");
        SetTip(FillLightLabel, "insp.scene.fill.tip");
        SetTip(FillIntensityLabel, "insp.scene.intensity.tip");
        SetTip(FillIntensitySlider, "insp.scene.intensity.tip");
        SetTip(FillIntensityValue, "insp.scene.intensity.tip");
        SetTip(FillColorLabel, "insp.scene.color.tip");
        SetTip(FillSwatches, "insp.scene.color.tip");
        SetTip(RimLightLabel, "insp.scene.rim.tip");
        SetTip(RimIntensityLabel, "insp.scene.intensity.tip");
        SetTip(RimIntensitySlider, "insp.scene.intensity.tip");
        SetTip(RimIntensityValue, "insp.scene.intensity.tip");
        SetTip(RimColorLabel, "insp.scene.color.tip");
        SetTip(RimSwatches, "insp.scene.color.tip");
        EnvironmentHeaderText.Text = Loc.T("insp.scene.environment");
        ToolTipService.SetToolTip(EnvironmentHeaderButton, Loc.T("insp.scene.environment.toggle"));
        ToolTipService.SetToolTip(EnvironmentCard, Loc.T("insp.scene.envmap.drop.tip"));
        ToolTipService.SetToolTip(ResetEnvironmentButton, Loc.T("insp.scene.reset.environment"));
        AmbientLabel.Text = Loc.T("insp.scene.ambient");
        ReflectionsLabel.Text = Loc.T("insp.scene.reflections");
        FovLabel.Text = Loc.T("insp.scene.fov");
        SkyColorLabel.Text = Loc.T("insp.scene.sky");
        GroundColorLabel.Text = Loc.T("insp.scene.ground");
        BgTopLabel.Text = Loc.T("insp.scene.bgtop");
        BgBottomLabel.Text = Loc.T("insp.scene.bgbottom");
        LightTipText.Text = Loc.T("insp.scene.tip");
        SetTip(AmbientLabel, "insp.scene.ambient.tip");
        SetTip(AmbientSlider, "insp.scene.ambient.tip");
        SetTip(AmbientValue, "insp.scene.ambient.tip");
        SetTip(ReflectionsLabel, "insp.scene.reflections.tip");
        SetTip(EnvSlider, "insp.scene.reflections.tip");
        SetTip(EnvValue, "insp.scene.reflections.tip");
        SetTip(EnvRotationLabel, "insp.scene.envmap.rotation.tip");
        SetTip(EnvRotationSlider, "insp.scene.envmap.rotation.tip");
        SetTip(EnvRotationValue, "insp.scene.envmap.rotation.tip");
        SetTip(EnvBackgroundLabel, "insp.scene.envmap.background.tip");
        SetTip(EnvBackgroundSlider, "insp.scene.envmap.background.tip");
        SetTip(EnvBackgroundValue, "insp.scene.envmap.background.tip");
        SetTip(EnvLoadButton, "insp.scene.envmap.load.tip");
        SetTip(FovLabel, "insp.scene.fov.tip");
        SetTip(FovSlider, "insp.scene.fov.tip");
        SetTip(FovValue, "insp.scene.fov.tip");
        SetTip(SkyColorLabel, "insp.scene.sky.tip");
        SetTip(SkySwatches, "insp.scene.sky.tip");
        SetTip(GroundColorLabel, "insp.scene.ground.tip");
        SetTip(GroundSwatches, "insp.scene.ground.tip");
        SetTip(BgTopLabel, "insp.scene.bgtop.tip");
        SetTip(BgTopSwatches, "insp.scene.bgtop.tip");
        SetTip(BgBottomLabel, "insp.scene.bgbottom.tip");
        SetTip(BgBottomSwatches, "insp.scene.bgbottom.tip");
        SyncSceneSectionsUi();
        EnginePresetsHeader.Text = Loc.T("insp.scene.engine");
        PresetUnityText.Text = Loc.T("insp.scene.engine.unity");
        PresetUnrealText.Text = Loc.T("insp.scene.engine.unreal");
        PresetGodotText.Text = Loc.T("insp.scene.engine.godot");
        SetTip(PresetUnity, "insp.scene.engine.unity.tip");
        SetTip(PresetUnreal, "insp.scene.engine.unreal.tip");
        SetTip(PresetGodot, "insp.scene.engine.godot.tip");
        ModelShadingHeaderText.Text = Loc.T("insp.model.shading");
        ModelShadingPbrText.Text = Loc.T("insp.scene.shading.pbr");
        ModelShadingToonText.Text = Loc.T("insp.scene.shading.toon");
        ModelShadingAnimeText.Text = Loc.T("insp.scene.shading.anime");
        ModelShadingHintText.Text = Loc.T("insp.model.shading.hint");
        ShaderTweaksHeaderText.Text = Loc.T("insp.model.tweaks");
        ScaleHeader.Text = Loc.T("insp.model.scale");
        ToolTipService.SetToolTip(RescaleResetButton, Loc.T("insp.model.scale.original"));
        ShapeKeysHeaderText.Text = Loc.T("insp.model.shapekeys");
        NoShapeKeysText.Text = Loc.T("insp.model.shapekeys.none");
        ShapeKeysHintText.Text = Loc.T("insp.model.shapekeys.hint");
        ScaleValueLabel.Text = Loc.T("insp.model.scale.value");
        RescaleApplyText.Text = Loc.T("insp.model.scale.apply");
        SyncShaderTweaksUi();
        RefreshScaleUi(CurrentScene);
        EnvLoadText.Text = Loc.T("insp.scene.envmap.load");
        ToolTipService.SetToolTip(EnvClearButton, Loc.T("insp.scene.envmap.clear"));
        EnvRotationLabel.Text = Loc.T("insp.scene.envmap.rotation");
        EnvBackgroundLabel.Text = Loc.T("insp.scene.envmap.background");
        ToolTipService.SetToolTip(EnvBackgroundSlider, Loc.T("insp.scene.envmap.background.tip"));
        UseEnvText.Text = Loc.T("insp.scene.envmap.use");
        ToolTipService.SetToolTip(UseEnvCheck, Loc.T("insp.scene.envmap.use.tip"));
        UpdateEnvUi();

        AnimationHeaderText.Text = Loc.T("insp.model.animation");
        SyncModelSectionsUi();
        RefreshShapeKeys(CurrentScene);
        NoAnimationsText.Text = Loc.T("insp.model.anim.none");
        HierarchyHeader.Text = Loc.T("insp.model.hierarchy");
        NoHierarchyText.Text = Loc.T("insp.model.hierarchy.empty");
        LoopText.Text = Loc.T("insp.model.anim.loop");
        ToolTipService.SetToolTip(SpeedButton, Loc.T("insp.model.anim.speed"));
        ToolTipService.SetToolTip(PrevFrameButton, Loc.T("insp.model.anim.prevFrame"));
        ToolTipService.SetToolTip(NextFrameButton, Loc.T("insp.model.anim.nextFrame"));
        AnimationKeyHintText.Text = Loc.T("insp.model.anim.keysHint");
        HierarchyShowAllText.Text = Loc.T("hier.showAll");
        FolderRefreshText.Text = Loc.T("folder.refresh");
        FolderEmptyText.Text = Loc.T("folder.empty");
        ToolTipService.SetToolTip(FolderRefreshButton, Loc.T("folder.refresh"));
        ToolTipService.SetToolTip(FolderCloseButton, Loc.T("folder.close"));
        UpdateFolderHeader();

        // Presentation bar
        PresTitleText.Text = Loc.T("pres.bar");
        PresFitText.Text = Loc.T("pres.fit");
        PresCaptureText.Text = Loc.T("pres.capture");
        PresExitText.Text = Loc.T("pres.exit");

        UpdateRecentButtonText();
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
    }

    // ------------------------------------------------------------------ Recent files

    private void UpdateRecentButtonText()
    {
        if (RecentButtonText == null) return;
        int count = _settings.RecentFiles.Count(p => !string.IsNullOrWhiteSpace(p));
        string label = Loc.T("sidebar.recent.files");
        RecentButtonText.Text = count > 0 ? $"{label} ({count})" : label;
    }

    private void OnRecentButtonClick(object sender, RoutedEventArgs e)
    {
        var window = new RecentWindow(_settings, path =>
        {
            int slot = TargetSlotForOpen();
            _ = LoadModelIntoSlotAsync(slot, path);
        }, UpdateRecentButtonText) { Owner = this };
        window.ShowDialog();
        UpdateRecentButtonText();
        ViewportHost.LogDiag("recent-window-closed");
    }

    // ------------------------------------------------------------------ Title / chrome

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
    }

    /// <summary>Constrains the maximized window to the monitor work area so it never covers the taskbar.</summary>
    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            IntPtr monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
                mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
                mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
                mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
                Marshal.StructureToPtr(mmi, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    private void UpdateMaxGlyph()
    {
        if (MaxGlyph == null) return;
        MaxGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        ToolTipService.SetToolTip(MaxButton, Loc.T(WindowState == WindowState.Maximized ? "titlebar.restore" : "titlebar.maximize"));
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateTitle()
    {
        if (TitleFileText == null) return;
        string? a = _scenes[0]?.FileName;
        string? b = _scenes[1]?.FileName;
        string? pa = _scenePaths[0] ?? _scenes[0]?.FilePath;
        string? pb = _scenePaths[1] ?? _scenes[1]?.FilePath;
        if (_compareMode)
        {
            string ta = a ?? "…";
            string tb = b ?? "…";
            Title = a != null && b != null ? Loc.F("title.compare", a, b) : a != null ? Loc.F("title.compareB", a) : Loc.T("title.untitled");
            string pathA = string.IsNullOrWhiteSpace(pa) ? ta : pa!;
            string pathB = string.IsNullOrWhiteSpace(pb) ? tb : pb!;
            TitleFileText.Text = $"A · {pathA}    B · {pathB}";
            ToolTipService.SetToolTip(TitleFileText, $"A · {pathA}\nB · {pathB}");
        }
        else
        {
            Title = a != null ? Loc.F("title.file", a) : Loc.T("title.untitled");
            // Show the full path so two versions of the same model in different folders cannot be confused.
            string path = string.IsNullOrWhiteSpace(pa) ? (a ?? "") : pa!;
            TitleFileText.Text = path.Length > 0 ? path : Loc.T("app.tagline");
            ToolTipService.SetToolTip(TitleFileText, path.Length > 0 ? path : null);
        }
    }

    private void UpdateCompareUi()
    {
        CompareButtonText.Text = Loc.T(_compareMode ? "sidebar.compare.exit" : "sidebar.compare");
        CompareSubText.Text = Loc.T(_compareMode ? "sidebar.compare.exit.sub" : "sidebar.compare.sub");

        BadgeA.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
        HeaderFileA.Margin = _compareMode ? new Thickness(8, 0, 0, 0) : new Thickness(0);
        CloseAButton.Visibility = _compareMode && _scenes[0] != null ? Visibility.Visible : Visibility.Collapsed;

        PanelB.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
        ColB.Width = _compareMode ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (SyncCameraToggle != null)
        {
            SyncCameraToggle.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
            UpdateSyncCameraUi();
        }
        if (SyncAnimToggle != null)
        {
            SyncAnimToggle.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
            UpdateSyncAnimUi();
        }
        if (ExportCompareButton != null)
            ExportCompareButton.Visibility = _compareMode && _scenes[0] != null && _scenes[1] != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateCompareViewUi();
    }

    private bool CompareDiffActive => _compareMode && _compareViewMode == "diff" && _scenes[0] != null && _scenes[1] != null;
    private bool CompareCurtainActive => _compareMode && _compareViewMode == "curtain" && _scenes[0] != null && _scenes[1] != null;
    private double _diffPercent;

    private void UpdateCompareViewUi()
    {
        if (CompareViewTools == null) return;
        CompareViewTools.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
        CompareSideButton.IsChecked = _compareViewMode == "side";
        CompareCurtainButton.IsChecked = _compareViewMode == "curtain";
        CompareDiffButton.IsChecked = _compareViewMode == "diff";
        bool diff = CompareDiffActive;
        bool curtain = CompareCurtainActive;
        CompareCurtainSlider.Visibility = curtain ? Visibility.Visible : Visibility.Collapsed;
        _updatingCurtainSlider = true;
        try { CompareCurtainSlider.Value = Math.Clamp(_curtainFraction, 0, 1); } finally { _updatingCurtainSlider = false; }
        CompareDiffPanel.Visibility = diff ? Visibility.Visible : Visibility.Collapsed;
        PanelA.Visibility = diff ? Visibility.Collapsed : Visibility.Visible;
        if (diff)
        {
            PanelB.Visibility = Visibility.Collapsed;
            ColB.Width = new GridLength(0);
            CloseCurtainPopup();
            if (_uiTimer != null && !_uiTimer.IsEnabled) { _lastDiffTicks = 0; _uiTimer.Start(); }
            _lastDiffTicks = 0;
        }
        else
        {
            _compareDiffBitmap = null;
            if (CompareDiffImage != null) CompareDiffImage.Source = null;
            PanelB.Visibility = _compareMode ? Visibility.Visible : Visibility.Collapsed;
            ColB.Width = _compareMode && !curtain ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ApplyCurtainLayout(curtain);
            UpdateUiTimerState();
        }
        if (CompareDiffInfo != null)
            CompareDiffInfo.Text = Loc.T("compare.diff.wait");
        UpdateCompareDiffInfo();
    }

    private void UpdateCompareDiffInfo()
    {
        if (CompareDiffInfo == null) return;
        if (CompareDiffActive && _diffPercent > 0)
            CompareDiffInfo.Text = Loc.F("compare.diff.info", _diffPercent);
    }

    private void ApplyCurtainLayout(bool curtain)
    {
        if (PanelB == null) return;
        if (curtain)
        {
            Grid.SetColumn(PanelB, 0);
            Grid.SetColumnSpan(PanelB, 2);
            PanelB.HorizontalAlignment = HorizontalAlignment.Left;
            PanelB.VerticalAlignment = VerticalAlignment.Stretch;
            // Keep the 30 px header row so B's viewport lines up with A's viewport.
            HeaderRowB.Height = new GridLength(30);
            HeaderB.Visibility = Visibility.Collapsed;
            HostBorderB.BorderThickness = new Thickness(0);
            PanelB.ClipToBounds = true;
            Panel.SetZIndex(PanelB, 10);
            UpdateCurtainLayout();
        }
        else
        {
            Grid.SetColumn(PanelB, 1);
            Grid.SetColumnSpan(PanelB, 1);
            PanelB.HorizontalAlignment = HorizontalAlignment.Stretch;
            PanelB.VerticalAlignment = VerticalAlignment.Stretch;
            HeaderRowB.Height = new GridLength(30);
            HeaderB.Visibility = Visibility.Visible;
            HostBorderB.BorderThickness = new Thickness(1, 0, 0, 0);
            PanelB.Width = double.NaN;
            PanelB.Clip = null;
            PanelB.ClipToBounds = false;
            Panel.SetZIndex(PanelB, 0);
            _viewportB.ClearClip();
            CloseCurtainPopup();
        }
    }

    private void UpdateCurtainLayout()
    {
        if (!CompareCurtainActive || PanelB == null || StageGrid == null) return;
        double w = Math.Max(1, StageGrid.ActualWidth);
        double h = Math.Max(1, StageGrid.ActualHeight);
        PanelB.Width = w;
        double cut = Math.Clamp(_curtainFraction, 0, 1) * w;
        PanelB.Clip = new RectangleGeometry(new Rect(0, 0, cut, h));
        UpdateCurtainViewportClip();
        if (!IsActive || WindowState == WindowState.Minimized) { CloseCurtainPopup(); return; }
        EnsureCurtainPopup();
        if (_curtainPopup != null && _curtainHandle != null)
        {
            _curtainPopup.HorizontalOffset = cut - _curtainHandle.Width / 2;
            _curtainPopup.VerticalOffset = 30;
            _curtainHandle.Height = Math.Max(1, h - 30);
            _curtainPopup.IsOpen = true;
        }
    }

    /// <summary>HwndHost ignores WPF clipping, so B's native window is clipped to the curtain split.</summary>
    private void UpdateCurtainViewportClip()
    {
        if (!CompareCurtainActive || StageGrid == null || _viewportB == null) { _viewportB?.ClearClip(); return; }
        double w = Math.Max(1, StageGrid.ActualWidth);
        double cut = Math.Clamp(_curtainFraction, 0, 1) * w;
        _viewportB.SetLeftClipDip(cut);
        _viewportB.PlaceOnTopOfSiblings();
    }

    private void EnsureCurtainPopup()
    {
        if (_curtainPopup != null) return;
        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.White;
        var line = new Border { Width = 2, Background = accent, HorizontalAlignment = HorizontalAlignment.Center };
        var grip = new Border { Width = 10, Height = 44, CornerRadius = new CornerRadius(5), Background = accent, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var grid = new Grid();
        grid.Children.Add(line);
        grid.Children.Add(grip);
        _curtainHandle = new Border
        {
            Width = 16, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Child = grid,
            ToolTip = Loc.T("compare.curtain.handle.tip")
        };
        _curtainHandle.MouseLeftButtonDown += (_, e) => { _curtainHandle.CaptureMouse(); e.Handled = true; };
        _curtainHandle.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(StageGrid);
            SetCurtainFraction(p.X / Math.Max(1, StageGrid.ActualWidth));
        };
        _curtainHandle.MouseLeftButtonUp += (_, e) => { _curtainHandle.ReleaseMouseCapture(); e.Handled = true; };
        _curtainPopup = new Popup
        {
            PlacementTarget = StageGrid, Placement = PlacementMode.Relative, StaysOpen = true,
            AllowsTransparency = true, Child = _curtainHandle, IsHitTestVisible = true
        };
    }

    private void CloseCurtainPopup()
    {
        if (_curtainPopup != null) _curtainPopup.IsOpen = false;
    }

    private void SetCurtainFraction(double value)
    {
        _curtainFraction = Math.Clamp(value, 0.0, 1.0);
        bool prev = _updatingCurtainSlider;
        _updatingCurtainSlider = true;
        try { if (CompareCurtainSlider != null) CompareCurtainSlider.Value = _curtainFraction; } finally { _updatingCurtainSlider = prev; }
        UpdateCurtainLayout();
    }

    private void OnCompareViewModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string mode } && mode is "side" or "curtain" or "diff")
        {
            _compareViewMode = mode;
            _lastDiffTicks = 0;
            UpdateCompareViewUi();
            MarkDirtyAll();
            ViewportHost.LogDiag($"compare-view={mode}");
        }
    }

    private void OnCompareCurtainSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingCurtainSlider || CompareCurtainSlider == null || StageGrid == null) return;
        SetCurtainFraction(e.NewValue);
    }

    private void UpdateCompareDiff()
    {
        if (!CompareDiffActive || CompareDiffPanel == null || CompareDiffImage == null) return;
        if (!_viewportA.HasScene || !_viewportB.HasScene) return;
        double pw = CompareDiffPanel.ActualWidth > 8 ? CompareDiffPanel.ActualWidth : 640;
        double ph = CompareDiffPanel.ActualHeight > 8 ? CompareDiffPanel.ActualHeight : 360;
        double scale = Math.Min(1.0, 480.0 / Math.Max(1, Math.Max(pw, ph)));
        int w = Math.Max(64, (int)Math.Round(pw * scale));
        int h = Math.Max(36, (int)Math.Round(ph * scale));
        if (_compareDiffBitmap == null || _diffW != w || _diffH != h)
        {
            _diffW = w; _diffH = h;
            _diffPixelsA = new byte[w * h * 4];
            _diffPixelsB = new byte[w * h * 4];
            _diffOut = new byte[w * h * 4];
            _compareDiffBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            CompareDiffImage.Source = _compareDiffBitmap;
        }
        if (_syncCamera && _viewportA.HasScene && _viewportB.HasScene && !_syncingCamera)
        {
            _syncingCamera = true;
            try { _viewportB.SyncCameraFrom(_viewportA); } finally { _syncingCamera = false; }
        }
        bool okA = _viewportA.RenderToMemory(w, h, _diffPixelsA!, w * 4);
        bool okB = _viewportB.RenderToMemory(w, h, _diffPixelsB!, w * 4);
        if (!okA || !okB) return;
        var a = _diffPixelsA!; var b = _diffPixelsB!; var o = _diffOut!;
        int changed = 0;
        for (int i = 0; i < o.Length; i += 4)
        {
            int dr = Math.Abs(a[i] - b[i]);
            int dg = Math.Abs(a[i + 1] - b[i + 1]);
            int db = Math.Abs(a[i + 2] - b[i + 2]);
            int d = dr + dg + db;
            if (d > 30) changed++;
            byte r, g, bl;
            if (d < 18) { r = g = bl = 12; }
            else
            {
                double t = Math.Min(1.0, d / 240.0);
                r = (byte)Math.Clamp(60 + t * 195, 0, 255);
                g = (byte)Math.Clamp(t * t * 220, 0, 255);
                bl = (byte)Math.Clamp(40 + t * 40, 0, 255);
            }
            o[i] = bl; o[i + 1] = g; o[i + 2] = r; o[i + 3] = 255;
        }
        _diffPercent = changed * 100.0 / (w * h);
        _compareDiffBitmap!.Lock();
        try
        {
            var fb = _compareDiffBitmap.BackBuffer;
            int backStride = _compareDiffBitmap.BackBufferStride;
            for (int y = 0; y < h; y++)
                Marshal.Copy(o, y * w * 4, IntPtr.Add(fb, y * backStride), w * 4);
            _compareDiffBitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
        }
        finally { _compareDiffBitmap.Unlock(); }
        CompareDiffImage.InvalidateVisual();
        CompareDiffInfo.Text = Loc.F("compare.diff.info", _diffPercent);
    }

    private static bool ProfileShadows(AppSettings s) => s.QualityProfile switch { "fast" => false, "custom" => s.CustomShadows, _ => true };
    private static int ProfileTessellation(AppSettings s) => s.QualityProfile switch
    {
        "fast" => 1,
        "balanced" => 2,
        "custom" => Math.Clamp(s.CustomTessellation, 1, 6),
        _ => 4
    };
    private static string ProfileCompression(AppSettings s) => s.QualityProfile switch
    {
        "fast" or "balanced" => "bc7",
        "custom" => s.CustomTextureCompression is "bc7" or "bc7hq" ? s.CustomTextureCompression : "rgba",
        _ => "rgba"
    };

    private void UpdateHeader(int slot)
    {
        var scene = _scenes[slot];
        bool active = _compareMode && CurrentSlot == slot;
        var textBrush = (Brush)FindResource("TextBrush");
        var dimBrush = (Brush)FindResource("TextDimBrush");

        if (slot == 0)
        {
            HeaderFileA.Text = scene?.FileName ?? "";
            HeaderFormatA.Text = scene != null ? scene.FormatName : "";
            ToolTipService.SetToolTip(HeaderFileA, scene?.FilePath);
            ChangeAButton.Visibility = scene != null ? Visibility.Visible : Visibility.Collapsed;
            CloseAButton.Visibility = _compareMode && scene != null ? Visibility.Visible : Visibility.Collapsed;
            HeaderFileA.Foreground = active ? textBrush : (_compareMode ? dimBrush : textBrush);
            HeaderFileA.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            BadgeA.Opacity = active ? 1.0 : 0.45;
        }
        else
        {
            HeaderFileB.Text = scene?.FileName ?? "";
            HeaderFormatB.Text = scene != null ? scene.FormatName : "";
            ToolTipService.SetToolTip(HeaderFileB, scene?.FilePath);
            ChangeBButton.Visibility = scene != null ? Visibility.Visible : Visibility.Collapsed;
            HeaderFileB.Foreground = active ? textBrush : dimBrush;
            HeaderFileB.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            BadgeB.Opacity = active ? 1.0 : 0.45;
        }
    }

    // ------------------------------------------------------------------ Overlays

    private void UpdateSlotOverlay(int slot)
    {
        if (slot == 0)
        {
            if (_scenes[0] != null)
            {
                OverlayA.Visibility = Visibility.Collapsed;
                _viewportA.Visibility = Visibility.Visible;
                return;
            }
            OverlayA.Visibility = Visibility.Visible;
            _viewportA.Visibility = Visibility.Collapsed;

            if (_loading[0])
            {
                WelcomeA.Visibility = Visibility.Collapsed;
                SlotMessageA.Visibility = Visibility.Visible;
                ConfigureSlotMessageA(isLoading: true, isError: false, Loc.T("loading.title"), _loadingName[0] ?? "", null, null);
            }
            else if (_error[0] != null)
            {
                WelcomeA.Visibility = Visibility.Collapsed;
                SlotMessageA.Visibility = Visibility.Visible;
                ConfigureSlotMessageA(false, true, Loc.T("error.title"), _error[0]!, () => OpenModelForSlotAsync(0), Loc.T("error.openAnother"));
            }
            else if (_compareMode)
            {
                WelcomeA.Visibility = Visibility.Collapsed;
                SlotMessageA.Visibility = Visibility.Visible;
                ConfigureSlotMessageA(false, false, Loc.T("vp.empty.a.title"), Loc.T("vp.empty.a.sub"), () => OpenModelForSlotAsync(0), Loc.T("vp.empty.a.button"));
            }
            else
            {
                WelcomeA.Visibility = Visibility.Visible;
                SlotMessageA.Visibility = Visibility.Collapsed;
                _slotPrimaryA = null;
            }
            return;
        }

        // Slot B
        if (_scenes[1] != null)
        {
            OverlayB.Visibility = Visibility.Collapsed;
            _viewportB.Visibility = Visibility.Visible;
            return;
        }
        OverlayB.Visibility = Visibility.Visible;
        _viewportB.Visibility = Visibility.Collapsed;

        if (_loading[1])
        {
            ConfigureSlotMessageB(true, false, Loc.T("loading.title"), _loadingName[1] ?? "", null, null);
        }
        else if (_error[1] != null)
        {
            ConfigureSlotMessageB(false, true, Loc.T("error.title"), _error[1]!, () => OpenModelForSlotAsync(1), Loc.T("error.openAnother"));
        }
        else
        {
            ConfigureSlotMessageB(false, false, Loc.T("vp.empty.b.title"), Loc.T("vp.empty.b.sub"), () => OpenModelForSlotAsync(1), Loc.T("vp.empty.b.button"));
        }
    }

    private void ConfigureSlotMessageA(bool isLoading, bool isError, string title, string sub, Func<Task>? primary, string? primaryText)
    {
        LoadingBarA.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        ErrorIconA.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;
        SlotTitleA.Text = title;
        SlotSubA.Text = sub;
        SlotSubA.Visibility = string.IsNullOrWhiteSpace(sub) ? Visibility.Collapsed : Visibility.Visible;
        _slotPrimaryA = primary;
        SlotPrimaryA.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;
        SlotPrimaryTextA.Text = primaryText ?? "";
    }

    private void ConfigureSlotMessageB(bool isLoading, bool isError, string title, string sub, Func<Task>? primary, string? primaryText)
    {
        LoadingBarB.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        ErrorIconB.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;
        SlotTitleB.Text = title;
        SlotSubB.Text = sub;
        SlotSubB.Visibility = string.IsNullOrWhiteSpace(sub) ? Visibility.Collapsed : Visibility.Visible;
        _slotPrimaryB = primary;
        SlotPrimaryB.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;
        SlotPrimaryTextB.Text = primaryText ?? "";
    }

    private async void OnSlotPrimaryAClick(object sender, RoutedEventArgs e)
    {
        if (_slotPrimaryA != null) await _slotPrimaryA();
    }

    private async void OnSlotPrimaryBClick(object sender, RoutedEventArgs e)
    {
        if (_slotPrimaryB != null) await _slotPrimaryB();
    }

    // ------------------------------------------------------------------ Status / toast

    private void UpdateStatus()
    {
        var scene = CurrentScene ?? AnyScene;
        StatusSummary.Text = scene == null
            ? Loc.T("status.noScene")
            : Loc.F("status.summary", scene.FileName, scene.FormatName, (long)scene.TotalTriangles, scene.MaterialCount, scene.TextureCount);
        UpdateStatusHint();
    }

    private void UpdateStatusHint()
    {
        if (StatusHint == null) return;
        if (MeasureToggle.IsChecked == true && AnyScene != null)
        {
            var vp = CurrentViewport;
            StatusHint.Foreground = (Brush)FindResource("LimeBrush");
            if (vp.MeasurementDistance is float d)
                StatusHint.Text = Loc.F("tb.measure.done", FormatDistance(d));
            else if (vp.Renderer?.MeasureStart != null)
                StatusHint.Text = Loc.T("tb.measure.pending");
            else
                StatusHint.Text = Loc.T("tb.measure.ready");
        }
        else
        {
            StatusHint.Foreground = (Brush)FindResource("TextFaintBrush");
            StatusHint.Text = Loc.T("status.hints");
        }
    }

    private void ShowToast(string message)
    {
        if (ToastText == null) return;
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ------------------------------------------------------------------ File opening / loading

    private OpenFileDialog CreateOpenDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("dlg.open.title"),
            Filter = FileFormats.BuildDialogFilter(),
            CheckFileExists = true,
            Multiselect = false
        };
        if (!string.IsNullOrWhiteSpace(_settings.LastDirectory) && Directory.Exists(_settings.LastDirectory))
            dlg.InitialDirectory = _settings.LastDirectory;
        return dlg;
    }

    private int TargetSlotForOpen()
    {
        if (!_compareMode) return 0;
        if (_scenes[0] == null) return 0;
        if (_scenes[1] == null) return 1;
        return CurrentSlot;
    }

    private async Task OpenForCurrentContextAsync()
    {
        await OpenModelForSlotAsync(TargetSlotForOpen());
    }

    private async Task<bool> OpenModelForSlotAsync(int slot)
    {
        if (!_compareMode) slot = 0;
        var dlg = CreateOpenDialog();
        if (dlg.ShowDialog(this) != true) return false;
        return await LoadModelIntoSlotAsync(slot, dlg.FileName);
    }

    private async Task<bool> LoadModelIntoSlotAsync(int slot, string path)
    {
        if (!_compareMode) slot = 0;
        if (!File.Exists(path))
        {
            ShowToast(Loc.T("toast.missing"));
            return false;
        }

        bool hadScene = _scenes[slot] != null;
        _error[slot] = null;
        _loading[slot] = true;
        _loadingName[slot] = Path.GetFileName(path);
        if (!hadScene) UpdateSlotOverlay(slot);

        try
        {
            if (!FileFormats.IsSupported(path))
                throw new ModelLoadException(Loc.F("error.unsupported", Path.GetExtension(path)));

            var scene = await Task.Run(() => ModelLoader.Load(path));
            foreach (var warning in scene.Warnings)
                ErrorLog.Write($"Warning loading model '{Path.GetFileName(path)}'", warning);
            _loading[slot] = false;
            AssignScene(slot, scene, path);
            if (scene.Warnings.Count > 0)
                ShowToast(Loc.F("toast.warnings", scene.Warnings.Count));
            return true;
        }
        catch (Exception ex)
        {
            ErrorLog.Write($"Could not load model '{path}'", ex);
            _loading[slot] = false;
            string message = ex.Message;
            if (!hadScene)
            {
                _error[slot] = message;
            }
            else
            {
                ShowToast(Loc.F("toast.failed", message));
            }
            return false;
        }
        finally
        {
            _loading[slot] = false;
            UpdateSlotOverlay(slot);
            UpdateStatus();
            if (!hadScene) RefreshInspector();
        }
    }

    private void AssignScene(int slot, ModelScene scene, string path)
    {
        CloseMeshTexturesWindow();
        if (_scenes[slot] != null && !ReferenceEquals(_scenes[slot], scene))
        {
            ModelPresetStore.Save(_scenes[slot]);
            OnionProfileStore.Save(_scenes[slot], SnapshotOnionSettings());
            MatCapProfileStore.Save(_scenes[slot], MatCapProfile.Capture(_sceneSettings));
        }
        _scenes[slot] = scene;
        _scenePaths[slot] = path;
        _error[slot] = null;
        bool presetLoaded = ModelPresetStore.Load(scene);
        // Per-object shader overrides saved in the preset must follow the current global shading mode.
        scene.SetGlobalShadingMode(_sceneSettings.ShadingMode);
        var onionProfile = OnionProfileStore.Load(scene);
        if (onionProfile != null)
        {
            ApplyOnionProfileToSettings(onionProfile);
            // The saved profile keeps the look (colours, spacing) but onion skin starts off in every session.
            _settings.OnionSkinEnabled = false;
            ApplyOnionSettings();
            if (OnionSkinCheck != null) OnionSkinCheck.IsChecked = _settings.OnionSkinEnabled;
        }
        var matCapProfile = MatCapProfileStore.Load(scene);
        if (matCapProfile != null) matCapProfile.ApplyTo(_sceneSettings);
        StartModelWatcher(slot, path);

        var vp = slot == 0 ? _viewportA : _viewportB;
        vp.SetScene(scene);
        if (presetLoaded)
        {
            vp.RefreshCustomMaps();
            vp.RefreshMapScales();
            vp.RefreshObjectShaders();
        }
        ViewportHost.LogDiag($"assigned slot={slot} file={scene.FileName} preset={(presetLoaded ? "loaded" : "none")}");
        vp.Loop = _loop;
        vp.PlaybackSpeed = _playbackSpeeds[slot];

        int first = scene.Animations.FindIndex(a => a.Playable);
        _selectedAnim[slot] = first;
        vp.SelectAnimation(first);

        if (!_compareMode) _activeSlot = 0;
        _suppressWatcher[slot] = false;

        _settings.AddRecent(path);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) _settings.LastDirectory = dir;
        _settings.Save();

        UpdateRecentButtonText();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(slot);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
        _modelHistory.Reset(scene);
        UpdateCompareUi();
        UpdateUiTimerState();
    }

    private async void HandleDroppedFiles(string[] files, int slot, bool alt = false)
    {
        var usable = files.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (usable.Count == 0) return;
        ViewportHost.LogDiag($"drop count={usable.Count} alt={alt} slot={slot} name={Path.GetFileName(usable[0])} dir={Directory.Exists(usable[0])}");
        // Native drops arrive inside the viewport's window procedure; let the WPF dispatcher finish
        // its current tree walk before touching UI collections.
        await Dispatcher.Yield(DispatcherPriority.Background);

        // Dropping an HDR/EXR file sets the environment of the scene.
        if (EnvironmentLoader.IsEnvironmentFile(usable[0]))
        {
            await LoadEnvironmentAsync(usable[0]);
            return;
        }

        // A dropped folder opens the folder browser panel instead of loading a model.
        if (Directory.Exists(usable[0]))
        {
            OpenFolderPanel(usable[0]);
            return;
        }

        // Alt + drop: always compare. First model goes into A when it is empty; otherwise into B.
        if (alt)
        {
            SetCompareMode(true);
            int altSlot = _scenes[0] == null ? 0 : 1;
            await LoadModelIntoSlotAsync(altSlot, usable[0]);
            if (usable.Count > 1 && _scenes[1 - altSlot] == null)
                await LoadModelIntoSlotAsync(1 - altSlot, usable[1]);
            return;
        }

        if (!_compareMode)
        {
            await LoadModelIntoSlotAsync(0, usable[0]);
            return;
        }

        await LoadModelIntoSlotAsync(slot, usable[0]);
        if (usable.Count > 1 && _scenes[1 - slot] == null)
            await LoadModelIntoSlotAsync(1 - slot, usable[1]);
    }

    /// <summary>Turns compare mode on or off without opening dialogs (used by Alt+drop and folder actions).</summary>
    private void EnsureViewportBHost()
    {
        if (!HostB.Children.Contains(_viewportB)) HostB.Children.Add(_viewportB);
    }

    private void SetCompareMode(bool enabled)
    {
        if (_compareMode == enabled) return;
        _compareMode = enabled;
        ViewportHost.LogDiag($"compare={(enabled ? "on" : "off")}");
        if (enabled) { _activeSlot = 0; EnsureViewportBHost(); }
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
        UpdateUiTimerState();
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        e.Handled = true;
        bool alt = ViewportHost.IsAltDown || (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        HandleDroppedFiles(files, SlotForWindowDrop(e.GetPosition(this)), alt);
    }

    /// <summary>Slot that owns the drop position: A or B panel in compare mode, otherwise the usual open target.</summary>
    private int SlotForWindowDrop(Point windowPoint)
    {
        if (!_compareMode) return 0;
        if (IsInsidePanel(PanelB, windowPoint)) return 1;
        if (IsInsidePanel(PanelA, windowPoint)) return 0;
        return TargetSlotForOpen();
    }

    private bool IsInsidePanel(FrameworkElement panel, Point windowPoint)
    {
        if (panel == null || !panel.IsVisible || panel.ActualWidth <= 0 || panel.ActualHeight <= 0) return false;
        Point origin = panel.TranslatePoint(new Point(0, 0), this);
        return new Rect(origin, new Size(panel.ActualWidth, panel.ActualHeight)).Contains(windowPoint);
    }

    private async void OnOpenClick(object sender, RoutedEventArgs e) => await OpenForCurrentContextAsync();
    private async void OnChangeAClick(object sender, RoutedEventArgs e) => await OpenModelForSlotAsync(0);
    private async void OnChangeBClick(object sender, RoutedEventArgs e) => await OpenModelForSlotAsync(1);

    // ------------------------------------------------------------------ Folder browser

    private sealed class FolderEntry
    {
        public string Path = "";
        public bool IsDirectory;
    }

    private void OpenFolderPanel(string folderPath)
    {
        try
        {
            string full = Path.GetFullPath(folderPath);
            if (!Directory.Exists(full))
            {
                ShowToast(Loc.T("toast.missing"));
                return;
            }
            _folderRoot = full;
            _folderExpandedPaths.Clear();
            FolderPanel.Visibility = Visibility.Visible;
            UpdateFolderHeader();
            RebuildFolderTree();
            ViewportHost.LogDiag($"folder-open root={full} items={FolderTree.Items.Count} visible={FolderPanel.Visibility}");
        }
        catch (Exception ex)
        {
            ViewportHost.LogDiag($"folder-open-error {ex}");
            ShowToast(Loc.F("toast.failed", ex.Message));
        }
    }

    private void UpdateFolderHeader()
    {
        if (FolderHeaderText == null || FolderCloseButton == null) return;
        FolderHeaderText.Text = Loc.T("folder.title");
        FolderHeaderText.ToolTip = _folderRoot;
        FolderRefreshText.Text = Loc.T("folder.refresh");
        FolderEmptyText.Text = Loc.T("folder.empty");
        if (_folderRoot == null)
        {
            FolderHeaderText.Text = Loc.T("folder.title");
            return;
        }
        string name = Path.GetFileName(_folderRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name)) name = _folderRoot;
        FolderHeaderText.Text = name;
        FolderHeaderText.ToolTip = _folderRoot;
    }

    private void OnFolderCloseClick(object sender, RoutedEventArgs e) => CloseFolderPanel();

    private void CloseFolderPanel()
    {
        CancelFolderDrag();
        _folderRoot = null;
        _folderExpandedPaths.Clear();
        FolderTree.Items.Clear();
        FolderPanel.Visibility = Visibility.Collapsed;
    }

    private void OnFolderRefreshClick(object sender, RoutedEventArgs e) => RebuildFolderTree();

    private void RebuildFolderTree()
    {
        FolderTree.Items.Clear();
        if (_folderRoot == null || !Directory.Exists(_folderRoot))
        {
            FolderTree.Visibility = Visibility.Collapsed;
            FolderEmptyText.Visibility = Visibility.Visible;
            return;
        }
        var children = LoadFolderChildren(_folderRoot, out bool truncated);
        if (children.Count == 0)
        {
            FolderTree.Visibility = Visibility.Collapsed;
            FolderEmptyText.Visibility = Visibility.Visible;
            return;
        }
        FolderEmptyText.Visibility = Visibility.Collapsed;
        FolderTree.Visibility = Visibility.Visible;
        foreach (var entry in children)
            FolderTree.Items.Add(CreateFolderItem(entry));
        if (truncated) FolderTree.Items.Add(CreateFolderInfoItem(Loc.T("folder.more")));
    }

    private List<FolderEntry> LoadFolderChildren(string dir, out bool truncated)
    {
        const int limit = 250;
        var result = new List<FolderEntry>();
        truncated = false;
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists) return result;

            var dirs = new List<DirectoryInfo>();
            foreach (var sub in info.EnumerateDirectories())
            {
                try
                {
                    var attributes = sub.Attributes;
                    if (attributes.HasFlag(FileAttributes.Hidden) || attributes.HasFlag(FileAttributes.System) || attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    dirs.Add(sub);
                }
                catch { /* inaccessible entry */ }
            }
            dirs.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            foreach (var sub in dirs)
            {
                if (result.Count >= limit) { truncated = true; break; }
                result.Add(new FolderEntry { Path = sub.FullName, IsDirectory = true });
            }

            if (result.Count < limit)
            {
                var files = new List<FileInfo>();
                foreach (var file in info.EnumerateFiles())
                {
                    if (FileFormats.IsSupported(file.FullName)) files.Add(file);
                }
                files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                foreach (var file in files)
                {
                    if (result.Count >= limit) { truncated = true; break; }
                    result.Add(new FolderEntry { Path = file.FullName, IsDirectory = false });
                }
            }
        }
        catch { /* unreadable folder */ }
        return result;
    }

    private TreeViewItem CreateFolderInfoItem(string text)
    {
        return new TreeViewItem
        {
            Header = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                FontStyle = FontStyles.Italic
            },
            Focusable = false,
            IsHitTestVisible = false
        };
    }

    private TreeViewItem CreateFolderItem(FolderEntry entry)
    {
        bool expanded = entry.IsDirectory && _folderExpandedPaths.Contains(entry.Path);
        var item = new TreeViewItem { Tag = entry, IsExpanded = expanded };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = entry.IsDirectory ? "\uE8B7" : "\uE7C3",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            Foreground = (Brush)FindResource(entry.IsDirectory ? "AccentHoverBrush" : "TextFaintBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        header.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(entry.Path),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 164,
            VerticalAlignment = VerticalAlignment.Center
        });
        item.Header = header;
        System.Windows.Automation.AutomationProperties.SetName(item, Path.GetFileName(entry.Path));
        item.ContextMenu = CreateFolderContextMenu(entry);

        if (entry.IsDirectory)
        {
            // Placeholder child so the expander arrow shows up; children load on demand.
            item.Items.Add(new TreeViewItem { Header = Loc.T("folder.loading"), Tag = null });
            item.Expanded += OnFolderItemExpanded;
            item.Collapsed += (_, _) => _folderExpandedPaths.Remove(entry.Path);
        }
        else
        {
            item.PreviewMouseLeftButtonDown += OnFolderFileMouseLeftButtonDown;
            item.PreviewMouseMove += OnFolderFileMouseMove;
            item.PreviewMouseLeftButtonUp += OnFolderFileMouseLeftButtonUp;
            item.LostMouseCapture += OnFolderDragLostCapture;
        }
        return item;
    }

    private void OnFolderItemExpanded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || item.Tag is not FolderEntry entry || !entry.IsDirectory) return;
        e.Handled = true;
        _folderExpandedPaths.Add(entry.Path);
        // Populate outside the Expanded event: WPF can raise it during a tree walk, and adding or
        // removing items at that moment throws InvalidOperationException.
        if (item.Items.Count == 1 && item.Items[0] is TreeViewItem { Tag: null })
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (item.IsExpanded && item.Items.Count == 1 && item.Items[0] is TreeViewItem { Tag: null })
                    PopulateFolderItem(item, entry.Path, 0);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void PopulateFolderItem(TreeViewItem item, string dir, int depth)
    {
        item.Items.Clear();
        if (depth > 12) return;
        var children = LoadFolderChildren(dir, out bool truncated);
        if (children.Count == 0)
        {
            item.Items.Add(CreateFolderInfoItem(Loc.T("folder.empty")));
            return;
        }
        foreach (var entry in children)
            item.Items.Add(CreateFolderItem(entry));
        if (truncated) item.Items.Add(CreateFolderInfoItem(Loc.T("folder.more")));
    }

    private ContextMenu CreateFolderContextMenu(FolderEntry entry)
    {
        var menu = new ContextMenu();
        if (!entry.IsDirectory)
        {
            menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.open"), () => LoadFolderFile(entry.Path, TargetSlotForOpen())));
            menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.loadA"), () => LoadFolderFile(entry.Path, 0)));
            menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.loadB"), () =>
            {
                SetCompareMode(true);
                LoadFolderFile(entry.Path, 1);
            }));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.reveal"), () => RevealInExplorer(entry.Path)));
        menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.copyPath"), () =>
        {
            try { Clipboard.SetText(entry.Path); } catch { /* clipboard busy */ }
        }));
        if (entry.IsDirectory)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateFolderMenuItem(Loc.T("folder.refresh"), RebuildFolderTree));
        }
        return menu;
    }

    private static MenuItem CreateFolderMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void LoadFolderFile(string path, int slot)
    {
        if (!File.Exists(path))
        {
            ShowToast(Loc.T("toast.missing"));
            return;
        }
        ViewportHost.LogDiag($"folder-load slot={slot} file={Path.GetFileName(path)}");
        _ = LoadModelIntoSlotAsync(slot, path);
    }

    private static void RevealInExplorer(string path)
    {
        try
        {
            string args = Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch { /* explorer unavailable */ }
    }

    // Drag a file name from the folder tree to a viewport (Alt forces compare mode).
    private void OnFolderFileMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem item || item.Tag is not FolderEntry entry || entry.IsDirectory) return;
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            CancelFolderDrag();
            LoadFolderFile(entry.Path, TargetSlotForOpen());
            return;
        }
        _folderDragStart = e.GetPosition(this);
        _folderDragPath = entry.Path;
        _folderDragItem = item;
        _folderDragging = false;
    }

    private void OnFolderFileMouseMove(object sender, MouseEventArgs e)
    {
        if (_folderDragPath == null || _folderDragItem == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { CancelFolderDrag(); return; }
        Point p = e.GetPosition(this);
        if (!_folderDragging)
        {
            if (Math.Abs(p.X - _folderDragStart.X) < 6 && Math.Abs(p.Y - _folderDragStart.Y) < 6) return;
            _folderDragging = true;
            try { Mouse.Capture(_folderDragItem, CaptureMode.Element); } catch { /* capture is best effort */ }
            DragGhostText.Text = Path.GetFileName(_folderDragPath);
            DragGhostPopup.IsOpen = true;
        }
        DragGhostPopup.HorizontalOffset = p.X + 14;
        DragGhostPopup.VerticalOffset = p.Y + 12;
        e.Handled = true;
    }

    private void OnFolderFileMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_folderDragging || _folderDragPath == null) { CancelFolderDrag(); return; }
        string path = _folderDragPath;
        Point p = e.GetPosition(this);
        CancelFolderDrag();
        e.Handled = true;
        bool alt = ViewportHost.IsAltDown || (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (_compareMode && IsInsidePanel(PanelB, p))
        {
            ViewportHost.LogDiag($"folder-drag slot=1 file={Path.GetFileName(path)}");
            HandleDroppedFiles(new[] { path }, 1, alt);
        }
        else if (IsInsidePanel(PanelA, p))
        {
            ViewportHost.LogDiag($"folder-drag slot=0 file={Path.GetFileName(path)}");
            HandleDroppedFiles(new[] { path }, 0, alt);
        }
    }

    private void OnFolderDragLostCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(sender, _folderDragItem)) CancelFolderDrag();
    }

    private void CancelFolderDrag()
    {
        bool wasDragging = _folderDragging;
        _folderDragging = false;
        _folderDragPath = null;
        _folderDragItem = null;
        if (DragGhostPopup != null) DragGhostPopup.IsOpen = false;
        if (wasDragging)
        {
            try { Mouse.Capture(null); } catch { /* ignore */ }
        }
    }

    // ------------------------------------------------------------------ Compare mode

    private void OnYoinkClick(object sender, RoutedEventArgs e)
    {
        var window = new YoinkWindow(_settings, _renderBackend) { Owner = this };
        window.ShowDialog();
    }

    private async void OnCompareClick(object sender, RoutedEventArgs e) => await ToggleCompareAsync();

    private async Task ToggleCompareAsync()
    {
        if (_compareMode)
        {
            ExitCompareMode();
            return;
        }

        _compareMode = true;
        _activeSlot = 0;
        EnsureViewportBHost();
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();

        bool hadA = _scenes[0] != null;
        if (!hadA)
        {
            bool loadedA = await OpenModelForSlotAsync(0);
            if (!loadedA)
            {
                ExitCompareMode();
                return;
            }
        }

        if (_scenes[1] == null)
        {
            await OpenModelForSlotAsync(1);
            await Task.CompletedTask;
        }

        if (_scenes[0] != null) SetActiveSlot(0);
        else if (_scenes[1] != null) SetActiveSlot(1);
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
    }

    private void ExitCompareMode()
    {
        _compareMode = false;
        StopModelWatcher(1);
        _scenes[1] = null;
        _scenePaths[1] = null;
        _error[1] = null;
        _loading[1] = false;
        _selectedAnim[1] = -1;
        _viewportB.SetScene(null);
        _activeSlot = 0;
        _uiTimer.Stop();

        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
        UpdateUiTimerState();
    }

    private void OnCloseAClick(object sender, RoutedEventArgs e)
    {
        if (!_compareMode) return;
        StopModelWatcher(0);
        _scenes[0] = null;
        _scenePaths[0] = null;
        _error[0] = null;
        _loading[0] = false;
        _selectedAnim[0] = -1;
        _viewportA.SetScene(null);
        _activeSlot = _scenes[1] != null ? 1 : 0;
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
        UpdateUiTimerState();
    }

    private void SetActiveSlot(int slot)
    {
        if (!_compareMode) slot = 0;
        if (_activeSlot == slot) return;
        _activeSlot = slot;
        UpdateHeader(0);
        UpdateHeader(1);
        RefreshInspector();
        UpdateStatus();
        UpdateUiTimerState();
    }

    private async Task EnterCompareWithFilesAsync(string first, string second)
    {
        _compareMode = true;
        _activeSlot = 0;
        EnsureViewportBHost();
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateTitle();
        await Task.WhenAll(LoadModelIntoSlotAsync(0, first), LoadModelIntoSlotAsync(1, second));
        _activeSlot = _scenes[0] != null ? 0 : 1;
        UpdateCompareUi();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateSlotOverlay(0);
        UpdateSlotOverlay(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
        UpdateUiTimerState();
    }

    // ------------------------------------------------------------------ Toolbar / camera

    private bool _toolbarLayoutReady;
    private bool _toolbarStacked;

    // Natural width of a wrap panel: the sum of its visible children, independent of the current wrap.
    private static double ToolbarPanelWidth(Panel panel)
    {
        double width = 0;
        foreach (UIElement child in panel.Children)
        {
            if (child is not FrameworkElement fe || fe.Visibility != Visibility.Visible) continue;
            width += fe.DesiredSize.Width + fe.Margin.Left + fe.Margin.Right;
        }
        return width;
    }

    // Keeps the toolbar buttons from overlapping in narrow windows: the right-hand group moves
    // to a second row when both groups do not fit side by side. Each group also wraps if needed.
    private void UpdateToolbarLayout()
    {
        if (ToolbarLeft == null || ToolbarRight == null || ToolbarInner == null || Toolbar == null) return;
        double available = Toolbar.ActualWidth - ToolbarInner.Margin.Left - ToolbarInner.Margin.Right;
        if (available <= 0) return;
        double needed = ToolbarPanelWidth(ToolbarLeft) + ToolbarPanelWidth(ToolbarRight) + 12;
        bool stack = available < needed;
        if (_toolbarLayoutReady && stack == _toolbarStacked) return;
        _toolbarLayoutReady = true;
        _toolbarStacked = stack;
        Grid.SetRow(ToolbarRight, stack ? 1 : 0);
        Grid.SetColumn(ToolbarRight, stack ? 0 : 1);
        Grid.SetColumnSpan(ToolbarRight, stack ? 2 : 1);
        ToolbarRight.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ToolbarRight.Margin = stack ? new Thickness(0, 6, 0, 0) : new Thickness(0);
    }

    private void FitAllVisible()
    {
        if (_compareMode && _syncCamera && _viewportA.HasScene && _viewportB.HasScene)
        {
            // With Sync Camera on, both views share one camera: fit once and mirror it.
            var src = CurrentViewport.HasScene ? CurrentViewport : _viewportA;
            _syncingCamera = true;
            try { src.FitView(); SyncOtherViewportCamera(src); }
            finally { _syncingCamera = false; }
            return;
        }
        if (_viewportA.HasScene) _viewportA.FitView();
        if (_compareMode && _viewportB.HasScene) _viewportB.FitView();
    }

    private void ResetAllVisible()
    {
        if (_compareMode && _syncCamera && _viewportA.HasScene && _viewportB.HasScene)
        {
            var src = CurrentViewport.HasScene ? CurrentViewport : _viewportA;
            _syncingCamera = true;
            try { src.ResetView(); SyncOtherViewportCamera(src); }
            finally { _syncingCamera = false; }
            return;
        }
        if (_viewportA.HasScene) _viewportA.ResetView();
        if (_compareMode && _viewportB.HasScene) _viewportB.ResetView();
    }

    private void SyncOtherViewportCamera(ViewportHost source)
    {
        var other = ReferenceEquals(source, _viewportA) ? _viewportB : _viewportA;
        if (other.HasScene) other.SyncCameraFrom(source);
    }

    private void OnSyncCameraToggleClick(object sender, RoutedEventArgs e)
    {
        _syncCamera = SyncCameraToggle.IsChecked == true;
        _settings.SyncCamera = _syncCamera;
        if (_syncCamera && _compareMode && _viewportA.HasScene && _viewportB.HasScene)
        {
            var src = CurrentViewport.HasScene ? CurrentViewport : _viewportA;
            _syncingCamera = true;
            try { SyncOtherViewportCamera(src); }
            finally { _syncingCamera = false; }
        }
        UpdateSyncCameraUi();
        ViewportHost.LogDiag($"sync-camera={(_syncCamera ? "on" : "off")}");
    }

    private void UpdateSyncCameraUi()
    {
        if (SyncCameraToggle == null) return;
        SyncCameraToggle.IsChecked = _syncCamera;
    }

    private void OnSyncAnimToggleClick(object sender, RoutedEventArgs e)
    {
        _syncAnim = SyncAnimToggle.IsChecked == true;
        _settings.SyncAnim = _syncAnim;
        if (_syncAnim && _compareMode && _viewportA.HasScene && _viewportB.HasScene)
        {
            var vp = CurrentViewport;
            var other = ReferenceEquals(vp, _viewportA) ? _viewportB : _viewportA;
            int otherSlot = ReferenceEquals(vp, _viewportA) ? 1 : 0;
            int otherIdx = _selectedAnim[otherSlot];
            var otherScene = _scenes[otherSlot];
            if (otherScene != null && otherIdx >= 0 && otherIdx < otherScene.Animations.Count && otherScene.Animations[otherIdx].Playable)
            {
                other.PauseAnimation();
                other.SetAnimationTime(vp.AnimationTime);
                other.PlaybackSpeed = _playbackSpeeds[otherSlot];
            }
        }
        UpdateSyncAnimUi();
        UpdatePlaybackUi();
        UpdateUiTimerState();
        ViewportHost.LogDiag($"sync-anim={(_syncAnim ? "on" : "off")}");
    }

    private void UpdateSyncAnimUi()
    {
        if (SyncAnimToggle == null) return;
        SyncAnimToggle.IsChecked = _syncAnim;
    }

    private void SyncOtherPlaybackTime(double time)
    {
        if (!_compareMode || !_syncAnim) return;
        var vp = CurrentViewport;
        var other = ReferenceEquals(vp, _viewportA) ? _viewportB : _viewportA;
        int otherSlot = ReferenceEquals(vp, _viewportA) ? 1 : 0;
        var otherScene = _scenes[otherSlot];
        int otherIdx = _selectedAnim[otherSlot];
        if (!other.HasScene || otherScene == null || otherIdx < 0 || otherIdx >= otherScene.Animations.Count || !otherScene.Animations[otherIdx].Playable) return;
        other.SetAnimationTime(time);
    }

    private void UpdateMeasureUnitUi() => UpdateStatusHint();

    private string FormatDistance(float units)
    {
        if (_measureUnit == "ft")
        {
            double feet = units * 3.28084;
            return feet.ToString("0.##", Loc.Culture) + " " + Loc.T("tb.measure.unit.ft");
        }
        double cm = units * 100.0;
        return cm.ToString("0.##", Loc.Culture) + " " + Loc.T("tb.measure.unit.cm");
    }

    private void CycleMeasureUnit()
    {
        _measureUnit = _measureUnit == "cm" ? "ft" : "cm";
        _settings.MeasureUnit = _measureUnit;
        _settings.Save();
        UpdateMeasureUnitUi();
        ViewportHost.LogDiag($"measure-unit={_measureUnit}");
    }

    private void OnFitClick(object sender, RoutedEventArgs e) => FitAllVisible();
    private void OnResetClick(object sender, RoutedEventArgs e) => ResetAllVisible();

    private void OnGridToggleClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.ShowGrid = GridToggle.IsChecked == true;
        _settings.ShowGrid = _sceneSettings.ShowGrid;
        MarkDirtyAll();
    }

    private void OnLightsToggleClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.ShowLights = LightsToggle.IsChecked == true;
        _settings.ShowLights = _sceneSettings.ShowLights;
        MarkDirtyAll();
        ViewportHost.LogDiag($"lights-gizmo={(_sceneSettings.ShowLights ? "on" : "off")}");
    }

    private void OnWireToggleClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.Wireframe = WireToggle.IsChecked == true;
        MarkDirtyAll();
    }

    private void OnShadowToggleClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.Shadows = ShadowToggle.IsChecked == true;
        _settings.Shadows = _sceneSettings.Shadows;
        MarkDirtyAll();
    }

    private void OnFaceOrientationToggleClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.FaceOrientation = FaceOrientationToggle.IsChecked == true;
        MarkDirtyAll();
        ViewportHost.LogDiag($"face-orientation={(_sceneSettings.FaceOrientation ? "on" : "off")}");
    }

    private void OnOrthoToggleClick(object sender, RoutedEventArgs e)
    {
        bool ortho = OrthoToggle.IsChecked == true;
        if (ortho && (FlyToggle.IsChecked == true || CurrentViewport.IsFlyMode))
        {
            FlyToggle.IsChecked = false;
            _viewportA.SetFlyMode(false);
            _viewportB.SetFlyMode(false);
        }
        _viewportA.SetOrthographic(ortho);
        _viewportB.SetOrthographic(ortho);
    }

    private void OnFlyToggleClick(object sender, RoutedEventArgs e)
    {
        bool fly = FlyToggle.IsChecked == true;
        if (fly && OrthoToggle.IsChecked == true)
        {
            OrthoToggle.IsChecked = false;
            OnOrthoToggleClick(OrthoToggle, new RoutedEventArgs());
        }
        _viewportA.SetFlyMode(fly);
        _viewportB.SetFlyMode(fly);
        ViewportHost.LogDiag($"fly-mode={(fly ? "on" : "off")}");
    }

    private static bool IsFlyInputKey(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E
        or Key.Up or Key.Down or Key.Left or Key.Right;

    private void OnViewsAClick(object sender, RoutedEventArgs e) => ShowViewsMenu(ViewsAButton, 0);
    private void OnViewsBClick(object sender, RoutedEventArgs e) => ShowViewsMenu(ViewsBButton, 1);

    private void ShowViewsMenu(Button anchor, int slot)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (string id in new[] { "front", "back", "left", "right", "top", "bottom" })
        {
            string preset = id;
            var item = new MenuItem { Header = Loc.T("view." + preset) };
            item.Click += (_, _) => ApplyViewPreset(slot, preset);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ApplyViewPreset(int slot, string preset)
    {
        OrthoToggle.IsChecked = true;
        _viewportA.SetOrthographic(true);
        _viewportB.SetOrthographic(true);
        var vp = slot == 0 ? _viewportA : _viewportB;
        vp.SetViewPreset(preset);
        if (_compareMode && _syncCamera) SyncOtherViewportCamera(vp);
        ViewportHost.LogDiag($"view-preset={(slot == 0 ? "A" : "B")}:{preset} ortho={vp.IsOrthographic} yaw={vp.CameraYawDeg:0.0} pitch={vp.CameraPitchDeg:0.0}");
    }

    private void OnMeasureToggleClick(object sender, RoutedEventArgs e)
    {
        bool on = MeasureToggle.IsChecked == true;
        MeasureClearButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _viewportA.SetMeasureMode(on);
        _viewportB.SetMeasureMode(on);
        UpdateStatusHint();
    }

    private void OnMeasureClearClick(object sender, RoutedEventArgs e)
    {
        _viewportA.ClearMeasurement();
        _viewportB.ClearMeasurement();
        UpdateStatusHint();
    }

    private void MarkDirtyAll()
    {
        _viewportA.MarkDirty();
        _viewportB.MarkDirty();
    }

    // ------------------------------------------------------------------ Presentation mode

    private void OnPresentClick(object sender, RoutedEventArgs e)
    {
        if (CurrentScene == null && AnyScene == null)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        EnterPresentation();
    }

    private void EnterPresentation()
    {
        if (_presentation) return;
        if (CurrentScene == null && AnyScene == null) return;
        _presentation = true;
        _prePresentationState = WindowState;
        if (WindowState == WindowState.Maximized)
        {
            Rect restore = RestoreBounds;
            _preLeft = restore.Left; _preTop = restore.Top; _preWidth = restore.Width; _preHeight = restore.Height;
        }
        else
        {
            _preLeft = Left; _preTop = Top; _preWidth = Width; _preHeight = Height;
        }
        _preTopmost = Topmost;
        _toastTimer.Stop();
        Toast.Visibility = Visibility.Collapsed;

        Sidebar.Visibility = Visibility.Collapsed;
        SidebarCol.Width = new GridLength(0);
        Inspector.Visibility = Visibility.Collapsed;
        InspectorCol.Width = new GridLength(0);
        TitleBar.Visibility = Visibility.Collapsed;
        TitleRow.Height = new GridLength(0);
        Toolbar.Visibility = Visibility.Collapsed;
        ToolbarRow.Height = new GridLength(0);
        StatusBar.Visibility = Visibility.Collapsed;
        StatusRow.Height = new GridLength(0);
        HeaderA.Visibility = Visibility.Collapsed;
        HeaderRowA.Height = new GridLength(0);
        HeaderB.Visibility = Visibility.Collapsed;
        HeaderRowB.Height = new GridLength(0);
        PresentationBar.Visibility = Visibility.Visible;
        PresBarRow.Height = new GridLength(38);

        Chrome.CaptionHeight = 0;
        Chrome.ResizeBorderThickness = new Thickness(0);
        WindowState = WindowState.Normal;
        ResizeMode = ResizeMode.NoResize;

        // True full-screen on the monitor that currently hosts the window.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        IntPtr monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfoW(monitor, ref info))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = info.rcMonitor.Left / dpi.DpiScaleX;
            Top = info.rcMonitor.Top / dpi.DpiScaleY;
            Width = (info.rcMonitor.Right - info.rcMonitor.Left) / dpi.DpiScaleX;
            Height = (info.rcMonitor.Bottom - info.rcMonitor.Top) / dpi.DpiScaleY;
        }
        else
        {
            Left = 0; Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;
        }
        Topmost = true;

        UpdatePresentationBar();
    }

    private void ExitPresentation()
    {
        if (!_presentation) return;
        _presentation = false;

        Topmost = _preTopmost;
        ResizeMode = ResizeMode.CanResize;
        Chrome.CaptionHeight = 44;
        Chrome.ResizeBorderThickness = new Thickness(6);
        Sidebar.Visibility = Visibility.Visible;
        SidebarCol.Width = new GridLength(264);
        Inspector.Visibility = Visibility.Visible;
        InspectorCol.Width = new GridLength(324);
        TitleBar.Visibility = Visibility.Visible;
        TitleRow.Height = new GridLength(44);
        Toolbar.Visibility = Visibility.Visible;
        ToolbarRow.Height = GridLength.Auto;
        StatusBar.Visibility = Visibility.Visible;
        StatusRow.Height = new GridLength(30);
        HeaderA.Visibility = Visibility.Visible;
        HeaderRowA.Height = new GridLength(30);
        HeaderB.Visibility = Visibility.Visible;
        HeaderRowB.Height = new GridLength(30);
        PresentationBar.Visibility = Visibility.Collapsed;
        PresBarRow.Height = new GridLength(0);
        WindowState = WindowState.Normal;
        Left = _preLeft; Top = _preTop; Width = _preWidth; Height = _preHeight;
        if (_prePresentationState == WindowState.Maximized) WindowState = WindowState.Maximized;

        UpdateMaxGlyph();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateTitle();
        UpdateStatus();
        RefreshInspector();
    }

    private void UpdatePresentationBar()
    {
        if (_compareMode)
        {
            string a = _scenes[0] != null ? $"A · {_scenes[0]!.FileName}" : "A · —";
            string b = _scenes[1] != null ? $"B · {_scenes[1]!.FileName}" : "B · —";
            PresModelText.Text = $"{a}      {b}";
        }
        else
        {
            var scene = CurrentScene ?? AnyScene;
            PresModelText.Text = scene != null ? $"{scene.FileName}  ·  {scene.FormatName}" : "";
        }
    }

    private void OnExitPresentationClick(object sender, RoutedEventArgs e) => ExitPresentation();

    // ------------------------------------------------------------------ Screenshot

    private void OnExportCompareClick(object sender, RoutedEventArgs e)
    {
        if (!_compareMode || !_viewportA.HasScene || !_viewportB.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(CurrentScene?.FileName ?? "comparison");
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveab.title"),
                Filter = Loc.T("dlg.pngFilter"),
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_AB_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
            ExportCompareToFile(path);
            ShowToast(Loc.F("toast.exportab", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.exportab.fail", ex.Message));
        }
    }

    /// <summary>Renders both compare viewports and saves them side by side as one PNG.</summary>
    private void ExportCompareToFile(string path)
    {
        string tmpA = Path.Combine(Path.GetTempPath(), "chowme_ab_a.png");
        string tmpB = Path.Combine(Path.GetTempPath(), "chowme_ab_b.png");
        try
        {
            _viewportA.SaveScreenshot(tmpA);
            _viewportB.SaveScreenshot(tmpB);
            using var a = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(tmpA);
            using var b = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(tmpB);
            int gap = 6;
            int width = a.Width + b.Width + gap;
            int height = Math.Max(a.Height, b.Height);
            var pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 28; pixels[i + 1] = 22; pixels[i + 2] = 20; pixels[i + 3] = 255; // BGRA background
            }
            void Blit(SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32> src, int offsetX)
            {
                int offsetY = (height - src.Height) / 2;
                for (int y = 0; y < src.Height; y++)
                {
                    for (int x = 0; x < src.Width; x++)
                    {
                        var p = src[x, y];
                        int idx = ((y + offsetY) * width + x + offsetX) * 4;
                        pixels[idx] = p.B; pixels[idx + 1] = p.G; pixels[idx + 2] = p.R; pixels[idx + 3] = p.A;
                    }
                }
            }
            Blit(a, 0);
            Blit(b, a.Width + gap);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        finally
        {
            try { if (File.Exists(tmpA)) File.Delete(tmpA); } catch { /* best effort */ }
            try { if (File.Exists(tmpB)) File.Delete(tmpB); } catch { /* best effort */ }
        }
    }

    private void OnScreenshotClick(object sender, RoutedEventArgs e) => SaveScreenshotInteractive();

    private void SaveScreenshotInteractive()
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null || !CurrentViewport.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(scene.FileName);
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveShot.title"),
                Filter = Loc.T("dlg.pngFilter"),
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
            CurrentViewport.SaveScreenshot(path, TransparentToggle.IsChecked == true);
            ShowToast(Loc.F("toast.screenshot", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.screenshot.fail", ex.Message));
        }
    }

    private void OnTransparentScreenshotClick(object sender, RoutedEventArgs e)
    {
        _settings.TransparentScreenshot = TransparentToggle.IsChecked == true;
        _settings.Save();
    }

    private void OnTurntableClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null || !CurrentViewport.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(scene.FileName);
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveTurntable.title"),
                Filter = Loc.T("dlg.gifFilter"),
                DefaultExt = ".gif",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_turntable.gif",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) path += ".gif";
            CurrentViewport.SaveTurntableGif(path, 36, 12, 640, 640, TransparentToggle.IsChecked == true);
            ShowToast(Loc.F("toast.turntable", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.turntable.fail", ex.Message));
        }
    }

    private void OnSheetClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null || !CurrentViewport.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(scene.FileName);
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveSheet.title"),
                Filter = Loc.T("dlg.pngFilter"),
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_sheet.png",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
            CurrentViewport.SaveTurntableSheet(path, 36, 6, 256, true);
            ShowToast(Loc.F("toast.sheet", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.sheet.fail", ex.Message));
        }
    }

    private void OnVideoClick(object sender, RoutedEventArgs e)
    {
        if (VideoButton.ContextMenu == null) return;
        VideoButton.ContextMenu.PlacementTarget = VideoButton;
        VideoButton.ContextMenu.IsOpen = true;
    }

    private void OnTurntableVideoClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null || !CurrentViewport.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(scene.FileName);
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveVideo.title"),
                Filter = Loc.T("dlg.mp4Filter"),
                DefaultExt = ".mp4",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_turntable.mp4",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) path += ".mp4";
            CurrentViewport.SaveTurntableVideo(path);
            ShowToast(Loc.F("toast.video", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.video.fail", ex.Message));
        }
    }

    private void OnAnimVideoClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null || !CurrentViewport.HasScene)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        if (CurrentViewport.AnimationIndex < 0 || CurrentViewport.AnimationDuration <= 0.001)
        {
            ShowToast(Loc.T("status.video.noAnim"));
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.DefaultScreenshotDirectory);
            string baseName = Path.GetFileNameWithoutExtension(scene.FileName);
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("dlg.saveVideo.title"),
                Filter = Loc.T("dlg.mp4Filter"),
                DefaultExt = ".mp4",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{baseName}_anim.mp4",
                InitialDirectory = AppSettings.DefaultScreenshotDirectory
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (!path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) path += ".mp4";
            CurrentViewport.SaveAnimationVideo(path);
            ShowToast(Loc.F("toast.video", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.video.fail", ex.Message));
        }
    }

    // ------------------------------------------------------------------ Mouse wheel fallback

    /// <summary>
    /// When keyboard focus is on a WPF control (for example a sidebar slider), Windows sends the wheel there
    /// instead of to the native viewport under the cursor. Forward it to the viewport under the pointer.
    /// </summary>
    private void OnWindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        if (ZoomViewportUnderCursor(_viewportA, HostA, e)) { e.Handled = true; return; }
        if (_compareMode && ZoomViewportUnderCursor(_viewportB, HostB, e)) e.Handled = true;
    }

    private static bool ZoomViewportUnderCursor(ViewportHost vp, FrameworkElement host, MouseWheelEventArgs e)
    {
        if (vp.Visibility != Visibility.Visible || !vp.IsVisible) return false;
        if (host.ActualWidth < 1 || host.ActualHeight < 1) return false;
        Point p = e.GetPosition(host);
        if (p.X < 0 || p.Y < 0 || p.X >= host.ActualWidth || p.Y >= host.ActualHeight) return false;
        vp.ZoomByWheel(e.Delta);
        return true;
    }

    // ------------------------------------------------------------------ Keyboard shortcuts

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (e.Key == Key.Space && Keyboard.FocusedElement is ButtonBase or ListBoxItem or TreeViewItem) return;
        // Movement keys belong to the fly camera while it is active.
        if (IsFlyInputKey(e.Key) && Keyboard.Modifiers == ModifierKeys.None && (CurrentViewport.IsFlyMode || _viewportB.IsFlyMode)) return;
        if ((e.Key == Key.Left || e.Key == Key.Right) && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (HandleAnimationArrow(e.Key == Key.Right ? 1 : -1)) { e.Handled = true; return; }
        }
        if (HandleShortcut(e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    private bool HandleShortcut(Key key, ModifierKeys mods)
    {
        if (key == Key.Escape)
        {
            if (_presentation) { ExitPresentation(); return true; }
            if (MeasureToggle.IsChecked == true) { MeasureToggle.IsChecked = false; OnMeasureToggleClick(MeasureToggle, new RoutedEventArgs()); return true; }
            return false;
        }
        if (IsFlyInputKey(key) && mods == ModifierKeys.None && (CurrentViewport.IsFlyMode || _viewportB.IsFlyMode)) return false;
        if (!Shortcuts.TryMatch(key, mods, out string action)) return false;
        return ExecuteShortcutAction(action);
    }

    /// <summary>Runs the command bound to a shortcut. Bindings live in the Settings window.</summary>
    private bool ExecuteShortcutAction(string action)
    {
        switch (action)
        {
            case "view.fit":
                if (CurrentScene == null && AnyScene == null) return false;
                FitAllVisible();
                return true;
            case "view.reset":
                if (_presentation) return false;
                ResetAllVisible();
                return true;
            case "view.ortho":
                if (_presentation) return false;
                OrthoToggle.IsChecked = !(OrthoToggle.IsChecked == true);
                OnOrthoToggleClick(OrthoToggle, new RoutedEventArgs());
                return true;
            case "view.fly":
                if (_presentation) return false;
                FlyToggle.IsChecked = !(FlyToggle.IsChecked == true);
                OnFlyToggleClick(FlyToggle, new RoutedEventArgs());
                return true;
            case "tools.grid":
                if (_presentation) return false;
                GridToggle.IsChecked = !(GridToggle.IsChecked == true);
                OnGridToggleClick(GridToggle, new RoutedEventArgs());
                return true;
            case "tools.wire":
                if (_presentation) return false;
                WireToggle.IsChecked = !(WireToggle.IsChecked == true);
                OnWireToggleClick(WireToggle, new RoutedEventArgs());
                return true;
            case "tools.shadows":
                if (_presentation) return false;
                ShadowToggle.IsChecked = !(ShadowToggle.IsChecked == true);
                OnShadowToggleClick(ShadowToggle, new RoutedEventArgs());
                return true;
            case "tools.measure":
                if (_presentation) return false;
                MeasureToggle.IsChecked = !(MeasureToggle.IsChecked == true);
                OnMeasureToggleClick(MeasureToggle, new RoutedEventArgs());
                return true;
            case "tools.clearMeasure":
                _viewportA.ClearMeasurement();
                _viewportB.ClearMeasurement();
                UpdateStatusHint();
                return true;
            case "tools.cycleUnit":
                CycleMeasureUnit();
                return true;
            case "anim.playPause":
                TogglePlayPause();
                return true;
            case "edit.undo":
                UndoModelEdit();
                return true;
            case "edit.redo":
                RedoModelEdit();
                return true;
            case "compare.toggle":
                if (_presentation) return false;
                _ = ToggleCompareAsync();
                return true;
            case "compare.syncCamera":
                if (!_compareMode) return false;
                SyncCameraToggle.IsChecked = !(SyncCameraToggle.IsChecked == true);
                OnSyncCameraToggleClick(SyncCameraToggle, new RoutedEventArgs());
                return true;
            case "file.open":
                _ = OpenForCurrentContextAsync();
                return true;
            case "file.screenshot":
                SaveScreenshotInteractive();
                return true;
            case "app.presentation":
                if (_presentation) ExitPresentation(); else EnterPresentation();
                return true;
            case "app.settings":
                if (_presentation) return false;
                OpenSettings();
                return true;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ Scene inspector: tabs

    private void OnSceneTabClick(object sender, RoutedEventArgs e)
    {
        _inspectorOnModelTab = false;
        RefreshInspector();
    }

    private void OnModelTabClick(object sender, RoutedEventArgs e)
    {
        _inspectorOnModelTab = true;
        RefreshInspector();
    }

    private void RefreshInspector()
    {
        if (InspectorEmpty == null) return;
        var scene = CurrentScene;
        if (scene == null)
        {
            InspectorEmpty.Visibility = Visibility.Visible;
            InspectorContent.Visibility = Visibility.Collapsed;
            SceneTree.Items.Clear();
            NoHierarchyText.Visibility = Visibility.Visible;
            SceneTree.Visibility = Visibility.Collapsed;
            HierarchyShowAllButton.Visibility = Visibility.Collapsed;
            _selectedTreeNode = null;
            CloseMeshTexturesWindow();
            return;
        }

        InspectorEmpty.Visibility = Visibility.Collapsed;
        InspectorContent.Visibility = Visibility.Visible;

        SceneTab.IsChecked = !_inspectorOnModelTab;
        ModelTab.IsChecked = _inspectorOnModelTab;
        ScenePanel.Visibility = _inspectorOnModelTab ? Visibility.Collapsed : Visibility.Visible;
        ModelPanel.Visibility = _inspectorOnModelTab ? Visibility.Visible : Visibility.Collapsed;

        // The hierarchy lives in the left sidebar, so it is built for either inspector tab.
        BuildTree(scene);
        if (_inspectorOnModelTab) RefreshModelTab(scene);
        else SyncSlidersFromSettings();
    }

    // ------------------------------------------------------------------ Scene inspector: lighting

    private void BuildSwatches()
    {
        AddSwatches(KeySwatches, LightPalette, v => _sceneSettings.KeyColor = v, () => _sceneSettings.KeyColor);
        AddSwatches(FillSwatches, LightPalette, v => _sceneSettings.FillColor = v, () => _sceneSettings.FillColor);
        AddSwatches(RimSwatches, LightPalette, v => _sceneSettings.RimColor = v, () => _sceneSettings.RimColor);
        AddSwatches(SkySwatches, SkyPalette, v => _sceneSettings.AmbientSky = v, () => _sceneSettings.AmbientSky);
        AddSwatches(GroundSwatches, GroundPalette, v => _sceneSettings.AmbientGround = v, () => _sceneSettings.AmbientGround);
        AddSwatches(BgTopSwatches, BackgroundPalette, v => _sceneSettings.BackgroundTop = v, () => _sceneSettings.BackgroundTop);
        AddSwatches(BgBottomSwatches, BackgroundPalette, v => _sceneSettings.BackgroundBottom = v, () => _sceneSettings.BackgroundBottom);
        SyncShaderTweaksUi();
    }

    private void AddSwatches(Panel panel, string[] colors, Action<Vector3> apply, Func<Vector3> get)
    {
        panel.Children.Clear();
        foreach (string hex in colors)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var button = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = new SolidColorBrush(color),
                ToolTip = hex,
                Tag = hex
            };
            Vector3 vec = new(color.R / 255f, color.G / 255f, color.B / 255f);
            button.Click += (_, _) =>
            {
                apply(vec);
                MarkDirtyAll();
            };
            panel.Children.Add(button);
        }
        panel.Children.Add(ColorUi.CreateCustomSwatch(this, () => ColorUi.FromVector3(get()), c =>
        {
            apply(ColorUi.ToVector3(c));
            MarkDirtyAll();
            ViewportHost.LogDiag($"custom-color={ColorUi.ToHex(c)}");
        }));
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string id }) return;
        ApplyPreset(id);
    }

    private void ApplyPreset(string id)
    {
        _sceneSettings.ApplyPreset(id);
        _settings.LightPreset = _sceneSettings.PresetId;
        _settings.EnginePreset = "none";
        SyncSlidersFromSettings();
        MarkDirtyAll();
    }

    private void OnResetLightsClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.ResetLights();
        _settings.LightPreset = _sceneSettings.PresetId;
        _settings.EnginePreset = "none";
        SyncSlidersFromSettings();
        MarkDirtyAll();
        ViewportHost.LogDiag("lights-reset");
    }

    private void OnUseEnvClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.UseEnvironment = UseEnvCheck.IsChecked == true;
        MarkDirtyAll();
        ViewportHost.LogDiag($"hdri-use={_sceneSettings.UseEnvironment}");
    }

    private void OnResetEnvironmentClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.ResetEnvironment();
        _settings.EnvironmentPath = "";
        _settings.Save();
        _fovDeg = 36f;
        _viewportA.FieldOfViewDeg = _fovDeg;
        _viewportB.FieldOfViewDeg = _fovDeg;
        UpdateEnvUi();
        SyncSlidersFromSettings();
        MarkDirtyAll();
        ViewportHost.LogDiag("environment-reset");
    }

    private void OnLightsHeaderClick(object sender, RoutedEventArgs e)
    {
        _lightsExpanded = !_lightsExpanded;
        SyncSceneSectionsUi();
        ViewportHost.LogDiag($"lights-expanded={_lightsExpanded}");
    }

    private void OnEnvironmentHeaderClick(object sender, RoutedEventArgs e)
    {
        _environmentExpanded = !_environmentExpanded;
        SyncSceneSectionsUi();
        ViewportHost.LogDiag($"environment-expanded={_environmentExpanded}");
    }

    private void SyncSceneSectionsUi()
    {
        if (LightsCard == null || EnvironmentCard == null) return;
        LightsChevron.Text = _lightsExpanded ? "\uE70D" : "\uE76C";
        LightsCard.Visibility = _lightsExpanded ? Visibility.Visible : Visibility.Collapsed;
        EnvironmentChevron.Text = _environmentExpanded ? "\uE70D" : "\uE76C";
        EnvironmentCard.Visibility = _environmentExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEnginePresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string id }) return;
        _sceneSettings.ApplyEnginePreset(id);
        _settings.EnginePreset = _sceneSettings.EnginePreset;
        _settings.LightPreset = _sceneSettings.PresetId;
        SyncSlidersFromSettings();
        MarkDirtyAll();
        ViewportHost.LogDiag($"engine-preset={_sceneSettings.EnginePreset} tonemap={_sceneSettings.Tonemap} exposure={_sceneSettings.Exposure:0.00} contrast={_sceneSettings.Contrast:0.00} saturation={_sceneSettings.Saturation:0.00}");
    }

    // ------------------------------------------------------------------ Model tab: shader tweaks

    private void OnShaderTweaksHeaderClick(object sender, RoutedEventArgs e)
    {
        _shaderTweaksExpanded = !_shaderTweaksExpanded;
        SyncShaderTweaksUi();
        ViewportHost.LogDiag($"shader-tweaks-expanded={_shaderTweaksExpanded}");
    }

    private void SyncShaderTweaksUi()
    {
        if (ShaderTweaksPanel == null) return;
        ShaderTweaksChevron.Text = _shaderTweaksExpanded ? "\uE70D" : "\uE76C";
        ShaderTweaksPanel.Visibility = _shaderTweaksExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (_shaderTweaksExpanded) BuildShaderTweaksPanel();
    }

    /// <summary>Builds the same shader controls as Post &amp; shaders, bound to the shared scene settings.</summary>
    private void BuildShaderTweaksPanel()
    {
        ShaderTweaksPanel.Children.Clear();
        _activeShaderGroup = null;
        var s = _sceneSettings;
        bool stylized = s.Shading == "toon" || s.Shading == "anime";
        bool anime = s.Shading == "anime";

        AddShaderSection("fx.shaders.section.common", anime);
        AddShaderSlider("shadowstrength", "fx.shaders.shadowstrength", 0, 1, s.ShadowStrength, "0.00", v => s.ShadowStrength = (float)v);
        AddShaderSlider("normalstrength", "fx.shaders.normalstrength", 0, 2, s.NormalStrength, "0.00", v => s.NormalStrength = (float)v);

        if (!stylized)
        {
            AddShaderSection("fx.shaders.section.pbr");
            AddShaderSlider("specular", "fx.shaders.specular", 0, 2, s.SpecularScale, "0.00", v => s.SpecularScale = (float)v);
            AddShaderSlider("emissive", "fx.shaders.emissive", 0, 8, s.EmissiveBoost, "0.00", v => s.EmissiveBoost = (float)v);
            AddShaderCheck("parallax", "fx.shaders.parallax.enabled", s.ParallaxEnabled, v =>
            {
                s.ParallaxEnabled = v;
                if (v) s.TessellationEnabled = false;
            }, true);
            if (s.ParallaxEnabled)
            {
                AddShaderSlider("parallaxdepth", "fx.shaders.parallax.depth", 0, 0.3, s.ParallaxDepth, "0.00", v => s.ParallaxDepth = (float)v);
                AddShaderSlider("parallaxminlayers", "fx.shaders.parallax.minlayers", 1, 64, s.ParallaxMinLayers, "0", v => s.ParallaxMinLayers = (float)v);
                AddShaderSlider("parallaxmaxlayers", "fx.shaders.parallax.maxlayers", 1, 128, s.ParallaxMaxLayers, "0", v => s.ParallaxMaxLayers = (float)v);
            }
            AddShaderCheck("tessellation", "fx.shaders.tessellation.enabled", s.TessellationEnabled, v =>
            {
                s.TessellationEnabled = v;
                if (v) s.ParallaxEnabled = false;
            }, true);
            if (s.TessellationEnabled)
            {
                AddShaderSlider("tesslevel", "fx.shaders.tessellation.level", 1, 6, s.TessellationLevel, "0", v => s.TessellationLevel = (int)Math.Round(v));
                AddShaderSlider("tessheight", "fx.shaders.tessellation.height", 0, 0.5, s.TessellationHeight, "0.00", v => s.TessellationHeight = (float)v);
            }
        }
        else
        {
            AddShaderSection("fx.shaders.section.toon", anime);
            AddShaderSlider("cutoff", "insp.model.tweaks.cutoff", -0.5, 0.5, s.ToonCutoff, "+0.00;-0.00;0.00", v => s.ToonCutoff = (float)v);
            AddShaderSlider("softness", "insp.model.tweaks.softness", 0, 1, s.ToonSoftness, "0.00", v => s.ToonSoftness = (float)v);
            AddShaderSlider("shadow", "insp.model.tweaks.shadow", 0, 1.5, s.ToonShadow, "0.00", v => s.ToonShadow = (float)v);
            AddShaderSlider("rim", "insp.model.tweaks.rim", 0, 2, s.ToonRim, "0.00", v => s.ToonRim = (float)v);
            AddShaderSlider("rimpower", "fx.shaders.rimpower", 1, 12, s.ToonRimPower, "0.0", v => s.ToonRimPower = (float)v);
            AddShaderSlider("rimmix", "fx.shaders.rimmix", 0, 1, s.ToonRimLightingMix, "0.00", v => s.ToonRimLightingMix = (float)v);
            if (anime) AddShaderColorRow("rimcolor", "fx.shaders.rimcolor", RimPalette, () => s.ToonRimColor, v => s.ToonRimColor = v);
            AddShaderSlider("lightmix", "fx.shaders.lightmix", 0, 1, s.ToonLightMix, "0.00", v => s.ToonLightMix = (float)v);
            if (anime)
            {
                AddShaderSlider("highlight", "fx.shaders.highlight", 0, 2, s.ToonHighlight, "0.00", v => s.ToonHighlight = (float)v);
                AddShaderSlider("highlightsize", "fx.shaders.highlightsize", 0, 1, s.ToonHighlightSize, "0.00", v => s.ToonHighlightSize = (float)v);
                AddShaderSlider("highlightsharp", "fx.shaders.highlightsharp", 2, 128, s.ToonHighlightSharpness, "0", v => s.ToonHighlightSharpness = (float)v);
                AddShaderColorRow("highlightcolor", "fx.shaders.highlightcolor", HighlightPalette, () => s.ToonHighlightColor, v => s.ToonHighlightColor = v);
            }
            AddShaderSlider("emissive", "fx.shaders.emissive", 0, 8, s.EmissiveBoost, "0.00", v => s.EmissiveBoost = (float)v);
            AddShaderColorRow("shadecolor", "fx.shaders.shadecolor", ShadePalette, () => s.ToonShadeColor, v => s.ToonShadeColor = v);
            if (anime)
            {
                AddShaderSlider("outlinewidth", "insp.model.tweaks.outline.width", 0, 0.5, s.OutlineWidth, "0.00", v => s.OutlineWidth = (float)v);
                AddShaderColorRow("outlinecolor", "insp.model.tweaks.outline.color", OutlinePalette, () => s.OutlineColor, v => s.OutlineColor = v);
                AddShaderSection("fx.shaders.section.anime", true);
                AddShaderSlider("texbright", "fx.shaders.animetexbright", 0, 3, s.AnimeTextureBrightness, "0.00", v => s.AnimeTextureBrightness = (float)v);
                AddShaderSlider("shadowsoftness", "fx.shaders.shadowsoftness", 0, 1, s.AnimeShadowSoftness, "0.00", v => s.AnimeShadowSoftness = (float)v);
                AddShaderCheck("receiveshadow", "fx.shaders.receiveshadow", s.AnimeReceiveShadow, v => s.AnimeReceiveShadow = v);
                AddShaderCheck("shadowedge", "fx.shaders.shadowedge", s.ShadowEdge, v => s.ShadowEdge = v, true);
                if (s.ShadowEdge)
                {
                    AddShaderSlider("shadowedgeintensity", "fx.shaders.shadowedge.intensity", 0, 2, s.ShadowEdgeIntensity, "0.00", v => s.ShadowEdgeIntensity = (float)v);
                    AddShaderSlider("shadowedgewidth", "fx.shaders.shadowedge.width", 0, 4, s.ShadowEdgeWidth, "0.00", v => s.ShadowEdgeWidth = (float)v);
                    AddShaderColorRow("shadowedgecolor", "fx.shaders.shadowedge.color", RimPalette, () => s.ShadowEdgeColor, v => s.ShadowEdgeColor = v);
                }
                AddShaderCheck("threeshade", "fx.shaders.threeshade", s.ThreeShade, v => s.ThreeShade = v, true);
                if (s.ThreeShade)
                {
                    AddShaderSlider("secondshade", "fx.shaders.secondshade", -1, 1, s.SecondShadeThreshold, "0.00", v => s.SecondShadeThreshold = (float)v);
                    AddShaderSlider("secondshadesmooth", "fx.shaders.secondshade.smooth", 0, 1, s.SecondShadeSmooth, "0.00", v => s.SecondShadeSmooth = (float)v);
                    AddShaderColorRow("secondshadecolor", "fx.shaders.secondshade.color", ShadePalette, () => s.SecondShadeColor, v => s.SecondShadeColor = v);
                }
                AddShaderCheck("softgradient", "fx.shaders.softgradient", s.SoftGradient, v => s.SoftGradient = v, true);
                if (s.SoftGradient)
                {
                    AddShaderSlider("softgradientintensity", "fx.shaders.softgradient.intensity", 0, 3, s.SoftGradientIntensity, "0.00", v => s.SoftGradientIntensity = (float)v);
                    AddShaderSlider("softgradientrange", "fx.shaders.softgradient.range", 0, 3, s.SoftGradientRange, "0.00", v => s.SoftGradientRange = (float)v);
                    AddShaderColorRow("softgradientcolor", "fx.shaders.softgradient.color", ShadePalette, () => s.SoftGradientColor, v => s.SoftGradientColor = v);
                }
                AddShaderSlider("hairhighlight", "fx.shaders.hairhighlight", 0, 1, s.HairHighlightValue, "0.00", v => s.HairHighlightValue = (float)v);
                AddShaderColorRow("haircolor", "fx.shaders.haircolor", HighlightPalette, () => s.HairColor, v => s.HairColor = v);
                AddShaderSlider("animeemissive", "fx.shaders.animeemissive", 0, 4, s.AnimeEmissiveIntensity, "0.00", v => s.AnimeEmissiveIntensity = (float)v);
                AddShaderColorRow("animeemissivecolor", "fx.shaders.animeemissive.color", HighlightPalette, () => s.AnimeEmissiveColor, v => s.AnimeEmissiveColor = v);
                AddShaderSlider("metalintensity", "fx.shaders.metalintensity", 0, 2, s.MetalIntensity, "0.00", v => s.MetalIntensity = (float)v);
                AddShaderCheck("softlight", "fx.shaders.softlight", s.SoftLight, v => s.SoftLight = v, true);
                if (s.SoftLight)
                    AddShaderSlider("softlighthighlight", "fx.shaders.softlight.highlight", 0, 1, s.SoftLightHighlight, "0.00", v => s.SoftLightHighlight = (float)v);
                AddShaderCheck("rimlightcolor", "fx.shaders.rimlightcolor", s.AnimeRimUseLightColor, v => s.AnimeRimUseLightColor = v);
                AddShaderSlider("animealpha", "fx.shaders.animealpha", 0, 1, s.AnimeAlphaValue, "0.00", v => s.AnimeAlphaValue = (float)v);

                AddShaderSection("fx.shaders.section.face", true);
                AddShaderCheck("facemode", "fx.shaders.face.mode", s.FaceMode, v => s.FaceMode = v, true);
                if (s.FaceMode)
                {
                    AddShaderSlider("faceuvscale", "fx.shaders.face.uvscale", 0.1, 4, s.FaceShadowUVScale, "0.00", v => s.FaceShadowUVScale = (float)v);
                    AddShaderSlider("faceoffsetx", "fx.shaders.face.offsetx", -2, 2, s.FaceShadowUVOffsetX, "0.00", v => s.FaceShadowUVOffsetX = (float)v);
                    AddShaderSlider("faceoffsety", "fx.shaders.face.offsety", -2, 2, s.FaceShadowUVOffsetY, "0.00", v => s.FaceShadowUVOffsetY = (float)v);
                    AddShaderCheck("faceflip", "fx.shaders.face.flip", s.FlipUvFace, v => s.FlipUvFace = v);
                }

            }
        }

        if (stylized)
        {
            AddShaderSection("fx.shaders.section.matcap", true);
            AddShaderCheck("matcap", "fx.shaders.matcap.enabled", s.MatCapEnabled, v => s.MatCapEnabled = v, true);
            if (s.MatCapEnabled)
            {
                var presetRow = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 7) };
                foreach (string pid in new[] { "neutral", "warm", "metal", "toon" })
                {
                    string presetId = pid;
                    var presetButton = new ToggleButton
                    {
                        Content = new TextBlock { Text = Loc.T("fx.shaders.matcap.preset." + presetId), FontSize = 11 },
                        Style = (Style)FindResource("SegmentToggle"),
                        IsChecked = s.MatCapPreset == presetId,
                        Padding = new Thickness(3, 4, 3, 4),
                        Margin = new Thickness(0, 0, 3, 0),
                        Tag = presetId
                    };
                    presetButton.Click += (_, _) =>
                    {
                        s.MatCapPreset = presetId;
                        foreach (var child in presetRow.Children)
                            if (child is ToggleButton tb) tb.IsChecked = (string)tb.Tag == presetId;
                        MarkDirtyAll();
                        ViewportHost.LogDiag($"matcap-preset={presetId}");
                    };
                    presetRow.Children.Add(presetButton);
                }
                ShaderTargetPanel.Children.Add(presetRow);
                AddShaderSlider("matcapintensity", "fx.shaders.matcap.intensity", 0, 3, s.MatCapIntensity, "0.00", v => s.MatCapIntensity = (float)v);
                AddShaderSlider("matcaphue", "fx.shaders.matcap.hue", 0, 1, s.MatCapHue, "0.00", v => s.MatCapHue = (float)v);
                AddShaderSlider("matcaprotation", "fx.shaders.matcap.rotation", 0, 360, s.MatCapRotationDeg, "0", v => s.MatCapRotationDeg = (float)v);
                AddShaderCheck("matcapmultiply", "fx.shaders.matcap.multiply", s.MatCapMultiply, v => s.MatCapMultiply = v);
                AddShaderColorRow("matcapcolor", "fx.shaders.matcap.color", RimPalette, () => s.MatCapColor, v => s.MatCapColor = v);
            }
        }

        _activeShaderGroup = null;
        var reset = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(2, 3, 2, 3),
            Margin = new Thickness(0, 8, 0, 0),
            Content = new TextBlock { Text = Loc.T("insp.model.tweaks.reset"), FontSize = 11 }
        };
        reset.Click += OnResetShaderTweaksClick;
        ShaderTweaksPanel.Children.Add(reset);
    }

    private StackPanel ShaderTargetPanel => _activeShaderGroup?.Body ?? ShaderTweaksPanel;

    private void AddShaderSection(string key, bool collapsible = false)
    {
        if (collapsible)
        {
            bool expanded = !_collapsedShaderGroups.TryGetValue(key, out bool saved) || saved;
            var section = new CollapsibleSection(Loc.T(key), expanded, "ModelGroup_" + key.Replace(".", "_"));
            section.ExpandedChanged += (_, _) => _collapsedShaderGroups[key] = section.IsExpanded;
            _activeShaderGroup = section;
            ShaderTweaksPanel.Children.Add(section);
            return;
        }
        _activeShaderGroup = null;
        ShaderTweaksPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key).ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            Margin = new Thickness(0, 8, 0, 7)
        });
    }

    private void AddShaderSlider(string id, string labelKey, double min, double max, double value, string format, Action<double> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        string tip = Loc.Tip(labelKey);

        var label = new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = tip
        };
        grid.Children.Add(label);

        var slider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            ToolTip = tip
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, "ModelShader_" + id);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        var valueBox = NumericField.CreateForSlider(slider, format, true, "ModelShaderValue_" + id, tip);
        Grid.SetColumn(valueBox, 2);
        grid.Children.Add(valueBox);

        slider.ValueChanged += (_, args) =>
        {
            apply(args.NewValue);
            MarkDirtyAll();
            ViewportHost.LogDiag($"shader-tweak {id}={args.NewValue:0.###}");
        };
        ShaderTargetPanel.Children.Add(grid);
    }

    private void AddShaderColorRow(string id, string labelKey, string[] palette, Func<Vector3> get, Action<Vector3> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = Loc.Tip(labelKey)
        };
        grid.Children.Add(label);

        var panel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (string hex in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var button = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = new SolidColorBrush(color),
                ToolTip = hex,
                Tag = hex
            };
            Vector3 vec = ColorUi.ToVector3(color);
            button.Click += (_, _) =>
            {
                apply(vec);
                MarkDirtyAll();
                ViewportHost.LogDiag($"shader-tweak {id}={hex}");
            };
            panel.Children.Add(button);
        }
        panel.Children.Add(ColorUi.CreateCustomSwatch(this, () => ColorUi.FromVector3(get()), c =>
        {
            apply(ColorUi.ToVector3(c));
            MarkDirtyAll();
            ViewportHost.LogDiag($"shader-tweak {id}={ColorUi.ToHex(c)}");
        }));
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        ShaderTargetPanel.Children.Add(grid);
    }

    private void AddShaderCheck(string id, string labelKey, bool value, Action<bool> apply, bool rebuild = false)
    {
        string tip = Loc.Tip(labelKey);
        var checkText = new TextBlock { Text = Loc.T(labelKey), FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush"), ToolTip = tip };
        var check = new CheckBox
        {
            Content = checkText,
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = value,
            Margin = new Thickness(0, 0, 0, 7),
            ToolTip = tip
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(check, "ModelShader_" + id);
        check.Click += (_, _) =>
        {
            bool v = check.IsChecked == true;
            apply(v);
            MarkDirtyAll();
            ViewportHost.LogDiag($"shader-tweak {id}={v}");
            if (rebuild) SyncShaderTweaksUi();
        };
        ShaderTargetPanel.Children.Add(check);
    }

    private void AddShaderSegment(string id, string labelKey, (string Id, string LabelKey)[] options, Func<string> get, Action<string> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        string tip = Loc.Tip(labelKey);
        var label = new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = tip
        };
        grid.Children.Add(label);

        var panel = new UniformGrid { Columns = options.Length };
        Grid.SetColumn(panel, 1);
        string current = get();
        var toggles = new List<(ToggleButton Button, string Id)>();
        for (int i = 0; i < options.Length; i++)
        {
            var opt = options[i];
            var toggle = new ToggleButton
            {
                Content = new TextBlock { Text = Loc.T(opt.LabelKey), FontSize = 11 },
                Style = (Style)FindResource("SegmentToggle"),
                Padding = new Thickness(3, 4, 3, 4),
                IsChecked = current == opt.Id,
                Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0),
                ToolTip = Loc.Tip(opt.LabelKey)
            };
            toggle.Click += (_, _) =>
            {
                foreach (var t in toggles) t.Button.IsChecked = t.Id == opt.Id;
                apply(opt.Id);
                MarkDirtyAll();
                ViewportHost.LogDiag($"shader-tweak {id}={opt.Id}");
            };
            toggles.Add((toggle, opt.Id));
            panel.Children.Add(toggle);
        }
        grid.Children.Add(panel);
        ShaderTargetPanel.Children.Add(grid);
    }

    private void OnResetShaderTweaksClick(object sender, RoutedEventArgs e)
    {
        _sceneSettings.ResetShaderTweaks();
        SyncShaderTweaksUi();
        MarkDirtyAll();
        ViewportHost.LogDiag("shader-tweaks-reset");
    }

    // ------------------------------------------------------------------ Model tab: rescale

    private static float MaxDimension(Bounds3 b)
    {
        if (b.IsEmpty) return 0f;
        var size = b.Size;
        return MathF.Max(size.X, MathF.Max(size.Y, size.Z));
    }

    private void OnRescaleResetClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene;
        if (scene == null) return;
        ApplyModelRescale(scene, 1f);
    }

    private void OnRescaleApplyClick(object sender, RoutedEventArgs e) => ApplyRescaleFromInput();

    private void OnRescaleValueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyRescaleFromInput();
            e.Handled = true;
        }
    }

    private void OnRescaleValueGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box) box.SelectAll();
    }

    private void ApplyRescaleFromInput()
    {
        var scene = CurrentScene;
        if (scene == null) return;
        string text = (RescaleValueBox.Text ?? "").Trim().Replace(',', '.');
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float percent) || !float.IsFinite(percent))
        {
            RefreshScaleUi(scene);
            return;
        }
        percent = Math.Clamp(percent, 0.01f, 1000000f);
        ApplyModelRescale(scene, percent / 100f);
        RescaleValueBox.Text = (scene.RescaleFactor * 100f).ToString("0.##", Loc.Culture);
    }

    private void ApplyModelRescale(ModelScene scene, float factor)
    {
        factor = Math.Clamp(factor, 1e-4f, 1e4f);
        ViewportForScene(scene).SetRescaleFactor(factor);
        RefreshScaleUi(scene);
        ViewportHost.LogDiag($"rescale factor={scene.RescaleFactor:0.######} original={MaxDimension(scene.OriginalBounds):0.####} current={MaxDimension(scene.Bounds):0.####}");
    }

    private void RefreshScaleUi(ModelScene? scene)
    {
        if (ScaleInfoText == null) return;
        if (scene == null)
        {
            ScaleInfoText.Text = "";
            if (RescaleValueBox != null) RescaleValueBox.Text = "";
            return;
        }
        var original = scene.OriginalBounds.IsEmpty ? scene.Bounds : scene.OriginalBounds;
        var size = original.Size;
        string dims = string.Format(Loc.Culture, "{0:0.###} × {1:0.###} × {2:0.###}", size.X, size.Y, size.Z);
        ScaleInfoText.Text = string.Format(Loc.Culture, Loc.T("insp.model.scale.info"), dims, (scene.RescaleFactor * 100f).ToString("0.#", Loc.Culture));
        if (RescaleValueBox != null && !RescaleValueBox.IsKeyboardFocused)
            RescaleValueBox.Text = (scene.RescaleFactor * 100f).ToString("0.##", Loc.Culture);
    }

    // ------------------------------------------------------------------ Model tab: shading scope

    private void OnModelShadingClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton { Tag: string mode }) return;
        int modeIndex = mode == "toon" ? 1 : mode == "anime" ? 2 : 0;
        var scene = CurrentScene;
        if (scene == null) return;

        _sceneSettings.Shading = modeIndex == 1 ? "toon" : modeIndex == 2 ? "anime" : "pbr";
        _settings.Shading = _sceneSettings.Shading;
        scene.SetGlobalShadingMode(modeIndex);
        _modelHistory.Observe(scene);
        _viewportA.RefreshObjectShaders();
        _viewportB.RefreshObjectShaders();
        _viewportA.InvalidateVisibility();
        _viewportB.InvalidateVisibility();
        MarkDirtyAll();
        SyncSlidersFromSettings();

        BuildTree(scene);
        SyncModelShadingUi();
        SyncShaderTweaksUi();
        ViewportHost.LogDiag($"model-shading mode={mode} node={_selectedTreeNode?.NodeIndex ?? -1} mesh={_selectedTreeNode?.MeshIndex ?? -1}");
    }

    private void OnHierarchySelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // Ignore the null event fired when the tree is cleared; BuildTree restores the selection itself.
        if (e.NewValue is not TreeViewItem item || item.Tag is not SceneTreeNode node) return;
        _selectedTreeNode = node;
        SyncModelShadingUi();
        if (_compareMode && _syncAnim && _settings.SyncAnimMesh && node.MeshIndex >= 0)
        {
            var other = ReferenceEquals(CurrentViewport, _viewportA) ? _viewportB : _viewportA;
            other.Renderer?.SetSelectedMesh(node.MeshIndex);
            CurrentViewport.Renderer?.SetSelectedMesh(node.MeshIndex);
        }
        ViewportHost.LogDiag($"hier selected={node.Name} node={node.NodeIndex} mesh={node.MeshIndex}");
    }

    // ------------------------------------------------------------------ Object textures window (double-click)

    /// <summary>Double-click on a hierarchy item with a mesh opens the texture window for that object.</summary>
    private void OnHierarchyItemPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || e.ChangedButton != MouseButton.Left) return;
        if (sender is not TreeViewItem { Tag: SceneTreeNode node } item) return;
        // Preview events tunnel: only the deepest item under the pointer must handle the double-click.
        if (ItemsControl.ContainerFromElement(item, e.OriginalSource as DependencyObject) is TreeViewItem inner
            && !ReferenceEquals(inner, item)) return;
        if (IsInsideButton(e.OriginalSource as DependencyObject, item)) return;
        if (CurrentScene is not ModelScene scene) return;
        // Nodes with their own mesh or with mesh descendants open the texture window (one block per material).
        var meshes = CollectMeshesForNode(scene, node);
        if (meshes.Count == 0) return;
        e.Handled = true;
        item.IsSelected = true;
        _selectedTreeNode = node;
        SyncModelShadingUi();
        OpenMeshTextures(scene, node, meshes);
    }

    private static bool IsInsideButton(DependencyObject? source, DependencyObject stopAt)
    {
        while (source != null && !ReferenceEquals(source, stopAt))
        {
            if (source is ButtonBase) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    /// <summary>Every drawable mesh under a hierarchy item: mesh entries and meshes owned by the node and its descendants.</summary>
    private static List<int> CollectMeshesForNode(ModelScene scene, SceneTreeNode node)
    {
        var result = new List<int>();
        var nodeIds = new HashSet<int>();
        void Walk(SceneTreeNode n)
        {
            if (n.MeshIndex >= 0 && n.MeshIndex < scene.Meshes.Count && !result.Contains(n.MeshIndex)) result.Add(n.MeshIndex);
            if (n.NodeIndex >= 0) nodeIds.Add(n.NodeIndex);
            foreach (var child in n.Children) Walk(child);
        }
        Walk(node);
        if (nodeIds.Count > 0)
        {
            for (int mi = 0; mi < scene.Meshes.Count; mi++)
            {
                if (result.Contains(mi)) continue;
                int n = scene.Meshes[mi].NodeIndex;
                for (int guard = 0; n >= 0 && n < scene.Nodes.Count && guard < 10000; guard++)
                {
                    if (nodeIds.Contains(n)) { result.Add(mi); break; }
                    n = scene.Nodes[n].Parent;
                }
            }
        }
        return result;
    }

    private void OpenMeshTextures(ModelScene scene, SceneTreeNode node, List<int> meshIndices)
    {
        if (_meshTexturesWindow != null && ReferenceEquals(_meshTexturesWindow.Scene, scene))
        {
            _meshTexturesWindow.ShowFor(scene, node, meshIndices);
            _meshTexturesWindow.Activate();
        }
        else
        {
            CloseMeshTexturesWindow();
            var window = new MeshTexturesWindow(_settings, _sceneSettings, scene, node, meshIndices,
                (meshIndex, create) => GetMapConfigForMesh(scene, meshIndex, create),
                () =>
                {
                    _modelHistory.Observe(scene);
                    _viewportA.RefreshCustomMaps();
                    _viewportB.RefreshCustomMaps();
                    MarkDirtyAll();
                },
                () =>
                {
                    _modelHistory.Observe(scene);
                    _viewportA.RefreshMapScales();
                    _viewportB.RefreshMapScales();
                    MarkDirtyAll();
                },
                () =>
                {
                    _modelHistory.Observe(scene);
                    _viewportA.RefreshObjectShaders();
                    _viewportB.RefreshObjectShaders();
                    MarkDirtyAll();
                }) { Owner = this };
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_meshTexturesWindow, window)) _meshTexturesWindow = null;
            };
            _meshTexturesWindow = window;
            window.Show();
        }
        ViewportHost.LogDiag($"mesh-tex-open node={node.Name} nodeIndex={node.NodeIndex} mesh={node.MeshIndex} meshes={meshIndices.Count}");
    }

    private void CloseMeshTexturesWindow()
    {
        if (_meshTexturesWindow == null) return;
        var window = _meshTexturesWindow;
        _meshTexturesWindow = null;
        try { window.Close(); } catch { /* ignore */ }
    }

    private void SyncModelShadingUi()
    {
        if (ModelShadingPbr == null) return;

        string active = _sceneSettings.Shading;
        ModelShadingPbr.IsChecked = active == "pbr";
        ModelShadingToon.IsChecked = active == "toon";
        ModelShadingAnime.IsChecked = active == "anime";
    }

    private async void OnLoadEnvironmentClick(object sender, RoutedEventArgs e) => await OpenEnvironmentDialogAsync();

    // Drag an HDR/EXR file onto the Environment card to load it.
    private void OnEnvironmentDragOver(object sender, DragEventArgs e)
    {
        bool ok = FirstDroppedEnvironmentFile(e) != null;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        SetEnvironmentDropHighlight(ok);
    }

    private void OnEnvironmentDragLeave(object sender, DragEventArgs e)
    {
        SetEnvironmentDropHighlight(false);
    }

    private async void OnEnvironmentDrop(object sender, DragEventArgs e)
    {
        SetEnvironmentDropHighlight(false);
        string? path = FirstDroppedEnvironmentFile(e);
        if (path == null) return;
        e.Handled = true;
        ViewportHost.LogDiag($"env-drop file={Path.GetFileName(path)}");
        await LoadEnvironmentAsync(path);
    }

    private static string? FirstDroppedEnvironmentFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return null;
        return files.FirstOrDefault(f => File.Exists(f) && EnvironmentLoader.IsEnvironmentFile(f));
    }

    private void SetEnvironmentDropHighlight(bool active)
    {
        if (EnvironmentCard == null) return;
        EnvironmentCard.BorderBrush = (Brush)FindResource(active ? "AccentBrush" : "BorderSoftBrush");
        EnvironmentCard.BorderThickness = new Thickness(active ? 1.5 : 1);
    }

    private void OnClearEnvironmentClick(object sender, RoutedEventArgs e)
    {
        if (_sceneSettings.Environment == null) return;
        ApplyEnvironment(null);
        _settings.EnvironmentPath = "";
        _settings.Save();
        ShowToast(Loc.T("toast.env.cleared"));
        ViewportHost.LogDiag("env-cleared");
    }

    private async Task OpenEnvironmentDialogAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("dlg.env.title"),
            Filter = Loc.T("dlg.envFilter"),
            CheckFileExists = true
        };
        if (!string.IsNullOrEmpty(_settings.LastDirectory) && Directory.Exists(_settings.LastDirectory))
            dlg.InitialDirectory = _settings.LastDirectory;
        if (dlg.ShowDialog(this) == true)
            await LoadEnvironmentAsync(dlg.FileName);
    }

    private async Task LoadEnvironmentAsync(string path, bool persist = true)
    {
        try
        {
            var env = await Task.Run(() => EnvironmentLoader.Load(path));
            ApplyEnvironment(env);
            if (persist)
            {
                _settings.EnvironmentPath = path;
                _settings.Save();
            }
            ShowToast(Loc.F("toast.env.loaded", env.FileName));
            ViewportHost.LogDiag($"env-loaded file={env.FileName} format={env.FormatName} size={env.Width}x{env.Height} sky={env.AverageSky.X:0.00},{env.AverageSky.Y:0.00},{env.AverageSky.Z:0.00} ground={env.AverageGround.X:0.00},{env.AverageGround.Y:0.00},{env.AverageGround.Z:0.00}");
        }
        catch (Exception ex)
        {
            ErrorLog.Write($"Could not load environment '{path}'", ex);
            ShowToast(Loc.F("toast.env.failed", ex.Message));
            ViewportHost.LogDiag($"env-error {ex.Message}");
        }
    }

    private void ApplyEnvironment(EnvironmentMap? env)
    {
        _sceneSettings.Environment = env;
        if (env != null)
        {
            _sceneSettings.UseEnvironment = true;
            // Tint the hemisphere ambient light from the environment averages so the model matches the backdrop.
            _sceneSettings.AmbientSky = TintFromEnvironment(env.AverageSky, 0.18f, 0.85f);
            _sceneSettings.AmbientGround = TintFromEnvironment(env.AverageGround, 0.08f, 0.50f);
            _sceneSettings.EnvironmentRotationDeg = 0f;
        }
        UpdateEnvUi();
        SyncSlidersFromSettings();
        MarkDirtyAll();
    }

    private static Vector3 TintFromEnvironment(Vector3 c, float baseStrength, float maxStrength)
    {
        if (!float.IsFinite(c.X) || !float.IsFinite(c.Y) || !float.IsFinite(c.Z)) return new Vector3(0.1f);
        c = Vector3.Max(c, Vector3.Zero);
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        if (max <= 1e-6f) return new Vector3(baseStrength);
        var hue = c / max;
        float lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
        float strength = Math.Clamp(MathF.Sqrt(MathF.Max(lum, 0f)) * 0.34f + baseStrength, baseStrength, maxStrength);
        return hue * strength;
    }

    private static Vector3 ParseHexColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && hex.Length == 7 && hex[0] == '#')
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                return new Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
            }
            catch { /* fall through to white */ }
        }
        return new Vector3(1f, 1f, 1f);
    }

    private void UpdateEnvUi()
    {
        if (EnvMapName == null) return;
        var env = _sceneSettings.Environment;
        EnvMapName.Text = env != null ? env.FileName : Loc.T("insp.scene.envmap.none");
        ToolTipService.SetToolTip(EnvMapName, env != null ? $"{env.FilePath} ({env.FormatName}, {env.Width}×{env.Height})" : null);
        EnvClearButton.Visibility = env != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncSlidersFromSettings()
    {
        if (KeyIntensitySlider == null) return;
        _updatingInspector = true;
        try
        {
            var s = _sceneSettings;
            KeyIntensitySlider.Value = Math.Clamp(s.KeyIntensity, 0, 6);
            KeyAzimuthSlider.Value = Math.Clamp(s.KeyAzimuthDeg, -180, 180);
            KeyElevationSlider.Value = Math.Clamp(s.KeyElevationDeg, 2, 88);
            FillIntensitySlider.Value = Math.Clamp(s.FillIntensity, 0, 2.5);
            RimIntensitySlider.Value = Math.Clamp(s.RimIntensity, 0, 3);
            AmbientSlider.Value = Math.Clamp(s.AmbientIntensity, 0, 2);
            EnvSlider.Value = Math.Clamp(s.EnvironmentIntensity, 0, 2);
            FovSlider.Value = Math.Clamp(_fovDeg, 15, 80);
            EnvRotationSlider.Value = Math.Clamp(s.EnvironmentRotationDeg, 0, 360);
            EnvBackgroundSlider.Value = Math.Clamp(s.EnvironmentBackground, 0, 1);
            UseEnvCheck.IsChecked = s.UseEnvironment;
            PresetUnity.IsChecked = s.EnginePreset == "unity";
            PresetUnreal.IsChecked = s.EnginePreset == "unreal";
            PresetGodot.IsChecked = s.EnginePreset == "godot";

            PresetStudio.IsChecked = s.PresetId == "studio";
            PresetSunset.IsChecked = s.PresetId == "sunset";
            PresetOcean.IsChecked = s.PresetId == "ocean";
            PresetNight.IsChecked = s.PresetId == "night";
            UpdateSceneValueLabels();
        }
        finally
        {
            _updatingInspector = false;
        }
    }

    private void WireSceneNumericFields()
    {
        NumericField.WireExisting(KeyIntensitySlider, KeyIntensityValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_keyintensity");
        NumericField.WireExisting(KeyAzimuthSlider, KeyAzimuthValue, v => v.ToString("0", Loc.Culture) + "°", "SceneValue_keyazimuth");
        NumericField.WireExisting(KeyElevationSlider, KeyElevationValue, v => v.ToString("0", Loc.Culture) + "°", "SceneValue_keyelevation");
        NumericField.WireExisting(FillIntensitySlider, FillIntensityValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_fillintensity");
        NumericField.WireExisting(RimIntensitySlider, RimIntensityValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_rimintensity");
        NumericField.WireExisting(AmbientSlider, AmbientValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_ambient");
        NumericField.WireExisting(EnvSlider, EnvValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_env");
        NumericField.WireExisting(EnvRotationSlider, EnvRotationValue, v => v.ToString("0", Loc.Culture) + "°", "SceneValue_envrotation");
        NumericField.WireExisting(EnvBackgroundSlider, EnvBackgroundValue, v => v.ToString("0.00", Loc.Culture), "SceneValue_envbackground");
        NumericField.WireExisting(FovSlider, FovValue, v => v.ToString("0", Loc.Culture) + "°", "SceneValue_fov");
    }

    private void UpdateSceneValueLabels()
    {
        if (KeyIntensityValue == null) return;
        var c = Loc.Culture;
        KeyIntensityValue.Text = _sceneSettings.KeyIntensity.ToString("0.00", c);
        KeyAzimuthValue.Text = _sceneSettings.KeyAzimuthDeg.ToString("0", c) + "°";
        KeyElevationValue.Text = _sceneSettings.KeyElevationDeg.ToString("0", c) + "°";
        FillIntensityValue.Text = _sceneSettings.FillIntensity.ToString("0.00", c);
        RimIntensityValue.Text = _sceneSettings.RimIntensity.ToString("0.00", c);
        AmbientValue.Text = _sceneSettings.AmbientIntensity.ToString("0.00", c);
        EnvValue.Text = _sceneSettings.EnvironmentIntensity.ToString("0.00", c);
        FovValue.Text = _fovDeg.ToString("0", c) + "°";
        EnvRotationValue.Text = _sceneSettings.EnvironmentRotationDeg.ToString("0", c) + "°";
        EnvBackgroundValue.Text = _sceneSettings.EnvironmentBackground.ToString("0.00", c);
    }

    private void OnSceneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingInspector || _viewportA == null) return;
        if (_azimuthAnimating && ReferenceEquals(sender, KeyAzimuthSlider)) SetAzimuthAnimating(false);
        var s = _sceneSettings;
        s.KeyIntensity = (float)KeyIntensitySlider.Value;
        s.KeyAzimuthDeg = (float)KeyAzimuthSlider.Value;
        s.KeyElevationDeg = (float)KeyElevationSlider.Value;
        s.FillIntensity = (float)FillIntensitySlider.Value;
        s.RimIntensity = (float)RimIntensitySlider.Value;
        s.AmbientIntensity = (float)AmbientSlider.Value;
        s.EnvironmentIntensity = (float)EnvSlider.Value;
        s.EnvironmentRotationDeg = (float)EnvRotationSlider.Value;
        s.EnvironmentBackground = (float)EnvBackgroundSlider.Value;
        _fovDeg = (float)FovSlider.Value;
        _viewportA.FieldOfViewDeg = _fovDeg;
        _viewportB.FieldOfViewDeg = _fovDeg;
        UpdateSceneValueLabels();
        MarkDirtyAll();
    }

    // ------------------------------------------------------------------ Model inspector: animation

    private void RefreshModelTab(ModelScene scene)
    {
        bool hasPlayable = scene.HasPlayableAnimations;
        AnimationControls.Visibility = hasPlayable ? Visibility.Visible : Visibility.Collapsed;
        NoAnimationsText.Visibility = hasPlayable ? Visibility.Collapsed : Visibility.Visible;
        NoAnimationsText.Text = Loc.T("insp.model.anim.none");
        LoopText.Text = Loc.T("insp.model.anim.loop");
        LoopCheck.IsChecked = _loop;
        OnionSkinText.Text = Loc.T("insp.model.anim.onion");
        OnionSkinCheck.IsChecked = _settings.OnionSkinEnabled;
        OnionSkinCheck.ToolTip = Loc.T("insp.model.anim.onion.tip");
        UpdateOnionInspectorUi();

        _updatingAnimationList = true;
        try
        {
            AnimationList.Items.Clear();
            if (hasPlayable)
            {
                for (int i = 0; i < scene.Animations.Count; i++)
                {
                    string name = string.IsNullOrWhiteSpace(scene.Animations[i].Name)
                        ? Loc.F("insp.model.anim.default", i + 1)
                        : scene.Animations[i].Name;
                    AnimationList.Items.Add(name);
                }

                int slot = CurrentSlot;
                int sel = _selectedAnim[slot];
                if (sel < 0 || sel >= scene.Animations.Count || !scene.Animations[sel].Playable)
                {
                    sel = scene.Animations.FindIndex(a => a.Playable);
                    _selectedAnim[slot] = sel;
                    CurrentViewport.SelectAnimation(sel);
                }
                AnimationList.SelectedIndex = sel;
            }
        }
        finally
        {
            _updatingAnimationList = false;
        }

        UpdatePlaybackUi();
        SyncModelShadingUi();
        SyncShaderTweaksUi();
        SyncModelSectionsUi();
        RefreshShapeKeys(scene);
        RefreshScaleUi(scene);
    }

    // ------------------------------------------------------------------ Model tab: collapsible groups

    private void OnModelSectionHeaderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string section }) return;
        switch (section)
        {
            case "animation": _animationExpanded = !_animationExpanded; break;
            case "shading": _modelShadingExpanded = !_modelShadingExpanded; break;
            case "shapekeys": _shapeKeysExpanded = !_shapeKeysExpanded; break;
            case "scale": _scaleExpanded = !_scaleExpanded; break;
        }
        SyncModelSectionsUi();
        ViewportHost.LogDiag($"model-section {section}={(_animationExpanded && section == "animation" || _modelShadingExpanded && section == "shading" || _shapeKeysExpanded && section == "shapekeys" || _scaleExpanded && section == "scale")}");
    }

    private void SyncModelSectionsUi()
    {
        if (AnimationCard == null) return;
        SetModelSection(AnimationChevron, AnimationCard, _animationExpanded);
        SetModelSection(ModelShadingChevron, ModelShadingCard, _modelShadingExpanded);
        SetModelSection(ShapeKeysChevron, ShapeKeysCard, _shapeKeysExpanded);
        SetModelSection(ScaleChevron, ScaleCard, _scaleExpanded);
    }

    private static void SetModelSection(TextBlock chevron, FrameworkElement content, bool expanded)
    {
        chevron.Text = expanded ? "\uE70D" : "\uE76C";
        content.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ Model tab: shape keys

    private void RefreshShapeKeys(ModelScene? scene)
    {
        if (ShapeKeysPanel == null) return;
        ShapeKeysPanel.Children.Clear();
        int total = 0;
        if (scene != null)
        {
            for (int mi = 0; mi < scene.Meshes.Count; mi++)
            {
                var mesh = scene.Meshes[mi];
                for (int ti = 0; ti < mesh.MorphTargets.Count; ti++)
                {
                    total++;
                    int meshIndex = mi, targetIndex = ti;
                    var target = mesh.MorphTargets[ti];
                    if (mesh.MorphWeights.Length != mesh.MorphTargets.Count) mesh.MorphWeights = new float[mesh.MorphTargets.Count];

                    var row = new Grid { Margin = new Thickness(0, 3, 0, 4) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });

                    bool modifiesMesh = mesh.MorphTargetModifiesMesh(ti);
                    string shapeTip = modifiesMesh
                        ? $"{mesh.Name} · {target.Name}"
                        : Loc.T("insp.model.shapekeys.noeffect.tip");

                    var label = new TextBlock
                    {
                        Text = target.Name,
                        Style = (Style)FindResource("SliderLabel"),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        ToolTip = shapeTip
                    };
                    if (!modifiesMesh) label.Foreground = (Brush)FindResource("DangerBrush");
                    row.Children.Add(label);

                    var valueText = new TextBlock
                    {
                        Text = Math.Clamp(mesh.MorphWeights[ti], 0f, 1f).ToString("0.00", Loc.Culture),
                        Style = (Style)FindResource("SliderValue")
                    };
                    if (!modifiesMesh) valueText.Foreground = (Brush)FindResource("DangerBrush");
                    Grid.SetColumn(valueText, 2);
                    row.Children.Add(valueText);

                    var slider = new Slider
                    {
                        Style = (Style)FindResource("SliderStyle"),
                        Minimum = 0,
                        Maximum = 1,
                        Value = Math.Clamp(mesh.MorphWeights[ti], 0f, 1f),
                        Tag = meshIndex * 10000 + targetIndex
                    };
                    Grid.SetColumn(slider, 1);
                    if (!modifiesMesh) ToolTipService.SetToolTip(slider, shapeTip);
                    System.Windows.Automation.AutomationProperties.SetAutomationId(slider, $"ShapeKey_{meshIndex}_{targetIndex}");
                    string shapeName = target.Name;
                    slider.ValueChanged += (_, args) =>
                    {
                        float w = (float)args.NewValue;
                        valueText.Text = w.ToString("0.00", Loc.Culture);
                        CurrentViewport.SetMorphWeight(meshIndex, targetIndex, w);
                        _modelHistory.Observe(CurrentScene);
                        ViewportHost.LogDiag($"shapekey mesh={meshIndex} target={targetIndex} name={shapeName} weight={w:0.###}");
                    };
                    row.Children.Add(slider);
                    ShapeKeysPanel.Children.Add(row);
                }
            }
        }
        bool has = total > 0;
        ShapeKeysPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        NoShapeKeysText.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        ShapeKeysHintText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ Key light: animated azimuth

    private void OnAzimuthAnimateClick(object sender, RoutedEventArgs e)
    {
        SetAzimuthAnimating(!_azimuthAnimating);
    }

    private void SetAzimuthAnimating(bool enabled)
    {
        _azimuthAnimating = enabled;
        if (KeyAzimuthAnimateIcon != null) KeyAzimuthAnimateIcon.Foreground = (Brush)FindResource(enabled ? "AccentHoverBrush" : "TextDimBrush");
        if (KeyAzimuthAnimateRotate != null)
        {
            if (enabled)
            {
                var spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4))
                {
                    RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
                };
                KeyAzimuthAnimateRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
            else
            {
                KeyAzimuthAnimateRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                KeyAzimuthAnimateRotate.Angle = 0;
            }
        }
        if (enabled)
        {
            _lastAzimuthTicks = Stopwatch.GetTimestamp();
            _azimuthAnimTimer?.Start();
        }
        else
        {
            _azimuthAnimTimer?.Stop();
        }
        ToolTipService.SetToolTip(KeyAzimuthAnimateButton, Loc.T(enabled ? "insp.scene.azimuth.anim.off" : "insp.scene.azimuth.anim.on"));
        ViewportHost.LogDiag($"azimuth-animate={(enabled ? "on" : "off")}");
    }

    private void OnAzimuthAnimTick(object? sender, EventArgs e)
    {
        if (!_azimuthAnimating) { _azimuthAnimTimer?.Stop(); return; }
        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastAzimuthTicks) / (double)Stopwatch.Frequency;
        _lastAzimuthTicks = now;
        if (dt < 0) dt = 0;
        if (dt > 0.1) dt = 0.1;
        float az = _sceneSettings.KeyAzimuthDeg + (float)(dt * 45.0);
        while (az > 180f) az -= 360f;
        while (az < -180f) az += 360f;
        _sceneSettings.KeyAzimuthDeg = az;
        _updatingInspector = true;
        try { KeyAzimuthSlider.Value = Math.Clamp(az, -180, 180); }
        finally { _updatingInspector = false; }
        UpdateSceneValueLabels();
        MarkDirtyAll();
    }

    private void OnAnimationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAnimationList || _updatingInspector) return;
        var scene = CurrentScene;
        int index = AnimationList.SelectedIndex;
        if (scene == null || index < 0 || index >= scene.Animations.Count) return;

        int slot = CurrentSlot;
        _selectedAnim[slot] = index;
        var vp = CurrentViewport;
        vp.SelectAnimation(index);
        UpdatePlaybackUi();
        UpdateUiTimerState();
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => TogglePlayPause();

    private void TogglePlayPause()
    {
        var scene = CurrentScene;
        int slot = CurrentSlot;
        int idx = _selectedAnim[slot];
        if (scene == null || idx < 0 || idx >= scene.Animations.Count || !scene.Animations[idx].Playable) return;
        var vp = CurrentViewport;
        if (vp.IsAnimationPlaying) vp.PauseAnimation();
        else vp.PlayAnimation();
        if (_compareMode && _syncAnim)
        {
            var other = ReferenceEquals(vp, _viewportA) ? _viewportB : _viewportA;
            int otherSlot = ReferenceEquals(vp, _viewportA) ? 1 : 0;
            int otherIdx = _selectedAnim[otherSlot];
            var otherScene = _scenes[otherSlot];
            if (other.HasScene && otherScene != null && otherIdx >= 0 && otherIdx < otherScene.Animations.Count && otherScene.Animations[otherIdx].Playable)
            {
                if (vp.IsAnimationPlaying)
                {
                    other.PlayAnimation();
                    other.SetAnimationTime(vp.AnimationTime);
                }
                else other.PauseAnimation();
            }
        }
        UpdatePlaybackUi();
        UpdateUiTimerState();
    }

    private void OnSpeedClick(object sender, RoutedEventArgs e) => ChangePlaybackSpeed(1, wrap: true);

    private void ChangePlaybackSpeed(int direction, bool wrap = false)
    {
        int slot = CurrentSlot;
        double current = _playbackSpeeds[slot];
        int index = 0;
        double best = double.MaxValue;
        for (int i = 0; i < PlaybackSpeedCycle.Length; i++)
        {
            double d = Math.Abs(PlaybackSpeedCycle[i] - current);
            if (d < best) { best = d; index = i; }
        }
        int next = index + Math.Sign(direction);
        if (wrap)
        {
            if (next < 0) next = PlaybackSpeedCycle.Length - 1;
            else if (next >= PlaybackSpeedCycle.Length) next = 0;
        }
        else next = Math.Clamp(next, 0, PlaybackSpeedCycle.Length - 1);
        double value = PlaybackSpeedCycle[next];
        _playbackSpeeds[slot] = value;
        CurrentViewport.PlaybackSpeed = value;
        if (_compareMode && _syncAnim)
        {
            int otherSlot = 1 - slot;
            _playbackSpeeds[otherSlot] = value;
            (slot == 0 ? _viewportB : _viewportA).PlaybackSpeed = value;
        }
        if (SpeedText != null) SpeedText.Text = FormatSpeed(value);
        ViewportHost.LogDiag($"anim-speed={value:0.##} playing={CurrentViewport.IsAnimationPlaying}");
    }

    private void OnPrevFrameClick(object sender, RoutedEventArgs e) => StepAnimation(-1);
    private void OnNextFrameClick(object sender, RoutedEventArgs e) => StepAnimation(1);

    private bool HandleAnimationArrow(int direction)
    {
        var scene = CurrentScene;
        int idx = _selectedAnim[CurrentSlot];
        if (scene == null || idx < 0 || idx >= scene.Animations.Count || !scene.Animations[idx].Playable) return false;
        if (CurrentViewport.IsAnimationPlaying) ChangePlaybackSpeed(direction);
        else StepAnimation(direction);
        return true;
    }

    private void StepAnimation(int direction)
    {
        var scene = CurrentScene;
        int idx = _selectedAnim[CurrentSlot];
        if (scene == null || idx < 0 || idx >= scene.Animations.Count || !scene.Animations[idx].Playable) return;
        var vp = CurrentViewport;
        if (vp.IsAnimationPlaying) vp.PauseAnimation();
        vp.StepAnimationFrame(direction);
        if (_compareMode && _syncAnim)
        {
            var other = ReferenceEquals(vp, _viewportA) ? _viewportB : _viewportA;
            other.PauseAnimation();
            SyncOtherPlaybackTime(vp.AnimationTime);
        }
        UpdatePlaybackUi();
        UpdateUiTimerState();
        ViewportHost.LogDiag($"anim-step dir={direction} t={vp.AnimationTime:0.000} playing={vp.IsAnimationPlaying}");
    }

    private void OnLoopClick(object sender, RoutedEventArgs e)
    {
        _loop = LoopCheck.IsChecked == true;
        _viewportA.Loop = _loop;
        _viewportB.Loop = _loop;
    }

    private void OnOnionSkinClick(object sender, RoutedEventArgs e)
    {
        _settings.OnionSkinEnabled = OnionSkinCheck.IsChecked == true;
        _settings.Save();
        ApplyOnionSettings();
        MarkDirtyAll();
    }

    private void OnViewportFrameRendered(ViewportHost vp)
    {
        // Keep the timeline ghost guides in step with every rendered animation frame.
        if (!vp.IsAnimationPlaying || !ReferenceEquals(vp, CurrentViewport)) return;
        RefreshOnionTimelineMarks();
    }

    /// <summary>Recomputes the ghost guides below the timeline for the current viewport frame.</summary>
    private void RefreshOnionTimelineMarks()
    {
        if (OnionTimelineMarks == null || _viewportA == null) return;
        var scene = CurrentScene;
        int slot = CurrentSlot;
        int idx = _selectedAnim[slot];
        var anim = scene != null && idx >= 0 && idx < scene.Animations.Count ? scene.Animations[idx] : null;
        var vp = CurrentViewport;
        bool playable = anim != null && anim.Playable;
        double t = playable ? Math.Clamp(vp.AnimationTime, 0, anim!.Duration) : 0;
        UpdateOnionTimelineMarks(playable ? anim!.Duration : 0, playable ? anim!.TicksPerSecond : 30, t, vp.IsAnimationPlaying);
    }

    private void ApplyOnionSettings()
    {
        _sceneSettings.OnionSkinEnabled = _settings.OnionSkinEnabled;
        _sceneSettings.OnionSkinPastColor = ParseHexColor(_settings.OnionSkinPastColor);
        _sceneSettings.OnionSkinFutureColor = ParseHexColor(_settings.OnionSkinFutureColor);
        _sceneSettings.OnionSkinOpacity = (float)Math.Clamp(_settings.OnionSkinOpacity, 0.05, 1.0);
        _sceneSettings.OnionSkinFrames = Math.Clamp(_settings.OnionSkinFrames, 1, 5);
        _sceneSettings.OnionSkinOffsetFrames = Math.Clamp(_settings.OnionSkinOffsetFrames, 1, 20);
        _sceneSettings.OnionSkinOffsetUnit = _settings.OnionSkinOffsetUnit == "seconds" ? "seconds" : "frames";
        _sceneSettings.OnionSkinOffsetSeconds = (float)Math.Clamp(_settings.OnionSkinOffsetSeconds, 0.01, 5.0);
        _sceneSettings.OnionSkinOffsetDistance = (float)Math.Clamp(_settings.OnionSkinOffsetDistance, 0.0, 1.5);
        _sceneSettings.OnionSkinHideWhenLooping = _settings.OnionSkinHideWhenLooping;
        _sceneSettings.OnionSkinOnlyWhenPaused = _settings.OnionSkinOnlyWhenPaused;
        _sceneSettings.OnionSkinReferenceEnabled = _settings.OnionReferenceEnabled;
        _sceneSettings.OnionSkinReferenceTime = Math.Max(0, _settings.OnionReferenceTime);
        _sceneSettings.OnionSkinReferenceColor = ParseHexColor(_settings.OnionReferenceColor);
        _sceneSettings.OnionSkinSilhouette = _settings.OnionSilhouette;
        var scene = CurrentScene;
        if (scene != null) OnionProfileStore.Save(scene, SnapshotOnionSettings());
        UpdateOnionInspectorUi();
        RefreshOnionTimelineMarks();
    }

    private bool _updatingOnionInspector;

    private void UpdateOnionInspectorUi()
    {
        if (OnionSkinOptions == null) return;
        OnionSkinOptions.Visibility = _settings.OnionSkinEnabled ? Visibility.Visible : Visibility.Collapsed;
        _updatingOnionInspector = true;
        try
        {
            int frames = Math.Clamp(_settings.OnionSkinFrames, 1, 5);
            int spacing = Math.Clamp(_settings.OnionSkinOffsetFrames, 1, 20);
            double seconds = Math.Clamp(_settings.OnionSkinOffsetSeconds, 0.01, 5.0);
            double distance = Math.Clamp(_settings.OnionSkinOffsetDistance, 0.0, 1.5);
            bool useSeconds = _settings.OnionSkinOffsetUnit == "seconds";
            OnionFramesSlider.Value = frames;
            OnionFramesValue.Text = frames.ToString();
            OnionSpacingFramesSlider.Value = spacing;
            OnionSpacingFramesValue.Text = spacing.ToString();
            OnionSpacingSecondsSlider.Value = seconds;
            OnionSpacingSecondsValue.Text = seconds.ToString("0.00", Loc.Culture) + " s";
            OnionSpacingDistanceSlider.Value = distance;
            OnionSpacingDistanceValue.Text = distance.ToString("0.00", Loc.Culture);
            OnionUnitFramesButton.IsChecked = !useSeconds;
            OnionUnitSecondsButton.IsChecked = useSeconds;
            OnionSpacingFramesSlider.IsEnabled = !useSeconds;
            OnionSpacingSecondsSlider.IsEnabled = useSeconds;
            OnionSpacingFramesSlider.Opacity = useSeconds ? 0.4 : 1.0;
            OnionSpacingSecondsSlider.Opacity = useSeconds ? 1.0 : 0.4;
            if (OnionReferenceCheck != null)
            {
                OnionReferenceCheck.IsChecked = _settings.OnionReferenceEnabled;
                OnionSilhouetteCheck.IsChecked = _settings.OnionSilhouette;
                OnionPinButton.IsEnabled = CurrentScene != null;
                OnionReferenceCheck.ToolTip = Loc.Tip("insp.model.anim.onion.reference");
                OnionPinButton.ToolTip = Loc.T("insp.model.anim.onion.pin.tip");
                OnionSilhouetteCheck.ToolTip = Loc.T("insp.model.anim.onion.silhouette.tip");
            }
        }
        finally { _updatingOnionInspector = false; }
    }

    private void OnOnionReferenceClick(object sender, RoutedEventArgs e)
    {
        if (_settings == null || OnionReferenceCheck == null || OnionSilhouetteCheck == null) return;
        _settings.OnionReferenceEnabled = OnionReferenceCheck.IsChecked == true;
        _settings.OnionSilhouette = OnionSilhouetteCheck.IsChecked == true;
        ApplyOnionSettings();
        _settings.Save();
        MarkDirtyAll();
    }

    private void OnPinOnionReferenceClick(object sender, RoutedEventArgs e)
    {
        if (_viewportA == null) return;
        var vp = _compareMode ? CurrentViewport : _viewportA;
        double t = vp.AnimationTime;
        _settings.OnionReferenceTime = Math.Max(0, t);
        _settings.OnionReferenceEnabled = true;
        _settings.OnionSkinEnabled = true;
        if (OnionSkinCheck != null) OnionSkinCheck.IsChecked = true;
        ApplyOnionSettings();
        UpdateOnionInspectorUi();
        _settings.Save();
        MarkDirtyAll();
        ShowToast(Loc.F("toast.onion.pinned", FormatTime(t)));
        ViewportHost.LogDiag($"onion-reference-pinned t={t:0.000}");
    }

    private void OnOnionInspectorSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingOnionInspector || _settings == null || _viewportA == null || _viewportB == null
            || OnionFramesSlider == null || OnionSpacingFramesSlider == null
            || OnionSpacingSecondsSlider == null || OnionSpacingDistanceSlider == null || OnionFramesValue == null || OnionSpacingFramesValue == null || OnionSpacingSecondsValue == null || OnionSpacingDistanceValue == null) return;
        int frames = Math.Clamp((int)Math.Round(OnionFramesSlider.Value), 1, 5);
        int spacing = Math.Clamp((int)Math.Round(OnionSpacingFramesSlider.Value), 1, 20);
        double seconds = Math.Clamp(OnionSpacingSecondsSlider.Value, 0.01, 5.0);
        double distance = Math.Clamp(OnionSpacingDistanceSlider.Value, 0.0, 1.5);
        _settings.OnionSkinFrames = frames;
        _settings.OnionSkinOffsetFrames = spacing;
        _settings.OnionSkinOffsetSeconds = seconds;
        _settings.OnionSkinOffsetDistance = distance;
        OnionFramesValue.Text = frames.ToString();
        OnionSpacingFramesValue.Text = spacing.ToString();
        OnionSpacingSecondsValue.Text = seconds.ToString("0.00", Loc.Culture) + " s";
        OnionSpacingDistanceValue.Text = distance.ToString("0.00", Loc.Culture);
        ApplyOnionSettings();
        MarkDirtyAll();
    }

    private void OnOnionUnitClick(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _viewportA == null || _viewportB == null || OnionUnitSecondsButton == null) return;
        if (_updatingOnionInspector) return;
        // Use the clicked button: the two toggle buttons are independent, so reading the other
        // button's IsChecked after the click gave the wrong unit.
        _settings.OnionSkinOffsetUnit = ReferenceEquals(sender, OnionUnitSecondsButton) ? "seconds" : "frames";
        _settings.Save();
        ApplyOnionSettings();
        MarkDirtyAll();
        UpdateOnionInspectorUi();
    }

    private OnionSettingsSnapshot SnapshotOnionSettings() => new()
    {
        Enabled = _settings.OnionSkinEnabled,
        PastColor = _settings.OnionSkinPastColor,
        FutureColor = _settings.OnionSkinFutureColor,
        Opacity = _settings.OnionSkinOpacity,
        Frames = Math.Clamp(_settings.OnionSkinFrames, 1, 5),
        OffsetFrames = Math.Clamp(_settings.OnionSkinOffsetFrames, 1, 20),
        OffsetUnit = _settings.OnionSkinOffsetUnit == "seconds" ? "seconds" : "frames",
        OffsetSeconds = Math.Clamp(_settings.OnionSkinOffsetSeconds, 0.01, 5.0),
        OffsetDistance = Math.Clamp(_settings.OnionSkinOffsetDistance, 0.0, 1.5),
        OnlyWhenPaused = _settings.OnionSkinOnlyWhenPaused,
        HideWhenLooping = _settings.OnionSkinHideWhenLooping,
        ReferenceEnabled = _settings.OnionReferenceEnabled,
        ReferenceTime = _settings.OnionReferenceTime,
        ReferenceColor = _settings.OnionReferenceColor,
        Silhouette = _settings.OnionSilhouette
    };

    private void ApplyOnionProfileToSettings(OnionSettingsSnapshot p)
    {
        _settings.OnionSkinEnabled = p.Enabled;
        _settings.OnionSkinPastColor = p.PastColor;
        _settings.OnionSkinFutureColor = p.FutureColor;
        _settings.OnionSkinOpacity = Math.Clamp(p.Opacity, 0.05, 1.0);
        _settings.OnionSkinFrames = Math.Clamp(p.Frames, 1, 5);
        _settings.OnionSkinOffsetFrames = Math.Clamp(p.OffsetFrames, 1, 20);
        _settings.OnionSkinOffsetUnit = p.OffsetUnit == "seconds" ? "seconds" : "frames";
        _settings.OnionSkinOffsetSeconds = Math.Clamp(p.OffsetSeconds, 0.01, 5.0);
        _settings.OnionSkinOffsetDistance = Math.Clamp(p.OffsetDistance, 0.0, 1.5);
        _settings.OnionSkinOnlyWhenPaused = p.OnlyWhenPaused;
        _settings.OnionSkinHideWhenLooping = p.HideWhenLooping;
        _settings.OnionReferenceEnabled = p.ReferenceEnabled;
        _settings.OnionReferenceTime = Math.Max(0, p.ReferenceTime);
        if (!string.IsNullOrWhiteSpace(p.ReferenceColor)) _settings.OnionReferenceColor = p.ReferenceColor;
        _settings.OnionSilhouette = p.Silhouette;
    }

    private void UndoModelEdit()
    {
        var scene = CurrentScene;
        if (scene == null) return;
        if (_modelHistory.Undo(scene) == null) return;
        AfterModelRestore(scene);
        ViewportHost.LogDiag("model-undo");
    }

    private void RedoModelEdit()
    {
        var scene = CurrentScene;
        if (scene == null) return;
        if (_modelHistory.Redo(scene) == null) return;
        AfterModelRestore(scene);
        ViewportHost.LogDiag("model-redo");
    }

    private void AfterModelRestore(ModelScene scene)
    {
        _viewportA.RefreshCustomMaps();
        _viewportB.RefreshCustomMaps();
        _viewportA.RefreshMapScales();
        _viewportB.RefreshMapScales();
        _viewportA.RefreshObjectShaders();
        _viewportB.RefreshObjectShaders();
        _viewportA.RefreshMorphs();
        _viewportB.RefreshMorphs();
        _viewportA.InvalidateVisibility();
        _viewportB.InvalidateVisibility();
        RefreshShapeKeys(scene);
        BuildTree(scene);
        SyncModelShadingUi();
        MarkDirtyAll();
    }

    /// <summary>Folder for the off-screen snapshots of --ui-test: --ui-test-shots &lt;dir&gt;, or a temp folder.</summary>
    private static string ResolveUiTestShotsDir()
    {
        var args = Environment.GetCommandLineArgs();
        bool uiTest = false;
        string? dir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--ui-test", StringComparison.OrdinalIgnoreCase)) uiTest = true;
            else if (string.Equals(args[i], "--ui-test-shots", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) dir = args[++i];
        }
        if (!string.IsNullOrWhiteSpace(dir)) return dir!;
        return uiTest ? Path.Combine(Path.GetTempPath(), "chowme-ui-shots") : "";
    }

    /// <summary>Optional model path for the hidden UI tests: --ui-test-model &lt;path&gt;. Lets the same tests run on
    /// a real rig (ModeloFinal.fbx, T-Pose.fbx) to check every bone and limb after a change.</summary>
    private static string? ResolveUiTestModelArg()
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--ui-test-model", StringComparison.OrdinalIgnoreCase) && File.Exists(args[i + 1]))
                return args[i + 1];
        return null;
    }

    /// <summary>Automated UI smoke tests started with --ui-test: drives toolbar toggles and shortcuts, then exits with a result code.</summary>
    private async System.Threading.Tasks.Task RunUiAutomationTestsAsync()
    {
        var results = new List<string>();
        string testFile = Path.Combine(Path.GetTempPath(), "chowme-ui-test.txt");
        string shotsDir = _uiTestShotsDir;
        if (!string.IsNullOrEmpty(shotsDir))
        {
            try
            {
                if (Directory.Exists(shotsDir)) Directory.Delete(shotsDir, true);
                Directory.CreateDirectory(shotsDir);
            }
            catch { /* the snapshot folder is best effort */ }
        }
        void Check(string name, bool ok, string detail = "")
        {
            string line = (ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " " + detail);
            results.Add(line);
            try { File.AppendAllText(testFile, line + Environment.NewLine); } catch { /* best effort */ }
        }
        void SaveMainShot(string fileName, bool withB = false)
        {
            if (string.IsNullOrEmpty(shotsDir)) return;
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            try
            {
                var overlays = new List<(FrameworkElement, string)>();
                string shotA = Path.Combine(shotsDir, baseName + "-viewport-a.png");
                _viewportA.SaveScreenshot(shotA);
                overlays.Add((_viewportA, shotA));
                if (withB && _compareMode)
                {
                    string shotB = Path.Combine(shotsDir, baseName + "-viewport-b.png");
                    _viewportB.SaveScreenshot(shotB);
                    overlays.Add((_viewportB, shotB));
                }
                bool ok = OffscreenCapture.TrySave(RootGrid, Background, Path.Combine(shotsDir, fileName), overlays.ToArray());
                Check("shot-" + baseName, ok, ok ? "" : "off-screen snapshot failed");
            }
            catch (Exception ex)
            {
                Check("shot-" + baseName, false, ex.GetType().Name + ": " + ex.Message);
            }
        }
        try
        {
            await System.Threading.Tasks.Task.Delay(500);
            bool grid0 = _sceneSettings.ShowGrid;
            GridToggle.IsChecked = !grid0;
            OnGridToggleClick(GridToggle, new RoutedEventArgs());
            Check("grid-toggle", _sceneSettings.ShowGrid == !grid0);
            GridToggle.IsChecked = grid0;
            OnGridToggleClick(GridToggle, new RoutedEventArgs());

            bool wire0 = _sceneSettings.Wireframe;
            WireToggle.IsChecked = !wire0;
            OnWireToggleClick(WireToggle, new RoutedEventArgs());
            Check("wire-toggle", _sceneSettings.Wireframe == !wire0);
            WireToggle.IsChecked = wire0;
            OnWireToggleClick(WireToggle, new RoutedEventArgs());

            bool shadows0 = _sceneSettings.Shadows;
            ShadowToggle.IsChecked = !shadows0;
            OnShadowToggleClick(ShadowToggle, new RoutedEventArgs());
            Check("shadows-toggle", _sceneSettings.Shadows == !shadows0);
            ShadowToggle.IsChecked = shadows0;
            OnShadowToggleClick(ShadowToggle, new RoutedEventArgs());

            OrthoToggle.IsChecked = true;
            OnOrthoToggleClick(OrthoToggle, new RoutedEventArgs());
            Check("ortho-on", _viewportA.IsOrthographic && _viewportB.IsOrthographic);
            OrthoToggle.IsChecked = false;
            OnOrthoToggleClick(OrthoToggle, new RoutedEventArgs());
            Check("ortho-off", !_viewportA.IsOrthographic && !_viewportB.IsOrthographic);

            FlyToggle.IsChecked = true;
            OnFlyToggleClick(FlyToggle, new RoutedEventArgs());
            Check("fly-on", _viewportA.IsFlyMode && _viewportB.IsFlyMode && !_viewportA.IsOrthographic);
            FlyToggle.IsChecked = false;
            OnFlyToggleClick(FlyToggle, new RoutedEventArgs());
            Check("fly-off", !_viewportA.IsFlyMode && !_viewportB.IsFlyMode);

            bool onion0 = _settings.OnionSkinEnabled;
            OnionSkinCheck.IsChecked = !onion0;
            OnOnionSkinClick(OnionSkinCheck, new RoutedEventArgs());
            Check("onion-toggle-sync", _settings.OnionSkinEnabled == !onion0 && _sceneSettings.OnionSkinEnabled == !onion0);
            OnionSkinCheck.IsChecked = onion0;
            OnOnionSkinClick(OnionSkinCheck, new RoutedEventArgs());

            bool flyShortcut = ExecuteShortcutAction("view.fly");
            Check("shortcut-view-fly", flyShortcut && FlyToggle.IsChecked == true);
            ExecuteShortcutAction("view.fly");
            Check("shortcut-view-fly-off", FlyToggle.IsChecked == false);

            // New settings sliders and options (driven through the real Settings window controls).
            var settingsWindow = new SettingsWindow(_settings, _sceneSettings, null);
            Check("settings-window-build", settingsWindow != null);
            // Onion skin controls moved to the Model inspector and shown only when onion skin is on.
            bool onionOn0 = _settings.OnionSkinEnabled;
            double onionFrames0 = _settings.OnionSkinFrames;
            int onionSpacing0 = _settings.OnionSkinOffsetFrames;
            double onionSpacingSec0 = _settings.OnionSkinOffsetSeconds;
            string onionUnit0 = _settings.OnionSkinOffsetUnit;
            OnionSkinCheck.IsChecked = true;
            OnOnionSkinClick(OnionSkinCheck, new RoutedEventArgs());
            Check("inspector-onion-panel-visible", OnionSkinOptions.Visibility == Visibility.Visible);
            OnionFramesSlider.Value = 4;
            Check("inspector-onion-frames-slider", _settings.OnionSkinFrames == 4);
            OnionSpacingFramesSlider.Value = 20;
            Check("inspector-onion-spacing-frames-max", _settings.OnionSkinOffsetFrames == 20);
            OnionSpacingSecondsSlider.Value = 5.0;
            Check("inspector-onion-spacing-seconds-max", Math.Abs(_settings.OnionSkinOffsetSeconds - 5.0) < 1e-6);
            OnionUnitSecondsButton.IsChecked = true;
            OnionUnitSecondsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("inspector-onion-unit-seconds", _settings.OnionSkinOffsetUnit == "seconds");
            OnionSpacingFramesSlider.IsEnabled = true;
            OnionFramesSlider.Value = onionFrames0;
            OnionSpacingFramesSlider.Value = onionSpacing0;
            OnionSpacingSecondsSlider.Value = onionSpacingSec0;
            _settings.OnionSkinOffsetUnit = onionUnit0;
            UpdateOnionInspectorUi();
            OnionSkinCheck.IsChecked = onionOn0;
            OnOnionSkinClick(OnionSkinCheck, new RoutedEventArgs());
            Check("inspector-onion-panel-follows-toggle", (OnionSkinOptions.Visibility == Visibility.Visible) == onionOn0);

            var flyLookSlider = settingsWindow.FindByAutomationId<Slider>("FlyMouseSensitivitySlider");
            double flyLook0 = _settings.FlyLookSensitivity;
            if (flyLookSlider != null) flyLookSlider.Value = 0.75;
            Check("settings-fly-look-slider", flyLookSlider != null && Math.Abs(_settings.FlyLookSensitivity - 0.75) < 1e-6);
            if (flyLookSlider != null) flyLookSlider.Value = flyLook0;

            var flyInvertCheck = settingsWindow.FindByAutomationId<CheckBox>("settings.fly.inverty");
            bool flyInvert0 = _settings.FlyInvertY;
            if (flyInvertCheck != null) { flyInvertCheck.IsChecked = !flyInvert0; flyInvertCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("settings-fly-invert-y", flyInvertCheck != null && _settings.FlyInvertY == !flyInvert0);
            if (flyInvertCheck != null) { flyInvertCheck.IsChecked = flyInvert0; flyInvertCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

            var flySmoothCheck = settingsWindow.FindByAutomationId<CheckBox>("settings.fly.smooth");
            bool flySmooth0 = _settings.FlySmoothing;
            if (flySmoothCheck != null) { flySmoothCheck.IsChecked = !flySmooth0; flySmoothCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("settings-fly-smoothing", flySmoothCheck != null && _settings.FlySmoothing == !flySmooth0);
            if (flySmoothCheck != null) { flySmoothCheck.IsChecked = flySmooth0; flySmoothCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

            var onionLoopCheck = settingsWindow.FindByAutomationId<CheckBox>("settings.onion.hideloop");
            bool onionLoop0 = _settings.OnionSkinHideWhenLooping;
            if (onionLoopCheck != null) { onionLoopCheck.IsChecked = !onionLoop0; onionLoopCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("settings-onion-hide-loop", onionLoopCheck != null && _settings.OnionSkinHideWhenLooping == !onionLoop0);
            if (onionLoopCheck != null) { onionLoopCheck.IsChecked = onionLoop0; onionLoopCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

            // Quality profiles, including the saved user-defined profile.
            string qp0 = _settings.QualityProfile;
            bool cs0 = _settings.CustomShadows, qs0 = _settings.Shadows;
            int ct0 = _settings.CustomTessellation;
            string cc0 = _settings.CustomTextureCompression, tc0 = _settings.TextureCompression;
            _settings.QualityProfile = "custom";
            _settings.CustomShadows = false;
            _settings.CustomTessellation = 5;
            _settings.CustomTextureCompression = "bc7hq";
            ApplySettingsLive(false);
            Check("quality-custom-applied", _sceneSettings.TessellationLevel == 5 && !_sceneSettings.Shadows && _sceneSettings.TextureCompression == "bc7hq");
            var reloadedSettings = AppSettings.Load();
            Check("quality-custom-persisted", reloadedSettings.QualityProfile == "custom" && reloadedSettings.CustomTessellation == 5
                && reloadedSettings.CustomTextureCompression == "bc7hq");

            var syncMeshCheck = settingsWindow.FindByAutomationId<CheckBox>("settings.sync.mesh");
            var syncCameraCheck = settingsWindow.FindByAutomationId<CheckBox>("settings.sync.camera");
            Check("settings-sync-options", syncMeshCheck != null && syncCameraCheck != null);
            _settings.QualityProfile = "fast";
            ApplySettingsLive(false);
            Check("quality-fast-applied", _sceneSettings.TessellationLevel == 1 && !_sceneSettings.Shadows && _sceneSettings.TextureCompression == "bc7");
            _settings.QualityProfile = "high";
            ApplySettingsLive(false);
            Check("quality-high-applied", _sceneSettings.TessellationLevel == 4 && _sceneSettings.Shadows && _sceneSettings.TextureCompression == "rgba");
            _settings.QualityProfile = qp0; _settings.CustomShadows = cs0; _settings.Shadows = qs0;
            _settings.CustomTessellation = ct0; _settings.CustomTextureCompression = cc0; _settings.TextureCompression = tc0;
            _settings.CompressTexturesBc7 = tc0 != "rgba";
            ApplySettingsLive(false);

            // Model loading, stats window, timeline and per-model onion profile. --ui-test-model <path> runs
            // the same hidden tests on a real model (for example a user rig) without changing the default.
            string? uiTestModel = ResolveUiTestModelArg();
            string modelPath = uiTestModel ?? @"E:\Chowme\tests\assets\Fox.glb";
            if (!File.Exists(modelPath)) modelPath = uiTestModel ?? @"E:\Chowme\tests\assets\RobotExpressive.glb";
            bool loaded = await LoadModelIntoSlotAsync(0, modelPath);
            Check("load-model", loaded && _viewportA.HasScene);
            await System.Threading.Tasks.Task.Delay(250);
            SaveMainShot("main-loaded.png");
            var loadedScene = _viewportA.Scene;
            if (loadedScene != null)
            {
                // Hidden editor self-tests: drive a minimized transparent AnimationEditorWindow.
                AnimationEditorWindow? testEditor = null;
                try
                {
                    var editorScene = SceneCloner.Clone(loadedScene);
                    if (editorScene.Animations.Count == 0)
                        editorScene.Animations.Add(new AnimationData { Name = "Test", Duration = 1.0, TicksPerSecond = 30, Fps = 30 });
                    var editorSession = new AnimationEditSession(editorScene, editorScene.Animations[0]) { AutoKey = AutoKeyMode.Generate };
                    testEditor = new AnimationEditorWindow(editorSession, editorScene, _renderBackend, new AppSettings(), automation: true)
                    {
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Opacity = 0,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -10000,
                        Top = -10000
                    };
                    testEditor.Show();
                    for (int wait = 0; wait < 60 && !testEditor.PreviewReady; wait++) await System.Threading.Tasks.Task.Delay(100);
                    Check("editor-preview-ready", testEditor.PreviewReady);
                    if (testEditor.PreviewReady) testEditor.RunAutomatedSelfTests((name, ok, detail) => Check(name, ok, detail));
                    if (!string.IsNullOrEmpty(shotsDir) && testEditor.PreviewReady)
                    {
                        bool shotOk = testEditor.SaveAutomationSnapshot(shotsDir, "editor");
                        Check("shot-editor", shotOk, shotOk ? "" : "off-screen snapshot failed");
                    }
                }
                catch (Exception ex)
                {
                    Check("editor-self-test-exception", false);
                    results.Add("FAIL editor-exception " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    try { testEditor?.Close(); } catch { /* test window cleanup is best effort */ }
                }
            }
            // Hidden test: right-foot Spline IK saved from an old chain that included the hip. Opening the editor
            // must keep the hip still and the right leg in its original pose.
            {
                AnimationEditorWindow? splineEditor = null;
                try
                {
                    var rigScene = new ModelScene { FileName = "RightSplineHipTest", FilePath = "RightSplineHipTest" };
                    rigScene.Nodes.Add(new NodeData { Name = "Root" });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Hips", Parent = 0, BasePosition = new Vector3(0, 100, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightUpLeg", Parent = 1, BasePosition = new Vector3(-10, 0, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightLeg", Parent = 2, BasePosition = new Vector3(0, -45, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightFoot", Parent = 3, BasePosition = new Vector3(0, -45, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftUpLeg", Parent = 1, BasePosition = new Vector3(10, 0, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftLeg", Parent = 5, BasePosition = new Vector3(0, -45, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftFoot", Parent = 6, BasePosition = new Vector3(0, -45, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightToeBase", Parent = 4, BasePosition = new Vector3(0, -2, 10) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftToeBase", Parent = 7, BasePosition = new Vector3(0, -2, 10) });
                    rigScene.Nodes[0].Children.Add(1);
                    rigScene.Nodes[1].Children.Add(2);
                    rigScene.Nodes[1].Children.Add(5);
                    rigScene.Nodes[2].Children.Add(3);
                    rigScene.Nodes[3].Children.Add(4);
                    rigScene.Nodes[5].Children.Add(6);
                    rigScene.Nodes[6].Children.Add(7);
                    rigScene.Nodes[4].Children.Add(8);
                    rigScene.Nodes[7].Children.Add(9);
                    // Spine chain for the spine handle tests (indices 10..14).
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Spine", Parent = 1, BasePosition = new Vector3(0, 10, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Spine1", Parent = 10, BasePosition = new Vector3(0, 10, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Spine2", Parent = 11, BasePosition = new Vector3(0, 10, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Neck", Parent = 12, BasePosition = new Vector3(0, 8, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:Head", Parent = 13, BasePosition = new Vector3(0, 6, 0) });
                    rigScene.Nodes[1].Children.Add(10);
                    rigScene.Nodes[10].Children.Add(11);
                    rigScene.Nodes[11].Children.Add(12);
                    rigScene.Nodes[12].Children.Add(13);
                    rigScene.Nodes[13].Children.Add(14);
                    // Arms (indices 15..22) so the limb regression matrix covers hands and elbows too.
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftShoulder", Parent = 12, BasePosition = new Vector3(4, 8, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftArm", Parent = 15, BasePosition = new Vector3(3, -2, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftForeArm", Parent = 16, BasePosition = new Vector3(0, -15, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:LeftHand", Parent = 17, BasePosition = new Vector3(0, -15, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightShoulder", Parent = 12, BasePosition = new Vector3(-4, 8, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightArm", Parent = 19, BasePosition = new Vector3(-3, -2, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightForeArm", Parent = 20, BasePosition = new Vector3(0, -15, 0) });
                    rigScene.Nodes.Add(new NodeData { Name = "mixamorig:RightHand", Parent = 21, BasePosition = new Vector3(0, -15, 0) });
                    rigScene.Nodes[12].Children.Add(15);
                    rigScene.Nodes[15].Children.Add(16);
                    rigScene.Nodes[16].Children.Add(17);
                    rigScene.Nodes[17].Children.Add(18);
                    rigScene.Nodes[12].Children.Add(19);
                    rigScene.Nodes[19].Children.Add(20);
                    rigScene.Nodes[20].Children.Add(21);
                    rigScene.Nodes[21].Children.Add(22);
                    var rigAnim = new AnimationData { Name = "RightSplineTest", Duration = 1.0, TicksPerSecond = 30, Fps = 30 };
                    // Frame 10 swings the right upper leg so the foot moves and frame sync can be checked.
                    rigAnim.Channels.Add(new AnimationChannelData
                    {
                        NodeIndex = 2,
                        RotationKeys = new[]
                        {
                            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
                            new QuaternionKeyData { Time = 10, Value = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f)) }
                        }
                    });
                    var rigSession = new AnimationEditSession(rigScene, rigAnim) { AutoKey = AutoKeyMode.Generate };
                    var staleRecord = new IkRigRecord();
                    staleRecord.Limbs.Add(new IkRigLimbRecord
                    {
                        Bone = "mixamorig:LeftFoot",
                        Target = new[] { 40f, 10f, 30f },
                        HasPole = true,
                        Pole = new[] { 50f, 60f, 40f },
                        Blend = 1f
                    });
                    staleRecord.Limbs.Add(new IkRigLimbRecord
                    {
                        Bone = "mixamorig:RightFoot",
                        Target = new[] { -40f, 10f, 30f },
                        Blend = 1f,
                        UseSpline = true,
                        SplineBones = 4,
                        SplinePoints = new[]
                        {
                            new[] { -30f, 120f, 10f },
                            new[] { -35f, 80f, 15f },
                            new[] { -25f, 40f, 20f },
                            new[] { -5f, 10f, 35f }
                        }
                    });
                    splineEditor = new AnimationEditorWindow(rigSession, rigScene, _renderBackend, new AppSettings(), automation: true, automationRig: staleRecord)
                    {
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        WindowState = WindowState.Minimized,
                        Opacity = 0,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -10000,
                        Top = -10000
                    };
                    splineEditor.Show();
                    for (int wait = 0; wait < 60 && !splineEditor.PreviewReady; wait++) await System.Threading.Tasks.Task.Delay(100);
                    splineEditor.CheckIkBoneVisibilityAndHumanLimits((name, ok, detail) => Check(name, ok, detail), 1, 6, 7);
                    splineEditor.CheckIkTargetKeysAndFrameSync((name, ok, detail) => Check(name, ok, detail), 4, 7);
                    splineEditor.CheckRightFootSplineOnOpen((name, ok, detail) => Check(name, ok, detail), new Vector3(-10, 10, 0), new Vector3(10, 10, 0));
                    splineEditor.CheckFootRollPlantAndPlayback((name, ok, detail) => Check(name, ok, detail), 7);
                    splineEditor.CheckBoneDisplayStylesAndHide((name, ok, detail) => Check(name, ok, detail));
                    splineEditor.CheckLegIkPoleAndSplineHandles((name, ok, detail) => Check(name, ok, detail));
                    splineEditor.CheckSpineHandles((name, ok, detail) => Check(name, ok, detail), 10, 11, 12);
                    splineEditor.CheckAllBonesFk((name, ok, detail) => Check(name, ok, detail));
                    splineEditor.CheckHumanoidLimbsReachAndPole((name, ok, detail) => Check(name, ok, detail));
                }
                catch (Exception ex)
                {
                    Check("editor-right-spline-exception", false, ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    try { splineEditor?.Close(); } catch { /* test window cleanup is best effort */ }
                }
            }
            Check("stats-window-build", loadedScene != null && new StatsWindow(loadedScene) != null);
            if (loadedScene != null)
            {
                int durationMs = _viewportA.AnimationDurationMs;
                double seekTime = durationMs > 0 ? Math.Min(0.1, durationMs / 2000.0) : 0.0;
                _viewportA.PlayAnimation();
                Check("timeline-play", _viewportA.IsAnimationPlaying);
                _viewportA.PauseAnimation();
                _viewportA.SetAnimationTime(seekTime);
                Check("timeline-seek", Math.Abs(_viewportA.AnimationTime - seekTime) < 0.05);

                int frames0 = _settings.OnionSkinFrames;
                _settings.OnionSkinFrames = 3;
                ApplyOnionSettings();
                var savedProfile = OnionProfileStore.Load(loadedScene);
                Check("onion-profile-saved", savedProfile != null && savedProfile.Frames == 3);
                _settings.OnionSkinFrames = frames0;
                ApplyOnionSettings();

                // Compare export: load the model in B too and save a side-by-side PNG.
                SetCompareMode(true);
                bool loadedB = await LoadModelIntoSlotAsync(1, modelPath);
                await System.Threading.Tasks.Task.Delay(250);
                SaveMainShot("main-compare.png", withB: true);
                string png = Path.Combine(Path.GetTempPath(), "chowme-ab-test.png");
                try
                {
                    ExportCompareToFile(png);
                    Check("export-ab-png", loadedB && File.Exists(png) && new FileInfo(png).Length > 500);
                }
                finally
                {
                    try { if (File.Exists(png)) File.Delete(png); } catch { /* best effort */ }
                }
            }
        }
        catch (Exception ex)
        {
            results.Add("FAIL exception " + ex.GetType().Name + ": " + ex.Message);
        }
        bool allPass = results.Count > 0 && results.All(r => r.StartsWith("PASS "));
        results.Add(allPass ? "RESULT PASS" : "RESULT FAIL");
        try { File.AppendAllText(testFile, (allPass ? "RESULT PASS" : "RESULT FAIL") + Environment.NewLine); } catch { /* best effort */ }
        Application.Current.Shutdown(allPass ? 0 : 1);
    }

    private void UpdatePerformanceOverlay()
    {
        if (PerfOverlayA == null || _perfTimer == null || _viewportA == null) return;
        bool on = _settings.ShowPerformance;
        PerfOverlayA.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) { _perfTimer.Start(); UpdatePerformanceText(); }
        else _perfTimer.Stop();
    }

    private void UpdatePerformanceText()
    {
        if (PerfOverlayA == null || PerfTextA == null || _viewportA == null || PerfOverlayA.Visibility != Visibility.Visible) return;
        var vp = CurrentViewport;
        if (vp == null) return;
        var renderer = vp.Renderer;
        if (renderer == null) { PerfTextA.Text = Loc.T("perf.waiting"); return; }
        string text = $"{vp.Fps:0} FPS  ·  {renderer.LastFrameMs:0.0} ms  ·  {renderer.LastTriangles:N0} tris  ·  {renderer.LastVisibleMeshes} obj";
        var parts = renderer.LastVisibleMeshStats;
        for (int i = 0; i < parts.Count && i < 4; i++)
            text += $"\n{parts[i].Name}: {parts[i].Triangles:N0} tris";
        if (parts.Count > 4) text += $"\n+{parts.Count - 4} mallas";
        PerfTextA.Text = text;
    }

    private static Color ColorFromHex(string? hex)
    {
        var v = ParseHexColor(hex);
        return Color.FromRgb((byte)Math.Clamp(v.X * 255f, 0f, 255f), (byte)Math.Clamp(v.Y * 255f, 0f, 255f), (byte)Math.Clamp(v.Z * 255f, 0f, 255f));
    }

    /// <summary>Draws small coloured ticks under the timeline for the past and future ghost frames.</summary>
    private void UpdateOnionTimelineMarks(double duration, double ticksPerSecond, double time, bool playing)
    {
        if (OnionTimelineMarks == null) return;
        int used = 0;
        void HideRest()
        {
            for (int i = used; i < _onionMarks.Count; i++) _onionMarks[i].Visibility = Visibility.Collapsed;
        }
        if (!_settings.OnionSkinEnabled || duration <= 0.0001
            || (_settings.OnionSkinOnlyWhenPaused && playing)
            || (_settings.OnionSkinHideWhenLooping && _loop && playing))
        {
            HideRest();
            return;
        }
        double width = OnionTimelineMarks.ActualWidth;
        if (width <= 1) { HideRest(); return; }
        double step = _settings.OnionSkinOffsetUnit == "seconds"
            ? Math.Clamp(_settings.OnionSkinOffsetSeconds, 0.01, 5.0)
            : Math.Clamp(_settings.OnionSkinOffsetFrames, 1, 20) / Math.Clamp(ticksPerSecond, 1.0, 240.0);
        int layers = Math.Clamp(_settings.OnionSkinFrames, 1, 5);
        var pastBrush = new SolidColorBrush(ColorFromHex(_settings.OnionSkinPastColor));
        var futureBrush = new SolidColorBrush(ColorFromHex(_settings.OnionSkinFutureColor));
        System.Windows.Shapes.Rectangle TakeTick(Brush brush, double fade, double pos)
        {
            System.Windows.Shapes.Rectangle tick;
            if (used < _onionMarks.Count) tick = _onionMarks[used];
            else
            {
                tick = new System.Windows.Shapes.Rectangle { Width = 2, Height = 5, Visibility = Visibility.Visible };
                _onionMarks.Add(tick);
                OnionTimelineMarks.Children.Add(tick);
            }
            used++;
            tick.Fill = brush;
            tick.Opacity = fade;
            tick.Visibility = Visibility.Visible;
            Canvas.SetLeft(tick, Math.Clamp(pos, 0, width - 2));
            return tick;
        }
        for (int k = 1; k <= layers; k++)
        {
            double fade = 1.0 / (1.0 + 0.7 * (k - 1));
            double tp = time - k * step;
            double tf = time + k * step;
            if (tp >= 0) TakeTick(pastBrush, fade, tp / duration * width);
            if (tf <= duration) TakeTick(futureBrush, fade, tf / duration * width);
        }
        HideRest();
    }

    private void OnTimelineValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingTimeline || _updatingInspector || TimelineSlider == null) return;
        var scene = CurrentScene;
        int slot = CurrentSlot;
        int idx = _selectedAnim[slot];
        if (scene == null || idx < 0 || idx >= scene.Animations.Count || !scene.Animations[idx].Playable) return;
        double t = TimelineSlider.Value;
        CurrentViewport.SetAnimationTime(t);
        SyncOtherPlaybackTime(t);
        TimeText.Text = $"{FormatTime(t)} / {FormatTime(scene.Animations[idx].Duration)}";
        RefreshOnionTimelineMarks();
    }

    private void UpdatePlaybackUi()
    {
        if (TimelineSlider == null) return;
        var scene = CurrentScene;
        int slot = CurrentSlot;
        int idx = _selectedAnim[slot];
        var anim = scene != null && idx >= 0 && idx < scene.Animations.Count ? scene.Animations[idx] : null;
        bool playable = anim != null && anim.Playable;
        var vp = CurrentViewport;

        PlayPauseButton.IsEnabled = playable;
        PrevFrameButton.IsEnabled = playable;
        NextFrameButton.IsEnabled = playable;
        SpeedButton.IsEnabled = playable;
        TimelineSlider.IsEnabled = playable;
        TimelineSlider.Maximum = playable ? Math.Max(anim!.Duration, 0.001) : 1.0;

        double t = playable ? Math.Clamp(vp.AnimationTime, 0, anim!.Duration) : 0;
        _updatingTimeline = true;
        TimelineSlider.Value = t;
        _updatingTimeline = false;
        TimeText.Text = playable ? $"{FormatTime(t)} / {FormatTime(anim!.Duration)}" : "";
        UpdateOnionTimelineMarks(playable ? anim!.Duration : 0, playable ? anim!.TicksPerSecond : 30, t, vp.IsAnimationPlaying);
        PlayPauseText.Text = Loc.T(vp.IsAnimationPlaying && playable ? "insp.model.anim.pause" : "insp.model.anim.play");
        SpeedText.Text = FormatSpeed(_playbackSpeeds[slot]);
    }

    private void UpdateUiTimerState()
    {
        if (_uiTimer == null) return;
        if (CompareDiffActive || CurrentViewport.IsAnimationPlaying) _uiTimer.Start();
        else _uiTimer.Stop();
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        var vp = CurrentViewport;
        bool diffRefresh = CompareDiffActive;
        if (diffRefresh)
        {
            long now = Stopwatch.GetTimestamp();
            if (_lastDiffTicks == 0 || (now - _lastDiffTicks) * 1000.0 / Stopwatch.Frequency >= 250.0)
            {
                _lastDiffTicks = now;
                UpdateCompareDiff();
            }
        }
        if (!vp.IsAnimationPlaying)
        {
            UpdatePlaybackUi();
            if (!diffRefresh) _uiTimer.Stop();
            return;
        }
        if (_compareMode && _syncAnim && _settings.SyncAnimCamera && _viewportA.HasScene && _viewportB.HasScene && !_syncingCamera)
        {
            _syncingCamera = true;
            try { SyncOtherViewportCamera(vp); }
            finally { _syncingCamera = false; }
        }
        UpdatePlaybackUi();
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        if (seconds < 60)
            return seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        var ts = TimeSpan.FromSeconds(seconds);
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";
    }

    private static string FormatSpeed(double speed)
    {
        return speed.ToString("0.0##", Loc.Culture) + "×";
    }

    // ------------------------------------------------------------------ Model inspector: tree + stats

    private void BuildTree(ModelScene scene)
    {
        SceneTree.Items.Clear();
        var previousSelection = _selectedTreeNode;
        _selectedTreeNode = null;
        HierarchyShowAllButton.Visibility = scene.HasHiddenObjects ? Visibility.Visible : Visibility.Collapsed;
        if (scene.Tree.Count == 0)
        {
            NoHierarchyText.Visibility = Visibility.Visible;
            SceneTree.Visibility = Visibility.Collapsed;
            return;
        }
        NoHierarchyText.Visibility = Visibility.Collapsed;
        SceneTree.Visibility = Visibility.Visible;
        string filter = _hierarchyFilter;
        foreach (var node in scene.Tree)
        {
            var treeItem = BuildTreeItem(node, 0, scene, filter);
            if (treeItem != null) SceneTree.Items.Add(treeItem);
        }
        if (filter.Length > 0 && SceneTree.Items.Count == 0)
        {
            NoHierarchyText.Text = Loc.T("hier.noResults");
            NoHierarchyText.Visibility = Visibility.Visible;
            SceneTree.Visibility = Visibility.Collapsed;
            _selectedTreeNode = null;
            return;
        }
        if (previousSelection != null)
        {
            bool found = TrySelectTreeNode(SceneTree, previousSelection);
            _selectedTreeNode = found ? previousSelection : null;
            if (found)
            {
                // Select again once the new items are loaded, so the row is highlighted and the selection event fires.
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (ReferenceEquals(_selectedTreeNode, previousSelection)) TrySelectTreeNode(SceneTree, previousSelection);
                }));
            }
        }
    }

    /// <summary>Re-selects a hierarchy item after the tree is rebuilt (same SceneTreeNode instance).</summary>
    private static bool TrySelectTreeNode(ItemsControl parent, SceneTreeNode node, List<TreeViewItem>? chain = null)
    {
        chain ??= new List<TreeViewItem>();
        foreach (object entry in parent.Items)
        {
            if (entry is not TreeViewItem item) continue;
            chain.Add(item);
            if (ReferenceEquals(item.Tag, node))
            {
                for (int i = 0; i < chain.Count - 1; i++) chain[i].IsExpanded = true;
                item.IsSelected = true;
                item.BringIntoView();
                return true;
            }
            if (TrySelectTreeNode(item, node, chain)) return true;
            chain.RemoveAt(chain.Count - 1);
        }
        return false;
    }

    private void OnHierarchySearchChanged(object sender, TextChangedEventArgs e)
    {
        _hierarchyFilter = (HierarchySearchBox.Text ?? "").Trim();
        if (CurrentScene is ModelScene scene) BuildTree(scene);
    }

    private static bool TreeMatchesFilter(SceneTreeNode node, string filter)
    {
        if (string.IsNullOrEmpty(filter)) return true;
        if ((node.Name ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)) return true;
        if ((node.Detail ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var child in node.Children)
            if (TreeMatchesFilter(child, filter)) return true;
        return false;
    }

    private TreeViewItem? BuildTreeItem(SceneTreeNode node, int depth, ModelScene scene, string filter = "")
    {
        if (!TreeMatchesFilter(node, filter)) return null;
        bool canToggle = node.NodeIndex >= 0 || node.MeshIndex >= 0;
        bool hidden = node.NodeIndex >= 0
            ? scene.HiddenNodes.Contains(node.NodeIndex)
            : node.MeshIndex >= 0 && scene.HiddenMeshes.Contains(node.MeshIndex);

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        if (canToggle)
        {
            var eye = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(4, 1, 5, 1),
                Content = CreateEyeIcon(hidden),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T(hidden ? "hier.show" : "hier.hide"),
                Tag = node.NodeIndex >= 0 ? "n" + node.NodeIndex : "m" + node.MeshIndex,
                Focusable = false
            };
            System.Windows.Automation.AutomationProperties.SetName(eye, Loc.T(hidden ? "hier.show" : "hier.hide"));
            eye.Click += OnHierarchyEyeClick;
            header.Children.Add(eye);
        }

        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(node.Name) ? "—" : node.Name,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = canToggle ? 146 : 180,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = hidden ? 0.45 : 1.0
        });
        if (!string.IsNullOrWhiteSpace(node.Detail))
        {
            header.Children.Add(new TextBlock
            {
                Text = node.Detail,
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        int? ownOverride = node.MeshIndex >= 0 && scene.MeshShading.TryGetValue(node.MeshIndex, out int meshMode) ? meshMode
            : node.NodeIndex >= 0 && scene.NodeShading.TryGetValue(node.NodeIndex, out int nodeMode) ? nodeMode
            : null;
        if (ownOverride.HasValue)
        {
            header.Children.Add(new TextBlock
            {
                Text = ownOverride.Value == 2 ? Loc.T("insp.scene.shading.anime") : ownOverride.Value == 1 ? Loc.T("insp.scene.shading.toon") : Loc.T("insp.scene.shading.pbr"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        var item = new TreeViewItem
        {
            Header = header,
            Tag = node,
            IsExpanded = depth == 0 || filter.Length > 0
        };
        item.PreviewMouseLeftButtonDown += OnHierarchyItemPreviewMouseDown;
        System.Windows.Automation.AutomationProperties.SetName(item, string.IsNullOrWhiteSpace(node.Name) ? "—" : node.Name);
        if (depth < 40)
        {
            foreach (var child in node.Children)
            {
                var childItem = BuildTreeItem(child, depth + 1, scene, filter);
                if (childItem != null) item.Items.Add(childItem);
            }
        }
        return item;
    }

    /// <summary>Vector eye icon drawn with paths, so it never depends on a font glyph: open eye, or crossed out when hidden.</summary>
    private Canvas CreateEyeIcon(bool hidden)
    {
        var brush = (Brush)FindResource(hidden ? "TextFaintBrush" : "TextDimBrush");
        var canvas = new Canvas { Width = 16, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 1,6 C 3.6,2 12.4,2 15,6 C 12.4,10 3.6,10 1,6 Z"),
            Stroke = brush,
            StrokeThickness = 1.25,
            StrokeLineJoin = PenLineJoin.Round
        });
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 6.2,6 A 1.8,1.8 0 1 0 9.8,6 A 1.8,1.8 0 1 0 6.2,6"),
            Fill = brush
        });
        if (hidden)
        {
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2.2,10.8 L 13.8,1.2"),
                Stroke = brush,
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
        }
        return canvas;
    }

    private void OnHierarchyEyeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { Tag: string tag } button || CurrentScene is not ModelScene scene) return;
        if (tag.Length < 2 || !int.TryParse(tag.AsSpan(1), out int index)) return;

        bool nowHidden;
        if (tag[0] == 'n')
        {
            if (scene.HiddenNodes.Contains(index)) { scene.HiddenNodes.Remove(index); nowHidden = false; }
            else { scene.HiddenNodes.Add(index); nowHidden = true; }
        }
        else
        {
            if (scene.HiddenMeshes.Contains(index)) { scene.HiddenMeshes.Remove(index); nowHidden = false; }
            else { scene.HiddenMeshes.Add(index); nowHidden = true; }
        }

        button.Content = CreateEyeIcon(nowHidden);
        button.ToolTip = Loc.T(nowHidden ? "hier.show" : "hier.hide");
        System.Windows.Automation.AutomationProperties.SetName(button, Loc.T(nowHidden ? "hier.show" : "hier.hide"));
        if (button.Parent is StackPanel header && header.Children.Count > 1 && header.Children[1] is TextBlock nameBlock)
            nameBlock.Opacity = nowHidden ? 0.45 : 1.0;

        ViewportForScene(scene).InvalidateVisibility();
        HierarchyShowAllButton.Visibility = scene.HasHiddenObjects ? Visibility.Visible : Visibility.Collapsed;
        ViewportHost.LogDiag($"hier {(tag[0] == 'n' ? "node" : "mesh")} {index} hidden={nowHidden}");
    }

    private void OnShowAllHierarchyClick(object sender, RoutedEventArgs e)
    {
        if (CurrentScene is not ModelScene scene) return;
        scene.HiddenNodes.Clear();
        scene.HiddenMeshes.Clear();
        ViewportForScene(scene).InvalidateVisibility();
        BuildTree(scene);
        ViewportHost.LogDiag("hier show-all");
    }

    private ViewportHost ViewportForScene(ModelScene scene) => ReferenceEquals(scene, _scenes[1]) ? _viewportB : _viewportA;

    // ------------------------------------------------------------------ Statistics window

    private void OnStatsClick(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene ?? AnyScene;
        if (scene == null)
        {
            ShowToast(Loc.T("status.noScene"));
            return;
        }
        ViewportHost.LogDiag($"stats-open file={scene.FileName}");
        var window = new StatsWindow(scene) { Owner = this };
        window.ShowDialog();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
    }

    // ------------------------------------------------------------------ Post-processing & shaders window

    private void OnEffectsClick(object sender, RoutedEventArgs e) => OpenEffects();

    private void OpenEffects()
    {
        if (_effectsWindow != null)
        {
            _effectsWindow.Activate();
            return;
        }
        // Modeless so the hierarchy on the left stays usable.
        var window = new EffectsWindow(_sceneSettings, () =>
        {
            SyncSlidersFromSettings();
            SyncShaderTweaksUi();
            SyncModelShadingUi();
            RefreshScaleUi(CurrentScene);
            MarkDirtyAll();
        }, modeIndex =>
        {
            var scene = CurrentScene;
            if (scene == null) return;
            scene.SetGlobalShadingMode(modeIndex);
            _modelHistory.Observe(scene);
            _viewportA.RefreshObjectShaders();
            _viewportB.RefreshObjectShaders();
            BuildTree(scene);
        }) { Owner = this };
        window.Closed += (_, _) =>
        {
            _effectsWindow = null;
            _settings.Shading = _sceneSettings.Shading;
            _settings.Save();
            SyncSlidersFromSettings();
            SyncShaderTweaksUi();
            SyncModelShadingUi();
            RefreshScaleUi(CurrentScene);
            MarkDirtyAll();
            ViewportHost.LogDiag($"effects-closed shading={_sceneSettings.Shading} bloom={_sceneSettings.BloomIntensity:0.00} vignette={_sceneSettings.Vignette:0.00} ca={_sceneSettings.ChromaticAberration:0.000} grain={_sceneSettings.Grain:0.00} sharpen={_sceneSettings.Sharpen:0.00} highlight={_sceneSettings.ToonHighlight:0.00} shadowStrength={_sceneSettings.ShadowStrength:0.00} normalStrength={_sceneSettings.NormalStrength:0.00} specular={_sceneSettings.SpecularScale:0.00} maps={(CurrentScene?.HasCustomMaps == true ? "yes" : "no")}");
        };
        _effectsWindow = window;
        window.Show();
        ViewportHost.LogDiag("effects-opened");
    }

    private static MapOverrideConfig? GetMapConfigForMesh(ModelScene scene, int meshIndex, bool create)
    {
        if (meshIndex < 0 || meshIndex >= scene.Meshes.Count) return null;
        if (!scene.MeshMaps.TryGetValue(meshIndex, out var cfg))
        {
            if (!create) return null;
            cfg = new MapOverrideConfig();
            scene.MeshMaps[meshIndex] = cfg;
        }
        return cfg;
    }

    private static MapOverrideConfig? GetMapConfigForNode(ModelScene scene, SceneTreeNode node, bool create)
    {
        bool isMesh = node.MeshIndex >= 0;
        int key = isMesh ? node.MeshIndex : node.NodeIndex;
        if (key < 0) return null;
        if (isMesh && key >= scene.Meshes.Count) return null;
        var dict = isMesh ? scene.MeshMaps : scene.NodeMaps;
        if (!dict.TryGetValue(key, out var cfg))
        {
            if (!create) return null;
            cfg = new MapOverrideConfig();
            dict[key] = cfg;
        }
        return cfg;
    }

    // ------------------------------------------------------------------ Settings

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        var window = new SettingsWindow(_settings, _sceneSettings, () => ApplySettingsLive(fromClose: false)) { Owner = this };
        window.ShowDialog();
        ApplySettingsLive(fromClose: true);
    }

    /// <summary>Applies settings changes to the main window and viewports right away, while the Settings dialog is still open.</summary>
    private void ApplySettingsLive(bool fromClose)
    {
        Shortcuts.WriteTo(_settings);
        _sceneSettings.InvertCamera = _settings.InvertCamera;
        _sceneSettings.ShowViewGizmo = _settings.ShowViewGizmo;
        _sceneSettings.ShowRuler = _settings.ShowRuler;
        string newCompression = ProfileCompression(_settings);
        bool bc7Changed = !string.Equals(_sceneSettings.TextureCompression, newCompression, StringComparison.Ordinal);
        _sceneSettings.TextureCompression = newCompression;
        _sceneSettings.CompressTexturesBc7 = newCompression != "rgba";
        _sceneSettings.TessellationLevel = ProfileTessellation(_settings);
        _sceneSettings.Shadows = ProfileShadows(_settings);
        _sceneSettings.RulerColor = ParseHexColor(_settings.RulerColor);
        _sceneSettings.RulerStyle = _settings.RulerStyle;
        _sceneSettings.WireColor = ParseHexColor(_settings.WireColor);
        _sceneSettings.WireOpacity = (float)Math.Clamp(_settings.WireOpacity, 0.0, 1.0);
        ThemeManager.Apply(_settings.Theme);
        ApplyInterfaceBackground();
        _sceneSettings.DoubleSided = _settings.DoubleSided;
        _sceneSettings.AnimationFpsCap = Math.Clamp(_settings.AnimationFpsCap, 1, 240);
        _sceneSettings.FlySpeed = (float)Math.Clamp(_settings.FlySpeed, 0.1, 5.0);
        _sceneSettings.FlyFastMultiplier = (float)Math.Clamp(_settings.FlyFastMultiplier, 1.0, 10.0);
        _sceneSettings.FlyLookSensitivity = (float)Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0);
        _sceneSettings.FlyInvertY = _settings.FlyInvertY;
        _sceneSettings.FlySmoothing = _settings.FlySmoothing;
        ApplyOnionSettings();
        if (OnionSkinCheck != null) OnionSkinCheck.IsChecked = _settings.OnionSkinEnabled;
        RefreshModelWatchers();
        UpdatePerformanceOverlay();
        _measureUnit = _settings.MeasureUnit == "ft" ? "ft" : "cm";
        _settings.Save();
        BuildSwatches();
        SyncSlidersFromSettings();
        RefreshShapeKeys(CurrentScene);
        RefreshInspector();
        UpdateHeader(0);
        UpdateHeader(1);
        UpdateStatus();
        _viewportA.RefreshDoubleSided();
        _viewportB.RefreshDoubleSided();
        if (bc7Changed)
        {
            _viewportA.RefreshTextureCompression();
            _viewportB.RefreshTextureCompression();
        }
        UpdateMeasureUnitUi();
        MarkDirtyAll();
        ViewportHost.LogDiag($"{(fromClose ? "settings-closed" : "settings-live")} cameraInverted={_settings.InvertCamera} gizmo={_settings.ShowViewGizmo} ruler={_settings.ShowRuler} rulerColor={_settings.RulerColor} rulerStyle={_settings.RulerStyle} wireColor={_settings.WireColor} wireOpacity={_settings.WireOpacity:0.00} shading={_sceneSettings.Shading} unit={_measureUnit} theme={_settings.Theme} bg={(string.IsNullOrWhiteSpace(_settings.BackgroundImagePath) ? "none" : "set")}");
    }

    private string _appliedBackgroundPath = "";

    /// <summary>Applies the custom image as the interface background (panels become translucent); no image = theme colours.</summary>
    private void ApplyInterfaceBackground()
    {
        string path = _settings.BackgroundImagePath ?? "";
        bool applied = false;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            if (!string.Equals(path, _appliedBackgroundPath, StringComparison.OrdinalIgnoreCase) || RootGrid.Background is not ImageBrush)
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 1920;
                    bitmap.UriSource = new Uri(path, UriKind.Absolute);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    RootGrid.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                    _appliedBackgroundPath = path;
                    applied = true;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Interface background load failed: " + ex.Message);
                    _appliedBackgroundPath = "";
                }
            }
            else
            {
                applied = true;
            }
        }

        if (applied)
        {
            SetTranslucent(TitleBar, "TitleBarBrush", 0.72);
            SetTranslucent(Sidebar, "PanelBrush", 0.62);
            SetTranslucent(CenterGrid, "BgBrush", 0.28);
            SetTranslucent(Toolbar, "ToolbarBrush", 0.68);
            SetTranslucent(HeaderA, "HeaderBrush", 0.62);
            SetTranslucent(HeaderB, "HeaderBrush", 0.62);
            SetTranslucent(StatusBar, "TitleBarBrush", 0.74);
            SetTranslucent(Inspector, "PanelBrush", 0.62);
            SetTranslucent(OverlayA, "BgBrush", 0.55);
            SetTranslucent(OverlayB, "BgBrush", 0.55);
        }
        else
        {
            _appliedBackgroundPath = "";
            RootGrid.Background = Brushes.Transparent;
            SetSurfaceResource(TitleBar, "TitleBarBrush");
            SetSurfaceResource(Sidebar, "PanelBrush");
            CenterGrid.SetResourceReference(Panel.BackgroundProperty, "BgBrush");
            SetSurfaceResource(Toolbar, "ToolbarBrush");
            SetSurfaceResource(HeaderA, "HeaderBrush");
            SetSurfaceResource(HeaderB, "HeaderBrush");
            SetSurfaceResource(StatusBar, "TitleBarBrush");
            SetSurfaceResource(Inspector, "PanelBrush");
            SetSurfaceResource(OverlayA, "BgBrush");
            SetSurfaceResource(OverlayB, "BgBrush");
        }
    }

    private void SetSurfaceResource(Border element, string key)
        => element.SetResourceReference(Border.BackgroundProperty, key);

    private void SetTranslucent(FrameworkElement element, string key, double alpha)
    {
        Color color = ((SolidColorBrush)FindResource(key)).Color;
        var brush = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255), color.R, color.G, color.B));
        brush.Freeze();
        if (element is Border border) border.Background = brush;
        else if (element is Panel panel) panel.Background = brush;
    }

    // ------------------------------------------------------------------ About

    private void OnAboutClick(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    private void OnErrorLogClick(object sender, RoutedEventArgs e)
    {
        var window = new ErrorLogWindow { Owner = this };
        window.ShowDialog();
    }

    // ------------------------------------------------------------------ Auto reload of the model file

    private void StartModelWatcher(int slot, string path)
    {
        StopModelWatcher(slot);
        if (!_settings.AutoReloadModels || _uiTestMode || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string? dir = Path.GetDirectoryName(path);
            string file = Path.GetFileName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            var watcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            watcher.Changed += (_, _) => QueueModelReload(slot);
            watcher.Created += (_, _) => QueueModelReload(slot);
            watcher.Renamed += (_, _) => QueueModelReload(slot);
            _modelWatchers[slot] = watcher;
            ViewportHost.LogDiag($"watch-start slot={slot} file={file}");
        }
        catch { /* watching is optional */ }
    }

    private void StopModelWatcher(int slot)
    {
        var watcher = _modelWatchers[slot];
        _modelWatchers[slot] = null;
        if (watcher == null) return;
        try { watcher.EnableRaisingEvents = false; watcher.Dispose(); } catch { /* best effort */ }
    }

    private void RefreshModelWatchers()
    {
        for (int slot = 0; slot < 2; slot++)
        {
            StopModelWatcher(slot);
            string? path = _scenePaths[slot];
            if (_settings.AutoReloadModels && _scenes[slot] != null && !string.IsNullOrWhiteSpace(path))
                StartModelWatcher(slot, path!);
        }
    }

    private void QueueModelReload(int slot)
    {
        if (_uiTestMode || _suppressWatcher[slot] || _reloadingSlot[slot]) return;
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Task.Delay(400);
            if (_uiTestMode || _reloadingSlot[slot] || !_settings.AutoReloadModels) return;
            string? path = _scenePaths[slot];
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            _reloadingSlot[slot] = true;
            try { await ReloadModelSlotAsync(slot, path!); }
            finally { _reloadingSlot[slot] = false; }
        }));
    }

    private async Task ReloadModelSlotAsync(int slot, string path)
    {
        var vp = slot == 0 ? _viewportA : _viewportB;
        var cam = vp.GetCameraState();
        int anim = _selectedAnim[slot];
        double time = vp.AnimationTime;
        bool playing = vp.IsAnimationPlaying;
        try
        {
            var scene = await Task.Run(() => ModelLoader.Load(path));
            if (_scenePaths[slot] == null) return;
            _suppressWatcher[slot] = true;
            try { AssignScene(slot, scene, path); }
            finally { _suppressWatcher[slot] = false; }
            vp.SetCameraState(cam);
            if (anim >= 0 && anim < scene.Animations.Count)
            {
                _selectedAnim[slot] = anim;
                vp.SelectAnimation(anim);
                vp.SetAnimationTime(Math.Max(0, time));
                if (playing) vp.PlayAnimation(); else vp.PauseAnimation();
            }
            vp.MarkDirty();
            UpdateHeader(slot);
            RefreshInspector();
            UpdatePlaybackUi();
            UpdateUiTimerState();
            ShowToast(Loc.T("toast.reloaded"));
            ViewportHost.LogDiag($"auto-reload slot={slot} file={scene.FileName}");
        }
        catch (Exception ex)
        {
            ErrorLog.Write($"Auto reload failed '{path}'", ex);
            ShowToast(Loc.F("toast.reloaded.fail", ex.Message));
        }
    }

    // ------------------------------------------------------------------ Window lifetime

    /// <summary>Deletes old session files and custom light profiles left by older versions.</summary>
    private static void ClearLegacyData()
    {
        try
        {
            string sessionFile = Path.Combine(ChowmePaths.AppDataRoot, "session.json");
            if (File.Exists(sessionFile)) File.Delete(sessionFile);
            string lookDir = Path.Combine(ChowmePaths.AppDataRoot, "look-presets");
            if (Directory.Exists(lookDir)) Directory.Delete(lookDir, true);
        }
        catch { /* best effort */ }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        // Sessions and custom light profiles are not kept between runs.
        ClearLegacyData();
        var args = Environment.GetCommandLineArgs().Skip(1).Where(a => !a.StartsWith("--")).ToArray();
        var files = args.Where(File.Exists).ToArray();
        bool envHandled = false;

        if (files.Length >= 2)
            await EnterCompareWithFilesAsync(files[0], files[1]);
        else if (files.Length == 1)
            await LoadModelIntoSlotAsync(0, files[0]);
        else if (args.Length > 0)
            ShowToast(Loc.T("toast.missing"));

        if (!envHandled && !string.IsNullOrEmpty(_settings.EnvironmentPath) && File.Exists(_settings.EnvironmentPath))
            await LoadEnvironmentAsync(_settings.EnvironmentPath, persist: false);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Loc.LanguageChanged -= OnLanguageChanged;
        ClearLegacyData();
        for (int slot = 0; slot < 2; slot++) StopModelWatcher(slot);
        CloseCurtainPopup();
        try { _effectsWindow?.Close(); } catch { /* ignore */ }
        CloseMeshTexturesWindow();
        foreach (var scene in _scenes)
            if (scene != null) ModelPresetStore.Save(scene);
        if (CurrentScene is { } onionScene) OnionProfileStore.Save(onionScene, SnapshotOnionSettings());
        if (CurrentScene is { } matCapScene) MatCapProfileStore.Save(matCapScene, MatCapProfile.Capture(_sceneSettings));
        CancelFolderDrag();
        _toastTimer.Stop();
        _uiTimer.Stop();
        try
        {
            _settings.Language = Loc.Language;
            _settings.ShowGrid = GridToggle.IsChecked == true;
            _settings.ShowLights = LightsToggle.IsChecked == true;
            _settings.Shadows = ShadowToggle.IsChecked == true;
            _settings.SyncCamera = _syncCamera;
            _settings.SyncAnim = _syncAnim;
            _settings.MeasureUnit = _measureUnit;
            _settings.EnginePreset = _sceneSettings.EnginePreset;
            _settings.LightPreset = _sceneSettings.PresetId;
            _settings.Shading = _sceneSettings.Shading;
            _sceneSettings.InvertCamera = _settings.InvertCamera;
            _sceneSettings.ShowViewGizmo = _settings.ShowViewGizmo;
            _sceneSettings.ShowRuler = _settings.ShowRuler;
            _sceneSettings.CompressTexturesBc7 = _settings.CompressTexturesBc7;
            _sceneSettings.TessellationLevel = ProfileTessellation(_settings);
            Shortcuts.WriteTo(_settings);
            if (!_presentation)
            {
                _settings.WindowMaximized = WindowState == WindowState.Maximized;
                if (WindowState == WindowState.Normal)
                {
                    _settings.WindowWidth = Width;
                    _settings.WindowHeight = Height;
                }
            }
            _settings.Save();
        }
        catch { /* ignore */ }
    }
}
