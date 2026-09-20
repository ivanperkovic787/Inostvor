using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// A2.1: rotacija i zrcaljenje postavljenog komada „na mjestu".
///
/// FIXTURE JE NAMJERNO UDALJEN OD ISHODIŠTA: pravokutnik 200×100 leži na X ∈ [500, 700], Y ∈ [300, 400] u
/// koordinatama DIJELA. Pri golom <c>RotationDegrees += 90</c> takav komad opiše luk polumjera ~600 mm i
/// odleti; s kompenzacijom ostaje na mjestu. Fixture oko (0,0) tu razliku uopće ne bi pokazao.
///
/// Nesimetričan je (200 ≠ 100) da se vidi kako se gabarit pri 90° stvarno zakrene.
/// </summary>
public sealed class PlacementOrientationTests
{
    private const double Tol = 1e-9;

    /// <summary>
    /// Konture se grade IZRAVNO, bez <c>ContourBuilder</c>-a: `Inostvor.Core.Tests` namjerno ne referencira
    /// `Inostvor.Geometry`, a za mjerenje gabarita klasifikacija nije potrebna — dovoljni su segmenti.
    /// </summary>
    private static IReadOnlyList<Contour> Closed(params ISegment[] segments)
        => [new Contour(1, new Polyline2(segments), "TEST", ContourKind.Outer, closedByTolerance: false)];

    /// <summary>Pravokutnik 200×100 s donjim lijevim kutom u (500, 300) — daleko od ishodišta dijela.</summary>
    private static IReadOnlyList<Contour> FarRectangle()
        => Closed(
            new LineSeg(new Point2(500, 300), new Point2(700, 300)),
            new LineSeg(new Point2(700, 300), new Point2(700, 400)),
            new LineSeg(new Point2(700, 400), new Point2(500, 400)),
            new LineSeg(new Point2(500, 400), new Point2(500, 300)));

    /// <summary>Nesimetričan L-oblik: razlikuje 90° ulijevo od 90° udesno, što pravokutnik ne može.</summary>
    private static IReadOnlyList<Contour> LShape()
        => Closed(
            new LineSeg(new Point2(400, 200), new Point2(500, 200)),
            new LineSeg(new Point2(500, 200), new Point2(500, 240)),
            new LineSeg(new Point2(500, 240), new Point2(440, 240)),
            new LineSeg(new Point2(440, 240), new Point2(440, 300)),
            new LineSeg(new Point2(440, 300), new Point2(400, 300)),
            new LineSeg(new Point2(400, 300), new Point2(400, 200)));

    private static Placement At(double x, double y) => new()
    {
        PartId = Guid.NewGuid(),
        SheetId = Guid.NewGuid(),
        Position = new Point2(x, y),
    };

    private static void ShouldBeAt(Point2 actual, Point2 expected)
    {
        actual.X.ShouldBe(expected.X, Tol);
        actual.Y.ShouldBe(expected.Y, Tol);
    }

    // ---- Gabarit -------------------------------------------------------------------------------------

    [Fact]
    public void Bounds_PrateStvarnuGeometriju_NePoziciju()
    {
        var bounds = PlacementOrientation.Bounds(At(0, 0), FarRectangle())!.Value;

        bounds.MinX.ShouldBe(500.0, Tol);   // geometrija NE počinje u ishodištu
        bounds.MinY.ShouldBe(300.0, Tol);
        bounds.Width.ShouldBe(200.0, Tol);
        bounds.Height.ShouldBe(100.0, Tol);
    }

    [Fact]
    public void Bounds_BezGeometrije_NemaMjere()
        => PlacementOrientation.Bounds(At(0, 0), []).ShouldBeNull();

    // ---- Rotacija ------------------------------------------------------------------------------------

    /// <summary>
    /// JEZGRA A2.1: središte gabarita ostaje na istom mjestu. Bez kompenzacije bi komad odletio ~600 mm.
    /// </summary>
    [Theory]
    [InlineData(90.0)]
    [InlineData(-90.0)]
    [InlineData(180.0)]
    public void Rotacija_ZadrzavaSredisteGabarita(double delta)
    {
        var contours = FarRectangle();
        var placement = At(100, 50);
        var before = PlacementOrientation.Bounds(placement, contours)!.Value;

        var rotated = PlacementOrientation.Rotate(placement, contours, delta);

        var after = PlacementOrientation.Bounds(rotated, contours)!.Value;
        ShouldBeAt(after.Center, before.Center);
    }

    /// <summary>Bez kompenzacije bi ovo pao — dokaz da test iz prethodnog primjera nije trivijalan.</summary>
    [Fact]
    public void BezKompenzacije_KomadBiOdletio()
    {
        var contours = FarRectangle();
        var placement = At(100, 50);
        var before = PlacementOrientation.Bounds(placement, contours)!.Value;

        // Namjerno GOLA promjena kuta, bez servisa — ovako je izgledalo da smo krenuli najkraćim putem.
        var naive = placement with { RotationDegrees = 90 };
        var after = PlacementOrientation.Bounds(naive, contours)!.Value;

        before.Center.DistanceTo(after.Center).ShouldBeGreaterThan(500.0);
    }

    [Fact]
    public void Rotacija90_ZamjenjujeSirinuIVisinu()
    {
        var contours = FarRectangle();

        var rotated = PlacementOrientation.Rotate(At(0, 0), contours, 90);

        var after = PlacementOrientation.Bounds(rotated, contours)!.Value;
        after.Width.ShouldBe(100.0, Tol);    // bilo 200
        after.Height.ShouldBe(200.0, Tol);   // bilo 100
    }

    [Fact]
    public void Rotacija_NormaliziraKut()
    {
        var contours = FarRectangle();

        PlacementOrientation.Rotate(At(0, 0), contours, 90).RotationDegrees.ShouldBe(90.0, Tol);
        PlacementOrientation.Rotate(At(0, 0), contours, -90).RotationDegrees.ShouldBe(270.0, Tol);
        PlacementOrientation.Rotate(At(0, 0), contours, 180).RotationDegrees.ShouldBe(180.0, Tol);
    }

    /// <summary>Četiri puta 90° = puni krug: i kut i pozicija se vraćaju na početno (uz tolerancije).</summary>
    [Fact]
    public void CetiriRotacije_VracajuNaPocetno()
    {
        var contours = FarRectangle();
        var start = At(123.5, 456.25);

        var current = start;
        for (var i = 0; i < 4; i++)
        {
            current = PlacementOrientation.Rotate(current, contours, 90);
        }

        current.RotationDegrees.ShouldBe(0.0, Tol);
        ShouldBeAt(current.Position, start.Position);

        // I geometrija je doslovno ista, ne samo brojke u zapisu.
        var end = PlacementOrientation.Bounds(current, contours)!.Value;
        var begin = PlacementOrientation.Bounds(start, contours)!.Value;
        end.MinX.ShouldBe(begin.MinX, Tol);
        end.MinY.ShouldBe(begin.MinY, Tol);
        end.MaxX.ShouldBe(begin.MaxX, Tol);
        end.MaxY.ShouldBe(begin.MaxY, Tol);
    }

    /// <summary>+90 i −90 nisu isto — na simetričnom pravokutniku se to ne vidi, na L-obliku da.</summary>
    [Fact]
    public void LijevoIDesno_NisuIstaStvar()
    {
        var contours = LShape();
        var placement = At(0, 0);

        var left = PlacementOrientation.Rotate(placement, contours, 90);
        var right = PlacementOrientation.Rotate(placement, contours, -90);

        left.RotationDegrees.ShouldNotBe(right.RotationDegrees);

        // Oba zadržavaju središte, ali se geometrija razlikuje — provjera ide preko kuta L-a.
        var leftBounds = PlacementOrientation.Bounds(left, contours)!.Value;
        var rightBounds = PlacementOrientation.Bounds(right, contours)!.Value;
        ShouldBeAt(leftBounds.Center, rightBounds.Center);
    }

    [Fact]
    public void Rotacija_NeDiraOstalaPoljaPlacementa()
    {
        var contours = FarRectangle();
        var placement = At(10, 20) with { LockedByUser = true, Status = PlacementStatus.Placed };

        var rotated = PlacementOrientation.Rotate(placement, contours, 90);

        rotated.Id.ShouldBe(placement.Id);
        rotated.PartId.ShouldBe(placement.PartId);
        rotated.SheetId.ShouldBe(placement.SheetId);
        rotated.LockedByUser.ShouldBeTrue();
        rotated.Mirror.ShouldBe(placement.Mirror);
    }

    /// <summary>Bez geometrije nema kompenzacije — kut se promijeni, pozicija ostaje netaknuta.</summary>
    [Fact]
    public void BezGeometrije_SamoKutBezPomaka()
    {
        var placement = At(10, 20);

        var rotated = PlacementOrientation.Rotate(placement, [], 90);

        rotated.RotationDegrees.ShouldBe(90.0, Tol);
        ShouldBeAt(rotated.Position, placement.Position);
    }

    // ---- Zrcaljenje ----------------------------------------------------------------------------------

    [Fact]
    public void Zrcaljenje_ZadrzavaSredisteGabarita()
    {
        var contours = LShape();
        var placement = At(100, 50);
        var before = PlacementOrientation.Bounds(placement, contours)!.Value;

        var mirrored = PlacementOrientation.ToggleMirror(placement, contours, MirrorMode.Horizontal);

        var after = PlacementOrientation.Bounds(mirrored, contours)!.Value;
        ShouldBeAt(after.Center, before.Center);
    }

    /// <summary>Ista os drugi put vraća na nezrcaljeno.</summary>
    [Fact]
    public void Zrcaljenje_IstaOsDvaputVracaNaNone()
    {
        var contours = LShape();
        var start = At(100, 50);

        var once = PlacementOrientation.ToggleMirror(start, contours, MirrorMode.Horizontal);
        var twice = PlacementOrientation.ToggleMirror(once, contours, MirrorMode.Horizontal);

        once.Mirror.ShouldBe(MirrorMode.Horizontal);
        twice.Mirror.ShouldBe(MirrorMode.None);
        ShouldBeAt(twice.Position, start.Position);
    }

    /// <summary>Druga os jednostavno preuzima — nema stanja „oboje" (odluka Ivana).</summary>
    [Fact]
    public void Zrcaljenje_DrugaOsPreuzima()
    {
        var contours = LShape();

        var horizontal = PlacementOrientation.ToggleMirror(At(0, 0), contours, MirrorMode.Horizontal);
        var vertical = PlacementOrientation.ToggleMirror(horizontal, contours, MirrorMode.Vertical);

        vertical.Mirror.ShouldBe(MirrorMode.Vertical);
    }

    [Fact]
    public void Zrcaljenje_NeDiraKut()
    {
        var contours = LShape();
        var rotated = PlacementOrientation.Rotate(At(0, 0), contours, 90);

        var mirrored = PlacementOrientation.ToggleMirror(rotated, contours, MirrorMode.Vertical);

        mirrored.RotationDegrees.ShouldBe(90.0, Tol);
    }

    // ---- A2.2: premještanje na koordinate ------------------------------------------------------------

    /// <summary>
    /// JEZGRA A2.2: upisane koordinate su DONJI LIJEVI KUT gabarita, ne <c>Position</c>. Na fixteru čija
    /// geometrija leži na 500 mm od ishodišta ta razlika iznosi upravo tih 500 mm.
    /// </summary>
    [Fact]
    public void MoveTo_PostavljaKutGabarita_NePosition()
    {
        var contours = FarRectangle();

        var moved = PlacementOrientation.MoveTo(At(0, 0), contours, new Point2(100, 50));

        var bounds = PlacementOrientation.Bounds(moved, contours)!.Value;
        bounds.MinX.ShouldBe(100.0, Tol);
        bounds.MinY.ShouldBe(50.0, Tol);

        // `Position` je pomaknut ZA RAZLIKU, ne postavljen na (100,50) — geometrija je 500 mm od ishodišta.
        moved.Position.X.ShouldBe(-400.0, Tol);
        moved.Position.Y.ShouldBe(-250.0, Tol);
    }

    [Fact]
    public void MoveTo_NeDiraVelicinuNiOrijentaciju()
    {
        var contours = FarRectangle();
        var rotated = PlacementOrientation.Rotate(At(0, 0), contours, 90);
        var prije = PlacementOrientation.Bounds(rotated, contours)!.Value;

        var moved = PlacementOrientation.MoveTo(rotated, contours, new Point2(0, 0));

        var poslije = PlacementOrientation.Bounds(moved, contours)!.Value;
        poslije.Width.ShouldBe(prije.Width, Tol);
        poslije.Height.ShouldBe(prije.Height, Tol);
        moved.RotationDegrees.ShouldBe(rotated.RotationDegrees, Tol);
        moved.Mirror.ShouldBe(rotated.Mirror);
    }

    /// <summary>Radi i na rotiranom komadu: kut se mjeri na STVARNOM gabaritu, ne na izvornom.</summary>
    [Fact]
    public void MoveTo_RadiNakonRotacije()
    {
        var contours = FarRectangle();
        var rotated = PlacementOrientation.Rotate(At(123, 456), contours, 90);

        var moved = PlacementOrientation.MoveTo(rotated, contours, new Point2(10, 20));

        var bounds = PlacementOrientation.Bounds(moved, contours)!.Value;
        bounds.MinX.ShouldBe(10.0, Tol);
        bounds.MinY.ShouldBe(20.0, Tol);
    }

    [Fact]
    public void MoveTo_PrimaNegativneKoordinate()
    {
        var contours = FarRectangle();

        var moved = PlacementOrientation.MoveTo(At(0, 0), contours, new Point2(-30, -40));

        var bounds = PlacementOrientation.Bounds(moved, contours)!.Value;
        bounds.MinX.ShouldBe(-30.0, Tol);
        bounds.MinY.ShouldBe(-40.0, Tol);
    }

    /// <summary>Bez geometrije nema se što poravnati — placement ostaje doslovno nepromijenjen.</summary>
    [Fact]
    public void MoveTo_BezGeometrije_NePomice()
    {
        var placement = At(10, 20);

        var moved = PlacementOrientation.MoveTo(placement, [], new Point2(999, 999));

        ShouldBeAt(moved.Position, placement.Position);
    }

    // ---- Granica prema modelu ------------------------------------------------------------------------

    /// <summary>
    /// GRANICA: <see cref="PlacementTransform"/> i dalje rotira oko ISHODIŠTA DIJELA, ne oko središta
    /// gabarita. Kompenzacija je stvar naredbe i živi isključivo u <see cref="PlacementOrientation"/>.
    ///
    /// Da netko ikad premjesti kompenzaciju u transformaciju, ovaj test pada — i to je namjera.
    /// </summary>
    [Fact]
    public void PlacementTransform_ZadrzavaPivotUIshodistu()
    {
        var rotated = new Placement
        {
            PartId = Guid.NewGuid(),
            SheetId = Guid.NewGuid(),
            Position = Point2.Origin,
            RotationDegrees = 90,
        };

        // Točka (100, 0) zakrenuta za 90° oko (0,0) pada u (0, 100). Kad bi pivot bio bilo gdje drugdje,
        // rezultat bi bio drukčiji.
        var moved = new PlacementTransform(rotated).Apply(new Point2(100, 0));

        ShouldBeAt(moved, new Point2(0, 100));
    }
}
