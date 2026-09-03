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

    public App()
    {
        InitializeComponent();
    }

    /// <summary>DI kontejner — koristi ga isključivo kompozicijski korijen (MainWindow, budući Views).</summary>
    public static IServiceProvider Services => ((App)Current)._host!.Services;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var messenger = WeakReferenceMessenger.Default;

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
        builder.Services.AddSingleton<IReportContributor, JobSummaryContributor>();
        builder.Services.AddSingleton<IReportContributor, JobWarningsContributor>();
        builder.Services.AddSingleton<IReportContributor, SheetUtilizationContributor>();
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
        builder.Services.AddSingleton<IMessageService>(
            new MessageService(() => ((App)Current)._window?.Content?.XamlRoot));
        // ADR-037 §5: birač pozicije za ulaz u Single Part mode (kad selekcija nije jednoznačna).
        builder.Services.AddSingleton<ISinglePartPicker>(
            new SinglePartPicker(() => ((App)Current)._window?.Content?.XamlRoot));

        // ADR-017 Faza B: vizualni katalog oblika (piktogrami). ViewModel gradi preview scene iz
        // Generate(Default); picker ih renderira u sličice i prikaže dijalog.
        builder.Services.AddTransient<ShapeCatalogViewModel>();
        builder.Services.AddSingleton<IShapeCatalogPicker>(sp => new ShapeCatalogPicker(
            () => sp.GetRequiredService<ShapeCatalogViewModel>(),
            () => ((App)Current)._window?.Content?.XamlRoot));

        // ADR-033 korak 4: dijalog klasifikacije uvoza (Stroj/Materijal/Debljina/Količina).
        builder.Services.AddSingleton<IImportClassificationDialog>(sp => new ImportClassificationDialog(
            sp.GetRequiredService<IMachineProfileRepository>(),
            sp.GetRequiredService<ITechnologyRepository>(),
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

        // Jednokratno čišćenje: EC300 kontroler je povučen (loše iskustvo) — ukloni ga i iz
        // postojeće biblioteke, ne samo iz seed-liste za nove instalacije.
        foreach (var stale in machines.GetAll().Where(m => m.PostProcessorId == "inostvor.post.ec300").ToList())
        {
            machines.Delete(stale.Id);
        }

        // Auto Save: sentinel označava aktivnu sesiju; uredan izlaz ga briše.
        _host.Services.GetRequiredService<IAutoSaveService>().MarkSessionStart();

        _window = new MainWindow();
        _window.Closed += (_, _) =>
        {
            _host.StopAsync().GetAwaiter().GetResult();
            _host.Dispose();
            Log.CloseAndFlush();
        };
        _window.Activate();
    }
}
