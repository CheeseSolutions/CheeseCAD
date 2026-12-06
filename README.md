# CheeseCAD

A free, local-first, parametric CAD for solid modelling, written in C#.

- Fusion-style feature timeline, with a **typed C# scripting API** that builds and
  edits the same timeline (with IDE autocomplete).
- Open CASCADE geometry kernel, FreeCAD's PlaneGCS sketch solver, Avalonia UI with
  its own fast OpenGL viewport.
- Open formats: STEP, STL, 3MF.

Status: early. M0 (foundations), M1 (headless parametric core, C# API, CLI), M2
(constraint sketcher core), M3 (viewer), M4 (interactive sketcher), M5
(feature dialogs, timeline editing, measure) and most of M6 (STEP import, export
dialog, script features with an in-app editor, autosave, packaging) are done; see [the roadmap](docs/ROADMAP.md) and [the architecture](docs/ARCHITECTURE.md).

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
dotnet run --project src/CheeseCAD.App -- examples/pcb-enclosure/out/enclosure.cheesecad
dotnet run --project src/CheeseCAD.Cli -- help
```

The native shims (`native/build/lib/*.so`) must be built before the .NET projects;
the build copies them next to every assembly that needs them.

## Building (Windows)

Needs Visual Studio 2022 or newer (or its Build Tools) with the *Desktop development
with C++* workload, which brings MSVC, CMake and vcpkg, plus the .NET 10 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File native/build.ps1

dotnet build
dotnet test
dotnet run --project src/CheeseCAD.App
```

`native/build.ps1` finds Visual Studio's CMake and vcpkg (or uses `VCPKG_ROOT`), builds
OCCT, Eigen and Boost from [native/vcpkg.json](native/vcpkg.json) on the first run
(this takes a while; later runs reuse vcpkg's binary cache), and links them statically
into `native/build/lib/cheese_occt.dll` and `cheese_gcs.dll`. Settings live in
`%APPDATA%\CheeseCAD`, crash-recovery files in `%LOCALAPPDATA%\CheeseCAD\recovery`.

The app opens `.cheesecad` files (command line or File ▸ Open), shows the model with its
parameters, sketches and timeline, and reloads the file when a script rewrites it.
Parameters can be edited in place (undoable).

Commands are on the ribbon (SOLID, SKETCH while editing a sketch, INSPECT), in the
menus, and on right click in the viewport.

Viewport:

| Action | Mouse / key |
|---|---|
| Select face / edge / vertex | left click (Ctrl/Shift adds), Esc clears |
| Orbit | middle drag |
| Pan | right drag, or Shift + middle drag |
| Commands for what's under the cursor | right click (without dragging) |
| Zoom at cursor | wheel |
| Fit all | double middle click, or F |
| Home / standard views | view cube, H, 1–6 (front, back, left, right, top, bottom) |

Settings ▸ Mouse switches to Fusion 360's buttons (middle drag pans, Shift + middle orbits).

The pointer shows what a click does: a crosshair while drawing, a hand while
picking (dimension, constraints, trim, feature fields, measure), the arrow to select.

Sketching: **Sketch** (S) shows the origin planes at the origin; click one of
them or a planar face of the model (or select a face first, then Sketch).
Double-click a sketch in the browser or timeline to edit it.

| Action | Mouse / key |
|---|---|
| Line chain / rectangle / centre rectangle / circle / arc / point (the ribbon groups variants under ▾) | L / R / Shift+R / C / A / P |
| 3-point arc, tangent arc (from a line/arc end) | Shift+A, toolbar |
| Regular polygon (inscribed or circumscribed): centre, then a corner / the middle of a side; type sides and diameter | toolbar ▸ Polygon ▾ |
| Type sizes while drawing (line length/angle, rectangle width/height, circle diameter, arc radius): typed ones are fixed and become dimensions, the cursor sets the rest | type in the box by the preview; Tab next box, Enter place |
| Fillet a corner of two lines (then type the radius) | Shift+F |
| Trim the piece between intersections / extend a line | T / E |
| Offset the selection (chains stay joined; one parameter drives it) | O, then type the distance |
| Mirror: click the geometry, Enter, click the mirror line (or with geometry + a construction line/axis selected: at once) | M |
| Project model edges/vertices (fixed) | toolbar ▸ Project, click edges, Esc ends |
| End the line chain / leave the tool (back to selecting), then clear the selection | Enter / Esc, Esc |
| Select, add to selection | click, Ctrl/Shift + click |
| Box select (window ➜ / crossing ⬅) | drag on empty space left-to-right / right-to-left |
| Next of several items under the cursor (when not drawing) | Tab, or hold the button still for a list |
| Lasso instead of box | toolbar ▸ Lasso |
| Move geometry (solver keeps constraints) | drag a point or curve |
| Dimension: click a line, circle, arc, or two items, then click where the label goes, then type the value (plain numbers are mm) | D (with a fitting selection: at once); double-click a dimension to edit it, drag its label to move it |
| Construction toggle, delete | X, Del |
| Constraints | ribbon (coincident, H, V, parallel, ⊥, tangent, equal, concentric, midpoint, symmetric, fix): applied to a fitting selection, otherwise click the items one by one; Esc ends |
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
| Pick profiles / edges / faces / bodies | click the field (it turns blue), then click in the view; Esc ends picking. Extrude and revolve start picking profiles, showing the result see-through over them |
| Change a size | type a value or expression, or drag the blue arrow (Shift for fine steps) |
| Apply / cancel | Enter or OK (one undo step) / Esc or Cancel |
| Preselect | select edges, faces or bodies first, then start Fillet, Chamfer, Shell, Pattern… |

While a field picks, the timeline rolls back to just before the feature, so you
pick the feature's input; that input is drawn see-through over the result (fillet,
chamfer, shell, hole, pattern, mirror…), so you see the effect while clicking. Plane and axis fields (offset plane, mirror,
revolve, pattern) show the origin planes or axes, construction planes and
sketch lines to click, besides faces and edges of the model. Holes: click a
planar face where each hole goes (click a spot again to remove it); the spots
become a sketch you can edit later to dimension them, or use the points of an
existing sketch. Holes offer printing presets: M2–M6
clearance, socket head counterbores, countersinks, heat-set inserts.

Timeline: double-click a feature to edit it (sketches open the sketcher), drag
it to reorder (refused if it would come before something it uses), drag the
amber marker to roll back (new features go in at the marker), right-click to
suppress, delete or roll. Failing features get a red ✖ (warnings ⚠); edit one to
see the error, and click its field to pick the reference again.

Inspect ▸ Measure (I): click one item for its size (area, length, diameter,
volume, bounding box), or two for distance, axis-to-axis distance and angle.
The measurements are drawn in the view too (distance line with its X/Y/Z legs,
diameters, the bounding box).

Browser: the checkboxes show or hide bodies and sketches (sketches a feature uses
start hidden); double-click a body or right-click either to rename it.

Select ▸ Faces/Edges/Vertices filters what can be picked; View ▸ Orthographic
switches the projection.

File ▸ Import (Ctrl+I) adds a STEP/BREP file as a base feature (one body per
solid, movable, stored inside the `.cheesecad`). File ▸ Export picks STL, 3MF, STEP
or BREP, the mesh quality, which bodies, and one file or one per body, then
reports triangle counts and whether each mesh is watertight.

**Script features** (Solid ▸ Script): C# code in the timeline that builds shapes
with the kernel and `Add`s them as new bodies or as a tool to join, cut or
intersect. Inputs declared in code (`Length("size", 10)`, `Angle`, `Count`,
`Number`) appear in the feature dialog, where they take expressions such as
`wall * 2`. The editor highlights C#, completes with documentation (Ctrl+Space,
or after `.`), underlines errors as you type, and runs on Ctrl+Enter.

```csharp
var count = Count("slots", 5);
var width = Length("width", 3);
for (var i = 0; i < count; i++)
    Add(Shape.Box(V(i * 2 * width, 10, -1), width, 20, 10));
```

Scripts are C# and can do anything you can, so scripts in a design you open run
only after you allow them (remembered per script in your settings; the CLI needs
`--trust-scripts`). Code you write in the editor is trusted.

Autosave writes a recovery copy every minute (Settings) to
`~/.local/share/cheesecad/recovery`; after a crash the next start offers it.
Settings live in `~/.config/cheesecad/settings.json`; Help ▸ Keyboard shortcuts
(F1) lists the keys, and `"shortcuts": { "Extrude": "Ctrl+E" }` in the settings
file rebinds them.

## Packages

- AppImage: `packaging/appimage/build-appimage.sh` builds a self-contained AppDir
  (with OCCT and TBB) in `artifacts/appimage`, and packs it if `appimagetool` is
  on PATH. `CheeseCAD-x86_64.AppImage cli info part.cheesecad` runs the CLI.
- Flatpak: `packaging/flatpak/` (manifest written, not yet built; see its README).

## Licence

CheeseCAD is licensed under the GNU General Public License v3.0 or later
(`GPL-3.0-or-later`), see [LICENSE](LICENSE). Versions before 2026-12-06 were
LGPL-2.1-or-later. The vendored PlaneGCS solver in `native/third_party/planegcs`
stays LGPL-2.1-or-later (from FreeCAD). Bundled third-party components and their
licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
