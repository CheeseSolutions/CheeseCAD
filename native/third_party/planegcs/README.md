# PlaneGCS (vendored)

2D geometric constraint solver from FreeCAD's Sketcher, LGPL-2.1-or-later.

- Upstream: https://github.com/FreeCAD/FreeCAD, `src/Mod/Sketcher/App/planegcs`
- Upstream commit: ac22393f26c8c9ed546b1b63cec60dc6ff7e68e5 (2026-12-02)

Local changes to `src/`: only the `SketcherGlobal.h` include path in the headers
(`../../SketcherGlobal.h` -> `SketcherGlobal.h`). Everything FreeCAD-specific is
stubbed in `compat/` instead of patching the sources, so updating is a copy.
