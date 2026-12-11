# CheeseCAD

A free, local-first, Fusion-style parametric CAD for solid modelling (3D-printed parts, PCB enclosures). C# on .NET 11
with Avalonia 12 (code-only UI, no XAML) and its own OpenGL viewport (Silk.NET); Open CASCADE (OCCT) is the geometry
kernel and FreeCAD's PlaneGCS the sketch solver, both behind native C++23 shims; Roslyn runs the C# scripting.
Platforms: Linux (X11 and Wayland), Windows and macOS (built in CI with vcpkg, not tried by hand yet).

This app follows the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) standards; the `cheesehub` plugin is
enabled in `.claude/settings.json` (skills such as `write-changelog-fragment` and `design-icon`).

## Commands

The native shims must be built before the .NET projects, and **rebuilt after every change in `native/`**: the build
copies whatever is in `native/build/lib` next to the assemblies, so stale shims give wrong results and failing tests.

```sh
cmake -S native -B native/build && cmake --build native/build -j"$(nproc)"   # Windows: native/build.ps1
dotnet build                                   # warnings are errors
dotnet test                                    # xUnit v3 on Microsoft.Testing.Platform
dotnet run --project src/CheeseCAD.App -- examples/pcb-enclosure/out/enclosure.cheesecad
dotnet run --project src/CheeseCAD.Cli -- info <design.cheesecad>             # the `cheesecad` command
cd examples/pcb-enclosure && dotnet run enclosure.cs                          # a scripted design
dotnet tool restore && dotnet cheese package -r linux-x64 --version 0.1.0      # packages (CheeseHub's cheese tool)
```

Prerequisites per OS: `docs/development.md`.

## Project map

| Project | What |
|---|---|
| `native/cheese_occt` | C ABI over OCCT: opaque handles; no C++ exception crosses the boundary |
| `native/cheese_gcs` | C ABI over PlaneGCS (vendored in `native/third_party/planegcs`) and Eigen |
| `src/CheeseCAD.Kernel` | `[LibraryImport]` P/Invoke and safe managed geometry (`Shape`, `Mesh`, …) |
| `src/CheeseCAD.Sketch` | Sketch entities, constraints, solver bridge, profile detection |
| `src/CheeseCAD.Model` | Document, parameters, timeline, features, regeneration, undo, import/export |
| `src/CheeseCAD.Scripting` | Roslyn script host for script features and scripted designs |
| `src/CheeseCAD.Api` | Public, typed scripting facade (`Design`, `Sketch`, …); keep it stable |
| `src/CheeseCAD.Rendering` | GL renderer, orbit camera, ID-buffer picking |
| `src/CheeseCAD.App` | Avalonia shell: main window, ribbon, panels, sketch mode, feature dialogs, viewport |
| `src/CheeseCAD.Cli` | The `cheesecad` command: runs the app, or `info`/`export`/`set` headless |
| `tests/*` | One test project per library |
| `packaging/` | App icon (`icon/icon.svg` is the master), Flatpak manifest, Linux desktop file, metainfo, MIME type and `nfpm.yaml` (deb/rpm) |
| `native/triplets`, `.github/actions/cheese-native` | vcpkg triplets (OCCT shared, the rest static) and the CI build of the shims per RID |

Project references (no cycles): Model → Kernel, Sketch; Scripting → Model; Api → Model, Scripting;
Rendering → Kernel; App → Model, Scripting, Rendering; Cli → Model, Scripting. The model never references the UI.

## Rules and gotchas
- **The model is UI-agnostic.** The UI and scripts change a document only through commands; that is what gives undo
  and scripting parity. New features register in `FeatureRegistry`, the same extension point plugins will use.
- **File format.** `.cheesecad` is a zip with a versioned, sectioned `document.json`. The `"format":"cheesecad"` value
  and the feature type ids (`cheese.extrude`, …) are stored in users' files: never rename them. Unknown sections are
  preserved on save.
- **References are queries** over topological names (`f3/end`, `f3/side/e2`) plus geometric filters, so they survive
  upstream edits. Don't store raw face indices.
- **Units:** millimetres and radians inside; parameters are expressions with units (`wall = 2 mm`).
- **Failures don't stop the timeline:** a failing feature reports a message and is skipped.
- **Scripts are C# and can do anything:** script features in an opened design run only after the user allows them;
  the CLI needs `--trust-scripts`. Keep it that way.
- **Vendored PlaneGCS:** don't edit `native/third_party/planegcs/src`; FreeCAD-specific parts are stubbed in `compat/`,
  so updating stays a copy.
- **Licensing:** GPL-3.0-or-later; dependencies must be GPL-compatible (ADR-0006). A new bundled component goes into
  `THIRD-PARTY-NOTICES.md`. OCCT (LGPL) is always a shared library next to the shims, never linked statically.
- **Native builds in CI:** vcpkg on every OS (`native/vcpkg.json`, `native/triplets`). A change in `native/` runs
  `native.yml`, which rebuilds vcpkg's cache for all six RIDs (OCCT cold: over an hour); CI and releases restore it.
- **Updates:** CheeseHub's `CheeseSolutions.Updater` (`Updates.cs`: names, the state in `Settings`, and `AppUpdateHost`,
  which asks to save before "Restart now"); the banner, What's new and the settings view model are CheeseSolutions.Avalonia's
  (`UpdateBannerViewModel`, `UpdateBanner`, `WhatsNewView`; CheeseHub ADR 0018). Only Velopack installs update; apply-on-startup stays off
  (`Program.cs` calls `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()` itself: `vpk pack` checks for it in `Main`). `CHEESECAD_UPDATE_SOURCE=<folder>` tries a locally packaged update.
- **Folders and log:** `AppFolders` (CheeseSolutions.Platform `AppPaths`): settings in the config folder, recovery and
  the daily log (`AppLog`) in the data folder. `CHEESECAD_HOME=<folder>` isolates a run; never point tests at the real
  folders.
- **Dev hooks (env vars):** `CHEESECAD_X11=1` forces X11; `CHEESECAD_VIEW="yaw,pitch"` sets the camera for
  screenshots; `CHEESECAD_GL_DEBUG` logs GL errors; `CHEESECAD_SKETCH`, `CHEESECAD_TOOL`, `CHEESECAD_EDIT`,
  `CHEESECAD_CLICKS` and `CHEESECAD_SPIN` drive the UI automatically (`MainWindow.SimulateClicks`, `DevInput`).
- **Commits** need a DCO sign-off (`git commit -s`). User-visible changes get a changelog fragment in
  `changes/unreleased/` (`write-changelog-fragment` skill). PRs are squash-merged; CI (`ci / …` from CheeseHub's
  `app-ci.yml`, and `dco`) must be green.

## Docs
- `docs/usage.md`: every tool, shortcut and setting, as users see them.
- `docs/development.md`: prerequisites per OS, building, packaging.
- `docs/ARCHITECTURE.md` and `docs/adr/`: the design and the decisions behind it.
- `docs/ROADMAP.md`: milestones and what is not done yet.
- `examples/`: scripted designs (PCB enclosure, constrained bracket).
- `packaging/flatpak/*.yml.in`: the Flatpak template for the CheeseSolutions Flatpak repository (CheeseHub ADR 0021).
- Suite migration status: `work/migrations/cheesecad.md` in CheeseHub.
