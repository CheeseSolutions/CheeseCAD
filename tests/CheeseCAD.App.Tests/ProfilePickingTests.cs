using CheeseCAD.Model;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;

namespace CheeseCAD.App.Tests;

public sealed class ProfilePickingTests
{
    private static readonly HashSet<string> UsedByExtrude1 = ["f1"];

    [Fact]
    public void A_shown_sketch_that_a_feature_uses_still_offers_its_profiles()
    {
        // The cookie cutter: Extrude1 took the brim of Sketch1; the next extrude wants the cutting edge.
        Assert.Equal(["f1"], FeatureDialog.OfferedSketches(["f1"], own: null, UsedByExtrude1, shown: _ => true));
    }

    [Fact]
    public void Hidden_used_sketches_stay_out_of_the_way()
    {
        var offered = FeatureDialog.OfferedSketches(["f1", "f4"], own: null, UsedByExtrude1, shown: _ => false);
        Assert.Equal(["f4"], offered);
    }

    [Fact]
    public void With_nothing_else_every_sketch_is_offered()
    {
        Assert.Equal(["f1"], FeatureDialog.OfferedSketches(["f1"], own: null, UsedByExtrude1, shown: _ => false));
    }

    [Fact]
    public void The_features_own_sketch_is_offered()
    {
        Assert.Equal(["f1"], FeatureDialog.OfferedSketches(["f1"], own: "f1", UsedByExtrude1, shown: _ => false));
    }

    [Fact]
    public void Used_sketches_are_those_other_features_refer_to()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        var extrude = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id, Points = [(0, -32)] } });
        Assert.Contains(sketch.Id, FeatureDialog.UsedSketches(doc, null));
        Assert.DoesNotContain(sketch.Id, FeatureDialog.UsedSketches(doc, extrude.Id));
    }
}
