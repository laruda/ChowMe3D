using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chowme.Core;
using Chowme.Rendering;

namespace Chowme.Controls;

/// <summary>
/// Win32 host window (HwndHost) that owns the renderer (Direct3D 11 or Vulkan) and forwards native
/// mouse, wheel, keyboard and file-drop messages to it.
/// </summary>
public sealed class ViewportHost : HwndHost
{
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CLIPCHILDREN = 0x02000000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const uint WS_TABSTOP = 0x00010000;

    private const int WM_PAINT = 0x000F;
    private const int WM_ERASEBKGND = 0x0014;
    private const int WM_SETCURSOR = 0x0020;
    private const int WM_SETFOCUS = 0x0007;
    private const int WM_KILLFOCUS = 0x0008;
    private const int WM_CANCELMODE = 0x001F;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_CAPTURECHANGED = 0x0215;
    private const int WM_DROPFILES = 0x0233;
    private const int WM_MOUSELEAVE = 0x02A3;
    private const uint TME_LEAVE = 0x00000002;

    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int VK_MBUTTON = 0x04;
    private const int VK_MENU = 0x12;
    private const int VK_CONTROL = 0x11;
    private const int VK_SHIFT = 0x10;

    private const int IDC_ARROW = 32512;
    private const int IDC_CROSS = 32515;
    private const int IDC_SIZEALL = 32646;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public uint cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT track);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    // Optional diagnostic log (set CHOWME_INPUT_LOG=1) written to %TEMP%\chowme-input.log.
    private static readonly bool InputLogEnabled = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHOWME_INPUT_LOG"));
    private static readonly string InputLogPath = Path.Combine(Path.GetTempPath(), "chowme-input.log");

    private static void LogInput(string message)
    {
        if (!InputLogEnabled) return;
        try { File.AppendAllText(InputLogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}"); } catch { /* diagnostics are best effort */ }
    }

    /// <summary>Writes one diagnostic line when CHOWME_INPUT_LOG is set (used by tests and troubleshooting).</summary>
    public static void LogDiag(string message) => LogInput(message);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr cursor);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hwnd, ref POINT point);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint fileIndex, StringBuilder? fileName, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    private readonly SceneSettings _settings;
    private readonly RenderBackend _backend;
    private IntPtr _hwnd;
    private Renderer? _renderer;
    private ModelScene? _pendingScene;
    private int _pendingAnimation = -1;
    private bool _hasPendingAnimation;
    private DispatcherTimer? _renderTimer;
    private bool _failed;
    private bool _suspended;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastTickTicks;
    private long _fpsStartTicks;
    private int _fpsTicks;
    public double Fps { get; private set; }

    private int _mouseX, _mouseY;
    private int _downX, _downY;
    private bool _hasMouse;
    private bool _trackingMouseLeave;
    private bool _leftDown, _leftMoved, _orbiting, _panning, _lightDrag;
    private bool _staleClickCandidate;
    private bool _poseDragging;
    private long _lastClickTicks;
    private int _lastClickX, _lastClickY;
    private bool _cursorSet;
    private bool _hasFocus;
    private ViewportHost? _timeMaster;
    private int _highlightNode = -1;
    private float _pendingLookX, _pendingLookY;
    private float _flySmoothF, _flySmoothR, _flySmoothU;
    private IntPtr _cursorArrow, _cursorCross, _cursorSizeAll;

    public bool MeasureMode { get; set; }
    /// <summary>Transform mode: a left drag on a bone handle is sent to the pose edit callbacks instead of orbiting the camera.</summary>
    public bool PoseEditMode { get; set; }
    public Func<float, float, bool>? PoseEditStart { get; set; }
    /// <summary>Called while a handle is dragged: pixel X, pixel Y and the total drag in pixels from the press point.</summary>
    public Action<float, float, float, float>? PoseEditDrag { get; set; }
    public Action? PoseEditEnd { get; set; }
    /// <summary>Called while the mouse moves over the viewport in Transform mode.</summary>
    public Action<float, float>? PoseHover { get; set; }
    /// <summary>Raised on a left click without drag in pose edit mode (clicked empty space or mesh, not a handle).</summary>
    public Action? PoseEditClick { get; set; }
    public bool IsRendererReady => _renderer != null;
    public string? InitializationError { get; private set; }
    public Renderer? Renderer => _renderer;
    public ModelScene? Scene => _renderer?.Scene;
    public bool HasScene => Scene != null;
    public bool IsAnimationPlaying => _renderer?.IsAnimationPlaying ?? false;
    public int AnimationIndex => _renderer?.AnimationIndex ?? -1;
    public double AnimationTime => _renderer?.AnimationTime ?? 0;
    public int AnimationDurationMs => _renderer?.SelectedAnimationDurationMs ?? 0;
    public double PlaybackSpeed
    {
        get => _renderer?.PlaybackSpeed ?? 1;
        set { if (_renderer != null) _renderer.PlaybackSpeed = value; }
    }
    public bool Loop
    {
        get => _renderer?.Loop ?? true;
        set { if (_renderer != null) _renderer.Loop = value; }
    }
    public float? MeasurementDistance => _renderer?.MeasurementDistance;
    public SceneSettings Settings => _settings;
    public float FieldOfViewDeg
    {
        get => _renderer?.Camera.FieldOfViewDeg ?? 36f;
        set { if (_renderer != null) { _renderer.Camera.FieldOfViewDeg = Math.Clamp(value, 14f, 80f); _renderer.MarkDirty(); } }
    }

    /// <summary>Makes this viewport follow another viewport's animation time (synchronized playback). Pass null to play independently.</summary>
    public void SetTimeMaster(ViewportHost? master)
    {
        _timeMaster = ReferenceEquals(master, this) ? null : master;
        if (_renderer != null) _renderer.TimeMaster = _timeMaster?._renderer;
    }

    /// <summary>Copies only the camera orientation (yaw, pitch, projection) so two models of different size stay framed separately.</summary>
    public void SyncCameraOrientationFrom(ViewportHost source)
    {
        if (source._renderer == null || _renderer == null) return;
        var s = source._renderer.Camera;
        var d = _renderer.Camera;
        d.Yaw = s.Yaw;
        d.Pitch = s.Pitch;
        d.FieldOfViewDeg = s.FieldOfViewDeg;
        d.Orthographic = s.Orthographic;
        _renderer.MarkDirty();
    }

    /// <summary>Copies the full camera state (angles, target, distance, zoom, projection) from another viewport.</summary>
    public void SyncCameraFrom(ViewportHost source)
    {
        if (source._renderer == null || _renderer == null) return;
        var s = source._renderer.Camera;
        var d = _renderer.Camera;
        d.Target = s.Target;
        d.Distance = s.Distance;
        d.Yaw = s.Yaw;
        d.Pitch = s.Pitch;
        d.FieldOfViewDeg = s.FieldOfViewDeg;
        d.Orthographic = s.Orthographic;
        d.SetFlyMode(s.FlyMode);
        if (s.FlyMode) d.CopyFlyState(s.FlyPosition, s.Target);
        _renderer.MarkDirty();
    }

    public bool IsFlyMode => _renderer?.Camera.FlyMode ?? false;

    public void SetFlyMode(bool enabled)
    {
        if (_renderer == null) return;
        _renderer.Camera.SetFlyMode(enabled);
        if (!enabled) { _pendingLookX = _pendingLookY = 0f; _flySmoothF = _flySmoothR = _flySmoothU = 0f; }
        _renderer.MarkDirty();
        if (enabled && _hwnd != IntPtr.Zero) SetFocus(_hwnd);
        RaiseCameraMoved();
    }

    private void RaiseCameraMoved() => CameraMoved?.Invoke(this);
    public float CameraYawDeg => _renderer != null ? _renderer.Camera.Yaw * 180f / MathF.PI : 0f;
    public float CameraPitchDeg => _renderer != null ? _renderer.Camera.Pitch * 180f / MathF.PI : 0f;
    public float CameraDistance => _renderer?.Camera.Distance ?? 0f;

    public event Action<ViewportHost, string>? InitializationFailed;
    public event Action<ViewportHost, string[], bool>? FilesDropped;
    public event Action<ViewportHost>? PlaybackStopped;
    public event Action<ViewportHost>? MeasurementChanged;
    public event Action<ViewportHost>? LightSettingsDragged;
    public event Action<ViewportHost>? Activated;
    public event Action<ViewportHost>? CameraMoved;
    public event Action<ViewportHost>? FrameRendered;
    public event Action<ViewportHost, Key, ModifierKeys>? ShortcutPressed;

    static ViewportHost()
    {
        Renderer.DiagLog = LogDiag;
    }

    public ViewportHost(SceneSettings settings, RenderBackend backend = RenderBackend.D3D11)
    {
        _settings = settings;
        _backend = backend;
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        _cursorArrow = LoadCursor(IntPtr.Zero, (IntPtr)IDC_ARROW);
        _cursorCross = LoadCursor(IntPtr.Zero, (IntPtr)IDC_CROSS);
        _cursorSizeAll = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZEALL);

        Loaded += (_, _) =>
        {
            _cursorSet = false;
        };
    }

    // ------------------------------------------------------------------ HwndHost

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = CreateWindowExW(0, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_TABSTOP,
            0, 0, 16, 16, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            _failed = true;
            InitializationError = "Could not create the viewport window (Win32 error " + Marshal.GetLastWin32Error() + ").";
            InitializationFailed?.Invoke(this, InitializationError);
            return new HandleRef(this, IntPtr.Zero);
        }

        try { DragAcceptFiles(_hwnd, true); } catch { /* drag & drop is optional */ }

        try
        {
            _renderer = new Renderer(_hwnd, 16, 16, _settings, _backend);
            _renderer.TimeMaster = _timeMaster?._renderer;
            _renderer.SetHighlightNode(_highlightNode);
            _renderer.PlaybackStopped += () => PlaybackStopped?.Invoke(this);
            _renderer.MeasurementChanged += () => MeasurementChanged?.Invoke(this);
            _renderer.SettingsChangedFromRenderer += () => LightSettingsDragged?.Invoke(this);
            if (_pendingScene != null)
            {
                _renderer.SetScene(_pendingScene);
                _pendingScene = null;
            }
            if (_hasPendingAnimation)
            {
                _renderer.SelectAnimation(_pendingAnimation);
                _hasPendingAnimation = false;
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            _renderer = null;
            InitializationError = ex.Message;
            InitializationFailed?.Invoke(this, ex.Message);
        }

        if (_renderTimer == null)
        {
            // A dedicated render timer keeps the Direct3D viewport alive even when WPF goes idle
            // (CompositionTarget.Rendering stops firing once the UI has nothing left to redraw).
            _renderTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _renderTimer.Tick += OnCompositionRendering;
            if (!_suspended) _renderTimer.Start();
            _lastTickTicks = _clock.ElapsedTicks;
        }
        ResizeFromClientRect();
        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if (_renderTimer != null)
        {
            _renderTimer.Stop();
            _renderTimer.Tick -= OnCompositionRendering;
            _renderTimer = null;
        }
        try { _renderer?.Dispose(); } catch { /* shutdown best effort */ }
        _renderer = null;
        if (hwnd.Handle != IntPtr.Zero)
        {
            try { DragAcceptFiles(hwnd.Handle, false); } catch { /* ignore */ }
            try { DestroyWindow(hwnd.Handle); } catch { /* ignore */ }
        }
        _hwnd = IntPtr.Zero;
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        ResizeFromClientRect();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ResizeFromClientRect();
    }

    /// <summary>Clips the native viewport window to its left strip (compare curtain). HwndHost ignores WPF Clip.</summary>
    public void SetLeftClipDip(double dipWidth)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!GetClientRect(_hwnd, out var rc)) return;
        int w = Math.Max(1, rc.Right - rc.Left);
        int h = Math.Max(1, rc.Bottom - rc.Top);
        double scale = 1.0;
        try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { /* fall back to 96 DPI */ }
        if (double.IsNaN(dipWidth) || dipWidth < 0) dipWidth = 0;
        int cut = Math.Clamp((int)Math.Round(dipWidth * scale), 0, w);
        IntPtr rgn = CreateRectRgn(0, 0, cut, h);
        if (rgn == IntPtr.Zero) return;
        if (SetWindowRgn(_hwnd, rgn, true) == 0) DeleteObject(rgn);
    }

    /// <summary>Removes any native window region from the viewport.</summary>
    public void ClearClip()
    {
        if (_hwnd != IntPtr.Zero) SetWindowRgn(_hwnd, IntPtr.Zero, true);
    }

    /// <summary>Raises this viewport above other sibling viewport windows of the same window.</summary>
    public void PlaceOnTopOfSiblings()
    {
        if (_hwnd != IntPtr.Zero) SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void ResizeFromClientRect()
    {
        if (_hwnd == IntPtr.Zero || _renderer == null) return;
        if (!GetClientRect(_hwnd, out var rc)) return;
        int w = Math.Max(1, rc.Right - rc.Left);
        int h = Math.Max(1, rc.Bottom - rc.Top);
        try
        {
            _renderer.Resize((uint)w, (uint)h);
            _renderer.MarkDirty();
        }
        catch { /* resize can fail transiently while minimizing */ }
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (InputLogEnabled && msg is WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP or WM_MOUSEACTIVATE or WM_KILLFOCUS or WM_CANCELMODE)
            LogInput($"msg 0x{msg:X4} w=0x{(long)wParam:X} l=0x{(long)lParam:X}");
        switch (msg)
        {
            case WM_ERASEBKGND:
                handled = true;
                return new IntPtr(1);
            case 0x0084: // WM_NCHITTEST
                // HwndHost's default WndProc does not answer HTCLIENT, so Windows treated the native
                // viewport as transparent to the mouse and never delivered clicks or drags to it.
                handled = true;
                return new IntPtr(1); // HTCLIENT
            case WM_PAINT:
                // Never let the Win32 "static" window paint its system background over the Direct3D swapchain.
                // Validate the update region, otherwise Windows keeps posting WM_PAINT in a tight loop.
                ValidateRect(hwnd, IntPtr.Zero);
                _renderer?.MarkDirty();
                handled = true;
                return IntPtr.Zero;
            case WM_SETCURSOR:
                // Only act when the cursor is over the client area; otherwise let WPF pick the resize cursor.
                if (((long)lParam & 0xFFFF) == 1)
                {
                    ApplyCursor(force: true);
                    handled = true;
                    return new IntPtr(1);
                }
                break;
            case WM_MOUSEMOVE:
                if (!_trackingMouseLeave)
                {
                    var track = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = hwnd };
                    _trackingMouseLeave = TrackMouseEvent(ref track);
                }
                OnNativeMouseMove(GetX(lParam), GetY(lParam));
                handled = true;
                return IntPtr.Zero;
            case WM_MOUSELEAVE:
                _trackingMouseLeave = false;
                _hasMouse = false;
                _renderer?.ClearGizmoHover();
                handled = true;
                return IntPtr.Zero;
            case WM_LBUTTONDOWN:
                OnNativeLeftDown(GetX(lParam), GetY(lParam), wParam);
                handled = true;
                return IntPtr.Zero;
            case WM_LBUTTONDBLCLK:
                OnNativeLeftDown(GetX(lParam), GetY(lParam), wParam);
                handled = true;
                return IntPtr.Zero;
            case WM_LBUTTONUP:
                OnNativeLeftUp(GetX(lParam), GetY(lParam));
                handled = true;
                return IntPtr.Zero;
            case WM_RBUTTONDOWN:
            case WM_MBUTTONDOWN:
                OnNativePanStart(GetX(lParam), GetY(lParam));
                handled = true;
                return IntPtr.Zero;
            case WM_RBUTTONUP:
            case WM_MBUTTONUP:
                OnNativePanEnd();
                handled = true;
                return IntPtr.Zero;
            case WM_MOUSEWHEEL:
                if (_renderer != null)
                {
                    int delta = (short)((long)wParam >> 16);
                    ZoomByWheel(delta, "native");
                }
                handled = true;
                return IntPtr.Zero;
            case WM_MOUSEACTIVATE:
                // Take keyboard focus as soon as the viewport is clicked so the wheel keeps working after activation.
                SetFocus(hwnd);
                handled = true;
                return new IntPtr(1);
            case WM_SETFOCUS:
                _hasFocus = true;
                break;
            case WM_KILLFOCUS:
                _hasFocus = false;
                ResetInputState();
                break;
            case WM_CANCELMODE:
                ResetInputState();
                break;
            case WM_CAPTURECHANGED:
                CancelDrag();
                handled = true;
                return IntPtr.Zero;
            case WM_KEYDOWN:
                OnNativeKeyDown((int)(long)wParam);
                handled = true;
                return IntPtr.Zero;
            case WM_DROPFILES:
                HandleDropFiles(wParam);
                handled = true;
                return IntPtr.Zero;
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    private static int GetX(IntPtr lParam) => (short)((long)lParam & 0xFFFF);
    private static int GetY(IntPtr lParam) => (short)(((long)lParam >> 16) & 0xFFFF);

    // Physical key state. GetAsyncKeyState is used instead of GetKeyState because GetKeyState can report a
    // stale Alt state after Alt+Tab, which turned a normal orbit drag into a light drag.
    private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private void ApplyCursor(bool force = false)
    {
        if (!force && _cursorSet) return;
        _cursorSet = true;
        IntPtr cursor = MeasureMode ? _cursorCross : (_lightDrag || _poseDragging) ? _cursorSizeAll : _cursorArrow;
        SetCursor(cursor);
    }

    private void OnNativeLeftDown(int x, int y, IntPtr wParam)
    {
        Activated?.Invoke(this);
        SetFocus(_hwnd);
        if (_renderer == null) return;

        long now = Environment.TickCount64;
        bool isDouble = now - _lastClickTicks <= 360 && Math.Abs(x - _lastClickX) <= 5 && Math.Abs(y - _lastClickY) <= 5;
        _lastClickTicks = now;
        _lastClickX = x;
        _lastClickY = y;

        _mouseX = x;
        _mouseY = y;
        _hasMouse = true;
        _renderer.UpdateGizmoHover(x, y);
        if (_renderer.Camera.FlyMode) _pendingLookX = _pendingLookY = 0f;

        // Clicking an axis ball on the corner gizmo snaps the view to that axis (Blender style).
        if (!PoseEditMode && !MeasureMode && !isDouble && !IsKeyDown(VK_MENU) && _renderer.TryPickGizmoAxis(x, y, out int gizmoAxis, out int gizmoSign))
        {
            Activated?.Invoke(this);
            SetFocus(_hwnd);
            ApplyGizmoAxisView(gizmoAxis, gizmoSign);
            _renderer.UpdateGizmoHover(x, y);
            return;
        }

        // Transform mode: a press on a bone handle starts a pose drag instead of orbiting.
        if (PoseEditMode && !MeasureMode && PoseEditStart != null && PoseEditStart(x, y))
        {
            _downX = x;
            _downY = y;
            _leftDown = true;
            _leftMoved = false;
            _staleClickCandidate = false;
            _orbiting = false;
            _lightDrag = false;
            _poseDragging = true;
            SetCapture(_hwnd);
            ApplyCursor(force: true);
            LogInput($"pose-down x={x} y={y}");
            return;
        }

        if (isDouble && !MeasureMode && !IsKeyDown(VK_MENU))
        {
            _orbiting = false;
            _leftDown = false;
            ReleaseCapture();
            _lastClickTicks = 0;
            FitView();
            return;
        }

        _downX = x;
        _downY = y;
        _leftMoved = false;
        _leftDown = true;
        _staleClickCandidate = false;

        if (IsKeyDown(VK_MENU))
        {
            _lightDrag = true;
            _orbiting = false;
            ApplyCursor(force: true);
            LogInput($"left-down LIGHT x={x} y={y}");
        }
        else
        {
            _orbiting = true;
            _lightDrag = false;
            LogInput($"left-down ORBIT x={x} y={y}");
        }
        SetCapture(_hwnd);
    }

    private void OnNativeMouseMove(int x, int y)
    {
        if (_renderer == null) return;
        if (!_hasMouse)
        {
            _hasMouse = true;
            _mouseX = x;
            _mouseY = y;
            _renderer.UpdateGizmoHover(x, y);
            if (PoseEditMode) PoseHover?.Invoke(x, y);
            ApplyCursor();
            return;
        }
        float dx = x - _mouseX;
        float dy = y - _mouseY;
        _mouseX = x;
        _mouseY = y;
        if (_poseDragging)
        {
            if (!IsKeyDown(VK_LBUTTON)) { CancelStalePoseDrag(); return; }
            if (Math.Abs(x - _downX) + Math.Abs(y - _downY) > 1) _leftMoved = true;
            PoseEditDrag?.Invoke(x, y, x - _downX, y - _downY);
            return;
        }
        if (!_orbiting && !_panning && !_lightDrag)
        {
            _renderer.UpdateGizmoHover(x, y);
            if (PoseEditMode) PoseHover?.Invoke(x, y);
            ApplyCursor();
            return;
        }
        if (_leftDown && Math.Abs(x - _downX) + Math.Abs(y - _downY) > 4)
            _leftMoved = true;

        if (_orbiting && !_leftMoved)
        {
            // Wait for a small drag threshold: a click with mouse jitter must not orbit or deselect.
            if (!IsKeyDown(VK_LBUTTON)) { CancelStaleLeftDrag(); return; }
            return;
        }

        if (_lightDrag)
        {
            if (!IsKeyDown(VK_LBUTTON)) { CancelStaleLeftDrag(); return; }
            _settings.KeyAzimuthDeg = WrapDegrees(_settings.KeyAzimuthDeg - dx * 0.42f);
            _settings.KeyElevationDeg = Math.Clamp(_settings.KeyElevationDeg - dy * 0.42f, 2f, 88f);
            _renderer.MarkDirty();
            _renderer.NotifySettingsChangedFromRenderer();
            LogInput($"light az={_settings.KeyAzimuthDeg:0.000} el={_settings.KeyElevationDeg:0.000}");
        }
        else if (_orbiting)
        {
            if (!IsKeyDown(VK_LBUTTON)) { CancelStaleLeftDrag(); return; }
            // Normal orbit: the model follows the drag. Invert camera flips both axes.
            bool fly = _renderer.Camera.FlyMode;
            float sign = _settings.InvertCamera ? -1f : 1f;
            float ddx = dx * sign;
            float ddy = dy * sign * (fly && _settings.FlyInvertY ? -1f : 1f);
            if (fly && _settings.FlySmoothing)
            {
                _pendingLookX += ddx;
                _pendingLookY += ddy;
            }
            else
            {
                _renderer.Camera.Orbit(ddx, ddy, fly ? Math.Clamp(_settings.FlyLookSensitivity, 0.1f, 2.0f) : 1f);
                _renderer.MarkDirty();
                RaiseCameraMoved();
                LogInput($"orbit yaw={_renderer.Camera.Yaw:0.0000} pitch={_renderer.Camera.Pitch:0.0000}");
            }
        }
        else if (_panning)
        {
            if (!IsKeyDown(VK_RBUTTON) && !IsKeyDown(VK_MBUTTON)) { CancelStalePan(); return; }
            _renderer.Camera.Pan(dx, dy, Math.Max(1, (float)ActualHeight));
            _renderer.MarkDirty();
            RaiseCameraMoved();
            LogInput($"pan tx={_renderer.Camera.Target.X:0.0000} ty={_renderer.Camera.Target.Y:0.0000} tz={_renderer.Camera.Target.Z:0.0000}");
        }
    }

    private void CancelStalePoseDrag()
    {
        LogInput("stale-pose-drag cancelled");
        _poseDragging = false;
        _leftDown = false;
        try { ReleaseCapture(); } catch { /* ignore */ }
        PoseEditEnd?.Invoke();
        ApplyCursor(force: true);
    }

    private void CancelStaleLeftDrag()
    {
        LogInput("stale-left-drag cancelled");
        // A very fast click can release the mouse between two render ticks. Remember that it was a
        // stationary press so the following WM_LBUTTONUP still counts as a click (measure picking).
        _staleClickCandidate = _leftDown && !_leftMoved;
        _leftDown = false;
        _orbiting = false;
        _lightDrag = false;
        try { ReleaseCapture(); } catch { /* ignore */ }
        ApplyCursor(force: true);
    }

    private void CancelStalePan()
    {
        LogInput("stale-pan cancelled");
        _panning = false;
        if (!_leftDown) { try { ReleaseCapture(); } catch { /* ignore */ } }
    }

    /// <summary>Recovers when the mouse button release was lost (for example after a window switch).</summary>
    private void GuardStaleButtons()
    {
        if (_poseDragging)
        {
            if (!IsKeyDown(VK_LBUTTON)) CancelStalePoseDrag();
            return;
        }
        if (_orbiting || _lightDrag)
        {
            if (!IsKeyDown(VK_LBUTTON)) CancelStaleLeftDrag();
        }
        else if (_panning)
        {
            if (!IsKeyDown(VK_RBUTTON) && !IsKeyDown(VK_MBUTTON)) CancelStalePan();
        }
    }

    private void OnNativeLeftUp(int x, int y)
    {
        if (_renderer == null) return;
        if (_poseDragging)
        {
            _poseDragging = false;
            _leftDown = false;
            _orbiting = false;
            _lightDrag = false;
            _staleClickCandidate = false;
            if (!_panning) ReleaseCapture();
            PoseEditEnd?.Invoke();
            ApplyCursor(force: true);
            LogInput("pose-up");
            return;
        }
        bool wasClick = (_leftDown || _staleClickCandidate) && !_leftMoved;
        _staleClickCandidate = false;
        _orbiting = false;
        _lightDrag = false;
        _leftDown = false;

        if (wasClick && MeasureMode && _renderer.Pick(x, y, out var world))
        {
            _renderer.AddMeasurePoint(world);
        }
        if (wasClick && PoseEditMode && !MeasureMode) PoseEditClick?.Invoke();
        if (!_panning) ReleaseCapture();
        ApplyCursor(force: true);
        LogInput("left-up");
    }

    private void OnNativePanStart(int x, int y)
    {
        Activated?.Invoke(this);
        SetFocus(_hwnd);
        if (_renderer == null) return;
        _mouseX = x;
        _mouseY = y;
        _hasMouse = true;
        _panning = true;
        SetCapture(_hwnd);
        LogInput($"pan-down x={x} y={y}");
    }

    private void OnNativePanEnd()
    {
        _panning = false;
        if (!_leftDown) ReleaseCapture();
        LogInput("pan-up");
    }

    private void CancelDrag()
    {
        bool wasPose = _poseDragging;
        _leftDown = _orbiting = _panning = _lightDrag = false;
        _poseDragging = false;
        _cursorSet = false;
        if (wasPose) PoseEditEnd?.Invoke();
    }

    private static bool IsFlyMovementVk(int vk) => vk is 0x57 or 0x41 or 0x53 or 0x44 or 0x51 or 0x45 or 0x26 or 0x28 or 0x25 or 0x27;

    private void OnNativeKeyDown(int vk)
    {
        if (_renderer != null && _renderer.Camera.FlyMode && IsFlyMovementVk(vk)) return;
        var key = KeyInterop.KeyFromVirtualKey(vk);
        ModifierKeys mods = ModifierKeys.None;
        if (IsKeyDown(VK_CONTROL)) mods |= ModifierKeys.Control;
        if (IsKeyDown(VK_SHIFT)) mods |= ModifierKeys.Shift;
        if (IsKeyDown(VK_MENU)) mods |= ModifierKeys.Alt;
        ShortcutPressed?.Invoke(this, key, mods);
    }

    private void HandleDropFiles(IntPtr hDrop)
    {
        try
        {
            uint count = DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
            var files = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                uint len = DragQueryFileW(hDrop, i, null, 0);
                var sb = new StringBuilder((int)len + 1);
                if (DragQueryFileW(hDrop, i, sb, (uint)sb.Capacity) > 0) files.Add(sb.ToString());
            }
            if (files.Count > 0) FilesDropped?.Invoke(this, files.ToArray(), IsAltDown);
        }
        catch { /* ignore malformed drops */ }
        finally
        {
            try { DragFinish(hDrop); } catch { /* ignore */ }
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        if (_renderer == null || _failed || _suspended) return;
        long now = _clock.ElapsedTicks;
        double dt = (now - _lastTickTicks) / (double)Stopwatch.Frequency;
        _lastTickTicks = now;
        if (dt < 0) dt = 0;
        if (dt > 0.1) dt = 0.1;
        GuardStaleButtons();
        if (ActualHeight < 1 || ActualWidth < 1 || !IsVisible) return;
        UpdateFlyCamera(dt);
        try
        {
            _renderer.RenderFrame(dt);
            _fpsTicks++;
            long fpsNow = _clock.ElapsedTicks;
            if (_fpsStartTicks == 0) _fpsStartTicks = fpsNow;
            double fpsElapsed = (fpsNow - _fpsStartTicks) / (double)Stopwatch.Frequency;
            if (fpsElapsed >= 0.5)
            {
                Fps = _fpsTicks / fpsElapsed;
                _fpsTicks = 0;
                _fpsStartTicks = fpsNow;
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            InitializationError = ex.Message;
            InitializationFailed?.Invoke(this, ex.Message);
            return;
        }
        FrameRendered?.Invoke(this);
    }

    /// <summary>WASD / arrow keys move the fly camera; Q goes up, E goes down, Shift moves faster.</summary>
    private void UpdateFlyCamera(double dt)
    {
        if (_renderer == null || !_renderer.Camera.FlyMode)
        {
            _pendingLookX = _pendingLookY = 0f;
            _flySmoothF = _flySmoothR = _flySmoothU = 0f;
            return;
        }
        bool changed = false;
        if (_settings.FlySmoothing && (Math.Abs(_pendingLookX) > 0.01f || Math.Abs(_pendingLookY) > 0.01f))
        {
            float ax = _pendingLookX * 0.4f, ay = _pendingLookY * 0.4f;
            _pendingLookX -= ax;
            _pendingLookY -= ay;
            if (Math.Abs(_pendingLookX) < 0.01f) _pendingLookX = 0f;
            if (Math.Abs(_pendingLookY) < 0.01f) _pendingLookY = 0f;
            _renderer.Camera.Orbit(ax, ay, Math.Clamp(_settings.FlyLookSensitivity, 0.1f, 2.0f));
            changed = true;
        }
        if (!_hasFocus)
        {
            if (changed) { _renderer.MarkDirty(); RaiseCameraMoved(); }
            return;
        }
        float forward = 0f, right = 0f, up = 0f;
        if (IsKeyDown(0x57) || IsKeyDown(0x26)) forward += 1f; // W / Up arrow
        if (IsKeyDown(0x53) || IsKeyDown(0x28)) forward -= 1f; // S / Down arrow
        if (IsKeyDown(0x44) || IsKeyDown(0x27)) right += 1f;   // D / Right arrow
        if (IsKeyDown(0x41) || IsKeyDown(0x25)) right -= 1f;   // A / Left arrow
        if (IsKeyDown(0x51)) up += 1f;                         // Q up
        if (IsKeyDown(0x45)) up -= 1f;                         // E down
        if (_settings.FlySmoothing)
        {
            float lerp = Math.Min(1f, (float)Math.Clamp(dt, 0.0, 0.1) * 12f);
            _flySmoothF += (forward - _flySmoothF) * lerp;
            _flySmoothR += (right - _flySmoothR) * lerp;
            _flySmoothU += (up - _flySmoothU) * lerp;
            forward = _flySmoothF; right = _flySmoothR; up = _flySmoothU;
        }
        if (Math.Abs(forward) < 0.001f && Math.Abs(right) < 0.001f && Math.Abs(up) < 0.001f)
        {
            if (changed) { _renderer.MarkDirty(); RaiseCameraMoved(); }
            return;
        }
        bool fast = IsKeyDown(0x10) || IsKeyDown(0xA0);
        if (_renderer.Camera.MoveFly(forward, right, up, (float)Math.Clamp(dt, 0.0, 0.1), fast, _settings.FlySpeed, _settings.FlyFastMultiplier))
            changed = true;
        if (changed)
        {
            _renderer.MarkDirty();
            RaiseCameraMoved();
        }
    }

    // ------------------------------------------------------------------ Public scene API

    public void SetScene(ModelScene? scene)
    {
        _pendingScene = scene;
        _renderer?.SetScene(scene);
        ApplyCursor(force: true);
    }

    public void FitView()
    {
        if (_renderer == null) return;
        _renderer.Camera.Fit(_renderer.Scene?.Bounds ?? Bounds3.Empty, resetAngles: false);
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        RaiseCameraMoved();
    }

    public void ResetView()
    {
        if (_renderer == null) return;
        _renderer.Camera.Fit(_renderer.Scene?.Bounds ?? Bounds3.Empty, resetAngles: true);
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        RaiseCameraMoved();
    }

    public void SetViewAngles(float yawDeg, float pitchDeg)
    {
        if (_renderer == null) return;
        _renderer.Camera.SetAngles(yawDeg * MathF.PI / 180f, pitchDeg * MathF.PI / 180f);
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        RaiseCameraMoved();
    }

    /// <summary>Applies an axis-aligned orthographic view preset (front, back, left, right, top, bottom).</summary>
    public void SetViewPreset(string preset)
    {
        if (_renderer == null) return;
        float maxPitch = OrbitCamera.MaxPitch * 180f / MathF.PI;
        float yaw = 0f, pitch = 0f;
        switch (preset)
        {
            case "back": yaw = 180f; break;
            case "left": yaw = -90f; break;
            case "right": yaw = 90f; break;
            case "top": pitch = maxPitch; break;
            case "bottom": pitch = -maxPitch; break;
            default: yaw = 0f; pitch = 0f; break;
        }
        _renderer.Camera.Orthographic = true;
        _renderer.Camera.SetAngles(yaw * MathF.PI / 180f, pitch * MathF.PI / 180f);
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        RaiseCameraMoved();
        LogInput($"view-preset {preset} yaw={yaw:0.0} pitch={pitch:0.00} ortho=true");
    }

    private void ApplyGizmoAxisView(int axis, int sign)
    {
        if (_renderer == null) return;
        float maxPitch = OrbitCamera.MaxPitch * 180f / MathF.PI;
        float yaw, pitch = 0f;
        switch (axis)
        {
            case 0: yaw = sign > 0 ? 90f : -90f; break;
            case 1: yaw = 0f; pitch = sign > 0 ? maxPitch : -maxPitch; break;
            default: yaw = sign > 0 ? 180f : 0f; break; // unity +Z = world -Z
        }
        _renderer.Camera.Orthographic = true;
        _renderer.Camera.SetAngles(yaw * MathF.PI / 180f, pitch * MathF.PI / 180f);
        _renderer.MarkDirty();
        RaiseCameraMoved();
        LogInput($"gizmo-axis axis={axis} sign={sign} yaw={yaw:0.0} pitch={pitch:0.00} ortho=true");
    }

    public void SetOrthographic(bool orthographic)
    {
        if (_renderer == null) return;
        _renderer.Camera.Orthographic = orthographic;
        _renderer.ClearGizmoHover();
        _renderer.MarkDirty();
        RaiseCameraMoved();
    }

    public bool IsOrthographic => _renderer?.Camera.Orthographic ?? false;

    /// <summary>Rescales the displayed model uniformly (1 = original size).</summary>
    public void SetRescaleFactor(float factor)
    {
        if (_renderer != null) _renderer.SetRescaleFactor(factor);
        else if (_pendingScene != null) _pendingScene.RescaleFactor = Math.Clamp(factor, 1e-4f, 1e4f);
        RaiseCameraMoved();
    }

    public void MarkDirty() => _renderer?.MarkDirty();
    public void InvalidateVisibility() => _renderer?.InvalidateVisibility();

    /// <summary>Rebuilds the per-object custom AO, metallic and smoothness maps.</summary>
    public void RefreshCustomMaps()
    {
        _renderer?.RefreshCustomMaps();
        _renderer?.MarkDirty();
    }

    /// <summary>Updates only the custom map multipliers (no texture rebuild).</summary>
    public void RefreshMapScales()
    {
        _renderer?.RefreshMapScales();
        _renderer?.MarkDirty();
    }

    /// <summary>Updates every material after a per-object shader override changes.</summary>
    public void RefreshObjectShaders()
    {
        _renderer?.RefreshObjectShaders();
        _renderer?.MarkDirty();
    }

    /// <summary>Physical Alt state (used to decide Alt+drop comparison mode).</summary>
    public static bool IsAltDown => (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

    /// <summary>Zooms the camera by a wheel delta (used by the WPF fallback when the native viewport lacks focus).</summary>
    public void ZoomByWheel(int delta, string source = "wpf")
    {
        if (_renderer == null || delta == 0) return;
        _renderer.Camera.Zoom(delta);
        _renderer.MarkDirty();
        RaiseCameraMoved();
        LogInput($"wheel({source}) delta={delta} dist={_renderer.Camera.Distance:0.0000}");
    }

    /// <summary>Clears drag/pan state that could survive a focus change (Alt+Tab, clicking another app).</summary>
    public void ResetInputState()
    {
        bool wasDragging = _leftDown || _orbiting || _panning || _lightDrag;
        _staleClickCandidate = false;
        _leftDown = false;
        _orbiting = false;
        _panning = false;
        _lightDrag = false;
        _hasMouse = false;
        _trackingMouseLeave = false;
        _cursorSet = false;
        _pendingLookX = _pendingLookY = 0f;
        _flySmoothF = _flySmoothR = _flySmoothU = 0f;
        _renderer?.ClearGizmoHover();
        if (wasDragging)
        {
            try { ReleaseCapture(); } catch { /* ignore */ }
            LogInput("input-state reset");
        }
    }

    /// <summary>True while the viewport keeps its last frame without rendering (another window is active).</summary>
    public bool IsRenderingSuspended => _suspended;

    /// <summary>Stops rendering and keeps only the last presented frame. The render timer stops, so the
    /// viewport spends no CPU or GPU while another window is in front.</summary>
    public void SuspendRendering()
    {
        if (_suspended) return;
        _suspended = true;
        _renderTimer?.Stop();
        ResetInputState();
        LogInput("render suspended");
    }

    /// <summary>Resumes rendering after <see cref="SuspendRendering"/> and redraws the current state.</summary>
    public void ResumeRendering()
    {
        if (!_suspended) return;
        _suspended = false;
        ResizeFromClientRect();
        _lastTickTicks = _clock.ElapsedTicks;
        if (_renderer != null && _renderTimer != null && _hwnd != IntPtr.Zero)
        {
            if (!_renderTimer.IsEnabled) _renderTimer.Start();
            _renderer.MarkDirty();
        }
        LogInput("render resumed");
    }

    /// <summary>Called when the main window becomes active again: refresh size, restart the render timer and redraw.</summary>
    public void OnWindowActivated()
    {
        ResizeFromClientRect();
        if (!_suspended && _renderTimer is { IsEnabled: false }) _renderTimer.Start();
        _lastTickTicks = _clock.ElapsedTicks;
        _cursorSet = false;
        ApplyCursor(force: true);
        _renderer?.ClearGizmoHover();
        _renderer?.MarkDirty();
        LogInput("window activated");
    }

    /// <summary>Highlights one node (bone) in the viewport. Pass -1 to clear it.</summary>
    public void SetHighlightNode(int nodeIndex)
    {
        _highlightNode = nodeIndex < 0 ? -1 : nodeIndex;
        _renderer?.SetHighlightNode(_highlightNode);
    }

    /// <summary>Draws a cyan wireframe selection box around the given meshes. Pass null to clear it.</summary>
    public void SetOutlineMeshes(IReadOnlyList<int>? meshIndices) => _renderer?.SetOutlineMeshes(meshIndices);

    public void SelectAnimation(int index)
    {
        _pendingAnimation = index;
        _hasPendingAnimation = true;
        _renderer?.SelectAnimation(index);
    }
    /// <summary>Rebuilds the animation evaluator after the scene animation list changed.</summary>
    public void RefreshAnimations(int selectIndex = -1, bool play = false) => _renderer?.RefreshAnimations(selectIndex, play);
    /// <summary>Shows the pose overlay (bones and handles) on top of the mesh (true) or hidden behind it (false).</summary>
    public void SetPoseXRay(bool enabled) => _renderer?.SetPoseXRay(enabled);

    /// <summary>Points the camera at a world position without changing its angles or distance.</summary>
    public void SetCameraTarget(Vector3 target)
    {
        if (_renderer == null) return;
        _renderer.Camera.Target = target;
        _renderer.MarkDirty();
    }

    /// <summary>Centers the camera on a world point and fits a sphere of the given radius.</summary>
    public void FocusOn(Vector3 center, float radius)
    {
        if (_renderer == null) return;
        _renderer.Camera.FocusOn(center, radius);
        _renderer.MarkDirty();
        RaiseCameraMoved();
    }

    public void SetPreviewAnimation(AnimationData animation, double seconds) => _renderer?.SetPreviewAnimation(animation, seconds);
    public void SetAnimationTime(double seconds) => _renderer?.SetAnimationTime(seconds);
    public void SetMorphWeight(int meshIndex, int targetIndex, float weight) => _renderer?.SetMorphWeight(meshIndex, targetIndex, weight);
    public void RefreshMorphs() => _renderer?.RefreshAllMorphs();
    public void RefreshTextureCompression() => _renderer?.ReloadSceneResources();
    public void RefreshDoubleSided()
    {
        _renderer?.RefreshDoubleSided();
        _renderer?.MarkDirty();
    }
    public void PlayAnimation() => _renderer?.PlayAnimation();
    public void PauseAnimation() => _renderer?.PauseAnimation();
    public void StepAnimationFrame(int direction) => _renderer?.StepAnimationFrame(direction);
    public void ClearMeasurement() => _renderer?.ClearMeasurement();

    public void SaveScreenshot(string path, bool transparent = false)
    {
        if (_renderer == null) throw new InvalidOperationException("The viewport is not ready.");
        _renderer.SaveScreenshot(path, transparent);
    }

    /// <summary>Renders a full turn of the model as an animated GIF.</summary>
    public void SaveTurntableGif(string path, int frames, int fps, int width, int height, bool transparent = false)
    {
        if (_renderer == null) throw new InvalidOperationException("The viewport is not ready.");
        _renderer.SaveTurntableGif(path, frames, fps, width, height, transparent);
        _renderer.MarkDirty();
    }

    /// <summary>Renders a full turn of the model as a transparent PNG sprite sheet.</summary>
    public void SaveTurntableSheet(string path, int frames = 36, int columns = 6, int frameSize = 256, bool transparent = true)
    {
        if (_renderer == null) throw new InvalidOperationException("The viewport is not ready.");
        _renderer.SaveTurntableSheet(path, frames, columns, frameSize, transparent);
        _renderer.MarkDirty();
    }

    /// <summary>Renders a full turn of the model as an MP4 video.</summary>
    public void SaveTurntableVideo(string path, int frames = 72, int fps = 24, int width = 640, int height = 640)
    {
        if (_renderer == null) throw new InvalidOperationException("The viewport is not ready.");
        _renderer.SaveTurntableVideo(path, frames, fps, width, height);
        _renderer.MarkDirty();
    }

    /// <summary>Renders the selected animation as an MP4 video.</summary>
    public void SaveAnimationVideo(string path, int width = 640, int height = 640, int fps = 30)
    {
        if (_renderer == null) throw new InvalidOperationException("The viewport is not ready.");
        _renderer.SaveAnimationVideo(path, width, height, fps);
        _renderer.MarkDirty();
    }

    public void SetMeasureMode(bool enabled)
    {
        MeasureMode = enabled;
        if (!enabled) _renderer?.ClearMeasurement();
        ApplyCursor(force: true);
        _renderer?.MarkDirty();
    }

    public double AnimationDuration => (_renderer?.SelectedAnimationDurationMs ?? 0) / 1000.0;

    /// <summary>Current camera state for session restore and compare snapshots.</summary>
    public CameraState GetCameraState()
    {
        var c = _renderer?.Camera;
        if (c == null) return new CameraState();
        return new CameraState
        {
            Target = c.Target, Distance = c.Distance, Yaw = c.Yaw, Pitch = c.Pitch,
            FieldOfViewDeg = c.FieldOfViewDeg, Orthographic = c.Orthographic,
            FlyMode = c.FlyMode, FlyPosition = c.FlyPosition
        };
    }

    /// <summary>Restores a camera state captured with <see cref="GetCameraState"/>.</summary>
    public void SetCameraState(CameraState s)
    {
        var c = _renderer?.Camera;
        if (c == null || s == null) return;
        c.Target = s.Target;
        c.Distance = MathF.Max(s.Distance, 1e-4f);
        c.SetAngles(s.Yaw, s.Pitch);
        c.FieldOfViewDeg = Math.Clamp(s.FieldOfViewDeg, 14f, 80f);
        c.Orthographic = s.Orthographic;
        if (c.FlyMode != s.FlyMode) c.SetFlyMode(s.FlyMode);
        if (s.FlyMode) c.CopyFlyState(s.FlyPosition, s.Target);
        _renderer!.MarkDirty();
    }

    /// <summary>Renders this viewport into an RGBA memory buffer at a custom size (used by difference view).</summary>
    public bool RenderToMemory(int width, int height, byte[] destination, int stride)
        => _renderer?.RenderToMemory(width, height, destination, stride) ?? false;

    private static float WrapDegrees(float deg)
    {
        while (deg > 180f) deg -= 360f;
        while (deg < -180f) deg += 360f;
        return deg;
    }
}
