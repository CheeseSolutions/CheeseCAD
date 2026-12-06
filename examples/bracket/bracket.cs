#:project ../../src/CheeseCAD.Api/CheeseCAD.Api.csproj
// An L-shaped wall bracket, sketched the way you would in Fusion: draw the outline
// roughly, then constraints and dimensions (bound to parameters) make it exact.
//
// Run:   dotnet run bracket.cs
using CheeseCAD.Api;

var d = new Design();
var length = d.Parameter("length", 40.Mm(), "Leg length");
var height = d.Parameter("height", 30.Mm(), "Upright height");
var thickness = d.Parameter("thickness", 4.Mm());
var width = d.Parameter("width", 20.Mm(), "Extrusion width");
var hole = d.Parameter("hole_d", 4.5.Mm(), "Screw clearance hole");

// Side profile on the XZ plane. The numbers are only a rough starting shape.
SketchLineRef legTop = null!, upInner = null!;
var profile = d.Sketch(Plane.XZ, s =>
{
    var l = s.Polygon((0, 0), (38, 1), (39, 5), (5, 4), (4, 29), (-1, 31));
    var (bottom, legEnd, upTop, back) = (l[0], l[1], l[4], l[5]);
    (legTop, upInner) = (l[2], l[3]);

    s.Coincident(bottom.Start, s.Origin);
    s.Horizontal(bottom);
    s.Vertical(legEnd);
    s.Horizontal(legTop);
    s.Vertical(upInner);
    s.Horizontal(upTop);
    s.Vertical(back);

    s.Length(bottom, length);
    s.Length(back, height);
    s.Length(legEnd, thickness);
    s.Equal(upTop, legEnd);
});

var bracket = d.Extrude(profile, width, symmetric: true);

// Screw holes: one through each leg, centred and dimensioned from the sketch origin.
var holes = d.Sketch(Plane.XY, s =>
{
    var c = s.Circle(25, 1, 2);
    s.Diameter(c, hole);
    s.HorizontalDistance(s.Origin, c.Center, length - 12);
    s.PointOn(c.Center, s.XAxis);
});
d.ExtrudeThroughAll(holes, bothSides: true);

var wallHoles = d.Sketch(Plane.YZ, s =>
{
    var c = s.Circle(1, 20, 2);
    s.Diameter(c, hole);
    s.VerticalDistance(s.Origin, c.Center, height - 10);
    s.PointOn(c.Center, s.YAxis);
});
d.ExtrudeThroughAll(wallHoles, bothSides: true);

// Round the inside corner, selected by the two sketch lines that made its faces.
d.Fillet(bracket.SideFacesOf(legTop).EdgesWith(bracket.SideFacesOf(upInner)), 3);

Directory.CreateDirectory("out");
var result = d.Export("out/bracket.3mf");
d.Save("out/bracket.cheesecad");
Console.WriteLine(result);
Console.WriteLine($"Profile sketch: {result.SketchStatus(profile).DegreesOfFreedom} degrees of freedom left");
