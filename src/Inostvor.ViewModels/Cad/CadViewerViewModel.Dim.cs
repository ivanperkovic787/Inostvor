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

    /// <summary>
    /// Svojstva odabranih kota za Properties: svako svojstvo s vrijednošću koju sve odabrane kote dijele (prazno = različito). Prazno
    /// kad nema odabranih kota. Kota nosi vlastitu kopiju stila, pa se svako svojstvo može mijenjati samo na odabranim kotama.
    /// </summary>
    public IReadOnlyList<CadDimPropertyRow> SelectionDimProperties
    {
        get
        {
            var selected = SelectedEntities();
            var texts = selected.OfType<CadText>().ToList();
            if (texts.Count > 0 && texts.Count == selected.Length)
            {
                var allMulti = texts.All(t => t.IsMulti);
                return [.. CadTextProperties.All.Where(def => allMulti || !def.MultiOnly).Select(def =>
                {
                    var values = texts.Select(def.Get).Distinct(StringComparer.Ordinal).Take(2).ToList();
                    var mixed = values.Count > 1;
                    return new CadDimPropertyRow(def.Key, def.Label, mixed ? string.Empty : values[0], def.Hint, string.Empty, def.Options, false, mixed);
                })];
            }

            var dims = selected.OfType<CadDimension>().ToList();
            if (dims.Count == 0 || dims.Count != selected.Length)
            {
                return []; // u odabiru su i objekti koji nisu kote: ostaju samo zajednička (opća) svojstva
            }

            return [.. CadDimProperties.All.Select(def =>
            {
                var values = dims.Select(def.Get).Distinct(StringComparer.Ordinal).Take(2).ToList();
                var mixed = values.Count > 1;
                return new CadDimPropertyRow(def.Key, def.Label, mixed ? string.Empty : values[0], def.Hint, def.Group, def.Options, def.ReadOnly, mixed);
            })];
        }
    }

    /// <summary>Postavlja svojstvo (ključ iz <see cref="SelectionDimProperties"/>) svim odabranim kotama: jedan korak Undo-a. Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? SetSelectionDimProperty(string key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        if (_document is null || !CanInquire)
        {
            return "Nema otvorenog crteža.";
        }

        if (key.StartsWith(CadTextProperties.KeyPrefix, StringComparison.Ordinal))
        {
            return SetSelectionTextProperty(key, text);
        }

        if (CadDimProperties.Find(key) is not { } def)
        {
            return $"Nepoznato svojstvo kote: {key}.";
        }

        var changed = new List<CadEntity>();
        string? error = null;
        foreach (var dim in SelectedEntities().OfType<CadDimension>())
        {
            var (updated, problem) = def.Set(dim, text);
            error = updated is null ? problem : updated.Style.Validate();
            if (error is not null)
            {
                break;
            }

            if (updated != dim)
            {
                changed.Add(updated!);
            }
        }

        if (error is not null)
        {
            Log(error);
            InquiryText = error;
            Raise(nameof(SelectionDimProperties));
            return error;
        }

        if (changed.Count == 0)
        {
            return null;
        }

        var description = string.Create(CultureInfo.InvariantCulture, $"{def.Key}: {changed.Count} kota");
        if (!CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false))
        {
            return "Izmjena nije primijenjena.";
        }

        Log(description);
        RaiseDimStyleState();
        return null;
    }

    private string? SetSelectionTextProperty(string key, string value)
    {
        if (CadTextProperties.Find(key) is not { } def)
        {
            return $"Nepoznato svojstvo teksta: {key}.";
        }

        var changed = new List<CadEntity>();
        foreach (var text in SelectedEntities().OfType<CadText>())
        {
            var (updated, problem) = def.Set(text, value);
            if (updated is null)
            {
                Log(problem ?? "Izmjena teksta nije primijenjena.");
                InquiryText = problem ?? string.Empty;
                Raise(nameof(SelectionDimProperties));
                return problem ?? "Izmjena teksta nije primijenjena.";
            }

            if (updated != text)
            {
                changed.Add(updated);
            }
        }

        if (changed.Count == 0)
        {
            return null;
        }

        var description = string.Create(CultureInfo.InvariantCulture, $"{def.Label}: {changed.Count} tekst(ova)");
        if (!CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false))
        {
            return "Izmjena nije primijenjena.";
        }

        Log(description);
        Raise(nameof(SelectionDimProperties));
        return null;
    }

    /// <summary>
    /// DIMSCALE / DIMLFAC: mijenja zadanu vrijednost trenutnog stila za nove kote (jedan korak Undo-a); postojeće kote se ne mijenjaju.
    /// Vraća razlog odbijanja ili <c>null</c>.
    /// </summary>
    public string? SetDimVariable(string variable, double value)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (_document is not { } document || !CanInquire)
        {
            return "Nema otvorenog crteža.";
        }

        var style = ActiveDimStyle;
        var updated = variable.ToUpperInvariant() switch
        {
            "DIMSCALE" => style with { OverallScale = value },
            "DIMLFAC" => style with { LinearScale = value },
            _ => null,
        };
        if (updated is null)
        {
            return $"Nepoznata varijabla kotiranja: {variable}.";
        }

        if (updated.Validate() is { } problem)
        {
            return problem;
        }

        if (updated == style)
        {
            return null;
        }

        var description = variable.ToUpperInvariant() + " = " + CadDimProperties.FormatNumber(value);
        var reason = document.UpdateDimStyle(updated, description, refreshDimensions: false);
        if (reason is null)
        {
            Log(description + " (stil " + updated.Name + "; postojeće kote se ne mijenjaju, vidi DIMUPDATE)");
            AfterDimStyleChange();
        }

        return reason;
    }

    /// <summary>DIMUPDATE: odabrane kote postavlja prema trenutnom stilu (jedan korak Undo-a). <c>false</c> kad nema odabranih kota.</summary>
    public bool UpdateSelectedDimensions()
    {
        if (_document is null || !CanInquire)
        {
            return false;
        }

        if (SelectedDimensionCount == 0)
        {
            const string hint = "DIMUPDATE: odaberite kote pa ponovite naredbu.";
            Log(hint);
            InquiryText = hint;
            return false;
        }

        if (ApplyDimStyleToSelection(ActiveDimStyleName) is { } problem)
        {
            Log(problem);
            InquiryText = problem;
            return false;
        }

        Log("DIMUPDATE: odabrane kote su prema stilu '" + ActiveDimStyleName + "'.");
        return true;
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

        document.AddDimStyle(created, "Novi stil kotiranja: " + wanted);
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

        var reason = document.UpdateDimStyle(updated, "Stil kotiranja: " + updated.Name);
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

        var reason = document.RemoveDimStyle(name, "Brisanje stila kotiranja: " + name);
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
        var reason = document.RenameDimStyle(oldName, newName, "Preimenovanje stila kotiranja: " + oldName);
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
        Raise(nameof(SelectionDimProperties));
    }
}
