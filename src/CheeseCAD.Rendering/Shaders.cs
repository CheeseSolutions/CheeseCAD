using System.Numerics;
using Silk.NET.OpenGL;

namespace CheeseCAD.Rendering;

internal static class Shaders
{
    public const string SurfaceVertex = """
        layout(location = 0) in vec3 aPosition;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in uint aId;
        uniform mat4 uViewProjection;
        uniform mat4 uView;
        out vec3 vNormal;
        flat out uint vId;
        void main() {
            vNormal = mat3(uView) * aNormal;
            vId = aId;
            gl_Position = uViewProjection * vec4(aPosition, 1.0);
        }
        """;

    /// <summary>
    /// Segments as screen-space quads: per instance p0/p1 (a point when equal), per vertex
    /// a quad corner (x: which end, y: which side).
    /// </summary>
    public const string LinesVertex = """
        layout(location = 0) in vec2 aCorner;
        layout(location = 1) in vec3 aP0;
        layout(location = 2) in vec3 aP1;
        layout(location = 3) in uint aId;
        uniform mat4 uViewProjection;
        uniform vec2 uHalfViewport;
        uniform float uWidth;
        uniform float uDepthBias;
        uniform int uPickMode;
        out vec3 vNormal;
        out float vAcross;
        out vec3 vWorld;
        flat out uint vId;
        void main() {
            vec4 c0 = uViewProjection * vec4(aP0, 1.0);
            vec4 c1 = uViewProjection * vec4(aP1, 1.0);
            vec2 s0 = c0.xy / c0.w * uHalfViewport;
            vec2 s1 = c1.xy / c1.w * uHalfViewport;
            vec2 d = s1 - s0;
            float len = length(d);
            vec2 dir = len > 1e-4 ? d / len : vec2(1.0, 0.0);
            // One extra pixel each side for the anti-aliased fringe (not in pick mode:
            // ids must stay crisp).
            float halfWidth = uWidth * 0.5 + (uPickMode != 0 ? 0.0 : 1.0);
            vec2 offset = vec2(-dir.y, dir.x) * aCorner.y * halfWidth;
            offset += dir * (aCorner.x * 2.0 - 1.0) * uWidth * 0.5;
            vec4 c = mix(c0, c1, aCorner.x);
            c.xy += offset / uHalfViewport * c.w;
            c.z -= uDepthBias * c.w;
            gl_Position = c;
            vNormal = vec3(0.0, 0.0, 1.0);
            vAcross = aCorner.y * halfWidth;
            vWorld = mix(aP0, aP1, aCorner.x);
            vId = aId;
        }
        """;

    public static string PickOrColorFragment(bool lit) => $$"""
        in vec3 vNormal;
        {{(lit ? "" : "in float vAcross;\n        in vec3 vWorld;\n        uniform float uWidth;\n        uniform vec4 uFade;")}}
        flat in uint vId;
        out vec4 fragColor;
        uniform vec3 uColor;
        uniform int uPickMode;
        uniform uint uPickBase;
        {{(lit ? "uniform float uAlpha;" : "")}}
        void main() {
            if (uPickMode != 0) {
                uint v = uPickBase | (vId & 0xFFFFFu);
                fragColor = vec4(float((v >> 24) & 255u), float((v >> 16) & 255u), float((v >> 8) & 255u), float(v & 255u)) / 255.0;
                return;
            }
            {{(lit ? """
            vec3 n = normalize(vNormal);
            // Headlight plus a soft fill from the upper left, in view space.
            float key = abs(n.z);
            float fill = max(dot(n, normalize(vec3(-0.5, 0.7, 0.4))), 0.0);
            fragColor = vec4(uColor * (0.30 + 0.55 * key + 0.20 * fill), uAlpha);
            """ : """
            // Coverage of a uWidth-wide line at this distance from its centre.
            float alpha = clamp(uWidth * 0.5 + 0.5 - abs(vAcross), 0.0, 1.0);
            // Optional fade with distance from a centre (xyz, radius in w), for the grid.
            if (uFade.w > 0.0) {
                alpha *= clamp(1.0 - length(vWorld - uFade.xyz) / uFade.w, 0.0, 1.0);
            }
            if (alpha <= 0.0) {
                discard;
            }
            fragColor = vec4(uColor, alpha);
            """)}}
        }
        """;
}

/// <summary>A linked shader program with cached uniform locations.</summary>
internal sealed class Program : IDisposable
{
    private readonly GL _gl;
    private readonly uint _id;
    private readonly Dictionary<string, int> _locations = [];

    public Program(GL gl, string vertexSource, string fragmentSource)
    {
        _gl = gl;
        var vs = Compile(ShaderType.VertexShader, vertexSource);
        var fs = Compile(ShaderType.FragmentShader, fragmentSource);
        _id = gl.CreateProgram();
        gl.AttachShader(_id, vs);
        gl.AttachShader(_id, fs);
        gl.LinkProgram(_id);
        gl.GetProgram(_id, ProgramPropertyARB.LinkStatus, out var linked);
        gl.DeleteShader(vs);
        gl.DeleteShader(fs);
        if (linked == 0)
        {
            throw new InvalidOperationException("Shader link failed: " + gl.GetProgramInfoLog(_id));
        }
    }

    public void Use() => _gl.UseProgram(_id);

    public int Location(string name)
    {
        if (!_locations.TryGetValue(name, out var location))
        {
            location = _locations[name] = _gl.GetUniformLocation(_id, name);
        }
        return location;
    }

    public unsafe void Matrix(string name, Matrix4x4 matrix) =>
        // System.Numerics matrices are row-major with row vectors; passing them as-is to
        // a column-major GL uniform yields the transpose, which is exactly M*v in GLSL.
        _gl.UniformMatrix4(Location(name), 1, false, (float*)&matrix);

    public void Vector(string name, Vector3 v) => _gl.Uniform3(Location(name), v.X, v.Y, v.Z);

    public void Float(string name, float value) => _gl.Uniform1(Location(name), value);

    /// <summary>Switches between colour output and ID output (with the given high bits).</summary>
    public void Pick(uint? pickBase)
    {
        _gl.Uniform1(Location("uPickMode"), pickBase.HasValue ? 1 : 0);
        _gl.Uniform1(Location("uPickBase"), pickBase ?? 0u);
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

    public void Dispose() => _gl.DeleteProgram(_id);
}
