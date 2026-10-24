using System.Security.Cryptography;

namespace Inostvor.Cad;

// Korak 0c: dvofazna zamjena odredišne datoteke. Sigurnosna kopija prethodnog sadržaja PRIPREMA se i PROVJERAVA prije zamjene, drži se do
// potvrde hasha odredišta, vraća se tek provjerenim postupkom i briše se tek nakon potvrđenog uspjeha (ili potvrđenog vraćanja).
// IZVAN OPSEGA (namjerno): trajnost pri prekidu napajanja nije zajamčena (nema flush/fsync; File.Replace to ne jamči), nema ponovnih pokušaja.
#pragma warning disable CA1031 // granica sustava: svaka I/O iznimka pretvara se u izvještaj o stanju odredišta, nikad ne smije promaknuti neprijavljena

/// <summary>Završna zamjena privremene datoteke odredišnom. Odvojeno radi determinističkog testiranja neuspjeha (ubrizgavanje greške).</summary>
internal interface ICadFileCommitter
{
    /// <summary>
    /// Zamjenjuje odredište privremenom datotekom i vraća tiket kojim pozivatelj potvrđuje, vraća ili otpušta rezultat.
    /// Pri neuspjehu baca <see cref="CadCommitFailedException"/> (stanje odredišta je u izvještaju) ili običnu iznimku (odredište netaknuto).
    /// </summary>
    ICadCommit Commit(string tempPath, string destinationPath);
}

/// <summary>Tiket jedne zamjene: provjera odredišta, vraćanje prethodnog stanja i otpuštanje pomoćnih datoteka.</summary>
internal interface ICadCommit
{
    /// <summary>Uspoređuje hash odredišta s očekivanim. „Nije moguće provjeriti" NIJE isto što i „ne odgovara".</summary>
    CadVerification VerifyDestination(string expectedSha256);

    /// <summary>Vraća prethodno stanje odredišta i PROVJERAVA ga. Nikad ne baca.</summary>
    CadRecoveryReport Rollback();

    /// <summary>Briše pomoćne datoteke nakon potvrđenog uspjeha. Nikad ne baca; neuspjeh čišćenja vraća u izvještaju.</summary>
    CadReleaseReport Release();
}

internal enum CadVerificationKind
{
    Matched,
    Mismatched,
    Unverifiable,
}

internal sealed record CadVerification(CadVerificationKind Kind, string? Detail = null);

internal enum CadRecovery
{
    /// <summary>Odredište je dokazano u prethodnom stanju (ništa nije promijenjeno ili je kvar bio prije izmjene).</summary>
    Untouched,

    /// <summary>Prethodno stanje je vraćeno I provjereno.</summary>
    Restored,

    /// <summary>Vraćanje nije uspjelo ili nije provjerljivo: stanje odredišta je NEIZVJESNO.</summary>
    Failed,
}

/// <param name="Outcome">Ishod oporavka.</param>
/// <param name="Error">Razlog neuspjeha vraćanja (samo za <see cref="CadRecovery.Failed"/>).</param>
/// <param name="Leftovers">Pomoćne datoteke koje STVARNO ostaju na disku (ne uključuje odredište).</param>
/// <param name="RetainedBackup">Putanja provjerene i netaknute kopije prethodnog sadržaja, ako takva postoji.</param>
internal sealed record CadRecoveryReport(CadRecovery Outcome, string? Error, IReadOnlyList<string> Leftovers, string? RetainedBackup)
{
    internal static CadRecoveryReport NotChanged(IReadOnlyList<string> leftovers) => new(CadRecovery.Untouched, null, leftovers, null);

    internal static CadRecoveryReport Recovered(IReadOnlyList<string> leftovers) => new(CadRecovery.Restored, null, leftovers, null);

    internal static CadRecoveryReport Failure(string error, IReadOnlyList<string> leftovers, string? retainedBackup)
        => new(CadRecovery.Failed, error, leftovers, retainedBackup);
}

/// <param name="LeftoverBackup">Putanja sigurnosne kopije koja NIJE obrisana (inače <c>null</c>).</param>
/// <param name="Error">Opis neuspjeha čišćenja (inače <c>null</c>).</param>
internal sealed record CadReleaseReport(string? LeftoverBackup, string? Error);

/// <summary>Zamjena nije uspjela; <see cref="Recovery"/> opisuje stanje odredišta. Poruka je poruka IZVORNE pogreške.</summary>
internal sealed class CadCommitFailedException : Exception
{
    public CadCommitFailedException(Exception original, CadRecoveryReport recovery)
        : base(original?.Message, original)
    {
        Recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
    }

    public CadRecoveryReport Recovery { get; }
}

/// <summary>Datotečne operacije izdvojene radi ubrizgavanja grešaka u testovima. Zadana implementacija je fizička.</summary>
internal interface ICadFileOps
{
    bool Exists(string path);

    long Length(string path);

    /// <summary>SHA-256 (hex, mala slova) sadržaja; baca pri I/O pogrešci. <c>null</c> se tretira kao „nedostupno".</summary>
    string? Hash(string path);

    /// <summary>Kopira bez prepisivanja.</summary>
    void Copy(string source, string destination);

    /// <summary><c>File.Replace</c> bez sigurnosne kopije (ona se priprema odvojeno).</summary>
    void ReplaceFile(string source, string destination);

    /// <summary>Premješta uz prepisivanje.</summary>
    void Move(string source, string destination);

    void Delete(string path);

    /// <summary>Skraćuje datoteku na duljinu nula.</summary>
    void Truncate(string path);
}

internal sealed class PhysicalCadFileOps : ICadFileOps
{
    public static PhysicalCadFileOps Instance { get; } = new();

    public bool Exists(string path) => File.Exists(path);

    public long Length(string path) => new FileInfo(path).Length;

    public string? Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    public void Copy(string source, string destination) => File.Copy(source, destination, overwrite: false);

    public void ReplaceFile(string source, string destination) => File.Replace(source, destination, null, ignoreMetadataErrors: true);

    public void Move(string source, string destination) => File.Move(source, destination, overwrite: true);

    public void Delete(string path) => File.Delete(path);

    public void Truncate(string path)
    {
        using var stream = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.None);
    }
}

internal enum CadPriorKind
{
    Absent,
    Empty,
    Content,
}

internal sealed record CadPriorState(CadPriorKind Kind, string? Hash);

internal static class CadAuxPath
{
    /// <summary>Pomoćna datoteka u ISTOJ mapi (isti volumen) s jedinstvenim imenom: <c>.{ime}.{guid}.{vrsta}</c>.</summary>
    internal static string Create(string destinationPath, string kind)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? ".";
        return Path.Combine(directory, "." + Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + "." + kind);
    }

    /// <summary>Pokušava obrisati datoteku; vraća popis onoga što i dalje POSTOJI (prazan = čisto). Nikad ne baca.</summary>
    internal static string[] TryRemove(ICadFileOps ops, string path)
    {
        try
        {
            ops.Delete(path);
        }
        catch (Exception)
        {
            // provjera ispod odlučuje; neuspjeh brisanja prijavljuje se samo ako datoteka stvarno ostane
        }

        return ExistsOrUnknown(ops, path) ? [path] : [];
    }

    /// <summary>Konzervativno: ako se postojanje ne može utvrditi, smatra se da datoteka POSTOJI.</summary>
    internal static bool ExistsOrUnknown(ICadFileOps ops, string path)
    {
        try
        {
            return ops.Exists(path);
        }
        catch (Exception)
        {
            return true;
        }
    }
}

/// <summary>
/// Zadana zamjena. Nepostojeće ili prazno odredište (npr. prazna datoteka koju stvara FileSavePicker): premještanje, bez kopije.
/// Postojeći sadržaj: (1) kopija u <c>.bak</c> + provjera hasha, a ako to ne uspije zamjena se NE pokušava; (2) <c>File.Replace</c>
/// bez vlastite kopije; kopija se drži do potvrde pozivatelja. Vraćanje: kopija → <c>.restore</c> (provjera) → zamjena odredišta
/// (provjera) → TEK TADA brisanje kopije; kopija se nikad ne troši prije potvrđenog vraćanja.
/// </summary>
internal sealed class AtomicFileCommitter : ICadFileCommitter
{
    private readonly ICadFileOps _ops;

    public AtomicFileCommitter()
        : this(PhysicalCadFileOps.Instance)
    {
    }

    public AtomicFileCommitter(ICadFileOps ops)
    {
        ArgumentNullException.ThrowIfNull(ops);
        _ops = ops;
    }

    public ICadCommit Commit(string tempPath, string destinationPath)
    {
        var prior = Probe(destinationPath);

        if (prior.Kind != CadPriorKind.Content)
        {
            var simple = new AtomicCommit(_ops, destinationPath, prior, null);
            try
            {
                _ops.Move(tempPath, destinationPath);
            }
            catch (Exception ex)
            {
                throw new CadCommitFailedException(ex, simple.RecoverAfterFailedPlacement());
            }

            return simple;
        }

        var backup = CadAuxPath.Create(destinationPath, "bak");
        try
        {
            _ops.Copy(destinationPath, backup);
            var backupHash = _ops.Hash(backup);
            if (!string.Equals(backupHash, prior.Hash, StringComparison.Ordinal))
            {
                throw new IOException("Sigurnosna kopija prethodnog sadržaja ne odgovara izvorniku; zamjena nije pokušana.");
            }
        }
        catch (Exception ex)
        {
            throw new CadCommitFailedException(ex, CadRecoveryReport.NotChanged(CadAuxPath.TryRemove(_ops, backup)));
        }

        var commit = new AtomicCommit(_ops, destinationPath, prior, backup);
        try
        {
            _ops.ReplaceFile(tempPath, destinationPath);
        }
        catch (Exception ex)
        {
            throw new CadCommitFailedException(ex, commit.RecoverAfterFailedPlacement());
        }

        return commit;
    }

    private CadPriorState Probe(string destination)
    {
        if (!_ops.Exists(destination))
        {
            return new CadPriorState(CadPriorKind.Absent, null);
        }

        if (_ops.Length(destination) == 0)
        {
            return new CadPriorState(CadPriorKind.Empty, null);
        }

        var hash = _ops.Hash(destination) ?? throw new IOException("Prethodni sadržaj odredišta nije čitljiv.");
        return new CadPriorState(CadPriorKind.Content, hash);
    }
}

/// <summary>Tiket zamjene koju je izvela <see cref="AtomicFileCommitter"/>.</summary>
internal sealed class AtomicCommit(ICadFileOps ops, string destination, CadPriorState prior, string? backup) : ICadCommit
{
    public CadVerification VerifyDestination(string expectedSha256) => Verify(ops, destination, expectedSha256);

    internal static CadVerification Verify(ICadFileOps ops, string destination, string expectedSha256)
    {
        try
        {
            var actual = ops.Hash(destination);
            if (actual is null)
            {
                return new CadVerification(CadVerificationKind.Unverifiable, "hash odredišta nije dostupan");
            }

            return string.Equals(actual, expectedSha256, StringComparison.Ordinal)
                ? new CadVerification(CadVerificationKind.Matched)
                : new CadVerification(CadVerificationKind.Mismatched, actual);
        }
        catch (Exception ex)
        {
            return new CadVerification(CadVerificationKind.Unverifiable, ex.Message);
        }
    }

    /// <summary>Nakon neuspjele zamjene: ako je odredište dokazano u prethodnom stanju, ništa se ne vraća; inače sigurno vraćanje.</summary>
    internal CadRecoveryReport RecoverAfterFailedPlacement()
    {
        if (!StateMatchesPrior())
        {
            return Rollback();
        }

        // odredište je prethodno; kopija je suvišna — čišćenje ne smije prikriti neuspjeh brisanja
        var bak = backup;
        return CadRecoveryReport.NotChanged(bak is null ? [] : CadAuxPath.TryRemove(ops, bak));
    }

    public CadRecoveryReport Rollback()
    {
        try
        {
            return prior.Kind switch
            {
                CadPriorKind.Absent => RestoreAbsent(),
                CadPriorKind.Empty => RestoreEmpty(),
                _ => RestoreContent(),
            };
        }
        catch (Exception ex)
        {
            var bak = backup;
            string[] left = bak is not null && CadAuxPath.ExistsOrUnknown(ops, bak) ? [bak] : [];
            return CadRecoveryReport.Failure("neočekivana pogreška pri vraćanju: " + ex.Message, left, null);
        }
    }

    public CadReleaseReport Release()
    {
        var bak = backup;
        if (bak is null)
        {
            return new CadReleaseReport(null, null);
        }

        try
        {
            var left = CadAuxPath.TryRemove(ops, bak);
            return left.Length == 0 ? new CadReleaseReport(null, null) : new CadReleaseReport(bak, "brisanje nije uspjelo");
        }
        catch (Exception ex)
        {
            return new CadReleaseReport(bak, ex.Message);
        }
    }

    private bool StateMatchesPrior()
    {
        try
        {
            return prior.Kind switch
            {
                CadPriorKind.Absent => !ops.Exists(destination),
                CadPriorKind.Empty => ops.Exists(destination) && ops.Length(destination) == 0,
                _ => string.Equals(ops.Hash(destination), prior.Hash, StringComparison.Ordinal),
            };
        }
        catch (Exception)
        {
            return false;
        }
    }

    private CadRecoveryReport RestoreAbsent()
    {
        try
        {
            ops.Delete(destination);
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure("brisanje novozapisane datoteke nije uspjelo: " + ex.Message, [], null);
        }

        return CadAuxPath.ExistsOrUnknown(ops, destination)
            ? CadRecoveryReport.Failure("novozapisana datoteka i dalje postoji nakon brisanja", [], null)
            : CadRecoveryReport.Recovered([]);
    }

    private CadRecoveryReport RestoreEmpty()
    {
        try
        {
            ops.Truncate(destination);
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure("skraćivanje odredišta na nultu duljinu nije uspjelo: " + ex.Message, [], null);
        }

        bool empty;
        try
        {
            empty = ops.Exists(destination) && ops.Length(destination) == 0;
        }
        catch (Exception)
        {
            empty = false;
        }

        return empty
            ? CadRecoveryReport.Recovered([])
            : CadRecoveryReport.Failure("odredište nije prazno nakon skraćivanja", [], null);
    }

    private CadRecoveryReport RestoreContent()
    {
        var bak = backup;
        if (bak is null)
        {
            return CadRecoveryReport.Failure("sigurnosna kopija prethodnog sadržaja ne postoji", [], null);
        }

        // R1: kopija mora postojati i imati hash prethodnog sadržaja; inače se NIŠTA ne dira.
        string? backupHash;
        try
        {
            if (!ops.Exists(bak))
            {
                return CadRecoveryReport.Failure("sigurnosna kopija prethodnog sadržaja ne postoji", [], null);
            }

            backupHash = ops.Hash(bak);
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure("sigurnosna kopija nije čitljiva: " + ex.Message, [bak], null);
        }

        if (!string.Equals(backupHash, prior.Hash, StringComparison.Ordinal))
        {
            return CadRecoveryReport.Failure("sigurnosna kopija ne odgovara prethodnom sadržaju", [bak], null);
        }

        // R2: kopija se KOPIRA (ne troši) u .restore i provjerava.
        var restoreTmp = CadAuxPath.Create(destination, "restore");
        try
        {
            ops.Copy(bak, restoreTmp);
            if (!string.Equals(ops.Hash(restoreTmp), prior.Hash, StringComparison.Ordinal))
            {
                throw new IOException("kopija za vraćanje ne odgovara prethodnom sadržaju");
            }
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure(
                "priprema sadržaja za vraćanje nije uspjela: " + ex.Message, [bak, .. CadAuxPath.TryRemove(ops, restoreTmp)], bak);
        }

        // R3: zamjena odredišta provjerenom kopijom.
        try
        {
            if (ops.Exists(destination))
            {
                ops.ReplaceFile(restoreTmp, destination);
            }
            else
            {
                ops.Move(restoreTmp, destination);
            }
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure(
                "vraćanje prethodnog sadržaja nije uspjelo: " + ex.Message, [bak, .. CadAuxPath.TryRemove(ops, restoreTmp)], bak);
        }

        // provjera vraćenog sadržaja
        try
        {
            if (!string.Equals(ops.Hash(destination), prior.Hash, StringComparison.Ordinal))
            {
                return CadRecoveryReport.Failure("vraćeni sadržaj ne odgovara prethodnom", [bak, .. CadAuxPath.TryRemove(ops, restoreTmp)], bak);
            }
        }
        catch (Exception ex)
        {
            return CadRecoveryReport.Failure(
                "vraćeni sadržaj nije moguće provjeriti: " + ex.Message, [bak, .. CadAuxPath.TryRemove(ops, restoreTmp)], bak);
        }

        // R4: kopija se briše TEK nakon potvrđenog vraćanja; neuspjeh brisanja ne poništava vraćanje, ali se prijavljuje.
        return CadRecoveryReport.Recovered(CadAuxPath.TryRemove(ops, bak));
    }
}

/// <summary>
/// Tiket za committere koji ne pružaju sigurnosnu kopiju (npr. testni dvojnici): provjera čita pravu datoteku, a vraćanje je nemoguće
/// i to se IZRIČITO prijavljuje (nikad lažno „vraćeno").
/// </summary>
internal sealed class UnmanagedCommit(string destination) : ICadCommit
{
    public CadVerification VerifyDestination(string expectedSha256) => AtomicCommit.Verify(PhysicalCadFileOps.Instance, destination, expectedSha256);

    public CadRecoveryReport Rollback()
        => CadRecoveryReport.Failure("committer ne pruža sigurnosnu kopiju prethodnog sadržaja", [], null);

    public CadReleaseReport Release() => new(null, null);
}
