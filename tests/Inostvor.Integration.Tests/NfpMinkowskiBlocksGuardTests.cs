using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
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
/// N5.5 — TRAJNI GUARD produkcijskog izračuna NFP-a (C1, <c>docs/design/N5-5-ODLUKA-C1.md</c>). Nije mjerenje:
/// namjerno BEZ traita <c>Mjerenje</c>, dio je svakodnevnog prolaza.
///
/// <para>Štiti tri tvrdnje odluke od buduće promjene (npr. nadogradnje Clippera):</para>
/// <list type="bullet">
/// <item><b>(a)</b> četverokuti C1 su Clipperovi: ista konstrukcija + JEDNA unija = <c>ClipperAdapter.MinkowskiDiff</c>,
/// prsten po prsten, vrh po vrh;</item>
/// <item><b>(b)</b> produkcijski <c>NestingCollisionService</c> daje vanjski prsten unutar
/// <see cref="VanjskiMm"/> od referentnog (<c>MinkowskiDiff</c>);</item>
/// <item><b>(c)</b> 0 OPASNIH točaka prema stvarnom presjeku (NFP dopušta, a obrisi se preklapaju) za džep
/// (0101 × 0104), sadržavanje (0102 × 0104) i najteži poznati obris LUBANJA × LUBANJA (N5.8).</item>
/// </list>
/// </summary>
public sealed class NfpMinkowskiBlocksGuardTests
{
    private const double Razmak = 5.0;

    /// <summary>(b): dvije jedinice rešetke Clippera (mm).</summary>
    private const double VanjskiMm = 0.002;

    /// <summary>(c): presjek manji od ovoga je dodir, ne kolizija (mm²).</summary>
    private const double PovrsinaEps = 1e-6;

    private const int Mreza = 41;
    private const int UzorakRuba = 100;

    private static readonly double[] OdmaciRuba = [0.005, 0.02, 0.1];

    // ---- (a) ekvivalencija četverokuta ----------------------------------------------------------------------

    [Theory]
    [InlineData("hex60", "utor60x15")]
    [InlineData("krug50", "kvad60")]
    [InlineData("DXFPAR0104", "DXFPAR0105")]
    public void Cetverokuti_JednaUnija_IdenticnoClipperu(string stacionarni, string pomicni)
    {
        var stac = Obris(stacionarni);
        var pom = Obris(pomicni);

        var referenca = ClipperAdapter.MinkowskiDiff(pom.Outline, stac.Outline);
        var kontrola = ClipperAdapter.MinkowskiDiffQuadsSingleUnion(pom.Outline, stac.Outline);

        kontrola.Count.ShouldBe(referenca.Count, "broj prstenova");
        for (var i = 0; i < referenca.Count; i++)
        {
            kontrola[i].SequenceEqual(referenca[i]).ShouldBeTrue(FormattableString.Invariant($"prsten {i}: četverokuti se razlikuju od Clipperovih"));
        }
    }

    // ---- (b) vanjski prsten produkcije prema referenci ------------------------------------------------------

    [Theory]
    [InlineData("prsten100", "prsten100")]
    [InlineData("hex60", "utor60x15")]
    [InlineData("DXFPAR0104", "DXFPAR0105")]
    public void Produkcija_VanjskiPrsten_UnutarResetkeOdReference(string stacionarni, string pomicni)
    {
        var stac = Obris(stacionarni);
        var pom = Obris(pomicni);

        var produkcija = new NestingCollisionService().GetForbiddenTranslations(stac, pom);
        var referenca = Vanjski(ClipperAdapter.MinkowskiDiff(pom.Outline, stac.Outline));

        MjernaGeometrija.Hausdorff([.. produkcija.Outline], referenca).ShouldBeLessThanOrEqualTo(VanjskiMm);
    }

    // ---- (c) nula opasnih točaka ----------------------------------------------------------------------------

    [Theory]
    [InlineData("DXFPAR0101", "DXFPAR0104")]   // džep: stvarno slobodna rupa, ugovor je konzervativan
    [InlineData("DXFPAR0102", "DXFPAR0104")]   // sadržavanje: rupa je kolizija, popunjen vanjski prsten je točan
    [InlineData("LUBANJA_VW_200x190", "LUBANJA_VW_200x190")]   // N5.8: najteži poznati obris (N4: > 122 s; C1 ~1,4 s)
    public void Produkcija_NulaOpasnihTocaka_PremaStvarnomPresjeku(string stacionarni, string pomicni)
    {
        var stac = Obris(stacionarni);
        var pom = Obris(pomicni);
        var nfp = new NestingCollisionService().GetForbiddenTranslations(stac, pom);
        List<Point2> vanjski = [.. nfp.Outline];

        var tocke = MrezaTocaka(vanjski);
        foreach (var d in OdmaciRuba)
        {
            tocke.AddRange(TockeRuba(vanjski, d));
        }

        var opasne = new List<Point2>();
        foreach (var t in tocke)
        {
            var zabranjeno = ClipperAdapter.PointInPolygon(vanjski, t) > 0;
            if (!zabranjeno && Sudar(stac.Outline, pom.Outline, t))
            {
                opasne.Add(t);
            }
        }

        opasne.ShouldBeEmpty("NFP dopušta translaciju na kojoj se obrisi stvarno preklapaju");
    }

    // ---- Pomoćno --------------------------------------------------------------------------------------------

    private static bool Sudar(IReadOnlyList<Point2> stac, IReadOnlyList<Point2> pom, Point2 t)
        => ClipperAdapter.IntersectionArea(stac, [.. pom.Select(p => new Point2(p.X + t.X, p.Y + t.Y))]) > PovrsinaEps;

    private static List<Point2> Vanjski(List<List<Point2>> prstenovi)
        => prstenovi.OrderByDescending(p => Math.Abs(MjernaGeometrija.Povrsina(p))).First();

    private static List<Point2> MrezaTocaka(List<Point2> vanjski)
    {
        var b = Aabb.FromPoints(vanjski);
        var mx = b.Width * 0.05;
        var my = b.Height * 0.05;
        var tocke = new List<Point2>(Mreza * Mreza);
        for (var ix = 0; ix < Mreza; ix++)
        {
            for (var iy = 0; iy < Mreza; iy++)
            {
                tocke.Add(new Point2(
                    b.MinX - mx + ((b.Width + (2 * mx)) * ix / (Mreza - 1)),
                    b.MinY - my + ((b.Height + (2 * my)) * iy / (Mreza - 1))));
            }
        }

        return tocke;
    }

    /// <summary>Sredine ravnomjerno odabranih bridova, pomaknute za ±d po normali brida.</summary>
    private static List<Point2> TockeRuba(List<Point2> prsten, double d)
    {
        var tocke = new List<Point2>();
        var korak = Math.Max(1, prsten.Count / UzorakRuba);
        for (var i = 0; i < prsten.Count; i += korak)
        {
            var p = prsten[i];
            var q = prsten[(i + 1) % prsten.Count];
            var dx = q.X - p.X;
            var dy = q.Y - p.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len <= 0.0)
            {
                continue;
            }

            var mx = (p.X + q.X) / 2.0;
            var my = (p.Y + q.Y) / 2.0;
            tocke.Add(new Point2(mx + (dy / len * d), my - (dx / len * d)));
            tocke.Add(new Point2(mx - (dy / len * d), my + (dx / len * d)));
        }

        return tocke;
    }

    /// <summary>Produkcijski obris (napuhan, pod 0°) kroz stvarni lanac: katalog ili DXF.</summary>
    private static NestingPolygon Obris(string naziv)
    {
        var (id, konture) = naziv.StartsWith("DXFPAR", StringComparison.Ordinal)
            ? Dxf(FormattableString.Invariant($"DXF/{naziv}.dxf"))
            : naziv.StartsWith("LUBANJA", StringComparison.Ordinal)
                ? Dxf(FormattableString.Invariant($"{naziv}.dxf"))
                : Katalog(naziv);
        var r = new NestingGeometryService(Resolver(), Pipeline()).FromContours(
            id,
            konture,
            0.0,
            new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = Razmak,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            });
        r.Status.ShouldBe(NestingOutlineStatus.Outline, naziv);
        return r.Polygon!;
    }

    private static (Guid, IReadOnlyList<Contour>) Katalog(string naziv)
    {
        var (templateId, parametri) = naziv switch
        {
            "krug50" => ("std.circle", new Dictionary<string, double> { ["diameter"] = 50.0 }),
            "kvad60" => ("std.rectangle", new Dictionary<string, double> { ["width"] = 60.0, ["height"] = 60.0, ["corner"] = 0.0 }),
            "hex60" => ("std.hexagon", new Dictionary<string, double> { ["acrossFlats"] = 60.0 }),
            "utor60x15" => ("std.slot", new Dictionary<string, double> { ["length"] = 60.0, ["width"] = 15.0 }),
            "prsten100" => ("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 100.0, ["inner"] = 60.0 }),
            _ => throw new ArgumentOutOfRangeException(nameof(naziv), naziv, "nepoznat oblik"),
        };

        var part = new Part { Name = naziv, Source = PartSource.FromShape(templateId, parametri) };
        return (part.Id, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours);
    }

    private static (Guid, IReadOnlyList<Contour>) Dxf(string relativno)
    {
        var naziv = Path.GetFileNameWithoutExtension(relativno);
        var source = ProjectDxfSource.Create(Path.GetFileName(relativno), IntegrationChain.ByVendor(relativno));
        var part = new Part { Name = naziv, Source = PartSource.FromDxf(source.Id) };
        return (part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[]
        {
            new CircleTemplate(),
            new RectangleTemplate(),
            new SlotTemplate(),
            new HexagonTemplate(),
            new RingTemplate(),
        }));

    private static GeometryPipeline Pipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));
}
