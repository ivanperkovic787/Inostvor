namespace Inostvor.Cad;

/// <summary>Završna zamjena privremene datoteke odredišnom. Odvojeno radi determinističkog testiranja neuspjeha (ubrizgavanje greške).</summary>
internal interface ICadFileCommitter
{
    void Commit(string tempPath, string destinationPath);
}

/// <summary>
/// Zadana zamjena: novo/prazno odredište (npr. prazna datoteka koju stvara FileSavePicker) -> premještanje; postojeće ne-prazno odredište ->
/// <c>File.Replace</c> uz sigurnosnu kopiju. Ako zamjena ne uspije, provjerava se je li odredište ostalo kakvo je bilo, a inače se vraća iz kopije.
/// Običan <c>File.Move</c> nije jamstvo očuvanja postojeće datoteke pri svim pogreškama, zato se ovdje nikad ne koristi nad postojećim sadržajem.
/// </summary>
internal sealed class AtomicFileCommitter : ICadFileCommitter
{
    public void Commit(string tempPath, string destinationPath)
    {
        var info = new FileInfo(destinationPath);
        if (!info.Exists || info.Length == 0)
        {
            File.Move(tempPath, destinationPath, overwrite: true);
            return;
        }

        var originalHash = CadBoundFile.TryHash(destinationPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? ".";
        var backup = Path.Combine(directory, "." + Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".bak");
        try
        {
            File.Replace(tempPath, destinationPath, backup, ignoreMetadataErrors: true);
        }
        catch
        {
            RestoreIfNeeded(destinationPath, backup, originalHash);
            throw;
        }

        TryDelete(backup);
    }

    private static void RestoreIfNeeded(string destination, string backup, string? originalHash)
    {
        try
        {
            if (!File.Exists(backup))
            {
                return;
            }

            var current = CadBoundFile.TryHash(destination);
            if (current is null || !string.Equals(current, originalHash, StringComparison.Ordinal))
            {
                File.Move(backup, destination, overwrite: true);
            }
            else
            {
                File.Delete(backup);
            }
        }
        catch (IOException)
        {
            // najbolji pokusaj: izvorna greska zamjene se i dalje prijavljuje
        }
        catch (UnauthorizedAccessException)
        {
            // najbolji pokusaj
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // best-effort
        }
        catch (UnauthorizedAccessException)
        {
            // best-effort
        }
    }
}
