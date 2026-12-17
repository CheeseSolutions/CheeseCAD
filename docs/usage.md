# Using CheeseCAD

The app opens `.cheesecad` files (command line or File ▸ Open), shows the model with its
parameters, sketches and timeline, and reloads the file when a script rewrites it.
Parameters can be edited in place (undoable). Double-click a parameter's name (or right-click ▸
Rename) to rename it: every expression in the design that uses it follows, but scripts and
`cheesecad set` command lines that name it don't. Right-click ▸ Delete removes a parameter
nothing uses; otherwise it says what still does. Drag a name (or right-click ▸ Move up / Move down)
to reorder; the order doesn't affect the values.

While typing an expression (here, in a feature's dialog or for a sketch size), matching parameters
are listed under the box: Up/Down chooses, Tab, Enter or a click fills one in, Ctrl+Space lists
them all. Here, Enter applies the expression and Esc cancels it. One that doesn't work keeps the
old value and is marked ⚠ until you correct or cancel it.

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
| Dimension: click a line, circle, arc, or two items, then click where the label goes, then type the value (plain numbers are mm). Two concentric circles or arcs get the gap between them (a wall's thickness), two others the distance between their centres; two parallel lines the distance between them, two other lines the angle | D (with a fitting selection: at once); double-click a dimension to edit it, drag its label to move it |
| Construction toggle, delete | X, Del |
| Constraints | ribbon (coincident, H, V, parallel, ⊥, tangent, equal, concentric, midpoint, symmetric, fix): applied to a fitting selection, otherwise click the items one by one; Esc ends. Symmetric takes two points and a line (or a centre point), or three lines: two mirror each other about the third, with their end points free to slide |
| Finish sketch | toolbar, or Ctrl+Enter |

Colours: blue geometry can still move, white is fully constrained, orange dashed
is construction. Drawing infers coincidence (snapping to points), point-on-curve
(curves and the X/Y axes; where two of them cross, a ringed cross shows and the
point goes on both) and horizontal/vertical; a change that would over-constrain the sketch is refused
with a message. A redundant constraint (one the others already imply) is framed in orange
and named in the status line, e.g. `distance treeInner (c64)`: delete it.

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

Join, cut and intersect apply to the bodies the new shape touches, leaving out those hidden while you create
it. The choice is saved with the feature: showing or hiding a body later doesn't change the model. **Bodies**
in the dialog shows it; click it, then click bodies to choose them yourself, or ✕ for the visible ones again.

Browser: the eye shows or hides bodies and sketches (sketches a feature uses start
hidden; hidden items are dimmed); double-click a name (or right-click ▸ Rename) to rename it,
and double-click a sketch's icon (or right-click ▸ Edit, or double-click it in the timeline) to edit it.
After a sketch's name, faint, its status: the degrees of freedom left, or ✓ when fully
constrained.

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

Autosave writes a recovery copy every minute (Settings) to `recovery` in the data folder; after a crash the next
start offers it. The window reopens with the size, position and maximized state it was closed with. Settings live in
`settings.json` in the config folder; Help ▸ Keyboard shortcuts (F1) lists the keys,
and `"shortcuts": { "Extrude": "Ctrl+E" }` in the settings file rebinds them. A log of each day is in `logs`.

| | Config (settings) | Data (recovery, logs) |
|---|---|---|
| Linux | `~/.config/CheeseHub/CheeseCAD` | `~/.local/share/CheeseHub/CheeseCAD` |
| Windows | `%APPDATA%\CheeseHub\CheeseCAD` | `%LOCALAPPDATA%\CheeseHub\CheeseCAD` |
| macOS | `~/Library/Application Support/CheeseHub/CheeseCAD` | `…/CheeseCAD/Data` (logs: `~/Library/Logs/CheeseHub/CheeseCAD`) |

`XDG_CONFIG_HOME` and `XDG_DATA_HOME` are followed. `CHEESECAD_HOME=<folder>` puts everything in
`<folder>/config`, `<folder>/data` and `<folder>/cache` (for tests). CheeseCAD 0.1's settings
(`~/.config/cheesecad`, `%APPDATA%\CheeseCAD`) and recovery files are moved there at the first start.

## Updates

The AppImage and the Windows and macOS installs update themselves. At start (Settings ▸ Check for updates at start),
from Help ▸ Check for updates and from Settings ▸ **Check now**, CheeseCAD looks for a newer release on GitHub; a bar
above the status bar then offers **When I quit** (download now, install when CheeseCAD quits), **Restart now** (it asks
to save unsaved work first; Cancel keeps working), **Skip** (not offered at start again) or × (ask again next start).
The first start of the new version shows **What's new**, its release notes. A nightly install updates to newer nightlies; a regular install
never gets a nightly. Settings ▸ **Nightly builds** switches an installed copy either way from the next start; going
back to regular releases waits for a release newer than the nightly. The `.deb`,
`.rpm` and tar.gz are updated like any other package.

To try an update before publishing it, point a copy at a folder of `dotnet cheese package` output:
`CHEESECAD_UPDATE_SOURCE=<folder>/releases ./CheeseCAD-linux-x64.AppImage`.

## Scripting a design

A design can be written as a C# file that uses `CheeseCAD.Api`; run it with
`dotnet run script.cs`. It builds the same timeline the app edits.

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

See [examples/](../examples/) for a complete parametric PCB enclosure and a
constrained bracket.

## Command line

`cheesecad` with no arguments or a design opens the app. `cheesecad info`,
`cheesecad export` and `cheesecad set` inspect, re-parameterise and export designs
without the app; `cheesecad help` lists the options.
