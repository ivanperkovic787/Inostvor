namespace Inostvor.Core.Abstractions;

/// <summary>
/// G2 — radno spremište JOB-ovih kopija geometrije za trajanje sesije.
///
/// <para>Pravilo (ROADMAP-FAZE §2.2): JOB ima VLASTITU kopiju geometrije od trenutka uvoza; izvorna datoteka se
/// nakon uvoza više ne čita. Zato uvoz najprije kopira bajtove ovamo, a <c>ProjectDxfSource.SourcePath</c>
/// pokazuje na kopiju — resolver, hash i spremanje projekta rade nad njom.</para>
///
/// <para>Svaki poziv daje NOVU, jedinstvenu putanju: kopije se nikad ne prepisuju i ne brišu dok sesija traje,
/// pa ih Undo povijest uvijek može dohvatiti.</para>
/// </summary>
public interface IDxfWorkingCopyStore
{
    /// <summary>Kopira izvornu datoteku u radno spremište i vraća putanju kopije.</summary>
    /// <param name="originalPath">Izvorna datoteka (čita se samo ovdje, jednom).</param>
    string CopyIn(string originalPath);

    /// <summary>
    /// Rezervira novu, jedinstvenu putanju u radnom spremištu za datoteku zadanog imena (roditeljski direktorij
    /// postoji, datoteka još ne). Koristi je učitavanje projekta za raspakiravanje izvora.
    /// </summary>
    string NewPath(string fileName);

    /// <summary>
    /// G5: zapisuje NOVU verziju geometrije u novu, jedinstvenu datoteku i vraća njezinu putanju. Postojeće
    /// datoteke se nikad ne prepisuju — stara verzija ostaje dostupna Undo povijesti.
    /// </summary>
    string Write(string fileName, ReadOnlySpan<byte> content);
}
