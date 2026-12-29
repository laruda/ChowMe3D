using System.Windows;
using System.Windows.Controls;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>Dialog to edit the Animation Editor shortcuts and pick the actions shown in the favorites bar.</summary>
public sealed class EditorShortcutsWindow : Window
{
    private readonly Dictionary<EditorCommand, TextBox> _boxes = new();
    private readonly Dictionary<EditorCommand, CheckBox> _favorites = new();
    private readonly Button _ok;

    public Dictionary<EditorCommand, string> ShortcutTexts { get; } = new();
    public HashSet<EditorCommand> FavoriteCommands { get; } = new();

    public EditorShortcutsWindow(IReadOnlyDictionary<EditorCommand, string> current, IReadOnlySet<EditorCommand> favorites)
    {
        Title = Loc.T("yoink.editor.shortcuts.title");
        Width = 520;
        Height = 560;
        MinWidth = 420;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush?)Application.Current?.TryFindResource("PanelBrush") ?? SystemColors.ControlBrush;
        Foreground = (System.Windows.Media.Brush?)Application.Current?.TryFindResource("TextBrush") ?? SystemColors.ControlTextBrush;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 12.5;

        var root = new DockPanel();
        Content = root;

        var hint = new TextBlock
        {
            Text = Loc.T("yoink.editor.shortcuts.hint"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(14, 12, 14, 8),
            Foreground = (System.Windows.Media.Brush?)Application.Current?.TryFindResource("TextFaintBrush") ?? SystemColors.GrayTextBrush
        };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 12) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var cancel = new Button { Content = Loc.T("yoink.editor.shortcuts.cancel"), MinWidth = 86, Margin = new Thickness(0, 0, 8, 0), IsCancel = true, Padding = new Thickness(10, 4, 10, 4) };
        _ok = new Button { Content = Loc.T("yoink.editor.shortcuts.save"), MinWidth = 86, IsDefault = true, Padding = new Thickness(10, 4, 10, 4) };
        _ok.Click += OnOkClick;
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);
        root.Children.Add(buttons);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 0, 14, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        int row = 0;
        foreach (var command in Enum.GetValues<EditorCommand>())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string label = Loc.T(EditorCommandDefaults.LocKeys.TryGetValue(command, out var key) ? key : command.ToString());
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            var box = new TextBox { Text = current.TryGetValue(command, out var shortcut) ? shortcut : "", Margin = new Thickness(0, 4, 8, 4), Padding = new Thickness(4, 2, 4, 2) };
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            _boxes[command] = box;

            var fav = new CheckBox { Content = Loc.T("yoink.editor.shortcuts.favorite"), IsChecked = favorites.Contains(command), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(fav, row);
            Grid.SetColumn(fav, 2);
            grid.Children.Add(fav);
            _favorites[command] = fav;
            row++;
        }
        scroll.Content = grid;
        root.Children.Add(scroll);
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        foreach (var pair in _boxes)
        {
            string text = pair.Value.Text.Trim();
            if (text.Length > 0 && !YoinkShortcuts.TryParse(text, out _))
            {
                MessageBox.Show(this, Loc.F("yoink.editor.shortcuts.invalid", text), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                pair.Value.Focus();
                return;
            }
            ShortcutTexts[pair.Key] = text;
            if (_favorites[pair.Key].IsChecked == true) FavoriteCommands.Add(pair.Key);
        }
        DialogResult = true;
    }
}
