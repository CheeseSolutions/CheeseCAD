# CheeseCAD examples

Designs written as C# scripts against `CheeseCAD.Api`. Each one is a .NET 10
single-file app; build the native libraries once first (see the main README):

```sh
cd examples/pcb-enclosure
dotnet run enclosure.cs          # writes out/enclosure.{3mf,step,stl,cheese}
```

Look at the result, with live reload whenever the script is re-run:

```sh
dotnet run --project ../../src/CheeseCAD.App -- out/enclosure.cheese
```

Change parameters without touching the script:

```sh
dotnet run --project ../../src/CheeseCAD.Cli -- info out/enclosure.cheese -p pcb_w=80mm
dotnet run --project ../../src/CheeseCAD.Cli -- export out/enclosure.cheese -o big.3mf -p pcb_w=80mm
```

## Editor support

The `#:project` line at the top of a script gives editors that understand .NET 10
file-based apps (VS Code with C# Dev Kit, recent Rider) full autocomplete and
documentation for the API. If yours doesn't, make a normal console project instead:

```sh
dotnet new console -n MyPart
dotnet add MyPart reference path/to/CheeseCAD/src/CheeseCAD.Api/CheeseCAD.Api.csproj
```

## Writing a design

```csharp
var d = new Design();
var size = d.Parameter("size", 20.Mm());              // shows up in the app/CLI
var sketch = d.Sketch(Plane.XY, s => s.CenterRoundedRectangle(0, 0, size, size, 3));
var block = d.Extrude(sketch, size / 2);              // expressions stay parametric
d.Shell(block.EndFaces, 2);                           // open the top, 2 mm walls
var holes = d.Sketch(block.StartFaces, s => s.Circle(0, 0, 2));
d.ExtrudeThroughAll(holes);                           // cut through everything
d.Fillet(block.StartFaces.EdgesWith(block.SideFaces), 1);
d.Export("part.3mf");
```

Faces and edges are selected by *what made them* (`block.EndFaces`,
`block.SideFacesOf(line)`, `fillet.Faces`) plus geometric filters (`.Top`,
`.FacingUp`, `.Vertical`, `.Circles`), never by index, so selections keep working
when parameters change.
