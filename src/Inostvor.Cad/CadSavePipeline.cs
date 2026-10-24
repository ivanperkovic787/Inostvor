namespace Inostvor.Cad;

/// <summary>
/// Format-neutralni tijek spremanja (izdvojen iz DXF writera, korak 0b — BEZ promjene ponašanja): procjena (zaštita izvora, SPLINE,
/// potvrde) → provjere načina → potvrda gubitka → revizija snimljena PRIJE zapisa → privremena datoteka u istoj mapi (serijalizaciju daje
/// format) → SHA-256 → zamjena (<see cref="ICadFileCommitter"/>) → provjera hasha odredišta → tek tada <see cref="CadDocument.MarkSavedTo"/>.
/// Neuspjeh ne mijenja ni putanju ni spremljenu reviziju dokumenta.
/// </summary>
internal static class CadSavePipeline
{
    /// <summary>
    /// <paramref name="serializeToTemp"/> zapisuje dokument u zadanu privremenu putanju: vraća <c>null</c> kad je zapis uspio ili poruku
    /// pogreške kad format nije zapisao datoteku; iznimke se pretvaraju u rezultat ("Izvoz nije uspio: ...").
    /// </summary>
    internal static CadSaveResult Execute(
        CadDocument document,
        string destinationPath,
        CadSaveRequest request,
        Func<CadDocument, string, string?> serializeToTemp,
        ICadFileCommitter committer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(serializeToTemp);
        ArgumentNullException.ThrowIfNull(committer);

        var assessment = CadExportPolicy.Assess(document, destinationPath);
        if (!assessment.Allowed)
        {
            return new CadSaveResult(false, assessment.RefusalReason, [], null);
        }

        if (request.Mode == CadSaveMode.Save)
        {
            if (document.FilePath is null)
            {
                return new CadSaveResult(false, "Dokument nije vezan uz datoteku; koristi Spremi kao.", assessment.Warnings, null);
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(Path.GetFullPath(destinationPath), document.FilePath, comparison))
            {
                return new CadSaveResult(false, "Spremi piše samo u vezanu datoteku; za drugu putanju koristi Spremi kao.", assessment.Warnings, null);
            }

            var bound = CadBoundFile.Check(document);
            if ((bound is CadBoundFileState.Missing or CadBoundFileState.Changed) && !request.AcknowledgeExternalChange)
            {
                return new CadSaveResult(false,
                    "Vezana datoteka je izmijenjena izvana ili više ne postoji; prepisivanje zahtijeva izričitu potvrdu.", assessment.Warnings, null);
            }
        }

        if (assessment.RequiresAcknowledgement && !request.AcknowledgeLoss)
        {
            return new CadSaveResult(false,
                document.HasUnsupported
                    ? "Crtež sadrži entitete koje CAD ne modelira; izvoz zahtijeva izričitu potvrdu gubitka."
                    : "Izvoz ne prenosi atribute koje CAD ne čuva (boja, tip linije, debljina ...); zahtijeva izričitu potvrdu gubitka.",
                assessment.Warnings,
                null);
        }

        // Revizija se snima PRIJE zapisa: izmjena nastala tijekom zapisa ne smije se oznaciti spremljenom.
        var revisionAtStart = document.Revision;

        // Jedinstveno ime u istoj mapi (isti volumen). Postojeći crtež na odredištu ostaje netaknut dok zapis ne uspije;
        // tuđa/stara privremena datoteka se nikad ne dira.
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? ".";
        var temp = Path.Combine(directory, "." + Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        string hash;
#pragma warning disable CA1031 // granica sustava: sve iznimke serijalizacije i zapisa pretvaraju se u rezultat (isto kao prije u CadDxfWriter)
        try
        {
            var serializeError = serializeToTemp(document, temp);
            if (serializeError is not null)
            {
                TryDelete(temp);
                return new CadSaveResult(false, serializeError, assessment.Warnings, null);
            }

            hash = CadBoundFile.TryHash(temp) ?? throw new IOException("Privremena datoteka nije čitljiva.");
            committer.Commit(temp, destinationPath);

            var written = CadBoundFile.TryHash(destinationPath);
            if (!string.Equals(written, hash, StringComparison.Ordinal))
            {
                throw new IOException("Zapisana datoteka ne odgovara privremenoj (provjera SHA-256 nije prošla).");
            }
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            return new CadSaveResult(false, "Izvoz nije uspio: " + ex.Message, assessment.Warnings, null);
        }
#pragma warning restore CA1031

        // Stanje dokumenta se mijenja tek ovdje, jednim atomarnim pozivom, i samo za Spremi / Spremi kao.
        if (request.Mode != CadSaveMode.ExportCopy)
        {
            document.MarkSavedTo(destinationPath, revisionAtStart, hash);
        }

        return new CadSaveResult(true, null, assessment.Warnings, hash);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // best-effort čišćenje privremene datoteke
        }
    }
}
