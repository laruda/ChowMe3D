using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

/// <summary>Window with two tabs: post-processing effects and shader options (tweaks and custom maps).</summary>
public partial class EffectsWindow : Window
{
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

    private readonly SceneSettings _settings;
    private readonly Action _onChanged;
    private string _currentTab = "post";
    private readonly Dictionary<string, bool> _collapsedGroups = new();
    private CollapsibleSection? _activeGroup;

    public EffectsWindow(SceneSettings settings, Action onChanged)
    {
        _settings = settings;
        _onChanged = onChanged;
        InitializeComponent();
        Title = Loc.T("fx.title") + " — Chowme 3D";
        TitleText.Text = Loc.T("fx.title");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("fx.close"));
        BuildTabs();
        ShowTab("post");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Activate(); };
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------------ Tabs

    private void BuildTabs()
    {
        TabPanel.Children.Clear();
        var tabs = new List<(string Id, string Key)>
        {
            ("post", "fx.tab.post"),
            ("shaders", "fx.tab.shaders")
        };
        foreach (var (id, key) in tabs)
        {
            var radio = new RadioButton
            {
                Content = Loc.T(key),
                GroupName = "fxTabs",
                Style = (Style)FindResource("SettingsTab"),
                Tag = id,
                IsChecked = id == _currentTab
            };
            string tabId = id;
            System.Windows.Automation.AutomationProperties.SetAutomationId(radio, "FxTab_" + id);
            radio.Click += (_, _) => ShowTab(tabId);
            TabPanel.Children.Add(radio);
        }
    }

    private void ShowTab(string id)
    {
        _currentTab = id;
        foreach (var child in TabPanel.Children)
        {
            if (child is RadioButton { Tag: string tabId } radio) radio.IsChecked = tabId == id;
        }
        ContentPanel.Children.Clear();
        ContentScroll.ScrollToTop();
        if (id == "shaders") BuildShadersTab();
        else BuildPostTab();
        ViewportHost.LogDiag($"fx-tab {id}");
    }

    // ------------------------------------------------------------------ Post-processing tab

    private void BuildPostTab()
    {
        _activeGroup = null;
        AddSectionHeader("insp.scene.grading");
        AddSegment("insp.scene.tonemap", new[]
        {
            ("aces", "insp.scene.tonemap.aces"),
            ("reinhard", "insp.scene.tonemap.reinhard"),
            ("neutral", "insp.scene.tonemap.neutral"),
            ("agx", "insp.scene.tonemap.agx")
        }, () => _settings.Tonemap, v => _settings.Tonemap = v, new Dictionary<string, string>
        {
            ["aces"] = "insp.scene.tonemap.aces.tip",
            ["reinhard"] = "insp.scene.tonemap.reinhard.tip",
            ["neutral"] = "insp.scene.tonemap.neutral.tip",
            ["agx"] = "insp.scene.tonemap.agx.tip"
        });
        AddSlider("insp.scene.exposure", 0.4, 2.0, _settings.Exposure, "0.00", v => _settings.Exposure = (float)v);
        AddSlider("insp.scene.contrast", 0.5, 1.5, _settings.Contrast, "0.00", v => _settings.Contrast = (float)v);
        AddSlider("insp.scene.saturation", 0.0, 1.5, _settings.Saturation, "0.00", v => _settings.Saturation = (float)v);

        AddSectionHeader("fx.post.effects");
        AddSlider("fx.post.bloom", 0, 1, _settings.BloomIntensity, "0.00", v => _settings.BloomIntensity = (float)v);
        AddSlider("fx.post.bloom.threshold", 0.2, 1.5, _settings.BloomThreshold, "0.00", v => _settings.BloomThreshold = (float)v);
        AddSlider("fx.post.vignette", 0, 1, _settings.Vignette, "0.00", v => _settings.Vignette = (float)v);
        AddSlider("fx.post.ca", 0, 0.03, _settings.ChromaticAberration, "0.000", v => _settings.ChromaticAberration = (float)v);
        AddSlider("fx.post.grain", 0, 0.5, _settings.Grain, "0.00", v => _settings.Grain = (float)v);
        AddSlider("fx.post.sharpen", 0, 1.5, _settings.Sharpen, "0.00", v => _settings.Sharpen = (float)v);

        AddButton("fx.post.reset", () =>
        {
            _settings.ResetPostProcessing();
            ShowTab("post");
            _onChanged();
            ViewportHost.LogDiag("post-reset");
        });
        AddHint("fx.post.hint");
    }

    // ------------------------------------------------------------------ Shaders tab

    private void BuildShadersTab()
    {
        _activeGroup = null;
        AddSectionHeader("fx.shaders.mode");
        AddSegment("fx.shaders.mode", new[]
        {
            ("pbr", "fx.shaders.pbr"),
            ("toon", "fx.shaders.toon"),
            ("anime", "fx.shaders.anime")
        }, () => _settings.Shading, v =>
        {
            _settings.Shading = v;
            // Rebuild the tab so only the options that apply to the chosen shader stay visible.
            ShowTab("shaders");
        });
        AddHint("fx.shaders.mode.hint");

        bool stylized = _settings.Shading == "toon" || _settings.Shading == "anime";
        bool anime = _settings.Shading == "anime";

        // Shadow strength and normal map strength are used by every shading mode.
        AddSectionHeader("fx.shaders.section.common", anime);
        AddSlider("fx.shaders.shadowstrength", 0, 1, _settings.ShadowStrength, "0.00", v => _settings.ShadowStrength = (float)v);
        AddSlider("fx.shaders.normalstrength", 0, 2, _settings.NormalStrength, "0.00", v => _settings.NormalStrength = (float)v);

        if (!stylized)
        {
            AddSectionHeader("fx.shaders.section.pbr");
            AddSlider("fx.shaders.specular", 0, 2, _settings.SpecularScale, "0.00", v => _settings.SpecularScale = (float)v);
        }
        else
        {
            AddSectionHeader("fx.shaders.section.toon", anime);
            AddSlider("insp.model.tweaks.cutoff", -0.5, 0.5, _settings.ToonCutoff, "+0.00;-0.00;0.00", v => _settings.ToonCutoff = (float)v);
            AddSlider("insp.model.tweaks.softness", 0, 1, _settings.ToonSoftness, "0.00", v => _settings.ToonSoftness = (float)v);
            AddSlider("insp.model.tweaks.shadow", 0, 1.5, _settings.ToonShadow, "0.00", v => _settings.ToonShadow = (float)v);
            AddSlider("insp.model.tweaks.rim", 0, 2, _settings.ToonRim, "0.00", v => _settings.ToonRim = (float)v);
            AddSlider("fx.shaders.rimpower", 1, 12, _settings.ToonRimPower, "0.0", v => _settings.ToonRimPower = (float)v);
            AddSlider("fx.shaders.rimmix", 0, 1, _settings.ToonRimLightingMix, "0.00", v => _settings.ToonRimLightingMix = (float)v);
            if (anime) AddColorRow("fx.shaders.rimcolor", RimPalette, () => _settings.ToonRimColor, v => _settings.ToonRimColor = v);
            AddSlider("fx.shaders.lightmix", 0, 1, _settings.ToonLightMix, "0.00", v => _settings.ToonLightMix = (float)v);
            if (anime)
            {
                // Anime-only specular band and outline.
                AddSlider("fx.shaders.highlight", 0, 2, _settings.ToonHighlight, "0.00", v => _settings.ToonHighlight = (float)v);
                AddSlider("fx.shaders.highlightsize", 0, 1, _settings.ToonHighlightSize, "0.00", v => _settings.ToonHighlightSize = (float)v);
                AddSlider("fx.shaders.highlightsharp", 2, 128, _settings.ToonHighlightSharpness, "0", v => _settings.ToonHighlightSharpness = (float)v);
                AddColorRow("fx.shaders.highlightcolor", HighlightPalette, () => _settings.ToonHighlightColor, v => _settings.ToonHighlightColor = v);
            }
            AddSlider("fx.shaders.emissive", 0, 4, _settings.EmissiveBoost, "0.00", v => _settings.EmissiveBoost = (float)v);
            AddColorRow("fx.shaders.shadecolor", ShadePalette, () => _settings.ToonShadeColor, v => _settings.ToonShadeColor = v);
            if (anime)
            {
                AddSlider("insp.model.tweaks.outline.width", 0, 0.5, _settings.OutlineWidth, "0.00", v => _settings.OutlineWidth = (float)v);
                AddColorRow("insp.model.tweaks.outline.color", OutlinePalette, () => _settings.OutlineColor, v => _settings.OutlineColor = v);
            }
        }

        if (anime)
        {
            AddSectionHeader("fx.shaders.section.anime", true);
            AddSlider("fx.shaders.animetexbright", 0, 3, _settings.AnimeTextureBrightness, "0.00", v => _settings.AnimeTextureBrightness = (float)v);
            AddSlider("fx.shaders.shadowsoftness", 0, 1, _settings.AnimeShadowSoftness, "0.00", v => _settings.AnimeShadowSoftness = (float)v);
            AddCheck("fx.shaders.receiveshadow", _settings.AnimeReceiveShadow, v => _settings.AnimeReceiveShadow = v);
            AddCheck("fx.shaders.shadowedge", _settings.ShadowEdge, v => _settings.ShadowEdge = v, true);
            if (_settings.ShadowEdge)
            {
                AddSlider("fx.shaders.shadowedge.intensity", 0, 2, _settings.ShadowEdgeIntensity, "0.00", v => _settings.ShadowEdgeIntensity = (float)v);
                AddSlider("fx.shaders.shadowedge.width", 0, 4, _settings.ShadowEdgeWidth, "0.00", v => _settings.ShadowEdgeWidth = (float)v);
                AddColorRow("fx.shaders.shadowedge.color", RimPalette, () => _settings.ShadowEdgeColor, v => _settings.ShadowEdgeColor = v);
            }
            AddCheck("fx.shaders.threeshade", _settings.ThreeShade, v => _settings.ThreeShade = v, true);
            if (_settings.ThreeShade)
            {
                AddSlider("fx.shaders.secondshade", -1, 1, _settings.SecondShadeThreshold, "0.00", v => _settings.SecondShadeThreshold = (float)v);
                AddSlider("fx.shaders.secondshade.smooth", 0, 1, _settings.SecondShadeSmooth, "0.00", v => _settings.SecondShadeSmooth = (float)v);
                AddColorRow("fx.shaders.secondshade.color", ShadePalette, () => _settings.SecondShadeColor, v => _settings.SecondShadeColor = v);
            }
            AddCheck("fx.shaders.softgradient", _settings.SoftGradient, v => _settings.SoftGradient = v, true);
            if (_settings.SoftGradient)
            {
                AddSlider("fx.shaders.softgradient.intensity", 0, 3, _settings.SoftGradientIntensity, "0.00", v => _settings.SoftGradientIntensity = (float)v);
                AddSlider("fx.shaders.softgradient.range", 0, 3, _settings.SoftGradientRange, "0.00", v => _settings.SoftGradientRange = (float)v);
                AddColorRow("fx.shaders.softgradient.color", ShadePalette, () => _settings.SoftGradientColor, v => _settings.SoftGradientColor = v);
            }
            AddSlider("fx.shaders.hairhighlight", 0, 1, _settings.HairHighlightValue, "0.00", v => _settings.HairHighlightValue = (float)v);
            AddColorRow("fx.shaders.haircolor", HighlightPalette, () => _settings.HairColor, v => _settings.HairColor = v);
            AddSlider("fx.shaders.animeemissive", 0, 4, _settings.AnimeEmissiveIntensity, "0.00", v => _settings.AnimeEmissiveIntensity = (float)v);
            AddColorRow("fx.shaders.animeemissive.color", HighlightPalette, () => _settings.AnimeEmissiveColor, v => _settings.AnimeEmissiveColor = v);
            AddSlider("fx.shaders.metalintensity", 0, 2, _settings.MetalIntensity, "0.00", v => _settings.MetalIntensity = (float)v);
            AddCheck("fx.shaders.metalramp", _settings.UseMetalRamp, v => _settings.UseMetalRamp = v);
            AddCheck("fx.shaders.softlight", _settings.SoftLight, v => _settings.SoftLight = v, true);
            if (_settings.SoftLight)
                AddSlider("fx.shaders.softlight.highlight", 0, 1, _settings.SoftLightHighlight, "0.00", v => _settings.SoftLightHighlight = (float)v);
            AddCheck("fx.shaders.rimlightcolor", _settings.AnimeRimUseLightColor, v => _settings.AnimeRimUseLightColor = v);
            AddSlider("fx.shaders.animealpha", 0, 1, _settings.AnimeAlphaValue, "0.00", v => _settings.AnimeAlphaValue = (float)v);

            AddSectionHeader("fx.shaders.section.matcap", true);
            AddCheck("fx.shaders.matcap.enabled", _settings.MatCapEnabled, v => _settings.MatCapEnabled = v, true);
            if (_settings.MatCapEnabled)
            {
                AddSlider("fx.shaders.matcap.intensity", 0, 3, _settings.MatCapIntensity, "0.00", v => _settings.MatCapIntensity = (float)v);
                AddSlider("fx.shaders.matcap.hue", 0, 1, _settings.MatCapHue, "0.00", v => _settings.MatCapHue = (float)v);
                AddSlider("fx.shaders.matcap.shadowfade", 0, 1, _settings.MatCapShadowFade, "0.00", v => _settings.MatCapShadowFade = (float)v);
                AddCheck("fx.shaders.matcap.multiply", _settings.MatCapMultiply, v => _settings.MatCapMultiply = v);
                AddColorRow("fx.shaders.matcap.color", RimPalette, () => _settings.MatCapColor, v => _settings.MatCapColor = v);
            }

            AddSectionHeader("fx.shaders.section.halftone", true);
            AddCheck("fx.shaders.halftone.enabled", _settings.Halftone, v => _settings.Halftone = v, true);
            if (_settings.Halftone)
            {
                AddSegment("fx.shaders.halftone.type", new[] { ("0", "fx.shaders.halftone.type.dots"), ("1", "fx.shaders.halftone.type.lines"), ("2", "fx.shaders.halftone.type.cross") },
                    () => _settings.PatternType.ToString(), v => _settings.PatternType = int.Parse(v));
                AddSegment("fx.shaders.halftone.apply", new[] { ("0", "fx.shaders.halftone.apply.shadow"), ("1", "fx.shaders.halftone.apply.second"), ("2", "fx.shaders.halftone.apply.all") },
                    () => _settings.PatternApply.ToString(), v => _settings.PatternApply = int.Parse(v));
                AddSegment("fx.shaders.halftone.source", new[] { ("0", "fx.shaders.halftone.source.math"), ("1", "fx.shaders.halftone.source.texture") },
                    () => _settings.PatternSource.ToString(), v => _settings.PatternSource = int.Parse(v));
                AddSegment("fx.shaders.halftone.space", new[] { ("0", "fx.shaders.halftone.space.surface"), ("1", "fx.shaders.halftone.space.screen") },
                    () => _settings.PatternSpace.ToString(), v => _settings.PatternSpace = int.Parse(v));
                AddSlider("fx.shaders.halftone.density", 1, 256, _settings.PatternDensity, "0", v => _settings.PatternDensity = (float)v);
                AddSlider("fx.shaders.halftone.minpx", 0, 32, _settings.PatternMinPx, "0", v => _settings.PatternMinPx = (float)v);
                AddSlider("fx.shaders.halftone.screencells", 8, 256, _settings.PatternScreenCells, "0", v => _settings.PatternScreenCells = (float)v);
                AddSlider("fx.shaders.halftone.refdistance", 0.1, 30, _settings.PatternRefDistance, "0.0", v => _settings.PatternRefDistance = (float)v);
                AddSlider("fx.shaders.halftone.distancescale", 0, 4, _settings.PatternDistanceScale, "0.00", v => _settings.PatternDistanceScale = (float)v);
                AddSlider("fx.shaders.halftone.angle", 0, 360, _settings.PatternAngle, "0", v => _settings.PatternAngle = (float)v);
                AddSlider("fx.shaders.halftone.range", 0, 1, _settings.PatternRangeStart, "0.00", v => _settings.PatternRangeStart = (float)v);
                AddSlider("fx.shaders.halftone.rangeend", 0, 1, _settings.PatternRangeEnd, "0.00", v => _settings.PatternRangeEnd = (float)v);
                AddSlider("fx.shaders.halftone.softness", 0, 1, _settings.PatternSoftness, "0.00", v => _settings.PatternSoftness = (float)v);
                AddSlider("fx.shaders.halftone.strength", 0, 1, _settings.PatternStrength, "0.00", v => _settings.PatternStrength = (float)v);
                AddColorRow("fx.shaders.halftone.color", OutlinePalette, () => _settings.PatternColor, v => _settings.PatternColor = v);
            }

            AddSectionHeader("fx.shaders.section.face", true);
            AddCheck("fx.shaders.face.mode", _settings.FaceMode, v => _settings.FaceMode = v, true);
            if (_settings.FaceMode)
            {
                AddSlider("fx.shaders.face.uvscale", 0.1, 4, _settings.FaceShadowUVScale, "0.00", v => _settings.FaceShadowUVScale = (float)v);
                AddSlider("fx.shaders.face.offsetx", -2, 2, _settings.FaceShadowUVOffsetX, "0.00", v => _settings.FaceShadowUVOffsetX = (float)v);
                AddSlider("fx.shaders.face.offsety", -2, 2, _settings.FaceShadowUVOffsetY, "0.00", v => _settings.FaceShadowUVOffsetY = (float)v);
                AddCheck("fx.shaders.face.flip", _settings.FlipUvFace, v => _settings.FlipUvFace = v);
            }

        }

        _activeGroup = null;
        AddButton("fx.shaders.reset", () =>
        {
            _settings.ResetShaderTweaks();
            ShowTab("shaders");
            _onChanged();
            ViewportHost.LogDiag("shader-tweaks-reset");
        });
    }

    // ------------------------------------------------------------------ Control builders

    private StackPanel TargetPanel => _activeGroup?.Body ?? ContentPanel;

    private void AddSectionHeader(string key, bool collapsible = false)
    {
        if (collapsible)
        {
            bool expanded = !_collapsedGroups.TryGetValue(key, out bool saved) || saved;
            var section = new CollapsibleSection(Loc.T(key), expanded, "FxGroup_" + key.Replace(".", "_"));
            section.ExpandedChanged += (_, _) => _collapsedGroups[key] = section.IsExpanded;
            _activeGroup = section;
            ContentPanel.Children.Add(section);
            return;
        }
        _activeGroup = null;
        ContentPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key).ToUpperInvariant(),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            Margin = new Thickness(0, 8, 0, 10)
        });
    }

    private void AddHint(string key)
    {
        TargetPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
            Margin = new Thickness(0, 4, 0, 6)
        });
    }

    private void AddSlider(string labelKey, double min, double max, double value, string format, Action<double> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(146) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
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
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        var valueBox = NumericField.CreateForSlider(slider, format, true, "FxValue_" + labelKey, tip);
        Grid.SetColumn(valueBox, 2);
        grid.Children.Add(valueBox);

        string logKey = labelKey;
        slider.ValueChanged += (_, e) =>
        {
            apply(e.NewValue);
            _onChanged();
            ViewportHost.LogDiag($"fx {logKey}={e.NewValue:0.####}");
        };
        TargetPanel.Children.Add(grid);
    }

    private void AddSegment(string labelKey, (string Id, string LabelKey)[] options, Func<string> get, Action<string> apply,
        IReadOnlyDictionary<string, string>? optionTipKeys = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(146) });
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
            string optionTip = Loc.Tip(optionTipKeys != null && optionTipKeys.TryGetValue(opt.Id, out var tipKey) ? tipKey : labelKey);
            var toggle = new ToggleButton
            {
                Content = new TextBlock { Text = Loc.T(opt.LabelKey), FontSize = 11.5 },
                Style = (Style)FindResource("SegmentToggle"),
                Padding = new Thickness(4, 6, 4, 6),
                IsChecked = current == opt.Id,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                ToolTip = optionTip
            };
            toggle.Click += (_, _) =>
            {
                foreach (var t in toggles) t.Button.IsChecked = t.Id == opt.Id;
                apply(opt.Id);
                _onChanged();
                ViewportHost.LogDiag($"fx-segment {labelKey}={opt.Id}");
            };
            toggles.Add((toggle, opt.Id));
            panel.Children.Add(toggle);
        }
        grid.Children.Add(panel);
        TargetPanel.Children.Add(grid);
    }

    private void AddColorRow(string labelKey, string[] palette, Func<Vector3> get, Action<Vector3> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(146) });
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
                _onChanged();
                ViewportHost.LogDiag($"fx-color {labelKey}={hex}");
            };
            panel.Children.Add(button);
        }
        panel.Children.Add(ColorUi.CreateCustomSwatch(this, () => ColorUi.FromVector3(get()), c =>
        {
            apply(ColorUi.ToVector3(c));
            _onChanged();
            ViewportHost.LogDiag($"fx-color {labelKey}={ColorUi.ToHex(c)}");
        }));
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        TargetPanel.Children.Add(grid);
    }

    private void AddCheck(string labelKey, bool value, Action<bool> apply, bool rebuild = false)
    {
        string tip = Loc.Tip(labelKey);
        var checkText = new TextBlock { Text = Loc.T(labelKey), FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush"), ToolTip = tip };
        var check = new CheckBox
        {
            Content = checkText,
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = value,
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = tip
        };
        check.Click += (_, _) =>
        {
            bool v = check.IsChecked == true;
            apply(v);
            _onChanged();
            ViewportHost.LogDiag($"fx-check {labelKey}={v}");
            if (rebuild) ShowTab("shaders");
        };
        TargetPanel.Children.Add(check);
    }

    private void AddButton(string labelKey, Action action)
    {
        var button = new Button
        {
            Style = (Style)FindResource("SecondaryButton"),
            Content = new TextBlock { Text = Loc.T(labelKey), FontSize = 12.5 },
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 8, 14, 8)
        };
        button.Click += (_, _) => action();
        TargetPanel.Children.Add(button);
    }
}
