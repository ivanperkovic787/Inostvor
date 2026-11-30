namespace Inostvor.App.Services;

/// <summary>
/// Logotip za okvir „LOGO" u izvještajima (rekapitulacija JOB-a, izvještaj lima). Korisnik ga bira u Opcije → JOB →
/// „Nova pozicija / izvještaj"; kopija se čuva u korisničkoj mapi aplikacije (<c>report-logo.png</c> ili <c>.jpg</c>), pa ne ovisi
/// o izvornoj datoteci ni o pravima pisanja u mapu programa. Stari način (<c>logo.png</c>/<c>logo.jpg</c> uz program) i dalje radi.
/// </summary>
internal static class ReportLogo
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg"];

    private static readonly string[] LegacyNames = ["logo.png", "logo.jpg"];

    private static string UserPath(string extension) => Path.Combine(CadUserSettings.Directory, "report-logo" + extension);

    /// <summary>Putanja trenutnog korisničkog logotipa ili <c>null</c>.</summary>
    public static string? CurrentPath => Extensions.Select(UserPath).FirstOrDefault(File.Exists);

    /// <summary>Bajtovi logotipa: korisnički, pa <c>logo.png</c>/<c>logo.jpg</c> uz program; <c>null</c> = prazan okvir.</summary>
    public static byte[]? Load()
    {
        var path = CurrentPath
            ?? LegacyNames.Select(n => Path.Combine(AppContext.BaseDirectory, n)).FirstOrDefault(File.Exists);
        return path is null ? null : File.ReadAllBytes(path);
    }

    /// <summary>Postavi logotip iz odabrane slike (PNG/JPG): kopija u korisničku mapu, stari se briše.</summary>
    public static void Set(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (!Extensions.Contains(extension))
        {
            throw new IOException("Logotip mora biti PNG ili JPG slika.");
        }

        Directory.CreateDirectory(CadUserSettings.Directory);
        Remove();
        File.Copy(sourcePath, UserPath(extension == ".jpeg" ? ".jpg" : extension), overwrite: true);
    }

    /// <summary>Ukloni korisnički logotip (izvještaj opet ima prazan okvir „LOGO" ili logo uz program).</summary>
    public static void Remove()
    {
        foreach (var path in Extensions.Select(UserPath).Where(File.Exists))
        {
            File.Delete(path);
        }
    }
}
