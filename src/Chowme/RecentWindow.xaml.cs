using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Services;

namespace Chowme;

/// <summary>Own window that lists the recent files and opens one of them.</summary>
public partial class RecentWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<string> _open;
    private readonly Action _onChanged;

    public RecentWindow(AppSettings settings, Action<string> open, Action onChanged)
    {
        _settings = settings;
        _open = open;
        _onChanged = onChanged;
        InitializeComponent();
        Title = Loc.T("recent.title") + " — Chowme 3D";
        TitleText.Text = Loc.T("recent.title");
        ClearText.Text = Loc.T("sidebar.recent.clear");
        EmptyText.Text = Loc.T("sidebar.recent.empty");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("recent.close"));
        Rebuild();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Activate(); Focus(); };
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void Rebuild()
    {
        RecentPanel.Children.Clear();
        var existing = _settings.RecentFiles.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        ClearButton.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = existing.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (string path in existing)
        {
            string name = Path.GetFileName(path);
            string ext = Path.GetExtension(path);
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 400,
                HorizontalAlignment = HorizontalAlignment.Left
            });
            content.Children.Add(new TextBlock
            {
                Text = FileFormats.FriendlyName(ext) + "  ·  " + ext.TrimStart('.').ToUpperInvariant(),
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextFaintBrush"),
                Margin = new Thickness(0, 1, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left
            });

            var button = new Button
            {
                Style = (Style)FindResource("RecentItemButton"),
                Content = content,
                Tag = path,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                ToolTip = path
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, "RecentItemButton");
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += OnRecentClick;
            RecentPanel.Children.Add(button);
        }
    }

    private void OnRecentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        if (!File.Exists(path))
        {
            _settings.RemoveRecent(path);
            _settings.Save();
            _onChanged();
            ErrorText.Text = Loc.T("toast.missing");
            ErrorText.Visibility = Visibility.Visible;
            Rebuild();
            return;
        }
        ErrorText.Visibility = Visibility.Collapsed;
        Close();
        _open(path);
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _settings.RecentFiles.Clear();
        _settings.Save();
        ErrorText.Visibility = Visibility.Collapsed;
        _onChanged();
        Rebuild();
    }
}
