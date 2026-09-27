using Inostvor.Cam.Nesting;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N1 — ulazna geometrija nestinga, kroz PRAVI graf (resolver → cjevovod → Clipper).
///
/// <para>Integracijski, a ne jedinični, jer je cijela poanta N1 da nesting NE dobiva drugi izvor
/// istine o geometriji: mora proći istim putem kojim ide sve ostalo.</para>
///
/// <para>N1 NE radi: NFP, Minkowski, koliziju, rotacije, optimizator. Ovdje se dokazuje samo da
/// dio daje deterministički vanjski poligon s ispravno protumačenim razmakom.</para>
/// </summary>
public sealed class NestingGeometryServiceTests
{
    /// <summary>
    /// Graf se gradi RUČNO, isto kao u <c>NestingServiceIntegrationTests</c> — bez DI kontejnera, jer
    /// se ovdje ne testira registracija nego geometrija.
    /// </summary>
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

    private static Part Rectangle(double width, double height) => new()
    {
        Name = "Pravokutnik",
        Source = PartSource.FromShape("std.rectangle", new Dictionary<string, double>
        {
            ["width"] = width,
            ["height"] = height,
            ["corner"] = 0.0,
        }),
    };

    private static Part Circle(double diameter) => new()
    {
        Name = "Krug",
        Source = PartSource.FromShape("std.circle", new Dictionary<string, double>
        {
            ["diameter"] = diameter,
        }),
    };

    private static NestingGeometryOptions Options(double spacing = 0.0, double tolerance = 0.05)
        => new() { SpacingBetweenPartsMm = spacing, TessellationToleranceMm = tolerance };

    // ---- Osnovni ugovor ------------------------------------------------------------------------------

    [Fact]
    public void Pravokutnik_DajePoligonOkvira()
    {
        var polygon = BuildService().Resolve(Rectangle(100.0, 60.0), [], Options());

        polygon.ShouldNotBeNull();
        polygon.Outline.Count.ShouldBeGreaterThanOrEqualTo(4);
        polygon.Bounds.Width.ShouldBe(100.0, 0.01);
        polygon.Bounds.Height.ShouldBe(60.0, 0.01);
    }

    /// <summary>Obris je CCW i bez ponovljene zadnje točke — zatvorenost je implicitna.</summary>
    [Fact]
    public void Obris_JeCcwIBezDupliraneTocke()
    {
        var polygon = BuildService().Resolve(Rectangle(100.0, 60.0), [], Options())!;

        polygon.Outline[0].AlmostEquals(polygon.Outline[^1], 0.001).ShouldBeFalse();

        var area = 0.0;
        for (var i = 0; i < polygon.Outline.Count; i++)
        {
            var a = polygon.Outline[i];
            var b = polygon.Outline[(i + 1) % polygon.Outline.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        area.ShouldBeGreaterThan(0.0);   // pozitivna površina = CCW
    }

    // ---- SEMANTIKA RAZMAKA — jezgra inkrementa -------------------------------------------------------

    /// <summary>
    /// ZAKLJUČANA SEMANTIKA: <c>SpacingBetweenParts</c> je UKUPAN razmak između dva susjedna komada, pa
    /// se obris napuhuje za POLOVICU.
    ///
    /// <para>Tako je već definirano u <c>ShelfNestingStrategy</c> (<c>cursorX += w + spacing</c>) i
    /// zaključano njezinim testovima. Da se napuhivalo punom vrijednošću, dva dodirna obrisa dala bi
    /// dvostruko veći stvarni razmak — sustavna pogreška koja se na limu ne vidi dok se ne izmjeri.</para>
    ///
    /// <para>Mjeri se na pravokutniku jer mu je odgovor egzaktan: širina raste za 2 × (spacing/2).</para>
    /// </summary>
    [Fact]
    public void Razmak_SeTumaciKaoUkupan_PaSeNapuhujePolovicom()
    {
        var service = BuildService();

        var bez = service.Resolve(Rectangle(100.0, 60.0), [], Options(spacing: 0.0))!;
        var sa = service.Resolve(Rectangle(100.0, 60.0), [], Options(spacing: 10.0))!;

        // Polovica po strani → ukupno +10 mm na širinu, ne +20.
        (sa.Bounds.Width - bez.Bounds.Width).ShouldBe(10.0, 0.05);
        (sa.Bounds.Height - bez.Bounds.Height).ShouldBe(10.0, 0.05);
    }

    [Fact]
    public void NulaRazmaka_NeMijenjaObris()
    {
        var service = BuildService();

        var a = service.Resolve(Rectangle(80.0, 40.0), [], Options(spacing: 0.0))!;

        a.Bounds.Width.ShouldBe(80.0, 0.01);
        a.Bounds.Height.ShouldBe(40.0, 0.01);
    }

    [Fact]
    public void NegativanRazmak_JeOdbijen()
    {
        var service = BuildService();

        Should.Throw<ArgumentOutOfRangeException>(
            () => service.Resolve(Rectangle(80.0, 40.0), [], new NestingGeometryOptions { SpacingBetweenPartsMm = -1.0 }));
    }

    // ---- DETERMINIZAM --------------------------------------------------------------------------------

    /// <summary>
    /// Isti ulaz mora dati IDENTIČAN niz točaka, ne samo isti oblik.
    ///
    /// <para>Raspored se sprema u projekt, a NFP će se kasnije keširati po ovoj geometriji — nestabilna
    /// početna točka ili redoslijed značili bi da isti posao dvaput da različit lim.</para>
    /// </summary>
    [Fact]
    public void DvaPoziva_DajuIdenticanNizTocaka()
    {
        var service = BuildService();

        var a = service.Resolve(Circle(50.0), [], Options(spacing: 4.0))!;
        var b = service.Resolve(Circle(50.0), [], Options(spacing: 4.0))!;

        a.Outline.Count.ShouldBe(b.Outline.Count);
        for (var i = 0; i < a.Outline.Count; i++)
        {
            a.Outline[i].X.ShouldBe(b.Outline[i].X, 1e-9);
            a.Outline[i].Y.ShouldBe(b.Outline[i].Y, 1e-9);
        }
    }

    /// <summary>
    /// Prsten počinje leksikografski najmanjom točkom (X pa Y). To je pravilo preuzeto iz
    /// <c>KerfOffsetService</c> i jedino je što jamči stabilnu početnu točku neovisno o Clipperu.
    /// </summary>
    [Fact]
    public void PrstenPocinjeLeksikografskiNajmanjomTockom()
    {
        var polygon = BuildService().Resolve(Circle(50.0), [], Options(spacing: 4.0))!;

        var first = polygon.Outline[0];
        foreach (var p in polygon.Outline)
        {
            var manji = p.X < first.X - 1e-9
                || (Math.Abs(p.X - first.X) <= 1e-9 && p.Y < first.Y - 1e-9);
            manji.ShouldBeFalse();
        }
    }

    // ---- Tolerancija ---------------------------------------------------------------------------------

    /// <summary>
    /// Sitnija tolerancija daje više točaka — parametar doista radi, a ne stoji neupotrijebljen.
    /// Time je i jasno da tolerancija ulazi u ključ determinizma.
    /// </summary>
    [Fact]
    public void SitnijaTolerancija_DajeViseTocaka()
    {
        var service = BuildService();

        var gruba = service.Resolve(Circle(100.0), [], Options(tolerance: 0.5))!;
        var sitna = service.Resolve(Circle(100.0), [], Options(tolerance: 0.01))!;

        sitna.Outline.Count.ShouldBeGreaterThan(gruba.Outline.Count);
    }

    [Fact]
    public void NulaTolerancije_JeOdbijena()
    {
        var service = BuildService();

        Should.Throw<ArgumentOutOfRangeException>(
            () => service.Resolve(Circle(50.0), [], new NestingGeometryOptions { TessellationToleranceMm = 0.0 }));
    }

    // ---- Granice -------------------------------------------------------------------------------------

    /// <summary>
    /// DVA DIJELA, UKUPAN RAZMAK S — provjera koju je vlasnik projekta izričito tražio.
    ///
    /// <para>Dva obrisa napuhana za <c>S/2</c> postavljena tako da se DODIRUJU: stvarna udaljenost
    /// između izvornih kontura tada mora biti točno <c>S</c>. Ovo je test tumačenja, ne aritmetike —
    /// da se napuhivalo punim <c>S</c>, ispalo bi <c>2S</c>.</para>
    /// </summary>
    [Fact]
    public void DvaDijela_IzmeduKonturaOstajeUkupnoS()
    {
        const double s = 12.0;
        var service = BuildService();

        var izvorni = service.Resolve(Rectangle(100.0, 60.0), [], Options(spacing: 0.0))!;
        var napuhan = service.Resolve(Rectangle(100.0, 60.0), [], Options(spacing: s))!;

        // Koliko je obris narastao s LIJEVE strane (i simetrično s desne).
        var porastLijevo = izvorni.Bounds.MinX - napuhan.Bounds.MinX;
        var porastDesno = napuhan.Bounds.MaxX - izvorni.Bounds.MaxX;

        porastLijevo.ShouldBe(s / 2.0, 0.05);
        porastDesno.ShouldBe(s / 2.0, 0.05);

        // Dva takva obrisa koja se dodiruju → između stvarnih kontura ostaje točno S.
        (porastDesno + porastLijevo).ShouldBe(s, 0.05);
    }

    /// <summary>
    /// Rupe NE ulaze u nesting obris. Prsten ima vanjsku konturu i jednu rupu; obris mora opisivati
    /// samo vanjski promjer, jer se komadi slažu po vanjskom obliku.
    /// </summary>
    [Fact]
    public void RupeNeUlazeUObris()
    {
        var prsten = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double>
            {
                ["outer"] = 80.0,
                ["inner"] = 40.0,
            }),
        };

        var polygon = BuildService().Resolve(prsten, [], Options())!;

        polygon.Bounds.Width.ShouldBe(80.0, 0.5);
        polygon.Bounds.Height.ShouldBe(80.0, 0.5);
    }
}
