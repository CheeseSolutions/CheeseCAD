cmake_minimum_required(VERSION 3.24)

# Windows: dependencies come from vcpkg (native/vcpkg.json), linked statically into the
# shims so each shim is a single DLL that needs nothing but the MSVC runtime.
if(WIN32 AND NOT DEFINED VCPKG_TARGET_TRIPLET)
    set(VCPKG_TARGET_TRIPLET x64-windows-static-md CACHE STRING "")
endif()
if(WIN32 AND NOT DEFINED CMAKE_TOOLCHAIN_FILE AND DEFINED ENV{VCPKG_ROOT})
    set(CMAKE_TOOLCHAIN_FILE "$ENV{VCPKG_ROOT}/scripts/buildsystems/vcpkg.cmake" CACHE FILEPATH "")
endif()

project(CheeseCADNative LANGUAGES CXX)

# C++23: upstream PlaneGCS uses std::unreachable.
set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

# Every shim lands in build/lib so the .NET projects can pick them up from one place.
# ($<0:> keeps multi-config generators such as Visual Studio from adding a Release/ folder.)
set(CMAKE_LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/lib/$<0:>)
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/lib/$<0:>)
# Find sibling shims and OCCT next to the library at runtime.
set(CMAKE_BUILD_RPATH_USE_ORIGIN ON)

# ---------------------------------------------------------------- PlaneGCS / cheese_gcs
# Eigen 3.3+ (Fedora ships 5.x, whose config rejects a "3.3" request, so no version here).
find_package(Eigen3 REQUIRED NO_MODULE)
find_package(Boost REQUIRED CONFIG)

set(PLANEGCS_DIR ${CMAKE_CURRENT_SOURCE_DIR}/third_party/planegcs)
add_library(planegcs STATIC
    ${PLANEGCS_DIR}/src/Constraints.cpp
    ${PLANEGCS_DIR}/src/GCS.cpp
    ${PLANEGCS_DIR}/src/Geo.cpp
    ${PLANEGCS_DIR}/src/qp_eq.cpp
    ${PLANEGCS_DIR}/src/SubSystem.cpp
)
target_include_directories(planegcs
    PUBLIC ${PLANEGCS_DIR}/src
    PRIVATE ${PLANEGCS_DIR}/compat
)
# Same as FreeCAD: avoids a wrong Eigen assertion in SparseQR.
target_compile_definitions(planegcs PUBLIC EIGEN_NO_DEBUG)
target_link_libraries(planegcs PUBLIC Eigen3::Eigen Boost::headers)
if(CMAKE_CXX_COMPILER_ID MATCHES "GNU|Clang")
    # Third-party code: don't drown our own warnings.
    target_compile_options(planegcs PRIVATE -w)
endif()

add_library(cheese_gcs SHARED cheese_gcs/cheese_gcs.cpp)
target_include_directories(cheese_gcs PRIVATE ${PLANEGCS_DIR}/compat)
target_link_libraries(cheese_gcs PRIVATE planegcs)

# ---------------------------------------------------------------- OCCT / cheese_occt
# OCCT's config only accepts exact versions, so check the minimum by hand.
# 7.8+ is required for the TKDE* toolkit names.
find_package(OpenCASCADE REQUIRED)
if(OpenCASCADE_VERSION VERSION_LESS 7.8)
    message(FATAL_ERROR "OCCT 7.8 or newer required, found ${OpenCASCADE_VERSION}")
endif()

add_library(cheese_occt SHARED
    cheese_occt/cheese_occt.cpp
    cheese_occt/construct.cpp
    cheese_occt/operations.cpp
    cheese_occt/topology.cpp
)
target_include_directories(cheese_occt PRIVATE ${OpenCASCADE_INCLUDE_DIR})
target_link_libraries(cheese_occt PRIVATE
    TKernel TKMath TKG3d TKBRep TKGeomBase TKGeomAlgo TKTopAlgo TKPrim TKBO TKBool TKFillet
    TKMesh TKShHealing TKOffset TKDESTEP TKDESTL TKXSBase
)

foreach(target cheese_gcs cheese_occt)
    if(CMAKE_CXX_COMPILER_ID MATCHES "GNU|Clang")
        target_compile_options(${target} PRIVATE -Wall -Wextra -Wno-unused-parameter)
    endif()
endforeach()

if(MSVC)
    # UTF-8 sources; M_PI; no min/max macros from windows.h.
    foreach(target planegcs cheese_gcs cheese_occt)
        target_compile_options(${target} PRIVATE /utf-8 /bigobj)
        target_compile_definitions(${target} PRIVATE _USE_MATH_DEFINES NOMINMAX)
    endforeach()
    target_compile_options(planegcs PRIVATE /W0)
endif()
