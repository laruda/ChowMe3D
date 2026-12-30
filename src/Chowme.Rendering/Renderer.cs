using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Chowme.Core;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.PixelFormats;
using Veldrid;

namespace Chowme.Rendering;

/// <summary>Graphics backend used to present the viewport.</summary>
public enum RenderBackend
{
    D3D11 = 0,
    Vulkan = 1
}

/// <summary>Shape used to draw the bones of the pose overlay in the animation preview.</summary>
public enum BoneDisplayStyle
{
    Octahedral = 0,
    Stick = 1,
    Pyramid = 2,
    Box = 3,
    BBone = 4,
    Envelope = 5
}

public static class RenderBackendExtensions
{
    public static RenderBackend Parse(string? value)
        => string.Equals(value, "vulkan", StringComparison.OrdinalIgnoreCase) ? RenderBackend.Vulkan : RenderBackend.D3D11;

    public static string ToSettingValue(this RenderBackend backend)
        => backend == RenderBackend.Vulkan ? "vulkan" : "d3d11";
}

/// <summary>Veldrid renderer (Direct3D 11 or Vulkan). Geometry is baked in world space by the animator.</summary>
public sealed class Renderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SceneUniform
    {
        public Matrix4x4 ViewProj;
        public Matrix4x4 LightViewProj;
        public Vector4 CameraPos;
        public Vector4 KeyDirIntensity;
        public Vector4 KeyColor;
        public Vector4 FillDirIntensity;
        public Vector4 FillColor;
        public Vector4 RimDirIntensity;
        public Vector4 RimColor;
        public Vector4 AmbientSky;
        public Vector4 AmbientGround;
        public Vector4 BackgroundTop;
        public Vector4 BackgroundBottom;
        public Vector4 ShadowParams;
        public Vector4 Adjustments;
        public Vector4 CameraRight;
        public Vector4 CameraUp;
        public Vector4 CameraForward;
        public Vector4 EnvironmentParams;
        public Vector4 ShadingParams;
        public Vector4 PostParams;
        public Vector4 PostParams2;
        public Vector4 WireColor;
        public Vector4 BackgroundImageParams;
        public Vector4 OnionParams;      // x silhouette-only ghosts
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct MaterialUniform
    {
        public Vector4 BaseColorFactor;
        public Vector4 EmissiveFactorCutoff;
        public Vector4 Params;
        public Vector4 Flags;
        public Vector4 Flags2;
        public Vector4 ToonColorParams; // rgb shadeColor, w shadingShift
        public Vector4 ToonParams;      // x shadingToony, y rimFresnelPower, z rimLift, w rimLightingMix
        public Vector4 ToonRimColor;    // rgb rimColor, w isToon
        public Vector4 ShadingOverride; // x shading mode override (-1 inherit, 0 PBR, 1 Toon, 2 Anime), y 1 when active
        public Vector4 MapParams;       // x AO scale, y metallic scale, z roughness scale, w custom map flags (1 AO, 2 metallic, 4 roughness, 8 base color, 16 normal)
        public Vector4 MapParams2;      // x base color scale, y normal scale, z normal Y sign (+1 OpenGL, -1 DirectX)
        public Vector4 BaseColorTint;   // rgb custom base color tint
        // Effective values resolved on the CPU (global settings or the enabled object override).
        public Vector4 EffTweaks1;      // x toon cutoff, y softness, z shadow, w rim
        public Vector4 EffTweaks2;      // x anime highlight, y rim power, z rim lighting mix, w light color mix
        public Vector4 EffTweaks3;      // x outline width, y emissive boost, z shadow strength, w normal strength
        public Vector4 EffTweaks4;      // x specular scale, y highlight size, z highlight sharpness
        public Vector4 MatRimColor;     // rgb stylized rim color
        public Vector4 MatShadeColor;   // rgb shade tint
        public Vector4 MatHighlightColor; // rgb anime highlight color
        public Vector4 MatOutlineColor; // rgb outline color
        public Vector4 MapParams3;      // x matCap scale
        public Vector4 MatAnimeToggles;
        public Vector4 MatAnimeToggles2;
        public Vector4 MatAnimeToggles3;
        public Vector4 MatAnimeParams1;
        public Vector4 MatAnimeParams2;
        public Vector4 MatAnimeParams3;
        public Vector4 MatAnimeParams4;
        public Vector4 MatAnimeParams9;
        public Vector4 MatAnimeParams10;
        public Vector4 MatAnimeParams11;
        public Vector4 MatAnimeParams12;
        public Vector4 MatAnimeShadowEdgeColor;
        public Vector4 MatAnimeSecondShadeColor;
        public Vector4 MatAnimeSoftGradientColor;
        public Vector4 MatAnimeHairColor;
        public Vector4 MatAnimeEmissiveColor;
        public Vector4 MatAnimeMatCapColor;
        public Vector4 MatAnimeIndicatorColor;
        public Vector4 MatAnimeUpgradeColor;
        public Vector4 MatPbrParams;     // x parallax enabled, y parallax depth, z min layers, w max layers
    }

    /// <summary>GPU textures for one per-object custom map configuration.</summary>
    private sealed class MapOverrideGpu
    {
        public MapOverrideConfig Config = null!;
        public Texture? BaseColorTexture;
        public TextureView? BaseColorView;
        public Texture? NormalTexture;
        public TextureView? NormalView;
        public Texture? AoTexture;
        public TextureView? AoView;
        public Texture? MrTexture;
        public TextureView? MrView;
        public Texture? EmissiveTexture;
        public TextureView? EmissiveView;
        public Texture? MatCapTexture;
        public TextureView? MatCapView;
        public Texture? FaceTexture;
        public TextureView? FaceView;
        public Texture? HeightTexture;
        public TextureView? HeightView;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct OverlayVertex
    {
        public Vector3 Position;
        public Vector4 Color;
    }

    private sealed class MaterialGpu
    {
        public MaterialData Data = null!;
        public DeviceBuffer Buffer = null!;
        public ResourceSet Set = null!;
    }

    private sealed class MeshGpu
    {
        public MeshData Mesh = null!;
        public DeviceBuffer VertexBuffer = null!;
        public DeviceBuffer IndexBuffer = null!;
        public DeviceBuffer? TessVertexBuffer;
        public DeviceBuffer? TessIndexBuffer;
        public int TessIndexCount;
        public long TessKey;
        public DeviceBuffer? WireIndexBuffer;
        public int WireIndexCount;
        public MaterialGpu Material = null!;
        public int MeshIndex;
        public bool Visible = true;
        public bool IsBlend;
        public bool IsMask;
        public bool DoubleSided;
        public Vector3 Center;
        public int ShadingOverride = -1;
        public List<GhostLayer> OnionPast = new();
        public List<GhostLayer> OnionFuture = new();
        public int OnionVertexCount;
        public VertexData[]? OnionScratch;
        public GhostLayer? OnionReference;
    }

    private sealed class GhostLayer
    {
        public DeviceBuffer Vb = null!;
        public DeviceBuffer Ub = null!;
        public ResourceSet Set = null!;
    }

    private const uint ShadowMapSize = 2048;
    private const int VertexStride = 48;

    private readonly GraphicsDevice _device;
    private readonly CommandList _cl;
    private readonly ResourceFactory _factory;
    private readonly SceneSettings _settings;

    private readonly ResourceLayout _sceneLayout;
    private readonly ResourceLayout _materialLayout;
    private readonly ResourceLayout _envLayout;
    private readonly ResourceLayout _bgImageLayout;
    private readonly Sampler _bgImageSampler;
    private ResourceSet? _bgImageSet;
    private Texture? _bgImageTexture;
    private TextureView? _bgImageView;
    private string? _loadedBackgroundImagePath;
    private bool _bgImageActive;
    private float _bgImageAspect = 1f;
    private readonly Sampler _envSampler;
    private readonly Sampler _envMipSampler;
    private readonly Texture _envDummyTexture;
    private readonly TextureView _envDummyView;
    private ResourceSet _envSet = null!;
    private ResourceSet _envPbrSet = null!;
    private Texture? _envTexture;
    private TextureView? _envView;
    private EnvironmentMap? _loadedEnvironment;
    private int _envMipLevels = 1;
    private readonly DeviceBuffer _sceneBuffer;
    private readonly ResourceSet _sceneSet;

    private readonly Sampler _materialSampler;
    private readonly Sampler _shadowSampler;
    private readonly Texture _whiteTexture;
    private readonly Texture _defaultMatCapTexture;
    private readonly TextureView _defaultMatCapView;
    private string _matCapPresetBuilt = "";
    private readonly Texture _flatNormalTexture;
    private readonly TextureView _whiteView;
    private readonly TextureView _flatNormalView;

    private readonly Texture _shadowTexture;
    private readonly Texture _shadowDepthTexture;
    private readonly TextureView _shadowView;
    private readonly Framebuffer _shadowFramebuffer;
    private readonly OutputDescription _shadowOutputs;
    private readonly OutputDescription _mainOutputs;
    private readonly PixelFormat _colorFormat;
    private readonly PixelFormat _depthFormat;

    // One pipeline per shading variant (0 PBR, 1 Toon, 2 Anime) and surface kind.
    // The mesh's effective mode picks the pipeline on the CPU; the pixel shaders
    // no longer contain branches for the other modes.
    private readonly Pipeline?[] _opaqueSingle = new Pipeline?[3];
    private readonly Pipeline?[] _opaqueDouble = new Pipeline?[3];
    private readonly Pipeline?[] _blendSingle = new Pipeline?[3];
    private readonly Pipeline?[] _blendDouble = new Pipeline?[3];
    private readonly Shader?[] _shadingPS = new Shader?[3];
    // DXBC of Toon/Anime compiled on a worker thread only when that mode is first requested;
    // the device thread turns it into the one pipeline a mesh needs.
    private readonly byte[]?[] _shadingDxbc = new byte[3][];
    private readonly bool[] _shadingCompileStarted = new bool[3];
    private readonly bool[] _shadingCacheChecked = new bool[3];
    private Shader? _pbrVS;
    private VertexLayoutDescription _meshLayout;
    private RasterizerStateDescription _singleSidedRaster;
    private RasterizerStateDescription _doubleSidedRaster;
    private readonly Pipeline _wirePipeline;
    private readonly Pipeline _wireLinePipeline;
    private readonly Pipeline _emissivePipeline;
    private readonly Pipeline _faceOrientationPipeline;
    private readonly Pipeline _outlinePipeline;
    private readonly Pipeline _onionPipeline;
    private readonly Pipeline _onionXrayPipeline;
    private readonly Pipeline _shadowPipeline;
    private readonly Pipeline _backgroundPipeline;
    private readonly Pipeline _gridPipeline;
    private readonly Pipeline _overlayLinePipeline;
    private readonly Pipeline _overlayTriPipeline;
    private readonly Pipeline _overlayLineDepthPipeline;
    private readonly Pipeline _overlayTriDepthPipeline;
    private bool _poseXRay = true;
    private readonly Pipeline _gizmoLinePipeline;
    private readonly Pipeline _gizmoTriPipeline;
    private readonly Pipeline _postPipeline;
    private readonly ResourceLayout _postLayout;
    private readonly Sampler _postSampler;
    private ResourceSet? _postSet;
    private Texture? _flareTarget;
    private Texture? _flareTargetDepth;
    private TextureView? _flareTargetView;
    private Framebuffer? _flareTargetFb;
    private uint _flareTargetW;
    private uint _flareTargetH;
    private Texture? _sceneTargetColor;
    private TextureView? _sceneTargetColorView;
    private Texture? _sceneTargetDepth;
    private Framebuffer? _sceneTargetFb;
    private uint _sceneTargetW;
    private uint _sceneTargetH;
    private readonly Dictionary<MapOverrideConfig, MapOverrideGpu> _mapOverrides = new();
    private bool _alphaCapture;

    private readonly OrbitCamera _camera = new();
    private readonly List<MeshGpu> _meshes = new();
    private readonly List<MaterialGpu> _materials = new();
    private readonly Dictionary<TextureData, Texture> _textures = new();
    private readonly Dictionary<TextureData, TextureView> _textureViews = new();
    private readonly List<MeshGpu> _blendMeshes = new();

    private ModelScene? _scene;
    private SceneAnimator? _animator;
    private DeviceBuffer? _gridBuffer;
    private uint _gridVertexCount;
    private DeviceBuffer? _overlayBuffer;
    private int _overlayCapacity;
    private DeviceBuffer? _measureBuffer;
    private int _measureCapacity;
    private DeviceBuffer? _gizmoBuffer;
    private int _gizmoCapacity;
    private uint _overlayLineCount;
    private uint _overlayTriCount;
    private readonly List<OverlayVertex> _overlayScratch = new();
    private DeviceBuffer? _highlightBuffer;
    private DeviceBuffer? _poseBuffer;
    private int _poseCapacity;
    private readonly List<int> _poseHandles = new();
    private readonly HashSet<int> _poseModified = new();
    private int _poseSelectedNode = -1;
    private int _poseHoverNode = -1;
    private int _boneGizmoNode = -1;
    private BoneDisplayStyle _poseBoneStyle = BoneDisplayStyle.Octahedral;
    private int _boneGizmoMode;
    private int _boneGizmoHoverAxis = -1;
    private bool _boneGizmoWorldSpace;
    private bool _ikGizmoVisible;
    private Vector3 _ikGizmoOrigin;
    private Vector3[] _ikGizmoAxes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    private bool _ikTargetVisible;
    private Vector3 _ikTargetPosition;
    private bool _ikTargetHover;
    private readonly List<Vector3> _ikMultiTargets = new();
    private bool _ikMultiPivotVisible;
    private Vector3 _ikMultiPivot;
    private bool _ikPoleVisible;
    private Vector3 _ikPolePosition;
    private bool _ikPoleHover;
    private readonly List<Vector3> _ikSplineHandles = new();
    private int _ikSplineHoverIndex = -1;
    private readonly List<(Vector3[] Positions, Vector4 Color)> _ghostSkeletons = new();
    private readonly List<Vector3> _motionPathPoints = new();
    private readonly List<Vector3> _motionPathKeys = new();
    // Professional IK overlay: active chain, limit arcs, trail, onion keys, mirrored ghost and markers.
    private readonly List<Vector3> _ikChainPoints = new();
    private bool _ikChainTargetVisible;
    private Vector3 _ikChainTarget;
    private bool _ikChainPoleVisible;
    private Vector3 _ikChainPole;
    private float _ikChainReach;
    private readonly List<(Vector3 Origin, Vector3 Ref, Vector3 Axis, float Radius, float MinDeg, float MaxDeg, Vector4 Color)> _ikLimitArcs = new();
    private readonly List<Vector3> _ikTrailPoints = new();
    private readonly List<Vector3> _ikOnionPoints = new();
    private readonly List<Vector3> _ikMirrorPoints = new();
    private bool _ikMirrorTargetVisible;
    private Vector3 _ikMirrorTarget;
    private readonly List<Vector3> _ikMarkers = new();
    private bool _ikGroundMarkerVisible;
    private float _ikGroundMarkerY;
    private Vector3 _ikGroundMarkerCenter;
    private int _ikGroundMarkerState;
    private int _highlightCapacity;
    private int _highlightNode = -1;
    private readonly List<int> _outlineMeshes = new();
    private int _gizmoHoverAxis = -1;
    private int _gizmoHoverSign;
    private static readonly Vector3 FillLightDir = Vector3.Normalize(new Vector3(-0.62f, 0.28f, 0.72f));
    private static readonly Vector3 RimLightDir = Vector3.Normalize(new Vector3(0.35f, 0.55f, -0.85f));

    private readonly RenderBackend _backend;
    private readonly bool _isOffscreen;
    private Framebuffer? _offscreenFb;
    private Texture? _offscreenColor;
    private Texture? _offscreenDepth;
    private Texture? _offscreenStaging;

    private uint _width;
    private uint _height;
    private bool _dirty = true;
    // Hash of the global shader-tweak settings that are baked into each material UBO.
    // When it changes, RenderScene rebuilds every material so sliders affect all objects
    // that do not have an enabled object override.
    private int _globalShaderSignature = int.MinValue;
    private bool _visibilityDirty = true;
    private bool _disposed;

    private int _selectedMeshIndex = -1;
    private int _animationIndex = -1;
    private double _animationTime;
    private double _animFrameAccumulator;
    private bool _animationPlaying;
    private Matrix4x4 _lightViewProj = Matrix4x4.Identity;

    public ModelScene? Scene => _scene;
    public OrbitCamera Camera => _camera;
    public SceneSettings Settings => _settings;
    public int SelectedMeshIndex => _selectedMeshIndex;
    public int AnimationIndex => _animationIndex;
    public double AnimationTime => _animationTime;
    public bool IsAnimationPlaying => _animationPlaying;
    public double LastFrameMs { get; private set; }
    public long RenderedFrames { get; private set; }
    public int LastTriangles { get; private set; }
    public int LastVisibleMeshes { get; private set; }
    /// <summary>Name and triangle count of each visible mesh in the last frame (top entries are used by the live overlay).</summary>
    public IReadOnlyList<(string Name, int Triangles)> LastVisibleMeshStats { get; private set; } = Array.Empty<(string, int)>();
    public bool Loop { get; set; } = true;
    /// <summary>Optional renderer whose playback time this renderer follows (synchronized comparison playback).</summary>
    public Renderer? TimeMaster { get; set; }
    public double PlaybackSpeed { get; set; } = 1.0;
    public uint PixelWidth => _width;
    public uint PixelHeight => _height;
    public event Action? PlaybackStopped;
    public event Action? SettingsChangedFromRenderer;
    /// <summary>Optional diagnostics sink (set by the app to the shared input log).</summary>
    public static Action<string>? DiagLog { get; set; }

    /// <summary>Called by the viewport after Alt+drag changes the key light.</summary>
    public void NotifySettingsChangedFromRenderer() => SettingsChangedFromRenderer?.Invoke();

    public Vector3? MeasureStart { get; private set; }
    public Vector3? MeasureEnd { get; private set; }
    public bool HasMeasurement => MeasureStart.HasValue && MeasureEnd.HasValue;
    public event Action? MeasurementChanged;

    static Renderer()
    {
        // Veldrid's Vulkan loader asks .NET for unversioned "libdl". On modern glibc (Ubuntu 24.04+)
        // only libdl.so.2 exists, so resolve that name (or libc, where libdl was merged) instead.
        if (!OperatingSystem.IsWindows())
        {
            // The Vulkan bindings (vk.dll) and Veldrid each resolve their own native imports.
            try { NativeLibrary.SetDllImportResolver(typeof(GraphicsDevice).Assembly, ResolveLinuxNativeLibrary); }
            catch (InvalidOperationException) { /* another renderer already registered it */ }
            try { NativeLibrary.SetDllImportResolver(Assembly.Load("vk"), ResolveLinuxNativeLibrary); }
            catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException) { /* best effort */ }
        }
    }

    private static IntPtr ResolveLinuxNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName is "libdl" or "libdl.so" or "dl")
        {
            foreach (string candidate in new[] { "libdl.so.2", "libc.so.6" })
            {
                if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out IntPtr handle)) return handle;
            }
        }
        return IntPtr.Zero;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    public Renderer(IntPtr hwnd, uint width, uint height, SceneSettings settings)
        : this(hwnd, width, height, settings, RenderBackend.D3D11) { }

    public Renderer(IntPtr hwnd, uint width, uint height, SceneSettings settings, RenderBackend backend)
        : this(width, height, settings, backend, hwnd, offscreen: false) { }

    /// <summary>Creates a windowless Vulkan device that renders into an offscreen texture (used on Linux).</summary>
    public Renderer(uint width, uint height, SceneSettings settings)
        : this(width, height, settings, RenderBackend.Vulkan, IntPtr.Zero, offscreen: true) { }

    private Renderer(uint width, uint height, SceneSettings settings, RenderBackend backend, IntPtr hwnd, bool offscreen)
    {
        _settings = settings;
        _backend = backend;
        _isOffscreen = offscreen;
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);

        var options = new GraphicsDeviceOptions(false, PixelFormat.D32_Float_S8_UInt, false)
        {
            ResourceBindingModel = ResourceBindingModel.Improved,
            SyncToVerticalBlank = false
        };
        if (offscreen)
        {
            _device = GraphicsDevice.CreateVulkan(options);
        }
        else if (backend == RenderBackend.Vulkan)
        {
            var source = Veldrid.Vk.VkSurfaceSource.CreateWin32(GetModuleHandleW(null), hwnd);
            _device = GraphicsDevice.CreateVulkan(options, source, _width, _height);
        }
        else
        {
            _device = GraphicsDevice.CreateD3D11(options, hwnd, _width, _height);
        }
        try
        {
            _factory = _device.ResourceFactory;
            _cl = _factory.CreateCommandList();

            if (offscreen)
            {
                _colorFormat = PixelFormat.R8_G8_B8_A8_UNorm;
                _depthFormat = PixelFormat.D32_Float_S8_UInt;
                CreateOffscreenTargets();
            }
            else
            {
                var swapFb = _device.MainSwapchain.Framebuffer;
                _colorFormat = swapFb.ColorTargets[0].Target.Format;
                _depthFormat = swapFb.DepthTarget?.Target.Format ?? PixelFormat.D32_Float_S8_UInt;
            }

            _mainOutputs = new OutputDescription
            {
                DepthAttachment = new OutputAttachmentDescription(_depthFormat),
                ColorAttachments = new[] { new OutputAttachmentDescription(_colorFormat) },
                SampleCount = TextureSampleCount.Count1
            };
            _shadowOutputs = new OutputDescription
            {
                DepthAttachment = new OutputAttachmentDescription(PixelFormat.D32_Float_S8_UInt),
                ColorAttachments = new[] { new OutputAttachmentDescription(PixelFormat.R32_Float) },
                SampleCount = TextureSampleCount.Count1
            };

            // Layout 0: scene constants. Layout 1: material constants + textures + samplers.
            _sceneLayout = _factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("SceneCB", ResourceKind.UniformBuffer, ShaderStages.Vertex | ShaderStages.Fragment)));

            _materialLayout = _factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("MaterialCB", ResourceKind.UniformBuffer, ShaderStages.Vertex | ShaderStages.Fragment),
                new ResourceLayoutElementDescription("BaseColorTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("NormalTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("MetalRoughTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("OcclusionTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("EmissiveTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("ShadowMap", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("MatCapTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("FaceTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("HeightTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("MatSampler", ResourceKind.Sampler, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("ShadowSampler", ResourceKind.Sampler, ShaderStages.Fragment)));

            // Contrato CPU/GPU: si alguien añade un campo al struct C# sin añadirlo al
            // cbuffer HLSL (o al contrario), el arranque falla aquí con el nombre del buffer.
            ShaderRegistry.ValidateBuffer("SceneCB", Marshal.SizeOf<SceneUniform>());
            ShaderRegistry.ValidateBuffer("MaterialCB", Marshal.SizeOf<MaterialUniform>());

            _sceneBuffer = _factory.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<SceneUniform>(), BufferUsage.UniformBuffer | BufferUsage.Dynamic));
            _sceneSet = _factory.CreateResourceSet(new ResourceSetDescription(_sceneLayout, _sceneBuffer));

            // Layout for the HDR environment map used by the background shader.
            _envLayout = _factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("EnvTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("EnvSampler", ResourceKind.Sampler, ShaderStages.Fragment)));
            _envSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Wrap,
                AddressModeV = SamplerAddressMode.Clamp,
                AddressModeW = SamplerAddressMode.Clamp,
                Filter = SamplerFilter.MinLinear_MagLinear_MipLinear,
                MinimumLod = 0,
                MaximumLod = 0,
                LodBias = 0
            });
            // Layout for the optional custom background image (background pass only).
            _bgImageLayout = _factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("BgImageTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("BgImageSampler", ResourceKind.Sampler, ShaderStages.Fragment)));
            _bgImageSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Clamp,
                AddressModeV = SamplerAddressMode.Clamp,
                AddressModeW = SamplerAddressMode.Clamp,
                Filter = SamplerFilter.MinLinear_MagLinear_MipLinear,
                MinimumLod = 0,
                MaximumLod = 0,
                LodBias = 0
            });
            _envDummyTexture = _factory.CreateTexture(TextureDescription.Texture2D(1, 1, 1, 1, PixelFormat.R16_G16_B16_A16_Float, TextureUsage.Sampled));
            _device.UpdateTexture(_envDummyTexture, new byte[8], 0, 0, 0, 1, 1, 1, 0, 0);
            _envDummyView = _factory.CreateTextureView(_envDummyTexture);
            _envSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envDummyView, _envSampler));
            _envMipSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Wrap,
                AddressModeV = SamplerAddressMode.Clamp,
                AddressModeW = SamplerAddressMode.Clamp,
                Filter = SamplerFilter.MinLinear_MagLinear_MipLinear,
                MinimumLod = 0,
                MaximumLod = 12,
                LodBias = 0
            });
            _envPbrSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envDummyView, _envMipSampler));

            _materialSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Wrap,
                AddressModeV = SamplerAddressMode.Wrap,
                AddressModeW = SamplerAddressMode.Wrap,
                Filter = SamplerFilter.MinLinear_MagLinear_MipLinear,
                MaximumAnisotropy = 8,
                MinimumLod = 0,
                MaximumLod = 12,
                LodBias = 0
            });
            _shadowSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Clamp,
                AddressModeV = SamplerAddressMode.Clamp,
                AddressModeW = SamplerAddressMode.Clamp,
                Filter = SamplerFilter.MinPoint_MagPoint_MipPoint,
                MinimumLod = 0,
                MaximumLod = 0,
                LodBias = 0
            });

            _whiteTexture = _factory.CreateTexture(TextureDescription.Texture2D(1, 1, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
            _device.UpdateTexture(_whiteTexture, new byte[] { 255, 255, 255, 255 }, 0, 0, 0, 1, 1, 1, 0, 0);
            _whiteView = _factory.CreateTextureView(_whiteTexture);
            // Neutral MatCap sphere used whenever MatCap is enabled without a custom MatCap map.
            const int matCapSize = 128;
            _defaultMatCapTexture = _factory.CreateTexture(TextureDescription.Texture2D(matCapSize, matCapSize, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
            _device.UpdateTexture(_defaultMatCapTexture, BuildDefaultMatCapPixels(matCapSize, "neutral"), 0, 0, 0, matCapSize, matCapSize, 1, 0, 0);
            _defaultMatCapView = _factory.CreateTextureView(_defaultMatCapTexture);
            _matCapPresetBuilt = "neutral";
            _bgImageSet = _factory.CreateResourceSet(new ResourceSetDescription(_bgImageLayout, _whiteView, _bgImageSampler));

            _flatNormalTexture = _factory.CreateTexture(TextureDescription.Texture2D(1, 1, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
            _device.UpdateTexture(_flatNormalTexture, new byte[] { 128, 128, 255, 255 }, 0, 0, 0, 1, 1, 1, 0, 0);
            _flatNormalView = _factory.CreateTextureView(_flatNormalTexture);

            _shadowTexture = _factory.CreateTexture(TextureDescription.Texture2D(ShadowMapSize, ShadowMapSize, 1, 1, PixelFormat.R32_Float, TextureUsage.RenderTarget | TextureUsage.Sampled));
            _shadowView = _factory.CreateTextureView(_shadowTexture);
            _shadowDepthTexture = _factory.CreateTexture(TextureDescription.Texture2D(ShadowMapSize, ShadowMapSize, 1, 1, PixelFormat.D32_Float_S8_UInt, TextureUsage.DepthStencil));
            _shadowFramebuffer = _factory.CreateFramebuffer(new FramebufferDescription(_shadowDepthTexture, _shadowTexture));

            // Layout for the post-processing pass (scene texture, sampler and emissive bloom source).
            _postLayout = _factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("PostTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("PostSampler", ResourceKind.Sampler, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("FlareTex", ResourceKind.TextureReadOnly, ShaderStages.Fragment)));
            _postSampler = _factory.CreateSampler(new SamplerDescription
            {
                AddressModeU = SamplerAddressMode.Clamp,
                AddressModeV = SamplerAddressMode.Clamp,
                AddressModeW = SamplerAddressMode.Clamp,
                Filter = SamplerFilter.MinLinear_MagLinear_MipLinear,
                MinimumLod = 0,
                MaximumLod = 0,
                LodBias = 0
            });

            BuildPipelines(
                out _wirePipeline, out _wireLinePipeline, out _emissivePipeline, out _faceOrientationPipeline, out _outlinePipeline, out _shadowPipeline, out _backgroundPipeline, out _gridPipeline,
                out _overlayLinePipeline, out _overlayTriPipeline, out _gizmoLinePipeline, out _gizmoTriPipeline, out _postPipeline, out _onionPipeline, out _onionXrayPipeline,
                out _overlayLineDepthPipeline, out _overlayTriDepthPipeline);

            _dirty = true;
        }
        catch
        {
            _device.Dispose();
            throw;
        }
    }

    private Shader MakeShader(string shaderName, ShaderStages stage, string hlsl, string entry, params IReadOnlyList<ShaderLayoutBinding>[] layouts)
        => MakeShader(shaderName, stage, hlsl, entry, null, layouts);

    private Shader MakeShader(string shaderName, ShaderStages stage, string hlsl, string entry, byte[]? dxbc, IReadOnlyList<ShaderLayoutBinding>[] layouts)
    {
        string shaderId = $"{shaderName}.{entry}";
        var variant = ShaderRegistry.ValidateShader(
            shaderId, entry, stage == ShaderStages.Vertex ? "vertex" : "fragment", layouts);
        byte[] bytes = _backend == RenderBackend.Vulkan
            ? ShaderRegistry.LoadSpirv(variant)
            : dxbc ?? Encoding.UTF8.GetBytes(hlsl);
        return _factory.CreateShader(new ShaderDescription(stage, bytes, entry));
    }

    // D3DCompile entry from the Windows shader compiler DLL (the same compiler Veldrid uses for HLSL).
    // It does not touch the device, so it can run on a worker thread.
    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3DCompile(
        byte[] srcData, IntPtr srcDataSize, IntPtr sourceName, IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint, [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags1, uint flags2, out IntPtr code, out IntPtr errorMessages);

    private const uint D3DCompileOptimizationLevel3 = 0x8000;

    private static unsafe byte[]? CompilePixelShaderToDxbc(string hlsl, string entry)
    {
        byte[] source = Encoding.UTF8.GetBytes(hlsl);
        int hr = D3DCompile(source, (IntPtr)source.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            entry, "ps_5_0", D3DCompileOptimizationLevel3, 0, out IntPtr code, out IntPtr errors);
        if (errors != IntPtr.Zero) Marshal.Release(errors);
        if (hr < 0 || code == IntPtr.Zero)
        {
            if (code != IntPtr.Zero) Marshal.Release(code);
            return null;
        }
        try
        {
            // ID3D10Blob: GetBufferPointer is vtable slot 3, GetBufferSize is slot 4.
            IntPtr* vtbl = *(IntPtr**)code;
            var getBufferPointer = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)vtbl[3];
            var getBufferSize = (delegate* unmanaged[Stdcall]<IntPtr, nuint>)vtbl[4];
            int size = (int)getBufferSize(code);
            byte[] bytes = new byte[size];
            Marshal.Copy(getBufferPointer(code), bytes, 0, size);
            return bytes;
        }
        finally
        {
            Marshal.Release(code);
        }
    }

    private GraphicsPipelineDescription ShadingPipelineDesc(ShaderSetDescription shaderSet, RasterizerStateDescription raster, BlendStateDescription blend, DepthStencilStateDescription depth) => new()
    {
        BlendState = blend,
        DepthStencilState = depth,
        RasterizerState = raster,
        PrimitiveTopology = PrimitiveTopology.TriangleList,
        ShaderSet = shaderSet,
        ResourceLayouts = new[] { _sceneLayout, _materialLayout, _envLayout },
        Outputs = _mainOutputs
    };

    private static string ShadingCachePath(string name, string hlsl)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(hlsl));
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chowme", "cache", "shaders");
        try { Directory.CreateDirectory(dir); } catch { /* cache is optional */ }
        return Path.Combine(dir, $"{name}-{Convert.ToHexString(hash)[..16].ToLowerInvariant()}.dxbc");
    }

    private static byte[]? TryReadShadingCache(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length > 16) return bytes;
            }
        }
        catch { /* cache is optional */ }
        return null;
    }

    // Compiles one Toon/Anime pixel shader to DXBC on a worker thread. It never runs at startup and never
    // blocks the viewport: meshes of that mode keep drawing with PBR until the bytecode is ready.
    private void StartShadingCompile(int mode)
    {
        if (_backend != RenderBackend.D3D11 || mode <= 0 || mode > 2 || _disposed) return;
        if (_shadingCompileStarted[mode] || Volatile.Read(ref _shadingDxbc[mode]) != null) return;
        _shadingCompileStarted[mode] = true;
        string name = mode == 1 ? "toon" : "anime";
        string hlsl = mode == 1 ? Shaders.ToonVariantHlsl : Shaders.AnimeVariantHlsl;
        string cachePath = ShadingCachePath(name, hlsl);
        Task.Run(() =>
        {
            if (_disposed) return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                byte[]? dxbc = TryReadShadingCache(cachePath);
                bool cached = dxbc != null;
                if (dxbc == null)
                {
                    dxbc = CompilePixelShaderToDxbc(hlsl, "PSMain");
                    if (dxbc != null)
                    {
                        try { File.WriteAllBytes(cachePath, dxbc); } catch { /* cache is optional */ }
                    }
                }
                if (dxbc == null) return;
                Volatile.Write(ref _shadingDxbc[mode], dxbc);
                DiagLog?.Invoke($"shading-compile mode={mode} cached={cached} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:0}");
            }
            catch { /* fall back to PBR */ }
        });
    }

    private Pipeline? GetExistingShadingPipeline(int mode, bool doubleSided, bool blend)
        => blend ? (doubleSided ? _blendDouble[mode] : _blendSingle[mode]) : (doubleSided ? _opaqueDouble[mode] : _opaqueSingle[mode]);

    private void SetShadingPipeline(int mode, bool doubleSided, bool blend, Pipeline pipeline)
    {
        if (blend)
        {
            if (doubleSided) _blendDouble[mode] = pipeline; else _blendSingle[mode] = pipeline;
        }
        else
        {
            if (doubleSided) _opaqueDouble[mode] = pipeline; else _opaqueSingle[mode] = pipeline;
        }
    }

    // Returns true when the fragment shader of the mode exists. D3D11 Toon/Anime shaders compile on a
    // worker thread on first request; until then the caller draws the mesh with PBR (no freeze).
    private bool EnsureShadingShader(int mode)
    {
        if (mode <= 0) return true;
        if (_shadingPS[mode] != null) return true;
        string name = mode == 1 ? "toon" : "anime";
        if (_backend == RenderBackend.D3D11)
        {
            string hlsl = mode == 1 ? Shaders.ToonVariantHlsl : Shaders.AnimeVariantHlsl;
            byte[]? dxbc = Volatile.Read(ref _shadingDxbc[mode]);
            if (dxbc == null && !_shadingCacheChecked[mode])
            {
                _shadingCacheChecked[mode] = true;
                dxbc = TryReadShadingCache(ShadingCachePath(name, hlsl));
                if (dxbc != null) Volatile.Write(ref _shadingDxbc[mode], dxbc);
            }
            if (dxbc == null)
            {
                StartShadingCompile(mode);
                return false;
            }
            _shadingPS[mode] = MakeShader(name, ShaderStages.Fragment, hlsl, "PSMain", dxbc, ShaderLayouts.Pbr);
        }
        else
        {
            string hlsl = mode == 1 ? Shaders.ToonVariantHlsl : Shaders.AnimeVariantHlsl;
            _shadingPS[mode] = MakeShader(name, ShaderStages.Fragment, hlsl, "PSMain", null, ShaderLayouts.Pbr);
        }
        return _shadingPS[mode] != null;
    }

    // Builds only the shading pipeline a mesh needs (mode x double-sided x blend) on first use. PBR, Toon and
    // Anime pipelines are never created at viewport start, so opening the app or the editor stays fast.
    private Pipeline GetShadingPipeline(int mode, bool doubleSided, bool blend)
    {
        mode = Math.Clamp(mode, 0, 2);
        var existing = GetExistingShadingPipeline(mode, doubleSided, blend);
        if (existing != null) return existing;
        if (!EnsureShadingShader(mode))
            return GetShadingPipeline(0, doubleSided, blend);
        long start = Stopwatch.GetTimestamp();
        var set = new ShaderSetDescription(new[] { _meshLayout }, new[] { _pbrVS!, _shadingPS[mode]! });
        var raster = doubleSided ? _doubleSidedRaster : _singleSidedRaster;
        var blendState = blend ? BlendStateDescription.SingleAlphaBlend : BlendStateDescription.SingleDisabled;
        var depth = blend ? DepthStencilStateDescription.DepthOnlyLessEqualRead : DepthStencilStateDescription.DepthOnlyLessEqual;
        var pipeline = _factory.CreateGraphicsPipeline(ShadingPipelineDesc(set, raster, blendState, depth));
        SetShadingPipeline(mode, doubleSided, blend, pipeline);
        DiagLog?.Invoke($"shading-build mode={mode} double={doubleSided} blend={blend} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:0}");
        return pipeline;
    }

    private void BuildPipelines(
        out Pipeline wire, out Pipeline wireLine, out Pipeline emissive, out Pipeline faceOrientation, out Pipeline outline, out Pipeline shadow, out Pipeline background, out Pipeline grid,
        out Pipeline overlayLine, out Pipeline overlayTri, out Pipeline gizmoLine, out Pipeline gizmoTri, out Pipeline post, out Pipeline onion, out Pipeline onionXray,
        out Pipeline overlayLineDepth, out Pipeline overlayTriDepth)
    {
        // Vertex layouts
        var meshLayout = _meshLayout = new VertexLayoutDescription(
            (uint)VertexStride,
            new VertexElementDescription("Position", VertexElementSemantic.Position, VertexElementFormat.Float3),
            new VertexElementDescription("Normal", VertexElementSemantic.Normal, VertexElementFormat.Float3),
            new VertexElementDescription("TexCoord", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
            new VertexElementDescription("Color", VertexElementSemantic.Color, VertexElementFormat.Float4));

        var overlayLayout = new VertexLayoutDescription(
            (uint)Marshal.SizeOf<OverlayVertex>(),
            new VertexElementDescription("Position", VertexElementSemantic.Position, VertexElementFormat.Float3),
            new VertexElementDescription("Color", VertexElementSemantic.Color, VertexElementFormat.Float4));

        var pbrVS = MakeShader("pbr", ShaderStages.Vertex, Shaders.SharedPassesHlsl, "VSMain", ShaderLayouts.Pbr);
        _pbrVS = pbrVS;
        // Separate compiled variants: each source includes the shared material common
        // code and a compile-time define keeps only that mode's fragment code.
        // PBR is compiled now; Toon and Anime pipelines are built on first use.
        var pbrPS = MakeShader("pbr", ShaderStages.Fragment, Shaders.PbrVariantHlsl, "PSMain", ShaderLayouts.Pbr);
        _shadingPS[0] = pbrPS;
        var wirePS = MakeShader("pbr", ShaderStages.Fragment, Shaders.SharedPassesHlsl, "WirePS", ShaderLayouts.Simple);
        var emissivePS = MakeShader("pbr", ShaderStages.Fragment, Shaders.SharedPassesHlsl, "EmissivePS", ShaderLayouts.SceneMaterial);
        var onionPS = MakeShader("pbr", ShaderStages.Fragment, Shaders.SharedPassesHlsl, "OnionPS", ShaderLayouts.SceneMaterial);
        var faceVS = MakeShader("face", ShaderStages.Vertex, Shaders.FaceOrientationHlsl, "VS", ShaderLayouts.Simple);
        var facePS = MakeShader("face", ShaderStages.Fragment, Shaders.FaceOrientationHlsl, "PS", ShaderLayouts.Simple);
        var outlineVS = MakeShader("outline", ShaderStages.Vertex, Shaders.OutlineHlsl, "OutlineVS", ShaderLayouts.SceneMaterial);
        var outlinePS = MakeShader("outline", ShaderStages.Fragment, Shaders.OutlineHlsl, "OutlinePS", ShaderLayouts.SceneMaterial);
        var shadowVS = MakeShader("shadow", ShaderStages.Vertex, Shaders.ShadowHlsl, "ShadowVS", ShaderLayouts.Simple);
        var shadowPS = MakeShader("shadow", ShaderStages.Fragment, Shaders.ShadowHlsl, "ShadowPS", ShaderLayouts.Simple);
        var bgVS = MakeShader("background", ShaderStages.Vertex, Shaders.BackgroundHlsl, "VS", ShaderLayouts.Background);
        var bgPS = MakeShader("background", ShaderStages.Fragment, Shaders.BackgroundHlsl, "PS", ShaderLayouts.Background);
        var overlayVS = MakeShader("overlay", ShaderStages.Vertex, Shaders.OverlayHlsl, "VS", ShaderLayouts.Simple);
        var overlayPS = MakeShader("overlay", ShaderStages.Fragment, Shaders.OverlayHlsl, "PS", ShaderLayouts.Simple);
        // Post-pass overlays (ruler, light gizmos, view indicator) use the Vulkan screen-Y flip VS because
        // Vulkan's clip space is Y-down. The ground grid renders inside the scene pass, so it stays unflipped.
        var overlayFlipVS = MakeShader("overlay_flip", ShaderStages.Vertex, Shaders.OverlayHlsl, "VS", ShaderLayouts.Simple);
        var postVS = MakeShader("post", ShaderStages.Vertex, Shaders.PostHlsl, "VS", ShaderLayouts.Post);
        var postPS = MakeShader("post", ShaderStages.Fragment, Shaders.PostHlsl, "PS", ShaderLayouts.Post);

        var wireShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { pbrVS, wirePS });
        var emissiveShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { pbrVS, emissivePS });
        var onionShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { pbrVS, onionPS });
        var faceShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { faceVS, facePS });
        var outlineShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { outlineVS, outlinePS });
        var shadowShaderSet = new ShaderSetDescription(new[] { meshLayout }, new[] { shadowVS, shadowPS });
        var bgShaderSet = new ShaderSetDescription(Array.Empty<VertexLayoutDescription>(), new[] { bgVS, bgPS });
        var overlayShaderSet = new ShaderSetDescription(new[] { overlayLayout }, new[] { overlayVS, overlayPS });
        var overlayFlipShaderSet = new ShaderSetDescription(new[] { overlayLayout }, new[] { overlayFlipVS, overlayPS });
        var postShaderSet = new ShaderSetDescription(Array.Empty<VertexLayoutDescription>(), new[] { postVS, postPS });

        // Vulkan's Y-down clip space reverses the screen winding relative to Direct3D.
        var frontFace = _backend == RenderBackend.Vulkan ? FrontFace.Clockwise : FrontFace.CounterClockwise;
        var singleSided = new RasterizerStateDescription(FaceCullMode.Back, PolygonFillMode.Solid, frontFace, true, false);
        var doubleSided = new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Solid, frontFace, true, false);
        var wireRaster = new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Wireframe, frontFace, true, false);
        var frontCullRaster = new RasterizerStateDescription(FaceCullMode.Front, PolygonFillMode.Solid, frontFace, true, false);
        var noCull = new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Solid, frontFace, true, false);

        _singleSidedRaster = singleSided;
        _doubleSidedRaster = doubleSided;

        wire = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = wireRaster,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = wireShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        // Line-list wireframe that follows the original polygon edges (no triangulation diagonals).
        wireLine = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.LineList,
            ShaderSet = wireShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        // Emissive-only pass drawn into the bloom source target: mesh lights and emissive
        // materials feed the flare without copying the whole mesh silhouette.
        emissive = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqual,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = emissiveShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _materialLayout },
            Outputs = _mainOutputs
        });

        faceOrientation = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = faceShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        outline = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqual,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = outlineShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _materialLayout },
            Outputs = _mainOutputs
        });

        // Onion-skin ghosts: alpha-blended, no depth write, both faces.
        onion = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = onionShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _materialLayout },
            Outputs = _mainOutputs
        });
        // Same ghosts without depth test: used when depth spacing moves them through the model,
        // so past and future layers stay visible instead of being hidden by the main mesh.
        onionXray = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = onionShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _materialLayout },
            Outputs = _mainOutputs
        });

        shadow = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            // Depth test keeps only the nearest surface to the light in the shadow map.
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqual,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = shadowShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _shadowOutputs
        });

        background = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = bgShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _envLayout, _bgImageLayout },
            Outputs = _mainOutputs
        });

        grid = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.LineList,
            ShaderSet = overlayShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        overlayLine = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.LineList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        overlayTri = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        gizmoLine = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.LineList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        gizmoTri = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        // Depth-tested pose overlays: bones and handles are hidden behind the mesh when X-ray view is off.
        overlayLineDepth = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.LineList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        overlayTriDepth = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.DepthOnlyLessEqualRead,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = overlayFlipShaderSet,
            ResourceLayouts = new[] { _sceneLayout },
            Outputs = _mainOutputs
        });

        post = _factory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = BlendStateDescription.SingleDisabled,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = noCull,
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ShaderSet = postShaderSet,
            ResourceLayouts = new[] { _sceneLayout, _postLayout },
            Outputs = _mainOutputs
        });
    }

    public void MarkDirty() => _dirty = true;

    /// <summary>Requests a refresh of per-mesh visibility from the scene hierarchy.</summary>
    public void InvalidateVisibility()
    {
        _visibilityDirty = true;
        _dirty = true;
    }

    private void UpdateVisibility()
    {
        _visibilityDirty = false;
        if (_scene == null) { foreach (var item in _meshes) item.Visible = true; return; }
        foreach (var item in _meshes)
            item.Visible = !_scene.IsMeshHidden(item.MeshIndex, item.Mesh.NodeIndex);
    }

    /// <summary>Refreshes per-mesh shading overrides chosen in the Model tab or the Object textures Shader tab.</summary>
    private void UpdateShadingOverrides()
    {
        if (_scene == null) return;
        int globalSignature = ComputeGlobalShaderSignature();
        bool globalChanged = globalSignature != _globalShaderSignature;
        if (globalChanged) _globalShaderSignature = globalSignature;
        foreach (var item in _meshes)
        {
            int ov = EffectiveOverrideMode(item);
            // Map configuration stays valid here; map changes are applied through RefreshCustomMaps.
            if (!globalChanged && ov == item.ShadingOverride) continue;
            item.ShadingOverride = ov;
            _device.UpdateBuffer(item.Material.Buffer, 0, BuildMaterialUniform(item.Material.Data, ov, MapConfigFor(item), ShaderConfigFor(item)));
        }
    }

    /// <summary>Signature of every global setting resolved into MaterialUniform when no object override is enabled.</summary>
    private int ComputeGlobalShaderSignature()
    {
        var s = _settings;
        var h = new HashCode();
        void F(float v) => h.Add(v);
        void B(bool v) => h.Add(v);
        void V(Vector3 v) => h.Add(v);
        F(s.ToonCutoff); F(s.ToonSoftness); F(s.ToonShadow); F(s.ToonRim);
        F(s.ToonHighlight); F(s.ToonRimPower); F(s.ToonRimLightingMix); F(s.ToonLightMix);
        F(s.OutlineWidth); F(s.EmissiveBoost); F(s.ShadowStrength); F(s.NormalStrength); F(s.SpecularScale);
        F(s.ToonHighlightSize); F(s.ToonHighlightSharpness);
        V(s.ToonRimColor); V(s.ToonShadeColor); V(s.ToonHighlightColor); V(s.OutlineColor);
        B(s.ShadowEdge); B(s.ThreeShade); B(s.SoftGradient);
        B(s.MatCapEnabled); F(s.MatCapRotationDeg); B(s.SoftLight);
        B(s.FaceMode); B(s.Indicator); B(s.Upgrade);
        F(s.AnimeShadowSoftness); F(s.AnimeTextureBrightness); B(s.AnimeReceiveShadow); F(s.AnimeAlphaValue);
        F(s.SecondShadeThreshold); F(s.SecondShadeSmooth); F(s.SoftGradientIntensity); F(s.SoftGradientRange);
        F(s.MetalIntensity); F(s.HairHighlightValue); F(s.SoftLightHighlight); B(s.AnimeRimUseLightColor);
        F(s.MatCapIntensity); F(s.MatCapHue); B(s.MatCapMultiply);
        F(s.FaceShadowUVScale); B(s.FlipUvFace);
        F(s.FaceShadowUVOffsetX); F(s.FaceShadowUVOffsetY); F(s.IndicatorStrength); F(s.IndicatorFresnelPower);
        F(s.UpgradeActive); F(s.UpgradeIntensity); F(s.UpgradeMinBrightness);
        F(s.ShadowEdgeIntensity); F(s.ShadowEdgeWidth); F(s.AnimeEmissiveIntensity);
        V(s.ShadowEdgeColor); V(s.SecondShadeColor); V(s.SoftGradientColor); V(s.HairColor); V(s.AnimeEmissiveColor);
        B(s.ParallaxEnabled); F(s.ParallaxDepth); F(s.ParallaxMinLayers); F(s.ParallaxMaxLayers);
        return h.ToHashCode();
    }

    private int EffectiveOverrideMode(MeshGpu item)
        => ShaderConfigFor(item)?.ShadingMode ?? (_scene?.ResolveShadingOverride(item.MeshIndex, item.Mesh.NodeIndex) ?? -1);

    private int EffectiveShadingMode(MeshGpu item)
        => item.ShadingOverride >= 0 ? item.ShadingOverride : _settings.ShadingMode;

    private float EffectiveOutlineWidth(MeshGpu item)
        => ShaderConfigFor(item)?.OutlineWidth ?? _settings.OutlineWidth;

    public void Resize(uint width, uint height)
    {
        if (_disposed) return;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == _width && height == _height) return;
        _width = width;
        _height = height;
        if (_isOffscreen) CreateOffscreenTargets();
        else _device.ResizeMainWindow(width, height);
        _dirty = true;
    }

    private void CreateOffscreenTargets()
    {
        _offscreenFb?.Dispose();
        _offscreenColor?.Dispose();
        _offscreenDepth?.Dispose();
        _offscreenStaging?.Dispose();
        _offscreenFb = null;
        _offscreenColor = null;
        _offscreenDepth = null;
        _offscreenStaging = null;
        if (_disposed || !_isOffscreen) return;

        _offscreenColor = _factory.CreateTexture(TextureDescription.Texture2D(_width, _height, 1, 1, _colorFormat,
            TextureUsage.RenderTarget | TextureUsage.Sampled));
        _offscreenDepth = _factory.CreateTexture(TextureDescription.Texture2D(_width, _height, 1, 1, _depthFormat,
            TextureUsage.DepthStencil));
        _offscreenFb = _factory.CreateFramebuffer(new FramebufferDescription(_offscreenDepth, _offscreenColor));
        _offscreenStaging = _factory.CreateTexture(TextureDescription.Texture2D(_width, _height, 1, 1, _colorFormat, TextureUsage.Staging));
    }

    // ------------------------------------------------------------------ Scene resources

    /// <summary>Rebuilds scene GPU resources (for example after toggling BC7 compression) while keeping camera and animation state.</summary>
    public void ReloadSceneResources()
    {
        if (_disposed || _scene == null) return;
        var scene = _scene;
        int anim = _animationIndex;
        double time = _animationTime;
        bool playing = _animationPlaying;
        DisposeSceneResources();
        DisposeMapOverrides();
        _selectedMeshIndex = -1;
        _visibilityDirty = true;
        _animator = null;
        _animationIndex = -1;
        _animationTime = 0;
        _animationPlaying = false;
        _animator = new SceneAnimator(scene);
        PrepareMapOverrides(scene);
        BuildSceneResources(scene);
        if (anim >= 0 && anim < scene.Animations.Count)
        {
            SelectAnimation(anim);
            SetAnimationTime(time);
            if (playing) PlayAnimation();
        }
        _dirty = true;
    }

    /// <summary>Rebuilds only textures, custom maps and material bindings, keeping mesh buffers, camera, animation and selection.</summary>
    public void ReloadTexturesAndMaterials()
    {
        if (_disposed || _scene == null) return;
        var scene = _scene;
        foreach (var item in _meshes)
        {
            item.Material.Set.Dispose();
            item.Material.Buffer.Dispose();
        }
        foreach (var m in _materials)
        {
            m.Set.Dispose();
            m.Buffer.Dispose();
        }
        _materials.Clear();
        _blendMeshes.Clear();
        DisposeMapOverrides();
        foreach (var view in _textureViews.Values) view.Dispose();
        _textureViews.Clear();
        foreach (var tex in _textures.Values) tex.Dispose();
        _textures.Clear();

        foreach (var td in scene.Textures)
        {
            if (td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) continue;
            var (tex, texView) = CreateTextureFromData(td);
            _textures[td] = tex;
            _textureViews[td] = texView;
        }
        PrepareMapOverrides(scene);

        var fallbackMat = new MaterialData { Name = "Fallback", BaseColor = new Vector4(0.78f, 0.8f, 0.84f, 1), Roughness = 0.65f };
        foreach (var item in _meshes)
        {
            int matIndex = Math.Clamp(item.Mesh.MaterialIndex, 0, Math.Max(scene.Materials.Count - 1, 0));
            var md = scene.Materials.Count > 0 ? scene.Materials[matIndex] : fallbackMat;
            var shaderCfg = ShaderConfigFor(item);
            int overrideMode = shaderCfg?.ShadingMode ?? (scene.ResolveShadingOverride(item.MeshIndex, item.Mesh.NodeIndex) ?? -1);
            var mapCfg = MapConfigFor(item);
            var mat = CreateMeshMaterial(md, overrideMode, mapCfg, shaderCfg);
            item.Material = mat;
            item.ShadingOverride = overrideMode;
            item.IsBlend = md.AlphaMode == AlphaMode.Blend;
            item.IsMask = md.AlphaMode == AlphaMode.Mask;
            if (item.IsBlend) _blendMeshes.Add(item);
        }
        _dirty = true;
    }

    public void SetScene(ModelScene? scene)
    {
        if (_disposed) return;
        DisposeSceneResources();
        DisposeMapOverrides();
        _scene = scene;
        _selectedMeshIndex = -1;
        _visibilityDirty = true;
        _animator = null;
        _animationIndex = -1;
        _animationTime = 0;
        _animationPlaying = false;

        if (scene != null)
        {
            _animator = new SceneAnimator(scene);
            scene.RecalculateBounds();
            PrepareMapOverrides(scene);
            BuildSceneResources(scene);
            _camera.Fit(scene.Bounds, resetAngles: true);
            BuildGrid(scene.Bounds);
        }
        else
        {
            _gridBuffer?.Dispose();
            _gridBuffer = null;
            _gridVertexCount = 0;
            _camera.Fit(Bounds3.Empty, resetAngles: true);
        }

        _dirty = true;
    }

    /// <summary>Uniformly rescales the model around the world origin and rebuilds bounds, grid and camera.</summary>
    public void SetRescaleFactor(float factor)
    {
        if (_disposed || _scene == null) return;
        factor = Math.Clamp(factor, 1e-4f, 1e4f);
        if (MathF.Abs(_scene.RescaleFactor - factor) < 1e-7f) return;
        _scene.RescaleFactor = factor;
        _animator ??= new SceneAnimator(_scene);
        _animator.Apply(-1, 0);
        if (_animationIndex >= 0 && _animationIndex < _scene.Animations.Count)
            _animator.Apply(_animationIndex, _animationTime);
        _scene.RecalculateBounds();
        BuildGrid(_scene.Bounds);
        _camera.Fit(_scene.Bounds, resetAngles: false);
        _visibilityDirty = true;
        _dirty = true;
    }

    private void BuildSceneResources(ModelScene scene)
    {
        // Textures
        foreach (var td in scene.Textures)
        {
            if (td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) continue;
            var (tex, texView) = CreateTextureFromData(td);
            _textures[td] = tex;
            _textureViews[td] = texView;
        }

        // Materials: one GPU material per mesh so each object can use its own shading override.
        var fallbackMat = new MaterialData { Name = "Fallback", BaseColor = new Vector4(0.78f, 0.8f, 0.84f, 1), Roughness = 0.65f };

        // Meshes
        for (int meshIndex = 0; meshIndex < scene.Meshes.Count; meshIndex++)
        {
            var mesh = scene.Meshes[meshIndex];
            if (mesh.WorldVertices.Length == 0 || mesh.Indices.Length == 0) continue;
            int matIndex = Math.Clamp(mesh.MaterialIndex, 0, Math.Max(scene.Materials.Count - 1, 0));
            var md = scene.Materials.Count > 0 ? scene.Materials[matIndex] : fallbackMat;
            var shaderCfg = scene.ResolveObjectShaderOverride(meshIndex, mesh.NodeIndex);
            int overrideMode = shaderCfg?.ShadingMode ?? (scene.ResolveShadingOverride(meshIndex, mesh.NodeIndex) ?? -1);
            var mapCfg = scene.ResolveMapOverride(meshIndex, mesh.NodeIndex);
            var mat = CreateMeshMaterial(md, overrideMode, mapCfg, shaderCfg);
            var vb = _factory.CreateBuffer(new BufferDescription((uint)(mesh.WorldVertices.Length * VertexStride), BufferUsage.VertexBuffer));
            var ib = _factory.CreateBuffer(new BufferDescription((uint)(mesh.Indices.Length * sizeof(uint)), BufferUsage.IndexBuffer));
            _device.UpdateBuffer(vb, 0, mesh.WorldVertices);
            _device.UpdateBuffer(ib, 0, mesh.Indices);
            mesh.Dirty = false;

            DeviceBuffer? wireIb = null;
            int wireCount = 0;
            var wireIndices = BuildPolygonEdges(mesh);
            if (wireIndices.Length > 0)
            {
                wireIb = _factory.CreateBuffer(new BufferDescription((uint)(wireIndices.Length * sizeof(uint)), BufferUsage.IndexBuffer));
                _device.UpdateBuffer(wireIb, 0, wireIndices);
                wireCount = wireIndices.Length;
            }

            var item = new MeshGpu
            {
                Mesh = mesh,
                MeshIndex = meshIndex,
                VertexBuffer = vb,
                IndexBuffer = ib,
                WireIndexBuffer = wireIb,
                WireIndexCount = wireCount,
                Material = mat,
                IsBlend = mat.Data.AlphaMode == AlphaMode.Blend,
                IsMask = mat.Data.AlphaMode == AlphaMode.Mask,
                DoubleSided = _settings.DoubleSided,
                Center = ComputeCenter(mesh.WorldVertices),
                ShadingOverride = overrideMode
            };
            _meshes.Add(item);
            if (item.IsBlend) _blendMeshes.Add(item);
        }
    }

    private MaterialGpu CreateMeshMaterial(MaterialData md, int overrideMode, MapOverrideConfig? mapCfg, ObjectShaderOverride? shaderCfg)
    {
        var buffer = _factory.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<MaterialUniform>(), BufferUsage.UniformBuffer));
        var set = CreateMaterialSet(md, mapCfg, buffer);
        var mg = new MaterialGpu { Data = md, Buffer = buffer, Set = set };
        _device.UpdateBuffer(buffer, 0, BuildMaterialUniform(md, overrideMode, mapCfg, shaderCfg));
        return mg;
    }

    private ResourceSet CreateMaterialSet(MaterialData md, MapOverrideConfig? mapCfg, DeviceBuffer buffer)
    {
        TextureView? aoView = null, mrView = null, baseView = null, normalView = null, emissiveView = null;
        TextureView? matCapView = null, faceView = null, heightView = null;
        if (mapCfg != null && _mapOverrides.TryGetValue(mapCfg, out var gpu))
        {
            aoView = gpu.AoView;
            mrView = gpu.MrView;
            baseView = gpu.BaseColorView;
            normalView = gpu.NormalView;
            emissiveView = gpu.EmissiveView;
            matCapView = gpu.MatCapView;
            faceView = gpu.FaceView;
            heightView = gpu.HeightView;
        }
        return _factory.CreateResourceSet(new ResourceSetDescription(
            _materialLayout,
            buffer,
            baseView ?? ViewFor(md.BaseColorTexture, _whiteView),
            normalView ?? ViewFor(md.NormalTexture, _flatNormalView),
            mrView ?? ViewFor(md.MetalRoughTexture, _whiteView),
            aoView ?? ViewFor(md.OcclusionTexture, _whiteView),
            emissiveView ?? ViewFor(md.EmissiveTexture, _whiteView),
            _shadowView,
            matCapView ?? _defaultMatCapView,
            faceView ?? _whiteView,
            heightView ?? _whiteView,
            _materialSampler,
            _shadowSampler));
    }

    private TextureView ViewFor(TextureData? td, TextureView fallback)
        => td != null && _textureViews.TryGetValue(td, out var view) ? view : fallback;

    private MaterialUniform BuildMaterialUniform(MaterialData md, int overrideMode, MapOverrideConfig? mapCfg, ObjectShaderOverride? shaderCfg = null)
    {
        var sc = shaderCfg != null && shaderCfg.Enabled ? shaderCfg : null;
        var g = _settings;
        bool customBase = mapCfg?.BaseColorMap != null;
        bool customNormal = mapCfg?.NormalMap != null;
        bool customAo = mapCfg?.AoMap != null;
        bool customMetallic = mapCfg?.MetallicMap != null;
        bool customRough = mapCfg?.RoughnessMap != null;
        bool customEmissive = mapCfg?.EmissiveMap != null;
        bool customMatCap = mapCfg?.MatCapMap != null;
        bool customFace = mapCfg?.FaceMap != null;
        bool customHeight = mapCfg?.HeightMap != null;
        bool clearBase = mapCfg?.BaseColorCleared == true;
        bool clearNormal = mapCfg?.NormalCleared == true;
        bool clearAo = mapCfg?.AoCleared == true;
        bool clearMetallic = mapCfg?.MetallicCleared == true;
        bool clearRough = mapCfg?.RoughnessCleared == true;
        bool clearEmissive = mapCfg?.EmissiveCleared == true;
        int mapFlags = (customAo ? 1 : 0) | (customMetallic ? 2 : 0) | (customRough ? 4 : 0)
                       | (customBase ? 8 : 0) | (customNormal ? 16 : 0)
                       | (customMatCap ? 32 : 0) | (customFace ? 64 : 0)
                       | (customHeight ? 4096 : 0)
                       | (clearMetallic ? 512 : 0) | (clearRough ? 1024 : 0) | (clearAo ? 2048 : 0);
        // The emissive multiplier applies to the material emissive even without a custom emissive map.
        float emissiveScale = MathF.Max(mapCfg?.EmissiveScale ?? 1f, 0f);
        Vector4 emissive;
        if (customEmissive)
        {
            emissive = new Vector4(emissiveScale, emissiveScale, emissiveScale, md.AlphaCutoff);
        }
        else
        {
            emissive = new Vector4(md.Emissive.X * emissiveScale, md.Emissive.Y * emissiveScale, md.Emissive.Z * emissiveScale, md.AlphaCutoff);
        }
        float normalYSign = (mapCfg?.NormalOpenGL ?? true) ? 1f : -1f;
        return new MaterialUniform
        {
            BaseColorFactor = md.BaseColor,
            EmissiveFactorCutoff = emissive,
            Params = new Vector4(md.Metallic, md.Roughness, md.NormalScale, md.OcclusionStrength),
            Flags = new Vector4(
                (md.BaseColorTexture != null && !clearBase) || customBase ? 1 : 0,
                (md.NormalTexture != null && !clearNormal) || customNormal ? 1 : 0,
                (md.MetalRoughTexture != null && !(clearMetallic && clearRough)) || customMetallic || customRough ? 1 : 0,
                (md.OcclusionTexture != null && !clearAo) || customAo ? 1 : 0),
            Flags2 = new Vector4(
                (md.EmissiveTexture != null && !clearEmissive) || customEmissive ? 1 : 0,
                _settings.DoubleSided ? 1 : 0,
                md.AlphaMode == AlphaMode.Mask ? 1 : 0,
                md.Unlit ? 1 : 0),
            ToonColorParams = new Vector4(md.ShadeColor.X, md.ShadeColor.Y, md.ShadeColor.Z, md.ShadingShift),
            ToonParams = new Vector4(md.ShadingToony, md.RimFresnelPower, md.RimLift, md.RimLightingMix),
            ToonRimColor = new Vector4(md.RimColor.X, md.RimColor.Y, md.RimColor.Z, md.Toon ? 1 : 0),
            ShadingOverride = new Vector4(overrideMode, overrideMode >= 0 ? 1 : 0, 0, 0),
            MapParams = new Vector4(mapCfg?.AoScale ?? 1f, mapCfg?.MetallicScale ?? 1f, mapCfg?.RoughnessScale ?? 1f, mapFlags),
            MapParams2 = new Vector4(mapCfg?.BaseColorScale ?? 1f, mapCfg?.NormalScale ?? 1f, normalYSign, Math.Max(mapCfg?.OutlineScale ?? 1f, 0f)),
            BaseColorTint = new Vector4(mapCfg != null && mapCfg.BaseColorTintEnabled ? mapCfg.BaseColorTint : Vector3.One, 1f),
            // Resolve once per material: an enabled object override wins, otherwise the
            // current global shader settings are copied in. The shader has no fallback logic.
            EffTweaks1 = new Vector4(sc?.ToonCutoff ?? g.ToonCutoff, sc?.ToonSoftness ?? g.ToonSoftness, sc?.ToonShadow ?? g.ToonShadow, sc?.ToonRim ?? g.ToonRim),
            EffTweaks2 = new Vector4(sc?.ToonHighlight ?? g.ToonHighlight, sc?.ToonRimPower ?? g.ToonRimPower, sc?.ToonRimLightingMix ?? g.ToonRimLightingMix, sc?.ToonLightMix ?? g.ToonLightMix),
            EffTweaks3 = new Vector4(sc?.OutlineWidth ?? g.OutlineWidth, sc?.EmissiveBoost ?? g.EmissiveBoost, sc?.ShadowStrength ?? g.ShadowStrength, sc?.NormalStrength ?? g.NormalStrength),
            EffTweaks4 = new Vector4(sc?.SpecularScale ?? g.SpecularScale, sc?.ToonHighlightSize ?? g.ToonHighlightSize, sc?.ToonHighlightSharpness ?? g.ToonHighlightSharpness, 0f),
            MatRimColor = new Vector4(sc?.ToonRimColor ?? g.ToonRimColor, 1f),
            MatShadeColor = new Vector4(sc?.ToonShadeColor ?? g.ToonShadeColor, 1f),
            MatHighlightColor = new Vector4(sc?.ToonHighlightColor ?? g.ToonHighlightColor, 1f),
            MatOutlineColor = new Vector4(sc?.OutlineColor ?? g.OutlineColor, 1f),
            MapParams3 = new Vector4(mapCfg?.MatCapScale ?? 1f, mapCfg?.HeightScale ?? 1f, 0f, 0f),
            MatAnimeToggles = new Vector4(
                (sc?.ShadowEdge ?? g.ShadowEdge) ? 1f : 0f, (sc?.ThreeShade ?? g.ThreeShade) ? 1f : 0f,
                (sc?.SoftGradient ?? g.SoftGradient) ? 1f : 0f, 0f),
            MatAnimeToggles2 = new Vector4(1f,
                (sc?.MatCapEnabled ?? g.MatCapEnabled) ? 1f : 0f,
                (sc?.MatCapRotationDeg ?? g.MatCapRotationDeg) / 360f,
                (sc?.SoftLight ?? g.SoftLight) ? 1f : 0f),
            MatAnimeToggles3 = new Vector4(
                (sc?.FaceMode ?? g.FaceMode) ? 1f : 0f, (sc?.Indicator ?? g.Indicator) ? 1f : 0f,
                0f, (sc?.Upgrade ?? g.Upgrade) ? 1f : 0f),
            MatAnimeParams1 = new Vector4(
                Math.Clamp(sc?.AnimeShadowSoftness ?? g.AnimeShadowSoftness, 0f, 1f),
                Math.Max(sc?.AnimeTextureBrightness ?? g.AnimeTextureBrightness, 0f),
                (sc?.AnimeReceiveShadow ?? g.AnimeReceiveShadow) ? 1f : 0f,
                Math.Clamp(sc?.AnimeAlphaValue ?? g.AnimeAlphaValue, 0f, 1f)),
            MatAnimeParams2 = new Vector4(
                sc?.SecondShadeThreshold ?? g.SecondShadeThreshold, Math.Max(sc?.SecondShadeSmooth ?? g.SecondShadeSmooth, 1e-3f),
                sc?.SoftGradientIntensity ?? g.SoftGradientIntensity, sc?.SoftGradientRange ?? g.SoftGradientRange),
            MatAnimeParams3 = new Vector4(
                Math.Max(sc?.MetalIntensity ?? g.MetalIntensity, 0f), Math.Max(sc?.HairHighlightValue ?? g.HairHighlightValue, 0f),
                sc?.SoftLightHighlight ?? g.SoftLightHighlight, (sc?.AnimeRimUseLightColor ?? g.AnimeRimUseLightColor) ? 1f : 0f),
            MatAnimeParams4 = new Vector4(
                Math.Max(sc?.MatCapIntensity ?? g.MatCapIntensity, 0f), sc?.MatCapHue ?? g.MatCapHue,
                0f, (sc?.MatCapMultiply ?? g.MatCapMultiply) ? 1f : 0f),
            MatAnimeParams9 = new Vector4(
                0f, 0f,
                Math.Max(sc?.FaceShadowUVScale ?? g.FaceShadowUVScale, 0f), (sc?.FlipUvFace ?? g.FlipUvFace) ? 1f : 0f),
            MatAnimeParams10 = new Vector4(
                sc?.FaceShadowUVOffsetX ?? g.FaceShadowUVOffsetX, sc?.FaceShadowUVOffsetY ?? g.FaceShadowUVOffsetY,
                Math.Clamp(sc?.IndicatorStrength ?? g.IndicatorStrength, 0f, 1f), Math.Max(sc?.IndicatorFresnelPower ?? g.IndicatorFresnelPower, 0.1f)),
            MatAnimeParams11 = new Vector4(
                0f, 0f,
                Math.Clamp(sc?.UpgradeActive ?? g.UpgradeActive, 0f, 1f), Math.Max(sc?.UpgradeIntensity ?? g.UpgradeIntensity, 0f)),
            MatAnimeParams12 = new Vector4(
                sc?.UpgradeMinBrightness ?? g.UpgradeMinBrightness, Math.Clamp(sc?.ShadowEdgeIntensity ?? g.ShadowEdgeIntensity, 0f, 1f),
                Math.Clamp(sc?.ShadowEdgeWidth ?? g.ShadowEdgeWidth, 0f, 1f), Math.Max(sc?.AnimeEmissiveIntensity ?? g.AnimeEmissiveIntensity, 0f)),
            MatAnimeShadowEdgeColor = new Vector4(sc?.ShadowEdgeColor ?? g.ShadowEdgeColor, 1f),
            MatAnimeSecondShadeColor = new Vector4(sc?.SecondShadeColor ?? g.SecondShadeColor, 1f),
            MatAnimeSoftGradientColor = new Vector4(sc?.SoftGradientColor ?? g.SoftGradientColor, 1f),
            MatAnimeHairColor = new Vector4(sc?.HairColor ?? g.HairColor, 1f),
            MatAnimeEmissiveColor = new Vector4(sc?.AnimeEmissiveColor ?? g.AnimeEmissiveColor, 1f),
            MatAnimeMatCapColor = new Vector4(sc?.MatCapColor ?? g.MatCapColor, 1f),
            MatAnimeIndicatorColor = new Vector4(sc?.IndicatorColor ?? g.IndicatorColor, 1f),
            MatAnimeUpgradeColor = new Vector4(sc?.UpgradeColor ?? g.UpgradeColor, 1f),
            MatPbrParams = new Vector4(
                (sc?.ParallaxEnabled ?? g.ParallaxEnabled) ? 1f : 0f, sc?.ParallaxDepth ?? g.ParallaxDepth,
                Math.Max(sc?.ParallaxMinLayers ?? g.ParallaxMinLayers, 1f), Math.Max(sc?.ParallaxMaxLayers ?? g.ParallaxMaxLayers, 1f))
        };
    }

    // ------------------------------------------------------------------ Custom per-object maps

    private MapOverrideConfig? MapConfigFor(MeshGpu item) => _scene?.ResolveMapOverride(item.MeshIndex, item.Mesh.NodeIndex);

    private ObjectShaderOverride? ShaderConfigFor(MeshGpu item) => _scene?.ResolveObjectShaderOverride(item.MeshIndex, item.Mesh.NodeIndex);

    /// <summary>Rebuilds the per-object custom AO / metallic / smoothness textures and refreshes every material.</summary>
    public void RefreshCustomMaps()
    {
        if (_disposed) return;
        DisposeMapOverrides();
        if (_scene == null) { _dirty = true; return; }
        PrepareMapOverrides(_scene);
        RefreshMaterialBindings();
    }

    /// <summary>Updates only the map multipliers in the material uniforms (no texture rebuild).</summary>
    public void RefreshMapScales()
    {
        if (_disposed || _scene == null) return;
        foreach (var item in _meshes)
        {
            var cfg = MapConfigFor(item);
            _device.UpdateBuffer(item.Material.Buffer, 0, BuildMaterialUniform(item.Material.Data, item.ShadingOverride, cfg, ShaderConfigFor(item)));
        }
        _dirty = true;
    }

    /// <summary>Refreshes every material after a per-object shader override changes.</summary>
    public void RefreshObjectShaders()
    {
        if (_disposed || _scene == null) return;
        foreach (var item in _meshes)
        {
            var cfg = MapConfigFor(item);
            var shaderCfg = ShaderConfigFor(item);
            item.ShadingOverride = EffectiveOverrideMode(item);
            _device.UpdateBuffer(item.Material.Buffer, 0, BuildMaterialUniform(item.Material.Data, item.ShadingOverride, cfg, shaderCfg));
        }
        _dirty = true;
    }

    private void RefreshMaterialBindings()
    {
        if (_scene == null) return;
        foreach (var item in _meshes)
        {
            var md = item.Material.Data;
            var cfg = MapConfigFor(item);
            item.Material.Set.Dispose();
            item.Material.Set = CreateMaterialSet(md, cfg, item.Material.Buffer);
            _device.UpdateBuffer(item.Material.Buffer, 0, BuildMaterialUniform(md, item.ShadingOverride, cfg, ShaderConfigFor(item)));
        }
        _dirty = true;
    }

    private void PrepareMapOverrides(ModelScene scene)
    {
        var seen = new HashSet<MapOverrideConfig>();
        foreach (var cfg in scene.NodeMaps.Values) BuildMapOverride(cfg, seen);
        foreach (var cfg in scene.MeshMaps.Values) BuildMapOverride(cfg, seen);
    }

    private void BuildMapOverride(MapOverrideConfig cfg, HashSet<MapOverrideConfig> seen)
    {
        if (cfg == null || !cfg.HasAnyMap || !seen.Add(cfg)) return;
        var gpu = new MapOverrideGpu { Config = cfg };
        UploadOverride(cfg.BaseColorMap, out gpu.BaseColorTexture, out gpu.BaseColorView);
        UploadOverride(cfg.NormalMap, out gpu.NormalTexture, out gpu.NormalView);
        UploadOverride(cfg.EmissiveMap, out gpu.EmissiveTexture, out gpu.EmissiveView);
        UploadOverride(cfg.MatCapMap, out gpu.MatCapTexture, out gpu.MatCapView);
        UploadOverride(cfg.FaceMap, out gpu.FaceTexture, out gpu.FaceView);
        UploadOverride(cfg.HeightMap, out gpu.HeightTexture, out gpu.HeightView);
        var ao = MapTextureBuilder.PrepareAo(cfg.AoMap, cfg.AoInvert);
        if (ao != null)
        {
            var (tex, view) = CreateTextureFromData(ao);
            gpu.AoTexture = tex;
            gpu.AoView = view;
        }
        var packed = MapTextureBuilder.PackMetalRough(cfg.MetallicMap, cfg.MetallicInvert,
            cfg.RoughnessMap, cfg.RoughnessInvert);
        if (packed != null)
        {
            var (tex, view) = CreateTextureFromData(packed);
            gpu.MrTexture = tex;
            gpu.MrView = view;
        }
        _mapOverrides[cfg] = gpu;
    }

    private void UploadOverride(TextureData? td, out Texture? texture, out TextureView? view)
    {
        texture = null;
        view = null;
        if (td == null || td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) return;
        var (tex, texView) = CreateTextureFromData(td);
        texture = tex;
        view = texView;
    }

    private void DisposeMapOverrides()
    {
        foreach (var gpu in _mapOverrides.Values)
        {
            gpu.BaseColorView?.Dispose();
            gpu.BaseColorTexture?.Dispose();
            gpu.NormalView?.Dispose();
            gpu.NormalTexture?.Dispose();
            gpu.AoView?.Dispose();
            gpu.AoTexture?.Dispose();
            gpu.MrView?.Dispose();
            gpu.MrTexture?.Dispose();
            gpu.EmissiveView?.Dispose();
            gpu.EmissiveTexture?.Dispose();
            gpu.MatCapView?.Dispose();
            gpu.MatCapTexture?.Dispose();
            gpu.FaceView?.Dispose();
            gpu.FaceTexture?.Dispose();
            gpu.HeightView?.Dispose();
            gpu.HeightTexture?.Dispose();
        }
        _mapOverrides.Clear();
    }

    private (Texture Texture, TextureView View) CreateTextureFromData(TextureData td)
    {
        int w = Math.Max(1, td.Width), h = Math.Max(1, td.Height);
        int levels = 1 + (int)MathF.Floor(MathF.Log2(Math.Max(w, h)));
        levels = Math.Clamp(levels, 1, 13);
        string compression = _settings.TextureCompression is "bc7" or "bc7hq"
            ? _settings.TextureCompression
            : (_settings.CompressTexturesBc7 ? "bc7" : "rgba");
        bool refineBc7 = compression == "bc7hq";
        if (compression != "rgba" && td.Rgba.Length >= w * h * 4)
        {
            string cacheKey = RenderCache.HashBytes("chowme-bc7-v1", new[] { td.Rgba }, w, h, refineBc7 ? "hq" : "std");
            var cached = RenderCache.TryLoad("bc7", cacheKey);
            var levelBlocks = cached != null ? UnpackBlocks(cached, levels) : null;
            RenderCache.RecordBc7(levelBlocks != null);
            if (levelBlocks == null)
            {
                levelBlocks = BuildBc7Blocks(td.Rgba, w, h, levels, refineBc7);
                RenderCache.Save("bc7", cacheKey, PackBlocks(levelBlocks));
            }
            var bcTex = _factory.CreateTexture(TextureDescription.Texture2D((uint)w, (uint)h, (uint)levels, 1,
                PixelFormat.BC7_UNorm, TextureUsage.Sampled));
            int uw = w, uh = h;
            for (int level = 0; level < levels; level++)
            {
                _device.UpdateTexture(bcTex, levelBlocks[level], 0, 0, 0, (uint)uw, (uint)uh, 1, (uint)level, 0);
                uw = Math.Max(1, uw / 2); uh = Math.Max(1, uh / 2);
            }
            return (bcTex, _factory.CreateTextureView(bcTex));
        }
        var tex = _factory.CreateTexture(TextureDescription.Texture2D((uint)w, (uint)h, (uint)levels, 1,
            PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
        _device.UpdateTexture(tex, td.Rgba, 0, 0, 0, (uint)w, (uint)h, 1, 0, 0);
        // CPU box-filtered mip chain: sharper distant textures and less shimmering.
        if (levels > 1 && td.Rgba.Length >= w * h * 4)
        {
            var current = td.Rgba;
            int cw = w, ch = h;
            for (int level = 1; level < levels; level++)
            {
                int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2);
                var next = new byte[nw * nh * 4];
                for (int y = 0; y < nh; y++)
                {
                    int y0 = Math.Min(ch - 1, y * 2), y1 = Math.Min(ch - 1, y * 2 + 1);
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = Math.Min(cw - 1, x * 2), x1 = Math.Min(cw - 1, x * 2 + 1);
                        int a = (y0 * cw + x0) * 4, b = (y0 * cw + x1) * 4, c = (y1 * cw + x0) * 4, d = (y1 * cw + x1) * 4;
                        int di = (y * nw + x) * 4;
                        next[di] = (byte)((current[a] + current[b] + current[c] + current[d] + 2) >> 2);
                        next[di + 1] = (byte)((current[a + 1] + current[b + 1] + current[c + 1] + current[d + 1] + 2) >> 2);
                        next[di + 2] = (byte)((current[a + 2] + current[b + 2] + current[c + 2] + current[d + 2] + 2) >> 2);
                        next[di + 3] = (byte)((current[a + 3] + current[b + 3] + current[c + 3] + current[d + 3] + 2) >> 2);
                    }
                }
                current = next; cw = nw; ch = nh;
                _device.UpdateTexture(tex, current, 0, 0, 0, (uint)cw, (uint)ch, 1, (uint)level, 0);
            }
        }
        return (tex, _factory.CreateTextureView(tex));
    }

    private static List<byte[]> BuildBc7Blocks(byte[] rgba, int w, int h, int levels, bool refineBc7)
    {
        var result = new List<byte[]>(levels);
        var current = rgba;
        int cw = w, ch = h;
        for (int level = 0; level < levels; level++)
        {
            result.Add(Bc7Encoder.Encode(current, cw, ch, refineBc7));
            if (level + 1 >= levels) break;
            int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2);
            var next = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
            {
                int y0 = Math.Min(ch - 1, y * 2), y1 = Math.Min(ch - 1, y * 2 + 1);
                for (int x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(cw - 1, x * 2), x1 = Math.Min(cw - 1, x * 2 + 1);
                    int a = (y0 * cw + x0) * 4, b = (y0 * cw + x1) * 4, c = (y1 * cw + x0) * 4, d = (y1 * cw + x1) * 4;
                    int di = (y * nw + x) * 4;
                    next[di] = (byte)((current[a] + current[b] + current[c] + current[d] + 2) >> 2);
                    next[di + 1] = (byte)((current[a + 1] + current[b + 1] + current[c + 1] + current[d + 1] + 2) >> 2);
                    next[di + 2] = (byte)((current[a + 2] + current[b + 2] + current[c + 2] + current[d + 2] + 2) >> 2);
                    next[di + 3] = (byte)((current[a + 3] + current[b + 3] + current[c + 3] + current[d + 3] + 2) >> 2);
                }
            }
            current = next; cw = nw; ch = nh;
        }
        return result;
    }

    private static byte[] PackBlocks(List<byte[]> levels)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(0x37434243); // "CBC7"
        bw.Write(levels.Count);
        foreach (var blocks in levels)
        {
            bw.Write(blocks.Length);
            bw.Write(blocks);
        }
        return ms.ToArray();
    }

    private static List<byte[]>? UnpackBlocks(byte[] data, int expectedLevels)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var br = new BinaryReader(ms);
            if (br.ReadInt32() != 0x37434243) return null;
            int count = br.ReadInt32();
            if (count != expectedLevels) return null;
            var list = new List<byte[]>(count);
            for (int i = 0; i < count; i++)
            {
                int len = br.ReadInt32();
                if (len < 0 || len > data.Length) return null;
                var blocks = br.ReadBytes(len);
                if (blocks.Length != len) return null;
                list.Add(blocks);
            }
            return ms.Position == data.Length ? list : null;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ PBR height-map tessellation (CPU)

    /// <summary>Line-list indices that follow the original polygon edges (no triangulation diagonals).</summary>
    private static uint[] BuildPolygonEdges(MeshData mesh)
    {
        if (mesh.FaceSizes.Length == 0 || mesh.FaceIndices.Length == 0) return Array.Empty<uint>();
        var edges = new List<uint>(mesh.FaceIndices.Length * 2);
        int pos = 0;
        foreach (int size in mesh.FaceSizes)
        {
            if (size < 2 || pos + size > mesh.FaceIndices.Length) { pos += Math.Max(size, 0); continue; }
            for (int k = 0; k < size; k++)
            {
                edges.Add(mesh.FaceIndices[pos + k]);
                edges.Add(mesh.FaceIndices[pos + (k + 1) % size]);
            }
            pos += size;
        }
        return edges.ToArray();
    }

    /// <summary>Bilinear height-map sample in 0..1 (luminance). Wraps outside the texture.</summary>
    private static float SampleHeight(TextureData td, float u, float v)
    {
        int w = td.Width, h = td.Height;
        if (w <= 0 || h <= 0 || td.Rgba.Length < w * h * 4) return 0.5f;
        float fx = u * w - 0.5f;
        float fy = v * h - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float L(int x, int y)
        {
            x %= w; if (x < 0) x += w;
            y %= h; if (y < 0) y += h;
            int i = (y * w + x) * 4;
            return (0.2126f * td.Rgba[i] + 0.7152f * td.Rgba[i + 1] + 0.0722f * td.Rgba[i + 2]) / 255f;
        }
        float l00 = L(x0, y0), l10 = L(x0 + 1, y0), l01 = L(x0, y0 + 1), l11 = L(x0 + 1, y0 + 1);
        float top = l00 + (l10 - l00) * tx;
        float bottom = l01 + (l11 - l01) * tx;
        return top + (bottom - top) * ty;
    }

    private static int GridIndex(int n, int i, int j)
        => i * (n + 1) - i * (i - 1) / 2 + j;

    private static void DisposeTessellation(MeshGpu item)
    {
        item.TessVertexBuffer?.Dispose();
        item.TessIndexBuffer?.Dispose();
        item.TessVertexBuffer = null;
        item.TessIndexBuffer = null;
        item.TessIndexCount = 0;
    }

    /// <summary>
    /// Builds a displaced copy of the mesh when PBR tessellation is enabled and the object has a height map.
    /// Veldrid 4.9 has no patch-list topology, so the subdivision and height displacement happen on the CPU.
    /// </summary>
    private void UpdateTessellation(MeshGpu item, bool geometryChanged)
    {
        if (_scene == null || item.Mesh.WorldVertices.Length == 0 || item.Mesh.Indices.Length < 3) return;
        var mapCfg = MapConfigFor(item);
        var height = mapCfg?.HeightMap;
        var sc = ShaderConfigFor(item);
        bool enabled = sc != null ? sc.TessellationEnabled : _settings.TessellationEnabled;
        int level = Math.Clamp(sc != null ? sc.TessellationLevel : _settings.TessellationLevel, 1, 6);
        float heightAmt = Math.Max(sc != null ? sc.TessellationHeight : _settings.TessellationHeight, 0f);
        float mapScale = Math.Max(mapCfg?.HeightScale ?? 1f, 0f);
        bool hasHeight = height != null && height.Width > 0 && height.Height > 0
                         && height.Rgba.Length >= height.Width * height.Height * 4;
        // Parallax occlusion and tessellation are mutually exclusive: only one displacement
        // method may run. Parallax wins if both flags are somehow set.
        bool parallaxEnabled = sc != null ? sc.ParallaxEnabled : _settings.ParallaxEnabled;
        // Tessellation works in every shading mode (PBR, Toon and Anime) as long as parallax is off.
        bool active = enabled && hasHeight && level > 1 && heightAmt > 1e-5f && mapScale > 1e-5f
                      && !parallaxEnabled;
        long key = 0;
        if (active)
        {
            key = HashCode.Combine(level, BitConverter.SingleToInt32Bits(heightAmt), BitConverter.SingleToInt32Bits(mapScale),
                RuntimeHelpers.GetHashCode(height!), item.Mesh.WorldVertices.Length, item.Mesh.Indices.Length);
        }
        if (!geometryChanged && key == item.TessKey) return;
        item.TessKey = key;
        DisposeTessellation(item);
        if (!active) return;

        var srcVerts = item.Mesh.WorldVertices;
        var srcIdx = item.Mesh.Indices;
        int triCount = srcIdx.Length / 3;
        while (level > 1 && (long)triCount * (level + 1) * (level + 2) / 2 > 600_000L) level--;
        if (level <= 1) return;

        // Disk cache: repeated loads with the same mesh, height map and settings skip the CPU subdivision.
        string tessKey = RenderCache.HashBytes("chowme-tess-v1",
            new[] { MemoryMarshal.AsBytes(srcVerts.AsSpan()).ToArray(), MemoryMarshal.AsBytes(srcIdx.AsSpan()).ToArray() },
            level, heightAmt, mapScale, height.Width, height.Height,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(height.Rgba.AsSpan()))));
        var cachedTess = RenderCache.TryLoad("tess", tessKey);
        if (cachedTess != null && TryReadTessCache(cachedTess, out int cachedVerts, out int cachedIdx, out VertexData[] cachedVertData, out uint[] cachedIdxData))
        {
            RenderCache.RecordTess(true);
            var cachedVb = _factory.CreateBuffer(new BufferDescription((uint)(cachedVerts * VertexStride), BufferUsage.VertexBuffer));
            var cachedIb = _factory.CreateBuffer(new BufferDescription((uint)(cachedIdx * sizeof(uint)), BufferUsage.IndexBuffer));
            _device.UpdateBuffer(cachedVb, 0, cachedVertData);
            _device.UpdateBuffer(cachedIb, 0, cachedIdxData);
            item.TessVertexBuffer = cachedVb;
            item.TessIndexBuffer = cachedIb;
            item.TessIndexCount = cachedIdx;
            return;
        }
        RenderCache.RecordTess(false);

        int n = level;
        int gridCount = (n + 1) * (n + 2) / 2;
        long totalVertsL = (long)triCount * gridCount;
        if (totalVertsL > 2_000_000L) return;
        int totalVerts = (int)totalVertsL;
        int totalIndices = (int)((long)triCount * n * n * 3);
        var outVerts = new VertexData[totalVerts];
        var outIdx = new uint[totalIndices];
        float radius = MathF.Max(_scene.Bounds.Radius, 1e-4f);
        float heightWorld = heightAmt * mapScale * radius;
        float texelU = 1f / Math.Max(height!.Width, 1);
        float texelV = 1f / Math.Max(height.Height, 1);
        int vBase = 0, iPos = 0;
        for (int t = 0; t + 2 < srcIdx.Length; t += 3)
        {
            int ia = (int)srcIdx[t], i1 = (int)srcIdx[t + 1], i2 = (int)srcIdx[t + 2];
            if ((uint)ia >= (uint)srcVerts.Length || (uint)i1 >= (uint)srcVerts.Length || (uint)i2 >= (uint)srcVerts.Length) continue;
            var A = srcVerts[ia];
            var Bv = srcVerts[i1];
            var Cv = srcVerts[i2];
            Vector3 pA = A.Position, pB = Bv.Position, pC = Cv.Position;
            Vector3 nA = A.Normal, nB = Bv.Normal, nC = Cv.Normal;
            Vector2 uA = A.TexCoord, uB = Bv.TexCoord, uC = Cv.TexCoord;
            Vector3 e1 = pB - pA, e2 = pC - pA;
            float du1 = uB.X - uA.X, dv1 = uB.Y - uA.Y;
            float du2 = uC.X - uA.X, dv2 = uC.Y - uA.Y;
            float det = du1 * dv2 - du2 * dv1;
            Vector3 tvec = Vector3.Zero, bvec = Vector3.Zero;
            if (MathF.Abs(det) > 1e-12f)
            {
                tvec = (e1 * dv2 - e2 * dv1) / det;
                bvec = (e2 * du1 - e1 * du2) / det;
            }
            float tLenSq = tvec.LengthSquared(), bLenSq = bvec.LengthSquared();
            Vector3 faceNormal = Vector3.Cross(e1, e2);
            int triBase = vBase;
            for (int i = 0; i <= n; i++)
            {
                for (int j = 0; j <= n - i; j++)
                {
                    float fb = i / (float)n;
                    float fc = j / (float)n;
                    float fa = 1f - fb - fc;
                    Vector3 p = pA * fa + pB * fb + pC * fc;
                    Vector3 nm = nA * fa + nB * fb + nC * fc;
                    if (nm.LengthSquared() < 1e-12f) nm = faceNormal;
                    nm = Vector3.Normalize(nm);
                    Vector2 uv = uA * fa + uB * fb + uC * fc;
                    float h = SampleHeight(height, uv.X, uv.Y);
                    p += nm * ((h - 0.5f) * heightWorld);
                    // Perturb the normal from the height gradient so the relief is visible under lighting.
                    float dhdu = (SampleHeight(height, uv.X + texelU, uv.Y) - SampleHeight(height, uv.X - texelU, uv.Y)) * 0.5f / texelU * heightWorld;
                    float dhdv = (SampleHeight(height, uv.X, uv.Y + texelV) - SampleHeight(height, uv.X, uv.Y - texelV)) * 0.5f / texelV * heightWorld;
                    if (tLenSq > 1e-10f) nm -= tvec * (dhdu / tLenSq);
                    if (bLenSq > 1e-10f) nm -= bvec * (dhdv / bLenSq);
                    nm = Vector3.Normalize(nm);
                    outVerts[vBase++] = new VertexData
                    {
                        Position = p,
                        Normal = nm,
                        TexCoord = uv,
                        Color = A.Color * fa + Bv.Color * fb + Cv.Color * fc
                    };
                }
            }
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n - i; j++)
                {
                    int p00 = triBase + GridIndex(n, i, j);
                    int p10 = triBase + GridIndex(n, i + 1, j);
                    int p01 = triBase + GridIndex(n, i, j + 1);
                    if (i + j < n - 1)
                    {
                        int p11 = triBase + GridIndex(n, i + 1, j + 1);
                        outIdx[iPos++] = (uint)p00; outIdx[iPos++] = (uint)p10; outIdx[iPos++] = (uint)p11;
                        outIdx[iPos++] = (uint)p00; outIdx[iPos++] = (uint)p11; outIdx[iPos++] = (uint)p01;
                    }
                    else if (iPos + 2 < outIdx.Length)
                    {
                        outIdx[iPos++] = (uint)p00; outIdx[iPos++] = (uint)p10; outIdx[iPos++] = (uint)p01;
                    }
                }
            }
        }
        if (iPos == 0 || vBase == 0) return;
        // Store the displaced mesh in the disk cache for the next load.
        {
            int vertBytes = vBase * VertexStride;
            int idxBytes = iPos * sizeof(uint);
            var payload = new byte[8 + vertBytes + idxBytes];
            BitConverter.GetBytes(vBase).CopyTo(payload, 0);
            BitConverter.GetBytes(iPos).CopyTo(payload, 4);
            MemoryMarshal.AsBytes(outVerts.AsSpan(0, vBase)).CopyTo(payload.AsSpan(8, vertBytes));
            MemoryMarshal.AsBytes(outIdx.AsSpan(0, iPos)).CopyTo(payload.AsSpan(8 + vertBytes, idxBytes));
            RenderCache.Save("tess", tessKey, payload);
        }
        var tessVb = _factory.CreateBuffer(new BufferDescription((uint)(vBase * VertexStride), BufferUsage.VertexBuffer));
        var tessIb = _factory.CreateBuffer(new BufferDescription((uint)(iPos * sizeof(uint)), BufferUsage.IndexBuffer));
        _device.UpdateBuffer(tessVb, 0, outVerts.AsSpan(0, vBase));
        _device.UpdateBuffer(tessIb, 0, outIdx.AsSpan(0, iPos));
        item.TessVertexBuffer = tessVb;
        item.TessIndexBuffer = tessIb;
        item.TessIndexCount = iPos;
    }

    private static bool TryReadTessCache(byte[] data, out int verts, out int indices, out VertexData[] vertData, out uint[] idxData)
    {
        verts = 0; indices = 0; vertData = Array.Empty<VertexData>(); idxData = Array.Empty<uint>();
        try
        {
            if (data.Length < 8) return false;
            verts = BitConverter.ToInt32(data, 0);
            indices = BitConverter.ToInt32(data, 4);
            if (verts <= 0 || indices <= 0 || verts > 2_000_000 || indices > 12_000_000) return false;
            long vertBytes = (long)verts * VertexStride;
            long idxBytes = (long)indices * sizeof(uint);
            if (data.Length != 8 + vertBytes + idxBytes) return false;
            vertData = new VertexData[verts];
            idxData = new uint[indices];
            data.AsSpan(8, (int)vertBytes).CopyTo(MemoryMarshal.AsBytes(vertData.AsSpan()));
            data.AsSpan(8 + (int)vertBytes, (int)idxBytes).CopyTo(MemoryMarshal.AsBytes(idxData.AsSpan()));
            return true;
        }
        catch { return false; }
    }

    private void DisposeSceneResources()
    {
        _onionCacheValid = false;
        foreach (var m in _meshes)
        {
            m.VertexBuffer.Dispose();
            m.IndexBuffer.Dispose();
            m.WireIndexBuffer?.Dispose();
            DisposeTessellation(m);
            m.Material.Set.Dispose();
            m.Material.Buffer.Dispose();
            DisposeOnion(m);
        }
        _meshes.Clear();
        _blendMeshes.Clear();

        foreach (var m in _materials)
        {
            m.Set.Dispose();
            m.Buffer.Dispose();
        }
        _materials.Clear();

        foreach (var view in _textureViews.Values) view.Dispose();
        _textureViews.Clear();
        foreach (var tex in _textures.Values) tex.Dispose();
        _textures.Clear();

        _gridBuffer?.Dispose();
        _gridBuffer = null;
        _gridVertexCount = 0;
    }

    private static Vector3 ComputeCenter(VertexData[] verts)
    {
        if (verts.Length == 0) return Vector3.Zero;
        var b = Bounds3.Empty;
        foreach (var v in verts) b.Expand(v.Position);
        return b.IsEmpty ? Vector3.Zero : b.Center;
    }

    private void BuildGrid(Bounds3 bounds)
    {
        _gridBuffer?.Dispose();
        _gridBuffer = null;
        _gridVertexCount = 0;
        if (bounds.IsEmpty) return;

        float radius = MathF.Max(bounds.Radius, 1e-4f);
        float step = NiceStep(radius * 2.2f / 9f);
        int half = Math.Clamp((int)MathF.Ceiling(radius * 1.35f / step), 4, 24);
        float cx = MathF.Round(bounds.Center.X / step) * step;
        float cz = MathF.Round(bounds.Center.Z / step) * step;
        float y = bounds.Min.Y - MathF.Max(radius * 0.0025f, 1e-5f);
        float extent = half * step;

        var verts = new List<OverlayVertex>((half * 2 + 1) * 4);
        for (int i = -half; i <= half; i++)
        {
            float t = MathF.Abs(i) / (float)half;
            float fade = 1f - 0.72f * t;
            bool axisX = i == 0;
            var col = axisX ? new Vector4(0.95f, 0.36f, 0.42f, 0.55f) : new Vector4(0.58f, 0.67f, 0.84f, 0.27f * fade);
            verts.Add(new OverlayVertex { Position = new Vector3(cx - extent, y, cz + i * step), Color = col });
            verts.Add(new OverlayVertex { Position = new Vector3(cx + extent, y, cz + i * step), Color = col });

            bool axisZ = i == 0;
            var colZ = axisZ ? new Vector4(0.36f, 0.58f, 1.0f, 0.55f) : new Vector4(0.58f, 0.67f, 0.84f, 0.27f * fade);
            verts.Add(new OverlayVertex { Position = new Vector3(cx + i * step, y, cz - extent), Color = colZ });
            verts.Add(new OverlayVertex { Position = new Vector3(cx + i * step, y, cz + extent), Color = colZ });
        }

        var arr = verts.ToArray();
        _gridBuffer = _factory.CreateBuffer(new BufferDescription((uint)(arr.Length * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer));
        _device.UpdateBuffer(_gridBuffer, 0, arr);
        _gridVertexCount = (uint)arr.Length;
    }

    private static float NiceStep(float rough)
    {
        if (rough <= 0 || !float.IsFinite(rough)) return 1f;
        float exp = MathF.Pow(10f, MathF.Floor(MathF.Log10(rough)));
        float f = rough / exp;
        float nice = f <= 1f ? 1f : f <= 2f ? 2f : f <= 5f ? 5f : 10f;
        return nice * exp;
    }

    // ------------------------------------------------------------------ Animation

    public void SetMorphWeight(int meshIndex, int targetIndex, float weight)
    {
        if (_scene == null || _animator == null) return;
        if (meshIndex < 0 || meshIndex >= _scene.Meshes.Count) return;
        var mesh = _scene.Meshes[meshIndex];
        if (targetIndex < 0 || targetIndex >= mesh.MorphTargets.Count) return;
        if (mesh.MorphWeights.Length != mesh.MorphTargets.Count) mesh.MorphWeights = new float[mesh.MorphTargets.Count];
        mesh.MorphWeights[targetIndex] = weight;
        _animator.RefreshMorph(meshIndex);
        _dirty = true;
    }

    /// <summary>Applies the global double-sided setting to every mesh material.</summary>
    public void RefreshDoubleSided()
    {
        if (_disposed || _scene == null) return;
        foreach (var item in _meshes)
        {
            item.DoubleSided = _settings.DoubleSided;
            _device.UpdateBuffer(item.Material.Buffer, 0, BuildMaterialUniform(item.Material.Data, item.ShadingOverride, MapConfigFor(item), ShaderConfigFor(item)));
        }
        _dirty = true;
    }

    public void RefreshAllMorphs()
    {
        if (_animator == null || _scene == null) return;
        for (int i = 0; i < _scene.Meshes.Count; i++) _animator.RefreshMorph(i);
        _dirty = true;
    }

    /// <summary>Rebuilds the animation evaluator after the scene's animation list changed, then optionally plays one take.</summary>
    public void RefreshAnimations(int selectIndex = -1, bool play = false)
    {
        if (_disposed || _scene == null) return;
        _animator = new SceneAnimator(_scene);
        SelectAnimation(selectIndex);
        if (play) PlayAnimation();
        _dirty = true;
    }

    public void SelectAnimation(int index)
    {
        if (_scene == null || _animator == null) return;
        _animFrameAccumulator = 0;
        if (index < 0 || index >= _scene.Animations.Count || !_scene.Animations[index].Playable)
        {
            _animationIndex = -1;
            _animationTime = 0;
            _animationPlaying = false;
            _animator.Apply(-1, 0);
        }
        else
        {
            _animationIndex = index;
            _animationTime = 0;
            _animationPlaying = false;
            _animator.Apply(index, 0);
        }
        _dirty = true;
    }

    /// <summary>Updates the preview animation without rebuilding the evaluator when the animation object is the
    /// same one, so dragging a pose only resamples the pose. Replaces the old animation list first when the
    /// animation instance changes (pending pose with Auto-key off or update).</summary>
    public void SetPreviewAnimation(AnimationData animation, double seconds)
    {
        if (_disposed || _scene == null || animation == null) return;
        bool same = _scene.Animations.Count == 1 && ReferenceEquals(_scene.Animations[0], animation)
            && _animator != null && _animationIndex == 0;
        if (!same)
        {
            _scene.Animations.Clear();
            _scene.Animations.Add(animation);
            _animator = new SceneAnimator(_scene);
            if (animation.Playable)
            {
                _animationIndex = 0;
                _animationTime = 0;
                _animFrameAccumulator = 0;
                _animationPlaying = false;
            }
            else
            {
                _animationIndex = -1;
                _animationTime = 0;
                _animator.Apply(-1, 0);
            }
            _dirty = true;
        }
        if (_animator != null && _animationIndex >= 0)
        {
            _animationTime = Math.Clamp(seconds, 0, animation.Duration);
            _animFrameAccumulator = 0;
            _animator.Apply(_animationIndex, _animationTime);
            _dirty = true;
        }
    }

    public void SetAnimationTime(double seconds)
    {
        if (_animator == null || _animationIndex < 0) return;
        var anim = _scene!.Animations[_animationIndex];
        _animFrameAccumulator = 0;
        _animationTime = Math.Clamp(seconds, 0, anim.Duration);
        _animator.Apply(_animationIndex, _animationTime);
        _dirty = true;
    }

    public void PlayAnimation()
    {
        if (_scene == null || _animationIndex < 0 || _animationIndex >= _scene.Animations.Count) return;
        var anim = _scene.Animations[_animationIndex];
        if (!anim.Playable) return;
        if (_animationTime >= anim.Duration - 0.0001) _animationTime = 0;
        _animFrameAccumulator = 0;
        _animationPlaying = true;
        _dirty = true;
    }

    public void PauseAnimation()
    {
        _animationPlaying = false;
    }

    public int SelectedAnimationDurationMs => _scene != null && _animationIndex >= 0 && _animationIndex < _scene.Animations.Count
        ? (int)Math.Round(_scene.Animations[_animationIndex].Duration * 1000)
        : 0;

    // ------------------------------------------------------------------ Measurement

    public void ClearMeasurement()
    {
        MeasureStart = null;
        MeasureEnd = null;
        _dirty = true;
        MeasurementChanged?.Invoke();
    }

    /// <summary>Adds a picked surface point to the active measurement.</summary>
    public void AddMeasurePoint(Vector3 point)
    {
        if (!MeasureStart.HasValue || MeasureEnd.HasValue)
        {
            MeasureStart = point;
            MeasureEnd = null;
        }
        else
        {
            MeasureEnd = point;
        }
        _dirty = true;
        MeasurementChanged?.Invoke();
    }

    public float? MeasurementDistance => HasMeasurement ? Vector3.Distance(MeasureStart!.Value, MeasureEnd!.Value) : null;

    // ------------------------------------------------------------------ Frame

    private void AdvanceAnimation(double dt)
    {
        if (_scene == null || !_animationPlaying || _animator == null || _animationIndex < 0) return;
        var anim = _scene.Animations[_animationIndex];
        // Synchronized playback: follow the master renderer instead of advancing on our own.
        var master = TimeMaster;
        if (master != null && !ReferenceEquals(master, this) && master._animationPlaying)
        {
            double synced = master._animationTime;
            if (anim.Duration > 0) synced %= anim.Duration;
            _animFrameAccumulator = 0;
            _animationTime = Math.Clamp(synced, 0, anim.Duration);
            _animator.Apply(_animationIndex, _animationTime);
            _dirty = true;
            return;
        }
        // Animation FPS cap: advance the pose only once per capped frame interval.
        double capFps = Math.Clamp(_settings.AnimationFpsCap, 1, 240);
        double frameInterval = 1.0 / capFps;
        _animFrameAccumulator += dt;
        if (_animFrameAccumulator < frameInterval * 0.9) return;
        double step = _animFrameAccumulator;
        _animFrameAccumulator = 0;
        _animationTime += step * Math.Clamp(PlaybackSpeed > 0 ? PlaybackSpeed : 1, 0.05, 4.0);
        bool reachedEnd = _animationTime >= anim.Duration;
        if (reachedEnd)
        {
            if (Loop)
            {
                _animationTime %= anim.Duration;
            }
            else
            {
                _animationTime = anim.Duration;
                _animationPlaying = false;
            }
        }
        _animator.Apply(_animationIndex, _animationTime);
        _dirty = true;
        if (reachedEnd && !Loop) PlaybackStopped?.Invoke();
    }

    public void RenderFrame(double dt)
    {
        if (_disposed || _isOffscreen) return;
        if (_scene == null) return;
        if (!ReferenceEquals(_loadedEnvironment, _settings.Environment)) UpdateEnvironmentResources();
        AdvanceAnimation(dt);

        if (!_dirty) return;

        _camera.Update(_width / (float)_height);
        UpdateFrameStats();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        RenderScene(_device.MainSwapchain.Framebuffer, _width, _height);
        sw.Stop();
        LastFrameMs = sw.Elapsed.TotalMilliseconds;
        RenderedFrames++;
        _device.SwapBuffers();
        _dirty = false;
    }

    private void UpdateFrameStats()
    {
        int tris = 0, meshes = 0;
        var stats = new List<(string Name, int Triangles)>();
        foreach (var item in _meshes)
        {
            if (!item.Visible) continue;
            meshes++;
            int meshTris = (item.TessIndexBuffer != null ? item.TessIndexCount : item.Mesh.Indices.Length) / 3;
            tris += meshTris;
            string name = string.IsNullOrWhiteSpace(item.Mesh.Name) ? $"Mesh {item.MeshIndex + 1}" : item.Mesh.Name;
            stats.Add((name, meshTris));
        }
        stats.Sort((a, b) => b.Triangles.CompareTo(a.Triangles));
        LastTriangles = tris;
        LastVisibleMeshes = meshes;
        LastVisibleMeshStats = stats;
    }

    /// <summary>Renders into the windowless target and copies RGBA pixels into <paramref name="destination"/>. Returns true when a new frame was written.</summary>
    public bool RenderOffscreenFrame(double dt, byte[] destination, int destinationStride)
    {
        if (_disposed || _scene == null || !_isOffscreen) return false;
        if (!ReferenceEquals(_loadedEnvironment, _settings.Environment)) UpdateEnvironmentResources();
        AdvanceAnimation(dt);
        if (!_dirty) return false;

        _camera.Update(_width / (float)_height);
        RenderScene(_offscreenFb!, _width, _height);

        _cl.Begin();
        _cl.CopyTexture(_offscreenColor!, _offscreenStaging!);
        _cl.End();
        _device.SubmitCommands(_cl);
        _device.WaitForIdle();

        int rowBytes = checked((int)_width * 4);
        if (destinationStride < rowBytes || destination.Length < destinationStride * checked((int)_height))
            throw new ArgumentException("Destination buffer is too small for the offscreen frame.", nameof(destination));
        var mapped = _device.Map(_offscreenStaging!, MapMode.Read);
        try
        {
            unsafe
            {
                for (uint y = 0; y < _height; y++)
                {
                    IntPtr src = (IntPtr)((byte*)mapped.Data + y * mapped.RowPitch);
                    Marshal.Copy(src, destination, checked((int)y * destinationStride), rowBytes);
                }
            }
        }
        finally
        {
            _device.Unmap(_offscreenStaging!);
        }
        _dirty = false;
        return true;
    }

    private bool OnionSkinActive => _settings.OnionSkinEnabled && _scene != null && _animator != null
        && _animationIndex >= 0 && _animationIndex < _scene.Animations.Count && _scene.Animations[_animationIndex].Playable
        && !(_settings.OnionSkinOnlyWhenPaused && _animationPlaying)
        && !(_settings.OnionSkinHideWhenLooping && Loop && _animationPlaying);

    private bool _onionCacheValid;
    private int _onionCacheIndex, _onionCacheLayers, _onionCacheMeshCount, _onionCacheOffset;
    private double _onionCacheTime, _onionCacheTicks;
    private Vector3 _onionCachePast, _onionCacheFuture;
    private float _onionCacheOpacity;
    private bool _onionCachePlaying;
    private double _onionCacheStep;
    private float _onionCacheDistance, _onionCacheRadius;
    private bool _onionCacheRefEnabled, _onionCacheSilhouette;
    private double _onionCacheRefTime;
    private Vector3 _onionCacheRefColor;

    private static bool IsOnionMesh(MeshGpu item) => item.Mesh.IsSkinned || item.Mesh.Animated;

    private static void DisposeGhosts(List<GhostLayer> layers)
    {
        foreach (var layer in layers)
        {
            layer.Vb.Dispose();
            layer.Ub.Dispose();
            layer.Set.Dispose();
        }
        layers.Clear();
    }

    private void DisposeOnion(MeshGpu item)
    {
        DisposeGhosts(item.OnionPast);
        DisposeGhosts(item.OnionFuture);
        if (item.OnionReference != null)
        {
            item.OnionReference.Vb.Dispose();
            item.OnionReference.Ub.Dispose();
            item.OnionReference.Set.Dispose();
            item.OnionReference = null;
        }
        item.OnionVertexCount = 0;
        item.OnionScratch = null;
    }

    /// <summary>Uploads the current posed vertices shifted along the depth axis (depth spacing).</summary>
    private void UploadGhostPose(DeviceBuffer vb, MeshGpu item, Vector3 offset)
    {
        var verts = item.Mesh.WorldVertices;
        if (offset.LengthSquared() < 1e-12f)
        {
            _device.UpdateBuffer(vb, 0, verts);
            return;
        }
        if (item.OnionScratch == null || item.OnionScratch.Length != verts.Length) item.OnionScratch = new VertexData[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            var v = verts[i];
            v.Position += offset;
            item.OnionScratch[i] = v;
        }
        _device.UpdateBuffer(vb, 0, item.OnionScratch);
    }

    /// <summary>Procedural MatCap sphere (sRGB pixels, +Y up, key light top-left). Presets: neutral, warm, metal, toon.</summary>
    private static byte[] BuildDefaultMatCapPixels(int size, string preset)
    {
        var px = new byte[size * size * 4];
        var key = Vector3.Normalize(new Vector3(-0.45f, 0.62f, 0.64f));
        var fill = Vector3.Normalize(new Vector3(0.55f, -0.35f, 0.76f));
        var half = Vector3.Normalize(key + new Vector3(0f, 0f, 1f));
        Vector3 shadowCol, litCol, specCol, rimCol, outside;
        float keyMix, fillMix, specPow, specAmt, rimAmt;
        bool toonBands = false;
        switch (preset)
        {
            case "warm":
                shadowCol = new Vector3(0.42f, 0.27f, 0.26f);
                litCol = new Vector3(1.00f, 0.87f, 0.68f);
                specCol = new Vector3(1.00f, 0.92f, 0.78f);
                rimCol = new Vector3(1.00f, 0.55f, 0.34f);
                outside = new Vector3(0.50f, 0.40f, 0.38f);
                keyMix = 0.86f; fillMix = 0.20f; specPow = 40f; specAmt = 0.70f; rimAmt = 0.42f;
                break;
            case "metal":
                shadowCol = new Vector3(0.10f, 0.12f, 0.17f);
                litCol = new Vector3(0.86f, 0.91f, 1.00f);
                specCol = new Vector3(1.00f, 1.00f, 1.00f);
                rimCol = new Vector3(0.62f, 0.78f, 1.00f);
                outside = new Vector3(0.28f, 0.31f, 0.38f);
                keyMix = 0.95f; fillMix = 0.30f; specPow = 96f; specAmt = 1.25f; rimAmt = 0.50f;
                break;
            case "toon":
                shadowCol = new Vector3(0.33f, 0.29f, 0.40f);
                litCol = new Vector3(1.00f, 0.91f, 0.78f);
                specCol = new Vector3(1.00f, 0.99f, 0.95f);
                rimCol = new Vector3(0.48f, 0.76f, 1.00f);
                outside = new Vector3(0.24f, 0.24f, 0.32f);
                keyMix = 0.90f; fillMix = 0.12f; specPow = 64f; specAmt = 0.95f; rimAmt = 0.46f;
                toonBands = true;
                break;
            default:
                shadowCol = new Vector3(0.34f, 0.37f, 0.46f);
                litCol = new Vector3(1.00f, 0.97f, 0.92f);
                specCol = new Vector3(1.00f, 0.98f, 0.95f);
                rimCol = new Vector3(0.50f, 0.66f, 1.00f);
                outside = new Vector3(0.45f, 0.48f, 0.56f);
                keyMix = 0.82f; fillMix = 0.22f; specPow = 56f; specAmt = 0.85f; rimAmt = 0.30f;
                break;
        }
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size * 2f - 1f;
            float v = 1f - (y + 0.5f) / size * 2f;
            float r2 = u * u + v * v;
            float nz = MathF.Sqrt(MathF.Max(0f, 1f - MathF.Min(r2, 1f)));
            var n = new Vector3(u, v, nz);
            float shade = Math.Clamp(Vector3.Dot(n, key) * keyMix + MathF.Max(0f, Vector3.Dot(n, fill)) * fillMix + 0.16f, 0f, 1f);
            if (toonBands)
                shade = shade < 0.40f ? 0.12f : shade < 0.70f ? 0.58f : 1.0f;
            var c = shadowCol + (litCol - shadowCol) * shade;
            c += specCol * (MathF.Pow(MathF.Max(0f, Vector3.Dot(n, half)), specPow) * specAmt);
            c += rimCol * (MathF.Pow(1f - nz, 3.5f) * rimAmt);
            if (r2 > 1f) c = Vector3.Lerp(c, outside, Math.Clamp((r2 - 1f) * 4f, 0f, 1f));
            c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
            int i = (y * size + x) * 4;
            px[i] = ToSrgbByte(c.X);
            px[i + 1] = ToSrgbByte(c.Y);
            px[i + 2] = ToSrgbByte(c.Z);
            px[i + 3] = 255;
        }
        return px;
    }

    /// <summary>Rebuilds the built-in MatCap texture when the selected preset changes.</summary>
    private void EnsureDefaultMatCap()
    {
        string preset = _settings.MatCapPreset is "warm" or "metal" or "toon" ? _settings.MatCapPreset : "neutral";
        if (preset == _matCapPresetBuilt) return;
        _matCapPresetBuilt = preset;
        const int size = 128;
        _device.UpdateTexture(_defaultMatCapTexture, BuildDefaultMatCapPixels(size, preset), 0, 0, 0, size, size, 1, 0, 0);
    }

    private static byte ToSrgbByte(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        float s = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
        return (byte)Math.Clamp((int)MathF.Round(s * 255f), 0, 255);
    }

    private ResourceSet CreateOnionMaterialSet(DeviceBuffer buffer) =>
        _factory.CreateResourceSet(new ResourceSetDescription(
            _materialLayout,
            buffer,
            _whiteView,
            _flatNormalView,
            _whiteView,
            _whiteView,
            _whiteView,
            _shadowView,
            _whiteView,
            _whiteView,
            _whiteView,
            _materialSampler,
            _shadowSampler));

    private void EnsureOnionResources(MeshGpu item, int layerCount, bool needsReference)
    {
        int count = item.Mesh.WorldVertices.Length;
        bool refOk = !needsReference || item.OnionReference != null;
        if (item.OnionVertexCount == count && item.OnionPast.Count == layerCount && item.OnionFuture.Count == layerCount && refOk) return;
        DisposeOnion(item);
        uint vbSize = (uint)Math.Max(1, count * VertexStride);
        uint ubSize = (uint)Marshal.SizeOf<MaterialUniform>();
        for (int k = 0; k < layerCount; k++)
        {
            var past = new GhostLayer
            {
                Vb = _factory.CreateBuffer(new BufferDescription(vbSize, BufferUsage.VertexBuffer)),
                Ub = _factory.CreateBuffer(new BufferDescription(ubSize, BufferUsage.UniformBuffer | BufferUsage.Dynamic))
            };
            past.Set = CreateOnionMaterialSet(past.Ub);
            item.OnionPast.Add(past);
            var future = new GhostLayer
            {
                Vb = _factory.CreateBuffer(new BufferDescription(vbSize, BufferUsage.VertexBuffer)),
                Ub = _factory.CreateBuffer(new BufferDescription(ubSize, BufferUsage.UniformBuffer | BufferUsage.Dynamic))
            };
            future.Set = CreateOnionMaterialSet(future.Ub);
            item.OnionFuture.Add(future);
        }
        if (needsReference)
        {
            var reference = new GhostLayer
            {
                Vb = _factory.CreateBuffer(new BufferDescription(vbSize, BufferUsage.VertexBuffer)),
                Ub = _factory.CreateBuffer(new BufferDescription(ubSize, BufferUsage.UniformBuffer | BufferUsage.Dynamic))
            };
            reference.Set = CreateOnionMaterialSet(reference.Ub);
            item.OnionReference = reference;
        }
        item.OnionVertexCount = count;
    }

    /// <summary>Evaluates the animation around the current frame and uploads the ghost silhouettes.</summary>
    private void PrepareOnionSkin()
    {
        if (!OnionSkinActive)
        {
            _onionCacheValid = false;
            return;
        }
        var anim = _scene!.Animations[_animationIndex];
        double ticks = Math.Clamp(anim.TicksPerSecond, 1.0, 240.0);
        int layers = Math.Clamp(_settings.OnionSkinFrames, 1, 8);
        int offsetFrames = Math.Clamp(_settings.OnionSkinOffsetFrames, 1, 20);
        bool useSeconds = string.Equals(_settings.OnionSkinOffsetUnit, "seconds", StringComparison.OrdinalIgnoreCase);
        double step = useSeconds ? Math.Clamp(_settings.OnionSkinOffsetSeconds, 0.005f, 5f) : offsetFrames / ticks;
        Vector3 pastRgb = _settings.OnionSkinPastColor, futureRgb = _settings.OnionSkinFutureColor;
        float opacity = Math.Clamp(_settings.OnionSkinOpacity, 0.02f, 1f);
        // Depth spacing: pushes each ghost layer along a fixed world axis (not the camera view
        // axis), proportional to the model radius, so the separation stays put when the camera
        // moves and ghosts are not regenerated around the camera on every frame. Past ghosts stay
        // behind the current pose and future ghosts come forward, matching the original ordering.
        float distanceSpacing = Math.Clamp(_settings.OnionSkinOffsetDistance, 0f, 1.5f);
        float modelRadius = MathF.Max(_scene.Bounds.Radius, 1e-4f);
        float depthStep = distanceSpacing * modelRadius;
        bool refEnabled = _settings.OnionSkinReferenceEnabled;
        double refTime = Math.Clamp(_settings.OnionSkinReferenceTime, 0.0, anim.Duration);
        Vector3 refRgb = _settings.OnionSkinReferenceColor;
        bool silhouette = _settings.OnionSkinSilhouette;
        Vector3 forward = Vector3.UnitZ;
        if (_onionCacheValid && _onionCacheIndex == _animationIndex && Math.Abs(_onionCacheTime - _animationTime) < 1e-7
            && _onionCacheLayers == layers && _onionCacheTicks == ticks && _onionCachePast == pastRgb
            && _onionCacheFuture == futureRgb && Math.Abs(_onionCacheOpacity - opacity) < 1e-6
            && _onionCacheMeshCount == _meshes.Count && _onionCachePlaying == _animationPlaying
            && Math.Abs(_onionCacheStep - step) < 1e-7
            && Math.Abs(_onionCacheDistance - distanceSpacing) < 1e-7 && Math.Abs(_onionCacheRadius - modelRadius) < 1e-6
            && _onionCacheRefEnabled == refEnabled && Math.Abs(_onionCacheRefTime - refTime) < 1e-7
            && _onionCacheRefColor == refRgb && _onionCacheSilhouette == silhouette)
            return;
        for (int k = 1; k <= layers; k++)
        {
            float layerAlpha = opacity / (1f + 0.7f * (k - 1));
            double pastTime = Math.Clamp(_animationTime - k * step, 0.0, anim.Duration);
            double futureTime = Math.Clamp(_animationTime + k * step, 0.0, anim.Duration);
            float depthOffset = k * depthStep;
            Vector3 pastShift = -forward * depthOffset;     // past ghosts recede from the camera
            Vector3 futureShift = forward * depthOffset;    // future ghosts move towards the camera

            _animator!.Apply(_animationIndex, pastTime);
            var pastMaterial = new MaterialUniform { BaseColorFactor = new Vector4(pastRgb, layerAlpha) };
            foreach (var item in _meshes)
            {
                if (!IsOnionMesh(item)) continue;
                EnsureOnionResources(item, layers, refEnabled);
                UploadGhostPose(item.OnionPast[k - 1].Vb, item, pastShift);
                _device.UpdateBuffer(item.OnionPast[k - 1].Ub, 0, pastMaterial);
            }

            _animator.Apply(_animationIndex, futureTime);
            var futureMaterial = new MaterialUniform { BaseColorFactor = new Vector4(futureRgb, layerAlpha) };
            foreach (var item in _meshes)
            {
                if (!IsOnionMesh(item)) continue;
                EnsureOnionResources(item, layers, refEnabled);
                UploadGhostPose(item.OnionFuture[k - 1].Vb, item, futureShift);
                _device.UpdateBuffer(item.OnionFuture[k - 1].Ub, 0, futureMaterial);
            }
        }

        // Pinned reference pose: a single extra ghost at a fixed animation time, without depth shift.
        if (refEnabled)
        {
            _animator!.Apply(_animationIndex, refTime);
            var refMaterial = new MaterialUniform { BaseColorFactor = new Vector4(refRgb, opacity) };
            foreach (var item in _meshes)
            {
                if (!IsOnionMesh(item)) continue;
                EnsureOnionResources(item, layers, true);
                if (item.OnionReference == null) continue;
                UploadGhostPose(item.OnionReference.Vb, item, Vector3.Zero);
                _device.UpdateBuffer(item.OnionReference.Ub, 0, refMaterial);
            }
        }

        // Restore the real pose; the main pass uploads it again through the dirty flags.
        _animator!.Apply(_animationIndex, _animationTime);
        _onionCacheValid = true;
        _onionCacheIndex = _animationIndex;
        _onionCacheTime = _animationTime;
        _onionCacheLayers = layers;
        _onionCacheTicks = ticks;
        _onionCacheOffset = offsetFrames;
        _onionCacheStep = step;
        _onionCachePast = pastRgb;
        _onionCacheFuture = futureRgb;
        _onionCacheOpacity = opacity;
        _onionCacheMeshCount = _meshes.Count;
        _onionCachePlaying = _animationPlaying;
        _onionCacheDistance = distanceSpacing;
        _onionCacheRadius = modelRadius;
        _onionCacheRefEnabled = refEnabled;
        _onionCacheRefTime = refTime;
        _onionCacheRefColor = refRgb;
        _onionCacheSilhouette = silhouette;
    }

    private void RenderScene(Framebuffer framebuffer, uint width, uint height)
    {
        if (_visibilityDirty) UpdateVisibility();
        UpdateShadingOverrides();
        UpdateLightViewProjection();
        EnsureDefaultMatCap();

        // Ghost poses first: they restore the real pose so the dirty upload below sends the current one.
        PrepareOnionSkin();

        // Upload dirty animated meshes and refresh their centers.
        foreach (var item in _meshes)
        {
            bool geomChanged = item.Mesh.Dirty;
            if (geomChanged)
            {
                _device.UpdateBuffer(item.VertexBuffer, 0, item.Mesh.WorldVertices);
                item.Center = ComputeCenter(item.Mesh.WorldVertices);
                item.Mesh.Dirty = false;
            }
            UpdateTessellation(item, geomChanged);
        }

        bool shadowsEnabled = _settings.Shadows && _scene != null;

        bool postActive = PostActive() && !_alphaCapture;
        Framebuffer sceneTarget = framebuffer;
        if (postActive)
        {
            EnsureSceneTarget(width, height);
            sceneTarget = _sceneTargetFb!;
        }

        // Shadow pass
        if (shadowsEnabled)
        {
            _device.UpdateBuffer(_sceneBuffer, 0, BuildSceneUniform(_camera.ViewProjection, _lightViewProj, shadowsEnabled, shadowViewProjIsCurrent: true));
            _cl.Begin();
            _cl.SetFramebuffer(_shadowFramebuffer);
            _cl.SetViewport(0, new Viewport(0, 0, ShadowMapSize, ShadowMapSize, 0, 1));
            _cl.SetScissorRect(0, 0, 0, ShadowMapSize, ShadowMapSize);
            _cl.ClearColorTarget(0, new RgbaFloat(1, 0, 0, 1));
            _cl.ClearDepthStencil(1f);
            _cl.SetPipeline(_shadowPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            foreach (var item in _meshes)
            {
                if (item.IsBlend || !item.Visible) continue;
                _cl.SetVertexBuffer(0, item.VertexBuffer);
                _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
            }
            _cl.End();
            _device.SubmitCommands(_cl);
        }

        var sceneUniform = BuildSceneUniform(_camera.ViewProjection, _lightViewProj, shadowsEnabled, shadowViewProjIsCurrent: true);
        _device.UpdateBuffer(_sceneBuffer, 0, sceneUniform);

        _cl.Begin();
        _cl.SetFramebuffer(sceneTarget);
        _cl.SetViewport(0, new Viewport(0, 0, width, height, 0, 1));
        _cl.SetScissorRect(0, 0, 0, width, height);
        // Transparent captures clear to transparent black so silhouette edges do not blend with the background color.
        _cl.ClearColorTarget(0, _alphaCapture ? new RgbaFloat(0f, 0f, 0f, 0f) : new RgbaFloat(sceneUniform.BackgroundTop.X, sceneUniform.BackgroundTop.Y, sceneUniform.BackgroundTop.Z, 1f));
        _cl.ClearDepthStencil(1f);

        // Background (skipped for transparent captures)
        if (!_alphaCapture)
        {
            _cl.SetPipeline(_backgroundPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            _cl.SetGraphicsResourceSet(1, _envSet);
            if (_bgImageSet != null) _cl.SetGraphicsResourceSet(2, _bgImageSet);
            _cl.Draw(3);
        }

        if (_scene != null && _meshes.Count > 0)
        {
            // Opaque + alpha-masked geometry
            Pipeline? boundPipeline = null;
            ResourceSet? boundMaterial = null;
            foreach (var item in _meshes)
            {
                if (item.IsBlend || !item.Visible) continue;
                int shadingMode = Math.Clamp(EffectiveShadingMode(item), 0, 2);
                var pipeline = GetShadingPipeline(shadingMode, item.DoubleSided, false);
                if (!ReferenceEquals(pipeline, boundPipeline))
                {
                    _cl.SetPipeline(pipeline);
                    boundPipeline = pipeline;
                    boundMaterial = null;
                    _cl.SetGraphicsResourceSet(0, _sceneSet);
                    _cl.SetGraphicsResourceSet(2, _envPbrSet);
                }
                if (!ReferenceEquals(item.Material.Set, boundMaterial))
                {
                    _cl.SetGraphicsResourceSet(1, item.Material.Set);
                    boundMaterial = item.Material.Set;
                }
                _cl.SetVertexBuffer(0, item.TessVertexBuffer ?? item.VertexBuffer);
                _cl.SetIndexBuffer(item.TessIndexBuffer ?? item.IndexBuffer, IndexFormat.UInt32);
                _cl.DrawIndexed(item.TessIndexBuffer != null ? (uint)item.TessIndexCount : (uint)item.Mesh.Indices.Length);
            }

            // Anime outlines: expanded back faces give a contour around Anime-shaded objects.
            if (_meshes.Any(item => !item.IsBlend && item.Visible && EffectiveShadingMode(item) == 2 && EffectiveOutlineWidth(item) > 0.001f))
            {
                _cl.SetPipeline(_outlinePipeline);
                _cl.SetGraphicsResourceSet(0, _sceneSet);
                foreach (var item in _meshes)
                {
                    if (item.IsBlend || !item.Visible || EffectiveShadingMode(item) != 2 || EffectiveOutlineWidth(item) <= 0.001f) continue;
                    _cl.SetGraphicsResourceSet(1, item.Material.Set);
                    _cl.SetVertexBuffer(0, item.VertexBuffer);
                    _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                    _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                }
                boundPipeline = null;
                boundMaterial = null;
            }

            // Onion-skin ghosts: previous (past) and next (future) frame silhouettes, far layers first, then the pinned reference pose.
            if (OnionSkinActive && !_alphaCapture)
            {
                bool refEnabled = _settings.OnionSkinReferenceEnabled;
                bool any = _meshes.Any(item => item.Visible && (item.OnionPast.Count > 0 || (refEnabled && item.OnionReference != null)));
                if (any)
                {
                    bool depthSpaced = _settings.OnionSkinOffsetDistance > 0.0001f;
                    _cl.SetPipeline(depthSpaced ? _onionXrayPipeline : _onionPipeline);
                    _cl.SetGraphicsResourceSet(0, _sceneSet);
                    foreach (bool past in new[] { true, false })
                    {
                        int layerCount = _meshes.Count == 0 ? 0 : (past ? _meshes[0].OnionPast.Count : _meshes[0].OnionFuture.Count);
                        for (int k = layerCount - 1; k >= 0; k--)
                        {
                            foreach (var item in _meshes)
                            {
                                if (!item.Visible) continue;
                                var layers = past ? item.OnionPast : item.OnionFuture;
                                if (k >= layers.Count) continue;
                                _cl.SetGraphicsResourceSet(1, layers[k].Set);
                                _cl.SetVertexBuffer(0, layers[k].Vb);
                                _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                                _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                            }
                        }
                    }
                    if (refEnabled)
                    {
                        foreach (var item in _meshes)
                        {
                            if (!item.Visible || item.OnionReference == null) continue;
                            _cl.SetGraphicsResourceSet(1, item.OnionReference.Set);
                            _cl.SetVertexBuffer(0, item.OnionReference.Vb);
                            _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                            _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                        }
                    }
                }
                boundPipeline = null;
                boundMaterial = null;
            }

            // Transparent geometry, back to front
            if (_blendMeshes.Count > 0)
            {
                var camPos = _camera.Position;
                _blendMeshes.Sort((a, b) =>
                    Vector3.DistanceSquared(b.Center, camPos).CompareTo(Vector3.DistanceSquared(a.Center, camPos)));
                boundPipeline = null;
                boundMaterial = null;
                foreach (var item in _blendMeshes)
                {
                    if (!item.Visible) continue;
                    int shadingMode = Math.Clamp(EffectiveShadingMode(item), 0, 2);
                    var pipeline = GetShadingPipeline(shadingMode, item.DoubleSided, true);
                    if (!ReferenceEquals(pipeline, boundPipeline))
                    {
                        _cl.SetPipeline(pipeline);
                        boundPipeline = pipeline;
                        boundMaterial = null;
                        _cl.SetGraphicsResourceSet(0, _sceneSet);
                        _cl.SetGraphicsResourceSet(2, _envPbrSet);
                    }
                    if (!ReferenceEquals(item.Material.Set, boundMaterial))
                    {
                        _cl.SetGraphicsResourceSet(1, item.Material.Set);
                        boundMaterial = item.Material.Set;
                    }
                    _cl.SetVertexBuffer(0, item.TessVertexBuffer ?? item.VertexBuffer);
                    _cl.SetIndexBuffer(item.TessIndexBuffer ?? item.IndexBuffer, IndexFormat.UInt32);
                    _cl.DrawIndexed(item.TessIndexBuffer != null ? (uint)item.TessIndexCount : (uint)item.Mesh.Indices.Length);
                }
            }

            // Face Orientation overlay (Blender style): front faces blue, back faces red.
            if (_settings.FaceOrientation && !_alphaCapture)
            {
                _cl.SetPipeline(_faceOrientationPipeline);
                _cl.SetGraphicsResourceSet(0, _sceneSet);
                foreach (var item in _meshes)
                {
                    if (!item.Visible) continue;
                    _cl.SetVertexBuffer(0, item.VertexBuffer);
                    _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                    _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                }
            }

            // Wireframe overlay: original polygon edges when available so quads show no diagonals.
            if (_settings.Wireframe && !_alphaCapture)
            {
                Pipeline? wireBound = null;
                foreach (var item in _meshes)
                {
                    if (item.IsBlend || !item.Visible) continue;
                    if (item.WireIndexBuffer != null)
                    {
                        if (!ReferenceEquals(wireBound, _wireLinePipeline))
                        {
                            _cl.SetPipeline(_wireLinePipeline);
                            _cl.SetGraphicsResourceSet(0, _sceneSet);
                            wireBound = _wireLinePipeline;
                        }
                        _cl.SetVertexBuffer(0, item.VertexBuffer);
                        _cl.SetIndexBuffer(item.WireIndexBuffer, IndexFormat.UInt32);
                        _cl.DrawIndexed((uint)item.WireIndexCount);
                    }
                    else
                    {
                        if (!ReferenceEquals(wireBound, _wirePipeline))
                        {
                            _cl.SetPipeline(_wirePipeline);
                            _cl.SetGraphicsResourceSet(0, _sceneSet);
                            wireBound = _wirePipeline;
                        }
                        _cl.SetVertexBuffer(0, item.VertexBuffer);
                        _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                        _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                    }
                }
            }

            // Selected mesh highlight: an accent wireframe over the chosen mesh.
            if (!_alphaCapture && _selectedMeshIndex >= 0 && _selectedMeshIndex < _meshes.Count)
            {
                var selectedItem = _meshes[_selectedMeshIndex];
                if (selectedItem.Visible)
                {
                    var highlightUniform = sceneUniform;
                    highlightUniform.WireColor = new Vector4(0.62f, 0.50f, 1.0f, 0.95f);
                    _device.UpdateBuffer(_sceneBuffer, 0, highlightUniform);
                    if (selectedItem.WireIndexBuffer != null)
                    {
                        _cl.SetPipeline(_wireLinePipeline);
                        _cl.SetGraphicsResourceSet(0, _sceneSet);
                        _cl.SetVertexBuffer(0, selectedItem.VertexBuffer);
                        _cl.SetIndexBuffer(selectedItem.WireIndexBuffer, IndexFormat.UInt32);
                        _cl.DrawIndexed((uint)selectedItem.WireIndexCount);
                    }
                    else
                    {
                        _cl.SetPipeline(_wirePipeline);
                        _cl.SetGraphicsResourceSet(0, _sceneSet);
                        _cl.SetVertexBuffer(0, selectedItem.VertexBuffer);
                        _cl.SetIndexBuffer(selectedItem.IndexBuffer, IndexFormat.UInt32);
                        _cl.DrawIndexed((uint)selectedItem.Mesh.Indices.Length);
                    }
                }
            }

            // Ground grid
            if (_settings.ShowGrid && _gridBuffer != null && _gridVertexCount > 0 && !_alphaCapture)
            {
                _cl.SetPipeline(_gridPipeline);
                _cl.SetGraphicsResourceSet(0, _sceneSet);
                _cl.SetVertexBuffer(0, _gridBuffer);
                _cl.Draw(_gridVertexCount);
            }
        }

        // Post-processing pass: read the off-screen scene and write it to the visible target.
        // When bloom is on, render the background and the emissive meshes into a small target:
        // only emitters (mesh lights, emissive materials) and the sky feed the bloom source, so
        // the mesh never adds artifacts unless its material emits light.
        if (_settings.BloomIntensity > 0.001f && _flareTargetFb != null && !_alphaCapture)
        {
            _cl.SetFramebuffer(_flareTargetFb);
            _cl.SetViewport(0, new Viewport(0, 0, _flareTargetW, _flareTargetH, 0, 1));
            _cl.SetScissorRect(0, 0, 0, _flareTargetW, _flareTargetH);
            _cl.ClearDepthStencil(1f);
            _cl.SetPipeline(_backgroundPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            _cl.SetGraphicsResourceSet(1, _envSet);
            if (_bgImageSet != null) _cl.SetGraphicsResourceSet(2, _bgImageSet);
            _cl.Draw(3);
            if (_scene != null && _meshes.Count > 0)
            {
                _cl.SetPipeline(_emissivePipeline);
                _cl.SetGraphicsResourceSet(0, _sceneSet);
                foreach (var item in _meshes)
                {
                    if (!item.Visible) continue;
                    _cl.SetGraphicsResourceSet(1, item.Material.Set);
                    _cl.SetVertexBuffer(0, item.VertexBuffer);
                    _cl.SetIndexBuffer(item.IndexBuffer, IndexFormat.UInt32);
                    _cl.DrawIndexed((uint)item.Mesh.Indices.Length);
                }
            }
        }
        if (postActive)
        {
            _cl.SetFramebuffer(framebuffer);
            _cl.SetViewport(0, new Viewport(0, 0, width, height, 0, 1));
            _cl.SetScissorRect(0, 0, 0, width, height);
            _cl.SetPipeline(_postPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            _cl.SetGraphicsResourceSet(1, _postSet!);
            _cl.Draw(3);
        }

        // Overlays (always on top): measurement ruler, then the viewing angle indicator.
        // Each overlay uses its own vertex buffer so the second upload cannot overwrite the first.
        if (!_alphaCapture)
        {
            if (BuildMeasurementOverlay())
                DrawOverlayGeometry(_overlayLineCount, _overlayTriCount, _measureBuffer!);
            if (_settings.ShowLights && BuildLightsOverlay())
                DrawOverlayGeometry(_overlayLineCount, _overlayTriCount, _overlayBuffer!);
            if (_settings.ShowViewGizmo && BuildGizmoOverlay())
                DrawOverlayGeometry(_overlayLineCount, _overlayTriCount, _gizmoBuffer!, gizmo: true);
            if (BuildHighlightOverlay())
                DrawOverlayGeometry(_overlayLineCount, _overlayTriCount, _highlightBuffer!);
            if (BuildPoseOverlay())
                DrawOverlayGeometry(_overlayLineCount, _overlayTriCount, _poseBuffer!, xray: _poseXRay);
        }

        _cl.End();
        _device.SubmitCommands(_cl);
    }

    private bool PostActive()
    {
        // Vulkan uses precompiled DXC SPIR-V without a clip-space Y flip, so the scene pass
        // renders upside down on its own. The full-screen post pass (whose triangle flips Y)
        // normalizes orientation, even when no post effect is enabled.
        if (_backend == RenderBackend.Vulkan) return true;
        var s = _settings;
        return s.BloomIntensity > 0.001f || s.Vignette > 0.001f || s.ChromaticAberration > 0.0001f
            || s.Grain > 0.001f || s.Sharpen > 0.001f;
    }

    private void EnsureSceneTarget(uint width, uint height)
    {
        if (_sceneTargetFb != null && _sceneTargetW == width && _sceneTargetH == height) return;
        _postSet?.Dispose();
        _postSet = null;
        _flareTargetView?.Dispose();
        _flareTargetView = null;
        _flareTarget?.Dispose();
        _flareTarget = null;
        _flareTargetDepth?.Dispose();
        _flareTargetDepth = null;
        _flareTargetFb?.Dispose();
        _flareTargetFb = null;
        _sceneTargetColorView?.Dispose();
        _sceneTargetColor?.Dispose();
        _sceneTargetDepth?.Dispose();
        _sceneTargetFb?.Dispose();

        _sceneTargetColor = _factory.CreateTexture(TextureDescription.Texture2D(width, height, 1, 1, _colorFormat,
            TextureUsage.RenderTarget | TextureUsage.Sampled));
        _sceneTargetColorView = _factory.CreateTextureView(_sceneTargetColor);
        _sceneTargetDepth = _factory.CreateTexture(TextureDescription.Texture2D(width, height, 1, 1, _depthFormat,
            TextureUsage.DepthStencil));
        _sceneTargetFb = _factory.CreateFramebuffer(new FramebufferDescription(_sceneTargetDepth, _sceneTargetColor));
        _flareTargetW = Math.Max(1, width / 2);
        _flareTargetH = Math.Max(1, height / 2);
        _flareTarget = _factory.CreateTexture(TextureDescription.Texture2D(_flareTargetW, _flareTargetH, 1, 1, _colorFormat,
            TextureUsage.RenderTarget | TextureUsage.Sampled));
        _flareTargetView = _factory.CreateTextureView(_flareTarget);
        // The background pipeline has a depth attachment in its output description, so the bloom
        // source target needs a matching (unused) depth buffer.
        _flareTargetDepth = _factory.CreateTexture(TextureDescription.Texture2D(_flareTargetW, _flareTargetH, 1, 1, _depthFormat,
            TextureUsage.DepthStencil));
        _flareTargetFb = _factory.CreateFramebuffer(new FramebufferDescription(_flareTargetDepth, _flareTarget));
        _postSet = _factory.CreateResourceSet(new ResourceSetDescription(_postLayout, _sceneTargetColorView, _postSampler, _flareTargetView));
        _sceneTargetW = width;
        _sceneTargetH = height;
    }

    private void DrawOverlayGeometry(uint lineCount, uint triCount, DeviceBuffer buffer, bool gizmo = false, bool xray = true)
    {
        if (lineCount > 0)
        {
            _cl.SetPipeline(gizmo ? _gizmoLinePipeline : xray ? _overlayLinePipeline : _overlayLineDepthPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            _cl.SetVertexBuffer(0, buffer);
            _cl.Draw(lineCount);
        }
        if (triCount > 0)
        {
            _cl.SetPipeline(gizmo ? _gizmoTriPipeline : xray ? _overlayTriPipeline : _overlayTriDepthPipeline);
            _cl.SetGraphicsResourceSet(0, _sceneSet);
            _cl.SetVertexBuffer(0, buffer);
            _cl.Draw(triCount, 1, lineCount, 0);
        }
    }

    private void UpdateLightViewProjection()
    {
        if (_scene == null || _scene.Bounds.IsEmpty)
        {
            _lightViewProj = Matrix4x4.Identity;
            return;
        }
        var b = _scene.Bounds;
        float radius = MathF.Max(b.Radius, 1e-4f);
        var lightDir = KeyLightDirection();
        var target = b.Center;
        var up = MathF.Abs(Vector3.Dot(lightDir, Vector3.UnitY)) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        var eye = target + lightDir * (radius * 2.4f);
        var view = Matrix4x4.CreateLookAt(eye, target, up);
        float size = radius * 1.16f;
        float near = MathF.Max(radius * 0.05f, 0.0001f);
        float far = radius * 5.6f + near;
        var proj = Matrix4x4.CreateOrthographic(size * 2f, size * 2f, near, far);
        _lightViewProj = view * proj;
    }

    public Vector3 KeyLightDirection()
    {
        float az = _settings.KeyAzimuthDeg * MathF.PI / 180f;
        float el = _settings.KeyElevationDeg * MathF.PI / 180f;
        return Vector3.Normalize(new Vector3(MathF.Cos(el) * MathF.Sin(az), MathF.Sin(el), MathF.Cos(el) * MathF.Cos(az)));
    }

    private SceneUniform BuildSceneUniform(Matrix4x4 viewProj, Matrix4x4 lightVP, bool shadowsEnabled, bool shadowViewProjIsCurrent)
    {
        var s = _settings;
        var keyDir = KeyLightDirection();
        var fillDir = FillLightDir;
        var rimDir = RimLightDir;
        float tanHalfV = MathF.Tan(_camera.FieldOfViewDeg * MathF.PI / 360f);
        float tanHalfH = tanHalfV * MathF.Max(_camera.Aspect, 0.001f);
        return new SceneUniform
        {
            ViewProj = viewProj,
            LightViewProj = lightVP,
            CameraPos = new Vector4(_camera.Position, 1f),
            KeyDirIntensity = new Vector4(keyDir, s.KeyIntensity),
            KeyColor = new Vector4(s.KeyColor, 1f),
            FillDirIntensity = new Vector4(fillDir, s.FillIntensity),
            FillColor = new Vector4(s.FillColor, 1f),
            RimDirIntensity = new Vector4(rimDir, s.RimIntensity),
            RimColor = new Vector4(s.RimColor, 1f),
            AmbientSky = new Vector4(s.AmbientSky, s.AmbientIntensity),
            AmbientGround = new Vector4(s.AmbientGround, s.EnvironmentIntensity),
            BackgroundTop = new Vector4(s.BackgroundTop, 1f),
            BackgroundBottom = new Vector4(s.BackgroundBottom, 1f),
            ShadowParams = new Vector4(shadowsEnabled ? 1f : 0f, 1f / ShadowMapSize, 0.00035f, Math.Clamp(s.ShadowStrength, 0f, 1f)),
            Adjustments = new Vector4(s.Exposure, s.TonemapMode, s.Contrast, s.Saturation),
            CameraRight = new Vector4(_camera.Right, tanHalfH),
            CameraUp = new Vector4(_camera.Up, tanHalfV),
            CameraForward = new Vector4(_camera.Forward, 0f),
            EnvironmentParams = new Vector4(s.Environment != null && s.UseEnvironment ? 1f : 0f, s.EnvironmentRotationRad, s.EnvironmentIntensity, Math.Clamp(s.EnvironmentBackground, 0f, 1f)),
            ShadingParams = new Vector4(
                s.ShadingMode,
                MathF.Max(_scene?.Bounds.Radius ?? 0.1f, 1e-4f) * 0.175f,
                MathF.Max(_envMipLevels - 1, 0),
                MathF.Max(s.OutlineWidth, 0f)),
            PostParams = new Vector4(s.BloomIntensity, s.BloomThreshold, s.Vignette, s.ChromaticAberration),
            PostParams2 = new Vector4(s.Grain, s.Sharpen,
                1f / MathF.Max(_width, 1), 1f / MathF.Max(_height, 1)),
            WireColor = new Vector4(s.WireColor, Math.Clamp(s.WireOpacity, 0f, 1f)),
            BackgroundImageParams = Vector4.Zero,
            OnionParams = new Vector4(s.OnionSkinSilhouette ? 1f : 0f, _backend == RenderBackend.Vulkan ? 1f : 0f, 0f, 0f)
        };
    }

    /// <summary>Uploads the HDR environment as a half-float texture with a box-filtered mip chain for reflections.</summary>
    private void UpdateEnvironmentResources()
    {
        var env = _settings.Environment;
        _loadedEnvironment = env;
        _envSet.Dispose();
        _envPbrSet.Dispose();
        _envMipLevels = 1;
        if (_envTexture != null) { _envView?.Dispose(); _envTexture.Dispose(); _envTexture = null; _envView = null; }

        if (env != null && env.Width > 0 && env.Height > 0 && env.Rgba.Length >= env.Width * env.Height * 4)
        {
            int w = env.Width, h = env.Height;
            int levels = Math.Min(12, 1 + (int)MathF.Floor(MathF.Log2(Math.Max(w, h))));
            var tex = _factory.CreateTexture(TextureDescription.Texture2D((uint)w, (uint)h, (uint)levels, 1, PixelFormat.R16_G16_B16_A16_Float, TextureUsage.Sampled));
            var current = (float[])env.Rgba.Clone();
            int cw = w, ch = h;
            _device.UpdateTexture(tex, ToHalfBytes(current, cw * ch), 0, 0, 0, (uint)cw, (uint)ch, 1, 0, 0);
            for (int level = 1; level < levels; level++)
            {
                int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2);
                var next = new float[nw * nh * 4];
                for (int y = 0; y < nh; y++)
                {
                    int y0 = Math.Min(ch - 1, y * 2), y1 = Math.Min(ch - 1, y * 2 + 1);
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = Math.Min(cw - 1, x * 2), x1 = Math.Min(cw - 1, x * 2 + 1);
                        int a = (y0 * cw + x0) * 4, b = (y0 * cw + x1) * 4, c = (y1 * cw + x0) * 4, d = (y1 * cw + x1) * 4;
                        int di = (y * nw + x) * 4;
                        next[di] = (current[a] + current[b] + current[c] + current[d]) * 0.25f;
                        next[di + 1] = (current[a + 1] + current[b + 1] + current[c + 1] + current[d + 1]) * 0.25f;
                        next[di + 2] = (current[a + 2] + current[b + 2] + current[c + 2] + current[d + 2]) * 0.25f;
                        next[di + 3] = (current[a + 3] + current[b + 3] + current[c + 3] + current[d + 3]) * 0.25f;
                    }
                }
                current = next; cw = nw; ch = nh;
                _device.UpdateTexture(tex, ToHalfBytes(current, cw * ch), 0, 0, 0, (uint)cw, (uint)ch, 1, (uint)level, 0);
            }
            _envTexture = tex;
            _envView = _factory.CreateTextureView(tex);
            _envMipLevels = levels;
            _envSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envView, _envSampler));
            _envPbrSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envView, _envMipSampler));
        }
        else
        {
            _envSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envDummyView, _envSampler));
            _envPbrSet = _factory.CreateResourceSet(new ResourceSetDescription(_envLayout, _envDummyView, _envMipSampler));
        }
        _dirty = true;
    }

    /// <summary>Loads or clears the optional custom background image texture.</summary>
    private void UpdateBackgroundImageResources(string path)
    {
        _loadedBackgroundImagePath = path;
        _bgImageSet?.Dispose();
        _bgImageSet = null;
        _bgImageView?.Dispose();
        _bgImageTexture?.Dispose();
        _bgImageView = null;
        _bgImageTexture = null;
        _bgImageActive = false;
        _bgImageAspect = 1f;

        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                using var image = Image.Load<Rgba32>(path);
                int w = image.Width, h = image.Height;
                if (w > 0 && h > 0)
                {
                    var pixels = new byte[w * h * 4];
                    image.CopyPixelDataTo(pixels);
                    var tex = _factory.CreateTexture(TextureDescription.Texture2D((uint)w, (uint)h, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
                    _device.UpdateTexture(tex, pixels, 0, 0, 0, (uint)w, (uint)h, 1, 0, 0);
                    _bgImageTexture = tex;
                    _bgImageView = _factory.CreateTextureView(tex);
                    _bgImageAspect = w / (float)h;
                    _bgImageActive = true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Background image load failed: " + ex.Message);
            }
        }

        _bgImageSet = _bgImageActive && _bgImageView != null
            ? _factory.CreateResourceSet(new ResourceSetDescription(_bgImageLayout, _bgImageView, _bgImageSampler))
            : _factory.CreateResourceSet(new ResourceSetDescription(_bgImageLayout, _whiteView, _bgImageSampler));
        _dirty = true;
    }

    /// <summary>Advances the selected animation by whole frames (negative goes back) and stops playback.</summary>
    public void StepAnimationFrame(int direction)
    {
        if (_scene == null || _animator == null || _animationIndex < 0 || _animationIndex >= _scene.Animations.Count) return;
        var anim = _scene.Animations[_animationIndex];
        if (!anim.Playable) return;
        _animationPlaying = false;
        _animFrameAccumulator = 0;
        double frame = 1.0 / Math.Clamp(_settings.AnimationFpsCap, 1, 240);
        double t = _animationTime + Math.Sign(direction) * frame;
        if (anim.Duration > 0)
        {
            if (t > anim.Duration) t = Loop ? t % anim.Duration : anim.Duration;
            else if (t < 0) t = Loop ? ((t % anim.Duration) + anim.Duration) % anim.Duration : 0;
        }
        else t = 0;
        _animationTime = Math.Clamp(t, 0, anim.Duration);
        _animator.Apply(_animationIndex, _animationTime);
        _dirty = true;
    }

    private static byte[] ToHalfBytes(float[] rgba, int pixels)
    {
        var bytes = new byte[pixels * 8];
        for (int i = 0; i < pixels; i++)
        {
            int si = i * 4, di = i * 8;
            WriteHalf(bytes, di, rgba[si]);
            WriteHalf(bytes, di + 2, rgba[si + 1]);
            WriteHalf(bytes, di + 4, rgba[si + 2]);
            bytes[di + 6] = 0x00; bytes[di + 7] = 0x3C; // alpha = 1.0 in half precision
        }
        return bytes;
    }

    private static void WriteHalf(byte[] dst, int offset, float value)
    {
        float v = float.IsFinite(value) ? Math.Clamp(value, 0f, 65000f) : 0f;
        ushort bits = BitConverter.HalfToUInt16Bits((Half)v);
        dst[offset] = (byte)(bits & 0xFF);
        dst[offset + 1] = (byte)(bits >> 8);
    }

    // ------------------------------------------------------------------ Measurement overlay

    private bool BuildMeasurementOverlay()
    {
        _overlayLineCount = 0;
        _overlayTriCount = 0;
        if (!MeasureStart.HasValue || _scene == null || _scene.Bounds.IsEmpty) return false;

        float radius = MathF.Max(_scene.Bounds.Radius, 1e-4f);
        var start = MeasureStart.Value;
        var end = MeasureEnd;
        var rc = _settings.RulerColor;
        var lineColor = new Vector4(rc.X, rc.Y, rc.Z, 0.72f);
        var strongColor = new Vector4(rc.X, rc.Y, rc.Z, 0.92f);
        _overlayScratch.Clear();

        if (end.HasValue)
        {
            var ab = end.Value - start;
            float rulerLength = ab.Length();
            if (rulerLength > 1e-8f)
            {
                Vector3 rulerDir = ab / rulerLength;
                var perp = Vector3.Cross(rulerDir, _camera.Forward);
                if (perp.LengthSquared() < 1e-8f) perp = Vector3.Cross(rulerDir, Vector3.UnitY);
                if (perp.LengthSquared() < 1e-8f) perp = Vector3.UnitX;
                Vector3 rulerPerp = Vector3.Normalize(perp);
                AddRulerGeometry(start, end.Value, rulerDir, rulerPerp, rulerLength, radius,
                    _settings.ShowRuler ? _settings.RulerStyle : "line", lineColor, strongColor);
            }
        }

        _overlayLineCount = (uint)_overlayScratch.Count;

        var pointColor = new Vector4(rc.X, rc.Y, rc.Z, 0.95f);
        AddOverlaySphere(start, radius * 0.011f, pointColor);
        if (end.HasValue) AddOverlaySphere(end.Value, radius * 0.011f, pointColor);
        _overlayTriCount = (uint)(_overlayScratch.Count - _overlayLineCount);

        int total = _overlayScratch.Count;
        if (_measureBuffer == null || _measureCapacity < total)
        {
            _measureBuffer?.Dispose();
            _measureCapacity = Math.Max(1024, total * 2);
            _measureBuffer = _factory.CreateBuffer(new BufferDescription((uint)(_measureCapacity * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer | BufferUsage.Dynamic));
        }

        var data = _overlayScratch.ToArray();
        _device.UpdateBuffer(_measureBuffer, 0, data);
        return total > 0;
    }

    /// <summary>Thin, semi-transparent ruler: a plain line, a line with tick marks, or a dashed line.</summary>
    private void AddRulerGeometry(Vector3 start, Vector3 end, Vector3 dir, Vector3 perp, float length, float radius,
        string style, Vector4 lineColor, Vector4 strongColor)
    {
        if (style == "ticks")
        {
            AddOverlayLine(start, end, lineColor);
            const int divisions = 10;
            for (int i = 0; i <= divisions; i++)
            {
                float t = i / (float)divisions;
                Vector3 c = start + (end - start) * t;
                bool major = i == 0 || i == divisions || i == divisions / 2;
                float halfLen = major ? radius * 0.026f : radius * 0.014f;
                AddOverlayLine(c - perp * halfLen, c + perp * halfLen, major ? strongColor : lineColor);
            }
            return;
        }

        if (style == "dashed")
        {
            int dashes = Math.Clamp((int)MathF.Round(length / MathF.Max(radius * 0.035f, 1e-5f)), 5, 120);
            for (int i = 0; i < dashes; i++)
            {
                float t0 = i / (float)dashes;
                float t1 = MathF.Min(1f, (i + 0.55f) / dashes);
                AddOverlayLine(start + dir * (length * t0), start + dir * (length * t1), lineColor);
            }
        }
        else
        {
            AddOverlayLine(start, end, lineColor);
        }

        // Short end caps
        float cap = radius * 0.020f;
        AddOverlayLine(start - perp * cap, start + perp * cap, strongColor);
        AddOverlayLine(end - perp * cap, end + perp * cap, strongColor);
    }

    private void AddOverlayLine(Vector3 a, Vector3 b, Vector4 color)
    {
        _overlayScratch.Add(new OverlayVertex { Position = a, Color = color });
        _overlayScratch.Add(new OverlayVertex { Position = b, Color = color });
    }

    /// <summary>Adds a flat ribbon (two triangles) from a to b with the given half-width along a unit side vector.</summary>
    private void AddOverlayRibbon(Vector3 a, Vector3 b, Vector3 side, float halfWidth, Vector4 color)
    {
        Vector3 o = side * halfWidth;
        Vector3 a0 = a - o, a1 = a + o, b0 = b - o, b1 = b + o;
        AddTri(a0, a1, b1, color);
        AddTri(a0, b1, b0, color);
    }

    // ------------------------------------------------------------------ Viewing angle indicator (viewpoint gizmo)

    /// <summary>Highlights one node (a bone) with a small sphere and axis cross. Pass -1 to clear it.</summary>
    public void SetHighlightNode(int nodeIndex)
    {
        if (nodeIndex < 0) nodeIndex = -1;
        if (_highlightNode == nodeIndex) return;
        _highlightNode = nodeIndex;
        _dirty = true;
    }

    /// <summary>Draws a cyan wireframe box around the given meshes as a selection outline. Pass null to clear it.</summary>
    public void SetOutlineMeshes(IReadOnlyList<int>? meshIndices)
    {
        _outlineMeshes.Clear();
        if (meshIndices != null) _outlineMeshes.AddRange(meshIndices);
        _dirty = true;
    }

    /// <summary>Screen pixel to world ray (used by the item adjust tools to move along one axis).</summary>
    public bool TryGetScreenRay(float pixelX, float pixelY, out Vector3 origin, out Vector3 direction)
    {
        if (!_camera.GetRay(pixelX, pixelY, _width, _height, out origin, out direction))
        {
            origin = default;
            direction = default;
            return false;
        }
        float len = direction.Length();
        if (len > 1e-9f) direction /= len;
        return true;
    }

    private bool BuildHighlightOverlay()
    {
        _overlayLineCount = 0;
        _overlayTriCount = 0;
        if (_scene == null || _animator == null) return false;
        _overlayScratch.Clear();
        bool hasNode = false;
        Vector3 center = default;
        float radius = 0f;
        var nodeColor = new Vector4(1f, 0.78f, 0.20f, 1f);
        if (_highlightNode >= 0 && !_scene.Bounds.IsEmpty && _animator.TryGetNodeWorldPosition(_highlightNode, out center))
        {
            hasNode = true;
            radius = MathF.Max(_scene.Bounds.Radius * 0.028f, 1e-4f);
            float cross = radius * 1.9f;
            AddOverlayLine(center - Vector3.UnitX * cross, center + Vector3.UnitX * cross, nodeColor);
            AddOverlayLine(center - Vector3.UnitY * cross, center + Vector3.UnitY * cross, nodeColor);
            AddOverlayLine(center - Vector3.UnitZ * cross, center + Vector3.UnitZ * cross, nodeColor);
        }
        if (_outlineMeshes.Count > 0)
        {
            var outlineColor = new Vector4(0.30f, 0.85f, 1f, 1f);
            foreach (int meshIndex in _outlineMeshes)
            {
                if (meshIndex < 0 || meshIndex >= _scene.Meshes.Count) continue;
                var mesh = _scene.Meshes[meshIndex];
                var verts = mesh.WorldVertices.Length == mesh.Vertices.Length ? mesh.WorldVertices : mesh.Vertices;
                if (verts.Length == 0) continue;
                Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
                foreach (var v in verts) { min = Vector3.Min(min, v.Position); max = Vector3.Max(max, v.Position); }
                if (float.IsInfinity(min.X)) continue;
                Vector3 p000 = new(min.X, min.Y, min.Z), p001 = new(min.X, min.Y, max.Z);
                Vector3 p010 = new(min.X, max.Y, min.Z), p011 = new(min.X, max.Y, max.Z);
                Vector3 p100 = new(max.X, min.Y, min.Z), p101 = new(max.X, min.Y, max.Z);
                Vector3 p110 = new(max.X, max.Y, min.Z), p111 = new(max.X, max.Y, max.Z);
                AddOverlayLine(p000, p001, outlineColor); AddOverlayLine(p001, p101, outlineColor);
                AddOverlayLine(p101, p100, outlineColor); AddOverlayLine(p100, p000, outlineColor);
                AddOverlayLine(p010, p011, outlineColor); AddOverlayLine(p011, p111, outlineColor);
                AddOverlayLine(p111, p110, outlineColor); AddOverlayLine(p110, p010, outlineColor);
                AddOverlayLine(p000, p010, outlineColor); AddOverlayLine(p001, p011, outlineColor);
                AddOverlayLine(p100, p110, outlineColor); AddOverlayLine(p101, p111, outlineColor);
            }
        }
        _overlayLineCount = (uint)_overlayScratch.Count;
        if (hasNode) AddOverlaySphere(center, radius, nodeColor);
        _overlayTriCount = (uint)(_overlayScratch.Count - _overlayLineCount);
        int total = _overlayScratch.Count;
        if (total == 0) return false;
        if (_highlightBuffer == null || _highlightCapacity < total)
        {
            _highlightBuffer?.Dispose();
            _highlightCapacity = Math.Max(1024, total * 2);
            _highlightBuffer = _factory.CreateBuffer(new BufferDescription((uint)(_highlightCapacity * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer | BufferUsage.Dynamic));
        }
        var data = _overlayScratch.ToArray();
        _device.UpdateBuffer(_highlightBuffer, 0, data);
        return total > 0;
    }

    // ------------------------------------------------------------------ Transform mode (pose editing handles)

    /// <summary>Sets the bone handles drawn in Transform mode. Pass null or an empty list to clear them.
    /// Modified handles (pose differs from the reference pose) are drawn in red.</summary>
    public void SetPoseHandles(IReadOnlyList<int>? nodes, int selected = -1, int hover = -1, IReadOnlyList<int>? modified = null)
    {
        _poseHandles.Clear();
        if (nodes != null) _poseHandles.AddRange(nodes);
        _poseSelectedNode = _poseHandles.Contains(selected) ? selected : -1;
        _poseHoverNode = _poseHandles.Contains(hover) ? hover : -1;
        _poseModified.Clear();
        if (modified != null) foreach (int node in modified) _poseModified.Add(node);
        _dirty = true;
    }

    /// <summary>Marks which pose handles are drawn in red because their bone differs from the reference pose.</summary>
    public void SetPoseModified(IReadOnlyList<int>? nodes)
    {
        _poseModified.Clear();
        if (nodes != null) foreach (int node in nodes) _poseModified.Add(node);
        _dirty = true;
    }

    public bool HasPoseHandles => _poseHandles.Count > 0;

    /// <summary>Current visual shape of the bones in the pose overlay.</summary>
    public BoneDisplayStyle PoseBoneStyle => _poseBoneStyle;

    /// <summary>Sets the visual shape of the bones in the pose overlay.</summary>
    public void SetPoseBoneStyle(BoneDisplayStyle style)
    {
        if (_poseBoneStyle == style) return;
        _poseBoneStyle = style;
        _dirty = true;
    }

    /// <summary>Highlights the handle under the mouse in Transform mode (-1 clears it).</summary>
    public void SetPoseHover(int nodeIndex)
    {
        int next = _poseHandles.Contains(nodeIndex) ? nodeIndex : -1;
        if (next == _poseHoverNode) return;
        _poseHoverNode = next;
        _dirty = true;
    }

    /// <summary>Shows the transform handle on a selected bone for the Animation Editor preview.
    /// Mode 0 draws rotation rings, 1 draws move axes and 2 draws scale axes. Pass node -1 to hide it.</summary>
    public void SetBoneGizmo(int nodeIndex, int mode)
    {
        if (nodeIndex < 0) nodeIndex = -1;
        mode = Math.Clamp(mode, 0, 2);
        if (_boneGizmoNode == nodeIndex && _boneGizmoMode == mode) return;
        _boneGizmoNode = nodeIndex;
        _boneGizmoMode = mode;
        _boneGizmoHoverAxis = -1;
        _dirty = true;
    }

    /// <summary>X-ray view of the pose overlay: true draws bones and handles on top of the mesh, false hides
    /// the parts behind the mesh.</summary>
    public void SetPoseXRay(bool enabled)
    {
        if (_poseXRay == enabled) return;
        _poseXRay = enabled;
        _dirty = true;
    }

    /// <summary>Uses global axes (true) or the selected bone axes (false) for the transform handle.</summary>
    public void SetBoneGizmoSpace(bool worldSpace)
    {
        if (_boneGizmoWorldSpace == worldSpace) return;
        _boneGizmoWorldSpace = worldSpace;
        _boneGizmoHoverAxis = -1;
        _dirty = true;
    }

    /// <summary>Shows the move handle on the IK target handle. While visible it replaces the bone handle axes.</summary>
    public void SetIkTargetGizmo(bool visible, Vector3 origin, Vector3[]? axes)
    {
        if (!visible)
        {
            if (!_ikGizmoVisible) return;
            _ikGizmoVisible = false;
            _boneGizmoHoverAxis = -1;
            _dirty = true;
            return;
        }
        if (axes == null || axes.Length < 3) return;
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z)) return;
        if (_ikGizmoVisible && Vector3.DistanceSquared(_ikGizmoOrigin, origin) < 1e-12f
            && _ikGizmoAxes[0] == axes[0] && _ikGizmoAxes[1] == axes[1] && _ikGizmoAxes[2] == axes[2]) return;
        _ikGizmoVisible = true;
        _ikGizmoOrigin = origin;
        _ikGizmoAxes = new[] { axes[0], axes[1], axes[2] };
        _dirty = true;
    }

    /// <summary>Sets ghost skeleton poses drawn in the preview (onion skin): world positions per node and a color.
    /// Pass null or an empty list to clear them.</summary>
    public void SetGhostSkeletons(IReadOnlyList<(Vector3[] Positions, Vector4 Color)>? ghosts)
    {
        _ghostSkeletons.Clear();
        if (ghosts != null)
        {
            foreach (var ghost in ghosts)
                if (ghost.Positions != null && ghost.Positions.Length > 0) _ghostSkeletons.Add(ghost);
        }
        _dirty = true;
    }

    /// <summary>Sets the motion path of the active bone drawn in the preview: a polyline of world points and
    /// small spheres at the key frames. Pass null or empty lists to clear it.</summary>
    public void SetMotionPath(IReadOnlyList<Vector3>? points, IReadOnlyList<Vector3>? keyPoints)
    {
        _motionPathPoints.Clear();
        if (points != null) _motionPathPoints.AddRange(points);
        _motionPathKeys.Clear();
        if (keyPoints != null) _motionPathKeys.AddRange(keyPoints);
        _dirty = true;
    }

    /// <summary>True when the IK target handle is drawn in the preview.</summary>
    public bool IkTargetVisible => _ikTargetVisible;

    /// <summary>Shows or hides the IK target handle in the preview at a world position.</summary>
    public void SetIkTarget(bool visible, Vector3 worldPosition)
    {
        if (!visible)
        {
            if (!_ikTargetVisible && !_ikTargetHover) return;
            _ikTargetVisible = false;
            _ikTargetHover = false;
            _dirty = true;
            return;
        }
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z)) return;
        if (_ikTargetVisible && Vector3.DistanceSquared(_ikTargetPosition, worldPosition) < 1e-12f) return;
        _ikTargetVisible = true;
        _ikTargetPosition = worldPosition;
        _dirty = true;
    }

    /// <summary>Extra selected IK targets and the pivot used by multi-target editing.</summary>
    public void SetIkMultiTargets(IReadOnlyList<Vector3>? targets, bool pivotVisible, Vector3 pivot)
    {
        _ikMultiTargets.Clear();
        if (targets != null)
            foreach (var p in targets)
                if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikMultiTargets.Add(p);
        _ikMultiPivotVisible = pivotVisible && float.IsFinite(pivot.X) && float.IsFinite(pivot.Y) && float.IsFinite(pivot.Z);
        _ikMultiPivot = pivot;
        _dirty = true;
    }

    /// <summary>Returns the axis whose trackball ring around the IK target gizmo is under a pixel.</summary>
    public bool TryPickIkGizmoRing(float pixelX, float pixelY, out int axisIndex, float radiusPx = 9f)
    {
        axisIndex = -1;
        if (!_ikGizmoVisible || _width < 4 || _height < 4) return false;
        if (!TryGetBoneGizmoFrame(out var origin, out var axes, out float length)) return false;
        float ring = RingGizmoRadius(length);
        float best = radiusPx;
        for (int axis = 0; axis < 3; axis++)
        {
            Vector3 dir = axes[axis];
            Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
            Vector3 v = Vector3.Cross(dir, u);
            const int segments = 48;
            bool prevOk = false;
            float prevX = 0f, prevY = 0f;
            for (int s = 0; s <= segments; s++)
            {
                float a = MathF.PI * 2f * s / segments;
                Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * ring;
                bool ok = TryProjectToScreen(p, out float px, out float py);
                if (ok && prevOk)
                {
                    float d = DistancePointSegment(pixelX, pixelY, prevX, prevY, px, py);
                    if (d < best) { best = d; axisIndex = axis; }
                }
                prevOk = ok;
                prevX = px;
                prevY = py;
            }
        }
        return axisIndex >= 0;
    }

    private static float RingGizmoRadius(float length) => length * 0.8f;

    /// <summary>Highlights the IK target handle when the mouse is over it.</summary>
    public void SetIkTargetHover(bool hover)
    {
        if (_ikTargetHover == hover) return;
        _ikTargetHover = hover;
        _dirty = true;
    }

    /// <summary>Shows or hides the IK pole handle (knee or elbow bend direction) at a world position.</summary>
    public void SetIkPole(bool visible, Vector3 worldPosition)
    {
        if (!visible)
        {
            if (!_ikPoleVisible && !_ikPoleHover) return;
            _ikPoleVisible = false;
            _ikPoleHover = false;
            _dirty = true;
            return;
        }
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z)) return;
        if (_ikPoleVisible && Vector3.DistanceSquared(_ikPolePosition, worldPosition) < 1e-12f) return;
        _ikPoleVisible = true;
        _ikPolePosition = worldPosition;
        _dirty = true;
    }

    /// <summary>Highlights the IK pole handle when the mouse is over it.</summary>
    public void SetIkPoleHover(bool hover)
    {
        if (_ikPoleHover == hover) return;
        _ikPoleHover = hover;
        _dirty = true;
    }

    /// <summary>Shows or hides the Spline IK Bezier control handles (four world points; the first is the fixed
    /// root and the last is the curve end). Pass null or an empty list to hide them.</summary>
    public void SetIkSplineHandles(IReadOnlyList<Vector3>? points, int hoverIndex)
    {
        _ikSplineHandles.Clear();
        if (points != null)
            foreach (var p in points)
                if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikSplineHandles.Add(p);
        _ikSplineHoverIndex = hoverIndex;
        _dirty = true;
    }

    /// <summary>Returns the editable Spline IK handle (control points 1 and 2) under a viewport pixel.</summary>
    public bool TryPickIkSplineHandle(float pixelX, float pixelY, out int handleIndex, float radiusPx = 14f)
    {
        handleIndex = -1;
        if (_ikSplineHandles.Count != 4) return false;
        float best = radiusPx * radiusPx;
        for (int i = 1; i <= 2; i++)
        {
            if (!TryProjectToScreen(_ikSplineHandles[i], out float px, out float py)) continue;
            float dx = px - pixelX, dy = py - pixelY;
            float d = dx * dx + dy * dy;
            if (d <= best) { best = d; handleIndex = i; }
        }
        return handleIndex >= 1;
    }

    /// <summary>Highlights the active IK chain, its reach ring, the pole link and the 3D limit arcs.</summary>
    public void SetIkChainOverlay(IReadOnlyList<Vector3>? chain, bool targetVisible, Vector3 target, bool poleVisible, Vector3 pole,
        float reach, IReadOnlyList<(Vector3 Origin, Vector3 Ref, Vector3 Axis, float Radius, float MinDeg, float MaxDeg, Vector4 Color)>? arcs)
    {
        _ikChainPoints.Clear();
        if (chain != null) foreach (var p in chain) if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikChainPoints.Add(p);
        _ikChainTargetVisible = targetVisible && float.IsFinite(target.X) && float.IsFinite(target.Y) && float.IsFinite(target.Z);
        _ikChainTarget = target;
        _ikChainPoleVisible = poleVisible && float.IsFinite(pole.X) && float.IsFinite(pole.Y) && float.IsFinite(pole.Z);
        _ikChainPole = pole;
        _ikChainReach = float.IsFinite(reach) && reach > 0f ? reach : 0f;
        _ikLimitArcs.Clear();
        if (arcs != null) _ikLimitArcs.AddRange(arcs);
        _dirty = true;
    }

    /// <summary>Recent trajectory trail of the IK hand or foot.</summary>
    public void SetIkTrail(IReadOnlyList<Vector3>? points)
    {
        _ikTrailPoints.Clear();
        if (points != null) foreach (var p in points) if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikTrailPoints.Add(p);
        _dirty = true;
    }

    /// <summary>IK target positions at nearby key frames (onion skin of IK keys).</summary>
    public void SetIkOnion(IReadOnlyList<Vector3>? points)
    {
        _ikOnionPoints.Clear();
        if (points != null) foreach (var p in points) if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikOnionPoints.Add(p);
        _dirty = true;
    }

    /// <summary>Mirrored ghost of the active limb and its target (live IK mirror comparison).</summary>
    public void SetIkMirror(IReadOnlyList<Vector3>? chain, bool targetVisible, Vector3 target)
    {
        _ikMirrorPoints.Clear();
        if (chain != null) foreach (var p in chain) if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikMirrorPoints.Add(p);
        _ikMirrorTargetVisible = targetVisible && float.IsFinite(target.X) && float.IsFinite(target.Y) && float.IsFinite(target.Z);
        _ikMirrorTarget = target;
        _dirty = true;
    }

    /// <summary>Warning markers in world space (mesh penetration, ground contact).</summary>
    public void SetIkMarkers(IReadOnlyList<Vector3>? points)
    {
        _ikMarkers.Clear();
        if (points != null) foreach (var p in points) if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) _ikMarkers.Add(p);
        _dirty = true;
    }

    /// <summary>Ground mark under the active foot: state 0 contact, 1 float, 2 penetration.</summary>
    public void SetIkGroundMarker(bool visible, float groundY, Vector3 center, int state)
    {
        _ikGroundMarkerVisible = visible && float.IsFinite(groundY) && float.IsFinite(center.X) && float.IsFinite(center.Z);
        _ikGroundMarkerY = groundY;
        _ikGroundMarkerCenter = center;
        _ikGroundMarkerState = Math.Clamp(state, 0, 2);
        _dirty = true;
    }

    /// <summary>Returns true when the IK pole handle is visible under a viewport pixel.</summary>
    public bool TryPickIkPole(float pixelX, float pixelY, float radiusPx = 14f)
    {
        if (!_ikPoleVisible) return false;
        if (!TryProjectToScreen(_ikPolePosition, out float px, out float py)) return false;
        float dx = px - pixelX, dy = py - pixelY;
        return dx * dx + dy * dy <= radiusPx * radiusPx;
    }

    /// <summary>Returns true when the IK target handle is visible under a viewport pixel.</summary>
    public bool TryPickIkTarget(float pixelX, float pixelY, float radiusPx = 14f)
    {
        if (!_ikTargetVisible) return false;
        if (!TryProjectToScreen(_ikTargetPosition, out float px, out float py)) return false;
        float dx = px - pixelX, dy = py - pixelY;
        return dx * dx + dy * dy <= radiusPx * radiusPx;
    }

    /// <summary>Highlights one axis of the bone transform handle (0=X, 1=Y, 2=Z; -1 clears it).</summary>
    public void SetBoneGizmoHover(int axisIndex)
    {
        int next = axisIndex >= 0 && axisIndex <= 2 ? axisIndex : -1;
        if (_boneGizmoHoverAxis == next) return;
        _boneGizmoHoverAxis = next;
        _dirty = true;
    }

    /// <summary>World rotation of a node in the pose that was applied last.</summary>
    public bool TryGetNodeWorldRotation(int nodeIndex, out Quaternion rotation)
    {
        rotation = Quaternion.Identity;
        return _animator != null && _animator.TryGetNodeWorldRotation(nodeIndex, out rotation);
    }

    /// <summary>Origin, world direction and length of one axis of the bone transform handle.</summary>
    public bool TryGetBoneGizmoAxis(int nodeIndex, int axisIndex, out Vector3 origin, out Vector3 axisWorld, out float length)
    {
        origin = default;
        axisWorld = default;
        length = 0f;
        if (axisIndex < 0 || axisIndex > 2) return false;
        if (_ikGizmoVisible)
        {
            origin = _ikGizmoOrigin;
            axisWorld = _ikGizmoAxes[axisIndex];
            length = BoneGizmoLength();
            return true;
        }
        if (_animator == null) return false;
        if (!_animator.TryGetNodeWorldPosition(nodeIndex, out origin)) return false;
        Vector3 unit = axisIndex == 0 ? Vector3.UnitX : axisIndex == 1 ? Vector3.UnitY : Vector3.UnitZ;
        if (_boneGizmoWorldSpace)
        {
            axisWorld = unit;
            length = BoneGizmoLength();
            return true;
        }
        if (!_animator.TryGetNodeWorldRotation(nodeIndex, out var rotation)) return false;
        var rotationMatrix = Matrix4x4.CreateFromQuaternion(rotation);
        Vector3 dir = Vector3.TransformNormal(unit, rotationMatrix);
        if (dir.LengthSquared() < 1e-12f) return false;
        axisWorld = Vector3.Normalize(dir);
        length = BoneGizmoLength();
        return true;
    }

    private float BoneGizmoLength()
    {
        if (_scene == null || _scene.Bounds.IsEmpty) return 0.1f;
        return MathF.Max(_scene.Bounds.Radius * 0.11f, 1e-4f);
    }

    private bool TryGetBoneGizmoFrame(out Vector3 origin, out Vector3[] axes, out float length)
    {
        origin = default;
        axes = Array.Empty<Vector3>();
        length = 0f;
        if (_ikGizmoVisible)
        {
            origin = _ikGizmoOrigin;
            axes = _ikGizmoAxes;
            length = BoneGizmoLength();
            return true;
        }
        if (_boneGizmoNode < 0 || _animator == null) return false;
        if (!_animator.TryGetNodeWorldPosition(_boneGizmoNode, out origin)) return false;
        Vector3[] units = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var result = new Vector3[3];
        if (_boneGizmoWorldSpace)
        {
            axes = units;
            length = BoneGizmoLength();
            return true;
        }
        if (!_animator.TryGetNodeWorldRotation(_boneGizmoNode, out var rotation)) return false;
        var m = Matrix4x4.CreateFromQuaternion(rotation);
        for (int i = 0; i < 3; i++)
        {
            Vector3 d = Vector3.TransformNormal(units[i], m);
            result[i] = d.LengthSquared() > 1e-12f ? Vector3.Normalize(d) : units[i];
        }
        axes = result;
        length = BoneGizmoLength();
        return true;
    }

    /// <summary>Returns the transform-handle axis under a viewport pixel (0=X, 1=Y, 2=Z), or false when the click misses.</summary>
    public bool TryPickBoneGizmo(float pixelX, float pixelY, out int axisIndex, float radiusPx = 12f)
    {
        axisIndex = -1;
        if (_width < 4 || _height < 4) return false;
        if (!TryGetBoneGizmoFrame(out var origin, out var axes, out float length)) return false;
        float best = radiusPx;
        float ring = length * 0.8f;
        int mode = _ikGizmoVisible ? 1 : _boneGizmoMode;
        for (int axis = 0; axis < 3; axis++)
        {
            Vector3 dir = axes[axis];
            if (mode == 0)
            {
                Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
                Vector3 v = Vector3.Cross(dir, u);
                const int segments = 36;
                bool prevOk = false;
                float prevX = 0f, prevY = 0f;
                for (int s = 0; s <= segments; s++)
                {
                    float a = MathF.PI * 2f * s / segments;
                    Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * ring;
                    bool ok = TryProjectToScreen(p, out float px, out float py);
                    if (ok && prevOk)
                    {
                        float d = DistancePointSegment(pixelX, pixelY, prevX, prevY, px, py);
                        if (d < best) { best = d; axisIndex = axis; }
                    }
                    prevOk = ok;
                    prevX = px;
                    prevY = py;
                }
            }
            else
            {
                Vector3 tip = origin + dir * length;
                if (!TryProjectToScreen(origin, out float ox, out float oy)) continue;
                if (!TryProjectToScreen(tip, out float tx, out float ty)) continue;
                float d = DistancePointSegment(pixelX, pixelY, ox, oy, tx, ty);
                if (d < best) { best = d; axisIndex = axis; }
            }
        }
        return axisIndex >= 0;
    }

    private static float DistancePointSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay;
        float len2 = dx * dx + dy * dy;
        float t = len2 > 1e-8f ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len2, 0f, 1f) : 0f;
        float cx = ax + dx * t, cy = ay + dy * t;
        return MathF.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
    }

    /// <summary>World position of a node in the pose that was applied last.</summary>
    /// <summary>Centers the orbit camera on a node without changing the orbit angles (F key in the editor).</summary>
    public bool FocusNode(int nodeIndex)
    {
        if (!TryGetNodeWorldPosition(nodeIndex, out var position)) return false;
        _camera.Target = position;
        return true;
    }

    public bool TryGetNodeWorldPosition(int nodeIndex, out Vector3 position)
    {
        position = default;
        return _animator != null && _animator.TryGetNodeWorldPosition(nodeIndex, out position);
    }

    /// <summary>Projects a world point to viewport pixel coordinates (0,0 top-left). False when the point is behind the camera.</summary>
    public bool TryProjectToScreen(Vector3 world, out float pixelX, out float pixelY)
    {
        pixelX = pixelY = 0f;
        if (_width < 4 || _height < 4) return false;
        var clip = Vector4.Transform(new Vector4(world, 1f), _camera.ViewProjection);
        if (clip.W <= 1e-6f) return false;
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        pixelX = (ndcX * 0.5f + 0.5f) * _width;
        pixelY = (0.5f - ndcY * 0.5f) * _height;
        return float.IsFinite(pixelX) && float.IsFinite(pixelY);
    }

    /// <summary>Returns the bone handle nearest to a viewport click, or -1 when none is within the radius.</summary>
    public int PickPoseHandle(float pixelX, float pixelY, float radiusPx = 16f)
    {
        if (_poseHandles.Count == 0 || _animator == null) return -1;
        int best = -1;
        float bestDist = radiusPx * radiusPx;
        float bestDepth = float.PositiveInfinity;
        foreach (int node in _poseHandles)
        {
            if (!_animator.TryGetNodeWorldPosition(node, out var world)) continue;
            if (!TryProjectToScreen(world, out float px, out float py)) continue;
            float dx = px - pixelX, dy = py - pixelY;
            float dist = dx * dx + dy * dy;
            if (dist > radiusPx * radiusPx) continue;
            float depth = Vector3.Dot(world - _camera.Position, _camera.Forward);
            bool better = best < 0 || dist < bestDist - 4f || (MathF.Abs(dist - bestDist) <= 4f && depth < bestDepth);
            if (better)
            {
                best = node;
                bestDist = dist;
                bestDepth = depth;
            }
        }
        return best;
    }

    /// <summary>Intersects the picking ray under a viewport pixel with a plane (world point and normal).</summary>
    public bool TryRayPlane(float pixelX, float pixelY, Vector3 planePoint, Vector3 planeNormal, out Vector3 world)
    {
        world = default;
        if (_width < 4 || _height < 4) return false;
        if (!_camera.GetRay(pixelX, pixelY, _width, _height, out var origin, out var dir)) return false;
        float denom = Vector3.Dot(dir, planeNormal);
        if (MathF.Abs(denom) < 1e-7f) return false;
        float t = Vector3.Dot(planePoint - origin, planeNormal) / denom;
        world = origin + dir * t;
        return float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z);
    }

    /// <summary>Milliseconds spent in the last overlay (bone handles, gizmo, IK targets, ghosts) build.</summary>
    public double LastPoseBuildMs { get; private set; }

    private bool BuildPoseOverlay()
    {
        var overlayTimer = System.Diagnostics.Stopwatch.StartNew();
        _overlayLineCount = 0;
        _overlayTriCount = 0;
        if ((_poseHandles.Count == 0 && !_ikTargetVisible && !_ikPoleVisible && !_ikGizmoVisible && _ikMultiTargets.Count == 0 && !_ikMultiPivotVisible && _ghostSkeletons.Count == 0 && _motionPathPoints.Count == 0 && _motionPathKeys.Count == 0 && _ikSplineHandles.Count == 0
                && _ikChainPoints.Count == 0 && _ikLimitArcs.Count == 0 && _ikTrailPoints.Count == 0 && _ikOnionPoints.Count == 0
                && _ikMirrorPoints.Count == 0 && _ikMarkers.Count == 0 && !_ikGroundMarkerVisible && !_ikChainTargetVisible && !_ikChainPoleVisible && !_ikMirrorTargetVisible)
            || _scene == null || _scene.Bounds.IsEmpty || _animator == null) return false;
        var lineColor = new Vector4(0.35f, 0.85f, 1f, 0.75f);
        var modifiedLineColor = new Vector4(1f, 0.27f, 0.27f, 0.80f);
        var normalColor = new Vector4(0.55f, 0.9f, 1f, 0.95f);
        var modifiedColor = new Vector4(1f, 0.27f, 0.27f, 1f);
        var hoverColor = new Vector4(1f, 1f, 1f, 1f);
        var selectedColor = new Vector4(1f, 0.80f, 0.20f, 1f);
        _overlayScratch.Clear();
        // Bones drawn between a handle and its parent handle using the selected display style.
        foreach (int node in _poseHandles)
        {
            if (node < 0 || node >= _scene.Nodes.Count) continue;
            int parent = _scene.Nodes[node].Parent;
            if (parent < 0 || !_poseHandles.Contains(parent)) continue;
            if (!_animator.TryGetNodeWorldPosition(node, out var a) || !_animator.TryGetNodeWorldPosition(parent, out var b)) continue;
            bool modified = _poseModified.Contains(node) || _poseModified.Contains(parent);
            bool selected = node == _poseSelectedNode || parent == _poseSelectedNode;
            bool hover = node == _poseHoverNode || parent == _poseHoverNode;
            var color = selected ? selectedColor : hover ? hoverColor : modified ? modifiedColor : lineColor;
            AddPoseBoneLines(b, a, color, _poseBoneStyle);
        }
        AddGhostSkeletonLines();
        AddMotionPathLines();
        AddBoneGizmoLines();
        AddIkTargetLines();
        AddIkSplineHandleLines();
        AddIkPoleLines();
        AddIkProLines();
        _overlayLineCount = (uint)_overlayScratch.Count;
        foreach (int node in _poseHandles)
        {
            if (!_animator.TryGetNodeWorldPosition(node, out var pos)) continue;
            int parent = node >= 0 && node < _scene.Nodes.Count ? _scene.Nodes[node].Parent : -1;
            bool selected = node == _poseSelectedNode;
            bool hover = node == _poseHoverNode;
            bool modified = _poseModified.Contains(node);
            if (parent >= 0 && _poseHandles.Contains(parent) && _animator.TryGetNodeWorldPosition(parent, out var parentPos))
            {
                bool parentModified = _poseModified.Contains(parent);
                bool parentSelected = parent == _poseSelectedNode;
                var shapeColor = selected || parentSelected ? selectedColor : hover ? hoverColor : modified || parentModified ? modifiedColor : normalColor;
                AddPoseBoneSolids(parentPos, pos, shapeColor, _poseBoneStyle);
            }
            // Keep bone handles a small, fixed size on screen so zooming in never covers the model.
            float r = OverlayPixelRadius(pos, selected ? 6.2f : hover ? 5.4f : 4.0f);
            var color = selected ? selectedColor : hover ? hoverColor : modified ? modifiedColor : normalColor;
            if (selected || hover) AddOverlaySphere(pos, r * 2.2f, new Vector4(color.X, color.Y, color.Z, 0.16f));
            AddOverlaySphere(pos, r, color);
        }
        AddBoneGizmoSolids();
        AddIkTargetSolids();
        AddIkSplineHandleSolids();
        AddIkPoleSolids();
        AddMotionPathSolids();
        AddIkProSolids();
        _overlayTriCount = (uint)(_overlayScratch.Count - _overlayLineCount);
        int total = _overlayScratch.Count;
        if (total == 0)
        {
            LastPoseBuildMs = overlayTimer.Elapsed.TotalMilliseconds;
            return false;
        }
        if (_poseBuffer == null || _poseCapacity < total)
        {
            _poseBuffer?.Dispose();
            _poseCapacity = Math.Max(1024, total * 2);
            _poseBuffer = _factory.CreateBuffer(new BufferDescription((uint)(_poseCapacity * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer | BufferUsage.Dynamic));
        }
        // Upload directly from the list memory: no array copy on every frame.
        _device.UpdateBuffer(_poseBuffer, 0, CollectionsMarshal.AsSpan(_overlayScratch));
        LastPoseBuildMs = overlayTimer.Elapsed.TotalMilliseconds;
        return true;
    }

    /// <summary>World-space radius that projects to roughly the requested pixel radius at a world point.</summary>
    private float OverlayPixelRadius(Vector3 worldPos, float pixels)
    {
        if (_height < 4 || _width < 4) return 0.001f;
        float depth = _camera.Orthographic
            ? MathF.Max(_camera.Distance, 1e-4f)
            : MathF.Max(Vector3.Dot(worldPos - _camera.Position, _camera.Forward), 1e-4f);
        float worldHeight = 2f * depth * MathF.Tan(_camera.FieldOfViewDeg * MathF.PI / 360f);
        return MathF.Max(1e-5f, pixels * worldHeight / _height);
    }

    private static readonly Vector4[] BoneGizmoColors =
    {
        new(0.96f, 0.33f, 0.38f, 1f),
        new(0.52f, 0.90f, 0.42f, 1f),
        new(0.32f, 0.58f, 1.0f, 1f)
    };

    private static Vector4 BoneGizmoColor(int axis, bool hover)
    {
        var c = BoneGizmoColors[axis];
        if (!hover) return c;
        return new Vector4(MathF.Min(1f, c.X * 1.2f + 0.25f), MathF.Min(1f, c.Y * 1.2f + 0.25f), MathF.Min(1f, c.Z * 1.2f + 0.25f), 1f);
    }

    private void AddBoneGizmoLines()
    {
        if (_boneGizmoNode < 0 && !_ikGizmoVisible) return;
        if (!TryGetBoneGizmoFrame(out var origin, out var axes, out float length)) return;
        float ring = length * 0.8f;
        int mode = _ikGizmoVisible ? 1 : _boneGizmoMode;
        for (int axis = 0; axis < 3; axis++)
        {
            Vector3 dir = axes[axis];
            var color = BoneGizmoColor(axis, axis == _boneGizmoHoverAxis);
            if (mode == 0)
            {
                Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
                Vector3 v = Vector3.Cross(dir, u);
                const int segments = 40;
                Vector3 prev = origin + u * ring;
                for (int s = 1; s <= segments; s++)
                {
                    float a = MathF.PI * 2f * s / segments;
                    Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * ring;
                    AddOverlayLine(prev, p, color);
                    prev = p;
                }
            }
            else
            {
                Vector3 tip = origin + dir * length;
                AddOverlayLine(origin, tip, color);
                if (mode == 1)
                {
                    // Arrow wings for the move handle.
                    Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
                    Vector3 v = Vector3.Cross(dir, u);
                    float back = length * 0.2f, side = length * 0.075f;
                    AddOverlayLine(tip - dir * back + u * side, tip, color);
                    AddOverlayLine(tip - dir * back - u * side, tip, color);
                    AddOverlayLine(tip - dir * back + v * side, tip, color);
                    AddOverlayLine(tip - dir * back - v * side, tip, color);
                }
                else
                {
                    // Wire cube at the tip for the scale handle.
                    Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
                    Vector3 v = Vector3.Cross(dir, u);
                    float hs = length * 0.075f;
                    var corners = new Vector3[8];
                    for (int k = 0; k < 8; k++)
                        corners[k] = tip + dir * (((k & 1) == 0) ? -hs : hs) + u * (((k & 2) == 0) ? -hs : hs) + v * (((k & 4) == 0) ? -hs : hs);
                    int[] edges = { 0, 1, 0, 2, 0, 4, 1, 3, 1, 5, 2, 3, 2, 6, 3, 7, 4, 5, 4, 6, 5, 7, 6, 7 };
                    for (int e = 0; e < edges.Length; e += 2)
                        AddOverlayLine(corners[edges[e]], corners[edges[e + 1]], color);
                }
                if (_ikGizmoVisible)
                {
                    // Trackball ring for each target axis: pick it to move along that axis by turning around it.
                    Vector3 u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
                    Vector3 v = Vector3.Cross(dir, u);
                    float trackRing = RingGizmoRadius(length);
                    var ringColor = new Vector4(color.X, color.Y, color.Z, axis == _boneGizmoHoverAxis ? 1f : 0.60f);
                    const int ringSegments = 48;
                    Vector3 prevRing = origin + u * trackRing;
                    for (int s = 1; s <= ringSegments; s++)
                    {
                        float a = MathF.PI * 2f * s / ringSegments;
                        Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * trackRing;
                        AddOverlayLine(prevRing, p, ringColor);
                        prevRing = p;
                    }
                }
            }
        }
    }

    private void AddGhostSkeletonLines()
    {
        if (_ghostSkeletons.Count == 0 || _scene == null) return;
        int n = _scene.Nodes.Count;
        foreach (var (positions, color) in _ghostSkeletons)
        {
            if (positions == null) continue;
            for (int i = 0; i < n && i < positions.Length; i++)
            {
                int parent = _scene.Nodes[i].Parent;
                if (parent < 0 || parent >= positions.Length) continue;
                AddOverlayLine(positions[i], positions[parent], color);
            }
        }
    }

    private float MotionPathPointRadius() => _scene != null && !_scene.Bounds.IsEmpty ? MathF.Max(_scene.Bounds.Radius * 0.010f, 1e-4f) : 0.025f;

    private void AddMotionPathLines()
    {
        if (_motionPathPoints.Count == 0) return;
        var color = new Vector4(1f, 0.86f, 0.25f, 0.80f);
        for (int i = 0; i + 1 < _motionPathPoints.Count; i++)
        {
            Vector3 a = _motionPathPoints[i];
            Vector3 b = _motionPathPoints[i + 1];
            if (Vector3.DistanceSquared(a, b) < 1e-12f) continue;
            AddOverlayLine(a, b, color);
        }
    }

    private void AddMotionPathSolids()
    {
        if (_motionPathKeys.Count == 0) return;
        float radius = MotionPathPointRadius();
        var color = new Vector4(1f, 0.72f, 0.15f, 1f);
        foreach (var key in _motionPathKeys) AddOverlaySphere(key, radius, color);
    }

    private float IkTargetRadius() => _scene != null && !_scene.Bounds.IsEmpty ? MathF.Max(_scene.Bounds.Radius * 0.02f, 1e-4f) : 0.05f;

    private void AddIkTargetLines()
    {
        if (!_ikTargetVisible) return;
        float cross = IkTargetRadius() * 2.2f;
        var color = _ikTargetHover ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(1f, 0.42f, 0.82f, 1f);
        AddOverlayLine(_ikTargetPosition - Vector3.UnitX * cross, _ikTargetPosition + Vector3.UnitX * cross, color);
        AddOverlayLine(_ikTargetPosition - Vector3.UnitY * cross, _ikTargetPosition + Vector3.UnitY * cross, color);
        AddOverlayLine(_ikTargetPosition - Vector3.UnitZ * cross, _ikTargetPosition + Vector3.UnitZ * cross, color);
    }

    private void AddIkTargetSolids()
    {
        if (!_ikTargetVisible) return;
        float radius = IkTargetRadius();
        var color = _ikTargetHover ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(1f, 0.42f, 0.82f, 1f);
        if (_ikTargetHover) AddOverlaySphere(_ikTargetPosition, radius * 1.8f, new Vector4(color.X, color.Y, color.Z, 0.30f));
        AddOverlaySphere(_ikTargetPosition, radius, color);
        var multiColor = new Vector4(0.20f, 0.95f, 1f, 1f);
        foreach (var extra in _ikMultiTargets)
        {
            AddOverlaySphere(extra, radius * 0.72f, multiColor);
            AddOverlaySphere(extra, radius * 1.35f, new Vector4(0.20f, 0.95f, 1f, 0.18f));
        }
        if (_ikMultiPivotVisible)
        {
            var pivotColor = new Vector4(1f, 0.90f, 0.25f, 1f);
            AddOverlaySphere(_ikMultiPivot, radius * 0.85f, pivotColor);
            AddOverlaySphere(_ikMultiPivot, radius * 1.7f, new Vector4(1f, 0.90f, 0.25f, 0.22f));
            float arm = radius * 1.5f;
            AddOverlayLine(_ikMultiPivot - Vector3.UnitX * arm, _ikMultiPivot + Vector3.UnitX * arm, pivotColor);
            AddOverlayLine(_ikMultiPivot - Vector3.UnitY * arm, _ikMultiPivot + Vector3.UnitY * arm, pivotColor);
            AddOverlayLine(_ikMultiPivot - Vector3.UnitZ * arm, _ikMultiPivot + Vector3.UnitZ * arm, pivotColor);
        }
    }

    private void AddIkSplineHandleLines()
    {
        if (_ikSplineHandles.Count != 4) return;
        var curveColor = new Vector4(0.25f, 0.95f, 0.95f, 0.95f);
        var cageColor = new Vector4(0.95f, 0.65f, 0.20f, 0.55f);
        Vector3 p0 = _ikSplineHandles[0], p1 = _ikSplineHandles[1], p2 = _ikSplineHandles[2], p3 = _ikSplineHandles[3];
        Vector3 prev = p0;
        const int segments = 32;
        for (int i = 1; i <= segments; i++)
        {
            float t = i / (float)segments;
            float u = 1f - t;
            Vector3 p = p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
            AddOverlayLine(prev, p, curveColor);
            prev = p;
        }
        AddOverlayLine(p0, p1, cageColor);
        AddOverlayLine(p1, p2, cageColor);
        AddOverlayLine(p2, p3, cageColor);
    }

    private void AddIkSplineHandleSolids()
    {
        if (_ikSplineHandles.Count != 4) return;
        float radius = IkTargetRadius() * 0.72f;
        for (int i = 0; i < 4; i++)
        {
            bool editable = i >= 1 && i <= 2;
            bool hover = i == _ikSplineHoverIndex;
            var color = hover ? new Vector4(1f, 1f, 1f, 1f) : editable ? new Vector4(1f, 0.72f, 0.18f, 1f) : new Vector4(0.55f, 0.70f, 0.80f, 0.85f);
            if (hover) AddOverlaySphere(_ikSplineHandles[i], radius * 1.8f, new Vector4(color.X, color.Y, color.Z, 0.30f));
            AddOverlaySphere(_ikSplineHandles[i], editable ? radius : radius * 0.65f, color);
        }
    }

    private void AddIkPoleLines()
    {
        if (!_ikPoleVisible) return;
        float cross = IkTargetRadius() * 2.2f;
        var color = _ikPoleHover ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.30f, 0.95f, 0.65f, 1f);
        AddOverlayLine(_ikPolePosition - Vector3.UnitX * cross, _ikPolePosition + Vector3.UnitX * cross, color);
        AddOverlayLine(_ikPolePosition - Vector3.UnitY * cross, _ikPolePosition + Vector3.UnitY * cross, color);
        AddOverlayLine(_ikPolePosition - Vector3.UnitZ * cross, _ikPolePosition + Vector3.UnitZ * cross, color);
    }

    private void AddIkPoleSolids()
    {
        if (!_ikPoleVisible) return;
        float radius = IkTargetRadius() * 0.85f;
        var color = _ikPoleHover ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.30f, 0.95f, 0.65f, 1f);
        if (_ikPoleHover) AddOverlaySphere(_ikPolePosition, radius * 1.8f, new Vector4(color.X, color.Y, color.Z, 0.30f));
        AddOverlaySphere(_ikPolePosition, radius, color);
    }

    private void AddIkProLines()
    {
        if (_ikChainPoints.Count >= 2)
        {
            var chainColor = new Vector4(0.20f, 0.92f, 1f, 0.95f);
            for (int i = 0; i + 1 < _ikChainPoints.Count; i++)
                AddOverlayLine(_ikChainPoints[i], _ikChainPoints[i + 1], chainColor);
            if (_ikChainPoleVisible)
            {
                var poleColor = new Vector4(0.35f, 1f, 0.55f, 0.85f);
                Vector3 root = _ikChainPoints[^1];
                Vector3 mid = _ikChainPoints[^1] - (_ikChainPoints[^1] - _ikChainPoints[0]) * 0.05f;
                Vector3 dir = _ikChainPole - root;
                float len = dir.Length();
                if (len > 1e-6f)
                {
                    // Dashed link from the chain root to the pole handle.
                    int dashes = Math.Clamp((int)(len / MathF.Max(_scene != null && !_scene.Bounds.IsEmpty ? _scene.Bounds.Radius * 0.03f : 0.02f, 1e-5f)), 3, 40);
                    for (int d = 0; d < dashes; d++)
                    {
                        float t0 = d / (float)dashes, t1 = MathF.Min(1f, (d + 0.55f) / dashes);
                        AddOverlayLine(root + dir * t0, root + dir * t1, poleColor);
                    }
                }
                _ = mid;
            }
            if (_ikChainReach > 1e-5f)
            {
                Vector3 root = _ikChainPoints[^1];
                Vector3 end = _ikChainTargetVisible ? _ikChainTarget : _ikChainPoints[0];
                Vector3 axis = end - root;
                if (axis.LengthSquared() < 1e-10f) axis = _ikChainPoints[0] - root;
                if (axis.LengthSquared() > 1e-10f)
                {
                    axis = Vector3.Normalize(axis);
                    Vector3 u = MathF.Abs(axis.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitX));
                    Vector3 v = Vector3.Cross(axis, u);
                    var reachColor = new Vector4(0.20f, 0.92f, 1f, 0.22f);
                    const int seg = 48;
                    Vector3 prev = root + u * _ikChainReach;
                    for (int s = 1; s <= seg; s++)
                    {
                        float a = MathF.PI * 2f * s / seg;
                        Vector3 p = root + (u * MathF.Cos(a) + v * MathF.Sin(a)) * _ikChainReach;
                        AddOverlayLine(prev, p, reachColor);
                        prev = p;
                    }
                }
            }
        }
        foreach (var arc in _ikLimitArcs)
        {
            Vector3 axis = arc.Axis.LengthSquared() > 1e-10f ? Vector3.Normalize(arc.Axis) : Vector3.UnitX;
            Vector3 reference = arc.Ref - axis * Vector3.Dot(arc.Ref, axis);
            if (reference.LengthSquared() < 1e-10f) continue;
            reference = Vector3.Normalize(reference);
            Vector3 side = Vector3.Cross(axis, reference);
            float lo = arc.MinDeg, hi = arc.MaxDeg;
            if (hi < lo) (lo, hi) = (hi, lo);
            int seg = Math.Clamp((int)((hi - lo) / 6f), 4, 72);
            Vector3 prev = arc.Origin + (reference * MathF.Cos(lo * MathF.PI / 180f) + side * MathF.Sin(lo * MathF.PI / 180f)) * arc.Radius;
            for (int s = 1; s <= seg; s++)
            {
                float a = (lo + (hi - lo) * s / seg) * MathF.PI / 180f;
                Vector3 p = arc.Origin + (reference * MathF.Cos(a) + side * MathF.Sin(a)) * arc.Radius;
                AddOverlayLine(prev, p, arc.Color);
                prev = p;
            }
        }
        if (_ikTrailPoints.Count >= 2)
        {
            for (int i = 0; i + 1 < _ikTrailPoints.Count; i++)
            {
                float t = (i + 1) / (float)(_ikTrailPoints.Count - 1);
                AddOverlayLine(_ikTrailPoints[i], _ikTrailPoints[i + 1], new Vector4(1f, 0.62f, 0.20f, 0.25f + 0.65f * t));
            }
        }
        if (_ikOnionPoints.Count >= 2)
        {
            var onionColor = new Vector4(1f, 0.85f, 0.35f, 0.70f);
            for (int i = 0; i + 1 < _ikOnionPoints.Count; i++)
                AddOverlayLine(_ikOnionPoints[i], _ikOnionPoints[i + 1], onionColor);
        }
        if (_ikMirrorPoints.Count >= 2)
        {
            var mirrorColor = new Vector4(1f, 0.45f, 0.92f, 0.80f);
            for (int i = 0; i + 1 < _ikMirrorPoints.Count; i++)
                AddOverlayLine(_ikMirrorPoints[i], _ikMirrorPoints[i + 1], mirrorColor);
        }
        if (_ikMirrorTargetVisible)
        {
            float cross = IkTargetRadius() * 2.2f;
            var color = new Vector4(1f, 0.45f, 0.92f, 1f);
            AddOverlayLine(_ikMirrorTarget - Vector3.UnitX * cross, _ikMirrorTarget + Vector3.UnitX * cross, color);
            AddOverlayLine(_ikMirrorTarget - Vector3.UnitY * cross, _ikMirrorTarget + Vector3.UnitY * cross, color);
            AddOverlayLine(_ikMirrorTarget - Vector3.UnitZ * cross, _ikMirrorTarget + Vector3.UnitZ * cross, color);
        }
        foreach (var marker in _ikMarkers)
        {
            float cross = IkTargetRadius() * 2.4f;
            var color = new Vector4(1f, 0.25f, 0.25f, 1f);
            AddOverlayLine(marker - Vector3.UnitX * cross, marker + Vector3.UnitX * cross, color);
            AddOverlayLine(marker - Vector3.UnitY * cross, marker + Vector3.UnitY * cross, color);
            AddOverlayLine(marker - Vector3.UnitZ * cross, marker + Vector3.UnitZ * cross, color);
        }
        if (_ikGroundMarkerVisible)
        {
            var color = _ikGroundMarkerState == 2 ? new Vector4(1f, 0.25f, 0.25f, 0.95f)
                : _ikGroundMarkerState == 1 ? new Vector4(1f, 0.85f, 0.25f, 0.95f)
                : new Vector4(0.30f, 0.95f, 0.55f, 0.95f);
            Vector3 center = new(_ikGroundMarkerCenter.X, _ikGroundMarkerY, _ikGroundMarkerCenter.Z);
            float radius = _scene != null && !_scene.Bounds.IsEmpty ? MathF.Max(_scene.Bounds.Radius * 0.08f, 1e-4f) : 0.05f;
            const int seg = 28;
            Vector3 prev = center + Vector3.UnitX * radius;
            for (int s = 1; s <= seg; s++)
            {
                float a = MathF.PI * 2f * s / seg;
                Vector3 p = center + (Vector3.UnitX * MathF.Cos(a) + Vector3.UnitZ * MathF.Sin(a)) * radius;
                AddOverlayLine(prev, p, color);
                prev = p;
            }
            AddOverlayLine(center - Vector3.UnitX * radius, center + Vector3.UnitX * radius, color);
            AddOverlayLine(center - Vector3.UnitZ * radius, center + Vector3.UnitZ * radius, color);
        }
    }

    private void AddIkProSolids()
    {
        if (_ikOnionPoints.Count > 0)
        {
            var color = new Vector4(1f, 0.72f, 0.15f, 1f);
            float radius = _scene != null && !_scene.Bounds.IsEmpty ? MathF.Max(_scene.Bounds.Radius * 0.010f, 1e-4f) : 0.02f;
            foreach (var p in _ikOnionPoints) AddOverlaySphere(p, radius, color);
        }
        foreach (var marker in _ikMarkers)
            AddOverlaySphere(marker, IkTargetRadius() * 0.75f, new Vector4(1f, 0.25f, 0.25f, 1f));
    }

    private void AddBoneGizmoSolids()
    {
        if (_boneGizmoNode < 0 && !_ikGizmoVisible) return;
        if (!TryGetBoneGizmoFrame(out var origin, out var axes, out float length)) return;
        int mode = _ikGizmoVisible ? 1 : _boneGizmoMode;
        AddOverlaySphere(origin, length * 0.045f, new Vector4(0.92f, 0.94f, 1f, 0.9f));
        for (int axis = 0; axis < 3; axis++)
        {
            var color = BoneGizmoColor(axis, axis == _boneGizmoHoverAxis);
            Vector3 tip = origin + axes[axis] * length;
            if (mode == 1) AddOverlaySphere(tip, length * 0.05f, color);
            else if (mode == 2) AddOverlaySphere(tip, length * 0.035f, color);
        }
    }

    private bool BuildGizmoOverlay()
    {
        _overlayLineCount = 0;
        _overlayTriCount = 0;
        if (_width < 4 || _height < 4) return false;

        float aspect = _width / (float)_height;
        float tanV = MathF.Tan(_camera.FieldOfViewDeg * MathF.PI / 360f);
        float tanH = tanV * aspect;
        // Keep the gizmo well in front of the near plane (near is at most ~2% of the camera distance).
        float depth = MathF.Max(_camera.Distance * 0.05f, 0.001f);
        Vector3 forward = _camera.Forward;
        Vector3 right = _camera.Right;
        Vector3 up = _camera.Up;

        // Place the gizmo in the lower-left corner of the screen. In orthographic projection the
        // screen extents are Distance-based, and placing it at the target depth guarantees clipping never hides it.
        const float ndcX = -0.80f, ndcY = -0.80f;
        float span = _camera.Orthographic ? _camera.Distance : depth;
        float forwardDist = _camera.Orthographic ? _camera.Distance : depth;
        Vector3 center = _camera.Position + forward * forwardDist + right * (ndcX * tanH * span) + up * (ndcY * tanV * span);
        float len = 0.11f * tanV * span;

        // Same world axis directions as Unity (left-handed): +X right, +Y up, +Z forward.
        // The renderer is right-handed, so Unity's +Z corresponds to -Z in world space.
        Vector3[] axes = { Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ };
        Vector4[] colors =
        {
            new Vector4(0.96f, 0.33f, 0.38f, 1f), // X
            new Vector4(0.52f, 0.90f, 0.42f, 1f), // Y
            new Vector4(0.32f, 0.58f, 1.0f, 1f)   // Z
        };
        static Vector4 Brighten(Vector4 c)
            => new(MathF.Min(1f, c.X * 1.20f + 0.22f), MathF.Min(1f, c.Y * 1.20f + 0.22f), MathF.Min(1f, c.Z * 1.20f + 0.22f), 1f);
        bool Hovered(int axis, int sign) => _gizmoHoverAxis == axis && _gizmoHoverSign == sign;

        _overlayScratch.Clear();
        for (int i = 0; i < 3; i++)
        {
            bool hoverPos = Hovered(i, 1);
            bool hoverNeg = Hovered(i, -1);
            Vector4 posCol = hoverPos ? Brighten(colors[i]) : colors[i];
            Vector4 negCol = colors[i];
            negCol.W = hoverNeg ? 0.95f : 0.40f;
            if (hoverNeg) negCol = new Vector4(Brighten(colors[i]).X, Brighten(colors[i]).Y, Brighten(colors[i]).Z, 0.95f);
            AddOverlayLine(center, center + axes[i] * len, posCol);
            AddOverlayLine(center, center - axes[i] * (len * 0.78f), hoverNeg ? negCol : new Vector4(colors[i].X, colors[i].Y, colors[i].Z, 0.40f));
        }
        _overlayLineCount = (uint)_overlayScratch.Count;
        for (int i = 0; i < 3; i++)
        {
            // Positive axis ball (with a soft glow when hovered, like Blender).
            bool hoverPos = Hovered(i, 1);
            Vector3 posCenter = center + axes[i] * len;
            if (hoverPos)
                AddOverlaySphere(posCenter, len * 0.30f, new Vector4(colors[i].X, colors[i].Y, colors[i].Z, 0.28f));
            AddOverlaySphere(posCenter, len * (hoverPos ? 0.215f : 0.17f), hoverPos ? Brighten(colors[i]) : colors[i]);

            // Negative axis ball (dimmer, also lights up on hover).
            bool hoverNeg = Hovered(i, -1);
            Vector3 negCenter = center - axes[i] * (len * 0.78f);
            float negRadius = len * (hoverNeg ? 0.165f : 0.125f);
            if (hoverNeg)
                AddOverlaySphere(negCenter, len * 0.26f, new Vector4(colors[i].X, colors[i].Y, colors[i].Z, 0.26f));
            else
                AddOverlaySphere(negCenter, negRadius, new Vector4(colors[i].X, colors[i].Y, colors[i].Z, 0.65f));
            if (hoverNeg)
                AddOverlaySphere(negCenter, negRadius, Brighten(colors[i]));
        }
        AddOverlaySphere(center, len * 0.07f, new Vector4(0.9f, 0.92f, 1f, 0.9f));
        // Axis letters so each colour names the direction it represents.
        string[] labels = { "X", "Y", "Z" };
        for (int i = 0; i < 3; i++)
        {
            bool hoverPos = Hovered(i, 1);
            AddGizmoLetter(labels[i], center + axes[i] * (len * 1.48f), right, up,
                len * (hoverPos ? 0.1325f : 0.12f), len * 0.031f, hoverPos ? Brighten(colors[i]) : colors[i]);
        }
        _overlayTriCount = (uint)(_overlayScratch.Count - _overlayLineCount);

        int total = _overlayScratch.Count;
        if (_gizmoBuffer == null || _gizmoCapacity < total)
        {
            _gizmoBuffer?.Dispose();
            _gizmoCapacity = Math.Max(1024, total * 2);
            _gizmoBuffer = _factory.CreateBuffer(new BufferDescription((uint)(_gizmoCapacity * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer | BufferUsage.Dynamic));
        }
        var data = _overlayScratch.ToArray();
        _device.UpdateBuffer(_gizmoBuffer, 0, data);
        return total > 0;
    }

    /// <summary>Selects a mesh to highlight in the viewport (-1 clears the selection).</summary>
    public void SetSelectedMesh(int meshIndex)
    {
        if (_disposed) return;
        int next = _scene != null && meshIndex >= 0 && meshIndex < _scene.Meshes.Count ? meshIndex : -1;
        if (next == _selectedMeshIndex) return;
        _selectedMeshIndex = next;
        _dirty = true;
    }

    /// <summary>Highlights the gizmo axis ball under the mouse pointer. Marks the view dirty only when it changes.</summary>
    public void UpdateGizmoHover(float pixelX, float pixelY)
    {
        int axis = -1, sign = 0;
        if (_settings.ShowViewGizmo) TryPickGizmoAxis(pixelX, pixelY, out axis, out sign);
        if (axis == _gizmoHoverAxis && sign == _gizmoHoverSign) return;
        _gizmoHoverAxis = axis;
        _gizmoHoverSign = sign;
        _dirty = true;
    }

    public void ClearGizmoHover()
    {
        if (_gizmoHoverAxis < 0 && _gizmoHoverSign == 0) return;
        _gizmoHoverAxis = -1;
        _gizmoHoverSign = 0;
        _dirty = true;
    }

    /// <summary>Returns the gizmo axis under a viewport click (0=X, 1=Y, 2=Z) and its sign, or false when the click misses.</summary>
    public bool TryPickGizmoAxis(float pixelX, float pixelY, out int axisIndex, out int sign)
    {
        axisIndex = -1;
        sign = 0;
        if (!_settings.ShowViewGizmo || _width < 4 || _height < 4) return false;
        // The gizmo lives at NDC (-0.80, -0.80): 10% from the left edge and 10% from the bottom.
        float cx = _width * 0.10f;
        float cy = _height * 0.90f;
        float lenPx = 0.11f * _height * 0.5f;
        float hitRadius = MathF.Max(12f, lenPx * 0.62f);
        Vector3[] axes = { Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ };
        Vector3 right = _camera.Right;
        Vector3 up = _camera.Up;
        float best = hitRadius;
        for (int i = 0; i < 3; i++)
        {
            float ox = lenPx * Vector3.Dot(axes[i], right);
            float oy = -lenPx * Vector3.Dot(axes[i], up);
            float dp = MathF.Sqrt((pixelX - (cx + ox)) * (pixelX - (cx + ox)) + (pixelY - (cy + oy)) * (pixelY - (cy + oy)));
            if (dp < best) { best = dp; axisIndex = i; sign = 1; }
            float nx = cx - ox * 0.78f, ny = cy - oy * 0.78f;
            float dn = MathF.Sqrt((pixelX - nx) * (pixelX - nx) + (pixelY - ny) * (pixelY - ny));
            if (dn < best) { best = dn; axisIndex = i; sign = -1; }
        }
        return axisIndex >= 0;
    }

    /// <summary>Draws a billboarded block letter (X, Y or Z) as rounded strokes next to a gizmo axis tip.</summary>
    private void AddGizmoLetter(string letter, Vector3 anchor, Vector3 right, Vector3 up, float half, float thickness, Vector4 color)
    {
        (float X1, float Y1, float X2, float Y2)[] strokes = letter switch
        {
            "X" => new[] { (-1f, 1f, 1f, -1f), (-1f, -1f, 1f, 1f) },
            "Y" => new[] { (-1f, 1f, 0f, 0f), (1f, 1f, 0f, 0f), (0f, 0f, 0f, -1f) },
            _ => new[] { (-1f, 1f, 1f, 1f), (1f, 1f, -1f, -1f), (-1f, -1f, 1f, -1f) }
        };
        Vector3 fwd = _camera.Forward;
        foreach (var s in strokes)
        {
            Vector3 a = anchor + right * (s.X1 * half) + up * (s.Y1 * half);
            Vector3 b = anchor + right * (s.X2 * half) + up * (s.Y2 * half);
            Vector3 d = b - a;
            if (d.LengthSquared() < 1e-12f) continue;
            Vector3 side = Vector3.Cross(Vector3.Normalize(d), fwd);
            if (side.LengthSquared() < 1e-10f) side = right;
            side = Vector3.Normalize(side);
            AddOverlayRibbon(a, b, side, thickness, color);
            // Round caps hide the pointed joints that produced artifacts on letters like Z.
            AddGizmoCap(a, right, up, thickness, color);
            AddGizmoCap(b, right, up, thickness, color);
        }
    }

    private void AddGizmoCap(Vector3 center, Vector3 right, Vector3 up, float radius, Vector4 color)
    {
        const int segments = 16;
        for (int s = 0; s < segments; s++)
        {
            float a0 = MathF.PI * 2f * s / segments;
            float a1 = MathF.PI * 2f * (s + 1) / segments;
            Vector3 p0 = center + (right * MathF.Cos(a0) + up * MathF.Sin(a0)) * radius;
            Vector3 p1 = center + (right * MathF.Cos(a1) + up * MathF.Sin(a1)) * radius;
            AddTri(center, p1, p0, color);
        }
    }

    private static void BoneBasis(Vector3 dir, out Vector3 u, out Vector3 v)
    {
        u = MathF.Abs(dir.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX));
        v = Vector3.Cross(dir, u);
    }

    /// <summary>Draws the wire or outline part of one bone with the selected display style.</summary>
    private void AddPoseBoneLines(Vector3 head, Vector3 tail, Vector4 color, BoneDisplayStyle style)
    {
        Vector3 d = tail - head;
        float length = d.Length();
        if (length < 1e-6f) return;
        Vector3 dir = d / length;
        BoneBasis(dir, out var u, out var v);
        switch (style)
        {
            case BoneDisplayStyle.Stick:
                AddOverlayLine(head, tail, color);
                break;
            case BoneDisplayStyle.Octahedral:
            {
                float w = MathF.Max(length * 0.09f, OverlayPixelRadius(tail, 3f));
                Vector3 ring = head + dir * (length * 0.16f);
                Vector3[] p = { ring + u * w, ring + v * w, ring - u * w, ring - v * w };
                for (int i = 0; i < 4; i++)
                {
                    AddOverlayLine(head, p[i], color);
                    AddOverlayLine(p[i], p[(i + 1) & 3], color);
                    AddOverlayLine(p[i], tail, color);
                }
                break;
            }
            case BoneDisplayStyle.Pyramid:
            {
                float w = MathF.Max(length * 0.14f, OverlayPixelRadius(tail, 3f));
                Vector3 ring = head + dir * (length * 0.88f);
                Vector3[] p = { ring + u * w, ring + v * w, ring - u * w, ring - v * w };
                for (int i = 0; i < 4; i++)
                {
                    AddOverlayLine(head, p[i], color);
                    AddOverlayLine(p[i], p[(i + 1) & 3], color);
                }
                AddOverlayLine(ring, tail, color);
                break;
            }
            case BoneDisplayStyle.Box:
            {
                float w = MathF.Max(length * 0.055f, OverlayPixelRadius(tail, 2.5f));
                Vector3 y = tail - dir * (length * 0.08f);
                Vector3[] ph = { head + u * w + v * w, head + u * w - v * w, head - u * w - v * w, head - u * w + v * w };
                Vector3[] pt = { y + u * w + v * w, y + u * w - v * w, y - u * w - v * w, y - u * w + v * w };
                for (int i = 0; i < 4; i++)
                {
                    AddOverlayLine(ph[i], ph[(i + 1) & 3], color);
                    AddOverlayLine(pt[i], pt[(i + 1) & 3], color);
                    AddOverlayLine(ph[i], pt[i], color);
                }
                AddOverlayLine(y, tail, color);
                break;
            }
            case BoneDisplayStyle.BBone:
            {
                float w = MathF.Max(length * 0.085f, OverlayPixelRadius(tail, 5f));
                Vector3 side = Vector3.Cross(dir, _camera.Forward);
                if (side.LengthSquared() < 1e-8f) side = u;
                side = Vector3.Normalize(side);
                AddOverlayLine(head + side * w, tail + side * w, color);
                AddOverlayLine(head - side * w, tail - side * w, color);
                AddOverlayLine(head, tail, new Vector4(color.X, color.Y, color.Z, color.W * 0.5f));
                break;
            }
            case BoneDisplayStyle.Envelope:
            {
                float w = MathF.Max(length * 0.17f, OverlayPixelRadius(tail, 4f));
                for (int k = 0; k < 3; k++)
                {
                    Vector3 center = head + dir * (length * (0.2f + k * 0.3f));
                    const int seg = 12;
                    Vector3 prev = center + u * w;
                    for (int s = 1; s <= seg; s++)
                    {
                        float ang = MathF.PI * 2f * s / seg;
                        Vector3 p = center + (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * w;
                        AddOverlayLine(prev, p, color);
                        prev = p;
                    }
                }
                AddOverlayLine(head, tail, new Vector4(color.X, color.Y, color.Z, color.W * 0.35f));
                break;
            }
        }
    }

    /// <summary>Draws the filled part of one bone with the selected display style.</summary>
    private void AddPoseBoneSolids(Vector3 head, Vector3 tail, Vector4 color, BoneDisplayStyle style)
    {
        Vector3 d = tail - head;
        float length = d.Length();
        if (length < 1e-6f) return;
        Vector3 dir = d / length;
        BoneBasis(dir, out var u, out var v);
        var fill = new Vector4(color.X, color.Y, color.Z, 0.30f);
        switch (style)
        {
            case BoneDisplayStyle.Octahedral:
            {
                float w = MathF.Max(length * 0.075f, OverlayPixelRadius(tail, 2.5f));
                Vector3 ring = head + dir * (length * 0.16f);
                Vector3[] p = { ring + u * w, ring + v * w, ring - u * w, ring - v * w };
                for (int i = 0; i < 4; i++)
                {
                    AddTri(head, p[i], p[(i + 1) & 3], fill);
                    AddTri(tail, p[(i + 1) & 3], p[i], fill);
                }
                break;
            }
            case BoneDisplayStyle.Pyramid:
            {
                float w = MathF.Max(length * 0.12f, OverlayPixelRadius(tail, 2.5f));
                Vector3 ring = head + dir * (length * 0.88f);
                Vector3[] p = { ring + u * w, ring + v * w, ring - u * w, ring - v * w };
                for (int i = 0; i < 4; i++) AddTri(head, p[i], p[(i + 1) & 3], fill);
                AddTri(p[0], p[1], p[2], fill);
                AddTri(p[0], p[2], p[3], fill);
                break;
            }
            case BoneDisplayStyle.Box:
            {
                float w = MathF.Max(length * 0.045f, OverlayPixelRadius(tail, 2.2f));
                Vector3 y = tail - dir * (length * 0.08f);
                Vector3[] ph = { head + u * w + v * w, head + u * w - v * w, head - u * w - v * w, head - u * w + v * w };
                Vector3[] pt = { y + u * w + v * w, y + u * w - v * w, y - u * w - v * w, y - u * w + v * w };
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    AddTri(ph[i], ph[j], pt[j], fill);
                    AddTri(ph[i], pt[j], pt[i], fill);
                }
                AddTri(ph[0], ph[1], ph[2], fill);
                AddTri(ph[0], ph[2], ph[3], fill);
                AddTri(pt[0], pt[1], pt[2], fill);
                AddTri(pt[0], pt[2], pt[3], fill);
                break;
            }
            case BoneDisplayStyle.BBone:
            {
                float w = MathF.Max(length * 0.075f, OverlayPixelRadius(tail, 4.5f));
                Vector3 side = Vector3.Cross(dir, _camera.Forward);
                if (side.LengthSquared() < 1e-8f) side = u;
                side = Vector3.Normalize(side);
                var ribbon = new Vector4(color.X, color.Y, color.Z, 0.55f);
                AddOverlayRibbon(head, tail, side, w, ribbon);
                break;
            }
            case BoneDisplayStyle.Envelope:
            {
                float radius = MathF.Max(length * 0.13f, OverlayPixelRadius(tail, 3.5f));
                AddOverlaySphere((head + tail) * 0.5f, radius, new Vector4(color.X, color.Y, color.Z, 0.10f));
                break;
            }
        }
    }

    private void AddOverlaySphere(Vector3 center, float radius, Vector4 color)
    {
        const int seg = 8, rings = 6;
        for (int r = 0; r < rings; r++)
        {
            float phi0 = MathF.PI * r / rings;
            float phi1 = MathF.PI * (r + 1) / rings;
            for (int s = 0; s < seg; s++)
            {
                float th0 = MathF.PI * 2f * s / seg;
                float th1 = MathF.PI * 2f * (s + 1) / seg;
                Vector3 P(float phi, float th) => center + new Vector3(MathF.Sin(phi) * MathF.Cos(th), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(th)) * radius;
                var a = P(phi0, th0); var b = P(phi0, th1); var c = P(phi1, th0); var d = P(phi1, th1);
                AddTri(a, b, c, color);
                AddTri(b, d, c, color);
            }
        }
    }

    private void AddTri(Vector3 a, Vector3 b, Vector3 c, Vector4 color)
    {
        _overlayScratch.Add(new OverlayVertex { Position = a, Color = color });
        _overlayScratch.Add(new OverlayVertex { Position = b, Color = color });
        _overlayScratch.Add(new OverlayVertex { Position = c, Color = color });
    }

    // ------------------------------------------------------------------ Light gizmos

    private bool BuildLightsOverlay()
    {
        _overlayLineCount = 0;
        _overlayTriCount = 0;
        if (!_settings.ShowLights || _scene == null || _scene.Bounds.IsEmpty) return false;
        var bounds = _scene.Bounds;
        float radius = MathF.Max(bounds.Radius, 1e-4f);
        Vector3 center = bounds.Center;
        var keyDir = KeyLightDirection();
        _overlayScratch.Clear();
        // Lines first: sun rays, ring and direction arrow for the three lights.
        AddLightGizmoLines(center, keyDir, _settings.KeyColor, _settings.KeyIntensity, radius * 0.085f, radius);
        AddLightGizmoLines(center, FillLightDir, _settings.FillColor, _settings.FillIntensity, radius * 0.062f, radius);
        AddLightGizmoLines(center, RimLightDir, _settings.RimColor, _settings.RimIntensity, radius * 0.072f, radius);
        _overlayLineCount = (uint)_overlayScratch.Count;
        // Camera-facing disc marks each light position.
        AddLightGizmoDisc(center, keyDir, _settings.KeyColor, _settings.KeyIntensity, radius * 0.085f, radius);
        AddLightGizmoDisc(center, FillLightDir, _settings.FillColor, _settings.FillIntensity, radius * 0.062f, radius);
        AddLightGizmoDisc(center, RimLightDir, _settings.RimColor, _settings.RimIntensity, radius * 0.072f, radius);
        _overlayTriCount = (uint)(_overlayScratch.Count - _overlayLineCount);
        int total = _overlayScratch.Count;
        if (total == 0) return false;
        if (_overlayBuffer == null || _overlayCapacity < total)
        {
            _overlayBuffer?.Dispose();
            _overlayCapacity = Math.Max(1024, total * 2);
            _overlayBuffer = _factory.CreateBuffer(new BufferDescription((uint)(_overlayCapacity * Marshal.SizeOf<OverlayVertex>()), BufferUsage.VertexBuffer | BufferUsage.Dynamic));
        }
        var data = _overlayScratch.ToArray();
        _device.UpdateBuffer(_overlayBuffer, 0, data);
        return true;
    }

    private static Vector3 LightGizmoPosition(Vector3 center, Vector3 dir, float radius)
        => center + dir * (radius * 1.65f);

    private static Vector4 LightGizmoColor(Vector3 color, float intensity, float alpha)
    {
        var c = Vector3.Lerp(color, Vector3.One, 0.28f);
        c = new Vector3(MathF.Max(c.X, 0.5f), MathF.Max(c.Y, 0.5f), MathF.Max(c.Z, 0.5f));
        float strength = Math.Clamp(MathF.Max(intensity, 0f) / 2.5f, 0f, 1f);
        return new Vector4(c, alpha + (1f - alpha) * strength);
    }

    private void AddLightGizmoLines(Vector3 center, Vector3 dir, Vector3 color, float intensity, float iconRadius, float radius)
    {
        var pos = LightGizmoPosition(center, dir, radius);
        var right = Vector3.Normalize(_camera.Right);
        var up = Vector3.Normalize(_camera.Up);
        var lineColor = LightGizmoColor(color, intensity, 0.55f);
        const int ringSegments = 20;
        for (int i = 0; i < ringSegments; i++)
        {
            float a0 = MathF.PI * 2f * i / ringSegments;
            float a1 = MathF.PI * 2f * (i + 1) / ringSegments;
            Vector3 P(float a) => pos + (right * MathF.Cos(a) + up * MathF.Sin(a)) * iconRadius;
            AddOverlayLine(P(a0), P(a1), lineColor);
        }
        // Sun rays around the disc.
        for (int i = 0; i < 8; i++)
        {
            float a = MathF.PI * 2f * (i + 0.5f) / 8f;
            var o = right * MathF.Cos(a) + up * MathF.Sin(a);
            AddOverlayLine(pos + o * (iconRadius * 1.35f), pos + o * (iconRadius * 1.85f), lineColor);
        }
        // Arrow from the light towards the model: shows the direction the light travels.
        Vector3 shaftStart = pos - dir * (iconRadius * 1.9f);
        Vector3 shaftEnd = shaftStart - dir * (radius * 0.55f);
        AddOverlayLine(shaftStart, shaftEnd, lineColor);
        Vector3 side = Vector3.Cross(dir, _camera.Forward);
        if (side.LengthSquared() < 1e-6f) side = right;
        side = Vector3.Normalize(side);
        float head = iconRadius * 1.5f;
        AddOverlayLine(shaftEnd, shaftEnd + dir * head + side * (head * 0.55f), lineColor);
        AddOverlayLine(shaftEnd, shaftEnd + dir * head - side * (head * 0.55f), lineColor);
    }

    private void AddLightGizmoDisc(Vector3 center, Vector3 dir, Vector3 color, float intensity, float iconRadius, float radius)
    {
        var pos = LightGizmoPosition(center, dir, radius);
        var right = Vector3.Normalize(_camera.Right);
        var up = Vector3.Normalize(_camera.Up);
        var fill = LightGizmoColor(color, intensity, 0.25f);
        fill.W = 0.30f + 0.25f * Math.Clamp(MathF.Max(intensity, 0f) / 2.5f, 0f, 1f);
        const int segments = 20;
        for (int i = 0; i < segments; i++)
        {
            float a0 = MathF.PI * 2f * i / segments;
            float a1 = MathF.PI * 2f * (i + 1) / segments;
            Vector3 p0 = pos + (right * MathF.Cos(a0) + up * MathF.Sin(a0)) * iconRadius;
            Vector3 p1 = pos + (right * MathF.Cos(a1) + up * MathF.Sin(a1)) * iconRadius;
            AddTri(pos, p0, p1, fill);
        }
    }

    // ------------------------------------------------------------------ Picking

    public bool Pick(float pixelX, float pixelY, out Vector3 worldPoint)
        => PickMesh(pixelX, pixelY, out _, out worldPoint);

    /// <summary>Bone with the largest skin weight on the mesh vertex nearest to a viewport click, or -1 when
    /// the click does not hit a skinned mesh. Used to pick bones by clicking the model in the editor.</summary>
    public int PickMeshBone(float pixelX, float pixelY, float radiusPx = 14f)
    {
        if (!PickMesh(pixelX, pixelY, out int meshIndex, out var hit)) return -1;
        if (meshIndex < 0 || meshIndex >= _meshes.Count || _scene == null) return -1;
        var mesh = _meshes[meshIndex].Mesh;
        var skin = mesh.Skin;
        if (skin == null || skin.BoneNodes.Length == 0) return -1;
        var verts = mesh.WorldVertices;
        if (verts.Length == 0) return -1;
        float maxDist = OverlayPixelRadius(hit, MathF.Max(4f, radiusPx));
        float bestDist = float.MaxValue;
        int bestVert = -1;
        for (int i = 0; i < verts.Length; i++)
        {
            float d = Vector3.DistanceSquared(verts[i].Position, hit);
            if (d < bestDist) { bestDist = d; bestVert = i; }
        }
        if (bestVert < 0 || bestDist > maxDist * maxDist) return -1;
        float bestWeight = -1f;
        int bestNode = -1;
        int slotsBase = bestVert * 4;
        for (int k = 0; k < 4; k++)
        {
            int s = slotsBase + k;
            if (s >= skin.VertexBoneSlots.Length || s >= skin.VertexBoneWeights.Length) break;
            int slot = skin.VertexBoneSlots[s];
            if (slot < 0 || slot >= skin.BoneNodes.Length) continue;
            float w = skin.VertexBoneWeights[s];
            if (!float.IsFinite(w) || w <= bestWeight) continue;
            int node = skin.BoneNodes[slot];
            if (node < 0 || node >= _scene.Nodes.Count) continue;
            bestWeight = w;
            bestNode = node;
        }
        return bestNode;
    }

    /// <summary>Finds the visible mesh under a viewport pixel, newest world-space geometry included.</summary>
    public bool PickMesh(float pixelX, float pixelY, out int meshIndex, out Vector3 worldPoint)
    {
        meshIndex = -1;
        worldPoint = default;
        if (_scene == null) return false;
        if (_visibilityDirty) UpdateVisibility();
        if (!_camera.GetRay(pixelX, pixelY, _width, _height, out var origin, out var dir)) return false;

        float bestT = float.PositiveInfinity;
        for (int mi = 0; mi < _meshes.Count; mi++)
        {
            var item = _meshes[mi];
            if (!item.Visible) continue;
            var verts = item.Mesh.WorldVertices;
            var idx = item.Mesh.Indices;
            if (verts.Length == 0 || idx.Length < 3) continue;

            var aabb = ComputeBounds(verts);
            if (!RayIntersectsBox(origin, dir, aabb, out float tBox) || tBox > bestT) continue;

            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                int ia = (int)idx[i], ib = (int)idx[i + 1], ic = (int)idx[i + 2];
                if ((uint)ia >= (uint)verts.Length || (uint)ib >= (uint)verts.Length || (uint)ic >= (uint)verts.Length) continue;
                if (RayTriangle(origin, dir, verts[ia].Position, verts[ib].Position, verts[ic].Position, out float t) && t > 1e-6f && t < bestT)
                {
                    bestT = t;
                    meshIndex = mi;
                }
            }
        }

        if (float.IsPositiveInfinity(bestT)) return false;
        worldPoint = origin + dir * bestT;
        return true;
    }

    private static Bounds3 ComputeBounds(VertexData[] verts)
    {
        var b = Bounds3.Empty;
        foreach (var v in verts) b.Expand(v.Position);
        return b;
    }

    private static bool RayIntersectsBox(Vector3 origin, Vector3 dir, Bounds3 b, out float tMin)
    {
        tMin = 0f;
        if (b.IsEmpty) return false;
        float tmin = 0f, tmax = float.PositiveInfinity;
        var min = b.Min;
        var max = b.Max;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            float d = axis == 0 ? dir.X : axis == 1 ? dir.Y : dir.Z;
            float lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
            float hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
            if (MathF.Abs(d) < 1e-12f)
            {
                if (o < lo || o > hi) return false;
            }
            else
            {
                float inv = 1f / d;
                float t1 = (lo - o) * inv;
                float t2 = (hi - o) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tmin = MathF.Max(tmin, t1);
                tmax = MathF.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
        }
        tMin = tmin;
        return true;
    }

    private static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0f;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(dir, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-10f) return false;
        float invDet = 1f / det;
        var tv = origin - a;
        float u = Vector3.Dot(tv, p) * invDet;
        if (u < -1e-6f || u > 1f + 1e-6f) return false;
        var q = Vector3.Cross(tv, e1);
        float v = Vector3.Dot(dir, q) * invDet;
        if (v < -1e-6f || u + v > 1f + 1e-6f) return false;
        t = Vector3.Dot(e2, q) * invDet;
        return t > 0f;
    }

    // ------------------------------------------------------------------ Screenshot

    /// <summary>Renders the current view off-screen and saves it as a PNG file. With transparent, the background and overlays are skipped.</summary>
    public void SaveScreenshot(string filePath, bool transparent = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        uint w = Math.Max(1, _width), h = Math.Max(1, _height);
        var color = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _colorFormat, TextureUsage.RenderTarget));
        var depth = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _depthFormat, TextureUsage.DepthStencil));
        var fb = _factory.CreateFramebuffer(new FramebufferDescription(depth, color));
        var staging = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _colorFormat, TextureUsage.Staging));
        _alphaCapture = transparent;
        try
        {
            _camera.Update(w / (float)h);
            RenderScene(fb, w, h);

            _cl.Begin();
            _cl.CopyTexture(color, staging);
            _cl.End();
            _device.SubmitCommands(_cl);
            _device.WaitForIdle();

            var mapped = _device.Map(staging, MapMode.Read);
            var pixels = new byte[w * h * 4];
            bool bgra = _colorFormat == PixelFormat.B8_G8_R8_A8_UNorm;
            // Transparent captures skip the post pass, and on Vulkan that pass is what normalizes Y.
            bool flipY = _alphaCapture && _backend == RenderBackend.Vulkan;
            unsafe
            {
                byte* srcBase = (byte*)mapped.Data;
                for (uint y = 0; y < h; y++)
                {
                    uint srcRow = flipY ? h - 1 - y : y;
                    byte* row = srcBase + srcRow * mapped.RowPitch;
                    int dst = (int)(y * w * 4);
                    if (bgra)
                    {
                        for (uint x = 0; x < w; x++)
                        {
                            pixels[dst + x * 4 + 0] = row[x * 4 + 2];
                            pixels[dst + x * 4 + 1] = row[x * 4 + 1];
                            pixels[dst + x * 4 + 2] = row[x * 4 + 0];
                            pixels[dst + x * 4 + 3] = row[x * 4 + 3];
                        }
                    }
                    else
                    {
                        Marshal.Copy((IntPtr)row, pixels, dst, (int)(w * 4));
                    }
                }
            }
            _device.Unmap(staging);

            using var image = Image.LoadPixelData<Rgba32>(pixels, (int)w, (int)h);
            image.SaveAsPng(filePath);
            _dirty = true;
        }
        finally
        {
            _alphaCapture = false;
            staging.Dispose();
            fb.Dispose();
            depth.Dispose();
            color.Dispose();
        }
    }

    /// <summary>
    /// Renders a full 360° turn of the current view as an animated GIF. The camera yaw is restored afterwards.
    /// </summary>
    public void SaveTurntableGif(string filePath, int frames = 36, int fps = 12, int width = 640, int height = 640, bool transparent = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        frames = Math.Clamp(frames, 4, 180);
        fps = Math.Clamp(fps, 1, 60);
        width = Math.Clamp(width, 64, 2048);
        height = Math.Clamp(height, 64, 2048);
        float yaw = _camera.Yaw;
        var pixels = new byte[width * height * 4];
        _alphaCapture = transparent;
        try
        {
            using var gif = new Image<Rgba32>(width, height);
            gif.Metadata.GetGifMetadata().RepeatCount = 0;
            int delay = Math.Max(2, (int)MathF.Round(100f / fps));
            bool first = true;
            for (int i = 0; i < frames; i++)
            {
                _camera.Yaw = yaw + i * MathF.PI * 2f / frames;
                Array.Clear(pixels);
                if (!RenderToMemory(width, height, pixels, width * 4))
                    throw new InvalidOperationException("Could not render the turntable frame.");
                using var frameImage = Image.LoadPixelData<Rgba32>(pixels, width, height);
                // GIF has 1-bit transparency: flatten semi-transparent edges to avoid dark halos.
                if (transparent) CleanTransparentFrame(frameImage);
                if (first)
                {
                    var root = gif.Frames.RootFrame;
                    for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                            root[x, y] = frameImage[x, y];
                    var meta = root.Metadata.GetGifMetadata();
                    meta.FrameDelay = delay;
                    // Clear every frame first so old pixels do not show through transparent areas.
                    if (transparent) meta.DisposalMethod = GifDisposalMethod.RestoreToBackground;
                    first = false;
                }
                else
                {
                    var added = gif.Frames.AddFrame(frameImage.Frames.RootFrame);
                    var meta = added.Metadata.GetGifMetadata();
                    meta.FrameDelay = delay;
                    if (transparent) meta.DisposalMethod = GifDisposalMethod.RestoreToBackground;
                }
            }
            gif.SaveAsGif(filePath);
        }
        finally
        {
            _camera.Yaw = yaw;
            _alphaCapture = false;
            _camera.Update(_width / (float)Math.Max(1u, _height));
            _dirty = true;
        }
    }

    /// <summary>Snaps a rendered frame to hard 1-bit alpha for GIF output: opaque pixels keep their color, the rest become transparent.</summary>
    private static void CleanTransparentFrame(Image<Rgba32> frame)
    {
        frame.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 p = row[x];
                    if (p.A >= 128)
                    {
                        // Edge pixels were blended over transparent black, so undo the premultiplication.
                        float inv = 255f / p.A;
                        row[x] = new Rgba32(
                            (byte)MathF.Min(255f, p.R * inv),
                            (byte)MathF.Min(255f, p.G * inv),
                            (byte)MathF.Min(255f, p.B * inv),
                            255);
                    }
                    else
                    {
                        row[x] = new Rgba32(0, 0, 0, 0);
                    }
                }
            }
        });
    }

    /// <summary>
    /// Renders a full 360° turn as a single PNG sprite sheet: frames laid out in a grid, transparent background.
    /// The camera yaw is restored afterwards.
    /// </summary>
    public void SaveTurntableSheet(string filePath, int frames = 36, int columns = 6, int frameSize = 256, bool transparent = true)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        frames = Math.Clamp(frames, 4, 180);
        columns = Math.Clamp(columns, 1, frames);
        frameSize = Math.Clamp(frameSize, 32, 1024);
        int rows = (frames + columns - 1) / columns;
        float yaw = _camera.Yaw;
        var pixels = new byte[frameSize * frameSize * 4];
        _alphaCapture = transparent;
        try
        {
            using var sheet = new Image<Rgba32>(columns * frameSize, rows * frameSize);
            for (int i = 0; i < frames; i++)
            {
                _camera.Yaw = yaw + i * MathF.PI * 2f / frames;
                Array.Clear(pixels);
                if (!RenderToMemory(frameSize, frameSize, pixels, frameSize * 4))
                    throw new InvalidOperationException("Could not render the sprite sheet frame.");
                int ox = (i % columns) * frameSize, oy = (i / columns) * frameSize;
                for (int y = 0; y < frameSize; y++)
                {
                    int src = y * frameSize * 4;
                    for (int x = 0; x < frameSize; x++)
                    {
                        byte r = pixels[src + x * 4], g = pixels[src + x * 4 + 1], b = pixels[src + x * 4 + 2], a = pixels[src + x * 4 + 3];
                        if (transparent && a > 0 && a < 255)
                        {
                            // Transparent captures are blended over transparent black; PNG expects straight alpha.
                            float inv = 255f / a;
                            r = (byte)MathF.Min(255f, r * inv);
                            g = (byte)MathF.Min(255f, g * inv);
                            b = (byte)MathF.Min(255f, b * inv);
                        }
                        sheet[ox + x, oy + y] = new Rgba32(r, g, b, a);
                    }
                }
            }
            sheet.SaveAsPng(filePath);
        }
        finally
        {
            _camera.Yaw = yaw;
            _alphaCapture = false;
            _camera.Update(_width / (float)Math.Max(1u, _height));
            _dirty = true;
        }
    }

    /// <summary>Renders a full 360° turn as an MP4 video (H.264). The camera yaw is restored afterwards.</summary>
    public void SaveTurntableVideo(string filePath, int frames = 72, int fps = 24, int width = 640, int height = 640)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        frames = Math.Clamp(frames, 4, 600);
        fps = Math.Clamp(fps, 1, 60);
        width = Math.Clamp(width - width % 2, 64, 1920);
        height = Math.Clamp(height - height % 2, 64, 1920);
        float yaw = _camera.Yaw;
        var pixels = new byte[width * height * 4];
        _alphaCapture = false;
        try
        {
            using var writer = Mp4Writer.Create(filePath, width, height, fps);
            for (int i = 0; i < frames; i++)
            {
                _camera.Yaw = yaw + i * MathF.PI * 2f / frames;
                Array.Clear(pixels);
                if (!RenderToMemory(width, height, pixels, width * 4))
                    throw new InvalidOperationException("Could not render the video frame.");
                writer.WriteFrame(pixels, width * 4);
            }
            writer.Finish();
        }
        finally
        {
            _camera.Yaw = yaw;
            _camera.Update(_width / (float)Math.Max(1u, _height));
            _dirty = true;
        }
    }

    /// <summary>Renders the selected animation as an MP4 video (H.264) and restores the playback state afterwards.</summary>
    public void SaveAnimationVideo(string filePath, int width = 640, int height = 640, int fps = 30)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_scene == null || _animator == null || _animationIndex < 0 || _animationIndex >= _scene.Animations.Count)
            throw new InvalidOperationException("No animation is selected.");
        var anim = _scene.Animations[_animationIndex];
        if (!anim.Playable || anim.Duration <= 1e-5) throw new InvalidOperationException("The selected animation is empty.");
        fps = Math.Clamp(fps, 1, 60);
        width = Math.Clamp(width - width % 2, 64, 1920);
        height = Math.Clamp(height - height % 2, 64, 1920);
        int frames = Math.Clamp((int)Math.Ceiling(anim.Duration * fps), 1, 3600);
        int savedIndex = _animationIndex;
        double savedTime = _animationTime;
        bool savedPlaying = _animationPlaying;
        _animationPlaying = false;
        var pixels = new byte[width * height * 4];
        _alphaCapture = false;
        try
        {
            using var writer = Mp4Writer.Create(filePath, width, height, fps);
            for (int i = 0; i < frames; i++)
            {
                double t = Math.Min((double)i / fps, anim.Duration);
                _animFrameAccumulator = 0;
                _animationTime = t;
                _animator.Apply(savedIndex, t);
                Array.Clear(pixels);
                if (!RenderToMemory(width, height, pixels, width * 4))
                    throw new InvalidOperationException("Could not render the video frame.");
                writer.WriteFrame(pixels, width * 4);
            }
            writer.Finish();
        }
        finally
        {
            _animationIndex = savedIndex;
            _animationTime = savedTime;
            _animationPlaying = savedPlaying;
            _animator.Apply(savedIndex, savedTime);
            _camera.Update(_width / (float)Math.Max(1u, _height));
            _dirty = true;
        }
    }

    /// <summary>Renders the current view into an RGBA byte buffer at the requested size. Works on windowed renderers.</summary>
    public bool RenderToMemory(int width, int height, byte[] destination, int destinationStride)
    {
        if (_disposed || _scene == null || width < 1 || height < 1) return false;
        if (!ReferenceEquals(_loadedEnvironment, _settings.Environment)) UpdateEnvironmentResources();
        int rowBytes = width * 4;
        if (destination.Length < destinationStride * height || destinationStride < rowBytes)
            throw new ArgumentException("Destination buffer is too small.", nameof(destination));
        uint w = (uint)width, h = (uint)height;
        var color = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _colorFormat, TextureUsage.RenderTarget | TextureUsage.Sampled));
        var depth = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _depthFormat, TextureUsage.DepthStencil));
        var fb = _factory.CreateFramebuffer(new FramebufferDescription(depth, color));
        var staging = _factory.CreateTexture(TextureDescription.Texture2D(w, h, 1, 1, _colorFormat, TextureUsage.Staging));
        try
        {
            uint prevW = _width, prevH = _height;
            try
            {
                _width = w; _height = h;
                _camera.Update(w / (float)h);
                RenderScene(fb, w, h);
            }
            finally
            {
                _width = prevW; _height = prevH;
                _camera.Update(_width / (float)Math.Max(1u, _height));
            }

            _cl.Begin();
            _cl.CopyTexture(color, staging);
            _cl.End();
            _device.SubmitCommands(_cl);
            _device.WaitForIdle();

            var mapped = _device.Map(staging, MapMode.Read);
            try
            {
                bool bgra = _colorFormat == PixelFormat.B8_G8_R8_A8_UNorm;
                // Transparent captures skip the post pass, and on Vulkan that pass is what normalizes Y.
                bool flipY = _alphaCapture && _backend == RenderBackend.Vulkan;
                unsafe
                {
                    byte* srcBase = (byte*)mapped.Data;
                    for (int y = 0; y < height; y++)
                    {
                        uint srcRow = flipY ? (uint)(height - 1 - y) : (uint)y;
                        byte* row = srcBase + srcRow * mapped.RowPitch;
                        int dst = y * destinationStride;
                        if (bgra)
                        {
                            for (int x = 0; x < width; x++)
                            {
                                destination[dst + x * 4 + 0] = row[x * 4 + 2];
                                destination[dst + x * 4 + 1] = row[x * 4 + 1];
                                destination[dst + x * 4 + 2] = row[x * 4 + 0];
                                destination[dst + x * 4 + 3] = row[x * 4 + 3];
                            }
                        }
                        else
                        {
                            Marshal.Copy((IntPtr)row, destination, dst, rowBytes);
                        }
                    }
                }
            }
            finally { _device.Unmap(staging); }
            return true;
        }
        finally
        {
            staging.Dispose();
            fb.Dispose();
            depth.Dispose();
            color.Dispose();
        }
    }

    // ------------------------------------------------------------------ Disposal

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _device.WaitForIdle();
            DisposeSceneResources();
            _overlayBuffer?.Dispose();
            _measureBuffer?.Dispose();
            _highlightBuffer?.Dispose();
            _poseBuffer?.Dispose();
            _gizmoBuffer?.Dispose();
            _cl.Dispose();
            _sceneSet.Dispose();
            _sceneBuffer.Dispose();
            _envSet.Dispose();
            _envPbrSet.Dispose();
            _envTexture?.Dispose();
            _envView?.Dispose();
            _bgImageSet?.Dispose();
            _bgImageView?.Dispose();
            _bgImageTexture?.Dispose();
            _bgImageSampler.Dispose();
            _bgImageLayout.Dispose();
            _envDummyView.Dispose();
            _envDummyTexture.Dispose();
            _envSampler.Dispose();
            _envMipSampler.Dispose();
            _envLayout.Dispose();
            _materialSampler.Dispose();
            _shadowSampler.Dispose();
            _whiteView.Dispose();
            _flatNormalView.Dispose();
            _whiteTexture.Dispose();
            _flatNormalTexture.Dispose();
            _shadowView.Dispose();
            _defaultMatCapView.Dispose();
            _defaultMatCapTexture.Dispose();
            _shadowFramebuffer.Dispose();
            _shadowDepthTexture.Dispose();
            _shadowTexture.Dispose();
            foreach (var pipeline in _opaqueSingle) pipeline?.Dispose();
            foreach (var pipeline in _opaqueDouble) pipeline?.Dispose();
            foreach (var pipeline in _blendSingle) pipeline?.Dispose();
            foreach (var pipeline in _blendDouble) pipeline?.Dispose();
            _wirePipeline.Dispose();
            _wireLinePipeline.Dispose();
            _emissivePipeline.Dispose();
            _faceOrientationPipeline.Dispose();
            _outlinePipeline.Dispose();
            _onionPipeline.Dispose();
            _onionXrayPipeline.Dispose();
            _shadowPipeline.Dispose();
            _backgroundPipeline.Dispose();
            _gridPipeline.Dispose();
            _overlayLinePipeline.Dispose();
            _overlayTriPipeline.Dispose();
            _gizmoLinePipeline.Dispose();
            _gizmoTriPipeline.Dispose();
            _postPipeline.Dispose();
            _postSet?.Dispose();
            _postLayout.Dispose();
            _postSampler.Dispose();
            _offscreenFb?.Dispose();
            _offscreenColor?.Dispose();
            _offscreenDepth?.Dispose();
            _offscreenStaging?.Dispose();
            _sceneTargetColorView?.Dispose();
            _sceneTargetColor?.Dispose();
            _sceneTargetDepth?.Dispose();
            _sceneTargetFb?.Dispose();
            _flareTargetView?.Dispose();
            _flareTarget?.Dispose();
            _flareTargetDepth?.Dispose();
            _flareTargetFb?.Dispose();
            DisposeMapOverrides();
            _sceneLayout.Dispose();
            _materialLayout.Dispose();
        }
        catch { /* shutdown best effort */ }
        _device.Dispose();
    }
}
