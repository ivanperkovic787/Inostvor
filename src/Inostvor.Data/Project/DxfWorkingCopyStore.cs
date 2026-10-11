using Inostvor.Core.Abstractions;

namespace Inostvor.Data.Project;

/// <summary>
/// G2 — radno spremište JOB-ovih kopija geometrije (vidi <see cref="IDxfWorkingCopyStore"/>).
///
/// <para>Jedan direktorij po instanci aplikacije: <c>%TEMP%/Inostvor/projects/job_xxxxxxxx</c>. Svaka kopija dobiva
/// vlastiti poddirektorij (<c>&lt;guid&gt;/&lt;ime&gt;</c>), pa dva izvora istog imena nikad ne dijele datoteku (P5)
/// i ništa se ne prepisuje.</para>
///
/// <para>ZAŠTITA OD ČIŠĆENJA: direktorij drži otvorenu datoteku <see cref="LockFileName"/> dok instanca živi.
/// <c>ProjectStore</c> pri čišćenju starih raspakiranih direktorija preskače svaki direktorij čija je brava
/// zauzeta — inače bi druga instanca Inostvora nakon 24 h obrisala kopije s kojih ova sesija još radi.</para>
/// </summary>
internal sealed class DxfWorkingCopyStore : IDxfWorkingCopyStore, IDisposable
{
    internal const string LockFileName = ".inostvor-session.lock";

    private readonly FileStream _lock;

    public DxfWorkingCopyStore()
        : this(DefaultRoot())
    {
    }

    internal DxfWorkingCopyStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.Combine(root, "job_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
        _lock = new FileStream(
            Path.Combine(Root, LockFileName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Direktorij ove sesije.</summary>
    internal string Root { get; }

    internal static string DefaultRoot() => Path.Combine(Path.GetTempPath(), "Inostvor", "projects");

    public string CopyIn(string originalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalPath);
        var target = NewPath(Path.GetFileName(originalPath));
        File.Copy(originalPath, target, overwrite: false);
        return target;
    }

    public string NewPath(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var directory = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, Path.GetFileName(fileName));
    }

    public string Write(string fileName, ReadOnlySpan<byte> content)
    {
        var target = NewPath(fileName);
        using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
        }

        return target;
    }

    /// <summary>Otpušta bravu; kopije ostaju na disku i čisti ih tek sljedeće čišćenje nakon 24 h.</summary>
    public void Dispose() => _lock.Dispose();

    /// <summary>
    /// <c>true</c> ako direktorij pripada ŽIVOJ sesiji (brava postoji i zauzeta je). Direktorij bez brave
    /// (stari raspakirani projekti) ili sa slobodnom bravom (sesija je završila) nije u upotrebi.
    /// </summary>
    internal static bool IsInUse(string directory)
    {
        var lockPath = Path.Combine(directory, LockFileName);
        if (!File.Exists(lockPath))
        {
            return false;
        }

        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }
}
