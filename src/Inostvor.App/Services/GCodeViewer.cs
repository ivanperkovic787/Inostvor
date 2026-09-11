using System.Diagnostics;
using System.Globalization;
using Inostvor.Core.Abstractions;

namespace Inostvor.App.Services;

/// <summary>
/// Nalaz 10.6 — zapiše G-kod u privremenu datoteku i otvori je sistemski pridruženim programom.
///
/// Datoteke se NE brišu tijekom sesije: usporedba dvaju programa (npr. prije i poslije promjene nul-točke)
/// je stvarni radni tok i briše li se preview odmah, usporedba nije moguća. Mapa se čisti pri pokretanju
/// aplikacije (<see cref="CleanupPreviousSession"/>).
///
/// Ekstenzija se NAMJERNO zadržava onakva kakvu je dao postprocesor (.tap, .nc…), a ne pretvara u .txt —
/// editori po njoj prepoznaju G-kod, a i sam korisnik po nazivu zna što gleda.
/// </summary>
internal sealed class GCodeViewer : IGCodeViewer
{
    private static string PreviewDirectory
        => Path.Combine(Path.GetTempPath(), "Inostvor", "preview");

    public async Task<string?> OpenAsync(string suggestedFileName, string extension, string content)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(content);

        Directory.CreateDirectory(PreviewDirectory);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var name = $"{Sanitize(suggestedFileName)}-{stamp}{Normalize(extension)}";
        var path = Path.Combine(PreviewDirectory, name);

        await File.WriteAllTextAsync(path, content).ConfigureAwait(false);

        // UseShellExecute = true: otvara program pridružen ekstenziji (Notepad za .tap/.nc ako nije
        // registriran drugi). Bez toga bi Process.Start pokušao pokrenuti samu datoteku kao izvršnu.
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        return path;
    }

    /// <summary>Briše previewe prethodnih sesija; tiho, jer neuspjeh čišćenja ne smije utjecati na rad.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Čišćenje privremenih datoteka je najbolji-trud: zaključana datoteka ili prava pristupa ne smiju srušiti start.")]
    public static void CleanupPreviousSession()
    {
        try
        {
            if (Directory.Exists(PreviewDirectory))
            {
                Directory.Delete(PreviewDirectory, recursive: true);
            }
        }
        catch (Exception)
        {
            // Datoteka je možda otvorena u editoru iz prethodne sesije — ostavi je.
        }
    }

    private static string Normalize(string extension)
        => extension.StartsWith('.') ? extension : "." + extension;

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string([.. name.Where(c => !invalid.Contains(c))]);
        return string.IsNullOrWhiteSpace(clean) ? "program" : clean;
    }
}
