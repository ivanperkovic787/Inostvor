namespace Inostvor.Cad;

/// <summary>Rezultat ucitavanja: ili dokument, ili jasna greska (nikad oba).</summary>
public sealed record CadLoadResult(CadDocument? Document, string? Error)
{
    public bool Succeeded => Document is not null;
}

/// <summary>
/// Apstrakcija citanja CAD datoteke. ViewModels ovise samo o ovom sucelju,
/// a ne o DXF adapteru (netDxf ostaje iza Inostvor.Cad.Dxf).
/// </summary>
public interface ICadDocumentLoader
{
    /// <summary>
    /// Ucitava datoteku samo za citanje; izvor se nikad ne mijenja. Svaki uspjesan poziv vraca NOVU instancu dokumenta
    /// (s praznom poviješću izmjena).
    /// </summary>
    CadLoadResult Load(string path);
}
