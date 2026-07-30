using System.Collections.ObjectModel;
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
}

/// <summary>
/// Čvor Project Explorera (ADR-013) — UNIFORMNO se veže u TreeView (Title/Glyph/Children/
/// IsExpanded), a RAZLIČITOST je u <see cref="Properties"/> (VM za desni Properties panel,
/// selektiran po tipu). Konkretni čvorovi su interni; vanjski svijet (XAML) vidi samo ovo
/// sučelje — novi tip čvora ne širi javnu površinu.
/// </summary>
public interface IExplorerNode
{
    string Title { get; }

    /// <summary>Segoe MDL2 glif ikone čvora.</summary>
    string Glyph { get; }

    ObservableCollection<IExplorerNode> Children { get; }

    bool IsExpanded { get; set; }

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

    public abstract string Title { get; }

    public abstract string Glyph { get; }

    public ObservableCollection<IExplorerNode> Children { get; } = [];

    public virtual object? Properties => null;

    public virtual object? Payload => null;

    public virtual IReadOnlyList<ExplorerCommand> Commands => [];
}
