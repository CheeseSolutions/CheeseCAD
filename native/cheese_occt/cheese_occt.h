// C ABI over Open CASCADE Technology (OCCT).
//
// Shapes and meshes are opaque, reference-owned handles that must be released with
// the matching *_free function. Functions return CC_OK (0) or a negative error code;
// the message for the last error on this thread is available from cc_last_error().
// No C++ exception ever crosses this boundary.
#pragma once
#include <stdint.h>

#if defined(_WIN32)
#  define CC_API __declspec(dllexport)
#else
#  define CC_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct cc_shape cc_shape;
typedef struct cc_mesh cc_mesh;

enum
{
    CC_OK = 0,
    CC_ERR_ARGUMENT = -1,
    CC_ERR_GEOMETRY = -2,  // OCCT failed to build the result (Standard_Failure, not done)
    CC_ERR_IO = -3,
    CC_ERR_INTERNAL = -4,
};

// Topology kinds for cc_shape_count.
enum
{
    CC_KIND_SOLID = 0,
    CC_KIND_SHELL = 1,
    CC_KIND_FACE = 2,
    CC_KIND_WIRE = 3,
    CC_KIND_EDGE = 4,
    CC_KIND_VERTEX = 5,
};

CC_API const char* cc_last_error(void);

CC_API void cc_shape_free(cc_shape* shape);

// Primitives.
CC_API int32_t cc_make_box(double x, double y, double z, double dx, double dy, double dz, cc_shape** out);
// Cylinder with its base centre at (x, y, z), extruded along (nx, ny, nz).
CC_API int32_t cc_make_cylinder(double x, double y, double z, double nx, double ny, double nz,
                                double radius, double height, cc_shape** out);

// Booleans.
CC_API int32_t cc_boolean_fuse(const cc_shape* a, const cc_shape* b, cc_shape** out);
CC_API int32_t cc_boolean_cut(const cc_shape* a, const cc_shape* b, cc_shape** out);
CC_API int32_t cc_boolean_common(const cc_shape* a, const cc_shape* b, cc_shape** out);

// Rounds every edge of the shape with a constant radius.
CC_API int32_t cc_fillet_all_edges(const cc_shape* shape, double radius, cc_shape** out);

// Queries.
CC_API int32_t cc_shape_is_valid(const cc_shape* shape, int32_t* valid);
CC_API int32_t cc_shape_count(const cc_shape* shape, int32_t kind, int32_t* count);
CC_API int32_t cc_shape_volume(const cc_shape* shape, double* volume);
CC_API int32_t cc_shape_area(const cc_shape* shape, double* area);
// Writes min x, y, z then max x, y, z into box[6].
CC_API int32_t cc_shape_bounds(const cc_shape* shape, double* box);

// Exchange. Paths are UTF-8.
CC_API int32_t cc_write_step(const cc_shape* shape, const char* path);
CC_API int32_t cc_read_step(const char* path, cc_shape** out);
CC_API int32_t cc_write_brep(const cc_shape* shape, const char* path);
CC_API int32_t cc_read_brep(const char* path, cc_shape** out);
CC_API int32_t cc_write_stl(const cc_shape* shape, const char* path, double linear_deflection,
                            double angular_deflection, int32_t binary);

// Tessellation into an indexed triangle mesh with per-vertex normals. Vertices are
// not shared between faces, so normals stay sharp at face boundaries.
CC_API int32_t cc_mesh_create(const cc_shape* shape, double linear_deflection, double angular_deflection,
                              cc_mesh** out);
CC_API void cc_mesh_free(cc_mesh* mesh);
CC_API int32_t cc_mesh_counts(const cc_mesh* mesh, int32_t* vertex_count, int32_t* triangle_count);
// Copies vertex positions (3 floats each), normals (3 floats each), triangle indices
// (3 uint32 each) and the id of the face each triangle belongs to (1 int32 each,
// 0-based in TopExp face order). Buffers must hold the sizes from cc_mesh_counts; any
// pointer may be null to skip that array.
CC_API int32_t cc_mesh_copy(const cc_mesh* mesh, float* positions, float* normals, uint32_t* indices,
                            int32_t* triangle_faces);

#ifdef __cplusplus
}
#endif
