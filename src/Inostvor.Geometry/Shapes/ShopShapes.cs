using Inostvor.Core.Abstractions;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Novi (radionički) katalog predložaka: oblici koji se stvarno režu u radionici, s Lantek oznakama mjera i shemom s kotama.
/// Stari katalog (<see cref="ShapeLibrary"/> i standardni oblici) ostaje registriran radi starih pozicija (UI ga prikazuje kao „Ostalo").
/// </summary>
internal static class ShopShapes
{
    public static IReadOnlyList<IShapeTemplate> Create()
        =>
        [
            .. ShopRectPlates.Create(),
            .. ShopProfiles.Create(),
            .. ShopTriangles.Create(),
            .. ShopLugsLinks.Create(),
            .. ShopRings.Create(),
            .. ShopDevelopments.Create(),
        ];
}
