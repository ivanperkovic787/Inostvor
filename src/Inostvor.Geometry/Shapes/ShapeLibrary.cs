using Inostvor.Core.Abstractions;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Proširena biblioteka parametarskih oblika (uz osnovnih sedam): poligoni i zvijezde, krivulje,
/// profili, ploče i prirubnice, zupčanici i glavčine, nosači i dekorativni oblici. Svaki oblik je
/// podatkovno definiran (<see cref="DataShape"/>) i ide kroz isti cjevovod kao DXF.
/// </summary>
internal static class ShapeLibrary
{
    public static IReadOnlyList<IShapeTemplate> Create()
    {
        var all = new List<IShapeTemplate>();
        all.AddRange(PolygonShapes.All());
        all.AddRange(CurveShapes.All());
        all.AddRange(ProfileShapes.All());
        all.AddRange(PlateShapes.All());
        all.AddRange(GearShapes.All());
        all.AddRange(BracketShapes.All());
        all.AddRange(DecorShapes.All());
        return all;
    }
}
