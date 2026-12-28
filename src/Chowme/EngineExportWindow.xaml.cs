using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Chowme.Core;
using Chowme.Services;
using ModeOption = Chowme.YoinkWindow.ModeOption;
using RenameDialog = Chowme.YoinkWindow.RenameDialog;

namespace Chowme;

/// <summary>Export window: export mode, format, FPS, frame range and file options, plus the engine export settings
/// (profiles, axes, scale, cleanup, textures, LODs, colliders and root motion). Export settings are saved at once in
/// the app settings; Yoink runs the export when this window asks for it.</summary>
public partial class EngineExportWindow : Window
{
    private readonly AppSettings _appSettings;
    private readonly ExportProfileCatalog _catalog;
    private ExportOptions _engineOptions = new();
    private bool _buildingEngineOptions;
    private bool _buildingExportControls;
    private bool _busy;
    private bool _canExportSelected;

    /// <summary>Raised when the user asks to export. The argument is true for "export only this" (selected added take).</summary>
    public event Action<bool>? ExportRequested;

    public EngineExportWindow(AppSettings appSettings)
    {
        _appSettings = appSettings;
        InitializeComponent();
        _catalog = new ExportProfileCatalog(AppSettings.ExportProfilesPath, _appSettings.ExportProfile);
        _engineOptions = ExportSettingsAdapter.Read(_appSettings);
        _buildingExportControls = true;
        try
        {
            ExportBatchCheck.IsChecked = _appSettings.YoinkExportBatch;
            ExportNoPromptCheck.IsChecked = _appSettings.YoinkExportNoPrompt;
        }
        finally
        {
            _buildingExportControls = false;
        }
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        RefreshLanguage();
        RebuildEngineOptions();
        Loaded += (_, _) => Activate();
    }

    public string ExportMode => SelectedMode(ExportModeCombo);
    public string ExportFormat => SelectedMode(ExportFormatCombo);
    public string ExportFps => SelectedMode(ExportFpsCombo);
    public int StartFrame => Math.Max(0, ParseIntField(ExportStartBox, 0));
    public int EndFrame => Math.Max(0, ParseIntField(ExportEndBox, 0));
    public bool Batch => ExportBatchCheck.IsChecked == true;
    public bool NoPrompt => ExportNoPromptCheck.IsChecked == true;
    public bool RealTangents => ExportRealTangentsCheck.IsChecked == true;

    /// <summary>Shows an export status message at the top of the window.</summary>
    public void SetStatus(string text) => ExportStatusText.Text = text;

    /// <summary>Enables or disables the export buttons while an export runs.</summary>
    public void SetBusy(bool busy)
    {
        _busy = busy;
        ExportButton.IsEnabled = !busy;
        ExportSelectedButton.IsEnabled = !busy && _canExportSelected;
    }

    /// <summary>Enables the "export only this" button when an added take is selected in Yoink.</summary>
    public void SetCanExportSelected(bool can)
    {
        _canExportSelected = can;
        ExportSelectedButton.IsEnabled = !_busy && can;
    }

    private void RefreshLanguage()
    {
        Title = $"{Loc.T("yoink.export.title")} — Chowme 3D";
        TitleText.Text = Loc.T("yoink.export.title");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("yoink.close"));
        ExportModeLabel.Text = Loc.T("yoink.export.mode");
        RebuildExportModes();
        ExportText.Text = Loc.T("yoink.export");
        ExportButton.ToolTip = Loc.T("yoink.export.tip");
        ExportSelectedText.Text = Loc.T("yoink.export.selectedAdded");
        ExportSelectedButton.ToolTip = Loc.T("yoink.export.selectedAdded.tip");
        ExportFormatLabel.Text = Loc.T("yoink.export.format");
        ExportFpsLabel.Text = Loc.T("yoink.export.fps");
        ExportStartLabel.Text = Loc.T("yoink.export.start");
        ExportEndLabel.Text = Loc.T("yoink.export.end");
        ExportRealTangentsText.Text = Loc.T("yoink.export.realTangents");
        ToolTipService.SetToolTip(ExportRealTangentsCheck, Loc.T("yoink.export.realTangents.tip"));
        ExportBatchText.Text = Loc.T("yoink.export.batch");
        ToolTipService.SetToolTip(ExportBatchCheck, Loc.T("yoink.export.batch.tip"));
        ExportNoPromptText.Text = Loc.T("yoink.export.noPrompt");
        ToolTipService.SetToolTip(ExportNoPromptCheck, Loc.T("yoink.export.noPrompt.tip"));
        ToolTipService.SetToolTip(ExportStartBox, Loc.T("yoink.export.range.tip"));
        ToolTipService.SetToolTip(ExportEndBox, Loc.T("yoink.export.range.tip"));
        RebuildExportFormats();
        EngineSectionTitle.Text = Loc.T("yoink.engine.title");
        EngineHint.Text = Loc.T("yoink.engine.hint");
        EngineProfileLabel.Text = Loc.T("yoink.engine.profile");
        EngineProfileSaveText.Text = Loc.T("yoink.engine.profile.save");
        ToolTipService.SetToolTip(EngineProfileSaveButton, Loc.T("yoink.engine.profile.save.tip"));
        EngineProfileDeleteText.Text = Loc.T("yoink.engine.profile.delete");
        ToolTipService.SetToolTip(EngineProfileDeleteButton, Loc.T("yoink.engine.profile.delete.tip"));
        EngineAxisLabel.Text = Loc.T("yoink.engine.axis");
        EngineScaleLabel.Text = Loc.T("yoink.engine.scale");
        ToolTipService.SetToolTip(EngineScaleBox, Loc.T("yoink.engine.scale.tip"));
        EngineForwardLabel.Text = Loc.T("yoink.engine.forward");
        EngineNamingLabel.Text = Loc.T("yoink.engine.naming");
        EnginePackLabel.Text = Loc.T("yoink.engine.pack");
        EngineLodsLabel.Text = Loc.T("yoink.engine.lods");
        ToolTipService.SetToolTip(EngineLodCombo, Loc.T("yoink.engine.lods.tip"));
        EngineStripText.Text = Loc.T("yoink.engine.stripPrefixes");
        EnginePruneText.Text = Loc.T("yoink.engine.pruneWeights");
        ToolTipService.SetToolTip(EngineTexturePackCombo, Loc.T("yoink.engine.textures.tip"));
        EngineFlipNormalText.Text = Loc.T("yoink.engine.flipNormal");
        EngineCollidersText.Text = Loc.T("yoink.engine.colliders");
        ToolTipService.SetToolTip(EngineCollidersCheck, Loc.T("yoink.engine.colliders.tip"));
        EngineRootMotionText.Text = Loc.T("yoink.engine.rootMotion");
        ToolTipService.SetToolTip(EngineRootMotionCheck, Loc.T("yoink.engine.rootMotion.tip"));
        EngineUnityScriptText.Text = Loc.T("yoink.engine.eventsScript");
        ToolTipService.SetToolTip(EngineUnityScriptCheck, Loc.T("yoink.engine.eventsScript.tip"));
        CloseFooterText.Text = Loc.T("yoink.close");
    }

    // ------------------------------------------------------------------ Export settings

    private void RebuildExportModes()
    {
        string current = (ExportModeCombo.SelectedItem as ModeOption)?.Value ?? _appSettings.YoinkExportMode;
        _buildingExportControls = true;
        try
        {
            var modes = new List<ModeOption>
            {
                new() { Value = "all", Label = Loc.T("yoink.export.mode.all") },
                new() { Value = "added", Label = Loc.T("yoink.export.mode.added") },
                new() { Value = "selected", Label = Loc.T("yoink.export.mode.selected") }
            };
            ExportModeCombo.ItemsSource = modes;
            ExportModeCombo.SelectedIndex = Math.Max(0, modes.FindIndex(m => m.Value == current));
        }
        finally
        {
            _buildingExportControls = false;
        }
    }

    private void RebuildExportFormats()
    {
        string currentFormat = (ExportFormatCombo.SelectedItem as ModeOption)?.Value ?? _appSettings.YoinkExportFormat;
        string currentFps = (ExportFpsCombo.SelectedItem as ModeOption)?.Value ?? _appSettings.YoinkExportFps;
        _buildingExportControls = true;
        try
        {
            var formats = new List<ModeOption>
            {
                new() { Value = "fbx", Label = "FBX" },
                new() { Value = "glb", Label = "GLB" },
                new() { Value = "vrm", Label = "VRM" }
            };
            ExportFormatCombo.ItemsSource = formats;
            ExportFormatCombo.SelectedIndex = Math.Max(0, formats.FindIndex(m => m.Value == currentFormat));
            var fpsOptions = new List<ModeOption>
            {
                new() { Value = "30", Label = "30" },
                new() { Value = "60", Label = "60" }
            };
            ExportFpsCombo.ItemsSource = fpsOptions;
            ExportFpsCombo.SelectedIndex = Math.Max(0, fpsOptions.FindIndex(m => m.Value == currentFps));
        }
        finally
        {
            _buildingExportControls = false;
        }
    }

    private void OnExportModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_buildingExportControls) return;
        if (ExportModeCombo.SelectedItem is ModeOption mode) RememberExportSettings(mode.Value, null, null, null);
    }

    /// <summary>Remembers the chosen export format and FPS so the next session starts with them.</summary>
    private void OnExportSettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_buildingExportControls) return;
        RememberExportSettings(null, (ExportFormatCombo.SelectedItem as ModeOption)?.Value, (ExportFpsCombo.SelectedItem as ModeOption)?.Value, null);
    }

    private void OnExportBatchChanged(object sender, RoutedEventArgs e) => RememberExportSettings(null, null, null, ExportBatchCheck.IsChecked == true);

    private void OnExportNoPromptChanged(object sender, RoutedEventArgs e) => RememberExportSettings(null, null, null, null, ExportNoPromptCheck.IsChecked == true);

    private void RememberExportSettings(string? mode, string? format, string? fps, bool? batch, bool? noPrompt = null)
    {
        bool changed = false;
        if (mode != null && _appSettings.YoinkExportMode != mode) { _appSettings.YoinkExportMode = mode; changed = true; }
        if (format != null && _appSettings.YoinkExportFormat != format) { _appSettings.YoinkExportFormat = format; changed = true; }
        if (fps != null && _appSettings.YoinkExportFps != fps) { _appSettings.YoinkExportFps = fps; changed = true; }
        if (batch != null && _appSettings.YoinkExportBatch != batch.Value) { _appSettings.YoinkExportBatch = batch.Value; changed = true; }
        if (noPrompt != null && _appSettings.YoinkExportNoPrompt != noPrompt.Value) { _appSettings.YoinkExportNoPrompt = noPrompt.Value; changed = true; }
        if (changed) _appSettings.Save();
    }

    private void ApplyFormatFps(string format, string fps)
    {
        _buildingExportControls = true;
        try
        {
            SelectMode(ExportFormatCombo, format);
            SelectMode(ExportFpsCombo, fps);
        }
        finally
        {
            _buildingExportControls = false;
        }
        RememberExportSettings(null, format, fps, null);
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ExportRequested?.Invoke(false);
    }

    private void OnExportSelectedClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ExportRequested?.Invoke(true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static int ParseIntField(TextBox box, int fallback)
    {
        string text = box.Text.Trim().Replace(',', '.');
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
            return (int)Math.Round(value);
        return fallback;
    }

    // ------------------------------------------------------------------ Engine export settings

    private void SaveEngineSettings()
    {
        _engineOptions.Normalize();
        ExportSettingsAdapter.Write(_appSettings, _catalog.SelectedName, _engineOptions);
        _appSettings.Save();
    }

    private void RebuildEngineOptions()
    {
        _buildingEngineOptions = true;
        try
        {
            var profileItems = _catalog.All().Select(p => new ModeOption { Value = p.Name, Label = p.Name }).ToList();
            EngineProfileCombo.ItemsSource = profileItems;
            EngineProfileCombo.SelectedItem = profileItems.FirstOrDefault(p => string.Equals(p.Value, _catalog.SelectedName, StringComparison.OrdinalIgnoreCase))
                ?? profileItems.FirstOrDefault();
            EngineAxisCombo.ItemsSource = Options(
                ("yup", Loc.T("yoink.engine.axis.yup")),
                ("zup", Loc.T("yoink.engine.axis.zup")));
            EngineForwardCombo.ItemsSource = Options(
                ("negz", Loc.T("yoink.engine.forward.negz")),
                ("posz", Loc.T("yoink.engine.forward.posz")),
                ("posx", Loc.T("yoink.engine.forward.posx")));
            EngineNamingCombo.ItemsSource = Options(
                ("default", Loc.T("yoink.engine.naming.default")),
                ("unity", Loc.T("yoink.engine.naming.unity")));
            EngineTexturePackCombo.ItemsSource = Options(
                (ExportOptionCodec.TextureModeNone, Loc.T("yoink.engine.pack.none")),
                (ExportOptionCodec.TextureModePng, Loc.T("yoink.engine.pack.png")),
                (ExportOptionCodec.TextureModeOrm, Loc.T("yoink.engine.pack.orm")),
                (ExportOptionCodec.TextureModeMetallic, Loc.T("yoink.engine.pack.metallic")));
            EngineLodCombo.ItemsSource = Options(("0", "0"), ("1", "1"), ("2", "2"));
            ApplyEngineOptionsToControls();
            EngineProfileDeleteButton.IsEnabled = _catalog.SelectedIsCustom;
        }
        finally
        {
            _buildingEngineOptions = false;
        }
    }

    private static List<ModeOption> Options(params (string Value, string Label)[] items) =>
        items.Select(i => new ModeOption { Value = i.Value, Label = i.Label }).ToList();

    /// <summary>Writes the current options into the controls. The caller guards the change events.</summary>
    private void ApplyEngineOptionsToControls()
    {
        var values = ExportOptionValues.FromOptions(_engineOptions);
        SelectMode(EngineAxisCombo, values.Axis);
        SelectMode(EngineForwardCombo, values.Forward);
        SelectMode(EngineNamingCombo, values.Naming);
        SelectMode(EngineTexturePackCombo, ExportOptionCodec.TextureModeCode(_engineOptions));
        SelectMode(EngineLodCombo, Math.Clamp(values.Lods, 0, 2).ToString(CultureInfo.InvariantCulture));
        EngineScaleBox.Text = values.Scale.ToString("0.#####", CultureInfo.InvariantCulture);
        EngineStripCheck.IsChecked = values.StripBonePrefixes;
        EnginePruneCheck.IsChecked = values.PruneWeights;
        EngineFlipNormalCheck.IsChecked = values.FlipNormalGreen;
        EngineCollidersCheck.IsChecked = values.Colliders;
        EngineRootMotionCheck.IsChecked = values.SeparateRootMotion;
        EngineUnityScriptCheck.IsChecked = values.UnityEventsScript;
        ExportRealTangentsCheck.IsChecked = values.RealTangents;
    }

    private static void SelectMode(ComboBox combo, string value)
    {
        if (combo.ItemsSource is IEnumerable<ModeOption> items)
            combo.SelectedItem = items.FirstOrDefault(i => i.Value == value) ?? items.FirstOrDefault();
    }

    private static string SelectedMode(ComboBox combo) => (combo.SelectedItem as ModeOption)?.Value ?? "";

    private void ReadEngineOptionsFromControls()
    {
        _engineOptions.Axis = ExportOptionCodec.ParseAxis(SelectedMode(EngineAxisCombo));
        _engineOptions.Forward = ExportOptionCodec.ParseForward(SelectedMode(EngineForwardCombo));
        _engineOptions.Naming = ExportOptionCodec.ParseNaming(SelectedMode(EngineNamingCombo));
        ExportOptionCodec.ApplyTextureMode(_engineOptions, SelectedMode(EngineTexturePackCombo));
        if (int.TryParse(SelectedMode(EngineLodCombo), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lods))
            _engineOptions.LodLevels = lods;
        if (double.TryParse(EngineScaleBox.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double scale)
            && double.IsFinite(scale) && scale > 0)
            _engineOptions.Scale = (float)Math.Clamp(scale, 0.0001, 10000.0);
        _engineOptions.StripBonePrefixes = EngineStripCheck.IsChecked == true;
        _engineOptions.PruneWeights = EnginePruneCheck.IsChecked == true;
        _engineOptions.FlipNormalGreen = EngineFlipNormalCheck.IsChecked == true;
        _engineOptions.Colliders = EngineCollidersCheck.IsChecked == true;
        _engineOptions.SeparateRootMotion = EngineRootMotionCheck.IsChecked == true;
        _engineOptions.UnityEventsScript = EngineUnityScriptCheck.IsChecked == true;
        _engineOptions.RealTangents = ExportRealTangentsCheck.IsChecked == true;
        _engineOptions.Normalize();
    }

    private void OnEngineSelectionChanged(object sender, SelectionChangedEventArgs e) => CommitEngineOptions();
    private void OnEngineCheckChanged(object sender, RoutedEventArgs e) => CommitEngineOptions();
    private void OnEngineScaleChanged(object sender, TextChangedEventArgs e) => CommitEngineOptions();

    private void CommitEngineOptions()
    {
        if (_buildingEngineOptions) return;
        ReadEngineOptionsFromControls();
        SaveEngineSettings();
    }

    private void OnEngineScaleLostFocus(object sender, RoutedEventArgs e)
    {
        string text = EngineScaleBox.Text.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value <= 0)
        {
            _buildingEngineOptions = true;
            try { EngineScaleBox.Text = _engineOptions.Scale.ToString("0.#####", CultureInfo.InvariantCulture); }
            finally { _buildingEngineOptions = false; }
        }
    }

    private void ApplyEngineProfile(ExportProfile profile)
    {
        _catalog.Select(profile.Name);
        _engineOptions = profile.Options.Clone();
        _engineOptions.Normalize();
        _buildingEngineOptions = true;
        try
        {
            ApplyEngineOptionsToControls();
        }
        finally
        {
            _buildingEngineOptions = false;
        }
        ApplyFormatFps(profile.Format, profile.Fps);
        SaveEngineSettings();
    }

    private void OnEngineProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_buildingEngineOptions) return;
        var profile = _catalog.Select(SelectedMode(EngineProfileCombo));
        if (profile == null) return;
        ApplyEngineProfile(profile);
        EngineProfileDeleteButton.IsEnabled = _catalog.SelectedIsCustom;
    }

    private void OnSaveEngineProfileClick(object sender, RoutedEventArgs e)
    {
        ReadEngineOptionsFromControls();
        string? name = RenameDialog.Show(this, Loc.T("yoink.engine.profile.save"), Loc.T("yoink.engine.profile.name"),
            _catalog.SuggestName(), Loc.T("yoink.engine.profile.save"), Loc.T("yoink.rename.cancel"));
        if (string.IsNullOrWhiteSpace(name)) return;
        string format = ExportFormat.Length > 0 ? ExportFormat : "fbx";
        string fps = ExportFps.Length > 0 ? ExportFps : "30";
        _catalog.Save(name, format, fps, _engineOptions);
        SaveEngineSettings();
        RebuildEngineOptions();
    }

    private void OnDeleteEngineProfileClick(object sender, RoutedEventArgs e)
    {
        string name = SelectedMode(EngineProfileCombo);
        if (!_catalog.Delete(name))
        {
            EngineHint.Text = Loc.T("yoink.engine.profile.builtin");
            return;
        }
        var fallback = _catalog.Find("Default") ?? _catalog.All()[0];
        ApplyEngineProfile(fallback);
        RebuildEngineOptions();
    }
}
