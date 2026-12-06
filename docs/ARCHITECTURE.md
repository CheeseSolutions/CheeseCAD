# CheeseCAD architecture

CheeseCAD is a free, local-first, parametric CAD written in C#. It starts as a
Fusion-style part modeller for solids (3D-printed parts, PCB enclosures), but the
architecture is built so assembly, manufacturing (CAM / print setup), drawings and
simulation can be added as workspaces without rewriting the core.

## Technology stack

| Concern | Choice | Decision record |
|---|---|---|
| Host language/runtime | .NET 10 (LTS), C# | [ADR-0001](adr/0001-dotnet-host.md) |
| B-rep geometry kernel | Open CASCADE Technology (OCCT) 7.9.x | [ADR-0002](adr/0002-occt-kernel.md) |
| Kernel interop | Own thin C ABI shim (`native/cheese_occt`) + `[LibraryImport]` | [ADR-0002](adr/0002-occt-kernel.md) |
| 2D sketch constraint solver | FreeCAD's PlaneGCS (`native/cheese_gcs`) | [ADR-0003](adr/0003-planegcs-solver.md) |
| UI toolkit | Avalonia 12 | [ADR-0004](adr/0004-avalonia-own-renderer.md) |
| Viewport | Own OpenGL renderer (Silk.NET bindings) inside an Avalonia control | [ADR-0004](adr/0004-avalonia-own-renderer.md) |
| Scripting | Roslyn; the public `CheeseCAD.Api` assembly | [ADR-0005](adr/0005-model-timeline-and-scripting.md) |
| Licensing | GPL-3.0-or-later; GPL-compatible dependencies only | [ADR-0006](adr/0006-licensing.md) |

## Repository layout

```
native/                 CMake project building the native shims
  cheese_occt/          C ABI over OCCT (opaque handles, no C++ exceptions cross the boundary)
  cheese_gcs/           C ABI over PlaneGCS (vendored sources + Eigen)
src/
  CheeseCAD.Kernel/     P/Invoke + safe managed geometry types (Shape, Mesh, ...)
  CheeseCAD.Sketch/     Sketch entities, constraints, solver bridge, profile detection
  CheeseCAD.Model/      Document, components, parameters, timeline, features, regeneration, undo
  CheeseCAD.Api/        Public, stable, typed scripting facade
  CheeseCAD.Rendering/  GL renderer (faces, screen-space edges, CPU silhouettes),
                        orbit camera, ID-buffer picking
  CheeseCAD.App/        Avalonia application shell and workspaces
  CheeseCAD.Cli/        Headless: run scripts, regenerate documents, export
tests/                  One test project per library
docs/                   This file, the roadmap and decision records
```

Dependency direction (no cycles, UI never referenced by the model):

```
Kernel  <-  Sketch  <-  Model  <-  Api  <-  Cli
                          ^         ^
                          |         |
                     Rendering <- App
```

## Core design rules

1. **The model is UI-agnostic.** The UI and scripts both change a document only
   through commands. This gives undo/redo and full scripting parity for free.
2. **Timeline + typed C# API.** A part is a Fusion-style ordered feature timeline.
   The C# API builds and edits that same timeline; a script can also live *in*
   the timeline as a "script feature" whose parameters show up in the UI.
3. **Incremental regeneration.** Each feature caches its output keyed by a hash of
   its inputs and parameters. Editing feature N re-runs N..end, off the UI thread.
4. **Topological naming from day one.** Every face of a body carries names given by
   the feature that created it — `f3/start`, `f3/end`, `f3/side/e2` (side wall swept
   from sketch entity e2), `f5/fillet`, `f6/inner` — and keeps them through later
   operations via the kernel's face history (`Modified`/`Generated`, including the
   face merging after booleans). Stored references are *queries* over those names
   plus geometric filters (`NamedFaces("f3/end")`, `EdgesBetween(a, b)`,
   `FacingUp`, `Vertical`, `Top`), so they re-resolve correctly after upstream
   edits. A repair UI for references that resolve to nothing comes with M5.
5. **Sketches are solved during regeneration.** Entities carry expression positions,
   constraints and dimensions reference them by id (`e3.start`, `x-axis`), and
   PlaneGCS settles the geometry each time the sketch regenerates; see ADR 0007.
6. **Failures don't stop the timeline.** A failing feature is reported with a
   message and skipped, like a red feature in Fusion; later features still run.
7. **Units.** Internally millimetres and radians. Parameters are expressions with
   units (`wall = 2 mm`, `width = pcb_w + 2 * wall`).

## Extensibility: more than solids

Only part modelling ships first, but these are fixed now so later workspaces fit:

- **Document → Components → Occurrences.** A document holds a component tree. A
  part is a component with its own timeline and bodies; occurrences carry
  transforms. v0.1 uses a single root component, but assemblies and joints need
  no file-format or model rewrite. Cross-component references use the same
  reference/naming system.
- **Workspaces as modules.** Design is the first workspace. Assembly, Manufacture
  (CAM toolpaths, 3D-print setup), Drawing and Simulation are separate assemblies
  that consume `CheeseCAD.Model`/`CheeseCAD.Api` and register their own panels,
  tools, commands and document sections.
- **Open registries.** Feature types, constraint types, commands, importers,
  exporters and document-section serializers register with a type id and a schema
  version. Built-in features use the same extension point plugins will.
- **Namespaced document sections.** `document.json` is split into sections
  (`design`, later `assembly`, `manufacture`, ...). Unknown sections are preserved
  on save, so older builds don't destroy newer data.
- **Kernel behind interfaces.** Managed `IShape`/`IGeometryKernel` abstractions
  over OCCT so CAM and simulation can request meshes, offsets, sections and slices
  without touching P/Invoke.

## File format

`.cheesecad` is a zip archive:

- `document.json` — versioned, namespaced sections (System.Text.Json)
- `cache/*.brep` — optional cached feature results, for fast reopen
- `thumbnail.png`

Exchange formats: STEP, IGES and BREP through OCCT; STL and 3MF export.
