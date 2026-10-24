using System.Collections.Concurrent;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Izrez 9b: <c>OpenAsync</c> — isti rezultat kao sinkroni <c>Open</c>, skupi dio izvan pozivateljeve niti, primjena na
/// pozivateljevoj niti, zastarjeli zahtjevi/Close ne primjenjuju rezultat, pogreske i neispravan DXF.
/// </summary>
public sealed class CadOpenAsyncTests
{
    private static string TestData(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", Path.Combine(parts));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronadjen.");
    }

    /// <summary>Loader kojem svaki poziv cekanje drzi vrata po putanji; bilježi nit na kojoj je radio.</summary>
    private sealed class GatedLoader : ICadDocumentLoader
    {
        private readonly ConcurrentDictionary<string, ManualResetEventSlim> _gates = new();
        public ConcurrentDictionary<string, int> LoadThreads { get; } = new();

        public ManualResetEventSlim Gate(string path) => _gates.GetOrAdd(path, _ => new ManualResetEventSlim(false));

        public CadLoadResult Load(string path)
        {
            LoadThreads[path] = Environment.CurrentManagedThreadId;
            Gate(path).Wait(TimeSpan.FromSeconds(20)).ShouldBeTrue("vrata nisu otvorena");
            var doc = new CadDocument(path);
            doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
            return new CadLoadResult(doc, null);
        }
    }

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    // ---- isti rezultat kao sinkroni Open -----------------------------------------------------------------------

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("grunf_boljenesto_700x850.dxf")]
    public async Task OpenAsync_DajeIstiRezultatKaoSinkroniOpen(string file)
    {
        var path = TestData("ByVendor", file);
        var sync = new CadViewerViewModel(new DxfCadDocumentLoader());
        sync.Open(path);
        var asyncVm = new CadViewerViewModel(new DxfCadDocumentLoader());

        (await asyncVm.OpenAsync(path)).ShouldBeTrue();

        asyncVm.Error.ShouldBe(sync.Error);
        asyncVm.HudName.ShouldBe(sync.HudName);
        asyncVm.HudFootprint.ShouldBe(sync.HudFootprint);
        asyncVm.HudStage.ShouldBe(sync.HudStage);
        asyncVm.UnsupportedNotice.ShouldBe(sync.UnsupportedNotice);
        asyncVm.WarningsText.ShouldBe(sync.WarningsText);
        asyncVm.SelectionText.ShouldBe(sync.SelectionText);
        asyncVm.Document!.Entities.Count.ShouldBe(sync.Document!.Entities.Count);
        asyncVm.LastBuild!.DrawnEntities.ShouldBe(sync.LastBuild!.DrawnEntities);
        asyncVm.LastBuild.SkippedDegenerate.ShouldBe(sync.LastBuild.SkippedDegenerate);
        asyncVm.Viewport.Scene.SegmentCount.ShouldBe(sync.Viewport.Scene.SegmentCount);
        asyncVm.IsLoading.ShouldBeFalse();
    }

    // ---- nit -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task SinkroniOpen_RadiNaPozivateljevojNiti_AsinkroniCitanjeNaDrugoj()
    {
        // Dedicirana nit (nikad nit iz pool-a), pa je usporedba deterministicka.
        using var pump = new PumpContext();
        var loader = new GatedLoader();
        loader.Gate("a.dxf").Set();
        var vm = new CadViewerViewModel(loader);

        await pump.Run(() =>
        {
            vm.Open("a.dxf");
            return Task.FromResult(true);
        });
        loader.LoadThreads["a.dxf"].ShouldBe(pump.ThreadId);       // sinkroni: sve na pozivateljevoj niti

        await pump.Run(() => vm.OpenAsync("a.dxf"));
        loader.LoadThreads["a.dxf"].ShouldNotBe(pump.ThreadId);    // asinkroni: citanje izvan nje
    }

    [Fact]
    public async Task OpenAsync_PrimjenaSeVracaNaPozivateljevKontekst()
    {
        // Dedicirana nit s vlastitim SynchronizationContext-om (kao UI nit): primjena (PropertyChanged) mora doci na njoj,
        // a citanje na nekoj drugoj.
        using var pump = new PumpContext();
        var loader = new GatedLoader();
        loader.Gate("a.dxf").Set();
        var vm = new CadViewerViewModel(loader);
        var changedOn = new ConcurrentBag<int>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewerViewModel.HudName))
            {
                changedOn.Add(Environment.CurrentManagedThreadId);
            }
        };

        var applied = await pump.Run(() => vm.OpenAsync("a.dxf"));

        applied.ShouldBeTrue();
        loader.LoadThreads["a.dxf"].ShouldNotBe(pump.ThreadId);
        changedOn.ShouldNotBeEmpty();
        changedOn.ShouldAllBe(t => t == pump.ThreadId);
    }

    // ---- zastarjeli zahtjevi ----------------------------------------------------------------------------------------

    [Fact]
    public async Task DvaZahtjevaKojiZavrseObrnutimRedoslijedom_VrijediSamoNajnoviji_IIndikatorOstajeDoNjegovogKraja()
    {
        var loader = new GatedLoader();
        var vm = new CadViewerViewModel(loader);

        var first = vm.OpenAsync("a.dxf");   // stariji, zablokiran
        var second = vm.OpenAsync("b.dxf");  // noviji
        vm.IsLoading.ShouldBeTrue();

        loader.Gate("b.dxf").Set();
        (await second).ShouldBeTrue();
        vm.HudName.ShouldBe("b.dxf");
        vm.IsLoading.ShouldBeFalse();

        loader.Gate("a.dxf").Set();           // stariji zavrsi NAKON novijeg
        (await first).ShouldBeFalse();
        vm.HudName.ShouldBe("b.dxf");         // nije prebrisan
        vm.Document!.SourcePath.ShouldBe("b.dxf");
        vm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public async Task ZastarjeliZahtjevKojiZavrsiPrije_NeGasiIndikatorNovijeg()
    {
        var loader = new GatedLoader();
        var vm = new CadViewerViewModel(loader);

        var first = vm.OpenAsync("a.dxf");
        var second = vm.OpenAsync("b.dxf");

        loader.Gate("a.dxf").Set();           // stariji zavrsi PRIJE novijeg
        (await first).ShouldBeFalse();
        vm.IsLoading.ShouldBeTrue();          // indikator novijeg ostaje
        vm.HasDocument.ShouldBeFalse();

        loader.Gate("b.dxf").Set();
        (await second).ShouldBeTrue();
        vm.IsLoading.ShouldBeFalse();
        vm.HudName.ShouldBe("b.dxf");
    }

    [Fact]
    public async Task Close_TijekomUcitavanja_PonistavaPrimjenuRezultata()
    {
        var loader = new GatedLoader();
        var vm = new CadViewerViewModel(loader);

        var pending = vm.OpenAsync("a.dxf");
        vm.IsLoading.ShouldBeTrue();
        vm.Close();
        vm.IsLoading.ShouldBeFalse();

        loader.Gate("a.dxf").Set();
        (await pending).ShouldBeFalse();
        vm.HasDocument.ShouldBeFalse();
        vm.HudName.ShouldBeEmpty();
        vm.Viewport.Scene.SegmentCount.ShouldBe(0);
        vm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public async Task SinkroniOpen_TijekomAsinkronogUcitavanja_PonistavaAsinkroni()
    {
        var loader = new GatedLoader();
        var vm = new CadViewerViewModel(loader);

        var pending = vm.OpenAsync("a.dxf");
        loader.Gate("b.dxf").Set();
        vm.Open("b.dxf");                      // sinkroni zahtjev nadmasuje asinkroni
        vm.HudName.ShouldBe("b.dxf");

        loader.Gate("a.dxf").Set();
        (await pending).ShouldBeFalse();
        vm.HudName.ShouldBe("b.dxf");
        vm.IsLoading.ShouldBeFalse();
    }

    // ---- pogreske --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task LoaderVracaGresku_IstoKaoSinkroniOpen()
    {
        var loader = new FuncLoader(_ => new CadLoadResult(null, "Neispravan DXF."));
        var sync = new CadViewerViewModel(loader);
        sync.Open("x.dxf");
        var asyncVm = new CadViewerViewModel(loader);

        (await asyncVm.OpenAsync("x.dxf")).ShouldBeTrue();

        asyncVm.Error.ShouldBe(sync.Error);
        asyncVm.Error.ShouldBe("Neispravan DXF.");
        asyncVm.HasDocument.ShouldBeFalse();
        asyncVm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public async Task LoaderBacaPoznatuIznimku_PostajePorukaNeIznimka()
    {
        var loader = new FuncLoader(_ => throw new IOException("zakljucano"));
        var vm = new CadViewerViewModel(loader);

        (await vm.OpenAsync("x.dxf")).ShouldBeTrue();

        vm.Error.ShouldBe("Datoteka se ne moze otvoriti: zakljucano");
        vm.HasDocument.ShouldBeFalse();
        vm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public async Task NeocekivanaIznimka_Propagira_AIndikatorSeGasi()
    {
        var loader = new FuncLoader(_ => throw new DivideByZeroException("neocekivano"));
        var vm = new CadViewerViewModel(loader);

        await Should.ThrowAsync<DivideByZeroException>(() => vm.OpenAsync("x.dxf"));

        vm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public async Task NeispravanDxf_IstaPorukaSinkronoIAsinkrono_BezPromjeneIzvora()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inostvor_9b_{Guid.NewGuid():N}.dxf");
        await File.WriteAllTextAsync(path, "ovo nije DXF datoteka\n0\nNEPOZNATO\n");
        var before = await File.ReadAllBytesAsync(path);
        try
        {
            var sync = new CadViewerViewModel(new DxfCadDocumentLoader());
            sync.Open(path);
            var asyncVm = new CadViewerViewModel(new DxfCadDocumentLoader());

            (await asyncVm.OpenAsync(path)).ShouldBeTrue();

            asyncVm.HasError.ShouldBeTrue();
            asyncVm.Error.ShouldBe(sync.Error);
            asyncVm.HasDocument.ShouldBeFalse();
            (await File.ReadAllBytesAsync(path)).ShouldBe(before); // izvor ostaje netaknut
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task NepostojecaDatoteka_IstaPorukaSinkronoIAsinkrono()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inostvor_9b_nema_{Guid.NewGuid():N}.dxf");
        var sync = new CadViewerViewModel(new DxfCadDocumentLoader());
        sync.Open(path);
        var asyncVm = new CadViewerViewModel(new DxfCadDocumentLoader());

        (await asyncVm.OpenAsync(path)).ShouldBeTrue();

        asyncVm.HasError.ShouldBeTrue();
        asyncVm.Error.ShouldBe(sync.Error);
    }

    // ---- pomocna "UI" nit -----------------------------------------------------------------------------------------

    /// <summary>Dedicirana nit s vlastitim SynchronizationContext-om (red poruka) — oponasa UI nit.</summary>
    private sealed class PumpContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly Thread _thread;

        public PumpContext()
        {
            _thread = new Thread(Loop) { IsBackground = true };
            _thread.Start();
            ThreadId = _thread.ManagedThreadId;
        }

        public int ThreadId { get; }

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        /// <summary>Pokrece asinkronu radnju NA pump niti (kao UI handler); nastavci se vracaju na istu nit.</summary>
        public Task<T> Run<T>(Func<Task<T>> action)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add((_ =>
            {
                try
                {
                    action().ContinueWith(
                        t =>
                        {
                            if (t.IsFaulted)
                            {
                                tcs.SetException(t.Exception!.InnerExceptions);
                            }
                            else if (t.IsCanceled)
                            {
                                tcs.SetCanceled();
                            }
                            else
                            {
                                tcs.SetResult(t.Result);
                            }
                        },
                        TaskScheduler.Default);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }, null));
            return tcs.Task;
        }

        private void Loop()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        public void Dispose() => _queue.CompleteAdding();
    }
}
