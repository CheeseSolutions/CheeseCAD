using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.Rendering.Composition;
using static Avalonia.OpenGL.GlConsts;

namespace CheeseCAD.App;

/// <summary>
/// An OpenGL control, like Avalonia's <c>OpenGlControlBase</c> but without its black flash on resize. That one
/// frees the old-sized textures as soon as it draws the first frame at a new size, including the texture the
/// compositor is still showing, which then draws black until the new frame reaches it (a round trip to the render
/// thread, longer when the UI thread is busy with layout). Here a texture is freed only once a frame of another
/// size has been presented, and the image on screen is never drawn into.
/// </summary>
public abstract class GlControl : Control
{
    /// <summary>GL_DEPTH_COMPONENT24: in every desktop OpenGL and OpenGL ES 3.0, which the renderer needs anyway.</summary>
    private const int DepthComponent24 = 0x81A6;

    private Compositor? _compositor;
    private Task<bool>? _initialization;
    private ICompositionGlContext? _context;
    private CompositionDrawingSurface? _surface;
    private CompositionSurfaceVisual? _visual;
    private int _fbo;
    private int _depthBuffer;
    private PixelSize _depthSize;
    private readonly Dictionary<ICompositionGlTexture, Task?> _textures = [];
    private ICompositionGlTexture? _front;
    private bool _updateQueued;
    private int _generation;
    private readonly Action _update;

    protected GlControl() => _update = Update;

    /// <summary>Called with the context current after it is created.</summary>
    protected virtual void OnOpenGlInit(GlInterface gl)
    {
    }

    /// <summary>Called with the context current before it is destroyed.</summary>
    protected virtual void OnOpenGlDeinit(GlInterface gl)
    {
    }

    /// <summary>Called when the context was lost; a new one is created (and initialized) for the next frame.</summary>
    protected virtual void OnOpenGlLost()
    {
    }

    /// <summary>Renders a frame into <paramref name="fb"/>, which has the control's size in device pixels.</summary>
    protected abstract void OnOpenGlRender(GlInterface gl, int fb);

    /// <summary>Renders a frame at the compositor's next update.</summary>
    public void RequestNextFrameRendering()
    {
        if ((_initialization is null || IsReady) && !_updateQueued && _compositor is not null)
        {
            _updateQueued = true;
            _compositor.RequestCompositionUpdate(_update);
        }
    }

    private bool IsReady => _initialization is { Status: TaskStatus.RanToCompletion, Result: true };

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _compositor = ElementComposition.GetElementVisual(this)?.Compositor
            ?? (TopLevel.GetTopLevel(this) is { } top ? ElementComposition.GetElementVisual(top)?.Compositor : null);
        RequestNextFrameRendering();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Cleanup(deinit: true);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (_visual is not null && change.Property == BoundsProperty)
        {
            // The old image is stretched to the new size until the next frame replaces it.
            _visual.Size = new Vector(Bounds.Width, Bounds.Height);
            RequestNextFrameRendering();
        }
        base.OnPropertyChanged(change);
    }

    private void Update()
    {
        _updateQueued = false;
        if (!EnsureInitialized() || _context is null || _surface is null)
        {
            return;
        }
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var size = new PixelSize(Math.Max(1, (int)(Bounds.Width * scaling)), Math.Max(1, (int)(Bounds.Height * scaling)));
        if (NextTexture(size) is not { } texture)
        {
            // Every texture of this size is still with the compositor: try again at the next update.
            RequestNextFrameRendering();
            return;
        }

        Task present;
        using (_context.GlContext.EnsureCurrent())
        {
            var gl = _context.GlContext.GlInterface;
            var lease = texture.BeginDraw();
            try
            {
                var info = lease.TextureInfo;
                gl.BindFramebuffer(GL_FRAMEBUFFER, _fbo);
                UpdateDepthBuffer(gl, size);
                gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, info.Target, info.TextureId, 0);
                if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
                {
                    throw new InvalidOperationException($"Viewport framebuffer is incomplete (GL error 0x{gl.GetError():X}).");
                }
                OnOpenGlRender(gl, _fbo);
                // The texture must be unbound before it is presented; the renderer may have bound another framebuffer.
                gl.BindFramebuffer(GL_FRAMEBUFFER, _fbo);
                gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, info.Target, 0, 0);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
            present = lease.PresentAsync();
        }
        _textures[texture] = present;
        _front = texture;
        _ = RetireWhenShownAsync(texture, present, _generation);
    }

    /// <summary>A texture of this size that the compositor is done with, or a new one; null if there are already enough.</summary>
    private ICompositionGlTexture? NextTexture(PixelSize size)
    {
        // Until the last frame has reached the compositor, the one before it may still be on screen.
        var frontShown = _front is null || _textures[_front] is null or { IsCompleted: true };
        var sameSize = 0;
        foreach (var texture in _textures.Keys)
        {
            if (texture.Size != size)
            {
                continue;
            }
            sameSize++;
            if (texture != _front && frontShown && texture.IsReadyForDraw)
            {
                return texture;
            }
        }
        if (sameSize >= 3)
        {
            return null;
        }
        var created = _context!.CreateTexture(_surface!, size);
        _textures.Add(created, null);
        return created;
    }

    /// <summary>Once <paramref name="texture"/> is on screen, frees the textures of other sizes and the broken ones.</summary>
    private async Task RetireWhenShownAsync(ICompositionGlTexture texture, Task present, int generation)
    {
        try
        {
            await present;
        }
        catch
        {
            // A failed present leaves the texture broken; it is freed below or with the context.
        }
        if (generation != _generation || _front != texture || !present.IsCompletedSuccessfully)
        {
            return;
        }
        foreach (var (old, oldPresent) in _textures.ToList())
        {
            if ((old.Size != texture.Size && old.IsReadyForDraw) || oldPresent is { IsFaulted: true } or { IsCanceled: true })
            {
                _textures.Remove(old);
                _ = old.DisposeAsync().AsTask();
            }
        }
    }

    private void UpdateDepthBuffer(GlInterface gl, PixelSize size)
    {
        if (size == _depthSize && _depthBuffer != 0)
        {
            return;
        }
        gl.GetIntegerv(GL_RENDERBUFFER_BINDING, out var oldRenderbuffer);
        if (_depthBuffer != 0)
        {
            gl.DeleteRenderbuffer(_depthBuffer);
        }
        _depthBuffer = gl.GenRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, _depthBuffer);
        // The renderer's layers are a number of depth steps apart (SceneRenderer.SetLayer): with 16 bits, the default
        // on OpenGL ES (ANGLE on Windows), those are so large that hidden bodies show through.
        gl.RenderbufferStorage(GL_RENDERBUFFER, DepthComponent24,
            size.Width, size.Height);
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, _depthBuffer);
        gl.BindRenderbuffer(GL_RENDERBUFFER, oldRenderbuffer);
        _depthSize = size;
    }

    private bool EnsureInitialized()
    {
        if (_initialization is not null)
        {
            if (!IsReady)
            {
                return false; // still initializing, or failed
            }
            if (_context!.IsValidForInterop)
            {
                return true;
            }
            Cleanup(deinit: false);
            OnOpenGlLost();
        }
        var initialization = _initialization = InitializeAsync();
        _ = RenderWhenInitializedAsync(initialization);
        return false;
    }

    private async Task RenderWhenInitializedAsync(Task<bool> initialization)
    {
        if (await initialization)
        {
            RequestNextFrameRendering();
        }
    }

    private async Task<bool> InitializeAsync()
    {
        if (_compositor is null)
        {
            return false;
        }
        var generation = _generation;
        var context = await _compositor.TryCreateCompatibleGlContextAsync();
        if (context is null)
        {
            Console.Error.WriteLine("Viewport: this platform has no OpenGL interop with the compositor.");
            return false;
        }
        if (generation != _generation)
        {
            await context.DisposeAsync(); // detached meanwhile
            return false;
        }
        _context = context;
        _surface = _compositor.CreateDrawingSurface();
        using (context.GlContext.MakeCurrent())
        {
            _fbo = context.GlContext.GlInterface.GenFramebuffer();
        }
        _visual = _compositor.CreateSurfaceVisual();
        _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        _visual.Surface = _surface;
        ElementComposition.SetElementChildVisual(this, _visual);
        using (context.GlContext.MakeCurrent())
        {
            OnOpenGlInit(context.GlContext.GlInterface);
        }
        return true;
    }

    /// <summary>Frees everything; with <paramref name="deinit"/> (a live context) the user's GL objects too.</summary>
    private void Cleanup(bool deinit)
    {
        _generation++;
        var context = _context;
        if (context is not null && context.IsValidForInterop)
        {
            try
            {
                using (context.GlContext.EnsureCurrent())
                {
                    var gl = context.GlContext.GlInterface;
                    if (deinit)
                    {
                        OnOpenGlDeinit(gl);
                    }
                    gl.DeleteFramebuffer(_fbo);
                    if (_depthBuffer != 0)
                    {
                        gl.DeleteRenderbuffer(_depthBuffer);
                    }
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Viewport: freeing OpenGL resources failed: {e.Message}");
            }
        }
        ElementComposition.SetElementChildVisual(this, null);
        var textures = _textures.Keys.ToList();
        var surface = _surface;
        _textures.Clear();
        (_front, _visual, _surface, _context, _initialization) = (null, null, null, null, null);
        (_fbo, _depthBuffer, _depthSize, _updateQueued) = (0, 0, default, false);
        _ = DisposeAsync(textures, surface, context);
    }

    private static async Task DisposeAsync(List<ICompositionGlTexture> textures, CompositionDrawingSurface? surface, ICompositionGlContext? context)
    {
        foreach (var texture in textures)
        {
            try
            {
                await texture.DisposeAsync();
            }
            catch
            {
                // The context is likely lost: nothing left to free.
            }
        }
        surface?.Dispose();
        if (context is not null)
        {
            await context.DisposeAsync();
        }
    }
}
