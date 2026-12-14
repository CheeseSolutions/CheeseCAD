using Avalonia.Controls;

namespace CheeseCAD.App.Tests;

public sealed class RibbonTests
{
    private static void AssertShown(Control control, bool shown) =>
        Assert.Equal((shown ? 1.0 : 0.0, shown), (control.Opacity, control.IsHitTestVisible));

    [Fact]
    public void Tabs_added_after_the_shown_one_start_hidden()
    {
        // The ribbon shows SOLID as soon as it's added; INSPECT, added later, drew (and took clicks) on top of it.
        var stack = new Ribbon.TabDeck();
        var (solid, inspect) = (new Panel(), new Panel());
        stack.Add(solid);
        stack.Show(solid);
        stack.Add(inspect);
        AssertShown(solid, true);
        AssertShown(inspect, false);

        stack.Show(inspect);
        AssertShown(solid, false);
        AssertShown(inspect, true);
    }

    [Fact]
    public void Replaced_content_of_a_hidden_tab_stays_hidden()
    {
        var stack = new Ribbon.TabDeck();
        var (solid, sketch, newSketch) = (new Panel(), new Panel(), new Panel());
        stack.Add(solid);
        stack.Add(sketch);
        stack.Show(solid);
        stack.Replace(sketch, newSketch);
        AssertShown(newSketch, false);
        AssertShown(solid, true);
    }
}
