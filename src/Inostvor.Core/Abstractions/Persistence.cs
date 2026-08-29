using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>Spremište projekta — .ino kontejner na disku (ADR-005: projekt je DATOTEKA).</summary>
public interface IProjectStore
{
    /// <summary>Trenutna verzija formata koju pisač proizvodi.</summary>
    int CurrentFormatVersion { get; }

    /// <summary>
    /// Sprema projekt uz OPCIONALNE izvedene cacheve (nijedan nije izvor istine): legacy projekt-razina
    /// <paramref name="cache"/>, ADR-035 Layer 2 per-part <paramref name="partToolpaths"/> i Layer 1 base
    /// <paramref name="baseToolpaths"/>. Svi <c>null</c> = spremi samo projekt (unatrag kompatibilno).
    /// </summary>
    Task SaveAsync(
        ProjectDocument document,
        string path,
        ToolpathCache? cache = null,
        PartToolpathCache? partToolpaths = null,
        BaseToolpathCacheSnapshot? baseToolpaths = null);

    /// <summary>
    /// Učitava projekt; stariji formati se migriraju kroz lanac migracija.
    /// Cache se vraća SAMO ako mu se hash ulaza i verzija cjevovoda podudaraju s
    /// aktualnim stanjem — inače je LoadedProject.Cache null (pozivatelj regenerira).
    /// </summary>
    Task<LoadedProject> LoadAsync(string path);
}

/// <summary>Biblioteka profila strojeva (SQLite, aplikacijska razina).</summary>
public interface IMachineProfileRepository
{
    IReadOnlyList<MachineProfile> GetAll();

    void Save(MachineProfile profile);

    /// <summary>Brisanje po stabilnom Id-u (ADR-006).</summary>
    void Delete(Guid id);

    /// <summary>Javlja se nakon Save/Delete (ADR-025) — stablo osvježi „Profili strojeva".</summary>
    event EventHandler? Changed;
}

/// <summary>Biblioteka tehnologija (SQLite, aplikacijska razina).</summary>
public interface ITechnologyRepository
{
    IReadOnlyList<TechnologyEntry> GetAll();

    void Save(TechnologyEntry entry);

    void Delete(Guid id);

    /// <summary>Javlja se nakon Save/Delete (ADR-025) — stablo osvježi „Tehnologije".</summary>
    event EventHandler? Changed;
}

/// <summary>ADR-040 A-4: biblioteka Path Rules skupova (SQLite, JSON blob — isti obrazac kao tehnologije).</summary>
public interface IPathRuleSetRepository
{
    IReadOnlyList<PathRuleSetEntry> GetAll();

    void Save(PathRuleSetEntry entry);

    void Delete(Guid id);

    /// <summary>Javlja se nakon Save/Delete — stablo/biblioteka se osvježe.</summary>
    event EventHandler? Changed;
}

/// <summary>Key-value postavke aplikacije (SQLite).</summary>
public interface ISettingsRepository
{
    string? GetValue(string key);

    void SetValue(string key, string value);
}

/// <summary>Prijenos postavki među računalima: profili + tehnologije + postavke u jednu JSON datoteku.</summary>
public interface ISettingsPortService
{
    string ExportToJson();

    /// <summary>Uvozi bundle; postojeći zapisi istog identiteta se zamjenjuju. Vraća sažetak.</summary>
    string ImportFromJson(string json);
}

/// <summary>Automatsko spremanje + oporavak nakon pada.</summary>
public interface IAutoSaveService
{
    string AutoSavePath { get; }

    /// <summary>True ako prošla sesija NIJE čisto završila i autosave postoji.</summary>
    bool RecoveryAvailable { get; }

    void MarkSessionStart();

    void MarkCleanExit();

    void ClearAutoSave();
}
