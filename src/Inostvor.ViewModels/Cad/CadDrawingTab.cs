using System.ComponentModel;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Jedan otvoreni CAD crtež (kartica). Dokument nosi VLASTITU povijest Undo/Redo i Dirty status (<see cref="CadDocument"/>),
/// a kartica pamti stanje rada koje nije u dokumentu: pogled, povijest pogleda, odabir, aktivni sloj, vrste snapa, naredbeni
/// log i obavijesti. Pregledač ima uvijek samo JEDNU aktivnu karticu; ostale mirnuju sa spremljenim stanjem.
/// </summary>
public sealed class CadDrawingTab : INotifyPropertyChanged
{
    internal CadDrawingTab(CadDocument document)
    {
        Document = document;
        document.StateChanged += OnDocumentStateChanged;
    }

    /// <summary>Dokument ove kartice (model s vlastitom poviješću Undo/Redo).</summary>
    public CadDocument Document { get; private set; }

    /// <summary>Naziv za zaglavlje kartice: datoteka na koju je crtež vezan, inače izvor, inače „Bez naziva".</summary>
    public string Title
        => Path.GetFileName(Document.FilePath ?? Document.SourcePath) is { Length: > 0 } name ? name : "Bez naziva";

    /// <summary>Putanja za prikaz (radna datoteka, inače izvor; prazno za novi crtež).</summary>
    public string DisplayPath => Document.FilePath ?? Document.SourcePath ?? string.Empty;

    /// <summary>Crtež ima nespremljene promjene.</summary>
    public bool IsDirty => Document.IsDirty || Document.ViewChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ---- spremljeno stanje rada (samo dok kartica nije aktivna) ----

    internal CadSceneResult? Built { get; set; }

    internal string UnsupportedNotice { get; set; } = string.Empty;

    internal string WarningsText { get; set; } = string.Empty;

    internal string HudName { get; set; } = string.Empty;

    internal string HudFootprint { get; set; } = string.Empty;

    internal string HudStage { get; set; } = string.Empty;

    internal bool HasView { get; set; }

    internal Point2 ViewCenter { get; set; }

    internal double ViewScale { get; set; } = 1.0;

    internal List<(Point2 Center, double Scale)> ViewHistory { get; } = [];

    internal int[] SelectionIds { get; set; } = [];

    internal string? ActiveLayerName { get; set; }

    internal string? PreviousLayerName { get; set; }

    internal string? DimStyleName { get; set; }

    internal CadSnapKinds? SnapKinds { get; set; }

    internal List<string> CommandLog { get; } = [];

    internal Point2? LastPoint { get; set; }

    internal string SaveStatus { get; set; } = string.Empty;

    /// <summary>Zamjena dokumenta u istoj kartici (Otvori/Novi crtež bez nove kartice): spremljeno stanje rada vrijedilo je za stari dokument.</summary>
    internal void Rebind(CadDocument document)
    {
        if (ReferenceEquals(Document, document))
        {
            return;
        }

        Document.StateChanged -= OnDocumentStateChanged;
        Document = document;
        document.StateChanged += OnDocumentStateChanged;
        ResetSavedState();
        RaiseAll();
    }

    internal void Detach() => Document.StateChanged -= OnDocumentStateChanged;

    internal void ResetSavedState()
    {
        Built = null;
        UnsupportedNotice = string.Empty;
        WarningsText = string.Empty;
        HudName = string.Empty;
        HudFootprint = string.Empty;
        HudStage = string.Empty;
        HasView = false;
        ViewHistory.Clear();
        SelectionIds = [];
        ActiveLayerName = null;
        PreviousLayerName = null;
        DimStyleName = null;
        SnapKinds = null;
        CommandLog.Clear();
        LastPoint = null;
        SaveStatus = string.Empty;
    }

    private void OnDocumentStateChanged(object? sender, EventArgs e) => RaiseAll();

    private void RaiseAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayPath)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty)));
    }
}
