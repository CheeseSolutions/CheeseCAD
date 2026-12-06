#:project ../../src/CheeseCAD.Api/CheeseCAD.Api.csproj
// Parametric two-part enclosure for a PCB: a shelled base with screw standoffs and a
// USB cutout, plus a lid with a press-fit lip.
//
// Run:   dotnet run enclosure.cs
// Then:  open out/enclosure.3mf in a slicer, or re-export with other parameters:
//        dotnet run --project ../../src/CheeseCAD.Cli -- export out/enclosure.cheesecad -o big.3mf -p pcb_w=80mm
using CheeseCAD.Api;

var d = new Design();

// ---- Parameters (all show up in the app and can be overridden from the CLI)
var pcbW = d.Parameter("pcb_w", 50.Mm(), "PCB width (X)");
var pcbD = d.Parameter("pcb_d", 35.Mm(), "PCB depth (Y)");
var pcbT = d.Parameter("pcb_t", 1.6.Mm(), "PCB thickness");
var holeInset = d.Parameter("hole_inset", 3.5.Mm(), "Mounting hole distance from PCB edges");
var clearance = d.Parameter("clearance", 0.5.Mm(), "Gap between PCB and walls");
var wall = d.Parameter("wall", 2.Mm(), "Wall and floor thickness");
var innerH = d.Parameter("inner_h", 15.Mm(), "Inside height of the base");
var cornerR = d.Parameter("corner_r", 3.Mm(), "Outer corner radius");
var standoffH = d.Parameter("standoff_h", 4.Mm(), "PCB standoff height");
var standoffD = d.Parameter("standoff_d", 6.Mm(), "PCB standoff diameter");
var screwD = d.Parameter("screw_d", 2.2.Mm(), "Pilot hole for M2.5 self-tapping screws");
var usbW = d.Parameter("usb_w", 10.Mm(), "USB opening width");
var usbH = d.Parameter("usb_h", 5.Mm(), "USB opening height");
var lidT = d.Parameter("lid_t", 2.Mm(), "Lid thickness");
var lipH = d.Parameter("lip_h", 3.Mm(), "Lid lip depth");
var lipT = d.Parameter("lip_t", 1.2.Mm(), "Lid lip wall thickness");
var fitGap = d.Parameter("fit_gap", 0.2.Mm(), "Lip clearance for a press fit");

var innerW = d.Parameter("inner_w", pcbW + 2 * clearance);
var innerD = d.Parameter("inner_d", pcbD + 2 * clearance);
var outerW = d.Parameter("outer_w", innerW + 2 * wall);
var outerD = d.Parameter("outer_d", innerD + 2 * wall);
var outerH = d.Parameter("outer_h", innerH + wall);

// ---- Base: rounded box, hollowed out from the top, rounded bottom edges.
// (Fillet after the shell: a 1 mm round can't be offset 2 mm inwards.)
var outline = d.Sketch(Plane.XY, s => s.CenterRoundedRectangle(0, 0, outerW, outerD, cornerR));
var box = d.Extrude(outline, outerH);
d.Shell(box.EndFaces, wall);
d.Fillet(box.StartFaces.EdgesWith(box.SideFaces), 1);

// ---- Standoffs with screw holes, standing on the floor
var floorTop = d.OffsetPlane(Plane.XY, wall);
var hx = pcbW / 2 - holeInset;
var hy = pcbD / 2 - holeInset;
var holes = new[] { (hx, hy), (-hx, hy), (hx, -hy), (-hx, -hy) };

var standoffs = d.Sketch(floorTop, s =>
{
    foreach (var (x, y) in holes)
    {
        s.Circle(x, y, standoffD / 2);
    }
});
d.Extrude(standoffs, standoffH, Operation.Join, participants: box.Body);

var screwHoles = d.Sketch(floorTop, s =>
{
    foreach (var (x, y) in holes)
    {
        s.Circle(x, y, screwD / 2);
    }
});
d.Extrude(screwHoles, standoffH, Operation.Cut, participants: box.Body);

// ---- USB opening in the front wall (the XZ plane faces -Y)
var pcbTop = wall + standoffH + pcbT;
var usb = d.Sketch(Plane.XZ, s => s.CenterRoundedRectangle(0, pcbTop + usbH / 2, usbW, usbH, 1));
d.Extrude(usb, outerD, Operation.Cut, participants: box.Body);

// ---- Lid, modelled above the base: plate plus a hollow press-fit lip underneath
var lidPlane = d.OffsetPlane(Plane.XY, outerH + 10);
var lidOutline = d.Sketch(lidPlane, s => s.CenterRoundedRectangle(0, 0, outerW, outerD, cornerR));
var lid = d.Extrude(lidOutline, lidT);

var lipW = innerW - 2 * fitGap;
var lipD = innerD - 2 * fitGap;
var lipR = cornerR - wall - fitGap;
var lip = d.Sketch(lidPlane, s =>
{
    s.CenterRoundedRectangle(0, 0, lipW, lipD, lipR);
    s.CenterRoundedRectangle(0, 0, lipW - 2 * lipT, lipD - 2 * lipT, lipR / 2);
});
// Pick the ring between the two outlines, not the inner area.
d.Extrude(lip.ProfileAt(lipW / 2 - lipT / 2, 0), -lipH, Operation.Join, participants: lid.Body);

// ---- Build and write the results
Directory.CreateDirectory("out");
var result = d.Export("out/enclosure.3mf");
d.Export("out/enclosure.step");
d.Export("out/enclosure.stl");
d.Save("out/enclosure.cheesecad");

Console.WriteLine(result);
foreach (var f in result.Regen.Features)
{
    Console.WriteLine($"  {f.Name,-12} {f.State,-10} {f.Duration.TotalMilliseconds,7:F1} ms");
}
