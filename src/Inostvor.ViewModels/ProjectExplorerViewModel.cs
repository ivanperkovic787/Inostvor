using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels.Explorer;

namespace Inostvor.ViewModels;

/// <summary>
/// Trajni Project Explorer aplikacije (ADR-013 rev.2) — navigacijski hrbat po uzoru na Solution
/// Explorer. Slaže stablo ISKLJUČIVO iz otvorenog skupa providera
/// (<see cref="IExplorerNodeProvider"/>) i izlaže odabrani čvor + njegov Properties VM za desni
/// panel. Ljuska NE poznaje nijedan modulski ViewModel — provideri projiciraju svoje module i
/// sami (u §11.5) nose komande kroz servisni seam. Novi modul = novi provider, nula izmjena ove
/// ljuske.
/// </summary>
public sealed partial class ProjectExplorerViewModel : ObservableObject
{
    private readonly IReadOnlyList<IExplorerNodeProvider> _providers;
    private readonly ISelectionService _selection;
    private bool _syncingSelection;

    internal ProjectExplorerViewModel(IEnumerable<IExplorerNodeProvider> providers, ISelectionService selection)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(selection);
        _providers = providers.OrderBy(p => p.Order).ToList();
        _selection = selection;
        BuildTree();

        // JEDAN smjer istine: SelectionService → zastavice čvorova (IsSelected/IsActive). Svaka
        // promjena (stablo, galerija, canvas) prolazi kroz SelectionService pa se cijelo stablo
        // preračuna. Kvačica NE piše izravno u čvor (OneWay + Click event → ToggleNodeSelection).
        _selection.Changed += (_, _) => RefreshFromSelection();
        RefreshFromSelection();

        // Bilješka 10: tri naredbe trajno vidljive na panelu (import, predlošci, koš). Koš je zasivljen bez odabrane pozicije.
        DeleteSelectedCommand = new AsyncRelayCommand(DeleteSelectedAsync, CanDeleteSelected);
        _selection.Changed += (_, _) =>
        {
            DeleteSelectedCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanDelete));
        };
    }

    /// <summary>Ima li odabrana (aktivna ili označena) pozicija koja se može obrisati — za stanje ikone koša.</summary>
    public bool CanDelete => CanDeleteSelected();

    /// <summary>Uvoz crteža (DXF/DWG): prva komanda sekcije „Pozicije", ili <c>null</c> bez sekcije.</summary>
    public IRelayCommand? ImportDrawingCommand => PositionAddCommands().ElementAtOrDefault(0)?.Command;

    /// <summary>Predlošci (katalog oblika): druga komanda sekcije „Pozicije", ili <c>null</c>.</summary>
    public IRelayCommand? AddShapeCommand => PositionAddCommands().ElementAtOrDefault(1)?.Command;

    /// <summary>Brisanje odabranih pozicija (ista potvrda i put kao Delete i kontekstni izbornik); zasivljeno kad nema odabrane pozicije.</summary>
    public IAsyncRelayCommand DeleteSelectedCommand { get; }

    private bool CanDeleteSelected() => _selection.Current is Part || _selection.SelectedItems.OfType<Part>().Any();

    private async Task DeleteSelectedAsync()
    {
        if (DeleteCurrentPart() is { } task)
        {
            await task.ConfigureAwait(true);
        }
    }

    /// <summary>Komande dodavanja: prva sekcija koja ih nosi (čvor bez payloada, bez komande Obriši).</summary>
    private IReadOnlyList<ExplorerCommand> PositionAddCommands()
    {
        static IReadOnlyList<ExplorerCommand>? Find(IEnumerable<IExplorerNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Payload is null && node.Commands.Count > 0
                    && node.Commands.All(c => c.Title != JobExplorerProvider.DeleteTitle))
                {
                    return node.Commands;
                }

                if (Find(node.Children) is { } inner)
                {
                    return inner;
                }
            }

            return null;
        }

        return Find(RootNodes) ?? [];
    }

    /// <summary>
    /// Klik na kvačicu čvora: doda/makne njegov dio (ili sve dijelove sekcije) iz
    /// <see cref="ISelectionService"/>. Izvedene zastavice se osvježe kroz <see cref="RefreshFromSelection"/>.
    /// </summary>
    public void ToggleNodeSelection(IExplorerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        var targets = new List<Part>();
        CollectPartPayloads(node, targets);
        if (targets.Count == 0)
        {
            return;
        }

        var selected = _selection.SelectedItems.OfType<Part>().ToList();
        var allSelected = targets.All(t => selected.Any(s => s.Id == t.Id));
        if (allSelected)
        {
            selected.RemoveAll(s => targets.Any(t => t.Id == s.Id)); // odznači
        }
        else
        {
            foreach (var t in targets.Where(t => selected.All(s => s.Id != t.Id)))
            {
                selected.Add(t); // označi (bez dupliciranja)
            }
        }

        _selection.SetSelection([.. selected]);
    }

    private static void CollectPartPayloads(IExplorerNode node, List<Part> acc)
    {
        if (node.Payload is Part p)
        {
            acc.Add(p);
        }

        foreach (var child in node.Children)
        {
            CollectPartPayloads(child, acc);
        }
    }

    // ADR-036: sidro za SHIFT-raspon — zadnji „primarni" odabir (jedno-klik ili CTRL-klik).
    private Part? _anchor;

    /// <summary>CTRL-klik: toggle čvora u/iz selekcije (kao kvačica) + pomak sidra na njega.</summary>
    public void ToggleSelect(IExplorerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ToggleNodeSelection(node);
        if (node.Payload is Part part)
        {
            _anchor = part;
        }
    }

    /// <summary>
    /// ADR-037 O2: desni klik na Part → učini ga Current (Active) BEZ mijenjanja Selection. Ne-Part čvor se ignorira.
    /// Pomiče i sidro (daljnji SHIFT širi od ovog Parta). Kontekstni ruter (Uredi/Single Part/Nesting) radi nad Current.
    /// </summary>
    public void SetActivePart(IExplorerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Payload is Part part)
        {
            _selection.SetActive(part);
            _anchor = part;
        }
    }

    /// <summary>
    /// SHIFT-klik: odabir RASPONA Partova od sidra do klik-čvora u redoslijedu stabla (sidro ostaje).
    /// Bez valjanog sidra/cilja → svede se na jedno-select.
    /// </summary>
    public void SelectRange(IExplorerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Payload is not Part target)
        {
            return;
        }

        var order = new List<Part>();
        foreach (var root in RootNodes)
        {
            CollectPartPayloads(root, order);
        }

        var anchor = _anchor ?? _selection.Current as Part ?? target;
        var anchorIndex = order.FindIndex(p => p.Id == anchor.Id);
        var targetIndex = order.FindIndex(p => p.Id == target.Id);
        if (anchorIndex < 0 || targetIndex < 0)
        {
            _selection.SelectItem(target);
            _anchor = target;
            return;
        }

        var lo = Math.Min(anchorIndex, targetIndex);
        var hi = Math.Max(anchorIndex, targetIndex);
        _selection.SetSelection([.. order.GetRange(lo, hi - lo + 1)]); // sidro ostaje za daljnje širenje
    }

    /// <summary>Korijen stabla (jedan „Projekt" čvor sa sekcijama).</summary>
    public ObservableCollection<IExplorerNode> RootNodes { get; } = [];

    /// <summary>
    /// Tipka Delete nad dijelom (job mod i popis grupa u nestingu): izvršava ISTU komandu „Obriši" kao kontekstni
    /// izbornik stabla — ista potvrda, ista višestruka selekcija, isti <c>RemoveParts</c>. Nema drugog puta brisanja.
    /// </summary>
    /// <returns>Zadatak komande (potvrda + brisanje), ili <c>null</c> kad nema odabranog dijela.</returns>
    public Task? DeleteCurrentPart()
    {
        // Označena (kvačicom) pozicija bez aktivne: prva označena postaje aktivna pa se briše kao i kontekstnim izbornikom.
        if (_selection.Current is not Part && _selection.SelectedItems.OfType<Part>().FirstOrDefault() is { } firstChecked)
        {
            _selection.SetActive(firstChecked);
        }

        if (_selection.Current is not Part current
            || FindByPayload(RootNodes, current) is not { } node
            || node.Commands.FirstOrDefault(c => c.Title == JobExplorerProvider.DeleteTitle)?.Command is not IAsyncRelayCommand obrisi
            || !obrisi.CanExecute(null))
        {
            return null;
        }

        return obrisi.ExecuteAsync(null);
    }

    [ObservableProperty]
    private IExplorerNode? _selectedNode;

    /// <summary>Sadržaj desnog Properties panela = Properties odabranog čvora.</summary>
    public object? SelectedProperties => SelectedNode?.Properties;

    partial void OnSelectedNodeChanged(IExplorerNode? value)
    {
        OnPropertyChanged(nameof(SelectedProperties));
        if (!_syncingSelection)
        {
            _selection.SelectItem(value?.Payload); // klik na red = jedno-select (Canvas renderira)
            _anchor = value?.Payload as Part;       // ADR-036: jedno-select postavlja sidro za SHIFT-raspon
        }
    }

    /// <summary>
    /// IZVEDI zastavice svih čvorova iz trenutnog <see cref="ISelectionService"/> stanja: IsSelected =
    /// član selekcije, IsActive = primarni (Current). Sekcija je označena akko su sva djeca-dijelovi
    /// označena. Postavi i primarni čvor (Properties/komande). Jedini pisač zastavica — bez petlji.
    /// </summary>
    private void RefreshFromSelection()
    {
        RefreshNode(RootNodes, _selection.SelectedItems, _selection.Current);

        var current = _selection.Current;
        var node = current is null ? null : FindByPayload(RootNodes, current);

        // Nalaz 10.2 (smoke): OVDJE JE PRIJE STAJAO goli `if (node is not null)`, koji je spajao DVA
        // različita slučaja i u jednom od njih lagao:
        //
        //   (a) odabir POSTOJI u stablu, ali nema Part payload (klik na sekciju „Pozicije"/„Limovi")
        //       → čvor mora OSTATI odabran; TreeView ga postavlja izravno, pa bi čišćenje poništilo klik
        //   (b) odabrani čvor VIŠE NIJE u stablu (otvoren drugi projekt, Undo koji je uklonio dio)
        //       → čvor je mrtav i MORA se očistiti
        //
        // Guard je pokrivao (a), ali je gutao i (b): SelectedNode je ostajao na dijelu iz PRETHODNOG
        // projekta, a `SelectedProperties => SelectedNode?.Properties`, pa je Properties panel nudio
        // uređivanje objekta kojeg u dokumentu nema — nad praznim canvasom.
        if (node is not null)
        {
            _syncingSelection = true;
            SelectedNode = node;
            _syncingSelection = false;
            OnPropertyChanged(nameof(SelectedProperties));
        }
        else
        {
            DropSelectedNodeIfDead();
        }
    }

    /// <summary>
    /// Nalaz 10.2 (smoke #2): čisti primarni čvor čim VIŠE NIJE u stablu. Ne smije ovisiti o redoslijedu
    /// pretplata — <c>JobExplorerProvider</c> i <c>MainViewModel</c> oba slušaju <c>Parts.CollectionChanged</c>,
    /// a MainViewModel je pretplaćen prvi, pa njegov <c>SelectItem(null)</c> odradi PRIJE nego što
    /// <c>SyncParts</c> makne čvor. Zato se isto provjerava i kad se stablo promijeni (vidi BuildTree).
    /// </summary>
    private void DropSelectedNodeIfDead()
    {
        if (SelectedNode is null || Contains(RootNodes, SelectedNode))
        {
            return;
        }

        _syncingSelection = true;
        SelectedNode = null;
        _syncingSelection = false;
        OnPropertyChanged(nameof(SelectedProperties));
    }

    /// <summary>Je li čvor (po referenci) još uvijek dio stabla — razlikuje „nema payload" od „mrtav čvor".</summary>
    private static bool Contains(IEnumerable<IExplorerNode> nodes, IExplorerNode target)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node, target) || Contains(node.Children, target))
            {
                return true;
            }
        }

        return false;
    }

    private static void RefreshNode(IEnumerable<IExplorerNode> nodes, IReadOnlyList<object> selected, object? current)
    {
        foreach (var node in nodes)
        {
            RefreshNode(node.Children, selected, current); // djeca prvo (za stanje sekcije)

            if (node.Payload is Part p)
            {
                node.IsSelected = selected.OfType<Part>().Any(s => s.Id == p.Id);
                node.IsActive = current is Part c && c.Id == p.Id;
            }
            else
            {
                var kids = node.Children.Where(k => k.Payload is Part).ToList();
                node.IsSelected = kids.Count > 0 && kids.All(k => k.IsSelected);
                node.IsActive = false;
            }
        }
    }

    private static IExplorerNode? FindByPayload(IEnumerable<IExplorerNode> nodes, object payload)
    {
        foreach (var node in nodes)
        {
            if (PayloadMatches(node.Payload, payload))
            {
                return node;
            }

            var child = FindByPayload(node.Children, payload);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }

    private static bool PayloadMatches(object? a, object? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        return a is Part pa && b is Part pb && pa.Id == pb.Id;
    }

    private void BuildTree()
    {
        RootNodes.Clear();
        var root = new SectionNode("Projekt", "") { IsExpanded = true };

        foreach (var provider in _providers)
        {
            foreach (var node in provider.CreateNodes())
            {
                root.Children.Add(node);

                // Nalaz 10.2 (smoke #2): sekcije su TRAJNE instance, a njihova djeca se pregrađuju
                // (Clear + Add) kad se dio doda ili obriše. Kad stablo tako izgubi odabrani čvor,
                // Properties mora pustiti mrtvi VM — bez obzira na to tko je prvi vidio promjenu.
                node.Children.CollectionChanged += (_, _) => DropSelectedNodeIfDead();
            }
        }

        RootNodes.Add(root);
        SelectedNode = root;
    }
}
