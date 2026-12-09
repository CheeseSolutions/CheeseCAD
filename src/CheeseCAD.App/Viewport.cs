using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;
using Silk.NET.OpenGL;

namespace CheeseCAD.App;

public enum StandardView
{
    Home,
    Front,
    Back,
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>
/// Takes over left-button input and keys in the viewport (e.g. the sketcher); camera
/// navigation stays with the viewport. Positions are in viewport coordinates (DIPs).
/// </summary>
public interface IViewportTool
{
    void PointerMoved(Point position, KeyModifiers modifiers);

    void PointerPressed(Point position, KeyModifiers modifiers, int clickCount);

    void PointerReleased(Point position, KeyModifiers modifiers);

    /// <summary>Returns true if the key was used (before the viewport's shortcuts see it).</summary>
    bool KeyDown(Key key, KeyModifiers modifiers);
}

/// <summary>
/// 3D viewport hosting the <see cref="SceneRenderer"/>.
/// Mouse: left click selects (Ctrl/Shift toggles), middle-drag orbits, right-drag or
/// Shift+middle-drag pans (or Fusion's layout, see <see cref="MiddleOrbits"/>), wheel zooms
/// at the cursor, double-middle-click fits, right click (without dragging) opens a menu.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The renderer holds OpenGL objects, which can only be freed with the GL context current: OnOpenGlDeinit disposes it.")]
public sealed class Viewport : OpenGlControlBase, ICustomHitTest
{
    private const int PickRadius = 7;

    private SceneRenderer? _renderer;
    private IReadOnlyList<SceneBody>? _pendingScene;
    private Box3? _sceneBounds;
    private Highlights _highlights = Highlights.None;
    private Point _lastPointer;
    private Point _pressPosition;
    private DragMode _drag;
    private bool _leftDown;
    private Point? _hoverRequest;
    private (Point Position, KeyModifiers Modifiers)? _clickRequest;
    private PickId? _hover;
    private IDisposable? _animation;

    private enum DragMode { None, Orbit, Pan }

    // Body outlines stay near-black: they are drawn on the bodies' own grey, not on the background.
    private static readonly System.Numerics.Vector3 EdgeColor = new(0.08f, 0.08f, 0.09f);

    public Viewport()
    {
        Focusable = true;
        ConfigureKeys();
        AppTheme.Follow(this, RequestNextFrameRendering);
        // Developer aid for screenshots: CHEESECAD_VIEW="yawDegrees,pitchDegrees".
        if (Environment.GetEnvironmentVariable("CHEESECAD_VIEW") is { } view &&
            view.Split(',') is [var yaw, var pitch] &&
            float.TryParse(yaw, System.Globalization.CultureInfo.InvariantCulture, out var y) &&
            float.TryParse(pitch, System.Globalization.CultureInfo.InvariantCulture, out var p))
        {
            Camera.Yaw = y * MathF.PI / 180;
            Camera.Pitch = p * MathF.PI / 180;
        }
    }

    public OrbitCamera Camera { get; } = new();

    private IViewportTool? _tool;

    /// <summary>The active tool; while set, there's no 3D picking or hover.</summary>
    /// <summary>Crosshair for drawing tools.</summary>
    public static readonly Cursor DrawCursor = new(StandardCursorType.Cross);

    /// <summary>Hand for tools that pick things by clicking.</summary>
    public static readonly Cursor PickCursor = new(StandardCursorType.Hand);

    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
    private Cursor? _toolCursor;

    /// <summary>The pointer while over the view, so the active tool shows at the cursor (null: the arrow). Orbit/pan shows a move cursor meanwhile.</summary>
    public Cursor? ToolCursor
    {
        get => _toolCursor;
        set
        {
            _toolCursor = value;
            if (_drag == DragMode.None)
            {
                Cursor = value;
            }
        }
    }

    public IViewportTool? Tool
    {
        get => _tool;
        set
        {
            if (value is null)
            {
                ToolCursor = null;
            }
            _tool = value;
            if (_hover is not null)
            {
                _hover = null;
                _highlights = _highlights with { Hover = null };
                HoverChanged?.Invoke(null);
            }
            RequestNextFrameRendering();
        }
    }

    private (Point At, Action<PickId?> Done)? _toolPick;

    /// <summary>Picks the model at a point (also while a tool is active); the answer comes on the UI thread.</summary>
    public void PickAt(Point at, Action<PickId?> done)
    {
        _toolPick = (at, done);
        RequestNextFrameRendering();
    }

    /// <summary>Pre-highlights the model under a point (also while a tool is active); null clears.</summary>
    public void HoverAt(Point? at)
    {
        if (at is { } p)
        {
            _hoverRequest = p;
        }
        else if (_hover is not null)
        {
            _hover = null;
            _highlights = _highlights with { Hover = null };
            HoverChanged?.Invoke(null);
        }
        RequestNextFrameRendering();
    }

    /// <summary>The ray through a viewport point.</summary>
    public (Vector3 Origin, Vector3 Direction) RayAt(Point p)
    {
        var (w, h) = (Math.Max(Bounds.Width, 1), Math.Max(Bounds.Height, 1));
        return Camera.Ray((float)(p.X / w * 2 - 1), (float)(1 - p.Y / h * 2), (float)(w / h));
    }

    /// <summary>Where a world point appears in the viewport (null if behind the camera).</summary>
    public Point? ToScreen(Vector3 world)
    {
        var (w, h) = (Math.Max(Bounds.Width, 1), Math.Max(Bounds.Height, 1));
        var clip = Vector4.Transform(new Vector4(world, 1), Camera.View * Camera.Projection((float)(w / h)));
        if (clip.W <= 1e-6f)
        {
            return null;
        }
        return new Point((clip.X / clip.W + 1) / 2 * w, (1 - clip.Y / clip.W) / 2 * h);
    }

    /// <summary>Turns the camera to look straight at a plane, centred on a point of it.</summary>
    public void LookAt(Plane3 plane, Vec3 center, double radius)
    {
        var n = plane.Normal;
        var pitch = (float)Math.Asin(Math.Clamp(n.Z, -1, 1));
        float yaw;
        if (Math.Abs(n.Z) > 0.999)
        {
            // Plan views: turn so the plane's X axis points right.
            var x = plane.XDirection;
            yaw = (float)Math.Atan2(-x.X, x.Y);
            pitch = Math.Sign(n.Z) * OrbitCamera.MaxPitch;
        }
        else
        {
            yaw = (float)Math.Atan2(n.Y, n.X);
        }
        var target = new Vector3((float)center.X, (float)center.Y, (float)center.Z);
        var distance = Camera.Distance;
        if (radius > 0)
        {
            var fit = new OrbitCamera { FieldOfView = Camera.FieldOfView };
            fit.Fit(target, (float)radius);
            distance = fit.Distance;
        }
        AnimateTo(yaw, pitch, target, distance, animate: true);
    }

    /// <summary>
    /// Developer aid: CHEESECAD_SPIN=1 orbits and zooms continuously while hovering the
    /// centre, to reproduce rendering problems without input automation.
    /// </summary>
    private bool _spinning;

    public void StartSpinIfRequested()
    {
        if (_spinning || Environment.GetEnvironmentVariable("CHEESECAD_SPIN") is null)
        {
            return;
        }
        _spinning = true;
        var start = DateTime.UtcNow;
        var distance = Camera.Distance;
        DispatcherTimer.Run(() =>
        {
            var t = (float)(DateTime.UtcNow - start).TotalSeconds;
            Camera.Orbit(0.03f, 0);
            Camera.Distance = distance * (1 + 0.4f * MathF.Sin(t * 3));
            _hoverRequest = new Point(Bounds.Width / 2, Bounds.Height / 2);
            Changed();
            return true;
        }, TimeSpan.FromMilliseconds(8));
    }

    public PickFilter Filter { get; set; } = PickFilter.All;

    /// <summary>True: middle-drag orbits and right-drag pans. False (Fusion): middle-drag pans, Shift+middle and right-drag orbit.</summary>
    public bool MiddleOrbits { get; set; } = true;

    /// <summary>A right click without dragging, at a viewport position.</summary>
    public event Action<Point>? ContextClick;

    private bool _rightDown;

    /// <summary>Raised once GL is up, with a description of the GL implementation.</summary>
    public event Action<string>? GlReady;

    /// <summary>The element under the cursor changed (null: nothing).</summary>
    public event Action<PickId?>? HoverChanged;

    /// <summary>Left click; the element hit (or null) and the modifier keys.</summary>
    public event Action<PickId?, KeyModifiers>? Clicked;

    /// <summary>The camera moved (for the view cube).</summary>
    public event Action? CameraChanged;

    public Viewport ConfigureKeys()
    {
        // Tunnel, so the tool sees keys (Tab, Escape, letters) before shortcuts and focus navigation.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_tool?.KeyDown(e.Key, e.KeyModifiers) == true)
            {
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return this;
    }

    public bool ShowGrid
    {
        get => _renderer?.ShowGrid ?? true;
        set
        {
            if (_renderer is not null)
            {
                _renderer.ShowGrid = value;
                RequestNextFrameRendering();
            }
        }
    }

    public void SetScene(IReadOnlyList<SceneBody> bodies, bool fit)
    {
        _pendingScene = bodies;
        _sceneBounds = bodies.Count == 0 ? null : bodies.Select(b => b.Geometry.Bounds).Aggregate((a, b) => a.Union(b));
        if (fit)
        {
            FitAll(animate: false);
        }
        RequestNextFrameRendering();
    }

    public void SetHighlights(Highlights highlights)
    {
        _highlights = highlights;
        RequestNextFrameRendering();
    }

    public void SetOrthographic(bool orthographic)
    {
        Camera.Orthographic = orthographic;
        Changed();
    }

    // ---------------------------------------------------------------- views

    public void FitAll(bool animate = true)
    {
        if (_sceneBounds is not { } b)
        {
            return;
        }
        var center = new Vector3((float)(b.Min.X + b.Max.X) / 2, (float)(b.Min.Y + b.Max.Y) / 2, (float)(b.Min.Z + b.Max.Z) / 2);
        var radius = (float)(b.Max - b.Min).Length / 2;
        var target = new OrbitCamera { FieldOfView = Camera.FieldOfView };
        target.Fit(center, radius);
        AnimateTo(Camera.Yaw, Camera.Pitch, target.Target, target.Distance, animate);
    }

    public void ShowView(StandardView view)
    {
        const float Up = OrbitCamera.MaxPitch;
        var (yaw, pitch) = view switch
        {
            StandardView.Front => (-90f, 0f),
            StandardView.Back => (90f, 0f),
            StandardView.Right => (0f, 0f),
            StandardView.Left => (180f, 0f),
            StandardView.Top => (-90f, Up * 180 / MathF.PI),
            StandardView.Bottom => (-90f, -Up * 180 / MathF.PI),
            _ => (-45f, 30f),
        };
        if (view == StandardView.Home && _sceneBounds is { } b)
        {
            var center = new Vector3((float)(b.Min.X + b.Max.X) / 2, (float)(b.Min.Y + b.Max.Y) / 2, (float)(b.Min.Z + b.Max.Z) / 2);
            var fit = new OrbitCamera { FieldOfView = Camera.FieldOfView };
            fit.Fit(center, (float)(b.Max - b.Min).Length / 2);
            AnimateTo(yaw * MathF.PI / 180, pitch * MathF.PI / 180, fit.Target, fit.Distance, true);
            return;
        }
        AnimateTo(yaw * MathF.PI / 180, pitch * MathF.PI / 180, Camera.Target, Camera.Distance, true);
    }

    private void AnimateTo(float yaw, float pitch, Vector3 target, float distance, bool animate)
    {
        _animation?.Dispose();
        var (y0, p0, t0, d0) = (Camera.Yaw, Camera.Pitch, Camera.Target, Camera.Distance);
        // Turn the short way round.
        var dy = MathF.IEEERemainder(yaw - y0, 2 * MathF.PI);
        if (!animate)
        {
            (Camera.Yaw, Camera.Pitch, Camera.Target, Camera.Distance) = (y0 + dy, pitch, target, distance);
            Changed();
            return;
        }
        var start = DateTime.UtcNow;
        const double Duration = 0.3;
        _animation = DispatcherTimer.Run(() =>
        {
            var t = (float)Math.Min((DateTime.UtcNow - start).TotalSeconds / Duration, 1);
            var s = t * t * (3 - 2 * t);
            Camera.Yaw = y0 + dy * s;
            Camera.Pitch = p0 + (pitch - p0) * s;
            Camera.Target = Vector3.Lerp(t0, target, s);
            Camera.Distance = d0 + (distance - d0) * s;
            Changed();
            return t < 1;
        }, TimeSpan.FromMilliseconds(15));
    }

    private void Changed()
    {
        CameraChanged?.Invoke();
        RequestNextFrameRendering();
    }

    /// <summary>Picks at a viewport point as if clicked (and hovers it), e.g. for scripted screenshots.</summary>
    public void SimulateClick(Point at, KeyModifiers modifiers)
    {
        if (_tool is { } tool)
        {
            Focus();
            tool.PointerMoved(at, modifiers);
            tool.PointerPressed(at, modifiers, 1);
            tool.PointerReleased(at, modifiers);
            tool.PointerMoved(at + new Point(30, 20), modifiers);
            return;
        }
        _clickRequest = (at, modifiers);
        _hoverRequest = at;
        RequestNextFrameRendering();
    }

    // ---------------------------------------------------------------- GL

    // The GL surface isn't drawn through Avalonia's scene, so the default hit test
    // finds nothing there and pointer events would never reach this control.
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    public bool HitTest(Geometry geometry) => new Rect(Bounds.Size).Intersects(geometry.Bounds);

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            var silk = GL.GetApi(gl.GetProcAddress);
            _renderer = new SceneRenderer(silk);
            GlReady?.Invoke($"{_renderer.Renderer} · {_renderer.Version}");
        }
        catch (Exception e)
        {
            // Avalonia swallows exceptions from here, leaving a blank viewport with no clue why.
            Console.Error.WriteLine($"Viewport GL init failed: {e}");
            GlReady?.Invoke($"OpenGL init failed: {e.Message}");
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Dispose();
        _renderer = null;
    }

    private double Scaling => Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    private int _renderFailures;

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        try
        {
            RenderFrame(gl, fb);
        }
        catch (Exception e)
        {
            // An exception here would silently leave an empty frame; report it once in a while.
            if (_renderFailures++ % 100 == 0)
            {
                Console.Error.WriteLine($"Viewport render failed ({_renderFailures}x): {e}");
            }
        }
        if (Environment.GetEnvironmentVariable("CHEESECAD_GL_DEBUG") is not null && gl.GetError() is var error and not 0)
        {
            Console.Error.WriteLine($"GL error 0x{error:X}");
        }
    }

    private void RenderFrame(GlInterface gl, int fb)
    {
        if (_renderer is null)
        {
            return;
        }
        if (_pendingScene is { } scene)
        {
            _renderer.SetScene(scene);
            _pendingScene = null;
        }
        var scaling = Scaling;
        _renderer.PixelScale = (float)scaling;
        var width = (int)(Bounds.Width * scaling);
        var height = (int)(Bounds.Height * scaling);

        if (_hoverRequest is { } hoverAt)
        {
            _hoverRequest = null;
            var hit = Pick(hoverAt, width, height, scaling);
            if (hit != _hover)
            {
                _hover = hit;
                _highlights = _highlights with { Hover = hit };
                Dispatcher.UIThread.Post(() => HoverChanged?.Invoke(hit));
            }
        }
        if (_toolPick is { } toolPick)
        {
            _toolPick = null;
            var hit = Pick(toolPick.At, width, height, scaling);
            Dispatcher.UIThread.Post(() => toolPick.Done(hit));
        }
        if (_clickRequest is { } click)
        {
            _clickRequest = null;
            var hit = Pick(click.Position, width, height, scaling);
            Dispatcher.UIThread.Post(() => Clicked?.Invoke(hit, click.Modifiers));
        }

        _renderer.Colors = new SceneColors(
            AppTheme.Rgb(ThemeKeys.Surface), EdgeColor, AppTheme.Rgb(AppTheme.PreSelection), AppTheme.Rgb(AppTheme.Selection), AppTheme.Rgb(ThemeKeys.BorderStrong));
        _renderer.Render(fb, width, height, Camera, _highlights);
    }

    private PickId? Pick(Point at, int width, int height, double scaling) =>
        _renderer!.Pick(width, height, Camera, (int)(at.X * scaling), (int)(at.Y * scaling), (int)(PickRadius * scaling), Filter);

    // ---------------------------------------------------------------- input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var props = point.Properties;
        _lastPointer = _pressPosition = e.GetPosition(this);
        if (props.IsMiddleButtonPressed && e.ClickCount == 2)
        {
            FitAll();
            e.Handled = true;
            return;
        }
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _drag = MiddleOrbits
            ? props.IsMiddleButtonPressed ? (shift ? DragMode.Pan : DragMode.Orbit)
              : props.IsRightButtonPressed ? DragMode.Pan
              : DragMode.None
            : props.IsMiddleButtonPressed ? (shift ? DragMode.Orbit : DragMode.Pan)
              : props.IsRightButtonPressed ? DragMode.Orbit
              : DragMode.None;
        _rightDown = props.IsRightButtonPressed;
        _leftDown = props.IsLeftButtonPressed;
        if (_leftDown && _tool is not null)
        {
            e.Pointer.Capture(this);
            Focus();
            _tool.PointerPressed(_pressPosition, e.KeyModifiers, e.ClickCount);
            e.Handled = true;
            return;
        }
        if (_drag != DragMode.None)
        {
            _animation?.Dispose();
            e.Pointer.Capture(this);
            Cursor = MoveCursor;
        }
        Focus();
        e.Handled = true;
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ClaimKeyboard();
        var position = e.GetPosition(this);
        var delta = position - _lastPointer;
        _lastPointer = position;
        var size = Math.Max(Bounds.Height, 1);
        switch (_drag)
        {
            case DragMode.Orbit:
                Camera.Orbit((float)(-delta.X / size * Math.PI), (float)(delta.Y / size * Math.PI));
                Changed();
                break;
            case DragMode.Pan:
                Camera.Pan((float)(delta.X / size), (float)(delta.Y / size));
                Changed();
                break;
            case DragMode.None when _tool is not null:
                _tool.PointerMoved(position, e.KeyModifiers);
                break;
            default:
                _hoverRequest = position;
                RequestNextFrameRendering();
                break;
        }
        base.OnPointerMoved(e);
    }

    /// <summary>
    /// Keys (Esc, tool shortcuts) go to the view while the pointer is over it, unless the
    /// user is typing somewhere or a menu is open: focus left on a button, on nothing, or on
    /// a control that's gone (a closed value box) would otherwise swallow them.
    /// </summary>
    private void ClaimKeyboard()
    {
        if (IsFocused || Avalonia.Controls.TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }
        var focused = top.FocusManager?.GetFocusedElement();
        // A popup (open menu) is a top level of its own; a removed control has none.
        var root = focused is Visual visual ? Avalonia.Controls.TopLevel.GetTopLevel(visual) : null;
        if (focused is null || root is null || root == top && focused is not Avalonia.Controls.TextBox)
        {
            Focus();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        Cursor = _toolCursor;
        var position = e.GetPosition(this);
        if (_rightDown && e.InitialPressMouseButton == MouseButton.Right)
        {
            _rightDown = false;
            var travel = position - _pressPosition;
            if (Math.Abs(travel.X) + Math.Abs(travel.Y) < 5)
            {
                ContextClick?.Invoke(position);
            }
        }
        if (_leftDown && _tool is not null && e.InitialPressMouseButton == MouseButton.Left)
        {
            _leftDown = false;
            e.Pointer.Capture(null);
            _tool.PointerReleased(position, e.KeyModifiers);
            return;
        }
        if (_leftDown && e.InitialPressMouseButton == MouseButton.Left)
        {
            var moved = position - _pressPosition;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) < 5)
            {
                _clickRequest = (position, e.KeyModifiers);
                RequestNextFrameRendering();
            }
        }
        _leftDown = false;
        _drag = DragMode.None;
        e.Pointer.Capture(null);
        base.OnPointerReleased(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        if (_hover is not null)
        {
            _hover = null;
            _highlights = _highlights with { Hover = null };
            HoverChanged?.Invoke(null);
            RequestNextFrameRendering();
        }
        base.OnPointerExited(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _animation?.Dispose();
        var p = e.GetPosition(this);
        var (w, h) = (Math.Max(Bounds.Width, 1), Math.Max(Bounds.Height, 1));
        var ndcX = (float)(p.X / w * 2 - 1);
        var ndcY = (float)(1 - p.Y / h * 2);
        Camera.ZoomAt(MathF.Pow(0.85f, (float)e.Delta.Y), ndcX, ndcY, (float)(w / h));
        Changed();
        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }
}
