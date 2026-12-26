using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

/// <summary>Window opened by double-clicking a hierarchy object with a mesh: shows its loaded maps and lets the user assign custom maps.</summary>
public partial class MeshTexturesWindow : Window
{
    private string _searchText = "";

    private sealed record SlotDef(
        string LabelKey, string LogName, bool CanInvert,
        Func<MaterialData?, TextureData?> GetMaterialMap,
        Func<MapOverrideConfig?, TextureData?> GetCustomMap,
        Action<MapOverrideConfig, TextureData?> SetCustomMap,
        Func<MapOverrideConfig, bool> GetInvert,
        Action<MapOverrideConfig, bool> SetInvert,
        string InvertTipKey,
        double ScaleMax,
        Func<MapOverrideConfig, float> GetScale,
        Action<MapOverrideConfig, float> SetScale,
        bool HasNormalConvention = false, bool ShowScale = true);

    private static readonly SlotDef[] Slots =
    {
        new("meshTex.base", "base", false,
            md => md?.BaseColorTexture, c => c?.BaseColorMap, (c, m) => c.BaseColorMap = m,
            _ => false, (_, _) => { }, "", 2,
            c => c.BaseColorScale, (c, v) => c.BaseColorScale = v),
        new("meshTex.normal", "normal", false,
            md => md?.NormalTexture, c => c?.NormalMap, (c, m) => c.NormalMap = m,
            _ => false, (_, _) => { }, "", 2,
            c => c.NormalScale, (c, v) => c.NormalScale = v, true),
        new("fx.shaders.maps.ao", "ao", true,
            md => md?.OcclusionTexture, c => c?.AoMap, (c, m) => c.AoMap = m,
            c => c.AoInvert, (c, v) => c.AoInvert = v, "fx.shaders.maps.ao.invert.tip", 3,
            c => c.AoScale, (c, v) => c.AoScale = v),
        new("fx.shaders.maps.metallic", "metallic", true,
            md => md?.MetalRoughTexture, c => c?.MetallicMap, (c, m) => c.MetallicMap = m,
            c => c.MetallicInvert, (c, v) => c.MetallicInvert = v, "fx.shaders.maps.metallic.invert.tip", 3,
            c => c.MetallicScale, (c, v) => c.MetallicScale = v),
        new("meshTex.roughness", "roughness", true,
            md => md?.MetalRoughTexture, c => c?.RoughnessMap, (c, m) => c.RoughnessMap = m,
            c => c.RoughnessInvert, (c, v) => c.RoughnessInvert = v, "meshTex.roughness.invert.tip", 3,
            c => c.RoughnessScale, (c, v) => c.RoughnessScale = v),
        new("meshTex.emissive", "emissive", false,
            md => md?.EmissiveTexture, c => c?.EmissiveMap, (c, m) => c.EmissiveMap = m,
            _ => false, (_, _) => { }, "", 4,
            c => c.EmissiveScale, (c, v) => c.EmissiveScale = v),
        new("meshTex.height", "height", false,
            _ => null, c => c?.HeightMap, (c, m) => c.HeightMap = m,
            _ => false, (_, _) => { }, "", 3,
            c => c.HeightScale, (c, v) => c.HeightScale = v),
        new("meshTex.matcap", "matcap", false,
            _ => null, c => c?.MatCapMap, (c, m) => c.MatCapMap = m,
            _ => false, (_, _) => { }, "", 5,
            c => c.MatCapScale, (c, v) => c.MatCapScale = v),
        new("meshTex.face", "face", false,
            _ => null, c => c?.FaceMap, (c, m) => c.FaceMap = m,
            _ => false, (_, _) => { }, "", 1,
            c => 1f, (_, _) => { }, false, false),
        new("meshTex.pattern", "pattern", false,
            _ => null, c => c?.PatternMap, (c, m) => c.PatternMap = m,
            _ => false, (_, _) => { }, "", 1,
            c => 1f, (_, _) => { }, false, false),
    };

    private static bool IsSlotCleared(MapOverrideConfig? cfg, string logName) => cfg != null && logName switch
    {
        "base" => cfg.BaseColorCleared,
        "normal" => cfg.NormalCleared,
        "ao" => cfg.AoCleared,
        "metallic" => cfg.MetallicCleared,
        "roughness" => cfg.RoughnessCleared,
        "emissive" => cfg.EmissiveCleared,
        _ => false
    };

    private static void SetSlotCleared(MapOverrideConfig cfg, string logName, bool value)
    {
        switch (logName)
        {
            case "base": cfg.BaseColorCleared = value; break;
            case "normal": cfg.NormalCleared = value; break;
            case "ao": cfg.AoCleared = value; break;
            case "metallic": cfg.MetallicCleared = value; break;
            case "roughness": cfg.RoughnessCleared = value; break;
            case "emissive": cfg.EmissiveCleared = value; break;
        }
    }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp", ".exr"
    };

    private static readonly string[] RimPalette =
    {
        "#FFFFFF", "#FFF1D6", "#FFD3A8", "#FFB3C7", "#C9D4FF", "#B8F1FF", "#FFE066"
    };

    private static readonly string[] HighlightPalette =
    {
        "#FFFFFF", "#FFF4DE", "#FFE2B8", "#FFD1DC", "#D9E2FF", "#C8FFF4", "#FFE066"
    };

    private static readonly string[] ShadePalette =
    {
        "#858FAD", "#6E7BA6", "#9C8FBF", "#C98A8A", "#7FA9C9", "#8FC9A0", "#D9C97A"
    };

    private static readonly string[] OutlinePalette =
    {
        "#060609", "#2A2A33", "#4A3226", "#1B2A52", "#3B1F4F", "#5B5B66", "#F2F2F2"
    };

    private static readonly string[] TintPalette =
    {
        "#FFFFFF", "#FF6B6B", "#FFB45C", "#FFE066", "#7CE38B", "#6EC6FF", "#9B85FF", "#FF7AC8"
    };

    private readonly AppSettings _appSettings;
    private readonly SceneSettings _sceneSettings;
    private readonly Func<int, bool, MapOverrideConfig?> _getConfig;
    private readonly Action _onMapsChanged;
    private readonly Action _onMapScalesChanged;
    private readonly Action _onObjectShaderChanged;
    private SceneTreeNode _node = null!;
    private List<int> _meshIndices = new();
    private readonly List<List<int>> _groups = new();
    private readonly Dictionary<int, List<int>> _materialGroups = new();
    private bool _ready;
    private string _activeTab = "maps";
    private readonly Dictionary<string, bool> _collapsedShaderGroups = new();
    // Checked material groups in the Maps tab (keyed by material index, or -1 - meshIndex when shared).
    private readonly HashSet<int> _checkedMaterials = new();
    private static MapOverrideConfig? _clipboardMaps;
    private static ObjectShaderOverride? _clipboardShader;
    private CollapsibleSection? _activeShaderGroup;
    private string? _autoFindMessage;
    private bool _autoFindError;
    private TextBlock? _autoFindText;

    public ModelScene? Scene { get; private set; }

    public MeshTexturesWindow(AppSettings appSettings, SceneSettings sceneSettings, ModelScene scene, SceneTreeNode node, List<int> meshIndices,
        Func<int, bool, MapOverrideConfig?> getConfig, Action onMapsChanged, Action onMapScalesChanged, Action onObjectShaderChanged)
    {
        _appSettings = appSettings;
        _sceneSettings = sceneSettings;
        _getConfig = getConfig;
        _onMapsChanged = onMapsChanged;
        _onMapScalesChanged = onMapScalesChanged;
        _onObjectShaderChanged = onObjectShaderChanged;
        Scene = scene;
        _node = node;
        _meshIndices = meshIndices.ToList();
        InitializeComponent();
        RefreshLanguage();
        ShowFor(scene, node, meshIndices);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => Activate();
        Closed += (_, _) => { if (Scene != null) ModelPresetStore.Save(Scene); };
    }

    /// <summary>Switches the window to another object of the same scene (or reopens it).</summary>
    public void ShowFor(ModelScene scene, SceneTreeNode node, List<int> meshIndices)
    {
        Scene = scene;
        _node = node;
        _meshIndices = meshIndices.ToList();
        _activeTab = "maps";
        _autoFindMessage = null;
        _autoFindError = false;
        _ready = true;
        BuildAll();
        ContentScroll.ScrollToTop();
    }

    public void RefreshLanguage()
    {
        Title = Loc.T("meshTex.title") + " — Chowme 3D";
        TitleText.Text = Loc.T("meshTex.title");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("meshTex.close"));
        if (_ready) BuildAll();
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private string DisplayName() => string.IsNullOrWhiteSpace(_node.Name) ? "—" : _node.Name;

    private void BuildAll()
    {
        HeaderPanel.Children.Clear();
        RowsPanel.Children.Clear();
        var scene = Scene;
        if (scene == null) return;
        _meshIndices.RemoveAll(mi => mi < 0 || mi >= scene.Meshes.Count);
        BuildGroups(scene);

        var headGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.Children.Add(new TextBlock
        {
            Text = Loc.F("meshTex.object", DisplayName()),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        if (_activeTab == "maps")
        {
            var autoFind = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.auto"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T("meshTex.auto.tip")
            };
            AutomationProperties.SetAutomationId(autoFind, "MeshTexAutoFindButton");
            autoFind.Click += OnAutoFindClick;
            var applyAll = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.applyAll"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = Loc.T("meshTex.applyAll.tip")
            };
            AutomationProperties.SetAutomationId(applyAll, "MeshTexApplyAllButton");
            applyAll.Click += OnApplyAllClick;
            var checkAll = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.selectAll"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            AutomationProperties.SetAutomationId(checkAll, "MeshTexCheckAllButton");
            checkAll.Click += (_, _) =>
            {
                var scene = Scene;
                if (scene == null) return;
                var keys = _groups.Where(g => g.Count > 0).Select(g => MaterialKey(scene, g[0])).ToList();
                bool allChecked = keys.Count > 0 && keys.All(k => _checkedMaterials.Contains(k));
                if (allChecked)
                {
                    foreach (int k in keys) _checkedMaterials.Remove(k);
                    _checkedMaterials.Clear();
                }
                else
                {
                    foreach (int k in keys) _checkedMaterials.Add(k);
                }
                BuildRows();
            };
            var copyMaterial = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.copy"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = Loc.T("meshTex.copy.tip")
            };
            AutomationProperties.SetAutomationId(copyMaterial, "MeshTexCopyMaterialButton");
            copyMaterial.Click += OnCopyMaterialClick;
            var pasteMaterial = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.paste"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = Loc.T("meshTex.paste.tip")
            };
            AutomationProperties.SetAutomationId(pasteMaterial, "MeshTexPasteMaterialButton");
            pasteMaterial.Click += OnPasteMaterialClick;
            var collapseAll = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.collapseAll"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = Loc.T("meshTex.collapseAll.tip")
            };
            AutomationProperties.SetAutomationId(collapseAll, "MeshTexCollapseAllButton");
            collapseAll.Click += (_, _) => SetAllMaterialsCollapsed(true);
            var expandAll = new Button
            {
                Content = new TextBlock { Text = Loc.T("meshTex.expandAll"), FontSize = 11.5 },
                Style = (Style)FindResource("ActionButton"),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = Loc.T("meshTex.expandAll.tip")
            };
            AutomationProperties.SetAutomationId(expandAll, "MeshTexExpandAllButton");
            expandAll.Click += (_, _) => SetAllMaterialsCollapsed(false);
            var headButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            headButtons.Children.Add(autoFind);
            headButtons.Children.Add(applyAll);
            headButtons.Children.Add(checkAll);
            headButtons.Children.Add(copyMaterial);
            headButtons.Children.Add(pasteMaterial);
            headButtons.Children.Add(collapseAll);
            headButtons.Children.Add(expandAll);
            Grid.SetColumn(headButtons, 1);
            headGrid.Children.Add(headButtons);
        }
        HeaderPanel.Children.Add(headGrid);

        var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var mapsTab = new ToggleButton
        {
            Content = new TextBlock { Text = Loc.T("meshTex.tab.maps"), FontSize = 11.5 },
            Style = (Style)FindResource("SegmentToggle"),
            IsChecked = _activeTab == "maps",
            Padding = new Thickness(12, 6, 12, 6)
        };
        AutomationProperties.SetAutomationId(mapsTab, "MeshTexTab_maps");
        mapsTab.Click += (_, _) =>
        {
            if (_activeTab == "maps") { mapsTab.IsChecked = true; return; }
            _activeTab = "maps";
            BuildAll();
            ContentScroll.ScrollToTop();
        };
        var shaderTab = new ToggleButton
        {
            Content = new TextBlock { Text = Loc.T("meshTex.tab.shader"), FontSize = 11.5 },
            Style = (Style)FindResource("SegmentToggle"),
            IsChecked = _activeTab == "shader",
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(6, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(shaderTab, "MeshTexTab_shader");
        shaderTab.Click += (_, _) =>
        {
            if (_activeTab == "shader") { shaderTab.IsChecked = true; return; }
            _activeTab = "shader";
            BuildAll();
            ContentScroll.ScrollToTop();
        };
        tabBar.Children.Add(mapsTab);
        tabBar.Children.Add(shaderTab);
        HeaderPanel.Children.Add(tabBar);

        if (_activeTab == "maps")
        {
            var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchRow.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.search"),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextDimBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            var searchBox = new TextBox
            {
                Text = _searchText,
                Style = (Style)FindResource("DarkTextBox"),
                MinHeight = 28,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(searchBox, "MeshTexSearchBox");
            Grid.SetColumn(searchBox, 1);
            searchBox.TextChanged += (_, _) =>
            {
                _searchText = searchBox.Text ?? "";
                if (_activeTab == "maps") BuildRows();
            };
            searchRow.Children.Add(searchBox);
            HeaderPanel.Children.Add(searchRow);
        }

        _autoFindText = new TextBlock
        {
            Text = _autoFindMessage ?? "",
            FontSize = 11.5,
            Foreground = (Brush)FindResource(_autoFindError ? "DangerBrush" : "AccentBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = _activeTab == "maps" && !string.IsNullOrEmpty(_autoFindMessage) ? Visibility.Visible : Visibility.Collapsed
        };
        HeaderPanel.Children.Add(_autoFindText);

        if (_meshIndices.Count == 0)
        {
            RowsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.noMesh"),
                FontSize = 12,
                Foreground = (Brush)FindResource("TextFaintBrush")
            });
            return;
        }

        // Object shader settings apply to the whole object, not to one material group.
        if (_activeTab == "shader")
        {
            BuildShaderRows(scene, _meshIndices[0]);
            return;
        }
        BuildRows();
    }

    private void BuildGroups(ModelScene scene)
    {
        _groups.Clear();
        _materialGroups.Clear();
        var byMat = new Dictionary<int, List<int>>();
        foreach (int mi in _meshIndices)
        {
            if (mi < 0 || mi >= scene.Meshes.Count) continue;
            int mat = scene.Meshes[mi].MaterialIndex;
            int key = mat >= 0 ? mat : -1 - mi;
            if (!byMat.TryGetValue(key, out var list))
            {
                list = new List<int>();
                byMat[key] = list;
                _groups.Add(list);
            }
            list.Add(mi);
        }
        foreach (var g in _groups)
            foreach (int mi in g)
                _materialGroups[mi] = g;
    }

    private List<int> GroupFor(int meshIndex) => _materialGroups.TryGetValue(meshIndex, out var g) ? g : new List<int> { meshIndex };

    /// <summary>Returns the map config shared by every mesh that uses the same material.</summary>
    private MapOverrideConfig? GetConfig(int meshIndex, bool create)
    {
        var group = GroupFor(meshIndex);
        var cfg = _getConfig(meshIndex, false);
        if (cfg == null)
        {
            foreach (int other in group)
            {
                if (other == meshIndex) continue;
                cfg = _getConfig(other, false);
                if (cfg != null) break;
            }
        }
        if (cfg == null)
        {
            if (!create) return null;
            cfg = _getConfig(meshIndex, true);
        }
        if (cfg != null && create && Scene != null)
        {
            foreach (int other in group)
            {
                if (Scene.MeshMaps.TryGetValue(other, out var existing) && ReferenceEquals(existing, cfg)) continue;
                Scene.MeshMaps[other] = cfg;
            }
        }
        return cfg;
    }

    private int MaterialKey(ModelScene scene, int meshIndex)
    {
        if (meshIndex < 0 || meshIndex >= scene.Meshes.Count) return -1;
        int mat = scene.Meshes[meshIndex].MaterialIndex;
        return mat >= 0 ? mat : -1 - meshIndex;
    }

    private static string MaterialPersistKey(ModelScene scene, int meshIndex, MaterialData? md)
    {
        if (!string.IsNullOrWhiteSpace(md?.Name)) return md!.Name;
        if (meshIndex >= 0 && meshIndex < scene.Meshes.Count && !string.IsNullOrWhiteSpace(scene.Meshes[meshIndex].Name))
            return scene.Meshes[meshIndex].Name;
        return "material_" + (meshIndex >= 0 && meshIndex < scene.Meshes.Count ? scene.Meshes[meshIndex].MaterialIndex : meshIndex);
    }

    private void SetAllMaterialsCollapsed(bool collapsed)
    {
        var scene = Scene;
        if (scene == null) return;
        scene.CollapsedMaterials.Clear();
        if (!collapsed) { BuildRows(); return; }
        foreach (var group in _groups)
        {
            if (group.Count == 0) continue;
            int mi = group[0];
            if (mi < 0 || mi >= scene.Meshes.Count) continue;
            var md = scene.Materials.Count > 0 ? scene.GetMaterial(scene.Meshes[mi].MaterialIndex) : null;
            scene.CollapsedMaterials.Add(MaterialPersistKey(scene, mi, md));
        }
        BuildRows();
    }

    private void OnCopyMaterialClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene;
        if (scene == null || _groups.Count == 0) return;
        int? targetKey = _checkedMaterials.Count > 0 ? _checkedMaterials.First() : null;
        int meshIndex = -1;
        foreach (var g in _groups)
        {
            if (g.Count == 0) continue;
            if (targetKey == null || MaterialKey(scene, g[0]) == targetKey.Value) { meshIndex = g[0]; break; }
        }
        if (meshIndex < 0) return;
        var cfg = GetConfig(meshIndex, false);
        var shader = GetObjectShader(scene, meshIndex, false);
        _clipboardMaps = cfg?.Clone() ?? new MapOverrideConfig();
        _clipboardShader = shader != null ? ObjectClone.Clone(shader) : null;
        ShowAutoFindStatus(Loc.T("meshTex.copy.done"), false);
        ViewportHost.LogDiag($"mesh-tex-copy-material mesh={meshIndex} hasMaps={cfg != null} hasShader={shader != null}");
    }

    private void OnPasteMaterialClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene;
        if (scene == null || _clipboardMaps == null) return;
        var keys = _groups.Where(g => g.Count > 0).Select(g => MaterialKey(scene, g[0])).ToList();
        if (_checkedMaterials.Count == 0)
        {
            ShowAutoFindStatus(Loc.T("meshTex.applyAll.none"), true);
            return;
        }
        int pasted = 0;
        foreach (var g in _groups)
        {
            if (g.Count == 0) continue;
            int key = MaterialKey(scene, g[0]);
            if (!_checkedMaterials.Contains(key)) continue;
            foreach (int mi in g)
            {
                scene.MeshMaps[mi] = _clipboardMaps.Clone();
                if (_clipboardShader != null) scene.MeshShaderOverrides[mi] = ObjectClone.Clone(_clipboardShader);
            }
            pasted++;
        }
        if (pasted > 0)
        {
            _onMapsChanged();
            _onObjectShaderChanged();
            ShowAutoFindStatus(Loc.F("meshTex.paste.done", pasted), false);
            ViewportHost.LogDiag($"mesh-tex-paste-material groups={pasted} hasShader={_clipboardShader != null}");
            BuildRows();
        }
    }

    private void BuildRows()
    {
        RowsPanel.Children.Clear();
        var scene = Scene;
        if (scene == null || _meshIndices.Count == 0) return;
        bool multi = _groups.Count > 1;
        int materialNo = 0;
        foreach (var group in _groups)
        {
            if (group.Count == 0) continue;
            int meshIndex = group[0];
            if (meshIndex < 0 || meshIndex >= scene.Meshes.Count) continue;
            materialNo++;
            var mesh = scene.Meshes[meshIndex];
            var md = scene.Materials.Count > 0 ? scene.GetMaterial(mesh.MaterialIndex) : null;
            var cfg = GetConfig(meshIndex, false);
            string searchTerm = _searchText.Trim();
            if (searchTerm.Length > 0
                && !(mesh.Name?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false)
                && !(md?.Name?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false))
                continue;

            int materialKey = MaterialKey(scene, meshIndex);
            string persistKey = MaterialPersistKey(scene, meshIndex, md);
            bool collapsed = multi && scene.CollapsedMaterials.Contains(persistKey);
            if (multi)
            {
                string headerText = md != null ? Loc.F("meshTex.materialN", materialNo, md.Name) : Loc.F("meshTex.materialN", materialNo, mesh.Name);
                var chevron = new TextBlock
                {
                    Text = collapsed ? "\uE76C" : "\uE70D",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 9,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0),
                    Foreground = (Brush)FindResource("TextDimBrush")
                };
                var matHeader = new Button
                {
                    Background = (Brush)FindResource("PanelAltBrush"),
                    BorderBrush = (Brush)FindResource("AccentSoftBrush"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, materialNo == 1 ? 0 : 14, 0, collapsed ? 4 : 10),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = Loc.T("meshTex.collapse.tip"),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            chevron,
                            new TextBlock
                            {
                                Text = headerText,
                                FontSize = 13,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = (Brush)FindResource("TextBrush"),
                                TextTrimming = TextTrimming.CharacterEllipsis,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        }
                    }
                };
                AutomationProperties.SetAutomationId(matHeader, "MeshTexMaterial_" + materialNo);
                matHeader.Margin = new Thickness(0);
                matHeader.Click += (_, _) =>
                {
                    if (!scene.CollapsedMaterials.Remove(persistKey)) scene.CollapsedMaterials.Add(persistKey);
                    BuildRows();
                };
                var check = new CheckBox
                {
                    Style = (Style)FindResource("DarkCheckBox"),
                    IsChecked = _checkedMaterials.Contains(materialKey),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 6, 0),
                    ToolTip = Loc.T("meshTex.copy.tip")
                };
                AutomationProperties.SetAutomationId(check, "MeshTexMaterialCheck_" + materialNo);
                check.Click += (_, _) =>
                {
                    if (check.IsChecked == true) _checkedMaterials.Add(materialKey);
                    else _checkedMaterials.Remove(materialKey);
                };
                var headerRow = new Grid { Margin = new Thickness(0, materialNo == 1 ? 0 : 14, 0, collapsed ? 4 : 10) };
                headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerRow.Children.Add(check);
                Grid.SetColumn(matHeader, 1);
                headerRow.Children.Add(matHeader);
                RowsPanel.Children.Add(headerRow);
            }
            else
            {
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = md != null ? Loc.F("meshTex.material", md.Name) : Loc.T("meshTex.noMesh"),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }

            if (collapsed) continue;

            RowsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.section").ToUpper(Loc.Culture),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                Margin = new Thickness(0, 2, 0, 8)
            });
            // Face-shadow and halftone texture maps only make sense with the Anime shader; hide them otherwise.
            bool animeMode = EffectiveShadingMode(scene, meshIndex) == 2;
            foreach (var slot in Slots)
            {
                if (!animeMode && (slot.LogName == "face" || slot.LogName == "pattern")) continue;
                AddSlotCard(slot, md, cfg, meshIndex);
            }
        }
        if (_activeTab == "maps")
        {
            if (_searchText.Trim().Length > 0 && RowsPanel.Children.Count == 0)
            {
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = Loc.T("meshTex.noResults"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextDimBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 8)
                });
            }
            RowsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.hint"),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                Margin = new Thickness(0, 4, 0, 2)
            });
        }
    }

    private void AddSlotCard(SlotDef slot, MaterialData? md, MapOverrideConfig? cfg, int meshIndex)
    {
        var custom = slot.GetCustomMap(cfg);
        bool cleared = IsSlotCleared(cfg, slot.LogName);
        var effective = custom ?? (cleared ? null : slot.GetMaterialMap(md));

        var card = new Border
        {
            Background = (Brush)FindResource("PanelAltBrush"),
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            AllowDrop = true
        };
        var stack = new StackPanel();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var thumbBorder = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(8),
            Background = (Brush)FindResource("TitleBarBrush"),
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true
        };
        var thumb = BuildThumbnail(effective);
        if (thumb != null)
        {
            var image = new Image { Source = thumb, Stretch = Stretch.UniformToFill, Width = 70, Height = 70 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            thumbBorder.Child = image;
            // Hover preview: shows the map enlarged so small details can be checked at a glance.
            var big = BuildThumbnail(effective, 240);
            if (big != null)
            {
                var preview = new Image { Source = big, Width = 240, Height = 240, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
                thumbBorder.ToolTip = preview;
                ToolTipService.SetInitialShowDelay(thumbBorder, 150);
            }
        }
        else
        {
            thumbBorder.Child = new TextBlock
            {
                Text = "—",
                FontSize = 16,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        grid.Children.Add(thumbBorder);

        var info = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = Loc.T(slot.LabelKey),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush")
        });
        var nameText = new TextBlock
        {
            Text = effective?.Name ?? Loc.T("meshTex.noMap"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextDimBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 3, 0, 0)
        };
        ToolTipService.SetToolTip(nameText, effective?.SourcePath);
        info.Children.Add(nameText);
        if (effective != null)
        {
            string origin = custom != null ? Loc.T("meshTex.custom") : Loc.T("meshTex.fromMaterial");
            info.Children.Add(new TextBlock
            {
                Text = $"{origin} · {effective.Width}×{effective.Height}",
                FontSize = 10.5,
                Foreground = custom != null ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("TextFaintBrush"),
                Margin = new Thickness(0, 3, 0, 0)
            });
        }
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var choose = new Button
        {
            Content = new TextBlock { Text = Loc.T("fx.shaders.maps.choose"), FontSize = 11 },
            Style = (Style)FindResource("ActionButton"),
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(choose, "MeshTexChoose_" + slot.LogName);
        Grid.SetColumn(choose, 2);
        grid.Children.Add(choose);

        var remove = new Button
        {
            Content = new TextBlock { Text = Loc.T("meshTex.clear"), FontSize = 11 },
            Style = (Style)FindResource("GhostButton"),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Visible,
            IsEnabled = custom != null || effective != null
        };
        ToolTipService.SetToolTip(remove, Loc.T("meshTex.remove.tip"));
        AutomationProperties.SetAutomationId(remove, "MeshTexRemove_" + slot.LogName);
        Grid.SetColumn(remove, 3);
        grid.Children.Add(remove);
        stack.Children.Add(grid);
        if (slot.LogName == "matcap" && effective != null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.matcap.hdriWarning"),
                FontSize = 11,
                Foreground = (Brush)FindResource("AccentBrush"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }

        if (slot.CanInvert)
        {
            var invert = new CheckBox
            {
                Content = new TextBlock { Text = Loc.T("fx.shaders.maps.invert"), FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush") },
                Style = (Style)FindResource("DarkCheckBox"),
                IsChecked = cfg != null && slot.GetInvert(cfg),
                Margin = new Thickness(0, 8, 0, 0)
            };
            ToolTipService.SetToolTip(invert, Loc.T(slot.InvertTipKey));
            AutomationProperties.SetAutomationId(invert, "MeshTexInvert_" + slot.LogName);
            invert.Click += (_, _) =>
            {
                var c = GetConfig(meshIndex, true);
                if (c == null) return;
                bool v = invert.IsChecked == true;
                slot.SetInvert(c, v);
                _onMapsChanged();
                ViewportHost.LogDiag($"mesh-tex-invert slot={slot.LogName} invert={v} mesh={meshIndex}");
            };
            stack.Children.Add(invert);
        }

        if (slot.HasNormalConvention)
        {
            var openGl = new CheckBox
            {
                Content = new TextBlock { Text = Loc.T("meshTex.normal.opengl"), FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush") },
                Style = (Style)FindResource("DarkCheckBox"),
                IsChecked = cfg?.NormalOpenGL ?? true,
                Margin = new Thickness(0, 8, 0, 0)
            };
            ToolTipService.SetToolTip(openGl, Loc.T("meshTex.normal.tip"));
            AutomationProperties.SetAutomationId(openGl, "MeshTexNormalOpenGL");
            openGl.Click += (_, _) =>
            {
                var c = GetConfig(meshIndex, true);
                if (c == null) return;
                c.NormalOpenGL = openGl.IsChecked == true;
                _onMapsChanged();
                ViewportHost.LogDiag($"mesh-tex-normal-opengl mesh={meshIndex} opengl={c.NormalOpenGL}");
            };
            stack.Children.Add(openGl);
        }

        if (slot.LogName == "base")
        {
            var tintToggle = new CheckBox
            {
                Content = new TextBlock { Text = Loc.T("meshTex.base.tint.enable"), FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush") },
                Style = (Style)FindResource("DarkCheckBox"),
                IsChecked = cfg?.BaseColorTintEnabled ?? true,
                Margin = new Thickness(0, 8, 0, 0)
            };
            ToolTipService.SetToolTip(tintToggle, Loc.T("meshTex.base.tint.enable.tip"));
            AutomationProperties.SetAutomationId(tintToggle, "MeshTexTintEnabled");
            tintToggle.Click += (_, _) =>
            {
                var c = GetConfig(meshIndex, true);
                if (c == null) return;
                c.BaseColorTintEnabled = tintToggle.IsChecked == true;
                _onMapScalesChanged();
                ViewportHost.LogDiag($"mesh-tex-tint-enabled enabled={c.BaseColorTintEnabled} mesh={meshIndex}");
            };
            stack.Children.Add(tintToggle);

            var tintRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            tintRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            tintRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tintRow.Children.Add(new TextBlock
            {
                Text = Loc.T("meshTex.base.tint"),
                Style = (Style)FindResource("SliderLabel"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var tintPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Vector3 currentTint = cfg?.BaseColorTint ?? Vector3.One;
            foreach (string hex in TintPalette)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                var swatch = new Button
                {
                    Style = (Style)FindResource("SwatchButton"),
                    Background = new SolidColorBrush(color),
                    ToolTip = hex,
                    Tag = hex
                };
                Vector3 vec = ColorUi.ToVector3(color);
                AutomationProperties.SetAutomationId(swatch, "MeshTexTint_" + hex.TrimStart('#'));
                swatch.Click += (_, _) =>
                {
                    var c = GetConfig(meshIndex, true);
                    if (c == null) return;
                    c.BaseColorTint = vec;
                    c.BaseColorTintEnabled = true;
                    tintToggle.IsChecked = true;
                    _onMapScalesChanged();
                    ViewportHost.LogDiag($"mesh-tex-tint color={hex} mesh={meshIndex}");
                };
                tintPanel.Children.Add(swatch);
            }
            tintPanel.Children.Add(ColorUi.CreateCustomSwatch(this, () => ColorUi.FromVector3(GetConfig(meshIndex, false)?.BaseColorTint ?? Vector3.One), c =>
            {
                var mapCfg = GetConfig(meshIndex, true);
                if (mapCfg == null) return;
                mapCfg.BaseColorTint = ColorUi.ToVector3(c);
                mapCfg.BaseColorTintEnabled = true;
                tintToggle.IsChecked = true;
                _onMapScalesChanged();
                ViewportHost.LogDiag($"mesh-tex-tint color={ColorUi.ToHex(c)} mesh={meshIndex}");
            }));
            Grid.SetColumn(tintPanel, 1);
            tintRow.Children.Add(tintPanel);
            stack.Children.Add(tintRow);
        }

        if (slot.ShowScale)
        {
            var scaleGrid = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
            string scaleTip = Loc.Tip("fx.shaders.maps.scale");
            scaleGrid.Children.Add(new TextBlock
            {
                Text = Loc.T("fx.shaders.maps.scale"),
                Style = (Style)FindResource("SliderLabel"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = scaleTip
            });
            float initialScale = cfg != null ? slot.GetScale(cfg) : 1f;
            var scaleSlider = new Slider
            {
                Style = (Style)FindResource("SliderStyle"),
                Minimum = 0,
                Maximum = slot.ScaleMax,
                Value = Math.Clamp(initialScale, 0, slot.ScaleMax),
                ToolTip = scaleTip
            };
            AutomationProperties.SetAutomationId(scaleSlider, "MeshTexScale_" + slot.LogName);
            Grid.SetColumn(scaleSlider, 1);
            scaleGrid.Children.Add(scaleSlider);
            var scaleBox = NumericField.CreateForSlider(scaleSlider, "0.00", true, "MeshTexScaleValue_" + slot.LogName, scaleTip);
            Grid.SetColumn(scaleBox, 2);
            scaleGrid.Children.Add(scaleBox);
            scaleSlider.ValueChanged += (_, e) =>
            {
                var c = GetConfig(meshIndex, true);
                if (c == null) return;
                slot.SetScale(c, (float)e.NewValue);
                _onMapScalesChanged();
                ViewportHost.LogDiag($"mesh-tex-scale slot={slot.LogName} value={e.NewValue:0.####}");
            };
            stack.Children.Add(scaleGrid);
        }

        card.DragOver += (_, e) =>
        {
            bool ok = FirstDroppedImage(e) != null;
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            SetCardDropHighlight(card, ok);
        };
        card.DragLeave += (_, _) => SetCardDropHighlight(card, false);
        card.Drop += async (_, e) =>
        {
            SetCardDropHighlight(card, false);
            string? path = FirstDroppedImage(e);
            if (path == null) return;
            e.Handled = true;
            await AssignMapFromPath(slot, path, nameText, "drop", meshIndex);
        };

        choose.Click += async (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = Loc.T("dlg.tex.title"),
                Filter = Loc.T("dlg.texFilter"),
                CheckFileExists = true
            };
            if (!string.IsNullOrEmpty(_appSettings.LastDirectory) && Directory.Exists(_appSettings.LastDirectory))
                dlg.InitialDirectory = _appSettings.LastDirectory;
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) _appSettings.LastDirectory = dir;
            await AssignMapFromPath(slot, path, nameText, "dialog", meshIndex);
        };
        remove.Click += (_, _) =>
        {
            var c = GetConfig(meshIndex, true);
            if (c == null) return;
            slot.SetCustomMap(c, null);
            SetSlotCleared(c, slot.LogName, true);
            _onMapsChanged();
            ViewportHost.LogDiag($"mesh-tex-map-cleared slot={slot.LogName} mesh={meshIndex}");
            BuildRows();
        };

        card.Child = stack;
        RowsPanel.Children.Add(card);
    }

    private void OnApplyAllClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene;
        if (scene == null || _meshIndices.Count == 0) return;
        int srcMesh = _meshIndices.FirstOrDefault(mi => mi >= 0 && mi < scene.Meshes.Count);
        var src = GetConfig(srcMesh, false);
        if (src == null)
        {
            ShowAutoFindStatus(Loc.T("meshTex.applyAll.none"), true);
            return;
        }
        int count = 0;
        for (int mi = 0; mi < scene.Meshes.Count; mi++)
        {
            scene.MeshMaps[mi] = new MapOverrideConfig
            {
                BaseColorMap = src.BaseColorMap, BaseColorCleared = src.BaseColorCleared, BaseColorScale = src.BaseColorScale,
                BaseColorTint = src.BaseColorTint, BaseColorTintEnabled = src.BaseColorTintEnabled,
                NormalMap = src.NormalMap, NormalCleared = src.NormalCleared, NormalScale = src.NormalScale, NormalOpenGL = src.NormalOpenGL,
                AoMap = src.AoMap, AoCleared = src.AoCleared, AoInvert = src.AoInvert, AoScale = src.AoScale,
                MetallicMap = src.MetallicMap, MetallicCleared = src.MetallicCleared, MetallicInvert = src.MetallicInvert, MetallicScale = src.MetallicScale,
                RoughnessMap = src.RoughnessMap, RoughnessCleared = src.RoughnessCleared, RoughnessInvert = src.RoughnessInvert, RoughnessScale = src.RoughnessScale,
                EmissiveMap = src.EmissiveMap, EmissiveCleared = src.EmissiveCleared, EmissiveScale = src.EmissiveScale,
                HeightMap = src.HeightMap, HeightScale = src.HeightScale,
                MatCapMap = src.MatCapMap, MatCapScale = src.MatCapScale, OutlineScale = src.OutlineScale,
                FaceMap = src.FaceMap, PatternMap = src.PatternMap
            };
            count++;
        }
        _onMapsChanged();
        ShowAutoFindStatus(Loc.F("meshTex.applyAll.done", count), false);
        ViewportHost.LogDiag($"mesh-tex-apply-all from={srcMesh} meshes={count}");
        BuildRows();
    }

    private async void OnAutoFindClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene;
        if (scene == null || _meshIndices.Count == 0) return;
        int autoMesh = _meshIndices.FirstOrDefault(mi => mi >= 0 && mi < scene.Meshes.Count);
        if (autoMesh < 0 && _meshIndices.Count > 0) autoMesh = _meshIndices[0];
        var mesh = scene.Meshes[autoMesh];
        var md = scene.Materials.Count > 0 ? scene.GetMaterial(mesh.MaterialIndex) : null;
        string? directory = string.IsNullOrWhiteSpace(scene.FilePath) ? null : Path.GetDirectoryName(scene.FilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            ShowAutoFindStatus(Loc.T("meshTex.auto.nofolder"), true);
            return;
        }
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(mesh.Name)) names.Add(mesh.Name);
        if (!string.IsNullOrWhiteSpace(_node.Name)) names.Add(_node.Name);
        if (md != null && !string.IsNullOrWhiteSpace(md.Name)) names.Add(md.Name);
        if (!string.IsNullOrWhiteSpace(scene.FileName)) names.Add(Path.GetFileNameWithoutExtension(scene.FileName));
        ShowAutoFindStatus(Loc.T("meshTex.auto.searching"), false);
        var assignments = await Task.Run(() => TextureAutoMatcher.Find(directory, names));
        if (assignments.Count == 0)
        {
            ShowAutoFindStatus(Loc.T("meshTex.auto.none"), true);
            ViewportHost.LogDiag($"mesh-tex-autofind node={_node.Name} found=0");
            return;
        }
        var cfg = GetConfig(autoMesh, true);
        if (cfg == null) return;
        int applied = 0;
        foreach (var assignment in assignments)
        {
            bool srgb = assignment.Slot == "base";
            var autoWarnings = new List<string>();
            var decoded = await Task.Run(() => TextureDecoder.TryDecodeFile(assignment.Path, autoWarnings, srgb));
            if (decoded == null)
            {
                ErrorLog.Write($"Could not decode texture '{Path.GetFileName(assignment.Path)}' (auto-find slot {assignment.Slot})",
                    autoWarnings.Count > 0 ? string.Join(Environment.NewLine, autoWarnings) : "Unknown decode error.");
                ViewportHost.LogDiag($"mesh-tex-autofind-failed slot={assignment.Slot} file={Path.GetFileName(assignment.Path)}");
                continue;
            }
            switch (assignment.Slot)
            {
                case "base": cfg.BaseColorMap = decoded; break;
                case "normal": cfg.NormalMap = decoded; cfg.NormalOpenGL = assignment.OpenGL; break;
                case "roughness": cfg.RoughnessMap = decoded; cfg.RoughnessInvert = assignment.Invert; break;
                case "metallic": cfg.MetallicMap = decoded; break;
                case "ao": cfg.AoMap = decoded; break;
                case "emissive": cfg.EmissiveMap = decoded; break;
                default: continue;
            }
            SetSlotCleared(cfg, assignment.Slot, false);
            applied++;
            ViewportHost.LogDiag($"mesh-tex-autofind slot={assignment.Slot} file={Path.GetFileName(assignment.Path)} invert={assignment.Invert} opengl={assignment.OpenGL} node={_node.Name}");
        }
        if (applied > 0)
        {
            _onMapsChanged();
            ShowAutoFindStatus(Loc.F("meshTex.auto.found", applied), false);
        }
        else
        {
            ShowAutoFindStatus(Loc.T("meshTex.auto.none"), true);
        }
        ViewportHost.LogDiag($"mesh-tex-autofind-done node={_node.Name} found={applied} candidates={assignments.Count}");
        BuildAll();
    }

    private void ShowAutoFindStatus(string text, bool error)
    {
        _autoFindMessage = text;
        _autoFindError = error;
        if (_autoFindText == null) return;
        _autoFindText.Text = text;
        _autoFindText.Foreground = (Brush)FindResource(error ? "DangerBrush" : "AccentBrush");
        _autoFindText.Visibility = Visibility.Visible;
    }

    /// <summary>One shader override per object: every mesh and material group in this window shares it.</summary>
    private ObjectShaderOverride? GetObjectShader(ModelScene scene, int meshIndex, bool create)
    {
        foreach (int mi in _meshIndices)
        {
            if (scene.MeshShaderOverrides.TryGetValue(mi, out var shared))
            {
                foreach (int other in _meshIndices)
                    scene.MeshShaderOverrides[other] = shared;
                return shared;
            }
        }
        if (!create) return null;
        var cfg = new ObjectShaderOverride();
        CopyGlobalShaderTo(cfg);
        foreach (int mi in _meshIndices) scene.MeshShaderOverrides[mi] = cfg;
        return cfg;
    }

    private void CopyGlobalShaderTo(ObjectShaderOverride o)
    {
        var s = _sceneSettings;
        o.ShadingMode = s.ShadingMode;
        o.ShadowStrength = s.ShadowStrength;
        o.NormalStrength = s.NormalStrength;
        o.SpecularScale = s.SpecularScale;
        o.ParallaxEnabled = s.ParallaxEnabled;
        o.ParallaxDepth = s.ParallaxDepth;
        o.ParallaxMinLayers = s.ParallaxMinLayers;
        o.ParallaxMaxLayers = s.ParallaxMaxLayers;
        o.TessellationEnabled = s.TessellationEnabled;
        o.TessellationLevel = s.TessellationLevel;
        o.TessellationHeight = s.TessellationHeight;
        o.ToonCutoff = s.ToonCutoff;
        o.ToonSoftness = s.ToonSoftness;
        o.ToonShadow = s.ToonShadow;
        o.ToonRim = s.ToonRim;
        o.ToonRimPower = s.ToonRimPower;
        o.ToonRimLightingMix = s.ToonRimLightingMix;
        o.ToonRimColor = s.ToonRimColor;
        o.ToonLightMix = s.ToonLightMix;
        o.EmissiveBoost = s.EmissiveBoost;
        o.ToonShadeColor = s.ToonShadeColor;
        o.ToonHighlight = s.ToonHighlight;
        o.ToonHighlightSize = s.ToonHighlightSize;
        o.ToonHighlightSharpness = s.ToonHighlightSharpness;
        o.ToonHighlightColor = s.ToonHighlightColor;
        o.OutlineWidth = s.OutlineWidth;
        o.OutlineColor = s.OutlineColor;
        o.AnimeTextureBrightness = s.AnimeTextureBrightness;
        o.AnimeShadowSoftness = s.AnimeShadowSoftness;
        o.AnimeReceiveShadow = s.AnimeReceiveShadow;
        o.ShadowEdge = s.ShadowEdge;
        o.ShadowEdgeIntensity = s.ShadowEdgeIntensity;
        o.ShadowEdgeWidth = s.ShadowEdgeWidth;
        o.ShadowEdgeColor = s.ShadowEdgeColor;
        o.ThreeShade = s.ThreeShade;
        o.SecondShadeThreshold = s.SecondShadeThreshold;
        o.SecondShadeColor = s.SecondShadeColor;
        o.SecondShadeSmooth = s.SecondShadeSmooth;
        o.SoftGradient = s.SoftGradient;
        o.SoftGradientColor = s.SoftGradientColor;
        o.SoftGradientIntensity = s.SoftGradientIntensity;
        o.SoftGradientRange = s.SoftGradientRange;
        o.HairHighlightValue = s.HairHighlightValue;
        o.HairColor = s.HairColor;
        o.AnimeEmissiveColor = s.AnimeEmissiveColor;
        o.AnimeEmissiveIntensity = s.AnimeEmissiveIntensity;
        o.MetalIntensity = s.MetalIntensity;
        o.SoftLight = s.SoftLight;
        o.SoftLightHighlight = s.SoftLightHighlight;
        o.AnimeRimUseLightColor = s.AnimeRimUseLightColor;
        o.AnimeAlphaValue = s.AnimeAlphaValue;
        o.MatCapEnabled = s.MatCapEnabled;
        o.MatCapIntensity = s.MatCapIntensity;
                        o.MatCapHue = s.MatCapHue;
                o.MatCapRotationDeg = s.MatCapRotationDeg;
                o.MatCapMultiply = s.MatCapMultiply;
        o.MatCapShadowFade = s.MatCapShadowFade;
        o.MatCapColor = s.MatCapColor;
        o.Halftone = s.Halftone;
        o.PatternType = s.PatternType;
        o.PatternApply = s.PatternApply;
        o.PatternSource = s.PatternSource;
        o.PatternSpace = s.PatternSpace;
        o.PatternDensity = s.PatternDensity;
        o.PatternMinPx = s.PatternMinPx;
        o.PatternScreenCells = s.PatternScreenCells;
        o.PatternRefDistance = s.PatternRefDistance;
        o.PatternDistanceScale = s.PatternDistanceScale;
        o.PatternAngle = s.PatternAngle;
        o.PatternRangeStart = s.PatternRangeStart;
        o.PatternRangeEnd = s.PatternRangeEnd;
        o.PatternSoftness = s.PatternSoftness;
        o.PatternColor = s.PatternColor;
        o.PatternStrength = s.PatternStrength;
        o.FaceMode = s.FaceMode;
        o.FaceShadowUVScale = s.FaceShadowUVScale;
        o.FaceShadowUVOffsetX = s.FaceShadowUVOffsetX;
        o.FaceShadowUVOffsetY = s.FaceShadowUVOffsetY;
        o.FlipUvFace = s.FlipUvFace;
        o.Indicator = s.Indicator;
        o.IndicatorStrength = s.IndicatorStrength;
        o.IndicatorColor = s.IndicatorColor;
        o.IndicatorFresnelPower = s.IndicatorFresnelPower;
        o.Upgrade = s.Upgrade;
        o.UpgradeActive = s.UpgradeActive;
        o.UpgradeColor = s.UpgradeColor;
        o.UpgradeIntensity = s.UpgradeIntensity;
        o.UpgradeMinBrightness = s.UpgradeMinBrightness;
    }

    private void NotifyObjectShader(string log)
    {
        _onObjectShaderChanged();
        ViewportHost.LogDiag(log);
    }

    private StackPanel ShaderTargetPanel => _activeShaderGroup?.Body ?? RowsPanel;

    private void AddObjectShaderSection(string key, bool collapsible = false)
    {
        if (collapsible)
        {
            bool expanded = !_collapsedShaderGroups.TryGetValue(key, out bool saved) || saved;
            var section = new CollapsibleSection(Loc.T(key), expanded, "MeshTexGroup_" + key.Replace(".", "_"));
            section.ExpandedChanged += (_, _) => _collapsedShaderGroups[key] = section.IsExpanded;
            _activeShaderGroup = section;
            RowsPanel.Children.Add(section);
            return;
        }
        _activeShaderGroup = null;
        RowsPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key).ToUpper(Loc.Culture),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            Margin = new Thickness(0, 10, 0, 7)
        });
    }

    private int EffectiveShadingMode(ModelScene scene, int meshIndex)
    {
        int nodeIndex = meshIndex >= 0 && meshIndex < scene.Meshes.Count ? scene.Meshes[meshIndex].NodeIndex : -1;
        var cfg = scene.ResolveObjectShaderOverride(meshIndex, nodeIndex);
        if (cfg != null && cfg.Enabled) return cfg.ShadingMode;
        return scene.ResolveShadingOverride(meshIndex, nodeIndex) ?? _sceneSettings.ShadingMode;
    }

    private void BuildShaderRows(ModelScene scene, int meshIndex)
    {
        var cfg = GetObjectShader(scene, meshIndex, false);
        bool enabled = cfg != null && cfg.Enabled;
        var global = _sceneSettings;
        int mode = enabled && cfg != null ? cfg.ShadingMode : global.ShadingMode;
        _activeShaderGroup = null;

        double V(Func<SceneSettings, double> g, Func<ObjectShaderOverride, double> c) => enabled && cfg != null ? c(cfg) : g(global);
        bool B(Func<SceneSettings, bool> g, Func<ObjectShaderOverride, bool> c) => enabled && cfg != null ? c(cfg) : g(global);
        int I(Func<SceneSettings, int> g, Func<ObjectShaderOverride, int> c) => enabled && cfg != null ? c(cfg) : g(global);
        Vector3 C(Func<SceneSettings, Vector3> g, Func<ObjectShaderOverride, Vector3> c) => enabled && cfg != null ? c(cfg) : g(global);

        AddObjectShaderSection("meshTex.shader.header");
        string overrideTip = Loc.Tip("meshTex.shader.override");
        var overrideCheck = new CheckBox
        {
            Content = new TextBlock { Text = Loc.T("meshTex.shader.override"), FontSize = 12, Foreground = (Brush)FindResource("TextBrush"), ToolTip = overrideTip },
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = enabled,
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = overrideTip
        };
        AutomationProperties.SetAutomationId(overrideCheck, "MeshTexShaderOverride");
        overrideCheck.Click += (_, _) =>
        {
            var c = GetObjectShader(scene, meshIndex, true);
            if (c == null) return;
            c.Enabled = overrideCheck.IsChecked == true;
            NotifyObjectShader($"mesh-tex-shader-override mesh={meshIndex} enabled={c.Enabled}");
            BuildAll();
        };
        RowsPanel.Children.Add(overrideCheck);
        RowsPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("meshTex.shader.hint"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
            Margin = new Thickness(0, 0, 0, 10)
        });

        AddObjectShaderSection("meshTex.shader.mode");
        var modePanel = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        string[] modeIds = { "pbr", "toon", "anime" };
        string[] modeLabels = { "fx.shaders.pbr", "fx.shaders.toon", "fx.shaders.anime" };
        for (int i = 0; i < modeIds.Length; i++)
        {
            int mi = i;
            var toggle = new ToggleButton
            {
                Content = new TextBlock { Text = Loc.T(modeLabels[i]), FontSize = 11.5 },
                Style = (Style)FindResource("SegmentToggle"),
                Padding = new Thickness(4, 6, 4, 6),
                IsChecked = mode == mi,
                IsEnabled = enabled,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                ToolTip = Loc.Tip("meshTex.shader.mode")
            };
            AutomationProperties.SetAutomationId(toggle, "MeshTexShaderMode_" + modeIds[i]);
            toggle.Click += (_, _) =>
            {
                var c = GetObjectShader(scene, meshIndex, true);
                if (c == null) return;
                c.Enabled = true;
                c.ShadingMode = mi;
                NotifyObjectShader($"mesh-tex-shader mode={modeIds[mi]} mesh={meshIndex}");
                BuildAll();
            };
            modePanel.Children.Add(toggle);
        }
        RowsPanel.Children.Add(modePanel);

        bool stylized = mode == 1 || mode == 2;
        bool anime = mode == 2;

        AddObjectShaderSection("fx.shaders.section.common", anime);
        AddObjectShaderSlider(meshIndex, "fx.shaders.shadowstrength", "shadowstrength", 0, 1,
            V(g => g.ShadowStrength, c => c.ShadowStrength), "0.00", enabled, (c, v) => c.ShadowStrength = (float)v);
        AddObjectShaderSlider(meshIndex, "fx.shaders.normalstrength", "normalstrength", 0, 2,
            V(g => g.NormalStrength, c => c.NormalStrength), "0.00", enabled, (c, v) => c.NormalStrength = (float)v);

        if (!stylized)
        {
            AddObjectShaderSection("fx.shaders.section.pbr");
            AddObjectShaderSlider(meshIndex, "fx.shaders.specular", "specular", 0, 2,
                V(g => g.SpecularScale, c => c.SpecularScale), "0.00", enabled, (c, v) => c.SpecularScale = (float)v);
            AddObjectShaderSlider(meshIndex, "fx.shaders.emissive", "emissive", 0, 8,
                V(g => g.EmissiveBoost, c => c.EmissiveBoost), "0.00", enabled, (c, v) => c.EmissiveBoost = (float)v);
            AddObjectShaderCheck(meshIndex, "fx.shaders.parallax.enabled", "parallax",
                B(g => g.ParallaxEnabled, c => c.ParallaxEnabled), enabled,
                (c, v) => { c.ParallaxEnabled = v; if (v) c.TessellationEnabled = false; }, true);
            if (B(g => g.ParallaxEnabled, c => c.ParallaxEnabled))
            {
                AddObjectShaderSlider(meshIndex, "fx.shaders.parallax.depth", "parallaxdepth", 0, 0.3,
                    V(g => g.ParallaxDepth, c => c.ParallaxDepth), "0.00", enabled, (c, v) => c.ParallaxDepth = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.parallax.minlayers", "parallaxminlayers", 1, 64,
                    V(g => g.ParallaxMinLayers, c => c.ParallaxMinLayers), "0", enabled, (c, v) => c.ParallaxMinLayers = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.parallax.maxlayers", "parallaxmaxlayers", 1, 128,
                    V(g => g.ParallaxMaxLayers, c => c.ParallaxMaxLayers), "0", enabled, (c, v) => c.ParallaxMaxLayers = (float)v);
            }
            AddObjectShaderCheck(meshIndex, "fx.shaders.tessellation.enabled", "tessellation",
                B(g => g.TessellationEnabled, c => c.TessellationEnabled), enabled,
                (c, v) => { c.TessellationEnabled = v; if (v) c.ParallaxEnabled = false; }, true);
            if (B(g => g.TessellationEnabled, c => c.TessellationEnabled))
            {
                AddObjectShaderSlider(meshIndex, "fx.shaders.tessellation.level", "tesslevel", 1, 6,
                    V(g => g.TessellationLevel, c => c.TessellationLevel), "0", enabled, (c, v) => c.TessellationLevel = (int)Math.Round(v));
                AddObjectShaderSlider(meshIndex, "fx.shaders.tessellation.height", "tessheight", 0, 0.5,
                    V(g => g.TessellationHeight, c => c.TessellationHeight), "0.00", enabled, (c, v) => c.TessellationHeight = (float)v);
            }
        }
        else
        {
            AddObjectShaderSection("fx.shaders.section.toon", anime);
            AddObjectShaderSlider(meshIndex, "insp.model.tweaks.cutoff", "cutoff", -0.5, 0.5,
                V(g => g.ToonCutoff, c => c.ToonCutoff), "+0.00;-0.00;0.00", enabled, (c, v) => c.ToonCutoff = (float)v);
            AddObjectShaderSlider(meshIndex, "insp.model.tweaks.softness", "softness", 0, 1,
                V(g => g.ToonSoftness, c => c.ToonSoftness), "0.00", enabled, (c, v) => c.ToonSoftness = (float)v);
            AddObjectShaderSlider(meshIndex, "insp.model.tweaks.shadow", "shadow", 0, 1.5,
                V(g => g.ToonShadow, c => c.ToonShadow), "0.00", enabled, (c, v) => c.ToonShadow = (float)v);
            AddObjectShaderSlider(meshIndex, "insp.model.tweaks.rim", "rim", 0, 2,
                V(g => g.ToonRim, c => c.ToonRim), "0.00", enabled, (c, v) => c.ToonRim = (float)v);
            AddObjectShaderSlider(meshIndex, "fx.shaders.rimpower", "rimpower", 1, 12,
                V(g => g.ToonRimPower, c => c.ToonRimPower), "0.0", enabled, (c, v) => c.ToonRimPower = (float)v);
            AddObjectShaderSlider(meshIndex, "fx.shaders.rimmix", "rimmix", 0, 1,
                V(g => g.ToonRimLightingMix, c => c.ToonRimLightingMix), "0.00", enabled, (c, v) => c.ToonRimLightingMix = (float)v);
            if (anime)
                AddObjectShaderColor(meshIndex, "fx.shaders.rimcolor", "rimcolor", RimPalette,
                    C(g => g.ToonRimColor, c => c.ToonRimColor), enabled, (c, v) => c.ToonRimColor = v);
            AddObjectShaderSlider(meshIndex, "fx.shaders.lightmix", "lightmix", 0, 1,
                V(g => g.ToonLightMix, c => c.ToonLightMix), "0.00", enabled, (c, v) => c.ToonLightMix = (float)v);
            if (anime)
            {
                AddObjectShaderSlider(meshIndex, "fx.shaders.highlight", "highlight", 0, 2,
                    V(g => g.ToonHighlight, c => c.ToonHighlight), "0.00", enabled, (c, v) => c.ToonHighlight = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.highlightsize", "highlightsize", 0, 1,
                    V(g => g.ToonHighlightSize, c => c.ToonHighlightSize), "0.00", enabled, (c, v) => c.ToonHighlightSize = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.highlightsharp", "highlightsharp", 2, 128,
                    V(g => g.ToonHighlightSharpness, c => c.ToonHighlightSharpness), "0", enabled, (c, v) => c.ToonHighlightSharpness = (float)v);
                AddObjectShaderColor(meshIndex, "fx.shaders.highlightcolor", "highlightcolor", HighlightPalette,
                    C(g => g.ToonHighlightColor, c => c.ToonHighlightColor), enabled, (c, v) => c.ToonHighlightColor = v);
            }
            AddObjectShaderSlider(meshIndex, "fx.shaders.emissive", "emissive", 0, 8,
                V(g => g.EmissiveBoost, c => c.EmissiveBoost), "0.00", enabled, (c, v) => c.EmissiveBoost = (float)v);
            AddObjectShaderColor(meshIndex, "fx.shaders.shadecolor", "shadecolor", ShadePalette,
                C(g => g.ToonShadeColor, c => c.ToonShadeColor), enabled, (c, v) => c.ToonShadeColor = v);

            if (anime)
            {
                AddObjectShaderSlider(meshIndex, "insp.model.tweaks.outline.width", "outlinewidth", 0, 0.5,
                    V(g => g.OutlineWidth, c => c.OutlineWidth), "0.00", enabled, (c, v) => c.OutlineWidth = (float)v);
                AddObjectShaderColor(meshIndex, "insp.model.tweaks.outline.color", "outlinecolor", OutlinePalette,
                    C(g => g.OutlineColor, c => c.OutlineColor), enabled, (c, v) => c.OutlineColor = v);

                AddObjectShaderSection("fx.shaders.section.anime", true);
                AddObjectShaderSlider(meshIndex, "fx.shaders.animetexbright", "texbright", 0, 3,
                    V(g => g.AnimeTextureBrightness, c => c.AnimeTextureBrightness), "0.00", enabled, (c, v) => c.AnimeTextureBrightness = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.shadowsoftness", "shadowsoftness", 0, 1,
                    V(g => g.AnimeShadowSoftness, c => c.AnimeShadowSoftness), "0.00", enabled, (c, v) => c.AnimeShadowSoftness = (float)v);
                AddObjectShaderCheck(meshIndex, "fx.shaders.receiveshadow", "receiveshadow",
                    B(g => g.AnimeReceiveShadow, c => c.AnimeReceiveShadow), enabled, (c, v) => c.AnimeReceiveShadow = v);
                AddObjectShaderCheck(meshIndex, "fx.shaders.shadowedge", "shadowedge",
                    B(g => g.ShadowEdge, c => c.ShadowEdge), enabled, (c, v) => c.ShadowEdge = v, true);
                if (B(g => g.ShadowEdge, c => c.ShadowEdge))
                {
                    AddObjectShaderSlider(meshIndex, "fx.shaders.shadowedge.intensity", "shadowedgeintensity", 0, 2,
                        V(g => g.ShadowEdgeIntensity, c => c.ShadowEdgeIntensity), "0.00", enabled, (c, v) => c.ShadowEdgeIntensity = (float)v);
                    AddObjectShaderSlider(meshIndex, "fx.shaders.shadowedge.width", "shadowedgewidth", 0, 4,
                        V(g => g.ShadowEdgeWidth, c => c.ShadowEdgeWidth), "0.00", enabled, (c, v) => c.ShadowEdgeWidth = (float)v);
                    AddObjectShaderColor(meshIndex, "fx.shaders.shadowedge.color", "shadowedgecolor", RimPalette,
                        C(g => g.ShadowEdgeColor, c => c.ShadowEdgeColor), enabled, (c, v) => c.ShadowEdgeColor = v);
                }
                AddObjectShaderCheck(meshIndex, "fx.shaders.threeshade", "threeshade",
                    B(g => g.ThreeShade, c => c.ThreeShade), enabled, (c, v) => c.ThreeShade = v, true);
                if (B(g => g.ThreeShade, c => c.ThreeShade))
                {
                    AddObjectShaderSlider(meshIndex, "fx.shaders.secondshade", "secondshade", -1, 1,
                        V(g => g.SecondShadeThreshold, c => c.SecondShadeThreshold), "0.00", enabled, (c, v) => c.SecondShadeThreshold = (float)v);
                    AddObjectShaderSlider(meshIndex, "fx.shaders.secondshade.smooth", "secondshadesmooth", 0, 1,
                        V(g => g.SecondShadeSmooth, c => c.SecondShadeSmooth), "0.00", enabled, (c, v) => c.SecondShadeSmooth = (float)v);
                    AddObjectShaderColor(meshIndex, "fx.shaders.secondshade.color", "secondshadecolor", ShadePalette,
                        C(g => g.SecondShadeColor, c => c.SecondShadeColor), enabled, (c, v) => c.SecondShadeColor = v);
                }
                AddObjectShaderCheck(meshIndex, "fx.shaders.softgradient", "softgradient",
                    B(g => g.SoftGradient, c => c.SoftGradient), enabled, (c, v) => c.SoftGradient = v, true);
                if (B(g => g.SoftGradient, c => c.SoftGradient))
                {
                    AddObjectShaderSlider(meshIndex, "fx.shaders.softgradient.intensity", "softgradientintensity", 0, 3,
                        V(g => g.SoftGradientIntensity, c => c.SoftGradientIntensity), "0.00", enabled, (c, v) => c.SoftGradientIntensity = (float)v);
                    AddObjectShaderSlider(meshIndex, "fx.shaders.softgradient.range", "softgradientrange", 0, 3,
                        V(g => g.SoftGradientRange, c => c.SoftGradientRange), "0.00", enabled, (c, v) => c.SoftGradientRange = (float)v);
                    AddObjectShaderColor(meshIndex, "fx.shaders.softgradient.color", "softgradientcolor", ShadePalette,
                        C(g => g.SoftGradientColor, c => c.SoftGradientColor), enabled, (c, v) => c.SoftGradientColor = v);
                }
                AddObjectShaderSlider(meshIndex, "fx.shaders.hairhighlight", "hairhighlight", 0, 1,
                    V(g => g.HairHighlightValue, c => c.HairHighlightValue), "0.00", enabled, (c, v) => c.HairHighlightValue = (float)v);
                AddObjectShaderColor(meshIndex, "fx.shaders.haircolor", "haircolor", HighlightPalette,
                    C(g => g.HairColor, c => c.HairColor), enabled, (c, v) => c.HairColor = v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.animeemissive", "animeemissive", 0, 4,
                    V(g => g.AnimeEmissiveIntensity, c => c.AnimeEmissiveIntensity), "0.00", enabled, (c, v) => c.AnimeEmissiveIntensity = (float)v);
                AddObjectShaderColor(meshIndex, "fx.shaders.animeemissive.color", "animeemissivecolor", HighlightPalette,
                    C(g => g.AnimeEmissiveColor, c => c.AnimeEmissiveColor), enabled, (c, v) => c.AnimeEmissiveColor = v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.metalintensity", "metalintensity", 0, 2,
                    V(g => g.MetalIntensity, c => c.MetalIntensity), "0.00", enabled, (c, v) => c.MetalIntensity = (float)v);
                AddObjectShaderCheck(meshIndex, "fx.shaders.softlight", "softlight",
                    B(g => g.SoftLight, c => c.SoftLight), enabled, (c, v) => c.SoftLight = v, true);
                if (B(g => g.SoftLight, c => c.SoftLight))
                    AddObjectShaderSlider(meshIndex, "fx.shaders.softlight.highlight", "softlighthighlight", 0, 1,
                        V(g => g.SoftLightHighlight, c => c.SoftLightHighlight), "0.00", enabled, (c, v) => c.SoftLightHighlight = (float)v);
                AddObjectShaderCheck(meshIndex, "fx.shaders.rimlightcolor", "rimlightcolor",
                    B(g => g.AnimeRimUseLightColor, c => c.AnimeRimUseLightColor), enabled, (c, v) => c.AnimeRimUseLightColor = v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.animealpha", "animealpha", 0, 1,
                    V(g => g.AnimeAlphaValue, c => c.AnimeAlphaValue), "0.00", enabled, (c, v) => c.AnimeAlphaValue = (float)v);

                AddObjectShaderSection("fx.shaders.section.face", true);
                AddObjectShaderCheck(meshIndex, "fx.shaders.face.mode", "facemode",
                    B(g => g.FaceMode, c => c.FaceMode), enabled, (c, v) => c.FaceMode = v, true);
                if (B(g => g.FaceMode, c => c.FaceMode))
                {
                    AddObjectShaderSlider(meshIndex, "fx.shaders.face.uvscale", "faceuvscale", 0.1, 4,
                        V(g => g.FaceShadowUVScale, c => c.FaceShadowUVScale), "0.00", enabled, (c, v) => c.FaceShadowUVScale = (float)v);
                    AddObjectShaderSlider(meshIndex, "fx.shaders.face.offsetx", "faceoffsetx", -2, 2,
                        V(g => g.FaceShadowUVOffsetX, c => c.FaceShadowUVOffsetX), "0.00", enabled, (c, v) => c.FaceShadowUVOffsetX = (float)v);
                    AddObjectShaderSlider(meshIndex, "fx.shaders.face.offsety", "faceoffsety", -2, 2,
                        V(g => g.FaceShadowUVOffsetY, c => c.FaceShadowUVOffsetY), "0.00", enabled, (c, v) => c.FaceShadowUVOffsetY = (float)v);
                    AddObjectShaderCheck(meshIndex, "fx.shaders.face.flip", "faceflip",
                        B(g => g.FlipUvFace, c => c.FlipUvFace), enabled, (c, v) => c.FlipUvFace = v);
                }

            }

            // MatCap works in both Toon and Anime (stylized) shading.
            AddObjectShaderSection("fx.shaders.section.matcap", true);
            AddObjectShaderCheck(meshIndex, "fx.shaders.matcap.enabled", "matcap",
                B(g => g.MatCapEnabled, c => c.MatCapEnabled), enabled, (c, v) => c.MatCapEnabled = v, true);
            if (B(g => g.MatCapEnabled, c => c.MatCapEnabled))
            {
                AddObjectShaderSlider(meshIndex, "fx.shaders.matcap.intensity", "matcapintensity", 0, 3,
                    V(g => g.MatCapIntensity, c => c.MatCapIntensity), "0.00", enabled, (c, v) => c.MatCapIntensity = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.matcap.hue", "matcaphue", 0, 1,
                    V(g => g.MatCapHue, c => c.MatCapHue), "0.00", enabled, (c, v) => c.MatCapHue = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.matcap.rotation", "matcaprotation", 0, 360,
                    V(g => g.MatCapRotationDeg, c => c.MatCapRotationDeg), "0", enabled, (c, v) => c.MatCapRotationDeg = (float)v);
                AddObjectShaderSlider(meshIndex, "fx.shaders.matcap.shadowfade", "matcapshadowfade", 0, 1,
                    V(g => g.MatCapShadowFade, c => c.MatCapShadowFade), "0.00", enabled, (c, v) => c.MatCapShadowFade = (float)v);
                AddObjectShaderCheck(meshIndex, "fx.shaders.matcap.multiply", "matcapmultiply",
                    B(g => g.MatCapMultiply, c => c.MatCapMultiply), enabled, (c, v) => c.MatCapMultiply = v);
                AddObjectShaderColor(meshIndex, "fx.shaders.matcap.color", "matcapcolor", RimPalette,
                    C(g => g.MatCapColor, c => c.MatCapColor), enabled, (c, v) => c.MatCapColor = v);
            }
        }

        _activeShaderGroup = null;
        var reset = new Button
        {
            Content = new TextBlock { Text = Loc.T("meshTex.shader.reset"), FontSize = 12 },
            Style = (Style)FindResource("SecondaryButton"),
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 7, 12, 7),
            IsEnabled = enabled
        };
        AutomationProperties.SetAutomationId(reset, "MeshTexShaderReset");
        reset.Click += (_, _) =>
        {
            foreach (int mi in _meshIndices.ToList())
                scene.MeshShaderOverrides.Remove(mi);
            NotifyObjectShader($"mesh-tex-shader reset object meshes={_meshIndices.Count}");
            BuildAll();
        };
        RowsPanel.Children.Add(reset);
    }

    private void AddObjectShaderCheck(int meshIndex, string labelKey, string logName,
        bool value, bool enabled, Action<ObjectShaderOverride, bool> set, bool rebuild = false)
    {
        string tip = Loc.Tip(labelKey);
        var check = new CheckBox
        {
            Content = new TextBlock { Text = Loc.T(labelKey), FontSize = 12, Foreground = (Brush)FindResource("TextBrush"), ToolTip = tip },
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = value,
            IsEnabled = enabled,
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = tip
        };
        AutomationProperties.SetAutomationId(check, "MeshTexShaderCheck_" + logName);
        check.Click += (_, _) =>
        {
            if (!enabled) return;
            var scene = Scene;
            if (scene == null) return;
            var c = GetObjectShader(scene, meshIndex, true);
            if (c == null) return;
            bool v = check.IsChecked == true;
            c.Enabled = true;
            set(c, v);
            NotifyObjectShader($"mesh-tex-shader {logName}={v} mesh={meshIndex}");
            if (rebuild) BuildAll();
        };
        ShaderTargetPanel.Children.Add(check);
    }

    private void AddObjectShaderSegment(int meshIndex, string labelKey, string logName,
        (int Value, string LabelKey)[] options, int current, bool enabled, Action<ObjectShaderOverride, int> set)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string tip = Loc.Tip(labelKey);
        grid.Children.Add(new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = tip
        });
        var panel = new UniformGrid { Columns = options.Length };
        Grid.SetColumn(panel, 1);
        var toggles = new List<(ToggleButton Button, int Value)>();
        for (int i = 0; i < options.Length; i++)
        {
            var opt = options[i];
            var toggle = new ToggleButton
            {
                Content = new TextBlock { Text = Loc.T(opt.LabelKey), FontSize = 11 },
                Style = (Style)FindResource("SegmentToggle"),
                Padding = new Thickness(3, 5, 3, 5),
                IsChecked = current == opt.Value,
                IsEnabled = enabled,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                ToolTip = tip
            };
            AutomationProperties.SetAutomationId(toggle, $"MeshTexShaderSeg_{logName}_{opt.Value}");
            toggle.Click += (_, _) =>
            {
                if (!enabled) return;
                foreach (var t in toggles) t.Button.IsChecked = t.Value == opt.Value;
                var scene = Scene;
                if (scene == null) return;
                var c = GetObjectShader(scene, meshIndex, true);
                if (c == null) return;
                c.Enabled = true;
                set(c, opt.Value);
                NotifyObjectShader($"mesh-tex-shader {logName}={opt.Value} mesh={meshIndex}");
            };
            toggles.Add((toggle, opt.Value));
            panel.Children.Add(toggle);
        }
        grid.Children.Add(panel);
        ShaderTargetPanel.Children.Add(grid);
    }

    private void AddObjectShaderSlider(int meshIndex, string labelKey, string logName, double min, double max,
        double value, string format, bool enabled, Action<ObjectShaderOverride, double> set)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        string tip = Loc.Tip(labelKey);
        grid.Children.Add(new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = tip
        });
        var slider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            IsEnabled = enabled,
            ToolTip = tip
        };
        AutomationProperties.SetAutomationId(slider, "MeshTexShader_" + logName);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        var valueBox = NumericField.CreateForSlider(slider, format, enabled, "MeshTexShaderValue_" + logName, tip);
        Grid.SetColumn(valueBox, 2);
        grid.Children.Add(valueBox);
        slider.ValueChanged += (_, e) =>
        {
            if (!enabled) return;
            var scene = Scene;
            if (scene == null) return;
            var c = GetObjectShader(scene, meshIndex, true);
            if (c == null) return;
            set(c, e.NewValue);
            _onObjectShaderChanged();
            ViewportHost.LogDiag($"mesh-tex-shader {logName}={e.NewValue:0.####} mesh={meshIndex}");
        };
        ShaderTargetPanel.Children.Add(grid);
    }

    private void AddObjectShaderColor(int meshIndex, string labelKey, string logName, string[] palette,
        Vector3 current, bool enabled, Action<ObjectShaderOverride, Vector3> set)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock
        {
            Text = Loc.T(labelKey),
            Style = (Style)FindResource("SliderLabel"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = Loc.Tip(labelKey)
        });
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Vector3 latest = current;
        void Apply(Vector3 vec, string hex)
        {
            var scene = Scene;
            if (scene == null) return;
            var c = GetObjectShader(scene, meshIndex, true);
            if (c == null) return;
            set(c, vec);
            latest = vec;
            _onObjectShaderChanged();
            ViewportHost.LogDiag($"mesh-tex-shader-color {logName}={hex} mesh={meshIndex}");
        }
        foreach (string hex in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var button = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = new SolidColorBrush(color),
                ToolTip = hex,
                Tag = hex,
                IsEnabled = enabled
            };
            Vector3 vec = ColorUi.ToVector3(color);
            button.Click += (_, _) => Apply(vec, hex);
            panel.Children.Add(button);
        }
        var custom = ColorUi.CreateCustomSwatch(this, () => ColorUi.FromVector3(latest), c => Apply(ColorUi.ToVector3(c), ColorUi.ToHex(c)));
        custom.IsEnabled = enabled;
        panel.Children.Add(custom);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        ShaderTargetPanel.Children.Add(grid);
    }

    private async Task AssignMapFromPath(SlotDef slot, string path, TextBlock nameText, string source, int meshIndex)
    {
        var warnings = new List<string>();
        var decoded = await Task.Run(() => TextureDecoder.TryDecodeFile(path, warnings, slot.LogName == "base"));
        if (decoded == null)
        {
            string reason = warnings.Count > 0 ? " — " + warnings[0] : "";
            ErrorLog.Write($"Could not decode texture '{Path.GetFileName(path)}' (slot {slot.LogName})",
                warnings.Count > 0 ? string.Join(Environment.NewLine, warnings) : "Unknown decode error.");
            nameText.Text = Loc.F("toast.map.failed", Path.GetFileName(path)) + reason;
            nameText.Foreground = (Brush)FindResource("DangerBrush");
            ViewportHost.LogDiag($"mesh-tex-map-failed slot={slot.LogName} file={Path.GetFileName(path)} mesh={meshIndex} warnings={string.Join(";", warnings)}");
            return;
        }
        var c = GetConfig(meshIndex, true);
        if (c == null) return;
        slot.SetCustomMap(c, decoded);
        SetSlotCleared(c, slot.LogName, false);
        _onMapsChanged();
        ViewportHost.LogDiag($"mesh-tex-map slot={slot.LogName} file={Path.GetFileName(path)} size={decoded.Width}x{decoded.Height} node={_node.Name} meshIndex={meshIndex} via={source}");
        BuildRows();
    }

    private static string? FirstDroppedImage(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return null;
        return files.FirstOrDefault(f => File.Exists(f) && ImageExtensions.Contains(Path.GetExtension(f)));
    }

    private void SetCardDropHighlight(Border card, bool active)
    {
        card.BorderBrush = (Brush)FindResource(active ? "AccentBrush" : "BorderSoftBrush");
        card.BorderThickness = new Thickness(active ? 1.5 : 1);
        card.Background = (Brush)FindResource(active ? "PanelHoverBrush" : "PanelAltBrush");
    }

    /// <summary>Small preview of a texture, sampled to 72x72 pixels in BGRA order.</summary>
    private static ImageSource? BuildThumbnail(TextureData? td, int size = 72)
    {
        if (td == null || td.Width <= 0 || td.Height <= 0 || td.Rgba.Length < td.Width * td.Height * 4) return null;
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            int sy = Math.Min(td.Height - 1, (int)((long)y * td.Height / size));
            for (int x = 0; x < size; x++)
            {
                int sx = Math.Min(td.Width - 1, (int)((long)x * td.Width / size));
                int si = (sy * td.Width + sx) * 4;
                int di = (y * size + x) * 4;
                pixels[di + 0] = td.Rgba[si + 2];
                pixels[di + 1] = td.Rgba[si + 1];
                pixels[di + 2] = td.Rgba[si + 0];
                pixels[di + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bmp.Freeze();
        return bmp;
    }
}
