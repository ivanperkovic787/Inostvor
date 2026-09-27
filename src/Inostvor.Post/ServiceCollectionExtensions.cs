using Inostvor.Core.Abstractions;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.Post;

/// <summary>
/// Jedina javna ulazna točka modula (M7, ADR-004): SVI postprocesori registriraju se
/// kao ravnopravni pluginovi kroz IPostProcessorPlugin. Implementacije su internal.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorPost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IPostProcessorPlugin, Mach3PostPlugin>();
        // Vlastiti identitet, ista implementacija kao Mach3 — identitet označava ciljnu platformu, ne
        // jezik kontrolera. Razdvaja se tek kad se dokaže stvarna razlika (vidi UccncPostPlugin).
        services.AddSingleton<IPostProcessorPlugin, UccncPostPlugin>();
        services.AddSingleton<IPostProcessorPlugin, Ec300PostPlugin>();
        services.AddSingleton<IPostProcessorCatalog, PostProcessorCatalog>();

        return services;
    }
}
