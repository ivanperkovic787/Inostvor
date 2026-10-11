using Inostvor.Core.Abstractions;
using Inostvor.Data.Project;
using Inostvor.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.Data;

/// <summary>
/// Jedina javna ulazna točka modula (M8, ADR-005): persistencija projekta (.ino),
/// SQLite biblioteke (profili/tehnologije/postavke) i autosave. Implementacije su
/// internal; SQLite baza i autosave žive u <paramref name="appDataDirectory"/>.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorData(this IServiceCollection services, string appDataDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);

        Directory.CreateDirectory(appDataDirectory);

        services.AddSingleton(new SqliteDatabase(
            "Data Source=" + Path.Combine(appDataDirectory, "inostvor.db")));
        services.AddSingleton<IMachineProfileRepository, MachineProfileRepository>();
        services.AddSingleton<ITechnologyRepository, TechnologyRepository>();
        services.AddSingleton<IPathRuleSetRepository, PathRuleSetRepository>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<ISettingsPortService, SettingsPortService>();

        // ADR-045 A-8.2b.3: registriraj lanac migracija formata projekta. ProjectStore ih razrješava kroz
        // IEnumerable<IProjectMigration>; v1→v2 pretvara legacy PathRuleDef → ConditionRuleDef PRIJE deserijalizacije.
        services.AddSingleton<IProjectMigration, PathRulesV1ToV2Migration>();
        services.AddSingleton<IProjectMigration, SheetNestingParametersV2ToV3Migration>();   // N6.0: margina / razmak na lim
        // G2: JOB-ove kopije geometrije žive u radnom spremištu sesije; ProjectStore u njega i raspakirava.
        services.AddSingleton<IDxfWorkingCopyStore, DxfWorkingCopyStore>();
        services.AddSingleton<IProjectStore, ProjectStore>();
        services.AddSingleton<IAutoSaveService>(new AutoSaveService(appDataDirectory));

        return services;
    }
}
