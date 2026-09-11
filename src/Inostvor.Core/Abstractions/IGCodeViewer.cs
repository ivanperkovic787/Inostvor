namespace Inostvor.Core.Abstractions;

/// <summary>
/// Nalaz 10.6 — pregled generiranog G-koda u VANJSKOM editoru (npr. Notepad).
///
/// Seam je NAMJERNO uzak: prima točno ono što postprocesor proizvede i ne izlaže pokretanje procesa
/// općenito. Da je ugovor „otvori bilo koju datoteku", vrlo brzo bi postao generički launcher kroz koji
/// ViewModel sloj pokreće vanjske programe — a to ne pripada ni njemu ni ovom nalazu.
///
/// Pregled NIKAD ne mijenja projekt: ne pita za pauzu, ne dira postavke, ne označava dokument prljavim.
/// Za isto stanje projekta pregled i izvoz daju ISTI G-kod, jer oba idu kroz istu generaciju.
/// </summary>
public interface IGCodeViewer
{
    /// <summary>
    /// Zapisuje G-kod u privremenu datoteku i otvara je u sistemski pridruženom editoru.
    /// Vraća putanju otvorene datoteke ili <c>null</c> ako otvaranje nije uspjelo.
    /// </summary>
    /// <param name="suggestedFileName">Osnova naziva (bez ekstenzije i bez putanje).</param>
    /// <param name="extension">Ekstenzija koju je dao postprocesor (npr. <c>.tap</c>).</param>
    /// <param name="content">Sadržaj G-koda.</param>
    Task<string?> OpenAsync(string suggestedFileName, string extension, string content);
}
