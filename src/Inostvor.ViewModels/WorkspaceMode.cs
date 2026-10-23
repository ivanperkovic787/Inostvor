namespace Inostvor.ViewModels;

/// <summary>
/// ADR-035 Inc 2·C: radni način glavnog prozora. <see cref="Job"/> = puni pregled (Explorer/Canvas/
/// Properties/galerija). <see cref="SinglePart"/> = radni prostor jednog dijela (u 2·C-2 placeholder,
/// stvarni Single Part canvas dolazi u 2·C-3). Prijelaz je SAMO promjena moda — Job state se ne dira.
/// </summary>
public enum WorkspaceMode
{
    Job,
    SinglePart,

    /// <summary>
    /// Nesting N1: slaganje dijelova na limove. Dijelovi su grupirani po `Stroj · Materijal · Debljina`
    /// (Manufacturing Group), jer lim ima JEDAN stroj, jedan materijal i jednu debljinu.
    ///
    /// Nije preglednik nego mjesto UREĐIVANJA — klasifikacija promijenjena ovdje piše na `Part` i preživi
    /// spremanje, isto kao iz Properties ili Single Parta (odluka korisnika, ADR-033: Part je autoritet).
    /// </summary>
    Nesting,

    /// <summary>
    /// C1 izrez 2: SAMO-CITANJE CAD pregled (ADR-048 §14). Ne dira JOB; globalne naredbe (Undo/Redo/Delete)
    /// u ovom modu ne smiju djelovati na JOB.
    /// </summary>
    Cad,
}
