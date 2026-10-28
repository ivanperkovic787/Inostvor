using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Gornja traka CAD-a: aktivni sloj te alati DIST / AREA / LIST nad viewmodelom. Sve je samo prikaz: ne mijenja dokument, reviziju, stanje
/// „izmijenjeno", povijest ni odabir. LIST koristi isti tekst kao donja traka (E2).
/// </summary>
public sealed class CadInquiryViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    /// <summary>Dužina (0,0)-(30,40), kružnica c(100,100) r10, luk c(200,0) r10 0°→90°, otvorena polilinija (300,0)-(340,0), zatvoreni kvadrat 10×10 na (500,0).</summary>
    private static CadDocument Doc(CadDrawingUnits? units = CadDrawingUnits.Centimeters)
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("CUT", Locked: true));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 40)));
        doc.Add(new CadCircle(0, "0", new CadPoint(100, 100), 10));
        doc.Add(new CadArc(0, "0", new CadPoint(200, 0), 10, 0, 90));
        doc.Add(new CadPolyline(0, "0", [new CadVertex(300, 0, 0), new CadVertex(340, 0, 0)], false));
        doc.Add(new CadPolyline(0, "0", [new CadVertex(500, 0, 0), new CadVertex(510, 0, 0), new CadVertex(510, 10, 0), new CadVertex(500, 10, 0)], true));
        if (units is { } u)
        {
            doc.SetSourceUnits(u, null, u == CadDrawingUnits.Other ? 7 : null);
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.IsOsnapOn = false; // osnap ima vlastite testove; ovdje klik znači točno zadanu točku
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Click(CadViewerViewModel vm, Point2 at, bool ctrl = false)
    {
        vm.PointerPressed(at, ctrl, false);
        vm.PointerReleased(at);
    }

    private static readonly Point2 OnLine = new(15, 20);
    private static readonly Point2 OnCircle = new(110, 100);
    private static readonly Point2 OnArc = new(200 + (10 * Math.Cos(Math.PI / 4)), 10 * Math.Sin(Math.PI / 4));
    private static readonly Point2 OnOpenPolyline = new(320, 0);
    private static readonly Point2 OnClosedPolyline = new(505, 0);

    private static readonly string[] ExpectedLayerNames = ["0", "CUT"];

    // ---- sloj ----

    [Fact]
    public void Slojevi_PopisIzDokumenta_ZadaniJeNulti_OznakeIzModela()
    {
        var vm = Open(Doc());

        vm.HasLayers.ShouldBeTrue();
        vm.Layers.Select(l => l.Name).ShouldBe(ExpectedLayerNames);
        vm.Layers.Single(l => l.Name == "CUT").Display.ShouldBe("CUT (zaključan)");
        vm.Layers.Single(l => l.Name == "0").Display.ShouldBe("0");
        vm.ActiveLayerName.ShouldBe("0");
    }

    [Fact]
    public void Slojevi_PromjenaAktivnog_NeDiraDokument()
    {
        var doc = Doc();
        var vm = Open(doc);
        var revision = doc.Revision;
        var raised = new List<string>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? string.Empty);

        vm.ActiveLayerName = "CUT";

        vm.ActiveLayerName.ShouldBe("CUT");
        raised.ShouldContain(nameof(CadViewerViewModel.ActiveLayerName));
        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
    }

    [Fact]
    public void Slojevi_NullPrazanINepoznat_Ignoriraju_SeBezPromjene()
    {
        var vm = Open(Doc());
        vm.ActiveLayerName = "CUT";

        vm.ActiveLayerName = null;
        vm.ActiveLayerName = string.Empty;
        vm.ActiveLayerName = "NEPOSTOJI";

        vm.ActiveLayerName.ShouldBe("CUT");
    }

    [Fact]
    public void Slojevi_ZatvaranjeDokumenta_BrisePopisIAktivni()
    {
        var vm = Open(Doc());

        vm.Close();

        vm.HasLayers.ShouldBeFalse();
        vm.Layers.ShouldBeEmpty();
        vm.ActiveLayerName.ShouldBeNull();
    }

    // ---- LIST ----

    [Fact]
    public void List_BezOdabira_NeutralnaPoruka()
    {
        var vm = Open(Doc());

        vm.ListSelected();

        vm.InquiryText.ShouldBe("LIST: nema odabranog entiteta.");
    }

    [Fact]
    public void List_Duzina_IstiTekstKaoDonjaTraka()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);

        vm.ListSelected();

        vm.InquiryText.ShouldBe("LIST: " + vm.SelectionText + " · " + vm.SelectionDetailsText);
        vm.InquiryText.ShouldStartWith("LIST: LINE #");
        vm.InquiryText.ShouldContain("od (0, 0) do (30, 40) · duljina 50 cm");
    }

    [Fact]
    public void List_Kruznica()
    {
        var vm = Open(Doc());
        Click(vm, OnCircle);

        vm.ListSelected();

        vm.InquiryText.ShouldContain("CIRCLE #");
        vm.InquiryText.ShouldContain("središte (100, 100) · polumjer 10 cm");
    }

    [Fact]
    public void List_Luk_KutoviUStupnjevima()
    {
        var vm = Open(Doc());
        Click(vm, OnArc);

        vm.ListSelected();

        vm.InquiryText.ShouldContain("ARC #");
        vm.InquiryText.ShouldContain("kut 0° → 90° · raspon 90°");
    }

    [Fact]
    public void List_NepodrzaniTip_ZadrzavaPostojecePonasanje_BezSvojstava()
    {
        var vm = Open(Doc());
        Click(vm, OnOpenPolyline);

        vm.ListSelected();

        vm.InquiryText.ShouldContain("LWPOLYLINE #");
        vm.InquiryText.ShouldContain("svojstva za ovaj tip još nisu podržana");
    }

    [Fact]
    public void List_ViseOdabranih_TraziJedan()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);
        Click(vm, OnCircle, ctrl: true);

        vm.ListSelected();

        vm.InquiryText.ShouldBe("LIST: odabrano je 2 entiteta; odaberite jedan.");
    }

    [Fact]
    public void List_PromjenaOdabira_OsvjezavaRezultat_EscGasi()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);
        vm.ListSelected();
        vm.HasInquiryText.ShouldBeTrue();

        Click(vm, OnCircle); // LIST je aktivan: rezultat prati novi odabir, ne ostaje zastarjel

        vm.InquiryText.ShouldStartWith("LIST: CIRCLE");

        vm.CancelGesture();

        vm.InquiryText.ShouldBeEmpty();
    }

    // ---- AREA ----

    [Fact]
    public void Area_Kruznica_UJedinicamaCrteza()
    {
        var vm = Open(Doc(CadDrawingUnits.Inches));
        Click(vm, OnCircle);

        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: 314.159 in² (CIRCLE #");
    }

    [Fact]
    public void Area_NedeklariraneJedinice_NoseOznakuJed()
    {
        var vm = Open(Doc(CadDrawingUnits.Unitless));
        Click(vm, OnCircle);

        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: 314.159 jed.² (CIRCLE #");
    }

    [Fact]
    public void Area_ZatvorenaPolilinija()
    {
        var vm = Open(Doc());
        Click(vm, OnClosedPolyline);

        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: 100 cm² (LWPOLYLINE #");
    }

    [Fact]
    public void Area_OtvoreniObris_Odbijen()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);

        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: nije moguće — otvoreni obris nema površinu (LINE #");
    }

    [Fact]
    public void Area_BezOdabira_NeutralnaPoruka()
    {
        var vm = Open(Doc());

        vm.AreaSelected();

        vm.InquiryText.ShouldBe("AREA: nema odabranog entiteta.");
    }

    [Fact]
    public void Area_KruzniceIPolilinija_NisuJednaKontura()
    {
        var vm = Open(Doc());
        Click(vm, OnCircle);
        Click(vm, OnClosedPolyline, ctrl: true);

        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: nije moguće");
    }

    private static CadViewerViewModel OpenChain(params CadEntity[] entities)
    {
        var doc = new CadDocument("c.dxf");
        doc.SetSourceUnits(CadDrawingUnits.Millimeters, null, null);
        foreach (var e in entities)
        {
            doc.Add(e);
        }

        doc.MarkSaved(doc.Revision);
        return Open(doc);
    }

    private static void ShiftClick(CadViewerViewModel vm, Point2 at)
    {
        vm.PointerPressed(at, false, true);
        vm.PointerReleased(at);
    }

    [Fact]
    public void Area_ShiftKlikKonturaOdCetiriDuzine_Povrsina()
    {
        var vm = OpenChain(
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
            new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(0, 10)),
            new CadLine(0, "0", new CadPoint(0, 10), new CadPoint(0, 0)));

        ShiftClick(vm, new Point2(5, 0));
        vm.AreaSelected();

        vm.InquiryText.ShouldBe("AREA: 100 mm² (kontura od 4 entiteta)");
    }

    [Fact]
    public void Area_PoluKrugLukIDuzina_PiRKvadratPoDva()
    {
        var vm = OpenChain(
            new CadArc(0, "0", new CadPoint(0, 0), 10, 0, 180),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(-10, 0))); // suprotan smjer od luka na kraju

        ShiftClick(vm, new Point2(0, 0));
        vm.AreaSelected();

        vm.InquiryText.ShouldBe("AREA: 157.08 mm² (kontura od 2 entiteta)");
    }

    [Fact]
    public void Area_OtvorenLanac_JasnoOdbija()
    {
        var vm = OpenChain(
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)));

        ShiftClick(vm, new Point2(5, 0));
        vm.AreaSelected();

        vm.InquiryText.ShouldStartWith("AREA: nije moguće — lanac ima otvoren kraj na (");
    }

    [Fact]
    public void Area_ShiftKlikNaGranatojMrezi_NajmanjaPetlja()
    {
        // Kvadrat 10×10 podijeljen srednjom dužinom x=5: pet dužina, dva T-čvora (grananje).
        var vm = OpenChain(
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(5, 0)),
            new CadLine(0, "0", new CadPoint(5, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
            new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(5, 10)),
            new CadLine(0, "0", new CadPoint(5, 10), new CadPoint(0, 10)),
            new CadLine(0, "0", new CadPoint(0, 10), new CadPoint(0, 0)),
            new CadLine(0, "0", new CadPoint(5, 0), new CadPoint(5, 10)));

        vm.AreaSelected();
        ShiftClick(vm, new Point2(0, 5)); // lijeva stranica: manji (lijevi) pravokutnik 5×10

        vm.IsAreaActive.ShouldBeTrue();
        vm.InquiryText.ShouldStartWith("AREA: 50 mm² (najmanja petlja kroz #");
        vm.InquiryText.ShouldEndWith(", 4 entiteta)");
    }

    [Fact]
    public void Area_EscGasiNaredbu()
    {
        var vm = OpenChain(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        vm.AreaSelected();
        vm.IsAreaActive.ShouldBeTrue();

        vm.CancelGesture();

        vm.IsAreaActive.ShouldBeFalse();
    }

    [Fact]
    public void Area_ShiftKlikKonturaSRazmakom_PremostavaRazmak()
    {
        // Razmak 0.1 između dužina (veći od 0.05 lanca, manji od tolerancije petlje).
        var vm = OpenChain(
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0.1), new CadPoint(10, 10)),
            new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(0, 10)),
            new CadLine(0, "0", new CadPoint(0, 10), new CadPoint(0, 0)));

        vm.AreaSelected();
        ShiftClick(vm, new Point2(0, 5));

        vm.InquiryText.ShouldStartWith("AREA: 100 mm² (najmanja petlja kroz #");
        vm.InquiryText.ShouldEndWith(", 4 entiteta, premošćeno razmaka: 1, najveći 0.1)");
    }

    [Fact]
    public void Area_Aktivna_ObicanKlikNaZatvoreniEntitet_OdmahDajePovrsinu()
    {
        var vm = Open(Doc());
        vm.AreaSelected();

        Click(vm, OnClosedPolyline);

        vm.InquiryText.ShouldStartWith("AREA: 100 cm² (");
    }

    [Fact]
    public void List_Aktivan_KlikNaEntitet_OdmahIspisujeDetalje_EscGasi()
    {
        var vm = Open(Doc());
        vm.ListSelected();
        vm.IsListActive.ShouldBeTrue();

        Click(vm, OnClosedPolyline);
        vm.InquiryText.ShouldStartWith("LIST: LWPOLYLINE");

        vm.AreaSelected();
        vm.IsListActive.ShouldBeFalse(); // druga naredba gasi LIST
        vm.ListSelected();
        vm.CancelGesture();
        vm.IsListActive.ShouldBeFalse();
    }

    // ---- DIST ----

    [Fact]
    public void Dist_DvaKlikaDajuUdaljenostUJedinicamaCrteza()
    {
        var vm = Open(Doc());

        vm.ToggleDistance();
        vm.IsDistanceActive.ShouldBeTrue();
        vm.InquiryText.ShouldContain("prvu točku");

        vm.PointerPressed(new Point2(0, 0)).ShouldBeTrue();
        vm.InquiryText.ShouldContain("drugu točku");
        vm.PointerPressed(new Point2(3, 4)).ShouldBeTrue();

        vm.InquiryText.ShouldBe("DIST: 5 cm (ΔX 3, ΔY 4)");
        vm.IsDistanceActive.ShouldBeTrue();   // alat ostaje za sljedeće mjerenje
    }

    [Fact]
    public void Dist_KlikoviNeOdabiruNiMijenjajuDokument()
    {
        var doc = Doc();
        var vm = Open(doc);
        var revision = doc.Revision;
        vm.ToggleDistance();

        vm.PointerPressed(OnLine);
        vm.PointerReleased(OnLine);
        vm.PointerPressed(OnCircle);
        vm.PointerReleased(OnCircle);

        vm.SelectedIds.ShouldBeEmpty();
        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Dist_NedeklariraneJedinice_NoseOznakuJed()
    {
        var vm = Open(Doc(CadDrawingUnits.Unitless));
        vm.ToggleDistance();

        vm.PointerPressed(new Point2(0, 0));
        vm.PointerPressed(new Point2(3, 4));

        vm.InquiryText.ShouldBe("DIST: 5 jed. (ΔX 3, ΔY 4)");
    }

    [Fact]
    public void Dist_EscPrekida_AIzlazakIzAlataVracaOdabir()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();
        vm.PointerPressed(new Point2(0, 0));

        vm.CancelGesture().ShouldBeTrue();

        vm.IsDistanceActive.ShouldBeFalse();
        vm.InquiryText.ShouldBeEmpty();
        vm.CancelGesture().ShouldBeFalse();    // bez geste i alata Esc ne radi ništa
        Click(vm, OnLine);                     // odabir opet radi
        vm.SelectedCount.ShouldBe(1);
    }

    [Fact]
    public void Dist_PonovniKlikNaGumbIskljucujeAlat()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();

        vm.ToggleDistance();

        vm.IsDistanceActive.ShouldBeFalse();
        vm.InquiryText.ShouldBeEmpty();
    }

    [Fact]
    public void Dist_ZiviPrikazNakonPrveTocke_SamoTekst()
    {
        var vm = Open(Doc(units: null));
        vm.ToggleDistance();
        vm.PointerPressed(new Point2(0, 0));

        vm.PointerHovered(new Point2(3, 4));

        vm.InquiryText.ShouldBe("DIST: 5 mm (ΔX 3, ΔY 4) — kliknite drugu točku");
    }

    [Fact]
    public void Dist_NekonacneTocke_Ignoriraju_Se()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();

        vm.PointerPressed(new Point2(double.NaN, 1));
        vm.PointerPressed(new Point2(0, 0));
        vm.PointerPressed(new Point2(3, double.PositiveInfinity));
        vm.PointerPressed(new Point2(3, 4));

        vm.InquiryText.ShouldBe("DIST: 5 cm (ΔX 3, ΔY 4)");
    }

    // ---- općenito ----

    [Fact]
    public void Upiti_ZatvaranjeIliNovoOtvaranje_BrisuRezultatIAlat()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();
        vm.PointerPressed(new Point2(0, 0));

        vm.Close();

        vm.IsDistanceActive.ShouldBeFalse();
        vm.InquiryText.ShouldBeEmpty();
    }

    [Fact]
    public void Upiti_BezDokumenta_NeRadeNista()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x")));

        vm.ToggleDistance();
        vm.ListSelected();
        vm.AreaSelected();

        vm.CanInquire.ShouldBeFalse();
        vm.IsDistanceActive.ShouldBeFalse();
        vm.InquiryText.ShouldBeEmpty();
    }

    [Fact]
    public void Upiti_SamoPrikaz_NeDirajuDokumentNiPovijest()
    {
        var doc = Doc();
        var vm = Open(doc);
        var revision = doc.Revision;
        Click(vm, OnCircle);

        vm.ListSelected();
        vm.AreaSelected();
        vm.ActiveLayerName = "CUT";

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
        vm.SelectedCount.ShouldBe(1);
    }
}
