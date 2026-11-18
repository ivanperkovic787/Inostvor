using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Inostvor.Core.Model.Geometry;

namespace Inostvor.Core.Services;

/// <summary>
/// Registar podrijetla postavljenih kontura po INSTANCI (slabe reference: zapis nestaje s konturom). Upisuje ga
/// <see cref="PlacedContourCache"/> pri izgradnji postavljenih kontura; čita ga prikaz scene da bi za komad koji se pomiče
/// iskoristio dijeljeni orijentirani indeks umjesto izgradnje novog stabla po okviru.
/// </summary>
public static class PlacedContourOrigins
{
    private static readonly ConditionalWeakTable<Contour, PlacedContourOrigin> Table = new();

    /// <summary>Podrijetlo konture, ako ga je upisao <see cref="PlacedContourCache"/>.</summary>
    public static bool TryGet(Contour contour, [NotNullWhen(true)] out PlacedContourOrigin? origin)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return Table.TryGetValue(contour, out origin);
    }

    internal static void Register(Contour contour, PlacedContourOrigin origin) => Table.AddOrUpdate(contour, origin);
}
