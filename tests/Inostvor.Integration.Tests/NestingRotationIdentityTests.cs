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
/// N5.1.2 — ROTACIJSKI IDENTITET kroz postojeći <see cref="PlacementOrientation"/>.
///
/// <para>Tvrdnja iz `N5-DEFINICIJE.md` §1.3a: put <c>0 → 90 → 180 → 270 → 360</c> mora dati
/// <b>isti identitet</b> kao početnih 0°. Ako ne da, keš promašuje bez ikakve poruke — a jedan
/// LUBANJA-klasa par košta 28 s.</para>
///
/// <para>Ovo nije samo test plutajućeg zareza: dokazuje da je transformacijski identitet iz N5.1
/// <b>kompatibilan s naredbama koje UI već ima</b> (<c>RotateSelectionLeft/Right/HalfTurn</c>).
/// Zato ide kroz `PlacementOrientation.Rotate`, a ne kroz vlastitu aritmetiku kutova.</para>
///
/// <para><c>Rotate</c> usput kompenzira središte gabarita (`KeepingCenter`), pa se ovdje provjerava i
/// nešto što nitko nije tvrdio: je li ta kompenzacija <b>povratna</b> nakon punog kruga.</para>
/// </summary>
public sealed class NestingRotationIdentityTests
{
    private const string Dio = "sub_93x51.dxf";

    /// <summary>Identitet je egzaktan za cijele kutove; za necijele se traži samo blizina (vidi zadnji test).</summary>
    private const double GeometrijskaTolerancija = 1e-9;

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    public void PuniKrug_Po90_VracaTOCNOIstiKut(double pocetni)
    {
        var contours = Konture(Dio);
        var placement = Postavi(pocetni);

        for (var i = 0; i < 4; i++)
        {
            placement = PlacementOrientation.Rotate(placement, contours, 90.0);
        }

        // BITWISE jednakost, ne blizina: ključ keša uspoređuje vrijednost, pa 0.0 i 1e-14 nisu isti unos.
        placement.RotationDegrees.ShouldBe(pocetni);
    }

    /// <summary>`RotateSelectionRight` ide s −90, pa i taj smjer mora zatvoriti krug — kroz `Normalize` negativnih.</summary>
    [Fact]
    public void PuniKrug_Po90Nazad_VracaTOCNOIstiKut()
    {
        var contours = Konture(Dio);
        var placement = Postavi(0.0);

        for (var i = 0; i < 4; i++)
        {
            placement = PlacementOrientation.Rotate(placement, contours, -90.0);
        }

        placement.RotationDegrees.ShouldBe(0.0);
    }

    /// <summary>Jedan naprijed, jedan nazad — najkraći put koji smije promašiti, pa se provjerava zasebno.</summary>
    [Fact]
    public void NaprijedPaNazad_VracaTOCNOIstiKut()
    {
        var contours = Konture(Dio);
        var placement = Postavi(0.0);

        placement = PlacementOrientation.Rotate(placement, contours, 90.0);
        placement = PlacementOrientation.Rotate(placement, contours, -90.0);

        placement.RotationDegrees.ShouldBe(0.0);
    }

    /// <summary>
    /// GEOMETRIJA se nakon punog kruga mora vratiti na isto mjesto.
    ///
    /// <para>Kut je samo broj u zapisu; ovo provjerava ono što operater vidi. `KeepingCenter` nakon svake
    /// rotacije pomiče <c>Position</c> za razliku središta gabarita — četiri takva pomaka mogu se
    /// akumulirati, i nitko dosad nije tvrdio da se ne akumuliraju.</para>
    /// </summary>
    [Fact]
    public void PuniKrug_VracaGeometrijuNaIstoMjesto()
    {
        var contours = Konture(Dio);
        var pocetni = Postavi(0.0);

        var placement = pocetni;
        for (var i = 0; i < 4; i++)
        {
            placement = PlacementOrientation.Rotate(placement, contours, 90.0);
        }

        var prije = Tocke(pocetni, contours);
        var poslije = Tocke(placement, contours);

        poslije.Count.ShouldBe(prije.Count);

        var najveca = 0.0;
        for (var i = 0; i < prije.Count; i++)
        {
            najveca = Math.Max(najveca, prije[i].DistanceTo(poslije[i]));
        }

        najveca.ShouldBeLessThan(
            GeometrijskaTolerancija,
            FormattableString.Invariant($"Geometrija se nakon punog kruga pomakla za {najveca} mm"));
    }

    /// <summary>
    /// NECIJELI KUT — ovdje se vidi zašto §1.3a traži kvantizaciju.
    ///
    /// <para>Za cijele kutove je aritmetika egzaktna (cijeli brojevi su u double točni), pa kvantizacija
    /// ne treba. Za necijeli kut svako međuzbrajanje zaokružuje, i puni krug NE mora vratiti bitwise istu
    /// vrijednost. Geometrijski je razlika bezvrijedna, ali <b>ključ keša je usporedba vrijednosti</b>, pa
    /// bi promašio.</para>
    ///
    /// <para>Tvrdnja testa je zato dvodijelna: sirova vrijednost je blizu, a <b>nakon kvantizacije na
    /// rešetku 1e-6 ključevi su jednaki</b>. To je mjerena osnova za odluku o rešetki, a ne odabir.</para>
    /// </summary>
    [Fact]
    public void NecijeliKut_TraziKvantizacijuKljuca()
    {
        const double Pocetni = 123.456;

        var contours = Konture(Dio);
        var placement = Postavi(Pocetni);

        for (var i = 0; i < 4; i++)
        {
            placement = PlacementOrientation.Rotate(placement, contours, 90.0);
        }

        // Geometrijski nebitna razlika...
        Math.Abs(placement.RotationDegrees - Pocetni).ShouldBeLessThan(1e-9);

        // ...ali ključ mora biti IDENTIČAN, i kvantizacija je ono što to jamči.
        KljucKuta(placement.RotationDegrees).ShouldBe(KljucKuta(Pocetni));
    }

    /// <summary>
    /// Kanonski kut za KLJUČ: normaliziran u [0, 360) i kvantiziran na rešetku 1e-6 stupnja.
    ///
    /// <para>Rešetka je 1e-6 ° jer na dijelu od 1 m odgovara pomaku od ~17 nm — red veličine ispod svake
    /// geometrijske tolerancije u projektu, pa ne može sakriti stvarnu razliku oblika. Funkcija stoji U
    /// TESTU: dokazuje se semantika, produkcijski API ide u N5.4.</para>
    /// </summary>
    private static long KljucKuta(double degrees)
    {
        var rot = ((degrees % 360.0) + 360.0) % 360.0;
        return (long)Math.Round(rot * 1_000_000.0, MidpointRounding.AwayFromZero);
    }

    // ---- Pomoćno -------------------------------------------------------------------------------------

    private static Placement Postavi(double rotationDegrees)
        => new()
        {
            PartId = Guid.Empty,
            SheetId = Guid.Empty,
            Position = new Point2(100.0, 50.0),   // ne (0,0): kompenzacija središta mora se vidjeti
            RotationDegrees = rotationDegrees,
            Mirror = MirrorMode.None,
            BoundingBox = new Aabb(0.0, 0.0, 1.0, 1.0),
            Status = PlacementStatus.Placed,
        };

    private static List<Point2> Tocke(Placement placement, IReadOnlyList<Contour> contours)
    {
        var transform = new PlacementTransform(placement);
        var tocke = new List<Point2>();

        foreach (var contour in contours)
        {
            for (var i = 0; i < contour.Polyline.Count; i++)
            {
                var segment = contour.Polyline[i];
                tocke.Add(transform.Apply(segment.StartPoint));
                tocke.Add(transform.Apply(segment.EndPoint));
            }
        }

        return tocke;
    }

    private static List<Contour> Konture(string fileName)
    {
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));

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

        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var entities = resolver.Resolve(part.Source, [source]);
        var contours = pipeline.Process(entities, ContourBuildSettings.Default).Contours;

        contours.Count.ShouldBeGreaterThan(0, fileName);
        return [.. contours];
    }
}
