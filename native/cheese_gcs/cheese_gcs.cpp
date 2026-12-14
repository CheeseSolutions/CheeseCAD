#include "cheese_gcs.h"

#include <algorithm>
#include <cmath>
#include <deque>
#include <exception>
#include <memory>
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
bool inRange(const T& items, int32_t index)
{
    return index >= 0 && static_cast<size_t>(index) < items.size();
}

// The system's parameters, at addresses that follow the order they were added in and never move.
// PlaneGCS keeps raw pointers to them and orders its maps by address (std::map<double*, ...>), and
// that order picks which parameters its equality reduction keeps: it decides where an
// under-constrained sketch lands. A deque's blocks go wherever the heap puts them, so the same sketch
// solved differently depending on what ran before. Here they are fixed-size chunks; the first holds
// any ordinary sketch (4096 parameters), so its addresses, and the result, depend on nothing but the
// order the parameters were added in.
class ParamStore
{
public:
    void push_back(double value)
    {
        if (count_ == chunks_.size() * ChunkSize) {
            chunks_.push_back(std::make_unique_for_overwrite<double[]>(ChunkSize));
        }
        (*this)[count_++] = value;
    }

    size_t size() const { return count_; }
    double& operator[](size_t i) { return chunks_[i / ChunkSize][i % ChunkSize]; }
    double operator[](size_t i) const { return chunks_[i / ChunkSize][i % ChunkSize]; }
    double& back() { return (*this)[count_ - 1]; }

private:
    static constexpr size_t ChunkSize = 4096;
    std::vector<std::unique_ptr<double[]>> chunks_;
    size_t count_ = 0;
};
}  // namespace

struct cc_gcs_system
{
    GCS::System gcs;
    // Stable addresses: PlaneGCS stores raw pointers into these.
    ParamStore params;
    std::deque<bool> fixed;
    std::deque<GCS::Point> points;
    std::deque<GCS::Line> lines;
    std::deque<GCS::Circle> circles;
    std::deque<GCS::Arc> arcs;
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

int32_t cc_gcs_add_arc(cc_gcs_system* sys, int32_t center, int32_t start, int32_t end, int32_t radius_param,
                       int32_t start_angle_param, int32_t end_angle_param)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK(inRange(sys->points, center) && inRange(sys->points, start) && inRange(sys->points, end),
             "point id out of range");
    CC_CHECK(inRange(sys->params, radius_param) && inRange(sys->params, start_angle_param)
                 && inRange(sys->params, end_angle_param),
             "parameter index out of range");
    return guarded([&]() -> int32_t {
        GCS::Arc arc;
        arc.center = sys->points[center];
        arc.start = sys->points[start];
        arc.end = sys->points[end];
        arc.rad = &sys->params[radius_param];
        arc.startAngle = &sys->params[start_angle_param];
        arc.endAngle = &sys->params[end_angle_param];
        sys->arcs.push_back(arc);
        // Tag 0: internal, never reported to the caller.
        sys->gcs.addConstraintArcRules(sys->arcs.back(), 0);
        return static_cast<int32_t>(sys->arcs.size() - 1);
    });
}

#define CC_CHECK_TAG() CC_CHECK(tag > 0, "constraint tag must be > 0")
#define CC_CHECK_ARC(a) CC_CHECK(inRange(sys->arcs, a), "arc id out of range")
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

int32_t cc_gcs_pull(cc_gcs_system* sys, int32_t p, int32_t target)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_POINT(p);
    CC_CHECK_POINT(target);
    // Negative tags make "temporary" constraints: PlaneGCS solves them last, by SQP,
    // minimising their error subject to the others (FreeCAD's sketcher drag).
    CC_ADD(sys->gcs.addConstraintP2PCoincident(sys->points[p], sys->points[target], GCS::DefaultTemporaryConstraint));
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

namespace
{
double value(const double* p)
{
    return *p;
}

// Which side of line l the point (x, y) is on: true = left (counter-clockwise).
bool leftOf(const GCS::Line& l, double x, double y)
{
    const double dx = value(l.p2.x) - value(l.p1.x);
    const double dy = value(l.p2.y) - value(l.p1.y);
    return dx * (y - value(l.p1.y)) - dy * (x - value(l.p1.x)) >= 0;
}
}  // namespace

#define CC_CHECK_CURVE(kind, id) \
    CC_CHECK((kind == CC_GCS_LINE && inRange(sys->lines, id)) || (kind == CC_GCS_CIRCLE && inRange(sys->circles, id)) \
                 || (kind == CC_GCS_ARC && inRange(sys->arcs, id)), \
             "curve id out of range")

int32_t cc_gcs_horizontal_points(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_ADD(sys->gcs.addConstraintHorizontal(sys->points[p1], sys->points[p2], tag));
}

int32_t cc_gcs_vertical_points(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_ADD(sys->gcs.addConstraintVertical(sys->points[p1], sys->points[p2], tag));
}

int32_t cc_gcs_equal(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_CURVE(kind1, id1);
    CC_CHECK_CURVE(kind2, id2);
    if (kind1 == CC_GCS_LINE || kind2 == CC_GCS_LINE) {
        CC_CHECK(kind1 == kind2, "equal needs two lines or two circles/arcs");
        CC_ADD(sys->gcs.addConstraintEqualLength(sys->lines[id1], sys->lines[id2], tag));
    }
    // Normalise so a circle comes first.
    if (kind1 == CC_GCS_ARC && kind2 == CC_GCS_CIRCLE) {
        std::swap(kind1, kind2);
        std::swap(id1, id2);
    }
    if (kind1 == CC_GCS_CIRCLE && kind2 == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintEqualRadius(sys->circles[id1], sys->circles[id2], tag));
    }
    if (kind1 == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintEqualRadius(sys->circles[id1], sys->arcs[id2], tag));
    }
    CC_ADD(sys->gcs.addConstraintEqualRadius(sys->arcs[id1], sys->arcs[id2], tag));
}

int32_t cc_gcs_tangent(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_CURVE(kind1, id1);
    CC_CHECK_CURVE(kind2, id2);
    if (kind2 == CC_GCS_LINE) {
        std::swap(kind1, kind2);
        std::swap(id1, id2);
    }
    CC_CHECK(kind2 != CC_GCS_LINE, "two lines can't be tangent");
    if (kind1 == CC_GCS_LINE) {
        GCS::Line& line = sys->lines[id1];
        if (kind2 == CC_GCS_CIRCLE) {
            GCS::Circle& c = sys->circles[id2];
            const bool ccw = leftOf(line, value(c.center.x), value(c.center.y));
            CC_ADD(sys->gcs.addConstraintTangent(line, c, ccw, tag));
        }
        GCS::Arc& a = sys->arcs[id2];
        const bool ccw = leftOf(line, value(a.center.x), value(a.center.y));
        CC_ADD(sys->gcs.addConstraintTangent(line, a, ccw, tag));
    }
    if (kind1 == CC_GCS_ARC && kind2 == CC_GCS_CIRCLE) {
        std::swap(kind1, kind2);
        std::swap(id1, id2);
    }
    if (kind1 == CC_GCS_CIRCLE && kind2 == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintTangent(sys->circles[id1], sys->circles[id2], tag));
    }
    if (kind1 == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintTangent(sys->circles[id1], sys->arcs[id2], tag));
    }
    CC_ADD(sys->gcs.addConstraintTangent(sys->arcs[id1], sys->arcs[id2], tag));
}

namespace
{
GCS::Curve& curve(cc_gcs_system* sys, int32_t kind, int32_t id)
{
    switch (kind) {
        case CC_GCS_LINE: return sys->lines[id];
        case CC_GCS_CIRCLE: return sys->circles[id];
        default: return sys->arcs[id];
    }
}
}  // namespace

int32_t cc_gcs_tangent_at_point(cc_gcs_system* sys, int32_t kind1, int32_t id1, int32_t kind2, int32_t id2, int32_t p,
                                int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_CURVE(kind1, id1);
    CC_CHECK_CURVE(kind2, id2);
    CC_CHECK_POINT(p);
    return guarded([&]() -> int32_t {
        GCS::Curve& c1 = curve(sys, kind1, id1);
        GCS::Curve& c2 = curve(sys, kind2, id2);
        const double current = sys->gcs.calculateAngleViaPoint(c1, c2, sys->points[p]);
        // Snap to 0 or pi, whichever the sketch is closer to (like FreeCAD).
        const double target = std::abs(std::remainder(current, 2 * M_PI)) < M_PI / 2 ? 0.0 : M_PI;
        sys->params.push_back(target);
        sys->fixed.push_back(true);
        sys->gcs.addConstraintAngleViaPoint(c1, c2, sys->points[p], &sys->params.back(), tag);
        return CC_GCS_OK;
    });
}

int32_t cc_gcs_point_on_curve(cc_gcs_system* sys, int32_t p, int32_t kind, int32_t id, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p);
    CC_CHECK_CURVE(kind, id);
    switch (kind) {
        case CC_GCS_LINE: CC_ADD(sys->gcs.addConstraintPointOnLine(sys->points[p], sys->lines[id], tag));
        case CC_GCS_CIRCLE: CC_ADD(sys->gcs.addConstraintPointOnCircle(sys->points[p], sys->circles[id], tag));
        default: CC_ADD(sys->gcs.addConstraintPointOnArc(sys->points[p], sys->arcs[id], tag));
    }
}

int32_t cc_gcs_midpoint(cc_gcs_system* sys, int32_t p, int32_t line, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p);
    CC_CHECK_LINE(line);
    return guarded([&]() -> int32_t {
        sys->gcs.addConstraintPointOnLine(sys->points[p], sys->lines[line], tag);
        sys->gcs.addConstraintPointOnPerpBisector(sys->points[p], sys->lines[line], tag);
        return CC_GCS_OK;
    });
}

int32_t cc_gcs_symmetric_line(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t line, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_CHECK_LINE(line);
    CC_ADD(sys->gcs.addConstraintP2PSymmetric(sys->points[p1], sys->points[p2], sys->lines[line], tag));
}

int32_t cc_gcs_symmetric_point(cc_gcs_system* sys, int32_t p1, int32_t p2, int32_t center, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p1);
    CC_CHECK_POINT(p2);
    CC_CHECK_POINT(center);
    CC_ADD(sys->gcs.addConstraintP2PSymmetric(sys->points[p1], sys->points[p2], sys->points[center], tag));
}

int32_t cc_gcs_point_line_distance(cc_gcs_system* sys, int32_t p, int32_t line, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_POINT(p);
    CC_CHECK_LINE(line);
    CC_CHECK_PARAM(value_param);
    GCS::Point& point = sys->points[p];
    const bool ccw = leftOf(sys->lines[line], value(point.x), value(point.y));
    CC_ADD(sys->gcs.addConstraintP2LDistance(point, sys->lines[line], &sys->params[value_param], ccw, tag));
}

int32_t cc_gcs_difference(cc_gcs_system* sys, int32_t param1, int32_t param2, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK_PARAM(param1);
    CC_CHECK_PARAM(param2);
    CC_CHECK_PARAM(value_param);
    CC_ADD(sys->gcs.addConstraintDifference(&sys->params[param1], &sys->params[param2], &sys->params[value_param], tag));
}

int32_t cc_gcs_radius(cc_gcs_system* sys, int32_t kind, int32_t id, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK(kind != CC_GCS_LINE, "radius needs a circle or arc");
    CC_CHECK_CURVE(kind, id);
    CC_CHECK_PARAM(value_param);
    if (kind == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintCircleRadius(sys->circles[id], &sys->params[value_param], tag));
    }
    CC_ADD(sys->gcs.addConstraintArcRadius(sys->arcs[id], &sys->params[value_param], tag));
}

int32_t cc_gcs_diameter(cc_gcs_system* sys, int32_t kind, int32_t id, int32_t value_param, int32_t tag)
{
    CC_CHECK(sys, "system is null");
    CC_CHECK_TAG();
    CC_CHECK(kind != CC_GCS_LINE, "diameter needs a circle or arc");
    CC_CHECK_CURVE(kind, id);
    CC_CHECK_PARAM(value_param);
    if (kind == CC_GCS_CIRCLE) {
        CC_ADD(sys->gcs.addConstraintCircleDiameter(sys->circles[id], &sys->params[value_param], tag));
    }
    CC_ADD(sys->gcs.addConstraintArcDiameter(sys->arcs[id], &sys->params[value_param], tag));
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
        // initSolution diagnoses the system and leaves redundant constraints out of the
        // subsystems it solves (like FreeCAD's Sketch::setUpSketch).
        sys->gcs.initSolution(GCS::DogLeg);
        *dofs = sys->gcs.dofsNumber();
        sys->gcs.getConflicting(sys->conflicting);
        sys->gcs.getRedundant(sys->redundant);

        auto result = sys->gcs.solve(GCS::DogLeg);
        if (result == GCS::SolveStatus::Converged && !sys->redundant.empty()) {
            // PlaneGCS checks redundant constraints against the parameters as they were
            // before the solve, so a satisfiable redundant constraint reports Converged
            // when the sketch started far from its solution. Solve again from the solved
            // state: the check then sees the real result.
            sys->gcs.applySolution();
            sys->gcs.initSolution(GCS::DogLeg);
            result = sys->gcs.solve(GCS::DogLeg);
        }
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
    // Tag 0 marks internal constraints (arc rules); callers never see it.
    std::vector<int32_t> visible;
    for (int32_t t : source) {
        if (t > 0 && std::find(visible.begin(), visible.end(), t) == visible.end()) {
            visible.push_back(t);
        }
    }
    *count = static_cast<int32_t>(visible.size());
    for (int32_t i = 0; i < capacity && static_cast<size_t>(i) < visible.size(); ++i) {
        tags[i] = visible[i];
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

int32_t cc_gcs_free_params(cc_gcs_system* sys, int32_t* params, int32_t capacity, int32_t* count)
{
    CC_CHECK(sys && count, "null argument");
    return guarded([&]() -> int32_t {
        GCS::VEC_pD dependent;
        sys->gcs.getDependentParams(dependent);
        // With no (driving) constraints the diagnosis stops before naming dependent
        // parameters, yet everything is free.
        const bool allFree = dependent.empty() && sys->gcs.dofsNumber() > 0;
        std::vector<int32_t> indices;
        for (size_t i = 0; i < sys->params.size(); ++i) {
            if (allFree ? !sys->fixed[i] : std::find(dependent.begin(), dependent.end(), &sys->params[i]) != dependent.end()) {
                indices.push_back(static_cast<int32_t>(i));
            }
        }
        *count = static_cast<int32_t>(indices.size());
        for (int32_t i = 0; i < capacity && static_cast<size_t>(i) < indices.size(); ++i) {
            params[i] = indices[i];
        }
        return CC_GCS_OK;
    });
}
