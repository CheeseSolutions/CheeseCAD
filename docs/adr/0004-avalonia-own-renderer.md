# ADR-0004: Avalonia UI with our own OpenGL viewport renderer

Status: accepted (2026-12-03)

## Decision
- UI: Avalonia 12 (native Wayland backend since 12.1).
- Viewport: our own renderer in an Avalonia `OpenGlControlBase`, using Silk.NET's
  OpenGL bindings, targeting GL 3.3 core / GLES 3. Hidden behind an `IRenderer`
  interface so a Vulkan or WebGPU backend can replace it.
- We do not use OCCT's AIS/V3d visualisation.

## Why
- A fast viewport is a core requirement (Fusion gets slow on big models). Owning
  the renderer gives per-body GPU buffers, cached tessellation, instancing for
  assemblies, and GPU ID-buffer picking, which is the base for good selection of
  overlapping geometry.
- OCCT's viewer is hard to embed in a .NET UI toolkit and doesn't solve the speed
  complaint.

## M0 findings
- Avalonia 12.2 with `UsePlatformDetect().UseWaylandWithFallback()` runs natively on
  Wayland (KDE, NVIDIA) and `OpenGlControlBase` + Silk.NET works there unchanged.
- The demo part (63 faces) tessellates to ~11k triangles in ~65 ms.
