using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Chowme;

/// <summary>Small themed modal dialogs for the Animation Editor layout profiles: ask a profile name
/// (save current layout) or pick a saved profile (delete).</summary>
public sealed class LayoutProfileDialog : Window
{
    private bool _accepted;
    private string? _picked;

    private LayoutProfileDialog(Window owner, string title)
    {
        Owner = owner;
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brush("PanelBrush", Brushes.Black);
        Foreground = Brush("TextBrush", Brushes.White);
        FontFamily = owner.FontFamily;
        FontSize = 13;
        UseLayoutRounding = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _accepted = false;
                Close();
            }
        };
    }

    /// <summary>Asks for a profile name. Returns null when the user cancels.</summary>
    public static string? AskName(Window owner, string title, string labelText, string emptyText, string saveText)
    {
        var dialog = new LayoutProfileDialog(owner, title);
        var body = new StackPanel { MinWidth = 300 };
        body.Children.Add(new TextBlock
        {
            Text = labelText,
            FontSize = 11.5,
            Foreground = Brush("TextDimBrush", Brushes.LightGray),
            Margin = new Thickness(0, 0, 0, 6)
        });
        var box = new TextBox
        {
            Style = owner.TryFindResource("YoinkField") as Style,
            Height = 28,
            MaxLength = 40
        };
        body.Children.Add(box);
        var error = new TextBlock
        {
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 110, 110)),
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed
        };
        body.Children.Add(error);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        void Accept()
        {
            string name = box.Text.Trim();
            if (name.Length == 0)
            {
                error.Text = emptyText;
                error.Visibility = Visibility.Visible;
                box.Focus();
                return;
            }
            dialog._picked = name;
            dialog._accepted = true;
            dialog.Close();
        }
        var save = new Button
        {
            Content = saveText,
            Style = owner.TryFindResource("ActionButton") as Style,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        save.Click += (_, _) => Accept();
        var cancel = new Button
        {
            Content = Services.Loc.T("btn.cancel"),
            Style = owner.TryFindResource("ActionButton") as Style,
            Padding = new Thickness(14, 6, 14, 6)
        };
        cancel.Click += (_, _) => { dialog._accepted = false; dialog.Close(); };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Accept();
                e.Handled = true;
            }
        };
        dialog.Content = Wrap(dialog, title, body);
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowDialog();
        return dialog._accepted ? dialog._picked : null;
    }

    /// <summary>Shows a list of profiles to pick one. Returns null when the user cancels.</summary>
    public static string? Pick(Window owner, string title, string hint, IReadOnlyList<string> names)
    {
        var dialog = new LayoutProfileDialog(owner, title);
        var body = new StackPanel { MinWidth = 300, MaxWidth = 420 };
        body.Children.Add(new TextBlock
        {
            Text = hint,
            FontSize = 11.5,
            Foreground = Brush("TextDimBrush", Brushes.LightGray),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        });
        foreach (var name in names)
        {
            string chosen = name;
            var button = new Button
            {
                Content = name,
                Style = owner.TryFindResource("ActionButton") as Style,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 6, 0, 0)
            };
            button.Click += (_, _) =>
            {
                dialog._picked = chosen;
                dialog._accepted = true;
                dialog.Close();
            };
            body.Children.Add(button);
        }
        var cancel = new Button
        {
            Content = Services.Loc.T("btn.cancel"),
            Style = owner.TryFindResource("ActionButton") as Style,
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        cancel.Click += (_, _) => { dialog._accepted = false; dialog.Close(); };
        body.Children.Add(cancel);
        dialog.Content = Wrap(dialog, title, body);
        dialog.ShowDialog();
        return dialog._accepted ? dialog._picked : null;
    }

    private static FrameworkElement Wrap(Window dialog, string title, UIElement body)
    {
        var panel = new StackPanel { Margin = new Thickness(18) };
        var titleBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
        titleBar.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("TextBrush", Brushes.White)
        });
        titleBar.MouseLeftButtonDown += (_, _) => { try { dialog.DragMove(); } catch { /* not on the title bar */ } };
        panel.Children.Add(titleBar);
        panel.Children.Add(body);
        return new Border
        {
            BorderBrush = Brush("BorderBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            Background = Brush("PanelBrush", Brushes.Black),
            Child = panel
        };
    }

    private static Brush Brush(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;
}
