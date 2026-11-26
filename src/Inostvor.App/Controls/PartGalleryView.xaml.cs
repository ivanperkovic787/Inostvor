using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>Jedna pločica u galeriji dijelova (ADR-019): thumbnail + badge faze + naziv + količina.</summary>
public sealed class PartGalleryTile : INotifyPropertyChanged
{
    private Brush _selectionBrush = new SolidColorBrush(Colors.Transparent);

    public PartGalleryTile(Guid partId, string name, string quantity, string dimensions, string stageTooltip, Brush badgeBrush, ImageSource thumbnail)
    {
        PartId = partId;
        Name = name;
        Quantity = quantity;
        Dimensions = dimensions;
        StageTooltip = stageTooltip;
        BadgeBrush = badgeBrush;
        Thumbnail = thumbnail;
    }

    public Guid PartId { get; }

    public string Name { get; }

    public string Quantity { get; }

    /// <summary>Gabarit „Š × V mm" (ADR-022) — isti izvor kao Properties/nesting.</summary>
    public string Dimensions { get; }

    public string StageTooltip { get; }

    public Brush BadgeBrush { get; }

    public ImageSource Thumbnail { get; }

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
/// Galerija dijelova (ADR-019) — vodoravna traka piktograma nad <see cref="JobViewModel.Parts"/>.
/// Dodatna projekcija; isti <see cref="ISelectionService"/> upravlja odabirom kao i Explorer/Canvas.
/// Sličice se renderiraju iz stvarne geometrije i osvježe na reobradu.
/// </summary>
public sealed partial class PartGalleryView : UserControl
{
    private const int ThumbnailSize = 76;

    private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x7F, 0xFF, 0xD4)); // aktivni: svijetli
    private static readonly Brush SelectedBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0x7F, 0x6E)); // označen: prigušeni teal
    private static readonly Brush UnselectedBrush = new SolidColorBrush(Colors.Transparent);

    /// <summary>Boja pozadine galerije; tekst (nazivi, dimenzije) prati svijetlu/tamnu temu prema svjetlini boje.</summary>
    internal void ApplyBackground(Color color, bool dark)
    {
        GalleryFrame.Background = new SolidColorBrush(color);
        RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
    }

    private readonly JobViewModel _job;
    private readonly ISelectionService _selection;

    public PartGalleryView()
    {
        _job = App.Services.GetRequiredService<JobViewModel>();
        _selection = App.Services.GetRequiredService<ISelectionService>();
        InitializeComponent();
        ScrollBarStyler.MakeThick(GalleryScroll);

        _job.Parts.CollectionChanged += (_, _) => Rebuild();
        _job.Reprocessed += (_, _) => Rebuild();
        _selection.Changed += (_, _) => UpdateSelection();
        Rebuild();
    }

    public ObservableCollection<PartGalleryTile> Tiles { get; } = [];

    private void Rebuild()
    {
        Tiles.Clear();
        foreach (var part in _job.Parts)
        {
            Tiles.Add(new PartGalleryTile(
                part.Part.Id,
                part.Name,
                FormattableString.Invariant($"×{part.Quantity}"),
                part.FootprintLabel,
                part.Badge.Tooltip, // isti izvor kao stablo (ADR-022)
                BadgeColor.Brush(part.Badge.ColorHex),
                ThumbnailRenderer.Render(part.PreviewScene, ThumbnailSize)));
        }

        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var activeId = _selection.Current is Part active ? active.Id : (Guid?)null;
        var selectedIds = _selection.SelectedItems.OfType<Part>().Select(p => p.Id).ToHashSet();
        foreach (var tile in Tiles)
        {
            tile.SelectionBrush =
                tile.PartId == activeId ? ActiveBrush // aktivni crtež (na canvasu) — najjače istaknut
                : selectedIds.Contains(tile.PartId) ? SelectedBrush
                : UnselectedBrush;
        }
    }

    private void OnTileTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not PartGalleryTile tile)
        {
            return;
        }

        var clicked = _job.Parts.FirstOrDefault(p => p.Part.Id == tile.PartId);
        if (clicked is null)
        {
            return;
        }

        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

        if (ctrl)
        {
            ToggleInSelection(clicked.Part);
            return;
        }

        if (shift)
        {
            SelectRangeTo(clicked.Part.Id);
            return;
        }

        _selection.SelectItem(clicked.Part); // običan klik: jedan dio
    }

    /// <summary>Dvoklik na pikogram otvara poziciju u Single Partu (kao dvoklik u stablu).</summary>
    private void OnTileDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not PartGalleryTile tile)
        {
            return;
        }

        var clicked = _job.Parts.FirstOrDefault(p => p.Part.Id == tile.PartId);
        if (clicked is null)
        {
            return;
        }

        _selection.SetActive(clicked.Part);
        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Inostvor.ViewModels.MainViewModel>(App.Services)
            .EnterSinglePartCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// ADR-037 kontekstni ruter (2·C-1): desni-klik na pločicu → dio postaje aktivan (Current, O2 —
    /// NE dira SelectedItems) pa se otvori izbornik modula (Single Part / Uredi·Nesting disabled).
    /// </summary>
    private void OnTileRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not PartGalleryTile tile)
        {
            return;
        }

        var clicked = _job.Parts.FirstOrDefault(p => p.Part.Id == tile.PartId);
        if (clicked is null)
        {
            return;
        }

        _selection.SetActive(clicked.Part); // samo Current, Selection nepromijenjen
        PartModuleContextMenu.ShowFor(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// <summary>Ctrl-klik: dodaj/makni dio iz višestruke selekcije.</summary>
    private void ToggleInSelection(Part part)
    {
        var current = _selection.SelectedItems.OfType<Part>().ToList();
        if (current.RemoveAll(p => p.Id == part.Id) == 0)
        {
            current.Add(part);
        }

        _selection.SetSelection([.. current]);
    }

    /// <summary>Shift-klik: raspon od primarne selekcije do kliknutog dijela (redoslijed galerije).</summary>
    private void SelectRangeTo(Guid clickedId)
    {
        var ids = _job.Parts.Select(p => p.Part.Id).ToList();
        var clickedIdx = ids.IndexOf(clickedId);
        if (clickedIdx < 0)
        {
            return;
        }

        var anchorIdx = _selection.Current is Part anchor ? ids.IndexOf(anchor.Id) : clickedIdx;
        if (anchorIdx < 0)
        {
            anchorIdx = clickedIdx;
        }

        var lo = Math.Min(anchorIdx, clickedIdx);
        var hi = Math.Max(anchorIdx, clickedIdx);
        var range = _job.Parts.Skip(lo).Take(hi - lo + 1).Select(p => (object)p.Part).ToList();
        _selection.SetSelection(range);
    }

}
