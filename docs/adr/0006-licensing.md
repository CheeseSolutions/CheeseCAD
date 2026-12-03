# ADR-0006: LGPL-compatible dependencies only

Status: accepted (2026-12-03)

## Decision
CheeseCAD itself is licensed LGPL-2.1-or-later.

Only depend on libraries whose licences are compatible with distributing CheeseCAD
under a permissive or weak-copyleft licence (e.g. LGPL-2.1+, MPL-2.0, MIT, BSD,
Apache-2.0). GPL-only libraries are excluded.

## Consequences
- OCCT (LGPL-2.1 + exception), PlaneGCS (LGPL-2.1+), Eigen (MPL-2.0), Avalonia
  (MIT), Silk.NET (MIT), Roslyn (MIT) are fine.
- SolveSpace's libslvs (GPL-3.0) is excluded.
