// C ABI over PlaneGCS, the 2D geometric constraint solver.
//
// Model: a system owns a list of scalar parameters (doubles). Geometry is built from
// parameter indices, constraints from geometry ids (and parameter indices for
// dimension values). Parameters marked fixed are not changed by the solver.
// Every function returning int returns CC_GCS_OK (0) or a negative error code; the
// message for the last error on this thread is available from cc_gcs_last_error().
#pragma once
#include <stdint.h>

#if defined(_WIN32)
#  define CC_GCS_API __declspec(dllexport)
#else
#  define CC_GCS_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct cc_gcs_system cc_gcs_system;

enum
{
    CC_GCS_OK = 0,
    CC_GCS_ERR_ARGUMENT = -1,
    CC_GCS_ERR_INTERNAL = -2,
};

// Result of cc_gcs_solve.
enum
{
    CC_GCS_SOLVE_SUCCESS = 0,
    CC_GCS_SOLVE_CONVERGED = 1,
    CC_GCS_SOLVE_FAILED = 2,
    CC_GCS_SOLVE_INVALID = 3,
};

CC_GCS_API const char* cc_gcs_last_error(void);

CC_GCS_API cc_gcs_system* cc_gcs_system_new(void);
CC_GCS_API void cc_gcs_system_free(cc_gcs_system* sys);

// Parameters. Returns the new parameter's index (>= 0) or an error code.
CC_GCS_API int32_t cc_gcs_add_param(cc_gcs_system* sys, double value, int32_t fixed);
CC_GCS_API int32_t cc_gcs_get_param(const cc_gcs_system* sys, int32_t param, double* value);
CC_GCS_API int32_t cc_gcs_set_param(cc_gcs_system* sys, int32_t param, double value);
CC_GCS_API int32_t cc_gcs_set_param_fixed(cc_gcs_system* sys, int32_t param, int32_t fixed);

// Geometry. Each returns the new geometry id (>= 0, unique per kind) or an error code.
CC_GCS_API int32_t cc_gcs_add_point(cc_gcs_system* sys, int32_t x_param, int32_t y_param);
CC_GCS_API int32_t cc_gcs_add_line(cc_gcs_system* sys, int32_t p1, int32_t p2);
CC_GCS_API int32_t cc_gcs_add_circle(cc_gcs_system* sys, int32_t center, int32_t radius_param);
// Arc around `center` from `start` to `end` (counter-clockwise). The solver keeps the
// start/end points consistent with radius and angles (arc rules) automatically.
CC_GCS_API int32_t cc_gcs_add_arc(cc_gcs_system* sys, int32_t center, int32_t start, int32_t end,
                                  int32_t radius_param, int32_t start_angle_param, int32_t end_angle_param);

// Curve kinds for the generic constraints below.
enum
{
    CC_GCS_LINE = 0,
    CC_GCS_CIRCLE = 1,
    CC_GCS_ARC = 2,
};

// Constraints. `tag` is the caller's id for the constraint; conflicting/redundant
// reports use it. Tags must be > 0 (0 is used internally). Each returns CC_GCS_OK or
// an error code.
CC_GCS_API int32_t cc_gcs_coincident(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag);

// Pulls point p towards point target (normally fixed) without requiring it to get
// there: the solver keeps every real constraint and then moves p as close to target as
// they allow, starting from the current geometry. That's a drag. Not reported as
// conflicting or redundant and doesn't count against degrees of freedom.
CC_GCS_API int32_t cc_gcs_pull(cc_gcs_system* sys, int32_t p, int32_t target);
CC_GCS_API int32_t cc_gcs_horizontal(cc_gcs_system* sys, int32_t line, int32_t tag);
CC_GCS_API int32_t cc_gcs_vertical(cc_gcs_system* sys, int32_t line, int32_t tag);
// Two points on a horizontal / vertical line.
CC_GCS_API int32_t cc_gcs_horizontal_points(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag);
CC_GCS_API int32_t cc_gcs_vertical_points(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag);
CC_GCS_API int32_t cc_gcs_parallel(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t tag);
CC_GCS_API int32_t cc_gcs_perpendicular(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t tag);
// Lines: equal length. Circles/arcs: equal radius.
CC_GCS_API int32_t cc_gcs_equal(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2, int32_t tag);
// Tangency between a line and a circle/arc or between circles/arcs. The side (and
// internal/external contact) is taken from the current geometry.
CC_GCS_API int32_t cc_gcs_tangent(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2, int32_t tag);
// Tangency at a shared end point (e.g. a line ending where an arc starts): the two
// curves meet at `p` with matching direction. Stricter and better conditioned than
// cc_gcs_tangent for connected curves. Direction (same/opposite) follows the current
// geometry.
CC_GCS_API int32_t cc_gcs_tangent_at_point(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2,
                                           int32_t p, int32_t tag);
CC_GCS_API int32_t cc_gcs_point_on_curve(cc_gcs_system* sys, int32_t p, int32_t kind, int32_t id, int32_t tag);
CC_GCS_API int32_t cc_gcs_midpoint(cc_gcs_system* sys, int32_t p, int32_t line, int32_t tag);
// p1 and p2 mirror each other about a line / a point.
CC_GCS_API int32_t cc_gcs_symmetric_line(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t line, int32_t tag);
CC_GCS_API int32_t cc_gcs_symmetric_point(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t center, int32_t tag);
CC_GCS_API int32_t cc_gcs_distance(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t value_param, int32_t tag);
// Distance from a point to an (infinite) line; the side is taken from the current geometry.
CC_GCS_API int32_t cc_gcs_point_line_distance(cc_gcs_system* sys, int32_t p, int32_t line, int32_t value_param, int32_t tag);
// param2 - param1 = value (e.g. horizontal distance between two points' x).
CC_GCS_API int32_t cc_gcs_difference(cc_gcs_system* sys, int32_t param1, int32_t param2, int32_t value_param, int32_t tag);
CC_GCS_API int32_t cc_gcs_radius(cc_gcs_system* sys, int32_t kind, int32_t id, int32_t value_param, int32_t tag);
CC_GCS_API int32_t cc_gcs_diameter(cc_gcs_system* sys, int32_t kind, int32_t id, int32_t value_param, int32_t tag);
CC_GCS_API int32_t cc_gcs_angle(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t value_param, int32_t tag);
// Removes every constraint added with `tag`.
CC_GCS_API int32_t cc_gcs_remove_constraints(cc_gcs_system* sys, int32_t tag);

// Analyses and solves the system. Writes the solve status (CC_GCS_SOLVE_*) and the
// remaining degrees of freedom. On success the parameters hold the solution.
CC_GCS_API int32_t cc_gcs_solve(cc_gcs_system* sys, int32_t* status, int32_t* dofs);

// Tags found conflicting / redundant by the last cc_gcs_solve. Writes up to
// `capacity` tags into `tags` and the total count into `count`.
// Parameters the constraints don't determine (after the last solve), as parameter
// indices. Geometry using only determined parameters is fully constrained.
CC_GCS_API int32_t cc_gcs_free_params(cc_gcs_system* sys, int32_t* params, int32_t capacity, int32_t* count);
CC_GCS_API int32_t cc_gcs_conflicting(const cc_gcs_system* sys, int32_t* tags, int32_t capacity, int32_t* count);
CC_GCS_API int32_t cc_gcs_redundant(const cc_gcs_system* sys, int32_t* tags, int32_t capacity, int32_t* count);

#ifdef __cplusplus
}
#endif
