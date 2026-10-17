using Inostvor.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Inostvor.Sdk.Import;

/// <summary>
/// R3-E (R3-D17): registracija usmjerivača uvoza. <see cref="IDxfImporter"/> i <see cref="IImportIdentityProvider"/>
/// aplikacije su UVIJEK <see cref="ImportRouter"/> nad svim registriranim <see cref="IImportPlugin"/>-ima — nikad
/// „zadnji registrirani plugin". Idempotentno: svaki importer modul smije pozvati ovu metodu.
/// </summary>
public static class ImportRoutingServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorImportRouting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // R3-D21: sažetak preskočenih entiteta ide u log aplikacije (konzola) pri svakom uvozu, i pri ponovnoj obradi.
        services.TryAddSingleton(sp => new ImportRouter(
            sp.GetServices<IImportPlugin>(),
            sp.GetService<ILoggerFactory>()?.CreateLogger("Inostvor.Import")));
        services.TryAddSingleton<IDxfImporter>(sp => sp.GetRequiredService<ImportRouter>());
        services.TryAddSingleton<IImportIdentityProvider>(sp => sp.GetRequiredService<ImportRouter>());

        return services;
    }
}
