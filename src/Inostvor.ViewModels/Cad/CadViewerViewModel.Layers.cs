using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Upravljanje slojevima otvorenog crteža: novi, brisanje, preimenovanje, svojstva (On/Freeze/Lock, boja, tip i debljina linije,
/// ispis), trenutni i prethodni sloj, „sloj odabranog objekta postaje trenutni”. Izmjene slojeva idu kroz model dokumenta (revizija i
/// stanje „izmijenjeno” rastu), a povijest poništavanja entiteta se pritom briše, kao i kod ostalih izmjena slojeva u modelu.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private string? _previousLayerName;

    /// <summary>Postoji sloj na koji se može vratiti (Layer Previous).</summary>
    public bool CanLayerPrevious => _previousLayerName is not null && _document?.FindLayer(_previousLayerName) is not null;

    /// <summary>Slojevi dokumenta za Layer Manager (snimka; prazno bez dokumenta).</summary>
    public IReadOnlyList<CadLayer> LayerModels => _document is null ? [] : [.. _document.Layers];

    /// <summary>Svojstva aktivnog sloja (za prikaz ByLayer kontrola) ili <c>null</c>.</summary>
    public CadLayer? ActiveLayer => _activeLayerName is null ? null : _document?.FindLayer(_activeLayerName);

    /// <summary>Sloj se odabranim objektima može promijeniti: ima odabira, nema aktivne naredbe ni geste.</summary>
    public bool CanChangeLayer => _document is not null && _selection.Count > 0 && _tool is null && !_pressed && !_distanceActive;

    /// <summary>Zajednički sloj odabranih objekata ili <c>null</c> (nema odabira ili su slojevi različiti). Postavljanje premješta odabrane objekte u taj sloj.</summary>
    public string? SelectionLayerName
    {
        get
        {
            if (_document is null || _selection.Count == 0)
            {
                return null;
            }

            var names = SelectedEntities().Select(e => e.Layer).Distinct(StringComparer.Ordinal).Take(2).ToList();
            return names.Count == 1 ? names[0] : null;
        }

        set
        {
            if (value is not null)
            {
                ChangeSelectionLayer(value);
            }
        }
    }

    /// <summary>Premješta odabrane objekte u zadani sloj (jedan korak Undo). Objekti na zaključanim slojevima se ne diraju; odredišni sloj ne smije biti isključen, zamrznut ni zaključan.</summary>
    public bool ChangeSelectionLayer(string? layerName)
    {
        var ok = false;
        try
        {
            if (!CanChangeLayer || string.IsNullOrEmpty(layerName) || _document is not { } doc || doc.FindLayer(layerName) is not { } layer)
            {
                return false;
            }

            if (!layer.Visible || layer.Frozen || layer.Locked)
            {
                const string refused = "Sloj nije moguće promijeniti: odredišni sloj je isključen, zamrznut ili zaključan.";
                Log(refused);
                InquiryText = refused;
                return false;
            }

            var changed = SelectedEntities()
                .Where(e => !string.Equals(e.Layer, layer.Name, StringComparison.Ordinal) && doc.FindLayer(e.Layer) is { Locked: false })
                .Select(e => e with { Layer = layer.Name })
                .ToList();
            if (changed.Count == 0)
            {
                ok = true;
                return true;
            }

            var description = string.Create(CultureInfo.InvariantCulture, $"Sloj: {changed.Count} objekata u {layer.Name}");
            ok = CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false);
            if (ok)
            {
                Log(description);
            }

            return ok;
        }
        finally
        {
            if (!ok)
            {
                Raise(nameof(SelectionLayerName)); // odbijeno: izbornik se vraća na stvarni sloj odabira (uspjeh to već javlja kroz osvježenje svojstava)
            }
        }
    }

    /// <summary>
    /// Nakon Undo/Redo-a koji je vratio i tablice (slojevi, stilovi kotiranja): popisi, trenutni sloj i stil, svojstva. Trenutni sloj/stil
    /// kojeg više nema vraća se na zadani (sloj 0, ISO-25).
    /// </summary>
    private void AfterTablesRestored()
    {
        if (_document is null)
        {
            return;
        }

        RebuildLayers();
        RefreshProperties();
        Raise(nameof(ActiveLayer));
        Raise(nameof(CanLayerPrevious));
        Raise(nameof(LayerModels));
        RaiseDimStyleState();
    }

    private void AfterLayerChange()
    {
        if (_document is not { } document)
        {
            return;
        }

        RebuildLayers();
        SynchronizeAfterModelChange(document);
        RefreshProperties();
        Raise(nameof(ActiveLayer));
        Raise(nameof(CanLayerPrevious));
    }

    /// <summary>Novi sloj s nazivom (prazno = „Layer1”, „Layer2”, …). Vraća razlog odbijanja ili <c>null</c> kad je dodan.</summary>
    public string? NewLayer(string? name = null)
    {
        if (_document is not { } document || !CanInquire)
        {
            return "Nema otvorenog crteža.";
        }

        var wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            var i = 1;
            do
            {
                wanted = string.Create(CultureInfo.InvariantCulture, $"Layer{i++}");
            }
            while (document.FindLayer(wanted) is not null);
        }
        else if (document.FindLayer(wanted) is not null)
        {
            return $"Sloj '{wanted}' već postoji.";
        }

        document.AddLayer(new CadLayer(wanted), "Novi sloj: " + wanted);
        Log("Novi sloj: " + wanted);
        AfterLayerChange();
        return null;
    }

    /// <summary>Briše sloj (ne trenutni, ne „0”, ne sloj s objektima). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? DeleteLayer(string name)
    {
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        if (string.Equals(name, _activeLayerName, StringComparison.OrdinalIgnoreCase))
        {
            return "Trenutni sloj se ne može obrisati.";
        }

        var reason = document.RemoveLayer(name, "Brisanje sloja: " + name);
        if (reason is null)
        {
            Log("Obrisan sloj: " + name);
            AfterLayerChange();
        }

        return reason;
    }

    /// <summary>Preimenuje sloj (objekti slijede novi naziv). Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? RenameLayer(string oldName, string newName)
    {
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        var wasActive = string.Equals(oldName, _activeLayerName, StringComparison.OrdinalIgnoreCase);
        var wasPrevious = string.Equals(oldName, _previousLayerName, StringComparison.OrdinalIgnoreCase);
        var reason = document.RenameLayer(oldName, newName, "Preimenovanje sloja: " + oldName);
        if (reason is null)
        {
            var renamed = newName.Trim();
            if (wasActive)
            {
                _activeLayerName = renamed;
            }

            if (wasPrevious)
            {
                _previousLayerName = renamed;
            }

            Log($"Sloj '{oldName}' preimenovan u '{renamed}'");
            AfterLayerChange();
        }

        return reason;
    }

    /// <summary>Zamjenjuje svojstva sloja istog naziva (On, Freeze, Lock, boja, tip/debljina linije, Plot, stil ispisa).</summary>
    public string? SetLayer(CadLayer updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (_document is not { } document)
        {
            return "Nema otvorenog crteža.";
        }

        if (document.FindLayer(updated.Name) is null)
        {
            return $"Sloj '{updated.Name}' ne postoji.";
        }

        if (string.Equals(updated.Name, _activeLayerName, StringComparison.OrdinalIgnoreCase) && updated.Frozen)
        {
            return "Trenutni sloj se ne može zamrznuti.";
        }

        document.UpdateLayer(updated, "Sloj: " + updated.Name);
        AfterLayerChange();
        return null;
    }

    /// <summary>Sloj postaje trenutni (naredbe crtanja stvaraju objekte na njemu).</summary>
    public string? MakeLayerCurrent(string name)
    {
        if (_document?.FindLayer(name) is not { } layer)
        {
            return $"Sloj '{name}' ne postoji.";
        }

        if (layer.Frozen)
        {
            return "Zamrznuti sloj ne može biti trenutni.";
        }

        ActiveLayerName = layer.Name;
        Log("Trenutni sloj: " + layer.Name);
        Raise(nameof(ActiveLayer));
        return null;
    }

    /// <summary>„Make Object's Layer Current”: sloj prvog odabranog objekta postaje trenutni.</summary>
    public string? MakeObjectLayerCurrent()
    {
        if (_document is not { } document || _selection.Count == 0)
        {
            return "Odaberite objekt.";
        }

        var first = _selection.Ids.OrderBy(id => id).Select(document.FindEntity).OfType<CadEntity>().FirstOrDefault();
        return first is null ? "Odaberite objekt." : MakeLayerCurrent(first.Layer);
    }

    /// <summary>„Layer Previous”: vraća prethodni trenutni sloj. <c>false</c> kad ga nema.</summary>
    public bool LayerPrevious()
    {
        if (!CanLayerPrevious || _previousLayerName is not { } previous)
        {
            return false;
        }

        var current = _activeLayerName;
        if (MakeLayerCurrent(previous) is not null)
        {
            return false;
        }

        _previousLayerName = current; // zamjena: ponovni poziv vraća natrag
        Raise(nameof(CanLayerPrevious));
        return true;
    }
}
