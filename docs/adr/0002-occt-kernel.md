# ADR-0002: Open CASCADE as the geometry kernel, behind our own C shim

Status: accepted (2026-12-03)

## Decision
Use Open CASCADE Technology (OCCT) 7.9.x as the B-rep kernel. Wrap the parts we
need in a small C ABI library, `native/cheese_occt`:

- opaque handles (`cc_shape*`) with explicit free functions, owned by `SafeHandle`s;
- every entry point catches `Standard_Failure` and all C++ exceptions and returns a
  status code, with the message kept in thread-local storage;
- plain C types only across the boundary (doubles, int32, UTF-8 strings, caller
  buffers for meshes).

## Why
- OCCT is the only mature open-source B-rep kernel: booleans, fillets, shelling,
  STEP/IGES, meshing. FreeCAD, CadQuery and build123d use it.
- Existing .NET bindings are early (0.1.x) or Windows-only C++/CLI; the official
  C# wrapper is commercial. We need a few hundred functions at most, and owning
  the shim gives control over lifetimes, exceptions and threading.
- Licence: LGPL-2.1 with an exception, which suits ADR-0006.

## Consequences
- We maintain the C shim and grow it feature by feature.
- Linux uses the distro package (`opencascade-devel`); Windows/macOS will build OCCT
  via vcpkg later.
