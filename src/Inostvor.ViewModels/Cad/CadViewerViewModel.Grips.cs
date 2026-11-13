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

    private sealed record GripDrag(int EntityId, int Index, CadEntity Original, Point2 Start, double Threshold);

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

        foreach (var id in _selection.Ids)
        {
            if (_document.FindEntity(id) is not { } entity)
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
        if (CadGrips.Stretch(drag.Original, drag.Index, new CadPoint(target.X, target.Y)) is { } stretched)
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
        var gripBase = CadGrips.GripPosition(drag.Original, drag.Index) is { } gp ? new Point2(gp.X, gp.Y) : drag.Start;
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
