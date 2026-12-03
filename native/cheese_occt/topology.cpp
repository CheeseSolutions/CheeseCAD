// Per-face and per-edge geometric descriptions, used to resolve references.
#include "internal.h"

#include <BRepAdaptor_Curve.hxx>
#include <GCPnts_TangentialDeflection.hxx>
#include <BRepAdaptor_Surface.hxx>
#include <BRepGProp.hxx>
#include <BRepGProp_Face.hxx>
#include <BRepTools.hxx>
#include <BRep_Tool.hxx>
#include <GProp_GProps.hxx>
#include <TopExp.hxx>
#include <TopTools_IndexedDataMapOfShapeListOfShape.hxx>
#include <TopTools_IndexedMapOfShape.hxx>
#include <TopoDS.hxx>
#include <gp_Circ.hxx>
#include <gp_Cylinder.hxx>
#include <gp_Cone.hxx>
#include <gp_Lin.hxx>
#include <gp_Pln.hxx>
#include <gp_Sphere.hxx>
#include <gp_Torus.hxx>

using cc::store;

extern "C" {

int32_t cc_shape_faces_info(const cc_shape* shape, cc_face_info* infos, int32_t capacity, int32_t* count)
{
    CC_REQUIRE(shape && count);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape faces;
        TopExp::MapShapes(shape->shape, TopAbs_FACE, faces);
        *count = faces.Extent();
        if (capacity == 0) {
            return CC_OK;
        }
        CC_REQUIRE(infos && capacity >= faces.Extent());
        for (int i = 1; i <= faces.Extent(); ++i) {
            const TopoDS_Face& face = TopoDS::Face(faces(i));
            cc_face_info& info = infos[i - 1];
            info = {};

            GProp_GProps props;
            BRepGProp::SurfaceProperties(face, props);
            info.area = props.Mass();
            store(props.CentreOfMass().XYZ(), info.center);

            double umin, umax, vmin, vmax;
            BRepTools::UVBounds(face, umin, umax, vmin, vmax);
            gp_Pnt p;
            gp_Vec n;
            BRepGProp_Face(face).Normal((umin + umax) / 2, (vmin + vmax) / 2, p, n);
            if (n.Magnitude() > 1e-12) {
                store(n.Normalized().XYZ(), info.normal);
            }

            BRepAdaptor_Surface surface(face, Standard_False);
            switch (surface.GetType()) {
                case GeomAbs_Plane:
                    info.type = CC_SURFACE_PLANE;
                    store(n.Magnitude() > 1e-12 ? n.Normalized().XYZ() : surface.Plane().Axis().Direction().XYZ(),
                          info.axis);
                    store(props.CentreOfMass().XYZ(), info.origin);
                    break;
                case GeomAbs_Cylinder:
                    info.type = CC_SURFACE_CYLINDER;
                    store(surface.Cylinder().Axis().Direction().XYZ(), info.axis);
                    store(surface.Cylinder().Location().XYZ(), info.origin);
                    info.radius = surface.Cylinder().Radius();
                    break;
                case GeomAbs_Cone:
                    info.type = CC_SURFACE_CONE;
                    store(surface.Cone().Axis().Direction().XYZ(), info.axis);
                    store(surface.Cone().Location().XYZ(), info.origin);
                    info.radius = surface.Cone().RefRadius();
                    break;
                case GeomAbs_Sphere:
                    info.type = CC_SURFACE_SPHERE;
                    store(surface.Sphere().Location().XYZ(), info.origin);
                    info.radius = surface.Sphere().Radius();
                    break;
                case GeomAbs_Torus:
                    info.type = CC_SURFACE_TORUS;
                    store(surface.Torus().Axis().Direction().XYZ(), info.axis);
                    store(surface.Torus().Location().XYZ(), info.origin);
                    info.radius = surface.Torus().MajorRadius();
                    break;
                default: info.type = CC_SURFACE_OTHER; break;
            }
        }
        return CC_OK;
    });
}

int32_t cc_shape_edges_info(const cc_shape* shape, cc_edge_info* infos, int32_t capacity, int32_t* count)
{
    CC_REQUIRE(shape && count);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape edges, faces;
        TopExp::MapShapes(shape->shape, TopAbs_EDGE, edges);
        TopExp::MapShapes(shape->shape, TopAbs_FACE, faces);
        *count = edges.Extent();
        if (capacity == 0) {
            return CC_OK;
        }
        CC_REQUIRE(infos && capacity >= edges.Extent());

        TopTools_IndexedDataMapOfShapeListOfShape edgeFaces;
        TopExp::MapShapesAndUniqueAncestors(shape->shape, TopAbs_EDGE, TopAbs_FACE, edgeFaces);

        for (int i = 1; i <= edges.Extent(); ++i) {
            const TopoDS_Edge& edge = TopoDS::Edge(edges(i));
            cc_edge_info& info = infos[i - 1];
            info = {};
            info.face1 = info.face2 = -1;
            info.degenerated = BRep_Tool::Degenerated(edge) ? 1 : 0;

            const int dataIndex = edgeFaces.FindIndex(edge);
            if (dataIndex > 0) {
                int slot = 0;
                for (const TopoDS_Shape& f : edgeFaces(dataIndex)) {
                    const int faceIndex = faces.FindIndex(f) - 1;
                    if (slot == 0) {
                        info.face1 = faceIndex;
                    }
                    else if (slot == 1) {
                        info.face2 = faceIndex;
                    }
                    ++slot;
                }
            }
            if (info.degenerated) {
                info.type = CC_CURVE_OTHER;
                continue;
            }

            GProp_GProps props;
            BRepGProp::LinearProperties(edge, props);
            info.length = props.Mass();

            BRepAdaptor_Curve curve(edge);
            const double first = curve.FirstParameter();
            const double last = curve.LastParameter();
            store(curve.Value((first + last) / 2).XYZ(), info.middle);
            store(curve.Value(first).XYZ(), info.start);
            store(curve.Value(last).XYZ(), info.end);
            switch (curve.GetType()) {
                case GeomAbs_Line:
                    info.type = CC_CURVE_LINE;
                    store(curve.Line().Direction().XYZ(), info.direction);
                    break;
                case GeomAbs_Circle:
                    info.type = CC_CURVE_CIRCLE;
                    store(curve.Circle().Axis().Direction().XYZ(), info.direction);
                    store(curve.Circle().Location().XYZ(), info.center);
                    info.radius = curve.Circle().Radius();
                    break;
                case GeomAbs_Ellipse:
                    info.type = CC_CURVE_ELLIPSE;
                    store(curve.Ellipse().Axis().Direction().XYZ(), info.direction);
                    store(curve.Ellipse().Location().XYZ(), info.center);
                    break;
                default: info.type = CC_CURVE_OTHER; break;
            }
        }
        return CC_OK;
    });
}

}  // extern "C"

int32_t cc_edge_polylines(const cc_shape* shape, double linear_deflection, double angular_deflection, float* points,
                          int32_t point_capacity, int32_t* point_count, int32_t* starts, int32_t edge_capacity,
                          int32_t* edge_count)
{
    CC_REQUIRE(shape && point_count && edge_count);
    CC_REQUIRE(linear_deflection > 0 && angular_deflection > 0);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape edges;
        TopExp::MapShapes(shape->shape, TopAbs_EDGE, edges);
        std::vector<float> xyz;
        std::vector<int32_t> offsets {0};
        for (int i = 1; i <= edges.Extent(); ++i) {
            const TopoDS_Edge& edge = TopoDS::Edge(edges(i));
            if (!BRep_Tool::Degenerated(edge) && BRep_Tool::IsGeometric(edge)) {
                BRepAdaptor_Curve curve(edge);
                GCPnts_TangentialDeflection sampler(curve, angular_deflection, linear_deflection, 2);
                for (int k = 1; k <= sampler.NbPoints(); ++k) {
                    const gp_Pnt p = sampler.Value(k);
                    xyz.insert(xyz.end(),
                               {static_cast<float>(p.X()), static_cast<float>(p.Y()), static_cast<float>(p.Z())});
                }
            }
            offsets.push_back(static_cast<int32_t>(xyz.size() / 3));
        }
        *point_count = static_cast<int32_t>(xyz.size() / 3);
        *edge_count = edges.Extent();
        if (points && point_capacity >= *point_count) {
            std::copy(xyz.begin(), xyz.end(), points);
        }
        if (starts && edge_capacity >= *edge_count) {
            std::copy(offsets.begin(), offsets.end(), starts);
        }
        return CC_OK;
    });
}

int32_t cc_shape_vertices(const cc_shape* shape, double* xyz, int32_t capacity, int32_t* count)
{
    CC_REQUIRE(shape && count);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape vertices;
        TopExp::MapShapes(shape->shape, TopAbs_VERTEX, vertices);
        *count = vertices.Extent();
        if (xyz && capacity >= *count) {
            for (int i = 1; i <= vertices.Extent(); ++i) {
                cc::store(BRep_Tool::Pnt(TopoDS::Vertex(vertices(i))).XYZ(), xyz + 3 * (i - 1));
            }
        }
        return CC_OK;
    });
}
