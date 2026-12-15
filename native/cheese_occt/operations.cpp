// Modelling operations that report face history.
#include "internal.h"

#include <memory>

#include <BRepAlgoAPI_Common.hxx>
#include <BRepAlgoAPI_Cut.hxx>
#include <BRepAlgoAPI_Fuse.hxx>
#include <BRepCheck_Analyzer.hxx>
#include <BRepFilletAPI_MakeChamfer.hxx>
#include <BRepFilletAPI_MakeFillet.hxx>
#include <BRepOffsetAPI_MakeThickSolid.hxx>
#include <BRepPrimAPI_MakePrism.hxx>
#include <BRepPrimAPI_MakeRevol.hxx>
#include <BRepTools_History.hxx>
#include <ShapeUpgrade_UnifySameDomain.hxx>
#include <TopExp.hxx>
#include <TopExp_Explorer.hxx>
#include <TopTools_IndexedMapOfShape.hxx>
#include <TopTools_ListOfShape.hxx>
#include <TopoDS.hxx>
#include <gp_Ax1.hxx>
#include <gp_Vec.hxx>

using cc::direction;
using cc::point;

namespace
{
void addFaces(const TopoDS_Shape& shape, const TopTools_IndexedMapOfShape& resultFaces, std::vector<int32_t>& out)
{
    for (TopExp_Explorer it(shape, TopAbs_FACE); it.More(); it.Next()) {
        const int index = resultFaces.FindIndex(it.Current());
        if (index > 0) {
            out.push_back(index - 1);
        }
    }
}

// Converts an OCCT history into per-argument face maps against `result`.
std::unique_ptr<cc_history> buildHistory(const std::vector<TopoDS_Shape>& arguments, const BRepTools_History& history,
                                         const TopoDS_Shape& result)
{
    auto out = std::make_unique<cc_history>();
    TopTools_IndexedMapOfShape resultFaces;
    TopExp::MapShapes(result, TopAbs_FACE, resultFaces);

    for (const TopoDS_Shape& argument : arguments) {
        TopTools_IndexedMapOfShape faces, edges;
        TopExp::MapShapes(argument, TopAbs_FACE, faces);
        TopExp::MapShapes(argument, TopAbs_EDGE, edges);

        auto& faceMap = out->faces.emplace_back(faces.Extent());
        for (int i = 1; i <= faces.Extent(); ++i) {
            const TopoDS_Shape& face = faces(i);
            if (history.IsRemoved(face)) {
                continue;
            }
            const TopTools_ListOfShape& modified = history.Modified(face);
            if (modified.IsEmpty()) {
                addFaces(face, resultFaces, faceMap[i - 1]);
            }
            for (const TopoDS_Shape& m : modified) {
                addFaces(m, resultFaces, faceMap[i - 1]);
            }
        }

        auto& edgeMap = out->edgeGenerated.emplace_back(edges.Extent());
        for (int i = 1; i <= edges.Extent(); ++i) {
            for (const TopoDS_Shape& g : history.Generated(edges(i))) {
                addFaces(g, resultFaces, edgeMap[i - 1]);
            }
        }
    }
    return out;
}

template<typename Algo>
std::unique_ptr<cc_history> historyOf(const std::vector<TopoDS_Shape>& arguments, Algo& algo, const TopoDS_Shape& result)
{
    TopTools_ListOfShape list;
    for (const auto& a : arguments) {
        list.Append(a);
    }
    BRepTools_History history(list, algo);
    return buildHistory(arguments, history, result);
}

int32_t finish(const TopoDS_Shape& result, std::unique_ptr<cc_history> history, cc_shape** out, cc_history** historyOut)
{
    const int32_t status = output(result, out);
    if (status == CC_OK && historyOut) {
        *historyOut = history.release();
    }
    return status;
}

TopTools_ListOfShape indexedShapes(const TopoDS_Shape& shape, TopAbs_ShapeEnum kind, const int32_t* indices,
                                   int32_t count, bool& ok)
{
    TopTools_IndexedMapOfShape map;
    TopExp::MapShapes(shape, kind, map);
    TopTools_ListOfShape list;
    ok = true;
    for (int32_t i = 0; i < count; ++i) {
        if (indices[i] < 0 || indices[i] >= map.Extent()) {
            ok = false;
            return list;
        }
        list.Append(map(indices[i] + 1));
    }
    return list;
}
}  // namespace

extern "C" {

int32_t cc_prism(const cc_shape* profile, const double* dir, cc_shape** out, cc_history** history)
{
    CC_REQUIRE(profile && dir && out);
    return guarded([&]() -> int32_t {
        gp_Vec vec(dir[0], dir[1], dir[2]);
        CC_REQUIRE(vec.Magnitude() > 1e-9);
        BRepPrimAPI_MakePrism prism(profile->shape, vec, Standard_True);
        prism.Build();
        if (!prism.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "extrusion failed");
        }
        const TopoDS_Shape result = prism.Shape();
        auto h = historyOf({profile->shape}, prism, result);
        TopTools_IndexedMapOfShape resultFaces;
        TopExp::MapShapes(result, TopAbs_FACE, resultFaces);
        addFaces(prism.FirstShape(), resultFaces, h->firstCaps);
        addFaces(prism.LastShape(), resultFaces, h->lastCaps);
        return finish(result, std::move(h), out, history);
    });
}

int32_t cc_revol(const cc_shape* profile, const double* origin, const double* axis, double angle, cc_shape** out,
                 cc_history** history)
{
    CC_REQUIRE(profile && origin && axis && out);
    CC_REQUIRE(angle != 0);
    return guarded([&]() -> int32_t {
        BRepPrimAPI_MakeRevol revol(profile->shape, gp_Ax1(point(origin), direction(axis)), angle, Standard_True);
        revol.Build();
        if (!revol.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "revolve failed");
        }
        const TopoDS_Shape result = revol.Shape();
        auto h = historyOf({profile->shape}, revol, result);
        TopTools_IndexedMapOfShape resultFaces;
        TopExp::MapShapes(result, TopAbs_FACE, resultFaces);
        addFaces(revol.FirstShape(), resultFaces, h->firstCaps);
        addFaces(revol.LastShape(), resultFaces, h->lastCaps);
        return finish(result, std::move(h), out, history);
    });
}

int32_t cc_boolean(int32_t op, const cc_shape* object, const cc_shape* tool, cc_shape** out, cc_history** history)
{
    CC_REQUIRE(object && tool && out);
    CC_REQUIRE(op >= CC_BOOL_FUSE && op <= CC_BOOL_COMMON);
    return guarded([&]() -> int32_t {
        std::unique_ptr<BRepAlgoAPI_BooleanOperation> algo;
        switch (op) {
            case CC_BOOL_FUSE: algo = std::make_unique<BRepAlgoAPI_Fuse>(); break;
            case CC_BOOL_CUT: algo = std::make_unique<BRepAlgoAPI_Cut>(); break;
            default: algo = std::make_unique<BRepAlgoAPI_Common>(); break;
        }
        TopTools_ListOfShape arguments, tools;
        arguments.Append(object->shape);
        tools.Append(tool->shape);
        algo->SetArguments(arguments);
        algo->SetTools(tools);
        // Bodies are kept for the timeline and undo: without this the boolean adjusts its arguments' tolerances in place.
        algo->SetNonDestructive(Standard_True);
        algo->Build();
        if (!algo->IsDone() || algo->HasErrors()) {
            return fail(CC_ERR_GEOMETRY, "boolean operation failed");
        }

        // Merging faces walks their edges; on broken geometry that walk may never end, allocating all the way. The
        // result can look valid when the input wasn't, so check both.
        const auto valid = [](const TopoDS_Shape& s) { return BRepCheck_Analyzer(s).IsValid(); };
        if (!valid(object->shape) || !valid(tool->shape) || !valid(algo->Shape())) {
            return finish(algo->Shape(), historyOf({object->shape, tool->shape}, *algo, algo->Shape()), out, history);
        }

        // Merge coplanar/co-cylindrical faces left behind by the boolean.
        ShapeUpgrade_UnifySameDomain unify(algo->Shape(), Standard_True, Standard_True, Standard_True);
        unify.Build();
        const TopoDS_Shape result = unify.Shape();

        TopTools_ListOfShape all;
        all.Append(object->shape);
        all.Append(tool->shape);
        BRepTools_History combined(all, *algo);
        combined.Merge(unify.History());
        return finish(result, buildHistory({object->shape, tool->shape}, combined, result), out, history);
    });
}

int32_t cc_fillet(const cc_shape* shape, const int32_t* edges, int32_t count, double radius, cc_shape** out,
                  cc_history** history)
{
    CC_REQUIRE(shape && edges && out && count > 0);
    CC_REQUIRE(radius > 0);
    return guarded([&]() -> int32_t {
        bool ok;
        TopTools_ListOfShape list = indexedShapes(shape->shape, TopAbs_EDGE, edges, count, ok);
        CC_REQUIRE(ok);
        BRepFilletAPI_MakeFillet fillet(shape->shape);
        for (const TopoDS_Shape& e : list) {
            fillet.Add(radius, TopoDS::Edge(e));
        }
        fillet.Build();
        if (!fillet.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "fillet failed (radius too large for the selected edges?)");
        }
        const TopoDS_Shape result = fillet.Shape();
        return finish(result, historyOf({shape->shape}, fillet, result), out, history);
    });
}

int32_t cc_chamfer(const cc_shape* shape, const int32_t* edges, int32_t count, double distance, cc_shape** out,
                   cc_history** history)
{
    CC_REQUIRE(shape && edges && out && count > 0);
    CC_REQUIRE(distance > 0);
    return guarded([&]() -> int32_t {
        bool ok;
        TopTools_ListOfShape list = indexedShapes(shape->shape, TopAbs_EDGE, edges, count, ok);
        CC_REQUIRE(ok);
        BRepFilletAPI_MakeChamfer chamfer(shape->shape);
        for (const TopoDS_Shape& e : list) {
            chamfer.Add(distance, TopoDS::Edge(e));
        }
        chamfer.Build();
        if (!chamfer.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "chamfer failed (distance too large for the selected edges?)");
        }
        const TopoDS_Shape result = chamfer.Shape();
        return finish(result, historyOf({shape->shape}, chamfer, result), out, history);
    });
}

int32_t cc_shell(const cc_shape* shape, const int32_t* faces, int32_t count, double thickness, cc_shape** out,
                 cc_history** history)
{
    CC_REQUIRE(shape && out && count >= 0 && (count == 0 || faces));
    CC_REQUIRE(thickness != 0);
    return guarded([&]() -> int32_t {
        bool ok;
        TopTools_ListOfShape removed = indexedShapes(shape->shape, TopAbs_FACE, faces, count, ok);
        CC_REQUIRE(ok);
        BRepOffsetAPI_MakeThickSolid shell;
        shell.MakeThickSolidByJoin(shape->shape, removed, thickness, 1e-4);
        shell.Build();
        if (!shell.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "shell failed (thickness too large?)");
        }
        const TopoDS_Shape result = shell.Shape();
        return finish(result, historyOf({shape->shape}, shell, result), out, history);
    });
}

void cc_history_free(cc_history* history)
{
    delete history;
}

int32_t cc_history_map(const cc_history* history, int32_t argument, int32_t kind, int32_t* offsets,
                       int32_t offsets_capacity, int32_t* targets, int32_t targets_capacity, int32_t* n_sources,
                       int32_t* n_targets)
{
    CC_REQUIRE(history && n_sources && n_targets);
    CC_REQUIRE(kind == CC_HISTORY_FACES || kind == CC_HISTORY_EDGE_GENERATED);
    const auto& maps = kind == CC_HISTORY_FACES ? history->faces : history->edgeGenerated;
    CC_REQUIRE(argument >= 0 && static_cast<size_t>(argument) < maps.size());
    const auto& map = maps[argument];

    int32_t total = 0;
    for (const auto& t : map) {
        total += static_cast<int32_t>(t.size());
    }
    *n_sources = static_cast<int32_t>(map.size());
    *n_targets = total;
    if (offsets_capacity == 0 && targets_capacity == 0) {
        return CC_OK;
    }
    CC_REQUIRE(offsets && targets && offsets_capacity > *n_sources && targets_capacity >= total);
    int32_t at = 0;
    for (size_t i = 0; i < map.size(); ++i) {
        offsets[i] = at;
        for (int32_t t : map[i]) {
            targets[at++] = t;
        }
    }
    offsets[map.size()] = at;
    return CC_OK;
}

int32_t cc_history_caps(const cc_history* history, int32_t which, int32_t* faces, int32_t capacity, int32_t* count)
{
    CC_REQUIRE(history && count && (which == 0 || which == 1));
    const auto& caps = which == 0 ? history->firstCaps : history->lastCaps;
    *count = static_cast<int32_t>(caps.size());
    for (int32_t i = 0; i < capacity && static_cast<size_t>(i) < caps.size(); ++i) {
        faces[i] = caps[i];
    }
    return CC_OK;
}

}  // extern "C"
