using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// PEDIT: uređivanje jedne polilinije. Svaka opcija je zasebna izmjena (jedan korak Undo/Redo), a naredba ostaje aktivna do Entera.
/// Opcije: Close/Open, Join (spaja odabrane objekte na polilineju), Width, Edit vertex (Next/Previous/Move/Insert/Delete/Width),
/// Reverse, Undo. Fit i Spline nisu podržani: bili bi aproksimacija koja gubi izvornu geometriju (pravi lukovi i širine).
/// Dužina ili luk se na zahtjev pretvaraju u polilineju. Sva geometrija je u <see cref="CadPolylineEdit"/> i <see cref="CadJoin"/>.
/// </summary>
internal sealed class CadPeditTool : CadTool
{
    internal const string HelpMessage =
        "PEDIT uređuje jednu polilineju (svaka opcija je jedan korak Undo; Enter završava).\n"
        + "  C Close / O Open: zatvara ili otvara; širine i lukovi susjednih segmenata ostaju.\n"
        + "  J Join: spaja odabrane dužine, lukove i polilinije koji se dodiruju (unutar tolerancije F; W bira što je s različitim širinama).\n"
        + "  W Width: početna i završna širina svih segmenata.\n"
        + "  E Edit vertex: N/P sljedeći/prethodni vrh (ili klik), M pomakni, I umetni, D obriši, W širina segmenta, X natrag.\n"
        + "  R Reverse: obrće smjer; lukovi ostaju lukovi, širine se zamjenjuju. U poništava zadnju izmjenu.\n"
        + "  F Fit / S Spline: nisu podržani (aproksimacija bi uništila pravu geometriju lukova i širina).\n"
        + "  Dužina ili luk se na upit pretvaraju u polilineju. Rezna putanja je i dalje središnja linija, širina je samo crtež.";

    private enum Step
    {
        Pick,
        Convert,
        Main,
        Width1,
        Width2,
        Join,
        Vertex,
        MoveTo,
        InsertAt,
        VertexWidth1,
        VertexWidth2,
    }

    private Step _step = Step.Pick;
    private int _id;
    private int _vertex;
    private int _ops;
    private bool _converted;
    private double _firstWidth;
    private double _fuzz = CadJoin.DefaultTolerance;
    private bool _awaitFuzz;
    private CadJoinWidthMode _joinWidths = CadJoinWidthMode.Refuse;
    private CadEntity? _pendingConvert;
    private Point2? _vertexPoint;
    private IReadOnlyList<CadEntity> _marker = [];
    private CadPolyline? _target;

    public CadPeditTool(CadEntity? preselected = null)
    {
        switch (preselected)
        {
            case CadPolyline polyline:
                _id = polyline.Id;
                _target = polyline;
                _step = Step.Main;
                break;
            case CadLine or CadArc:
                _pendingConvert = preselected;
                _step = Step.Convert;
                break;
        }
    }

    public override string Name => "PEDIT";

    public override string? HelpText => HelpMessage;

    public override CadToolWants Wants => _step switch
    {
        Step.Pick => CadToolWants.Entity,
        Step.Join => CadToolWants.Selection,
        _ => CadToolWants.Point,
    };

    public override bool AcceptsNumber => _step is Step.Width1 or Step.Width2 or Step.VertexWidth1 or Step.VertexWidth2 || (_step == Step.Join && _awaitFuzz);

    public override bool SupportsPreviousSelection => _step == Step.Join;

    public override Point2? BasePoint => _step is Step.MoveTo or Step.InsertAt ? _vertexPoint : null;

    // Odabrana polilinija svijetli (žuto) dok traje PEDIT; kraj naredbe briše odabir pa ostaje obična.
    public override IReadOnlyList<CadEntity> Emphasized
        => _step == Step.Convert && _pendingConvert is not null
            ? [_pendingConvert]
            : _target is null ? _marker : [_target, .. _marker];

    public override bool ClearsSelectionOnEnd => true;

    public override bool ClearsSelectionOnAbort => true;

    public override uint? EmphasisRgb => _target is not null || _marker.Count > 0 || (_step == Step.Convert && _pendingConvert is not null) ? 0xFFD400u : null;

    public override string Prompt => _step switch
    {
        Step.Pick => "PEDIT Odaberite polilineju (ili dužinu/luk za pretvorbu):",
        Step.Convert => "PEDIT Odabrani objekt nije polilinija. Pretvoriti ga u polilineju? [Y/N] <Y>:",
        Step.Main => "PEDIT Unesite opciju [C(lose)/O(pen)/J(oin)/W(idth)/E(dit vertex)/F(it)/S(pline)/R(everse)/U(ndo)] ili Enter za kraj:",
        Step.Width1 => "PEDIT Početna širina svih segmenata (Enter = odustani):",
        Step.Width2 => Inv($"PEDIT Završna širina svih segmenata <{_firstWidth:0.###}>:"),
        Step.Join => Inv($"PEDIT Join: odaberite objekte za spajanje ili [F(uzz) {_fuzz:0.######}/W(idth): {(_joinWidths == CadJoinWidthMode.Refuse ? "odbij" : "zadrži")}], pa Enter:"),
        Step.Vertex => Inv($"PEDIT Vrh {_vertex + 1} [N(ext)/P(revious)/M(ove)/I(nsert)/D(elete)/W(idth)/X (natrag)] ili klik na vrh:"),
        Step.MoveTo => Inv($"PEDIT Odredite novi položaj vrha {_vertex + 1}:"),
        Step.InsertAt => Inv($"PEDIT Odredite točku novog vrha iza vrha {_vertex + 1}:"),
        Step.VertexWidth1 => Inv($"PEDIT Početna širina segmenta iz vrha {_vertex + 1} (Enter = odustani):"),
        _ => Inv($"PEDIT Završna širina segmenta iz vrha {_vertex + 1} <{_firstWidth:0.###}>:"),
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (_step != Step.Pick)
        {
            return CadToolOutcome.Nothing;
        }

        switch (entity)
        {
            case CadPolyline polyline:
                _id = polyline.Id;
                _target = polyline;
                _step = Step.Main;
                return CadToolOutcome.Nothing;
            case CadLine or CadArc:
                _pendingConvert = entity;
                _step = Step.Convert;
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Say("PEDIT: " + entity.TypeName + " se ne može uređivati. Odaberite polilineju, dužinu ili luk. Upišite ? za opis naredbe.");
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_step)
        {
            case Step.Main:
                return CadToolOutcome.Say("PEDIT: upišite opciju (C, O, J, W, E, R, U) ili Enter za kraj. ? daje opis.");
            case Step.Vertex:
                if (Current(env) is not { } polyline)
                {
                    return Vanished();
                }

                _vertex = CadPolylineEdit.NearestVertex(polyline, Cp(point));
                SetMarker(polyline);
                return CadToolOutcome.Say(Inv($"  Vrh {_vertex + 1}/{polyline.Vertices.Count}"));
            case Step.MoveTo:
                return Run(env, CadPolylineEdit.TryMoveVertex, point, Inv($"PEDIT: pomakni vrh {_vertex + 1}"), Step.Vertex, advanceVertex: false);
            case Step.InsertAt:
                return Run(env, CadPolylineEdit.TryInsertVertex, point, Inv($"PEDIT: umetni vrh iza vrha {_vertex + 1}"), Step.Vertex, advanceVertex: true);
            default:
                return CadToolOutcome.Nothing;
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_step)
        {
            case Step.Width1:
            case Step.VertexWidth1:
                if (!double.IsFinite(value) || value < 0)
                {
                    return CadToolOutcome.Say("PEDIT: širina mora biti broj veći ili jednak 0.");
                }

                _firstWidth = value;
                _step = _step == Step.Width1 ? Step.Width2 : Step.VertexWidth2;
                return CadToolOutcome.Nothing;
            case Step.Width2:
            case Step.VertexWidth2:
                return ApplyWidth(env, value);
            case Step.Join when _awaitFuzz:
                _awaitFuzz = false;
                if (!double.IsFinite(value) || value <= 0)
                {
                    return CadToolOutcome.Say("PEDIT: tolerancija mora biti veća od 0.");
                }

                _fuzz = value;
                return CadToolOutcome.Say(Inv($"  Tolerancija spoja: {_fuzz:0.######}"));
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        return _step switch
        {
            Step.Convert => ConvertText(env, keyword),
            Step.Main => MainText(env, keyword),
            Step.Join => JoinText(keyword),
            Step.Vertex => VertexText(env, keyword),
            _ => base.Text(env, keyword),
        };
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_step)
        {
            case Step.Convert:
                return ConvertPending(env);
            case Step.Width2:
            case Step.VertexWidth2:
                return ApplyWidth(env, _firstWidth);
            case Step.Width1:
                _step = Step.Main;
                return CadToolOutcome.Nothing;
            case Step.VertexWidth1:
            case Step.MoveTo:
            case Step.InsertAt:
                _step = Step.Vertex;
                return CadToolOutcome.Nothing;
            case Step.Vertex:
                _step = Step.Main;
                _marker = [];
                return CadToolOutcome.Nothing;
            case Step.Join:
                return JoinSelected(env);
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _ops == 0 ? null : UndoOperation();

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_step is not (Step.MoveTo or Step.InsertAt) || Current(env) is not { } polyline)
        {
            return [];
        }

        var ghost = _step == Step.MoveTo
            ? CadPolylineEdit.TryMoveVertex(polyline, _vertex, Cp(cursor), out _)
            : CadPolylineEdit.TryInsertVertex(polyline, _vertex, Cp(cursor), out _);
        return ghost is null ? [] : [CadEntityStyle.CopyFrom(new CadPolyline(0, ghost.Layer, ghost.Vertices, ghost.Closed), ghost)];
    }

    // ------------------------------------------------------------------ opcije

    private CadToolOutcome ConvertText(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "Y" or "YES":
                return ConvertPending(env);
            case "N" or "NO":
                return new CadToolOutcome(null, "  PEDIT: objekt nije pretvoren.", End: true);
            default:
                return CadToolOutcome.Say("PEDIT: upišite Y ili N.");
        }
    }

    private CadToolOutcome ConvertPending(CadToolEnv env)
    {
        if (_pendingConvert is null || env.Document.FindEntity(_pendingConvert.Id) is not { } source)
        {
            return Vanished();
        }

        var polyline = CadPolylineEdit.TryFromEntity(source, out var reason);
        if (polyline is null)
        {
            return new CadToolOutcome(null, "PEDIT: " + reason, End: true);
        }

        _id = polyline.Id;
        _converted = true;
        _ops++;
        _step = Step.Main;
        return Edit(polyline, "PEDIT: pretvori u polilineju");
    }

    private CadToolOutcome MainText(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "C" or "CLOSE":
                return Run(env, CadPolylineEdit.TryClose, "PEDIT: zatvori");
            case "O" or "OPEN":
                return Run(env, CadPolylineEdit.TryOpen, "PEDIT: otvori");
            case "R" or "REVERSE":
                return Reverse(env);
            case "W" or "WIDTH":
                _step = Step.Width1;
                return CadToolOutcome.Nothing;
            case "J" or "JOIN":
                _step = Step.Join;
                return CadToolOutcome.Nothing;
            case "E" or "EDIT":
                return EnterVertexMode(env);
            case "F" or "FIT" or "S" or "SPLINE":
                return CadToolOutcome.Say("PEDIT: Fit i Spline nisu podržani. Aproksimacija bi uništila pravu geometriju (lukove i širine). Upišite ? za opis naredbe.");
            case "U" or "UNDO":
                return _ops == 0 ? CadToolOutcome.Say("PEDIT: nema izmjena za poništiti.") : UndoOperation();
            case "X" or "EXIT":
                return new CadToolOutcome(null, null, End: true);
            default:
                return CadToolOutcome.Say("PEDIT: nepoznata opcija " + keyword + ". Upišite ? za opis naredbe.");
        }
    }

    private CadToolOutcome JoinText(string keyword)
    {
        switch (keyword)
        {
            case "F" or "FUZZ":
                _awaitFuzz = true;
                return CadToolOutcome.Say(Inv($"PEDIT: upišite toleranciju spoja <{_fuzz:0.######}>:"));
            case "W" or "WIDTH":
                _joinWidths = _joinWidths == CadJoinWidthMode.Refuse ? CadJoinWidthMode.Keep : CadJoinWidthMode.Refuse;
                return CadToolOutcome.Say(_joinWidths == CadJoinWidthMode.Refuse
                    ? "  Različite širine na spoju: spoj se odbija."
                    : "  Različite širine na spoju: širine segmenata se zadržavaju (skok širine je dopušten).");
            default:
                return CadToolOutcome.Say("PEDIT: nepoznata opcija " + keyword + ".");
        }
    }

    private CadToolOutcome VertexText(CadToolEnv env, string keyword)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        var count = polyline.Vertices.Count;
        switch (keyword)
        {
            case "N" or "NEXT":
                _vertex = polyline.Closed ? (_vertex + 1) % count : Math.Min(_vertex + 1, count - 1);
                SetMarker(polyline);
                return CadToolOutcome.Say(Inv($"  Vrh {_vertex + 1}/{count}"));
            case "P" or "PREVIOUS":
                _vertex = polyline.Closed ? (_vertex - 1 + count) % count : Math.Max(_vertex - 1, 0);
                SetMarker(polyline);
                return CadToolOutcome.Say(Inv($"  Vrh {_vertex + 1}/{count}"));
            case "M" or "MOVE":
                _vertexPoint = new Point2(polyline.Vertices[_vertex].X, polyline.Vertices[_vertex].Y);
                _step = Step.MoveTo;
                return CadToolOutcome.Nothing;
            case "I" or "INSERT":
                _vertexPoint = new Point2(polyline.Vertices[_vertex].X, polyline.Vertices[_vertex].Y);
                _step = Step.InsertAt;
                return CadToolOutcome.Nothing;
            case "D" or "DELETE":
                {
                    var result = CadPolylineEdit.TryDeleteVertex(polyline, _vertex, out var reason);
                    if (result is null)
                    {
                        return CadToolOutcome.Say("PEDIT: " + reason);
                    }

                    var description = Inv($"PEDIT: obriši vrh {_vertex + 1}");
                    _vertex = Math.Min(_vertex, result.Vertices.Count - 1);
                    _ops++;
                    SetMarker(result);
                    return Edit(result, description);
                }

            case "W" or "WIDTH":
                if (_vertex >= CadPolylineEdit.SegmentCount(polyline))
                {
                    return CadToolOutcome.Say("PEDIT: iz ovog vrha ne počinje nijedan segment.");
                }

                _step = Step.VertexWidth1;
                return CadToolOutcome.Nothing;
            case "X" or "EXIT":
                _step = Step.Main;
                _marker = [];
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Say("PEDIT: nepoznata opcija " + keyword + ". Upišite ? za opis naredbe.");
        }
    }

    private CadToolOutcome EnterVertexMode(CadToolEnv env)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        _vertex = 0;
        _step = Step.Vertex;
        SetMarker(polyline);
        return CadToolOutcome.Say(Inv($"  Vrh 1/{polyline.Vertices.Count}"));
    }

    private CadToolOutcome Reverse(CadToolEnv env)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        _ops++;
        return Edit(CadPolylineEdit.Reverse(polyline), "PEDIT: obrni smjer");
    }

    private CadToolOutcome ApplyWidth(CadToolEnv env, double end)
    {
        if (!double.IsFinite(end) || end < 0)
        {
            return CadToolOutcome.Say("PEDIT: širina mora biti broj veći ili jednak 0.");
        }

        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        var segmentMode = _step == Step.VertexWidth2;
        var result = segmentMode
            ? CadPolylineEdit.TrySetSegmentWidth(polyline, _vertex, _firstWidth, end, out var reason)
            : CadPolylineEdit.TrySetWidth(polyline, _firstWidth, end, out reason);
        if (result is null)
        {
            _step = segmentMode ? Step.Vertex : Step.Main;
            return CadToolOutcome.Say("PEDIT: " + reason);
        }

        _ops++;
        _step = segmentMode ? Step.Vertex : Step.Main;
        return Edit(result, segmentMode ? Inv($"PEDIT: širina segmenta {_vertex + 1}") : "PEDIT: širina");
    }

    private CadToolOutcome JoinSelected(CadToolEnv env)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        var selected = env.Selected.Where(e => e.Id != _id).ToArray();
        if (selected.Length == 0)
        {
            return CadToolOutcome.Say("PEDIT: odaberite objekte koje treba spojiti (klik ili okvir), pa Enter.");
        }

        if (polyline.Closed)
        {
            _step = Step.Main;
            return CadToolOutcome.Say("PEDIT: zatvorena polilinija se ne može spajati. Najprije je otvorite (O).");
        }

        var outcome = CadJoin.JoinTo(polyline, selected, _fuzz, _joinWidths);
        _step = Step.Main;
        var notes = outcome.Notes.Select(n => "  " + n);
        if (outcome.Groups.Count == 0)
        {
            return CadToolOutcome.Say(string.Join('\n', notes.Prepend("PEDIT: odabrani objekti se ne mogu spojiti; ništa nije promijenjeno.")));
        }

        var group = outcome.Groups[0];
        var remove = group.SourceIds.Where(id => id != _id).ToArray();
        var description = Inv($"PEDIT: spoji ({group.SourceIds.Count - 1})");
        _ops++;
        var message = string.Join('\n', new[] { "  " + description }.Concat(notes));
        // Spojena polilinija poprima svojstva tekućeg sloja (sloj + boja/tip/debljina ByLayer), kao u AutoCAD-u.
        var joined = group.Result with
        {
            Layer = env.Layer,
            Color = CadEntity.ByLayerColor,
            Linetype = CadEntity.ByLayerLinetype,
            Lineweight = CadEntity.ByLayerLineweight,
        };
        _target = joined as CadPolyline;
        return new CadToolOutcome(new CadToolEdit(remove, [], [joined], description), message);
    }

    private CadToolOutcome UndoOperation()
    {
        _ops--;
        _marker = [];
        if (_converted && _ops == 0)
        {
            _converted = false;
            _step = Step.Pick;
        }
        else if (_step is Step.Vertex or Step.MoveTo or Step.InsertAt or Step.VertexWidth1 or Step.VertexWidth2)
        {
            _step = Step.Main;
        }

        return new CadToolOutcome(null, "  Zadnja izmjena poništena.", UndoLast: true);
    }

    // ------------------------------------------------------------------ pomoćno

    private delegate CadPolyline? PolylineOp(CadPolyline polyline, out string? reason);

    private delegate CadPolyline? PointOp(CadPolyline polyline, int vertex, CadPoint point, out string? reason);

    private CadToolOutcome Run(CadToolEnv env, PolylineOp op, string description)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        var result = op(polyline, out var reason);
        if (result is null)
        {
            return CadToolOutcome.Say("PEDIT: " + reason);
        }

        _ops++;
        return Edit(result, description);
    }

    private CadToolOutcome Run(CadToolEnv env, PointOp op, Point2 point, string description, Step next, bool advanceVertex)
    {
        if (Current(env) is not { } polyline)
        {
            return Vanished();
        }

        var result = op(polyline, _vertex, Cp(point), out var reason);
        if (result is null)
        {
            return CadToolOutcome.Say("PEDIT: " + reason);
        }

        _ops++;
        _step = next;
        if (advanceVertex)
        {
            _vertex = Math.Min(_vertex + 1, result.Vertices.Count - 1);
        }

        SetMarker(result);
        return Edit(result, description);
    }

    private CadToolOutcome Edit(CadPolyline updated, string description)
    {
        _target = updated;
        return new(new CadToolEdit([], [], [updated], description), "  " + description);
    }

    private CadPolyline? Current(CadToolEnv env)
    {
        _target = env.Document.FindEntity(_id) as CadPolyline;
        return _target;
    }

    private static CadToolOutcome Vanished() => new(null, "PEDIT: polilinija više ne postoji.", End: true);

    private void SetMarker(CadPolyline polyline)
    {
        if (polyline.Vertices.Count == 0)
        {
            _marker = [];
            return;
        }

        _vertex = Math.Clamp(_vertex, 0, polyline.Vertices.Count - 1);
        var v = polyline.Vertices[_vertex];
        var bounds = polyline.Bounds;
        var size = Math.Max(Math.Max(bounds.MaxX - bounds.MinX, bounds.MaxY - bounds.MinY) * 0.025, 1e-3);
        _marker =
        [
            new CadLine(0, polyline.Layer, new CadPoint(v.X - size, v.Y - size), new CadPoint(v.X + size, v.Y + size)),
            new CadLine(0, polyline.Layer, new CadPoint(v.X - size, v.Y + size), new CadPoint(v.X + size, v.Y - size)),
        ];
    }
}
