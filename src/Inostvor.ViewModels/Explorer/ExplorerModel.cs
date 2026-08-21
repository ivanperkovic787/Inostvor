using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Inostvor.ViewModels.Explorer;

/// <summary>
/// Jedna kontekstna akcija čvora (Dodaj DXF, Dodaj oblik, Obriši…) — naslov + ikona +
/// naredba. Prikazuje se u toolbaru iznad stabla i u desni-klik izborniku (ADR-013).
/// </summary>
public sealed class ExplorerCommand
{
    public ExplorerCommand(string title, string glyph, Action execute)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(glyph);
        ArgumentNullException.ThrowIfNull(execute);
        Title = title;
        Glyph = glyph;
        Command = new RelayCommand(execute);
    }

    /// <summary>Asinkrona komanda (file picker, potvrde…) — servisni seam (ADR-013 rev.2 §11.5).</summary>
    public ExplorerCommand(string title, string glyph, Func<Task> executeAsync)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(glyph);
        ArgumentNullException.ThrowIfNull(executeAsync);
        Title = title;
        Glyph = glyph;
        Command = new AsyncRelayCommand(executeAsync);
    }

    public string Title { get; }

    /// <summary>Segoe MDL2 glif (npr. "").</summary>
    public string Glyph { get; }

    public IRelayCommand Command { get; }

    /// <summary>
    /// Podkomande (padajući izbornik). Prazno = obična komanda-gumb; neprazno = komanda otvara
    /// izbornik svojih <see cref="Items"/> (rekurzivno — kategorija pa oblici). ADR-017 A5.
    /// </summary>
    public IReadOnlyList<ExplorerCommand> Items { get; init; } = [];

    /// <summary>Ima li podkomande (renderira se kao padajući gumb).</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>Nema podkomandi (obična komanda-gumb).</summary>
    public bool IsLeaf => Items.Count == 0;
}

/// <summary>
/// Čvor Project Explorera (ADR-013) — UNIFORMNO se veže u TreeView (Title/Glyph/Children/
/// IsExpanded), a RAZLIČITOST je u <see cref="Properties"/> (VM za desni Properties panel,
/// selektiran po tipu). Konkretni čvorovi su interni; vanjski svijet (XAML) vidi samo ovo
/// sučelje — novi tip čvora ne širi javnu površinu.
/// </summary>
public interface IExplorerNode : INotifyPropertyChanged
{
    string Title { get; }

    /// <summary>Segoe MDL2 glif ikone čvora.</summary>
    string Glyph { get; }

    ObservableCollection<IExplorerNode> Children { get; }

    bool IsExpanded { get; set; }

    /// <summary>Je li čvor označen (kvačica/miš) — višestruka selekcija stabla (sinkr. sa SelectionService).</summary>
    bool IsSelected { get; set; }

    /// <summary>Je li ovo AKTIVNI čvor (primarni/Current — crtež prikazan na canvasu). Za isticanje.</summary>
    bool IsActive { get; set; }

    /// <summary>Ima li čvor kvačicu za višestruki odabir — SAMO dijelovi (ne sekcije/tehnologije/limovi).</summary>
    bool IsCheckable { get; }

    /// <summary>VM koji desni Properties panel prikazuje kad je čvor odabran; null = nema.</summary>
    object? Properties { get; }

    /// <summary>
    /// GOLI backend model koji čvor predstavlja (Part/Sheet/…) — za selekciju i Canvas
    /// (ADR-013 rev.2): SelectionService i ICanvasRenderer rade po tipu payloada, bez
    /// poznavanja tipa čvora. null za strukturne čvorove (sekcije) i one bez crteža.
    /// </summary>
    object? Payload { get; }

    /// <summary>Kontekstne akcije (toolbar + desni klik).</summary>
    IReadOnlyList<ExplorerCommand> Commands { get; }

    /// <summary>Vizualni badge statusa (ADR-022) — samo za dijelove; null za sekcije/limove i sl.</summary>
    PartBadge? Badge { get; }
}

/// <summary>
/// Zajednička baza čvorova: <see cref="IsExpanded"/> obavještava (TwoWay u TreeView),
/// <see cref="Children"/> je živa kolekcija. Podrazredi definiraju Title/Glyph i po
/// potrebi Properties/Commands. Interno — samo <see cref="IExplorerNode"/> je javno.
/// </summary>
internal abstract partial class ExplorerNode : ObservableObject, IExplorerNode
{
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isActive;

    public abstract string Title { get; }

    public abstract string Glyph { get; }

    public ObservableCollection<IExplorerNode> Children { get; } = [];

    public virtual object? Properties => null;

    public virtual object? Payload => null;

    public virtual IReadOnlyList<ExplorerCommand> Commands => [];

    public virtual PartBadge? Badge => null;

    public virtual bool IsCheckable => false;
}
