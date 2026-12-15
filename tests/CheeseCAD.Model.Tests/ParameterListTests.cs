using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model.Tests;

public sealed class ParameterListTests
{
    private static Document Tree()
    {
        var doc = new Document();
        doc.SetParameter("treeInner", "0.5 mm");
        doc.SetParameter("treeOuter", "treeInner * 10");
        doc.SetParameter("starOuter", "treeOuter");
        doc.SetParameter("wall", "2 mm");
        return doc;
    }

    [Theory]
    [InlineData("wall", 0, "wall,treeInner,treeOuter,starOuter")]
    [InlineData("treeInner", 2, "treeOuter,starOuter,treeInner,wall")]
    [InlineData("treeInner", 99, "treeOuter,starOuter,wall,treeInner")]
    [InlineData("treeOuter", 1, "treeInner,treeOuter,starOuter,wall")]
    public void Moving_reorders_and_keeps_values(string name, int index, string expected)
    {
        var doc = Tree();
        doc.Transact("Move", () => doc.MoveParameter(name, index));
        Assert.Equal(expected, string.Join(",", doc.Parameters.Select(p => p.Name)));
        Assert.Equal(5, doc.EvaluateParameters()["starOuter"].Value, 6);
        doc.Undo();
        Assert.Equal("treeInner", doc.Parameters[0].Name);
    }

    [Fact]
    public void Referable_parameters_leave_out_cycles()
    {
        var doc = Tree();
        Assert.Equal(["wall"], doc.ReferableParameters("treeInner"));
        Assert.Equal(["treeInner", "wall"], doc.ReferableParameters("treeOuter"));
        Assert.Equal(["treeInner", "treeOuter", "starOuter", "wall"], doc.ReferableParameters("new"));
    }

    [Theory]
    [InlineData("tree", "treeInner,treeOuter")]
    [InlineData("OUT", "treeOuter,starOuter")]
    [InlineData("2 * wa", "wall")]
    [InlineData("max(st", "starOuter")]
    [InlineData("s", "starOuter")]
    [InlineData("", null)]
    [InlineData("2 * ", null)]
    [InlineData("nothing", null)]
    [InlineData("wall", null)]
    // A unit or operator goes here, not a name.
    [InlineData("5 t", null)]
    [InlineData("5t", null)]
    [InlineData("(1) t", null)]
    [InlineData("wall t", null)]
    public void Completes_the_name_being_typed(string text, string? expected)
    {
        var names = Tree().Parameters.Select(p => p.Name);
        var completion = ReferenceCompletion.At(text, text.Length, names);
        Assert.Equal(expected, completion is null ? null : string.Join(",", completion.Names));
    }

    [Fact]
    public void Completion_replaces_the_whole_name_under_the_caret()
    {
        var completion = ReferenceCompletion.At("2*treeX + 1 mm", 6, ["treeInner"]);
        Assert.NotNull(completion);
        Assert.Equal(("2*treeInner + 1 mm", 11), completion.Apply("2*treeX + 1 mm", "treeInner"));
    }

    [Fact]
    public void Completion_knows_finished_names_and_lists_all_on_request()
    {
        Assert.True(ReferenceCompletion.At("wall", 4, ["wall", "wallOuter"])!.Complete);
        Assert.True(ReferenceCompletion.At("sin", 3, ["sinkDepth"])!.Complete);
        Assert.False(ReferenceCompletion.At("wal", 3, ["wall", "wallOuter"])!.Complete);
        Assert.Equal(["wall", "w"], ReferenceCompletion.At("2 * ", 4, ["wall", "w"], all: true)!.Names);
        Assert.Equal(["lip"], ReferenceCompletion.At("wall", 4, ["wall", "lip"], all: true)!.Names);
    }
}
