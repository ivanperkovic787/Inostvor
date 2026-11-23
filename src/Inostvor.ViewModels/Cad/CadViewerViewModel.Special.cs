using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

// SPECIAL naredbe: GROUP/UNGROUP/UNGROUPALL, SELECTSIMILAR, REGION, FLATTEN, PURGE (neposredne), te OVERKILL, CORRECTOR, BRIDGEAUTO
// (odabir + parametri, alat CadParamActionTool), ALIGNGROUP, BOUNDARY i BRIDGE (alati).
public sealed partial class CadViewerViewModel
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadDocument, CadGroups> _groupsByDocument = new();
    private readonly CadGroups _noGroups = new();

    // Grupe pripadaju dokumentu (ne pregledniku): novi dokument i druga kartica nemaju tuđe grupe.
    private CadGroups Groups => _document is null ? _noGroups : _groupsByDocument.GetValue(_document, _ => new CadGroups());
    private CadBridgeSettings _bridgeSettings = new();
    private CadCorrectorSettings _correctorSettings = new();
    private readonly CadZigzagSettings _zigzagSettings = new();
    private CadAlignMode? _alignPreset;

    /// <summary>Zadnje birano poravnanje (za ikonu na vrhu seta ALIGNGROUP).</summary>
    public CadAlignMode LastAlignMode { get; private set; } = CadAlignMode.Left;

    /// <summary>ALIGNGROUP s unaprijed odabranim poravnanjem (iz dijaloga): odabir objekata, sidro, pa se odmah poravnava.</summary>
    public bool StartAlignGroup(CadAlignMode mode)
    {
        LastAlignMode = mode;
        _alignPreset = mode;
        var started = StartTool("ALIGNGROUP");
        if (!started)
        {
            _alignPreset = null;
        }

        return started;
    }

    private CadAlignMode? TakeAlignPreset()
    {
        var preset = _alignPreset;
        _alignPreset = null;
        return preset;
    }

    /// <summary>Postavke mostića (širina, broj po rupi); pamte se između naredbi.</summary>
    public CadBridgeSettings BridgeSettings
    {
        get => _bridgeSettings;
        set => _bridgeSettings = value ?? new CadBridgeSettings();
    }

    /// <summary>Postavke CORRECTOR-a (razmak krpanja, najveća omča); pamte se između naredbi.</summary>
    public CadCorrectorSettings CorrectorSettings
    {
        get => _correctorSettings;
        set => _correctorSettings = value ?? new CadCorrectorSettings();
    }

    /// <summary>Broj aktivnih grupa u crtežu.</summary>
    public int GroupCount => Groups.Count;

    /// <summary>Neposredne naredbe nad odabirom (bez koraka naredbe). Bez odabira traže odabir (Enter), a PURGE radi nad cijelim crtežom.</summary>
    private bool RunSpecialCommand(string command)
    {
        _lastToolName = command;
        if (_document is null)
        {
            Log(command + ": nema otvorenog crteža.");
            return false;
        }

        ResetInquiry();
        switch (command)
        {
            case "UNGROUPALL":
            {
                var n = Groups.UngroupAll();
                Log(Inv($"Naredba: UNGROUPALL"));
                Log(Inv($"  Raspušteno grupa: {n}"));
                Raise(nameof(GroupCount));
                return true;
            }

            case "FLATTEN":
                Log("Naredba: FLATTEN");
                Log("  Crtež je 2D (svi objekti su na Z = 0): nema što poravnati.");
                return true;
            case "SELECTSIMILAR":
                return SelectSimilar();
            case "GROUP":
                return WithObjects(command, wholeIfNone: false, list =>
                {
                    if (Groups.Group(list.Select(e => e.Id)).Count == 0)
                    {
                        Log("GROUP: odaberite barem dva objekta.");
                        return;
                    }

                    _selection.Set(Groups.Expand(list.Select(e => e.Id)));
                    OnSelectionChanged();
                    Raise(nameof(GroupCount));
                    Log(Inv($"Naredba: GROUP"));
                    Log(Inv($"  Grupirano objekata: {list.Count}"));
                });
            case "UNGROUP":
                return WithObjects(command, wholeIfNone: false, list =>
                {
                    var n = Groups.Ungroup(list.Select(e => e.Id));
                    Raise(nameof(GroupCount));
                    Log(Inv($"Naredba: UNGROUP"));
                    Log(Inv($"  Raspušteno grupa: {n}"));
                });
            case "REGION":
                return WithObjects(command, wholeIfNone: false, RegionOf);
            case "PURGE":
                return WithObjects(command, wholeIfNone: true, PurgeOf);
            default:
                return false;
        }
    }

    private bool WithObjects(string command, bool wholeIfNone, Action<List<CadEntity>> run)
    {
        if (_selection.Count > 0)
        {
            run([.. SelectedEntities()]);
            return true;
        }

        if (wholeIfNone)
        {
            run([.. _document!.Entities]);
            return true;
        }

        return StartDialogObjectPick(command, ids =>
        {
            var list = EntitiesOf(ids);
            if (list.Count == 0)
            {
                Log(command + ": nije odabran nijedan objekt.");
                return;
            }

            run(list);
        });
    }

    private bool SelectSimilar()
    {
        var picked = SelectedEntities();
        if (picked.Length == 0)
        {
            Log("SELECTSIMILAR: najprije odaberite barem jedan objekt.");
            return false;
        }

        // Kriteriji (kao AutoCAD): vrsta objekta, sloj, boja, tip linije i debljina linije moraju se podudarati s nekim odabranim objektom.
        var settings = SelectSimilarSettings;
        (string, string?, int?, string?, int?) Key(CadEntity e) => (
            e.TypeName,
            settings.HasFlag(CadSelectSimilarProperties.Layer) ? e.Layer : null,
            settings.HasFlag(CadSelectSimilarProperties.Color) ? e.Color : null,
            settings.HasFlag(CadSelectSimilarProperties.Linetype) ? e.Linetype : null,
            settings.HasFlag(CadSelectSimilarProperties.Lineweight) ? e.Lineweight : null);
        var keys = picked.Select(Key).ToHashSet();
        var similar = CadHitTester.PickAll(_document!)
            .Where(e => keys.Contains(Key(e))).Select(e => e.Id);
        _selection.Set(Groups.Expand(similar));
        OnSelectionChanged();
        Log("Naredba: SELECTSIMILAR");
        return true;
    }

    private void RegionOf(List<CadEntity> list)
    {
        var outcome = CadJoin.Join(list);
        var remove = new List<int>();
        var add = new List<CadEntity>();
        foreach (var group in outcome.Groups.Where(g => g.Result.Closed))
        {
            remove.AddRange(group.SourceIds);
            add.Add(new CadPolyline(0, _activeLayerName ?? CadDocument.DefaultLayerName, group.Result.Vertices, true));
        }

        Log("Naredba: REGION");
        if (add.Count == 0)
        {
            Log("  Nema lanaca koji se zatvaraju u konturu.");
            return;
        }

        CommitToolEdit(new CadToolEdit(remove, add, [], "REGION"), selectAdded: true);
        Log(Inv($"  Stvoreno zatvorenih kontura: {add.Count}"));
    }

    private void PurgeOf(List<CadEntity> list)
    {
        // Verzija 1: uklanja degenerirane objekte (nulte duljine/polumjera). Neiskorišteni slojevi i blokovi traže zasebno sučelje dokumenta.
        var junk = list.Where(e => e switch
        {
            CadLine l => Math.Abs(l.Start.X - l.End.X) < 1e-9 && Math.Abs(l.Start.Y - l.End.Y) < 1e-9,
            CadCircle c => !(c.Radius > 1e-9),
            CadArc a => !(a.Radius > 1e-9),
            CadPolyline p => p.Vertices.Count < 2,
            _ => false,
        }).Select(e => e.Id).ToList();
        Log("Naredba: PURGE");
        if (junk.Count == 0)
        {
            Log("  Nema degeneriranih objekata.");
            return;
        }

        CommitToolEdit(new CadToolEdit(junk, [], [], "PURGE"), selectAdded: false);
        Log(Inv($"  Uklonjeno degeneriranih objekata: {junk.Count}"));
    }

    private static CadToolOutcome OverkillOutcome(IReadOnlyList<CadEntity> items, double tolerance)
    {
        var r = CadOverkill.Process(items, tolerance > 0 ? tolerance : CadOverkill.DefaultTolerance);
        if (!r.HasChanges)
        {
            return new CadToolOutcome(null, "OVERKILL: nema duplikata ni preklapanja.", End: true);
        }

        var text = Inv($"OVERKILL: obrisano duplikata {r.Duplicates}, spojeno preklapajućih dužina {r.Merged}");
        return new CadToolOutcome(new CadToolEdit(r.Remove, r.Add, [], "OVERKILL"), "  " + text, End: true);
    }

    private CadToolOutcome CorrectorOutcome(IReadOnlyList<CadEntity> items, double[] values)
    {
        _correctorSettings = new CadCorrectorSettings(values[0], values[1], TrimTolerance: values[2]);
        var r = CadCorrector.Repair(items, _correctorSettings);
        if (!r.HasChanges)
        {
            return new CadToolOutcome(null, "CORRECTOR: nema što popraviti.", End: true);
        }

        return new CadToolOutcome(new CadToolEdit(r.Remove, r.Add, [], "CORRECTOR"), "  CORRECTOR: " + r.Summary(), End: true);
    }

    private CadToolOutcome BridgeAutoOutcome(IReadOnlyList<CadEntity> items, double[] values)
    {
        _bridgeSettings = _bridgeSettings with { Width = values[0], Count = Math.Max(1, (int)Math.Round(values[1])) };
        var r = CadBridges.Apply(items, _bridgeSettings);
        if (!r.HasChanges)
        {
            return new CadToolOutcome(null, "BRIDGEAUTO: nema rupa kojima se mogu dodati mostići.", End: true);
        }

        var text = Inv($"BRIDGEAUTO: mostići na {r.HolesBridged} rupa, preskočeno {r.Skipped}");
        return new CadToolOutcome(new CadToolEdit(r.Remove, [.. r.Add], [], "BRIDGEAUTO"), "  " + text, End: true);
    }

    private static string Inv(FormattableString text) => FormattableString.Invariant(text);
}
