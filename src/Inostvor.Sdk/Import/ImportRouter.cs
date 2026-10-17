using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Microsoft.Extensions.Logging;

namespace Inostvor.Sdk.Import;

/// <summary>
/// R3-E (R3-D17, R3-D18): JEDINI <see cref="IDxfImporter"/> i <see cref="IImportIdentityProvider"/> aplikacije.
/// Uvoz i identitet biraju se po EKSTENZIJI (bez obzira na velika/mala slova) iz skupa SVIH registriranih
/// <see cref="IImportPlugin"/>-a. Pravila su izričita i provjeravaju se pri izgradnji (fail-fast):
/// <list type="bullet">
/// <item>ista ekstenzija u dva plugina → <see cref="InvalidOperationException"/> s imenima oba plugina; nikad
/// „zadnja registracija pobjeđuje";</item>
/// <item>svaki plugin mora implementirati <see cref="IImportIdentitySource"/> (F0: nema otiska bez identiteta);</item>
/// <item>ekstenzija mora počinjati točkom i imati bar jedan znak iza nje.</item>
/// </list>
/// Usmjerivač nema pravila geometrije — samo bira importer i identitet.
/// <para>R3-E E2 (R3-D21): nakon SVAKOG uvoza (prvog i svake ponovne obrade) zapisuje u log sažetak SVIH preskočenih
/// entiteta grupiran po kodu i razlogu (<see cref="ImportWarningSummary"/>), ne samo prvih N upozorenja.</para>
/// </summary>
public sealed class ImportRouter : IDxfImporter, IImportIdentityProvider
{
    private readonly Dictionary<string, Route> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger? _logger;

    public ImportRouter(IEnumerable<IImportPlugin> plugins)
        : this(plugins, null)
    {
    }

    /// <param name="plugins">Svi registrirani import plugini.</param>
    /// <param name="logger">Log za sažetak preskočenih entiteta (R3-D21); <c>null</c> = bez zapisa.</param>
    public ImportRouter(IEnumerable<IImportPlugin> plugins, ILogger? logger)
    {
        _logger = logger;
        ArgumentNullException.ThrowIfNull(plugins);
        var list = plugins.ToList();
        if (list.Count == 0)
        {
            throw new InvalidOperationException("Nijedan import plugin nije registriran.");
        }

        var names = new List<string>();
        foreach (var plugin in list)
        {
            if (plugin is not IImportIdentitySource identitySource)
            {
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                    $"Import plugin '{plugin.Id}' ne daje identitet uvoza (IImportIdentitySource) — otisak dijela bez identiteta nije dopušten."));
            }

            var importer = plugin.CreateImporter();
            var identity = identitySource.CreateIdentityProvider();
            names.Add(importer.Name);
            foreach (var raw in plugin.FileExtensions)
            {
                var extension = Normalize(raw)
                    ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                        $"Import plugin '{plugin.Id}' prijavljuje neispravnu ekstenziju '{raw}'."));

                if (_routes.TryGetValue(extension, out var existing))
                {
                    throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                        $"Ekstenziju '{extension}' prijavljuju dva import plugina: '{existing.PluginId}' i '{plugin.Id}'. Izbor po redoslijedu registracije nije dopušten."));
                }

                _routes[extension] = new Route(plugin.Id, importer, identity);
            }
        }

        SupportedExtensions = _routes.Keys.Order(StringComparer.Ordinal).ToList();
        Name = string.Join(" + ", names);
    }

    /// <summary>Podržane ekstenzije kako ih plugini prijavljuju (ugovor: mala slova, s točkom), abecedno — jedini izvor za
    /// birače datoteka. Usporedba pri usmjeravanju ne razlikuje velika i mala slova (<c>.DWG</c> = <c>.dwg</c>).</summary>
    public IReadOnlyList<string> SupportedExtensions { get; }

    public string Name { get; }

    /// <summary>Importer za putanju ili <c>null</c> ako ekstenzija nije podržana.</summary>
    public IDxfImporter? ImporterFor(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return Normalize(Path.GetExtension(filePath)) is { } ext && _routes.TryGetValue(ext, out var route)
            ? route.Importer
            : null;
    }

    public ImportResult Import(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ImportResult.Fail("Putanja datoteke nije zadana.");
        }

        var importer = ImporterFor(filePath);
        if (importer is null)
        {
            return ImportResult.Fail(string.Create(CultureInfo.InvariantCulture,
                $"Format datoteke '{Path.GetExtension(filePath)}' nije podržan (podržano: {string.Join(", ", SupportedExtensions)})."));
        }

        var result = importer.Import(filePath);
        LogSkipped(filePath, result);
        return result;
    }

    /// <summary>R3-D21: sažetak SVIH preskočenih entiteta (grupe kod + razlog), pri svakom uvozu.</summary>
    private void LogSkipped(string filePath, ImportResult result)
    {
        if (_logger is null || !result.Success || !_logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var total = ImportWarningSummary.CountSkipped(result);
        if (total == 0)
        {
            return;
        }

        var file = Path.GetFileName(filePath);
        var truncated = ImportWarningSummary.IsTruncated(result) ? " (granica upozorenja dosegnuta — stvarni broj može biti veći)" : string.Empty;
        _logger.LogWarning("Uvoz {File}: preskočeno entiteta: {Count}{Truncated}", file, total, truncated);
        foreach (var group in ImportWarningSummary.Groups(result))
        {
            _logger.LogWarning("Uvoz {File}: {Count}× [{Code}] {Message}", file, group.Count, group.Code, group.Message);
        }
    }

    /// <summary>
    /// Identitet po ekstenziji <see cref="ProjectDxfSource.FileName"/>. Nepoznata ekstenzija → iznimka: izvor koji se ne
    /// može uvesti nema identitet, a otisak/cache bez identiteta nije dopušten (F0).
    /// </summary>
    public ImportIdentity GetIdentity(ProjectDxfSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var extension = Normalize(Path.GetExtension(source.FileName));
        if (extension is not null && _routes.TryGetValue(extension, out var route))
        {
            return route.Identity.GetIdentity(source);
        }

        throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
            $"Izvor '{source.FileName}': format nije podržan, identitet uvoza se ne može odrediti."));
    }

    private static string? Normalize(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return null;
        }

        var trimmed = extension.Trim();
        return trimmed.Length > 1 && trimmed[0] == '.' ? trimmed : null;
    }

    private sealed record Route(string PluginId, IDxfImporter Importer, IImportIdentityProvider Identity);
}
