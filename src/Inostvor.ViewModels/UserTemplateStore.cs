using System.Text.Json;

namespace Inostvor.ViewModels;

/// <summary>Vrsta korisničkog predloška: parametarski oblik sa spremljenim mjerama ili vlastiti crtež (DXF).</summary>
public enum UserTemplateKind
{
    /// <summary>Oblik iz kataloga sa spremljenim mjerama (mijenja se kao i svaki oblik).</summary>
    Shape = 0,

    /// <summary>Vlastiti crtež (fiksna geometrija; pri umetanju samo mjerilo/rotacija).</summary>
    Drawing = 1,
}

/// <summary>Jedan unos u „Mojim predlošcima".</summary>
public sealed class UserTemplate
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    /// <summary>Korisnička podgrupa (npr. „Nosači", „Kupac X"); prazno = „Općenito".</summary>
    public string Group { get; init; } = "";

    public UserTemplateKind Kind { get; init; }

    /// <summary>Za <see cref="UserTemplateKind.Shape"/>: Id oblika iz kataloga.</summary>
    public string? TemplateId { get; init; }

    /// <summary>Za <see cref="UserTemplateKind.Shape"/>: spremljene mjere.</summary>
    public IReadOnlyDictionary<string, double>? Values { get; init; }

    /// <summary>Za <see cref="UserTemplateKind.Drawing"/>: ime datoteke u mapi crteža (<see cref="UserTemplateStore.DrawingsDirectory"/>).</summary>
    public string? DrawingFile { get; init; }
}

/// <summary>
/// „Moji predlošci" + skriveni ugrađeni oblici + zadnje upisane mjere po obliku. Sve živi u JEDNOJ mapi (templates.json + crteži/*.dxf),
/// pa se cijela biblioteka prenosi na drugo računalo kopiranjem mape. Oštećena datoteka = prazna biblioteka (nikad ne baca pri čitanju).
/// </summary>
public sealed class UserTemplateStore
{
    public const string DefaultGroup = "Općenito";

    private const string FileName = "templates.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly List<UserTemplate> _templates = [];
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, double>> _last = new(StringComparer.Ordinal);
    private readonly List<UserTemplate> _recent = [];
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);

    /// <summary>Najviše unosa u „Nedavno".</summary>
    public const int RecentCapacity = 20;

    public UserTemplateStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
        DrawingsDirectory = Path.Combine(directory, "crtezi");
        Load();
    }

    /// <summary>Mapa biblioteke (za „Otvori mapu" i prijenos).</summary>
    public string Directory { get; }

    public string DrawingsDirectory { get; }

    public IReadOnlyList<UserTemplate> Templates => _templates;

    public IReadOnlyCollection<string> HiddenIds => _hidden;

    /// <summary>„Nedavno": zadnji potvrđeni oblici S MJERAMA (ili crteži), najnoviji prvi, najviše <see cref="RecentCapacity"/>.</summary>
    public IReadOnlyList<UserTemplate> Recent => _recent;

    /// <summary>Korisnički naziv ugrađenog oblika (ili null = izvorni naziv).</summary>
    public string? AliasOf(string templateId) => _aliases.TryGetValue(templateId, out var a) ? a : null;

    /// <summary>Preimenuje ugrađeni oblik samo kod ovog korisnika; prazno/null vraća izvorni naziv.</summary>
    public void SetAlias(string templateId, string? name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        if (string.IsNullOrWhiteSpace(name))
        {
            _aliases.Remove(templateId);
        }
        else
        {
            _aliases[templateId] = name.Trim();
        }

        Save();
    }

    /// <summary>Preimenuje „Moj predložak" ili unos iz „Nedavno".</summary>
    public bool Rename(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Replace(id, t => Copy(t, name.Trim(), t.Group));
    }

    /// <summary>Premješta „Moj predložak" u (novu ili postojeću) podgrupu.</summary>
    public bool MoveToGroup(string id, string? group)
        => Replace(id, t => Copy(t, t.Name, group?.Trim() ?? ""));

    /// <summary>
    /// Dodaje u „Nedavno" (na vrh). Isti oblik s istim mjerama (ili isti crtež) se ne ponavlja — samo se pomakne na vrh s novim nazivom.
    /// </summary>
    public UserTemplate AddRecent(string name, string? templateId, IReadOnlyDictionary<string, double>? values, string? drawingFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var existing = _recent.FirstOrDefault(r => SameRecent(r, templateId, values, drawingFile));
        if (existing is not null)
        {
            _recent.Remove(existing);
        }

        var entry = new UserTemplate
        {
            Id = existing?.Id ?? Guid.NewGuid().ToString("N", System.Globalization.CultureInfo.InvariantCulture),
            Name = name.Trim(),
            Kind = drawingFile is null ? UserTemplateKind.Shape : UserTemplateKind.Drawing,
            TemplateId = templateId,
            Values = values is null ? null : new Dictionary<string, double>(values, StringComparer.Ordinal),
            DrawingFile = drawingFile,
        };
        _recent.Insert(0, entry);
        if (_recent.Count > RecentCapacity)
        {
            _recent.RemoveRange(RecentCapacity, _recent.Count - RecentCapacity);
        }

        Save();
        return entry;
    }

    public bool RemoveRecent(string id)
    {
        var removed = _recent.RemoveAll(r => string.Equals(r.Id, id, StringComparison.Ordinal)) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    private static bool SameRecent(UserTemplate r, string? templateId, IReadOnlyDictionary<string, double>? values, string? drawingFile)
    {
        if (drawingFile is not null || r.DrawingFile is not null)
        {
            return string.Equals(r.DrawingFile, drawingFile, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.Equals(r.TemplateId, templateId, StringComparison.Ordinal))
        {
            return false;
        }

        var a = r.Values ?? new Dictionary<string, double>();
        var b = values ?? new Dictionary<string, double>();
        return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 1e-9);
    }

    private static UserTemplate Copy(UserTemplate t, string name, string group) => new()
    {
        Id = t.Id,
        Name = name,
        Group = group,
        Kind = t.Kind,
        TemplateId = t.TemplateId,
        Values = t.Values,
        DrawingFile = t.DrawingFile,
    };

    private bool Replace(string id, Func<UserTemplate, UserTemplate> change)
    {
        foreach (var list in new[] { _templates, _recent })
        {
            var i = list.FindIndex(t => string.Equals(t.Id, id, StringComparison.Ordinal));
            if (i >= 0)
            {
                list[i] = change(list[i]);
                Save();
                return true;
            }
        }

        return false;
    }

    /// <summary>Postojeće podgrupe (abecedno), uvijek uključuje <see cref="DefaultGroup"/>.</summary>
    public IReadOnlyList<string> Groups
        => _templates.Select(t => GroupOf(t)).Append(DefaultGroup)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public static string GroupOf(UserTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return string.IsNullOrWhiteSpace(template.Group) ? DefaultGroup : template.Group.Trim();
    }

    public bool IsHidden(string templateId) => _hidden.Contains(templateId);

    /// <summary>Ugrađeni oblik se ne briše — samo skriva iz kataloga.</summary>
    public void Hide(string templateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        if (_hidden.Add(templateId))
        {
            Save();
        }
    }

    public void Unhide(string templateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        if (_hidden.Remove(templateId))
        {
            Save();
        }
    }

    /// <summary>Sprema postojeći oblik s upisanim mjerama pod imenom.</summary>
    public UserTemplate AddShape(string name, string? group, string templateId, IReadOnlyDictionary<string, double> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentNullException.ThrowIfNull(values);
        var t = new UserTemplate
        {
            Id = Guid.NewGuid().ToString("N", System.Globalization.CultureInfo.InvariantCulture),
            Name = name.Trim(),
            Group = group?.Trim() ?? "",
            Kind = UserTemplateKind.Shape,
            TemplateId = templateId,
            Values = new Dictionary<string, double>(values, StringComparer.Ordinal),
        };
        _templates.Add(t);
        Save();
        return t;
    }

    /// <summary>Sprema vlastiti crtež (kopija DXF-a u mapu biblioteke, pa original smije nestati).</summary>
    public UserTemplate AddDrawing(string name, string? group, string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        System.IO.Directory.CreateDirectory(DrawingsDirectory);
        var id = Guid.NewGuid().ToString("N", System.Globalization.CultureInfo.InvariantCulture);
        var ext = Path.GetExtension(sourcePath);
        var file = id + (string.IsNullOrEmpty(ext) ? ".dxf" : ext);
        File.Copy(sourcePath, Path.Combine(DrawingsDirectory, file), overwrite: false);
        var t = new UserTemplate
        {
            Id = id,
            Name = name.Trim(),
            Group = group?.Trim() ?? "",
            Kind = UserTemplateKind.Drawing,
            DrawingFile = file,
        };
        _templates.Add(t);
        Save();
        return t;
    }

    /// <summary>Briše korisnički predložak (i kopiju crteža). Vraća false ako ga nema.</summary>
    public bool Remove(string id)
    {
        var t = _templates.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
        if (t is null)
        {
            return false;
        }

        _templates.Remove(t);
        if (t.DrawingFile is not null)
        {
            _recent.RemoveAll(r => string.Equals(r.DrawingFile, t.DrawingFile, StringComparison.OrdinalIgnoreCase));
        }

        if (DrawingPath(t) is { } path && File.Exists(path))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Datoteka zaključana — unos je ipak uklonjen; ostatak se počisti sljedeći put ručno.
            }
        }

        Save();
        return true;
    }

    public UserTemplate? Find(string id) => _templates.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));

    /// <summary>Puna putanja crteža predloška (ili null za oblik).</summary>
    public string? DrawingPath(UserTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Kind == UserTemplateKind.Drawing && !string.IsNullOrWhiteSpace(template.DrawingFile)
            ? Path.Combine(DrawingsDirectory, Path.GetFileName(template.DrawingFile))
            : null;
    }

    /// <summary>Zadnje potvrđene mjere za oblik (ili null).</summary>
    public IReadOnlyDictionary<string, double>? LastValues(string templateId)
        => _last.TryGetValue(templateId, out var v) ? v : null;

    public void RememberValues(string templateId, IReadOnlyDictionary<string, double> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentNullException.ThrowIfNull(values);
        _last[templateId] = new Dictionary<string, double>(values, StringComparer.Ordinal);
        Save();
    }

    private void Load()
    {
        var path = Path.Combine(Directory, FileName);
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var dto = JsonSerializer.Deserialize<StoreDto>(File.ReadAllText(path), JsonOptions);
            if (dto is null)
            {
                return;
            }

            foreach (var t in dto.Templates ?? [])
            {
                if (string.IsNullOrWhiteSpace(t.Id) || string.IsNullOrWhiteSpace(t.Name))
                {
                    continue;
                }

                _templates.Add(FromDto(t));
            }

            foreach (var h in dto.Hidden ?? [])
            {
                _hidden.Add(h);
            }

            foreach (var t in dto.Recent ?? [])
            {
                if (!string.IsNullOrWhiteSpace(t.Id) && !string.IsNullOrWhiteSpace(t.Name))
                {
                    _recent.Add(FromDto(t));
                }
            }

            if (dto.Aliases is not null)
            {
                foreach (var (k, v) in dto.Aliases)
                {
                    _aliases[k] = v;
                }
            }

            if (dto.Last is not null)
            {
                foreach (var (k, v) in dto.Last)
                {
                    _last[k] = new Dictionary<string, double>(v, StringComparer.Ordinal);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _templates.Clear();
            _hidden.Clear();
            _last.Clear();
            _recent.Clear();
            _aliases.Clear();
        }
    }

    private static UserTemplate FromDto(TemplateDto t) => new()
    {
        Id = t.Id,
        Name = t.Name,
        Group = t.Group ?? "",
        Kind = t.Kind == 1 ? UserTemplateKind.Drawing : UserTemplateKind.Shape,
        TemplateId = t.TemplateId,
        Values = t.Values is null ? null : new Dictionary<string, double>(t.Values, StringComparer.Ordinal),
        DrawingFile = t.DrawingFile,
    };

    private static TemplateDto ToDto(UserTemplate t) => new()
    {
        Id = t.Id,
        Name = t.Name,
        Group = t.Group,
        Kind = (int)t.Kind,
        TemplateId = t.TemplateId,
        Values = t.Values?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        DrawingFile = t.DrawingFile,
    };

    private void Save()
    {
        var dto = new StoreDto
        {
            Version = 1,
            Templates = _templates.Select(ToDto).ToList(),
            Recent = _recent.Select(ToDto).ToList(),
            Aliases = new Dictionary<string, string>(_aliases, StringComparer.Ordinal),
            Hidden = _hidden.OrderBy(h => h, StringComparer.Ordinal).ToList(),
            Last = _last.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        };

        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(Path.Combine(Directory, FileName), JsonSerializer.Serialize(dto, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Bez prava pisanja: stanje ostaje u memoriji do kraja sesije.
        }
    }

    private sealed class StoreDto
    {
        public int Version { get; set; }

        public List<TemplateDto>? Templates { get; set; }

        public List<string>? Hidden { get; set; }

        public Dictionary<string, Dictionary<string, double>>? Last { get; set; }

        public List<TemplateDto>? Recent { get; set; }

        public Dictionary<string, string>? Aliases { get; set; }
    }

    private sealed class TemplateDto
    {
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        public string? Group { get; set; }

        public int Kind { get; set; }

        public string? TemplateId { get; set; }

        public Dictionary<string, double>? Values { get; set; }

        public string? DrawingFile { get; set; }
    }
}
