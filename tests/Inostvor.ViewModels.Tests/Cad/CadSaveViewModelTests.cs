using System.Security.Cryptography;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>C1 izrez 2: Spremi / Spremi kao u CAD pregledniku (picker, potvrde, stanje, zastarjeli dokument).</summary>
public sealed class CadSaveViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cadvm-save-" + Guid.NewGuid().ToString("N"));

    public CadSaveViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private sealed class FakeLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private sealed class FakePicker : IFileSaveService
    {
        public string? Next { get; set; }

        public Func<Task>? OnPick { get; set; }

        public int Calls { get; set; }

        public string? LastSuggested { get; private set; }

        public string? LastExtension { get; private set; }

        public Task<string?> SaveTextAsync(string suggestedFileName, string extension, string content) => throw new NotSupportedException();

        public async Task<string?> PickSavePathAsync(string suggestedFileName, string extension)
        {
            Calls++;
            LastSuggested = suggestedFileName;
            LastExtension = extension;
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

        public List<string> Shown { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Confirms.Add(title + "|" + message);
            return Task.FromResult(ConfirmAnswer);
        }

        public Task ShowAsync(string title, string message)
        {
            Shown.Add(title + "|" + message);
            return Task.CompletedTask;
        }

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string title, string message) => throw new NotSupportedException();
    }

    private sealed class RecordingSaver : ICadDocumentSaver
    {
        private readonly DxfCadDocumentSaver _inner = new();

        public List<CadSaveRequest> Requests { get; } = [];

        public CadExportAssessment Assess(CadDocument document, string destinationPath) => _inner.Assess(document, destinationPath);

        public CadBoundFileState CheckBoundFile(CadDocument document) => _inner.CheckBoundFile(document);

        public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
        {
            Requests.Add(request);
            return _inner.Save(document, destinationPath, request);
        }
    }

    /// <summary>Saver koji vraća unaprijed zadan rezultat (ispitivanje obavijesti uz uspješno spremanje).</summary>
    private sealed class FixedSaver(CadSaveResult result) : ICadDocumentSaver
    {
        public int Saves { get; private set; }

        public Action? OnSave { get; set; }

        public CadExportAssessment Assess(CadDocument document, string destinationPath) => CadExportPolicy.Assess(document, destinationPath);

        public CadBoundFileState CheckBoundFile(CadDocument document) => CadBoundFile.Check(document);

        public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
        {
            Saves++;
            OnSave?.Invoke();
            return result;
        }
    }

    private static CadDocument Doc(string? source = null)
    {
        var d = new CadDocument(source);
        d.AddLayer(new CadLayer("0"));
        d.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        d.Add(new CadLine(0, "0", new CadPoint(0, 50), new CadPoint(100, 50)));
        return d;
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static (CadViewerViewModel Vm, FakePicker Picker, FakeMessages Messages, RecordingSaver Saver, CadDocument Doc) Make(CadDocument? doc = null)
    {
        doc ??= Doc();
        var picker = new FakePicker();
        var messages = new FakeMessages();
        var saver = new RecordingSaver();
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(doc, null)), saver, picker, messages);
        vm.Open("x.dxf");
        return (vm, picker, messages, saver, doc);
    }

    [Fact]
    public void BezUsluga_SpremanjeNijeMoguce()
    {
        var doc = Doc();
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("x.dxf");

        vm.CanSaveAs.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
    }

    [Fact]
    public void BezDokumenta_SpremanjeNijeMoguce()
    {
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(null, "x")), new RecordingSaver(), new FakePicker(), new FakeMessages());

        vm.CanSaveAs.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
    }

    [Fact]
    public async Task SpremiKao_Uspjeh_VezeDatoteku_StatusIDirtyOcisten_PickerDobivaDxf()
    {
        var (vm, picker, messages, saver, doc) = Make();
        doc.Add(new CadLine(0, "0", new CadPoint(1, 1), new CadPoint(2, 2)));
        var dest = P("novo.dxf");
        picker.Next = dest;

        var ok = await vm.SaveAsAsync();

        ok.ShouldBeTrue();
        picker.LastExtension.ShouldBe(".dxf");
        saver.Requests.Count.ShouldBe(1);
        saver.Requests[0].Mode.ShouldBe(CadSaveMode.SaveAs);
        File.Exists(dest).ShouldBeTrue();
        vm.FilePath.ShouldBe(Path.GetFullPath(dest));
        vm.IsDirty.ShouldBeFalse();
        vm.SaveStatus.ShouldBe("Spremljeno: " + dest);
        vm.HasSaveStatus.ShouldBeTrue();
        vm.IsSaving.ShouldBeFalse();
        messages.Shown.ShouldBeEmpty();
    }

    [Fact]
    public async Task SpremiKao_Otkazivanje_NeMijenjaNista()
    {
        var (vm, picker, messages, saver, doc) = Make();
        picker.Next = null;

        var ok = await vm.SaveAsAsync();

        ok.ShouldBeFalse();
        saver.Requests.ShouldBeEmpty();
        messages.Shown.ShouldBeEmpty();
        messages.Confirms.ShouldBeEmpty();
        vm.FilePath.ShouldBeNull();
        vm.SaveStatus.ShouldBeEmpty();
        vm.IsSaving.ShouldBeFalse();
        doc.FilePath.ShouldBeNull();
    }

    [Fact]
    public async Task SpremiKao_PostojecaDatoteka_ZamjenjujeSePoslijePickera()
    {
        var (vm, picker, _, _, _) = Make();
        var dest = P("postoji.dxf");
        File.WriteAllText(dest, "stari sadrzaj");
        picker.Next = dest;

        var ok = await vm.SaveAsAsync();

        ok.ShouldBeTrue();
        File.ReadAllText(dest).ShouldNotBe("stari sadrzaj");
    }

    [Fact]
    public async Task SpremiKao_PrazanPlaceholderOdPickera_ZamjenjujeSe()
    {
        var (vm, picker, _, _, _) = Make();
        var dest = P("placeholder.dxf");
        File.WriteAllBytes(dest, []);
        picker.Next = dest;

        (await vm.SaveAsAsync()).ShouldBeTrue();

        new FileInfo(dest).Length.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task SpremiKao_OdredisteJeIzvor_BezPotvrde_NemaZapisaIIzvorNetaknut()
    {
        var source = P("izvor.dxf");
        CadDxfWriter.Write(Doc(), source, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var before = Sha(source);
        var loaded = CadDxfReader.Read(source).Document!;
        var (vm, picker, messages, saver, doc) = Make(loaded);
        picker.Next = source;
        messages.ConfirmAnswer = false;

        var ok = await vm.SaveAsAsync();

        ok.ShouldBeFalse();
        saver.Requests.ShouldBeEmpty();
        messages.Confirms.Count.ShouldBe(1);
        messages.Confirms[0].ShouldContain("Prepisivanje izvornog crteža");
        Sha(source).ShouldBe(before);
        vm.FilePath.ShouldBeNull();
        doc.FilePath.ShouldBeNull();
        vm.SaveStatus.ShouldBeEmpty();
    }

    [Fact]
    public async Task Spremi_NaOtvorenomIzvoru_JednomPitaPaPisePoslijeBezPitanja()
    {
        var source = P("izvor.dxf");
        CadDxfWriter.Write(Doc(), source, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var loaded = CadDxfReader.Read(source).Document!;
        var before = loaded.Entities.Count;
        var (vm, _, messages, saver, doc) = Make(loaded);
        doc.Add(new CadLine(0, "0", new CadPoint(1, 1), new CadPoint(2, 2)));
        vm.CanSave.ShouldBeTrue();

        (await vm.SaveAsync()).ShouldBeTrue();

        messages.Confirms.Count.ShouldBe(1);
        saver.Requests[0].AcknowledgeOverwriteSource.ShouldBeTrue();
        vm.FilePath.ShouldNotBeNull();
        CadDxfReader.Read(source).Document!.Entities.Count.ShouldBe(before + 1);

        doc.Add(new CadLine(0, "0", new CadPoint(3, 3), new CadPoint(4, 4)));
        (await vm.SaveAsync()).ShouldBeTrue();

        messages.Confirms.Count.ShouldBe(1); // dalje bez pitanja
        saver.Requests[^1].Mode.ShouldBe(CadSaveMode.Save);
        CadDxfReader.Read(source).Document!.Entities.Count.ShouldBe(before + 2);
    }

    [Fact]
    public async Task SpremiKao_Spline_Odbijeno_BezZapisa()
    {
        var doc = Doc();
        doc.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));
        var (vm, picker, messages, saver, _) = Make(doc);
        picker.Next = P("s.dxf");

        (await vm.SaveAsAsync()).ShouldBeFalse();

        saver.Requests.ShouldBeEmpty();
        File.Exists(P("s.dxf")).ShouldBeFalse();
        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldContain("SPLINE");
        vm.FilePath.ShouldBeNull();
    }

    [Fact]
    public async Task SpremiKao_NepotvrdjenGubitakAtributa_BezZapisa_PotvrdjenZapisuje()
    {
        var doc = Doc();
        doc.RegisterEntityAttributeLoss(["boja"]);
        var (vm, picker, messages, saver, _) = Make(doc);
        picker.Next = P("a.dxf");
        messages.ConfirmAnswer = false;

        (await vm.SaveAsAsync()).ShouldBeFalse();

        messages.Confirms.Count.ShouldBe(1);
        saver.Requests.ShouldBeEmpty();
        File.Exists(P("a.dxf")).ShouldBeFalse();
        vm.FilePath.ShouldBeNull();
        vm.SaveStatus.ShouldBeEmpty();

        messages.ConfirmAnswer = true;
        (await vm.SaveAsAsync()).ShouldBeTrue();

        saver.Requests.Count.ShouldBe(1);
        saver.Requests[0].AcknowledgeLoss.ShouldBeTrue();
        File.Exists(P("a.dxf")).ShouldBeTrue();
    }

    [Fact]
    public async Task SpremiKao_NeuspjehZapisa_PrikazujePoruku_NeMijenjaStanje()
    {
        var (vm, picker, messages, _, doc) = Make();
        doc.Add(new CadLine(0, "0", new CadPoint(1, 1), new CadPoint(2, 2)));
        picker.Next = Path.Combine(_dir, "nema-mape", "a.dxf");

        (await vm.SaveAsAsync()).ShouldBeFalse();

        messages.Shown.Count.ShouldBe(1);
        vm.FilePath.ShouldBeNull();
        vm.IsDirty.ShouldBeTrue();
        vm.SaveStatus.ShouldBeEmpty();
        vm.IsSaving.ShouldBeFalse();
    }

    [Fact]
    public async Task Spremi_BezVeze_RadiKaoSpremiKao()
    {
        var (vm, picker, _, saver, _) = Make();
        picker.Next = P("a.dxf");

        (await vm.SaveAsync()).ShouldBeTrue();

        picker.Calls.ShouldBe(1);
        saver.Requests[0].Mode.ShouldBe(CadSaveMode.SaveAs);
    }

    [Fact]
    public async Task Spremi_VezanIPrljav_PiseUVezanuBezPickera_CanSaveSePrati()
    {
        var (vm, picker, _, saver, doc) = Make();
        picker.Next = P("a.dxf");
        await vm.SaveAsAsync();
        vm.CanSave.ShouldBeFalse("vezan, ali cist");
        doc.Add(new CadLine(0, "0", new CadPoint(7, 7), new CadPoint(8, 8)));
        vm.IsDirty.ShouldBeTrue();
        vm.CanSave.ShouldBeTrue();
        picker.Calls = 0;

        var ok = await vm.SaveAsync();

        ok.ShouldBeTrue();
        picker.Calls.ShouldBe(0);
        saver.Requests[^1].Mode.ShouldBe(CadSaveMode.Save);
        vm.IsDirty.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
    }

    [Fact]
    public async Task Spremi_VezanaIzmijenjenaIzvana_PotvrdaOdbijena_NistaSeNeMijenja()
    {
        var (vm, picker, messages, saver, doc) = Make();
        var dest = P("a.dxf");
        picker.Next = dest;
        await vm.SaveAsAsync();
        File.AppendAllText(dest, "\n0\nCOMMENT\n");
        var external = Sha(dest);
        var hash = doc.FileSha256;
        doc.Add(new CadLine(0, "0", new CadPoint(7, 7), new CadPoint(8, 8)));
        var requests = saver.Requests.Count;
        messages.ConfirmAnswer = false;

        (await vm.SaveAsync()).ShouldBeFalse();

        messages.Confirms.Count.ShouldBe(1);
        saver.Requests.Count.ShouldBe(requests);
        Sha(dest).ShouldBe(external);
        doc.FileSha256.ShouldBe(hash);
        vm.IsDirty.ShouldBeTrue();

        messages.ConfirmAnswer = true;
        (await vm.SaveAsync()).ShouldBeTrue();

        saver.Requests[^1].AcknowledgeExternalChange.ShouldBeTrue();
        Sha(dest).ShouldNotBe(external);
        doc.FileSha256.ShouldBe(Sha(dest));
    }

    [Fact]
    public async Task ZastarjeliDokument_ZamijenjenTijekomPickera_NemaZapisaNiStanja()
    {
        var first = Doc();
        var second = Doc();
        var calls = 0;
        var picker = new FakePicker();
        var saver = new RecordingSaver();
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(++calls == 1 ? first : second, null)), saver, picker, new FakeMessages());
        vm.Open("a.dxf");
        picker.Next = P("a.dxf");
        picker.OnPick = () =>
        {
            vm.Open("b.dxf"); // korisnik otvori drugi crtez dok je dijalog otvoren
            return Task.CompletedTask;
        };

        (await vm.SaveAsAsync()).ShouldBeFalse();

        saver.Requests.ShouldBeEmpty();
        File.Exists(P("a.dxf")).ShouldBeFalse();
        first.FilePath.ShouldBeNull();
        second.FilePath.ShouldBeNull();
        vm.SaveStatus.ShouldBeEmpty();
    }

    [Fact]
    public async Task UspjehSObavijesti_SpremljenoOstaje_ObavijestSeStvarnoPrikazuje_PutanjaTocna()
    {
        const string notice = "Datoteka je spremljena i provjerena, ali pomoćna datoteka nije obrisana: C:\\x\\.a.dxf.0.bak. Možete je obrisati ručno.";
        var doc = Doc();
        var picker = new FakePicker { Next = P("n.dxf") };
        var messages = new FakeMessages();
        var saver = new FixedSaver(new CadSaveResult(true, null, [], "abc", notice));
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(doc, null)), saver, picker, messages);
        vm.Open("x.dxf");

        var ok = await vm.SaveAsAsync();

        ok.ShouldBeTrue();
        saver.Saves.ShouldBe(1);
        vm.SaveStatus.ShouldBe("Spremljeno: " + P("n.dxf"));
        messages.Shown.ShouldBe(["Spremljeno uz napomenu|" + notice]);
    }

    [Fact]
    public async Task UspjehBezObavijesti_NemaDijaloga()
    {
        var doc = Doc();
        var picker = new FakePicker { Next = P("n.dxf") };
        var messages = new FakeMessages();
        var saver = new FixedSaver(new CadSaveResult(true, null, [], "abc"));
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(doc, null)), saver, picker, messages);
        vm.Open("x.dxf");

        (await vm.SaveAsAsync()).ShouldBeTrue();

        vm.SaveStatus.ShouldBe("Spremljeno: " + P("n.dxf"));
        messages.Shown.ShouldBeEmpty();
    }

    [Fact]
    public async Task UspjehSObavijesti_DokumentZamijenjenTijekomZapisa_ObavijestSePrikazujeJerSeOdnosiNaDisk_StatusNe()
    {
        var first = Doc();
        var second = Doc();
        var calls = 0;
        var picker = new FakePicker { Next = P("n.dxf") };
        var messages = new FakeMessages();
        var saver = new FixedSaver(new CadSaveResult(true, null, [], "abc", "NAPOMENA o pomoćnoj datoteci"));
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(++calls == 1 ? first : second, null)), saver, picker, messages);
        vm.Open("a.dxf");
        saver.OnSave = () => vm.Open("b.dxf"); // korisnik otvori drugi crtež dok traje zapis

        (await vm.SaveAsAsync()).ShouldBeTrue();

        messages.Shown.ShouldBe(["Spremljeno uz napomenu|NAPOMENA o pomoćnoj datoteci"]);
        vm.SaveStatus.ShouldBeEmpty();
    }

    [Fact]
    public async Task SpremiKao_Uspjeh_NaslovJeNazivSpremljeneDatoteke_IzvorNetaknut()
    {
        var source = P("izvor.dxf");
        CadDxfWriter.Write(Doc(), source, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var before = Sha(source);
        var loaded = CadDxfReader.Read(source).Document!;
        var picker = new FakePicker { Next = P("novi_crtez.dxf") };
        var vm = new CadViewerViewModel(new FakeLoader(_ => new CadLoadResult(loaded, null)), new RecordingSaver(), picker, new FakeMessages());
        vm.Open(source);
        vm.HudName.ShouldBe("izvor.dxf");

        (await vm.SaveAsAsync()).ShouldBeTrue();

        vm.HudName.ShouldBe("novi_crtez.dxf");
        vm.HasHud.ShouldBeTrue();
        vm.DisplayPath.ShouldBe(Path.GetFullPath(P("novi_crtez.dxf")));
        Sha(source).ShouldBe(before);
    }

    [Fact]
    public async Task Naslov_NeMijenjaSe_BezUspjesnogSpremanjaZaTrenutniDokument()
    {
        // otkazivanje izbora datoteke
        var (vm, picker, _, _, _) = Make();
        vm.HudName.ShouldBe("x.dxf");
        picker.Next = null;
        (await vm.SaveAsAsync()).ShouldBeFalse();
        vm.HudName.ShouldBe("x.dxf");

        // neuspjeh zapisa (mapa ne postoji)
        picker.Next = Path.Combine(_dir, "nema-mape", "a.dxf");
        (await vm.SaveAsAsync()).ShouldBeFalse();
        vm.HudName.ShouldBe("x.dxf");

        // odbijeno odredište (izvorna datoteka)
        var source = P("izvor.dxf");
        CadDxfWriter.Write(Doc(), source, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var (vmSource, pickerSource, messagesSource, _, _) = Make(CadDxfReader.Read(source).Document!);
        pickerSource.Next = source;
        messagesSource.ConfirmAnswer = false;
        (await vmSource.SaveAsAsync()).ShouldBeFalse();
        vmSource.HudName.ShouldBe("x.dxf");

        // uspjeh, ali je dokument zamijenjen tijekom zapisa: naslov pripada NOVOM dokumentu
        var first = Doc();
        var second = Doc();
        var calls = 0;
        var saver = new FixedSaver(new CadSaveResult(true, null, [], new string('a', 64)));
        var vmReplaced = new CadViewerViewModel(
            new FakeLoader(_ => new CadLoadResult(++calls == 1 ? first : second, null)), saver, new FakePicker { Next = P("n.dxf") }, new FakeMessages());
        vmReplaced.Open("a.dxf");
        saver.OnSave = () =>
        {
            first.MarkSavedTo(P("n.dxf"), first.Revision, new string('a', 64));
            vmReplaced.Open("b.dxf");
        };
        (await vmReplaced.SaveAsAsync()).ShouldBeTrue();
        vmReplaced.HudName.ShouldBe("b.dxf");
    }

    [Fact]
    public async Task Spremi_UVezanuDatoteku_NaslovOstajeNazivSpremljeneDatoteke()
    {
        var (vm, picker, _, _, doc) = Make();
        picker.Next = P("novi_crtez.dxf");
        (await vm.SaveAsAsync()).ShouldBeTrue();
        vm.HudName.ShouldBe("novi_crtez.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(7, 7), new CadPoint(8, 8)));

        (await vm.SaveAsync()).ShouldBeTrue();

        vm.HudName.ShouldBe("novi_crtez.dxf");
    }

    [Fact]
    public void Oznaka_JeCadPregled_PoslijeOtvaranja_PraznaPoslijeZatvaranja()
    {
        var (vm, _, _, _, _) = Make();

        vm.HudStage.ShouldBe("CAD pregled");

        vm.Close();

        vm.HudStage.ShouldBeEmpty();
        vm.HudName.ShouldBeEmpty();
    }

    [Fact]
    public async Task PropertyChanged_SePodizeZaStanjeSpremanja()
    {
        var (vm, picker, _, _, doc) = Make();
        var names = new List<string?>();
        vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);
        picker.Next = P("a.dxf");

        doc.Add(new CadLine(0, "0", new CadPoint(1, 1), new CadPoint(2, 2)));
        await vm.SaveAsAsync();

        names.ShouldContain(nameof(CadViewerViewModel.IsDirty));
        names.ShouldContain(nameof(CadViewerViewModel.FilePath));
        names.ShouldContain(nameof(CadViewerViewModel.CanSave));
        names.ShouldContain(nameof(CadViewerViewModel.SaveStatus));
        names.ShouldContain(nameof(CadViewerViewModel.IsSaving));
    }
}
