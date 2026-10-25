using System.Globalization;

namespace Inostvor.Cad;

/// <summary>Razina na kojoj izvorni crtež nosi atribut koji CAD model ne cuva.</summary>
public enum CadAttributeLossScope
{
    /// <summary>Atribut modeliranog entiteta (boja, tip linije, debljina, ...).</summary>
    Entity,

    /// <summary>Svojstvo sloja koje <see cref="CadLayer"/> ne cuva (tip linije, debljina, 24-bitna boja, "ne ispisuj").</summary>
    Layer,
}

/// <summary>
/// Evidencija gubitka atributa (po uzoru na <see cref="UnsupportedEntity"/>): koliko entiteta ili slojeva izvornog crteza
/// nosi atribut koji model ne cuva, pa ce nestati u izvezenoj datoteci. Nista se ne mijenja u geometriji.
/// </summary>
/// <param name="Scope">Entitet ili sloj.</param>
/// <param name="Attribute">Naziv atributa (npr. "boja", "tip linije (ByBlock)").</param>
/// <param name="Count">Broj entiteta odnosno slojeva zahvacenih ovim atributom.</param>
public sealed record CadAttributeLossItem(CadAttributeLossScope Scope, string Attribute, int Count);

/// <summary>Tekst upozorenja o gubitku atributa — jedan izvor za citanje (viewer) i izvoz (<see cref="CadExportPolicy"/>).</summary>
public static class CadAttributeLossText
{
    public static IReadOnlyList<string> Describe(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var lines = new List<string>();
        var entity = document.AttributeLoss.Where(i => i.Scope == CadAttributeLossScope.Entity).Select(Item).ToList();
        if (entity.Count > 0)
        {
            // Brojke se bilježe pri otvaranju i ne prate uklanjanje entiteta. Nakon uklanjanja omjer „X od N" bio bi netočan
            // (brojnik zastario, nazivnik trenutačan), pa se ne ispisuje; brojke se izričito vežu uz stanje pri otvaranju.
            // Bez uklanjanja tekst je ostao potpuno isti.
            lines.Add(document.RemovedEntityCount > 0
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"Atributi entiteta koji se ne prenose u izvoz: {string.Join(", ", entity)}. Brojke vrijede za crtež pri otvaranju; od tada {RemovedPhrase(document.RemovedEntityCount)}, pa stvarni broj može biti manji.")
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"Atributi entiteta koji se NE prenose u izvoz: {string.Join(", ", entity)} (zahvaćeno entiteta: {document.EntitiesWithAttributeLoss} od {document.Entities.Count})."));
        }

        var layer = document.AttributeLoss.Where(i => i.Scope == CadAttributeLossScope.Layer).Select(Item).ToList();
        if (layer.Count > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Svojstva slojeva koja se NE prenose u izvoz: {string.Join(", ", layer)}."));
        }

        return lines.AsReadOnly();
    }

    /// <summary>
    /// Gramatički ispravan oblik: 1, 21, 31… „je uklonjen N entitet"; 2–4, 22–24… „su uklonjena N entiteta";
    /// 5–20, 25–30… (i 11–14 uz bilo koju desetku više) „je uklonjeno N entiteta".
    /// </summary>
    private static string RemovedPhrase(int count)
    {
        var lastTwo = count % 100;
        var last = count % 10;
        var teen = lastTwo is >= 11 and <= 14;
        if (!teen && last == 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"je uklonjen {count} entitet");
        }

        if (!teen && last is >= 2 and <= 4)
        {
            return string.Create(CultureInfo.InvariantCulture, $"su uklonjena {count} entiteta");
        }

        return string.Create(CultureInfo.InvariantCulture, $"je uklonjeno {count} entiteta");
    }

    private static string Item(CadAttributeLossItem i) => string.Create(CultureInfo.InvariantCulture, $"{i.Attribute} × {i.Count}");
}
