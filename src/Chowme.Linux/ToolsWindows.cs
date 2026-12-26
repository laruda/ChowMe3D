using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Chowme.Core;
using Chowme.Linux.Controls;
using Chowme.Rendering;
using Chowme.Services;

namespace Chowme.Linux;

/// <summary>Editable key bindings for the Linux client (stored in LinuxSettings.Shortcuts).</summary>
public sealed class ShortcutsWindow : Window
{
    private static readonly (string Id, string LabelKey, string Default)[] Defs =
    {
        ("frame", "sc.act.view.fit", "F"),
        ("reset", "sc.act.view.reset", "R"),
        ("grid", "sc.act.tools.grid", "G"),
        ("wire", "sc.act.tools.wire", "W"),
        ("ortho", "sc.act.view.ortho", "O"),
        ("screenshot", "sc.act.file.screenshot", "F12"),
        ("play", "sc.act.anim.playPause", "Space"),
        ("compare", "sc.act.compare.toggle", "C")
    };

    public ShortcutsWindow(Dictionary<string, string> shortcuts, Action<Dictionary<string, string>> save)
    {
        Title = Loc.T("settings.shortcuts.title");
        Width = 420; Height = 430;
        Background = new SolidColorBrush(Color.Parse("#0C0E18"));
        Foreground = new SolidColorBrush(Color.Parse("#E8EAF6"));
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = Loc.T("settings.shortcuts"), FontSize = 16, FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = Loc.T("settings.shortcuts.linuxHint"), FontSize = 11.5, Foreground = new SolidColorBrush(Color.Parse("#8E96B8")), TextWrapping = TextWrapping.Wrap });
        var boxes = new Dictionary<string, TextBox>();
        var warning = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FF8A65")),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        var saveButton = new Button { Content = Loc.T("settings.shortcuts.save"), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(14, 6) };

        void RefreshValidation()
        {
            var entries = boxes.Select(pair => (
                pair.Key,
                Label: Loc.T(Defs.First(d => d.Id == pair.Key).LabelKey),
                Key: (pair.Value.Text ?? "").Trim())).ToList();
            var duplicates = entries
                .Where(e => e.Key.Length > 0)
                .GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToList();
            if (duplicates.Count == 0)
            {
                warning.IsVisible = false;
                saveButton.IsEnabled = true;
                return;
            }
            warning.Text = Loc.F("settings.shortcuts.duplicates", string.Join("; ", duplicates.Select(g =>
                $"{g.Key.ToUpperInvariant()} ({string.Join(", ", g.Select(e => e.Label))})")));
            warning.IsVisible = true;
            saveButton.IsEnabled = false;
        }

        foreach (var def in Defs)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("160,*") };
            row.Children.Add(new TextBlock { Text = Loc.T(def.LabelKey), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            var box = new TextBox
            {
                Text = shortcuts.TryGetValue(def.Id, out var v) && !string.IsNullOrWhiteSpace(v) ? v : def.Default,
                IsReadOnly = true,
                Focusable = true
            };
            ToolTip.SetTip(box, Loc.T("settings.shortcuts.tip"));
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.None || IsModifierKey(e.Key)) return;
                box.Text = e.Key == Key.Return ? "Enter" : e.Key.ToString();
                e.Handled = true;
                RefreshValidation();
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            boxes[def.Id] = box;
            panel.Children.Add(row);
        }
        panel.Children.Add(warning);
        saveButton.Click += (_, _) =>
        {
            var keys = boxes.Values.Select(b => (b.Text ?? "").Trim()).Where(t => t.Length > 0).ToList();
            if (keys.Count != keys.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            {
                RefreshValidation();
                return;
            }
            foreach (var (id, box) in boxes)
            {
                string text = (box.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(text)) shortcuts[id] = text;
            }
            save(shortcuts);
            Close();
        };
        panel.Children.Add(saveButton);
        RefreshValidation();
        Content = panel;
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.CapsLock;
}

/// <summary>Model + renderer statistics window.</summary>
public sealed class StatsWindow : Window
{
    private readonly DispatcherTimer _timer;

    public StatsWindow(Func<string> provider)
    {
        Title = Loc.T("stats.window.title");
        Width = 460; Height = 360;
        Background = new SolidColorBrush(Color.Parse("#0C0E18"));
        Foreground = new SolidColorBrush(Color.Parse("#E8EAF6"));
        var text = new TextBlock
        {
            Text = provider(),
            FontFamily = new FontFamily("Consolas, Menlo, monospace"),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.Parse("#E8EAF6")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16)
        };
        Content = new ScrollViewer { Content = text };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => text.Text = provider();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }
}

/// <summary>Anime/stylized shader effects panel (Linux parity with the WPF Effects window).</summary>
public sealed class EffectsWindow : Window
{
    private readonly SceneSettings _s;
    private readonly Action _changed;
    private readonly StackPanel _content = new() { Spacing = 4 };
    private StackPanel? _target;
    private readonly Button _postTab;
    private readonly Button _shadersTab;
    private string _tab = "post";

    public EffectsWindow(SceneSettings s, Action changed)
    {
        _s = s;
        _changed = changed;
        Title = Loc.T("fx.window.title");
        Width = 500; Height = 760;
        Background = new SolidColorBrush(Color.Parse("#0C0E18"));
        Foreground = new SolidColorBrush(Color.Parse("#E8EAF6"));
        var root = new DockPanel { Margin = new Thickness(16) };
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(new TextBlock { Text = Loc.T("fx.post.effects"), FontSize = 16, FontWeight = FontWeight.Bold });
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _postTab = new Button { Content = Loc.T("fx.tab.post"), Padding = new Thickness(12, 5) };
        _shadersTab = new Button { Content = Loc.T("fx.tab.shaders"), Padding = new Thickness(12, 5) };
        _postTab.Click += (_, _) => { _tab = "post"; Rebuild(); };
        _shadersTab.Click += (_, _) => { _tab = "shaders"; Rebuild(); };
        tabs.Children.Add(_postTab);
        tabs.Children.Add(_shadersTab);
        header.Children.Add(tabs);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(new ScrollViewer { Content = _content, Margin = new Thickness(0, 10, 0, 0) });
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Rebuild();
    }

    private void Rebuild()
    {
        _postTab.Background = new SolidColorBrush(Color.Parse(_tab == "post" ? "#6C55FF" : "#1A1E30"));
        _shadersTab.Background = new SolidColorBrush(Color.Parse(_tab == "shaders" ? "#6C55FF" : "#1A1E30"));
        _content.Children.Clear();
        _target = _content;
        if (_tab == "post") BuildPostTab();
        else BuildShadersTab();
    }

    private StackPanel Target => _target ?? _content;

    private void Section(string title)
    {
        var body = new StackPanel { Spacing = 4 };
        var section = new CollapsibleSection { Title = title, IsExpanded = true, Content = body };
        _content.Children.Add(section);
        _target = body;
    }

    private void Slider(string label, double min, double max, Func<double> get, Action<double> set, string format = "0.00")
    {
        var value = new TextBlock { Text = get().ToString(format, CultureInfo.InvariantCulture), Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(get(), min, max) };
        slider.ValueChanged += (_, e) =>
        {
            set(e.NewValue);
            value.Text = e.NewValue.ToString(format, CultureInfo.InvariantCulture);
            _changed();
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*,56"), Margin = new Thickness(0, 1) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
        Grid.SetColumn(slider, 1); row.Children.Add(slider);
        Grid.SetColumn(value, 2); row.Children.Add(value);
        Target.Children.Add(row);
    }

    private void Check(string label, Func<bool> get, Action<bool> set, bool rebuild = false)
    {
        var check = new CheckBox { Content = label, IsChecked = get() };
        check.IsCheckedChanged += (_, _) =>
        {
            set(check.IsChecked == true);
            _changed();
            if (rebuild) Rebuild();
        };
        Target.Children.Add(check);
    }

    private void Choice(string label, string[] options, Func<int> selected, Action<int> apply, bool rebuild = false)
    {
        var combo = new ComboBox { ItemsSource = options };
        combo.SelectedIndex = Math.Clamp(selected(), 0, options.Length - 1);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0) return;
            apply(combo.SelectedIndex);
            _changed();
            if (rebuild) Rebuild();
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*"), Margin = new Thickness(0, 2) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
        Grid.SetColumn(combo, 1); row.Children.Add(combo);
        Target.Children.Add(row);
    }

    private void ColorRow(string label, Func<Vector3> get, Action<Vector3> set)
    {
        var current = get();
        string Hex(Vector3 v) => $"#{ToByte(v.X):X2}{ToByte(v.Y):X2}{ToByte(v.Z):X2}";
        var box = new TextBox { Text = Hex(current) };
        var apply = new Button { Content = Loc.T("btn.apply"), Padding = new Thickness(10, 3) };
        apply.Click += (_, _) =>
        {
            if (!TryParseHex3(box.Text, out var color)) return;
            set(color);
            _changed();
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*,68"), Margin = new Thickness(0, 2) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
        Grid.SetColumn(box, 1); row.Children.Add(box);
        Grid.SetColumn(apply, 2); row.Children.Add(apply);
        Target.Children.Add(row);
    }

    private void ResetButton(string label, Action reset)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5), Margin = new Thickness(0, 10, 0, 2) };
        button.Click += (_, _) => { reset(); _changed(); Rebuild(); };
        Target.Children.Add(button);
    }

    private void BuildPostTab()
    {
        Section(Loc.T("fx.section.grading"));
        Choice(Loc.T("linux.tonemap"), new[] { Loc.T("insp.scene.tonemap.aces"), Loc.T("insp.scene.tonemap.reinhard"), Loc.T("insp.scene.tonemap.neutral"), Loc.T("insp.scene.tonemap.agx") },
            () => _s.Tonemap switch { "reinhard" => 1, "neutral" => 2, "agx" => 3, _ => 0 },
            i => _s.Tonemap = i switch { 1 => "reinhard", 2 => "neutral", 3 => "agx", _ => "aces" });
        Slider(Loc.T("insp.scene.exposure"), 0.2, 2.5, () => _s.Exposure, v => _s.Exposure = (float)v);
        Slider(Loc.T("insp.scene.contrast"), 0.5, 1.5, () => _s.Contrast, v => _s.Contrast = (float)v);
        Slider(Loc.T("insp.scene.saturation"), 0, 1.5, () => _s.Saturation, v => _s.Saturation = (float)v);
        ResetButton(Loc.T("insp.scene.grading.reset"), () => _s.ResetGrading());

        Section(Loc.T("fx.tab.post"));
        Slider(Loc.T("fx.post.bloom.intensity"), 0, 2, () => _s.BloomIntensity, v => _s.BloomIntensity = (float)v);
        Slider(Loc.T("fx.post.bloom.threshold"), 0.2, 1.5, () => _s.BloomThreshold, v => _s.BloomThreshold = (float)v);
        Slider(Loc.T("fx.post.vignette"), 0, 1, () => _s.Vignette, v => _s.Vignette = (float)v);
        Slider(Loc.T("fx.post.ca"), 0, 0.03, () => _s.ChromaticAberration, v => _s.ChromaticAberration = (float)v, "0.000");
        Slider(Loc.T("fx.post.grain"), 0, 0.5, () => _s.Grain, v => _s.Grain = (float)v);
        Slider(Loc.T("fx.post.sharpen"), 0, 1.5, () => _s.Sharpen, v => _s.Sharpen = (float)v);
        ResetButton(Loc.T("fx.post.reset"), () => _s.ResetPostProcessing());
    }

    private void BuildShadersTab()
    {
        Section(Loc.T("fx.shaders.section.mode"));
        Choice(Loc.T("fx.mode"), new[] { Loc.T("insp.scene.shading.pbr"), Loc.T("insp.scene.shading.toon"), Loc.T("insp.scene.shading.anime") },
            () => _s.Shading switch { "toon" => 1, "anime" => 2, _ => 0 },
            i => _s.Shading = i switch { 1 => "toon", 2 => "anime", _ => "pbr" }, rebuild: true);

        bool stylized = _s.Shading is "toon" or "anime";
        bool anime = _s.Shading == "anime";

        Section(Loc.T("fx.shaders.section.common"));
        Slider(Loc.T("fx.shaders.shadowstrength"), 0, 1, () => _s.ShadowStrength, v => _s.ShadowStrength = (float)v);
        Slider(Loc.T("fx.shaders.normalstrength"), 0, 2, () => _s.NormalStrength, v => _s.NormalStrength = (float)v);

        if (!stylized)
        {
            Section(Loc.T("fx.shaders.section.pbr"));
            Slider(Loc.T("fx.shaders.specularscale"), 0, 2, () => _s.SpecularScale, v => _s.SpecularScale = (float)v);
            Slider(Loc.T("fx.shaders.emissive"), 0, 8, () => _s.EmissiveBoost, v => _s.EmissiveBoost = (float)v);
            Check(Loc.T("fx.shaders.parallax.enabled"), () => _s.ParallaxEnabled, v => { _s.ParallaxEnabled = v; if (v) _s.TessellationEnabled = false; }, rebuild: true);
            if (_s.ParallaxEnabled)
            {
                Slider(Loc.T("fx.shaders.parallax.depth"), 0, 0.3, () => _s.ParallaxDepth, v => _s.ParallaxDepth = (float)v);
                Slider(Loc.T("fx.shaders.parallax.minlayers"), 1, 64, () => _s.ParallaxMinLayers, v => _s.ParallaxMinLayers = (float)v, "0");
                Slider(Loc.T("fx.shaders.parallax.maxlayers"), 1, 128, () => _s.ParallaxMaxLayers, v => _s.ParallaxMaxLayers = (float)v, "0");
            }
            Check(Loc.T("fx.shaders.tessellation.enabled"), () => _s.TessellationEnabled, v => { _s.TessellationEnabled = v; if (v) _s.ParallaxEnabled = false; }, rebuild: true);
            if (_s.TessellationEnabled)
            {
                Slider(Loc.T("fx.shaders.tessellation.level"), 1, 6, () => _s.TessellationLevel, v => _s.TessellationLevel = (int)Math.Round(v), "0");
                Slider(Loc.T("fx.shaders.tessellation.height"), 0, 0.5, () => _s.TessellationHeight, v => _s.TessellationHeight = (float)v);
            }
        }
        else
        {
            Section(Loc.T("fx.shaders.section.toonAnime"));
            Slider(Loc.T("insp.model.tweaks.cutoff"), -0.5, 0.5, () => _s.ToonCutoff, v => _s.ToonCutoff = (float)v, "0.00");
            Slider(Loc.T("insp.model.tweaks.softness"), 0, 1, () => _s.ToonSoftness, v => _s.ToonSoftness = (float)v);
            Slider(Loc.T("insp.model.tweaks.shadow"), 0, 1.5, () => _s.ToonShadow, v => _s.ToonShadow = (float)v);
            Slider(Loc.T("fx.shaders.rim"), 0, 2, () => _s.ToonRim, v => _s.ToonRim = (float)v);
            Slider(Loc.T("fx.shaders.rimpower"), 1, 12, () => _s.ToonRimPower, v => _s.ToonRimPower = (float)v, "0.0");
            Slider(Loc.T("fx.shaders.rimmix"), 0, 1, () => _s.ToonRimLightingMix, v => _s.ToonRimLightingMix = (float)v);
            if (anime) ColorRow(Loc.T("fx.shaders.rimcolor"), () => _s.ToonRimColor, v => _s.ToonRimColor = v);
            Slider(Loc.T("fx.shaders.lightmix"), 0, 1, () => _s.ToonLightMix, v => _s.ToonLightMix = (float)v);
            if (anime)
            {
                Slider(Loc.T("fx.shaders.highlight"), 0, 2, () => _s.ToonHighlight, v => _s.ToonHighlight = (float)v);
                Slider(Loc.T("fx.shaders.highlightsize"), 0, 1, () => _s.ToonHighlightSize, v => _s.ToonHighlightSize = (float)v);
                Slider(Loc.T("fx.shaders.highlightsharp"), 2, 128, () => _s.ToonHighlightSharpness, v => _s.ToonHighlightSharpness = (float)v, "0");
                ColorRow(Loc.T("fx.shaders.highlightcolor"), () => _s.ToonHighlightColor, v => _s.ToonHighlightColor = v);
            }
            Slider(Loc.T("fx.shaders.emissive"), 0, 8, () => _s.EmissiveBoost, v => _s.EmissiveBoost = (float)v);
            ColorRow(Loc.T("fx.shaders.shadecolor"), () => _s.ToonShadeColor, v => _s.ToonShadeColor = v);
            if (anime)
            {
                Slider(Loc.T("insp.model.tweaks.outline.width"), 0, 0.5, () => _s.OutlineWidth, v => _s.OutlineWidth = (float)v);
                ColorRow(Loc.T("insp.model.tweaks.outline.color"), () => _s.OutlineColor, v => _s.OutlineColor = v);
            }
        }

        if (anime)
        {
            Section(Loc.T("fx.shaders.section.anime"));
            Slider(Loc.T("fx.shaders.animetexbright"), 0, 3, () => _s.AnimeTextureBrightness, v => _s.AnimeTextureBrightness = (float)v);
            Slider(Loc.T("fx.shaders.shadowsoftness"), 0, 1, () => _s.AnimeShadowSoftness, v => _s.AnimeShadowSoftness = (float)v);
            Check(Loc.T("fx.shaders.receiveshadow"), () => _s.AnimeReceiveShadow, v => _s.AnimeReceiveShadow = v);
            Check(Loc.T("fx.shaders.shadowedge"), () => _s.ShadowEdge, v => _s.ShadowEdge = v, rebuild: true);
            if (_s.ShadowEdge)
            {
                Slider(Loc.T("fx.shaders.shadowedge.intensity"), 0, 2, () => _s.ShadowEdgeIntensity, v => _s.ShadowEdgeIntensity = (float)v);
                Slider(Loc.T("fx.shaders.shadowedge.width"), 0, 4, () => _s.ShadowEdgeWidth, v => _s.ShadowEdgeWidth = (float)v);
                ColorRow(Loc.T("fx.shaders.shadowedge.color"), () => _s.ShadowEdgeColor, v => _s.ShadowEdgeColor = v);
            }
            Check(Loc.T("fx.shaders.threeshade"), () => _s.ThreeShade, v => _s.ThreeShade = v, rebuild: true);
            if (_s.ThreeShade)
            {
                Slider(Loc.T("fx.shaders.secondshade"), -1, 1, () => _s.SecondShadeThreshold, v => _s.SecondShadeThreshold = (float)v);
                Slider(Loc.T("fx.shaders.secondshade.smooth"), 0, 1, () => _s.SecondShadeSmooth, v => _s.SecondShadeSmooth = (float)v);
                ColorRow(Loc.T("fx.shaders.secondshade.color"), () => _s.SecondShadeColor, v => _s.SecondShadeColor = v);
            }
            Check(Loc.T("fx.shaders.softgradient"), () => _s.SoftGradient, v => _s.SoftGradient = v, rebuild: true);
            if (_s.SoftGradient)
            {
                Slider(Loc.T("fx.shaders.softgradient.intensity"), 0, 3, () => _s.SoftGradientIntensity, v => _s.SoftGradientIntensity = (float)v);
                Slider(Loc.T("fx.shaders.softgradient.range"), 0, 3, () => _s.SoftGradientRange, v => _s.SoftGradientRange = (float)v);
                ColorRow(Loc.T("fx.shaders.softgradient.color"), () => _s.SoftGradientColor, v => _s.SoftGradientColor = v);
            }
            Slider(Loc.T("fx.shaders.hairhighlight"), 0, 1, () => _s.HairHighlightValue, v => _s.HairHighlightValue = (float)v);
            ColorRow(Loc.T("fx.shaders.haircolor"), () => _s.HairColor, v => _s.HairColor = v);
            Slider(Loc.T("fx.shaders.animeemissive"), 0, 4, () => _s.AnimeEmissiveIntensity, v => _s.AnimeEmissiveIntensity = (float)v);
            ColorRow(Loc.T("fx.shaders.animeemissive.color"), () => _s.AnimeEmissiveColor, v => _s.AnimeEmissiveColor = v);
            Slider(Loc.T("fx.shaders.metalintensity"), 0, 2, () => _s.MetalIntensity, v => _s.MetalIntensity = (float)v);
            Check(Loc.T("fx.shaders.softlight"), () => _s.SoftLight, v => _s.SoftLight = v, rebuild: true);
            if (_s.SoftLight) Slider(Loc.T("fx.shaders.softlight.highlight"), 0, 1, () => _s.SoftLightHighlight, v => _s.SoftLightHighlight = (float)v);
            Check(Loc.T("fx.shaders.rimlightcolor"), () => _s.AnimeRimUseLightColor, v => _s.AnimeRimUseLightColor = v);
            Slider(Loc.T("fx.shaders.animealpha"), 0, 1, () => _s.AnimeAlphaValue, v => _s.AnimeAlphaValue = (float)v);

            Section(Loc.T("fx.shaders.section.face"));
            Check(Loc.T("fx.shaders.face.mode"), () => _s.FaceMode, v => _s.FaceMode = v, rebuild: true);
            if (_s.FaceMode)
            {
                Slider(Loc.T("fx.shaders.face.uvscale"), 0.1, 4, () => _s.FaceShadowUVScale, v => _s.FaceShadowUVScale = (float)v);
                Slider(Loc.T("fx.shaders.face.offsetx"), -2, 2, () => _s.FaceShadowUVOffsetX, v => _s.FaceShadowUVOffsetX = (float)v);
                Slider(Loc.T("fx.shaders.face.offsety"), -2, 2, () => _s.FaceShadowUVOffsetY, v => _s.FaceShadowUVOffsetY = (float)v);
                Check(Loc.T("fx.shaders.face.flip"), () => _s.FlipUvFace, v => _s.FlipUvFace = v);
            }

            Section(Loc.T("fx.shaders.section.halftone"));
            Check(Loc.T("fx.shaders.halftone.enabled"), () => _s.Halftone, v => _s.Halftone = v, rebuild: true);
            if (_s.Halftone)
            {
                Choice(Loc.T("fx.shaders.halftone.type"), new[] { Loc.T("fx.shaders.halftone.type.dots"), Loc.T("fx.shaders.halftone.type.lines"), Loc.T("fx.shaders.halftone.type.cross") }, () => _s.PatternType, i => _s.PatternType = i);
                Choice(Loc.T("fx.shaders.halftone.apply"), new[] { Loc.T("fx.shaders.halftone.apply.shadow"), Loc.T("fx.shaders.halftone.apply.second"), Loc.T("fx.shaders.halftone.apply.all") }, () => _s.PatternApply, i => _s.PatternApply = i);
                Choice(Loc.T("fx.shaders.halftone.source"), new[] { Loc.T("fx.shaders.halftone.source.math"), Loc.T("fx.shaders.halftone.source.texture") }, () => _s.PatternSource, i => _s.PatternSource = i);
                Choice(Loc.T("fx.shaders.halftone.space"), new[] { Loc.T("fx.shaders.halftone.space.surface"), Loc.T("fx.shaders.halftone.space.screen") }, () => _s.PatternSpace, i => _s.PatternSpace = i);
                Slider(Loc.T("fx.shaders.halftone.density"), 4, 200, () => _s.PatternDensity, v => _s.PatternDensity = (float)v, "0");
                Slider(Loc.T("fx.shaders.halftone.minpx"), 0.5, 16, () => _s.PatternMinPx, v => _s.PatternMinPx = (float)v, "0.0");
                Slider(Loc.T("fx.shaders.halftone.screencells"), 4, 160, () => _s.PatternScreenCells, v => _s.PatternScreenCells = (float)v, "0");
                Slider(Loc.T("fx.shaders.halftone.refdistance"), 0.5, 10, () => _s.PatternRefDistance, v => _s.PatternRefDistance = (float)v, "0.0");
                Slider(Loc.T("fx.shaders.halftone.distancescale"), 0, 1, () => _s.PatternDistanceScale, v => _s.PatternDistanceScale = (float)v);
                Slider(Loc.T("fx.shaders.halftone.angle"), 0, 180, () => _s.PatternAngle, v => _s.PatternAngle = (float)v, "0");
                Slider(Loc.T("fx.shaders.halftone.range"), 0, 1, () => _s.PatternRangeStart, v => _s.PatternRangeStart = (float)v);
                Slider(Loc.T("fx.shaders.halftone.rangeend"), 0, 1, () => _s.PatternRangeEnd, v => _s.PatternRangeEnd = (float)v);
                Slider(Loc.T("fx.shaders.halftone.softness"), 0, 0.5, () => _s.PatternSoftness, v => _s.PatternSoftness = (float)v);
                Slider(Loc.T("fx.shaders.halftone.strength"), 0, 1, () => _s.PatternStrength, v => _s.PatternStrength = (float)v);
                ColorRow(Loc.T("fx.shaders.halftone.color"), () => _s.PatternColor, v => _s.PatternColor = v);
            }
        }

        if (stylized)
        {
            Section(Loc.T("fx.shaders.section.matcap"));
            Check(Loc.T("fx.shaders.matcap.enabled"), () => _s.MatCapEnabled, v => _s.MatCapEnabled = v, rebuild: true);
            if (_s.MatCapEnabled)
            {
                Choice(Loc.T("fx.shaders.matcap.preset"), new[] { Loc.T("fx.shaders.matcap.preset.neutral"), Loc.T("fx.shaders.matcap.preset.warm"), Loc.T("fx.shaders.matcap.preset.metal"), Loc.T("fx.shaders.matcap.preset.toon") },
                    () => _s.MatCapPreset switch { "warm" => 1, "metal" => 2, "toon" => 3, _ => 0 },
                    i => _s.MatCapPreset = i switch { 1 => "warm", 2 => "metal", 3 => "toon", _ => "neutral" });
                Slider(Loc.T("fx.shaders.matcap.intensity"), 0, 3, () => _s.MatCapIntensity, v => _s.MatCapIntensity = (float)v);
                Slider(Loc.T("fx.shaders.matcap.hue"), 0, 1, () => _s.MatCapHue, v => _s.MatCapHue = (float)v);
                Slider(Loc.T("fx.shaders.matcap.rotation"), 0, 360, () => _s.MatCapRotationDeg, v => _s.MatCapRotationDeg = (float)v, "0");
                Slider(Loc.T("fx.shaders.matcap.shadowfade"), 0, 1, () => _s.MatCapShadowFade, v => _s.MatCapShadowFade = (float)v);
                Check(Loc.T("fx.shaders.matcap.multiply"), () => _s.MatCapMultiply, v => _s.MatCapMultiply = v);
                ColorRow(Loc.T("fx.shaders.matcap.color"), () => _s.MatCapColor, v => _s.MatCapColor = v);
            }
        }

        ResetButton(Loc.T("fx.shaders.reset"), () => _s.ResetShaderTweaks());
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);

    private static bool TryParseHex3(string? text, out Vector3 color)
    {
        color = Vector3.One;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim().TrimStart('#');
        if (s.Length != 6) return false;
        try
        {
            color = new Vector3(
                int.Parse(s[..2], NumberStyles.HexNumber) / 255f,
                int.Parse(s.Substring(2, 2), NumberStyles.HexNumber) / 255f,
                int.Parse(s.Substring(4, 2), NumberStyles.HexNumber) / 255f);
            return true;
        }
        catch { return false; }
    }
}
