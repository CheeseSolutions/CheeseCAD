# Development

CheeseCAD is C# (.NET 11) with two native C++23 shims over Open CASCADE (OCCT) and
PlaneGCS in `native/`. The architecture and its
decisions are in [architecture.md](architecture.md) and [adr/](adr/).

Build settings and shared package versions come from `CheeseSolutions.Sdk` (`global.json` → `msbuild-sdks`; CheeseHub
[`docs/guides/sdk.md`](https://github.com/CheeseSolutions/CheeseHub/blob/main/docs/guides/sdk.md)). It also renders the
Windows `.exe` icon from `packaging/icon/icon.svg`. Overrides in `Directory.Build.props` and `Directory.Packages.props`
are recorded exceptions. The first build needs nuget.org to fetch the SDK package.

Code style comes from `.editorconfig`, and line endings (LF on every OS) from `.gitattributes`. CheeseHub manages both
files: change them there, not here. Style breaks are build errors, also in the example scripts; `dotnet format
CheeseCAD.slnx --severity warn` fixes them in the solution, and CI checks it with `--verify-no-changes`.

`dotnet tool restore` then `dotnet cheese doctor` checks the repo against the CheeseHub standards (CI runs it with `--strict`: any warning fails the build). An
accepted deviation goes in `cheese.json` with its reason.

## Native dependencies

OCCT, Eigen and Boost come from vcpkg ([native/vcpkg.json](../native/vcpkg.json)) whenever `VCPKG_ROOT` is set:
always on Windows, and in CI and releases on every OS. The triplets in [native/triplets](../native/triplets) build OCCT
as shared libraries (its LGPL wants it replaceable) and the rest statically, release only; the native build then copies
OCCT's libraries next to the shims in `native/build/lib`, and the .NET build ships everything in that folder. Without
`VCPKG_ROOT`, Linux builds against the distribution's packages instead (below), which is quicker to set up.

CI builds the shims for each RID with [.github/actions/cheese-native](../.github/actions/cheese-native/action.yml)
(CheeseHub ADR 0015). A cold vcpkg build of OCCT takes over an hour, so
[.github/workflows/native.yml](../.github/workflows/native.yml) fills vcpkg's binary cache for all six RIDs whenever
`native/` changes; CI and release jobs then restore it.

## Linux (Fedora)

```sh
sudo dnf install opencascade-devel eigen3-devel boost-devel cmake gcc-c++ dotnet-sdk-11.0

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
(this takes a while; later runs reuse vcpkg's binary cache), and leaves
`cheese_occt.dll`, `cheese_gcs.dll` and OCCT's `TK*.dll` in `native/build/lib`.

## macOS

Xcode's command line tools, CMake and vcpkg (`git clone https://github.com/microsoft/vcpkg`, then
`./vcpkg/bootstrap-vcpkg.sh` and `export VCPKG_ROOT=$PWD/vcpkg`), plus the .NET 11 SDK. Then the Linux commands above:
the first native build builds OCCT with vcpkg.

## Packages

The CheeseHub `cheese` tool builds them (CheeseHub `docs/guides/cheese-tool.md`); `cheese.json` has the app's settings.

```sh
dotnet tool restore
dotnet cheese publish -r linux-x64       # artifacts/publish/linux-x64: self-contained, the app and `cheesecad`
dotnet cheese package -r linux-x64 --version 0.1.0   # AppImage, tar.gz, deb, rpm (+ Velopack's update packages)
```

- Build the native shims with vcpkg first (`VCPKG_ROOT` set), so OCCT is bundled; a build against the system's OCCT
  only runs where that OCCT is installed.
- The publish is self-contained without trimming, Native AOT or ReadyToRun: Roslyn compiles scripts at run time, and
  ReadyToRun added 80 MB. The app's publish brings the `cheesecad` command along (`CheesePublishCli` in
  `CheeseCAD.App.csproj`).
- The packages start `CheeseCAD.App`; given a command verb (`info`, `export`, `set`, `help`) it runs `cheesecad`, so
  `CheeseCAD.AppImage export part.cheesecad -o part.step` works.
- Releases, nightlies and the release PR: CheeseHub `docs/guides/release-process.md` (`.github/workflows/release.yml`,
  `nightly.yml`). Changelog fragments go in `changes/unreleased/`.
- Flatpak: `packaging/flatpak/<app-id>.yml.in`, the template that CheeseSolutions/flatpak fills and builds for each
  stable release (CheeseHub ADR 0021).
