using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using CheeseCAD.Kernel;
using CheeseCAD.Rendering;
using Silk.NET.OpenGL;

namespace CheeseCAD.App;

/// <summary>
/// 3D viewport: an Avalonia GL control hosting <see cref="MeshRenderer"/>.
/// Mouse: middle-drag orbits (Shift+middle pans), right-drag pans, wheel zooms.
/// </summary>
public sealed class Viewport : OpenGlControlBase
{
    private readonly OrbitCamera _camera = new();
    private MeshRenderer? _renderer;
    private Mesh? _pendingMesh;
    private Point _lastPointer;
    private DragMode _drag;

    private enum DragMode { None, Orbit, Pan }

    /// <summary>Raised once GL is up, with a description of the GL implementation.</summary>
    public event Action<string>? GlReady;

    public Viewport()
    {
        Focusable = true;
    }

    public void ShowMesh(Mesh mesh)
    {
        _pendingMesh = mesh;
        FitToMesh(mesh);
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        var silk = GL.GetApi(gl.GetProcAddress);
        _renderer = new MeshRenderer(silk);
        GlReady?.Invoke($"{_renderer.Renderer} · {_renderer.Version}");
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Dispose();
        _renderer = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_renderer is null)
        {
            return;
        }
        if (_pendingMesh is { } mesh)
        {
            _renderer.Upload(mesh);
            _pendingMesh = null;
        }
        var scaling = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var width = (int)(Bounds.Width * scaling);
        var height = (int)(Bounds.Height * scaling);
        _renderer.Render(fb, width, height, _camera);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        _drag = props.IsMiddleButtonPressed
            ? (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? DragMode.Pan : DragMode.Orbit)
            : props.IsRightButtonPressed ? DragMode.Pan
            : props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? DragMode.Orbit
            : DragMode.None;
        _lastPointer = e.GetPosition(this);
        if (_drag != DragMode.None)
        {
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var position = e.GetPosition(this);
        var delta = position - _lastPointer;
        _lastPointer = position;
        var size = Math.Max(Bounds.Height, 1);
        switch (_drag)
        {
            case DragMode.Orbit:
                _camera.Orbit((float)(-delta.X / size * Math.PI), (float)(delta.Y / size * Math.PI));
                RequestNextFrameRendering();
                break;
            case DragMode.Pan:
                _camera.Pan((float)(delta.X / size), (float)(delta.Y / size));
                RequestNextFrameRendering();
                break;
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _drag = DragMode.None;
        e.Pointer.Capture(null);
        base.OnPointerReleased(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _camera.Zoom(MathF.Pow(0.85f, (float)e.Delta.Y));
        RequestNextFrameRendering();
        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }

    private void FitToMesh(Mesh mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < mesh.VertexCount; i++)
        {
            var p = new Vector3(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (mesh.VertexCount > 0)
        {
            _camera.Fit((min + max) / 2, Vector3.Distance(min, max) / 2);
        }
    }
}
