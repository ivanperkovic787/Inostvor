using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N6.1 korak 1 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §2): NFP <c>Fill</c> nad egzaktnim pravokutnim NFP-om —
/// ista pretraga kao <c>Arrange</c>; neuspjeli komad ide u preostale, pretraga nastavlja. PARITET: kad sve stane, Fill
/// (pripremljeni skup I izvor na zahtjev) daje isti raspored kao Arrange.
/// </summary>
public sealed class NfpSheetFillTests
{
    private const double Razmak = 4.0;

    private static readonly Guid Lim = new("00000000-0000-0000-0000-0000000000f0");

    private static readonly double[] Kut0 = [0.0];
    private static readonly double[] Kut0i90 = [0.0, 90.0];

    // ---- Paritet ------------------------------------------------------------------------------------

    public static TheoryData<string> Skupovi => ["dva-dijela", "cetiri-razlicita", "gusto"];

    [Theory]
    [MemberData(nameof(Skupovi))]
    public void SveStane_FillIstiKaoArrange_PripremljenoINaZahtjev(string skup)
    {
        var s = Skup(skup);

        var arrange = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, null, CancellationToken.None);
        var fillIzvor = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, CancellationToken.None);
        var fillSkup = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Skup);

        arrange.Outcome.ShouldBe(SheetArrangeOutcome.Success, "preduvjet: sve stane");
        foreach (var fill in new[] { fillIzvor, fillSkup })
        {
            fill.Outcome.ShouldBe(SheetFillOutcome.AllPlaced);
            fill.Placements.Count.ShouldBe(arrange.Placements.Count);
            for (var i = 0; i < arrange.Placements.Count; i++)
            {
                fill.Placements[i].ShouldBe(arrange.Placements[i], FormattableString.Invariant($"komad {i}"));
            }
        }
    }

    // ---- Djelomično ---------------------------------------------------------------------------------

    [Fact]
    public void KomadNeStaneSam_UPreostale_OstaliSmjesteni()
    {
        Guid mali = Id(201), veliki = Id(202);
        var s = Postavi(new Aabb(0, 0, 200, 100),
            new() { [mali] = (40.0, 30.0), [veliki] = (300.0, 20.0) },
            [(Id(1), mali), (Id(2), veliki), (Id(3), mali)], Kut0);

        new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, null, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.PieceDoesNotFit, "preduvjet");
        var fill = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, CancellationToken.None);

        fill.Outcome.ShouldBe(SheetFillOutcome.Partial);
        fill.Placements.Select(p => p.Id).ShouldBe([Id(1), Id(3)]);
        fill.Remaining.ShouldBe([new RemainingPart(veliki, 1)]);
    }

    [Fact]
    public void KolektivniNeuspjeh_PreskaceIManjiSeSmjesti()
    {
        Guid velik = Id(301), malen = Id(302);
        var s = Postavi(new Aabb(0, 0, 100, 100),
            new() { [velik] = (60.0, 60.0), [malen] = (30.0, 30.0) },
            [(Id(1), velik), (Id(2), velik), (Id(3), malen)], Kut0);

        new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, null, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll, "preduvjet");
        var fill = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, CancellationToken.None);

        fill.Outcome.ShouldBe(SheetFillOutcome.Partial);
        fill.Placements.Count.ShouldBe(2);
        fill.Placements.ShouldContain(p => p.PartId == malen);
        fill.Remaining.ShouldBe([new RemainingPart(velik, 1)]);
    }

    [Fact]
    public void NistaNeStane_NonePlaced()
    {
        Guid veliki = Id(401);
        var s = Postavi(new Aabb(0, 0, 50, 50), new() { [veliki] = (80.0, 80.0) }, [(Id(1), veliki), (Id(2), veliki)], Kut0);

        var fill = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, CancellationToken.None);

        fill.Outcome.ShouldBe(SheetFillOutcome.NonePlaced);
        fill.Placements.ShouldBeEmpty();
        fill.Remaining.ShouldBe([new RemainingPart(veliki, 2)]);
    }

    // ---- Determinizam izjednačenih dijelova (hollywood-2: različita slova istih gabarita) -------------------

    /// <summary>
    /// Različiti dijelovi s POTPUNO jednakim FFD ključem (najveća i najmanja stranica) nekad su se razlikovali po slučajnom
    /// <c>Placement.Id</c> (svježi Guid pri svakoj operaciji), pa je raspored varirao od pokretanja do pokretanja. Tie-break je sada
    /// stabilni <c>PartId</c>, a kopije istog dijela zadržavaju ulazni redoslijed. Ovdje 12 komada (4 dijela × 3 kopije, svi 60 × 40)
    /// s NOVIM slučajnim Id-evima u svakom od 25 izvršavanja — raspored (po indeksu u ulazu) mora biti identičan, i valjan.
    /// </summary>
    [Fact]
    public void IzjednaceniRazliciti_DijeloviRasporedPonovljivIValjan()
    {
        Guid[] dijelovi = [Id(501), Id(502), Id(503), Id(504)];
        var gabariti = dijelovi.ToDictionary(d => d, _ => (60.0, 40.0));
        var usable = new Aabb(0, 0, 400, 300);

        List<(int Indeks, Guid PartId, double X, double Y, double Kut)>? prvi = null;
        for (var pokus = 0; pokus < 25; pokus++)
        {
            // Redoslijed u ulazu NAMJERNO nije po PartId; Id-evi su svaki put novi i slučajni.
            var ulazni = new (Guid Id, Guid PartId)[12];
            for (var i = 0; i < ulazni.Length; i++)
            {
                ulazni[i] = (Guid.NewGuid(), dijelovi[(i * 5) % 4]);
            }

            var s = Postavi(usable, gabariti, ulazni, Kut0i90);
            var fill = new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, CancellationToken.None);

            // Redoslijed OBRADE: PartId uzlazno (kopije istog dijela se razlikuju samo po Id-u); raspored se uspoređuje po (PartId, položaj, kut).
            NestingPlacementOrder.Ffd(s.Ulaz).Select(p => p.PartId).ToList().ShouldBe(
                ulazni.Select(u => u.PartId).OrderBy(x => x).ToList());

            fill.Outcome.ShouldBe(SheetFillOutcome.AllPlaced);
            var raspored = fill.Placements
                .Select(p => (Indeks: 0, p.PartId, X: p.Position.X, Y: p.Position.Y, Kut: p.RotationDegrees))
                .OrderBy(r => r.PartId).ThenBy(r => r.X).ThenBy(r => r.Y).ThenBy(r => r.Kut)
                .ToList();

            // Valjanost: unutar plohe i razmak ≥ Razmak među svim parovima (pravokutnici, egzaktno).
            var pravokutnici = raspored.Select(r =>
            {
                var (w, h) = Dimenzije(gabariti[r.PartId], ((r.Kut % 360.0) + 360.0) % 360.0);
                return (X0: r.X, Y0: r.Y, X1: r.X + w, Y1: r.Y + h);
            }).ToList();
            foreach (var r in pravokutnici)
            {
                r.X0.ShouldBeGreaterThanOrEqualTo(usable.MinX - 1e-6);
                r.Y0.ShouldBeGreaterThanOrEqualTo(usable.MinY - 1e-6);
                r.X1.ShouldBeLessThanOrEqualTo(usable.MaxX + 1e-6);
                r.Y1.ShouldBeLessThanOrEqualTo(usable.MaxY + 1e-6);
            }

            for (var i = 0; i < pravokutnici.Count; i++)
            {
                for (var j = i + 1; j < pravokutnici.Count; j++)
                {
                    var a = pravokutnici[i];
                    var b = pravokutnici[j];
                    var razmakX = Math.Max(a.X0 - b.X1, b.X0 - a.X1);
                    var razmakY = Math.Max(a.Y0 - b.Y1, b.Y0 - a.Y1);
                    Math.Max(razmakX, razmakY).ShouldBeGreaterThanOrEqualTo(Razmak - 1e-6, "razmak među komadima");
                }
            }

            if (prvi is null)
            {
                prvi = raspored;
            }
            else
            {
                raspored.ShouldBe(prvi, $"pokušaj {pokus}: isti ulaz mora dati isti raspored");
            }
        }
    }

    // ---- Ugovor -------------------------------------------------------------------------------------

    [Fact]
    public void FillBezIzvora_JeNedopustenPoziv()
    {
        var s = Skup("dva-dijela");

        Should.Throw<InvalidOperationException>(() => new NfpSheetArrangeStrategy().Fill(s.Ulaz));
    }

    [Fact]
    public void OtkazanToken_Baca()
    {
        var s = Skup("cetiri-razlicita");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => new NfpSheetArrangeStrategy().Fill(s.Ulaz, s.Izvor, null, cts.Token));
    }

    // ---- Lažni servisi i graditelji (isti egzaktni pravokutni NFP kao NfpSheetArrangeStrategyTests) -------

    private sealed class PravokutnaGeometrija(Dictionary<Guid, (double W, double H)> dijelovi) : INestingGeometryService
    {
        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Ne smije se zvati.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            var (w, h) = Dimenzije(dijelovi[partId], kut);
            var d = options.SpacingBetweenPartsMm / 2.0;
            Point2[] obris = [new(-d, -d), new(w + d, -d), new(w + d, h + d), new(-d, h + d)];
            return NestingOutlineResult.Outline(new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(
                    new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")),
                    kut,
                    options.SpacingBetweenPartsMm,
                    options.TessellationToleranceMm),
            });
        }
    }

    private sealed class PravokutnaKolizija : INestingCollisionService
    {
        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            var a = stationary.Bounds;
            var b = moving.Bounds;
            Point2[] obris =
            [
                new(a.MinX - b.MaxX, a.MinY - b.MaxY),
                new(a.MaxX - b.MinX, a.MinY - b.MaxY),
                new(a.MaxX - b.MinX, a.MaxY - b.MinY),
                new(a.MinX - b.MaxX, a.MaxY - b.MinY),
            ];
            return new NfpRegion { Stationary = stationary.Key, Moving = moving.Key, Outline = obris, Bounds = Aabb.FromPoints(obris) };
        }
    }

    private static (double W, double H) Dimenzije((double W, double H) d, double kut)
        => kut is 90.0 or 270.0 ? (d.H, d.W) : d;

    private sealed record Postava(SheetArrangeInput Ulaz, PreparedNfpSet Skup, INfpProvider Izvor);

    private static Postava Skup(string naziv)
    {
        Guid p = Id(11), q = Id(12), a = Id(101), b = Id(102), c = Id(103), d = Id(104);
        return naziv switch
        {
            "dva-dijela" => Postavi(new Aabb(0, 0, 400, 300), new() { [p] = (100.0, 60.0), [q] = (40.0, 90.0) },
                [(Id(1), p), (Id(2), q), (Id(3), p), (Id(4), q)], Kut0i90),
            "cetiri-razlicita" => Postavi(new Aabb(0, 0, 400, 300),
                new() { [a] = (100.0, 60.0), [b] = (40.0, 90.0), [c] = (80.0, 50.0), [d] = (60.0, 30.0) },
                [(Id(1), a), (Id(2), b), (Id(3), c), (Id(4), d)], Kut0i90),
            "gusto" => Postavi(new Aabb(10, 10, 410, 310), new() { [p] = (100.0, 60.0), [q] = (40.0, 90.0) },
                [(Id(1), p), (Id(2), q), (Id(3), p), (Id(4), q), (Id(5), p), (Id(6), q), (Id(7), p), (Id(8), q)], Kut0i90),
            _ => throw new ArgumentOutOfRangeException(nameof(naziv)),
        };
    }

    private static Postava Postavi(
        Aabb usable, Dictionary<Guid, (double W, double H)> dijelovi, (Guid Id, Guid PartId)[] placementi, double[] kutovi)
    {
        var placements = placementi.Select(x => new Placement { Id = x.Id, PartId = x.PartId, SheetId = Lim }).ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var pl in placements)
        {
            foreach (var kut in kutovi)
            {
                var (w, h) = Dimenzije(dijelovi[pl.PartId], kut);
                okviri[new SheetArrangeOrientationKey(pl.Id, kut)] = new Aabb(0.0, 0.0, w, h);
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = usable,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi), new PravokutnaKolizija());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. placements.Select(pl => pl.PartId).Distinct().Select(id => new NfpPartContours { PartId = id, Contours = [] })],
                RotationsDegrees = kutovi,
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
            },
            CancellationToken.None);

        return new Postava(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None), producent.CreateLazyProvider(razrjesenje));
    }

    private static Guid Id(int n) => new(FormattableString.Invariant($"00000000-0000-0000-0000-{n:D12}"));
}
