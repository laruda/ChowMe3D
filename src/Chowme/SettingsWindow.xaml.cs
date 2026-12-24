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
        check.Click += (_, _) => { apply(check.IsChecked == true); NotifyChanged(); };
        InfoPanel.Children.Add(check);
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
