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

The app opens `.cheese` files (command line or File ▸ Open), shows the model with its
parameters, sketches and timeline, and reloads the file when a script rewrites it.
Parameters can be edited in place (undoable); modelling tools come with M4–M5.

Viewport (Fusion-like):

| Action | Mouse / key |
|---|---|
| Select face / edge / vertex | left click (Ctrl/Shift adds), Esc clears |
| Pan | middle drag |
| Orbit | right drag, or Shift + middle drag |
| Zoom at cursor | wheel |
| Fit all | double middle click, or F |
| Home / standard views | view cube, H, 1–6 (front, back, left, right, top, bottom) |

Sketching: **Sketch ▸ New sketch on XY/XZ/YZ** or **on selected face**, or
double-click a sketch in the browser or timeline to edit it.

| Action | Mouse / key |
|---|---|
| Line chain / rectangle / centre rectangle / circle / arc / point | L / R / Shift+R / C / A / P |
| 3-point arc, tangent arc (from a line/arc end) | Shift+A, toolbar |
| Fillet a corner of two lines (then type the radius) | Shift+F |
| Trim the piece between intersections / extend a line | T / E |
| Offset the selection (chains stay joined; one parameter drives it) | O, then type the distance |
| Mirror about the selected axis or construction line | M |
| Project model edges/vertices (fixed) | toolbar ▸ Project, click edges, Esc ends |
| End the line chain, cancel the tool, clear the selection | Enter, Esc (repeatedly) |
| Select, add to selection | click, Ctrl/Shift + click |
| Box select (window ➜ / crossing ⬅) | drag on empty space left-to-right / right-to-left |
| Next of several items under the cursor | Tab, or hold the button still for a list |
| Lasso instead of box | toolbar ▸ Lasso |
| Move geometry (solver keeps constraints) | drag a point or curve |
| Dimension the selection, then type a value or expression | D; double-click a dimension to edit it |
| Construction toggle, delete | X, Del |
| Constraints | toolbar (coincident, H, V, parallel, ⊥, tangent, equal, concentric, midpoint, symmetric, fix) |
| Finish sketch | toolbar, or Ctrl+Enter |

Colours: blue geometry can still move, white is fully constrained, orange dashed
is construction. Drawing infers coincidence (snapping to points), point-on-curve
and horizontal/vertical; a change that would over-constrain the sketch is refused
with a message.

Select ▸ Faces/Edges/Vertices filters what can be picked; View ▸ Orthographic
switches the projection.

## Licence

CheeseCAD is licensed under the GNU Lesser General Public License v2.1 or later
(`LGPL-2.1-or-later`), see [LICENSE](LICENSE). The vendored PlaneGCS solver in
`native/third_party/planegcs` is also LGPL-2.1-or-later (from FreeCAD).
