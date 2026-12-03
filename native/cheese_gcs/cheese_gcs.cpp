#include "cheese_gcs.h"

#include <deque>
#include <exception>
#include <string>
#include <vector>

#include "GCS.h"

namespace
{
thread_local std::string g_lastError;

int32_t fail(int32_t code, const char* message)
{
    g_lastError = message;
    return code;
}

template<typename F>
int32_t guarded(F&& body)
{
    try {
        return body();
    }
    catch (const std::exception& e) {
        g_lastError = e.what();
        return CC_GCS_ERR_INTERNAL;
    }
    catch (...) {
        g_lastError = "unknown native exception";
        return CC_GCS_ERR_INTERNAL;
    }
}

template<typename T>
bool inRange(const std::deque<T>& items, int32_t index)
{
    return index >= 0 && static_cast<size_t>(index) < items.size();
}
}  // namespace

struct cc_gcs_system
{
    GCS::System gcs;
    // deques keep element addresses stable, PlaneGCS stores raw pointers into them.
    std::deque<double> params;
    std::deque<bool> fixed;
    std::deque<GCS::Point> points;
    std::deque<GCS::Line> lines;
    std::deque<GCS::Circle> circles;
    GCS::VEC_I conflicting;
    GCS::VEC_I redundant;
};

#define CC_CHECK(cond, msg) \
    if (!(cond)) \
        return fail(CC_GCS_ERR_ARGUMENT, msg)

extern "C" {

const char* cc_gcs_last_error(void)
{
    return g_lastError.c_str();
}

cc_gcs_system* cc_gcs_system_new(void)
{
    try {
        return new cc_gcs_system();
    }
    catch (...) {
        g_lastError = "out of memory";
        return nullptr;
    }
}

void cc_gcs_system_free(cc_gcs_system* sys)
{
    delete sys;
}

int32_t cc_gcs_add_param(cc_gcs_system* sys, double value, int32_t fixed)
{
    CC_CHECK(sys, "system is null");
    return guarded([&]() -> int32_t {
        sys->params.push_back(value);
        sys->fixed.push_back(fixed != 0);
        return static_cast<int32_t>(sys->params.size() - 1);
    });
}

int32_t cc_gcs_get_param(const cc_gcs_system* sys, int32_t param, double* value)
{
    CC_CHECK(sys && value, "null argument");
    CC_CHECK(inRange(sys->params, param), "parameter index out of range");
    *value = sys->params[param];
    return CC_GCS_OK;
}

int32_t cc_gcs_set_param(cc_gcs_system* sys, int32_t param, double value)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->params, param), "parameter index out of range");
    sys->params[param] = value;
    return CC_GCS_OK;
}

int32_t cc_gcs_set_param_fixed(cc_gcs_system* sys, int32_t param, int32_t fixed)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->params, param), "parameter index out of range");
    sys->fixed[param] = fixed != 0;
    return CC_GCS_OK;
}

int32_t cc_gcs_add_point(cc_gcs_system* sys, int32_t x_param, int32_t y_param)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->params, x_param) && inRange(sys->params, y_param), "parameter index out of range");
    return guarded([&]() -> int32_t {
        sys->points.emplace_back(&sys->params[x_param], &sys->params[y_param]);
        return static_cast<int32_t>(sys->points.size() - 1);
    });
}

int32_t cc_gcs_add_line(cc_gcs_system* sys, int32_t p1, int32_t p2)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->points, p1) && inRange(sys->points, p2), "point id out of range");
    return guarded([&]() -> int32_t {
        GCS::Line line;
        line.p1 = sys->points[p1];
        line.p2 = sys->points[p2];
        sys->lines.push_back(line);
        return static_cast<int32_t>(sys->lines.size() - 1);
    });
}

int32_t cc_gcs_add_circle(cc_gcs_system* sys, int32_t center, int32_t radius_param)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->points, center), "point id out of range");
    CC_CHECK(inRange(sys->params, radius_param), "parameter index out of range");
    return guarded([&]() -> int32_t {
        GCS::Circle circle;
        circle.center = sys->points[center];
        circle.rad = &sys->params[radius_param];
        sys->circles.push_back(circle);
        return static_cast<int32_t>(sys->circles.size() - 1);
    });
}

#define CC_CHECK_TAG() CC_CHECK(tag > 0, "constraint tag must be > 0")
#define CC_CHECK_POINT(p) CC_CHECK(inRange(sys->points, p), "point id out of range")
#define CC_CHECK_LINE(l) CC_CHECK(inRange(sys->lines, l), "line id out of range")
#define CC_CHECK_CIRCLE(c) CC_CHECK(inRange(sys->circles, c), "circle id out of range")
#define CC_CHECK_PARAM(v) CC_CHECK(inRange(sys->params, v), "parameter index out of range")
#define CC_ADD(expr) \
    return guarded([&]() -> int32_t { \
        (expr); \
        return CC_GCS_OK; \
    })

int32_t cc_gcs_coincident(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_ADD(sys->gcs.addConstraintP2PCoincident(sys->points[p1], sys->points[p2], tag));
}

int32_t cc_gcs_horizontal(cc_gcs_system* sys, int32_t line, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(line);
    CC_ADD(sys->gcs.addConstraintHorizontal(sys->lines[line], tag));
}

int32_t cc_gcs_vertical(cc_gcs_system* sys, int32_t line, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(line);
    CC_ADD(sys->gcs.addConstraintVertical(sys->lines[line], tag));
}

int32_t cc_gcs_parallel(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(l1);
    CC_CHECK_LINE(l2);
    CC_ADD(sys->gcs.addConstraintParallel(sys->lines[l1], sys->lines[l2], tag));
}

int32_t cc_gcs_perpendicular(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(l1);
    CC_CHECK_LINE(l2);
    CC_ADD(sys->gcs.addConstraintPerpendicular(sys->lines[l1], sys->lines[l2], tag));
}

int32_t cc_gcs_equal_length(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(l1);
    CC_CHECK_LINE(l2);
    CC_ADD(sys->gcs.addConstraintEqualLength(sys->lines[l1], sys->lines[l2], tag));
}

int32_t cc_gcs_point_on_line(cc_gcs_system* sys, int32_t p, int32_t line, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p);
    CC_CHECK_LINE(line);
    CC_ADD(sys->gcs.addConstraintPointOnLine(sys->points[p], sys->lines[line], tag));
}

int32_t cc_gcs_point_on_circle(cc_gcs_system* sys, int32_t p, int32_t circle, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p);
    CC_CHECK_CIRCLE(circle);
    CC_ADD(sys->gcs.addConstraintPointOnCircle(sys->points[p], sys->circles[circle], tag));
}

int32_t cc_gcs_distance(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_CHECK_PARAM(value_param);
    CC_ADD(sys->gcs.addConstraintP2PDistance(sys->points[p1], sys->points[p2], &sys->params[value_param], tag));
}

int32_t cc_gcs_radius(cc_gcs_system* sys, int32_t circle, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_CIRCLE(circle);
    CC_CHECK_PARAM(value_param);
    CC_ADD(sys->gcs.addConstraintCircleRadius(sys->circles[circle], &sys->params[value_param], tag));
}

int32_t cc_gcs_angle(cc_gcs_system* sys, int32_t l1, int32_t l2, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_LINE(l1);
    CC_CHECK_LINE(l2);
    CC_CHECK_PARAM(value_param);
    CC_ADD(sys->gcs.addConstraintL2LAngle(sys->lines[l1], sys->lines[l2], &sys->params[value_param], tag));
}

int32_t cc_gcs_remove_constraints(cc_gcs_system* sys, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_ADD(sys->gcs.clearByTag(tag));
}

int32_t cc_gcs_solve(cc_gcs_system* sys, int32_t* status, int32_t* dofs)
{
    CC_CHECK(sys && status && dofs, "null argument");
    return guarded([&]() -> int32_t {
        GCS::VEC_pD unknowns;
        for (size_t i = 0; i < sys->params.size(); ++i) {
            if (!sys->fixed[i]) {
                unknowns.push_back(&sys->params[i]);
            }
        }
        sys->gcs.declareUnknowns(unknowns);
        sys->gcs.initSolution(GCS::DogLeg);
        *dofs = sys->gcs.diagnose(GCS::DogLeg);
        sys->gcs.getConflicting(sys->conflicting);
        sys->gcs.getRedundant(sys->redundant);

        auto result = sys->gcs.solve(GCS::DogLeg);
        if (result == GCS::SolveStatus::Success || result == GCS::SolveStatus::Converged) {
            sys->gcs.applySolution();
        }
        else {
            sys->gcs.undoSolution();
        }
        *status = static_cast<int32_t>(result);
        return CC_GCS_OK;
    });
}

static int32_t copyTags(const GCS::VEC_I& source, int32_t* tags, int32_t capacity, int32_t* count)
{
    CC_CHECK(count, "count is null");
    CC_CHECK(capacity == 0 || tags, "tags is null");
    *count = static_cast<int32_t>(source.size());
    for (int32_t i = 0; i < capacity && static_cast<size_t>(i) < source.size(); ++i) {
        tags[i] = source[i];
    }
    return CC_GCS_OK;
}

int32_t cc_gcs_conflicting(const cc_gcs_system* sys, int32_t* tags, int32_t capacity, int32_t* count)
{
    CC_CHECK(sys, "system is null");
    return copyTags(sys->conflicting, tags, capacity, count);
}

int32_t cc_gcs_redundant(const cc_gcs_system* sys, int32_t* tags, int32_t capacity, int32_t* count)
{
    CC_CHECK(sys, "system is null");
    return copyTags(sys->redundant, tags, capacity, count);
}

}  // extern "C"
