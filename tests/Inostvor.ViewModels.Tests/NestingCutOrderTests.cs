using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N3: redoslijed rezanja MEĐU komadima na jednom limu.
///
/// AUTORITET je poredak u <c>NestedSheet.Placements</c> — nema <c>Placement.Order</c> polja. Redni broj koji
/// operater vidi izveden je iz položaja u toj listi, pa se prikaz i istina ne mogu raziću.
///
/// MODEL 1 (odluka Ivana): svaki odabrani komad pomiče se TOČNO JEDNO mjesto, međusobni poredak odabranih
/// ostaje, a operacija je atomarna — ako bi bilo koji prešao granicu, ne miče se nijedan. Gesta je time
/// poništiva vlastitom suprotnošću, što je jedina zaštita dok N3 namjerno nema undo.
/// </summary>
public sealed class NestingCutOrderTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    // CA1861: očekivani nizovi rednih brojeva kao polja, ne literali u pozivu.
    private static readonly int[] Order123 = [1, 2, 3];
    private static readonly int[] Order12 = [1, 2];

    private static IReadOnlyList<Contour> Square()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 100)),
                new LineSeg(new Point2(100, 100), new Point2(0, 100)),
                new LineSeg(new Point2(0, 100), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static Part PartOf(string name, int quantity)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = quantity,
        };

    private static (JobViewModel Job, NestingViewModel Nesting) Build(int quantity = 6)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 5000, Height = 5000, Quantity = 1,
        };

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Square(),
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument
        {
            Name = "T", Parts = [PartOf("p", quantity)], Sheets = [stock],
        });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting);
    }

    private static void Place(NestingViewModel nesting, int count)
    {
        for (var i = 0; i < count; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }
    }

    /// <summary>Trenutni poredak kao niz rednih brojeva — čitljivo u porukama testa.</summary>
    private static IReadOnlyList<Guid> Order(NestingViewModel nesting)
        => [.. nesting.OpenSheetPlacements.Select(p => p.Placement.Id)];

    private static void Select(NestingViewModel nesting, params int[] positions)
    {
        // Odabir ide kroz STVARNI put (klik na komad), da test ne zaobilazi gestu.
        var ids = positions.Select(i => nesting.OpenSheetPlacements[i].Placement.Id).ToHashSet();

        foreach (var placed in nesting.OpenSheetPlacements.ToList())
        {
            if (!ids.Contains(placed.Placement.Id))
            {
                continue;
            }

            var box = placed.Placement.BoundingBox;
            var center = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);

            // Prvi klik zamjenjuje selekciju; za višestruki odabir koristi se okvir (Crossing) preko svih.
            nesting.BeginDrag(center);
            nesting.EndDrag(center);
            break;
        }

        if (positions.Length <= 1)
        {
            return;
        }

        // Više komada: rubber-band preko svih odabranih (Crossing — povlačenje ulijevo).
        Aabb? span = null;
        foreach (var i in positions)
        {
            var b = nesting.OpenSheetPlacements[i].Placement.BoundingBox;
            span = span is null ? b : span.Value.Union(b);
        }

        var s = span!.Value;
        nesting.BeginDrag(new Point2(s.MaxX + 1, s.MaxY + 1), edgeTolerance: 0.0, bandThreshold: 0.5);
        nesting.DragTo(new Point2(s.MinX - 1, s.MinY - 1));
        nesting.EndDrag(new Point2(s.MinX - 1, s.MinY - 1));
    }

    // ---- 1. Redni broj ------------------------------------------------------------------------------

    [Fact]
    public void TriKomada_DobivajuRedneBrojeve_1Do3()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);

        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe(Order123);
    }

    // ---- 2-3. Pomak jednog komada -------------------------------------------------------------------

    /// <summary>Pomak mijenja PORETAK U RASPOREDU, ne samo prikaz — inače G-kod ne bi znao za njega.</summary>
    [Fact]
    public void PomakNaprijed_MijenjaPoredakURasporedu()
    {
        var (job, nesting) = Build();
        Place(nesting, 3);
        var before = Order(nesting);

        Select(nesting, 2);
        nesting.MoveSelectionForwardCommand.Execute(null);

        job.NestingLayout!.Sheets[0].Placements.Select(p => p.Id)
            .ShouldBe(new[] { before[0], before[2], before[1] });
        nesting.OpenSheetPlacements[1].Placement.Id.ShouldBe(before[2]);
        nesting.OpenSheetPlacements[1].CutOrder.ShouldBe(2);
    }

    [Fact]
    public void PomakNatrag_JeSuprotanPomakuNaprijed()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        var before = Order(nesting);

        Select(nesting, 0);
        nesting.MoveSelectionBackwardCommand.Execute(null);
        Order(nesting).ShouldBe(new[] { before[1], before[0], before[2] });

        nesting.MoveSelectionForwardCommand.Execute(null);
        Order(nesting).ShouldBe(before);   // vraćeno na početno stanje
    }

    // ---- 4-5. Granice -------------------------------------------------------------------------------

    [Fact]
    public void PrviKomad_NaprijedJeNoOp()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        var before = Order(nesting);

        Select(nesting, 0);

        nesting.CanMoveSelectionForward.ShouldBeFalse();
        nesting.MoveSelectionForwardCommand.CanExecute(null).ShouldBeFalse();
        nesting.MoveSelectionForwardCommand.Execute(null);
        Order(nesting).ShouldBe(before);
    }

    [Fact]
    public void ZadnjiKomad_NatragJeNoOp()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        var before = Order(nesting);

        Select(nesting, 2);

        nesting.CanMoveSelectionBackward.ShouldBeFalse();
        nesting.MoveSelectionBackwardCommand.Execute(null);
        Order(nesting).ShouldBe(before);
    }

    // ---- 6-8. Višestruki odabir ---------------------------------------------------------------------

    /// <summary>Susjedni blok {B,C} u A B C D → naprijed → B C A D; međusobni poredak očuvan.</summary>
    [Fact]
    public void SusjedniBlok_Naprijed_CuvaMedjusobniPoredak()
    {
        var (_, nesting) = Build();
        Place(nesting, 4);
        var before = Order(nesting);

        Select(nesting, 1, 2);
        nesting.SelectedPlacementCount.ShouldBe(2);
        nesting.MoveSelectionForwardCommand.Execute(null);

        Order(nesting).ShouldBe(new[] { before[1], before[2], before[0], before[3] });
    }

    /// <summary>
    /// JEZGRA MODELA 1, na Ivanovom primjeru: <c>A B C D</c>, odabrani {A, C} — NESUSJEDNI.
    /// Natrag → <c>B A D C</c>: svaki se pomaknuo za jedno mjesto, neodabrani popunili ostatak.
    /// Naprijed nad tim stanjem vraća <c>A B C D</c> — gesta je poništiva.
    ///
    /// NALAZ IZ PISANJA OVOG TESTA: nesusjedni odabir se u aplikaciji trenutno NE MOŽE napraviti izravno —
    /// rubber-band je jedini način višestrukog odabira (N2d), a okvir od prvog do trećeg komada nužno
    /// obuhvaća i drugi. Model 1 i Model 2 razlikuju se, dakle, samo u slučaju koji operater danas ne može
    /// proizvesti. Model 1 svejedno vrijedi: kad Ctrl-klik jednom dođe, ponašanje je već definirano i
    /// pokriveno.
    ///
    /// Zato se nesusjedna selekcija ovdje postiže STVARNIM putem: komad koji ne smije ući u odabir prvo se
    /// odmakne, pa ga okvir zaobiđe. Pomicanje ne mijenja redoslijed (v. `Povlacenje_NeMijenjaPoredak`), pa
    /// poredak ostaje `A B C D`.
    /// </summary>
    [Fact]
    public void NesusjedniOdabir_Natrag_PomicesvakogZaJednoMjesto()
    {
        var (_, nesting) = Build();
        Place(nesting, 4);
        var before = Order(nesting);   // A B C D

        // B (indeks 1) se odmiče daleko po Y, da ga okvir preko donjeg reda ne uhvati.
        Select(nesting, 1);
        var b = nesting.OpenSheetPlacements[1].Placement.BoundingBox;
        var bCenter = new Point2((b.MinX + b.MaxX) / 2.0, (b.MinY + b.MaxY) / 2.0);
        nesting.BeginDrag(bCenter).ShouldBeTrue();
        nesting.DragTo(new Point2(bCenter.X, bCenter.Y + 2000));
        nesting.EndDrag(new Point2(bCenter.X, bCenter.Y + 2000));
        Order(nesting).ShouldBe(before);   // pomicanje NIJE promijenilo redoslijed

        // Okvir preko donjeg reda sada hvata točno A i C (D je dalje desno, B je gore).
        var a = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var c = nesting.OpenSheetPlacements[2].Placement.BoundingBox;
        var span = a.Union(c);
        nesting.BeginDrag(new Point2(span.MaxX + 1, span.MaxY + 1), edgeTolerance: 0.0, bandThreshold: 0.5);
        nesting.DragTo(new Point2(span.MinX - 1, span.MinY - 1));
        nesting.EndDrag(new Point2(span.MinX - 1, span.MinY - 1));

        nesting.SelectedPlacementCount.ShouldBe(2);
        nesting.SelectedPlacementIds.ShouldContain(before[0]);
        nesting.SelectedPlacementIds.ShouldContain(before[2]);

        nesting.MoveSelectionBackwardCommand.Execute(null);
        Order(nesting).ShouldBe(new[] { before[1], before[0], before[3], before[2] });   // B A D C

        nesting.MoveSelectionForwardCommand.Execute(null);
        Order(nesting).ShouldBe(before);                                                  // A B C D
    }

    /// <summary>
    /// Odabir koji dodiruje granicu: ATOMARNO — ne miče se ni onaj koji bi mogao.
    ///
    /// Odabrani su {A, B}: B bi imao kamo (na mjesto A), ali A je već prvi. Djelomičan pomak bi razbio
    /// njihov međusobni poredak, pa se ne miče ništa.
    /// </summary>
    [Fact]
    public void OdabirNaGranici_NistaSeNeMice()
    {
        var (_, nesting) = Build();
        Place(nesting, 4);
        var before = Order(nesting);

        Select(nesting, 0, 1);
        nesting.SelectedPlacementCount.ShouldBe(2);

        nesting.CanMoveSelectionForward.ShouldBeFalse();
        nesting.MoveSelectionForwardCommand.Execute(null);
        Order(nesting).ShouldBe(before);

        // Natrag smije — nijedan nije na kraju.
        nesting.CanMoveSelectionBackward.ShouldBeTrue();
    }

    // ---- 9-11. Suživot s ostalim radnjama -----------------------------------------------------------

    [Fact]
    public void BrisanjeSrednjeg_RenumeriraBezRupe()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);

        Select(nesting, 1);
        nesting.RemoveSelectedPlacement();

        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe(Order12);
    }

    [Fact]
    public void NoviKomad_DobivaZadnjiBroj()
    {
        var (_, nesting) = Build();
        Place(nesting, 2);

        Place(nesting, 1);

        nesting.OpenSheetPlacements[^1].CutOrder.ShouldBe(3);
    }

    /// <summary>Povlačenje mijenja POLOŽAJ, ne redoslijed rezanja. Dvije nezavisne stvari.</summary>
    [Fact]
    public void Povlacenje_NeMijenjaPoredak()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        var before = Order(nesting);

        Select(nesting, 2);
        var box = nesting.OpenSheetPlacements[2].Placement.BoundingBox;
        var center = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);

        nesting.BeginDrag(center).ShouldBeTrue();
        nesting.DragTo(new Point2(center.X + 400, center.Y + 400));
        nesting.EndDrag(new Point2(center.X + 400, center.Y + 400));

        Order(nesting).ShouldBe(before);
    }

    // ---- 12. Single Part guard ----------------------------------------------------------------------

    /// <summary>
    /// Jedan placement (Single Part radi upravo tako): oba pomaka su no-op i oba gumba ugašena. Ovime N3
    /// ostaje bezopasan za put koji je ADR-035 zaključao.
    /// </summary>
    [Fact]
    public void JedanKomad_ObaPomakaSuNoOp()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);
        var before = Order(nesting);

        Select(nesting, 0);

        nesting.CanMoveSelectionForward.ShouldBeFalse();
        nesting.CanMoveSelectionBackward.ShouldBeFalse();

        nesting.MoveSelectionForwardCommand.Execute(null);
        nesting.MoveSelectionBackwardCommand.Execute(null);

        Order(nesting).ShouldBe(before);
    }

    [Fact]
    public void BezSelekcije_PomakJeNedostupan()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);

        nesting.CanMoveSelectionForward.ShouldBeFalse();
        nesting.CanMoveSelectionBackward.ShouldBeFalse();
    }
}
