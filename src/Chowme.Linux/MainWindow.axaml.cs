using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Chowme.Core;
using Chowme.Rendering;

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

    private readonly string? _initialFile;
    private readonly SceneSettings _sceneSettings = new();
    private readonly Stopwatch _clock = new();
    private readonly List<RecentEntry> _recent = new();

    private Renderer? _renderer;
    private ModelScene? _scene;
    private string? _currentPath;
    private DispatcherTimer? _timer;
    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private int _bmpW, _bmpH;
    private double _lastTime;
    private bool _suppressUi;
    private readonly HashSet<SceneTreeNode> _expandedNodes = new();
    private readonly HashSet<Key> _flyKeys = new();
    private SceneTreeNode? _selectedTreeNode;

    private Point _lastPoint, _pressPoint;
    private bool _orbiting, _panning, _dragMoved;

    public MainWindow() : this(null) { }

    public MainWindow(string? initialFile)
    {
        _initialFile = initialFile;
        InitializeComponent();

        ViewportSurface.PointerPressed += OnViewportPointerPressed;
        ViewportSurface.PointerMoved += OnViewportPointerMoved;
        ViewportSurface.PointerReleased += OnViewportPointerReleased;
        ViewportSurface.PointerWheelChanged += OnViewportPointerWheel;
        ViewportSurface.PointerCaptureLost += (_, _) => { _orbiting = false; _panning = false; };
        ViewportSurface.DoubleTapped += (_, _) => FrameModel(resetAngles: false);
        AddHandler(DragDrop.DropEvent, OnFileDrop);
        KeyDown += OnWindowKeyDown;
        KeyUp += OnWindowKeyUp;
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;

        LoadRecent();
        SyncUiFromSettings();
        _clock.Start();
    }

    private static string RecentPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme", "linux-recent.txt");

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

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        CreateRenderer();
        if (!string.IsNullOrWhiteSpace(_initialFile)) _ = LoadModelAsync(_initialFile);
    }

    private void CreateRenderer()
    {
        try
        {
            double w = ViewportSurface.Bounds.Width > 8 ? ViewportSurface.Bounds.Width : 900;
            double h = ViewportSurface.Bounds.Height > 8 ? ViewportSurface.Bounds.Height : 600;
            _renderer = new Renderer((uint)Math.Max(1, (int)w), (uint)Math.Max(1, (int)h), _sceneSettings);
            _renderer.MarkDirty();
            _lastTime = _clock.Elapsed.TotalSeconds;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnRenderTick;
            _timer.Start();
            Title = "Chowme 3D · Vulkan";
            StatusText.Text = "Vulkan viewport ready. Open a 3D model or drop a file here.";
        }
        catch (Exception ex)
        {
            _renderer = null;
            Console.Error.WriteLine("Could not start the Vulkan viewport: " + ex);
            StatusText.Text = "Could not start the Vulkan viewport: " + ex.Message;
            Title = "Chowme 3D — Vulkan unavailable";
        }
    }

    private void EnsureBitmap(int w, int h)
    {
        if (_bitmap != null && _bmpW == w && _bmpH == h) return;
        _bmpW = w;
        _bmpH = h;
        _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        _pixels = new byte[w * h * 4];
        ViewportImage.Source = _bitmap;
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        if (_renderer == null) return;
        int w = (int)Math.Round(ViewportSurface.Bounds.Width);
        int h = (int)Math.Round(ViewportSurface.Bounds.Height);
        if (w < 2 || h < 2) return;
        if (w != _bmpW || h != _bmpH || _bitmap == null)
        {
            EnsureBitmap(w, h);
            _renderer.Resize((uint)w, (uint)h);
            _renderer.MarkDirty();
        }
        if (_pixels == null || _bitmap == null) return;

        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTime, 0, 0.1);
        _lastTime = now;
        UpdateFlyCamera(dt);

        bool changed;
        try
        {
            changed = _renderer.RenderOffscreenFrame(dt, _pixels, w * 4);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Vulkan render error: " + ex.Message;
            return;
        }
        if (!changed) return;

        using (var fb = _bitmap.Lock())
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(_pixels, y * w * 4, IntPtr.Add(fb.Address, y * fb.RowBytes), w * 4);
        }
        ViewportImage.InvalidateVisual();
        UpdateAnimationUi();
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
        PlayButton.Content = _renderer.IsAnimationPlaying ? "Pause" : "Play";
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
                Title = "Open 3D model",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("3D models")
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
            StatusText.Text = "Could not open the file picker: " + ex.Message;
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
        if (_renderer == null)
        {
            StatusText.Text = "Vulkan viewport is not available.";
            return;
        }
        try
        {
            Title = $"Loading {System.IO.Path.GetFileName(path)} — Chowme 3D";
            StatusText.Text = $"Loading {System.IO.Path.GetFileName(path)}…";
            var scene = await Task.Run(() => ModelLoader.Load(path));
            _scene = scene;
            _currentPath = path;
            _renderer.SetScene(scene);
            _renderer.MarkDirty();
            ResetHierarchy(scene);
            AddRecent(path);
            ShowModelInfo(scene);
            PopulateAnimations(scene);
            Title = $"{scene.FileName} — Chowme 3D · Vulkan";
            StatusText.Text = BuildSummary(scene);
            SyncUiFromSettings();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not open {path}: {ex}");
            StatusText.Text = $"Could not open {System.IO.Path.GetFileName(path)}: {ex.Message}";
            Title = "Chowme 3D · Vulkan";
        }
    }

    private static string BuildSummary(ModelScene scene)
    {
        long triangles = scene.Meshes.Sum(m => (long)(m.Indices.Length / 3));
        return $"{scene.FileName} · {scene.FormatName} · {triangles:N0} triangles · {scene.Materials.Count} materials · {scene.Textures.Count} textures";
    }

    private void ShowModelInfo(ModelScene scene)
    {
        long triangles = scene.Meshes.Sum(m => (long)(m.Indices.Length / 3));
        ModelInfoText.Text = $"{scene.FileName}\n{scene.FormatName} · {triangles:N0} triangles · {scene.Materials.Count} materials · {scene.Textures.Count} textures";
    }

    private void PopulateAnimations(ModelScene scene)
    {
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
            AnimationTimeText.Text = "No animation";
            PlayButton.Content = "Play";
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
        _renderer.SelectAnimation(index);
        _renderer.MarkDirty();
        bool valid = index >= 0 && index < _scene.Animations.Count;
        var anim = valid ? _scene.Animations[index] : null;
        bool playable = anim?.Playable == true;
        PlayButton.IsEnabled = playable;
        PlayButton.Content = "Play";
        AnimationSlider.IsEnabled = valid && anim!.Duration > 0.00001;
        _suppressUi = true;
        AnimationSlider.Maximum = valid ? Math.Max(0.001, anim!.Duration) : 1;
        AnimationSlider.Value = 0;
        _suppressUi = false;
        AnimationTimeText.Text = valid ? $"0:00.0 / {FormatTime(anim!.Duration)}" : "No animation";
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer == null || _scene == null || AnimationCombo.SelectedIndex < 0) return;
        if (_renderer.IsAnimationPlaying) _renderer.PauseAnimation();
        else _renderer.PlayAnimation();
        _renderer.MarkDirty();
        PlayButton.Content = _renderer.IsAnimationPlaying ? "Pause" : "Play";
    }

    private void OnOnionClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.OnionSkinEnabled = OnionToggle.IsChecked == true;
        _sceneSettings.OnionSkinOnlyWhenPaused = OnionPausedCheck?.IsChecked == true;
        _renderer?.MarkDirty();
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
            _sceneSettings.OnionSkinPastColor = past;
            if (OnionPastValue != null) OnionPastValue.Text = OnionPastBox.Text.Trim().ToUpperInvariant();
        }
        if (TryParseHex(OnionFutureBox.Text, out var future))
        {
            _sceneSettings.OnionSkinFutureColor = future;
            if (OnionFutureValue != null) OnionFutureValue.Text = OnionFutureBox.Text.Trim().ToUpperInvariant();
        }
        _renderer?.MarkDirty();
    }

    private void OnOnionSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi) return;
        if (OnionLayersSlider != null)
        {
            int layers = Math.Clamp((int)Math.Round(OnionLayersSlider.Value), 1, 5);
            _sceneSettings.OnionSkinFrames = layers;
            if (OnionLayersValue != null) OnionLayersValue.Text = layers.ToString();
        }
        if (OnionOffsetSlider != null)
        {
            int offset = Math.Clamp((int)Math.Round(OnionOffsetSlider.Value), 1, 8);
            _sceneSettings.OnionSkinOffsetFrames = offset;
            if (OnionOffsetValue != null) OnionOffsetValue.Text = offset.ToString();
        }
        if (OnionOpacitySlider != null)
        {
            _sceneSettings.OnionSkinOpacity = (float)Math.Clamp(OnionOpacitySlider.Value, 0.05, 1.0);
            if (OnionOpacityValue != null) OnionOpacityValue.Text = OnionOpacitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }
        _renderer?.MarkDirty();
    }

    private void OnAnimationSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUi || _renderer == null) return;
        _renderer.SetAnimationTime(e.NewValue);
        _renderer.MarkDirty();
        if (_scene != null && AnimationCombo.SelectedIndex >= 0 && AnimationCombo.SelectedIndex < _scene.Animations.Count)
            AnimationTimeText.Text = $"{FormatTime(e.NewValue)} / {FormatTime(_scene.Animations[AnimationCombo.SelectedIndex].Duration)}";
    }

    // ------------------------------------------------------------------ Hierarchy and mesh selection

    private void ResetHierarchy(ModelScene scene)
    {
        _selectedTreeNode = null;
        _expandedNodes.Clear();
        foreach (var top in scene.Tree) _expandedNodes.Add(top);
        _renderer?.SetSelectedMesh(-1);
        RefreshHierarchy();
        SelectionText.Text = scene.Tree.Count > 0
            ? "No mesh selected. Click a mesh here or in the viewport."
            : "No hierarchy available.";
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
        int meshIndex = FindMeshForNode(node, out int meshCount);
        _renderer?.SetSelectedMesh(meshIndex);
        UpdateSelectionText(node, meshIndex, meshCount);
        _renderer?.MarkDirty();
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
            SelectionText.Text = "No mesh selected. Click a mesh here or in the viewport.";
            return;
        }
        var mesh = _scene.Meshes[meshIndex];
        string meshName = string.IsNullOrWhiteSpace(mesh.Name) ? $"Mesh {meshIndex + 1}" : mesh.Name;
        string material = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < _scene.Materials.Count ? _scene.Materials[mesh.MaterialIndex].Name : "";
        string info = $"{mesh.Indices.Length / 3:N0} triangles · {mesh.Vertices.Length:N0} vertices"
            + (string.IsNullOrWhiteSpace(material) ? "" : $" · {material}");
        if (node != null && node.MeshIndex != meshIndex)
        {
            string groupName = string.IsNullOrWhiteSpace(node.Name) ? "Group" : node.Name;
            SelectionText.Text = $"{groupName} · {meshCount} mesh{(meshCount == 1 ? "" : "es")} · showing {meshName}\n{info}";
        }
        else
        {
            SelectionText.Text = $"Mesh: {meshName}\n{info}";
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
        _renderer?.SetSelectedMesh(-1);
        _suppressUi = true;
        HierarchyList.SelectedItem = null;
        _suppressUi = false;
        SelectionText.Text = "No mesh selected. Click a mesh here or in the viewport.";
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
        _renderer?.SetSelectedMesh(meshIndex);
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
        var point = e.GetCurrentPoint(ViewportSurface);
        if (point.Properties.IsLeftButtonPressed) _orbiting = true;
        else if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) _panning = true;
        else return;
        _lastPoint = point.Position;
        _pressPoint = point.Position;
        _dragMoved = false;
        e.Pointer.Capture(ViewportSurface);
        ViewportSurface.Focus();
        e.Handled = true;
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_renderer == null || (!_orbiting && !_panning)) return;
        var point = e.GetCurrentPoint(ViewportSurface);
        var pos = point.Position;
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
            _renderer.Camera.Orbit((float)dx * sign, ddy, lookScale);
        }
        else
        {
            _renderer.Camera.Pan((float)dx, (float)dy, Math.Max(1f, (float)ViewportSurface.Bounds.Height));
        }
        _renderer.MarkDirty();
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
        e.Handled = true;
    }

    // ------------------------------------------------------------------ Toolbar and inspector

    private void FrameModel(bool resetAngles)
    {
        if (_renderer == null || _scene == null) return;
        _renderer.Camera.Fit(_scene.Bounds, resetAngles);
        _renderer.MarkDirty();
    }

    private void OnFrameClick(object? sender, RoutedEventArgs e) => FrameModel(resetAngles: false);
    private void OnResetClick(object? sender, RoutedEventArgs e) => FrameModel(resetAngles: true);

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
        _renderer.Camera.SetFlyMode(fly);
        _renderer.MarkDirty();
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
            return;
        }
        float forward = 0f, right = 0f, up = 0f;
        if (_flyKeys.Contains(Key.W) || _flyKeys.Contains(Key.Up)) forward += 1f;
        if (_flyKeys.Contains(Key.S) || _flyKeys.Contains(Key.Down)) forward -= 1f;
        if (_flyKeys.Contains(Key.D) || _flyKeys.Contains(Key.Right)) right += 1f;
        if (_flyKeys.Contains(Key.A) || _flyKeys.Contains(Key.Left)) right -= 1f;
        if (_flyKeys.Contains(Key.Q)) up += 1f;
        if (_flyKeys.Contains(Key.E)) up -= 1f;
        if (forward == 0f && right == 0f && up == 0f) return;
        bool fast = _flyKeys.Contains(Key.LeftShift) || _flyKeys.Contains(Key.RightShift);
        if (_renderer.Camera.MoveFly(forward, right, up, (float)dt, fast, _sceneSettings.FlySpeed, _sceneSettings.FlyFastMultiplier)) _renderer.MarkDirty();
    }

    private void OnOrthoClick(object? sender, RoutedEventArgs e)
    {
        if (_renderer != null) _renderer.Camera.Orthographic = OrthoToggle.IsChecked == true;
        _renderer?.MarkDirty();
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
        _renderer?.MarkDirty();
    }

    private void OnPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi) return;
        string id = PresetCombo.SelectedIndex switch { 1 => "sunset", 2 => "ocean", 3 => "night", _ => "studio" };
        _sceneSettings.ApplyPreset(id);
        SyncUiFromSettings();
        _renderer?.MarkDirty();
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
        else if (sender == LensFlareSlider)
        {
            _sceneSettings.LensFlareIntensity = v;
            LensFlareValue.Text = v.ToString("0.00", CultureInfo.InvariantCulture);
        }
        else return;
        _renderer?.MarkDirty();
    }

    private void OnResetPostClick(object? sender, RoutedEventArgs e)
    {
        _sceneSettings.BloomIntensity = 0f;
        _sceneSettings.BloomThreshold = 0.75f;
        _sceneSettings.Vignette = 0f;
        _sceneSettings.ChromaticAberration = 0f;
        _sceneSettings.Grain = 0f;
        _sceneSettings.Sharpen = 0f;
        _sceneSettings.LensFlareIntensity = 0.5f;
        SyncUiFromSettings();
        _renderer?.MarkDirty();
    }

    private void SyncUiFromSettings()
    {
        _suppressUi = true;
        _sceneSettings.KeyIntensity = Math.Clamp(_sceneSettings.KeyIntensity, 0f, 6f);
        KeySlider.Value = _sceneSettings.KeyIntensity;
        KeyValue.Text = _sceneSettings.KeyIntensity.ToString("0.00", CultureInfo.InvariantCulture);
        AmbientSlider.Value = Math.Clamp(_sceneSettings.AmbientIntensity, 0f, 2f);
        AmbientValue.Text = AmbientSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        EnvSlider.Value = Math.Clamp(_sceneSettings.EnvironmentIntensity, 0f, 2f);
        EnvValue.Text = EnvSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        ExposureSlider.Value = Math.Clamp(_sceneSettings.Exposure, 0.2f, 2.5f);
        ExposureValue.Text = ExposureSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        float fov = _renderer?.Camera.FieldOfViewDeg ?? 36f;
        FovSlider.Value = Math.Clamp(fov, 14f, 80f);
        FovValue.Text = FovSlider.Value.ToString("0", CultureInfo.InvariantCulture) + "°";
        ShadingCombo.SelectedIndex = _sceneSettings.Shading switch { "toon" => 1, "anime" => 2, _ => 0 };
        PresetCombo.SelectedIndex = _sceneSettings.PresetId switch { "sunset" => 1, "ocean" => 2, "night" => 3, _ => 0 };
        GridToggle.IsChecked = _sceneSettings.ShowGrid;
        WireToggle.IsChecked = _sceneSettings.Wireframe;
        ShadowToggle.IsChecked = _sceneSettings.Shadows;
        FaceToggle.IsChecked = _sceneSettings.FaceOrientation;
        DoubleSidedToggle.IsChecked = _sceneSettings.DoubleSided;
        MatCapToggle.IsChecked = _sceneSettings.MatCapEnabled;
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
        LensFlareSlider.Value = Math.Clamp(_sceneSettings.LensFlareIntensity, 0f, 1f);
        LensFlareValue.Text = LensFlareSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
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
                Title = "Save screenshot",
                SuggestedFileName = suggested,
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG image") { Patterns = new[] { "*.png" } } }
            });
            string? path = file?.TryGetLocalPath() ?? file?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            _renderer.SaveScreenshot(path);
            StatusText.Text = $"Screenshot saved: {path}";
            _renderer.MarkDirty();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not save the screenshot: " + ex.Message;
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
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
        if (e.Key == Key.F) FrameModel(resetAngles: false);
        else if (e.Key == Key.R) FrameModel(resetAngles: true);
        else if (e.Key == Key.G) { GridToggle.IsChecked = !(GridToggle.IsChecked == true); OnGridClick(this, new RoutedEventArgs()); }
        else if (e.Key == Key.W) { WireToggle.IsChecked = !(WireToggle.IsChecked == true); OnWireClick(this, new RoutedEventArgs()); }
        else if (e.Key == Key.O) { OrthoToggle.IsChecked = !(OrthoToggle.IsChecked == true); OnOrthoClick(this, new RoutedEventArgs()); }
        else if (e.Key == Key.F12) OnCaptureClick(this, new RoutedEventArgs());
        else return;
        e.Handled = true;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        try { _renderer?.Dispose(); } catch { /* shutdown best effort */ }
        _renderer = null;
        SaveRecent();
    }
}
