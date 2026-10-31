using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Kotiranje: aktivni stil kotiranja (nove kote ga dobivaju), upravljanje stilovima (DIMSTYLE), promjena stila postojećih kota i
/// DIMREGEN. Stilovi žive u modelu dokumenta (<see cref="CadDocument.DimStyles"/>); ovdje je samo „trenutni" stil i preslikavanje
/// radnji korisnika u izmjene dokumenta. Izmjena stila kota ide kao jedan korak Undo-a; izmjene tablice stilova (kao i slojeva)
/// brišu povijest poništavanja.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private string _activeDimStyleName = CadDimStyle.DefaultName;

    /// <summary>Zatraženo je sučelje za upravljanje stilovima kotiranja (naredba DIMSTYLE); sučelje ga otvara.</summary>
    public event EventHandler? DimStyleManagerRequested;

    /// <summary>Stilovi kotiranja dokumenta (snimka; prazno bez dokumenta).</summary>
    public IReadOnlyList<CadDimStyle> DimStyleModels => _document is null ? [] : [.. _document.DimStyles];

    /// <summary>Trenutni stil kotiranja (ISO-25 ako odabrani stil u dokumentu ne postoji).</summary>
    public CadDimStyle ActiveDimStyle
        => _document?.FindDimStyle(_activeDimStyleName)
           ?? _document?.FindDimStyle(CadDimStyle.DefaultName)
           ?? CadDimStyle.Default;

    /// <summary>Naziv trenutnog stila kotiranja.</summary>
    public string ActiveDimStyleName => ActiveDimStyle.Name;

    /// <summary>Broj odabranih kota.</summary>
    public int SelectedDimensionCount => SelectedEntities().Count(e => e is CadDimension);

    /// <summary>Među odabranim objektima ima kota (Properties pokazuje izbornik stila kote).</summary>
    public bool HasSelectedDimensions => SelectedDimensionCount > 0;

    /// <summary>Nazivi stilova kotiranja za izbornik (prazno bez dokumenta).</summary>
    public IReadOnlyList<string> DimStyleNames => [.. DimStyleModels.Select(s => s.Name)];

    /// <summary>
    /// Zajednički stil odabranih kota ili <c>null</c> (nema kota ili su stilovi različiti). Postavljanje mijenja stil svim odabranim
    /// kotama (jedan korak Undo-a), kao promjena sloja u Properties.
    /// </summary>
    public string? SelectionDimStyleName
    {
        get
        {
            var names = SelectedEntities().OfType<CadDimension>().Select(d => d.StyleName).Distinct(StringComparer.Ordinal).Take(2).ToList();
            return names.Count == 1 ? names[0] : null;
        }

        set
        {
            if (value is not null && ApplyDimStyleToSelection(value) is { } problem)
            {
                Log(problem);
                InquiryText = problem;
            }

            Raise(nameof(SelectionDimStyleName));
        }
    }

    /// <summary>Stil postaje trenutni (nove kote ga dobivaju). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? MakeDimStyleCurrent(string name)
    {
        if (_document?.FindDimStyle(name) is not { } style)
        {
            return $"Stil kotiranja '{name}' ne postoji.";
        }

        _activeDimStyleName = style.Name;
        Log("Trenutni stil kotiranja: " + style.Name);
        RaiseDimStyleState();
        return null;
    }

    /// <summary>Novi stil kotiranja kao kopija postojećeg (prazno = trenutni). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? NewDimStyle(string name, string? basedOn = null)
    {
        if (_document is not { } document || !CanInquire)
        {
            return "Nema otvorenog crteža.";
        }

        var wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return "Naziv stila ne smije biti prazan.";
        }

        if (document.FindDimStyle(wanted) is not null)
        {
            return $"Stil kotiranja '{wanted}' već postoji.";
        }

        var source = (basedOn is null ? null : document.FindDimStyle(basedOn)) ?? ActiveDimStyle;
        var created = source with { Name = wanted };
        if (created.Validate() is { } problem)
        {
            return problem;
        }

        document.AddDimStyle(created);
        Log("Novi stil kotiranja: " + wanted);
        AfterDimStyleChange();
        return null;
    }

    /// <summary>Zamjenjuje postavke stila istog naziva; sve kote koje ga koriste se osvježavaju. Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? SetDimStyle(CadDimStyle updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        var reason = document.UpdateDimStyle(updated);
        if (reason is null)
        {
            Log("Izmijenjen stil kotiranja: " + updated.Name);
            AfterDimStyleChange();
        }

        return reason;
    }

    /// <summary>Briše stil (ne zadani, ne trenutni, ne stil koji koriste kote). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? DeleteDimStyle(string name)
    {
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        if (string.Equals(name, ActiveDimStyleName, StringComparison.OrdinalIgnoreCase))
        {
            return "Trenutni stil kotiranja se ne može obrisati.";
        }

        var reason = document.RemoveDimStyle(name);
        if (reason is null)
        {
            Log("Obrisan stil kotiranja: " + name);
            AfterDimStyleChange();
        }

        return reason;
    }

    /// <summary>Preimenuje stil (kote slijede novi naziv). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? RenameDimStyle(string oldName, string newName)
    {
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        var wasActive = string.Equals(oldName, ActiveDimStyleName, StringComparison.OrdinalIgnoreCase);
        var reason = document.RenameDimStyle(oldName, newName);
        if (reason is null)
        {
            if (wasActive)
            {
                _activeDimStyleName = newName.Trim();
            }

            Log($"Stil kotiranja '{oldName}' preimenovan u '{newName.Trim()}'");
            AfterDimStyleChange();
        }

        return reason;
    }

    /// <summary>Odabranim kotama mijenja stil (jedan korak Undo-a). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? ApplyDimStyleToSelection(string name)
    {
        if (_document is not { } document || !CanInquire)
        {
            return "Nema otvorenog crteža.";
        }

        if (document.FindDimStyle(name) is not { } style)
        {
            return $"Stil kotiranja '{name}' ne postoji.";
        }

        var changed = SelectedEntities()
            .OfType<CadDimension>()
            .Where(d => !string.Equals(d.Style.Name, style.Name, StringComparison.Ordinal) || d.Style != style)
            .Select(d => (CadEntity)d.WithStyle(style))
            .ToList();
        if (changed.Count == 0)
        {
            return SelectedDimensionCount == 0 ? "Odaberite kote." : null;
        }

        var description = string.Create(CultureInfo.InvariantCulture, $"Stil kota: {changed.Count} × {style.Name}");
        if (!CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false))
        {
            return "Izmjena stila nije primijenjena.";
        }

        Log(description);
        RaiseDimStyleState();
        return null;
    }

    /// <summary>Izvodi naredbu po kanonskom nazivu (gumbi palete i izbornici koji nisu alati, npr. DIMREGEN, DIMSTYLE).</summary>
    public bool RunCommandByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || _document is null || !CanInquire)
        {
            return false;
        }

        return RunCommand(name.Trim().ToUpperInvariant());
    }

    /// <summary>DIMREGEN: ponovno računa definicijske točke asocijativnih kota prema trenutnoj geometriji (jedan korak Undo-a).</summary>
    public bool RegenerateDimensions()
    {
        if (_document is not { } document || !CanInquire)
        {
            return false;
        }

        var changed = CadDimAssociation.Refresh(document.Entities).Cast<CadEntity>().ToList();
        if (changed.Count == 0)
        {
            Log("DIMREGEN: sve kote su ažurne.");
            InquiryText = "DIMREGEN: sve kote su ažurne.";
            return true;
        }

        var description = string.Create(CultureInfo.InvariantCulture, $"DIMREGEN: {changed.Count} kota");
        var ok = CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false);
        if (ok)
        {
            Log(description);
        }

        return ok;
    }

    private void RequestDimStyleManager()
    {
        Log("DIMSTYLE: upravitelj stilova kotiranja");
        DimStyleManagerRequested?.Invoke(this, EventArgs.Empty);
    }

    private void AfterDimStyleChange()
    {
        if (_document is not { } document)
        {
            return;
        }

        SynchronizeAfterModelChange(document);
        RefreshProperties();
        RaiseDimStyleState();
    }

    private void RaiseDimStyleState()
    {
        Raise(nameof(ActiveDimStyle));
        Raise(nameof(ActiveDimStyleName));
        Raise(nameof(DimStyleModels));
        Raise(nameof(DimStyleNames));
        Raise(nameof(SelectedDimensionCount));
        Raise(nameof(HasSelectedDimensions));
        Raise(nameof(SelectionDimStyleName));
    }
}
