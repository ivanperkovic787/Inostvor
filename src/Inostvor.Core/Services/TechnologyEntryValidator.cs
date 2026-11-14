using Inostvor.Core.Model.Library;

namespace Inostvor.Core.Services;

/// <summary>
/// JEDINA (Core) validacija UREĐIVANJA <see cref="TechnologyEntry"/> — isti obrazac kao
/// <see cref="ConditionRuleDefValidator"/>: pravila žive u domeni, VM ih samo izlaže i gejta Spremi.
///
/// Nastalo iz nalaza 3.1 (ručni prolaz 2026-09-03): prazan <c>NumberBox</c> daje <c>double.NaN</c>, koji je
/// neserijalizabilan u JSON, pa je spremanje tehnologije RUŠILO aplikaciju. NaN se zaustavlja OVDJE, na granici
/// domene — ne u JSON sloju (tamo bi i dalje bila iznimka, samo s ljepšom porukom).
///
/// OPSEG: samo polja koja editor IZLAŽE. Polja koja <c>TechnologyEditorViewModel.ToEntry</c> prenosi
/// nepromijenjena iz izvornika (RapidRate, tolerancije, CutOrderStrategyId) namjerno se NE validiraju —
/// korisnik ih ne može ispraviti u UI-ju, pa bi greška na njima trajno zaključala Spremi bez izlaza.
///
/// NE validira se pri ČITANJU iz repozitorija: postojeći zapisi ostaju čitljivi bez obzira na sadržaj.
/// </summary>
public static class TechnologyEntryValidator
{
    public static ValidationResult Validate(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var errors = new List<string>();
        var s = entry.Settings;

        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            errors.Add("Naziv tehnologije ne smije biti prazan.");
        }

        // Redoslijed prati raspored polja u editoru — poruka i pogled se poklapaju.
        // Debljina i Feed moraju biti > 0: debljina je ključ lookupa (Materijal + Debljina), a feed 0 znači
        // „rezanje bez pomaka" — nijedno nema korisno značenje u tehnologiji rezanja.
        Positive("Debljina (mm)", entry.ThicknessMm, errors);
        NonNegative("Amperaža (A)", entry.Amperage, errors);
        NonNegative("Kerf (mm)", s.KerfWidth, errors);
        Positive("Feed (mm/min)", s.FeedRate, errors);
        NonNegative("Pierce delay (s)", s.PierceTime, errors);
        NonNegative("Pierce visina (mm)", s.PierceHeight, errors);
        NonNegative("Cut visina (mm)", s.CutHeight, errors);
        NonNegative("Ulaz duž. (mm)", s.LeadInLength, errors);
        NonNegative("Izlaz duž. (mm)", s.LeadOutLength, errors);
        NonNegative("Overcut (mm)", s.OvercutLength, errors);
        if (entry.EdgeMarginMm is { } margina)
        {
            NonNegative("Margina od ruba (mm)", margina, errors);
        }

        if (entry.PartSpacingMm is { } razmak)
        {
            NonNegative("Razmak komada (mm)", razmak, errors);
        }

        if (entry.DensityKgPerM3 is { } gustoca)
        {
            Positive("Gustoća (kg/m³)", gustoca, errors);
        }

        return errors.Count == 0 ? ValidationResult.Valid : new ValidationResult { Errors = errors };
    }

    private static void Positive(string label, double value, List<string> errors)
    {
        if (!IsFinite(label, value, errors))
        {
            return;
        }

        if (value <= 0.0)
        {
            errors.Add($"{label} — vrijednost mora biti veća od 0.");
        }
    }

    private static void NonNegative(string label, double value, List<string> errors)
    {
        if (!IsFinite(label, value, errors))
        {
            return;
        }

        if (value < 0.0)
        {
            errors.Add($"{label} — vrijednost ne smije biti negativna.");
        }
    }

    /// <summary>
    /// Hvata i NaN i ±∞. NaN je stvarni okidač pada: prazan <c>NumberBox</c> ga zapisuje kroz TwoWay binding,
    /// pa korisnik vidi prazno polje, a model nosi vrijednost koja se ne može serijalizirati.
    /// </summary>
    private static bool IsFinite(string label, double value, List<string> errors)
    {
        if (double.IsFinite(value))
        {
            return true;
        }

        errors.Add($"{label} — vrijednost nije upisana.");
        return false;
    }
}
