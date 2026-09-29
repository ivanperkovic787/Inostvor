using Inostvor.Cam.Nesting;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.4 §0 — identitet nesting geometrije je OTISAK KONTURE, ne <c>PartId</c>.
///
/// <para><b>Regresija koju ovo zatvara:</b> parametarski oblik se regenerira s istim <c>Id</c>-om
/// (<c>PartItemViewModel</c>: <c>_part with { Source = … }</c>). Dok je ključ nosio <c>PartId</c>,
/// singleton NFP keš vraćao je NFP STARE geometrije nakon izmjene dimenzija.</para>
///
/// <para>Pravilo: ako geometrija nije ista, ključ nije isti. Stari unos smije ostati u kešu, ali se za
/// novu geometriju više nikad ne vraća.</para>
/// </summary>
public sealed class NestingGeometryIdentityTests
{
    private static NestingGeometryService BuildService()
    {
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[]
            {
                new RingTemplate(),
                new PlateWith4HolesTemplate(),
                new CircleTemplate(),
                new RectangleTemplate(),
            }));

        var pipeline = new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
            ]));

        return new NestingGeometryService(resolver, pipeline);
    }

    private static PartSource RectangleSource(double width, double height)
        => PartSource.FromShape("std.rectangle", new Dictionary<string, double>
        {
            ["width"] = width,
            ["height"] = height,
            ["corner"] = 0.0,
        });

    private static Part Rectangle(double width, double height) => new()
    {
        Name = "Pravokutnik",
        Source = RectangleSource(width, height),
    };

    private static readonly NestingGeometryOptions Options = new()
    {
        SpacingBetweenPartsMm = 4.0,
        TessellationToleranceMm = 0.05,
    };

    /// <summary>
    /// Isti <c>Id</c>, druge dimenzije — točno ono što radi uređivanje parametara oblika. Ključ MORA
    /// biti drugi.
    /// </summary>
    [Fact]
    public void IzmjenaParametara_IstiId_DajeDrugiKljuc()
    {
        var service = BuildService();
        var prije = Rectangle(100.0, 60.0);
        var poslije = prije with { Source = RectangleSource(120.0, 60.0) };
        poslije.Id.ShouldBe(prije.Id);   // preduvjet: izmjena čuva identitet dijela

        var a = service.Resolve(prije, [], Options)!;
        var b = service.Resolve(poslije, [], Options)!;

        b.Key.ShouldNotBe(a.Key);
        b.Key.Geometry.ShouldNotBe(a.Key.Geometry);
    }

    /// <summary>
    /// REGRESIJA: isti singleton keš, isti <c>Id</c>, izmijenjena geometrija → NOVI NFP, ne stari.
    ///
    /// <para>Pravokutnik sam sa sobom: širina NFP-a je zbroj širina napuhanih obrisa, pa 100 → 120 mm
    /// mora pomaknuti širinu NFP-a za 2 × 20 = 40 mm.</para>
    /// </summary>
    [Fact]
    public void IzmjenaParametara_IstiId_KesVracaNoviNfp()
    {
        var geometry = BuildService();
        var collision = new NestingCollisionService();

        var prije = Rectangle(100.0, 60.0);
        var poslije = prije with { Source = RectangleSource(120.0, 60.0) };

        var a = geometry.Resolve(prije, [], Options)!;
        var nfpPrije = collision.GetForbiddenTranslations(a, a);

        var b = geometry.Resolve(poslije, [], Options)!;
        var nfpPoslije = collision.GetForbiddenTranslations(b, b);

        collision.CacheMisses.ShouldBe(2);
        collision.CacheHits.ShouldBe(0);
        (nfpPoslije.Bounds.Width - nfpPrije.Bounds.Width).ShouldBe(40.0, 0.05);
    }

    /// <summary>Stari unos ostaje i vraća se za STARU geometriju — keš se ne poništava, samo razlikuje.</summary>
    [Fact]
    public void PovratakNaStaruGeometriju_JePogodakKesa()
    {
        var geometry = BuildService();
        var collision = new NestingCollisionService();

        var prije = Rectangle(100.0, 60.0);
        var poslije = prije with { Source = RectangleSource(120.0, 60.0) };

        var a = geometry.Resolve(prije, [], Options)!;
        var prvi = collision.GetForbiddenTranslations(a, a);

        var b = geometry.Resolve(poslije, [], Options)!;
        collision.GetForbiddenTranslations(b, b);

        var opet = geometry.Resolve(prije, [], Options)!;
        var drugi = collision.GetForbiddenTranslations(opet, opet);

        collision.CacheHits.ShouldBe(1);
        drugi.ShouldBeSameAs(prvi);
    }

    /// <summary>Determinizam: isti ulaz dvaput → bitovno isti ključ.</summary>
    [Fact]
    public void IstaGeometrija_DajeIstiKljuc()
    {
        var service = BuildService();
        var part = Rectangle(100.0, 60.0);

        service.Resolve(part, [], Options)!.Key.ShouldBe(service.Resolve(part, [], Options)!.Key);
    }

    /// <summary>
    /// <c>PartId</c> više nije dio ključa: dva RAZLIČITA dijela istog oblika dijele NFP. To je
    /// ispravno — NFP ovisi o geometriji, ne o poslovnom identitetu.
    /// </summary>
    [Fact]
    public void DvaDijelaIstogOblika_DijeleKljuc()
    {
        var service = BuildService();
        var prvi = Rectangle(100.0, 60.0);
        var drugi = Rectangle(100.0, 60.0);
        drugi.Id.ShouldNotBe(prvi.Id);

        var a = service.Resolve(prvi, [], Options)!;
        var b = service.Resolve(drugi, [], Options)!;

        b.Key.ShouldBe(a.Key);
        b.PartId.ShouldBe(drugi.Id);   // poslovni identitet ostaje na poligonu
    }

    /// <summary>
    /// Otisak NE smije poznavati tehnologiju ni debljinu — za razliku od
    /// <c>PartProcessingFingerprint</c>. Promjena tehnologije ne smije poništiti NFP keš.
    /// </summary>
    [Fact]
    public void TehnologijaIDebljina_NeMijenjajuKljuc()
    {
        var service = BuildService();
        var bez = Rectangle(100.0, 60.0);
        var sa = bez with
        {
            Technology = TechnologySettings.Default with { KerfWidth = 1.5 },
            ThicknessMm = bez.ThicknessMm + 5.0,
        };

        service.Resolve(sa, [], Options)!.Key.ShouldBe(service.Resolve(bez, [], Options)!.Key);
    }

    /// <summary>Razmak i tolerancija ostaju u ključu — isti otisak, drugi parametri, drugi ključ.</summary>
    [Fact]
    public void RazmakITolerancija_OstajuUKljucu()
    {
        var service = BuildService();
        var part = Rectangle(100.0, 60.0);

        var osnovni = service.Resolve(part, [], Options)!.Key;
        var drugiRazmak = service.Resolve(part, [], Options with { SpacingBetweenPartsMm = 8.0 })!.Key;
        var drugaTolerancija = service.Resolve(part, [], Options with { TessellationToleranceMm = 0.1 })!.Key;

        drugiRazmak.Geometry.ShouldBe(osnovni.Geometry);
        drugiRazmak.ShouldNotBe(osnovni);
        drugaTolerancija.Geometry.ShouldBe(osnovni.Geometry);
        drugaTolerancija.ShouldNotBe(osnovni);
    }
}
