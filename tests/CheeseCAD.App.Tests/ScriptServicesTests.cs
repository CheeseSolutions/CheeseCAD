namespace CheeseCAD.App.Tests;

public sealed class ScriptServicesTests
{
    [Fact]
    public async Task Completes_kernel_members_and_script_globals_with_docs()
    {
        var services = ScriptServices.Shared;
        var code = "var s = Shape.";
        var (members, _) = await services.CompleteAsync(code, code.Length, '.');
        Assert.Contains(members, i => i.DisplayText == "Box");
        Assert.Contains(members, i => i.DisplayText == "Cylinder");

        var (globals, _) = await services.CompleteAsync("Len", 3, null);
        var length = Assert.Single(globals, i => i.DisplayText == "Length");
        Assert.Contains("mm", await services.DescribeAsync("Len", length));
        Assert.Contains(globals, i => i.DisplayText == "Add" || i.DisplayText == "Length");
    }

    [Fact]
    public async Task Reports_errors_with_lines()
    {
        var diagnostics = await ScriptServices.Shared.DiagnoseAsync("var a = Sqrt(2);\nAdd(Shape.Box(V(0, 0, 0), a, a, nope));");
        var error = Assert.Single(diagnostics, d => d.IsError);
        Assert.Equal(2, error.Line);
        Assert.Contains("nope", error.Message);
    }
}
