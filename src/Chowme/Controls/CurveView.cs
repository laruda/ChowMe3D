using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Core;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>Curve view of the Animation Editor: draws one property curve for one axis, its keys and its tangent handles.</summary>
public sealed class CurveView : FrameworkElement
{
    private const double PlotLeft = 46;
    private const double PlotRight = 12;
    private const double PlotTop = 10;
    private const double PlotBottom = 18;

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
    private static readonly Pen GridPen = FrozenPen(Color.FromArgb(32, 255, 255, 255), 1);
    private static readonly Pen ZeroPen = FrozenPen(Color.FromArgb(70, 255, 255, 255), 1);
    private static readonly Pen CurvePen = FrozenPen(Color.FromRgb(0x8E, 0xC5, 0xFF), 1.6);
    private static readonly Pen CursorPen = FrozenPen(Color.FromRgb(0x4A, 0xDE, 0x80), 1.2);
    private static readonly Pen KeyStrokePen = new(KeyStroke, 1);
    private static readonly Pen OutHandlePen = new(OutHandleBrush, 1.2);
    private static readonly Pen InHandlePen = new(InHandleBrush, 1.2);

    private readonly List<(AnimationKeyRef Key, bool Outgoing, double X, double Y)> _handles = new();
    private AnimationEditSession? _session;
    private int _nodeIndex = -1;
    private AnimationPropertyKind _kind;
    private int _axis;
    private bool _draggingKey;
    private bool _draggingHandle;
    private bool _dragOutgoing;
    private AnimationKeyRef _dragKey;

    private double _plotLeft, _plotTop, _plotRight, _plotBottom;
    private float _minValue, _maxValue;

    public event EventHandler? Changed;
    public event EventHandler? SelectionChanged;

    public CurveView()
    {
        Focusable = true;
        ClipToBounds = true;
        KeyStrokePen.Freeze();
        OutHandlePen.Freeze();
        InHandlePen.Freeze();
    }

    public void SetSession(AnimationEditSession session)
    {
        _session = session;
        InvalidateVisual();
    }

    public void SetRow(int nodeIndex, AnimationPropertyKind kind, int axis)
    {
        _dragKey = default;
        _draggingKey = false;
        _draggingHandle = false;
        _handles.Clear();
        _nodeIndex = nodeIndex;
        _kind = kind;
        _axis = Math.Clamp(axis, 0, 2);
        InvalidateVisual();
    }

    public void ClearRow()
    {
        _nodeIndex = -1;
        _handles.Clear();
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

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
        if (_session == null || keys == null || keys.Length == 0)
        {
            var message = new FormattedText(Loc.T("yoink.editor.curve.none"), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, 11, TextFaint, dpi);
            dc.DrawText(message, new Point(Math.Max(8, (width - message.Width) / 2), (height - message.Height) / 2));
            return;
        }

        double lastFrame = Math.Max(1, _session.LastFrame);
        double ticksPerFrame = _session.TicksPerSecond / _session.Fps;

        float minValue = float.MaxValue, maxValue = float.MinValue;
        foreach (var key in keys)
        {
            float v = Axis(key.Value);
            if (v < minValue) minValue = v;
            if (v > maxValue) maxValue = v;
        }
        double sampleStep = Math.Max(0.25, lastFrame / 240.0);
        var samples = new List<(double Frame, float Value)>();
        for (double frame = 0; frame <= lastFrame + 1e-6; frame += sampleStep)
        {
            float v = Axis(AnimationSampler.SampleVector(keys, frame * ticksPerFrame));
            samples.Add((frame, v));
            if (v < minValue) minValue = v;
            if (v > maxValue) maxValue = v;
        }
        if (samples.Count == 0 || samples[^1].Frame < lastFrame - 1e-6)
        {
            float v = Axis(AnimationSampler.SampleVector(keys, lastFrame * ticksPerFrame));
            samples.Add((lastFrame, v));
        }
        if (!float.IsFinite(minValue) || !float.IsFinite(maxValue)) { minValue = 0; maxValue = 1; }
        float range = maxValue - minValue;
        if (range < 1e-4f) { minValue -= 1f; maxValue += 1f; range = maxValue - minValue; }
        minValue -= range * 0.12f;
        maxValue += range * 0.12f;

        _plotLeft = PlotLeft;
        _plotTop = PlotTop;
        _plotRight = Math.Max(_plotLeft + 10, width - PlotRight);
        _plotBottom = Math.Max(_plotTop + 10, height - PlotBottom);
        _minValue = minValue;
        _maxValue = maxValue;

        double X(double frame) => _plotLeft + frame / lastFrame * (_plotRight - _plotLeft);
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

        // Second lines.
        int fps = Math.Max(1, (int)Math.Round(_session.Fps));
        for (int f = 0; f <= (int)Math.Round(lastFrame); f++)
        {
            if (f % fps != 0) continue;
            double x = X(f);
            dc.DrawLine(GridPen, new Point(x, _plotTop), new Point(x, _plotBottom));
            var label = new FormattedText($"{f / fps}:00", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 9, TextFaint, dpi);
            dc.DrawText(label, new Point(x + 2, _plotBottom + 2));
        }

        // Curve.
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            bool first = true;
            foreach (var (frame, value) in samples)
            {
                var p = new Point(X(frame), Y(value));
                if (first) { g.BeginFigure(p, false, false); first = false; }
                else g.LineTo(p, true, true);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, CurvePen, geometry);

        // Cursor.
        double cursorX = X(Math.Clamp(_session.CurrentFrame, 0, _session.LastFrame));
        dc.DrawLine(CursorPen, new Point(cursorX, _plotTop), new Point(cursorX, _plotBottom));

        // Tangent handles of the selected keys in manual cubic modes.
        _handles.Clear();
        foreach (var key in keys)
        {
            int frame = _session.FrameOfTime(key.Time);
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, frame);
            if (!_session.SelectedKeys.Contains(keyRef)) continue;
            if (key.Interpolation != KeyInterpolation.Cubic || key.AutoTangent) continue;
            int index = Array.IndexOf(keys, key);
            double outDt = 0, inDt = 0;
            if (index + 1 < keys.Length) outDt = Math.Max(1e-6, (keys[index + 1].Time - key.Time) / 3.0);
            else if (index > 0) outDt = Math.Max(1e-6, (key.Time - keys[index - 1].Time) / 3.0);
            if (index > 0) inDt = Math.Max(1e-6, (key.Time - keys[index - 1].Time) / 3.0);
            else if (index + 1 < keys.Length) inDt = Math.Max(1e-6, (keys[index + 1].Time - key.Time) / 3.0);
            double keyValue = Axis(key.Value);
            var keyPoint = new Point(X(frame), Y(keyValue));
            if (outDt > 0)
            {
                double hx = _plotLeft + (key.Time + outDt) / ticksPerFrame / lastFrame * (_plotRight - _plotLeft);
                double hy = Y(keyValue + Axis(key.OutTangent) * outDt);
                dc.DrawLine(OutHandlePen, keyPoint, new Point(hx, hy));
                dc.DrawEllipse(OutHandleBrush, null, new Point(hx, hy), 3.2, 3.2);
                _handles.Add((keyRef, true, hx, hy));
            }
            if (inDt > 0)
            {
                double hx = _plotLeft + (key.Time - inDt) / ticksPerFrame / lastFrame * (_plotRight - _plotLeft);
                double hy = Y(keyValue - Axis(key.InTangent) * inDt);
                dc.DrawLine(InHandlePen, keyPoint, new Point(hx, hy));
                dc.DrawEllipse(InHandleBrush, null, new Point(hx, hy), 3.2, 3.2);
                _handles.Add((keyRef, false, hx, hy));
            }
        }

        // Keys.
        foreach (var key in keys)
        {
            int frame = _session.FrameOfTime(key.Time);
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, frame);
            bool selected = _session.SelectedKeys.Contains(keyRef);
            var p = new Point(X(frame), Y(Axis(key.Value)));
            dc.DrawEllipse(selected ? KeySelectedBrush : KeyBrush, KeyStrokePen, p, selected ? 5 : 4, selected ? 5 : 4);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_session == null || _nodeIndex < 0) return;
        Focus();
        var p = e.GetPosition(this);
        foreach (var handle in _handles)
        {
            if (Distance(handle.X, handle.Y, p.X, p.Y) > 8) continue;
            _draggingHandle = true;
            _dragKey = handle.Key;
            _dragOutgoing = handle.Outgoing;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        var keys = _session.GetCurveKeys(_nodeIndex, _kind);
        if (keys == null || keys.Length == 0) return;
        AnimationKeyRef? hit = null;
        double best = 9;
        foreach (var key in keys)
        {
            var keyRef = new AnimationKeyRef(_nodeIndex, _kind, _session.FrameOfTime(key.Time));
            var kp = KeyPoint(key);
            double d = Distance(kp.X, kp.Y, p.X, p.Y);
            if (d < best) { best = d; hit = keyRef; }
        }
        if (hit is { } keyHit)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            _session.SelectKey(keyHit, ctrl);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
            if (_session.SelectedKeys.Contains(keyHit))
            {
                _draggingKey = true;
                _dragKey = keyHit;
                CaptureMouse();
            }
            e.Handled = true;
        }
        else
        {
            _session.ClearSelection();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_session == null || (!_draggingKey && !_draggingHandle)) return;
        var p = e.GetPosition(this);
        if (p.Y < _plotTop - 20 || p.Y > _plotBottom + 20) return;
        float value = ValueFromY(p.Y);
        if (_draggingHandle)
        {
            var keys = _session.GetCurveKeys(_dragKey.NodeIndex, _dragKey.Kind);
            if (keys == null) return;
            int index = Array.FindIndex(keys, k => _session.FrameOfTime(k.Time) == _dragKey.Frame);
            if (index < 0) return;
            var key = keys[index];
            double ticksPerFrame = _session.TicksPerSecond / _session.Fps;
            double dt = _dragOutgoing
                ? (index + 1 < keys.Length ? (keys[index + 1].Time - key.Time) / 3.0
                    : index > 0 ? (key.Time - keys[index - 1].Time) / 3.0 : ticksPerFrame)
                : (index > 0 ? (key.Time - keys[index - 1].Time) / 3.0
                    : index + 1 < keys.Length ? (keys[index + 1].Time - key.Time) / 3.0 : ticksPerFrame);
            if (dt < 1e-6) dt = ticksPerFrame;
            float keyValue = Axis(key.Value);
            float tangent = _dragOutgoing ? (value - keyValue) / (float)dt : (keyValue - value) / (float)dt;
            if (_session.SetKeyTangent(_dragKey, _axis, _dragOutgoing, tangent))
            {
                InvalidateVisual();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (_draggingKey)
        {
            if (_session.SetKeyValue(_dragKey, _axis, value))
            {
                InvalidateVisual();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_draggingKey && !_draggingHandle) return;
        _draggingKey = false;
        _draggingHandle = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (_session == null || _nodeIndex < 0) return;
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
        var menu = new ContextMenu();
        AddModeItem(menu, "yoink.editor.tangent.auto", CurveTangentMode.Auto);
        AddModeItem(menu, "yoink.editor.tangent.free", CurveTangentMode.Free);
        AddModeItem(menu, "yoink.editor.tangent.linear", CurveTangentMode.Linear);
        AddModeItem(menu, "yoink.editor.tangent.step", CurveTangentMode.Step);
        AddModeItem(menu, "yoink.editor.tangent.weight", CurveTangentMode.Weight);
        menu.IsOpen = true;
        e.Handled = true;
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

    private Point KeyPoint(VectorKeyData key)
    {
        double lastFrame = Math.Max(1, _session!.LastFrame);
        double frame = _session.FrameOfTime(key.Time);
        double x = _plotLeft + frame / lastFrame * (_plotRight - _plotLeft);
        double y = _plotBottom - (Axis(key.Value) - _minValue) / (_maxValue - _minValue) * (_plotBottom - _plotTop);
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
