using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>
/// Own window for an Animation Editor panel taken out of the editor. Drag its title tab back over an
/// editor pane to dock the panel again; the Dock button, the close button or a double click on the tab
/// return it to its place in the editor. Drag the empty part of the header to move the window.
/// </summary>
public sealed class FloatingPanelWindow : Window
{
    private readonly DockingHost _dock;
    private readonly string _panelId;
    private readonly TextBlock _title;
    private readonly Border _tab;
    private readonly Grid _contentHost = new();
    private FrameworkElement? _content;
    private bool _suppressDock;
    private bool _applyingGeometry;
    private bool _pressed;
    private bool _dragging;
    private Point _pressPoint;
    private Point _pressScreen;
    private double _startLeft;
    private double _startTop;

    internal FloatingPanelWindow(DockingHost dock, string panelId, string title, Window owner)
    {
        _dock = dock;
        _panelId = panelId;
        Owner = owner;
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinWidth = DockLayout.MinFloatWidth;
        MinHeight = DockLayout.MinFloatHeight;
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 28,
            ResizeBorderThickness = new Thickness(5),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border
        {
            Height = 28,
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        header.SetResourceReference(Border.BackgroundProperty, "PanelAltBrush");
        header.SetResourceReference(Border.BorderBrushProperty, "BorderSoftBrush");

        var bar = new DockPanel { LastChildFill = true };

        var closeButton = new Button
        {
            Content = "\u2715",
            Padding = new Thickness(7, 1, 7, 1),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
            ToolTip = Loc.T("yoink.editor.dock.closeTip")
        };
        ApplyButtonStyle(closeButton);
        WindowChrome.SetIsHitTestVisibleInChrome(closeButton, true);
        closeButton.Click += (_, _) => _dock.DockPanelBack(_panelId);
        DockPanel.SetDock(closeButton, Dock.Right);
        bar.Children.Add(closeButton);

        var redockButton = new Button
        {
            Content = Loc.T("yoink.editor.dock.redock"),
            Padding = new Thickness(7, 1, 7, 1),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
            Margin = new Thickness(0, 0, 4, 0)
        };
        ApplyButtonStyle(redockButton);
        WindowChrome.SetIsHitTestVisibleInChrome(redockButton, true);
        redockButton.Click += (_, _) => _dock.DockPanelBack(_panelId);
        DockPanel.SetDock(redockButton, Dock.Right);
        bar.Children.Add(redockButton);

        _tab = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(8, 4, 9, 4),
            VerticalAlignment = VerticalAlignment.Stretch,
            Cursor = Cursors.SizeAll,
            ToolTip = Loc.T("yoink.editor.dock.floatDragTip")
        };
        ToolTipService.SetShowDuration(_tab, 20000);
        WindowChrome.SetIsHitTestVisibleInChrome(_tab, true);
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var grip = new TextBlock
        {
            Text = "\u22EE\u22EE",
            FontSize = 9,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");
        tabRow.Children.Add(grip);
        _title = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        tabRow.Children.Add(_title);
        _tab.Child = tabRow;
        _tab.MouseLeftButtonDown += OnTabMouseDown;
        _tab.MouseMove += OnTabMouseMove;
        _tab.MouseLeftButtonUp += OnTabMouseUp;
        _tab.LostMouseCapture += (_, _) =>
        {
            _pressed = false;
            if (_dragging)
            {
                _dragging = false;
                _dock.ExternalDragCancel();
            }
        };
        DockPanel.SetDock(_tab, Dock.Left);
        bar.Children.Add(_tab);

        header.Child = bar;
        grid.Children.Add(header);
        Grid.SetRow(_contentHost, 1);
        grid.Children.Add(_contentHost);
        Content = grid;

        LocationChanged += (_, _) => ReportGeometry();
        SizeChanged += (_, _) => ReportGeometry();
        Closed += (_, _) =>
        {
            _pressed = false;
            _dragging = false;
            if (_suppressDock) return;
            DetachContent();
            _dock.OnFloatingWindowClosedByUser(_panelId, this);
        };
    }

    private void ApplyButtonStyle(Button button)
    {
        if (TryFindResource("ActionButton") is Style style) button.Style = style;
    }

    public void SetTitle(string title)
    {
        _title.Text = title;
        Title = title;
    }

    internal void ApplyGeometry(double left, double top, double width, double height)
    {
        _applyingGeometry = true;
        try
        {
            Left = left;
            Top = top;
            Width = Math.Max(MinWidth, width);
            Height = Math.Max(MinHeight, height);
        }
        finally
        {
            _applyingGeometry = false;
        }
    }

    internal void SetContent(FrameworkElement content)
    {
        _content = content;
        _contentHost.Children.Add(content);
    }

    internal void DetachContent()
    {
        if (_content == null) return;
        if (ReferenceEquals(_content.Parent, _contentHost)) _contentHost.Children.Remove(_content);
        _content = null;
    }

    internal void CloseForLayout()
    {
        _suppressDock = true;
        Close();
    }

    private void ReportGeometry()
    {
        if (_applyingGeometry || !IsLoaded || WindowState != WindowState.Normal) return;
        if (double.IsNaN(Left) || double.IsNaN(Top) || ActualWidth <= 0 || ActualHeight <= 0) return;
        _dock.UpdateFloatingGeometry(_panelId, Left, Top, Width, Height);
    }

    // ------------------------------------------------------------------ Dragging the tab back to the editor

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            _dock.DockPanelBack(_panelId);
            return;
        }
        _pressed = true;
        _dragging = false;
        _pressPoint = e.GetPosition(this);
        try { _pressScreen = PointToScreen(_pressPoint); }
        catch { _pressScreen = default; }
        _startLeft = Left;
        _startTop = Top;
        _tab.CaptureMouse();
        e.Handled = true;
    }

    private void OnTabMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
        Point point = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(point.X - _pressPoint.X) + Math.Abs(point.Y - _pressPoint.Y) < 3) return;
            _dragging = true;
        }
        // Move the window with the pointer. The Acoplar button or a double click docks it again.
        if (WindowState == WindowState.Normal)
        {
            try
            {
                Point screen = PointToScreen(point);
                var dpi = VisualTreeHelper.GetDpi(this);
                double dx = (screen.X - _pressScreen.X) / (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1);
                double dy = (screen.Y - _pressScreen.Y) / (dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1);
                if (double.IsFinite(dx) && double.IsFinite(dy))
                {
                    Left = _startLeft + dx;
                    Top = _startTop + dy;
                }
            }
            catch { /* the pointer is outside the desktop */ }
        }
        e.Handled = true;
    }

    private void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        _dragging = false;
        if (_tab.IsMouseCaptured) _tab.ReleaseMouseCapture();
        e.Handled = true;
    }

    private Point HostPoint(Point windowPoint)
    {
        try
        {
            return _dock.PointFromScreen(PointToScreen(windowPoint));
        }
        catch
        {
            return new Point(double.NaN, double.NaN);
        }
    }
}
