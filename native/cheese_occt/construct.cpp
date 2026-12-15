// Edge, compound and planar region construction.
#include "internal.h"

#include <cmath>

#include <BRepAdaptor_Curve.hxx>
#include <BRepAlgoAPI_Fuse.hxx>
#include <BRepAlgoAPI_Splitter.hxx>
#include <BRepBuilderAPI_MakeEdge.hxx>
#include <BRepBuilderAPI_MakeFace.hxx>
#include <BRepBuilderAPI_MakeVertex.hxx>
#include <BRepBuilderAPI_Transform.hxx>
#include <BRepCheck_Analyzer.hxx>
#include <BRepPrimAPI_MakeCone.hxx>
#include <BRepExtrema_DistShapeShape.hxx>
#include <BRepBndLib.hxx>
#include <BRepClass_FaceClassifier.hxx>
#include <BRep_Builder.hxx>
#include <Bnd_Box.hxx>
#include <ElSLib.hxx>
#include <GC_MakeArcOfCircle.hxx>
#include <ShapeUpgrade_UnifySameDomain.hxx>
#include <TopExp.hxx>
#include <TopExp_Explorer.hxx>
#include <TopTools_IndexedMapOfShape.hxx>
#include <TopTools_ListOfShape.hxx>
#include <TopoDS.hxx>
#include <TopoDS_Compound.hxx>
#include <gp_Ax2.hxx>
#include <gp_Ax3.hxx>
#include <gp_Circ.hxx>
#include <gp_Pln.hxx>
#include <gp_Trsf.hxx>

using cc::direction;
using cc::point;

namespace
{
TopoDS_Shape midpointVertex(const TopoDS_Edge& edge, gp_Pnt& p)
{
    BRepAdaptor_Curve curve(edge);
    p = curve.Value((curve.FirstParameter() + curve.LastParameter()) / 2);
    return BRepBuilderAPI_MakeVertex(p).Shape();
}

double distance(const TopoDS_Shape& a, const TopoDS_Shape& b)
{
    BRepExtrema_DistShapeShape dist(a, b);
    return dist.IsDone() ? dist.Value() : 1e100;
}
}  // namespace

extern "C" {

void cc_list_free(cc_list* list)
{
    delete list;
}

int32_t cc_list_count(const cc_list* list, int32_t* count)
{
    CC_REQUIRE(list && count);
    *count = static_cast<int32_t>(list->items.size());
    return CC_OK;
}

int32_t cc_list_get(const cc_list* list, int32_t index, cc_shape** out)
{
    CC_REQUIRE(list && out);
    CC_REQUIRE(index >= 0 && static_cast<size_t>(index) < list->items.size());
    return guarded([&]() -> int32_t { return output(list->items[index], out); });
}

int32_t cc_make_segment(const double* a, const double* b, cc_shape** out)
{
    CC_REQUIRE(a && b && out);
    return guarded([&]() -> int32_t {
        BRepBuilderAPI_MakeEdge edge(point(a), point(b));
        if (!edge.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "degenerate line segment");
        }
        return output(edge.Edge(), out);
    });
}

int32_t cc_make_circle(const double* center, const double* normal, double radius, cc_shape** out)
{
    CC_REQUIRE(center && normal && out);
    CC_REQUIRE(radius > 0);
    return guarded([&]() -> int32_t {
        gp_Circ circle(gp_Ax2(point(center), direction(normal)), radius);
        return output(BRepBuilderAPI_MakeEdge(circle).Edge(), out);
    });
}

int32_t cc_make_arc(const double* center, const double* normal, const double* start, const double* end, cc_shape** out)
{
    CC_REQUIRE(center && normal && start && end && out);
    return guarded([&]() -> int32_t {
        const gp_Pnt c = point(center);
        const gp_Pnt s = point(start);
        const double radius = c.Distance(s);
        if (radius <= 0) {
            return fail(CC_ERR_ARGUMENT, "arc has zero radius");
        }
        // X axis towards the start point, so the arc starts at parameter 0.
        gp_Ax2 axes(c, direction(normal), gp_Vec(c, s));
        gp_Circ circle(axes, radius);
        GC_MakeArcOfCircle arc(circle, s, point(end), Standard_True);
        if (!arc.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "could not build arc");
        }
        return output(BRepBuilderAPI_MakeEdge(arc.Value()).Edge(), out);
    });
}

int32_t cc_make_compound(const cc_shape* const* shapes, int32_t count, cc_shape** out)
{
    CC_REQUIRE(out && count >= 0 && (count == 0 || shapes));
    return guarded([&]() -> int32_t {
        TopoDS_Compound compound;
        BRep_Builder builder;
        builder.MakeCompound(compound);
        for (int32_t i = 0; i < count; ++i) {
            CC_REQUIRE(shapes[i]);
            builder.Add(compound, shapes[i]->shape);
        }
        *out = new cc_shape {compound};
        return CC_OK;
    });
}

int32_t cc_shape_solids(const cc_shape* shape, cc_list** out)
{
    CC_REQUIRE(shape && out);
    return guarded([&]() -> int32_t {
        auto list = std::make_unique<cc_list>();
        TopTools_IndexedMapOfShape solids;
        TopExp::MapShapes(shape->shape, TopAbs_SOLID, solids);
        for (int i = 1; i <= solids.Extent(); ++i) {
            list->items.push_back(solids(i));
        }
        *out = list.release();
        return CC_OK;
    });
}

int32_t cc_transform(const cc_shape* shape, const double* m, cc_shape** out)
{
    CC_REQUIRE(shape && m && out);
    return guarded([&]() -> int32_t {
        gp_Trsf trsf;
        trsf.SetValues(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11]);
        return output(BRepBuilderAPI_Transform(shape->shape, trsf, Standard_True).Shape(), out);
    });
}

int32_t cc_planar_regions(const cc_shape* const* edges, int32_t count, const double* plane, cc_list** out)
{
    CC_REQUIRE(edges && plane && out && count > 0);
    return guarded([&]() -> int32_t {
        const gp_Ax3 axes(point(plane), direction(plane + 3), direction(plane + 6));
        const gp_Pln pln(axes);

        // A rectangle comfortably larger than the sketch; regions touching its
        // border are "outside" and dropped.
        Bnd_Box box;
        TopTools_ListOfShape tools;
        for (int32_t i = 0; i < count; ++i) {
            CC_REQUIRE(edges[i]);
            BRepBndLib::Add(edges[i]->shape, box);
            tools.Append(edges[i]->shape);
        }
        double xmin, ymin, zmin, xmax, ymax, zmax;
        box.Get(xmin, ymin, zmin, xmax, ymax, zmax);
        double umin = 1e100, umax = -1e100, vmin = 1e100, vmax = -1e100;
        for (double x : {xmin, xmax}) {
            for (double y : {ymin, ymax}) {
                for (double z : {zmin, zmax}) {
                    double u, v;
                    ElSLib::Parameters(pln, gp_Pnt(x, y, z), u, v);
                    umin = std::min(umin, u);
                    umax = std::max(umax, u);
                    vmin = std::min(vmin, v);
                    vmax = std::max(vmax, v);
                }
            }
        }
        const double margin = 0.1 * std::max(umax - umin, vmax - vmin) + 1.0;
        umin -= margin;
        umax += margin;
        vmin -= margin;
        vmax += margin;
        TopoDS_Face bounds = BRepBuilderAPI_MakeFace(pln, umin, umax, vmin, vmax).Face();

        BRepAlgoAPI_Splitter splitter;
        TopTools_ListOfShape arguments;
        arguments.Append(bounds);
        splitter.SetArguments(arguments);
        splitter.SetTools(tools);
        splitter.Build();
        if (!splitter.IsDone() || splitter.HasErrors()) {
            return fail(CC_ERR_GEOMETRY, "could not split sketch plane into regions");
        }

        const double borderTol = 1e-6 * (1.0 + margin);
        auto onBorder = [&](const TopoDS_Face& face) {
            for (TopExp_Explorer it(face, TopAbs_EDGE); it.More(); it.Next()) {
                gp_Pnt p;
                midpointVertex(TopoDS::Edge(it.Current()), p);
                double u, v;
                ElSLib::Parameters(pln, p, u, v);
                if (std::abs(u - umin) < borderTol || std::abs(u - umax) < borderTol || std::abs(v - vmin) < borderTol
                    || std::abs(v - vmax) < borderTol) {
                    return true;
                }
            }
            return false;
        };

        auto list = std::make_unique<cc_list>();
        TopTools_IndexedMapOfShape faces;
        TopExp::MapShapes(splitter.Shape(), TopAbs_FACE, faces);
        for (int i = 1; i <= faces.Extent(); ++i) {
            const TopoDS_Face& face = TopoDS::Face(faces(i));
            if (!onBorder(face)) {
                list->items.push_back(face);
            }
        }
        *out = list.release();
        return CC_OK;
    });
}

int32_t cc_face_contains(const cc_shape* face, const double* p, int32_t* inside)
{
    CC_REQUIRE(face && p && inside);
    CC_REQUIRE(face->shape.ShapeType() == TopAbs_FACE);
    return guarded([&]() -> int32_t {
        BRepClass_FaceClassifier classifier(TopoDS::Face(face->shape), point(p), 1e-7);
        *inside = classifier.State() == TopAbs_IN ? 1 : 0;
        return CC_OK;
    });
}

int32_t cc_fuse_faces(const cc_shape* const* faces, int32_t count, cc_shape** out)
{
    CC_REQUIRE(faces && out && count > 0);
    return guarded([&]() -> int32_t {
        if (count == 1) {
            return output(faces[0]->shape, out);
        }
        TopTools_ListOfShape arguments, tools;
        arguments.Append(faces[0]->shape);
        for (int32_t i = 1; i < count; ++i) {
            tools.Append(faces[i]->shape);
        }
        BRepAlgoAPI_Fuse fuse;
        fuse.SetArguments(arguments);
        fuse.SetTools(tools);
        fuse.Build();
        if (!fuse.IsDone() || fuse.HasErrors()) {
            return fail(CC_ERR_GEOMETRY, "could not unite profile regions");
        }
        // Merging walks the faces' edges, which may never end on broken geometry (see cc_boolean).
        if (!BRepCheck_Analyzer(fuse.Shape()).IsValid()) {
            return output(fuse.Shape(), out);
        }
        // Merge faces but keep edges, so every edge still maps to one sketch entity.
        ShapeUpgrade_UnifySameDomain unify(fuse.Shape(), Standard_False, Standard_True, Standard_False);
        unify.Build();
        return output(unify.Shape(), out);
    });
}

int32_t cc_edge_sources(const cc_shape* shape, const cc_shape* const* edges, int32_t count, int32_t* sources,
                        int32_t capacity)
{
    CC_REQUIRE(shape && sources && (count == 0 || edges));
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape map;
        TopExp::MapShapes(shape->shape, TopAbs_EDGE, map);
        CC_REQUIRE(capacity >= map.Extent());
        for (int i = 1; i <= map.Extent(); ++i) {
            gp_Pnt p;
            TopoDS_Shape probe = midpointVertex(TopoDS::Edge(map(i)), p);
            int32_t best = -1;
            double bestDistance = 1e-5;
            for (int32_t j = 0; j < count; ++j) {
                const double d = distance(probe, edges[j]->shape);
                if (d < bestDistance) {
                    best = j;
                    bestDistance = d;
                }
            }
            sources[i - 1] = best;
        }
        return CC_OK;
    });
}

}  // extern "C"

int32_t cc_mirror(const cc_shape* shape, double ox, double oy, double oz, double nx, double ny, double nz, cc_shape** out)
{
    CC_REQUIRE(shape && out);
    return guarded([&]() -> int32_t {
        gp_Trsf trsf;
        trsf.SetMirror(gp_Ax2(gp_Pnt(ox, oy, oz), gp_Dir(nx, ny, nz)));
        return output(BRepBuilderAPI_Transform(shape->shape, trsf, Standard_True).Shape(), out);
    });
}

int32_t cc_make_cone(double x, double y, double z, double nx, double ny, double nz, double r1, double r2, double height,
                     cc_shape** out)
{
    CC_REQUIRE(out);
    CC_REQUIRE(r1 >= 0 && r2 >= 0 && (r1 > 0 || r2 > 0) && height > 0);
    return guarded([&]() -> int32_t {
        return output(BRepPrimAPI_MakeCone(gp_Ax2(gp_Pnt(x, y, z), gp_Dir(nx, ny, nz)), r1, r2, height).Shape(), out);
    });
}

int32_t cc_sub_shape(const cc_shape* shape, int32_t kind, int32_t index, cc_shape** out)
{
    CC_REQUIRE(shape && out);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape map;
        TopExp::MapShapes(shape->shape, toTopAbs(kind), map);
        CC_REQUIRE(index >= 0 && index < map.Extent());
        return output(map(index + 1), out);
    });
}

int32_t cc_distance(const cc_shape* a, const cc_shape* b, double* distance, double* pa, double* pb)
{
    CC_REQUIRE(a && b && distance && pa && pb);
    return guarded([&]() -> int32_t {
        BRepExtrema_DistShapeShape extrema(a->shape, b->shape);
        if (!extrema.IsDone() || extrema.NbSolution() < 1) {
            throw Standard_Failure("distance computation failed");
        }
        *distance = extrema.Value();
        const gp_Pnt p = extrema.PointOnShape1(1);
        const gp_Pnt q = extrema.PointOnShape2(1);
        pa[0] = p.X(); pa[1] = p.Y(); pa[2] = p.Z();
        pb[0] = q.X(); pb[1] = q.Y(); pb[2] = q.Z();
        return CC_OK;
    });
}
