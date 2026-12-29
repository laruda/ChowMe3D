using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>Adds a chevron toggle to the header of a card so its content can be collapsed to save space.</summary>
public static class CardCollapse
{
    /// <summary>Attaches a collapse toggle to the card that contains <paramref name="title"/>.</summary>
    public static ToggleButton? AttachFromTitle(FrameworkElement title, bool expanded = true)
    {
        DependencyObject? current = title;
        while (current != null)
        {
            if (current is Border border) return Attach(border, title, expanded);
            current = LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>Adds a chevron toggle at the left of the card header. The content below the header is
    /// wrapped so it can be hidden without touching controls that were already collapsed.</summary>
    public static ToggleButton? Attach(Border card, FrameworkElement title, bool expanded = true)
    {
        if (card.Child is not Panel body || body.Children.Count == 0) return null;
        var toggle = new ToggleButton
        {
            Content = expanded ? "\u25BE" : "\u25B8",
            IsChecked = expanded,
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            FontSize = 10,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            ToolTip = Loc.T(expanded ? "card.collapse.tip" : "card.expand.tip")
        };
        if (Application.Current?.TryFindResource("CardCollapseToggle") is Style style) toggle.Style = style;

        FrameworkElement? header = null;
        DependencyObject? current = title;
        while (current != null && !ReferenceEquals(current, body))
        {
            if (current is FrameworkElement element && ReferenceEquals(element.Parent, body))
            {
                header = element;
                break;
            }
            current = LogicalTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;
        }
        if (header == null) return null;

        if (ReferenceEquals(header, title))
        {
            int titleIndex = body.Children.IndexOf(title);
            if (titleIndex < 0) return null;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            body.Children.RemoveAt(titleIndex);
            row.Children.Add(toggle);
            row.Children.Add(title);
            body.Children.Insert(titleIndex, row);
            header = row;
        }
        else if (title.Parent is Panel titlePanel)
        {
            // The header row is a panel (usually a Grid): place the chevron at its left and shift the title.
            title.Margin = new Thickness(title.Margin.Left + 20, title.Margin.Top, title.Margin.Right, title.Margin.Bottom);
            Grid.SetColumn(toggle, Grid.GetColumn(title));
            Grid.SetRow(toggle, Grid.GetRow(title));
            titlePanel.Children.Add(toggle);
        }
        else
        {
            return null;
        }

        int headerIndex = body.Children.IndexOf(header);
        if (headerIndex < 0) return null;
        var content = new StackPanel();
        while (body.Children.Count > headerIndex + 1)
        {
            var child = body.Children[headerIndex + 1];
            body.Children.RemoveAt(headerIndex + 1);
            content.Children.Add(child);
        }
        body.Children.Add(content);
        content.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        toggle.Click += (_, _) =>
        {
            bool open = toggle.IsChecked == true;
            content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = open ? "\u25BE" : "\u25B8";
            toggle.ToolTip = Loc.T(open ? "card.collapse.tip" : "card.expand.tip");
        };
        return toggle;
    }
}
