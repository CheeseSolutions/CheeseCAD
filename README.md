<div align="center">
  <img src="packaging/icon/icon.svg" width="128" alt="CheeseCAD icon">

  # CheeseCAD

  **A free, local-first parametric CAD for solid modelling and 3D printing, scriptable in C#.**

  <!-- cheese:badges -->
  [![CI](https://img.shields.io/github/actions/workflow/status/CheeseSolutions/CheeseCAD/ci.yml?branch=main&label=CI)](https://github.com/CheeseSolutions/CheeseCAD/actions/workflows/ci.yml)
  [![Latest release](https://img.shields.io/github/v/release/CheeseSolutions/CheeseCAD?label=release)](https://github.com/CheeseSolutions/CheeseCAD/releases/latest)
  [![Nightly](https://img.shields.io/github/v/release/CheeseSolutions/CheeseCAD?include_prereleases&label=nightly)](https://github.com/CheeseSolutions/CheeseCAD/releases)
  [![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
  ![Platforms: Linux | Windows | macOS](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-lightgrey)
  <!-- /cheese:badges -->
</div>

CheeseCAD models parts the way Fusion does: constrained sketches, features on a timeline you can roll back and edit,
and parameters that drive everything. A typed C# API builds and edits the same timeline, so a design can be drawn,
written as code, or both. Your files stay on your computer, in open formats.

## Features
- **Sketcher:** lines, rectangles, circles, arcs, polygons, fillets, trim, extend, offset, mirror and projected model
  edges. Type sizes while drawing; dimensions and geometric constraints with live degrees-of-freedom colouring.
- **Solid features:** extrude, revolve, hole (with 3D-printing presets such as heat-set inserts), fillet, chamfer,
  shell, combine, linear and circular patterns, mirror and offset planes, each with a live preview.
- **Timeline:** edit, reorder, suppress and roll back features; parameters and expressions (`wall * 2`) drive sizes.
- **C# scripting:** write a whole design as a C# file, or add script features to the timeline with an in-app editor
  that completes code and shows errors as you type.

  ```csharp
  var d = new Design();
  var size = d.Parameter("size", 20.Mm());
  var block = d.Extrude(d.Sketch(Plane.XY, s => s.CenterRoundedRectangle(0, 0, size, size, 3)), size / 2);
  d.Shell(block.EndFaces, 2);
  d.Export("box.3mf");
  ```
- **Import and export:** STEP and BREP import; STL, 3MF, STEP and BREP export with mesh quality and watertightness
  checks.
- **Measure** distances, angles, areas and volumes.
- **Command line:** `cheesecad info`, `export` and `set` inspect, re-parameterise and export designs without the app.
- Open CASCADE geometry kernel, FreeCAD's PlaneGCS sketch solver, and a fast OpenGL viewport.

[docs/usage.md](docs/usage.md) explains every tool and shortcut; [examples/](examples/) has a parametric PCB
enclosure and a constrained bracket.

## Screenshots
Not yet.

## Install
<!-- cheese:install -->
**[Download the latest release](https://github.com/CheeseSolutions/CheeseCAD/releases/latest)**

| OS | Recommended | Also available |
|---|---|---|
| Windows | Setup.exe (per user, no admin) | Portable zip. winget: not yet |
| macOS | .dmg | .pkg, zip. Homebrew: not yet |
| Linux | [Flatpak](https://cheesesolutions.github.io/flatpak/io.github.CheeseSolutions.CheeseCAD.flatpakref) (`io.github.CheeseSolutions.CheeseCAD`) or AppImage | [apt/dnf repo](https://cheesesolutions.github.io/packages/) (`cheesecad`), .deb, .rpm, tar.gz. AUR: not yet |

Nightly builds: the pre-releases on the [releases page](https://github.com/CheeseSolutions/CheeseCAD/releases); a nightly install updates to newer nightlies.
<!-- /cheese:install -->

## Updating
The AppImage and the Windows and macOS installs update themselves: when a new release is out, CheeseCAD offers to
restart into it, or to install it when you quit (Help ▸ Check for updates looks right away). A nightly install
updates to newer nightlies. For the `.deb`, `.rpm` and tar.gz, CheeseCAD tells you when a new version is out; install
the new package. From the apt/dnf repo, your package manager updates it (`apt upgrade`, `dnf upgrade`), and the Flatpak with `flatpak update`.

## Development
You need the .NET 11 SDK, CMake and a C++23 compiler. The native dependencies (OCCT, Eigen, Boost) come from vcpkg
(always on Windows and macOS), or on Linux from the distribution.

```sh
cmake -S native -B native/build && cmake --build native/build    # Windows: native/build.ps1
dotnet build
dotnet test
dotnet run --project src/CheeseCAD.App
```

[docs/development.md](docs/development.md) has the per-OS prerequisites, packaging and details;
[docs/architecture.md](docs/architecture.md) and [docs/adr/](docs/adr/) explain the design.

## Contributing
PRs welcome. Sign off commits (`git commit -s`, DCO) and add a changelog fragment (`changes/unreleased/`). See
[CONTRIBUTING.md](CONTRIBUTING.md).

## License
<!-- cheese:footer -->
[GPL-3.0-or-later](LICENSE). Part of the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) suite.
<!-- /cheese:footer -->

The vendored PlaneGCS solver stays LGPL-2.1-or-later. Bundled third-party components and their licences are listed
in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
