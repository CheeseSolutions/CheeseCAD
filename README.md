# CheeseCAD

A free, local-first, parametric CAD for solid modelling, written in C#.

- Fusion-style feature timeline, with a **typed C# scripting API** that builds and
  edits the same timeline (with IDE autocomplete).
- Open CASCADE geometry kernel, FreeCAD's PlaneGCS sketch solver, Avalonia UI with
  its own fast OpenGL viewport.
- Open formats: STEP, STL, 3MF.

Status: early. M0 (foundations), M1 (headless parametric core, C# API, CLI) and M2
(constraint sketcher core) are done; see [the roadmap](docs/ROADMAP.md) and [the architecture](docs/ARCHITECTURE.md).

```csharp
#:project ../../src/CheeseCAD.Api/CheeseCAD.Api.csproj
using CheeseCAD.Api;

var d = new Design();
var size = d.Parameter("size", 20.Mm());
var block = d.Extrude(d.Sketch(Plane.XY, s => s.CenterRoundedRectangle(0, 0, size, size, 3)), size / 2);
d.Shell(block.EndFaces, 2);
d.Export("box.3mf");
```

Sketches can also be drawn roughly and made exact with constraints, Fusion style:

```csharp
var profile = d.Sketch(Plane.XZ, s =>
{
    var l = s.Polygon((0, 0), (38, 1), (39, 5), (5, 4), (4, 29), (-1, 31));
    s.Coincident(l[0].Start, s.Origin);
    s.Horizontal(l[0]);
    s.Length(l[0], length);        // bound to a parameter
    // ...
});
```

See [examples/](examples/) for a complete parametric PCB enclosure and a constrained
bracket.

## Building (Fedora)

```sh
sudo dnf install opencascade-devel eigen3-devel boost-devel cmake gcc-c++ dotnet-sdk-10.0

cmake -S native -B native/build
cmake --build native/build -j$(nproc)

dotnet build
dotnet test
dotnet run --project src/CheeseCAD.App -- examples/pcb-enclosure/out/enclosure.cheese
dotnet run --project src/CheeseCAD.Cli -- help
```

The native shims (`native/build/lib/*.so`) must be built before the .NET projects;
the build copies them next to every assembly that needs them.

The app currently shows a design passed on the command line and reloads it when the
file changes (the full modelling UI comes in M3–M5).

Viewport (Fusion-like): middle-drag pans, Shift+middle-drag or right-drag orbits,
wheel zooms. The left button is reserved for selection.

## Licence

CheeseCAD is licensed under the GNU Lesser General Public License v2.1 or later
(`LGPL-2.1-or-later`), see [LICENSE](LICENSE). The vendored PlaneGCS solver in
`native/third_party/planegcs` is also LGPL-2.1-or-later (from FreeCAD).
