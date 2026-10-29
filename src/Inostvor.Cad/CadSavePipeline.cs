namespace Inostvor.Cad;

/// <summary>
/// Format-neutralan tijek spremanja: procjena (zaštita izvora, SPLINE, potvrde) → provjere načina → potvrda gubitka → revizija snimljena
/// PRIJE zapisa → privremena datoteka u istoj mapi (serijalizaciju daje format) → SHA-256 → zamjena (<see cref="ICadFileCommitter"/>,
/// sigurnosna kopija se priprema PRIJE zamjene) → provjera odredišta → pri neuspjehu provjerenog vraćanja prethodnog stanja i istinito
/// izvješće o stanju → <see cref="ICadCommit.Release"/> → TEK TADA <see cref="CadDocument.MarkSavedTo"/>.
/// Neuspjeh ne mijenja ni putanju ni spremljenu reviziju dokumenta. Trajnost pri prekidu napajanja nije zajamčena (nema flush/fsync).
/// </summary>
internal static class CadSavePipeline
{
    private const string Prefix = "Izvoz nije uspio: ";
    private const string MismatchText = "Zapisana datoteka ne odgovara privremenoj (provjera SHA-256 nije prošla).";

    /// <summary>
    /// <paramref name="serializeToTemp"/> zapisuje dokument u zadanu privremenu putanju: vraća <c>null</c> kad je zapis uspio ili poruku
    /// pogreške kad format nije zapisao datoteku; iznimke se pretvaraju u rezultat ("Izvoz nije uspio: ...").
    /// <paramref name="markSaved"/> je ISKLJUČIVO ispitni šav (zadano <see cref="CadDocument.MarkSavedTo"/>).
    /// </summary>
    internal static CadSaveResult Execute(
        CadDocument document,
        string destinationPath,
        CadSaveRequest request,
        Func<CadDocument, string, string?> serializeToTemp,
        ICadFileCommitter committer,
        Action<CadDocument, string, long, string>? markSaved = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(serializeToTemp);
        ArgumentNullException.ThrowIfNull(committer);

        var assessment = CadExportPolicy.Assess(document, destinationPath, request.AcknowledgeOverwriteSource || (request.Mode == CadSaveMode.Save && document.FilePath is not null));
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
        var temp = CadAuxPath.Create(destinationPath, "tmp");
        string hash;
#pragma warning disable CA1031 // granica sustava: sve iznimke serijalizacije i zapisa pretvaraju se u rezultat (isto kao prije u CadDxfWriter)
        try
        {
            var serializeError = serializeToTemp(document, temp);
            if (serializeError is not null)
            {
                return Failure(WithTempNote(serializeError, temp), assessment.Warnings);
            }

            hash = CadBoundFile.TryHash(temp) ?? throw new IOException("Privremena datoteka nije čitljiva.");
        }
        catch (Exception ex)
        {
            return Failure(WithTempNote(Prefix + ex.Message, temp), assessment.Warnings);
        }

        ICadCommit commit;
        try
        {
            commit = committer.Commit(temp, destinationPath);
        }
        catch (CadCommitFailedException failed)
        {
            return Failure(WithTempNote(CommitFailureMessage(failed, destinationPath), temp), assessment.Warnings);
        }
        catch (Exception ex)
        {
            return Failure(WithTempNote(Prefix + ex.Message, temp), assessment.Warnings);
        }

        // Provjera odredišta: „ne odgovara" i „nije moguće provjeriti" su RAZLIČITI ishodi, ali oba pokreću vraćanje i nikad ne daju uspjeh.
        var verification = SafeVerify(commit, hash);
        if (verification.Kind != CadVerificationKind.Matched)
        {
            var cause = verification.Kind == CadVerificationKind.Mismatched
                ? MismatchText
                : "Zapisanu datoteku nije moguće provjeriti (" + verification.Detail + "); izvoz nije potvrđen.";
            return Failure(Prefix + cause + RecoveryTail(destinationPath, SafeRollback(commit)), assessment.Warnings);
        }

        // Zapis je potvrđen: čišćenje pomoćnih datoteka (nikad ne baca; neuspjeh se prijavljuje, ne skriva).
        var notices = new List<string>();
        var release = SafeRelease(commit);
        if (release.LeftoverBackup is not null)
        {
            notices.Add("Datoteka je spremljena i provjerena, ali pomoćna datoteka nije obrisana: " + release.LeftoverBackup + ". Možete je obrisati ručno.");
        }
        else if (release.Error is not null)
        {
            notices.Add("Datoteka je spremljena i provjerena, ali čišćenje pomoćnih datoteka nije dovršeno (" + release.Error + ").");
        }

        // Stanje dokumenta se mijenja tek ovdje, jednim atomarnim pozivom, i samo za Spremi / Spremi kao.
        if (request.Mode != CadSaveMode.ExportCopy)
        {
            var mark = markSaved ?? new Action<CadDocument, string, long, string>((d, p, r, h) => d.MarkSavedTo(p, r, h));
            try
            {
                mark(document, destinationPath, revisionAtStart, hash);
            }
            catch (Exception ex)
            {
                // Hvatanje iznimke NE znači da je stanje dosljedno: to se utvrđuje provjerom svojstava dokumenta.
                if (IsStateApplied(document, destinationPath, revisionAtStart, hash))
                {
                    notices.Add("Stanje dokumenta je ažurirano, ali je obrađivač događaja prijavio grešku: " + ex.Message);
                }
                else
                {
                    var error = "Datoteka " + destinationPath + " je zapisana i provjerena (SHA-256 " + hash + "), ali stanje dokumenta nije bilo moguće ažurirati ("
                        + ex.Message + "). Dokument ostaje nespremljen; ponovi Spremi kao.";
                    if (notices.Count > 0)
                    {
                        error += Environment.NewLine + string.Join(Environment.NewLine, notices);
                    }

                    return Failure(error, assessment.Warnings);
                }
            }
        }
#pragma warning restore CA1031

        return new CadSaveResult(true, null, assessment.Warnings, hash, notices.Count == 0 ? null : string.Join(Environment.NewLine, notices));
    }

    private static CadSaveResult Failure(string error, IReadOnlyList<string> warnings) => new(false, error, warnings, null);

    /// <summary>Stanje dokumenta je primijenjeno ako su putanja, hash i spremljena revizija postavljeni kako ih postavlja <c>MarkSavedTo</c>.</summary>
    private static bool IsStateApplied(CadDocument document, string destinationPath, long revisionAtStart, string hash)
        => document.FilePath is { } path
            && string.Equals(path, Path.GetFullPath(destinationPath), StringComparison.Ordinal)
            && string.Equals(document.FileSha256, hash, StringComparison.Ordinal)
            && document.SavedRevision >= revisionAtStart;

#pragma warning disable CA1031 // granica sustava: tiket nikad ne smije srušiti spremanje neprijavljenom iznimkom
    private static CadVerification SafeVerify(ICadCommit commit, string expected)
    {
        try
        {
            return commit.VerifyDestination(expected);
        }
        catch (Exception ex)
        {
            return new CadVerification(CadVerificationKind.Unverifiable, ex.Message);
        }
    }

    private static CadRecoveryReport SafeRollback(ICadCommit commit)
    {
        try
        {
            return commit.Rollback();
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure("neočekivana pogreška pri vraćanju: " + ex.Message, [], null);
        }
    }

    private static CadReleaseReport SafeRelease(ICadCommit commit)
    {
        try
        {
            return commit.Release();
        }
        catch (Exception ex)
        {
            return new CadReleaseReport(null, ex.Message);
        }
    }
#pragma warning restore CA1031

    /// <summary>Dodaje poruci napomenu o privremenoj datoteci SAMO ako je nije bilo moguće obrisati (inače je poruka nepromijenjena).</summary>
    private static string WithTempNote(string message, string temp)
    {
        var note = TempNote(temp);
        return note.Length == 0 ? message : Sentence(message) + note;
    }

    /// <summary>Pokušava obrisati privremenu datoteku; ako ostane na disku, to se IMENOVANO prijavljuje.</summary>
    private static string TempNote(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (IOException)
        {
            // utvrđuje se provjerom ispod
        }
        catch (UnauthorizedAccessException)
        {
            // utvrđuje se provjerom ispod
        }

        return File.Exists(temp) ? " Privremena datoteka nije obrisana: " + temp + "." : string.Empty;
    }

    private static string CommitFailureMessage(CadCommitFailedException failed, string destinationPath)
    {
        var recovery = failed.Recovery;

        // Odredište dokazano netaknuto: poruka je IZVORNA (kao i prije); inače se dodaje istinit rep o vraćanju / neizvjesnom stanju.
        return recovery.Outcome == CadRecovery.Untouched
            ? Prefix + failed.Message + LeftoversNote(recovery.Leftovers)
            : Prefix + Sentence(failed.Message) + RecoveryTail(destinationPath, recovery);
    }

    /// <summary>Rep poruke nakon pokušaja vraćanja: „vraćeno i provjereno" ili izričito NEIZVJESNO stanje s popisom preostalih datoteka.</summary>
    private static string RecoveryTail(string destinationPath, CadRecoveryReport recovery)
    {
        if (recovery.Outcome != CadRecovery.Failed)
        {
            return " Prethodno stanje odredišta vraćeno je i provjereno." + LeftoversNote(recovery.Leftovers);
        }

        var tail = " " + Sentence("Vraćanje nije uspjelo: " + recovery.Error) + " Stanje odredišta " + destinationPath + " je NEIZVJESNO.";
        tail += recovery.Leftovers.Count > 0
            ? " Preostale pomoćne datoteke: " + string.Join("; ", recovery.Leftovers) + "."
            : " Nema preostalih pomoćnih datoteka.";
        if (recovery.RetainedBackup is not null)
        {
            tail += " Datoteka " + recovery.RetainedBackup + " sadrži prethodni sadržaj odredišta.";
        }

        return tail;
    }

    private static string LeftoversNote(IReadOnlyList<string> leftovers)
        => leftovers.Count == 0 ? string.Empty : " Pomoćna datoteka nije obrisana: " + string.Join("; ", leftovers) + ".";

    private static string Sentence(string text)
        => text.Length > 0 && text[^1] is '.' or '!' or '?' ? text : text + ".";
}
