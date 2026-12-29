using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Chowme.Core;
using Chowme.Rendering;
using Chowme.Services;
using Microsoft.Win32;

namespace Chowme;

/// <summary>Yoink creation tools: hand items / weapons (children of a bone), profiles, templates and empty animations.</summary>
public partial class YoinkWindow
{
    private sealed class HandItemListEntry
    {
        public HandItemInfo Info { get; init; } = null!;
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private sealed class ItemComboEntry
    {
        public string Value { get; init; } = "";
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    private ModelScene? _itemModel;
    private string _itemPath = "";
    private readonly List<HandItemInfo> _handItems = new();
    private readonly Dictionary<HandItemInfo, ModelScene> _itemModels = new();
    private ModelScene? _pristineTarget;
    private int _itemParentIndex = -1;
    private bool _updatingItemUi;
    private string _itemWarning = "";
    private (Vector3 Position, Quaternion Rotation, Vector3 Scale)? _copiedItemTransform;

    // Named hand item profiles stored in the settings.
    private Dictionary<string, List<HandItemConfig>> _handItemProfiles = new(StringComparer.OrdinalIgnoreCase);
    private bool _itemProfilesLoaded;
    private string _activeItemProfile = "";
    private bool _updatingItemProfiles;

    // Item adjust mode in the Animation Editing panel (select in the view, move/rotate/scale, save local transform).
    private bool _itemAdjustMode;
    private HandItemInfo? _itemAdjustSelected;
    private bool _itemDragging;
    private bool _itemDragHadTransform;
    private float _itemDragStartX, _itemDragStartY;
    private Vector3 _itemDragStartLocalPos;
    private Vector3 _itemDragStartLocalScale = Vector3.One;
    private Quaternion _itemDragStartLocalRot = Quaternion.Identity;
    private Vector3 _itemDragPlanePoint;
    private Vector3 _itemDragStartMouseWorld;
    private Vector3 _itemDragAxisOrigin;
    private Vector3 _itemDragAxisDir = Vector3.UnitX;
    private float _itemDragAxisStartS;
    private int _itemDragPreviewIndex = -1;
    private double _itemDragTime;

    // ------------------------------------------------------------------ Language and card UI

    private void RefreshItemLanguage()
    {
        EnsureItemProfilesLoaded();
        ItemTitle.Text = Loc.T("yoink.item.title");
        ItemHint.Text = Loc.T("yoink.item.hint");
        ItemParentLabel.Text = Loc.T("yoink.item.parent");
        ItemLoadText.Text = Loc.T("yoink.item.load");
        ItemRecentLabel.Text = Loc.T("yoink.item.recent");
        ItemProfileLabel.Text = Loc.T("yoink.itemProfile.label");
        ItemProfileSaveText.Text = Loc.T("yoink.itemProfile.save");
        ItemProfileDeleteText.Text = Loc.T("yoink.itemProfile.delete");
        ItemPosLabel.Text = Loc.T("yoink.item.pos");
        ItemRotLabel.Text = Loc.T("yoink.item.rot");
        ItemScaleLabel.Text = Loc.T("yoink.item.scale");
        ItemAddText.Text = Loc.T("yoink.item.add");
        ItemAddButton.ToolTip = Loc.T("yoink.item.add.tip");
        ItemRemoveText.Text = Loc.T("yoink.item.remove");
        ItemRemoveButton.ToolTip = Loc.T("yoink.item.remove.tip");
        ItemReparentText.Text = Loc.T("yoink.item.reparent");
        ItemReparentButton.ToolTip = Loc.T("yoink.item.reparent.tip");
        ItemAutoScaleText.Text = Loc.T("yoink.item.autoScale");
        ItemAutoScaleButton.ToolTip = Loc.T("yoink.item.autoScale.tip");
        ItemAlignText.Text = Loc.T("yoink.item.align");
        ItemAlignButton.ToolTip = Loc.T("yoink.item.align.tip");
        ItemKeyText.Text = Loc.T("yoink.item.key");
        ItemKeyButton.ToolTip = Loc.T("yoink.item.key.tip");
        ItemCopyText.Text = Loc.T("yoink.item.copyTransform");
        ItemPasteText.Text = Loc.T("yoink.item.pasteTransform");
        ItemHiddenText.Text = Loc.T("yoink.item.hidden");
        ItemLockText.Text = Loc.T("yoink.item.locked");
        ItemTemplateText.Text = Loc.T("yoink.item.templateAdd");
        ItemSeparateText.Text = Loc.T("yoink.item.separate");
        ItemSeparateCheck.IsChecked = _appSettings.YoinkHandItemsSeparateFiles;
        ToolTipService.SetToolTip(ItemSeparateCheck, Loc.T("yoink.item.separate.tip"));
        ToolTipService.SetToolTip(ItemLockCheck, Loc.T("yoink.item.lock.tip"));
        ToolTipService.SetToolTip(ItemHiddenCheck, Loc.T("yoink.item.hidden.tip"));
        NewAnimText.Text = Loc.T("yoink.emptyAnim.new");
        NewAnimButton.ToolTip = Loc.T("yoink.emptyAnim.new.tip");
        NewAnimDurationLabel.Text = Loc.T("yoink.emptyAnim.duration");
        NewAnimFpsLabel.Text = Loc.T("yoink.emptyAnim.fps");
        NewAnimLoopText.Text = Loc.T("yoink.emptyAnim.loop");
        NewAnimArmsText.Text = Loc.T("yoink.emptyAnim.arms");
        ToolTipService.SetToolTip(NewAnimArmsCheck, Loc.T("yoink.emptyAnim.arms.tip"));
        ItemAdjustText.Text = Loc.T("yoink.itemAdjust.button");
        ToolTipService.SetToolTip(ItemAdjustToggle, Loc.T("yoink.itemAdjust.tip"));
        ToolTipService.SetToolTip(ItemAdjustToolCombo, Loc.T("yoink.itemAdjust.tool.tip"));
        RebuildItemAdjustTools();
        RebuildItemTemplateCombo();
        RebuildNewAnimFpsCombo();
        RefreshItemRecentCombo();
        RefreshItemProfiles();
        RefreshItemUi();
    }

    private void RebuildNewAnimFpsCombo()
    {
        if (NewAnimFpsCombo == null) return;
        string current = (NewAnimFpsCombo.SelectedItem as ItemComboEntry)?.Value ?? "30";
        var items = new List<ItemComboEntry>
        {
            new() { Value = "24", Label = "24" },
            new() { Value = "30", Label = "30" },
            new() { Value = "60", Label = "60" }
        };
        NewAnimFpsCombo.ItemsSource = items;
        NewAnimFpsCombo.SelectedItem = items.FirstOrDefault(i => i.Value == current) ?? items[1];
    }

    private void RebuildItemTemplateCombo()
    {
        if (ItemTemplateCombo == null) return;
        string current = (ItemTemplateCombo.SelectedItem as ItemComboEntry)?.Value ?? "0";
        var items = new List<ItemComboEntry>();
        for (int kind = 0; kind < 4; kind++)
            items.Add(new ItemComboEntry { Value = kind.ToString(CultureInfo.InvariantCulture), Label = Loc.T(TemplateLocKey(kind)) });
        ItemTemplateCombo.ItemsSource = items;
        ItemTemplateCombo.SelectedItem = items.FirstOrDefault(i => i.Value == current) ?? items[0];
    }

    private static string TemplateLocKey(int kind) => kind switch
    {
        1 => "yoink.item.template.pistol",
        2 => "yoink.item.template.shield",
        3 => "yoink.item.template.lantern",
        _ => "yoink.item.template.sword"
    };

    private static string TemplateNodeName(int kind) => kind switch
    {
        1 => "Pistol",
        2 => "Shield",
        3 => "Lantern",
        _ => "Sword"
    };

    private void RebuildItemAdjustTools()
    {
        if (ItemAdjustToolCombo == null) return;
        string current = ItemAdjustToolValue();
        var items = new List<ModeOption>
        {
            new() { Value = "move", Label = Loc.T("yoink.itemAdjust.move") },
            new() { Value = "axisX", Label = Loc.T("yoink.itemAdjust.axisX") },
            new() { Value = "axisY", Label = Loc.T("yoink.itemAdjust.axisY") },
            new() { Value = "axisZ", Label = Loc.T("yoink.itemAdjust.axisZ") },
            new() { Value = "rotate", Label = Loc.T("yoink.itemAdjust.rotate") },
            new() { Value = "rotX", Label = Loc.T("yoink.itemAdjust.rotX") },
            new() { Value = "rotY", Label = Loc.T("yoink.itemAdjust.rotY") },
            new() { Value = "rotZ", Label = Loc.T("yoink.itemAdjust.rotZ") },
            new() { Value = "scale", Label = Loc.T("yoink.itemAdjust.scale") }
        };
        ItemAdjustToolCombo.ItemsSource = items;
        ItemAdjustToolCombo.SelectedItem = items.FirstOrDefault(i => i.Value == current) ?? items[0];
    }

    private string ItemAdjustToolValue() => (ItemAdjustToolCombo?.SelectedItem as ModeOption)?.Value ?? "move";

    private string ItemAdjustToolName() => Loc.T(ItemAdjustToolValue() switch
    {
        "axisX" => "yoink.itemAdjust.axisX",
        "axisY" => "yoink.itemAdjust.axisY",
        "axisZ" => "yoink.itemAdjust.axisZ",
        "rotate" => "yoink.itemAdjust.rotate",
        "rotX" => "yoink.itemAdjust.rotX",
        "rotY" => "yoink.itemAdjust.rotY",
        "rotZ" => "yoink.itemAdjust.rotZ",
        "scale" => "yoink.itemAdjust.scale",
        _ => "yoink.itemAdjust.move"
    });

    private void RefreshItemParentCombo()
    {
        _updatingItemUi = true;
        try
        {
            ItemParentCombo.Items.Clear();
            int select = -1;
            if (_target != null)
            {
                for (int i = 0; i < _target.Nodes.Count; i++)
                {
                    ItemParentCombo.Items.Add(new BoneOption { NodeIndex = i, Label = $"{_target.Nodes[i].Name} [{i}]" });
                    if (i == _itemParentIndex) select = i;
                }
                if (select < 0 && _targetMap.TryGetValue(HumanBoneId.RightHand, out int rightHand)
                    && rightHand >= 0 && rightHand < _target.Nodes.Count)
                    select = rightHand;
                if (select < 0) select = HandItemTools.GuessHandNode(_target, true);
                if (select < 0 && ItemParentCombo.Items.Count > 0) select = 0;
            }
            ItemParentCombo.SelectedIndex = select;
            if (select >= 0) _itemParentIndex = select;
        }
        finally
        {
            _updatingItemUi = false;
        }
    }

    private HandItemInfo? SelectedItem => (ItemList.SelectedItem as HandItemListEntry)?.Info;

    private void SelectItemInList(HandItemInfo? info)
    {
        _updatingItemUi = true;
        try
        {
            int index = -1;
            if (info != null)
                for (int i = 0; i < ItemList.Items.Count; i++)
                    if (ItemList.Items[i] is HandItemListEntry entry && ReferenceEquals(entry.Info, info)) { index = i; break; }
            ItemList.SelectedIndex = index;
        }
        finally
        {
            _updatingItemUi = false;
        }
        UpdateItemButtons();
        UpdateItemOutline();
    }

    private void RefreshItemUi()
    {
        if (ItemTitle == null) return;
        EnsureItemProfilesLoaded();
        RefreshItemParentCombo();
        ItemFileText.Text = _itemModel == null
            ? Loc.T("yoink.item.noFile")
            : Loc.F("yoink.item.fileInfo", _itemModel.FileName, _itemModel.TotalTriangles);
        if (_target == null) ItemInfoText.Text = Loc.T("yoink.item.needTarget");
        else if (_handItems.Count == 0) ItemInfoText.Text = Loc.T("yoink.item.none");
        else ItemInfoText.Text = Loc.F("yoink.item.attachedCount", _handItems.Count);

        var previous = SelectedItem;
        _updatingItemUi = true;
        try
        {
            var entries = new List<HandItemListEntry>();
            foreach (var item in _handItems)
            {
                string parentName = _target != null && item.ParentNode >= 0 && item.ParentNode < _target.Nodes.Count
                    ? _target.Nodes[item.ParentNode].Name
                    : "?";
                string tags = "";
                if (item.Hidden) tags += " · " + Loc.T("yoink.item.hiddenTag");
                if (item.Locked) tags += " · " + Loc.T("yoink.item.lockedTag");
                entries.Add(new HandItemListEntry { Info = item, Label = $"{item.Name} → {parentName}{tags}" });
            }
            ItemList.ItemsSource = entries;
            int select = 0;
            if (previous != null)
            {
                int idx = entries.FindIndex(e => ReferenceEquals(e.Info, previous));
                if (idx >= 0) select = idx;
            }
            if (entries.Count > 0) ItemList.SelectedIndex = Math.Clamp(select, 0, entries.Count - 1);
        }
        finally
        {
            _updatingItemUi = false;
        }
        ApplyItemWarningUi();
        UpdateItemButtons();
        RefreshItemRecentCombo();
        RefreshItemProfiles();
        if (_itemAdjustMode)
        {
            if (_target == null || _handItems.Count == 0) SetItemAdjustMode(false, silent: true);
            else RefreshItemAdjustHandles();
        }
        UpdateItemOutline();
    }

    private void UpdateItemButtons()
    {
        var selected = SelectedItem;
        bool has = _target != null && selected != null;
        ItemAddButton.IsEnabled = _target != null && _itemModel != null && ItemParentCombo.SelectedItem != null;
        ItemLoadButton.IsEnabled = _target != null;
        ItemRemoveButton.IsEnabled = has;
        ItemReparentButton.IsEnabled = has && ItemParentCombo.SelectedItem != null;
        ItemAutoScaleButton.IsEnabled = has;
        ItemAlignButton.IsEnabled = has;
        ItemKeyButton.IsEnabled = has;
        ItemCopyButton.IsEnabled = has;
        ItemPasteButton.IsEnabled = has && _copiedItemTransform != null;
        ItemHiddenCheck.IsEnabled = has;
        ItemLockCheck.IsEnabled = has;
        ItemHiddenCheck.IsChecked = has && selected!.Hidden;
        ItemLockCheck.IsChecked = has && selected!.Locked;
        ItemTemplateButton.IsEnabled = _target != null && ItemParentCombo.SelectedItem != null;
        ItemAdjustToggle.IsEnabled = _target != null && _handItems.Count > 0;
        ItemProfileSaveButton.IsEnabled = _handItems.Count > 0;
        ItemProfileDeleteButton.IsEnabled = _activeItemProfile.Length > 0;
    }

    private void UpdateItemOutline()
    {
        if (_preview.Renderer == null) return;
        var selected = SelectedItem ?? _itemAdjustSelected;
        if (selected == null || selected.Hidden || _target == null)
        {
            _preview.SetOutlineMeshes(null);
            return;
        }
        var meshes = new List<int>();
        for (int m = selected.MeshStart; m < selected.MeshStart + selected.MeshCount && m < _target.Meshes.Count; m++) meshes.Add(m);
        _preview.SetOutlineMeshes(meshes.Count > 0 ? meshes : null);
    }

    private void ApplyItemWarningUi()
    {
        if (ItemWarningText == null) return;
        ItemWarningText.Text = _itemWarning;
        ItemWarningText.Visibility = _itemWarning.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Checks if the items overlap the body mesh (sampled vertices) and shows a warning.</summary>
    private void UpdateItemWarning()
    {
        if (_preview.Renderer == null) return;
        if (_target == null || _handItems.Count == 0)
        {
            _itemWarning = "";
            ApplyItemWarningUi();
            return;
        }
        int index = _preview.AnimationIndex;
        double time = _preview.AnimationTime;
        HandItemTools.RecomputeBasePose(_target);
        var overlaps = HandItemTools.DetectItemOverlap(_target, _handItems);
        _itemWarning = overlaps.Count == 0 ? "" : Loc.F("yoink.item.overlapWarning", string.Join(", ", overlaps));
        ApplyItemWarningUi();
        if (_preview.IsRendererReady)
        {
            _preview.RefreshAnimations(index, false);
            if (index >= 0) _preview.SetAnimationTime(Math.Min(time, Math.Max(0, _preview.AnimationDuration)));
        }
    }

    private void RefreshPreviewAfterItemEdit()
    {
        int index = _preview.AnimationIndex;
        double time = _preview.AnimationTime;
        if (_preview.IsRendererReady)
        {
            _preview.RefreshAnimations(index, false);
            if (index >= 0) _preview.SetAnimationTime(Math.Min(time, Math.Max(0, _preview.AnimationDuration)));
        }
        RefreshItemAdjustHandles();
        UpdateItemOutline();
    }

    private void OnItemListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingItemUi) return;
        UpdateItemButtons();
        UpdateItemOutline();
        if (_itemAdjustMode && SelectedItem is { } info)
        {
            _itemAdjustSelected = info;
            RefreshItemAdjustHandles();
        }
    }

    private void OnItemParentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingItemUi) return;
        if (ItemParentCombo.SelectedItem is BoneOption option) _itemParentIndex = option.NodeIndex;
        UpdateItemButtons();
    }

    // ------------------------------------------------------------------ Recent item files

    private void RefreshItemRecentCombo()
    {
        if (ItemRecentCombo == null) return;
        _updatingItemUi = true;
        try
        {
            var items = new List<ItemComboEntry> { new() { Value = "", Label = Loc.T("yoink.item.recent.pick") } };
            foreach (string path in _appSettings.YoinkRecentItemFiles)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                items.Add(new ItemComboEntry { Value = path, Label = Path.GetFileName(path) });
            }
            ItemRecentCombo.ItemsSource = items;
            ItemRecentCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingItemUi = false;
        }
    }

    private async void OnItemRecentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingItemUi) return;
        if (ItemRecentCombo?.SelectedItem is not ItemComboEntry entry || string.IsNullOrWhiteSpace(entry.Value)) return;
        string path = entry.Value;
        _updatingItemUi = true;
        try { ItemRecentCombo.SelectedIndex = 0; }
        finally { _updatingItemUi = false; }
        await LoadItemFileAsync(path);
    }

    // ------------------------------------------------------------------ Loading and attaching items

    private async void OnItemLoadClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.item.needTarget");
            return;
        }
        var dlg = CreateOpenDialog();
        dlg.Title = Loc.T("yoink.item.load");
        if (dlg.ShowDialog(this) != true) return;
        await LoadItemFileAsync(dlg.FileName);
    }

    private async Task LoadItemFileAsync(string path)
    {
        StatusText.Text = Loc.F("yoink.status.loading", Path.GetFileName(path));
        try
        {
            var model = await Task.Run(() => ModelLoader.Load(path));
            _itemModel = model;
            _itemPath = path;
            RememberDirectory(path);
            var recent = _appSettings.YoinkRecentItemFiles;
            recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, path);
            if (recent.Count > 8) recent.RemoveRange(8, recent.Count - 8);
            _appSettings.Save();
            StatusText.Text = Loc.F("yoink.item.fileInfo", model.FileName, model.TotalTriangles);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not load item model", ex);
            StatusText.Text = Loc.F("yoink.item.loadError", ex.Message);
        }
        RefreshItemUi();
    }

    private bool TryReadItemTransform(out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = new Vector3(ParseItemFloat(ItemPosXBox.Text, 0f), ParseItemFloat(ItemPosYBox.Text, 0f), ParseItemFloat(ItemPosZBox.Text, 0f));
        float rx = ParseItemFloat(ItemRotXBox.Text, 0f);
        float ry = ParseItemFloat(ItemRotYBox.Text, 0f);
        float rz = ParseItemFloat(ItemRotZBox.Text, 0f);
        rotation = Quaternion.CreateFromYawPitchRoll(ry * MathF.PI / 180f, rx * MathF.PI / 180f, rz * MathF.PI / 180f);
        float s = ParseItemFloat(ItemScaleBox.Text, 1f);
        if (!float.IsFinite(s) || s <= 0f) s = 1f;
        scale = new Vector3(s);
        return true;
    }

    private void OnItemAddClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.item.needTarget");
            return;
        }
        if (_itemModel == null)
        {
            StatusText.Text = Loc.T("yoink.item.needFile");
            return;
        }
        if (ItemParentCombo.SelectedItem is not BoneOption parent || parent.NodeIndex < 0)
        {
            StatusText.Text = Loc.T("yoink.item.needParent");
            return;
        }
        TryReadItemTransform(out var pos, out var rot, out var scale);
        string baseName = Path.GetFileNameWithoutExtension(_itemPath);
        try
        {
            var info = HandItemTools.Attach(_target, _itemModel, parent.NodeIndex, baseName, pos, rot, scale);
            info.SourcePath = _itemPath;
            _handItems.Add(info);
            _itemModels[info] = _itemModel;
            foreach (var anim in CollectAllAnimations()) HandItemTools.AddItemChannel(anim, info);
            RebuildTargetAnimations();
            _targetAttached = false;
            _preview.SetHighlightNode(-1);
            RefreshTargetAnimList(SelectedTargetIndex);
            RefreshItemUi();
            SelectItemInList(info);
            UpdateItemWarning();
            SaveHandItemSettings();
            StatusText.Text = Loc.F("yoink.item.added", info.Name, _target.Nodes[parent.NodeIndex].Name);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not attach item model", ex);
            StatusText.Text = Loc.F("yoink.item.loadError", ex.Message);
        }
    }

    private void OnItemTemplateAddClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.item.needTarget");
            return;
        }
        if (ItemParentCombo.SelectedItem is not BoneOption parent || parent.NodeIndex < 0)
        {
            StatusText.Text = Loc.T("yoink.item.needParent");
            return;
        }
        int kind = int.TryParse((ItemTemplateCombo.SelectedItem as ItemComboEntry)?.Value, out int parsed) ? parsed : 0;
        TryReadItemTransform(out var pos, out var rot, out var scale);
        try
        {
            var model = HandItemTools.BuildTemplate(kind, TemplateNodeName(kind));
            var info = HandItemTools.Attach(_target, model, parent.NodeIndex, TemplateNodeName(kind), pos, rot, scale);
            info.TemplateKind = kind;
            info.SourcePath = "";
            _handItems.Add(info);
            _itemModels[info] = model;
            foreach (var anim in CollectAllAnimations()) HandItemTools.AddItemChannel(anim, info);
            RebuildTargetAnimations();
            _targetAttached = false;
            _preview.SetHighlightNode(-1);
            RefreshTargetAnimList(SelectedTargetIndex);
            RefreshItemUi();
            SelectItemInList(info);
            UpdateItemWarning();
            SaveHandItemSettings();
            StatusText.Text = Loc.F("yoink.item.added", info.Name, _target.Nodes[parent.NodeIndex].Name);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Yoink: could not create template item", ex);
            StatusText.Text = Loc.F("yoink.item.loadError", ex.Message);
        }
    }

    private void OnItemRemoveClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || _handItems.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.item.none");
            return;
        }
        if (SelectedItem is not { } info)
        {
            StatusText.Text = Loc.T("yoink.item.noneSelected");
            return;
        }
        RemoveHandItemAt(_handItems.IndexOf(info));
    }

    private bool RemoveHandItemAt(int index)
    {
        if (_target == null || index < 0 || index >= _handItems.Count) return false;
        string removedName = _handItems[index].Name;
        var configs = new List<HandItemConfig>();
        var alignment = new List<HandItemInfo>();
        for (int i = 0; i < _handItems.Count; i++)
        {
            if (i == index) continue;
            configs.Add(ToConfig(_handItems[i]));
            alignment.Add(_handItems[i]);
        }
        if (!RebuildTargetWithConfigs(configs, alignment)) return false;
        StatusText.Text = Loc.F("yoink.item.removed", removedName);
        return true;
    }

    /// <summary>Rebuilds the target from its clean copy and attaches the given item configurations. When
    /// <paramref name="alignment"/> is given, each config corresponds to that old item and its animation channels
    /// are moved to the new node indices, keeping authored keys.</summary>
    private bool RebuildTargetWithConfigs(IReadOnlyList<HandItemConfig> configs, IReadOnlyList<HandItemInfo>? alignment)
    {
        if (_target == null || _pristineTarget == null) return false;
        var loaded = new List<(HandItemConfig Config, ModelScene Model, HandItemInfo? Old)>();
        for (int i = 0; i < configs.Count; i++)
        {
            var cfg = configs[i];
            HandItemInfo? old = alignment != null && i < alignment.Count ? alignment[i] : null;
            ModelScene? model = null;
            if (old != null && _itemModels.TryGetValue(old, out var cached)) model = cached;
            if (model == null && cfg.TemplateKind >= 0)
                model = HandItemTools.BuildTemplate(cfg.TemplateKind, string.IsNullOrWhiteSpace(cfg.Name) ? TemplateNodeName(cfg.TemplateKind) : cfg.Name);
            if (model == null && !string.IsNullOrWhiteSpace(cfg.Path) && File.Exists(cfg.Path))
            {
                try { model = ModelLoader.Load(cfg.Path); }
                catch (Exception ex) { ErrorLog.Write("Yoink: could not reload item model", ex); }
            }
            if (model == null) continue;
            loaded.Add((cfg, model, old));
        }

        var rebuilt = SceneCloner.Clone(_pristineTarget);
        int pristineCount = rebuilt.Nodes.Count;
        var mappings = new List<(int OldStart, int NewStart, int Count)>();
        _handItems.Clear();
        _itemModels.Clear();
        foreach (var (cfg, model, old) in loaded)
        {
            int parent = ResolveSavedParent(cfg, rebuilt);
            if (parent < 0) continue;
            Vector3 pos = ReadFloat3(cfg.Position, Vector3.Zero);
            Quaternion rot = ReadRotation(cfg.Rotation);
            Vector3 scale = ReadFloat3(cfg.Scale, Vector3.One);
            if (scale.LengthSquared() < 1e-10f) scale = Vector3.One;
            string baseName = string.IsNullOrWhiteSpace(cfg.Name)
                ? (string.IsNullOrWhiteSpace(cfg.Path) ? TemplateNodeName(Math.Max(cfg.TemplateKind, 0)) : Path.GetFileNameWithoutExtension(cfg.Path))
                : cfg.Name;
            try
            {
                var info = HandItemTools.Attach(rebuilt, model, parent, baseName, pos, rot, scale);
                if (!string.IsNullOrWhiteSpace(cfg.Path)) info.SourcePath = cfg.Path;
                info.Name = string.IsNullOrWhiteSpace(cfg.Name) ? info.Name : cfg.Name;
                info.TemplateKind = cfg.TemplateKind;
                info.Hidden = cfg.Hidden;
                info.Locked = cfg.Locked;
                if (cfg.Hidden) rebuilt.HiddenNodes.Add(info.RootNode);
                if (old != null) mappings.Add((old.NodeStart, info.NodeStart, old.NodeCount));
                _handItems.Add(info);
                _itemModels[info] = model;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Yoink: could not attach item while rebuilding", ex);
            }
        }

        _target = rebuilt;
        var anims = CollectAllAnimations();
        foreach (var anim in anims) RemapItemChannels(anim, pristineCount, mappings);
        foreach (var anim in anims)
            foreach (var info in _handItems) HandItemTools.AddItemChannel(anim, info);

        _itemAdjustSelected = null;
        _itemDragging = false;
        RebuildTargetAnimations();
        _targetAttached = false;
        _preview.SetHighlightNode(-1);
        RefreshTargetAnimList(SelectedTargetIndex);
        RefreshItemUi();
        if (_itemAdjustMode) RefreshItemAdjustHandles();
        UpdateItemWarning();
        SaveHandItemSettings();
        return true;
    }

    private static void RemapItemChannels(AnimationData anim, int pristineCount, List<(int OldStart, int NewStart, int Count)> mappings)
    {
        var kept = new List<AnimationChannelData>(anim.Channels.Count);
        foreach (var ch in anim.Channels)
        {
            if (ch.NodeIndex < pristineCount) { kept.Add(ch); continue; }
            foreach (var m in mappings)
            {
                if (ch.NodeIndex >= m.OldStart && ch.NodeIndex < m.OldStart + m.Count)
                {
                    ch.NodeIndex = m.NewStart + (ch.NodeIndex - m.OldStart);
                    kept.Add(ch);
                    break;
                }
            }
        }
        anim.Channels.Clear();
        anim.Channels.AddRange(kept);
    }

    private List<AnimationData> CollectAllAnimations()
    {
        var anims = new List<AnimationData>();
        void Add(AnimationData? anim)
        {
            if (anim != null && !anims.Any(a => ReferenceEquals(a, anim))) anims.Add(anim);
        }
        foreach (var anim in _originalAnims) Add(anim);
        foreach (var take in _addedTakes) Add(take.Animation);
        Add(_draft?.Animation);
        Add(_syncTake?.Animation);
        return anims;
    }

    // ------------------------------------------------------------------ Item actions (reparent, scale, align, key, copy, hidden, lock)

    private void OnItemReparentClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info) return;
        if (ItemParentCombo.SelectedItem is not BoneOption parent || parent.NodeIndex < 0)
        {
            StatusText.Text = Loc.T("yoink.item.needParent");
            return;
        }
        if (parent.NodeIndex == info.ParentNode) return;
        if (!HandItemTools.Reparent(_target, info, parent.NodeIndex))
        {
            StatusText.Text = Loc.T("yoink.item.reparentFailed");
            return;
        }
        RefreshPreviewAfterItemEdit();
        RefreshItemUi();
        UpdateItemWarning();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.item.reparented", info.Name, _target.Nodes[parent.NodeIndex].Name);
    }

    private void OnItemAutoScaleClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info) return;
        float factor = ComputeAutoItemScale(info);
        if (!float.IsFinite(factor) || factor <= 0f) return;
        var newScale = new Vector3(factor);
        ApplyItemTransform(info, info.LocalPosition, info.LocalRotation, newScale);
        FillItemFields(info);
        RefreshPreviewAfterItemEdit();
        UpdateItemWarning();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.item.scaled", info.Name, factor);
    }

    private float ComputeAutoItemScale(HandItemInfo info)
    {
        if (_target == null || info.ParentNode < 0 || info.ParentNode >= _target.Nodes.Count) return 1f;
        var parent = _target.Nodes[info.ParentNode];
        float boneLength = 0f;
        foreach (int child in parent.Children)
        {
            if (child >= info.NodeStart && child < info.NodeStart + info.NodeCount) continue;
            if (child < 0 || child >= _target.Nodes.Count) continue;
            boneLength = _target.Nodes[child].BasePosition.Length();
            if (boneLength > 1e-5f) break;
        }
        if (boneLength <= 1e-5f)
        {
            int grand = parent.Parent;
            if (grand >= 0 && grand < _target.Nodes.Count) boneLength = parent.BasePosition.Length();
        }
        if (boneLength <= 1e-5f) boneLength = MathF.Max(_target.Bounds.Radius * 0.12f, 0.01f);
        float extent = 0f;
        for (int m = info.MeshStart; m < info.MeshStart + info.MeshCount && m < _target.Meshes.Count; m++)
            foreach (var v in _target.Meshes[m].Vertices)
            {
                float len = v.Position.Length();
                if (len > extent) extent = len;
            }
        if (extent <= 1e-5f) return 1f;
        return Math.Clamp(boneLength * 0.9f / extent, 0.001f, 1000f);
    }

    private void OnItemAlignClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info) return;
        ApplyItemTransform(info, info.LocalPosition, Quaternion.Identity, info.LocalScale);
        RefreshPreviewAfterItemEdit();
        FillItemFields(info);
        UpdateItemWarning();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.item.aligned", info.Name);
    }

    private void OnItemKeyClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info) return;
        int index = _preview.AnimationIndex;
        if (index < 0 || index >= _target.Animations.Count || !_target.Animations[index].Playable)
        {
            StatusText.Text = Loc.T("yoink.item.keyNeedAnim");
            return;
        }
        var anim = _target.Animations[index];
        double time = Math.Clamp(_preview.AnimationTime, 0, anim.Duration);
        double tps = anim.TicksPerSecond > 1e-9 ? anim.TicksPerSecond : (anim.Fps > 0 ? anim.Fps : 30);
        PushPoseEditUndo(index);
        HandItemTools.SetItemKey(anim, info, time * tps, info.LocalPosition, info.LocalRotation);
        if (index >= _originalAnims.Count)
        {
            int addedIndex = index - _originalAnims.Count;
            if (addedIndex >= 0 && addedIndex < _addedTakes.Count) _addedTakes[addedIndex].NeedsExport = true;
        }
        if (_preview.IsRendererReady)
        {
            _preview.RefreshAnimations(index, false);
            _preview.SetAnimationTime(Math.Min(time, Math.Max(0, _preview.AnimationDuration)));
        }
        StatusText.Text = Loc.F("yoink.item.keyed", info.Name);
    }

    private void OnItemCopyClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } info) return;
        _copiedItemTransform = (info.LocalPosition, info.LocalRotation, info.LocalScale);
        UpdateItemButtons();
        StatusText.Text = Loc.F("yoink.item.copied", info.Name);
    }

    private void OnItemPasteClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info || _copiedItemTransform is not { } t) return;
        ApplyItemTransform(info, t.Position, t.Rotation, t.Scale);
        FillItemFields(info);
        RefreshPreviewAfterItemEdit();
        UpdateItemWarning();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.item.pasted", info.Name);
    }

    private void OnItemHiddenClick(object sender, RoutedEventArgs e)
    {
        if (_target == null || SelectedItem is not { } info) return;
        bool hidden = ItemHiddenCheck.IsChecked == true;
        info.Hidden = hidden;
        if (hidden) _target.HiddenNodes.Add(info.RootNode);
        else _target.HiddenNodes.Remove(info.RootNode);
        _preview.InvalidateVisibility();
        RefreshPreviewAfterItemEdit();
        RefreshItemUi();
        SaveHandItemSettings();
    }

    private void OnItemLockClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } info) return;
        info.Locked = ItemLockCheck.IsChecked == true;
        RefreshItemUi();
        if (_itemAdjustMode) RefreshItemAdjustHandles();
        SaveHandItemSettings();
    }

    private void OnItemSeparateClick(object sender, RoutedEventArgs e)
    {
        _appSettings.YoinkHandItemsSeparateFiles = ItemSeparateCheck.IsChecked == true;
        _appSettings.Save();
    }

    // ------------------------------------------------------------------ Item profiles (saved in the settings)

    private void EnsureItemProfilesLoaded()
    {
        if (_itemProfilesLoaded) return;
        _itemProfilesLoaded = true;
        _activeItemProfile = _appSettings.YoinkActiveHandItemProfile ?? "";
        var profiles = new Dictionary<string, List<HandItemConfig>>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(_appSettings.YoinkHandItemProfilesJson))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<string, List<HandItemConfig>>>(_appSettings.YoinkHandItemProfilesJson);
                if (loaded != null)
                    foreach (var pair in loaded)
                        if (!string.IsNullOrWhiteSpace(pair.Key))
                            profiles[pair.Key] = pair.Value ?? new List<HandItemConfig>();
            }
            catch { /* ignore broken profile JSON */ }
        }
        _handItemProfiles = profiles;
    }

    private void SaveItemProfiles(bool saveSettings = true)
    {
        _appSettings.YoinkHandItemProfilesJson = _handItemProfiles.Count == 0 ? "" : JsonSerializer.Serialize(_handItemProfiles);
        _appSettings.YoinkActiveHandItemProfile = _activeItemProfile;
        if (saveSettings) _appSettings.Save();
    }

    private void RefreshItemProfiles()
    {
        if (ItemProfileCombo == null) return;
        EnsureItemProfilesLoaded();
        _updatingItemProfiles = true;
        try
        {
            var items = new List<ItemComboEntry> { new() { Value = "", Label = Loc.T("yoink.itemProfile.none") } };
            foreach (string name in _handItemProfiles.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                items.Add(new ItemComboEntry { Value = name, Label = name });
            ItemProfileCombo.ItemsSource = items;
            ItemProfileCombo.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Value, _activeItemProfile, StringComparison.OrdinalIgnoreCase)) ?? items[0];
            ItemProfileDeleteButton.IsEnabled = _activeItemProfile.Length > 0;
        }
        finally
        {
            _updatingItemProfiles = false;
        }
    }

    private void OnItemProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingItemProfiles) return;
        string next = (ItemProfileCombo.SelectedItem as ItemComboEntry)?.Value ?? "";
        if (string.Equals(next, _activeItemProfile, StringComparison.OrdinalIgnoreCase))
        {
            RefreshItemProfiles();
            return;
        }
        _activeItemProfile = next;
        _appSettings.YoinkActiveHandItemProfile = next;
        if (next.Length > 0 && _handItemProfiles.TryGetValue(next, out var configs))
        {
            if (_target != null)
            {
                RebuildTargetWithConfigs(configs, null);
                StatusText.Text = Loc.F("yoink.itemProfile.applied", next);
            }
        }
        SaveItemProfiles();
        RefreshItemProfiles();
    }

    private void OnItemProfileSaveClick(object sender, RoutedEventArgs e)
    {
        if (_handItems.Count == 0)
        {
            StatusText.Text = Loc.T("yoink.itemProfile.empty");
            return;
        }
        string initial = _activeItemProfile.Length > 0 ? _activeItemProfile : Loc.T("yoink.itemProfile.defaultName");
        string? name = RenameDialog.Show(this, Loc.T("yoink.itemProfile.saveTitle"), Loc.T("yoink.itemProfile.nameLabel"),
            initial, Loc.T("yoink.itemProfile.save"), Loc.T("yoink.itemProfile.cancel"));
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        _activeItemProfile = name;
        _handItemProfiles[name] = BuildItemConfigs();
        SaveItemProfiles();
        RefreshItemProfiles();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.itemProfile.saved", name);
    }

    private void OnItemProfileDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_activeItemProfile.Length == 0) return;
        string name = _activeItemProfile;
        _handItemProfiles.Remove(name);
        _activeItemProfile = "";
        SaveItemProfiles();
        RefreshItemProfiles();
        SaveHandItemSettings();
        StatusText.Text = Loc.F("yoink.itemProfile.deleted", name);
    }

    private List<HandItemConfig> BuildItemConfigs()
    {
        var list = new List<HandItemConfig>();
        if (_target == null) return list;
        foreach (var info in _handItems) list.Add(ToConfig(info));
        return list;
    }

    private HandItemConfig ToConfig(HandItemInfo info)
    {
        string parentBone = "";
        if (_target != null)
            foreach (var pair in _targetMap)
                if (pair.Value == info.ParentNode) { parentBone = pair.Key.ToString(); break; }
        string parentName = _target != null && info.ParentNode >= 0 && info.ParentNode < _target.Nodes.Count
            ? _target.Nodes[info.ParentNode].Name
            : "";
        return new HandItemConfig
        {
            Name = info.Name,
            Path = info.SourcePath,
            ParentBone = parentBone,
            ParentName = parentName,
            Position = new[] { info.LocalPosition.X, info.LocalPosition.Y, info.LocalPosition.Z },
            Rotation = new[] { info.LocalRotation.X, info.LocalRotation.Y, info.LocalRotation.Z, info.LocalRotation.W },
            Scale = new[] { info.LocalScale.X, info.LocalScale.Y, info.LocalScale.Z },
            Hidden = info.Hidden,
            Locked = info.Locked,
            TemplateKind = info.TemplateKind
        };
    }

    // ------------------------------------------------------------------ Saved hand-item settings and auto reload

    private void SaveHandItemSettings()
    {
        var configs = BuildItemConfigs();
        _appSettings.YoinkHandItemsJson = configs.Count == 0 ? "" : JsonSerializer.Serialize(configs);
        if (_activeItemProfile.Length > 0 && _handItemProfiles.ContainsKey(_activeItemProfile))
        {
            _handItemProfiles[_activeItemProfile] = configs;
            SaveItemProfiles(saveSettings: false);
        }
        _appSettings.YoinkActiveHandItemProfile = _activeItemProfile;
        _appSettings.Save();
    }

    private List<HandItemConfig> ReadSavedHandItems()
    {
        if (string.IsNullOrWhiteSpace(_appSettings.YoinkHandItemsJson)) return new List<HandItemConfig>();
        try { return JsonSerializer.Deserialize<List<HandItemConfig>>(_appSettings.YoinkHandItemsJson) ?? new List<HandItemConfig>(); }
        catch { return new List<HandItemConfig>(); }
    }

    /// <summary>Reloads the saved hand items (file or template, parent bone and local transform) into the loaded target.</summary>
    private async Task<int> ApplySavedHandItemsAsync()
    {
        var target = _target;
        if (target == null) return 0;
        EnsureItemProfilesLoaded();
        var saved = ReadSavedHandItems();
        if (saved.Count == 0) return 0;
        var models = new Dictionary<string, ModelScene>(StringComparer.OrdinalIgnoreCase);
        int applied = 0;
        foreach (var cfg in saved)
        {
            ModelScene? model = null;
            if (cfg.TemplateKind >= 0)
            {
                model = HandItemTools.BuildTemplate(cfg.TemplateKind, string.IsNullOrWhiteSpace(cfg.Name) ? TemplateNodeName(cfg.TemplateKind) : cfg.Name);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(cfg.Path) || !File.Exists(cfg.Path)) continue;
                if (!models.TryGetValue(cfg.Path, out model))
                {
                    try { model = await Task.Run(() => ModelLoader.Load(cfg.Path)); }
                    catch (Exception ex) { ErrorLog.Write("Yoink: could not reload saved hand item", ex); continue; }
                    if (!ReferenceEquals(_target, target)) return applied;
                    models[cfg.Path] = model;
                }
            }
            if (!ReferenceEquals(_target, target)) return applied;
            int parent = ResolveSavedParent(cfg, target);
            if (parent < 0) continue;
            var pos = ReadFloat3(cfg.Position, Vector3.Zero);
            var rot = ReadRotation(cfg.Rotation);
            var scale = ReadFloat3(cfg.Scale, Vector3.One);
            if (scale.LengthSquared() < 1e-10f) scale = Vector3.One;
            string baseName = string.IsNullOrWhiteSpace(cfg.Name)
                ? (string.IsNullOrWhiteSpace(cfg.Path) ? TemplateNodeName(Math.Max(cfg.TemplateKind, 0)) : Path.GetFileNameWithoutExtension(cfg.Path))
                : cfg.Name;
            try
            {
                var info = HandItemTools.Attach(target, model, parent, baseName, pos, rot, scale);
                if (!string.IsNullOrWhiteSpace(cfg.Path)) info.SourcePath = cfg.Path;
                info.Name = string.IsNullOrWhiteSpace(cfg.Name) ? info.Name : cfg.Name;
                info.TemplateKind = cfg.TemplateKind;
                info.Hidden = cfg.Hidden;
                info.Locked = cfg.Locked;
                if (cfg.Hidden) target.HiddenNodes.Add(info.RootNode);
                _handItems.Add(info);
                _itemModels[info] = model;
                foreach (var anim in CollectAllAnimations()) HandItemTools.AddItemChannel(anim, info);
                applied++;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Yoink: could not attach saved hand item", ex);
            }
        }
        if (applied > 0)
        {
            RebuildTargetAnimations();
            _targetAttached = false;
            RefreshItemUi();
        }
        return applied;
    }

    private int ResolveSavedParent(HandItemConfig saved, ModelScene target)
    {
        HumanBoneId bone = default;
        bool parsedBone = !string.IsNullOrWhiteSpace(saved.ParentBone) && Enum.TryParse(saved.ParentBone, out bone);
        if (parsedBone && _targetMap.TryGetValue(bone, out int mapped) && mapped >= 0 && mapped < target.Nodes.Count)
            return mapped;
        if (!string.IsNullOrWhiteSpace(saved.ParentName))
        {
            for (int i = 0; i < target.Nodes.Count; i++)
                if (string.Equals(target.Nodes[i].Name, saved.ParentName, StringComparison.OrdinalIgnoreCase)) return i;
            for (int i = 0; i < target.Nodes.Count; i++)
                if (target.Nodes[i].Name.Contains(saved.ParentName, StringComparison.OrdinalIgnoreCase)) return i;
        }
        // Automatic left/right hand detection when the new rig has no mapping for the saved hand bone.
        if (parsedBone)
        {
            string boneName = saved.ParentBone;
            if (boneName.Contains("Hand", StringComparison.OrdinalIgnoreCase))
            {
                int guessed = HandItemTools.GuessHandNode(target, boneName.StartsWith("Right", StringComparison.OrdinalIgnoreCase));
                if (guessed >= 0) return guessed;
            }
        }
        return -1;
    }

    private static Vector3 ReadFloat3(float[]? values, Vector3 fallback) =>
        values != null && values.Length >= 3 && float.IsFinite(values[0]) && float.IsFinite(values[1]) && float.IsFinite(values[2])
            ? new Vector3(values[0], values[1], values[2])
            : fallback;

    private static Quaternion ReadRotation(float[]? values)
    {
        if (values == null || values.Length < 4) return Quaternion.Identity;
        var q = new Quaternion(values[0], values[1], values[2], values[3]);
        if (!float.IsFinite(q.X) || !float.IsFinite(q.Y) || !float.IsFinite(q.Z) || !float.IsFinite(q.W) || q.LengthSquared() < 1e-12f)
            return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    // ------------------------------------------------------------------ Item adjust mode (Animation Editing)

    private void OnItemAdjustToggleClick(object sender, RoutedEventArgs e)
    {
        if (ItemAdjustToggle.IsChecked != true)
        {
            SetItemAdjustMode(false, silent: true);
            return;
        }
        if (_target == null || _handItems.Count == 0)
        {
            ItemAdjustToggle.IsChecked = false;
            StatusText.Text = Loc.T("yoink.itemAdjust.need");
            return;
        }
        if (_poseEditing) SetPoseEditMode(false, silent: true);
        SetItemAdjustMode(true);
    }

    private void OnItemAdjustToolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemAdjustToolCombo?.SelectedItem == null) return;
        if (_itemAdjustMode && _itemAdjustSelected != null)
            StatusText.Text = Loc.F("yoink.itemAdjust.selected", _itemAdjustSelected.Name, ItemAdjustToolName());
    }

    private void SetItemAdjustMode(bool enabled, bool silent = false)
    {
        _itemAdjustMode = enabled;
        if (ItemAdjustToggle.IsChecked != enabled) ItemAdjustToggle.IsChecked = enabled;
        if (!enabled)
        {
            _itemAdjustSelected = null;
            _itemDragging = false;
            if (!_poseEditing)
            {
                _preview.PoseEditMode = false;
                _preview.Renderer?.SetPoseHandles(null);
                _preview.Renderer?.SetPoseHover(-1);
            }
            if (!silent) StatusText.Text = Loc.T("yoink.itemAdjust.off");
            return;
        }
        _preview.PauseAnimation();
        _preview.PoseEditMode = true;
        _itemAdjustSelected = null;
        RefreshItemAdjustHandles();
        UpdateItemOutline();
        UpdatePlayButton();
        if (!silent) StatusText.Text = Loc.T("yoink.itemAdjust.on");
    }

    private void RefreshItemAdjustHandles()
    {
        var renderer = _preview.Renderer;
        if (!_itemAdjustMode || renderer == null)
        {
            if (!_poseEditing) renderer?.SetPoseHandles(null);
            return;
        }
        var roots = new List<int>();
        int selected = -1;
        foreach (var info in _handItems)
        {
            if (_target == null || info.Locked || info.RootNode < 0 || info.RootNode >= _target.Nodes.Count) continue;
            roots.Add(info.RootNode);
            if (ReferenceEquals(info, _itemAdjustSelected)) selected = info.RootNode;
        }
        renderer.SetPoseHandles(roots.Count > 0 ? roots : null, selected, -1);
    }

    private void OnItemAdjustHover(float x, float y)
    {
        var renderer = _preview.Renderer;
        if (!_itemAdjustMode || renderer == null) return;
        int node = renderer.PickPoseHandle(x, y);
        renderer.SetPoseHover(node);
    }

    private bool ItemAdjustStart(float x, float y)
    {
        if (!_itemAdjustMode || _target == null) return false;
        var renderer = _preview.Renderer;
        if (renderer == null) return false;
        HandItemInfo? hit = null;
        int node = renderer.PickPoseHandle(x, y);
        if (node >= 0)
        {
            var candidate = _handItems.FirstOrDefault(i => i.RootNode == node);
            if (candidate != null && !candidate.Locked) hit = candidate;
        }
        if (hit == null)
        {
            var candidate = PickItemAtMesh(renderer, x, y);
            if (candidate != null && !candidate.Locked) hit = candidate;
        }
        if (hit == null)
        {
            _itemAdjustSelected = null;
            RefreshItemAdjustHandles();
            UpdateItemOutline();
            return false;
        }
        _itemAdjustSelected = hit;
        _preview.PauseAnimation();
        _itemDragging = true;
        _itemDragHadTransform = false;
        _itemDragStartX = x;
        _itemDragStartY = y;
        _itemDragStartLocalPos = hit.LocalPosition;
        _itemDragStartLocalRot = hit.LocalRotation;
        _itemDragStartLocalScale = hit.LocalScale;
        _itemDragPreviewIndex = _preview.AnimationIndex;
        _itemDragTime = _preview.AnimationTime;
        if (!renderer.TryGetNodeWorldPosition(hit.RootNode, out _itemDragPlanePoint)) _itemDragPlanePoint = Vector3.Zero;
        if (!renderer.TryRayPlane(x, y, _itemDragPlanePoint, renderer.Camera.Forward, out _itemDragStartMouseWorld))
            _itemDragStartMouseWorld = _itemDragPlanePoint;
        if (TryGetAxisIndex(ItemAdjustToolValue(), out int axisIndex, out _))
        {
            int parent = _target.Nodes[hit.RootNode].Parent;
            Quaternion parentRot = Quaternion.Identity;
            if (parent >= 0 && parent < _target.Nodes.Count) renderer.TryGetNodeWorldRotation(parent, out parentRot);
            Vector3 unit = AxisUnit(axisIndex);
            _itemDragAxisOrigin = _itemDragPlanePoint;
            _itemDragAxisDir = Vector3.Normalize(Vector3.Transform(unit, parentRot));
            _itemDragAxisStartS = renderer.TryGetScreenRay(x, y, out var ro, out var rd)
                ? ClosestAxisParam(ro, rd, _itemDragAxisOrigin, _itemDragAxisDir)
                : 0f;
            if (!float.IsFinite(_itemDragAxisStartS)) _itemDragAxisStartS = 0f;
        }
        SelectItemInList(hit);
        RefreshItemAdjustHandles();
        StatusText.Text = Loc.F("yoink.itemAdjust.selected", hit.Name, ItemAdjustToolName());
        UpdatePlayButton();
        return true;
    }

    private HandItemInfo? PickItemAtMesh(Renderer renderer, float x, float y)
    {
        if (!renderer.PickMesh(x, y, out int meshIndex, out _)) return null;
        foreach (var info in _handItems)
            if (meshIndex >= info.MeshStart && meshIndex < info.MeshStart + info.MeshCount) return info;
        return null;
    }

    private static Vector3 AxisUnit(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;

    private static bool TryGetAxisIndex(string tool, out int axis, out bool rotate)
    {
        axis = -1;
        rotate = false;
        switch (tool)
        {
            case "axisX": axis = 0; return true;
            case "axisY": axis = 1; return true;
            case "axisZ": axis = 2; return true;
            case "rotX": axis = 0; rotate = true; return true;
            case "rotY": axis = 1; rotate = true; return true;
            case "rotZ": axis = 2; rotate = true; return true;
            default: return false;
        }
    }

    private static float ClosestAxisParam(Vector3 origin, Vector3 dir, Vector3 pointOnAxis, Vector3 axis)
    {
        Vector3 w0 = origin - pointOnAxis;
        float b = Vector3.Dot(dir, axis);
        float d = Vector3.Dot(dir, w0);
        float e = Vector3.Dot(axis, w0);
        float denom = 1f - b * b;
        if (MathF.Abs(denom) < 1e-5f) return float.NaN;
        return (e - b * d) / denom;
    }

    private void ItemAdjustDrag(float x, float y, float totalDx, float totalDy)
    {
        if (!_itemDragging || _itemAdjustSelected is not { } info || _target == null) return;
        var renderer = _preview.Renderer;
        if (renderer == null || info.RootNode < 0 || info.RootNode >= _target.Nodes.Count) return;
        int parent = _target.Nodes[info.RootNode].Parent;
        Quaternion parentRot = Quaternion.Identity;
        if (parent >= 0 && parent < _target.Nodes.Count) renderer.TryGetNodeWorldRotation(parent, out parentRot);
        string tool = ItemAdjustToolValue();
        Vector3 newPos = info.LocalPosition;
        Quaternion newRot = info.LocalRotation;
        Vector3 newScale = info.LocalScale;
        if (tool == "scale")
        {
            float factor = MathF.Exp((totalDx - totalDy) * 0.005f);
            Vector3 scaled = _itemDragStartLocalScale * Math.Clamp(factor, 0.02f, 50f);
            newScale = Vector3.Clamp(scaled, new Vector3(0.0001f), new Vector3(10000f));
        }
        else if (tool == "rotate")
        {
            var camera = renderer.Camera;
            const float radiansPerPixel = 0.01f;
            Quaternion worldDelta = Quaternion.CreateFromAxisAngle(camera.Up, totalDx * radiansPerPixel)
                                    * Quaternion.CreateFromAxisAngle(camera.Right, totalDy * radiansPerPixel);
            Quaternion localDelta = Quaternion.Conjugate(parentRot) * worldDelta * parentRot;
            newRot = localDelta * _itemDragStartLocalRot;
        }
        else if (TryGetAxisIndex(tool, out int axisIndex, out bool rotateTool))
        {
            Vector3 unit = AxisUnit(axisIndex);
            if (rotateTool)
            {
                newRot = Quaternion.CreateFromAxisAngle(unit, totalDx * 0.01f) * _itemDragStartLocalRot;
            }
            else
            {
                if (!renderer.TryGetScreenRay(x, y, out var rayOrigin, out var rayDir)) return;
                float s = ClosestAxisParam(rayOrigin, rayDir, _itemDragAxisOrigin, _itemDragAxisDir);
                if (!float.IsFinite(s)) return;
                newPos = _itemDragStartLocalPos + unit * (s - _itemDragAxisStartS);
            }
        }
        else
        {
            if (!renderer.TryRayPlane(x, y, _itemDragPlanePoint, renderer.Camera.Forward, out var mouseWorld)) return;
            Vector3 localDelta = Vector3.Transform(mouseWorld - _itemDragStartMouseWorld, Quaternion.Conjugate(parentRot));
            newPos = _itemDragStartLocalPos + localDelta;
        }
        if (!float.IsFinite(newPos.X) || !float.IsFinite(newPos.Y) || !float.IsFinite(newPos.Z)) return;
        if (!float.IsFinite(newRot.X) || !float.IsFinite(newRot.Y) || !float.IsFinite(newRot.Z) || !float.IsFinite(newRot.W)
            || newRot.LengthSquared() < 1e-12f) return;
        if (!float.IsFinite(newScale.X) || !float.IsFinite(newScale.Y) || !float.IsFinite(newScale.Z)) return;
        newRot = Quaternion.Normalize(newRot);
        if (Vector3.DistanceSquared(newPos, info.LocalPosition) < 1e-12f
            && MathF.Abs(Quaternion.Dot(newRot, info.LocalRotation)) > 0.9999999f
            && Vector3.DistanceSquared(newScale, info.LocalScale) < 1e-12f) return;
        ApplyItemTransform(info, newPos, newRot, newScale);
        _itemDragHadTransform = true;
        if (_preview.IsRendererReady)
        {
            _preview.RefreshAnimations(_itemDragPreviewIndex, false);
            if (_itemDragPreviewIndex >= 0)
                _preview.SetAnimationTime(Math.Min(_itemDragTime, Math.Max(0, _preview.AnimationDuration)));
        }
        RefreshItemAdjustHandles();
        UpdateItemOutline();
        FillItemFields(info);
        UpdatePlayButton();
        UpdateTimeline();
    }

    private void ItemAdjustEnd()
    {
        if (!_itemDragging) return;
        _itemDragging = false;
        if (_itemAdjustSelected is { } info && _itemDragHadTransform)
        {
            SaveHandItemSettings();
            FillItemFields(info);
            UpdateItemWarning();
            StatusText.Text = Loc.F("yoink.itemAdjust.saved", info.Name);
        }
        _itemDragHadTransform = false;
        RefreshItemAdjustHandles();
        UpdateItemOutline();
    }

    /// <summary>Writes a local transform and scale to the item node and updates the constant item keys of every
    /// animation so the preview and the exported clips show the adjustment.</summary>
    private void ApplyItemTransform(HandItemInfo info, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (_target == null || info.RootNode < 0 || info.RootNode >= _target.Nodes.Count) return;
        var node = _target.Nodes[info.RootNode];
        Vector3 oldPos = info.LocalPosition;
        Quaternion oldRot = info.LocalRotation;
        Vector3 oldScale = info.LocalScale;
        if (scale.LengthSquared() < 1e-10f) scale = Vector3.One;
        info.LocalPosition = position;
        info.LocalRotation = rotation;
        info.LocalScale = scale;
        node.BasePosition = position;
        node.BaseRotation = rotation;
        float factor = info.SourceScaleFactor > 0f ? info.SourceScaleFactor : 1f;
        node.BaseScale = scale * factor;
        node.BaseLocal = Matrix4x4.CreateScale(node.BaseScale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        foreach (var anim in CollectAllAnimations())
            HandItemTools.UpdateConstantItemChannel(anim, info, oldPos, oldRot, oldScale);
    }

    private void FillItemFields(HandItemInfo info)
    {
        ItemPosXBox.Text = FormatItemFloat(info.LocalPosition.X);
        ItemPosYBox.Text = FormatItemFloat(info.LocalPosition.Y);
        ItemPosZBox.Text = FormatItemFloat(info.LocalPosition.Z);
        ItemScaleBox.Text = FormatItemFloat(info.LocalScale.X);
    }

    private static string FormatItemFloat(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static float ParseItemFloat(string? text, float fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        string normalized = text.Trim().Replace(',', '.');
        return float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
            ? value
            : fallback;
    }

    // ------------------------------------------------------------------ Empty animation

    private HashSet<int> ArmHandBoneNodes()
    {
        var nodes = new HashSet<int>();
        if (_target == null) return nodes;
        foreach (var pair in _targetMap)
        {
            var id = pair.Key;
            bool arm = (id >= HumanBoneId.LeftShoulder && id <= HumanBoneId.LeftHand)
                       || (id >= HumanBoneId.RightShoulder && id <= HumanBoneId.RightHand)
                       || (id >= HumanBoneId.LeftThumbProximal && id <= HumanBoneId.RightLittleDistal);
            if (!arm) continue;
            if (pair.Value >= 0 && pair.Value < _target.Nodes.Count) nodes.Add(pair.Value);
        }
        return nodes;
    }

    /// <summary>Creates a new empty clip (rest pose keys) on the target so it can be animated from scratch.</summary>
    private void OnNewEmptyAnimationClick(object sender, RoutedEventArgs e)
    {
        if (_target == null)
        {
            StatusText.Text = Loc.T("yoink.item.needTarget");
            return;
        }
        if (_exporting) return;
        ClearDraft();
        float duration = Math.Clamp(ParseItemFloat(NewAnimDurationBox.Text, 1f), 0.1f, 60f);
        int fps = int.TryParse((NewAnimFpsCombo.SelectedItem as ItemComboEntry)?.Value, out int parsedFps) && parsedFps > 0 ? parsedFps : 30;
        bool loop = NewAnimLoopCheck.IsChecked == true;
        HashSet<int>? armBones = NewAnimArmsCheck.IsChecked == true ? ArmHandBoneNodes() : null;
        if (armBones != null && armBones.Count == 0) armBones = null;
        string name = UniqueAnimName(Loc.T("yoink.emptyAnim.defaultName"), null);
        var anim = HandItemTools.CreateEmptyAnimation(_target, name, duration, fps, _handItems, armBones);
        anim.Loop = loop;
        _addedTakes.Add(new AddedTake { Name = name, Animation = anim, Loop = loop, NeedsExport = true });
        if (_abMode == 1) { _abMode = 0; UpdateAbButton(); }
        RebuildTargetAnimations();
        RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1, name);
        RefreshItemUi();
        StatusText.Text = Loc.F("yoink.emptyAnim.created", name);
    }

    // ------------------------------------------------------------------ Full Yoink profile extras

    /// <summary>Stores the current hand items and the animations created in Yoink into a full profile.</summary>
    private void PopulateProfileExtras(YoinkProfile profile)
    {
        profile.HandItems = BuildItemConfigs();
        profile.AddedAnimations = new List<YoinkProfileAnimation>();
        foreach (var take in _addedTakes)
        {
            if (take.Source != null || take.Animation == null || !take.Animation.Playable) continue;
            profile.AddedAnimations.Add(YoinkProfileAnimation.FromAnimation(take.Animation));
        }
    }

    /// <summary>Applies the hand items and added animations of a full profile to the loaded target.</summary>
    private (int Items, int Animations) ApplyProfileExtras(YoinkProfile profile)
    {
        int items = 0, animations = 0;
        if (_target == null) return (0, 0);
        if (profile.HandItems != null && profile.HandItems.Count > 0)
        {
            if (RebuildTargetWithConfigs(profile.HandItems, null)) items = _handItems.Count;
        }
        if (profile.AddedAnimations != null && profile.AddedAnimations.Count > 0)
        {
            foreach (var saved in profile.AddedAnimations)
            {
                var anim = saved?.ToAnimation();
                if (anim == null || !anim.Playable) continue;
                string name = UniqueAnimName(string.IsNullOrWhiteSpace(saved!.Name) ? anim.Name : saved.Name, null);
                anim.Name = name;
                _addedTakes.Add(new AddedTake { Name = name, Animation = anim, Loop = anim.Loop, NeedsExport = true });
                animations++;
            }
            if (animations > 0)
            {
                RebuildTargetAnimations();
                RefreshTargetAnimList(_originalAnims.Count + _addedTakes.Count - 1);
            }
        }
        return (items, animations);
    }
}
