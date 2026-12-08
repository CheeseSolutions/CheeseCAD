# CheeseCAD's vcpkg triplet for osx-arm64: release only (half the build time), OCCT as shared libraries (its LGPL
# needs it replaceable: CheeseHub docs/standards/licensing.md), everything else static into the shims.
set(VCPKG_TARGET_ARCHITECTURE arm64)
set(VCPKG_CRT_LINKAGE dynamic)
set(VCPKG_LIBRARY_LINKAGE static)
if(PORT STREQUAL "opencascade")
    set(VCPKG_LIBRARY_LINKAGE dynamic)
endif()
set(VCPKG_BUILD_TYPE release)
set(VCPKG_CMAKE_SYSTEM_NAME Darwin)
set(VCPKG_OSX_ARCHITECTURES arm64)
set(VCPKG_FIXUP_MACHO_RPATH ON)
