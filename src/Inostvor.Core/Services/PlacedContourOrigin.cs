using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Podrijetlo postavljene konture: orijentirani indeks njezine izvorne konture i pomak kojim je postavljena
/// (svjetska kontura = orijentirani oblik + <see cref="Translation"/>). Zapis je samo TVRDNJA domaćina; potrošač je
/// dužan provjeriti da se svjetski okviri doista podudaraju (a ako ne, koristi vlastiti indeks).
/// </summary>
public sealed class PlacedContourOrigin
{
    internal PlacedContourOrigin(OrientedContourIndex local, Point2 translation)
    {
        Local = local;
        Translation = translation;
    }

    /// <summary>Indeks izvorne konture u orijentiranom okviru (dijeli se među pozicijama istog dijela i rotacije).</summary>
    public OrientedContourIndex Local { get; }

    /// <summary>Pomak pozicije na limu (mm).</summary>
    public Point2 Translation { get; }
}
