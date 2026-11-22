using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Gripovi (kao u AutoCAD-u): odabrani entiteti (bez naredbe) prikazuju kvadratiće na ključnim točkama — cijan, a odabrani grip je crven.
/// Povlačenje grypa rasteže entitet (jedan korak povijesti; asocijativne kote se osvježavaju). Klik na grip bez povlačenja samo ga
/// označi (crven); klik na prazno ili novi odabir ga ponistava.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private const int MaxGripEntities = 200;
    private const double GripPickPixels = 8.0;

    // Grip grupe: EntityId je negativan (-1 - indeks grupe), Members/Box opisuju grupu; Original je tada prvi član (nije se koristi).
    private sealed record GripDrag(
        int EntityId, int Index, CadEntity Original, Point2 Start, double Threshold,
        IReadOnlyList<CadEntity>? Members = null, CadBounds? Box = null);

    /// <summary>Grupe čiji su SVI članovi odabrani: okvir s 9 gripova umjesto gripova pojedinih članova.</summary>
    private List<(IReadOnlyList<CadEntity> Members, CadBounds Box)> SelectedGroupBoxes()
    {
        var result = new List<(IReadOnlyList<CadEntity>, CadBounds)>();
        if (_document is null || Groups.Count == 0)
        {
            return result;
        }

        var selected = _selection.Ids.ToHashSet();
        foreach (var group in Groups.Snapshot())
        {
            if (group.Count < 2 || !group.All(selected.Contains))
            {
                continue;
            }

            var members = group.Select(id => _document.FindEntity(id)).OfType<CadEntity>().ToList();
            if (members.Count == group.Count)
            {
                result.Add((members, CadGroupGrips.BoxOf(members)));
            }
        }

        return result;
    }

    private GripDrag? _gripDrag;
    private bool _gripMoved;
    private bool _gripSticky;
    private (int EntityId, int Index)? _gripHot;

    /// <summary>Povlačenje grypa je u tijeku.</summary>
    internal bool IsGripDragging => _gripDrag is not null;

    /// <summary>Označeni (crveni) grip: Id entiteta i indeks grypa, ili <c>null</c>.</summary>
    internal (int EntityId, int Index)? HotGrip => _gripHot;

    /// <summary>Gripovi trenutnog odabira (za testove): Id entiteta, indeks i položaj.</summary>
    internal IReadOnlyList<(int EntityId, int Index, CadPoint Position)> CurrentGrips => [.. EnumerateGrips()];

    private IEnumerable<(int EntityId, int Index, CadPoint Position)> EnumerateGrips()
    {
        if (_document is null || _tool is not null || _selection.Count == 0 || _selection.Count > MaxGripEntities)
        {
            yield break;
        }

        var boxes = SelectedGroupBoxes();
        var inBoxes = new HashSet<int>();
        for (var g = 0; g < boxes.Count; g++)
        {
            foreach (var member in boxes[g].Members)
            {
                _ = inBoxes.Add(member.Id);
            }

            for (var i = 0; i < CadGroupGrips.Count; i++)
            {
                yield return (-1 - g, i, CadGroupGrips.Position(boxes[g].Box, i));
            }
        }

        foreach (var id in _selection.Ids)
        {
            if (inBoxes.Contains(id) || _document.FindEntity(id) is not { } entity)
            {
                continue;
            }

            var grips = CadGrips.Of(entity);
            for (var i = 0; i < grips.Count; i++)
            {
                yield return (id, i, grips[i]);
            }
        }
    }

    private List<SceneGrip> GripScene()
    {
        var list = new List<SceneGrip>();
        foreach (var (id, index, position) in EnumerateGrips())
        {
            var hot = _gripHot is { } h && h.EntityId == id && h.Index == index;
            list.Add(new SceneGrip(new Point2(position.X, position.Y), hot));
        }

        return list;
    }

    private bool TryBeginGrip(Point2 world)
    {
        if (_document is null || _tool is not null)
        {
            return false;
        }

        var scale = Viewport.Camera.Scale;
        var unit = scale > 0 && double.IsFinite(scale) ? 1.0 / scale : 1.0;
        var tolerance = GripPickPixels * unit;
        (int EntityId, int Index, double Distance)? best = null;
        foreach (var (id, index, position) in EnumerateGrips())
        {
            var dx = position.X - world.X;
            var dy = position.Y - world.Y;
            var d = Math.Sqrt((dx * dx) + (dy * dy));
            if (d <= tolerance && (best is null || d < best.Value.Distance))
            {
                best = (id, index, d);
            }
        }

        if (best is { EntityId: < 0 } groupPick)
        {
            var boxes = SelectedGroupBoxes();
            var g = -1 - groupPick.EntityId;
            if (g >= 0 && g < boxes.Count)
            {
                _gripDrag = new GripDrag(groupPick.EntityId, groupPick.Index, boxes[g].Members[0], world, BandThresholdPixels * unit, boxes[g].Members, boxes[g].Box);
                _gripMoved = false;
                _gripSticky = false;
                _gripHot = (groupPick.EntityId, groupPick.Index);
                RaiseToolState();
                PushScene(keepView: true);
                return true;
            }
        }

        if (best is not { } pick || _document.FindEntity(pick.EntityId) is not { } entity)
        {
            if (_gripHot is not null)
            {
                _gripHot = null;
                PushScene(keepView: true);
            }

            return false;
        }

        _gripDrag = new GripDrag(pick.EntityId, pick.Index, entity, world, BandThresholdPixels * unit);
        _gripMoved = false;
        _gripSticky = false;
        _gripHot = (pick.EntityId, pick.Index);
        RaiseToolState(); // dok traje rastezanje, jednokratni snap (Ctrl/Shift+desni klik) je dostupan
        PushScene(keepView: true);
        return true;
    }

    private void UpdateGripDrag(Point2 world)
    {
        if (_gripDrag is not { } drag)
        {
            return;
        }

        var dx = world.X - drag.Start.X;
        var dy = world.Y - drag.Start.Y;
        if (!_gripMoved && !_gripSticky && (dx * dx) + (dy * dy) < drag.Threshold * drag.Threshold)
        {
            return;
        }

        _gripMoved = true;
        var target = ApplySnapToHover(world) ?? world; // grip reagira na osnap/ortho kao i točka naredbe
        var paths = new List<ScenePreviewPath>();
        if (drag.Members is not null && drag.Box is { } box)
        {
            if (CadGroupGrips.Transform(drag.Members, box, drag.Index, new CadPoint(target.X, target.Y)) is { } groupResult)
            {
                foreach (var member in groupResult)
                {
                    SamplePreview(member, paths);
                }
            }
        }
        else if (CadGrips.Stretch(drag.Original, drag.Index, new CadPoint(target.X, target.Y)) is { } stretched)
        {
            SamplePreview(stretched, paths);
        }

        _previewPaths = paths;
        PushScene(keepView: true);
    }

    /// <summary>Druga točka grip-a upisana u naredbeni redak (X,Y · @dX,dY · @duljina&lt;kut): točna, bez snapa. <c>false</c> uz poruku kad je zapis neispravan.</summary>
    private bool EnterGripPoint(string input)
    {
        if (_gripDrag is not { } drag)
        {
            return false;
        }

        Log("> " + input);
        var gripBase = drag.Box is { } groupBox
            ? new Point2(CadGroupGrips.Position(groupBox, drag.Index).X, CadGroupGrips.Position(groupBox, drag.Index).Y)
            : CadGrips.GripPosition(drag.Original, drag.Index) is { } gp ? new Point2(gp.X, gp.Y) : drag.Start;
        if (!CadInquiry.TryParsePoint(input, gripBase, out var point))
        {
            Log("Neispravna točka. Unesite X,Y, @dX,dY ili @duljina<kut.");
            return false;
        }

        EndGripDrag(point, exact: true);
        return true;
    }

    private void EndGripDrag(Point2 world, bool exact = false)
    {
        if (_gripDrag is not { } drag)
        {
            return;
        }

        UpdateGripDrag(world);
        if (exact)
        {
            _gripMoved = true; // upisana točka uvijek primjenjuje promjenu
        }

        var moved = _gripMoved;
        var target = exact ? world : SnapForTool(world); // dok je grip još aktivan (snap vrijedi samo uz upit točke)
        _gripDrag = null;
        _gripMoved = false;
        _gripSticky = false;
        _previewPaths = [];
        ConsumeOneShotSnap();
        RaiseToolState();
        ClearAcquired();
        if (!moved || _document is null)
        {
            PushScene(keepView: true);
            return;
        }

        _gripHot = null;
        var targetPoint = new CadPoint(target.X, target.Y);
        if (drag.Members is not null && drag.Box is { } finalBox)
        {
            if (CadGroupGrips.Transform(drag.Members, finalBox, drag.Index, targetPoint) is { } changed
                && drag.Members.All(m => _document.FindEntity(m.Id) is not null))
            {
                CommitToolEdit(new CadToolEdit([], [], [.. changed], "Grip grupe"), selectAdded: false);
            }

            PushScene(keepView: true);
            return;
        }

        var result = exact && CadGrips.PlaceByGrip(drag.Original, drag.Index, targetPoint) is { } placed
            ? placed
            : CadGrips.Stretch(drag.Original, drag.Index, targetPoint);
        if (result is { } stretched
            && _document.FindEntity(drag.EntityId) is not null)
        {
            CommitToolEdit(new CadToolEdit([], [], [stretched], "Grip"), selectAdded: false);
        }

        PushScene(keepView: true);
    }

    private bool CancelGripDrag()
    {
        if (_gripDrag is null)
        {
            return false;
        }

        _gripDrag = null;
        _gripMoved = false;
        _gripSticky = false;
        _gripHot = null;
        _previewPaths = [];
        ConsumeOneShotSnap();
        RaiseToolState();
        ClearAcquired();
        PushScene(keepView: true);
        return true;
    }
}
