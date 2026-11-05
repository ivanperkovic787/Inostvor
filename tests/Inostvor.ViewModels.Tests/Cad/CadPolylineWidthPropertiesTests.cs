using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Properties za širine polilinije (PLINE W/H): konstantna širina, početna/završna, po segmentu, Undo/Redo i DXF.</summary>
public sealed class CadPolylineWidthPropertiesTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(params CadEntity[] entities)
    {
        var doc = new CadDocument("a.dxf");
        foreach (var e in entities)
        {
            doc.Add(e);
        }

        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.SelectAll();
        return vm;
    }

    private static CadPolyline Variable() => new(
        0,
        "0",
        [new CadVertex(0, 0, 0, 2, 4), new CadVertex(100, 0, 0.5, 6, 8), new CadVertex(100, 100, 0)],
        false);

    private static CadPolyline Pl(CadViewerViewModel vm) => vm.Document!.Entities.OfType<CadPolyline>().Single();

    private static string Value(CadViewerViewModel vm, string key) => vm.SelectionGeneralProperties.Single(r => r.Key == key).Value;

    private static void Widths(CadVertex v, double start, double end)
    {
        v.StartWidth.ShouldBe(start, 1e-9);
        v.EndWidth.ShouldBe(end, 1e-9);
    }

    [Fact]
    public void Redci_sirine_postoje_za_jednu_polilineju_a_ne_za_ostale_objekte()
    {
        var one = Open(Variable());
        var keys = one.SelectionGeneralProperties.Select(r => r.Key).ToList();
        keys.ShouldContain("PLW");
        keys.ShouldContain("PLW_START");
        keys.ShouldContain("PLW_END");
        keys.ShouldContain("PLW_SEG");
        keys.ShouldContain("PLW_SEGSTART");
        keys.ShouldContain("PLW_SEGEND");

        var line = Open(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        line.SelectionGeneralProperties.Any(r => r.Key.StartsWith("PLW", StringComparison.Ordinal)).ShouldBeFalse();

        var mixed = Open(Variable(), new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        mixed.SelectionGeneralProperties.Any(r => r.Key.StartsWith("PLW", StringComparison.Ordinal)).ShouldBeFalse();
    }

    [Fact]
    public void Prikaz_pokazuje_pocetnu_zavrsnu_i_promjenjivu_sirinu()
    {
        var vm = Open(Variable());

        Value(vm, "PLW").ShouldBe(string.Empty); // promjenjiva: nije jedna vrijednost
        Value(vm, "PLW_START").ShouldBe("2");
        Value(vm, "PLW_END").ShouldBe("8"); // završna širina zadnjeg segmenta
        Value(vm, "PLW_SEG").ShouldBe("1");
        Value(vm, "PLW_SEGSTART").ShouldBe("2");
        Value(vm, "PLW_SEGEND").ShouldBe("4");
    }

    [Fact]
    public void Konstantna_sirina_postavlja_sve_segmente_cuva_bulge_i_je_undoljiva()
    {
        var vm = Open(Variable());

        vm.SetSelectionGeneralProperty("PLW", "3").ShouldBeNull();

        var p = Pl(vm);
        Widths(p.Vertices[0], 3, 3);
        Widths(p.Vertices[1], 3, 3);
        p.Vertices[1].Bulge.ShouldBe(0.5, 1e-12);
        p.Closed.ShouldBeFalse();
        Value(vm, "PLW").ShouldBe("3");

        vm.Document!.Undo();
        Widths(Pl(vm).Vertices[0], 2, 4);
        Widths(Pl(vm).Vertices[1], 6, 8);

        vm.Document!.Redo();
        Widths(Pl(vm).Vertices[1], 3, 3);
    }

    [Fact]
    public void Pocetna_i_zavrsna_mijenjaju_samo_krajeve_polilinije()
    {
        var vm = Open(Variable());

        vm.SetSelectionGeneralProperty("PLW_START", "10").ShouldBeNull();
        vm.SetSelectionGeneralProperty("PLW_END", "1").ShouldBeNull();

        var p = Pl(vm);
        Widths(p.Vertices[0], 10, 4);
        Widths(p.Vertices[1], 6, 1);
        p.Vertices[1].Bulge.ShouldBe(0.5, 1e-12);
    }

    [Fact]
    public void Sirina_pojedinog_segmenta_ne_svodi_promjenjivu_sirinu_na_jednu_vrijednost()
    {
        var vm = Open(Variable());

        vm.SetSelectionGeneralProperty("PLW_SEG", "2").ShouldBeNull();
        Value(vm, "PLW_SEGSTART").ShouldBe("6");
        vm.SetSelectionGeneralProperty("PLW_SEGSTART", "5").ShouldBeNull();
        vm.SetSelectionGeneralProperty("PLW_SEGEND", "9").ShouldBeNull();

        var p = Pl(vm);
        Widths(p.Vertices[0], 2, 4);
        Widths(p.Vertices[1], 5, 9);
        Value(vm, "PLW").ShouldBe(string.Empty);
    }

    [Fact]
    public void Zatvorena_polilinija_zadrzava_zatvorenost_i_ima_sirinu_na_zatvarajucem_segmentu()
    {
        var closed = new CadPolyline(
            0,
            "0",
            [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 100, 0)],
            true);
        var vm = Open(closed);

        vm.SetSelectionGeneralProperty("PLW_SEG", "3").ShouldBeNull(); // zatvarajući segment (zadnji vrh -> prvi)
        vm.SetSelectionGeneralProperty("PLW_SEGSTART", "4").ShouldBeNull();
        vm.SetSelectionGeneralProperty("PLW_SEGEND", "6").ShouldBeNull();

        var p = Pl(vm);
        p.Closed.ShouldBeTrue();
        Widths(p.Vertices[2], 4, 6);
        Widths(p.Vertices[0], 0, 0);
    }

    [Fact]
    public void Neispravna_sirina_se_odbija_bez_promjene_i_bez_koraka_undo()
    {
        var vm = Open(Variable());
        var revision = vm.Document!.Revision;

        vm.SetSelectionGeneralProperty("PLW", "-1").ShouldNotBeNull();
        vm.SetSelectionGeneralProperty("PLW", "abc").ShouldNotBeNull();
        vm.SetSelectionGeneralProperty("PLW_SEG", "0").ShouldNotBeNull();

        vm.Document.Revision.ShouldBe(revision);
        Widths(Pl(vm).Vertices[0], 2, 4);
    }

    [Fact]
    public void Ista_vrijednost_ne_stvara_korak_undo()
    {
        var vm = Open(Variable());
        var revision = vm.Document!.Revision;

        vm.SetSelectionGeneralProperty("PLW_START", "2").ShouldBeNull();

        vm.Document.Revision.ShouldBe(revision);
    }

    [Fact]
    public void Zarez_kao_decimalni_separator_je_dopusten()
    {
        var vm = Open(Variable());

        vm.SetSelectionGeneralProperty("PLW", "2,5").ShouldBeNull();

        Widths(Pl(vm).Vertices[0], 2.5, 2.5);
    }

    [Fact]
    public void Uredene_sirine_prezive_dxf_zapis_i_citanje()
    {
        var vm = Open(Variable());
        vm.SetSelectionGeneralProperty("PLW_SEG", "2").ShouldBeNull();
        vm.SetSelectionGeneralProperty("PLW_SEGEND", "9").ShouldBeNull();
        vm.SetSelectionGeneralProperty("PLW_START", "7").ShouldBeNull();
        var path = Path.Combine(Path.GetTempPath(), "inostvor-plw-" + Guid.NewGuid().ToString("N") + ".dxf");
        try
        {
            var written = CadDxfWriter.Write(vm.Document!, path, acknowledgeUnsupported: true);
            written.Success.ShouldBeTrue(written.Error);
            var read = CadDxfReader.Read(path);
            read.Success.ShouldBeTrue(read.Error);

            var back = read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
            Widths(back.Vertices[0], 7, 4);
            Widths(back.Vertices[1], 6, 9);
            back.Vertices[1].Bulge.ShouldBe(0.5, 1e-9);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
