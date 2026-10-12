using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Data.Project;

/// <summary>
/// .ino format (ADR-005, ADR-006): ZIP kontejner s
///   manifest.json  — {"formatVersion": N}
///   project.json   — ProjectDocument (enumi kao stringovi, uvlačeno)
///   dxf/&lt;id&gt;/&lt;ime&gt; — bajtovi JOB-ovih kopija DXF-ova (G1: unos po Id-u izvora; stari projekti
///                    imaju dxf/&lt;ime&gt; i čitaju se dalje — ime unosa je zapisano u SourcePath)
///   cache/toolpath.json — OPCIONALNI izvedeni podaci (nije izvor istine)
/// Odabran je ZIP+JSON jer je čitljiv standardnim alatima i za 10+ godina;
/// derivirani podaci se ne spremaju (regeneriraju se deterministički iz izvora).
/// Nepoznate sekcije u Extensions čuvaju se netaknute (forward compatibility).
/// Učitavanje starijih verzija ide kroz lanac IProjectMigration koraka.
/// </summary>
internal sealed class ProjectStore : IProjectStore
{
    private readonly IReadOnlyList<IProjectMigration> _migrations;
    private readonly IDxfWorkingCopyStore? _workingCopies;
    private readonly IImportIdentityProvider? _importIdentities;

    /// <param name="migrations">Lanac migracija formata.</param>
    /// <param name="workingCopies">
    /// G2: radno spremište sesije — učitani izvori raspakiraju se u njega (zaštićeno od čišćenja dok sesija živi).
    /// <c>null</c> (testovi) = vlastiti privremeni direktorij po učitavanju, kao prije.
    /// </param>
    /// <param name="importIdentities">
    /// F0 (ADR-047 §5.4): identitet importera ulazi u ključ projektnog cachea (ADR-006). <c>null</c> = cache projekta
    /// s DXF izvorima se NE prihvaća (sigurno: preračun, nikad stara putanja); projekt bez izvora se ne mijenja.
    /// U aplikaciji ga DI uvijek daje (Import.NetDxf).
    /// </param>
    public ProjectStore(
        IEnumerable<IProjectMigration> migrations,
        IDxfWorkingCopyStore? workingCopies = null,
        IImportIdentityProvider? importIdentities = null)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        _migrations = migrations.OrderBy(m => m.FromVersion).ToList();
        _workingCopies = workingCopies;
        _importIdentities = importIdentities;
    }

    /// <summary>G1: ime unosa u kontejneru jedinstveno po Id-u izvora — dva izvora istog imena ne mogu se sudariti.</summary>
    internal static string EntryNameFor(ProjectDxfSource source)
        => "dxf/" + source.Id.ToString("N") + "/" + source.FileName;

    // ADR-045 A-8.2b.3: v2 = PathRules storage je ConditionRuleDef (WHEN→THEN). Stari v1 (.ino s legacy PathRuleDef)
    // se pri Loadu migrira kroz PathRulesV1ToV2Migration PRIJE deserijalizacije u ConditionRuleDef.
    public int CurrentFormatVersion => 3;

    /// <summary>
    /// ADR-035 Inc 1: sprema uz OPCIONALNE izvedene cacheve — Layer 2 per-part (<c>cache/part-toolpaths.json</c>)
    /// i Layer 1 base (<c>cache/base-toolpaths.json</c>), oba odvojena od legacy projekt-razina cachea. Sve su
    /// izvedeni podaci (nisu izvor istine); brisanje ne mijenja projektne odluke.
    /// </summary>
    public async Task SaveAsync(
        ProjectDocument document,
        string path,
        ToolpathCache? cache = null,
        PartToolpathCache? partToolpaths = null,
        BaseToolpathCacheSnapshot? baseToolpaths = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Atomarno: piši u temp pa zamijeni (pad usred spremanja ne uništava stari projekt).
        var tempPath = path + ".tmp";
        await using (var stream = File.Create(tempPath))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var manifest = zip.CreateEntry("manifest.json");
            await using (var writer = new StreamWriter(manifest.Open()))
            {
                await writer.WriteAsync(FormattableString.Invariant(
                    $"{{\n  \"formatVersion\": {CurrentFormatVersion}\n}}\n"));
            }

            // DXF izvori: kopiraj bajtove JOB-ove kopije (G2: SourcePath je kopija, ne izvorna datoteka);
            // u dokumentu putanja postaje ime unosa u kontejneru (G1: po Id-u izvora).
            var containedSources = new List<ProjectDxfSource>();
            foreach (var source in document.DxfSources)
            {
                var entryName = EntryNameFor(source);
                var entry = zip.CreateEntry(entryName);
                await using (var target = entry.Open())
                await using (var origin = File.OpenRead(source.SourcePath))
                {
                    await origin.CopyToAsync(target);
                }

                containedSources.Add(source with { SourcePath = entryName });
            }

            var projectEntry = zip.CreateEntry("project.json");
            await using (var writer = new StreamWriter(projectEntry.Open()))
            {
                var toWrite = document with { DxfSources = containedSources };
                await writer.WriteAsync(JsonSerializer.Serialize(toWrite, ProjectJson.Options));
            }

            // Opcionalni cache — spremljen odvojeno od istine; brisanje datoteke
            // iz kontejnera ne mijenja projekt, samo usporava sljedeće otvaranje.
            if (cache is not null)
            {
                var cacheEntry = zip.CreateEntry("cache/toolpath.json");
                await using var cacheWriter = new StreamWriter(cacheEntry.Open());
                await cacheWriter.WriteAsync(JsonSerializer.Serialize(cache, ProjectJson.Options));
            }

            // ADR-035 Inc 1: per-part toolpath cache (Layer 2) — odvojena datoteka, isti opt-in princip.
            if (partToolpaths is not null)
            {
                var partEntry = zip.CreateEntry("cache/part-toolpaths.json");
                await using var partWriter = new StreamWriter(partEntry.Open());
                await partWriter.WriteAsync(JsonSerializer.Serialize(partToolpaths, ProjectJson.Options));
            }

            // ADR-035 Inc 1: base-toolpath cache (Layer 1) — odvojena datoteka; ključ PartProcessingFingerprint.
            if (baseToolpaths is not null)
            {
                var baseEntry = zip.CreateEntry("cache/base-toolpaths.json");
                await using var baseWriter = new StreamWriter(baseEntry.Open());
                await baseWriter.WriteAsync(JsonSerializer.Serialize(baseToolpaths, ProjectJson.Options));
            }
        }

        File.Move(tempPath, path, overwrite: true);
    }

    public async Task<LoadedProject> LoadAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var zip = ZipFile.OpenRead(path);

        var manifestEntry = zip.GetEntry("manifest.json")
            ?? throw new InvalidDataException("Nije Inostvor projekt: nedostaje manifest.json.");
        int version;
        using (var reader = new StreamReader(manifestEntry.Open()))
        {
            var manifest = JsonNode.Parse(await reader.ReadToEndAsync())
                ?? throw new InvalidDataException("Neispravan manifest.json.");
            version = manifest["formatVersion"]?.GetValue<int>()
                ?? throw new InvalidDataException("manifest.json nema formatVersion.");
        }

        if (version > CurrentFormatVersion)
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"Projekt je formata v{version}, a ova verzija Inostvora čita do v{CurrentFormatVersion}. Ažuriraj Inostvor."));
        }

        var projectEntry = zip.GetEntry("project.json")
            ?? throw new InvalidDataException("Nije Inostvor projekt: nedostaje project.json.");
        JsonNode projectNode;
        using (var reader = new StreamReader(projectEntry.Open()))
        {
            projectNode = JsonNode.Parse(await reader.ReadToEndAsync())
                ?? throw new InvalidDataException("Neispravan project.json.");
        }

        // Lanac migracija: v → v+1 → … → Current. Kompatibilnost se nikad ne razbija.
        while (version < CurrentFormatVersion)
        {
            var step = _migrations.FirstOrDefault(m => m.FromVersion == version)
                ?? throw new InvalidDataException(FormattableString.Invariant(
                    $"Nedostaje migracija formata v{version} → v{version + 1}."));
            projectNode = step.Migrate(projectNode);
            version++;
        }

        var document = projectNode.Deserialize<ProjectDocument>(ProjectJson.Options)
            ?? throw new InvalidDataException("project.json se ne može pročitati.");

        // Raspakiraj DXF izvore u temp — pipeline ih uvozi kao obične datoteke.
        //
        // JEDINSTVENOST: Environment.TickCount64 ima rezoluciju ~15 ms, pa dva otvaranja
        // projekta u istom trenutku dobiju ISTI direktorij i drugo puca s "file in use".
        // GUID to isključuje.
        var sessionRoot = DxfWorkingCopyStore.DefaultRoot();
        CleanupStaleExtractions(sessionRoot);

        string? extractDir = null;
        string NewTarget(string fileName)
        {
            if (_workingCopies is not null)
            {
                return _workingCopies.NewPath(fileName);
            }

            extractDir ??= Directory.CreateDirectory(Path.Combine(sessionRoot,
                Path.GetFileNameWithoutExtension(path) + "_" + Guid.NewGuid().ToString("N")[..8])).FullName;
            var directory = Directory.CreateDirectory(Path.Combine(extractDir, Guid.NewGuid().ToString("N"))).FullName;
            return Path.Combine(directory, Path.GetFileName(fileName));
        }

        // G1 (P5): svaki izvor dobiva VLASTITU datoteku. Stari projekti mogu imati više unosa ISTOG imena
        // (ZipArchive ih je dopuštao), a raspakiranje s overwrite je tada svim izvorima davalo isti sadržaj.
        // Unosi istog imena troše se REDOM kojim su zapisani — tim istim redom kojim su izvori u dokumentu.
        var entriesByName = new Dictionary<string, Queue<ZipArchiveEntry>>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if (!entriesByName.TryGetValue(entry.FullName, out var queue))
            {
                queue = new Queue<ZipArchiveEntry>();
                entriesByName[entry.FullName] = queue;
            }

            queue.Enqueue(entry);
        }

        var extracted = new List<ProjectDxfSource>();
        foreach (var source in document.DxfSources)
        {
            if (!entriesByName.TryGetValue(source.SourcePath, out var queue) || queue.Count == 0)
            {
                throw new InvalidDataException($"U projektu nedostaje '{source.SourcePath}'.");
            }

            var entry = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
            var target = NewTarget(source.FileName);
            entry.ExtractToFile(target, overwrite: false);
            extracted.Add(source with { SourcePath = target });
        }

        var finalDocument = document with { DxfSources = extracted };

        return new LoadedProject(finalDocument, version, ReadValidCache(zip, finalDocument))
        {
            PartToolpaths = ReadValidPartToolpaths(zip),
            BaseToolpaths = ReadValidBaseToolpaths(zip),
        };
    }

    /// <summary>
    /// ADR-035 Inc 1 (Layer 1): čita base-toolpath cache. Odbacuje CIJELI snapshot ako <c>PipelineVersion</c>
    /// ne odgovara aktualnom (ADR-006; PartProcessingFingerprint ne nosi verziju cjevovoda), neispravan JSON = null.
    /// </summary>
    private static BaseToolpathCacheSnapshot? ReadValidBaseToolpaths(ZipArchive zip)
    {
        var entry = zip.GetEntry("cache/base-toolpaths.json");
        if (entry is null)
        {
            return null;
        }

        try
        {
            using var reader = new StreamReader(entry.Open());
            var snapshot = JsonSerializer.Deserialize<BaseToolpathCacheSnapshot>(reader.ReadToEnd(), ProjectJson.Options);
            return snapshot is null || snapshot.PipelineVersion != CacheKey.PipelineVersion ? null : snapshot;
        }
        catch (JsonException)
        {
            return null; // oštećen cache = nema cachea
        }
    }

    /// <summary>
    /// ADR-035 Inc 1: čita per-part cache. Odbacuje CIJELI cache ako <c>PipelineVersion</c> ne odgovara
    /// aktualnom (ADR-006 „nikad možda-valjan"), neispravan JSON = null. Per-part fingerprint valjanost
    /// NE provjerava ovdje — to je odluka iznad persistence sloja (<see cref="PartToolpathCache.FindValid"/>).
    /// </summary>
    private static PartToolpathCache? ReadValidPartToolpaths(ZipArchive zip)
    {
        var entry = zip.GetEntry("cache/part-toolpaths.json");
        if (entry is null)
        {
            return null;
        }

        try
        {
            using var reader = new StreamReader(entry.Open());
            var cache = JsonSerializer.Deserialize<PartToolpathCache>(reader.ReadToEnd(), ProjectJson.Options);
            return cache is null || cache.PipelineVersion != CacheKey.PipelineVersion ? null : cache;
        }
        catch (JsonException)
        {
            return null; // oštećen cache = nema cachea
        }
    }

    /// <summary>
    /// Briše raspakirane DXF-ove iz PRIJAŠNJIH sesija (starije od 24 h). Bez ovoga bi
    /// svako otvaranje projekta trajno ostavljalo direktorij u %Temp%. Greške se tiho
    /// progutaju — čišćenje smeća nikad ne smije spriječiti otvaranje projekta.
    /// </summary>
    internal static void CleanupStaleExtractions(string sessionRoot)
    {
        try
        {
            if (!Directory.Exists(sessionRoot))
            {
                Directory.CreateDirectory(sessionRoot);
                return;
            }

            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var dir in Directory.GetDirectories(sessionRoot))
            {
                try
                {
                    // G2: direktorij žive sesije (zauzeta brava) se NE dira, koliko god star bio — njegove kopije
                    // su JOB-ova geometrija i povijest izmjena još radi s njima.
                    if (DxfWorkingCopyStore.IsInUse(dir))
                    {
                        continue;
                    }

                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                }
                catch (IOException)
                {
                    // Direktorij je u upotrebi (druga instanca Inostvora) — preskoči.
                }
                catch (UnauthorizedAccessException)
                {
                    // Nema prava — preskoči.
                }
            }
        }
        catch (IOException)
        {
            // Čišćenje je best-effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Čišćenje je best-effort.
        }
    }

    /// <summary>
    /// Cache se prihvaća SAMO ako se podudaraju (a) verzija cjevovoda i (b) hash svih
    /// ulaza izračunat iz TRENUTNOG stanja projekta. Svaka nepodudarnost, neispravan
    /// JSON ili nedostajuća datoteka → null (tiha regeneracija). Cache nikad ne smije
    /// uzrokovati grešku otvaranja projekta.
    /// </summary>
    private ToolpathCache? ReadValidCache(ZipArchive zip, ProjectDocument document)
    {
        var entry = zip.GetEntry("cache/toolpath.json");
        if (entry is null)
        {
            return null;
        }

        try
        {
            using var reader = new StreamReader(entry.Open());
            var cache = JsonSerializer.Deserialize<ToolpathCache>(reader.ReadToEnd(), ProjectJson.Options);
            if (cache is null || cache.PipelineVersion != CacheKey.PipelineVersion)
            {
                return null;
            }

            if (document.DxfSources.Count > 0 && _importIdentities is null)
            {
                return null; // F0: bez identiteta importera ključ se ne može provjeriti → nikad prihvatiti
            }

            var expected = CacheKey.ComputeInputHash(document.DxfSources, document.Technology, _importIdentities);
            return string.Equals(cache.InputHash, expected, StringComparison.Ordinal) ? cache : null;
        }
        catch (JsonException)
        {
            return null; // oštećen cache = nema cachea
        }
    }
}
