using Inostvor.Core.Model.Machines;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-033 korak 4: batch klasifikacija za uvoz DXF-a (Stroj / Materijal / Debljina / Količina) — primjenjuje
/// se na SVE dijelove tog uvoza kao default; per-part korekcija ostaje u Properties. Stroj = kontroler
/// (postprocesor, ADR-034); tehnologija se bira kasnije po materijalu+debljini.
/// </summary>
public sealed record ImportClassification
{
    public MachineProfile? Machine { get; init; }

    public string Material { get; init; } = "";

    public double ThicknessMm { get; init; }

    public int Quantity { get; init; } = 1;
}

/// <summary>
/// ADR-033: dijalog klasifikacije pri uvozu. App implementacija prikaže ContentDialog i vrati odabir, ILI
/// <c>null</c> ako je korisnik odustao (tada se uvoz preskače).
/// </summary>
public interface IImportClassificationDialog
{
    Task<ImportClassification?> AskAsync();
}
