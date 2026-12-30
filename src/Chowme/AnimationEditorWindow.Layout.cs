using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Chowme.Controls;
using Chowme.Services;

namespace Chowme;

/// <summary>Animation Editor window layout profiles: menu of saved layouts, default layout and reset.</summary>
public partial class AnimationEditorWindow
{
    private void SaveDockLayout()
    {
        _appSettings.AnimationEditorDockLayout = Dock.Layout.ToJson();
        _appSettings.Save();
    }

    private void OnLayoutButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = BuildLayoutMenu();
        menu.PlacementTarget = LayoutButton;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private ContextMenu BuildLayoutMenu()
    {
        var menu = new ContextMenu();
        string current = Dock.Layout.ToJson();
        string defaultJson = DockLayout.CreateDefault().ToJson();
        var profiles = DockProfileStore.Load(AppSettings.YoinkEditorLayoutProfilesPath);

        menu.Items.Add(MakeItem(Checked(current == defaultJson, Loc.T("yoink.editor.layout.default")), () => ApplyLayout(defaultJson)));
        if (profiles.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeHeader(Loc.T("yoink.editor.layout.profiles")));
            foreach (var pair in profiles.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                string json = pair.Value;
                menu.Items.Add(MakeItem(Checked(current == json, pair.Key), () => ApplyLayout(json)));
            }
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem(Loc.T("yoink.editor.layout.save"), OnSaveLayoutProfile));
        if (profiles.Count > 0)
            menu.Items.Add(MakeItem(Loc.T("yoink.editor.layout.delete"), () => OnDeleteLayoutProfile(profiles.Keys.ToList())));
        menu.Items.Add(MakeItem(Loc.T("yoink.editor.layout.reset"), ResetLayoutToDefault));
        return menu;
    }

    private void ApplyLayout(string json)
    {
        if (!Dock.TryLoadLayout(json)) return;
        _previewMaximized = false;
        UpdatePreviewMaxButton();
        SaveDockLayout();
        SyncIkPanelWithLayout();
        if (IsLoaded)
        {
            Dispatcher.BeginInvoke(new Action(UpdateFrameWidth));
            Sheet.Focus();
        }
    }

    private void ResetLayoutToDefault()
    {
        Dock.ResetToDefault();
        _previewMaximized = false;
        UpdatePreviewMaxButton();
        SyncIkPanelWithLayout();
        if (IsLoaded)
        {
            Dispatcher.BeginInvoke(new Action(UpdateFrameWidth));
            Sheet.Focus();
        }
    }

    private void OnSaveLayoutProfile()
    {
        string? name = LayoutProfileDialog.AskName(this, Loc.T("yoink.editor.layout.dialog.title"),
            Loc.T("yoink.editor.layout.dialog.label"), Loc.T("yoink.editor.layout.dialog.empty"),
            Loc.T("yoink.editor.layout.dialog.save"));
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        var profiles = DockProfileStore.Load(AppSettings.YoinkEditorLayoutProfilesPath);
        profiles[name] = Dock.Layout.ToJson();
        DockProfileStore.Save(AppSettings.YoinkEditorLayoutProfilesPath, profiles);
    }

    private void OnDeleteLayoutProfile(IReadOnlyList<string> names)
    {
        string? picked = LayoutProfileDialog.Pick(this, Loc.T("yoink.editor.layout.delete"),
            Loc.T("yoink.editor.layout.dialog.deleteHint"), names);
        if (picked == null) return;
        var profiles = DockProfileStore.Load(AppSettings.YoinkEditorLayoutProfilesPath);
        if (profiles.Remove(picked)) DockProfileStore.Save(AppSettings.YoinkEditorLayoutProfilesPath, profiles);
    }

    private static MenuItem MakeItem(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem MakeHeader(string header) => new() { Header = header, IsEnabled = false };

    private static string Checked(bool active, string text) => active ? "\u2713 " + text : text;
}
