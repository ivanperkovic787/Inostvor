namespace Inostvor.Cad;

/// <summary>
/// Utvrđuje je li odredište ZAPISA isti datotečni zapis kao izvorni crtež (zaštita izvornika, ADR-048 §1a). Ne smije se oslanjati samo na
/// usporedbu putanja: poveznice (datoteke i mape), junction-i, drugi nazivi, velika/mala slova, tvrde poveznice.
/// Rezultat <see cref="Result.Unknown"/> znači „ne može se pouzdano utvrditi" i pozivatelj MORA odbiti zapis.
/// </summary>
internal static class SourceIdentity
{
    internal enum Result
    {
        Different,
        Same,
        Unknown,
    }

    internal static Result Compare(string? source, string destination)
    {
        if (string.IsNullOrEmpty(source))
        {
            return Result.Different;
        }

        string srcFull;
        string dstFull;
        try
        {
            srcFull = Path.GetFullPath(source);
            dstFull = Path.GetFullPath(destination);
        }
        catch (ArgumentException)
        {
            return Result.Unknown;
        }
        catch (NotSupportedException)
        {
            return Result.Unknown;
        }

        // Odredište ne postoji: zapis stvara NOVU datoteku, pa ne može biti izvor.
        if (!File.Exists(dstFull))
        {
            return Result.Different;
        }

        // Izvor ne postoji (obrisan/premješten): nema što prepisati.
        if (!File.Exists(srcFull))
        {
            return Result.Different;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        try
        {
            if (string.Equals(Canonical(srcFull), Canonical(dstFull), comparison))
            {
                return Result.Same;
            }
        }
        catch (IOException)
        {
            return Result.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Unknown;
        }

        // Windows: odluku donosi OS. Izvor se drži otvoren (dijeljenje samo za čitanje); ako se ISTA datoteka (tvrda poveznica,
        // junction, kratki naziv ...) pokuša otvoriti za pisanje, otvaranje pada zbog dijeljenja. Otvaranje za pisanje NE mijenja sadržaj.
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var held = new FileStream(srcFull, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    using var probe = new FileStream(dstFull, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    return Result.Different;
                }
                catch (IOException)
                {
                    return Result.Unknown; // ista datoteka ILI zaključana od drugog procesa: ne razlikuje se, pa se odbija
                }
                catch (UnauthorizedAccessException)
                {
                    return Result.Unknown;
                }
            }
            catch (IOException)
            {
                return Result.Unknown;
            }
            catch (UnauthorizedAccessException)
            {
                return Result.Unknown;
            }
        }

        // Ostali sustavi: kanonska usporedba iznad je jedina provjera (aplikacija je Windows).
        return Result.Different;
    }

    /// <summary>Putanja s razriješenim poveznicama na svakoj razini (mape i datoteka).</summary>
    private static string Canonical(string full)
    {
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        foreach (var segment in full[root.Length..].Split(separators, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null)
            {
                current = target.FullName;
            }
        }

        return current;
    }
}
