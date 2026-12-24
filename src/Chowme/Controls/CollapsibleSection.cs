using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Chowme.Controls;

/// <summary>Dark collapsible group: a header toggle and a body panel that holds the group controls.</summary>
public sealed class CollapsibleSection : StackPanel
{
    private readonly ToggleButton _header;
    private readonly TextBlock _chevron;
    private readonly StackPanel _body;

    public StackPanel Body => _body;
    public ToggleButton HeaderButton => _header;
    public bool IsExpanded { get; private set; }

    public event EventHandler? ExpandedChanged;

    public CollapsibleSection(string title, bool expanded = true, string? automationId = null)
    {
        Orientation = Orientation.Vertical;
        Margin = new Thickness(0, 8, 0, 2);

        var accent = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.White;
        var textBrush = Application.Current?.TryFindResource("TextDimBrush") as Brush ?? Brushes.White;

        _chevron = new TextBlock
        {
            Text = expanded ? "\u25BE" : "\u25B8",
            FontSize = 11,
            Foreground = accent,
            Width = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        var titleBlock = new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = textBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var headerContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        headerContent.Children.Add(_chevron);
        headerContent.Children.Add(titleBlock);

        _header = new ToggleButton
        {
            Content = headerContent,
            IsChecked = expanded,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = Application.Current?.TryFindResource("CollapsibleHeader") as Style,
            FocusVisualStyle = null
        };
        if (!string.IsNullOrEmpty(automationId)) AutomationProperties.SetAutomationId(_header, automationId);
        _header.Click += (_, _) =>
        {
            IsExpanded = _header.IsChecked == true;
            ApplyState();
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        };

        _body = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(2, 8, 0, 2),
            Visibility = expanded ? Visibility.Visible : Visibility.Collapsed
        };

        IsExpanded = expanded;
        Children.Add(_header);
        Children.Add(_body);
    }

    private void ApplyState()
    {
        _chevron.Text = IsExpanded ? "\u25BE" : "\u25B8";
        _body.Visibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }
}
