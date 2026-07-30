using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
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
    public PropertiesView()
    {
        ViewModel = App.Services.GetRequiredService<ProjectExplorerViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        UpdateContent();
    }

    public ProjectExplorerViewModel ViewModel { get; }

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
        var value = ViewModel.SelectedProperties;
        DispatcherQueue.TryEnqueue(() => Host.Content = value);
    }
}
