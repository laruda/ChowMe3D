using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>
/// Host of the dockable Animation Editor panels. Builds panes with tab strips and splitters from a
/// <see cref="DockLayout"/>. Dragging a tab shows a snap preview over the target pane: dropping on an edge
/// splits the pane there, dropping on the center or the tab strip groups both panels as tabs. Dropping a
/// tab outside the host opens the panel in its own floating window; dragging that window's tab back over a
/// pane docks the panel again. Floating window positions and sizes are kept in the layout.
/// </summary>
public sealed class DockingHost : Grid
{
    private sealed class PanelEntry
    {
        public string Id = "";
        public FrameworkElement Content = null!;
        public FrameworkElement? Extra;
        public string Title = "";
    }

    private readonly Dictionary<string, PanelEntry> _panels = new();
    private readonly Dictionary<DockTabs, FrameworkElement> _paneHosts = new();
    private readonly Dictionary<string, TextBlock> _tabLabels = new();
    private readonly Dictionary<string, FloatingPanelWindow> _floating = new();
    private readonly Grid _treeHost = new() { ClipToBounds = true };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false, ClipToBounds = true };
    private DockLayout _layout = DockLayout.CreateDefault();
    private string? _maxPanel;
    private string? _dragId;
    private Point _dragStart;
    private Point _dragPoint;
    private bool _dragArmed;
    private bool _dragActive;
    private bool _externalDrag;
    private DockTabs? _dropTabs;
    private DockZone _dropZone;
    private Border? _ghost;
    private Border? _snap;
    private Border? _snapLabel;
    private DispatcherTimer? _layoutTimer;

    /// <summary>Raised when the user changes the layout: drop, tab switch, splitter drag, float, move or reset.</summary>
    public event EventHandler? LayoutChanged;

    public DockingHost()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Children.Add(_treeHost);
        Children.Add(_overlay);
        Loaded += (_, _) => SyncFloatingWindows();
    }

    public DockLayout Layout => _layout;
    public bool IsMaximized => _maxPanel != null;

    /// <summary>Adds a panel. <paramref name="extra"/> is an optional control shown at the right of its pane header.</summary>
    public void RegisterPanel(string id, FrameworkElement content, FrameworkElement? extra = null)
    {
        _panels[id] = new PanelEntry { Id = id, Content = content, Extra = extra, Title = id };
    }

    public void SetPanelTitle(string id, string title)
    {
        if (!_panels.TryGetValue(id, out var entry)) return;
        entry.Title = title;
        if (_tabLabels.TryGetValue(id, out var label)) label.Text = title;
        if (_floating.TryGetValue(id, out var window)) window.SetTitle(title);
    }

    /// <summary>Loads a saved layout. Returns false and keeps the current layout when the JSON is not valid.</summary>
    public bool TryLoadLayout(string? json)
    {
        var parsed = DockLayout.TryParse(json);
        if (parsed == null || !DockLayout.Validate(parsed)) return false;
        CloseFloatingWindows();
        _layout = parsed;
        _maxPanel = null;
        Rebuild();
        return true;
    }

    public void SetLayout(DockLayout layout)
    {
        CloseFloatingWindows();
        _layout = DockLayout.Validate(layout) ? layout : DockLayout.CreateDefault();
        _maxPanel = null;
        Rebuild();
    }

    /// <summary>Restores the original layout: properties and curves on the left, preview above the assistant on the right.</summary>
    public void ResetToDefault()
    {
        CloseFloatingWindows();
        _layout = DockLayout.CreateDefault();
        _maxPanel = null;
        Rebuild();
        NotifyLayoutChanged();
    }

    /// <summary>Shows only one panel across the whole host, or restores the layout when it is already maximized.</summary>
    public bool ToggleMaximize(string panelId)
    {
        if (!_panels.ContainsKey(panelId) || _layout.IsFloating(panelId)) return _maxPanel != null;
        _maxPanel = _maxPanel == panelId ? null : panelId;
        Rebuild();
        return _maxPanel != null;
    }

    public void RestoreMaximized()
    {
        if (_maxPanel == null) return;
        _maxPanel = null;
        Rebuild();
    }

    public void Rebuild()
    {
        CancelDrag();
        _treeHost.Children.Clear();
        _paneHosts.Clear();
        _tabLabels.Clear();
        CloseStaleFloatingWindows();
        if (_panels.Count == 0) return;
        FrameworkElement? root;
        if (_maxPanel != null && _panels.ContainsKey(_maxPanel))
            root = BuildPane(new DockTabs { Panels = new List<string> { _maxPanel }, Active = _maxPanel }, false);
        else
            root = BuildNode(_layout.Root);
        if (root == null && _layout.Floating.Count > 0) root = BuildFloatingNotice();
        if (root != null) _treeHost.Children.Add(root);
        if (IsLoaded) SyncFloatingWindows();
    }

    private FrameworkElement BuildFloatingNotice() => new TextBlock
    {
        Text = Loc.T("yoink.editor.dock.allFloating"),
        FontSize = 11.5,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        Margin = new Thickness(18),
        Foreground = Res("TextFaintBrush", Brushes.Gray)
    };

    private FrameworkElement? BuildNode(DockNode node)
    {
        switch (node)
        {
            case DockTabs tabs:
                return BuildPane(tabs, true);
            case DockSplit split:
            {
                var first = BuildNode(split.First);
                var second = BuildNode(split.Second);
                if (first == null) return second;
                if (second == null) return first;
                var grid = new Grid { ClipToBounds = true };
                var splitter = new GridSplitter
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Focusable = false
                };
                var style = TryFindResource(split.Vertical ? "EditorSplitterH" : "EditorSplitterV") as Style;
                if (style != null) splitter.Style = style;
                double ratio = Math.Clamp(split.Ratio, DockLayout.MinRatio, DockLayout.MaxRatio);
                if (split.Vertical)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ratio, GridUnitType.Star) });
                    grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
                    grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - ratio, GridUnitType.Star) });
                    Grid.SetRow(first, 0);
                    Grid.SetRow(splitter, 1);
                    Grid.SetRow(second, 2);
                }
                else
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
                    Grid.SetColumn(first, 0);
                    Grid.SetColumn(splitter, 1);
                    Grid.SetColumn(second, 2);
                }
                grid.Children.Add(first);
                grid.Children.Add(splitter);
                grid.Children.Add(second);
                splitter.DragCompleted += (_, _) =>
                {
                    double firstPx = split.Vertical ? grid.RowDefinitions[0].ActualHeight : grid.ColumnDefinitions[0].ActualWidth;
                    double secondPx = split.Vertical ? grid.RowDefinitions[2].ActualHeight : grid.ColumnDefinitions[2].ActualWidth;
                    double total = firstPx + secondPx;
                    if (total <= 0) return;
                    double raw = Math.Clamp(firstPx / total, 0.01, 0.99);
                    double clamped = Math.Clamp(raw, DockLayout.MinRatio, DockLayout.MaxRatio);
                    split.Ratio = clamped;
                    if (Math.Abs(raw - clamped) > 0.001)
                    {
                        // The pane got too small: snap the splitter back to the allowed minimum or maximum.
                        Dispatcher.BeginInvoke(new Action(Rebuild));
                    }
                    NotifyLayoutChanged();
                };
                return grid;
            }
            default:
                return new Grid();
        }
    }

    private FrameworkElement? BuildPane(DockTabs tabs, bool interactive)
    {
        var docked = tabs.Panels.Where(panel => !_layout.IsFloating(panel) && _panels.ContainsKey(panel)).ToList();
        if (docked.Count == 0) return null;
        string activeId = tabs.Active != null && docked.Contains(tabs.Active) ? tabs.Active : docked[0];
        if (tabs.Active == null || !tabs.Panels.Contains(tabs.Active)) tabs.Active = activeId;
        var pane = new Grid { Background = Res("PanelBrush", Brushes.Transparent), ClipToBounds = true };
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border
        {
            Background = Res("PanelAltBrush", Brushes.Transparent),
            BorderBrush = Res("BorderSoftBrush", Brushes.Transparent),
            BorderThickness = new Thickness(0, 0, 0, 1),
            MinHeight = 27
        };
        var dock = new DockPanel { LastChildFill = true };
        if (_panels.TryGetValue(activeId, out var activeEntry) && activeEntry.Extra != null)
        {
            var extraHost = new Border
            {
                Margin = new Thickness(0, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Detach(activeEntry.Extra)
            };
            DockPanel.SetDock(extraHost, Dock.Right);
            dock.Children.Add(extraHost);
        }
        var tabStrip = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(tabStrip, Dock.Left);
        foreach (var id in docked)
        {
            if (!_panels.TryGetValue(id, out var entry)) continue;
            bool active = id == activeId;
            var tab = new Border
            {
                Background = active ? Res("PanelBrush", Brushes.Transparent) : Brushes.Transparent,
                BorderBrush = active ? Res("AccentBrush", Brushes.Transparent) : Brushes.Transparent,
                BorderThickness = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(8, 5, 9, 4),
                Cursor = interactive ? Cursors.SizeAll : Cursors.Arrow,
                Tag = id,
                ToolTip = interactive ? Loc.T("yoink.editor.dock.dragTip") : null
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = "\u22EE\u22EE",
                FontSize = 9,
                Margin = new Thickness(0, 0, 5, 0),
                Foreground = Res("TextFaintBrush", Brushes.Gray),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            });
            var label = new TextBlock
            {
                Text = entry.Title,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = active ? Res("TextBrush", Brushes.White) : Res("TextDimBrush", Brushes.LightGray),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _tabLabels[id] = label;
            row.Children.Add(label);
            tab.Child = row;
            if (interactive)
            {
                string tabId = id;
                tab.MouseLeftButtonDown += (_, e) => OnTabMouseDown(tabs, tabId, e);
            }
            tabStrip.Children.Add(tab);
        }
        dock.Children.Add(tabStrip);
        header.Child = dock;
        pane.Children.Add(header);

        var contentHost = new Grid();
        if (_panels.TryGetValue(activeId, out var shown))
            contentHost.Children.Add(Detach(shown.Content));
        Grid.SetRow(contentHost, 1);
        pane.Children.Add(contentHost);
        _paneHosts[tabs] = pane;
        return pane;
    }

    private static T Detach<T>(T element) where T : FrameworkElement
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case ContentControl content:
                if (ReferenceEquals(content.Content, element)) content.Content = null;
                break;
            case Decorator decorator:
                if (ReferenceEquals(decorator.Child, element)) decorator.Child = null;
                break;
        }
        return element;
    }

    private static Brush Res(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;

    // ------------------------------------------------------------------ Floating windows

    private void SyncFloatingWindows()
    {
        if (!IsLoaded || _panels.Count == 0) return;
        CloseStaleFloatingWindows();
        if (_maxPanel != null) return;
        var owner = Window.GetWindow(this);
        if (owner == null || new WindowInteropHelper(owner).Handle == IntPtr.Zero) return;
        foreach (var pair in _layout.Floating.ToList())
        {
            string id = pair.Key;
            if (_floating.ContainsKey(id) || !_panels.TryGetValue(id, out var entry)) continue;
            CreateFloatingWindow(id, entry, owner, _layout.ResolveFloating(DisplayKey(owner), id) ?? pair.Value);
        }
    }

    /// <summary>Opens floating windows for the panels marked as floating in the current layout.</summary>
    public void RefreshFloatingWindows() => SyncFloatingWindows();

    private void CloseStaleFloatingWindows()
    {
        foreach (var id in _floating.Keys.Where(id => !_layout.Floating.ContainsKey(id)).ToList())
            RemoveFloatingWindow(id, true);
    }

    private void CreateFloatingWindow(string id, PanelEntry entry, Window owner, DockFloating rect)
    {
        var window = new FloatingPanelWindow(this, id, entry.Title, owner);
        window.ApplyGeometry(rect.Left, rect.Top, rect.Width, rect.Height);
        window.SetContent(Detach(entry.Content));
        _floating[id] = window;
        window.Show();
    }

    /// <summary>Brings a panel into view without moving it: activates its tab when it shares a pane with other
    /// panels, restores the editor when another panel is maximized, and raises its floating window if it has one.</summary>
    public void BringPanelToFront(string panelId)
    {
        if (!_panels.ContainsKey(panelId)) return;
        if (_floating.TryGetValue(panelId, out var floating))
        {
            if (floating.WindowState == WindowState.Minimized) floating.WindowState = WindowState.Normal;
            floating.Activate();
            return;
        }
        if (_maxPanel != null && _maxPanel != panelId) RestoreMaximized();
        var tabs = _layout.FindTabs(panelId);
        if (tabs == null || tabs.Active == panelId) return;
        _layout.SetActive(panelId);
        Rebuild();
        NotifyLayoutChanged();
    }

    /// <summary>Shows a panel in its own floating window. When the panel is not in the layout yet it is added
    /// as a new pane and floated; when it is already docked or floating it becomes the active tab.</summary>
    public bool ShowPanelFloating(string panelId)
    {
        if (!_panels.ContainsKey(panelId)) return false;
        if (_layout.FindTabs(panelId) == null)
        {
            _layout.AddPanel(panelId);
            var owner = Window.GetWindow(this);
            double width = DefaultFloatWidth(panelId);
            double height = DefaultFloatHeight(panelId);
            double left = 200, top = 120;
            if (owner != null && owner.IsLoaded)
            {
                left = owner.Left + Math.Max(80, owner.ActualWidth * 0.6);
                top = owner.Top + 90;
            }
            double vx = SystemParameters.VirtualScreenLeft;
            double vy = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth;
            double vh = SystemParameters.VirtualScreenHeight;
            if (vw > 0 && vh > 0)
            {
                left = Math.Clamp(left, vx, Math.Max(vx, vx + vw - width));
                top = Math.Clamp(top, vy, Math.Max(vy, vy + vh - height));
            }
            _layout.SetFloatingForDisplay(DisplayKey(owner), panelId, left, top, width, height);
        }
        else _layout.SetActive(panelId);
        Rebuild();
        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Closes a panel (its floating window when it has one) and removes it from the layout tree.</summary>
    public bool ClosePanel(string panelId)
    {
        if (_layout.FindTabs(panelId) == null) return false;
        RemoveFloatingWindow(panelId, true);
        if (!_layout.RemovePanel(panelId)) return false;
        Rebuild();
        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Closes every floating window and detaches its panel (used when another layout is applied).</summary>
    public void CloseFloatingWindows()
    {
        foreach (var id in _floating.Keys.ToList()) RemoveFloatingWindow(id, true);
    }

    /// <summary>Docks a floating panel back into its place in the editor layout.</summary>
    public void DockPanelBack(string panelId)
    {
        if (!_floating.ContainsKey(panelId)) return;
        _layout.RemoveFloating(panelId);
        RemoveFloatingWindow(panelId, true);
        Rebuild();
        NotifyLayoutChanged();
    }

    private void RemoveFloatingWindow(string id, bool closeWindow)
    {
        if (!_floating.TryGetValue(id, out var window)) return;
        _floating.Remove(id);
        window.DetachContent();
        if (!closeWindow) return;
        try { window.CloseForLayout(); } catch { /* window already closed */ }
    }

    internal void OnFloatingWindowClosedByUser(string id, FloatingPanelWindow window)
    {
        if (!_floating.TryGetValue(id, out var current) || !ReferenceEquals(current, window)) return;
        _floating.Remove(id);
        window.DetachContent();
        _layout.RemoveFloating(id);
        Rebuild();
        NotifyLayoutChanged();
    }

    internal void UpdateFloatingGeometry(string id, double left, double top, double width, double height)
    {
        if (!IsLoaded || !_layout.Floating.TryGetValue(id, out var rect)) return;
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height)) return;
        if (width < 1 || height < 1) return;
        if (Math.Abs(rect.Left - left) < 0.5 && Math.Abs(rect.Top - top) < 0.5 &&
            Math.Abs(rect.Width - width) < 0.5 && Math.Abs(rect.Height - height) < 0.5) return;
        var owner = Window.GetWindow(this);
        _layout.SetFloatingForDisplay(owner != null ? DisplayKey(owner) : "", id, left, top, width, height);
        ScheduleLayoutChanged();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public int left, top, right, bottom;
        public int workLeft, workTop, workRight, workBottom;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>Key of the monitor and DPI scale where a window is shown (used to remember floating layouts per display).</summary>
    internal static string DisplayKey(Window? window)
    {
        try
        {
            if (window == null) return "";
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return "";
            string device = "";
            IntPtr monitor = MonitorFromWindow(hwnd, 2);
            if (monitor != IntPtr.Zero)
            {
                var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
                if (GetMonitorInfoW(monitor, ref info)) device = info.szDevice ?? "";
            }
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;
            return device + "@" + dpi;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private void ScheduleLayoutChanged()
    {
        if (_layoutTimer == null)
        {
            _layoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _layoutTimer.Tick += (_, _) =>
            {
                _layoutTimer!.Stop();
                LayoutChanged?.Invoke(this, EventArgs.Empty);
            };
        }
        _layoutTimer.Stop();
        _layoutTimer.Start();
    }

    private void NotifyLayoutChanged()
    {
        _layoutTimer?.Stop();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private static double DefaultFloatWidth(string id) => id switch
    {
        DockLayout.Sheet => 760,
        DockLayout.Preview => 560,
        DockLayout.Curves => 560,
        DockLayout.Assistant => 460,
        DockLayout.Ik => 620,
        _ => 480
    };

    private static double DefaultFloatHeight(string id) => id switch
    {
        DockLayout.Sheet => 420,
        DockLayout.Preview => 400,
        DockLayout.Curves => 360,
        DockLayout.Assistant => 520,
        DockLayout.Ik => 600,
        _ => 360
    };

    // ------------------------------------------------------------------ Dragging tabs

    private void OnTabMouseDown(DockTabs tabs, string id, MouseButtonEventArgs e)
    {
        if (_maxPanel != null || _panels.Count == 0) return;
        e.Handled = true;
        if (tabs.Active != id)
        {
            tabs.Active = id;
            Rebuild();
            NotifyLayoutChanged();
        }
        _dragId = id;
        _dragStart = e.GetPosition(this);
        _dragArmed = true;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragArmed && !_dragActive) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDrag();
            return;
        }
        var point = e.GetPosition(this);
        if (!_dragActive)
        {
            if (!_dragArmed || Math.Abs(point.X - _dragStart.X) + Math.Abs(point.Y - _dragStart.Y) < 6) return;
            BeginDrag();
        }
        UpdateDrag(point);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragActive)
        {
            UpdateDrag(e.GetPosition(this));
            EndDrag(true);
            e.Handled = true;
        }
        else if (_dragArmed)
        {
            CancelDrag();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (Mouse.Captured == this) return;
        CleanupDrag();
    }

    private void BeginDrag()
    {
        if (_dragId == null || !_panels.TryGetValue(_dragId, out var entry))
        {
            CancelDrag();
            return;
        }
        _dragActive = true;
        _ghost = new Border
        {
            Background = Res("AccentBrush", Brushes.SteelBlue),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9, 4, 9, 4),
            Opacity = 0.88,
            IsHitTestVisible = false,
            Child = new TextBlock { Text = entry.Title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }
        };
        _snap = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(64, 120, 170, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(235, 142, 197, 255)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _snapLabel = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 20, 26, 36)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 2, 6, 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = new TextBlock { Foreground = Brushes.White, FontSize = 10.5 }
        };
        _overlay.Children.Add(_snap);
        _overlay.Children.Add(_snapLabel);
        _overlay.Children.Add(_ghost);
    }

    private void UpdateDrag(Point point)
    {
        _dragPoint = point;
        if (_ghost != null)
        {
            Canvas.SetLeft(_ghost, point.X + 12);
            Canvas.SetTop(_ghost, point.Y + 14);
        }
        if (_dragId != null && FindDropTarget(_dragId, point, out var tabs, out var zone, out var rect))
        {
            _dropTabs = tabs;
            _dropZone = zone;
            ShowSnap(rect, zone);
        }
        else
        {
            _dropTabs = null;
            HideSnap();
        }
    }

    /// <summary>Finds the pane under a point (in host coordinates) and the dock zone and snap rectangle.</summary>
    private bool FindDropTarget(string dragId, Point point, out DockTabs? tabs, out DockZone zone, out Rect target)
    {
        tabs = null;
        zone = DockZone.Center;
        target = Rect.Empty;
        if (double.IsNaN(point.X) || double.IsNaN(point.Y)) return false;
        foreach (var pair in _paneHosts)
        {
            var pane = pair.Value;
            if (!pane.IsVisible || pane.ActualWidth <= 0 || pane.ActualHeight <= 0) continue;
            Point origin;
            try { origin = pane.TransformToAncestor(this).Transform(new Point(0, 0)); }
            catch { continue; }
            var rect = new Rect(origin.X, origin.Y, pane.ActualWidth, pane.ActualHeight);
            if (!rect.Contains(point)) continue;
            bool samePane = !_layout.IsFloating(dragId) && pair.Key.Panels.Contains(dragId);
            int dockedCount = pair.Key.Panels.Count(panel => !_layout.IsFloating(panel) && _panels.ContainsKey(panel));
            if (samePane && dockedCount == 1) return false;
            double fx = (point.X - rect.X) / rect.Width;
            double fy = (point.Y - rect.Y) / rect.Height;
            DockZone hit;
            if (point.Y - rect.Y < 29) hit = DockZone.Center;
            else if (fx >= 0.28 && fx <= 0.72 && fy >= 0.28 && fy <= 0.72) hit = DockZone.Center;
            else
            {
                double left = fx, right = 1 - fx, top = fy, bottom = 1 - fy;
                double min = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
                hit = min == left ? DockZone.Left : min == right ? DockZone.Right : min == top ? DockZone.Top : DockZone.Bottom;
            }
            if (hit == DockZone.Center && samePane) return false;
            const double pad = 3, gap = 2;
            double x = rect.X + pad, y = rect.Y + pad, w = rect.Width - pad * 2, h = rect.Height - pad * 2;
            target = hit switch
            {
                DockZone.Left => new Rect(x, y, w / 2 - gap, h),
                DockZone.Right => new Rect(x + w / 2 + gap, y, w / 2 - gap, h),
                DockZone.Top => new Rect(x, y, w, h / 2 - gap),
                DockZone.Bottom => new Rect(x, y + h / 2 + gap, w, h / 2 - gap),
                _ => new Rect(x, y, w, h)
            };
            tabs = pair.Key;
            zone = hit;
            return true;
        }
        return false;
    }

    private void ShowSnap(Rect rect, DockZone zone)
    {
        if (_snap == null || _snapLabel == null) return;
        _snap.Width = Math.Max(2, rect.Width);
        _snap.Height = Math.Max(2, rect.Height);
        Canvas.SetLeft(_snap, rect.X);
        Canvas.SetTop(_snap, rect.Y);
        _snap.Visibility = Visibility.Visible;
        string key = zone switch
        {
            DockZone.Left => "yoink.editor.dock.left",
            DockZone.Right => "yoink.editor.dock.right",
            DockZone.Top => "yoink.editor.dock.top",
            DockZone.Bottom => "yoink.editor.dock.bottom",
            _ => "yoink.editor.dock.center"
        };
        if (_snapLabel.Child is TextBlock text) text.Text = Loc.T(key);
        _snapLabel.Visibility = Visibility.Visible;
        Canvas.SetLeft(_snapLabel, rect.X + 6);
        Canvas.SetTop(_snapLabel, rect.Y + 6);
    }

    private void HideSnap()
    {
        if (_snap != null) _snap.Visibility = Visibility.Collapsed;
        if (_snapLabel != null) _snapLabel.Visibility = Visibility.Collapsed;
    }

    private void EndDrag(bool commit)
    {
        string? id = _dragId;
        var target = _dropTabs;
        var zone = _dropZone;
        Point point = _dragPoint;
        bool inside = point.X >= 0 && point.Y >= 0 && point.X <= ActualWidth && point.Y <= ActualHeight;
        CleanupDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (!commit || id == null) return;
        if (target != null)
        {
            DockTo(id, target, zone);
            return;
        }
        if (inside) return;
        FloatPanelAtCursor(id, point);
    }

    private void DockTo(string id, DockTabs target, DockZone zone)
    {
        string? targetPanel = target.Panels.FirstOrDefault(panel => panel != id && !_layout.IsFloating(panel) && _panels.ContainsKey(panel));
        if (targetPanel == null) return;
        if (!_layout.MovePanel(id, targetPanel, zone)) return;
        RemoveFloatingWindow(id, true);
        Rebuild();
        NotifyLayoutChanged();
    }

    private void FloatPanelAtCursor(string id, Point hostPoint)
    {
        if (!_panels.ContainsKey(id)) return;
        Point screen;
        try { screen = PointToScreen(hostPoint); }
        catch { return; }
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        double width = DefaultFloatWidth(id);
        double height = DefaultFloatHeight(id);
        double left = screen.X / sx - 48;
        double top = screen.Y / sy - 14;
        double vx = SystemParameters.VirtualScreenLeft;
        double vy = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth;
        double vh = SystemParameters.VirtualScreenHeight;
        if (vw > 0 && vh > 0)
        {
            left = Math.Clamp(left, vx - width + 90, vx + vw - 90);
            top = Math.Clamp(top, vy, vy + vh - 40);
        }
        _layout.SetFloatingForDisplay(DisplayKey(Window.GetWindow(this)), id, left, top, width, height);
        Rebuild();
        NotifyLayoutChanged();
    }

    // ------------------------------------------------------------------ Drag from a floating window tab back to the editor

    /// <summary>Starts dragging a floating panel's tab: the editor panes show snap previews again.</summary>
    public void ExternalDragStart(string panelId)
    {
        if (!_panels.ContainsKey(panelId) || !_layout.IsFloating(panelId)) return;
        CancelDrag();
        _dragId = panelId;
        _externalDrag = true;
    }

    public void ExternalDragMove(string panelId, Point hostPoint)
    {
        if (!_externalDrag || _dragId != panelId) return;
        if (FindDropTarget(panelId, hostPoint, out var tabs, out var zone, out var rect))
        {
            _dropTabs = tabs;
            _dropZone = zone;
            ShowSnap(rect, zone);
        }
        else
        {
            _dropTabs = null;
            HideSnap();
        }
    }

    public void ExternalDragEnd(string panelId, Point hostPoint)
    {
        if (!_externalDrag || _dragId != panelId) return;
        ExternalDragMove(panelId, hostPoint);
        var target = _dropTabs;
        var zone = _dropZone;
        _externalDrag = false;
        _dragId = null;
        _dropTabs = null;
        HideSnap();
        if (target != null) DockTo(panelId, target, zone);
    }

    public void ExternalDragCancel()
    {
        if (!_externalDrag) return;
        _externalDrag = false;
        _dragId = null;
        _dropTabs = null;
        HideSnap();
    }

    private void CancelDrag()
    {
        CleanupDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void CleanupDrag()
    {
        _dragArmed = false;
        _dragActive = false;
        _externalDrag = false;
        _dragId = null;
        _dropTabs = null;
        if (_ghost != null) { _overlay.Children.Remove(_ghost); _ghost = null; }
        if (_snap != null) { _overlay.Children.Remove(_snap); _snap = null; }
        if (_snapLabel != null) { _overlay.Children.Remove(_snapLabel); _snapLabel = null; }
    }
}
