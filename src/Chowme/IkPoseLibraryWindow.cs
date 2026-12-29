using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>IK pose library with text search, thumbnails and tags. Applies a pose and warns about missing bones.</summary>
public sealed class IkPoseLibraryWindow : Window
{
    private readonly IkRigStore _store;
    private readonly Action<string> _apply;
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly TextBlock _info;

    public IkPoseLibraryWindow(IkRigStore store, string initialQuery, Action<string> apply)
    {
        _store = store;
        _apply = apply;
        Title = Loc.T("yoink.editor.ik.pose.lib.title");
        Width = 420;
        Height = 460;
        MinWidth = 320;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new TextBlock { Text = Loc.T("yoink.editor.ik.pose.search"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        _search = new TextBox { Width = 190, Text = initialQuery ?? "" };
        _search.TextChanged += (_, _) => Reload();
        top.Children.Add(_search);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var applyButton = new Button { Content = Loc.T("yoink.editor.ik.pose.apply"), MinWidth = 84, Margin = new Thickness(0, 0, 6, 0) };
        applyButton.Click += (_, _) => ApplySelected();
        var deleteButton = new Button { Content = Loc.T("yoink.editor.ik.pose.delete"), MinWidth = 84, Margin = new Thickness(0, 0, 6, 0) };
        deleteButton.Click += (_, _) => DeleteSelected();
        var closeButton = new Button { Content = Loc.T("yoink.editor.ik.pose.close"), MinWidth = 84 };
        closeButton.Click += (_, _) => Close();
        buttons.Children.Add(applyButton);
        buttons.Children.Add(deleteButton);
        buttons.Children.Add(closeButton);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        _info = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        DockPanel.SetDock(_info, Dock.Bottom);
        root.Children.Add(_info);
        _list = new ListBox { Margin = new Thickness(0, 0, 0, 0) };
        _list.MouseDoubleClick += (_, _) => ApplySelected();
        root.Children.Add(_list);
        Content = root;
        Reload();
    }

    private void Reload()
    {
        _list.Items.Clear();
        var names = _store.SearchPresets(_search.Text);
        foreach (string name in names)
        {
            var record = _store.FindPreset(name);
            if (record == null) continue;
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var image = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 8, 0), Source = DecodeThumbnail(record.Thumbnail) };
            panel.Children.Add(image);
            var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textPanel.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
            string tags = (record.Tags ?? "").Trim();
            if (tags.Length > 0) textPanel.Children.Add(new TextBlock { Text = tags, Opacity = 0.7, FontSize = 11 });
            textPanel.Children.Add(new TextBlock
            {
                Text = Loc.F("yoink.editor.ik.pose.meta", record.Limbs.Count, record.Limits.Count + record.Constraints.Count),
                Opacity = 0.6,
                FontSize = 10.5
            });
            panel.Children.Add(textPanel);
            _list.Items.Add(new ListBoxItem { Content = panel, Tag = name });
        }
        _info.Text = names.Count == 0 ? Loc.T("yoink.editor.ik.pose.empty") : Loc.F("yoink.editor.ik.pose.count", names.Count);
    }

    private string? SelectedName()
    {
        if (_list.SelectedItem is ListBoxItem item && item.Tag is string name) return name;
        return null;
    }

    private void ApplySelected()
    {
        string? name = SelectedName();
        if (name == null) { _info.Text = Loc.T("yoink.editor.ik.pose.select"); return; }
        _apply(name);
        Close();
    }

    private void DeleteSelected()
    {
        string? name = SelectedName();
        if (name == null) return;
        _store.RemovePreset(name);
        Reload();
    }

    private static ImageSource? DecodeThumbnail(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        try
        {
            byte[] bytes = Convert.FromBase64String(base64);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
