using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Inostvor.Rendering;
using Inostvor.ViewModels;
using SkiaSharp;
using Windows.UI;

namespace Inostvor.App.Controls;

/// <summary>Jedna pozicija u traci ispod lima. Nastaje u App sloju jer nosi <see cref="ImageSource"/>.</summary>
public sealed class SheetStripTile
{
    public SheetStripTile(
        int index, string name, string count, string tooltip, bool isComplete, ImageSource thumbnail)
    {
        Index = index;
        Name = name;
        Count = count;
        Tooltip = tooltip;
        IsComplete = isComplete;
        Thumbnail = thumbnail;
    }

    /// <summary>Redni broj u <c>NestingViewModel.OpenSheetParts</c>; razrješava se u trenutku klika.</summary>
    public int Index { get; }

    public string Name { get; }

    /// <summary>„8/0" — traženo / postavljeno.</summary>
    public string Count { get; }

    public string Tooltip { get; }

    public bool IsComplete { get; }

    /// <summary>Smije li se postaviti još jedan komad — granica je ukupna količina posla.</summary>
    public bool CanPlace => !IsComplete;

    public ImageSource Thumbnail { get; }

    /// <summary>
    /// Sve postavljeno → zeleno. Inače neutralno; nije greška, samo još nije gotovo.
    ///
    /// Zeleno je prije bilo pretamno da se razlikuje od sive — na svijetloj traci razlika se jedva vidjela.
    /// Sama boja ionako nije dovoljna: dovršenost nosi i kvačica u <see cref="Count"/> i zasivljena pločica.
    /// </summary>
    public Brush CountBrush => IsComplete
        ? new SolidColorBrush(Color.FromArgb(0xFF, 0x0F, 0x7B, 0x3F))
        : new SolidColorBrush(Colors.Gray);

    /// <summary>
    /// Dovršeno → deblji tekst, uz kvačicu i zasivljenu pločicu.
    /// Tip je <c>Windows.UI.Text.FontWeight</c>; <c>Microsoft.UI.Text.FontWeights</c> samo daje vrijednosti.
    /// </summary>
    public Windows.UI.Text.FontWeight CountWeight => IsComplete
        ? Microsoft.UI.Text.FontWeights.Bold
        : Microsoft.UI.Text.FontWeights.SemiBold;
}

/// <summary>
/// N2b-1 (varijanta A): traka pozicija GRUPE otvorenog lima, ispod canvasa.
///
/// Prikazuje SAMO pozicije grupe iz koje je lim otvoren — ne sve pozicije tog materijala i debljine. Dvije
/// grupe koje se razlikuju samo po stroju dijele zalihu, ali ne i lim: na jednom limu smiju biti pozicije
/// samo jednog stroja, pa traka ne smije nuditi tuđe.
///
/// Sličice idu kroz <see cref="ThumbnailRenderer"/> s <see cref="PartColor"/> bojom — isti put kao u popisu
/// grupa, pa je pozicija u popisu i u traci vizualno ista.
///
/// OPSEG: samo prikaz. Nema povlačenja, hit-testa ni placementa — to je N2b-2.
/// </summary>
public sealed partial class SheetPartStrip : UserControl
{
    private const int ThumbnailSize = 64;

    private readonly NestingViewModel _nesting;

    public SheetPartStrip()
    {
        _nesting = App.Services.GetRequiredService<MainViewModel>().Nesting;
        InitializeComponent();
        ScrollBarStyler.MakeThick(StripScroll);
        StripScroll.AddHandler(
            UIElement.RightTappedEvent,
            new Microsoft.UI.Xaml.Input.RightTappedEventHandler(OnTileRightTapped),
            handledEventsToo: true);

        _nesting.OpenSheetParts.CollectionChanged += (_, _) => Rebuild();
        Rebuild();
    }

    public ObservableCollection<SheetStripTile> Parts { get; } = [];

    /// <summary>
    /// N2b-2: klik = stavi JEDAN komad na otvoreni lim. Indeks se razrješava sada, nad aktualnim popisom —
    /// ako se traka u međuvremenu promijenila, radnja se ne dogodi umjesto da postavi krivu poziciju.
    /// </summary>
    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int index }
            || index < 0 || index >= _nesting.OpenSheetParts.Count)
        {
            return;
        }

        _nesting.PlaceOnOpenSheet(_nesting.OpenSheetParts[index]);
    }

    /// <summary>Desni klik na pikogram: izbornik modula (Single Part, Uredi u CAD-u…). Klik/dvoklik i dalje slažu komade na lim.</summary>
    private void OnTileRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        // Slušamo na cijeloj traci (handledEventsToo): zasivljen gumb (sve postavljeno) i Button općenito
        // ne propuštaju RightTapped do pločice, pa je izbornik ranije izostajao. Pločica se traži uz vizualno stablo.
        DependencyObject? node = e.OriginalSource as DependencyObject;
        FrameworkElement? element = null;
        while (node is not null)
        {
            if (node is FrameworkElement { Tag: int } fe && fe is StackPanel)
            {
                element = fe;
                break;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        if (element is not { Tag: int index }
            || index < 0 || index >= _nesting.OpenSheetParts.Count)
        {
            return;
        }

        App.Services.GetRequiredService<ISelectionService>().SetActive(_nesting.OpenSheetParts[index].Item.Part);
        PartModuleContextMenu.ShowFor(element, e.GetPosition(element));
        e.Handled = true;
    }

    private void Rebuild()
    {
        Parts.Clear();
        for (var i = 0; i < _nesting.OpenSheetParts.Count; i++)
        {
            var part = _nesting.OpenSheetParts[i];
            Parts.Add(new SheetStripTile(
                i,
                part.Item.Name,
                // Kvačica je najjasniji signal dovršenosti — boja sama nije dovoljna (nalaz iz aplikacije).
                part.IsComplete ? $"✓ {part.CountLabel}" : part.CountLabel,
                $"{part.Item.Name} — traženo {part.Required}, postavljeno {part.Placed}",
                part.IsComplete,
                ThumbnailRenderer.Render(
                    part.Item.PreviewScene, ThumbnailSize, layers: null, background: SKColors.Transparent,
                    fill: PartColor.For(part.Item.Part.Id))));
        }
    }
}
