using System.Numerics;
using CheeseCAD.Kernel;
using Silk.NET.OpenGL;

namespace CheeseCAD.Rendering;

public enum PickKind : byte
{
    None = 0,
    Face = 1,
    Edge = 2,
    Vertex = 3,
    /// <summary>A whole body (never produced by the ID buffer; used for highlighting).</summary>
    Body = 4,
}

/// <summary>A pickable element: a face/edge/vertex index of the body at <see cref="Body"/> in the scene.</summary>
public readonly record struct PickId(PickKind Kind, int Body, int Index);

[Flags]
public enum PickFilter
{
    None = 0,
    Faces = 1,
    Edges = 2,
    Vertices = 4,
    All = Faces | Edges | Vertices,
}

/// <summary>A body to draw.</summary>
/// <param name="Opacity">Below 1 the body is drawn see-through (a "ghost", e.g. a feature preview).</param>
/// <param name="Pickable">False: clicks go through the body.</param>
/// <param name="InFront">Seen and picked over the faces of other bodies in the same plane (e.g. a construction plane on a face).</param>
public sealed record SceneBody(BodyGeometry Geometry, Vector3 Color, bool Visible = true, float Opacity = 1, bool Pickable = true, bool InFront = false);

/// <summary>What to emphasise in a frame.</summary>
public sealed record Highlights(PickId? Hover, IReadOnlyCollection<PickId> Selected)
{
    public static Highlights None { get; } = new(null, []);
}

/// <summary>The renderer's colours (0–1 RGB); the app sets them from its theme.</summary>
public sealed record SceneColors(Vector3 Background, Vector3 Edge, Vector3 Hover, Vector3 Selected, Vector3 Grid)
{
    /// <summary>Until the app sets its own: a dark grey scene, blue highlights.</summary>
    public static SceneColors Default { get; } = new(new(0.11f, 0.11f, 0.125f), new(0.08f, 0.08f, 0.09f), new(0.45f, 0.80f, 1.00f), new(0.20f, 0.55f, 1.00f), new(0.25f, 0.25f, 0.27f));
}

/// <summary>
/// The viewport renderer: shaded bodies with edges and silhouettes, hover/selection
/// highlighting and an ID buffer for picking faces, edges and vertices. Runs on desktop
/// GL 3.3 core and GLES 3.0. Lines are drawn as screen-space quads because core
/// profiles don't support wide lines.
/// </summary>
public sealed class SceneRenderer : IDisposable
{
    /// <summary>The colours of the next frame.</summary>
    public SceneColors Colors { get; set; } = SceneColors.Default;


    private readonly GL _gl;
    private readonly bool _isEs;
    private readonly Program _surface;
    private readonly Program _lines;
    private readonly uint _quad;
    private readonly uint _linesVao;
    private readonly uint _silhouetteBuffer;
    private readonly uint _gridBuffer;
    private readonly List<GpuBody> _bodies = [];
    private readonly List<float> _silhouetteScratch = [];
    private uint _pickFramebuffer;
    private uint _pickColor;
    private uint _pickDepth;
    private (int W, int H) _pickSize;
    private int _gridSegments;
    private Vector3 _gridCenter;
    private float _gridRadius;
    private int _gridAxisStart;

    public SceneRenderer(GL gl)
    {
        _gl = gl;
        var version = gl.GetStringS(StringName.Version) ?? string.Empty;
        _isEs = version.Contains("OpenGL ES", StringComparison.Ordinal);
        var header = _isEs
            ? "#version 300 es\nprecision highp float;\nprecision highp int;\n"
            : "#version 330 core\n";
        _surface = new Program(gl, header + Shaders.SurfaceVertex, header + Shaders.PickOrColorFragment(lit: true));
        _lines = new Program(gl, header + Shaders.LinesVertex, header + Shaders.PickOrColorFragment(lit: false));
        Renderer = gl.GetStringS(StringName.Renderer) ?? "?";
        Version = version;

        _quad = UploadStatic([0, -1, 1, -1, 1, 1, 0, -1, 1, 1, 0, 1]);
        _linesVao = gl.GenVertexArray();
        _silhouetteBuffer = gl.GenBuffer();
        _gridBuffer = gl.GenBuffer();
    }

    public string Renderer { get; }
    public string Version { get; }

    /// <summary>Device pixels per logical pixel; scales line widths.</summary>
    public float PixelScale { get; set; } = 1;

    public bool ShowGrid { get; set; } = true;

    public int BodyCount => _bodies.Count;

    /// <summary>Replaces the scene. GPU buffers of geometry that's still present are reused.</summary>
    public void SetScene(IReadOnlyList<SceneBody> bodies)
    {
        var keep = new Dictionary<BodyGeometry, GpuBody>(ReferenceEqualityComparer.Instance);
        foreach (var body in _bodies)
        {
            keep[body.Geometry] = body;
        }
        var next = new List<GpuBody>();
        foreach (var body in bodies)
        {
            var gpu = keep.Remove(body.Geometry, out var existing) ? existing : new GpuBody(_gl, body.Geometry);
            gpu.Color = body.Color;
            gpu.Visible = body.Visible;
            gpu.Opacity = body.Opacity;
            gpu.Pickable = body.Pickable;
            gpu.InFront = body.InFront;
            next.Add(gpu);
        }
        foreach (var unused in keep.Values)
        {
            unused.Dispose();
        }
        _bodies.Clear();
        _bodies.AddRange(next);
        AssignLayers();
        UpdateGrid();
    }

    // ---------------------------------------------------------------- faces in the same plane

    // Layers of faces, front to back: the hovered face, selected ones, bodies marked InFront, opaque bodies,
    // see-through ones (so a preview shows over the body it replaces). Within each, bodies go by rank.
    private const int HoverLayer = 0;
    private const int SelectedLayer = 1;

    // See-through edges lose to the opaque edges they coincide with, but not to faces (pushed back further).
    private const float GhostEdgeBias = -1e-6f;

    /// <summary>Hidden bodies count too, so hiding one doesn't change how the others look.</summary>
    private void AssignLayers()
    {
        var next = SelectedLayer + CoplanarOrder.MaxRanks;
        foreach (var group in _bodies.Where(b => b.Geometry.Indices.Length > 0)
            .GroupBy(b => b.InFront ? 0 : b.IsGhost ? 2 : 1).OrderBy(g => g.Key))
        {
            var bodies = group.ToList();
            var ranks = CoplanarOrder.Ranks([.. bodies.Select(b => b.Geometry.Bounds)]);
            for (var i = 0; i < bodies.Count; i++)
            {
                bodies[i].Rank = ranks[i];
                bodies[i].Layer = next + ranks[i];
            }
            next += ranks.Max() + 1;
        }
    }

    /// <summary>
    /// Pushes the faces drawn next back: all of them behind the edges on them, and each layer behind the one before.
    /// A layer is a few depth steps, more than rounding can make up for.
    /// </summary>
    private void SetLayer(int layer) => _gl.PolygonOffset(1 + 0.1f * layer, 1 + 8 * layer);

    // ---------------------------------------------------------------- frame

    public void Render(int framebuffer, int width, int height, OrbitCamera camera, Highlights highlights)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        _gl.ClearColor(Colors.Background.X, Colors.Background.Y, Colors.Background.Z, 1f);
        ClearDepthToFar();
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (width == 0 || height == 0)
        {
            return;
        }
        var frame = new Frame(camera, width, height);
        _gl.Enable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.Blend);

        if (ShowGrid && _gridSegments > 0)
        {
            _gl.DepthMask(false);
            // Fade out towards the rim so the far, dense lines don't shimmer.
            var fade = new Vector4(_gridCenter, _gridRadius);
            DrawSegments(frame, _gridBuffer, null, 0, _gridAxisStart, 1, Colors.Grid, fade: fade);
            DrawSegments(frame, _gridBuffer, null, _gridAxisStart, 1, 1.5f, new Vector3(0.75f, 0.25f, 0.25f), fade: fade);
            DrawSegments(frame, _gridBuffer, null, _gridAxisStart + 1, 1, 1.5f, new Vector3(0.30f, 0.65f, 0.30f), fade: fade);
            _gl.DepthMask(true);
        }

        // Faces, pushed back slightly so edges drawn on them win the depth test.
        _gl.Enable(EnableCap.CullFace);
        _gl.CullFace(TriangleFace.Back);
        _gl.Enable(EnableCap.PolygonOffsetFill);
        _gl.DepthFunc(DepthFunction.Less);
        foreach (var (body, i) in Visible().Where(b => !b.Body.IsGhost))
        {
            SetLayer(body.Layer);
            DrawFaces(frame, body, 0, body.Geometry.Indices.Length, body.Color);
        }
        _gl.DepthFunc(DepthFunction.Lequal);
        foreach (var id in highlights.Selected.Where(h => h.Kind is PickKind.Face or PickKind.Body))
        {
            DrawFaceHighlight(frame, id, Colors.Selected, hover: false);
        }
        if (highlights.Hover is { Kind: PickKind.Face or PickKind.Body } hover && !highlights.Selected.Contains(hover))
        {
            DrawFaceHighlight(frame, hover, Colors.Hover, hover: true);
        }
        _gl.Disable(EnableCap.PolygonOffsetFill);
        _gl.Disable(EnableCap.CullFace);

        // Edges and silhouettes.
        var eye = camera.Orthographic ? camera.Backward : camera.Eye;
        void Edges(GpuBody body, Vector3 color, float depthBias = 0)
        {
            var g = body.Geometry;
            DrawSegments(frame, body.Segments, body.SegmentIds, 0, g.SegmentEdges.Length, 1.4f, color, depthBias);
            _silhouetteScratch.Clear();
            var count = g.Silhouette(eye, camera.Orthographic, _silhouetteScratch);
            if (count > 0)
            {
                Upload(_silhouetteBuffer, _silhouetteScratch, BufferUsageARB.StreamDraw);
                DrawSegments(frame, _silhouetteBuffer, null, 0, count, 1.4f, color, depthBias);
            }
        }
        foreach (var (body, _) in Visible().Where(b => !b.Body.IsGhost))
        {
            Edges(body, Colors.Edge);
        }

        // See-through bodies last: blended over everything opaque, without hiding what's behind.
        var ghosts = Visible().Where(b => b.Body.IsGhost).ToList();
        if (ghosts.Count > 0)
        {
            _gl.Enable(EnableCap.Blend);
            _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            _gl.DepthMask(false);
            _gl.Enable(EnableCap.CullFace);
            _gl.Enable(EnableCap.PolygonOffsetFill);
            foreach (var (body, _) in ghosts)
            {
                SetLayer(body.Layer);
                DrawFaces(frame, body, 0, body.Geometry.Indices.Length, body.Color, alpha: body.Opacity);
            }
            _gl.Disable(EnableCap.PolygonOffsetFill);
            _gl.Disable(EnableCap.CullFace);
            foreach (var (body, _) in ghosts)
            {
                Edges(body, Vector3.Lerp(Colors.Background, body.Color, 0.8f), GhostEdgeBias);
            }
            _gl.DepthMask(true);
            _gl.Disable(EnableCap.Blend);
        }

        // Highlighted edges and vertices on top.
        foreach (var id in highlights.Selected)
        {
            DrawPointHighlight(frame, id, Colors.Selected);
        }
        if (highlights.Hover is { } h && !highlights.Selected.Contains(h))
        {
            DrawPointHighlight(frame, h, Colors.Hover);
        }

        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.DepthTest);
        _gl.BindVertexArray(0);
        _gl.UseProgram(0);
    }

    private IEnumerable<(GpuBody Body, int Index)> Visible() =>
        _bodies.Select((b, i) => (b, i)).Where(x => x.b.Visible);

    private void DrawFaceHighlight(Frame frame, PickId id, Vector3 color, bool hover)
    {
        if (Body(id) is not { } body)
        {
            return;
        }
        SetLayer(hover ? HoverLayer : SelectedLayer + body.Rank);
        if (id.Kind == PickKind.Body)
        {
            DrawFaces(frame, body, 0, body.Geometry.Indices.Length, Vector3.Lerp(body.Color, color, 0.6f));
        }
        else if (id.Index < body.Geometry.FaceRanges.Length)
        {
            var (first, count) = body.Geometry.FaceRanges[id.Index];
            DrawFaces(frame, body, first, count, color);
        }
    }

    private void DrawPointHighlight(Frame frame, PickId id, Vector3 color)
    {
        if (Body(id) is not { } body)
        {
            return;
        }
        if (id.Kind == PickKind.Edge && id.Index < body.Geometry.EdgeRanges.Length)
        {
            var (first, count) = body.Geometry.EdgeRanges[id.Index];
            // On a see-through body (a feature preview) all of it shows: the result may bury it, e.g. under a new fillet.
            _gl.DepthFunc(body.IsGhost ? DepthFunction.Always : DepthFunction.Lequal);
            DrawSegments(frame, body.Segments, null, first, count, 3.5f, color, depthBias: 1e-4f);
            _gl.DepthFunc(DepthFunction.Lequal);
        }
        else if (id.Kind == PickKind.Vertex && id.Index < body.Geometry.Vertices.Length / 3)
        {
            DrawSegments(frame, body.Points, null, id.Index, 1, 8f, color, depthBias: 2e-4f);
        }
    }

    private GpuBody? Body(PickId id) => id.Body >= 0 && id.Body < _bodies.Count && _bodies[id.Body].Visible ? _bodies[id.Body] : null;

    // ---------------------------------------------------------------- picking

    /// <summary>
    /// What's under the pixel (<paramref name="x"/>, <paramref name="y"/>) (device pixels,
    /// origin top left). Vertices and edges within <paramref name="radius"/> pixels win over
    /// faces, so small targets are easy to hit.
    /// </summary>
    public PickId? Pick(int width, int height, OrbitCamera camera, int x, int y, int radius, PickFilter filter)
    {
        if (width <= 0 || height <= 0 || x < 0 || y < 0 || x >= width || y >= height)
        {
            return null;
        }
        EnsurePickBuffer(width, height);
        var frame = new Frame(camera, width, height);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _pickFramebuffer);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        _gl.ClearColor(0, 0, 0, 0);
        ClearDepthToFar();
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Lequal);
        _gl.Disable(EnableCap.Blend);
        // Only the pixels around the cursor matter.
        _gl.Enable(EnableCap.ScissorTest);
        var (left, bottom) = (Math.Max(0, x - radius), Math.Max(0, height - 1 - y - radius));
        var size = 2 * radius + 1;
        _gl.Scissor(left, bottom, (uint)size, (uint)size);

        _gl.Enable(EnableCap.PolygonOffsetFill);
        _gl.ColorMask(filter.HasFlag(PickFilter.Faces), filter.HasFlag(PickFilter.Faces), filter.HasFlag(PickFilter.Faces), filter.HasFlag(PickFilter.Faces));
        foreach (var (body, i) in Visible().Where(b => b.Body.Pickable))
        {
            SetLayer(body.Layer);
            DrawFaces(frame, body, 0, body.Geometry.Indices.Length, default, Pack(PickKind.Face, i));
        }
        _gl.ColorMask(true, true, true, true);
        _gl.Disable(EnableCap.PolygonOffsetFill);
        foreach (var (body, i) in Visible().Where(b => b.Body.Pickable))
        {
            if (filter.HasFlag(PickFilter.Edges))
            {
                DrawSegments(frame, body.Segments, body.SegmentIds, 0, body.Geometry.SegmentEdges.Length, 3, default, pick: Pack(PickKind.Edge, i));
            }
            if (filter.HasFlag(PickFilter.Vertices))
            {
                DrawSegments(frame, body.Points, body.PointIds, 0, body.Geometry.Vertices.Length / 3, 7, default, depthBias: 2e-4f, pick: Pack(PickKind.Vertex, i));
            }
        }

        var w = Math.Min(size, width - left);
        var h = Math.Min(size, height - bottom);
        var pixels = new byte[w * h * 4];
        unsafe
        {
            fixed (byte* p = pixels)
            {
                _gl.ReadPixels(left, bottom, (uint)w, (uint)h, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            }
        }
        _gl.Disable(EnableCap.ScissorTest);
        _gl.Disable(EnableCap.DepthTest);
        _gl.BindVertexArray(0);
        _gl.UseProgram(0);

        PickId? best = null;
        var bestScore = double.MaxValue;
        var (cx, cy) = (x - left, height - 1 - y - bottom);
        for (var row = 0; row < h; row++)
        {
            for (var col = 0; col < w; col++)
            {
                var o = 4 * (row * w + col);
                var value = (uint)pixels[o] << 24 | (uint)pixels[o + 1] << 16 | (uint)pixels[o + 2] << 8 | pixels[o + 3];
                var kind = (PickKind)(value >> 30);
                if (kind == PickKind.None)
                {
                    continue;
                }
                var distance = Math.Sqrt((col - cx) * (col - cx) + (row - cy) * (row - cy));
                if (distance > radius)
                {
                    continue;
                }
                // Vertices beat edges beat faces; a face only counts under the cursor itself.
                var score = kind switch
                {
                    PickKind.Vertex => distance,
                    PickKind.Edge => 1000 + distance,
                    _ => distance <= 1.5 ? 2000 + distance : double.MaxValue,
                };
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new PickId(kind, (int)((value >> 20) & 0x3FF), (int)(value & 0xFFFFF));
                }
            }
        }
        return best;
    }

    // glClearDepth is desktop-only and glClearDepthf needs desktop GL 4.1, so pick per API
    // (ANGLE, the default on Windows, only exports the latter).
    private void ClearDepthToFar()
    {
        if (_isEs)
        {
            _gl.ClearDepth(1f);
        }
        else
        {
            _gl.ClearDepth(1.0);
        }
    }

    private static uint Pack(PickKind kind, int body) => (uint)kind << 30 | (uint)(body & 0x3FF) << 20;

    private void EnsurePickBuffer(int width, int height)
    {
        if (_pickSize == (width, height) && _pickFramebuffer != 0)
        {
            return;
        }
        DeletePickBuffer();
        _pickFramebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _pickFramebuffer);
        _pickColor = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _pickColor);
        _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _pickColor);
        _pickDepth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _pickDepth);
        _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _pickDepth);
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
        _pickSize = (width, height);
    }

    private void DeletePickBuffer()
    {
        if (_pickFramebuffer != 0)
        {
            _gl.DeleteFramebuffer(_pickFramebuffer);
            _gl.DeleteRenderbuffer(_pickColor);
            _gl.DeleteRenderbuffer(_pickDepth);
            _pickFramebuffer = _pickColor = _pickDepth = 0;
        }
    }

    // ---------------------------------------------------------------- drawing primitives

    private readonly record struct Frame(OrbitCamera Camera, int Width, int Height)
    {
        public Matrix4x4 View => Camera.View;
        public Matrix4x4 ViewProjection => Camera.View * Camera.Projection(Width / (float)Height);
    }

    private unsafe void DrawFaces(Frame frame, GpuBody body, int first, int count, Vector3 color, uint? pick = null, float alpha = 1)
    {
        if (count == 0)
        {
            return;
        }
        _surface.Use();
        _surface.Matrix("uViewProjection", frame.ViewProjection);
        _surface.Matrix("uView", frame.View);
        _surface.Vector("uColor", color);
        _surface.Float("uAlpha", alpha);
        _surface.Pick(pick);
        _gl.BindVertexArray(body.TriangleVao);
        _gl.DrawElements(PrimitiveType.Triangles, (uint)count, DrawElementsType.UnsignedInt, (void*)(first * sizeof(uint)));
    }

    /// <summary>Draws segments (or points, stored as zero-length segments) as screen-space quads.</summary>
    private unsafe void DrawSegments(Frame frame, uint segments, uint? ids, int first, int count, float width, Vector3 color,
        float depthBias = 0, uint? pick = null, Vector4 fade = default)
    {
        if (count <= 0)
        {
            return;
        }
        _lines.Use();
        _gl.Uniform4(_lines.Location("uFade"), fade.X, fade.Y, fade.Z, fade.W);
        if (pick is null)
        {
            _gl.Enable(EnableCap.Blend);
            _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        }
        _lines.Matrix("uViewProjection", frame.ViewProjection);
        _lines.Vector("uColor", color);
        _lines.Float("uWidth", width * PixelScale);
        _lines.Float("uDepthBias", depthBias);
        _gl.Uniform2(_lines.Location("uHalfViewport"), frame.Width / 2f, frame.Height / 2f);
        _lines.Pick(pick);

        _gl.BindVertexArray(_linesVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _quad);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 0, null);
        _gl.VertexAttribDivisor(0, 0);

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, segments);
        var stride = 6 * sizeof(float);
        var offset = first * stride;
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, (uint)stride, (void*)offset);
        _gl.VertexAttribDivisor(1, 1);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, (uint)stride, (void*)(offset + 3 * sizeof(float)));
        _gl.VertexAttribDivisor(2, 1);

        if (ids is { } idBuffer)
        {
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, idBuffer);
            _gl.EnableVertexAttribArray(3);
            _gl.VertexAttribIPointer(3, 1, VertexAttribIType.UnsignedInt, 0, (void*)(first * sizeof(uint)));
            _gl.VertexAttribDivisor(3, 1);
        }
        else
        {
            _gl.DisableVertexAttribArray(3);
            _gl.VertexAttribI4(3, 0u, 0u, 0u, 0u);
        }
        _gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, (uint)count);
        _gl.Disable(EnableCap.Blend);
    }

    // ---------------------------------------------------------------- grid

    private void UpdateGrid()
    {
        Box3? bounds = _bodies.Count == 0 ? null : _bodies.Select(b => b.Geometry.Bounds).Aggregate((a, b) => a.Union(b));
        var size = bounds is { } box ? Math.Max(box.Size.X, box.Size.Y) : 50;
        var extent = (float)Math.Max(size, 10) * 1.5f;
        var step = MathF.Pow(10, MathF.Floor(MathF.Log10(extent / 4)));
        var n = (int)MathF.Ceiling(extent / step);
        var r = n * step;
        var data = new List<float>();
        for (var i = -n; i <= n; i++)
        {
            if (i == 0)
            {
                continue;
            }
            data.AddRange([i * step, -r, 0, i * step, r, 0, -r, i * step, 0, r, i * step, 0]);
        }
        _gridAxisStart = data.Count / 6;
        data.AddRange([-r, 0, 0, r, 0, 0]);
        data.AddRange([0, -r, 0, 0, r, 0]);
        _gridSegments = data.Count / 6;
        _gridCenter = Vector3.Zero;
        _gridRadius = r;
        Upload(_gridBuffer, data, BufferUsageARB.StaticDraw);
    }

    // ---------------------------------------------------------------- buffers

    private unsafe uint UploadStatic(float[] data)
    {
        var buffer = _gl.GenBuffer();
        Upload(buffer, data, BufferUsageARB.StaticDraw);
        return buffer;
    }

    private unsafe void Upload(uint buffer, IReadOnlyList<float> data, BufferUsageARB usage)
    {
        var array = data as float[] ?? [.. data];
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffer);
        fixed (float* p = array)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(array.Length * sizeof(float)), p, usage);
        }
    }

    public void Dispose()
    {
        foreach (var body in _bodies)
        {
            body.Dispose();
        }
        _bodies.Clear();
        DeletePickBuffer();
        _gl.DeleteBuffer(_quad);
        _gl.DeleteBuffer(_silhouetteBuffer);
        _gl.DeleteBuffer(_gridBuffer);
        _gl.DeleteVertexArray(_linesVao);
        _surface.Dispose();
        _lines.Dispose();
    }

    /// <summary>GPU buffers of one body.</summary>
    private sealed class GpuBody : IDisposable
    {
        private readonly GL _gl;

        public unsafe GpuBody(GL gl, BodyGeometry geometry)
        {
            _gl = gl;
            Geometry = geometry;
            TriangleVao = gl.GenVertexArray();
            gl.BindVertexArray(TriangleVao);
            _positions = Buffer(BufferTargetARB.ArrayBuffer, geometry.Positions);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 0, null);
            _normals = Buffer(BufferTargetARB.ArrayBuffer, geometry.Normals);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 0, null);
            _faceIds = Buffer(BufferTargetARB.ArrayBuffer, geometry.VertexFaces);
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribIPointer(2, 1, VertexAttribIType.UnsignedInt, 0, null);
            _indices = Buffer(BufferTargetARB.ElementArrayBuffer, geometry.Indices);
            gl.BindVertexArray(0);

            Segments = Buffer(BufferTargetARB.ArrayBuffer, geometry.Segments);
            SegmentIds = Buffer(BufferTargetARB.ArrayBuffer, geometry.SegmentEdges);
            var points = new float[geometry.Vertices.Length * 2];
            for (var i = 0; i < geometry.Vertices.Length / 3; i++)
            {
                for (var k = 0; k < 3; k++)
                {
                    points[6 * i + k] = points[6 * i + 3 + k] = geometry.Vertices[3 * i + k];
                }
            }
            Points = Buffer(BufferTargetARB.ArrayBuffer, points);
            PointIds = Buffer(BufferTargetARB.ArrayBuffer, Enumerable.Range(0, geometry.Vertices.Length / 3).Select(i => (uint)i).ToArray());
        }

        private readonly uint _positions;
        private readonly uint _normals;
        private readonly uint _faceIds;
        private readonly uint _indices;

        public BodyGeometry Geometry { get; }
        public uint TriangleVao { get; }
        public uint Segments { get; }
        public uint SegmentIds { get; }
        public uint Points { get; }
        public uint PointIds { get; }
        public Vector3 Color { get; set; }
        public bool Visible { get; set; } = true;
        public float Opacity { get; set; } = 1;
        public bool Pickable { get; set; } = true;
        public bool InFront { get; set; }
        public bool IsGhost => Opacity < 1;
        /// <summary>The body's place among the touching bodies of its kind (<see cref="CoplanarOrder"/>).</summary>
        public int Rank { get; set; }
        /// <summary>How far back its faces are drawn (<see cref="SetLayer"/>).</summary>
        public int Layer { get; set; }

        private unsafe uint Buffer<T>(BufferTargetARB target, T[] data) where T : unmanaged
        {
            var buffer = _gl.GenBuffer();
            _gl.BindBuffer(target, buffer);
            fixed (T* p = data)
            {
                _gl.BufferData(target, (nuint)(Math.Max(data.Length, 1) * sizeof(T)), data.Length == 0 ? null : p, BufferUsageARB.StaticDraw);
            }
            return buffer;
        }

        public void Dispose()
        {
            _gl.DeleteVertexArray(TriangleVao);
            foreach (var b in new[] { _positions, _normals, _faceIds, _indices, Segments, SegmentIds, Points, PointIds })
            {
                _gl.DeleteBuffer(b);
            }
        }
    }
}
