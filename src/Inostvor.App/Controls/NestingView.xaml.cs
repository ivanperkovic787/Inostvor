using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Rendering;
using Inostvor.ViewModels;
using SkiaSharp;
using Windows.UI;

namespace Inostvor.App.Controls;

/// <summary>
/// Jedna pločica pozicije u Nesting modu. Nastaje u App sloju jer nosi <see cref="ImageSource"/> —
/// isti razlog i isti obrazac kao <see cref="PartGalleryTile"/>.
/// </summary>
public sealed class NestingTile : INotifyPropertyChanged
{
    private Brush _selectionBrush = new SolidColorBrush(Colors.Transparent);

    public NestingTile(Guid partId, string name, string quantity, string reason, string tooltip, ImageSource thumbnail)
    {
        PartId = partId;
        Name = name;
        Quantity = quantity;
        Reason = reason;
        Tooltip = tooltip;
        Thumbnail = thumbnail;
    }

    public Guid PartId { get; }

    public string Name { get; }

    public string Quantity { get; }

    /// <summary>Prazno za klasificirane pozicije.</summary>
    public string Reason { get; }

    public string Tooltip { get; }

    public ImageSource Thumbnail { get; }

    public Visibility ReasonVisibility => Reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Brush SelectionBrush
    {
        get => _selectionBrush;
        set
        {
            if (!ReferenceEquals(_selectionBrush, value))
            {
                _selectionBrush = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectionBrush)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// N2b-1: lim grupe kao klikabilan čip. Drži samo <see cref="StockId"/> — živi <c>SheetStock</c> se
/// razrješava u trenutku klika, nad tada aktualnom zalihom.
/// </summary>
public sealed class NestingSheetChip
{
    public NestingSheetChip(int groupIndex, Guid stockId, string label, bool isOverConsumed, Guid? sheetId = null, string number = "")
    {
        GroupIndex = groupIndex;
        StockId = stockId;
        Label = label;
        IsOverConsumed = isOverConsumed;
        SheetId = sheetId;
        Number = number;
    }

    /// <summary>
    /// N6.1: KONKRETNI materijalizirani lim (<c>NestedSheet.Id</c>) — klik ga otvara po Id-u. <c>null</c> = zaliha još nema
    /// lim ove grupe; klik ga materijalizira postojećim putem (<c>OpenSheetFor</c>).
    /// </summary>
    public Guid? SheetId { get; }

    /// <summary>N6.1: redni broj lima unutar zalihe kroz cijelu grupu (upisan u listić ispred dimenzija); prazno dok lim nije materijaliziran.</summary>
    public string Number { get; }

    public Visibility NumberVisibility => Number.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A1: raspored traži više limova ove zalihe nego što ih ima. Čip to nosi kao diskretan znak.</summary>
    public bool IsOverConsumed { get; }

    public Visibility WarningVisibility => IsOverConsumed ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Iz KOJE grupe je lim kliknut. Varijanta A: lim se otvara u kontekstu grupe, jer isti fizički lim iz
    /// dvije strojne grupe daje dva različita lima u rasporedu. Indeks se razrješava u trenutku klika.
    /// </summary>
    public int GroupIndex { get; }

    public Guid StockId { get; }

    public string Label { get; }
}

/// <summary>Grupa `Stroj · Materijal · Debljina` s pripadajućim pločicama.</summary>
public sealed class NestingGroupTile
{
    public NestingGroupTile(
        int groupId, string title, string total, string requiredArea, string availableArea, string sharedNote,
        string geometryNote, string stockWarning,
        IReadOnlyList<NestingSheetChip> sheets, IReadOnlyList<NestingTile> parts)
    {
        Sheets = sheets;
        SharedNote = sharedNote;
        GroupId = groupId;
        Title = title;
        Total = total;
        RequiredArea = requiredArea;
        AvailableArea = availableArea;
        GeometryNote = geometryNote;
        StockWarning = stockWarning;
        Parts = parts;
    }

    /// <summary>Grupa ima nestanih limova — gumb „Poništi nesting" je inače zasivljen (nema što poništiti).</summary>
    public bool HasSheets => Sheets.Count > 0;

    /// <summary>Ikona gumba ima ugrađene boje, pa je onemogućeno stanje gumba ne prigušuje — prigušuje se izričito.</summary>
    public double ResetIconOpacity => HasSheets ? 1.0 : 0.3;

    /// <summary>
    /// A1: „Raspored traži 3 lima, na zalihi 1" — prazno kad je zaliha dostatna. Stoji uz „Zaliha …", jer
    /// ondje operater i odlučuje hoće li dodati lim ili maknuti komade.
    /// </summary>
    public string StockWarning { get; }

    public Visibility StockWarningVisibility
        => StockWarning.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Indeks grupe u <c>NestingViewModel.Groups</c>. Pločica NE drži referencu na ViewModel grupe — popis se
    /// pregrađuje na svaku promjenu, pa bi držana referenca lako bila zastarjela. Indeks se razrješava u
    /// trenutku klika, nad tada aktualnim popisom.
    /// </summary>
    public int GroupId { get; }

    public string Title { get; }

    public string Total { get; }

    /// <summary>„Potrebno ~3.20 m²" — procjena, ne odluka (vidi <c>NestingGroupViewModel</c>).</summary>
    public string RequiredArea { get; }

    public string AvailableArea { get; }

    /// <summary>„dijeli se s još 1 grupom" — prazno kad grupa zalihu ne dijeli ni s kim.</summary>
    public string SharedNote { get; }

    public Visibility SharedNoteVisibility => SharedNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Prazno kad sve pozicije imaju geometriju.</summary>
    public string GeometryNote { get; }

    public Visibility GeometryNoteVisibility => GeometryNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Limovi grupe — klik otvara canvas tog lima (N2b-1). N6.1 §13: čip po ZALIHI; pojedini limovi su u traci
    /// limova iznad platna.</summary>
    public IReadOnlyList<NestingSheetChip> Sheets { get; }

    public IReadOnlyList<NestingTile> Parts { get; }
}

/// <summary>
/// Nesting N1 — vizualni dio: pločice pozicija po grupama, uz odvojen odjeljak nedefiniranih.
///
/// KLJUČNA RAZLIKA koju ovaj prikaz nosi: definirana pozicija se crta s ispunom, nedefinirana **samo
/// obrisom** — isti oblik, ista sličica, drugi skup slojeva (`ViewportLayers.Geometry` bez `Fill`).
/// Nema drugog renderera ni drugog predloška.
///
/// Selekcija: lijevi klik → <c>SelectItem</c>, desni klik → <c>SetActive</c> + ADR-037 ruter, doslovno kao
/// u galeriji. Postojeći <c>PropertiesView</c> u desnom panelu prati <c>ISelectionService</c> i time se sam
/// osvježi — zato u ruter NIJE dodana stavka „Svojstva": ne bi napravila ništa što desni klik već nije.
/// </summary>
public sealed partial class NestingView : UserControl
{
    private const int ThumbnailSize = 76;

    private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x7F, 0xFF, 0xD4));
    private static readonly Brush SelectedBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0x7F, 0x6E));
    private static readonly Brush UnselectedBrush = new SolidColorBrush(Colors.Transparent);

    private readonly MainViewModel _main;
    private readonly JobViewModel _job;
    private readonly ISelectionService _selection;

    public NestingView()
    {
        _main = App.Services.GetRequiredService<MainViewModel>();
        _job = App.Services.GetRequiredService<JobViewModel>();
        _selection = App.Services.GetRequiredService<ISelectionService>();
        InitializeComponent();

        _main.Nesting.Groups.CollectionChanged += (_, _) => Rebuild();
        _main.Nesting.Unclassified.CollectionChanged += (_, _) => Rebuild();
        _selection.Changed += (_, _) => UpdateSelection();

        Rebuild();
    }

    public ObservableCollection<NestingGroupTile> Groups { get; } = [];

    public ObservableCollection<NestingTile> Unclassified { get; } = [];

    public Visibility UnclassifiedVisibility => Unclassified.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Rebuild()
    {
        Groups.Clear();
        for (var i = 0; i < _main.Nesting.Groups.Count; i++)
        {
            var group = _main.Nesting.Groups[i];

            // A1: prekoračenje po ZALIHI dolazi iz istog izračuna koji nosi i grupa — čip ga samo pokazuje.
            var over = group.StockUsage.Where(u => u.IsOverConsumed).Select(u => u.StockId).ToHashSet();

            Groups.Add(new NestingGroupTile(
                i,
                group.Title,
                $"({group.TotalQuantity} kom)",
                group.RequiredAreaLabel,
                group.AvailableAreaLabel,
                group.SharedNote,
                group.GeometryNote,
                group.StockWarning,
                Chips(i, group, over),
                [.. group.Parts.Select(Tile)]));
        }

        Unclassified.Clear();
        foreach (var part in _main.Nesting.Unclassified)
        {
            Unclassified.Add(Tile(part));
        }

        UnclassifiedPanel.Visibility = UnclassifiedVisibility;
        Bindings.Update();
        UpdateSelection();
    }

    /// <summary>
    /// N6.1: čip po limu S KOMADIMA (<c>NestedSheet.Id</c>), redom rasporeda, s rednim brojem kroz grupu; prazni limovi
    /// zalihe dijele jedan čip bez broja. Zaliha bez lima ove grupe zadržava čip koji lim materijalizira (staro ponašanje).
    /// </summary>
    private List<NestingSheetChip> Chips(int groupIndex, NestingGroupViewModel group, HashSet<Guid> over)
    {
        var limovi = _job.NestingLayout?.Sheets ?? [];
        var chips = new List<NestingSheetChip>();
        var redni = 0;   // redni broj lima kroz CIJELU grupu (1, 2, 3, …), ne po zalihi
        foreach (var stock in group.Sheets)
        {
            var label = SheetFormat.Detail(stock.Width, stock.Height, stock.Quantity);
            var vlastiti = limovi.Where(l => l.MachineId == group.Key.MachineId && l.SheetStockId == stock.Id).ToList();
            if (vlastiti.Count == 0)
            {
                chips.Add(new NestingSheetChip(groupIndex, stock.Id, label, over.Contains(stock.Id)));
                continue;
            }

            // Limovi s komadima: svaki svoj čip, s rednim brojem kroz grupu.
            foreach (var lim in vlastiti.Where(l => l.Placements.Count > 0))
            {
                chips.Add(new NestingSheetChip(
                    groupIndex,
                    stock.Id,
                    label,
                    over.Contains(stock.Id),
                    lim.Id,
                    (++redni).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            // N6.1 (odluka Ivana): PRAZNI limovi iste zalihe = NAJVIŠE JEDAN čip bez broja, koji otvara prvi prazni lim.
            // Samo prikaz — prazni limovi ostaju u rasporedu (nul-točka, margina, razmak), Popuni ih i dalje koristi.
            if (vlastiti.FirstOrDefault(l => l.Placements.Count == 0) is { } prazan)
            {
                chips.Add(new NestingSheetChip(groupIndex, stock.Id, label, over.Contains(stock.Id), prazan.Id));
            }
        }

        return chips;
    }

    private static NestingTile Tile(NestingPartViewModel part)
    {
        // Nedefinirana pozicija: SAMO geometrija. Isti renderer, isti oblik — bez ispune.
        var layers = part.IsClassified ? (ViewportLayers?)null : ViewportLayers.Geometry;
        var tooltip = part.IsClassified ? part.Item.Badge.Tooltip : part.Reason;

        // Definirana pozicija nosi SVOJU boju (PartColor), istu onu koju će imati i na limu.
        // Nedefinirana ne dobiva nikakvu — sloj `Fill` joj je ionako ugašen.
        var fill = part.IsClassified ? PartColor.For(part.Item.Part.Id) : (SKColor?)null;

        return new NestingTile(
            part.Item.Part.Id,
            part.Item.Name,
            part.QuantityLabel,
            part.Reason,
            tooltip,
            ThumbnailRenderer.Render(
                part.Item.PreviewScene, ThumbnailSize, layers, SKColors.Transparent, fill));
    }

    private void UpdateSelection()
    {
        var activeId = _selection.Current is Part active ? active.Id : (Guid?)null;
        var selectedIds = _selection.SelectedItems.OfType<Part>().Select(p => p.Id).ToHashSet();

        foreach (var tile in Groups.SelectMany(g => g.Parts).Concat(Unclassified))
        {
            tile.SelectionBrush =
                tile.PartId == activeId ? ActiveBrush
                : selectedIds.Contains(tile.PartId) ? SelectedBrush
                : UnselectedBrush;
        }
    }

    /// <summary>
    /// Klik na pločicu — ISTA pravila kao galerija (ADR-036): Ctrl = dodaj/makni, Shift = raspon od aktivnog do
    /// kliknutog (redoslijedom pločica u ovom prikazu), običan klik = jedan dio. Bez toga Delete na popisu grupa
    /// nije mogao brisati više dijelova odjednom (nalaz Ivana).
    /// </summary>
    private void OnTileTapped(object sender, TappedRoutedEventArgs e)
    {
        if (Resolve(sender) is not { } part)
        {
            return;
        }

        e.Handled = true; // klik na pločicu ne smije stići do pozadine (ona poništava odabir)
        if (IsKeyDown(Windows.System.VirtualKey.Control))
        {
            var odabrani = _selection.SelectedItems.OfType<Part>().ToList();
            if (odabrani.RemoveAll(p => p.Id == part.Id) == 0)
            {
                odabrani.Add(part);
            }

            _selection.SetSelection([.. odabrani]);
            return;
        }

        if (IsKeyDown(Windows.System.VirtualKey.Shift))
        {
            var redom = Groups.SelectMany(g => g.Parts).Concat(Unclassified).Select(t => t.PartId).ToList();
            var kliknut = redom.IndexOf(part.Id);
            var sidro = _selection.Current is Part aktivni ? redom.IndexOf(aktivni.Id) : -1;
            if (kliknut >= 0)
            {
                sidro = sidro < 0 ? kliknut : sidro;
                var raspon = redom
                    .Skip(Math.Min(sidro, kliknut))
                    .Take(Math.Abs(kliknut - sidro) + 1)
                    .Select(id => _job.Parts.FirstOrDefault(p => p.Part.Id == id)?.Part)
                    .OfType<object>()
                    .ToList();
                _selection.SetSelection(raspon);
                return;
            }
        }

        _selection.SelectItem(part);
    }

    /// <summary>
    /// Klik u prazan prostor popisa: poništi odabir pozicija. Odabir je zajednički (ISelectionService), pa se kvačice
    /// u stablu JOB-a i istaknute pločice gase zajedno — prije je odabir iz Nestinga ostajao u stablu.
    /// </summary>
    private void OnBackgroundTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.Handled || e.OriginalSource is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
        {
            return;
        }

        if (_selection.SelectedItems.Count > 0 || _selection.Current is not null)
        {
            _selection.SelectItem(null);
        }
    }

    private static bool IsKeyDown(Windows.System.VirtualKey key)
        => Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>
    /// ADR-037 ruter, isti kao u galeriji: desni klik → dio postaje Current (O2 — ne dira SelectedItems) →
    /// izbornik modula. Properties panel se pritom sam osvježi, jer prati istu selekciju.
    /// </summary>
    private void OnTileRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || Resolve(sender) is not { } part)
        {
            return;
        }

        _selection.SetActive(part);
        PartModuleContextMenu.ShowFor(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// <summary>Dvoklik na pikogram otvara poziciju u Single Partu (isti ulaz kao desni klik → Single Part).</summary>
    private void OnTileDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (Resolve(sender) is not { } part)
        {
            return;
        }

        _selection.SetActive(part);
        App.Services.GetRequiredService<MainViewModel>().EnterSinglePartCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// „Poništi nesting" grupe s popisa limova. Grupa se razrješava SADA po indeksu (kao kod „+ Dodaj lim"); ako je popis u
    /// međuvremenu promijenjen ili grupa nema nestanih limova, ne radi se ništa. Traži potvrdu; Undo vraća.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void event handler: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void OnResetGroupNestingClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: int index })
            {
                return;
            }

            var groups = _main.Nesting.Groups;
            if (index < 0 || index >= groups.Count)
            {
                return;
            }

            var group = groups[index];
            var upozorenje = _main.Nesting.ResetGroupNestingWarning(group);
            if (upozorenje is null)
            {
                return;
            }

            var potvrda = await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>()
                .ConfirmAsync("Poništi nesting grupe", upozorenje).ConfigureAwait(true);
            if (potvrda)
            {
                _main.Nesting.ResetGroupNesting(group);
            }
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<NestingView>>()
                .LogError(ex, "Poništavanje nestinga grupe nije uspjelo.");
        }
    }

    /// <summary>
    /// N2a: „+ Dodaj lim". Indeks se razrješava SADA, nad aktualnim popisom grupa — ako se popis u
    /// međuvremenu promijenio (uvoz, promjena klasifikacije), grupa pod tim indeksom više ne mora postojati
    /// i tada se ne radi ništa, umjesto da se lim doda u krivu grupu.
    ///
    /// <c>async void</c> je neizbježan (Click handler), zato je CIJELO tijelo u try/catch — isti obrazac kao
    /// <see cref="PartModuleContextMenu"/>: iznimka odavde bi inače tvrdo srušila proces.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void event handler: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void OnAddSheetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: int index })
            {
                return;
            }

            var groups = _main.Nesting.Groups;
            if (index < 0 || index >= groups.Count)
            {
                return;
            }

            await _main.Nesting.AddSheetCommand.ExecuteAsync(groups[index]).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<NestingView>>()
                .LogError(ex, "Dodavanje lima u Nestingu nije uspjelo.");
        }
    }

    /// <summary>
    /// N2b-1 (varijanta A): klik na lim otvara njegov canvas U KONTEKSTU GRUPE iz koje je kliknut. I grupa i
    /// zaliha razrješavaju se SADA, nad aktualnim stanjem — čip drži samo indeks i Id, pa ako se popis u
    /// međuvremenu promijenio, radnja se jednostavno ne dogodi umjesto da otvori krivi lim.
    /// </summary>
    private void OnSheetChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NestingSheetChip chip })
        {
            OpenChip(chip);
        }
    }

    /// <summary>
    /// N6.1: desni klik na čip — Otvori lim / Obriši zalihu. Izbornik se gradi u kodu (bez flyouta u predlošku).
    /// </summary>
    private void OnSheetChipRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NestingSheetChip chip } element)
        {
            return;
        }

        var otvori = new MenuFlyoutItem { Text = "Otvori lim", Icon = new FontIcon { Glyph = "\uE8E5" } };
        otvori.Click += (_, _) => OpenChip(chip);

        var obrisi = new MenuFlyoutItem
        {
            Text = "Obriši zalihu…",
            Icon = new FontIcon { Glyph = "\uE74D" },
            IsEnabled = _main.Nesting.CanRemoveSheetStock(chip.StockId),
        };
        obrisi.Click += (_, _) => RemoveStock(chip.StockId);

        var izbornik = new MenuFlyout();
        izbornik.Items.Add(otvori);
        izbornik.Items.Add(new MenuFlyoutSeparator());

        // Čip materijaliziranog lima: uklanjanje baš tog lima (zaliha ostaje).
        if (chip.SheetId is { } sheetId)
        {
            var ukloni = new MenuFlyoutItem
            {
                Text = "Ukloni lim iz rasporeda…",
                Icon = new FontIcon { Glyph = "\uE738" },
                IsEnabled = _main.Nesting.CanRemoveNestedSheet(sheetId),
            };
            ukloni.Click += (_, _) => RemoveSheet(sheetId);
            izbornik.Items.Add(ukloni);
        }

        izbornik.Items.Add(obrisi);
        izbornik.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz izbornika: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void RemoveStock(Guid stockId)
    {
        try
        {
            var upozorenje = _main.Nesting.SheetStockRemovalWarning(stockId);
            if (upozorenje is null)
            {
                return;
            }

            var potvrda = await App.Services.GetRequiredService<IMessageService>()
                .ConfirmAsync("Obriši zalihu", upozorenje).ConfigureAwait(true);

            if (potvrda)
            {
                _main.Nesting.RemoveSheetStock(stockId);
            }
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<NestingView>>()
                .LogError(ex, "Brisanje zalihe u Nestingu nije uspjelo.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz izbornika: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void RemoveSheet(Guid sheetId)
    {
        try
        {
            var upozorenje = _main.Nesting.NestedSheetRemovalWarning(sheetId);
            if (upozorenje is null)
            {
                return;
            }

            var potvrda = await App.Services.GetRequiredService<IMessageService>()
                .ConfirmAsync("Ukloni lim iz rasporeda", upozorenje).ConfigureAwait(true);

            if (potvrda)
            {
                _main.Nesting.RemoveNestedSheet(sheetId);
            }
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<NestingView>>()
                .LogError(ex, "Uklanjanje lima iz rasporeda nije uspjelo.");
        }
    }

    private void OpenChip(NestingSheetChip chip)
    {
        var groups = _main.Nesting.Groups;
        if (chip.GroupIndex < 0 || chip.GroupIndex >= groups.Count)
        {
            return;
        }

        // N6.1: materijalizirani lim se otvara po STABILNOM Id-u; zaliha bez lima ide starim putem (materijalizacija).
        if (chip.SheetId is { } sheetId)
        {
            _main.Nesting.OpenSheetById(sheetId);
            return;
        }

        var stock = _job.Sheets.FirstOrDefault(s => s.Id == chip.StockId);
        if (stock is not null)
        {
            _main.Nesting.OpenSheetFor(groups[chip.GroupIndex], stock);
        }
    }

    /// <summary>Pločica → ŽIVI <c>Part</c> iz posla (pločica drži samo Id).</summary>
    private Part? Resolve(object sender)
        => sender is FrameworkElement { DataContext: NestingTile tile }
            ? _job.Parts.FirstOrDefault(p => p.Part.Id == tile.PartId)?.Part
            : null;
}
