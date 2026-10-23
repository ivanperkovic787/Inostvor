using System.Security.Cryptography;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>C1 izrez 2: CAD pregledac — ucitavanje (uspjeh/greska), obavijest o nepodrzanom, odabir, stvarni crtez.</summary>
public sealed class CadViewerViewModelTests(ITestOutputHelper output)
{
    private sealed class FakeLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Vm(CadDocument doc) => new(new FakeLoader(_ => new CadLoadResult(doc, null)));

    private static CadDocument TwoLines()
    {
        var doc = new CadDocument("x.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 50), new CadPoint(100, 50)));
        return doc;
    }

    [Fact]
    public void Open_Uspjeh_PostavljaDokumentIScenu_BezGreske()
    {
        var vm = Vm(TwoLines());

        vm.Open("x.dxf");

        vm.HasDocument.ShouldBeTrue();
        vm.HasError.ShouldBeFalse();
        vm.Viewport.Scene.Contours.Count.ShouldBe(2);
        vm.HudName.ShouldBe("x.dxf");
        vm.HasUnsupportedNotice.ShouldBeFalse();
    }

    [Fact]
    public void Open_Greska_JasnaPorukaIPraznaScena_BezIznimke()
    {
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(null, "R12 DXF nije podrzan.")));
        vm.Open("a.dxf");

        vm.HasError.ShouldBeTrue();
        vm.Error.ShouldBe("R12 DXF nije podrzan.");
        vm.HasDocument.ShouldBeFalse();
        vm.Viewport.Scene.Contours.Count.ShouldBe(0);
    }

    [Fact]
    public void Open_IznimkaLoadera_PostajeGreska_ASceneJePrazna()
    {
        var vm = new CadViewerViewModel(new FakeLoader(_ => throw new IOException("zakljucano")));
        vm.Open("a.dxf");

        vm.HasError.ShouldBeTrue();
        vm.Error!.ShouldContain("zakljucano");
        vm.Viewport.Scene.Contours.Count.ShouldBe(0);
    }

    [Fact]
    public void Open_NakonGreske_BrisePrethodniDokument()
    {
        var fail = false;
        var vm = new CadViewerViewModel(new FakeLoader(_ => fail ? new CadLoadResult(null, "greska") : new CadLoadResult(TwoLines(), null)));
        vm.Open("a.dxf");
        vm.HasDocument.ShouldBeTrue();

        fail = true;
        vm.Open("b.dxf");

        vm.HasDocument.ShouldBeFalse();
        vm.Viewport.Scene.Contours.Count.ShouldBe(0);
        vm.HasUnsupportedNotice.ShouldBeFalse();
    }

    [Fact]
    public void Nepodrzani_SeUvijekNavode_TipIBroj()
    {
        var doc = TwoLines();
        for (var i = 0; i < 14; i++)
        {
            doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", i.ToString("X", System.Globalization.CultureInfo.InvariantCulture), "nije modeliran"));
        }

        doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", "0", null, "nije modeliran"));
        var vm = Vm(doc);

        vm.Open("x.dxf");

        vm.HasUnsupportedNotice.ShouldBeTrue();
        vm.UnsupportedNotice.ShouldContain("NIJE prikazano");
        vm.UnsupportedNotice.ShouldContain("REGION × 14");
        vm.UnsupportedNotice.ShouldContain("SPLINE × 1");
    }

    [Fact]
    public void Klik_OdabireNajblizi_CtrlKlikPrebacuje_KlikUPrazno_Ponistava()
    {
        var vm = Vm(TwoLines());
        vm.Open("x.dxf");
        // Stvarna velicina platna: bez nje je kamera 1x1 px (mjerilo ~0,01 px/mm), a tolerancija odabira (6 px) ogromna.
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        var ids = vm.Document!.Entities.Select(e => e.Id).ToArray();

        vm.PointerPressed(new Point2(50, 0.1)).ShouldBeTrue();
        vm.SelectedIds.ShouldBe(new[] { ids[0] });
        vm.Viewport.Scene.SelectedContourIds.ShouldBe(new[] { ids[0] });
        vm.SelectionText.ShouldContain("LINE");

        vm.PointerPressed(new Point2(50, 50), ctrl: true);
        vm.SelectedIds.OrderBy(x => x).ShouldBe(ids.OrderBy(x => x));
        vm.SelectionText.ShouldBe("Odabrano: 2");

        vm.PointerPressed(new Point2(50, 0), ctrl: true); // prebaci: ukloni prvu
        vm.SelectedIds.ShouldBe(new[] { ids[1] });

        vm.PointerPressed(new Point2(500, 500), ctrl: true); // Ctrl u prazno ne dira odabir
        vm.SelectedIds.ShouldBe(new[] { ids[1] });

        vm.PointerPressed(new Point2(500, 500)); // obicni klik u prazno ponistava
        vm.SelectedCount.ShouldBe(0);
        vm.Viewport.Scene.SelectedContourIds.Count.ShouldBe(0);
    }

    [Fact]
    public void ShiftKlik_OdabireCijeluKontura_ShiftCtrlPrebacujeCijeliLanac()
    {
        var doc = new CadDocument();
        var a = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        var b = doc.Add(new CadLine(0, "0", new CadPoint(100, 0), new CadPoint(100, 100)));
        var c = doc.Add(new CadLine(0, "0", new CadPoint(100, 100), new CadPoint(0, 0)));
        var other = doc.Add(new CadLine(0, "0", new CadPoint(300, 0), new CadPoint(400, 0)));
        var vm = Vm(doc);
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();

        vm.PointerPressed(new Point2(50, 0), ctrl: false, shift: true).ShouldBeTrue();
        vm.SelectedIds.OrderBy(x => x).ShouldBe(new[] { a.Id, b.Id, c.Id });
        vm.SelectionText.ShouldBe("Odabrano: 3");

        // Obican klik na drugi entitet i dalje bira SAMO jedan.
        vm.PointerPressed(new Point2(350, 0));
        vm.SelectedIds.ShouldBe(new[] { other.Id });

        // Shift+Ctrl dodaje cijeli lanac postojecem odabiru ...
        vm.PointerPressed(new Point2(50, 0), ctrl: true, shift: true);
        vm.SelectedIds.OrderBy(x => x).ShouldBe(new[] { a.Id, b.Id, c.Id, other.Id });

        // ... a ponovljen ga uklanja cijelog.
        vm.PointerPressed(new Point2(50, 0), ctrl: true, shift: true);
        vm.SelectedIds.ShouldBe(new[] { other.Id });
    }

    [Fact]
    public void ZakljucaniSloj_SeCrta_AliSeNeOdabire()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("LOCKED", Locked: true));
        doc.Add(new CadLine(0, "LOCKED", new CadPoint(0, 0), new CadPoint(100, 0)));
        var vm = Vm(doc);
        vm.Open("x.dxf");

        vm.Viewport.Scene.Contours.Count.ShouldBe(1);
        vm.PointerPressed(new Point2(50, 0));

        vm.SelectedCount.ShouldBe(0);
    }

    [Fact]
    public void Delete_UCadPregledu_NemaUcinka_NaDokument()
    {
        var vm = Vm(TwoLines());
        vm.Open("x.dxf");
        vm.PointerPressed(new Point2(50, 0));

        vm.DeleteRequested();

        vm.Document!.Entities.Count.ShouldBe(2);
        vm.Document.IsDirty.ShouldBeTrue("dokument je izgradjen Add-om u testu; vazno je da Delete nista ne brise");
    }

    [Fact]
    public void Close_PraznisceNuIStanje()
    {
        var vm = Vm(TwoLines());
        vm.Open("x.dxf");
        vm.PointerPressed(new Point2(50, 0));

        vm.Close();

        vm.HasDocument.ShouldBeFalse();
        vm.SelectedCount.ShouldBe(0);
        vm.Viewport.Scene.Contours.Count.ShouldBe(0);
        vm.HasHud.ShouldBeFalse();
    }

    [Fact]
    public void StvarniCrtez_Lubanja_Prikazan_14Regiona_Navedeno_IzvorNetaknut()
    {
        var path = FindLubanja();
        var before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        var vm = new CadViewerViewModel(new DxfCadDocumentLoader());

        var sw = System.Diagnostics.Stopwatch.StartNew();
        vm.Open(path);
        sw.Stop();

        vm.HasError.ShouldBeFalse(vm.Error);
        vm.HasDocument.ShouldBeTrue();
        vm.UnsupportedNotice.ShouldContain("REGION × 14");

        var doc = vm.Document!;
        var build = vm.LastBuild!;
        output.WriteLine($"LUBANJA: otvaranje+scena {sw.ElapsedMilliseconds} ms; entiteta {doc.Entities.Count}; nacrtano {build.DrawnEntities}; preskoceno {build.SkippedDegenerate}; elipsa preko granice {build.EllipsesOverCap}");
        output.WriteLine("Obavijest: " + vm.UnsupportedNotice);
        output.WriteLine("Upozorenja: " + vm.WarningsText);

        build.DrawnEntities.ShouldBe(doc.Entities.Count - build.SkippedDegenerate);
        build.EllipsesOverCap.ShouldBe(0);
        doc.Entities.OfType<CadEllipse>().Count().ShouldBe(8);
        vm.Viewport.Scene.Contours.Count.ShouldBe(build.DrawnEntities);

        // Odabir na stvarnom crtezu: klik na tocku jedne linije/luka.
        var first = doc.Entities[0];
        var b = first.Bounds;
        vm.Fit();
        vm.PointerPressed(new Point2((b.MinX + b.MaxX) / 2.0, (b.MinY + b.MaxY) / 2.0));

        var after = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        after.ShouldBe(before, "izvorna DXF datoteka se NIKAD ne mijenja");
        doc.SourcePath.ShouldBe(path);
    }

    private static string FindLubanja()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", "ByVendor", "LUBANJA_sub_200x190.dxf");
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronadjen iznad " + AppContext.BaseDirectory);
    }
}
