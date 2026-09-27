using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Sdk.Post;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// Desni Properties panel (ADR-013 rev.2 §7) — prikazuje Properties odabranog čvora kroz
/// <see cref="PropertiesTemplateSelector"/> (po tipu modela). Prati istu instancu
/// <see cref="ProjectExplorerViewModel"/> kao stablo (singleton), pa se mijenja s odabirom.
///
/// Na svaku promjenu selekcije FORSIRA svjež uređivač (Content = null → nova vrijednost).
/// Bez toga WinUI ContentControl recikilira isti NumberBox/TextBox pa NECOMMITANA tipkana
/// vrijednost (bez Entera) „procuri" u novi dio — ovime se odbaci, ne prelije.
/// </summary>
public sealed partial class PropertiesView : UserControl
{
    private readonly JobViewModel _job;
    private readonly ISelectionService _selection;

    public PropertiesView()
    {
        ViewModel = App.Services.GetRequiredService<ProjectExplorerViewModel>();
        Main = App.Services.GetRequiredService<MainViewModel>();
        _job = App.Services.GetRequiredService<JobViewModel>();
        _selection = App.Services.GetRequiredService<ISelectionService>();
        InitializeComponent();
        ScrollOverflowIndicator.Attach(Scroller, MoreBelow); // 10.3
        ViewModel.PropertyChanged += OnViewModelChanged;
        _selection.Changed += (_, _) => UpdateContent(); // ADR-036: > 1 Part → Properties nad selekcijom
        UpdateContent();
    }

    public ProjectExplorerViewModel ViewModel { get; }

    /// <summary>ADR-027: operaterska pauza (globalna politika posla) — trajni podnožak Properties panela.</summary>
    public MainViewModel Main { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectExplorerViewModel.SelectedProperties) or null)
        {
            UpdateContent();
        }
    }

    private void UpdateContent()
    {
        // Očisti sad (stari uređivač se ukloni), a novi sadržaj postavi u SLJEDEĆEM ticku —
        // inače ContentControl u istom prolazu vidi samo zadnju vrijednost i recikilira isti
        // NumberBox s necommitanom tipkanom vrijednošću (koja bi „procurila" u novi dio).
        Host.Content = null;
        var value = ResolveContent();
        DispatcherQueue.TryEnqueue(() => Host.Content = value);
    }

    /// <summary>
    /// ADR-036: > 1 odabrani Part → <see cref="SelectionPropertiesViewModel"/> (agregat + Mixed + batch);
    /// inače Properties primarnog čvora (jedan Part/Sheet/…), kao dosad.
    /// </summary>
    private object? ResolveContent()
    {
        var parts = _selection.SelectedItems.OfType<Part>().ToList();
        if (parts.Count > 1)
        {
            var items = _job.Parts.Where(item => parts.Exists(p => p.Id == item.Part.Id)).ToList();
            if (items.Count > 1)
            {
                return new SelectionPropertiesViewModel(_job, items);
            }
        }

        // E1b-0: profil stroja ide kroz edit-buffer (na `init` svojstva se ne može vezati TwoWay).
        //
        // NAPOMENA O UDVAJANJU: identična odluka stoji i u `PropertiesPanelViewModel.Resolve()`. Panel VM
        // je testiran, ali ga ovaj pogled NE koristi — sam razrješava sadržaj. Zato se svaka promjena
        // mora napraviti na oba mjesta dok se udvajanje ne ukloni (zasebna stavka); prvi put je i
        // otkriveno tako što su testovi bili zeleni, a sučelje nepromijenjeno.
        return ViewModel.SelectedProperties is MachineProfile machine
            ? new MachineProfileEditorViewModel(
                machine,
                App.Services.GetRequiredService<IMachineProfileRepository>(),
                App.Services.GetRequiredService<IPostProcessorCatalog>().Plugins
                    .Select(p => new PostProcessorOption(p.Id, p.DisplayName))
                    .ToList())
            : ViewModel.SelectedProperties;
    }
}
