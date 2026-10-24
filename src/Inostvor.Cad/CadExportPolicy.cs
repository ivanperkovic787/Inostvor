namespace Inostvor.Cad;

/// <summary>Ishod procjene izvoza (ADR-048 §1a t. 3).</summary>
/// <param name="Allowed">Izvoz je dopušten (uz eventualnu potvrdu).</param>
/// <param name="RequiresAcknowledgement">Korisnik mora izričito potvrditi gubitak nepodržanih entiteta.</param>
/// <param name="RefusalReason">Razlog odbijanja kad <paramref name="Allowed"/> je false.</param>
/// <param name="Warnings">Upozorenja za prikaz prije izvoza (tipovi i brojevi nepodržanih entiteta).</param>
public sealed record CadExportAssessment(bool Allowed, bool RequiresAcknowledgement, string? RefusalReason, IReadOnlyList<string> Warnings);

/// <summary>
/// Pravila zaštite izvornika (ADR-048 §1a): izvor se NE prepisuje u C1; izvoz ide samo u novu datoteku, a nepodržani
/// entiteti ne smiju nestati bez izričite potvrde.
/// </summary>
public static class CadExportPolicy
{
    /// <summary>C1: prepisivanje izvorne datoteke nije dopušteno ni uz potvrdu.</summary>
    public const bool CanOverwriteSource = false;

    public static CadExportAssessment Assess(CadDocument document, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        if (IsSamePath(document.SourcePath, destinationPath))
        {
            return new CadExportAssessment(false, false,
                "Odredište je izvorna datoteka. Izvorni crtež se ne prepisuje; odaberi novu datoteku.", []);
        }

        // Zaštita izvornika NE smije ovisiti samo o usporedbi putanja: poveznice, prečaci, drugi nazivi i velika/mala slova.
        // Ako se ne može pouzdano utvrditi da odredište nije izvor, zapis se ODBIJA.
        switch (SourceIdentity.Compare(document.SourcePath, destinationPath))
        {
            case SourceIdentity.Result.Same:
                return new CadExportAssessment(false, false,
                    "Odredište je ista datoteka kao izvor (poveznica ili drugi naziv). Odaberi novu datoteku.", []);
            case SourceIdentity.Result.Unknown:
                return new CadExportAssessment(false, false,
                    "Nije moguće pouzdano utvrditi da odredište nije izvorna datoteka (poveznica, zaključana ili nedostupna datoteka). " +
                    "Zapis je odbijen radi zaštite izvornog crteža; odaberi drugu datoteku.", []);
        }

        // Izrez 6a: SPLINE se samo prikazuje. Izvoz se odbija IZRIJEKOM (ne izostavlja se i ne pretvara u polilinije).
        var splines = document.Entities.OfType<CadSpline>().Count();
        if (splines > 0)
        {
            return new CadExportAssessment(false, false,
                $"Crtež sadrži SPLINE × {splines}. CAD ih za sada samo prikazuje; izvoz SPLINE-a nije podržan i odbijen je u cijelosti (ništa se ne izostavlja ni pretvara u polilinije).",
                []);
        }

        var warnings = new List<string>();
        foreach (var s in document.UnsupportedSummary())
        {
            warnings.Add($"{s.TypeName} × {s.Count}: neće postojati u izvezenoj datoteci.");
        }

        // Atributi koje model ne cuva (boja/tip linije/debljina ...): izvoz ih ne prenosi, pa traži izričitu potvrdu.
        warnings.AddRange(CadAttributeLossText.Describe(document));

        return new CadExportAssessment(true, warnings.Count > 0, null, warnings.AsReadOnly());
    }

    private static bool IsSamePath(string? source, string destination)
    {
        if (string.IsNullOrEmpty(source))
        {
            return false;
        }

        return string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase);
    }
}
