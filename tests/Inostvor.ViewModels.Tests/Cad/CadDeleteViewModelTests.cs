using System.Security.Cryptography;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Brisanje odabranih entiteta u CAD pregledu (prva funkcionalnost uredjivanja): snimka odabranih Id-eva, svi odabrani se uklanjaju
/// jednom naredbom, neodabrani ostaju, scena/footprint/upozorenja/odabir se uskladjuju s modelom, dokument je izmijenjen, izvor
/// ostaje netaknut. NEMA Undo-a ni upita pri zatvaranju (rizik gubitka nespremljenih izmjena je poznat i izvan opsega).
/// </summary>
public sealed class CadDeleteViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-caddel-" + Guid.NewGuid().ToString("N"));

    public CadDeleteViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    /// <summary>Preostale y-koordinate dužina nakon brisanja dužina y=10 i y=30 iz pet dužina (0, 10, 20, 30, 40).</summary>
    private static readonly double[] RemainingYs = [0.0, 20.0, 40.0];

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private sealed class FakePicker : IFileSaveService
    {
        public string? Next { get; set; }

        public Func<Task>? OnPick { get; set; }

        public Task<string?> SaveTextAsync(string suggestedFileName, string extension, string content) => throw new NotSupportedException();

        public async Task<string?> PickSavePathAsync(string suggestedFileName, string extension)
        {
            if (OnPick is not null)
            {
                await OnPick().ConfigureAwait(true);
            }

            return Next;
        }
    }

    private sealed class FakeMessages : IMessageService
    {
        public bool ConfirmAnswer { get; set; } = true;

        public List<string> Confirms { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Confirms.Add(title + "|" + message);
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowAsync(string title, string message) => Task.CompletedTask;

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string title, string message) => throw new NotSupportedException();
    }

    /// <summary>n vodoravnih dužina (0,10i)-(50,10i); dokument je CIST (kao ucitan).</summary>
    private static (CadDocument Doc, int[] Ids) Lines(int n, string? source = null)
    {
        var doc = new CadDocument(source);
        var ids = new int[n];
        for (var i = 0; i < n; i++)
        {
            ids[i] = doc.Add(new CadLine(0, "0", new CadPoint(0, i * 10), new CadPoint(50, i * 10))).Id;
        }

        doc.MarkSaved(doc.Revision);
        return (doc, ids);
    }

    private static CadViewerViewModel OpenVm(
        CadDocument doc, ICadDocumentSaver? saver = null, IFileSaveService? picker = null, IMessageService? messages = null)
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)), saver, picker, messages);
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Click(CadViewerViewModel vm, Point2 at, bool ctrl = false, bool shift = false)
    {
        vm.PointerPressed(at, ctrl, shift);
        vm.PointerReleased(at);
    }

    private static void ClickLine(CadViewerViewModel vm, int index, bool ctrl = false) => Click(vm, new Point2(25, index * 10), ctrl);

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    // ---- 1. jedan entitet ---------------------------------------------------------------------------------------------

    [Fact]
    public void Brisanje_JedanOdabrani_UklanjaTocnoTajEntitet_SusjediNetaknuti()
    {
        var (doc, ids) = Lines(5);
        var vm = OpenVm(doc);

        ClickLine(vm, 2);
        vm.SelectedIds.ShouldBe(new[] { ids[2] });
        vm.DeleteRequested();

        doc.FindEntity(ids[2]).ShouldBeNull();
        doc.Entities.Select(e => e.Id).ShouldBe(new[] { ids[0], ids[1], ids[3], ids[4] }, "neodabrani ostaju s istim Id-ovima i redoslijedom");
    }

    // ---- 2. vise entiteta: Ctrl, lanac, okvir -------------------------------------------------------------------------

    [Fact]
    public void Brisanje_VisestrukiOdabirCtrlKlikom_UklanjaSveOdabrane()
    {
        var (doc, ids) = Lines(6);
        var vm = OpenVm(doc);

        ClickLine(vm, 0);
        ClickLine(vm, 2, ctrl: true);
        ClickLine(vm, 4, ctrl: true);
        vm.SelectedCount.ShouldBe(3);
        vm.DeleteRequested();

        doc.Entities.Select(e => e.Id).ShouldBe(new[] { ids[1], ids[3], ids[5] });
        doc.RemovedEntityCount.ShouldBe(3);
    }

    [Fact]
    public void Brisanje_LanacShiftKlikom_UklanjaCijeluKonturu_DrugiEntitetOstaje()
    {
        var doc = new CadDocument("x.dxf");
        var a = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        var b = doc.Add(new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)));
        var c = doc.Add(new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(0, 0)));
        var d = doc.Add(new CadLine(0, "0", new CadPoint(100, 100), new CadPoint(110, 100)));
        doc.MarkSaved(doc.Revision);
        var vm = OpenVm(doc);

        Click(vm, new Point2(5, 0), shift: true);
        vm.SelectedIds.OrderBy(x => x).ShouldBe(new[] { a.Id, b.Id, c.Id });
        vm.DeleteRequested();

        doc.Entities.Select(e => e.Id).ShouldBe(new[] { d.Id });
    }

    [Fact]
    public void Brisanje_OdabranoPetnaestOkvirom_JednomNaredbomUklanjaSvihPetnaest()
    {
        var (doc, ids) = Lines(15);
        var far1 = doc.Add(new CadLine(0, "0", new CadPoint(200, 0), new CadPoint(210, 0))).Id;
        var far2 = doc.Add(new CadLine(0, "0", new CadPoint(200, 20), new CadPoint(210, 20))).Id;
        doc.MarkSaved(doc.Revision);
        var vm = OpenVm(doc);
        var revision = doc.Revision;

        vm.PointerPressed(new Point2(-5, -5), ctrl: false, shift: false);
        vm.PointerMoved(new Point2(55, 145));
        vm.PointerReleased(new Point2(55, 145));
        vm.SelectedIds.OrderBy(x => x).ShouldBe(ids.OrderBy(x => x));
        vm.SelectedCount.ShouldBe(15);

        vm.DeleteRequested();

        doc.Entities.Select(e => e.Id).ShouldBe(new[] { far1, far2 });
        doc.Revision.ShouldBe(revision + 15, "po jedna revizija za svaki uspjesni Remove");
        doc.RemovedEntityCount.ShouldBe(15);
    }

    // ---- 3. stanje nakon naredbe --------------------------------------------------------------------------------------

    [Fact]
    public void NakonBrisanja_OdabirJeCist_TekstPrazan_ScenaBezOdabranih()
    {
        var (doc, _) = Lines(4);
        var vm = OpenVm(doc);
        ClickLine(vm, 1);
        ClickLine(vm, 3, ctrl: true);
        vm.SelectionText.ShouldNotBeEmpty();

        vm.DeleteRequested();

        vm.SelectedIds.ShouldBeEmpty();
        vm.SelectedCount.ShouldBe(0);
        vm.SelectionText.ShouldBeEmpty();
        vm.Viewport.Scene.SelectedContourIds.ShouldBeEmpty();
    }

    [Fact]
    public void NakonBrisanja_ScenaIFootprintOdgovarajuModelu()
    {
        var (doc, _) = Lines(5);
        var vm = OpenVm(doc);
        vm.HudFootprint.ShouldBe("50 × 40 mm");

        ClickLine(vm, 4); // gornja dužina (y = 40)
        vm.DeleteRequested();

        var fresh = CadSceneBuilder.Build(doc);
        vm.Viewport.Scene.Contours.Count.ShouldBe(doc.Entities.Count);
        vm.Viewport.Scene.Contours.Count.ShouldBe(fresh.Scene.Contours.Count);
        vm.Viewport.Scene.SegmentCount.ShouldBe(fresh.Scene.SegmentCount);
        vm.LastBuild!.DrawnEntities.ShouldBe(fresh.DrawnEntities);
        vm.HudFootprint.ShouldBe("50 × 30 mm");
    }

    [Fact]
    public void NakonBrisanja_DokumentJeIzmijenjen_SpremiKaoDostupno_SpremiBezVezeNe()
    {
        var (doc, _) = Lines(3);
        var vm = OpenVm(doc, new DxfCadDocumentSaver(), new FakePicker(), new FakeMessages());
        vm.IsDirty.ShouldBeFalse();

        ClickLine(vm, 1);
        vm.DeleteRequested();

        vm.IsDirty.ShouldBeTrue();
        doc.IsDirty.ShouldBeTrue();
        vm.CanSaveAs.ShouldBeTrue();
        vm.CanSave.ShouldBeTrue("izmijenjen crtež: Spremi je aktivan i bez vezane datoteke");
    }

    [Fact]
    public void NakonBrisanja_UpozorenjaNemajuOmjerXOdN_PotvrdaOstajeObavezna()
    {
        var (doc, _) = Lines(5);
        doc.RegisterEntityAttributeLoss(["boja"]);
        var vm = OpenVm(doc);
        vm.WarningsText.ShouldContain("zahvaćeno entiteta: 1 od 5");

        ClickLine(vm, 0);
        ClickLine(vm, 1, ctrl: true);
        vm.DeleteRequested();

        vm.WarningsText.ShouldContain("od tada su uklonjena 2 entiteta");
        vm.WarningsText.ShouldNotContain("zahvaćeno entiteta");
        CadExportPolicy.Assess(doc, P("izlaz.dxf")).RequiresAcknowledgement.ShouldBeTrue();
    }

    [Fact]
    public void BrisanjeSvega_PrazanDokument_BezIznimke()
    {
        var (doc, _) = Lines(3);
        var vm = OpenVm(doc);

        vm.SelectAll();
        vm.DeleteRequested();

        doc.Entities.Count.ShouldBe(0);
        vm.Viewport.Scene.Contours.Count.ShouldBe(0);
        vm.HudFootprint.ShouldBeEmpty();
        vm.IsDirty.ShouldBeTrue();
    }

    // ---- 4. prazan i zastarjeli odabir --------------------------------------------------------------------------------

    [Fact]
    public void Brisanje_BezOdabira_NeMijenjaDokumentNiBacaIznimku()
    {
        var (doc, _) = Lines(3);
        var vm = OpenVm(doc);
        var revision = doc.Revision;

        vm.CanDelete.ShouldBeFalse();
        Should.NotThrow(vm.DeleteRequested);

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        doc.Entities.Count.ShouldBe(3);
        doc.RemovedEntityCount.ShouldBe(0);
    }

    [Fact]
    public void Brisanje_BezDokumenta_NeBacaIznimku()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x")));

        vm.CanDelete.ShouldBeFalse();
        Should.NotThrow(vm.DeleteRequested);
    }

    [Fact]
    public void Brisanje_ZastarjeliOdabir_BrisePreostaleOdabrane_NikadDrugiEntitet()
    {
        var (doc, ids) = Lines(4);
        var vm = OpenVm(doc);
        ClickLine(vm, 0);
        ClickLine(vm, 1, ctrl: true);

        doc.Remove(ids[0]).ShouldBeTrue(); // izvan VM-a: odabrani Id vise ne postoji

        Should.NotThrow(vm.DeleteRequested);

        doc.Entities.Select(e => e.Id).ShouldBe(new[] { ids[2], ids[3] }, "obrisan je samo preostali odabrani; neodabrani netaknuti");
        vm.SelectedIds.ShouldBeEmpty();
    }

    // ---- 5. blokade ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Brisanje_TijekomUcitavanja_JeBlokirano()
    {
        var (doc, ids) = Lines(3);
        var (doc2, _) = Lines(2);
        using var gate = new ManualResetEventSlim(false);
        var vm = new CadViewerViewModel(new FuncLoader(path =>
        {
            if (path == "b.dxf")
            {
                gate.Wait(TimeSpan.FromSeconds(20)).ShouldBeTrue("vrata nisu otvorena");
                return new CadLoadResult(doc2, null);
            }

            return new CadLoadResult(doc, null);
        }));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        ClickLine(vm, 1);

        var loading = vm.OpenAsync("b.dxf");
        try
        {
            vm.IsLoading.ShouldBeTrue();
            vm.CanDelete.ShouldBeFalse();
            vm.DeleteRequested();
            doc.Entities.Count.ShouldBe(3);
            doc.FindEntity(ids[1]).ShouldNotBeNull();
        }
        finally
        {
            gate.Set();
            await loading;
        }
    }

    [Fact]
    public async Task Brisanje_TijekomSpremanja_JeBlokirano()
    {
        var (doc, ids) = Lines(3);
        var picker = new FakePicker();
        var vm = OpenVm(doc, new DxfCadDocumentSaver(), picker, new FakeMessages());
        ClickLine(vm, 1);
        bool canDeleteDuring = true;
        int countDuring = -1;
        picker.OnPick = () =>
        {
            canDeleteDuring = vm.CanDelete;
            vm.DeleteRequested();
            countDuring = doc.Entities.Count;
            return Task.CompletedTask;
        };

        (await vm.SaveAsAsync()).ShouldBeFalse("picker vraca null");

        canDeleteDuring.ShouldBeFalse();
        countDuring.ShouldBe(3);
        doc.FindEntity(ids[1]).ShouldNotBeNull();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Brisanje_TijekomGeste_JeBlokirano_TekPoOtpustanjuDopusteno()
    {
        var (doc, ids) = Lines(3);
        var vm = OpenVm(doc);

        vm.PointerPressed(new Point2(25, 10), ctrl: false, shift: false); // klik primijenjen pri pritisku, tipka jos pritisnuta
        vm.SelectedIds.ShouldBe(new[] { ids[1] });
        vm.CanDelete.ShouldBeFalse();
        vm.DeleteRequested();
        doc.Entities.Count.ShouldBe(3);

        vm.PointerReleased(new Point2(25, 10));
        vm.CanDelete.ShouldBeTrue();
        vm.DeleteRequested();
        doc.Entities.Count.ShouldBe(2);
    }

    // ---- 6. CanDelete --------------------------------------------------------------------------------------------------

    [Fact]
    public void CanDelete_SlijediOdabir_IPodizePropertyChanged()
    {
        var (doc, _) = Lines(3);
        var vm = OpenVm(doc);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.CanDelete.ShouldBeFalse();

        ClickLine(vm, 0);
        vm.CanDelete.ShouldBeTrue();
        raised.ShouldContain(nameof(CadViewerViewModel.CanDelete));

        raised.Clear();
        vm.DeleteRequested();
        vm.CanDelete.ShouldBeFalse();
        raised.ShouldContain(nameof(CadViewerViewModel.CanDelete));
        raised.ShouldContain(nameof(CadViewerViewModel.SelectedCount));
        raised.ShouldContain(nameof(CadViewerViewModel.IsDirty));
    }

    // ---- 7. spremanje, ponovno ucitavanje, izvor ---------------------------------------------------------------------

    [Fact]
    public async Task SpremiKao_NakonBrisanja_IzostavljaObrisane_PonovnoUcitavanjeIh_NeVraca_IzvorNetaknut()
    {
        var (original, _) = Lines(5);
        var source = P("izvor.dxf");
        CadDxfWriter.Write(original, source).Success.ShouldBeTrue();
        var sourceHash = Sha(source);

        var picker = new FakePicker { Next = P("novi.dxf") };
        var vm = new CadViewerViewModel(new DxfCadDocumentLoader(), new DxfCadDocumentSaver(), picker, new FakeMessages());
        vm.Open(source);
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        ClickLine(vm, 1);
        ClickLine(vm, 3, ctrl: true);

        vm.DeleteRequested();
        Sha(source).ShouldBe(sourceHash, "brisanje ne dira izvor");

        (await vm.SaveAsAsync()).ShouldBeTrue();

        Sha(source).ShouldBe(sourceHash, "ni Spremi kao ne dira izvor");
        var reread = CadDxfReader.Read(P("novi.dxf"));
        reread.Success.ShouldBeTrue(reread.Error);
        var ys = reread.Document!.Entities.OfType<CadLine>().Select(l => l.Start.Y).OrderBy(y => y).ToArray();
        ys.ShouldBe(RemainingYs, "obrisane dužine y=10 i y=30 se ne vracaju");
        reread.Document.Entities.Count.ShouldBe(3);
        vm.IsDirty.ShouldBeFalse("nakon uspjesnog spremanja nema nespremljenih izmjena");
    }

    [Fact]
    public async Task SpremiKao_NakonBrisanja_SGubitkomAtributa_TraziPotvrduSNovimTekstom()
    {
        var (original, _) = Lines(3);
        original.RegisterEntityAttributeLoss(["boja"]);
        var picker = new FakePicker { Next = P("izlaz.dxf") };
        var messages = new FakeMessages();
        var vm = OpenVm(original, new DxfCadDocumentSaver(), picker, messages);
        ClickLine(vm, 0);
        vm.DeleteRequested();

        (await vm.SaveAsAsync()).ShouldBeTrue();

        var prompt = messages.Confirms.ShouldHaveSingleItem();
        prompt.ShouldContain("od tada je uklonjen 1 entitet");
        prompt.ShouldNotContain("zahvaćeno entiteta");
    }
}
