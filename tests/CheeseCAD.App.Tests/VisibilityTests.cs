using CheeseCAD.Model;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;

namespace CheeseCAD.App.Tests;

public sealed class VisibilityTests
{
    private static void AddExtrude(Document document) =>
        document.Transact("Extrude", () => document.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = "f1" } }));

    private static (Document Document, Visibility Shown) WithHiddenBody()
    {
        var document = new Document();
        document.Root.Add(new SketchFeature());
        AddExtrude(document);
        var shown = new Visibility();
        shown.Follow(document);
        shown.ShowBody("f2", false);
        return (document, shown);
    }

    [Fact]
    public void A_body_made_after_an_undo_is_not_hidden_like_the_undone_one()
    {
        var (document, shown) = WithHiddenBody();
        shown.Follow(document);
        Assert.Contains("f2", shown.HiddenBodies);

        document.Undo();
        shown.Follow(document);
        AddExtrude(document);
        shown.Follow(document);

        Assert.Equal("f2", document.Root.Features[^1].Id);
        Assert.Empty(shown.HiddenBodies);
    }

    [Fact]
    public void Opening_another_design_shows_all_its_bodies()
    {
        var (document, shown) = WithHiddenBody();

        shown.Follow(Document.FromJson(document.ToJson()));

        Assert.Empty(shown.HiddenBodies);
    }
}
