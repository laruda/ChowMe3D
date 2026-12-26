using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme.Linux;

/// <summary>Grouped material editor for Linux: per-material multi-select, copy/paste, maps, shader override and collapse state.</summary>
public sealed class MaterialEditorWindow : Window
{
    private sealed record MaterialClip(MaterialData? Material, MapOverrideConfig? Maps, ObjectShaderOverride? Shader);

    private static MaterialClip? _clipboard;

    private readonly ModelScene _scene;
    private readonly Renderer _renderer;
    private readonly Action _changed;
    private readonly Action _collapsedChanged;
    private readonly StackPanel _body = new() { Spacing = 6 };
    private readonly TextBlock _status = new() { FontSize = 11.5, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), TextWrapping = TextWrapping.Wrap };
    private readonly HashSet<int> _checked = new();
    private List<List<int>> _groups = new();

    public MaterialEditorWindow(ModelScene scene, Renderer renderer, Action changed, int selectedMesh, Action collapsedChanged)
    {
        _scene = scene;
        _renderer = renderer;
        _changed = changed;
        _collapsedChanged = collapsedChanged;
        Title = Loc.T("materials.window.title");
        Width = 620; Height = 800;
        Background = new SolidColorBrush(Color.Parse("#0C0E18"));
        Foreground = new SolidColorBrush(Color.Parse("#E8EAF6"));
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = Loc.T("materials.title"), FontSize = 16, FontWeight = FontWeight.Bold });

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        Button ToolButton(string text, Action click)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 6, 6), FontSize = 12 };
            button.Click += (_, _) => click();
            return button;
        }
        toolbar.Children.Add(ToolButton(Loc.T("materials.selectAll"), ToggleSelectAll));
        toolbar.Children.Add(ToolButton(Loc.T("materials.copy"), CopySelected));
        toolbar.Children.Add(ToolButton(Loc.T("materials.paste"), PasteChecked));
        toolbar.Children.Add(ToolButton(Loc.T("meshTex.collapseAll"), () => SetAllCollapsed(true)));
        toolbar.Children.Add(ToolButton(Loc.T("meshTex.expandAll"), () => SetAllCollapsed(false)));
        panel.Children.Add(toolbar);
        panel.Children.Add(_status);
        panel.Children.Add(new ScrollViewer { Content = _body, Height = 660 });

        BuildGroups();
        if (selectedMesh >= 0 && selectedMesh < scene.Meshes.Count)
        {
            int key = KeyFor(selectedMesh);
            if (GroupsContainKey(key)) _checked.Add(key);
        }
        Content = panel;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        BuildBody();
    }

    private int KeyFor(int meshIndex)
    {
        var mesh = _scene.Meshes[meshIndex];
        int mat = mesh.MaterialIndex;
        return mat >= 0 && mat < _scene.Materials.Count ? mat : -1 - meshIndex;
    }

    private bool GroupsContainKey(int key) => _groups.Any(g => g.Count > 0 && KeyFor(g[0]) == key);

    private static string PersistKey(ModelScene scene, int meshIndex, MaterialData? md)
    {
        if (!string.IsNullOrWhiteSpace(md?.Name)) return md!.Name;
        if (meshIndex >= 0 && meshIndex < scene.Meshes.Count && !string.IsNullOrWhiteSpace(scene.Meshes[meshIndex].Name))
            return scene.Meshes[meshIndex].Name;
        return "material_" + (meshIndex >= 0 && meshIndex < scene.Meshes.Count ? scene.Meshes[meshIndex].MaterialIndex : meshIndex);
    }

    private MaterialData? MaterialForGroup(List<int> group)
    {
        if (group.Count == 0) return null;
        var mesh = _scene.Meshes[group[0]];
        return mesh.MaterialIndex >= 0 && mesh.MaterialIndex < _scene.Materials.Count ? _scene.Materials[mesh.MaterialIndex] : null;
    }

    private string GroupName(List<int> group)
    {
        var md = MaterialForGroup(group);
        if (md != null && !string.IsNullOrWhiteSpace(md.Name)) return md.Name;
        if (group.Count > 0 && group[0] >= 0 && group[0] < _scene.Meshes.Count && !string.IsNullOrWhiteSpace(_scene.Meshes[group[0]].Name))
            return _scene.Meshes[group[0]].Name;
        return group.Count > 0 ? Loc.F("linux.meshName", group[0] + 1) : Loc.T("materials.material");
    }

    private void BuildGroups()
    {
        _groups = new List<List<int>>();
        var byKey = new Dictionary<int, List<int>>();
        for (int mi = 0; mi < _scene.Meshes.Count; mi++)
        {
            int key = KeyFor(mi);
            if (!byKey.TryGetValue(key, out var list)) { list = new List<int>(); byKey[key] = list; _groups.Add(list); }
            list.Add(mi);
        }
        // Drop selections for groups that no longer exist.
        var validKeys = _groups.Where(g => g.Count > 0).Select(g => KeyFor(g[0])).ToHashSet();
        _checked.RemoveWhere(k => !validKeys.Contains(k));
    }

    private void ToggleSelectAll()
    {
        var keys = _groups.Where(g => g.Count > 0).Select(g => KeyFor(g[0])).ToList();
        bool all = keys.Count > 0 && keys.All(k => _checked.Contains(k));
        if (all) _checked.Clear();
        else foreach (int k in keys) _checked.Add(k);
        BuildBody();
    }

    private void SetAllCollapsed(bool collapsed)
    {
        _scene.CollapsedMaterials.Clear();
        if (collapsed)
        {
            foreach (var group in _groups)
            {
                if (group.Count == 0) continue;
                int mi = group[0];
                if (mi < 0 || mi >= _scene.Meshes.Count) continue;
                _scene.CollapsedMaterials.Add(PersistKey(_scene, mi, MaterialForGroup(group)));
            }
        }
        _collapsedChanged();
        BuildBody();
    }

    private void CopySelected()
    {
        if (_groups.Count == 0) return;
        List<int>? source = _groups.FirstOrDefault(g => g.Count > 0 && _checked.Contains(KeyFor(g[0]))) ?? _groups.FirstOrDefault(g => g.Count > 0);
        if (source == null || source.Count == 0) return;
        var md = MaterialForGroup(source)?.Clone();
        MapOverrideConfig? maps = null;
        foreach (int mi in source)
        {
            if (_scene.MeshMaps.TryGetValue(mi, out var cfg) && cfg != null) { maps = cfg.Clone(); break; }
        }
        ObjectShaderOverride? shader = null;
        foreach (int mi in source)
        {
            if (_scene.MeshShaderOverrides.TryGetValue(mi, out var sc) && sc != null) { shader = ObjectClone.Clone(sc); break; }
        }
        _clipboard = new MaterialClip(md, maps ?? new MapOverrideConfig(), shader);
        _status.Text = Loc.F("materials.copied", GroupName(source));
    }

    private void PasteChecked()
    {
        if (_clipboard == null)
        {
            _status.Text = Loc.T("materials.pasteNone");
            return;
        }
        var targets = _groups.Where(g => g.Count > 0 && _checked.Contains(KeyFor(g[0]))).ToList();
        if (targets.Count == 0)
        {
            _status.Text = Loc.T("materials.pasteCheck");
            return;
        }
        foreach (var group in targets)
        {
            var md = MaterialForGroup(group);
            if (md != null && _clipboard.Material != null) CopyMaterialFields(md, _clipboard.Material);
            foreach (int mi in group)
            {
                if (_clipboard.Maps != null) _scene.MeshMaps[mi] = _clipboard.Maps.Clone();
                if (_clipboard.Shader != null) _scene.MeshShaderOverrides[mi] = ObjectClone.Clone(_clipboard.Shader);
            }
        }
        _renderer.ReloadTexturesAndMaterials();
        _renderer.MarkDirty();
        _changed();
        _status.Text = Loc.F("materials.pasted", targets.Count);
        BuildBody();
    }

    private static void CopyMaterialFields(MaterialData dst, MaterialData src)
    {
        dst.Name = src.Name;
        dst.BaseColor = src.BaseColor;
        dst.Emissive = src.Emissive;
        dst.Metallic = src.Metallic;
        dst.Roughness = src.Roughness;
        dst.NormalScale = src.NormalScale;
        dst.OcclusionStrength = src.OcclusionStrength;
        dst.AlphaCutoff = src.AlphaCutoff;
        dst.AlphaMode = src.AlphaMode;
        dst.DoubleSided = src.DoubleSided;
        dst.Unlit = src.Unlit;
        dst.BaseColorTexture = src.BaseColorTexture;
        dst.NormalTexture = src.NormalTexture;
        dst.MetalRoughTexture = src.MetalRoughTexture;
        dst.OcclusionTexture = src.OcclusionTexture;
        dst.EmissiveTexture = src.EmissiveTexture;
        dst.Toon = src.Toon;
        dst.ShadeColor = src.ShadeColor;
        dst.ShadingShift = src.ShadingShift;
        dst.ShadingToony = src.ShadingToony;
        dst.RimColor = src.RimColor;
        dst.RimFresnelPower = src.RimFresnelPower;
        dst.RimLift = src.RimLift;
        dst.RimLightingMix = src.RimLightingMix;
    }

    private void BuildBody()
    {
        BuildGroups();
        _body.Children.Clear();
        if (_groups.Count == 0)
        {
            _body.Children.Add(new TextBlock { Text = Loc.T("materials.none"), Foreground = new SolidColorBrush(Color.Parse("#8E96B8")) });
            return;
        }
        foreach (var group in _groups)
        {
            if (group.Count == 0) continue;
            int mi = group[0];
            int key = KeyFor(mi);
            var md = MaterialForGroup(group);
            string persistKey = PersistKey(_scene, mi, md);
            bool collapsed = _scene.CollapsedMaterials.Contains(persistKey);

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 8, 0, 2) };
            var check = new CheckBox
            {
                IsChecked = _checked.Contains(key),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            ToolTip.SetTip(check, Loc.T("materials.selectTip"));
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) _checked.Add(key);
                else _checked.Remove(key);
            };
            header.Children.Add(check);
            var headerButton = new Button
            {
                Content = Loc.F(collapsed ? "materials.groupCollapsed" : "materials.groupExpanded", GroupName(group), group.Count),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4),
                FontSize = 12.5
            };
            headerButton.Click += (_, _) =>
            {
                if (!_scene.CollapsedMaterials.Remove(persistKey)) _scene.CollapsedMaterials.Add(persistKey);
                _collapsedChanged();
                BuildBody();
            };
            Grid.SetColumn(headerButton, 1);
            header.Children.Add(headerButton);
            _body.Children.Add(header);

            if (collapsed) continue;

            if (md != null) BuildMaterialControls(md, group);
            BuildMapControls(group);
            BuildShaderControls(group);
            _body.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.Parse("#232A44")), Margin = new Thickness(0, 10, 0, 2) });
        }
    }

    private void BuildMaterialControls(MaterialData md, List<int> group)
    {
        _body.Children.Add(new TextBlock { Text = "MATERIAL", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), Margin = new Thickness(0, 4, 0, 2) });
        void ColorRow(string label, Func<Vector4> get, Action<Vector4> set)
        {
            var box = new TextBox { Text = ColorToHex(get()) };
            var apply = new Button { Content = Loc.T("btn.apply"), Padding = new Thickness(10, 4) };
            apply.Click += (_, _) =>
            {
                if (!TryParseHex4(box.Text, out var c)) return;
                set(c);
                _renderer.RefreshObjectShaders();
                _renderer.MarkDirty();
                _changed();
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*,70"), Margin = new Thickness(0, 1) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            Grid.SetColumn(box, 1); row.Children.Add(box);
            Grid.SetColumn(apply, 2); row.Children.Add(apply);
            _body.Children.Add(row);
        }
        ColorRow(Loc.T("materials.baseColor"), () => md.BaseColor, v => md.BaseColor = v);
        ColorRow(Loc.T("materials.emissive"), () => md.Emissive, v => md.Emissive = v);
        void SliderRow(string label, double min, double max, Func<float> get, Action<float> set)
        {
            var val = new TextBlock { Text = get().ToString("0.00", CultureInfo.InvariantCulture), Width = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(get(), (float)min, (float)max) };
            sl.ValueChanged += (_, e) =>
            {
                set((float)e.NewValue);
                val.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
                _renderer.RefreshObjectShaders();
                _renderer.MarkDirty();
                _changed();
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*,48"), Margin = new Thickness(0, 1) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            Grid.SetColumn(sl, 1); row.Children.Add(sl);
            Grid.SetColumn(val, 2); row.Children.Add(val);
            _body.Children.Add(row);
        }
        SliderRow(Loc.T("fx.shaders.maps.metallic"), 0, 1, () => md.Metallic, v => md.Metallic = v);
        SliderRow(Loc.T("meshTex.roughness"), 0, 1, () => md.Roughness, v => md.Roughness = v);
        SliderRow(Loc.T("materials.normalScale"), 0, 3, () => md.NormalScale, v => md.NormalScale = v);
        SliderRow(Loc.T("fx.shaders.maps.ao"), 0, 2, () => md.OcclusionStrength, v => md.OcclusionStrength = v);
        SliderRow(Loc.T("materials.alphaCutoff"), 0, 1, () => md.AlphaCutoff, v => md.AlphaCutoff = v);
        var doubleSided = new CheckBox { Content = Loc.T("materials.doubleSided"), IsChecked = md.DoubleSided };
        doubleSided.IsCheckedChanged += (_, _) => { md.DoubleSided = doubleSided.IsChecked == true; _renderer.MarkDirty(); _changed(); };
        _body.Children.Add(doubleSided);
        var unlit = new CheckBox { Content = Loc.T("materials.unlit"), IsChecked = md.Unlit };
        unlit.IsCheckedChanged += (_, _) => { md.Unlit = unlit.IsChecked == true; _renderer.MarkDirty(); _changed(); };
        _body.Children.Add(unlit);
    }

    private void BuildMapControls(List<int> group)
    {
        _body.Children.Add(new TextBlock { Text = Loc.T("materials.maps"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), Margin = new Thickness(0, 8, 0, 2) });
        var cfg = new MapOverrideConfig();
        foreach (int mi in group)
        {
            if (_scene.MeshMaps.TryGetValue(mi, out var existing) && existing != null) { cfg = existing.Clone(); break; }
        }
        void ApplyMaps()
        {
            foreach (int mi in group) _scene.MeshMaps[mi] = cfg.Clone();
            _renderer.RefreshCustomMaps();
            _renderer.MarkDirty();
            _changed();
        }
        void MapRow(string label, Func<TextureData?> get, Action<TextureData?> set)
        {
            var box = new TextBox { Text = get()?.SourcePath ?? "", Watermark = Loc.T("materials.texPath") };
            var load = new Button { Content = Loc.T("btn.load"), Padding = new Thickness(8, 4) };
            load.Click += (_, _) =>
            {
                string path = (box.Text ?? "").Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
                var decoded = TextureDecoder.TryDecodeFile(path, new List<string>());
                if (decoded == null) return;
                set(decoded);
                box.Text = path;
                ApplyMaps();
            };
            var clear = new Button { Content = Loc.T("meshTex.clear"), Padding = new Thickness(8, 4) };
            clear.Click += (_, _) => { set(null); box.Text = ""; ApplyMaps(); };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*,58,58"), Margin = new Thickness(0, 1) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            Grid.SetColumn(box, 1); row.Children.Add(box);
            Grid.SetColumn(load, 2); row.Children.Add(load);
            Grid.SetColumn(clear, 3); row.Children.Add(clear);
            _body.Children.Add(row);
        }
        MapRow(Loc.T("materials.map.base"), () => cfg.BaseColorMap, v => cfg.BaseColorMap = v);
        MapRow(Loc.T("materials.map.normal"), () => cfg.NormalMap, v => cfg.NormalMap = v);
        MapRow(Loc.T("materials.map.metallic"), () => cfg.MetallicMap, v => cfg.MetallicMap = v);
        MapRow(Loc.T("materials.map.roughness"), () => cfg.RoughnessMap, v => cfg.RoughnessMap = v);
        MapRow(Loc.T("materials.map.emissive"), () => cfg.EmissiveMap, v => cfg.EmissiveMap = v);
        MapRow(Loc.T("materials.map.height"), () => cfg.HeightMap, v => cfg.HeightMap = v);
    }

    private void BuildShaderControls(List<int> group)
    {
        _body.Children.Add(new TextBlock { Text = Loc.T("materials.perObject"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), Margin = new Thickness(0, 8, 0, 2) });
        ObjectShaderOverride shader = new();
        foreach (int mi in group)
        {
            if (_scene.MeshShaderOverrides.TryGetValue(mi, out var existing) && existing != null) { shader = ObjectClone.Clone(existing); break; }
        }
        void ApplyShader()
        {
            foreach (int mi in group) _scene.MeshShaderOverrides[mi] = ObjectClone.Clone(shader);
            _renderer.RefreshObjectShaders();
            _renderer.MarkDirty();
            _changed();
        }
        var overrideCheck = new CheckBox { Content = Loc.T("materials.shaderOverride"), IsChecked = shader.Enabled };
        overrideCheck.IsCheckedChanged += (_, _) => { shader.Enabled = overrideCheck.IsChecked == true; ApplyShader(); };
        _body.Children.Add(overrideCheck);
        var mode = new ComboBox { ItemsSource = new[] { Loc.T("insp.scene.shading.pbr"), Loc.T("insp.scene.shading.toon"), Loc.T("insp.scene.shading.anime") }, SelectedIndex = Math.Clamp(shader.ShadingMode, 0, 2), HorizontalAlignment = HorizontalAlignment.Stretch };
        mode.SelectionChanged += (_, _) => { shader.ShadingMode = Math.Clamp(mode.SelectedIndex, 0, 2); ApplyShader(); };
        _body.Children.Add(mode);
    }

    private static string ColorToHex(Vector4 c) =>
        $"#{ToByte(c.X):X2}{ToByte(c.Y):X2}{ToByte(c.Z):X2}{ToByte(c.W):X2}";
    private static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);

    private static bool TryParseHex4(string? text, out Vector4 color)
    {
        color = Vector4.One;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim().TrimStart('#');
        try
        {
            if (s.Length == 6)
            {
                float r = int.Parse(s[..2], NumberStyles.HexNumber) / 255f;
                float g = int.Parse(s.Substring(2, 2), NumberStyles.HexNumber) / 255f;
                float b = int.Parse(s.Substring(4, 2), NumberStyles.HexNumber) / 255f;
                color = new Vector4(r, g, b, 1f);
                return true;
            }
            if (s.Length == 8)
            {
                float r = int.Parse(s[..2], NumberStyles.HexNumber) / 255f;
                float g = int.Parse(s.Substring(2, 2), NumberStyles.HexNumber) / 255f;
                float b = int.Parse(s.Substring(4, 2), NumberStyles.HexNumber) / 255f;
                float a = int.Parse(s.Substring(6, 2), NumberStyles.HexNumber) / 255f;
                color = new Vector4(r, g, b, a);
                return true;
            }
        }
        catch { }
        return false;
    }
}
