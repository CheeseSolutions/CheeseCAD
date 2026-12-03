using System.Globalization;
using System.IO.Compression;
using System.Xml;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Export;

/// <summary>Tessellation quality for mesh formats (STL, 3MF).</summary>
/// <param name="LinearDeflection">Maximum distance between mesh and true surface, mm.</param>
/// <param name="AngularDeflection">Maximum angle between neighbouring facets, radians.</param>
public sealed record MeshQuality(double LinearDeflection = 0.01, double AngularDeflection = 0.1)
{
    public static MeshQuality Default { get; } = new();
}

/// <summary>Writes the bodies of a model to exchange formats, chosen by file extension.</summary>
public static class Exporter
{
    public static IReadOnlyList<string> SupportedExtensions { get; } = [".step", ".stp", ".stl", ".3mf", ".brep"];

    public static void Export(ModelState state, string path, MeshQuality? quality = null)
    {
        quality ??= MeshQuality.Default;
        if (state.Bodies.Count == 0)
        {
            throw new ModelException("Nothing to export: the model has no bodies.");
        }
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".step":
            case ".stp":
                using (var all = Combined(state))
                {
                    all.WriteStep(path);
                }
                break;
            case ".brep":
                using (var all = Combined(state))
                {
                    all.WriteBrep(path);
                }
                break;
            case ".stl":
                using (var all = Combined(state))
                {
                    all.WriteStl(path, quality.LinearDeflection, quality.AngularDeflection);
                }
                break;
            case ".3mf":
                ThreeMf.Write(path, state.Bodies.Select(b => (b.Name, WeldedMesh.From(b.Shape.Tessellate(quality.LinearDeflection, quality.AngularDeflection)))));
                break;
            default:
                throw new ModelException($"Unsupported export format '{Path.GetExtension(path)}' (use {string.Join(", ", SupportedExtensions)}).");
        }
    }

    private static Shape Combined(ModelState state) =>
        state.Bodies.Count == 1 ? state.Bodies[0].Shape.Transformed(Transform3.Identity) : Shape.Compound([.. state.Bodies.Select(b => b.Shape)]);
}

/// <summary>An indexed triangle mesh with vertices shared between faces (watertight for closed solids).</summary>
public sealed record WeldedMesh(float[] Positions, int[] Triangles)
{
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Triangles.Length / 3;

    /// <summary>Merges vertices with identical positions; drops triangles that collapse.</summary>
    public static WeldedMesh From(Mesh mesh)
    {
        var map = new Dictionary<(float, float, float), int>();
        var positions = new List<float>();
        var remap = new int[mesh.VertexCount];
        for (var i = 0; i < mesh.VertexCount; i++)
        {
            var key = (mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);
            if (!map.TryGetValue(key, out var index))
            {
                index = map.Count;
                map[key] = index;
                positions.AddRange([key.Item1, key.Item2, key.Item3]);
            }
            remap[i] = index;
        }
        var triangles = new List<int>(mesh.Indices.Length);
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var (a, b, c) = (remap[mesh.Indices[3 * t]], remap[mesh.Indices[3 * t + 1]], remap[mesh.Indices[3 * t + 2]]);
            if (a != b && b != c && a != c)
            {
                triangles.AddRange([a, b, c]);
            }
        }
        return new WeldedMesh([.. positions], [.. triangles]);
    }

    /// <summary>Number of edges not shared by exactly two triangles (0 for a closed, manifold mesh).</summary>
    public int BoundaryEdgeCount()
    {
        var counts = new Dictionary<(int, int), int>();
        for (var t = 0; t < TriangleCount; t++)
        {
            for (var k = 0; k < 3; k++)
            {
                var a = Triangles[3 * t + k];
                var b = Triangles[3 * t + (k + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }
        return counts.Values.Count(c => c != 2);
    }
}

/// <summary>Minimal 3MF (core spec) writer: one object per body, millimetres.</summary>
public static class ThreeMf
{
    private const string CoreNamespace = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";

    public static void Write(string path, IEnumerable<(string Name, WeldedMesh Mesh)> objects)
    {
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteText(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/>
                </Types>
                """);
            WriteText(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/>
                </Relationships>
                """);

            using var model = zip.CreateEntry("3D/3dmodel.model", CompressionLevel.Optimal).Open();
            using var xml = XmlWriter.Create(model, new XmlWriterSettings { Indent = false });
            xml.WriteStartDocument();
            xml.WriteStartElement("model", CoreNamespace);
            xml.WriteAttributeString("unit", "millimeter");
            xml.WriteAttributeString("xml", "lang", null, "en-US");
            xml.WriteStartElement("metadata", CoreNamespace);
            xml.WriteAttributeString("name", "Application");
            xml.WriteString("CheeseCAD");
            xml.WriteEndElement();

            xml.WriteStartElement("resources", CoreNamespace);
            var ids = new List<int>();
            var id = 1;
            foreach (var (name, mesh) in objects)
            {
                ids.Add(id);
                xml.WriteStartElement("object", CoreNamespace);
                xml.WriteAttributeString("id", id.ToString(CultureInfo.InvariantCulture));
                xml.WriteAttributeString("type", "model");
                xml.WriteAttributeString("name", name);
                xml.WriteStartElement("mesh", CoreNamespace);
                xml.WriteStartElement("vertices", CoreNamespace);
                for (var v = 0; v < mesh.VertexCount; v++)
                {
                    xml.WriteStartElement("vertex", CoreNamespace);
                    xml.WriteAttributeString("x", F(mesh.Positions[3 * v]));
                    xml.WriteAttributeString("y", F(mesh.Positions[3 * v + 1]));
                    xml.WriteAttributeString("z", F(mesh.Positions[3 * v + 2]));
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
                xml.WriteStartElement("triangles", CoreNamespace);
                for (var t = 0; t < mesh.TriangleCount; t++)
                {
                    xml.WriteStartElement("triangle", CoreNamespace);
                    xml.WriteAttributeString("v1", mesh.Triangles[3 * t].ToString(CultureInfo.InvariantCulture));
                    xml.WriteAttributeString("v2", mesh.Triangles[3 * t + 1].ToString(CultureInfo.InvariantCulture));
                    xml.WriteAttributeString("v3", mesh.Triangles[3 * t + 2].ToString(CultureInfo.InvariantCulture));
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
                xml.WriteEndElement(); // mesh
                xml.WriteEndElement(); // object
                id++;
            }
            xml.WriteEndElement(); // resources

            xml.WriteStartElement("build", CoreNamespace);
            foreach (var objectId in ids)
            {
                xml.WriteStartElement("item", CoreNamespace);
                xml.WriteAttributeString("objectid", objectId.ToString(CultureInfo.InvariantCulture));
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
            xml.WriteEndElement(); // model
            xml.WriteEndDocument();
        }
        File.Move(temp, path, overwrite: true);
    }

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }
}
