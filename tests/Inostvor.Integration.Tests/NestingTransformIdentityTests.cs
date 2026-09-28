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
/// N5.1.1 — DOKAZ IDENTITETA ZRCALJENJA nad stvarnim asimetričnim obrisom.
///
/// <para>Tvrdnja koju kanonizacija iz `N5-DEFINICIJE.md` §1.3b pretpostavlja:
/// <c>(Vertical, θ + 180°)</c> daje isti skup točaka kao <c>(Horizontal, θ)</c>. Bez toga keš drži
/// dvije kopije istog oblika i predračun plaća dvaput.</para>
///
/// <para><b>Ovo je test, ne mjerenje.</b> Identitet vrijedi egzaktno na razini matrica: redoslijed u
/// <see cref="PlacementTransform"/> je mirror → rotacija, pa je
/// <c>R(θ+180)·M_V = R(θ)·R(180)·M_V = R(θ)·M_H</c>, jer <c>(−I)·M_V</c> na <c>(x,y)</c> daje
/// <c>(−x, y)</c>, a to JE <c>M_H</c>. Zato se tvrdi jednakost do numeričke greške, a ne
/// „približno".</para>
///
/// <para>Uspoređuje se <b>geometrijski skup</b>, ne ključ. Ključ je posljedica; ako se skupovi
/// razlikuju, kanonizacija ključa bi bila laž.</para>
/// </summary>
public sealed class NestingTransformIdentityTests
{
    /// <summary>Kutovi: dva iz profila (0, 90) i dva „ružna", da se identitet ne dokaže samo na 90°.</summary>
    private static readonly double[] Kutovi = [0.0, 90.0, 37.0, 123.456, 270.0];

    /// <summary>Numerički prag: identitet je egzaktan, pa je dopuštena samo greška plutajućeg zareza.</summary>
    private const double Tolerancija = 1e-9;

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("LUBANJA_VW_200x190.dxf")]
    public void ZrcaljenjeOkomito_Plus180_JeJednakoVodoravnom(string fileName)
    {
        var obris = Obris(fileName);

        foreach (var theta in Kutovi)
        {
            var vodoravno = Primijeni(obris, MirrorMode.Horizontal, theta);
            var okomito = Primijeni(obris, MirrorMode.Vertical, theta + 180.0);

            okomito.Count.ShouldBe(vodoravno.Count);

            var najveca = 0.0;
            for (var i = 0; i < vodoravno.Count; i++)
            {
                najveca = Math.Max(najveca, vodoravno[i].DistanceTo(okomito[i]));
            }

            najveca.ShouldBeLessThan(
                Tolerancija,
                FormattableString.Invariant($"{fileName} pri θ = {theta}: (Vertical, θ+180) ≠ (Horizontal, θ)"));
        }
    }

    /// <summary>
    /// ČUVAR PROTIV PRAZNOG DOKAZA.
    ///
    /// <para>Na osno simetričnom obrisu gornji test prolazi bez da išta znači — zrcaljenje ne bi mijenjalo
    /// oblik, pa bi svaka kombinacija bila „jednaka". Ovaj test zato tvrdi da zrcaljenje STVARNO mijenja
    /// geometriju odabranih dijelova.</para>
    /// </summary>
    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("LUBANJA_VW_200x190.dxf")]
    public void Obris_JeAsimetrican_PaDokazNijePrazan(string fileName)
    {
        var obris = Obris(fileName);

        var bez = Primijeni(obris, MirrorMode.None, 0.0);
        var vodoravno = Primijeni(obris, MirrorMode.Horizontal, 0.0);

        var najveca = 0.0;
        for (var i = 0; i < bez.Count; i++)
        {
            najveca = Math.Max(najveca, bez[i].DistanceTo(vodoravno[i]));
        }

        najveca.ShouldBeGreaterThan(
            1.0,
            FormattableString.Invariant($"{fileName} je preblizu osno simetričnom — dokaz identiteta bio bi prazan"));
    }

    /// <summary>
    /// Kanonizacija iz §1.3b: zrcaljenje se svodi na {None, Horizontal}, rotacija u [0, 360).
    ///
    /// <para>Funkcija stoji U TESTU namjerno — dokazuje se semantika, a produkcijski API se ne uvodi
    /// prije N5.4.</para>
    /// </summary>
    private static (MirrorMode Mirror, double Rotation) Kanoniziraj(MirrorMode mirror, double rotation)
    {
        var rot = ((rotation % 360.0) + 360.0) % 360.0;

        // Vertical ≡ Horizontal + 180°, pa se Vertical NE čuva kao vlastito stanje.
        if (mirror == MirrorMode.Vertical)
        {
            return (MirrorMode.Horizontal, ((rot + 180.0) % 360.0 + 360.0) % 360.0);
        }

        return (mirror, rot);
    }

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("LUBANJA_VW_200x190.dxf")]
    public void Kanonizacija_CuvaGeometriju(string fileName)
    {
        var obris = Obris(fileName);

        foreach (var theta in Kutovi)
        {
            foreach (var mirror in new[] { MirrorMode.None, MirrorMode.Horizontal, MirrorMode.Vertical })
            {
                var izvorno = Primijeni(obris, mirror, theta);

                var (kMirror, kRot) = Kanoniziraj(mirror, theta);
                var kanonski = Primijeni(obris, kMirror, kRot);

                // Kanonizacija NIKAD ne smije vratiti Vertical — inače ključ i dalje drži dvije kopije.
                kMirror.ShouldNotBe(MirrorMode.Vertical);

                // Ne `ShouldBeInRange(0, 360 - double.Epsilon)`: `360.0 - double.Epsilon` je u double
                // aritmetici točno 360.0, pa bi takva granica propustila 360°.
                kRot.ShouldBeGreaterThanOrEqualTo(0.0);
                kRot.ShouldBeLessThan(360.0);

                var najveca = 0.0;
                for (var i = 0; i < izvorno.Count; i++)
                {
                    najveca = Math.Max(najveca, izvorno[i].DistanceTo(kanonski[i]));
                }

                najveca.ShouldBeLessThan(
                    Tolerancija,
                    FormattableString.Invariant($"{fileName}: kanonizacija ({mirror}, {theta}) mijenja geometriju"));
            }
        }
    }

    // ---- Pomoćno -------------------------------------------------------------------------------------

    /// <summary>
    /// Transformacija kroz PRODUKCIJSKI <see cref="PlacementTransform"/>, ne kroz vlastitu matematiku.
    ///
    /// <para>Poanta je dokazati identitet upravo za onu transformaciju koju aplikacija stvarno primjenjuje.
    /// Vlastita kopija matrice dokazala bi samo da se ne mogu posvađati sam sa sobom.</para>
    ///
    /// <para>Translacija je 0: identitet se tvrdi za orijentaciju, a translacija je ono na što NFP odgovara
    /// i namjerno ne ulazi u ključ (§1.1).</para>
    /// </summary>
    private static List<Point2> Primijeni(List<Point2> obris, MirrorMode mirror, double rotationDegrees)
    {
        var transform = new PlacementTransform(new Placement
        {
            PartId = Guid.Empty,
            SheetId = Guid.Empty,
            Position = new Point2(0.0, 0.0),
            RotationDegrees = rotationDegrees,
            Mirror = mirror,
            BoundingBox = new Aabb(0.0, 0.0, 1.0, 1.0),
            Status = PlacementStatus.Placed,
        });

        var rezultat = new List<Point2>(obris.Count);
        foreach (var p in obris)
        {
            rezultat.Add(transform.Apply(p));
        }

        return rezultat;
    }

    /// <summary>Nesting obris pri razmaku 0 — bez napuhivanja, da zrcaljenje bude jedina promjena.</summary>
    private static List<Point2> Obris(string fileName)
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

        var polygon = new NestingGeometryService(resolver, pipeline).Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = 0.0,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(fileName);
        return [.. polygon.Outline];
    }
}
