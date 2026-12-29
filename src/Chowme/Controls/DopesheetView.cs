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
    public const double MasterRowHeight = 20;
    public const double HeaderHeight = RulerHeight + MasterRowHeight;
    public const double RowHeight = 22;
    public const double LeftPad = 10;

    private enum DragMode { None, Cursor, Keys, Marquee, RangeStart, RangeEnd, BlendKey }

    private static readonly Brush RulerBackground = Frozen(Color.FromRgb(0x20, 0x24, 0x33));
    private static readonly Brush MasterRowBackground = Frozen(Color.FromRgb(0x1A, 0x1E, 0x2B));
    private static readonly Brush MasterKeyBrush = Frozen(Color.FromRgb(0xFF, 0xF0, 0xC2));
    private static readonly Brush RowAlternate = Frozen(Color.FromRgb(0x1C, 0x20, 0x2C));
    private static readonly Brush RowLine = Frozen(Color.FromRgb(0x2E, 0x33, 0x45));
    private static readonly Brush TextDim = Frozen(Color.FromRgb(0x9A, 0xA3, 0xBF));
    private static readonly Brush KeyBrush = Frozen(Color.FromRgb(0x8E, 0xC5, 0xFF));
    private static readonly Brush KeySelectedBrush = Frozen(Color.FromRgb(0xFF, 0xD2, 0x4A));
    private static readonly Brush KeyStroke = Frozen(Color.FromRgb(0x12, 0x15, 0x1E));
    private static readonly Brush CursorBrush = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Brush MarqueeFill = Frozen(Color.FromArgb(38, 0x8E, 0xC5, 0xFF));
    private static readonly Brush RangeMask = Frozen(Color.FromArgb(76, 0x06, 0x08, 0x10));
    private static readonly Brush RangeInBrush = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Brush RangeOutBrush = Frozen(Color.FromRgb(0xF5, 0xA6, 0x23));
    private static readonly Pen GridPen = FrozenPen(Color.FromArgb(38, 255, 255, 255));
    private static readonly Pen SecondPen = FrozenPen(Color.FromArgb(88, 255, 255, 255));
    private static readonly Pen RowLinePen = new(RowLine, 1);
    private static readonly Pen KeyStrokePen = new(KeyStroke, 1);
    private static readonly Pen CursorPen = new(CursorBrush, 1.5);
    private static readonly Pen MarqueePen = FrozenPen(Color.FromRgb(0x8E, 0xC5, 0xFF));
    private static readonly Pen RangeInPen = FrozenPen(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Pen RangeOutPen = FrozenPen(Color.FromRgb(0xF5, 0xA6, 0x23));
    private static readonly Brush MarkerBrush = Frozen(Color.FromRgb(0xC8, 0x9B, 0xFF));
    private static readonly Pen MarkerPen = FrozenPen(Color.FromArgb(170, 0xC8, 0x9B, 0xFF));
    private static readonly Brush EventBrush = Frozen(Color.FromRgb(0xFF, 0x9F, 0x43));
    private static readonly Pen EventPen = FrozenPen(Color.FromRgb(0xFF, 0x9F, 0x43));
    private static readonly Brush BlendKeyBrush = Frozen(Color.FromRgb(0xC8, 0x9B, 0xFF));

    private double _frameWidth = 14;
    private DragMode _drag = DragMode.None;
    private int _dragAnchorFrame;
    private int _lastDragDelta;
    private AnimationKeyRef? _anchorKey;
    private int _blendDragNode = -1;
    private int _blendDragFrame;
    private int _blendDragCurrent;
    private SortedDictionary<int, float>? _blendDragStart;
    private string _filter = "";
    private Point _marqueeStart;
    private Point _marqueeEnd;
    private bool _editGroupOpen;
    private bool _rangeEnabled;
    private int _rangeStart;
    private int _rangeEnd;

    public AnimationEditSession? Session { get; private set; }
    public event EventHandler? FrameChanged;
    public event EventHandler? SelectionChanged;
    public event EventHandler? SessionChanged;
    public event Action<int, int>? RangeChanged;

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

    /// <summary>Row filter text: shows only rows whose bone name or property label contains it.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            string next = value ?? "";
            if (_filter == next) return;
            _filter = next;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public void SetSession(AnimationEditSession? session)
    {
        Session = session;
        _drag = DragMode.None;
        _editGroupOpen = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Sets the playback range marks drawn on the timeline (in and out frames).</summary>
    public void SetPlaybackRange(bool enabled, int start, int end)
    {
        _rangeEnabled = enabled;
        _rangeStart = Math.Max(0, start);
        _rangeEnd = Math.Max(_rangeStart, end);
        InvalidateVisual();
    }

    private List<AnimationPropertyRow> GetRows()
    {
        var rows = Session?.Rows() ?? (IReadOnlyList<AnimationPropertyRow>)Array.Empty<AnimationPropertyRow>();
        if (string.IsNullOrWhiteSpace(_filter)) return rows.ToList();
        string filter = _filter.Trim();
        return rows.Where(r => r.NodeName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                               KindLabel(r.Kind).Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static string KindLabel(AnimationPropertyKind kind) => kind switch
    {
        AnimationPropertyKind.Position => Loc.T("yoink.editor.property.position"),
        AnimationPropertyKind.Rotation => Loc.T("yoink.editor.property.rotation"),
        AnimationPropertyKind.Scale => Loc.T("yoink.editor.property.scale"),
        _ => kind.ToString()
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 240;
        double height = RulerHeight + RowHeight * 3;
        if (Session != null)
        {
            width = LeftPad * 2 + (Session.LastFrame + 1) * FrameWidth;
            int rows = GetRows().Count + Session.IkBlendRowNodes().Count;
            height = HeaderHeight + Math.Max(1, rows) * RowHeight + 10;
        }
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Session == null) return;
        double width = ActualWidth;
        double height = ActualHeight;
        var rows = GetRows();
        double frameWidth = FrameWidth;
        int lastFrame = Session.LastFrame;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        double X(int frame) => LeftPad + frame * frameWidth;
        var blendNodes = Session.IkBlendRowNodes();
        int totalRows = rows.Count + blendNodes.Count;

        for (int r = 0; r < totalRows; r++)
        {
            double y = HeaderHeight + r * RowHeight;
            if ((r & 1) == 1) dc.DrawRectangle(RowAlternate, null, new Rect(0, y, width, RowHeight));
            dc.DrawLine(RowLinePen, new Point(0, y + RowHeight), new Point(width, y + RowHeight));
        }

        dc.DrawRectangle(RulerBackground, null, new Rect(0, 0, width, RulerHeight));
        dc.DrawRectangle(MasterRowBackground, null, new Rect(0, RulerHeight, width, MasterRowHeight));
        dc.DrawLine(RowLinePen, new Point(0, RulerHeight), new Point(width, RulerHeight));
        dc.DrawLine(RowLinePen, new Point(0, HeaderHeight), new Point(width, HeaderHeight));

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
            double cy = HeaderHeight + r * RowHeight + RowHeight / 2;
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

        // IK blend keys: one extra row per rig IK limb with its FK/IK blend keys (purple diamonds).
        for (int b = 0; b < blendNodes.Count; b++)
        {
            int endNode = blendNodes[b];
            if (!Session.TryGetIkLimb(endNode, out var setup) || setup == null) continue;
            double cy = HeaderHeight + (rows.Count + b) * RowHeight + RowHeight / 2;
            foreach (int frame in setup.BlendKeys.Keys)
            {
                if (frame < 0 || frame > lastFrame) continue;
                double cx = X(frame);
                const double s = 4.5;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(cx, cy - s), true, true);
                    g.LineTo(new Point(cx + s, cy), true, false);
                    g.LineTo(new Point(cx, cy + s), true, false);
                    g.LineTo(new Point(cx - s, cy), true, false);
                }
                geometry.Freeze();
                dc.DrawGeometry(BlendKeyBrush, KeyStrokePen, geometry);
            }
        }

        // Master keys: one diamond per frame with keys in any row. Clicking or dragging a master key affects
        // every key at that frame (all rows below).
        var masterFrames = MasterFrames(rows);
        double masterCy = RulerHeight + MasterRowHeight / 2;
        foreach (int frame in masterFrames)
        {
            double cx = X(frame);
            bool selected = MasterFrameSelected(rows, frame);
            double s = selected ? 5.5 : 4.5;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(cx, masterCy - s), true, true);
                g.LineTo(new Point(cx + s, masterCy), true, false);
                g.LineTo(new Point(cx, masterCy + s), true, false);
                g.LineTo(new Point(cx - s, masterCy), true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(selected ? KeySelectedBrush : MasterKeyBrush, KeyStrokePen, geometry);
        }

        // Markers and events: vertical lines for markers, small diamonds on the ruler for events.
        foreach (var marker in Session.Markers)
        {
            double mx = X((int)Math.Round(marker.Time * Session.Fps));
            dc.DrawLine(MarkerPen, new Point(mx, RulerHeight), new Point(mx, height));
            var label = new FormattedText(marker.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, MarkerBrush, dpi);
            dc.DrawText(label, new Point(mx + 3, RulerHeight + 2));
        }
        foreach (var ev in Session.Events)
        {
            double ex = X((int)Math.Round(ev.Time * Session.Fps));
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(ex, 12), true, true);
                g.LineTo(new Point(ex + 4, 16), true, false);
                g.LineTo(new Point(ex, 20), true, false);
                g.LineTo(new Point(ex - 4, 16), true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(EventBrush, EventPen, geometry);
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

        if (_rangeEnabled && lastFrame > 0)
        {
            double xIn = X(Math.Clamp(_rangeStart, 0, lastFrame));
            double xOut = X(Math.Clamp(_rangeEnd, 0, lastFrame));
            double xEnd = X(lastFrame);
            if (xIn > 0) dc.DrawRectangle(RangeMask, null, new Rect(0, RulerHeight, xIn, Math.Max(0, height - RulerHeight)));
            if (xOut < xEnd) dc.DrawRectangle(RangeMask, null, new Rect(xOut, RulerHeight, xEnd - xOut, Math.Max(0, height - RulerHeight)));
            dc.DrawLine(RangeInPen, new Point(xIn, 0), new Point(xIn, height));
            dc.DrawLine(RangeOutPen, new Point(xOut, 0), new Point(xOut, height));
            var inLabel = new FormattedText("In", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, RangeInBrush, dpi);
            var outLabel = new FormattedText("Out", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, RangeOutBrush, dpi);
            dc.DrawText(inLabel, new Point(Math.Min(width - inLabel.Width - 2, xIn + 3), RulerHeight - inLabel.Height - 1));
            dc.DrawText(outLabel, new Point(Math.Max(2, Math.Min(width - outLabel.Width - 2, xOut - outLabel.Width - 3)), RulerHeight - outLabel.Height - 1));
        }
        if (_drag == DragMode.Marquee)
        {
            double x = Math.Min(_marqueeStart.X, _marqueeEnd.X);
            double y = Math.Min(_marqueeStart.Y, _marqueeEnd.Y);
            var rect = new Rect(x, y, Math.Abs(_marqueeStart.X - _marqueeEnd.X), Math.Abs(_marqueeStart.Y - _marqueeEnd.Y));
            dc.DrawRectangle(MarqueeFill, MarqueePen, rect);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Session == null) return;
        Focus();
        var p = e.GetPosition(this);
        // Alt forces the box selector anywhere, even on top of keys. Motion capture clips with a key on every
        // frame leave no empty pixel, so this is the only way to drag a box over the yellow master keys.
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (p.Y < RulerHeight)
        {
            if (_rangeEnabled && Session != null)
            {
                double inX = LeftPad + Math.Clamp(_rangeStart, 0, Session.LastFrame) * FrameWidth;
                double outX = LeftPad + Math.Clamp(_rangeEnd, 0, Session.LastFrame) * FrameWidth;
                double dIn = Math.Abs(p.X - inX);
                double dOut = Math.Abs(p.X - outX);
                if (dIn <= 6 || dOut <= 6)
                {
                    _drag = dIn <= dOut ? DragMode.RangeStart : DragMode.RangeEnd;
                    CaptureMouse();
                    e.Handled = true;
                    return;
                }
            }
            _drag = DragMode.Cursor;
            CaptureMouse();
            SetCursorFromX(p.X);
            e.Handled = true;
            return;
        }
        var rows = GetRows();
        var blendNodes = Session.IkBlendRowNodes();
        if (p.Y < HeaderHeight)
        {
            int masterFrame = FrameFromX(p.X);
            double masterCenter = LeftPad + masterFrame * FrameWidth;
            if (!alt && MasterFrames(rows).Contains(masterFrame) && Math.Abs(p.X - masterCenter) <= Math.Max(7, FrameWidth * 0.45))
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                Session.SelectKeysAtFrame(masterFrame, ctrl);
                _anchorKey = null;
                _dragAnchorFrame = masterFrame;
                _drag = Session.SelectedKeys.Count > 0 ? DragMode.Keys : DragMode.None;
                if (_drag == DragMode.Keys)
                {
                    BeginKeyDrag(masterFrame);
                    CaptureMouse();
                }
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
            _drag = DragMode.Marquee;
            _marqueeStart = _marqueeEnd = p;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        int rowIndex = (int)((p.Y - HeaderHeight) / RowHeight);
        if (!alt && rowIndex >= 0 && rowIndex < rows.Count)
        {
            var row = rows[rowIndex];
            int hit = HitKey(row, p.X);
            if (hit >= 0)
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                var keyHit = new AnimationKeyRef(row.NodeIndex, row.Kind, hit);
                if (shift && _anchorKey is { } anchor && anchor.NodeIndex == keyHit.NodeIndex && anchor.Kind == keyHit.Kind)
                {
                    Session.SelectKeyRange(anchor, keyHit, ctrl);
                }
                else
                {
                    Session.SelectKey(keyHit, ctrl);
                    _anchorKey = keyHit;
                }
                _dragAnchorFrame = hit;
                _drag = Session.SelectedKeys.Contains(keyHit) ? DragMode.Keys : DragMode.None;
                if (_drag == DragMode.Keys)
                {
                    BeginKeyDrag(hit);
                    CaptureMouse();
                }
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }
        int blendIndex = rowIndex - rows.Count;
        if (!alt && blendIndex >= 0 && blendIndex < blendNodes.Count)
        {
            int endNode = blendNodes[blendIndex];
            if (Session.TryGetIkLimb(endNode, out var setup) && setup != null)
            {
                int hitFrame = -1;
                int frame = FrameFromX(p.X);
                if (Math.Abs(p.X - (LeftPad + frame * FrameWidth)) <= Math.Max(7, FrameWidth * 0.45) && setup.BlendKeys.ContainsKey(frame))
                    hitFrame = frame;
                if (hitFrame >= 0)
                {
                    _drag = DragMode.BlendKey;
                    _blendDragNode = endNode;
                    _blendDragFrame = hitFrame;
                    _blendDragCurrent = hitFrame;
                    _blendDragStart = new SortedDictionary<int, float>(setup.BlendKeys);
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
                if (e.ClickCount == 2)
                {
                    if (Session.KeyIkLimbBlend(endNode, frame)) SessionChanged?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }
        // Empty area: start a selection rectangle (Ctrl adds to the selection).
        _drag = DragMode.Marquee;
        _marqueeStart = _marqueeEnd = p;
        CaptureMouse();
        e.Handled = true;
    }

    /// <summary>Starts dragging the selected keys: a preview move keeps keys passed over during the drag and only
    /// overwrites a key when the mouse is released on top of it.</summary>
    private void BeginKeyDrag(int originFrame)
    {
        if (Session == null) return;
        _dragAnchorFrame = originFrame;
        _lastDragDelta = 0;
        Session.BeginKeyMove();
        Session.BeginEditGroup();
        _editGroupOpen = true;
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
        if (_drag == DragMode.Marquee)
        {
            _marqueeEnd = p;
            InvalidateVisual();
            return;
        }
        if (_drag == DragMode.RangeStart)
        {
            int start = Math.Clamp(FrameFromX(p.X), 0, _rangeEnd);
            if (start == _rangeStart) return;
            _rangeStart = start;
            RangeChanged?.Invoke(_rangeStart, _rangeEnd);
            InvalidateVisual();
            return;
        }
        if (_drag == DragMode.RangeEnd)
        {
            int end = Math.Clamp(FrameFromX(p.X), _rangeStart, Session?.LastFrame ?? _rangeEnd);
            if (end == _rangeEnd) return;
            _rangeEnd = end;
            RangeChanged?.Invoke(_rangeStart, _rangeEnd);
            InvalidateVisual();
            return;
        }
        if (_drag == DragMode.BlendKey)
        {
            if (Session.TryGetIkLimb(_blendDragNode, out var blendSetup) && blendSetup != null && _blendDragStart != null)
            {
                int targetFrame = FrameFromX(p.X);
                if (targetFrame == _blendDragCurrent) return;
                _blendDragCurrent = targetFrame;
                // Restore the keys from the drag start, then move the dragged key: passing over another blend key
                // does not delete it; only dropping on it overwrites it.
                blendSetup.BlendKeys.Clear();
                foreach (var pair in _blendDragStart) blendSetup.BlendKeys[pair.Key] = pair.Value;
                Session.MoveIkLimbBlendKey(_blendDragNode, _blendDragFrame, targetFrame);
                InvalidateVisual();
                SessionChanged?.Invoke(this, EventArgs.Empty);
            }
            return;
        }
        if (_drag != DragMode.Keys) return;
        int frame = FrameFromX(p.X);
        int delta = frame - _dragAnchorFrame;
        if (delta == _lastDragDelta) return;
        _lastDragDelta = delta;
        Session.PreviewMoveSelectedKeys(delta);
        InvalidateMeasure();
        InvalidateVisual();
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == DragMode.None) return;
        if (_drag == DragMode.Marquee)
        {
            _marqueeEnd = e.GetPosition(this);
            var rect = new Rect(Math.Min(_marqueeStart.X, _marqueeEnd.X), Math.Min(_marqueeStart.Y, _marqueeEnd.Y),
                Math.Abs(_marqueeStart.X - _marqueeEnd.X), Math.Abs(_marqueeStart.Y - _marqueeEnd.Y));
            if (rect.Width < 3 && rect.Height < 3)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                {
                    Session?.ClearSelection();
                    _anchorKey = null;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                SelectKeysInRect(rect, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
            }
        }
        // Drop: the blend key stays where the mouse was released, overwriting any key already there.
        _blendDragStart = null;
        _blendDragNode = -1;
        if (_editGroupOpen)
        {
            Session?.EndKeyMove();
            Session?.EndEditGroup();
            _editGroupOpen = false;
        }
        _drag = DragMode.None;
        ReleaseMouseCapture();
        InvalidateMeasure();
        InvalidateVisual();
        e.Handled = true;
    }

    private void SelectKeysInRect(Rect rect, bool add)
    {
        if (Session == null) return;
        if (!add) Session.ClearSelection();
        var rows = GetRows();
        // The yellow master keys at the top select every key at that frame, including all bones and properties.
        double masterCy = RulerHeight + MasterRowHeight / 2;
        foreach (int frame in MasterFrames(rows))
        {
            double cx = LeftPad + frame * FrameWidth;
            if (!new Rect(cx - 5, masterCy - 5, 10, 10).IntersectsWith(rect)) continue;
            Session.SelectKeysAtFrame(frame, true);
        }
        AnimationKeyRef? last = null;
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            double cy = HeaderHeight + r * RowHeight + RowHeight / 2;
            foreach (int frame in row.Frames)
            {
                var point = new Point(LeftPad + frame * FrameWidth, cy);
                var keyBox = new Rect(point.X - 5, point.Y - 5, 10, 10);
                if (!keyBox.IntersectsWith(rect)) continue;
                var keyRef = new AnimationKeyRef(row.NodeIndex, row.Kind, frame);
                if (!Session.SelectedKeys.Contains(keyRef)) Session.SelectKey(keyRef, true);
                last = keyRef;
            }
        }
        if (last is { } anchor) _anchorKey = anchor;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        FrameWidth = FrameWidth + (e.Delta > 0 ? 2 : -2);
        SessionChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (Session == null) return;
        var p = e.GetPosition(this);
        var rows = GetRows();
        int rowIndex = p.Y >= HeaderHeight ? (int)((p.Y - HeaderHeight) / RowHeight) : -1;
        AnimationPropertyRow? row = rowIndex >= 0 && rowIndex < rows.Count ? rows[rowIndex] : null;
        var blendNodes = Session.IkBlendRowNodes();
        int blendRow = rowIndex - rows.Count;
        int blendNode = blendRow >= 0 && blendRow < blendNodes.Count ? blendNodes[blendRow] : -1;
        int clickedFrame = p.Y >= HeaderHeight ? FrameFromX(p.X) : Session.CurrentFrame;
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
        if (blendNode >= 0)
        {
            int blendFrame = FrameFromX(p.X);
            var addBlend = new MenuItem { Header = Loc.T("yoink.editor.ik.limb.key") };
            addBlend.Click += (_, _) =>
            {
                if (Session == null) return;
                if (Session.KeyIkLimbBlend(blendNode, blendFrame)) RefreshAndNotify();
            };
            menu.Items.Add(addBlend);
            bool hasBlendKey = Session.TryGetIkLimb(blendNode, out var blendSetup) && blendSetup != null && blendSetup.BlendKeys.ContainsKey(blendFrame);
            var removeBlend = new MenuItem { Header = Loc.T("yoink.editor.deleteKey"), IsEnabled = hasBlendKey };
            removeBlend.Click += (_, _) =>
            {
                if (Session == null) return;
                if (Session.RemoveIkLimbBlendKey(blendNode, blendFrame)) RefreshAndNotify();
            };
            menu.Items.Add(removeBlend);
            menu.IsOpen = true;
            e.Handled = true;
            return;
        }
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
        var duplicate = new MenuItem { Header = Loc.T("yoink.editor.duplicateKey") };
        duplicate.Click += (_, _) =>
        {
            if (Session == null) return;
            if (Session.DuplicateSelectedKeys() > 0) RefreshAndNotify();
        };
        var pasteRow = new MenuItem { Header = Loc.T("yoink.editor.pasteRow"), IsEnabled = row != null && Session.HasClipboard };
        if (row != null)
        {
            var pasteRowTarget = row;
            pasteRow.Click += (_, _) =>
            {
                if (Session == null) return;
                if (Session.PasteKeysToRow(pasteRowTarget.NodeIndex, pasteRowTarget.Kind, clickedFrame) > 0) RefreshAndNotify();
            };
        }
        var mirrorKeys = new MenuItem { Header = Loc.T("yoink.editor.mirrorKeys"), IsEnabled = Session.SelectedKeys.Count > 0 };
        mirrorKeys.Click += (_, _) =>
        {
            if (Session == null) return;
            if (Session.MirrorSelectedKeys() > 0) RefreshAndNotify();
        };
        menu.Items.Add(duplicate);
        menu.Items.Add(pasteRow);
        menu.Items.Add(mirrorKeys);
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
        if (Session.PlaybackRangeEnabled)
            frame = Math.Clamp(frame, Session.PlaybackRangeStart, Session.PlaybackRangeEnd);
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

    private static SortedSet<int> MasterFrames(List<AnimationPropertyRow> rows)
    {
        var frames = new SortedSet<int>();
        foreach (var row in rows)
            foreach (int frame in row.Frames) frames.Add(frame);
        return frames;
    }

    private bool MasterFrameSelected(List<AnimationPropertyRow> rows, int frame)
    {
        if (Session == null) return false;
        bool any = false;
        foreach (var row in rows)
        {
            if (Array.BinarySearch(row.Frames, frame) < 0) continue;
            any = true;
            if (!Session.SelectedKeys.Contains(new AnimationKeyRef(row.NodeIndex, row.Kind, frame))) return false;
        }
        return any;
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
