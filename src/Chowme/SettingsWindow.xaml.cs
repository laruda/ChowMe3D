using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

/// <summary>Settings panel with tabs by category: general controls and customization of every shortcut.</summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SceneSettings _sceneSettings;
    private readonly Action? _liveChanged;

    private string _currentTab = "general";
    private string? _recordingAction;
    private Button? _recordingButton;

    public SettingsWindow(AppSettings settings, SceneSettings sceneSettings, Action? liveChanged = null)
    {
        _settings = settings;
        _sceneSettings = sceneSettings;
        _liveChanged = liveChanged;
        InitializeComponent();
        TitleText.Text = Loc.T("settings.title");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("settings.close"));
        BuildTabs();
        ShowTab("general");
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Loaded += (_, _) => { Activate(); Focus(); };
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void NotifyChanged() => _liveChanged?.Invoke();

    // ------------------------------------------------------------------ Tabs

    private void BuildTabs()
    {
        TabPanel.Children.Clear();
        var tabs = new List<(string Id, string Key)>
        {
            ("general", "settings.tab.general"),
            ("appearance", "settings.tab.appearance"),
            ("shortcuts", "settings.tab.shortcuts")
        };

        foreach (var (id, key) in tabs)
        {
            var radio = new RadioButton
            {
                Content = Loc.T(key),
                GroupName = "settingsTabs",
                Style = (Style)FindResource("SettingsTab"),
                Tag = id,
                IsChecked = id == _currentTab
            };
            string tabId = id;
            radio.Click += (_, _) => ShowTab(tabId);
            TabPanel.Children.Add(radio);
        }
    }

    private void ShowTab(string id)
    {
        CancelRecording();
        _currentTab = id;
        foreach (var child in TabPanel.Children)
        {
            if (child is RadioButton { Tag: string tabId } radio) radio.IsChecked = tabId == id;
        }

        if (id == "general")
        {
            InfoScroll.Visibility = Visibility.Visible;
            ShortcutScroll.Visibility = Visibility.Collapsed;
            BuildGeneralTab();
        }
        else if (id == "appearance")
        {
            InfoScroll.Visibility = Visibility.Visible;
            ShortcutScroll.Visibility = Visibility.Collapsed;
            BuildAppearanceTab();
        }
        else
        {
            InfoScroll.Visibility = Visibility.Collapsed;
            ShortcutScroll.Visibility = Visibility.Visible;
            BuildShortcutTab();
        }
    }

    // ------------------------------------------------------------------ General tab

    private void BuildGeneralTab()
    {
        InfoPanel.Children.Clear();

        AddSectionHeader("settings.controls");

        // Graphics backend (Direct3D 11 is the current engine; Vulkan is the new option).
        AddSubLabel("settings.backend");
        var backendRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 0) };
        var d3dButton = new ToggleButton
        {
            Content = Loc.T("settings.backend.d3d11"),
            Style = (Style)FindResource("SegmentToggle"),
            MinWidth = 190
        };
        var vulkanButton = new ToggleButton
        {
            Content = Loc.T("settings.backend.vulkan"),
            Style = (Style)FindResource("SegmentToggle"),
            MinWidth = 120,
            Margin = new Thickness(6, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(d3dButton, "BackendD3D11Button");
        AutomationProperties.SetAutomationId(vulkanButton, "BackendVulkanButton");
        void SetBackend(string id)
        {
            _settings.RenderBackend = id;
            d3dButton.IsChecked = id == "d3d11";
            vulkanButton.IsChecked = id == "vulkan";
            NotifyChanged();
        }
        d3dButton.Click += (_, _) => SetBackend("d3d11");
        vulkanButton.Click += (_, _) => SetBackend("vulkan");
        // Also react to the accessibility Toggle action, which changes IsChecked without raising Click.
        d3dButton.Checked += (_, _) => { if (_settings.RenderBackend != "d3d11") SetBackend("d3d11"); };
        vulkanButton.Checked += (_, _) => { if (_settings.RenderBackend != "vulkan") SetBackend("vulkan"); };
        SetBackend(_settings.RenderBackend);
        backendRow.Children.Add(d3dButton);
        backendRow.Children.Add(vulkanButton);
        InfoPanel.Children.Add(backendRow);
        AddHint("settings.backend.hint");

        // Quality profile (shadows, tessellation and texture compression, including a user-defined profile)
        AddSectionHeader("settings.quality");
        var profileButtons = new Dictionary<string, ToggleButton>();
        var compressionButtons = new Dictionary<string, ToggleButton>();
        var profileRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
        CheckBox? customShadowsCheck = null;
        Slider? customTessSlider = null;
        TextBlock? customTessValue = null;

        void RefreshCompressionButtons()
        {
            string current = EffCompression();
            foreach (var item in compressionButtons) item.Value.IsChecked = item.Key == current;
        }
        string EffCompression() => _settings.QualityProfile switch
        {
            "fast" or "balanced" => "bc7",
            "custom" => _settings.CustomTextureCompression,
            _ => "rgba"
        };
        void EnsureCustomProfile()
        {
            if (_settings.QualityProfile == "custom") return;
            string old = _settings.QualityProfile;
            _settings.CustomShadows = old != "fast";
            _settings.CustomTessellation = old switch { "fast" => 1, "balanced" => 2, _ => 4 };
            _settings.CustomTextureCompression = old == "high" ? "rgba" : "bc7";
            _settings.QualityProfile = "custom";
            foreach (var item in profileButtons) item.Value.IsChecked = item.Key == "custom";
            if (customShadowsCheck != null) customShadowsCheck.IsChecked = _settings.CustomShadows;
            if (customTessSlider != null) customTessSlider.Value = _settings.CustomTessellation;
            if (customTessValue != null) customTessValue.Text = _settings.CustomTessellation.ToString();
            RefreshCompressionButtons();
        }
        void SetQualityProfile(string profile, bool notify = true)
        {
            _settings.QualityProfile = profile;
            if (profile == "custom")
            {
                _settings.Shadows = _settings.CustomShadows;
                _settings.TextureCompression = _settings.CustomTextureCompression;
            }
            else
            {
                _settings.Shadows = profile != "fast";
                _settings.TextureCompression = profile == "high" ? "rgba" : "bc7";
            }
            _settings.CompressTexturesBc7 = _settings.TextureCompression != "rgba";
            foreach (var item in profileButtons) item.Value.IsChecked = item.Key == profile;
            RefreshCompressionButtons();
            if (notify) NotifyChanged();
        }
        foreach (string profile in new[] { "fast", "balanced", "high", "custom" })
        {
            var button = new ToggleButton
            {
                Content = Loc.T("settings.quality." + profile),
                Style = (Style)FindResource("SegmentToggle"),
                MinWidth = 84,
                Margin = new Thickness(0, 0, 6, 0)
            };
            string chosen = profile;
            AutomationProperties.SetAutomationId(button, "QualityProfile_" + profile);
            button.Click += (_, _) =>
            {
                if (_settings.QualityProfile == chosen)
                {
                    button.IsChecked = true;
                    return;
                }
                SetQualityProfile(chosen);
            };
            profileButtons[profile] = button;
            profileRow.Children.Add(button);
        }
        InfoPanel.Children.Add(profileRow);

        // User-defined profile options (editing them switches to the Custom profile).
        var customShadowCheck = new CheckBox
        {
            Content = new TextBlock { Text = Loc.T("settings.quality.custom.shadows"), FontSize = 13, Foreground = (Brush)FindResource("TextBrush") },
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = _settings.CustomShadows,
            Margin = new Thickness(26, 6, 0, 0)
        };
        AutomationProperties.SetAutomationId(customShadowCheck, "QualityCustomShadowsCheck");
        customShadowCheck.Click += (_, _) =>
        {
            EnsureCustomProfile();
            _settings.CustomShadows = customShadowCheck.IsChecked == true;
            _settings.Shadows = _settings.CustomShadows;
            customShadowsCheck = customShadowCheck;
            NotifyChanged();
        };
        customShadowsCheck = customShadowCheck;
        InfoPanel.Children.Add(customShadowCheck);

        AddSubLabel("settings.quality.custom.tess");
        var customTessRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        customTessRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        customTessRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        customTessSlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 1,
            Maximum = 6,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(_settings.CustomTessellation, 1, 6),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(customTessSlider, "QualityCustomTessSlider");
        customTessValue = new TextBlock
        {
            Text = Math.Clamp(_settings.CustomTessellation, 1, 6).ToString(),
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 34
        };
        customTessSlider.ValueChanged += (_, args) =>
        {
            int tess = Math.Clamp((int)Math.Round(args.NewValue), 1, 6);
            if (_settings.QualityProfile != "custom" || _settings.CustomTessellation != tess)
            {
                EnsureCustomProfile();
                _settings.CustomTessellation = tess;
                customTessValue!.Text = tess.ToString();
                NotifyChanged();
            }
        };
        customTessRow.Children.Add(customTessSlider);
        Grid.SetColumn(customTessValue, 1);
        customTessRow.Children.Add(customTessValue);
        InfoPanel.Children.Add(customTessRow);

        AddSubLabel("settings.quality.compression");
        var compRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
        foreach (string comp in new[] { "rgba", "bc7", "bc7hq" })
        {
            var button = new ToggleButton
            {
                Content = Loc.T("settings.quality.comp." + comp),
                Style = (Style)FindResource("SegmentToggle"),
                MinWidth = 110,
                Margin = new Thickness(0, 0, 6, 0)
            };
            string chosen = comp;
            AutomationProperties.SetAutomationId(button, "TextureCompression_" + comp);
            button.Click += (_, _) =>
            {
                EnsureCustomProfile();
                _settings.CustomTextureCompression = chosen;
                _settings.TextureCompression = chosen;
                _settings.CompressTexturesBc7 = chosen != "rgba";
                RefreshCompressionButtons();
                NotifyChanged();
            };
            compressionButtons[comp] = button;
            compRow.Children.Add(button);
        }
        InfoPanel.Children.Add(compRow);
        AddHint("settings.quality.comp.hint");
        AddHint("settings.quality.hint");
        SetQualityProfile(_settings.QualityProfile, notify: false);

        // Wireframe colour
        AddSubLabel("settings.wire.color");
        string[] wirePalette = { "#FFFFFF", "#000000", "#6EE7F9", "#C9F26B", "#FFB45C", "#FF7AC8", "#FF6B7A", "#9B85FF" };
        var wireSwatches = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
        var wireRings = new List<(Button Button, Border Ring, string Hex)>();
        void RefreshWireRings()
        {
            foreach (var item in wireRings)
                item.Ring.BorderBrush = string.Equals(_settings.WireColor, item.Hex, StringComparison.OrdinalIgnoreCase)
                    ? (Brush)FindResource("TextBrush")
                    : Brushes.Transparent;
        }
        foreach (string hex in wirePalette)
        {
            var swatch = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                ToolTip = hex,
                Margin = new Thickness(0)
            };
            var ring = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 4, 0),
                BorderBrush = Brushes.Transparent,
                Child = swatch
            };
            string chosen = hex;
            swatch.Click += (_, _) => { _settings.WireColor = chosen; RefreshWireRings(); NotifyChanged(); };
            wireRings.Add((swatch, ring, chosen));
            wireSwatches.Children.Add(ring);
        }
        wireSwatches.Children.Add(ColorUi.CreateCustomSwatch(this, () => (Color)ColorConverter.ConvertFromString(_settings.WireColor), c =>
        {
            _settings.WireColor = ColorUi.ToHex(c);
            RefreshWireRings();
            NotifyChanged();
        }));
        InfoPanel.Children.Add(wireSwatches);
        RefreshWireRings();

        AddSubLabel("settings.wire.opacity");
        var wireOpacityRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        wireOpacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        wireOpacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var wireOpacitySlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 0,
            Maximum = 1,
            Value = Math.Clamp(_settings.WireOpacity, 0.0, 1.0),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(wireOpacitySlider, "WireOpacitySlider");
        var wireOpacityValue = new TextBlock
        {
            Text = wireOpacitySlider.Value.ToString("0.00", Loc.Culture),
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 34
        };
        wireOpacitySlider.ValueChanged += (_, args) =>
        {
            _settings.WireOpacity = Math.Clamp(args.NewValue, 0.0, 1.0);
            wireOpacityValue.Text = args.NewValue.ToString("0.00", Loc.Culture);
            NotifyChanged();
        };
        wireOpacityRow.Children.Add(wireOpacitySlider);
        Grid.SetColumn(wireOpacityValue, 1);
        wireOpacityRow.Children.Add(wireOpacityValue);
        InfoPanel.Children.Add(wireOpacityRow);
        AddHint("settings.wire.hint");

        AddCheckBox("settings.orbit", _settings.InvertCamera, value => _settings.InvertCamera = value);
        AddHint("settings.orbit.hint");

        AddCheckBox("settings.gizmo", _settings.ShowViewGizmo, value => _settings.ShowViewGizmo = value);
        AddHint("settings.gizmo.hint");

        AddCheckBox("settings.ruler", _settings.ShowRuler, value => _settings.ShowRuler = value);
        AddHint("settings.ruler.hint");

        // Ruler colour and style variations
        AddSubLabel("settings.ruler.color");
        var rulerHexText = new TextBlock
        {
            Foreground = (Brush)FindResource("TextFaintBrush"),
            FontSize = 11.5,
            Margin = new Thickness(26, 0, 0, 4)
        };
        InfoPanel.Children.Add(rulerHexText);
        string[] rulerPalette = { "#FFFFFF", "#6EE7F9", "#C9F26B", "#FFB45C", "#FF7AC8", "#FF6B7A", "#9B85FF" };
        var rulerSwatches = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
        var rings = new List<(Button Button, Border Ring, string Hex)>();
        void RefreshRings()
        {
            rulerHexText.Text = _settings.RulerColor;
            foreach (var item in rings)
                item.Ring.BorderBrush = string.Equals(_settings.RulerColor, item.Hex, StringComparison.OrdinalIgnoreCase)
                    ? (Brush)FindResource("TextBrush")
                    : Brushes.Transparent;
        }
        foreach (string hex in rulerPalette)
        {
            var swatch = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                ToolTip = hex,
                Margin = new Thickness(0),
                Tag = hex
            };
            var ring = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 4, 0),
                BorderBrush = Brushes.Transparent,
                Child = swatch
            };
            string chosen = hex;
            swatch.Click += (_, _) => { _settings.RulerColor = chosen; RefreshRings(); NotifyChanged(); };
            rings.Add((swatch, ring, chosen));
            rulerSwatches.Children.Add(ring);
        }
        var rulerCustom = ColorUi.CreateCustomSwatch(this, () => (Color)ColorConverter.ConvertFromString(_settings.RulerColor), c =>
        {
            _settings.RulerColor = ColorUi.ToHex(c);
            RefreshRings();
            NotifyChanged();
        });
        AutomationProperties.SetAutomationId(rulerCustom, "RulerCustomColorButton");
        rulerSwatches.Children.Add(rulerCustom);
        InfoPanel.Children.Add(rulerSwatches);
        RefreshRings();

        AddSubLabel("settings.ruler.style");
        var rulerStyles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
        var lineButton = new ToggleButton { Content = Loc.T("settings.ruler.style.line"), Style = (Style)FindResource("SegmentToggle"), MinWidth = 96 };
        var ticksButton = new ToggleButton { Content = Loc.T("settings.ruler.style.ticks"), Style = (Style)FindResource("SegmentToggle"), MinWidth = 96, Margin = new Thickness(6, 0, 0, 0) };
        var dashedButton = new ToggleButton { Content = Loc.T("settings.ruler.style.dashed"), Style = (Style)FindResource("SegmentToggle"), MinWidth = 108, Margin = new Thickness(6, 0, 0, 0) };
        void SetRulerStyle(string style)
        {
            _settings.RulerStyle = style;
            lineButton.IsChecked = style == "line";
            ticksButton.IsChecked = style == "ticks";
            dashedButton.IsChecked = style == "dashed";
            NotifyChanged();
        }
        lineButton.Click += (_, _) => SetRulerStyle("line");
        ticksButton.Click += (_, _) => SetRulerStyle("ticks");
        dashedButton.Click += (_, _) => SetRulerStyle("dashed");
        SetRulerStyle(_settings.RulerStyle);
        rulerStyles.Children.Add(lineButton);
        rulerStyles.Children.Add(ticksButton);
        rulerStyles.Children.Add(dashedButton);
        InfoPanel.Children.Add(rulerStyles);
        InfoPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.ruler.style.hint"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
            Margin = new Thickness(26, 6, 0, 6)
        });

        // Double-sided faces (enabled by default)
        AddCheckBox("settings.doublesided", _settings.DoubleSided, value => _settings.DoubleSided = value);
        AddHint("settings.doublesided.hint");
        AddCheckBox("settings.autoreload", _settings.AutoReloadModels, value => _settings.AutoReloadModels = value);

        // Animation frame cap
        var fpsLabel = new TextBlock
        {
            Text = Loc.T("settings.fps"),
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 8)
        };
        InfoPanel.Children.Add(fpsLabel);
        var fpsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 0) };
        var fpsBox = new TextBox
        {
            Style = (Style)FindResource("DarkTextBox"),
            Width = 90,
            MinHeight = 28,
            Text = Math.Clamp(_settings.AnimationFpsCap, 1, 240).ToString()
        };
        fpsRow.Children.Add(fpsBox);
        fpsRow.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.fps.unit"),
            Foreground = (Brush)FindResource("TextFaintBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        });
        fpsBox.TextChanged += (_, _) =>
        {
            if (int.TryParse(fpsBox.Text.Trim(), out int fps))
            {
                _settings.AnimationFpsCap = Math.Clamp(fps, 1, 240);
                NotifyChanged();
            }
        };
        fpsBox.LostFocus += (_, _) =>
        {
            if (!int.TryParse(fpsBox.Text.Trim(), out int fps)) fps = _settings.AnimationFpsCap;
            fps = Math.Clamp(fps, 1, 240);
            _settings.AnimationFpsCap = fps;
            fpsBox.Text = fps.ToString();
            NotifyChanged();
        };
        InfoPanel.Children.Add(fpsRow);
        AddHint("settings.fps.hint");

        // Onion skin (animation ghosts)
        AddSectionHeader("settings.onion");
        AddCheckBox("settings.onion.enabled", _settings.OnionSkinEnabled, value => _settings.OnionSkinEnabled = value);
        AddCheckBox("settings.onion.paused", _settings.OnionSkinOnlyWhenPaused, value => _settings.OnionSkinOnlyWhenPaused = value);

        void AddOnionColorPalette(string labelKey, Func<string> get, Action<string> set, string customId)
        {
            AddSubLabel(labelKey);
            string[] palette = { "#FF525C", "#FF8A65", "#FFD54F", "#6EE7F9", "#52A6FF", "#9B85FF", "#FFFFFF" };
            var swatches = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 2) };
            var colorRings = new List<(Border Ring, string Hex)>();
            void RefreshColorRings()
            {
                string cur = get();
                foreach (var item in colorRings)
                    item.Ring.BorderBrush = string.Equals(cur, item.Hex, StringComparison.OrdinalIgnoreCase)
                        ? (Brush)FindResource("TextBrush")
                        : Brushes.Transparent;
            }
            foreach (string hex in palette)
            {
                var swatch = new Button
                {
                    Style = (Style)FindResource("SwatchButton"),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                    ToolTip = hex,
                    Margin = new Thickness(0)
                };
                var ring = new Border
                {
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(12),
                    Margin = new Thickness(0, 0, 4, 0),
                    BorderBrush = Brushes.Transparent,
                    Child = swatch
                };
                string chosen = hex;
                swatch.Click += (_, _) => { set(chosen); RefreshColorRings(); NotifyChanged(); };
                colorRings.Add((ring, chosen));
                swatches.Children.Add(ring);
            }
            var custom = ColorUi.CreateCustomSwatch(this, () => (Color)ColorConverter.ConvertFromString(get()), c =>
            {
                set(ColorUi.ToHex(c));
                RefreshColorRings();
                NotifyChanged();
            });
            AutomationProperties.SetAutomationId(custom, customId);
            swatches.Children.Add(custom);
            InfoPanel.Children.Add(swatches);
            RefreshColorRings();
        }

        AddOnionColorPalette("settings.onion.past", () => _settings.OnionSkinPastColor, v => _settings.OnionSkinPastColor = v, "OnionPastColorButton");
        AddOnionColorPalette("settings.onion.future", () => _settings.OnionSkinFutureColor, v => _settings.OnionSkinFutureColor = v, "OnionFutureColorButton");

        AddSubLabel("settings.onion.opacity");
        var onionOpacityRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        onionOpacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        onionOpacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var onionOpacitySlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 0.05,
            Maximum = 1.0,
            Value = Math.Clamp(_settings.OnionSkinOpacity, 0.05, 1.0),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(onionOpacitySlider, "OnionOpacitySlider");
        var onionOpacityValue = new TextBlock
        {
            Text = onionOpacitySlider.Value.ToString("0.00", Loc.Culture),
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 34
        };
        onionOpacitySlider.ValueChanged += (_, args) =>
        {
            _settings.OnionSkinOpacity = Math.Clamp(args.NewValue, 0.05, 1.0);
            onionOpacityValue.Text = args.NewValue.ToString("0.00", Loc.Culture);
            NotifyChanged();
        };
        onionOpacityRow.Children.Add(onionOpacitySlider);
        Grid.SetColumn(onionOpacityValue, 1);
        onionOpacityRow.Children.Add(onionOpacityValue);
        InfoPanel.Children.Add(onionOpacityRow);

        // Ghosts per side and ghost spacing (frames/seconds) live in the Model inspector, shown when onion skin is on.
        AddCheckBox("settings.onion.hideloop", _settings.OnionSkinHideWhenLooping, value => _settings.OnionSkinHideWhenLooping = value);
        AddHint("settings.onion.hint");

        AddCheckBox("settings.perf", _settings.ShowPerformance, value => _settings.ShowPerformance = value);
        AddHint("settings.perf.hint");

        // Fly camera speed
        AddSectionHeader("settings.fly");
        AddSubLabel("settings.fly.speed");
        var flySpeedRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        flySpeedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        flySpeedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var flySpeedSlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 0.1,
            Maximum = 5.0,
            Value = Math.Clamp(_settings.FlySpeed, 0.1, 5.0),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(flySpeedSlider, "FlySpeedSlider");
        var flySpeedValue = new TextBlock
        {
            Text = flySpeedSlider.Value.ToString("0.00", Loc.Culture) + "×",
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 48
        };
        flySpeedSlider.ValueChanged += (_, args) =>
        {
            _settings.FlySpeed = Math.Clamp(args.NewValue, 0.1, 5.0);
            flySpeedValue.Text = args.NewValue.ToString("0.00", Loc.Culture) + "×";
            NotifyChanged();
        };
        flySpeedRow.Children.Add(flySpeedSlider);
        Grid.SetColumn(flySpeedValue, 1);
        flySpeedRow.Children.Add(flySpeedValue);
        InfoPanel.Children.Add(flySpeedRow);

        AddSubLabel("settings.fly.look");
        var flyLookRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        flyLookRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        flyLookRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var flyLookSlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 0.1,
            Maximum = 2.0,
            TickFrequency = 0.05,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(_settings.FlyLookSensitivity, 0.1, 2.0),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(flyLookSlider, "FlyMouseSensitivitySlider");
        var flyLookValue = new TextBlock
        {
            Text = flyLookSlider.Value.ToString("0.00", Loc.Culture) + "×",
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 48
        };
        flyLookSlider.ValueChanged += (_, args) =>
        {
            _settings.FlyLookSensitivity = Math.Clamp(args.NewValue, 0.1, 2.0);
            flyLookValue.Text = args.NewValue.ToString("0.00", Loc.Culture) + "×";
            NotifyChanged();
        };
        flyLookRow.Children.Add(flyLookSlider);
        Grid.SetColumn(flyLookValue, 1);
        flyLookRow.Children.Add(flyLookValue);
        InfoPanel.Children.Add(flyLookRow);
        AddCheckBox("settings.fly.inverty", _settings.FlyInvertY, value => _settings.FlyInvertY = value);
        AddCheckBox("settings.fly.smooth", _settings.FlySmoothing, value => _settings.FlySmoothing = value);

        AddSubLabel("settings.fly.shift");
        var flyFastRow = new Grid { Margin = new Thickness(26, 0, 0, 2) };
        flyFastRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        flyFastRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var flyFastSlider = new Slider
        {
            Style = (Style)FindResource("SliderStyle"),
            Minimum = 1.0,
            Maximum = 10.0,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(_settings.FlyFastMultiplier, 1.0, 10.0),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(flyFastSlider, "FlyShiftMultiplierSlider");
        var flyFastValue = new TextBlock
        {
            Text = flyFastSlider.Value.ToString("0.0", Loc.Culture) + "×",
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            MinWidth = 48
        };
        flyFastSlider.ValueChanged += (_, args) =>
        {
            _settings.FlyFastMultiplier = Math.Clamp(args.NewValue, 1.0, 10.0);
            flyFastValue.Text = args.NewValue.ToString("0.0", Loc.Culture) + "×";
            NotifyChanged();
        };
        flyFastRow.Children.Add(flyFastSlider);
        Grid.SetColumn(flyFastValue, 1);
        flyFastRow.Children.Add(flyFastValue);
        InfoPanel.Children.Add(flyFastRow);
        AddHint("settings.fly.hint");

        AddSectionHeader("settings.sync");
        AddCheckBox("settings.sync.mesh", _settings.SyncAnimMesh, value => _settings.SyncAnimMesh = value);
        AddCheckBox("settings.sync.camera", _settings.SyncAnimCamera, value => _settings.SyncAnimCamera = value);
        AddHint("settings.sync.hint");

        var unitLabel = new TextBlock
        {
            Text = Loc.T("settings.unit"),
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 8)
        };
        InfoPanel.Children.Add(unitLabel);

        var unitRow = new StackPanel { Orientation = Orientation.Horizontal };
        var cmButton = new ToggleButton
        {
            Content = Loc.T("settings.unit.cm"),
            Style = (Style)FindResource("SegmentToggle"),
            IsChecked = _settings.MeasureUnit != "ft",
            MinWidth = 150
        };
        var ftButton = new ToggleButton
        {
            Content = Loc.T("settings.unit.ft"),
            Style = (Style)FindResource("SegmentToggle"),
            IsChecked = _settings.MeasureUnit == "ft",
            MinWidth = 135,
            Margin = new Thickness(6, 0, 0, 0)
        };
        cmButton.Click += (_, _) => SetUnit("cm", cmButton, ftButton);
        ftButton.Click += (_, _) => SetUnit("ft", cmButton, ftButton);
        unitRow.Children.Add(cmButton);
        unitRow.Children.Add(ftButton);
        InfoPanel.Children.Add(unitRow);
        AddHint("settings.unit.hint");
        _ = _sceneSettings;
    }

    // ------------------------------------------------------------------ Appearance tab

    private void BuildAppearanceTab()
    {
        InfoPanel.Children.Clear();

        AddSectionHeader("settings.appearance.theme");
        var themeWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        var themeButtons = new List<(ToggleButton Button, string Id)>();
        void RefreshThemeChecks()
        {
            foreach (var (button, id) in themeButtons)
                button.IsChecked = string.Equals(_settings.Theme, id, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var (id, key) in ThemeManager.Available)
        {
            var preview = ThemeManager.Preview(id);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(preview.Bg)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(preview.Panel)),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new Border
            {
                Width = 8,
                Height = 12,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(preview.Accent)),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock { Text = Loc.T(key), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var button = new ToggleButton
            {
                Content = content,
                Style = (Style)FindResource("SegmentToggle"),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 6, 6),
                Tag = id
            };
            AutomationProperties.SetAutomationId(button, "Theme_" + id);
            string chosen = id;
            button.Click += (_, _) =>
            {
                _settings.Theme = chosen;
                ThemeManager.Apply(chosen);
                RefreshThemeChecks();
                NotifyChanged();
            };
            themeButtons.Add((button, id));
            themeWrap.Children.Add(button);
        }
        InfoPanel.Children.Add(themeWrap);
        RefreshThemeChecks();
        AddHint("settings.appearance.theme.hint");

        AddSectionHeader("settings.appearance.bgimage");
        var pathBlock = new TextBlock
        {
            FontSize = 12,
            Foreground = (Brush)FindResource("TextDimBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 8)
        };
        void RefreshBgText()
        {
            bool has = !string.IsNullOrWhiteSpace(_settings.BackgroundImagePath);
            pathBlock.Text = has ? _settings.BackgroundImagePath : Loc.T("settings.appearance.bgimage.none");
            ToolTipService.SetToolTip(pathBlock, has ? _settings.BackgroundImagePath : null);
        }
        RefreshBgText();
        InfoPanel.Children.Add(pathBlock);

        var bgRow = new StackPanel { Orientation = Orientation.Horizontal };
        var choose = new Button
        {
            Content = new TextBlock { Text = Loc.T("settings.appearance.bgimage.choose"), FontSize = 12.5 },
            Style = (Style)FindResource("PrimaryButton"),
            Padding = new Thickness(14, 8, 14, 8)
        };
        AutomationProperties.SetAutomationId(choose, "BackgroundImageChooseButton");
        choose.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = Loc.T("dlg.bgimage.title"),
                Filter = Loc.T("dlg.bgimageFilter"),
                CheckFileExists = true
            };
            if (!string.IsNullOrEmpty(_settings.LastDirectory) && Directory.Exists(_settings.LastDirectory))
                dlg.InitialDirectory = _settings.LastDirectory;
            if (dlg.ShowDialog(this) == true)
            {
                _settings.BackgroundImagePath = dlg.FileName;
                RefreshBgText();
                NotifyChanged();
            }
        };
        var clear = new Button
        {
            Content = new TextBlock { Text = Loc.T("settings.appearance.bgimage.clear"), FontSize = 12.5 },
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(8, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(clear, "BackgroundImageClearButton");
        clear.Click += (_, _) =>
        {
            _settings.BackgroundImagePath = "";
            RefreshBgText();
            NotifyChanged();
        };
        bgRow.Children.Add(choose);
        bgRow.Children.Add(clear);
        InfoPanel.Children.Add(bgRow);
        AddHint("settings.appearance.bgimage.hint");
    }

    private void SetUnit(string unit, ToggleButton cmButton, ToggleButton ftButton)
    {
        _settings.MeasureUnit = unit;
        cmButton.IsChecked = unit == "cm";
        ftButton.IsChecked = unit == "ft";
        NotifyChanged();
    }

    private void AddSectionHeader(string key)
    {
        InfoPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key).ToUpperInvariant(),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            Margin = new Thickness(0, 2, 0, 12)
        });
    }

    private void AddCheckBox(string key, bool value, Action<bool> apply)
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = Loc.T(key), FontSize = 13, Foreground = (Brush)FindResource("TextBrush") },
            Style = (Style)FindResource("DarkCheckBox"),
            IsChecked = value,
            Margin = new Thickness(0, 6, 0, 0)
        };
        AutomationProperties.SetAutomationId(check, key);
        check.Click += (_, _) => { apply(check.IsChecked == true); NotifyChanged(); };
        InfoPanel.Children.Add(check);
    }

    /// <summary>Finds a control in the general tab by its automation id (used by the automated UI tests).</summary>
    internal T? FindByAutomationId<T>(string automationId) where T : DependencyObject
    {
        T? Search(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent))
            {
                if (child is DependencyObject dep)
                {
                    if (dep is T typed && AutomationProperties.GetAutomationId(dep) == automationId) return typed;
                    var found = Search(dep);
                    if (found != null) return found;
                }
            }
            return null;
        }
        return Search(InfoPanel);
    }

    private void AddSubLabel(string key)
    {
        InfoPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key),
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(26, 10, 0, 7)
        });
    }

    private void AddHint(string key)
    {
        InfoPanel.Children.Add(new TextBlock
        {
            Text = Loc.T(key),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
            Margin = new Thickness(26, 4, 0, 6)
        });
    }

    // ------------------------------------------------------------------ Shortcut tab (single tab, grouped by category)

    private void BuildShortcutTab()
    {
        ShortcutPanel.Children.Clear();

        var header = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        header.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.shortcuts").ToUpperInvariant(),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var reset = new Button
        {
            Content = new TextBlock { Text = Loc.T("settings.shortcuts.reset"), FontSize = 11.5 },
            Style = (Style)FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(8, 3, 8, 3)
        };
        reset.Click += (_, _) =>
        {
            CancelRecording();
            Shortcuts.ResetAll();
            BuildShortcutTab();
            NotifyChanged();
        };
        header.Children.Add(reset);
        ShortcutPanel.Children.Add(header);

        ShortcutPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.shortcuts.hint"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextFaintBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
            Margin = new Thickness(0, 0, 0, 8)
        });

        foreach (string category in Shortcuts.Categories)
        {
            ShortcutPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("sc.cat." + category).ToUpperInvariant(),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                Margin = new Thickness(0, 14, 0, 7)
            });
            foreach (var action in Shortcuts.Actions)
            {
                if (action.Category != category) continue;
                ShortcutPanel.Children.Add(BuildShortcutRow(action));
            }
        }
    }

    private Border BuildShortcutRow(ShortcutDef action)
    {
        var row = new Border
        {
            Background = (Brush)FindResource("PanelAltBrush"),
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 8, 8),
            Margin = new Thickness(0, 0, 0, 6)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = Loc.T("sc.act." + action.Id),
            FontSize = 12.5,
            Foreground = (Brush)FindResource("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        grid.Children.Add(label);

        string gesture = Shortcuts.GetGesture(action.Id);
        string text = string.IsNullOrEmpty(gesture) ? Loc.T("settings.shortcuts.none") : Shortcuts.Display(gesture);
        var button = new Button
        {
            Content = new TextBlock { Text = text, FontSize = 12, FontFamily = new FontFamily("Consolas, Segoe UI") },
            Style = (Style)FindResource("ActionButton"),
            MinWidth = 122,
            Padding = new Thickness(10, 5, 10, 5),
            Tag = action.Id,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(button, Loc.T("sc.act." + action.Id) + " " + text);
        button.Click += OnShortcutButtonClick;
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        row.Child = grid;
        return row;
    }

    private void OnShortcutButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string actionId } button) return;
        CancelRecording();
        if (button.Content is not TextBlock block) return;
        _recordingAction = actionId;
        _recordingButton = button;
        block.Text = Loc.T("settings.shortcuts.press");
        block.Foreground = (Brush)FindResource("LimeBrush");
        button.Focus();
        Keyboard.Focus(this);
    }

    private void CancelRecording()
    {
        if (_recordingAction == null) return;
        _recordingAction = null;
        _recordingButton = null;
        BuildShortcutTab();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingAction == null)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            return;
        }

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            CancelRecording();
            return;
        }
        if (Shortcuts.IsModifierKey(key)) return; // wait for the real key

        string actionId = _recordingAction;
        if (key == Key.Delete || key == Key.Back)
        {
            Shortcuts.SetGesture(actionId, "");
        }
        else
        {
            string gesture = Shortcuts.Canonical(key, Keyboard.Modifiers);
            if (gesture.Length == 0) return;
            Shortcuts.SetGesture(actionId, gesture);
        }
        _recordingAction = null;
        _recordingButton = null;
        BuildShortcutTab();
        NotifyChanged();
    }
}
