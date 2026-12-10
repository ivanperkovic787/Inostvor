using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Inostvor.App.Logging;
using Inostvor.App.Services;
using Inostvor.Cam;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Services;
using Inostvor.Data;
using Inostvor.Geometry;
using Inostvor.Import.AcadSharp;
using Inostvor.Import.NetDxf;
using Inostvor.Post;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;
using Inostvor.ViewModels;
using Serilog;

namespace Inostvor.App;

public partial class App : Application
{
    private IHost? _host;
    private MainWindow? _window;

    /// <summary>Ručka glavnog prozora (za birače datoteka iz dijaloga); 0 dok prozor ne postoji.</summary>
    internal static MainWindow? MainWindowInstance => ((App)Current)._window;

    internal static nint MainWindowHandle
        => ((App)Current)._window is { } w ? WinRT.Interop.WindowNative.GetWindowHandle(w) : 0;

    public App()
    {
        InitializeComponent();
    }

    /// <summary>DI kontejner — koristi ga isključivo kompozicijski korijen (MainWindow, budući Views).</summary>
    public static IServiceProvider Services => ((App)Current)._host!.Services;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var messenger = WeakReferenceMessenger.Default;
        Inostvor.Cad.CadGlyphs.Source = new SkiaGlyphSource();
        Inostvor.App.Controls.CursorBlanker.Heal(); // ako je prethodni proces pao sa skrivenom strelicom
        if (Environment.GetEnvironmentVariable("INOSTVOR_TRACE") == "1")
        {
            Inostvor.ViewModels.Cad.CadViewerViewModel.Diagnostics = text => Serilog.Log.Information("PerfProbe/model: {Text}", text);
            Inostvor.Rendering.Skia.SceneRenderer.Diagnostics = text => Serilog.Log.Information("PerfProbe/scena: {Text}", text);
            Inostvor.Kernel.OpenProfile.Report = text => Serilog.Log.Information("PerfProbe/otvaranje: {Text}", text);
        }


        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Inostvor", "logs");
        Directory.CreateDirectory(logDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                Path.Combine(logDirectory, "inostvor-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                formatProvider: CultureInfo.InvariantCulture)
            .WriteTo.Sink(new ConsolePanelSink(messenger))
            .CreateLogger();

        // Nalaz 3.2: mreža se postavlja ODMAH nakon loggera, a PRIJE izgradnje hosta i prozora — tako je
        // pokriven i pad tijekom DI registracije ili inicijalizacije pluginova. Handleri namjerno koriste
        // statički Serilog.Log, ne ILogger iz DI-ja: mreža ne smije ovisiti o kontejneru koji možda nije
        // ni uspio nastati.
        InstallGlobalExceptionHandlers(logDirectory);

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSerilog();

        // OnLaunched se izvršava na UI threadu — DispatcherQueue uhvaćen ovdje je ispravan.
        builder.Services.AddSingleton<IDispatcherService>(
            new DispatcherService(DispatcherQueue.GetForCurrentThread()));
        builder.Services.AddSingleton<IMessenger>(messenger);
        builder.Services.AddSingleton<IUndoService, UndoRedoService>();
        builder.Services.AddSingleton<IGeometryPipeline, GeometryPipeline>();
        builder.Services.AddSingleton<IPluginHost, PluginHost>();

        // Moduli registriraju vlastite (internal) implementacije kroz jedinu javnu
        // ulaznu točku — kompozicijski korijen ne vidi nijedan konkretni tip modula.
        builder.Services.AddInostvorImport();     // M2: DXF import kroz plugin kontrakt
        builder.Services.AddInostvorDwgImport();  // R3-E: DWG import; IDxfImporter = ImportRouter (izbor po ekstenziji)
        builder.Services.AddInostvorGeometry();   // M3: konture, klasifikacija, validacija
        builder.Services.AddInostvorCam();        // M5/M6: kerf, arc fit, leadovi, redoslijed
        builder.Services.AddInostvorPost();       // M7 (ADR-004): postprocesori kao pluginovi

        // ADR-010/011/012: orkestratori posla (Core.Services) — kompozicijski korijen ih
        // spaja iz modulskih sučelja, isto kao IGeometryPipeline gore. Part → Job → Nesting →
        // SheetProgram → izvještaj; svi UI-neovisni, JobViewModel je jedina ulazna točka UI-a.
        builder.Services.AddSingleton<IPartGeometryResolver, PartGeometryResolver>();
        // ADR-014: inkrementalni reprocess — CachingPartProcessor omotava pravi PartProcessor
        // i vraća spremljeni PartResult kad se CAM-ulazi (fingerprint) nisu promijenili.
        builder.Services.AddSingleton<PartProcessor>();
        builder.Services.AddSingleton<IPartFingerprintService, PartFingerprintService>();
        // ADR-035 Inc 1 (6b-1): Layer-1 base-toolpath cache (singleton) — PartProcessor ga preskače kad je
        // fingerprint poznat; MainViewModel ga seeda pri Open (prije reprocesa) i snapshota pri Save → nema grunfa×N.
        builder.Services.AddSingleton<IBaseToolpathCache, InMemoryBaseToolpathCache>();
        builder.Services.AddSingleton<IPartProcessor>(sp => new CachingPartProcessor(
            sp.GetRequiredService<PartProcessor>(),
            sp.GetRequiredService<IPartFingerprintService>()));
        builder.Services.AddSingleton<IJobProcessor, JobProcessor>();
        // ADR-016: faza dijela je IZVEDENA (Part + PartResult), ne pohranjena.
        builder.Services.AddSingleton<IPartStageResolver, PartStageResolver>();
        builder.Services.AddSingleton<INestingStrategy, ShelfNestingStrategy>();
        builder.Services.AddSingleton<INestingStrategyProvider, NestingStrategyProvider>();
        builder.Services.AddSingleton<INestingService, NestingService>();
        builder.Services.AddSingleton<IToolpathTransformService, ToolpathTransformService>();
        builder.Services.AddSingleton<ISheetProgramComposer, SheetProgramComposer>();

        // N4c: redoslijed rezanja KOMADA na limu. Isti obrazac kao contour-level strategije (kolekcija +
        // provider s fallbackom), ali zaseban ugovor — onaj radi nad CutSequence, ovaj nad Placement.
        builder.Services.AddSingleton<ISheetCutOrderStrategy, ManualSheetCutOrderStrategy>();
        builder.Services.AddSingleton<ISheetCutOrderStrategy, RowByRowSheetCutOrderStrategy>();
        builder.Services.AddSingleton<ISheetCutOrderStrategy, ZigZagSheetCutOrderStrategy>();
        builder.Services.AddSingleton<ISheetCutOrderStrategy, NearestNeighborSheetCutOrderStrategy>();
        builder.Services.AddSingleton<ISheetCutOrderStrategyProvider, SheetCutOrderStrategyProvider>();

        // N5.2b: automatski raspored otvorenog lima. Row PRVI — provider ga ionako bira kao rezervni, a
        // redoslijed registracije je i redoslijed ponude u biraču.
        builder.Services.AddSingleton<ISheetArrangeStrategy, RowSheetArrangeStrategy>();

        // N5.4 4.4e: NFP raspoređivač. Dostupan kroz birač; NIJE zadani — bira se u profilu posla.
        builder.Services.AddSingleton<ISheetArrangeStrategy, NfpSheetArrangeStrategy>();
        builder.Services.AddSingleton<ISheetArrangeStrategyProvider, SheetArrangeStrategyProvider>();

        // N5.4: producent NFP skupa. Bez stanja; ovisi o singletonima iz AddInostvorCam (geometrija,
        // kolizija). Koristi ga VM SAMO kad je razriješena INfpSheetArrangeStrategy — Row ga ne plaća.
        builder.Services.AddSingleton<PreparedNfpSetBuilder>();
        builder.Services.AddSingleton<IReportContributor, JobSummaryContributor>();
        builder.Services.AddSingleton<IReportContributor, JobWarningsContributor>();
        builder.Services.AddSingleton<IReportContributor, SheetUtilizationContributor>();
        builder.Services.AddSingleton<IReportContributor, TouchOffContributor>();
        builder.Services.AddSingleton<IManufacturingReportBuilder, ManufacturingReportBuilder>();

        // M8 (ADR-005): projekt = .ino (jedina istina rada); SQLite = aplikacijska razina.
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Inostvor");
        builder.Services.AddInostvorData(appData);

        // Servisi vezani uz WinUI prozor / datotečni sustav — pripadaju kompozicijskom korijenu.
        builder.Services.AddSingleton<IFilePickerService>(
            new FilePickerService(() => WinRT.Interop.WindowNative.GetWindowHandle(((App)Current)._window!)));
        builder.Services.AddSingleton<IFileSaveService>(
            new FileSaveService(() => WinRT.Interop.WindowNative.GetWindowHandle(((App)Current)._window!)));
        builder.Services.AddSingleton<IFileHashService, FileHashService>();
        // Nalaz 10.6: pregled G-koda u vanjskom editoru (privremena datoteka + sistemsko otvaranje).
        builder.Services.AddSingleton<IGCodeViewer, GCodeViewer>();
        builder.Services.AddSingleton<IMessageService>(
            new MessageService(() => ((App)Current)._window?.Content?.XamlRoot));
        // ADR-037 §5: birač pozicije za ulaz u Single Part mode (kad selekcija nije jednoznačna).
        builder.Services.AddSingleton<ISinglePartPicker>(
            new SinglePartPicker(() => ((App)Current)._window?.Content?.XamlRoot));

        // ADR-017 Faza B: vizualni katalog oblika (piktogrami). ViewModel gradi preview scene iz
        // Generate(Default); picker ih renderira u sličice i prikaže dijalog.
        builder.Services.AddTransient<ShapeCatalogViewModel>();
        // „Moji predlošci" + skriveni ugrađeni oblici + zadnje mjere: jedna mapa (prenosi se kopiranjem).
        builder.Services.AddSingleton(new UserTemplateStore(Path.Combine(CadUserSettings.Directory, "predlosci")));
        builder.Services.AddSingleton<IShapeCatalogPicker>(sp => new ShapeCatalogPicker(
            () => sp.GetRequiredService<ShapeCatalogViewModel>(),
            () => ((App)Current)._window?.Content?.XamlRoot,
            sp.GetRequiredService<UserTemplateStore>(),
            () => sp.GetService<IFilePickerService>(),
            () => sp.GetService<IDxfImporter>()));

        // ADR-033 korak 4: dijalog klasifikacije uvoza (Stroj/Materijal/Debljina/Količina).
        builder.Services.AddSingleton<IImportClassificationDialog>(sp => new ImportClassificationDialog(
            sp.GetRequiredService<IMachineProfileRepository>(),
            sp.GetRequiredService<ITechnologyRepository>(),
            () => ((App)Current)._window?.Content?.XamlRoot));

        // Nesting N2a: dijalog za dodavanje lima (dimenzije + količina; materijal i debljina iz grupe).
        builder.Services.AddSingleton<ISheetDialog>(sp => new SheetDialog(
            () => ((App)Current)._window?.Content?.XamlRoot));

        builder.Services.AddSingleton<ProjectViewModel>();
        builder.Services.AddSingleton<MachineProfileManagerViewModel>();
        // A-8.3.6a: EKSPLICITNA tvornica — TechnologyLibraryViewModel ima dva konstruktora, a treba nam onaj s
        // bibliotekom pravila (bez nje bi svaka snimka izgledala kao „izvor nepoznat"). Ne prepuštamo izbor DI-ju.
        builder.Services.AddSingleton(sp => new TechnologyLibraryViewModel(
            sp.GetRequiredService<ITechnologyRepository>(),
            sp.GetRequiredService<IPathRuleSetRepository>()));
        builder.Services.AddSingleton<PathRuleSetLibraryViewModel>();
        builder.Services.AddSingleton<JobViewModel>();

        // ADR-013 rev.2: ProjectSession = jedini izvor istine za persistenciju (Save/Open teku
        // kroz njega). Kratkoživući per-projekt semantika (dispose/rekreacija) je buduća dorada.
        builder.Services.AddSingleton(_ => new ProjectSession(
            new Inostvor.Core.Model.Project.ProjectDocument { Name = "Bez naziva" }));

        // ADR-013: Project Explorer sloj (interni provideri + ProjectExplorerViewModel).
        builder.Services.AddInostvorExplorer();

        builder.Services.AddSingleton<ConsoleViewModel>();
        builder.Services.AddSingleton<MainViewModel>();
        // ADR-027: JEDNA operaterska pauza (M0) — isti izvor za Properties podnožak i Single Part panel.
        builder.Services.AddSingleton<IOperatorPauseState>(sp => sp.GetRequiredService<MainViewModel>());
        // ADR-035 2·C-3: prezentacijski host za Single Part canvas (dio na limu, reusable CanvasView).
        builder.Services.AddSingleton<SinglePartHost>();

        // C1 izrez 2: CAD pregled (samo citanje). Loader je DXF adapter; ViewModels ga poznaju samo kao sucelje.
        builder.Services.AddSingleton<Inostvor.Cad.ICadDocumentLoader>(_ =>
            new Inostvor.Cad.Dxf.DxfCadDocumentLoader(Inostvor.Import.AcadSharp.DwgDxfConverter.ConvertToDxf));
        // DWG Save As v1: izbor saverom po ekstenziji odredišta (.dwg → AC1018 saver, inače DXF). Pravila DWG-a ne vrijede za DXF.
        builder.Services.AddSingleton<Inostvor.Cad.ICadDocumentSaver>(
            new Inostvor.Cad.ExtensionRoutingCadDocumentSaver(
                new Inostvor.Cad.Dxf.DxfCadDocumentSaver(),
                new Dictionary<string, Inostvor.Cad.ICadDocumentSaver> { [".dwg"] = new Inostvor.Cad.Dwg.DwgCadDocumentSaver() }));
        builder.Services.AddSingleton<Inostvor.ViewModels.Cad.CadViewerViewModel>();

        // N2b-1: host canvasa lima. Prati `NestingViewModel.OpenSheet` (iz MainViewModel-a, jedan izvor).
        builder.Services.AddSingleton(sp => new NestingSheetHost(
            sp.GetRequiredService<MainViewModel>().Nesting));

        _host = builder.Build();
        _host.Start();

        var logger = _host.Services.GetRequiredService<ILogger<App>>();
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Inostvor {Version} pokrenut.",
                typeof(App).Assembly.GetName().Version);
        }

        // Inicijalizacija pluginova (za sada samo ugrađeni import plugin).
        var pluginHost = _host.Services.GetRequiredService<IPluginHost>();
        foreach (var plugin in _host.Services.GetServices<IImportPlugin>())
        {
            plugin.Initialize(pluginHost);
        }

        // Prvi start: napuni biblioteku ugrađenim profilima strojeva.
        var machines = _host.Services.GetRequiredService<IMachineProfileRepository>();
        if (machines.GetAll().Count == 0)
        {
            foreach (var profile in BuiltInMachineProfiles.All)
            {
                machines.Save(profile);
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Biblioteka strojeva inicijalizirana ({Count} ugrađenih profila).",
                    BuiltInMachineProfiles.All.Count);
            }
        }

        // E1: biblioteka se puni ugrađenim profilima SAMO na prvom startu, pa postojeća instalacija nosi
        // snimku od dana instalacije. Poboljšanja ugrađenih profila (npr. `ProbeMacro = "M31"` za plutajuću
        // glavu) do nje inače nikad ne stignu — a program tada tiho izlazi bez touch-offa. Dopuna je
        // idempotentna i NE prepisuje korisničke vrijednosti; sprema se samo ono što se doista promijenilo.
        var filled = MachineProfileMigration.FillAll(machines.GetAll(), BuiltInMachineProfiles.All);
        foreach (var profile in filled)
        {
            machines.Save(profile);
        }

        if (filled.Count > 0 && logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Dopunjeno profila strojeva iz ugrađenih predložaka: {Count}.", filled.Count);
        }

        // Jednokratno čišćenje: EC300 kontroler je povučen (loše iskustvo) — ukloni ga i iz
        // postojeće biblioteke, ne samo iz seed-liste za nove instalacije.
        foreach (var stale in machines.GetAll().Where(m => m.PostProcessorId == "inostvor.post.ec300").ToList())
        {
            machines.Delete(stale.Id);
        }

        // Auto Save: sentinel označava aktivnu sesiju; uredan izlaz ga briše.
        _host.Services.GetRequiredService<IAutoSaveService>().MarkSessionStart();

        // Nalaz 10.6: previewi prethodne sesije se brišu pri pokretanju. Tijekom sesije NE — usporedba dvaju
        // programa (npr. prije i poslije pomaka nul-točke) je stvarni radni tok.
        GCodeViewer.CleanupPreviousSession();

        _window = new MainWindow();
        _window.Closed += (_, _) =>
        {
            _host.StopAsync().GetAwaiter().GetResult();
            _host.Dispose();
            Log.CloseAndFlush();
        };
        _window.Activate();
    }

    /// <summary>Putanja mape s logovima — ulazi u poruku korisniku da zna gdje je zapis.</summary>
    private string _logDirectory = "";

    /// <summary>
    /// Nalaz 3.2 — JEDNA centralna mreža za neočekivane iznimke. Tri izvora, tri RAZLIČITE uloge:
    ///
    ///   • <c>Application.UnhandledException</c> — jedina koja može LIJEČITI (UI thread, oporaviv)
    ///   • <c>AppDomain.CurrentDomain.UnhandledException</c> — terminalno, samo SVJEDOČI prije pada
    ///   • <c>TaskScheduler.UnobservedTaskException</c> — dijagnostika; okida se tek pri GC-u
    ///     faultanog taska, dakle kasno i nedeterministički, pa se ne tretira kao UI greška
    ///
    /// Namjerno se NE dira <c>SetObserved()</c> i ne uvodi se hitni autosave — spašavanje rada pri padu
    /// ima vlastita pitanja (je li stanje konzistentno, smije li se prepisati valjani autosave, kako ga
    /// sljedeći start prepoznaje) i zaseban je zadatak.
    /// </summary>
    private void InstallGlobalExceptionHandlers(string logDirectory)
    {
        _logDirectory = logDirectory;

        UnhandledException += OnUiUnhandledException;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LogUnexpected("AppDomain.UnhandledException", e.ExceptionObject as Exception);

            // Proces umire ovdje; Window.Closed se NEĆE izvršiti, pa zadnji zapisi inače ostanu u bufferu.
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
            LogUnexpected("TaskScheduler.UnobservedTaskException", e.Exception);

        // Dijagnostika (samo uz INOSTVOR_TRACE=1): svaka iznimka (i uhvaćena) ide u dnevnik, jer nativni pad (CoreMessagingXP, 0xc000027b)
        // ne dolazi do gornjih rukovatelja pa se uzrok ne vidi. Zapis je ograničen na 4 kB stoga po iznimci.
        if (Environment.GetEnvironmentVariable("INOSTVOR_TRACE") == "1")
        {
            AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
            {
                try
                {
                    var text = e.Exception.ToString();
                    Log.Warning("FirstChance {Type}: {Text}", e.Exception.GetType().FullName, text.Length > 4096 ? text[..4096] : text);
                }
                catch (Exception)
                {
                    // dijagnostika ne smije rušiti aplikaciju
                }
            };
        }
    }

    private static void LogUnexpected(string source, Exception? exception)
    {
        // Sam zapis ne smije postati novi izvor pada — mreža bez vlastitog failure patha.
        try
        {
            if (exception is null)
            {
                Log.Error("Neočekivana greška ({Source}) bez objekta iznimke.", source);
                return;
            }

            Log.Error(exception, "Neočekivana greška ({Source}): {Type}", source, exception.GetType().FullName);
        }
        catch (Exception)
        {
            // Logger je otkazao (disk pun, datoteka zaključana). Nema se gdje prijaviti — tišina je
            // ovdje jedina opcija koja ne pogoršava stanje.
        }
    }

    private void OnUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogUnexpected("Application.UnhandledException", e.Exception);

#if DEBUG
        // NAMJERNO se ne postavlja Handled: programska greška mora ostati vidljiva razvoju.
        //
        // Prekid debuggera NE radi ovaj handler — XAML generirani InitializeComponent() (App.g.i.cs) u
        // DEBUG-u sam pretplaćuje UnhandledException i zove Debugger.Break(). Registrira se u konstruktoru
        // App(), dakle PRIJE OnLaunched, pa prvi prekine, a ovaj zatim zapiše u log. Oba su pretplatnika na
        // isti događaj i ne isključuju se. (Ugasiti se može simbolom
        // DISABLE_XAML_GENERATED_BREAK_ON_UNHANDLED_EXCEPTION — ne diramo ga.)
        //
        // Doprinos ove grane u DEBUG-u je dakle ZAPIS, ne prekid.
#else
        // Best-effort containment — NE jamstvo da je nastavak siguran. Stanje aplikacije može biti
        // neispravno, zato poruka to i kaže umjesto da umiruje korisnika.
        e.Handled = true;
        ShowUnexpectedError(e.Exception);
#endif
    }

    /// <summary>
    /// Obavijest korisniku, ali samo ako se do dijaloga može doći SIGURNO: bez hosta ili prozora mreža
    /// šuti prema UI-u (zapis u logu već postoji) umjesto da izazove drugi pad usred obrade prvog.
    /// </summary>
    private void ShowUnexpectedError(Exception? exception)
    {
        try
        {
            if (_host is null || _window?.Content?.XamlRoot is null)
            {
                return;
            }

            var messages = _host.Services.GetService<IMessageService>();
            if (messages is null)
            {
                return;
            }

            var type = exception?.GetType().Name ?? "Nepoznata greška";
            _ = messages.ShowAsync(
                "Neočekivana greška",
                $"Dogodila se neočekivana greška ({type}). Promjene nakon zadnje uspješne radnje možda nisu " +
                $"pouzdane — preporučujemo spremanje pod novim imenom i ponovno pokretanje.\n\nZapis: {_logDirectory}");
        }
        catch (Exception ex)
        {
            LogUnexpected("ShowUnexpectedError", ex);
        }
    }
}
