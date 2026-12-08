// Internal helpers shared by the cheese_occt translation units.
#pragma once
#include "cheese_occt.h"

#include <exception>
#include <string>
#include <vector>

#include <Standard_Failure.hxx>
#include <TopoDS_Shape.hxx>
#include <TopAbs_ShapeEnum.hxx>
#include <gp_Dir.hxx>
#include <gp_Pnt.hxx>

struct cc_shape
{
    TopoDS_Shape shape;
};

struct cc_list
{
    std::vector<TopoDS_Shape> items;
};

struct cc_history
{
    // [argument][source index] -> result face indices (0-based).
    std::vector<std::vector<std::vector<int32_t>>> faces;
    std::vector<std::vector<std::vector<int32_t>>> edgeGenerated;
    std::vector<int32_t> firstCaps;
    std::vector<int32_t> lastCaps;
};

struct cc_mesh
{
    std::vector<float> positions;
    std::vector<float> normals;
    std::vector<uint32_t> indices;
    std::vector<int32_t> triangleFaces;
};

namespace cc
{
// Defined once in cheese_occt.cpp: AppleClang emits a duplicate TLS initialiser for an inline thread_local.
extern thread_local std::string g_lastError;

inline int32_t fail(int32_t code, const std::string& message)
{
    g_lastError = message;
    return code;
}

// Runs `body`, converting every exception into an error code and message.
template<typename F>
int32_t guarded(F&& body)
{
    try {
        return body();
    }
    catch (const Standard_Failure& e) {
        std::string message = e.DynamicType()->Name();
        if (e.GetMessageString() && *e.GetMessageString()) {
            message += ": ";
            message += e.GetMessageString();
        }
        return fail(CC_ERR_GEOMETRY, message);
    }
    catch (const std::exception& e) {
        return fail(CC_ERR_INTERNAL, e.what());
    }
    catch (...) {
        return fail(CC_ERR_INTERNAL, "unknown native exception");
    }
}

inline int32_t output(const TopoDS_Shape& shape, cc_shape** out)
{
    if (shape.IsNull()) {
        return fail(CC_ERR_GEOMETRY, "operation produced an empty shape");
    }
    *out = new cc_shape {shape};
    return CC_OK;
}

inline TopAbs_ShapeEnum toTopAbs(int32_t kind)
{
    switch (kind) {
        case CC_KIND_SOLID: return TopAbs_SOLID;
        case CC_KIND_SHELL: return TopAbs_SHELL;
        case CC_KIND_FACE: return TopAbs_FACE;
        case CC_KIND_WIRE: return TopAbs_WIRE;
        case CC_KIND_EDGE: return TopAbs_EDGE;
        case CC_KIND_VERTEX: return TopAbs_VERTEX;
        default: return TopAbs_SHAPE;
    }
}
}  // namespace cc

using cc::fail;
using cc::guarded;
using cc::output;
using cc::toTopAbs;

namespace cc
{
inline gp_Pnt point(const double* p)
{
    return gp_Pnt(p[0], p[1], p[2]);
}

inline gp_Dir direction(const double* d)
{
    return gp_Dir(d[0], d[1], d[2]);
}

inline void store(const gp_XYZ& v, double* out)
{
    out[0] = v.X();
    out[1] = v.Y();
    out[2] = v.Z();
}
}  // namespace cc

#define CC_REQUIRE(cond) \
    if (!(cond)) \
    return fail(CC_ERR_ARGUMENT, "invalid argument: " #cond)
