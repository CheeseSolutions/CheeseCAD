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
typedef struct cc_list cc_list;
typedef struct cc_history cc_history;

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

// ==================================================================== lists of shapes

CC_API void cc_list_free(cc_list* list);
CC_API int32_t cc_list_count(const cc_list* list, int32_t* count);
// Returns a new handle to item `index` (free it with cc_shape_free).
CC_API int32_t cc_list_get(const cc_list* list, int32_t index, cc_shape** out);

// ==================================================================== construction

// Edges. Points and vectors are double[3].
CC_API int32_t cc_make_segment(const double* a, const double* b, cc_shape** out);
CC_API int32_t cc_make_circle(const double* center, const double* normal, double radius, cc_shape** out);
// Circular arc around `center`, counter-clockwise about `normal`, from `start` to
// `end` (both must lie at the same distance from `center`).
CC_API int32_t cc_make_arc(const double* center, const double* normal, const double* start, const double* end,
                           cc_shape** out);

CC_API int32_t cc_make_compound(const cc_shape* const* shapes, int32_t count, cc_shape** out);
// The solids of a shape, in TopExp order.
CC_API int32_t cc_shape_solids(const cc_shape* shape, cc_list** out);
// Mirror image across the plane through (ox, oy, oz) with normal (nx, ny, nz).
CC_API int32_t cc_mirror(const cc_shape* shape, double ox, double oy, double oz, double nx, double ny, double nz, cc_shape** out);
// Cone frustum: base centre (x, y, z), axis (nx, ny, nz), radius r1 at the base, r2 at height h.
CC_API int32_t cc_make_cone(double x, double y, double z, double nx, double ny, double nz, double r1, double r2,
                            double height, cc_shape** out);
// The index-th sub-shape of a kind (TopExp map order, as in the *_info functions).
CC_API int32_t cc_sub_shape(const cc_shape* shape, int32_t kind, int32_t index, cc_shape** out);
// Minimum distance between two shapes, with the closest points (xyz each).
CC_API int32_t cc_distance(const cc_shape* a, const cc_shape* b, double* distance, double* pa, double* pb);
// Applies an affine transform; `matrix` is 3x4 row-major (rotation | translation).
CC_API int32_t cc_transform(const cc_shape* shape, const double* matrix, cc_shape** out);

// Splits the plane (origin, normal, x direction: double[9]) by the given edges, which
// must lie in it, and returns every closed region as a planar face, holes included.
CC_API int32_t cc_planar_regions(const cc_shape* const* edges, int32_t count, const double* plane, cc_list** out);
// Classifies a point against a face: writes 1 if strictly inside, 0 otherwise.
CC_API int32_t cc_face_contains(const cc_shape* face, const double* point, int32_t* inside);
// Unites planar faces into as few faces as possible (shared edges removed).
CC_API int32_t cc_fuse_faces(const cc_shape* const* faces, int32_t count, cc_shape** out);
// For each edge of `shape` (TopExp order) writes the index of the input edge that
// contains it, or -1. `sources` must hold one entry per edge of `shape`.
CC_API int32_t cc_edge_sources(const cc_shape* shape, const cc_shape* const* edges, int32_t count,
                               int32_t* sources, int32_t capacity);

// ==================================================================== history-tracked operations
//
// Every operation below can return a cc_history (pass null to skip) that maps the
// faces and edges of its arguments onto faces of the result, see cc_history_map.

enum
{
    CC_BOOL_FUSE = 0,
    CC_BOOL_CUT = 1,
    CC_BOOL_COMMON = 2,
};

// Linear sweep of a profile (face(s)) along `direction` (double[3], its length is the distance).
CC_API int32_t cc_prism(const cc_shape* profile, const double* direction, cc_shape** out, cc_history** history);
// Revolves a profile around the axis through `origin` along `axis` by `angle` radians.
CC_API int32_t cc_revol(const cc_shape* profile, const double* origin, const double* axis, double angle,
                        cc_shape** out, cc_history** history);
// Boolean of object (argument 0) and tool (argument 1); coplanar faces are merged afterwards.
CC_API int32_t cc_boolean(int32_t op, const cc_shape* object, const cc_shape* tool, cc_shape** out,
                          cc_history** history);
// Edge/face indices are 0-based, in TopExp map order of `shape`.
CC_API int32_t cc_fillet(const cc_shape* shape, const int32_t* edges, int32_t count, double radius, cc_shape** out,
                         cc_history** history);
CC_API int32_t cc_chamfer(const cc_shape* shape, const int32_t* edges, int32_t count, double distance,
                          cc_shape** out, cc_history** history);
// Hollows a solid, removing `faces`; negative thickness grows inwards.
CC_API int32_t cc_shell(const cc_shape* shape, const int32_t* faces, int32_t count, double thickness,
                        cc_shape** out, cc_history** history);

enum
{
    // For each face of the argument: the result faces it became (itself if unchanged, none if removed).
    CC_HISTORY_FACES = 0,
    // For each edge of the argument: result faces generated from it (e.g. prism side faces).
    CC_HISTORY_EDGE_GENERATED = 1,
};

CC_API void cc_history_free(cc_history* history);
// Exports one map in compressed-row form: sources (argument faces/edges, TopExp order)
// i maps to targets[offsets[i] .. offsets[i+1]). Call with zero capacities first to
// get n_sources and n_targets; `offsets` needs n_sources + 1 entries.
CC_API int32_t cc_history_map(const cc_history* history, int32_t argument, int32_t kind, int32_t* offsets,
                              int32_t offsets_capacity, int32_t* targets, int32_t targets_capacity,
                              int32_t* n_sources, int32_t* n_targets);
// Start (which = 0) or end (which = 1) cap faces of a prism/revolution, as result face indices.
CC_API int32_t cc_history_caps(const cc_history* history, int32_t which, int32_t* faces, int32_t capacity,
                               int32_t* count);

// ==================================================================== topology queries

enum
{
    CC_SURFACE_PLANE = 0,
    CC_SURFACE_CYLINDER = 1,
    CC_SURFACE_CONE = 2,
    CC_SURFACE_SPHERE = 3,
    CC_SURFACE_TORUS = 4,
    CC_SURFACE_OTHER = 5,
};

enum
{
    CC_CURVE_LINE = 0,
    CC_CURVE_CIRCLE = 1,
    CC_CURVE_ELLIPSE = 2,
    CC_CURVE_OTHER = 3,
};

typedef struct cc_face_info
{
    int32_t type;      // CC_SURFACE_*
    int32_t reserved;
    double area;
    double center[3];  // centroid
    double normal[3];  // outward normal at the middle of the face
    double axis[3];    // cylinder/cone/torus axis direction, plane normal
    double origin[3];  // point on the axis (or plane)
    double radius;     // cylinder/sphere radius, torus major radius
} cc_face_info;

typedef struct cc_edge_info
{
    int32_t type;      // CC_CURVE_*
    int32_t face1;     // adjacent face indices, -1 if none
    int32_t face2;
    int32_t degenerated;
    double length;
    double middle[3];
    double start[3];
    double end[3];
    double direction[3];  // line direction or circle axis
    double center[3];     // circle centre
    double radius;
} cc_edge_info;

// Fills one entry per face/edge (TopExp order). Call with capacity 0 to get the count.
CC_API int32_t cc_shape_faces_info(const cc_shape* shape, cc_face_info* infos, int32_t capacity, int32_t* count);
CC_API int32_t cc_shape_edges_info(const cc_shape* shape, cc_edge_info* infos, int32_t capacity, int32_t* count);

// Display/picking geometry: every edge (TopExp order) as a polyline. `starts` gets
// edge_count + 1 offsets into the point list (edge i uses points starts[i]..starts[i+1]-1;
// degenerate edges have none). Call with capacities 0 to get the counts.
CC_API int32_t cc_edge_polylines(const cc_shape* shape, double linear_deflection, double angular_deflection,
                                 float* points, int32_t point_capacity, int32_t* point_count, int32_t* starts,
                                 int32_t edge_capacity, int32_t* edge_count);

// Vertex positions (TopExp order), xyz each. Call with capacity 0 to get the count.
CC_API int32_t cc_shape_vertices(const cc_shape* shape, double* xyz, int32_t capacity, int32_t* count);


#ifdef __cplusplus
}
#endif
