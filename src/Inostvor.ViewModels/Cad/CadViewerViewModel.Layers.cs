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

        document.AddLayer(new CadLayer(wanted));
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

        var reason = document.RemoveLayer(name);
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
        var reason = document.RenameLayer(oldName, newName);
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

        document.UpdateLayer(updated);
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
