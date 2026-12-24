using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private bool _syncingCamera;
    private string _measureUnit = "cm";
    private EffectsWindow? _effectsWindow;
    private MeshTexturesWindow? _meshTexturesWindow;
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
        string lang = _settings.Language;
        if (lang != Loc.Spanish && lang != Loc.English)
            lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? Loc.English : Loc.Spanish;
        Loc.SetLanguage(lang);

        Shortcuts.Load(_settings);
        _syncCamera = _settings.SyncCamera;
        _measureUnit = _settings.MeasureUnit == "ft" ? "ft" : "cm";

        _sceneSettings.ApplyPreset(_settings.LightPreset);
        _sceneSettings.ShowGrid = _settings.ShowGrid;
        _sceneSettings.Shadows = _settings.Shadows;
        _sceneSettings.InvertCamera = _settings.InvertCamera;
        _sceneSettings.ShowViewGizmo = _settings.ShowViewGizmo;
        _sceneSettings.ShowRuler = _settings.ShowRuler;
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
        if (_settings.EnginePreset != "none") _sceneSettings.ApplyEnginePreset(_settings.EnginePreset);

        InitializeComponent();
        WireSceneNumericFields();

        // Never open larger than the desktop work area (screen minus taskbar).
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Math.Max(MinWidth, _settings.WindowWidth), Math.Max(MinWidth, workArea.Width));
        Height = Math.Min(Math.Max(MinHeight, _settings.WindowHeight), Math.Max(MinHeight, workArea.Height));
        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
        SourceInitialized += OnWindowSourceInitialized;

        _viewportA = new ViewportHost(_sceneSettings);
        _viewportB = new ViewportHost(_sceneSettings);
        HostA.Children.Add(_viewportA);
        HostB.Children.Add(_viewportB);
        WireViewport(_viewportA, 0);
        WireViewport(_viewportB, 1);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        _uiTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _uiTimer.Tick += OnUiTimerTick;
        _azimuthAnimTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _azimuthAnimTimer.Tick += OnAzimuthAnimTick;

        GridToggle.IsChecked = _sceneSettings.ShowGrid;
        ShadowToggle.IsChecked = _sceneSettings.Shadows;

        BuildSwatches();
        ApplyInterfaceBackground();

        Loc.LanguageChanged += OnLanguageChanged;
        StateChanged += (_, _) => UpdateMaxGlyph();
        DragOver += OnWindowDragOver;
        Drop += OnWindowDrop;
        PreviewMouseWheel += OnWindowPreviewMouseWheel;
        Activated += (_, _) =>
        {
            _viewportA.OnWindowActivated();
            _viewportB.OnWindowActivated();
        };
        Deactivated += (_, _) =>
        {
            _viewportA.ResetInputState();
            _viewportB.ResetInputState();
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
        vp.LightSettingsDragged += _ => SyncSlidersFromSettings();
        vp.ShortcutPressed += (_, key, mods) =>
        {
            if (mods == ModifierKeys.None && (key == Key.Left || key == Key.Right) && HandleAnimationArrow(key == Key.Right ? 1 : -1)) return;
            if (HandleShortcut(key, mods)) { /* handled inside viewport */ }
        };
        vp.InitializationFailed += (_, message) =>
        {
            if (_scenes[slot] == null)
            {
                _loading[slot] = false;
                _error[slot] = Loc.F("error.viewport", message);
                UpdateSlotOverlay(slot);
            }
            ShowToast(Loc.F("toast.failed", message));
        };
    }

    private void OnViewportCameraMoved(ViewportHost source)
    {
        if (OrthoToggle != null) OrthoToggle.IsChecked = CurrentViewport.IsOrthographic;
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

    private void ApplyLanguage()
    {
        bool spanish = Loc.Language == Loc.Spanish;
        _meshTexturesWindow?.RefreshLanguage();

        // Title bar / sidebar
        TitleBar.ToolTip = null;
        ToolTipService.SetToolTip(MinButton, Loc.T("titlebar.minimize"));
        ToolTipService.SetToolTip(MaxButton, Loc.T("titlebar.maximize"));
        ToolTipService.SetToolTip(CloseButton, Loc.T("titlebar.close"));
        LangEs.IsChecked = spanish;
        LangEn.IsChecked = !spanish;
        ToolTipService.SetToolTip(LangEs, Loc.T("lang.tooltip"));
        ToolTipService.SetToolTip(LangEn, Loc.T("lang.tooltip"));

        TaglineText.Text = Loc.T("app.tagline");
        OpenButtonText.Text = Loc.T("sidebar.open");
        OpenSubText.Text = Loc.T("sidebar.open.sub");
        AboutButtonText.Text = Loc.T("sidebar.about");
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
        WireText.Text = Loc.T("tb.wire");
        ShadowText.Text = Loc.T("tb.shadows");
        OrthoText.Text = Loc.T("tb.ortho");
        MeasureText.Text = Loc.T("tb.measure");
        MeasureClearText.Text = Loc.T("tb.measure.clear");
        FaceOrientationText.Text = Loc.T("tb.face");
        ToolTipService.SetToolTip(FaceOrientationToggle, Loc.T("tb.face.tip"));
        ScreenshotText.Text = Loc.T("tb.screenshot");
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
        ToolTipService.SetToolTip(MeasureToggle, Loc.T("tb.measure.tip"));
        ToolTipService.SetToolTip(MeasureClearButton, Loc.T("tb.measure.clear"));
        ToolTipService.SetToolTip(ScreenshotButton, Loc.T("tb.screenshot.tip"));
        ToolTipService.SetToolTip(PresentButton, Loc.T("tb.present.tip"));
        SettingsButtonText.Text = Loc.T("tb.settings");
        ToolTipService.SetToolTip(SettingsButton, Loc.T("tb.settings.tip"));
        SyncCameraText.Text = Loc.T("tb.sync");
        ToolTipService.SetToolTip(SyncCameraToggle, Loc.T("tb.sync.tip"));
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
        SyncSceneSectionsUi();
        EnginePresetsHeader.Text = Loc.T("insp.scene.engine");
        PresetUnityText.Text = Loc.T("insp.scene.engine.unity");
        PresetUnrealText.Text = Loc.T("insp.scene.engine.unreal");
        PresetGodotText.Text = Loc.T("insp.scene.engine.godot");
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
        if (_compareMode)
        {
            string ta = a ?? "…";
            string tb = b ?? "…";
            Title = a != null && b != null ? Loc.F("title.compare", a, b) : a != null ? Loc.F("title.compareB", a) : Loc.T("title.untitled");
            TitleFileText.Text = $"A · {ta}    B · {tb}";
        }
        else
        {
            Title = a != null ? Loc.F("title.file", a) : Loc.T("title.untitled");
            TitleFileText.Text = a ?? Loc.T("app.tagline");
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
    }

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
            Filter = FileFormats.BuildDialogFilter(Loc.Language == Loc.Spanish),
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
            _loading[slot] = false;
            AssignScene(slot, scene, path);
            return true;
        }
        catch (Exception ex)
        {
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
        _scenes[slot] = scene;
        _scenePaths[slot] = path;
        _error[slot] = null;

        var vp = slot == 0 ? _viewportA : _viewportB;
        vp.SetScene(scene);
        ViewportHost.LogDiag($"assigned slot={slot} file={scene.FileName}");
        vp.Loop = _loop;
        vp.PlaybackSpeed = _playbackSpeeds[slot];

        int first = scene.Animations.FindIndex(a => a.Playable);
        _selectedAnim[slot] = first;
        vp.SelectAnimation(first);

        if (!_compareMode) _activeSlot = 0;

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
    private void SetCompareMode(bool enabled)
    {
        if (_compareMode == enabled) return;
        _compareMode = enabled;
        ViewportHost.LogDiag($"compare={(enabled ? "on" : "off")}");
        if (enabled) _activeSlot = 0;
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
        _viewportA.SetOrthographic(ortho);
        _viewportB.SetOrthographic(ortho);
    }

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
        ToolbarRow.Height = new GridLength(46);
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
            CurrentViewport.SaveScreenshot(path);
            ShowToast(Loc.F("toast.screenshot", path));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("toast.screenshot.fail", ex.Message));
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
            AddShaderSlider("emissive", "fx.shaders.emissive", 0, 4, s.EmissiveBoost, "0.00", v => s.EmissiveBoost = (float)v);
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
                AddShaderCheck("metalramp", "fx.shaders.metalramp", s.UseMetalRamp, v => s.UseMetalRamp = v);
                AddShaderCheck("softlight", "fx.shaders.softlight", s.SoftLight, v => s.SoftLight = v, true);
                if (s.SoftLight)
                    AddShaderSlider("softlighthighlight", "fx.shaders.softlight.highlight", 0, 1, s.SoftLightHighlight, "0.00", v => s.SoftLightHighlight = (float)v);
                AddShaderCheck("rimlightcolor", "fx.shaders.rimlightcolor", s.AnimeRimUseLightColor, v => s.AnimeRimUseLightColor = v);
                AddShaderSlider("animealpha", "fx.shaders.animealpha", 0, 1, s.AnimeAlphaValue, "0.00", v => s.AnimeAlphaValue = (float)v);

                AddShaderSection("fx.shaders.section.matcap", true);
                AddShaderCheck("matcap", "fx.shaders.matcap.enabled", s.MatCapEnabled, v => s.MatCapEnabled = v, true);
                if (s.MatCapEnabled)
                {
                    AddShaderSlider("matcapintensity", "fx.shaders.matcap.intensity", 0, 3, s.MatCapIntensity, "0.00", v => s.MatCapIntensity = (float)v);
                    AddShaderSlider("matcaphue", "fx.shaders.matcap.hue", 0, 1, s.MatCapHue, "0.00", v => s.MatCapHue = (float)v);
                    AddShaderSlider("matcapshadowfade", "fx.shaders.matcap.shadowfade", 0, 1, s.MatCapShadowFade, "0.00", v => s.MatCapShadowFade = (float)v);
                    AddShaderCheck("matcapmultiply", "fx.shaders.matcap.multiply", s.MatCapMultiply, v => s.MatCapMultiply = v);
                    AddShaderColorRow("matcapcolor", "fx.shaders.matcap.color", RimPalette, () => s.MatCapColor, v => s.MatCapColor = v);
                }

                AddShaderSection("fx.shaders.section.halftone", true);
                AddShaderCheck("halftone", "fx.shaders.halftone.enabled", s.Halftone, v => s.Halftone = v, true);
                if (s.Halftone)
                {
                    AddShaderSlider("patterndensity", "fx.shaders.halftone.density", 1, 256, s.PatternDensity, "0", v => s.PatternDensity = (float)v);
                    AddShaderSlider("patternangle", "fx.shaders.halftone.angle", 0, 360, s.PatternAngle, "0", v => s.PatternAngle = (float)v);
                    AddShaderSlider("patternstrength", "fx.shaders.halftone.strength", 0, 1, s.PatternStrength, "0.00", v => s.PatternStrength = (float)v);
                    AddShaderColorRow("patterncolor", "fx.shaders.halftone.color", OutlinePalette, () => s.PatternColor, v => s.PatternColor = v);
                }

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
        scene.NodeShading.Clear();
        scene.MeshShading.Clear();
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
                    _viewportA.RefreshCustomMaps();
                    _viewportB.RefreshCustomMaps();
                    MarkDirtyAll();
                },
                () =>
                {
                    _viewportA.RefreshMapScales();
                    _viewportB.RefreshMapScales();
                    MarkDirtyAll();
                },
                () =>
                {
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
            ShowToast(Loc.F("toast.env.failed", ex.Message));
            ViewportHost.LogDiag($"env-error {ex.Message}");
        }
    }

    private void ApplyEnvironment(EnvironmentMap? env)
    {
        _sceneSettings.Environment = env;
        if (env != null)
        {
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

    private void OnTimelineValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingTimeline || _updatingInspector || TimelineSlider == null) return;
        var scene = CurrentScene;
        int slot = CurrentSlot;
        int idx = _selectedAnim[slot];
        if (scene == null || idx < 0 || idx >= scene.Animations.Count || !scene.Animations[idx].Playable) return;
        double t = TimelineSlider.Value;
        CurrentViewport.SetAnimationTime(t);
        TimeText.Text = $"{FormatTime(t)} / {FormatTime(scene.Animations[idx].Duration)}";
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
        PlayPauseText.Text = Loc.T(vp.IsAnimationPlaying && playable ? "insp.model.anim.pause" : "insp.model.anim.play");
        SpeedText.Text = FormatSpeed(_playbackSpeeds[slot]);
    }

    private void UpdateUiTimerState()
    {
        if (_uiTimer == null) return;
        if (CurrentViewport.IsAnimationPlaying) _uiTimer.Start();
        else _uiTimer.Stop();
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        var vp = CurrentViewport;
        if (!vp.IsAnimationPlaying)
        {
            UpdatePlaybackUi();
            _uiTimer.Stop();
            return;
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
        foreach (var node in scene.Tree)
            SceneTree.Items.Add(BuildTreeItem(node, 0, scene));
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

    private TreeViewItem BuildTreeItem(SceneTreeNode node, int depth, ModelScene scene)
    {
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
            IsExpanded = depth == 0
        };
        item.PreviewMouseLeftButtonDown += OnHierarchyItemPreviewMouseDown;
        System.Windows.Automation.AutomationProperties.SetName(item, string.IsNullOrWhiteSpace(node.Name) ? "—" : node.Name);
        if (depth < 40)
        {
            foreach (var child in node.Children)
                item.Items.Add(BuildTreeItem(child, depth + 1, scene));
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
        _sceneSettings.RulerColor = ParseHexColor(_settings.RulerColor);
        _sceneSettings.RulerStyle = _settings.RulerStyle;
        _sceneSettings.WireColor = ParseHexColor(_settings.WireColor);
        _sceneSettings.WireOpacity = (float)Math.Clamp(_settings.WireOpacity, 0.0, 1.0);
        ThemeManager.Apply(_settings.Theme);
        ApplyInterfaceBackground();
        _sceneSettings.DoubleSided = _settings.DoubleSided;
        _sceneSettings.AnimationFpsCap = Math.Clamp(_settings.AnimationFpsCap, 1, 240);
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

    // ------------------------------------------------------------------ Window lifetime

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs().Skip(1).Where(a => !a.StartsWith("--")).ToArray();
        var files = args.Where(File.Exists).ToArray();

        if (files.Length >= 2)
            await EnterCompareWithFilesAsync(files[0], files[1]);
        else if (files.Length == 1)
            await LoadModelIntoSlotAsync(0, files[0]);
        else if (args.Length > 0)
            ShowToast(Loc.T("toast.missing"));

        if (!string.IsNullOrEmpty(_settings.EnvironmentPath) && File.Exists(_settings.EnvironmentPath))
            await LoadEnvironmentAsync(_settings.EnvironmentPath, persist: false);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Loc.LanguageChanged -= OnLanguageChanged;
        try { _effectsWindow?.Close(); } catch { /* ignore */ }
        CloseMeshTexturesWindow();
        CancelFolderDrag();
        _toastTimer.Stop();
        _uiTimer.Stop();
        try
        {
            _settings.Language = Loc.Language;
            _settings.ShowGrid = GridToggle.IsChecked == true;
            _settings.Shadows = ShadowToggle.IsChecked == true;
            _settings.SyncCamera = _syncCamera;
            _settings.MeasureUnit = _measureUnit;
            _settings.EnginePreset = _sceneSettings.EnginePreset;
            _settings.LightPreset = _sceneSettings.PresetId;
            _settings.Shading = _sceneSettings.Shading;
            _sceneSettings.InvertCamera = _settings.InvertCamera;
            _sceneSettings.ShowViewGizmo = _settings.ShowViewGizmo;
            _sceneSettings.ShowRuler = _settings.ShowRuler;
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
