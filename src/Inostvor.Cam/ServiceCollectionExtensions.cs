using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
using Inostvor.Sdk.Cam;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.Cam;

/// <summary>
/// Jedina javna ulazna točka modula (M5/M6): registrira sve CAM operacije.
/// Implementacije su internal — svaka je zamjenjiva kroz svoje Core/Sdk sučelje
/// bez ikakvog uvida u unutarnje tipove modula.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorCam(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IKerfOffsetService, KerfOffsetService>();
        services.AddSingleton<IArcFitter, ArcFitter>();

        services.AddSingleton<ILeadStrategy, LineLeadStrategy>();
        services.AddSingleton<ILeadStrategy, ArcLeadStrategy>();
        services.AddSingleton<LeadGeneratorService>();
        services.AddSingleton<IOvercutService, OvercutService>();

        services.AddSingleton<ICutOrderStrategy, DefaultCutOrderStrategy>();
        services.AddSingleton<ICutOrderStrategy, NearestNeighborCutOrderStrategy>();
        services.AddSingleton<ICutOrderStrategyProvider, CutOrderStrategyProvider>();
        services.AddSingleton<IToolpathGenerator, ToolpathGenerator>();

        // Manufacturing Review (ADR-007): dijagnostika topoloških promjena kerfa
        // (nad konturama) i leadova (nad gotovom putanjom).
        services.AddSingleton<IManufacturingReviewer, KerfTopologyReviewer>();
        services.AddSingleton<ILeadDiagnostics, LeadDiagnostics>();

        return services;
    }
}
