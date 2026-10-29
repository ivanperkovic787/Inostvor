using System.Security.Cryptography;

namespace Inostvor.Cad;

/// <summary>Vrsta spremanja (izrez „Spremi / Spremi kao").</summary>
public enum CadSaveMode
{
    /// <summary>Piše u novu putanju; uspjeh VEŽE dokument uz nju i označava zapisanu reviziju spremljenom.</summary>
    SaveAs,

    /// <summary>Piše u već vezanu <see cref="CadDocument.FilePath"/>; uspjeh označava zapisanu reviziju spremljenom.</summary>
    Save,

    /// <summary>Izvoz kopije: piše datoteku, ali NE veže putanju i NE mijenja spremljenu reviziju.</summary>
    ExportCopy,
}

/// <summary>Zahtjev za spremanje: vrsta + izričite potvrde korisnika.</summary>
/// <param name="Mode">Vrsta spremanja.</param>
/// <param name="AcknowledgeLoss">Korisnik je potvrdio gubitak (nepodržani entiteti, atributi).</param>
/// <param name="AcknowledgeExternalChange">Korisnik je potvrdio prepisivanje vezane datoteke koja je izmijenjena izvana ili je nestala.</param>
/// <param name="AcknowledgeOverwriteSource">Korisnik je izričito potvrdio da se prepisuje IZVORNA datoteka crteža otvorenog izravno u CAD-u.</param>
public sealed record CadSaveRequest(
    CadSaveMode Mode, bool AcknowledgeLoss = false, bool AcknowledgeExternalChange = false, bool AcknowledgeOverwriteSource = false);

/// <summary>
/// Ishod spremanja. <see cref="Sha256"/> je hash STVARNO zapisane i provjerene odredišne datoteke (inače <c>null</c>).
/// <see cref="PostSaveNotice"/> (samo pri uspjehu, inače <c>null</c>): napomena uz USPJEŠNO spremanje koju korisnik mora vidjeti — npr.
/// pomoćna datoteka koju nije bilo moguće obrisati (s točnom putanjom) ili greška obrađivača događaja nakon ažuriranja stanja dokumenta.
/// </summary>
public sealed record CadSaveResult(bool Success, string? Error, IReadOnlyList<string> Warnings, string? Sha256, string? PostSaveNotice = null);

/// <summary>Stanje vezane datoteke u odnosu na zadnje uspješno spremljenu verziju.</summary>
public enum CadBoundFileState
{
    /// <summary>Dokument nije vezan uz datoteku.</summary>
    NotBound,

    /// <summary>Vezana datoteka ne postoji ili se ne može pročitati.</summary>
    Missing,

    /// <summary>Sadržaj odgovara zadnje spremljenoj verziji.</summary>
    Unchanged,

    /// <summary>Sadržaj se razlikuje od zadnje spremljene verzije (izmijenjeno izvana).</summary>
    Changed,
}

/// <summary>Provjera vezane datoteke: hash trenutnog sadržaja naspram <see cref="CadDocument.FileSha256"/>.</summary>
public static class CadBoundFile
{
    public static CadBoundFileState Check(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.FilePath is null)
        {
            return CadBoundFileState.NotBound;
        }

        var current = TryHash(document.FilePath);
        if (current is null)
        {
            return CadBoundFileState.Missing;
        }

        return document.FileSha256 is not null && string.Equals(current, document.FileSha256, StringComparison.Ordinal)
            ? CadBoundFileState.Unchanged
            : CadBoundFileState.Changed;
    }

    /// <summary>SHA-256 (hex, mala slova) sadržaja datoteke ili <c>null</c> ako je nema / nije čitljiva.</summary>
    public static string? TryHash(string path)
    {
        try
        {
            return File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// Apstrakcija spremanja CAD dokumenta (kao <see cref="ICadDocumentLoader"/>): ViewModels ne ovise o DXF adapteru.
/// Uspjeh mijenja stanje dokumenta (veza i spremljena revizija) ATOMARNO kroz <see cref="CadDocument.MarkSavedTo"/>;
/// neuspjeh ili odbijanje ne mijenja ništa.
/// </summary>
public interface ICadDocumentSaver
{
    /// <summary>Procjena izvoza (zaštita izvornika, SPLINE, potvrde) bez ikakvog pisanja.</summary>
    CadExportAssessment Assess(CadDocument document, string destinationPath);

    /// <summary>Stanje vezane datoteke (za potvrdu prije prepisivanja pri „Spremi").</summary>
    CadBoundFileState CheckBoundFile(CadDocument document);

    /// <summary>Zapisuje dokument. Nikad ne baca zbog I/O; greška se vraća u rezultatu.</summary>
    CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request);
}
