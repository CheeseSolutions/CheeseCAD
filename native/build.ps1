# Builds the native shims on Windows (native/build/lib/cheese_occt.dll, cheese_gcs.dll).
#
# Needs Visual Studio 2022+ (or its Build Tools) with the "Desktop development with C++"
# workload, which brings MSVC, CMake and vcpkg. Dependencies (OCCT, Eigen, Boost) are
# built by vcpkg from native/vcpkg.json on the first run, which takes a while.
#
#   pwsh native/build.ps1 [-Config Release|RelWithDebInfo|Debug] [-Clean]
param(
    [string]$Config = 'Release',
    [switch]$Clean
)
$ErrorActionPreference = 'Stop'

$source = $PSScriptRoot
$build = Join-Path $source 'build'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = if (Test-Path $vswhere) {
    & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
}

$cmake = (Get-Command cmake -ErrorAction SilentlyContinue).Source
if (-not $cmake -and $vs) {
    $candidate = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
    if (Test-Path $candidate) { $cmake = $candidate }
}
if (-not $cmake) { throw 'CMake not found: install Visual Studio with C++ (it bundles CMake) or put cmake on PATH.' }

if (-not $env:VCPKG_ROOT -and $vs) {
    $candidate = Join-Path $vs 'VC\vcpkg'
    if (Test-Path (Join-Path $candidate 'vcpkg.exe')) { $env:VCPKG_ROOT = $candidate }
}
if (-not $env:VCPKG_ROOT) { throw 'vcpkg not found: set VCPKG_ROOT, or install the vcpkg component of Visual Studio.' }

if ($Clean -and (Test-Path $build)) { Remove-Item -Recurse -Force $build }

Write-Host "CMake: $cmake"
Write-Host "vcpkg: $env:VCPKG_ROOT"
& $cmake -S $source -B $build -A x64 "-DCMAKE_TOOLCHAIN_FILE=$env:VCPKG_ROOT/scripts/buildsystems/vcpkg.cmake"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $cmake --build $build --config $Config --parallel
exit $LASTEXITCODE
