using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 6.1 — materijal i debljina uređivi u Single modu.
///
/// Ključna odluka koju ovi testovi čuvaju: Single Part NEMA vlastitu klasifikacijsku logiku. Oba puta
/// završavaju na postojećim setterima <see cref="PartItemViewModel"/>-a, pa NaN-zaštita (nalaz 3.1),
/// odbacivanje praznog materijala i „ista vrijednost = bez izmjene" ostaju na jednom mjestu.
/// Ovdje se provjerava DA LI i KADA se taj seam zove — ne ponavlja se njegova validacija.
/// </summary>
public sealed class SinglePartClassificationTests
{
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static Part NewPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "S235JR",
        ThicknessMm = 2.0,
        Machine = Machine,
    };

    private static Contour Square() => new(
        0,
        new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]),
        "0",
        ContourKind.Outer,
        false);

    private static IPartProcessor FakeProcessor()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci => new PartResult
        {
            PartId = ci.Arg<Part>().Id,
            Validation = new ValidationReport([]),
            Contours = [Square()],
            Review = [],
            Toolpaths = [],
        });
        return processor;
    }

    /// <summary>VM s uhvaćenim klasifikacijskim callbackovima (u aplikaciji ih daje SinglePartPanel).</summary>
    private static SinglePartViewModel Build(
        out List<string> materials,
        out List<double> thicknesses,
        IReadOnlyList<string>? offered = null)
    {
        var m = new List<string>();
        var t = new List<double>();
        materials = m;
        thicknesses = t;

        return new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Ograda2026",
            persistMaterial: v => m.Add(v),
            persistThickness: v => t.Add(v),
            materials: () => offered ?? ["S235JR", "AlMg3"]);
    }

    [Fact]
    public void PopisMaterijala_DolaziIzvana_BezVlastitogIzracuna()
    {
        var vm = Build(out _, out _, offered: ["Čelik", "Aluminij"]);

        vm.AvailableMaterials.ShouldBe(["Čelik", "Aluminij"]);
    }

    [Fact]
    public void PromjenaMaterijala_OdmahZoveSeam()
    {
        var vm = Build(out var materials, out _);

        vm.SelectedMaterial = "AlMg3";

        materials.ShouldBe(["AlMg3"]);
    }

    [Fact]
    public void PrazanMaterijal_NeZoveSeam()
    {
        // Editable ComboBox u WinUI zna pri recycleu upisati prazno — to je UI artefakt, ne izmjena.
        var vm = Build(out var materials, out _);

        vm.SelectedMaterial = "";
        vm.SelectedMaterial = "   ";

        materials.ShouldBeEmpty();
    }

    [Fact]
    public void TipkanjeDebljine_NeDiraDokument()
    {
        // Najvažnije ponašanje 6.1: tekst je privremen dok korisnik ne potvrdi.
        var vm = Build(out _, out var thicknesses);

        vm.ThicknessText = "8";
        vm.ThicknessText = "8.";
        vm.ThicknessText = "8.5";

        thicknesses.ShouldBeEmpty();
        vm.ThicknessMm.ShouldBe(2.0); // prikaz i dalje pokazuje STVARNU vrijednost iz Parta
    }

    [Fact]
    public void PrimijeniDebljinu_JednomZoveSeam()
    {
        var vm = Build(out _, out var thicknesses);
        vm.ThicknessText = "8.5";

        vm.ApplyThicknessCommand.Execute(null);

        thicknesses.ShouldBe([8.5]);
        vm.ThicknessInputError.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("-3")]
    [InlineData("0")]
    public void NeispravnaDebljina_NeDiraDokument_IObjasnjava(string text)
    {
        // Neispravan unos ne smije doći do persistencije (NaN nikad ne izlazi iz VM-a) niti stvoriti
        // korak povijesti — a korisnik mora vidjeti ZAŠTO se ništa nije dogodilo.
        var vm = Build(out _, out var thicknesses);
        vm.ThicknessText = text;

        vm.ApplyThicknessCommand.Execute(null);

        thicknesses.ShouldBeEmpty();
        vm.ThicknessInputError.ShouldNotBeEmpty();
        vm.ThicknessMm.ShouldBe(2.0);
    }

    [Fact]
    public void PorukaOGresci_NestajeNakonUspjesnePrimjene()
    {
        var vm = Build(out _, out var thicknesses);

        vm.ThicknessText = "nije broj";
        vm.ApplyThicknessCommand.Execute(null);
        vm.ThicknessInputError.ShouldNotBeEmpty();

        vm.ThicknessText = "6";
        vm.ApplyThicknessCommand.Execute(null);

        vm.ThicknessInputError.ShouldBeEmpty();
        thicknesses.ShouldBe([6.0]);
    }

    [Fact]
    public void IstaDebljina_ProslijedjenaSeamu_KojiJeOdbacuje()
    {
        // VM ne odlučuje je li vrijednost ista — to radi PartItemViewModel.ThicknessMm (jedan izvor
        // istine za „stvarna promjena"). Ovdje se samo zaključava da VM ne uvodi drugu provjeru.
        var vm = Build(out _, out var thicknesses);
        vm.ThicknessText = "2";

        vm.ApplyThicknessCommand.Execute(null);

        thicknesses.ShouldBe([2.0]);
    }

    [Fact]
    public void PrikazanaVrijednost_UvijekIzParta_NikadPending()
    {
        var vm = Build(out _, out _);

        vm.ThicknessText = "999";

        vm.ThicknessMm.ShouldBe(2.0);
        vm.SelectedMaterial.ShouldBe("S235JR");
    }
}
