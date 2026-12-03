# CheeseCAD

A free, local-first, parametric CAD for solid modelling, written in C#.

- Fusion-style feature timeline, with a **typed C# scripting API** that builds and
  edits the same timeline (with IDE autocomplete).
- Open CASCADE geometry kernel, FreeCAD's PlaneGCS sketch solver, Avalonia UI with
  its own fast OpenGL viewport.
- Open formats: STEP, STL, 3MF.

Status: early. Milestone M0 (foundations) is done; see [the roadmap](docs/ROADMAP.md)
and [the architecture](docs/ARCHITECTURE.md).

## Building (Fedora)

```sh
sudo dnf install opencascade-devel eigen3-devel boost-devel cmake gcc-c++ dotnet-sdk-10.0

cmake -S native -B native/build
cmake --build native/build -j$(nproc)

dotnet build
dotnet test
dotnet run --project src/CheeseCAD.App
```

The native shims (`native/build/lib/*.so`) must be built before the .NET projects;
the build copies them next to every assembly that needs them.

Viewport (Fusion-like): middle-drag pans, Shift+middle-drag or right-drag orbits,
wheel zooms. The left button is reserved for selection.

## Licence

CheeseCAD is licensed under the GNU Lesser General Public License v2.1 or later
(`LGPL-2.1-or-later`), see [LICENSE](LICENSE). The vendored PlaneGCS solver in
`native/third_party/planegcs` is also LGPL-2.1-or-later (from FreeCAD).
