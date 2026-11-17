using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// C na razini ViewModela: nul-točka lima mijenja SAMO ono što izlazi prema stroju.
///
/// Težište ovih testova nije na tome što se promijeni, nego na tome što se NE SMIJE promijeniti: putanja,
/// gabarit reza, pozicije, redoslijed i oznaka strategije ostaju u koordinatama lima i netaknuti.
/// </summary>
public sealed class NestingWorkOriginTests
{
    private const double Tol = 1e-9;

    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("88888888-8888-8888-8888-888888888888"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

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

    private static ToolpathProgram PartProgram()
    {
        var pierce = new Point2(10, 10);
        var seq = new CutSequence(1, pierce,
            [new CutMove(new LineSeg(pierce, new Point2(60, 10)), MoveKind.Cut, 3000.0)])
        {
            PierceTime = 0.6,
        };

        return new ToolpathProgram(
            [seq], [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = 3000.0, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(50, 14.1, 1, 0.14, 0.6, 1));
    }

    private static (JobViewModel Job, NestingViewModel Nesting) Build()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 500, Height = 600, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 9,
            Technology = TechnologySettings.Default,
            TechnologyProvenance = new TechnologyProvenance
            {
                MaterialAtApply = "Čelik",
                ThicknessMmAtApply = 5.0,
            },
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
                        HasToolpath = true,
                        Toolpaths = [new PartToolpath { Program = PartProgram() }],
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

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock] });

        var nesting = new NestingViewModel(
            job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()));

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting);
    }

    private static NestingViewModel WithParts(int count)
    {
        var (_, nesting) = Build();
        for (var i = 0; i < count; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        return nesting;
    }

    // ---- Osnovno -------------------------------------------------------------------------------------

    /// <summary>
    /// UGOVOR NATPISA JE PROMIJENJEN (odluka Ivana): „Kut lima" → „Default (donji lijevi kut)".
    ///
    /// Test nije prepravljen da bi prošao, nego zato što se promijenilo ono što natpis treba reći: da je nula
    /// u ZATEČENOM stanju koje operater nije birao, i gdje to fizički jest. Tvrdnja iza testa — „nedirnut lim
    /// ima nulu u ishodištu i to se vidi" — ostaje ista.
    /// </summary>
    [Fact]
    public void OtvoreniLim_NulaJeUKutu()
    {
        var nesting = WithParts(1);

        nesting.SheetWorkOrigin.ShouldBe(Point2.Origin);
        nesting.WorkOriginLabel.ShouldBe("Default (donji lijevi kut)");
        nesting.CanSetWorkOrigin.ShouldBeTrue();
    }

    [Fact]
    public void ZatvorenLim_NemaNule()
    {
        var nesting = WithParts(1);

        nesting.CloseSheetCommand.Execute(null);

        nesting.SheetWorkOrigin.ShouldBeNull();
        nesting.CanSetWorkOrigin.ShouldBeFalse();
        nesting.WorkOriginLabel.ShouldBe("");
    }

    /// <summary>Sidra se računaju na okviru LIMA (500×600), ne na gabaritu reza.</summary>
    [Fact]
    public void Sidro_RacunaSeNaOkviruLima()
    {
        var nesting = WithParts(1);

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        var origin = nesting.SheetWorkOrigin.ShouldNotBeNull();
        origin.X.ShouldBe(250.0, Tol);   // 500 / 2
        origin.Y.ShouldBe(300.0, Tol);   // 600 / 2
    }

    [Fact]
    public void Sidro_TopRight()
    {
        var nesting = WithParts(1);

        nesting.SetWorkOriginAnchor(OriginAnchor.TopRight);

        var origin = nesting.SheetWorkOrigin.ShouldNotBeNull();
        origin.X.ShouldBe(500.0, Tol);
        origin.Y.ShouldBe(600.0, Tol);
    }

    [Fact]
    public void Reset_VracaUKutLima()
    {
        var nesting = WithParts(1);
        nesting.SetWorkOriginAnchor(OriginAnchor.TopRight);

        nesting.ResetWorkOriginCommand.Execute(null);

        nesting.SheetWorkOrigin.ShouldBe(Point2.Origin);
        nesting.WorkOriginLabel.ShouldBe("Default (donji lijevi kut)"); // vidi OtvoreniLim_NulaJeUKutu
    }

    // ---- Rotacija sustava stroja ---------------------------------------------------------------------

    [Fact]
    public void Rotacija_ZadanoJeNula()
    {
        var nesting = WithParts(1);

        nesting.SheetWorkRotationDegrees.ShouldBe(0);
        nesting.WorkOriginLabel.ShouldBe("Default (donji lijevi kut)");   // zadano: natpis nepromijenjen
    }

    /// <summary>Zarotirani sustav ili nova nula: natpis je samo „0,0" (smjer osi vidi se na crtežu), bez koordinata i bez opisa smjera.</summary>
    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Rotacija_PostavljaSeIZadrzavaNulu(int degrees)
    {
        var nesting = WithParts(1);
        nesting.SetWorkOriginAnchor(OriginAnchor.TopLeft);
        var nula = nesting.SheetWorkOrigin;

        nesting.SetWorkRotation(degrees);

        nesting.SheetWorkRotationDegrees.ShouldBe(degrees);
        nesting.SheetWorkOrigin.ShouldBe(nula);
        nesting.WorkOriginLabel.ShouldBe("0,0");
    }

    [Fact]
    public void NovaNulTocka_NatpisJeSamoNulaNula()
    {
        var nesting = WithParts(1);

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        nesting.WorkOriginLabel.ShouldBe("0,0");
    }

    /// <summary>Nova nul-točka je (0,0) s rotacijom 0°: odabir sidra poništava ranije postavljenu rotaciju.</summary>
    [Fact]
    public void NovaNulTocka_PoceSRotacijomNula()
    {
        var nesting = WithParts(1);
        nesting.SetWorkOriginAnchor(OriginAnchor.TopLeft);
        nesting.SetWorkRotation(270);

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        nesting.SheetWorkRotationDegrees.ShouldBe(0);
    }

    [Fact]
    public void Rotacija_NegativniKutSeSvodiNaPozitivni_NeispravanSeIgnorira()
    {
        var nesting = WithParts(1);

        nesting.SetWorkRotation(-90);
        nesting.SheetWorkRotationDegrees.ShouldBe(270);

        nesting.SetWorkRotation(45);   // nije umnožak 90° → ignorira se
        nesting.SheetWorkRotationDegrees.ShouldBe(270);
    }

    /// <summary>Rotacija je stvar emisije i crteža osi: putanja, gabarit, pozicije i redoslijed ostaju doslovno isti.</summary>
    [Fact]
    public void Rotacija_NeDiraNistaNizvodno()
    {
        var nesting = WithParts(3);
        var putanjaPrije = nesting.SheetToolpath.ShouldNotBeNull();
        var gabaritPrije = nesting.SheetCutBounds!.Value;
        var pozicijePrije = nesting.OpenSheet.ShouldNotBeNull().Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees)).ToList();

        nesting.SetWorkRotation(270);

        var putanjaPoslije = nesting.SheetToolpath.ShouldNotBeNull();
        putanjaPoslije.Sequences.Count.ShouldBe(putanjaPrije.Sequences.Count);
        for (var i = 0; i < putanjaPrije.Sequences.Count; i++)
        {
            putanjaPoslije.Sequences[i].PiercePoint.ShouldBe(putanjaPrije.Sequences[i].PiercePoint);
        }

        nesting.SheetCutBounds!.Value.ShouldBe(gabaritPrije);
        nesting.OpenSheet.ShouldNotBeNull().Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees)).ShouldBe(pozicijePrije);
    }

    [Fact]
    public void Rotacija_VracaSeKomandomVratiNaKutLima()
    {
        var nesting = WithParts(1);
        nesting.SetWorkOriginAnchor(OriginAnchor.TopLeft);
        nesting.SetWorkRotation(270);

        nesting.ResetWorkOriginCommand.Execute(null);

        nesting.SheetWorkRotationDegrees.ShouldBe(0);
        nesting.SheetWorkOrigin.ShouldBe(Point2.Origin);
    }

    // ---- JEZGRA: što se NE mijenja -------------------------------------------------------------------

    /// <summary>
    /// Nul-točka je stvar emisije. Putanja, gabarit reza, pozicije, redoslijed i oznaka strategije ostaju
    /// u koordinatama lima i moraju biti DOSLOVNO isti.
    /// </summary>
    [Fact]
    public void PromjenaNule_NeDiraNistaNizvodno()
    {
        var nesting = WithParts(3);

        var putanjaPrije = nesting.SheetToolpath.ShouldNotBeNull();
        var gabaritPrije = nesting.SheetCutBounds!.Value;
        var pozicijePrije = nesting.OpenSheet.ShouldNotBeNull().Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees)).ToList();
        var oznakaPrije = nesting.AppliedCutOrderStrategyId;

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        var putanjaPoslije = nesting.SheetToolpath.ShouldNotBeNull();
        putanjaPoslije.Sequences.Count.ShouldBe(putanjaPrije.Sequences.Count);
        for (var i = 0; i < putanjaPrije.Sequences.Count; i++)
        {
            putanjaPoslije.Sequences[i].PiercePoint.ShouldBe(putanjaPrije.Sequences[i].PiercePoint);
        }

        putanjaPoslije.Rapids.Select(r => r.To).ShouldBe(putanjaPrije.Rapids.Select(r => r.To));
        putanjaPoslije.Statistics.CutLength.ShouldBe(putanjaPrije.Statistics.CutLength, Tol);
        putanjaPoslije.Statistics.RapidLength.ShouldBe(putanjaPrije.Statistics.RapidLength, Tol);

        nesting.SheetCutBounds!.Value.ShouldBe(gabaritPrije);
        nesting.OpenSheet.ShouldNotBeNull().Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees)).ShouldBe(pozicijePrije);
        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe([1, 2, 3]);
        nesting.AppliedCutOrderStrategyId.ShouldBe(oznakaPrije);
    }

    /// <summary>Ni okvir lima ni A2.2 polja ne prate nulu — sučelje ostaje u koordinatama lima.</summary>
    [Fact]
    public void PromjenaNule_NeDiraPrikazKoordinataLima()
    {
        var nesting = WithParts(1);
        var okvirPrije = nesting.OpenSheetBounds!.Value;

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var centar = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(centar);
        nesting.EndDrag(centar);
        var poljaPrije = (nesting.PositionXText, nesting.PositionYText);

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        nesting.OpenSheetBounds!.Value.ShouldBe(okvirPrije);
        (nesting.PositionXText, nesting.PositionYText).ShouldBe(poljaPrije);
    }

    // ---- Povijest ------------------------------------------------------------------------------------

    [Fact]
    public void PromjenaNule_JedanKorakPovijesti()
    {
        var (job, nesting) = Build();
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var signals = 0;
        job.EditedWithoutReprocess += (_, _) => signals++;

        nesting.SetWorkOriginAnchor(OriginAnchor.TopLeft);

        signals.ShouldBe(1);
    }

    /// <summary>Isto sidro dvaput ne stvara drugi korak povijesti — nema promjene, nema zapisa.</summary>
    [Fact]
    public void IstoSidroDvaput_NemaDrugogKoraka()
    {
        var (job, nesting) = Build();
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        var signals = 0;
        job.EditedWithoutReprocess += (_, _) => signals++;

        nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        signals.ShouldBe(0);
    }

    [Fact]
    public void NulaZivi_NaLimuURasporedu()
    {
        var (job, nesting) = Build();
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.SetWorkOriginAnchor(OriginAnchor.BottomRight);

        var sheet = job.NestingLayout.ShouldNotBeNull().Sheets.ShouldHaveSingleItem();
        sheet.WorkOrigin.X.ShouldBe(500.0, Tol);
        sheet.WorkOrigin.Y.ShouldBe(0.0, Tol);
    }
}
