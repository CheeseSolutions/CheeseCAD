# Development

CheeseCAD is C# (.NET 11) with two native C++23 shims over Open CASCADE (OCCT) and
PlaneGCS in `native/`. The architecture and its
decisions are in [ARCHITECTURE.md](ARCHITECTURE.md) and [adr/](adr/).

Build settings and shared package versions come from `CheeseSolutions.Sdk` (`global.json` → `msbuild-sdks`; CheeseHub
[`docs/guides/sdk.md`](https://github.com/CheeseSolutions/CheeseHub/blob/main/docs/guides/sdk.md)). It also renders the
Windows `.exe` icon from `packaging/icon/icon.svg`. Overrides in `Directory.Build.props` and `Directory.Packages.props`
are recorded exceptions. The first build needs nuget.org to fetch the SDK package.

Code style comes from `.editorconfig`, and line endings (LF on every OS) from `.gitattributes`. CheeseHub manages both
files: change them there, not here. Style breaks are build errors, also in the example scripts; `dotnet format
CheeseCAD.slnx --severity warn` fixes them in the solution, and CI checks it with `--verify-no-changes`.

`dotnet tool restore` then `dotnet cheese doctor` checks the repo against the CheeseHub standards (CI runs it with `--strict`: any warning fails the build). An
accepted deviation goes in `cheese.json` with its reason.

## Linux (Fedora)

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

## Windows

Needs Visual Studio 2022 or newer (or its Build Tools) with the *Desktop development
with C++* workload, which brings MSVC, CMake and vcpkg, plus the .NET 11 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File native/build.ps1

dotnet build
dotnet test
dotnet run --project src/CheeseCAD.App
```

`native/build.ps1` finds Visual Studio's CMake and vcpkg (or uses `VCPKG_ROOT`), builds
OCCT, Eigen and Boost from [native/vcpkg.json](../native/vcpkg.json) on the first run
(this takes a while; later runs reuse vcpkg's binary cache), and links them statically
into `native/build/lib/cheese_occt.dll` and `cheese_gcs.dll`.

## Packages

- AppImage: `packaging/appimage/build-appimage.sh` builds a self-contained AppDir
  (with OCCT and TBB) in `artifacts/appimage`, and packs it if `appimagetool` is
  on PATH. `CheeseCAD-x86_64.AppImage info part.cheesecad` runs the CLI.
- Flatpak: `packaging/flatpak/` (manifest written, not yet built; see its README).
