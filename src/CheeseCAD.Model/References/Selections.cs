using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.References;

/// <summary>A face of a body at some point of the timeline.</summary>
public readonly record struct FaceRef(Body Body, int Index)
{
    public FaceInfo Info => Body.Faces[Index];
    public IReadOnlySet<string> Names => Body.FaceNames[Index];
}

/// <summary>An edge of a body at some point of the timeline.</summary>
public readonly record struct EdgeRef(Body Body, int Index)
{
    public EdgeInfo Info => Body.Edges[Index];
}
