using SkiaSharp;

namespace Inostvor.Rendering;

/// <summary>
/// Boja pozicije (Nesting N1) — svaka pozicija dobiva svoju, i **ista je svugdje**: u popisu grupa, na
/// sličici i kasnije na limu. Isti obrazac kao Lantekov „Color display", gdje se dio u listi i dio u
/// rasporedu prepoznaju po boji.
///
/// ZAŠTO ČISTA FUNKCIJA, a ne dodijeljena i spremljena boja: boja mora biti identična u dva prikaza koja se
/// grade neovisno (Nesting popis i lim), preživjeti reotvaranje projekta i ne tražiti novo polje u modelu ni
/// migraciju. Izvedena iz <c>Part.Id</c> ona je sve to besplatno — isti dio, ista boja, uvijek.
///
/// Hash je namjerno RUČNI, ne <c>Guid.GetHashCode()</c>: taj nije stabilan između pokretanja procesa, pa bi
/// se boje mijenjale pri svakom startu aplikacije.
///
/// Boja NE zamjenjuje obris. Obris i dalje nosi vrstu konture (vanjska / rupa / otvorena) — boja identificira
/// POZICIJU, obris govori što je što unutar nje. Dva različita podatka, dva kanala.
/// </summary>
public static class PartColor
{
    /// <summary>Zlatni kut — susjedne vrijednosti daju maksimalno razmaknute nijanse.</summary>
    private const float GoldenAngleDegrees = 137.507f;

    /// <summary>
    /// Boja ispune za poziciju. Poluprozirna po zadanom, da se kroz nju vide obrisi i rupe.
    /// </summary>
    public static SKColor For(Guid partId, byte alpha = 0x59)
    {
        Span<byte> bytes = stackalloc byte[16];
        _ = partId.TryWriteBytes(bytes);

        var seed = 0u;
        foreach (var b in bytes)
        {
            seed = unchecked((seed * 31u) + b);
        }

        // Modulo prije množenja: float bi na velikim vrijednostima izgubio preciznost i nijanse bi se zbile.
        var hue = (seed % 1000u) * GoldenAngleDegrees % 360f;
        return SKColor.FromHsl(hue, 62f, 58f).WithAlpha(alpha);
    }
}
