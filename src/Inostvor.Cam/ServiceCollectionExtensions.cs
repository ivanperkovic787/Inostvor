using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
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

        // N1: ulazna geometrija nestinga. Odvojena od kerfa namjerno — kerf je kompenzacija reza,
        // nesting razmak je razdvajanje komada; dijeljenje puta značilo bi da tehnologija tiho
        // mijenja raspored na limu.
        services.AddSingleton<INestingGeometryService, NestingGeometryService>();

        // N4: NFP kao područje zabranjenih translacija. Keš je u instanci, pa registracija kao
        // singleton znači da traje koliko i aplikacija. To je ispravno SAMO zato što ključ nosi otisak
        // geometrije, a ne PartId (N5.4 §0): parametarski oblik se regenerira s istim Id-om, pa bi
        // PartId-ključ vraćao NFP stare geometrije. Stari unosi ostaju u kešu, ali se za novu
        // geometriju više nikad ne vraćaju.
        services.AddSingleton<INestingCollisionService, NestingCollisionService>();
        services.AddSingleton<IArcFitter, ArcFitter>();
        services.AddSingleton<IOvercutService, OvercutService>();

        // Postavljanje leada je interna pretraga kandidata (LeadPlacer u generatoru),
        // ne DI servis. ILeadStrategy ostaje Sdk plugin kontrakt (primjeri: Arc/Line).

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
