using Inostvor.Sdk.Import;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-E (R3-D17): jedina javna ulazna točka DWG modula. Registrira SAMO plugin (idempotentno) i osigurava usmjerivač
/// uvoza; <c>IDxfImporter</c> i identitet uvoza daje <see cref="ImportRouter"/> po ekstenziji. Implementacije su internal.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorDwgImport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IImportPlugin, AcadSharpImportPlugin>());
        services.AddInostvorImportRouting();

        return services;
    }
}
