using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>G4 — stanje izvorne datoteke dijela u odnosu na podrijetlo zapisano pri uvozu.</summary>
public enum SourceChangeState
{
    /// <summary>Podrijetlo nije zapisano (stari projekt, oblik iz kataloga) ili provjera još nije rađena.</summary>
    Unknown = 0,

    /// <summary>Izvorna datoteka ima isti sadržaj kao pri uvozu.</summary>
    Unchanged = 1,

    /// <summary>Izvorna datoteka je izmijenjena nakon uvoza.</summary>
    Changed = 2,

    /// <summary>Izvorna datoteka više ne postoji na zapisanoj putanji.</summary>
    Missing = 3,

    /// <summary>Izvorna datoteka postoji, ali se ne može pročitati (zaključana, bez prava).</summary>
    Unreadable = 4,
}

/// <summary>
/// G4 — usporedba izvorne datoteke s podrijetlom dijela (O18: SAMO OZNAKA).
///
/// <para>Detektor ništa ne mijenja: ni dio, ni JOB-ovu kopiju, ni podrijetlo. Ponovni uvoz iz izvora je zasebna,
/// izričita radnja (O3, još otvorena).</para>
/// </summary>
public sealed class SourceChangeDetector
{
    private readonly IFileHashService _fileHash;

    public SourceChangeDetector(IFileHashService fileHash)
    {
        ArgumentNullException.ThrowIfNull(fileHash);
        _fileHash = fileHash;
    }

    /// <summary>Provjerava izvornu datoteku zadanog podrijetla. Nikad ne baca zbog stanja datoteke.</summary>
    public SourceChangeState Check(GeometryProvenance? provenance)
    {
        if (provenance is null
            || string.IsNullOrWhiteSpace(provenance.OriginalPath)
            || string.IsNullOrEmpty(provenance.Sha256))
        {
            return SourceChangeState.Unknown;
        }

        string current;
        try
        {
            current = _fileHash.HashFile(provenance.OriginalPath);
        }
        catch (FileNotFoundException)
        {
            return SourceChangeState.Missing;
        }
        catch (DirectoryNotFoundException)
        {
            return SourceChangeState.Missing;
        }
        catch (IOException)
        {
            return SourceChangeState.Unreadable;
        }
        catch (UnauthorizedAccessException)
        {
            return SourceChangeState.Unreadable;
        }

        return string.Equals(current, provenance.Sha256, StringComparison.OrdinalIgnoreCase)
            ? SourceChangeState.Unchanged
            : SourceChangeState.Changed;
    }
}
