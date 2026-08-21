using Inostvor.ViewModels.Explorer;
using Inostvor.ViewModels.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.ViewModels;

/// <summary>
/// Registracija Project Explorer sloja (ADR-013). Provideri i model čvorova su INTERNAL —
/// kompozicijski korijen ih ne vidi; vidi samo <see cref="ProjectExplorerViewModel"/> (javan)
/// i ovu jedinu ulaznu točku. Novi modul dodaje svoj <c>IExplorerNodeProvider</c> ovdje (ili
/// vlastitom ekstenzijom) bez izmjene ljuske.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorExplorer(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IExplorerNodeProvider, JobExplorerProvider>();
        services.AddSingleton<IExplorerNodeProvider, LibraryExplorerProvider>();
        services.AddSingleton<IExplorerNodeProvider, ReportExplorerProvider>();

        // Zajednička selekcija (ADR-013 rev.2 §11.3) — Explorer postavlja, Canvas čita.
        services.AddSingleton<ISelectionService, SelectionService>();

        // Interni konstruktor → konstruiramo kroz factory unutar ovog assemblyja. Ljuska prima
        // SAMO provider skup + selekciju; svaki provider svoje ovisnosti (JobViewModel,
        // repozitoriji) dobiva sam preko DI (ADR-013 rev.2, načelo #4).
        services.AddSingleton(sp => new ProjectExplorerViewModel(
            sp.GetServices<IExplorerNodeProvider>(),
            sp.GetRequiredService<ISelectionService>()));

        // Desni Workspace (TabControl) — otvoren skup panela (ADR-013 rev.2 §11.4). Properties je
        // selection-driven; Validation/Review dolaze kao dodatni provideri pri MainWindow integraciji.
        services.AddSingleton<IWorkspacePanelProvider, PropertiesPanelProvider>();
        services.AddSingleton<IWorkspacePanelProvider, ValidationPanelProvider>();

        // ADR-032: „Single Part" tab — akcijski proizvodni tok (sibling Propertiesu/Validationu).
        // Tvornica spaja stabilne workflow servise; panel bira odabranu poziciju. Bez domenske logike u UI.
        services.AddSingleton<SinglePartViewModelFactory>();
        services.AddSingleton<IWorkspacePanelProvider, SinglePartPanelProvider>();

        services.AddSingleton(sp => new WorkspaceViewModel(sp.GetServices<IWorkspacePanelProvider>()));

        return services;
    }
}
