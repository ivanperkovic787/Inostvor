using Inostvor.Core.Abstractions;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// Jedina javna ulazna točka modula (M2): ugrađeni netDxf importer registrira se
/// kroz plugin kontrakt — isti put kojim će ići vanjski plugini (Baseline v1.1, §4.5).
/// Implementacije su internal.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorImport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IImportPlugin, NetDxfImportPlugin>();
        services.AddSingleton<IDxfImporter>(sp => sp.GetRequiredService<IImportPlugin>().CreateImporter());
        services.AddSingleton<IImportIdentityProvider, NetDxfImportIdentityProvider>(); // F0: identitet uvoza u otisku CAD dijela
        services.AddSingleton<IMarkerDxfExporter, NetDxfMarkerExporter>(); // ADR-029: izvoz DXF-a s oznakama grešaka

        return services;
    }
}
