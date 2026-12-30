using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Core;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>Direction a key drag can follow in the curve view: free, only in time (horizontal) or only in value (vertical).</summary>
public enum CurveDragAxis
{
    Free = 0,
    Horizontal = 1,
    Vertical = 2
}

/// <summary>Curve view of the Animation Editor: draws one property curve for one axis, its keys and its tangent handles.</summary>
public sealed class CurveView : FrameworkElement
{
    private const double PlotLeft = 46;
    private const double PlotRight = 12;
    private const double PlotTop = 10;
    private const double PlotBottom = 18;
    /// <summary>Maximum zoom out: the view can span three times the clip length.</summary>
    private const double ZoomOutFactor = 3.0;

    private static readonly Brush TextDim = Frozen(Color.FromRgb(0x9A, 0xA3, 0xBF));
    private static readonly Brush TextFaint = Frozen(Color.FromRgb(0x7C, 0x86, 0xA6));
    private static readonly Brush CurveBrush = Frozen(Color.FromRgb(0x8E, 0xC5, 0xFF));
    private static readonly Brush KeyBrush = Frozen(Color.FromRgb(0x8E, 0xC5, 0xFF));
    private static readonly Brush KeySelectedBrush = Frozen(Color.FromRgb(0xFF, 0xD2, 0x4A));
    private static readonly Brush KeyStroke = Frozen(Color.FromRgb(0x12, 0x15, 0x1E));
    private static readonly Brush OutHandleBrush = Frozen(Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly Brush InHandleBrush = Frozen(Color.FromRgb(0x2D, 0xD4, 0xBF));
    private static readonly Brush CursorBrush = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Brush Background = Frozen(Color.FromRgb(0x14, 0x18, 0x24));
    private static readonly Brush MarqueeFill = Frozen(Color.FromArgb(38, 0x8E, 0xC5, 0xFF));
    private static readonly Brush RangeMask = Frozen(Color.FromArgb(56, 0x06, 0x08, 0x10));
    private static readonly Pen RangeInPen = FrozenPen(Color.FromRgb(0x4A, 0xDE, 0x80), 1.4);
    private static readonly Pen RangeOutPen = FrozenPen(Color.FromRgb(0xF5, 0xA6, 0x23), 1.4);
    private static readonly Pen GridPen = FrozenPen(Color.FromArgb(32, 255, 255, 255), 1);
    private static readonly Pen SecondPen = FrozenPen(Color.FromArgb(72, 255, 255, 255), 1);
    private static readonly Pen ZeroPen = FrozenPen(Color.FromArgb(70, 255, 255, 255), 1);
    private static readonly Pen MarqueePen = FrozenPen(Color.FromRgb(0x8E, 0xC5, 0xFF), 1);
    private static readonly Pen CurvePen = FrozenPen(Color.FromRgb(0x8E, 0xC5, 0xFF), 1.6);
    private static readonly Pen CursorPen = FrozenPen(Color.FromRgb(0x4A, 0xDE, 0x80), 1.2);
    private static readonly Pen KeyStrokePen = new(KeyStroke, 1);
    private static readonly Pen OutHandlePen = new(OutHandleBrush, 1.2);
    private static readonly Pen InHandlePen = new(InHandleBrush, 1.2);

    private readonly List<(AnimationKeyRef Key, bool Outgoing, double X, double Y, double KeyX, double KeyY)> _handles = new();
    private readonly Dictionary<AnimationKeyRef, float> _dragStartValues = new();
    private AnimationEditSession? _session;
    private int _nodeIndex = -1;
    private AnimationPropertyKind _kind;
    private int _axis;
    private bool _draggingKey;
    private bool _draggingHandle;
    private bool _dragOutgoing;
    private int _dragAnchorFrame;
    private int _dragAppliedDelta;
    private AnimationKeyRef? _anchorKey;
    private AnimationKeyRef _dragKey;
    private float _dragStartAnchorValue;
    private CurveDragAxis _dragAxis = CurveDragAxis.Free;
    private double _handleGrabOffsetTicks;

    private double _viewStartFrame;
    private double _viewEndFrame;
    private double _viewLastFrame;
    private bool _viewValid;

    private bool _rangeEnabled;
    private int _rangeStart;
    private int _rangeEnd;

    private bool _marquee;
    private List<AnimationKeyRef>? _marqueeBaseKeys;
    private bool _marqueeAdditive;
    private Point _marqueeStart;
    private Point _marqueeEnd;
    private bool _boxSelectMode;
    private bool _snapEnabled = true;
    private double _snapPixels = 6;
    private bool _zoomRectActive;
    private Point _zoomStart;
    private Point _zoomEnd;
    private readonly bool[] _showAxis = { true, true, true };
    private List<int> _dragOriginFrames = new();
    private List<int> _dragSnapTargets = new();
    private static readonly Pen AxisXPen = FrozenPen(Color.FromRgb(0xFF, 0x6B, 0x7B), 1.1);
    private static readonly Pen AxisYPen = FrozenPen(Color.FromRgb(0x4A, 0xDE, 0x80), 1.1);
    private static readonly Pen AxisZPen = FrozenPen(Color.FromRgb(0xC8, 0x9B, 0xFF), 1.1);
    private static readonly Pen ZoomPen = FrozenPen(Color.FromRgb(0xFF, 0xD2, 0x4A), 1);
    private static readonly Brush ZoomFill = Frozen(Color.FromArgb(26, 0xFF, 0xD2, 0x4A));
    private bool _panning;
    private Point _panStart;
    private double _panStartView;
    private double _panEndView;

    private double _plotLeft, _plotTop, _plotRight, _plotBottom;
    private float _minValue, _maxValue;
    private bool _dragRangeFrozen;
    private float _dragMinValue, _dragMaxValue;
    private bool _snapTangents;
    private double _tangentSnapStep = 1.0;

    public event EventHandler? Changed;
    public event EventHandler? SelectionChanged;
    /// <summary>Raised on every mouse move while a selection rectangle is dragged, before the mouse is released.</summary>
    public event EventHandler? SelectionPreview;
    /// <summary>Raised when the user double-clicks an existing key, to open the key value window.</summary>
    public Action<AnimationKeyRef>? KeyDoubleClicked;

    public CurveView()
    {
        Focusable = true;
        ClipToBounds = true;
        KeyStrokePen.Freeze();
        OutHandlePen.Freeze();
        InHandlePen.Freeze();
    }

    /// <summary>Sets the playback range drawn in the curve view.</summary>
    public void SetPlaybackRange(bool enabled, int start, int end)
    {
        _rangeEnabled = enabled;
        _rangeStart = Math.Max(0, start);
        _rangeEnd = Math.Max(_rangeStart, end);
        InvalidateVisual();
    }

    public void SetSession(AnimationEditSession session)
    {
        _session = session;
        ResetView();
    }

    /// <summary>Direction that a key drag follows: free, only horizontal (time) or only vertical (value).</summary>
    public CurveDragAxis DragAxis
    {
        get => _dragAxis;
        set => _dragAxis = value;
    }

    /// <summary>Fixed box select: a left drag draws the selection rectangle even on top of keys.</summary>
    public bool BoxSelectMode
    {
        get => _boxSelectMode;
        set => _boxSelectMode = value;
    }

    /// <summary>Snaps dragged keys to keys of other rows, markers and events while close.</summary>
    public bool SnapEnabled
    {
        get => _snapEnabled;
        set => _snapEnabled = value;
    }

    public double SnapPixels
    {
        get => _snapPixels;
        set { _snapPixels = double.IsFinite(value) ? Math.Clamp(value, 0, 40) : 6; }
    }

    /// <summary>Shows or hides the overlay curve of one axis (0 X, 1 Y, 2 Z). The active axis is always drawn.</summary>
    public void SetAxisVisible(int axis, bool visible)
    {
        if (axis < 0 || axis > 2) return;
        _showAxis[axis] = visible;
        InvalidateVisual();
    }

    public bool IsAxisVisible(int axis) => axis >= 0 && axis <= 2 && _showAxis[axis];

    public double ViewStartFrame => _viewStartFrame;
    public double ViewEndFrame => _viewEndFrame;

    /// <summary>Sets the tangent snap used while dragging a tangent handle. The step is in value units per second.</summary>
    public void SetTangentSnap(bool enabled, double stepPerSecond)
    {
        _snapTangents = enabled;
        _tangentSnapStep = double.IsFinite(stepPerSecond) && stepPerSecond > 0 ? stepPerSecond : 1.0;
    }

    public void SetRow(int nodeIndex, AnimationPropertyKind kind, int axis)
    {
        _dragKey = default;
        _draggingKey = false;
        _draggingHandle = false;
        _handles.Clear();
        _dragRangeFrozen = false;
        // Keep the zoom and pan while the same curve stays open (for example after deleting a key or
        // refreshing the editor); only a different curve resets the view.
        bool rowChanged = _nodeIndex != nodeIndex || _kind != kind;
        _nodeIndex = nodeIndex;
        _kind = kind;
        _axis = Math.Clamp(axis, 0, 2);
        if (rowChanged) ResetView();
    }

    public void ClearRow()
    {
        _nodeIndex = -1;
        _handles.Clear();
        ResetView();
    }

    public void Refresh() => InvalidateVisual();

    /// <summary>Shows the whole clip again (F key or double click on empty space resets too).</summary>
    public void ResetView()
    {
        _viewValid = false;
        _marquee = false;
        _panning = false;
        _dragRangeFrozen = false;
        InvalidateVisual();
    }

    private double LastFrame => _session == null ? 1 : Math.Max(1, _session.LastFrame);

    private void EnsureView()
    {
        double last = LastFrame;
        if (!_viewValid || Math.Abs(_viewLastFrame - last) > 1e-6)
        {
            _viewStartFrame = 0;
            _viewEndFrame = last;
            _viewLastFrame = last;
            _viewValid = true;
            return;
        }
        ClampView();
    }

    private void ClampView()
    {
        double last = LastFrame;
        double minSpan = Math.Min(2.0, last);
        double maxSpan = Math.Max(minSpan, last * ZoomOutFactor);
        double span = Math.Clamp(_viewEndFrame - _viewStartFrame, minSpan, maxSpan);
        // Zoomed out past the clip, the clip may sit anywhere in view without leaving it.
        double minStart = Math.Min(0, last - span);
        double maxStart = Math.Max(0, last - span);
        if (_viewStartFrame < minStart) _viewStartFrame = minStart;
        if (_viewStartFrame > maxStart) _viewStartFrame = maxStart;
        _viewEndFrame = _viewStartFrame + span;
        _viewLastFrame = last;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 20 || height < 20) return;
        dc.DrawRectangle(Background, null, new Rect(0, 0, width, height));
        _handles.Clear();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var keys = _session?.GetCurveKeys(_nodeIndex, _kind);
        EnsureView();
        if (_session == null || keys == null || keys.Length == 0)
        {
            var message = new FormattedText(Loc.T("yoink.editor.curve.none"), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, 11, TextFaint, dpi);
            dc.DrawText(message, new Point(Math.Max(8, (width - message.Width) / 2), (height - message.Height) / 2));
            return;
        }

        double lastFrame = LastFrame;
        double viewStart = _viewStartFrame;
        double viewEnd = _viewEndFrame;
        double viewSpan = Math.Max(1e-6, viewEnd - viewStart);
        double ticksPerFrame = _session.TicksPerSecond / _session.Fps;

        float minValue = float.MaxValue, maxValue = float.MinValue;
        double sampleStart = Math.Max(0, viewStart);
        double sampleEnd = Math.Min(lastFrame, viewEnd);
        if (sampleEnd < sampleStart) sampleEnd = sampleStart;
        double sampleStep = Math.Max(0.1, (sampleEnd - sampleStart) / 240.0);
        var samplesByAxis = new List<(double Frame, float Value)>?[3];
        for (int a = 0; a < 3; a++)
        {
            if (a != _axis && !_showAxis[a]) continue;
            var list = new List<(double Frame, float Value)>();
            foreach (var key in keys)
            {
                float v = AxisOf(key.Value, a);
                if (v < minValue) minValue = v;
                if (v > maxValue) maxValue = v;
            }
            for (double frame = sampleStart; frame <= sampleEnd + 1e-6; frame += sampleStep)
            {
                float v = AxisOf(AnimationSampler.SampleVector(keys, frame * ticksPerFrame), a);
                list.Add((frame, v));
                if (v < minValue) minValue = v;
                if (v > maxValue) maxValue = v;
            }
            if (list.Count == 0 || list[^1].Frame < sampleEnd - 1e-6)
            {
                float v = AxisOf(AnimationSampler.SampleVector(keys, sampleEnd * ticksPerFrame), a);
                list.Add((sampleEnd, v));
                if (v < minValue) minValue = v;
                if (v > maxValue) maxValue = v;
            }
            samplesByAxis[a] = list;
        }
        var samples = samplesByAxis[_axis] ?? new List<(double Frame, float Value)>();
        if (!float.IsFinite(minValue) || !float.IsFinite(maxValue)) { minValue = 0; maxValue = 1; }
        float range = maxValue - minValue;
        if (range < 1e-4f) { minValue -= 1f; maxValue += 1f; range = maxValue - minValue; }
        minValue -= range * 0.12f;
        maxValue += range * 0.12f;
        if (_dragRangeFrozen)
        {
            minValue = _dragMinValue;
            maxValue = _dragMaxValue;
        }
        else
        {
            _dragMinValue = minValue;
            _dragMaxValue = maxValue;
        }

        _plotLeft = PlotLeft;
        _plotTop = PlotTop;
        _plotRight = Math.Max(_plotLeft + 10, width - PlotRight);
        _plotBottom = Math.Max(_plotTop + 10, height - PlotBottom);
        _minValue = minValue;
        _maxValue = maxValue;

        double X(double frame) => _plotLeft + (frame - viewStart) / viewSpan * (_plotRight - _plotLeft);
        double Y(double value) => _plotBottom - (value - minValue) / (maxValue - minValue) * (_plotBottom - _plotTop);

        // Horizontal value lines and labels.
        for (int i = 0; i <= 4; i++)
        {
            double t = i / 4.0;
            double value = minValue + (maxValue - minValue) * t;
            double y = Y(value);
            dc.DrawLine(Math.Abs(value) < 1e-5 ? ZeroPen : GridPen, new Point(_plotLeft, y), new Point(_plotRight, y));
            var label = new FormattedText(value.ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 9.5, TextFaint, dpi);
            dc.DrawText(label, new Point(Math.Max(2, _plotLeft - label.Width - 4), y - label.Height / 2));
        }

        // Second lines and frame subdivisions.
        int fps = Math.Max(1, (int)Math.Round(_session.Fps));
        double firstSecond = Math.Floor(Math.Max(0, viewStart) / fps);
        double lastSecond = Math.Ceiling(Math.Min(lastFrame, viewEnd) / fps);
        for (double sec = firstSecond; sec <= lastSecond + 1e-6; sec++)
        {
            double frame = sec * fps;
            if (frame < -1e-6 || frame > lastFrame + 1e-6) continue;
            double x = X(frame);
            dc.DrawLine(SecondPen, new Point(x, _plotTop), new Point(x, _plotBottom));
            var label = new FormattedText($"{sec:0}:00", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 9, TextFaint, dpi);
            dc.DrawText(label, new Point(x + 2, _plotBottom + 2));
        }
        double pixelsPerFrame = (viewEnd - viewStart) > 1e-9 ? (_plotRight - _plotLeft) / viewSpan : 0;
        if (pixelsPerFrame >= 6)
        {
            int f0 = (int)Math.Ceiling(viewStart);
            int f1 = (int)Math.Floor(viewEnd);
            for (int f = f0; f <= f1; f++)
            {
                if (f % fps == 0) continue;
                double x = X(f);
                dc.DrawLine(GridPen, new Point(x, _plotTop), new Point(x, _plotBottom));
            }
        }

        if (_rangeEnabled && lastFrame > 0)
        {
            double xIn = Math.Clamp(X(Math.Clamp(_rangeStart, 0, lastFrame)), _plotLeft, _plotRight);
            double xOut = Math.Clamp(X(Math.Clamp(_rangeEnd, 0, lastFrame)), _plotLeft, _plotRight);
            if (xIn > _plotLeft) dc.DrawRectangle(RangeMask, null, new Rect(_plotLeft, _plotTop, xIn - _plotLeft, _plotBottom - _plotTop));
            if (xOut < _plotRight) dc.DrawRectangle(RangeMask, null, new Rect(xOut, _plotTop, _plotRight - xOut, _plotBottom - _plotTop));
        }

        // Curves: the active axis in blue, other visible axes as colored overlays (X red, Y green, Z purple).
        for (int a = 0; a < 3; a++)
        {
            var list = samplesByAxis[a];
            if (list == null || list.Count == 0) continue;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                bool first = true;
                foreach (var (frame, value) in list)
                {
                    var p = new Point(X(frame), Y(value));
                    if (first) { g.BeginFigure(p, false, false); first = false; }
                    else g.LineTo(p, true, true);
                }
            }
            geometry.Freeze();
            dc.DrawGeometry(null, a == _axis ? CurvePen : a == 0 ? AxisXPen : a == 1 ? AxisYPen : AxisZPen, geometry);
        }

        if (_rangeEnabled && lastFrame > 0)
        {
            double xIn = Math.Clamp(X(Math.Clamp(_rangeStart, 0, lastFrame)), _plotLeft, _plotRight);
            double xOut = Math.Clamp(X(Math.Clamp(_rangeEnd, 0, lastFrame)), _plotLeft, _plotRight);
            dc.DrawLine(RangeInPen, new Point(xIn, _plotTop), new Point(xIn, _plotBottom));
            dc.DrawLine(RangeOutPen, new Point(xOut, _plotTop), new Point(xOut, _plotBottom));
        }

        // Cursor.
        double cursorFrame = Math.Clamp(_session.CurrentFrame, viewStart, viewEnd);
        double cursorX = X(cursorFrame);
        dc.DrawLine(CursorPen, new Point(cursorX, _plotTop), new Point(cursorX, _plotBottom));

        // Tangent handles of the selected keys in manual cubic modes. The handle midpoint (X) is the segment
        // third and the height (Y) uses the real curve slope (tangent * weight), so the handle lies on the curve
        // tangent line. A fallback length is used without neighbors.
        ComputeHandles();
        foreach (var handle in _handles)
        {
            var keyPoint = new Point(handle.KeyX, handle.KeyY);
            var handlePoint = new Point(handle.X, handle.Y);
            if (handle.Outgoing)
            {
                dc.DrawLine(OutHandlePen, keyPoint, handlePoint);
                dc.DrawEllipse(OutHandleBrush, null, handlePoint, 4, 4);
            }
            else
            {
                dc.DrawLine(InHandlePen, keyPoint, handlePoint);
                dc.DrawEllipse(InHandleBrush, null, handlePoint, 4, 4);
            }
        }

        // Keys.
        foreach (var key in keys)
        {
            int frame = _session.FrameOfTime(key.Time);
            if (frame < viewStart - 1 || frame > viewEnd + 1) continue;
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, frame);
            bool selected = _session.SelectedKeys.Contains(keyRef);
            var p = new Point(X(frame), Y(Axis(key.Value)));
            dc.DrawEllipse(selected ? KeySelectedBrush : KeyBrush, KeyStrokePen, p, selected ? 5 : 4, selected ? 5 : 4);
        }

        // Selection rectangle.
        if (_marquee)
        {
            var rect = NormalizedRect(_marqueeStart, _marqueeEnd);
            dc.DrawRectangle(MarqueeFill, MarqueePen, rect);
        }
        if (_zoomRectActive)
        {
            var zr = NormalizedRect(_zoomStart, _zoomEnd);
            dc.DrawRectangle(ZoomFill, ZoomPen, zr);
        }
    }

    private static float AxisOf(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    /// <summary>Rebuilds the tangent handle positions from the current view and curve so hit testing never uses
    /// stale coordinates after a selection, zoom or edit.</summary>
    private void ComputeHandles()
    {
        _handles.Clear();
        if (_session == null || _nodeIndex < 0) return;
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return;
        if (_plotRight <= _plotLeft || _plotBottom <= _plotTop) return;
        EnsureView();
        double viewStart = _viewStartFrame;
        double viewEnd = _viewEndFrame;
        double viewSpan = Math.Max(1e-6, viewEnd - viewStart);
        double ticksPerFrame = _session.TicksPerSecond / Math.Max(1e-9, _session.Fps);
        double XFrame(double frame) => _plotLeft + (frame - viewStart) / viewSpan * (_plotRight - _plotLeft);
        double XTime(double ticks) => XFrame(ticks / Math.Max(1e-9, ticksPerFrame));
        double YValue(double value) => _plotBottom - (value - _minValue) / Math.Max(1e-9, _maxValue - _minValue) * (_plotBottom - _plotTop);
        for (int index = 0; index < keys.Length; index++)
        {
            var key = keys[index];
            int frame = _session.FrameOfTime(key.Time);
            if (frame < viewStart - 1 || frame > viewEnd + 1) continue;
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, frame);
            if (!_session.SelectedKeys.Contains(keyRef)) continue;
            if (key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent) continue;
            double outWeight = float.IsFinite(key.OutWeight) ? Math.Clamp(key.OutWeight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : AnimationEditSession.DefaultWeight;
            double inWeight = float.IsFinite(key.InWeight) ? Math.Clamp(key.InWeight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : AnimationEditSession.DefaultWeight;
            double outBase = BaseHandleTicks(keys, index, true);
            double inBase = BaseHandleTicks(keys, index, false);
            double keyValue = Axis(key.Value);
            double keyX = XFrame(frame);
            double keyY = YValue(keyValue);
            double hxOut = XTime(key.Time + outBase * outWeight);
            double hyOut = YValue(keyValue + Axis(key.OutTangent) * outWeight * outWeight * outBase);
            _handles.Add((keyRef, true, hxOut, hyOut, keyX, keyY));
            double hxIn = XTime(key.Time - inBase * inWeight);
            double hyIn = YValue(keyValue - Axis(key.InTangent) * inWeight * inWeight * inBase);
            _handles.Add((keyRef, false, hxIn, hyIn, keyX, keyY));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_session == null || _nodeIndex < 0) return;
        Focus();
        EnsureView();
        ComputeHandles();
        var p = e.GetPosition(this);
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0)
        {
            // Empty or quaternion curve: only an explicit double click creates/converts the editable curve.
            if (e.ClickCount == 2 && IsInsidePlot(p))
            {
                int clickedFrame = FrameFromX(p.X);
                if (_session.EnsureEditableCurve(_nodeIndex, _kind) && _session.AddKey(_nodeIndex, _kind, clickedFrame))
                {
                    var added = new AnimationKeyRef(_nodeIndex, _kind, clickedFrame);
                    _session.SetSelection(new[] { added });
                    _anchorKey = added;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Changed?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                }
                e.Handled = true;
            }
            return;
        }
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        // Alt (or the fixed box mode) starts a selection box even on top of a key.
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        bool box = alt || _boxSelectMode;
        // Keys win over handles near them so small neighboring keys stay selectable.
        AnimationKeyRef? hit = null;
        double best = 8;
        if (!box)
        {
            foreach (var key in keys)
            {
                var keyRef = new AnimationKeyRef(_nodeIndex, _kind, _session.FrameOfTime(key.Time));
                var kp = KeyPoint(key);
                double d = Distance(kp.X, kp.Y, p.X, p.Y);
                if (d < best) { best = d; hit = keyRef; }
            }
        }
        if (hit is { } keyHit)
        {
            if (e.ClickCount == 2)
            {
                _session.SelectKey(keyHit, false);
                _anchorKey = keyHit;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
                KeyDoubleClicked?.Invoke(keyHit);
                e.Handled = true;
                return;
            }
            if (shift && _anchorKey is { } anchor && anchor.NodeIndex == keyHit.NodeIndex && anchor.Kind == keyHit.Kind)
                _session.SelectKeyRange(anchor, keyHit, ctrl);
            else
            {
                _session.SelectKey(keyHit, ctrl);
                _anchorKey = keyHit;
            }
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
            if (_session.SelectedKeys.Contains(keyHit))
            {
                _draggingKey = true;
                _dragKey = keyHit;
                _dragAnchorFrame = keyHit.Frame;
                _dragAppliedDelta = 0;
                _dragOriginFrames = _session.SelectedKeys.Select(k => k.Frame).Distinct().OrderBy(f => f).ToList();
                _dragSnapTargets = SnapTargetFrames();
                FreezeRangeForDrag();
                _session.BeginEditGroup();
                _session.BeginKeyMove();
                SnapshotDragStartValues(keyHit);
                CaptureMouse();
            }
            e.Handled = true;
            return;
        }
        // Keys always win over tangent handles. Handles are only grabbed when the click is not on a key,
        // so dragging a node never turns into dragging one of its handles.
        if (!alt && _handles.Count > 0)
        {
            int bestHandle = -1;
            double bestHandleDistance = 10;
            for (int i = 0; i < _handles.Count; i++)
            {
                var handle = _handles[i];
                double hd = Distance(handle.X, handle.Y, p.X, p.Y);
                if (hd < bestHandleDistance) { bestHandleDistance = hd; bestHandle = i; }
            }
            if (bestHandle >= 0)
            {
                var handle = _handles[bestHandle];
                if (BeginHandleDrag(handle.Key, handle.Outgoing, handle.X, p.X))
                {
                    e.Handled = true;
                    return;
                }
            }
        }
        if (!box && e.ClickCount == 2 && IsInsidePlot(p))
        {
            int frame = FrameFromX(p.X);
            if (_session.AddKey(_nodeIndex, _kind, frame))
            {
                var added = new AnimationKeyRef(_nodeIndex, _kind, frame);
                _session.SetSelection(new[] { added });
                _anchorKey = added;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Changed?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }
        if (IsInsidePlot(p) || _boxSelectMode)
        {
            _marquee = true;
            _marqueeStart = _marqueeEnd = p;
            _marqueeAdditive = ctrl;
            _marqueeBaseKeys = ctrl ? _session.SelectedKeys.ToList() : null;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        _session.ClearSelection();
        _anchorKey = null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    private bool BeginHandleDrag(AnimationKeyRef keyRef, bool outgoing, double handleX, double mouseX)
    {
        if (_session == null) return false;
        _draggingHandle = true;
        _dragKey = keyRef;
        _dragOutgoing = outgoing;
        // Keep the grab offset so a vertical-only drag does not jump the weight.
        double grabTicksPerFrame = _session.TicksPerSecond / Math.Max(1e-9, _session.Fps);
        double grabMouseTicks = FrameAtXDouble(mouseX) * grabTicksPerFrame;
        double grabHandleTicks = FrameAtXDouble(handleX) * grabTicksPerFrame;
        _handleGrabOffsetTicks = grabMouseTicks - grabHandleTicks;
        FreezeRangeForDrag();
        _session.BeginEditGroup();
        CaptureMouse();
        return true;
    }

    private void FreezeRangeForDrag()
    {
        _dragRangeFrozen = true;
        _dragMinValue = _minValue;
        _dragMaxValue = _maxValue;
    }

    private void SnapshotDragStartValues(AnimationKeyRef anchor)
    {
        _dragStartValues.Clear();
        float anchorValue = 0f;
        foreach (var keyRef in _session!.SelectedKeys)
        {
            var keys = _session.GetCurveKeys(keyRef.NodeIndex, keyRef.Kind);
            if (keys == null) continue;
            int index = Array.FindIndex(keys, k => _session.FrameOfTime(k.Time) == keyRef.Frame);
            if (index < 0) continue;
            float value = Axis(keys[index].Value);
            _dragStartValues[keyRef] = value;
            if (keyRef == anchor) anchorValue = value;
        }
        if (!_dragStartValues.ContainsKey(anchor))
        {
            var keys = _session.GetCurveKeys(_nodeIndex, _kind);
            int index = keys == null ? -1 : Array.FindIndex(keys, k => _session.FrameOfTime(k.Time) == anchor.Frame);
            anchorValue = index >= 0 ? Axis(keys![index].Value) : 0f;
        }
        _dragStartAnchorValue = anchorValue;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_session == null) return;
        var p = e.GetPosition(this);
        if (_marquee)
        {
            _marqueeEnd = p;
            // Live preview: keys inside the rectangle highlight while the mouse is still down.
            ApplyCurveMarqueeRect(NormalizedRect(_marqueeStart, _marqueeEnd), _marqueeBaseKeys);
            SelectionPreview?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
            return;
        }
        if (_zoomRectActive)
        {
            _zoomEnd = p;
            InvalidateVisual();
            return;
        }
        if (_panning)
        {
            double dx = p.X - _panStart.X;
            double span = _panEndView - _panStartView;
            double shift = -(dx / Math.Max(1e-6, _plotRight - _plotLeft)) * span;
            _viewStartFrame = _panStartView + shift;
            _viewEndFrame = _panEndView + shift;
            _viewValid = true;
            ClampView();
            InvalidateVisual();
            return;
        }
        if (!_draggingKey && !_draggingHandle) return;
        if (_draggingHandle)
        {
            var keys = _session.GetCurveKeys(_dragKey.NodeIndex, _dragKey.Kind);
            if (keys == null) return;
            int index = Array.FindIndex(keys, k => _session.FrameOfTime(k.Time) == _dragKey.Frame);
            if (index < 0) return;
            var key = keys[index];
            double baseDt = BaseHandleTicks(keys, index, _dragOutgoing);
            double ticksPerFrame = _session.TicksPerSecond / Math.Max(1e-9, _session.Fps);
            double mouseTicks = FrameAtXDouble(p.X) * ticksPerFrame;
            double handleTicks = mouseTicks - _handleGrabOffsetTicks;
            double handleDt = _dragOutgoing ? handleTicks - key.Time : key.Time - handleTicks;
            // Horizontal distance sets the weight (dt / baseDt), like the handle length on screen.
            double rawWeight = handleDt / Math.Max(baseDt, 1e-9);
            double weight = Math.Clamp(double.IsFinite(rawWeight) ? rawWeight : AnimationEditSession.DefaultWeight,
                AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight);
            float value = ValueFromY(p.Y);
            float keyValue = Axis(key.Value);
            // The effective slope uses the weighted handle length (baseDt * weight). The stored tangent is
            // the slope divided by the weight, so the curve follows the mouse at any weight.
            double spanTicks = Math.Max(baseDt * weight, 1e-9);
            double slope = _dragOutgoing
                ? (value - keyValue) / spanTicks
                : (keyValue - value) / spanTicks;
            if (!double.IsFinite(slope)) return;
            if (_snapTangents && _tangentSnapStep > 0)
            {
                double stepPerTick = _tangentSnapStep / Math.Max(1e-9, _session.TicksPerSecond);
                if (stepPerTick > 1e-12)
                    slope = Math.Round(slope / stepPerTick) * stepPerTick;
            }
            double rawTangent = slope / weight;
            if (!double.IsFinite(rawTangent)) return;
            float tangent = (float)rawTangent;
            if (_session.SetKeyTangentHandle(_dragKey, _axis, _dragOutgoing, tangent, (float)weight))
            {
                InvalidateVisual();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (_draggingKey)
        {
            bool allowTime = _dragAxis != CurveDragAxis.Vertical;
            bool allowValue = _dragAxis != CurveDragAxis.Horizontal;
            bool changed = false;
            if (allowTime)
            {
                int frame = FrameFromX(p.X);
                int delta = frame - _dragAnchorFrame;
                if (_snapEnabled && _snapPixels > 0 && _dragOriginFrames.Count > 0 && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
                {
                    double pixelsPerFrame = (_plotRight - _plotLeft) / Math.Max(1e-6, _viewEndFrame - _viewStartFrame);
                    int threshold = Math.Max(1, (int)Math.Round(_snapPixels / Math.Max(1e-6, pixelsPerFrame)));
                    delta = KeySnap.SnapDelta(delta, _dragOriginFrames, _dragSnapTargets, threshold, _session.LastFrame);
                }
                if (delta != _dragAppliedDelta)
                {
                    int applied = _session.PreviewMoveSelectedKeys(delta);
                    if (applied != _dragAppliedDelta) changed = true;
                    _dragAppliedDelta = applied;
                    _dragKey = _dragKey with { Frame = _dragAnchorFrame + applied };
                    if (_anchorKey is { } anchor && _session.SelectedKeys.Contains(_dragKey))
                        _anchorKey = _dragKey;
                }
            }
            if (allowValue)
            {
                float value = ValueFromY(p.Y);
                float deltaValue = value - _dragStartAnchorValue;
                if (MathF.Abs(deltaValue) > 1e-7f && _dragStartValues.Count > 0)
                {
                    foreach (var pair in _dragStartValues.ToList())
                    {
                        // Keys are at their original frame plus the time delta applied by the drag.
                        var current = pair.Key with { Frame = pair.Key.Frame + _dragAppliedDelta };
                        if (_session.SetKeyValue(current, _axis, pair.Value + deltaValue)) changed = true;
                    }
                }
            }
            if (changed)
            {
                InvalidateVisual();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_session == null) return;
        if (_draggingKey || _draggingHandle)
        {
            if (_draggingKey) _session.EndKeyMove();
            _draggingKey = false;
            _draggingHandle = false;
            _dragStartValues.Clear();
            _dragRangeFrozen = false;
            _session.EndEditGroup();
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_marquee)
        {
            _marquee = false;
            _marqueeEnd = e.GetPosition(this);
            ReleaseMouseCapture();
            var rect = NormalizedRect(_marqueeStart, _marqueeEnd);
            bool ctrlUp = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (rect.Width < 3 && rect.Height < 3)
            {
                if (!TryClickKey(_marqueeStart, ctrlUp) && !ctrlUp)
                {
                    _session.ClearSelection();
                    _anchorKey = null;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                ApplyCurveMarqueeRect(rect, _marqueeAdditive ? _marqueeBaseKeys : null);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            _marqueeBaseKeys = null;
            _dragOriginFrames.Clear();
            _dragSnapTargets.Clear();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    // Inclusive overlap test: a rectangle dragged exactly along the key line has zero height and
    // Rect.IntersectsWith treats it as empty, so a flat drag would select nothing.
    private static bool Touches(Rect box, Rect selection) =>
        box.Left <= selection.Right && box.Right >= selection.Left &&
        box.Top <= selection.Bottom && box.Bottom >= selection.Top;

    private void SelectKeysInRect(Rect rect, bool add)
    {
        if (_session == null || _nodeIndex < 0) return;
        ApplyCurveMarqueeRect(rect, add ? _session.SelectedKeys.ToList() : null);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets the selection to the base keys plus every key touched by the rectangle, without raising
    /// SelectionChanged (the live preview and the final drop call it themselves).</summary>
    private void ApplyCurveMarqueeRect(Rect rect, IReadOnlyList<AnimationKeyRef>? baseKeys)
    {
        if (_session == null || _nodeIndex < 0) return;
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return;
        _session.ClearSelection();
        if (baseKeys != null)
            foreach (var key in baseKeys) _session.SelectKey(key, true);
        AnimationKeyRef? last = null;
        foreach (var key in keys)
        {
            var kp = KeyPoint(key);
            if (!Touches(new Rect(kp.X - 5, kp.Y - 5, 10, 10), rect)) continue;
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, _session.FrameOfTime(key.Time));
            if (!_session.SelectedKeys.Contains(keyRef)) _session.SelectKey(keyRef, true);
            last = keyRef;
        }
        if (last is { } anchor) _anchorKey = anchor;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_session == null || e.ChangedButton != MouseButton.Middle) return;
        EnsureView();
        _panning = true;
        _panStart = e.GetPosition(this);
        _panStartView = _viewStartFrame;
        _panEndView = _viewEndFrame;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Right && _zoomRectActive)
        {
            _zoomRectActive = false;
            ReleaseMouseCapture();
            var rect = NormalizedRect(_zoomStart, _zoomEnd);
            if (rect.Width >= 4 && rect.Height >= 4) ApplyZoomRect(rect);
            else ShowCurveMenu(_zoomStart);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.Middle && _panning)
        {
            _panning = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_session == null) return;
        EnsureView();
        double last = LastFrame;
        double span = _viewEndFrame - _viewStartFrame;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            double shift = (e.Delta > 0 ? -1 : 1) * Math.Max(0.5, span * 0.12);
            _viewStartFrame += shift;
            _viewEndFrame += shift;
            ClampView();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        var p = e.GetPosition(this);
        double anchor = FrameAtXDouble(p.X);
        double factor = e.Delta > 0 ? 1.0 / 1.2 : 1.2;
        double maxSpan = Math.Max(Math.Min(2.0, last), last * ZoomOutFactor);
        double nextSpan = Math.Clamp(span * factor, Math.Min(2.0, last), maxSpan);
        double t = span > 1e-9 ? (anchor - _viewStartFrame) / span : 0.5;
        _viewStartFrame = anchor - t * nextSpan;
        _viewEndFrame = _viewStartFrame + nextSpan;
        _viewValid = true;
        ClampView();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F && _session != null)
        {
            // F fits the view to the selected keys of this row; without a selection it shows the whole clip.
            if (!FitToSelection()) ResetView();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (_session == null || _nodeIndex < 0) return;
        EnsureView();
        var p = e.GetPosition(this);
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return;
        AnimationKeyRef? clicked = null;
        double best = 9;
        foreach (var key in keys)
        {
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, _session.FrameOfTime(key.Time));
            var kp = KeyPoint(key);
            double d = Distance(kp.X, kp.Y, p.X, p.Y);
            if (d < best) { best = d; clicked = keyRef; }
        }
        if (clicked is { } keyHit && !_session.SelectedKeys.Contains(keyHit))
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            _session.SelectKey(keyHit, ctrl);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
        // Right-drag on empty plot space draws a zoom rectangle; a simple right click opens the menu.
        if (clicked == null && IsInsidePlot(p))
        {
            _zoomRectActive = true;
            _zoomStart = _zoomEnd = p;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        ShowCurveMenu(p);
        e.Handled = true;
    }

    private void ShowCurveMenu(Point p)
    {
        if (_session == null || _nodeIndex < 0) return;
        var menu = new ContextMenu();
        int menuFrame = IsInsidePlot(p) ? FrameFromX(p.X) : _session.CurrentFrame;
        if (IsInsidePlot(p))
        {
            int clickedFrame = FrameFromX(p.X);
            var add = new MenuItem { Header = Loc.T("yoink.editor.addKey") };
            add.Click += (_, _) =>
            {
                if (_session == null) return;
                if (_session.AddKey(_nodeIndex, _kind, clickedFrame))
                {
                    var added = new AnimationKeyRef(_nodeIndex, _kind, clickedFrame);
                    _session.SetSelection(new[] { added });
                    _anchorKey = added;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Changed?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                }
            };
            menu.Items.Add(add);
        }
        var copyCurve = new MenuItem { Header = Loc.T("yoink.editor.curve.copy") };
        var curveRowIndex = _nodeIndex;
        var curveKind = _kind;
        copyCurve.Click += (_, _) =>
        {
            if (_session == null) return;
            if (_session.CopyCurveChannel(curveRowIndex, curveKind) > 0) InvalidateVisual();
        };
        menu.Items.Add(copyCurve);
        var pasteCurve = new MenuItem { Header = Loc.T("yoink.editor.curve.paste"), IsEnabled = _session.HasClipboard };
        pasteCurve.Click += (_, _) =>
        {
            if (_session == null) return;
            if (_session.PasteCurveChannel(curveRowIndex, curveKind, menuFrame) > 0)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Changed?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        };
        menu.Items.Add(pasteCurve);
        var easing = new MenuItem { Header = Loc.T("yoink.editor.curve.easing"), IsEnabled = _session.SelectedKeys.Count > 0 };
        foreach (var (preset, key, tipKey) in new[]
        {
            (EasingPreset.Smooth, "yoink.editor.curve.easing.smooth", "yoink.editor.curve.easing.smooth.tip"),
            (EasingPreset.Bounce, "yoink.editor.curve.easing.bounce", "yoink.editor.curve.easing.bounce.tip"),
            (EasingPreset.Elastic, "yoink.editor.curve.easing.elastic", "yoink.editor.curve.easing.elastic.tip")
        })
        {
            var item = new MenuItem { Header = Loc.T(key), ToolTip = Loc.T(tipKey) };
            var chosen = preset;
            item.Click += (_, _) =>
            {
                if (_session == null) return;
                if (_session.ApplyEasingPreset(_session.SelectedKeys.ToList(), chosen) > 0)
                {
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Changed?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                }
            };
            easing.Items.Add(item);
        }
        menu.Items.Add(easing);
        var pasteRow = new MenuItem { Header = Loc.T("yoink.editor.pasteRow"), IsEnabled = _session.HasClipboard };
        pasteRow.Click += (_, _) =>
        {
            if (_session == null) return;
            if (_session.PasteKeysToRow(_nodeIndex, _kind, menuFrame) > 0)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Changed?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        };
        menu.Items.Add(pasteRow);
        var mirrorKeys = new MenuItem { Header = Loc.T("yoink.editor.mirrorKeys"), IsEnabled = _session.SelectedKeys.Count > 0 };
        mirrorKeys.Click += (_, _) =>
        {
            if (_session == null) return;
            if (_session.MirrorSelectedKeys() > 0)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Changed?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        };
        menu.Items.Add(mirrorKeys);
        AddModeItem(menu, "yoink.editor.tangent.auto", CurveTangentMode.Auto);
        AddModeItem(menu, "yoink.editor.tangent.free", CurveTangentMode.Free);
        AddModeItem(menu, "yoink.editor.tangent.linear", CurveTangentMode.Linear);
        AddModeItem(menu, "yoink.editor.tangent.step", CurveTangentMode.Step);
        AddModeItem(menu, "yoink.editor.tangent.weight", CurveTangentMode.Weight);
        var delete = new MenuItem { Header = Loc.T("yoink.editor.deleteKey") };
        delete.Click += (_, _) =>
        {
            if (_session == null) return;
            if (_session.DeleteSelectedKeys() > 0)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Changed?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        };
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        menu.IsOpen = true;
    }

    /// <summary>Click selection used in box mode: selects the key nearest to the click, if any.</summary>
    private bool TryClickKey(Point p, bool ctrl)
    {
        if (_session == null || _nodeIndex < 0) return false;
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return false;
        AnimationKeyRef? hit = null;
        double best = 9;
        foreach (var key in keys)
        {
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, _session.FrameOfTime(key.Time));
            var kp = KeyPoint(key);
            double d = Distance(kp.X, kp.Y, p.X, p.Y);
            if (d < best) { best = d; hit = keyRef; }
        }
        if (hit is not { } keyHit) return false;
        _session.SelectKey(keyHit, ctrl);
        _anchorKey = keyHit;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        return true;
    }

    private List<int> SnapTargetFrames()
    {
        var frames = new SortedSet<int>();
        if (_session == null) return frames.ToList();
        foreach (var row in _session.Rows())
            foreach (int frame in row.Frames) frames.Add(frame);
        double fps = Math.Max(1, _session.Fps);
        foreach (var marker in _session.Markers) frames.Add((int)Math.Round(marker.Time * fps));
        foreach (var ev in _session.Events) frames.Add((int)Math.Round(ev.Time * fps));
        foreach (int extra in _session.ExtraSnapFrames) frames.Add(extra);
        return frames.ToList();
    }

    /// <summary>Zooms the view to the frames and values covered by the selected keys of the active row.</summary>
    public bool FitToSelection()
    {
        if (_session == null || _nodeIndex < 0) return false;
        int min = int.MaxValue, max = int.MinValue;
        foreach (var keyRef in _session.SelectedKeys)
        {
            if (keyRef.NodeIndex != _nodeIndex || keyRef.Kind != _kind) continue;
            if (keyRef.Frame < min) min = keyRef.Frame;
            if (keyRef.Frame > max) max = keyRef.Frame;
        }
        if (min == int.MaxValue) return false;
        double last = LastFrame;
        double start = Math.Max(0, min - 2);
        double end = Math.Min(last, max + 2);
        double minSpan = Math.Min(2.0, last);
        if (end - start < minSpan)
        {
            double center = (start + end) * 0.5;
            start = Math.Clamp(center - minSpan * 0.5, 0, Math.Max(0, last - minSpan));
            end = start + minSpan;
        }
        _viewStartFrame = start;
        _viewEndFrame = end;
        _viewLastFrame = last;
        _viewValid = true;
        _dragRangeFrozen = false;
        ClampView();
        InvalidateVisual();
        return true;
    }

    private void ApplyZoomRect(Rect rect)
    {
        if (_session == null) return;
        double f0 = FrameAtXDouble(rect.Left);
        double f1 = FrameAtXDouble(rect.Right);
        if (f1 - f0 < 0.25) { f0 = FrameAtXDouble(rect.Left); f1 = Math.Min(LastFrame, f0 + Math.Min(2.0, LastFrame)); }
        _viewStartFrame = Math.Min(f0, f1);
        _viewEndFrame = Math.Max(f1, _viewStartFrame + 0.25);
        _viewLastFrame = LastFrame;
        _viewValid = true;
        float vTop = ValueFromY(rect.Top), vBottom = ValueFromY(rect.Bottom);
        float lo = MathF.Min(vTop, vBottom), hi = MathF.Max(vTop, vBottom);
        if (hi - lo > 1e-6f)
        {
            _dragRangeFrozen = true;
            _dragMinValue = lo;
            _dragMaxValue = hi;
        }
        ClampView();
        InvalidateVisual();
    }

    /// <summary>Test hook: selects keys touched by a rectangle in view coordinates.</summary>
    public int TestMarquee(Point from, Point to, bool add = false)
    {
        var rect = NormalizedRect(from, to);
        SelectKeysInRect(rect, add);
        return _session?.SelectedKeys.Count ?? 0;
    }

    /// <summary>Test hook: live rectangle preview with an explicit base selection snapshot.</summary>
    public int TestMarqueePreview(Point from, Point to, IReadOnlyList<AnimationKeyRef>? baseKeys)
    {
        ApplyCurveMarqueeRect(NormalizedRect(from, to), baseKeys);
        return _session?.SelectedKeys.Count ?? 0;
    }

    /// <summary>Test hook: click selection of the nearest key.</summary>
    public bool TestClickKey(Point p, bool ctrl = false) => TryClickKey(p, ctrl);

    /// <summary>Test hook: zooms to a rectangle like a right-drag.</summary>
    public void TestZoomRect(Rect rect) => ApplyZoomRect(rect);

    /// <summary>Test hook: sets the size and plot area like a render pass would, without drawing.</summary>
    public void TestLayout(double width, double height)
    {
        if (width < 20 || height < 20) return;
        Measure(new Size(width, height));
        Arrange(new Rect(0, 0, width, height));
        EnsureView();
        _plotLeft = PlotLeft;
        _plotTop = PlotTop;
        _plotRight = Math.Max(_plotLeft + 10, width - PlotRight);
        _plotBottom = Math.Max(_plotTop + 10, height - PlotBottom);
        if (_session == null) return;
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return;
        float minValue = float.MaxValue, maxValue = float.MinValue;
        for (int a = 0; a < 3; a++)
        {
            if (a != _axis && !_showAxis[a]) continue;
            foreach (var key in keys)
            {
                float v = AxisOf(key.Value, a);
                if (v < minValue) minValue = v;
                if (v > maxValue) maxValue = v;
            }
        }
        if (!float.IsFinite(minValue) || !float.IsFinite(maxValue)) { minValue = 0; maxValue = 1; }
        float range = maxValue - minValue;
        if (range < 1e-4f) { minValue -= 1f; maxValue += 1f; range = maxValue - minValue; }
        minValue -= range * 0.12f;
        maxValue += range * 0.12f;
        if (_dragRangeFrozen)
        {
            _minValue = _dragMinValue;
            _maxValue = _dragMaxValue;
        }
        else
        {
            _dragMinValue = minValue;
            _dragMaxValue = maxValue;
            _minValue = minValue;
            _maxValue = maxValue;
        }
    }

    /// <summary>Test hook: view point of the key at a frame (needs a previous render for the plot area).</summary>
    public Point TestKeyPoint(int frame)
    {
        if (_session == null) return default;
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null) return default;
        foreach (var key in keys)
            if (_session.FrameOfTime(key.Time) == frame) return KeyPoint(key);
        return default;
    }

    private void AddModeItem(ContextMenu menu, string locKey, CurveTangentMode mode)
    {
        var item = new MenuItem { Header = Loc.T(locKey) };
        item.Click += (_, _) =>
        {
            if (_session == null) return;
            var targets = _session.SelectedKeys.ToList();
            if (targets.Count == 0) return;
            if (_session.SetTangentMode(targets, mode) > 0)
            {
                InvalidateVisual();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        menu.Items.Add(item);
    }

    private double BaseHandleTicks(VectorKeyData[] keys, int index, bool outgoing)
    {
        if (_session == null) return 1;
        double ticksPerFrame = _session.TicksPerSecond / Math.Max(1e-9, _session.Fps);
        double fallback = Math.Max(ticksPerFrame, _session.LastFrame * ticksPerFrame / 6.0);
        if (outgoing)
        {
            if (index + 1 < keys.Length) return Math.Max(1e-6, (keys[index + 1].Time - keys[index].Time) / 3.0);
            if (index > 0) return Math.Max(1e-6, (keys[index].Time - keys[index - 1].Time) / 3.0);
        }
        else
        {
            if (index > 0) return Math.Max(1e-6, (keys[index].Time - keys[index - 1].Time) / 3.0);
            if (index + 1 < keys.Length) return Math.Max(1e-6, (keys[index + 1].Time - keys[index].Time) / 3.0);
        }
        return fallback;
    }

    private double FrameAtXDouble(double x)
    {
        if (_session == null) return 0;
        double viewSpan = Math.Max(1e-6, _viewEndFrame - _viewStartFrame);
        double frame = _viewStartFrame + (x - _plotLeft) / Math.Max(1e-6, _plotRight - _plotLeft) * viewSpan;
        return Math.Clamp(frame, 0, _session.LastFrame);
    }

    private int FrameFromX(double x) => (int)Math.Round(FrameAtXDouble(x));

    private bool IsInsidePlot(Point p) => p.X >= _plotLeft && p.X <= _plotRight && p.Y >= _plotTop && p.Y <= _plotBottom;

    private Rect NormalizedRect(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private Point KeyPoint(VectorKeyData key)
    {
        double lastFrame = LastFrame;
        _ = lastFrame;
        double frame = _session!.FrameOfTime(key.Time);
        double viewSpan = Math.Max(1e-6, _viewEndFrame - _viewStartFrame);
        double x = _plotLeft + (frame - _viewStartFrame) / viewSpan * (_plotRight - _plotLeft);
        double valueRange = Math.Max(1e-9, _maxValue - _minValue);
        double y = _plotBottom - (Axis(key.Value) - _minValue) / valueRange * (_plotBottom - _plotTop);
        return new Point(x, y);
    }

    private float ValueFromY(double y)
    {
        double t = (_plotBottom - y) / Math.Max(1e-6, _plotBottom - _plotTop);
        return _minValue + (float)(t * (_maxValue - _minValue));
    }

    private float Axis(Vector3 v) => _axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static double Distance(double x1, double y1, double x2, double y2)
    {
        double dx = x1 - x2, dy = y1 - y2;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(Frozen(color), thickness);
        pen.Freeze();
        return pen;
    }
}
