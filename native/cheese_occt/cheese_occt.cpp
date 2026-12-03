#include "cheese_occt.h"

#include <algorithm>
#include <exception>
#include <memory>
#include <string>
#include <vector>

#include <BRepAlgoAPI_Common.hxx>
#include <BRepAlgoAPI_Cut.hxx>
#include <BRepAlgoAPI_Fuse.hxx>
#include <BRepBndLib.hxx>
#include <BRepCheck_Analyzer.hxx>
#include <BRepFilletAPI_MakeFillet.hxx>
#include <BRepGProp.hxx>
#include <BRepMesh_IncrementalMesh.hxx>
#include <BRepPrimAPI_MakeBox.hxx>
#include <BRepPrimAPI_MakeCylinder.hxx>
#include <BRepTools.hxx>
#include <BRep_Builder.hxx>
#include <BRep_Tool.hxx>
#include <Bnd_Box.hxx>
#include <GProp_GProps.hxx>
#include <IFSelect_ReturnStatus.hxx>
#include <Poly_Triangulation.hxx>
#include <STEPControl_Reader.hxx>
#include <STEPControl_Writer.hxx>
#include <StlAPI_Writer.hxx>
#include <Standard_Failure.hxx>
#include <TopExp.hxx>
#include <TopExp_Explorer.hxx>
#include <TopLoc_Location.hxx>
#include <TopTools_IndexedMapOfShape.hxx>
#include <TopoDS.hxx>
#include <TopoDS_Face.hxx>
#include <TopoDS_Shape.hxx>
#include <gp_Ax2.hxx>

struct cc_shape
{
    TopoDS_Shape shape;
};

struct cc_mesh
{
    std::vector<float> positions;
    std::vector<float> normals;
    std::vector<uint32_t> indices;
    std::vector<int32_t> triangleFaces;
};

namespace
{
thread_local std::string g_lastError;

int32_t fail(int32_t code, const std::string& message)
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

int32_t output(const TopoDS_Shape& shape, cc_shape** out)
{
    if (shape.IsNull()) {
        return fail(CC_ERR_GEOMETRY, "operation produced an empty shape");
    }
    *out = new cc_shape {shape};
    return CC_OK;
}

template<typename Op>
int32_t boolean(const cc_shape* a, const cc_shape* b, cc_shape** out, const char* name)
{
    if (!a || !b || !out) {
        return fail(CC_ERR_ARGUMENT, "null argument");
    }
    return guarded([&]() -> int32_t {
        Op op(a->shape, b->shape);
        if (!op.IsDone() || op.HasErrors()) {
            return fail(CC_ERR_GEOMETRY, std::string(name) + " failed");
        }
        return output(op.Shape(), out);
    });
}

TopAbs_ShapeEnum toTopAbs(int32_t kind)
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
}  // namespace

#define CC_REQUIRE(cond) \
    if (!(cond)) \
    return fail(CC_ERR_ARGUMENT, "invalid argument: " #cond)

extern "C" {

const char* cc_last_error(void)
{
    return g_lastError.c_str();
}

void cc_shape_free(cc_shape* shape)
{
    delete shape;
}

int32_t cc_make_box(double x, double y, double z, double dx, double dy, double dz, cc_shape** out)
{
    CC_REQUIRE(out);
    CC_REQUIRE(dx > 0 && dy > 0 && dz > 0);
    return guarded([&]() -> int32_t { return output(BRepPrimAPI_MakeBox(gp_Pnt(x, y, z), dx, dy, dz).Shape(), out); });
}

int32_t cc_make_cylinder(double x, double y, double z, double nx, double ny, double nz, double radius,
                         double height, cc_shape** out)
{
    CC_REQUIRE(out);
    CC_REQUIRE(radius > 0 && height > 0);
    return guarded([&]() -> int32_t {
        gp_Ax2 axis(gp_Pnt(x, y, z), gp_Dir(nx, ny, nz));
        return output(BRepPrimAPI_MakeCylinder(axis, radius, height).Shape(), out);
    });
}

int32_t cc_boolean_fuse(const cc_shape* a, const cc_shape* b, cc_shape** out)
{
    return boolean<BRepAlgoAPI_Fuse>(a, b, out, "fuse");
}

int32_t cc_boolean_cut(const cc_shape* a, const cc_shape* b, cc_shape** out)
{
    return boolean<BRepAlgoAPI_Cut>(a, b, out, "cut");
}

int32_t cc_boolean_common(const cc_shape* a, const cc_shape* b, cc_shape** out)
{
    return boolean<BRepAlgoAPI_Common>(a, b, out, "common");
}

int32_t cc_fillet_all_edges(const cc_shape* shape, double radius, cc_shape** out)
{
    CC_REQUIRE(shape && out);
    CC_REQUIRE(radius > 0);
    return guarded([&]() -> int32_t {
        BRepFilletAPI_MakeFillet fillet(shape->shape);
        TopTools_IndexedMapOfShape edges;
        TopExp::MapShapes(shape->shape, TopAbs_EDGE, edges);
        for (int i = 1; i <= edges.Extent(); ++i) {
            fillet.Add(radius, TopoDS::Edge(edges(i)));
        }
        fillet.Build();
        if (!fillet.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "fillet failed");
        }
        return output(fillet.Shape(), out);
    });
}

int32_t cc_shape_is_valid(const cc_shape* shape, int32_t* valid)
{
    CC_REQUIRE(shape && valid);
    return guarded([&]() -> int32_t {
        *valid = BRepCheck_Analyzer(shape->shape).IsValid() ? 1 : 0;
        return CC_OK;
    });
}

int32_t cc_shape_count(const cc_shape* shape, int32_t kind, int32_t* count)
{
    CC_REQUIRE(shape && count);
    CC_REQUIRE(kind >= CC_KIND_SOLID && kind <= CC_KIND_VERTEX);
    return guarded([&]() -> int32_t {
        TopTools_IndexedMapOfShape map;
        TopExp::MapShapes(shape->shape, toTopAbs(kind), map);
        *count = map.Extent();
        return CC_OK;
    });
}

int32_t cc_shape_volume(const cc_shape* shape, double* volume)
{
    CC_REQUIRE(shape && volume);
    return guarded([&]() -> int32_t {
        GProp_GProps props;
        BRepGProp::VolumeProperties(shape->shape, props);
        *volume = props.Mass();
        return CC_OK;
    });
}

int32_t cc_shape_area(const cc_shape* shape, double* area)
{
    CC_REQUIRE(shape && area);
    return guarded([&]() -> int32_t {
        GProp_GProps props;
        BRepGProp::SurfaceProperties(shape->shape, props);
        *area = props.Mass();
        return CC_OK;
    });
}

int32_t cc_shape_bounds(const cc_shape* shape, double* box)
{
    CC_REQUIRE(shape && box);
    return guarded([&]() -> int32_t {
        Bnd_Box bounds;
        BRepBndLib::AddOptimal(shape->shape, bounds, Standard_False);
        if (bounds.IsVoid()) {
            return fail(CC_ERR_GEOMETRY, "shape has no bounds");
        }
        bounds.Get(box[0], box[1], box[2], box[3], box[4], box[5]);
        return CC_OK;
    });
}

int32_t cc_write_step(const cc_shape* shape, const char* path)
{
    CC_REQUIRE(shape && path);
    return guarded([&]() -> int32_t {
        STEPControl_Writer writer;
        if (writer.Transfer(shape->shape, STEPControl_AsIs) != IFSelect_RetDone) {
            return fail(CC_ERR_GEOMETRY, "STEP transfer failed");
        }
        if (writer.Write(path) != IFSelect_RetDone) {
            return fail(CC_ERR_IO, std::string("could not write STEP file: ") + path);
        }
        return CC_OK;
    });
}

int32_t cc_read_step(const char* path, cc_shape** out)
{
    CC_REQUIRE(path && out);
    return guarded([&]() -> int32_t {
        STEPControl_Reader reader;
        if (reader.ReadFile(path) != IFSelect_RetDone) {
            return fail(CC_ERR_IO, std::string("could not read STEP file: ") + path);
        }
        if (reader.TransferRoots() == 0) {
            return fail(CC_ERR_GEOMETRY, "STEP file contains no transferable shapes");
        }
        return output(reader.OneShape(), out);
    });
}

int32_t cc_write_brep(const cc_shape* shape, const char* path)
{
    CC_REQUIRE(shape && path);
    return guarded([&]() -> int32_t {
        if (!BRepTools::Write(shape->shape, path)) {
            return fail(CC_ERR_IO, std::string("could not write BREP file: ") + path);
        }
        return CC_OK;
    });
}

int32_t cc_read_brep(const char* path, cc_shape** out)
{
    CC_REQUIRE(path && out);
    return guarded([&]() -> int32_t {
        TopoDS_Shape shape;
        BRep_Builder builder;
        if (!BRepTools::Read(shape, path, builder)) {
            return fail(CC_ERR_IO, std::string("could not read BREP file: ") + path);
        }
        return output(shape, out);
    });
}

int32_t cc_write_stl(const cc_shape* shape, const char* path, double linear_deflection,
                     double angular_deflection, int32_t binary)
{
    CC_REQUIRE(shape && path);
    CC_REQUIRE(linear_deflection > 0 && angular_deflection > 0);
    return guarded([&]() -> int32_t {
        // Mesh a copy so the caller's shape keeps whatever triangulation it had.
        TopoDS_Shape copy = shape->shape;
        BRepMesh_IncrementalMesh mesher(copy, linear_deflection, Standard_False, angular_deflection, Standard_True);
        if (!mesher.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "meshing failed");
        }
        StlAPI_Writer writer;
        writer.ASCIIMode() = binary ? Standard_False : Standard_True;
        if (!writer.Write(copy, path)) {
            return fail(CC_ERR_IO, std::string("could not write STL file: ") + path);
        }
        return CC_OK;
    });
}

int32_t cc_mesh_create(const cc_shape* shape, double linear_deflection, double angular_deflection, cc_mesh** out)
{
    CC_REQUIRE(shape && out);
    CC_REQUIRE(linear_deflection > 0 && angular_deflection > 0);
    return guarded([&]() -> int32_t {
        BRepMesh_IncrementalMesh mesher(shape->shape, linear_deflection, Standard_False, angular_deflection,
                                        Standard_True);
        if (!mesher.IsDone()) {
            return fail(CC_ERR_GEOMETRY, "meshing failed");
        }

        auto mesh = std::make_unique<cc_mesh>();
        TopTools_IndexedMapOfShape faces;
        TopExp::MapShapes(shape->shape, TopAbs_FACE, faces);
        for (int faceIndex = 1; faceIndex <= faces.Extent(); ++faceIndex) {
            const TopoDS_Face& face = TopoDS::Face(faces(faceIndex));
            TopLoc_Location location;
            Handle(Poly_Triangulation) triangulation = BRep_Tool::Triangulation(face, location);
            if (triangulation.IsNull()) {
                continue;
            }
            if (!triangulation->HasNormals()) {
                triangulation->ComputeNormals();
            }
            const gp_Trsf transform = location.Transformation();
            const bool reversed = face.Orientation() == TopAbs_REVERSED;
            const auto base = static_cast<uint32_t>(mesh->positions.size() / 3);

            for (int i = 1; i <= triangulation->NbNodes(); ++i) {
                gp_Pnt p = triangulation->Node(i).Transformed(transform);
                gp_Dir n = triangulation->Normal(i).Transformed(transform);
                if (reversed) {
                    n.Reverse();
                }
                mesh->positions.insert(mesh->positions.end(),
                                       {static_cast<float>(p.X()), static_cast<float>(p.Y()), static_cast<float>(p.Z())});
                mesh->normals.insert(mesh->normals.end(),
                                     {static_cast<float>(n.X()), static_cast<float>(n.Y()), static_cast<float>(n.Z())});
            }
            for (int i = 1; i <= triangulation->NbTriangles(); ++i) {
                int a, b, c;
                triangulation->Triangle(i).Get(a, b, c);
                if (reversed) {
                    std::swap(b, c);
                }
                mesh->indices.insert(mesh->indices.end(),
                                     {base + static_cast<uint32_t>(a - 1), base + static_cast<uint32_t>(b - 1),
                                      base + static_cast<uint32_t>(c - 1)});
                mesh->triangleFaces.push_back(faceIndex - 1);
            }
        }
        *out = mesh.release();
        return CC_OK;
    });
}

void cc_mesh_free(cc_mesh* mesh)
{
    delete mesh;
}

int32_t cc_mesh_counts(const cc_mesh* mesh, int32_t* vertex_count, int32_t* triangle_count)
{
    CC_REQUIRE(mesh && vertex_count && triangle_count);
    *vertex_count = static_cast<int32_t>(mesh->positions.size() / 3);
    *triangle_count = static_cast<int32_t>(mesh->indices.size() / 3);
    return CC_OK;
}

int32_t cc_mesh_copy(const cc_mesh* mesh, float* positions, float* normals, uint32_t* indices,
                     int32_t* triangle_faces)
{
    CC_REQUIRE(mesh);
    if (positions) {
        std::copy(mesh->positions.begin(), mesh->positions.end(), positions);
    }
    if (normals) {
        std::copy(mesh->normals.begin(), mesh->normals.end(), normals);
    }
    if (indices) {
        std::copy(mesh->indices.begin(), mesh->indices.end(), indices);
    }
    if (triangle_faces) {
        std::copy(mesh->triangleFaces.begin(), mesh->triangleFaces.end(), triangle_faces);
    }
    return CC_OK;
}

}  // extern "C"
