# CheeseCAD

A free, local-first, parametric CAD for solid modelling, written in C#.

- Fusion-style feature timeline, with a **typed C# scripting API** that builds and
  edits the same timeline (with IDE autocomplete).
- Open CASCADE geometry kernel, FreeCAD's PlaneGCS sketch solver, Avalonia UI with
  its own fast OpenGL viewport.
- Open formats: STEP, STL, 3MF.

Status: early. M0 (foundations), M1 (headless parametric core, C# API, CLI), M2
(constraint sketcher core), M3 (viewer), M4 (interactive sketcher) and M5
(feature dialogs, timeline editing, measure) are done; see [the roadmap](docs/ROADMAP.md) and [the architecture](docs/ARCHITECTURE.md).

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
Parameters can be edited in place (undoable).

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

Solid features: **Solid ▸ Extrude (E), Revolve, Hole (Shift+H), Fillet
(Shift+F), Chamfer, Shell, Combine, Linear/Circular pattern, Mirror, Offset
plane**. Each opens a dialog that previews live:

| Action | Mouse / key |
|---|---|
| Pick profiles / edges / faces / bodies | click the field (it turns blue), then click in the view; Esc ends picking |
| Change a size | type a value or expression, or drag the blue arrow (Shift for fine steps) |
| Apply / cancel | Enter or OK (one undo step) / Esc or Cancel |
| Preselect | select edges, faces or bodies first, then start Fillet, Chamfer, Shell, Pattern… |

While a field picks, the timeline rolls back to just before the feature, so you
pick the feature's input. Holes go at the points of a sketch (sketch on the
face, place points, finish, then Hole) and offer printing presets: M2–M6
clearance, socket head counterbores, countersinks, heat-set inserts.

Timeline: double-click a feature to edit it (sketches open the sketcher), drag
it to reorder (refused if it would come before something it uses), drag the
amber marker to roll back (new features go in at the marker), right-click to
suppress, delete or roll. Failing features get a red ✖ (warnings ⚠); edit one to
see the error, and click its field to pick the reference again.

Inspect ▸ Measure (I): click one item for its size (area, length, diameter,
volume, bounding box), or two for distance, axis-to-axis distance and angle.

Select ▸ Faces/Edges/Vertices filters what can be picked; View ▸ Orthographic
switches the projection.

## Licence

CheeseCAD is licensed under the GNU Lesser General Public License v2.1 or later
(`LGPL-2.1-or-later`), see [LICENSE](LICENSE). The vendored PlaneGCS solver in
`native/third_party/planegcs` is also LGPL-2.1-or-later (from FreeCAD).
