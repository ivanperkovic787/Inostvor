using System.Text.Json;
using Dapper;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Data.Project;

namespace Inostvor.Data.Sqlite;

/// <summary>Profili strojeva kao JSON redci (shema se ne mijenja s poljima profila).</summary>
internal sealed class MachineProfileRepository : IMachineProfileRepository
{
    private readonly SqliteDatabase _db;

    public MachineProfileRepository(SqliteDatabase db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public IReadOnlyList<MachineProfile> GetAll()
        => _db.Connection
            .Query<string>("SELECT json FROM machine_profiles ORDER BY name")
            .Select(json => JsonSerializer.Deserialize<MachineProfile>(json, ProjectJson.Options)!)
            .ToList();

    public event EventHandler? Changed;

    public void Save(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        // ADR-045 A-8.2b.5: format=2 se piše EKSPLICITNO (profil nosi DefaultTechnology.PathRules kao ConditionRuleDef).
        _db.Connection.Execute(
            "INSERT INTO machine_profiles (id, name, format, json) VALUES (@Id, @Name, 2, @Json) " +
            "ON CONFLICT(id) DO UPDATE SET name = @Name, format = 2, json = @Json",
            new
            {
                Id = profile.Id.ToString("D"),
                profile.Name,
                Json = JsonSerializer.Serialize(profile, ProjectJson.Options),
            });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Brisanje po STABILNOM Id-u (ADR-006) — preimenovanje ne razbija referencu.</summary>
    public void Delete(Guid id)
    {
        _db.Connection.Execute("DELETE FROM machine_profiles WHERE id = @id", new { id = id.ToString("D") });
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Biblioteka tehnologija.</summary>
internal sealed class TechnologyRepository : ITechnologyRepository
{
    private readonly SqliteDatabase _db;

    public TechnologyRepository(SqliteDatabase db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public IReadOnlyList<TechnologyEntry> GetAll()
        => _db.Connection
            .Query<string>("SELECT json FROM technologies ORDER BY name")
            .Select(json => JsonSerializer.Deserialize<TechnologyEntry>(json, ProjectJson.Options)!)
            .ToList();

    public event EventHandler? Changed;

    public void Save(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        // ADR-045 A-8.2b.5: format=2 se piše EKSPLICITNO (Settings.PathRules su ConditionRuleDef).
        _db.Connection.Execute(
            "INSERT INTO technologies (id, name, format, json) VALUES (@Id, @Name, 2, @Json) " +
            "ON CONFLICT(id) DO UPDATE SET name = @Name, format = 2, json = @Json",
            new
            {
                Id = entry.Id.ToString("D"),
                entry.Name,
                Json = JsonSerializer.Serialize(entry, ProjectJson.Options),
            });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Delete(Guid id)
    {
        _db.Connection.Execute("DELETE FROM technologies WHERE id = @id", new { id = id.ToString("D") });
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>ADR-040 A-4: biblioteka Path Rules skupova — JSON redci (isti obrazac kao tehnologije).</summary>
internal sealed class PathRuleSetRepository : IPathRuleSetRepository
{
    private readonly SqliteDatabase _db;

    public PathRuleSetRepository(SqliteDatabase db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public IReadOnlyList<PathRuleSetEntry> GetAll()
        => _db.Connection
            .Query<string>("SELECT json FROM path_rule_sets ORDER BY name")
            .Select(json => JsonSerializer.Deserialize<PathRuleSetEntry>(json, ProjectJson.Options)!)
            .ToList();

    public event EventHandler? Changed;

    public void Save(PathRuleSetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // ADR-045 A-8.2b.4: novi zapisi su UVIJEK v2 (ConditionRuleDef). format=2 se piše eksplicitno (ne oslanja
        // se na default kolone), pa GetAll može deserijalizirati bez sniffinga — migracija na open-u drži invarijantu.
        _db.Connection.Execute(
            "INSERT INTO path_rule_sets (id, name, format, json) VALUES (@Id, @Name, 2, @Json) " +
            "ON CONFLICT(id) DO UPDATE SET name = @Name, format = 2, json = @Json",
            new
            {
                Id = entry.Id.ToString("D"),
                entry.Name,
                Json = JsonSerializer.Serialize(entry, ProjectJson.Options),
            });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Delete(Guid id)
    {
        _db.Connection.Execute("DELETE FROM path_rule_sets WHERE id = @id", new { id = id.ToString("D") });
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Key-value postavke.</summary>
internal sealed class SettingsRepository : ISettingsRepository
{
    private readonly SqliteDatabase _db;

    public SettingsRepository(SqliteDatabase db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public string? GetValue(string key)
        => _db.Connection.QuerySingleOrDefault<string>(
            "SELECT value FROM settings WHERE key = @key", new { key });

    public void SetValue(string key, string value)
        => _db.Connection.Execute(
            "INSERT INTO settings (key, value) VALUES (@key, @value) " +
            "ON CONFLICT(key) DO UPDATE SET value = @value",
            new { key, value });
}
