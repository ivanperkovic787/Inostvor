using Inostvor.Core.Abstractions;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

        // R3-E (R3-D17): plugin se registrira idempotentno; IDxfImporter i IImportIdentityProvider (F0) daje USMJERIVAČ
        // nad svim pluginima — nikad „zadnji registrirani plugin". S jednim pluginom ponašanje za .dxf je isto kao prije.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IImportPlugin, NetDxfImportPlugin>());
        services.AddInostvorImportRouting();
        services.TryAddSingleton<IMarkerDxfExporter, NetDxfMarkerExporter>(); // ADR-029: izvoz DXF-a s oznakama grešaka

        return services;
    }
}
