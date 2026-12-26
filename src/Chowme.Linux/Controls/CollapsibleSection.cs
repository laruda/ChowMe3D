using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;

namespace Chowme.Linux.Controls;

/// <summary>Dark collapsible group: a header toggle and a body that holds the section controls.</summary>
public sealed class CollapsibleSection : StackPanel
{
    private readonly ToggleButton _header;
    private readonly TextBlock _chevron;
    private readonly TextBlock _title;
    private readonly ContentPresenter _body;

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<CollapsibleSection, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<CollapsibleSection, bool>(nameof(IsExpanded), true);

    public static readonly StyledProperty<object?> ContentProperty =
        AvaloniaProperty.Register<CollapsibleSection, object?>(nameof(Content));

    public event EventHandler? ExpandedChanged;

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    [Content]
    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public CollapsibleSection()
    {
        Orientation = Orientation.Vertical;
        Margin = new Thickness(0, 3, 0, 2);

        _chevron = new TextBlock
        {
            Text = "\u25BE",
            FontSize = 10,
            Width = 13,
            Foreground = new SolidColorBrush(Color.Parse("#9385FF")),
            VerticalAlignment = VerticalAlignment.Center
        };
        _title = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#8E96B8")),
            VerticalAlignment = VerticalAlignment.Center
        };
        var headerContent = new StackPanel { Orientation = Orientation.Horizontal };
        headerContent.Children.Add(_chevron);
        headerContent.Children.Add(_title);

        _header = new ToggleButton
        {
            Content = headerContent,
            IsChecked = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 5),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        _header.Classes.Add("collapsible");
        _header.Click += (_, _) =>
        {
            IsExpanded = _header.IsChecked == true;
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        };

        _body = new ContentPresenter { Margin = new Thickness(0, 2, 0, 4) };
        Children.Add(_header);
        Children.Add(_body);
        ApplyState();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            _title.Text = (change.GetNewValue<string>() ?? string.Empty).ToUpperInvariant();
        }
        else if (change.Property == IsExpandedProperty)
        {
            bool expanded = change.GetNewValue<bool>();
            if (_header.IsChecked != expanded)
                _header.SetCurrentValue(ToggleButton.IsCheckedProperty, expanded);
            ApplyState();
        }
        else if (change.Property == ContentProperty)
        {
            _body.Content = change.GetNewValue<object?>();
        }
    }

    private void ApplyState()
    {
        _chevron.Text = IsExpanded ? "\u25BE" : "\u25B8";
        _body.IsVisible = IsExpanded;
    }
}
