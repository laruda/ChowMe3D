using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Core;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>Dopesheet of the Animation Editor: frame ruler, frame cursor and one key row per animated property.</summary>
public sealed class DopesheetView : FrameworkElement
{
    public const double RulerHeight = 28;
    public const double RowHeight = 22;
    public const double LeftPad = 10;

    private enum DragMode { None, Cursor, Keys }

    private static readonly Brush RulerBackground = Frozen(Color.FromRgb(0x20, 0x24, 0x33));
    private static readonly Brush RowAlternate = Frozen(Color.FromRgb(0x1C, 0x20, 0x2C));
    private static readonly Brush RowLine = Frozen(Color.FromRgb(0x2E, 0x33, 0x45));
    private static readonly Brush TextDim = Frozen(Color.FromRgb(0x9A, 0xA3, 0xBF));
    private static readonly Brush KeyBrush = Frozen(Color.FromRgb(0x8E, 0xC5, 0xFF));
    private static readonly Brush KeySelectedBrush = Frozen(Color.FromRgb(0xFF, 0xD2, 0x4A));
    private static readonly Brush KeyStroke = Frozen(Color.FromRgb(0x12, 0x15, 0x1E));
    private static readonly Brush CursorBrush = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Pen GridPen = FrozenPen(Color.FromArgb(38, 255, 255, 255));
    private static readonly Pen SecondPen = FrozenPen(Color.FromArgb(88, 255, 255, 255));
    private static readonly Pen RowLinePen = new(RowLine, 1);
    private static readonly Pen KeyStrokePen = new(KeyStroke, 1);
    private static readonly Pen CursorPen = new(CursorBrush, 1.5);

    private double _frameWidth = 14;
    private DragMode _drag = DragMode.None;
    private int _dragAnchorFrame;

    public AnimationEditSession? Session { get; private set; }
    public event EventHandler? FrameChanged;
    public event EventHandler? SelectionChanged;
    public event EventHandler? SessionChanged;

    public DopesheetView()
    {
        Focusable = true;
        ClipToBounds = true;
        RowLinePen.Freeze();
        KeyStrokePen.Freeze();
        CursorPen.Freeze();
    }

    public double FrameWidth
    {
        get => _frameWidth;
        set
        {
            double clamped = Math.Clamp(value, 6, 40);
            if (Math.Abs(clamped - _frameWidth) < 1e-6) return;
            _frameWidth = clamped;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public void SetSession(AnimationEditSession? session)
    {
        Session = session;
        _drag = DragMode.None;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 240;
        double height = RulerHeight + RowHeight * 3;
        if (Session != null)
        {
            width = LeftPad * 2 + (Session.LastFrame + 1) * FrameWidth;
            int rows = Session.Rows().Count;
            height = RulerHeight + Math.Max(1, rows) * RowHeight + 10;
        }
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Session == null) return;
        double width = ActualWidth;
        double height = ActualHeight;
        var rows = Session.Rows();
        double frameWidth = FrameWidth;
        int lastFrame = Session.LastFrame;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        double X(int frame) => LeftPad + frame * frameWidth;

        for (int r = 0; r < rows.Count; r++)
        {
            double y = RulerHeight + r * RowHeight;
            if ((r & 1) == 1) dc.DrawRectangle(RowAlternate, null, new Rect(0, y, width, RowHeight));
            dc.DrawLine(RowLinePen, new Point(0, y + RowHeight), new Point(width, y + RowHeight));
        }

        dc.DrawRectangle(RulerBackground, null, new Rect(0, 0, width, RulerHeight));
        dc.DrawLine(RowLinePen, new Point(0, RulerHeight), new Point(width, RulerHeight));

        int fps = Math.Max(1, (int)Math.Round(Session.Fps));
        bool drawEveryFrame = frameWidth >= 7;
        for (int f = 0; f <= lastFrame; f++)
        {
            double x = X(f);
            bool second = f % fps == 0;
            if (second)
            {
                dc.DrawLine(SecondPen, new Point(x, 0), new Point(x, height));
                var label = new FormattedText($"{f / fps}:{f % fps:00}", CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, 10, TextDim, dpi);
                dc.DrawText(label, new Point(x + 3, 4));
            }
            else if (drawEveryFrame)
            {
                dc.DrawLine(GridPen, new Point(x, 0), new Point(x, height));
            }
        }

        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            double cy = RulerHeight + r * RowHeight + RowHeight / 2;
            foreach (int frame in row.Frames)
            {
                double cx = X(frame);
                bool selected = Session.SelectedKeys.Contains(new AnimationKeyRef(row.NodeIndex, row.Kind, frame));
                double s = selected ? 5.5 : 4.5;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(cx, cy - s), true, true);
                    g.LineTo(new Point(cx + s, cy), true, false);
                    g.LineTo(new Point(cx, cy + s), true, false);
                    g.LineTo(new Point(cx - s, cy), true, false);
                }
                geometry.Freeze();
                dc.DrawGeometry(selected ? KeySelectedBrush : KeyBrush, KeyStrokePen, geometry);
            }
        }

        double cursorX = X(Session.CurrentFrame);
        dc.DrawLine(CursorPen, new Point(cursorX, 0), new Point(cursorX, height));
        var triangle = new StreamGeometry();
        using (var g = triangle.Open())
        {
            g.BeginFigure(new Point(cursorX - 5, 0), true, true);
            g.LineTo(new Point(cursorX + 5, 0), true, false);
            g.LineTo(new Point(cursorX, 9), true, false);
        }
        triangle.Freeze();
        dc.DrawGeometry(CursorBrush, null, triangle);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Session == null) return;
        Focus();
        var p = e.GetPosition(this);
        if (p.Y < RulerHeight)
        {
            _drag = DragMode.Cursor;
            CaptureMouse();
            SetCursorFromX(p.X);
            e.Handled = true;
            return;
        }
        var rows = Session.Rows();
        int rowIndex = (int)((p.Y - RulerHeight) / RowHeight);
        if (rowIndex < 0 || rowIndex >= rows.Count)
        {
            Session.ClearSelection();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
            return;
        }
        var row = rows[rowIndex];
        int hit = HitKey(row, p.X);
        if (hit >= 0)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            Session.SelectKey(new AnimationKeyRef(row.NodeIndex, row.Kind, hit), ctrl);
            _drag = DragMode.Keys;
            _dragAnchorFrame = FrameFromX(p.X);
            CaptureMouse();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
            e.Handled = true;
        }
        else
        {
            Session.ClearSelection();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Session == null || _drag == DragMode.None) return;
        var p = e.GetPosition(this);
        if (_drag == DragMode.Cursor)
        {
            SetCursorFromX(p.X);
            return;
        }
        int frame = FrameFromX(p.X);
        int delta = frame - _dragAnchorFrame;
        if (delta == 0) return;
        int applied = Session.MoveSelectedKeys(delta);
        if (applied == 0) return;
        _dragAnchorFrame += applied;
        InvalidateMeasure();
        InvalidateVisual();
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == DragMode.None) return;
        _drag = DragMode.None;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (Session == null) return;
        var p = e.GetPosition(this);
        var rows = Session.Rows();
        int rowIndex = p.Y >= RulerHeight ? (int)((p.Y - RulerHeight) / RowHeight) : -1;
        AnimationPropertyRow? row = rowIndex >= 0 && rowIndex < rows.Count ? rows[rowIndex] : null;
        int clickedFrame = p.Y >= RulerHeight ? FrameFromX(p.X) : Session.CurrentFrame;
        if (row != null)
        {
            int hit = HitKey(row, p.X);
            if (hit >= 0)
            {
                var keyRef = new AnimationKeyRef(row.NodeIndex, row.Kind, hit);
                if (!Session.SelectedKeys.Contains(keyRef))
                {
                    bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                    Session.SelectKey(keyRef, ctrl);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                }
            }
        }

        var menu = new ContextMenu();
        if (row != null)
        {
            var add = new MenuItem { Header = Loc.T("yoink.editor.addKey") };
            var targetRow = row;
            add.Click += (_, _) =>
            {
                if (Session == null) return;
                Session.AddKey(targetRow.NodeIndex, targetRow.Kind, clickedFrame);
                RefreshAndNotify();
            };
            menu.Items.Add(add);
        }
        var delete = new MenuItem { Header = Loc.T("yoink.editor.deleteKey") };
        delete.Click += (_, _) =>
        {
            if (Session == null) return;
            Session.DeleteSelectedKeys();
            RefreshAndNotify();
        };
        var copy = new MenuItem { Header = Loc.T("yoink.editor.copyKeys") };
        copy.Click += (_, _) =>
        {
            if (Session == null) return;
            Session.CopySelectedKeys();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        };
        var paste = new MenuItem { Header = Loc.T("yoink.editor.pasteKeys") };
        paste.Click += (_, _) =>
        {
            if (Session == null) return;
            Session.PasteAtCursor();
            RefreshAndNotify();
        };
        menu.Items.Add(delete);
        menu.Items.Add(copy);
        menu.Items.Add(paste);
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void RefreshAndNotify()
    {
        InvalidateMeasure();
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetCursorFromX(double x)
    {
        if (Session == null) return;
        int frame = FrameFromX(x);
        if (Session.CurrentFrame == frame) return;
        Session.SetCurrentFrame(frame);
        InvalidateVisual();
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private int FrameFromX(double x)
    {
        if (Session == null) return 0;
        return (int)Math.Clamp(Math.Round((x - LeftPad) / FrameWidth), 0, Session.LastFrame);
    }

    private int HitKey(AnimationPropertyRow row, double x)
    {
        int frame = FrameFromX(x);
        double center = LeftPad + frame * FrameWidth;
        if (Math.Abs(x - center) > Math.Max(7, FrameWidth * 0.45)) return -1;
        return Array.BinarySearch(row.Frames, frame) >= 0 ? frame : -1;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color)
    {
        var pen = new Pen(Frozen(color), 1);
        pen.Freeze();
        return pen;
    }
}
