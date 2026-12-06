# ADR-0006: GPL-3.0-or-later and GPL-compatible dependencies

Status: accepted (2026-12-03), revised 2026-12-06 (relicensed from LGPL-2.1-or-later)

## Decision
CheeseCAD is licensed GPL-3.0-or-later, like every app of the CheeseSolutions suite
(CheeseHub ADR 0002). Contributions use a DCO sign-off; there is no CLA.

Only depend on libraries whose licences are compatible with GPL-3.0 (e.g. LGPL,
MPL-2.0, MIT, BSD, Apache-2.0, BSL-1.0). GPL-2.0-only, proprietary and
non-commercial licences are excluded.

## Consequences
- OCCT (LGPL-2.1 + exception), PlaneGCS (LGPL-2.1+), Eigen (MPL-2.0), Boost
  (BSL-1.0), oneTBB (Apache-2.0), Avalonia (MIT), Silk.NET (MIT), Roslyn (MIT) are fine.
- LGPL components stay replaceable: OCCT is linked dynamically on Linux; on Windows
  it is currently linked statically into `cheese_occt.dll` (vcpkg triplet
  `x64-windows-static-md`), which can be rebuilt from this repository. The suite
  standard asks for dynamic linking, so Windows packages switch to it first.
  PlaneGCS is built from the source vendored in this repository.
- Every bundled component and its licence text is listed in `THIRD-PARTY-NOTICES.md`,
  which ships with every build.
- GPL-3.0 libraries such as SolveSpace's libslvs are no longer excluded.

## History
Until 2026-12-06 CheeseCAD was LGPL-2.1-or-later and allowed only LGPL-compatible
dependencies. The sole copyright holder relicensed it to GPL-3.0-or-later (CheeseHub D21).
