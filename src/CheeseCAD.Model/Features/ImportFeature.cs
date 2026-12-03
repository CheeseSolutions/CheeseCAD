using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

/// <summary>
/// Geometry imported from a file (STEP, BREP), kept in the document as an attachment so
/// the design doesn't depend on the original file. Each solid becomes a body; faces are
/// named <c>{id}/face{n}</c> in file order.
/// </summary>
public sealed class ImportFeature : Feature
{
    public override string DisplayType => "Import";

    /// <summary>The attachment holding the geometry (see <see cref="AttachmentStore"/>).</summary>
    public required string Attachment { get; set; }

    /// <summary>The file it came from, for information.</summary>
    public string? SourceFile { get; set; }

    public Expr OffsetX { get; set; } = 0;
    public Expr OffsetY { get; set; } = 0;
    public Expr OffsetZ { get; set; } = 0;

    /// <summary>Imports a file into a document's attachments and returns the feature (not yet added).</summary>
    public static ImportFeature FromFile(Document document, string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        using var shape = extension switch
        {
            ".step" or ".stp" => Shape.ReadStep(path),
            ".brep" => Shape.ReadBrep(path),
            _ => throw new ModelException($"Can't import '{extension}' files (use STEP or BREP)."),
        };
        if (shape.Solids().Count == 0)
        {
            throw new ModelException($"{Path.GetFileName(path)} contains no solids (surface models can't be imported yet).");
        }
        return new ImportFeature
        {
            Attachment = document.Attachments.AddShape(shape),
            SourceFile = Path.GetFileName(path),
            Name = Path.GetFileNameWithoutExtension(path),
        };
    }

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var shape = context.Attachments.Shape(Attachment);
        var offset = new Vec3(context.Length(OffsetX), context.Length(OffsetY), context.Length(OffsetZ));
        var solids = shape.Solids();
        if (solids.Count == 0)
        {
            throw new ModelException("The imported geometry contains no solids.");
        }
        var faceNumber = 0;
        for (var i = 0; i < solids.Count; i++)
        {
            var solid = offset == Vec3.Zero ? solids[i] : solids[i].Transformed(Transform3.Translation(offset));
            var names = solid.Faces()
                .Select(_ => ImmutableHashSet.Create(StringComparer.Ordinal, context.FeatureId, context.FaceName($"face{++faceNumber}")))
                .ToImmutableArray();
            state = state.AddBody(solids.Count == 1 ? context.FeatureId : $"{context.FeatureId}.{i + 1}", solid, names);
        }
        return state;
    }
}
