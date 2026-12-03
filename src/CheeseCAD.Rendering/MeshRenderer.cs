using System.Numerics;
using CheeseCAD.Kernel;
using Silk.NET.OpenGL;

namespace CheeseCAD.Rendering;

/// <summary>
/// Minimal shaded-mesh renderer (M0 viewport spike). Works on desktop GL 3.3 core
/// and GLES 3.0. Grows into the real renderer behind an IRenderer interface in M3.
/// </summary>
public sealed class MeshRenderer : IDisposable
{
    private const string VertexBody = """
        layout(location = 0) in vec3 aPosition;
        layout(location = 1) in vec3 aNormal;
        uniform mat4 uViewProjection;
        uniform mat4 uView;
        out vec3 vNormal;
        void main() {
            vNormal = mat3(uView) * aNormal;
            gl_Position = uViewProjection * vec4(aPosition, 1.0);
        }
        """;

    private const string FragmentBody = """
        in vec3 vNormal;
        out vec4 fragColor;
        uniform vec3 uColor;
        void main() {
            vec3 n = normalize(vNormal);
            // Headlight plus a soft fill light, in view space.
            float key = max(dot(n, vec3(0.0, 0.0, 1.0)), 0.0);
            float fill = max(dot(n, normalize(vec3(-0.5, 0.7, 0.4))), 0.0);
            vec3 color = uColor * (0.25 + 0.6 * key + 0.25 * fill);
            fragColor = vec4(color, 1.0);
        }
        """;

    private readonly GL _gl;
    private readonly uint _program;
    private readonly int _uViewProjection;
    private readonly int _uView;
    private readonly int _uColor;
    private uint _vao;
    private uint _positions;
    private uint _normals;
    private uint _indices;
    private uint _indexCount;

    public MeshRenderer(GL gl)
    {
        _gl = gl;
        var version = gl.GetStringS(StringName.Version) ?? string.Empty;
        var header = version.Contains("OpenGL ES", StringComparison.Ordinal)
            ? "#version 300 es\nprecision highp float;\n"
            : "#version 330 core\n";
        _program = LinkProgram(header + VertexBody, header + FragmentBody);
        _uViewProjection = gl.GetUniformLocation(_program, "uViewProjection");
        _uView = gl.GetUniformLocation(_program, "uView");
        _uColor = gl.GetUniformLocation(_program, "uColor");
        Renderer = gl.GetStringS(StringName.Renderer) ?? "?";
        Version = version;
    }

    public string Renderer { get; }
    public string Version { get; }

    public Vector3 Color { get; set; } = new(0.95f, 0.75f, 0.25f);

    /// <summary>Uploads a mesh, replacing the previous one.</summary>
    public unsafe void Upload(Mesh mesh)
    {
        DeleteBuffers();
        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _positions = Buffer(BufferTargetARB.ArrayBuffer, mesh.Positions);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 0, null);

        _normals = Buffer(BufferTargetARB.ArrayBuffer, mesh.Normals);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 0, null);

        _indices = Buffer(BufferTargetARB.ElementArrayBuffer, mesh.Indices);
        _indexCount = (uint)mesh.Indices.Length;
        _gl.BindVertexArray(0);
    }

    public unsafe void Render(int framebuffer, int width, int height, OrbitCamera camera)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        _gl.ClearColor(0.18f, 0.20f, 0.23f, 1f);
        _gl.ClearDepth(1.0);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (_indexCount == 0 || width == 0 || height == 0)
        {
            return;
        }

        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Enable(EnableCap.CullFace);
        _gl.CullFace(TriangleFace.Back);

        var view = camera.View;
        var viewProjection = view * camera.Projection(width / (float)height);
        _gl.UseProgram(_program);
        UniformMatrix(_uViewProjection, viewProjection);
        UniformMatrix(_uView, view);
        _gl.Uniform3(_uColor, Color.X, Color.Y, Color.Z);

        _gl.BindVertexArray(_vao);
        _gl.DrawElements(PrimitiveType.Triangles, _indexCount, DrawElementsType.UnsignedInt, null);
        _gl.BindVertexArray(0);
        _gl.UseProgram(0);
    }

    private unsafe void UniformMatrix(int location, Matrix4x4 matrix)
    {
        // System.Numerics matrices are row-major with row vectors; passing them as-is to
        // a column-major GL uniform yields the transpose, which is exactly M*v in GLSL.
        _gl.UniformMatrix4(location, 1, false, (float*)&matrix);
    }

    private unsafe uint Buffer<T>(BufferTargetARB target, T[] data) where T : unmanaged
    {
        var buffer = _gl.GenBuffer();
        _gl.BindBuffer(target, buffer);
        fixed (T* p = data)
        {
            _gl.BufferData(target, (nuint)(data.Length * sizeof(T)), p, BufferUsageARB.StaticDraw);
        }
        return buffer;
    }

    private uint LinkProgram(string vertexSource, string fragmentSource)
    {
        var vs = Compile(ShaderType.VertexShader, vertexSource);
        var fs = Compile(ShaderType.FragmentShader, fragmentSource);
        var program = _gl.CreateProgram();
        _gl.AttachShader(program, vs);
        _gl.AttachShader(program, fs);
        _gl.LinkProgram(program);
        _gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
        _gl.DeleteShader(vs);
        _gl.DeleteShader(fs);
        if (linked == 0)
        {
            throw new InvalidOperationException("Shader link failed: " + _gl.GetProgramInfoLog(program));
        }
        return program;
    }

    private uint Compile(ShaderType type, string source)
    {
        var shader = _gl.CreateShader(type);
        _gl.ShaderSource(shader, source);
        _gl.CompileShader(shader);
        _gl.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);
        if (compiled == 0)
        {
            throw new InvalidOperationException($"{type} compile failed: " + _gl.GetShaderInfoLog(shader));
        }
        return shader;
    }

    private void DeleteBuffers()
    {
        if (_vao != 0)
        {
            _gl.DeleteVertexArray(_vao);
            _gl.DeleteBuffer(_positions);
            _gl.DeleteBuffer(_normals);
            _gl.DeleteBuffer(_indices);
            _vao = _positions = _normals = _indices = 0;
            _indexCount = 0;
        }
    }

    public void Dispose()
    {
        DeleteBuffers();
        _gl.DeleteProgram(_program);
    }
}
