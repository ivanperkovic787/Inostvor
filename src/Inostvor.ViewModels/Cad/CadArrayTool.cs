using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// ARRAY (AutoCAD 2021 tok): odabir objekata → vrsta niza [Rectangular/PAth/POlar] → izbornik opcija vrste niza dok se ne izađe s eXit/Enter.
/// Rectangular: ASsociative, Base point, COUnt, Spacing (+Unit cell), COLumns (+Total), Rows (+Total, elevation), Levels, eXit.
/// POlar: središte [Base point/Axis of rotation], pa ASsociative, Base point, Items, Angle between, Fill angle, ROWs, Levels, ROTate items, eXit.
/// PAth: odabir krivulje, pa ASsociative, Method [Divide/Measure], Base point, Tangent direction, Items, Align items, Z direction, eXit.
/// OGRANIČENJA (izričito, ne tiho): niz je NEASOCIJATIVAN (kao ARRAYCLASSIC) jer model nema objekt niza — ASsociative Yes se odbija; razine (Levels),
/// elevacija redaka, Z direction i Axis of rotation su 3D opcije i prihvaćaju samo vrijednost koja ne mijenja ravninski rezultat (1 razina, elevacija 0).
/// Hvatanje hvataljki za uređivanje niza ne postoji (nema asocijativnog niza); opcije se zadaju u naredbenom retku PRIJE izlaska. Jedan korak Undo.
/// </summary>
internal sealed class CadArrayTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private enum Kind
    {
        None,
        Rectangular,
        Polar,
        Path,
    }

    private sealed record Question(
        string Prompt,
        Func<double, string?>? OnNumber = null,
        Func<Point2, string?>? OnPoint = null,
        Func<string, string?>? OnKeyword = null,
        Func<string?>? OnEnter = null,
        Func<CadEntity, string?>? OnEntity = null);

    private bool _started;
    private Kind _kind;
    private Question? _q;
    private Point2? _lastPoint;

    // Pravokutni
    private int _rows = 3;
    private int _columns = 4;
    private double _rowSpacing = 1;
    private double _columnSpacing = 1;
    private bool _total;
    private int _pendingColumns;
    private Point2 _unitFirst;

    // Polarni
    private Point2? _center;
    private int _items = 6;
    private double _fill = 360;
    private int _polarRows = 1;
    private double _polarRowSpacing = 1;
    private bool _rotateItems = true;

    // Putanja
    private CadCurvePath? _path;
    private CadPathMethod _method = CadPathMethod.Measure;
    private double _pathSpacing = 1;
    private int _pathCount = 6;
    private bool _pathCountSet;
    private bool _align = true;
    private double _itemDirection;
    private Point2 _tangentFirst;

    private Point2? _base;

    public override string Name => "ARRAY";

    public override bool AcceptsNumber => Started() && _q?.OnNumber is not null;

    public override CadToolWants Wants => CurrentPhase == Phase.Select ? CadToolWants.Selection : _q?.OnEntity is not null ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => Started() ? _lastPoint : null;

    public override string Prompt => Started() ? (_q ?? Menu()).Prompt : SelectPrompt;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase == Phase.Select)
        {
            var outcome = base.Finish(env);
            if (CurrentPhase != Phase.Select)
            {
                Started();
            }

            return outcome;
        }

        if (_q is not null)
        {
            var error = _q.OnEnter is null ? "Ovdje se očekuje vrijednost ili opcija." : _q.OnEnter();
            return error is null ? CadToolOutcome.Nothing : CadToolOutcome.Say(error);
        }

        return _kind == Kind.None ? new CadToolOutcome(null, null, End: true) : Build();
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (Started() && _q?.OnEntity is { } handler)
        {
            var error = handler(entity);
            return error is null ? CadToolOutcome.Nothing : CadToolOutcome.Say(error);
        }

        return base.Pick(env, entity, click);
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!Started())
        {
            return CadToolOutcome.Say("ARRAY: najprije odaberite objekte i pritisnite Enter.");
        }

        if (_q?.OnPoint is not { } handler)
        {
            return CadToolOutcome.Say("Ovdje točka nije očekivana; upišite vrijednost ili opciju.");
        }

        _lastPoint = point;
        var error = handler(point);
        return error is null ? CadToolOutcome.Nothing : CadToolOutcome.Say(error);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!Started() || _q?.OnNumber is not { } handler)
        {
            return base.Number(env, value);
        }

        var error = handler(value);
        return error is null ? CadToolOutcome.Nothing : CadToolOutcome.Say(error);
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (!Started())
        {
            return base.Text(env, keyword);
        }

        var question = _q ?? Menu();
        var error = question.OnKeyword?.Invoke(keyword.Trim());
        if (question.OnKeyword is null)
        {
            return base.Text(env, keyword);
        }

        return error is null ? CadToolOutcome.Nothing : CadToolOutcome.Say(error);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (!Started() || _kind == Kind.None || _q is not null)
        {
            return [];
        }

        var result = Compute();
        return result is { Success: true } && result.Items.Count + Items.Count <= MaxPreviewEntities * 10
            ? result.Items
            : [];
    }

    // ------------------------------------------------------------------------------------------------ pokretanje i izbornici

    private bool Started()
    {
        if (CurrentPhase == Phase.Select)
        {
            return false;
        }

        if (!_started)
        {
            _started = true;
            var box = Items[0].Bounds;
            foreach (var e in Items.Skip(1))
            {
                box = box.Union(e.Bounds);
            }

            var w = box.MaxX - box.MinX;
            var h = box.MaxY - box.MinY;
            _columnSpacing = w > 1e-9 ? w * 1.5 : 1;
            _rowSpacing = h > 1e-9 ? h * 1.5 : 1;
            _polarRowSpacing = _rowSpacing;
            _pathSpacing = w > 1e-9 ? w : (h > 1e-9 ? h : 1);
            var centroid = CadArrayOps.Centroid(Items);
            _base = new Point2(centroid.X, centroid.Y);
            _q = TypeQuestion();
        }

        return true;
    }

    private Question TypeQuestion() => new(
        "ARRAY Unesite vrstu niza [Rectangular/PAth/POlar] <Rectangular>:",
        OnKeyword: k =>
        {
            if (Is(k, "R", "RECTANGULAR"))
            {
                return Choose(Kind.Rectangular);
            }

            if (Is(k, "PA", "PATH"))
            {
                return Choose(Kind.Path);
            }

            if (Is(k, "PO", "POLAR"))
            {
                return Choose(Kind.Polar);
            }

            return "Nepoznata opcija: " + k + ".";
        },
        OnEnter: () => Choose(Kind.Rectangular));

    private string? Choose(Kind kind)
    {
        _kind = kind;
        switch (kind)
        {
            case Kind.Polar:
                _q = new Question(
                    "ARRAY Odredite središte niza ili [Base point/Axis of rotation]:",
                    OnPoint: p =>
                    {
                        _center = p;
                        _q = null;
                        return null;
                    },
                    OnKeyword: k =>
                    {
                        if (Is(k, "B", "BASE"))
                        {
                            _q = BasePointQuestion(null);
                            return null;
                        }

                        if (Is(k, "A", "AXIS"))
                        {
                            return "Os rotacije (Axis of rotation) je 3D opcija; ravninski model koristi samo os Z kroz središte.";
                        }

                        return "Nepoznata opcija: " + k + ".";
                    });
                break;
            case Kind.Path:
                _q = new Question("ARRAY Odaberite krivulju putanje:", OnEntity: PickPath);
                break;
            default:
                _q = null;
                break;
        }

        return null;
    }

    private string? PickPath(CadEntity entity)
    {
        if (!CadCurvePath.TryCreate(entity, out var path) || path is null)
        {
            return "ARRAY: putanja mora biti dužina, luk, kružnica, polilinija, elipsa ili spline.";
        }

        _path = path;
        _q = null;
        return null;
    }

    private Question Menu() => _kind switch
    {
        Kind.Polar => new Question(
            "ARRAY Odaberite hvataljku ili [ASsociative/Base point/Items/Angle between/Fill angle/ROWs/Levels/ROTate items/eXit] <eXit>:",
            OnKeyword: PolarKeyword,
            OnEnter: () => null),
        Kind.Path => new Question(
            "ARRAY Odaberite hvataljku ili [ASsociative/Method/Base point/Tangent direction/Items/Align items/Z direction/eXit] <eXit>:",
            OnKeyword: PathKeyword,
            OnEnter: () => null),
        _ => new Question(
            "ARRAY Odaberite hvataljku ili [ASsociative/Base point/COUnt/Spacing/COLumns/Rows/Levels/eXit] <eXit>:",
            OnKeyword: RectKeyword,
            OnEnter: () => null),
    };

    // ------------------------------------------------------------------------------------------------ opcije

    private string? CommonKeyword(string k)
    {
        if (Is(k, "AS", "ASSOCIATIVE"))
        {
            _q = new Question(
                "ARRAY Stvoriti asocijativni niz [Yes/No] <No>:",
                OnKeyword: a => Is(a, "Y", "YES")
                    ? "Asocijativni niz nije podržan (model nema objekt niza); niz se stvara kao zasebni objekti (ASsociative = No)."
                    : Is(a, "N", "NO") ? Done() : "Odgovorite Y ili N.",
                OnEnter: Done);
            return null;
        }

        if (Is(k, "L", "LEVELS"))
        {
            _q = new Question(
                "ARRAY Unesite broj razina <1>:",
                OnNumber: v => Math.Abs(v - 1) < 1e-9 ? Done() : "Razine su 3D opcija; ravninski model podržava samo 1 razinu.",
                OnEnter: Done);
            return null;
        }

        if (Is(k, "X", "EXIT"))
        {
            _q = null;
            return null;
        }

        return "Nepoznata opcija: " + k + ".";
    }

    private string? Done()
    {
        _q = null;
        return null;
    }

    private Question BasePointQuestion(Question? returnTo)
        => new("ARRAY Odredite baznu točku:", OnPoint: p =>
        {
            _base = p;
            _q = returnTo;
            return null;
        });

    private string? RectKeyword(string k)
    {
        if (Is(k, "B", "BASE"))
        {
            _q = BasePointQuestion(null);
            return null;
        }

        if (Is(k, "COU", "COUNT"))
        {
            _q = IntQuestion(Inv($"ARRAY Unesite broj stupaca <{_columns}>:"), _columns, v =>
            {
                _columns = v;
                _q = IntQuestion(Inv($"ARRAY Unesite broj redaka <{_rows}>:"), _rows, r =>
                {
                    _rows = r;
                    return Done();
                });
                return null;
            });
            return null;
        }

        if (Is(k, "S", "SPACING"))
        {
            _q = SpacingColumnQuestion();
            return null;
        }

        if (Is(k, "COL", "COLUMNS"))
        {
            _q = IntQuestion(Inv($"ARRAY Unesite broj stupaca <{_columns}>:"), _columns, v =>
            {
                _pendingColumns = v;
                _total = false;
                _q = DistanceQuestion("stupaca", _columnSpacing, _pendingColumns, d =>
                {
                    _columns = _pendingColumns;
                    _columnSpacing = d;
                    return Done();
                });
                return null;
            });
            return null;
        }

        if (Is(k, "R", "ROWS"))
        {
            _q = IntQuestion(Inv($"ARRAY Unesite broj redaka <{_rows}>:"), _rows, v =>
            {
                var pending = v;
                _total = false;
                _q = DistanceQuestion("redaka", _rowSpacing, pending, d =>
                {
                    _rows = pending;
                    _rowSpacing = d;
                    _q = ElevationQuestion();
                    return null;
                });
                return null;
            });
            return null;
        }

        return CommonKeyword(k);
    }

    private Question SpacingColumnQuestion() => new(
        Inv($"ARRAY Odredite razmak među stupcima ili [Unit cell] <{_columnSpacing}>:"),
        OnNumber: v =>
        {
            _columnSpacing = v;
            _q = new Question(
                Inv($"ARRAY Odredite razmak među redcima <{_rowSpacing}>:"),
                OnNumber: r =>
                {
                    _rowSpacing = r;
                    return Done();
                },
                OnEnter: Done);
            return null;
        },
        OnPoint: p =>
        {
            _unitFirst = p;
            _q = new Question(
                "ARRAY Odredite suprotni kut jedinične ćelije:",
                OnPoint: o =>
                {
                    _columnSpacing = o.X - _unitFirst.X;
                    _rowSpacing = o.Y - _unitFirst.Y;
                    return Done();
                });
            return null;
        },
        OnKeyword: k =>
        {
            if (Is(k, "U", "UNIT"))
            {
                _q = new Question("ARRAY Odredite prvi kut jedinične ćelije:", OnPoint: p =>
                {
                    _unitFirst = p;
                    _q = new Question("ARRAY Odredite suprotni kut jedinične ćelije:", OnPoint: o =>
                    {
                        _columnSpacing = o.X - _unitFirst.X;
                        _rowSpacing = o.Y - _unitFirst.Y;
                        return Done();
                    });
                    return null;
                });
                return null;
            }

            return "Nepoznata opcija: " + k + ".";
        },
        OnEnter: () =>
        {
            _q = new Question(
                Inv($"ARRAY Odredite razmak među redcima <{_rowSpacing}>:"),
                OnNumber: r =>
                {
                    _rowSpacing = r;
                    return Done();
                },
                OnEnter: Done);
            return null;
        });

    private Question DistanceQuestion(string what, double current, int count, Func<double, string?> accept) => new(
        Inv($"ARRAY Odredite razmak među {what} ili [Total] <{current}>:"),
        OnNumber: v =>
        {
            if (_total)
            {
                if (count < 2)
                {
                    return "Ukupni razmak traži barem 2 stavke.";
                }

                return accept(v / (count - 1));
            }

            return accept(v);
        },
        OnKeyword: k =>
        {
            if (Is(k, "T", "TOTAL"))
            {
                _total = true;
                _q = DistanceQuestion(what, current, count, accept) with { Prompt = Inv($"ARRAY Odredite ukupni razmak za {what}:") };
                return null;
            }

            return "Nepoznata opcija: " + k + ".";
        },
        OnEnter: () => accept(current));

    private Question ElevationQuestion() => new(
        "ARRAY Odredite korak elevacije među redcima <0>:",
        OnNumber: v => Math.Abs(v) < 1e-12 ? Done() : "Elevacija je 3D opcija; ravninski model prihvaća samo 0.",
        OnEnter: Done);

    private static Question IntQuestion(string prompt, int current, Func<int, string?> accept) => new(
        prompt,
        OnNumber: v =>
        {
            var n = (int)Math.Round(v);
            return Math.Abs(v - n) > 1e-9 || n is < 1 or > 32767
                ? "Broj mora biti cijeli broj između 1 i 32767."
                : accept(n);
        },
        OnEnter: () => accept(current));

    private string? PolarKeyword(string k)
    {
        if (Is(k, "B", "BASE"))
        {
            _q = BasePointQuestion(null);
            return null;
        }

        if (Is(k, "I", "ITEMS"))
        {
            _q = IntQuestion(Inv($"ARRAY Unesite broj stavki u nizu <{_items}>:"), _items, v =>
            {
                _items = v;
                return Done();
            });
            return null;
        }

        if (Is(k, "A", "ANGLE"))
        {
            var between = _items <= 1 ? _fill : (Math.Abs(Math.Abs(_fill) - 360) < 1e-9 ? _fill / _items : _fill / (_items - 1));
            _q = new Question(
                Inv($"ARRAY Odredite kut među stavkama <{between}>:"),
                OnNumber: v =>
                {
                    if (Math.Abs(v) < 1e-12)
                    {
                        return "Kut među stavkama ne smije biti nula.";
                    }

                    _fill = Math.Abs((v * _items) - Math.Sign(v) * 360) < 1e-9 ? Math.Sign(v) * 360 : v * Math.Max(1, _items - 1);
                    return Done();
                },
                OnEnter: Done);
            return null;
        }

        if (Is(k, "F", "FILL"))
        {
            _q = new Question(
                Inv($"ARRAY Odredite kut popunjavanja (+ suprotno od kazaljke, − u smjeru kazaljke) <{_fill}>:"),
                OnNumber: v =>
                {
                    if (Math.Abs(v) < 1e-12 || Math.Abs(v) > 360 + 1e-9)
                    {
                        return "Kut popunjavanja mora biti između −360 i 360 i različit od nule.";
                    }

                    _fill = v;
                    return Done();
                },
                OnEnter: Done);
            return null;
        }

        if (Is(k, "ROW", "ROWS"))
        {
            _q = IntQuestion(Inv($"ARRAY Unesite broj redaka <{_polarRows}>:"), _polarRows, v =>
            {
                var pending = v;
                _total = false;
                _q = DistanceQuestion("redaka", _polarRowSpacing, pending, d =>
                {
                    _polarRows = pending;
                    _polarRowSpacing = d;
                    _q = ElevationQuestion();
                    return null;
                });
                return null;
            });
            return null;
        }

        if (Is(k, "ROT", "ROTATE"))
        {
            _q = new Question(
                "ARRAY Zakretati stavke niza [Yes/No] <Yes>:",
                OnKeyword: a =>
                {
                    if (Is(a, "Y", "YES"))
                    {
                        _rotateItems = true;
                        return Done();
                    }

                    if (Is(a, "N", "NO"))
                    {
                        _rotateItems = false;
                        return Done();
                    }

                    return "Odgovorite Y ili N.";
                },
                OnEnter: Done);
            return null;
        }

        return CommonKeyword(k);
    }

    private string? PathKeyword(string k)
    {
        if (Is(k, "M", "METHOD"))
        {
            _q = new Question(
                Inv($"ARRAY Unesite način po putanji [Divide/Measure] <{_method}>:"),
                OnKeyword: a =>
                {
                    if (Is(a, "D", "DIVIDE"))
                    {
                        _method = CadPathMethod.Divide;
                        return Done();
                    }

                    if (Is(a, "M", "MEASURE"))
                    {
                        _method = CadPathMethod.Measure;
                        return Done();
                    }

                    return "Odgovorite Divide ili Measure.";
                },
                OnEnter: Done);
            return null;
        }

        if (Is(k, "B", "BASE"))
        {
            _q = BasePointQuestion(null);
            return null;
        }

        if (Is(k, "T", "TANGENT"))
        {
            _q = new Question(
                "ARRAY Odredite prvu točku vektora smjera tangente ili [Normal]:",
                OnPoint: p =>
                {
                    _tangentFirst = p;
                    _q = new Question("ARRAY Odredite drugu točku vektora smjera tangente:", OnPoint: o =>
                    {
                        if (Distance(_tangentFirst, o) < 1e-9)
                        {
                            return "Točke smjera moraju biti različite.";
                        }

                        _itemDirection = Math.Atan2(o.Y - _tangentFirst.Y, o.X - _tangentFirst.X) * 180.0 / Math.PI;
                        return Done();
                    });
                    return null;
                },
                OnKeyword: a => Is(a, "N", "NORMAL")
                    ? "Normal je opcija 3D orijentacije stavki; ravninski model koristi smjer tangente (Tangent direction)."
                    : "Nepoznata opcija: " + a + ".");
            return null;
        }

        if (Is(k, "I", "ITEMS"))
        {
            if (_method == CadPathMethod.Divide)
            {
                _q = IntQuestion(Inv($"ARRAY Unesite broj stavki duž putanje <{_pathCount}>:"), _pathCount, v =>
                {
                    _pathCount = v;
                    _pathCountSet = true;
                    return Done();
                });
            }
            else
            {
                _q = new Question(
                    Inv($"ARRAY Odredite razmak među stavkama <{_pathSpacing}>:"),
                    OnNumber: v =>
                    {
                        if (!(v > 0))
                        {
                            return "Razmak mora biti pozitivan.";
                        }

                        _pathSpacing = v;
                        _q = IntQuestion(
                            Inv($"ARRAY Unesite broj stavki ili [Fill entire path] <{_pathCount}>:"),
                            _pathCount,
                            n =>
                            {
                                _pathCount = n;
                                _pathCountSet = true;
                                return Done();
                            });
                        return null;
                    },
                    OnEnter: () =>
                    {
                        _q = null;
                        return null;
                    });
            }

            return null;
        }

        if (Is(k, "A", "ALIGN"))
        {
            _q = new Question(
                "ARRAY Poravnati stavke s putanjom [Yes/No] <Yes>:",
                OnKeyword: a =>
                {
                    if (Is(a, "Y", "YES"))
                    {
                        _align = true;
                        return Done();
                    }

                    if (Is(a, "N", "NO"))
                    {
                        _align = false;
                        return Done();
                    }

                    return "Odgovorite Y ili N.";
                },
                OnEnter: Done);
            return null;
        }

        if (Is(k, "Z", "ZDIRECTION"))
        {
            return "Z direction je 3D opcija; ravninski model koristi samo os Z.";
        }

        return CommonKeyword(k);
    }

    // ------------------------------------------------------------------------------------------------ rezultat

    private CadArrayResult? Compute()
    {
        var basePoint = _base is { } b ? Cp(b) : CadArrayOps.Centroid(Items);
        switch (_kind)
        {
            case Kind.Rectangular:
                return CadArrayOps.Rectangular(Items, _rows, _columns, _rowSpacing, _columnSpacing);
            case Kind.Polar:
                return _center is { } c
                    ? CadArrayOps.Polar(Items, Cp(c), basePoint, _items, _fill, _rotateItems, _polarRows, _polarRowSpacing)
                    : CadArrayResult.Fail("Središte niza nije zadano.");
            case Kind.Path when _path is not null:
                var value = _method == CadPathMethod.Divide ? _pathCount : _pathSpacing;
                return CadArrayOps.Path(
                    Items, _path, basePoint, _method, value, _align, _itemDirection, _method == CadPathMethod.Measure && _pathCountSet ? _pathCount : null);
            default:
                return null;
        }
    }

    private CadToolOutcome Build()
    {
        var result = Compute();
        if (result is null)
        {
            return CadToolOutcome.Say("ARRAY: nepotpuni parametri niza.");
        }

        if (!result.Success)
        {
            return CadToolOutcome.Say("ARRAY: " + result.Failure);
        }

        var added = result.Items.Where(e => e.Id == 0).ToList();
        var replaced = result.Items.Where(e => e.Id != 0).ToList(); // samo path niz: izvornici prelaze na početak putanje
        var count = result.Items.Count + (_kind == Kind.Path ? 0 : Items.Count);
        var description = Inv($"ARRAY ({_kind}, {count} objekata)");
        return new CadToolOutcome(
            new CadToolEdit([], added, replaced, description),
            CadMoveTool.CombineNotes("  " + description + " — neasocijativan niz", result.Note),
            End: true);
    }

    private static bool Is(string typed, string abbreviation, string full)
        => typed.Length >= abbreviation.Length
            && typed.StartsWith(abbreviation, StringComparison.OrdinalIgnoreCase)
            && full.StartsWith(typed, StringComparison.OrdinalIgnoreCase);
}
