using System;
using System.Collections.Generic;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 7.5 (VM razina): potvrda odstupanja vrijedi za TOČNO ONAJ CAM-ulaz koji je operater pregledao.
///
/// Spremljena je kao otisak (<c>Part.DeviationAcknowledgedFingerprint</c>), a NE kao boolean. Zato ne treba
/// nikakva dodatna logika invalidacije: promijeni li se tehnologija, kerf, debljina, geometrija ili odluka o
/// izuzimanju iz reza, otisak se razlikuje i potvrda prestaje vrijediti sama od sebe.
///
/// UI čita EVALUATOR (G7), ne broj nalaza — inače bi dva mjesta odlučivala istu stvar.
/// </summary>
public sealed class DeviationAcknowledgementTests
{
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static TechnologyEntry Profile(double kerf) => new()
    {
        Id = Guid.NewGuid(),
        Name = FormattableString.Invariant($"Čelik kerf {kerf}"),
        Material = "S235JR",
        ThicknessMm = 5.0,
        Settings = TechnologySettings.Default with { KerfWidth = kerf },
    };

    private static Part NewPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "S235JR",
        ThicknessMm = 5.0,
        Machine = Machine,
    };

    private static Contour Square(int id)
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(id, poly, "0", ContourKind.Outer, false);
    }

    private static ToolpathProgram Program(TechnologySettings tech)
    {
        var seq = new CutSequence(0, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, tech.FeedRate)]);
        return new ToolpathProgram([seq], [new RapidMove(new Point2(0, 0), new Point2(0, 0))], tech,
            new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    /// <summary>Procesor koji uvijek javi da rupa nestaje — dio je time trajno „odstupa od DXF-a".</summary>
    private static IPartProcessor ProcessorWithDeviation()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            var withTech = p.Technology is not null;
            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport([]),
                Contours = [Square(0)],
                Review = withTech
                    ? [new ManufacturingFinding(ValidationSeverity.Warning, FindingClassification.KerfRemovesContour,
                        "Rupa #5 uža je od kerfa", 5, null, [])]
                    : [],
                Toolpaths = withTech ? [new PartToolpath { Program = Program(p.Technology!) }] : [],
                HasToolpath = withTech,
            };
        });
        return processor;
    }

    private static SinglePartViewModel Vm(
        Part part, IPartProcessor processor, Func<IReadOnlyList<TechnologyEntry>> profiles,
        Action<string?>? persistAcknowledgement = null) => new(
        part, dxfSources: [], processor, new PartFingerprintService(),
        new SheetProgramComposer(new ToolpathTransformService()),
        profiles, Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
        jobName: "Job", persistAcknowledgement: persistAcknowledgement);

    // ---- Bez potvrde ----

    [Fact]
    public void NalaziBezPotvrde_TraziPotvrdu_INijeSpremno()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);

        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.HasAcknowledgedDeviation.ShouldBeFalse();
        vm.ReadyForGCode.ShouldBeFalse();
    }

    // ---- Potvrda ----

    [Fact]
    public void NakonPotvrde_Spremno()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);

        vm.AcknowledgeDeviationCommand.Execute(null);

        vm.NeedsDeviationAcknowledgement.ShouldBeFalse();
        vm.HasAcknowledgedDeviation.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    /// <summary>Potvrda mora otići u živi Part kroz Job, inače ne preživi Save/Open.</summary>
    [Fact]
    public void Potvrda_SePersistira()
    {
        var profile = Profile(5.0);
        string? persisted = null;
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(),
            () => [profile], persistAcknowledgement: fp => persisted = fp);

        vm.AcknowledgeDeviationCommand.Execute(null);

        persisted.ShouldNotBeNullOrWhiteSpace();
    }

    /// <summary>Otvaranje projekta s već spremljenom potvrdom → odmah spremno, bez ponovnog pitanja.</summary>
    [Fact]
    public void SpremljenaPotvrda_PrezivljavaPonovnoOtvaranje()
    {
        var profile = Profile(5.0);
        var part = TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow);
        var fingerprint = new PartFingerprintService().Compute(part, []).Value;

        var reopened = Vm(part with { DeviationAcknowledgedFingerprint = fingerprint }, ProcessorWithDeviation(), () => [profile]);

        reopened.HasAcknowledgedDeviation.ShouldBeTrue();
        reopened.NeedsDeviationAcknowledgement.ShouldBeFalse();
    }

    // ---- Poništavanje potvrde ----

    /// <summary>
    /// Potvrda mora biti POVRATNA. Prije ovoga je klik greškom bio nepopravljiv: promjena pa vraćanje na staro
    /// vrati isti otisak i potvrda opet vrijedi, pa je jedini izlaz bio ručno editiranje `.ino`.
    /// </summary>
    [Fact]
    public void Ponistenje_VracaZahtjevZaPotvrdom()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        vm.AcknowledgeDeviationCommand.Execute(null);
        vm.ReadyForGCode.ShouldBeTrue(); // preduvjet

        vm.RevokeDeviationAcknowledgementCommand.Execute(null);

        vm.HasAcknowledgedDeviation.ShouldBeFalse();
        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeFalse(); // izvoz opet blokiran — poništenje vodi u SIGURNIJE stanje
    }

    /// <summary>Poništenje mora proći isti kanal kao potvrda, s <c>null</c> — inače ne preživi Save/Open.</summary>
    [Fact]
    public void Ponistenje_SePersistiraKaoNull()
    {
        var profile = Profile(5.0);
        var calls = new List<string?>();
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(),
            () => [profile], persistAcknowledgement: calls.Add);

        vm.AcknowledgeDeviationCommand.Execute(null);
        vm.RevokeDeviationAcknowledgementCommand.Execute(null);

        calls.Count.ShouldBe(2);
        calls[0].ShouldNotBeNullOrWhiteSpace();
        calls[1].ShouldBeNull();
    }

    [Fact]
    public void Ponistenje_PaPonovnaPotvrda_Radi()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        vm.AcknowledgeDeviationCommand.Execute(null);
        vm.RevokeDeviationAcknowledgementCommand.Execute(null);

        vm.AcknowledgeDeviationCommand.Execute(null);

        vm.HasAcknowledgedDeviation.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    /// <summary>Poništenje na dijelu koji nije potvrđen ne smije ništa pokvariti.</summary>
    [Fact]
    public void Ponistenje_BezPrethodnePotvrde_JeBezopasno()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);

        Should.NotThrow(() => vm.RevokeDeviationAcknowledgementCommand.Execute(null));

        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
    }

    /// <summary>
    /// Oba su RAČUNATA svojstva (nemaju backing field), pa moraju biti javljena pri svakom preračunu spremnosti.
    /// Bez toga se UI razilazi sam sa sobom: `Gates` je ObservableProperty i osvježi checklist, a gumbi ostanu
    /// na staroj vrijednosti — vidljivo kao „Poništi potvrdu" uz checklist koji traži potvrdu.
    /// </summary>
    [Fact]
    public void StanjePotvrde_SeJavljaKaoPromjena()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.AcknowledgeDeviationCommand.Execute(null);

        changed.ShouldContain(nameof(SinglePartViewModel.NeedsDeviationAcknowledgement));
        changed.ShouldContain(nameof(SinglePartViewModel.HasAcknowledgedDeviation));

        changed.Clear();
        vm.RevokeDeviationAcknowledgementCommand.Execute(null);

        changed.ShouldContain(nameof(SinglePartViewModel.NeedsDeviationAcknowledgement));
        changed.ShouldContain(nameof(SinglePartViewModel.HasAcknowledgedDeviation));
    }

    /// <summary>Dva gumba se NIKAD ne smiju vidjeti istovremeno — to je stanje koje je korisnik zatekao.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PotvrdaIPonistenje_SeMedusobnoIskljucuju(bool acknowledge)
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        if (acknowledge)
        {
            vm.AcknowledgeDeviationCommand.Execute(null);
        }

        (vm.NeedsDeviationAcknowledgement && vm.HasAcknowledgedDeviation).ShouldBeFalse();
        (vm.NeedsDeviationAcknowledgement || vm.HasAcknowledgedDeviation).ShouldBeTrue(); // uvijek točno jedno
    }

    // ---- Invalidacija ----

    /// <summary>
    /// JEZGRA odluke: potvrda vrijedi za jedan konkretan CAM-ulaz. Snimljen je otisak nekog DRUGOG stanja —
    /// dio i dalje traži potvrdu. Nema zasebne logike invalidacije; nejednakost otisaka je sve.
    /// </summary>
    [Fact]
    public void PotvrdaZaDrugiOtisak_NeVrijedi()
    {
        var profile = Profile(5.0);
        var part = TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow);

        var vm = Vm(part with { DeviationAcknowledgedFingerprint = "otisak-nekog-drugog-stanja" }, ProcessorWithDeviation(), () => [profile]);

        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeFalse();
    }

    /// <summary>Promjena tehnologije (drugi kerf) mijenja CAM-ulaz → stara potvrda prestaje vrijediti.</summary>
    [Fact]
    public void PromjenaKerfa_PonistavaPotvrdu()
    {
        var kerf5 = Profile(5.0);
        var kerf2 = Profile(2.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), kerf5, DateTime.UtcNow), ProcessorWithDeviation(), () => [kerf5, kerf2]);
        vm.AcknowledgeDeviationCommand.Execute(null);
        vm.ReadyForGCode.ShouldBeTrue(); // preduvjet

        vm.ChosenProfile = kerf2; // drugi kerf → drugi otisak

        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.HasAcknowledgedDeviation.ShouldBeFalse();
    }

    // ---- Regresija koju je 7.5 uveo: akcija putanje se vodi po POSTOJANJU putanje, ne po spremnosti ----

    /// <summary>
    /// Vidljivost gumba „Kreiraj / Ponovno stvori putanju" bila je vezana na <c>ReadyForGCode</c>. Dok je G7
    /// bio jedini gate koji nikad ne pada na inače spremnom dijelu, to je slučajno radilo. Otkad G7 može pasti,
    /// UI je tvrdio „nema putanje" (gumb „Kreiraj putanju") iako je putanja postojala i bila aktualna.
    ///
    /// Ovaj test zaključava razdvajanje: <c>HasToolpath</c> = postoji li putanja · <c>ReadyForGCode</c> = smije
    /// li se izvesti. XAML veže akciju na PRVO.
    /// </summary>
    [Fact]
    public void PutanjaPostoji_AliG7Nepotvrden_PutanjaSeNeSmijeTretiratiKaoNepostojeca()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        vm.CreateToolpathCommand.Execute(null);

        vm.HasToolpath.ShouldBeTrue();      // putanja POSTOJI → gumb „Ponovno stvori putanju"
        vm.ReadyForGCode.ShouldBeFalse();   // ali se NE smije izvesti (G7 čeka potvrdu)
        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
    }

    [Fact]
    public void BezPutanje_HasToolpathFalse()
    {
        var profile = Profile(5.0);

        var vm = Vm(NewPart(), ProcessorWithDeviation(), () => [profile]); // bez tehnologije → nema putanje

        vm.HasToolpath.ShouldBeFalse(); // → gumb „Kreiraj putanju"
    }

    /// <summary>Nakon potvrde putanja i dalje postoji — potvrda mijenja samo spremnost, ne postojanje.</summary>
    [Fact]
    public void NakonPotvrde_PutanjaIDaljePostoji()
    {
        var profile = Profile(5.0);
        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), ProcessorWithDeviation(), () => [profile]);
        vm.CreateToolpathCommand.Execute(null);

        vm.AcknowledgeDeviationCommand.Execute(null);

        vm.HasToolpath.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    // ---- Granica: lead nalazi nisu gejt ----

    [Fact]
    public void SamoLeadNalaz_NeTraziPotvrdu()
    {
        var profile = Profile(5.0);
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport([]),
                Contours = [Square(0)],
                Review = [new ManufacturingFinding(ValidationSeverity.Warning, "LEAD_OMITTED", "otpad preuzak", 2, null, [])],
                Toolpaths = [new PartToolpath { Program = Program(p.Technology ?? TechnologySettings.Default) }],
                HasToolpath = true,
            };
        });

        var vm = Vm(TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow), processor, () => [profile]);

        vm.NeedsDeviationAcknowledgement.ShouldBeFalse(); // geometrija je ispravna — samo rizik kvalitete
    }
}
