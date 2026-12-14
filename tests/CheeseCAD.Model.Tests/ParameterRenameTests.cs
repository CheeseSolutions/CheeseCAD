using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Tests;

public sealed class ParameterRenameTests
{
    private static (Document Doc, SketchFeature Sketch, ExtrudeFeature Extrude) Design()
    {
        var doc = new Document();
        doc.SetParameter("w", "40 mm");
        doc.SetParameter("w2", "w*2 + w_x");
        doc.SetParameter("w_x", "1 mm");
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities.Add(new SketchLine { Id = "e1", Start = (0, 0), End = ("w", "w2") });
        sketch.Constraints.Add(new DistanceDimension { Id = "c1", A = "e1.start", B = "e1.end", Value = "(w)" });
        var extrude = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = "max(w, 3 mm)" });
        doc.Root.Add(new ScriptFeature { Inputs = { ["width"] = "w / 2" } });
        return (doc, sketch, extrude);
    }

    [Theory]
    [InlineData("w", "wall")]
    [InlineData("w + w2", "wall + w2")]
    [InlineData("2*w-w_x", "2*wall-w_x")]
    [InlineData("  w*w ", "  wall*wall ")]
    [InlineData("3 mm + sqrt( w )", "3 mm + sqrt( wall )")]
    [InlineData("10 mm", "10 mm")]
    public void Renaming_keeps_the_rest_of_the_text(string text, string expected)
    {
        Assert.Equal(expected, Expression.RenameReference(text, "w", "wall"));
    }

    [Fact]
    public void Rename_reaches_parameters_features_sketches_and_scripts()
    {
        var (doc, sketch, extrude) = Design();
        doc.RenameParameter("w", "wall");

        Assert.Equal(["wall", "w2", "w_x"], doc.Parameters.Select(p => p.Name));
        Assert.Equal("wall*2 + w_x", doc.Parameters[1].Expression.Text);
        var line = Assert.IsType<SketchLine>(Assert.IsType<SketchFeature>(doc.Root.Find(sketch.Id)).Entities.Single());
        Assert.Equal("wall", line.End.X.Text);
        Assert.Equal("w2", line.End.Y.Text);
        var dimension = Assert.IsType<DistanceDimension>(Assert.IsType<SketchFeature>(doc.Root.Find(sketch.Id)).Constraints.Single());
        Assert.Equal("(wall)", dimension.Value.Text);
        Assert.Equal("max(wall, 3 mm)", Assert.IsType<ExtrudeFeature>(doc.Root.Find(extrude.Id)).Distance.Text);
        Assert.Equal("wall / 2", doc.Root.Features.OfType<ScriptFeature>().Single().Inputs["width"].Text);
        Assert.Equal(81, doc.EvaluateParameters()["w2"].Value, 6);
    }

    [Fact]
    public void Rename_is_one_undo_step()
    {
        var (doc, _, extrude) = Design();
        var before = doc.ToJson();
        doc.Transact("Rename", () => doc.RenameParameter("w", "wall"));
        Assert.Contains("max(wall, 3 mm)", doc.ToJson());
        doc.Undo();
        Assert.Equal(before, doc.ToJson());
        Assert.Equal("max(w, 3 mm)", Assert.IsType<ExtrudeFeature>(doc.Root.Find(extrude.Id)).Distance.Text);
    }

    [Theory]
    [InlineData("w2")]
    [InlineData("mm")]
    [InlineData("2w")]
    [InlineData("")]
    public void Rename_refuses_bad_or_taken_names(string newName)
    {
        var (doc, _, _) = Design();
        Assert.Throws<ModelException>(() => doc.RenameParameter("w", newName));
        Assert.Equal("w", doc.Parameters[0].Name);
    }

    [Fact]
    public void Users_and_delete()
    {
        var (doc, sketch, extrude) = Design();
        Assert.Equal(["w2", sketch.Name, extrude.Name, "Script1"], doc.ParameterUsers("w"));
        Assert.Equal(["w2"], doc.ParameterUsers("w_x"));
        Assert.Throws<ModelException>(() => doc.RemoveParameter("w_x"));

        doc.SetParameter("unused", "5 mm");
        Assert.Empty(doc.ParameterUsers("unused"));
        doc.RemoveParameter("unused");
        Assert.DoesNotContain(doc.Parameters, p => p.Name == "unused");
    }
}
