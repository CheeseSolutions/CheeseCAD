# CheeseCAD roadmap

Goal of this roadmap: a testable, usable CAD for simple solid work (v0.1), which we
then iterate on. Each milestone ends with a concrete "done when" scenario plus
automated tests.

## M0 — Foundations and risk spikes ✅ (2026-12-03; CI workflow written, not yet run)

Prove the three risky integrations end to end.

- Repo skeleton, solution, shared build settings, CI, architecture docs and ADRs.
- CMake builds both native shims; managed code loads them.
- Spike 1 (kernel): from C#, box minus cylinder, fillet edges, check volume,
  export STEP and STL.
- Spike 2 (solver): from C#, PlaneGCS solves a constrained rectangle.
- Spike 3 (viewport): Avalonia window on Wayland with a GL viewport rendering an
  OCCT-tessellated shape, orbit camera.

**Done when:** all three run on Fedora and in CI.

## M1 — Headless parametric core and API v0 ✅ (2026-12-03)

- Document, components, parameters/expressions with units, timeline, cached
  regeneration, command/undo stack, JSON save/load.
- Features: sketch (fixed geometry for now), extrude (new/join/cut/intersect;
  distance/symmetric/through all), revolve, fillet, chamfer, shell, boolean,
  offset construction plane.
- Region detection: sketch curves to closed faces with holes.
- `CheeseCAD.Api` v0 and `CheeseCAD.Cli` (`cheese run enclosure.csx -o out.stl`).

**Done when:** a parametric PCB enclosure (base and lid, screw bosses, cutouts) is
written as a C# script in an IDE with autocomplete and exported to STEP/STL/3MF
files that slice correctly.

Result: `examples/pcb-enclosure/enclosure.cs` (16 features, rebuilds in ~120 ms);
OrcaSlicer reads both bodies of the 3MF as manifold with matching volumes.
Scripts are .NET 10 file-based apps (`dotnet run script.cs` with `#:project`), so
the CLI doesn't need to host Roslyn yet; in-app scripting (Roslyn) stays in M6.
Not done yet: cached BREP results inside `.cheesecad` (regeneration is fast enough so
far), STEP export with per-body names.

## M2 — Constraint sketcher core (headless) ✅ (2026-12-03)

- Constraints: coincident, horizontal/vertical, parallel, perpendicular, tangent,
  equal, midpoint, symmetric, point-on-curve, fix, distance/dx/dy,
  radius/diameter, angle. Construction geometry.
- Degrees-of-freedom count; over-constrained/conflicting constraint reporting;
  drag-solve API.
- Dimensions bound to parameters; stable sketch entity ids feed topological naming.

Result: all of the above, plus concentric and sketch points; `examples/bracket` is a
rough outline made exact by constraints and parameter-bound dimensions (0 DOF), and
`cheesecad info` reports each sketch's freedom. Decisions in ADR 0007. Not yet: per-entity
constrained/unconstrained status (needed for M4 colouring), driven (reference)
dimensions.

## M3 — Viewer application shell ✅ (2026-12-03)

- Docked panels: viewport, browser tree, timeline strip, properties, parameters.
- Renderer: shaded, edges, silhouettes, per-body GPU buffers, background
  re-tessellation, view cube and standard views, Fusion-like mouse scheme
  (configurable).
- GPU ID-buffer picking for faces/edges/vertices with hover highlight and
  selection filters.
- Open/save `.cheesecad`; auto-reload when an external script changes (live code-CAD
  loop).

Result: browser (bodies with visibility, sketches with DOF, planes), editable and
undoable parameter table, selection properties with topological names and quick
measurements, timeline strip (status colours, suppress/delete), view cube and
standard views, perspective/orthographic, grid, ID-buffer picking with vertex > edge
> face priority, Fusion-like mouse. Rebuilds and tessellation run on worker threads;
unchanged bodies keep their GPU buffers. Deviations: panels use a fixed layout with
splitters instead of Dock.Avalonia (real docking when there are more panels to
arrange), the mouse scheme isn't configurable yet, and the selection is cleared on
rebuilds that change topology (re-resolving it by face names comes with M5).

## M4 — Interactive sketcher ✅ (2026-12-03)

- Sketch on origin planes or planar faces. Tools: line/polyline, rectangle,
  circle, arcs, tangent arc, fillet, trim/extend, offset, mirror, construction
  toggle, project edge.
- Constraint tools, auto-constraints while drawing, inline dimension entry
  (value or parameter expression), live drag with the solver.
- **Overlapping selection done right:** ranked picking (vertices > edges >
  regions), Tab/scroll to cycle candidates under the cursor, long-press
  disambiguation list with hover preview, box/lasso selection.
- Colour status for under/fully/over-constrained geometry.

Progress (2026-12-03): sketching on origin planes and planar faces; line chain,
two-point and centre rectangle, circle, centre arc, point; construction toggle;
inferred coincident/point-on/horizontal/vertical; constraint toolbar; inline
dimensions with expressions; pinned live drag; ranked picking with Tab cycling;
window/crossing box select; free/fixed colouring; over-constraining and
collapsing changes refused. The editor (`SketchEditor`) is UI-independent and
unit-tested. Then: 3-point and tangent arcs, fillet (with radius dimension),
trim (shorten/split/circle to arc/delete) and extend, offset of chains driven by
one parameter, mirror with symmetric constraints, project of model edges and
vertices (fixed, not associative yet), long-press disambiguation list, lasso.

Deferred to a UX pass: Esc behaviour, command-first constraint tools (pick the
constraint, then the items), icons, glyph clutter.

## M5 — Interactive features and timeline editing ✅ (2026-12-03)

- Feature dialogs with live preview and on-canvas drag handles: extrude, revolve,
  fillet, chamfer, shell, hole (simple/counterbore/countersink, M-size presets),
  boolean, offset plane, linear/circular pattern, mirror.
- Timeline: roll-back marker, edit past features, suppress, reorder, error badges,
  reference repair UI.
- Measure tool (distance, angle, area, bounding box).

Progress (2026-12-03): new features Hole (at sketch points; presets for
clearance, counterbore, countersink and heat-set inserts), Pattern (linear,
circular; joined or new bodies) and Mirror, also in the scripting API. Dialogs
edit the document without undo steps and rebuild live; OK commits everything as
one undo step, Cancel reverts. Picks become named references (`PickQueries`:
face names, narrowed by position when names repeat, edges as "between two
faces"), so they survive upstream edits. While a selection field is active the
timeline rolls back to the feature's input; sketch profiles are shown as
pickable surfaces. Drag handles for extrude distance, plane offset, hole depth
and pattern spacing. Timeline marker (persisted, new features insert there),
drag to reorder with dependency checks, error/warning badges, repair by
re-picking in the edit dialog. Measure (one or two picks) in the model layer,
used by the Measure tool and the selection panel.

Not yet: handles for angles and radii; placing holes by clicking a face (they
use sketch points); picking sketch lines in the view as axes (offered in the
axis list instead); the edit dialog shows a broken reference only once picking
starts.

## M6 — v0.1: usable for simple solid work

- STEP import; STL/3MF export dialog (tolerance, per body) with print-friendly
  defaults.
- In-app script editor with Roslyn completion and diagnostics; script feature in
  the timeline.
- Autosave/crash recovery, settings, shortcuts, Flatpak/AppImage build.
- Dogfooding: re-model real Fusion parts, including one that needed workarounds.

Progress (2026-12-03): Import feature (STEP/BREP stored in the document as a
content-addressed attachment; one body per solid; offset). Export dialog and
`ExportOptions` (format, draft/normal/fine, bodies, one file per body;
watertightness report), also in the CLI (`--quality`). Script feature: C# via
Roslyn (`CheeseCAD.Scripting`, compiled once per code version), inputs found in
the code and set from the dialog with expressions (kept in the regeneration cache
key), errors with line numbers; trust by SHA-256 of the code (prompt on open,
remembered in settings; `--trust-scripts`; the API trusts what it adds). Editor
on AvaloniaEdit with Roslyn completion, docs and live diagnostics. Settings,
recent files, shortcut overrides, autosave and crash recovery, save prompts.
AppImage script (AppDir tested; packing needs appimagetool), Flatpak manifest
(not built yet).

Not yet: dogfooding with real parts; Flatpak build; a window icon at runtime (the
desktop file provides it once installed).

## After v0.1 (unplanned backlog)

Assembly workspace (components, joints, motion), Manufacture workspace (print
setup, CAM toolpaths), sweep/loft, sketch splines, configurations/variants, sheet
metal, 2D drawings, Windows/macOS builds, Vulkan renderer, plugin system, section
views, appearances/rendering.
