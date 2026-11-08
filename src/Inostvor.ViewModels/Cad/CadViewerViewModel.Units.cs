using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// UNITS: vrsta i točnost prikaza duljina i kutova (koordinate pokazivača, DIST). Samo prikaz: geometrija se ne mijenja.
/// Postavke vrijede za sesiju i ne spremaju se u crtež; jedinice crteža (INSUNITS) mijenja <see cref="SetDrawingUnits"/>.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private CadUnitSettings _unitSettings = CadUnitSettings.Default;

    private CadHatchSettings _hatchSettings = CadHatchSettings.Default;

    /// <summary>Zadnje postavke šrafure iz prozora HATCH (prozor ih nudi kao zadane).</summary>
    public CadHatchSettings HatchSettings => _hatchSettings;

    /// <summary>
    /// Pokreće HATCH s postavkama iz prozora: zadaje se samo područje (klik unutar konture ili odabir kontura), pa Enter. Vrijednosti se svode
    /// na dopuštene (razmak &gt; 0). <c>false</c> = naredba nije pokrenuta.
    /// </summary>
    public bool StartHatch(CadHatchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!(settings.Spacing > 0) || !double.IsFinite(settings.Spacing) || !double.IsFinite(settings.AngleDegrees))
        {
            Log("HATCH: razmak mora biti veći od nule, a kut broj.");
            return false;
        }

        _hatchSettings = settings;
        return StartTool("HATCH");
    }

    /// <summary>
    /// Mijenja postavke šrafure dok je naredba HATCH aktivna (panel): pregled se odmah preračuna. <c>false</c> = HATCH nije aktivan ili je unos neispravan.
    /// </summary>
    public bool UpdateHatchSettings(CadHatchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_tool is not (CadHatchTool or CadHatchEditTool) || !(settings.Spacing > 0) || !double.IsFinite(settings.Spacing) || !double.IsFinite(settings.AngleDegrees))
        {
            return false;
        }

        if (_tool is CadHatchTool hatchTool)
        {
            hatchTool.Apply(settings);
        }
        else if (_tool is CadHatchEditTool editTool)
        {
            editTool.Apply(settings);
        }

        _hatchSettings = settings;
        if (_lastHover is { } hover)
        {
            PointerHovered(hover);
        }
        else
        {
            UpdateToolPreview(new Inostvor.Kernel.Primitives.Point2(0, 0)); // miš još nije bio nad crtežom: pregled se ipak crta
        }

        return true;
    }

    /// <summary>Prebacuje aktivni HATCH između odabira točke i odabira objekata (odabrana područja se odbacuju). <c>false</c> = HATCH nije aktivan.</summary>
    public bool SetHatchPickMode(bool pickPoint)
    {
        if (_tool is not CadHatchTool)
        {
            return false;
        }

        var settings = _hatchSettings with { PickPoint = pickPoint };
        ResetInquiry();
        return StartHatch(settings);
    }

    private CadClipboard? _clipboard;

    private void StoreClipboard(CadClipboard clipboard) => _clipboard = clipboard;

    /// <summary>Priprema lijepljenje: slojevi iz međuspremnika koji u ovom crtežu ne postoje stvaraju se s istim svojstvima.</summary>
    private bool PrepareClipboardPaste()
    {
        if (_clipboard is not { } clipboard || _document is null)
        {
            Log("PASTECLIP: međuspremnik je prazan. Najprije COPYCLIP (Ctrl+C).");
            InquiryText = "PASTECLIP: međuspremnik je prazan.";
            return false;
        }

        var added = false;
        foreach (var layer in clipboard.Layers)
        {
            if (_document.FindLayer(layer.Name) is null)
            {
                _document.AddLayer(layer, "Sloj " + layer.Name);
                added = true;
            }
        }

        if (added)
        {
            AfterLayerChange();
        }

        return true;
    }

    private void HatchPickedForEdit(CadBlock block)
    {
        _hatchSettings = block.Hatch!.Settings with { PickPoint = true };
        _selection.Set([block.Id]);
        OnSelectionChanged();
        UiCommandRequested?.Invoke(this, "HATCHPANEL");
    }

    /// <summary>Ponovno iscrtava crtež (bez promjene pogleda); npr. nakon zatvaranja panela koji je prekrivao platno.</summary>
    public void RequestRepaint() => PushScene(keepView: true);

    private CadBlock[] SelectedHatches()
        => [.. SelectedEntities().OfType<CadBlock>().Where(b => b is { Kind: CadBlockKind.Hatch, Hatch: not null })];

    /// <summary>Postavke prve odabrane šrafure (za prozor HATCH) ili <c>null</c> kad nijedna šrafura nije odabrana.</summary>
    public CadHatchSettings? SelectedHatchSettings => _document is null ? null : SelectedHatches().FirstOrDefault()?.Hatch?.Settings;

    /// <summary>
    /// Mijenja vrstu, kut, razmak i otoke odabranih šrafura: linije se preračunaju iz zapamćenih područja. Jedan korak Undo.
    /// <c>false</c> = nema odabrane šrafure ili je razmak neispravan.
    /// </summary>
    public bool EditSelectedHatches(CadHatchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var hatches = SelectedHatches();
        if (_document is null || hatches.Length == 0 || !(settings.Spacing > 0) || !double.IsFinite(settings.Spacing) || !double.IsFinite(settings.AngleDegrees))
        {
            return false;
        }

        var replaced = new List<CadEntity>();
        foreach (var hatch in hatches)
        {
            var definition = hatch.Hatch! with { Settings = settings };
            var lines = definition.Generate();
            if (lines.Count == 0)
            {
                Log("HATCH: razmak je prevelik ili premalen za šrafuru; promjena nije primijenjena.");
                return false;
            }

            replaced.Add(hatch with { Strokes = lines, Hatch = definition });
        }

        _hatchSettings = settings;
        CommitToolEdit(new CadToolEdit([], [], replaced, "Izmjena: HATCH"), selectAdded: false);
        Log("HATCH: izmijenjeno šrafura: " + replaced.Count);
        return true;
    }

    /// <summary>Trenutne postavke prikaza mjera.</summary>
    public CadUnitSettings UnitSettings => _unitSettings;

    /// <summary>Mijenja prikaz mjera (točnost se svodi na 0–8). <c>false</c> ako se ništa nije promijenilo.</summary>
    public bool SetUnitSettings(CadUnitSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Normalized();
        if (normalized == _unitSettings)
        {
            return false;
        }

        _unitSettings = normalized;
        Raise(nameof(UnitSettings));
        Log("UNITS: " + normalized.LengthFormat + " " + normalized.LengthPrecision + ", kutovi " + normalized.AngleFormat + " " + normalized.AnglePrecision);
        return true;
    }
}
