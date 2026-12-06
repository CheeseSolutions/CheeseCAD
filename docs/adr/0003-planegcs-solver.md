# ADR-0003: PlaneGCS for 2D sketch constraints

Status: accepted (2026-12-03)

## Decision
Use FreeCAD's PlaneGCS solver (LGPL-2.1+), vendored into `native/cheese_gcs` with a
C ABI, depending on Eigen.

## Why
- Battle-tested in FreeCAD; supports the full set of Fusion-style constraints;
  several algorithms (DogLeg, Levenberg-Marquardt, BFGS); reports redundant and
  conflicting constraints, which the UI needs.
- SolveSpace's solver (libslvs) is GPL-3.0 and was excluded by ADR-0006 while CheeseCAD was LGPL. Since the
  relicense to GPL-3.0-or-later (2026-12-06) it would be allowed, but PlaneGCS remains the better fit.
- Standalone extractions already exist (libplanegcs, the `planegcs` Python package),
  which shows it is separable from FreeCAD.
