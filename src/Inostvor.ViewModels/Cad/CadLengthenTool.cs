using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// LENGTHEN: mijenja duljinu dužine, luka, krajnjeg segmenta otvorene polilinije ili skraćuje spline, s kraja bližeg kliku
/// (vidi <see cref="CadLengthen"/>). Načini: DE (Delta: promjena duljine, kod luka i A = kut), P (Percent: postotak duljine),
/// T (Total: nova ukupna duljina), DY (Dynamic: novi kraj zadajete točkom). Klik na objekt bez načina ispisuje njegovu duljinu.
/// Svaka promjena je jedan korak Undo; naredba traje do Entera.
/// </summary>
internal sealed class CadLengthenTool : CadTool
{
    internal const string HelpMessage =
        "LENGTHEN mijenja duljinu objekta s kraja bližeg kliku (svaka promjena = jedan korak Undo; Enter završava).\n"
        + "  DE (Delta): promjena duljine, negativna skraćuje; kod luka A pa kut u stupnjevima. P (Percent): nova duljina u postotku izvorne.\n"
        + "  T (Total): nova ukupna duljina. DY (Dynamic): kraj se pomiče na zadanu točku (pregled prati miš).\n"
        + "  Dužina: po pravcu. Luk: po kružnici. Polilinija: samo krajnji segment, ostatak se ne dira, širine W/H nastavljaju suženje.\n"
        + "  Spline: samo skraćivanje (produženje nema jednoznačan nastavak; koristite EXTEND). Zatvoreni objekti i kružnice nemaju kraj.";

    private enum Stage
    {
        Start,
        Value,
        Objects,
        DynamicPoint,
    }

    private Stage _stage = Stage.Start;
    private CadLengthenMode _mode = CadLengthenMode.Delta;
    private double _value;
    private bool _angle;
    private CadEntity? _entity;
    private CadPoint _pick;

    public override string Name => "LENGTHEN";

    public override string? HelpText => HelpMessage;

    public override CadToolWants Wants => _stage == Stage.DynamicPoint ? CadToolWants.Point : CadToolWants.Entity;

    public override bool AcceptsNumber => _stage == Stage.Value;

    public override string Prompt => _stage switch
    {
        Stage.Start => "LENGTHEN Odaberite objekt (ispis duljine) ili [DE(lta)/P(ercent)/T(otal)/DY(namic)]:",
        Stage.Value => _mode switch
        {
            CadLengthenMode.Delta => _angle
                ? "LENGTHEN Upišite promjenu kuta luka u stupnjevima (negativna skraćuje):"
                : "LENGTHEN Upišite promjenu duljine (negativna skraćuje) ili [A (kut luka)]:",
            CadLengthenMode.Percent => "LENGTHEN Upišite postotak izvorne duljine (100 = bez promjene):",
            _ => "LENGTHEN Upišite novu ukupnu duljinu:",
        },
        Stage.DynamicPoint => "LENGTHEN Odredite novi kraj:",
        _ => Inv($"LENGTHEN Odaberite objekt za promjenu ({ModeText()}) ili [DE/P/T/DY], Enter = kraj:"),
    };

    private string ModeText() => _mode switch
    {
        CadLengthenMode.Delta => _angle ? Inv($"Delta kut {_value:0.####}°") : Inv($"Delta {_value:0.####}"),
        CadLengthenMode.Percent => Inv($"Percent {_value:0.####} %"),
        CadLengthenMode.Total => Inv($"Total {_value:0.####}"),
        _ => "Dynamic",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_stage == Stage.Value && keyword is "A" or "ANGLE")
        {
            if (_mode != CadLengthenMode.Delta)
            {
                return CadToolOutcome.Say("LENGTHEN: kut je moguć samo uz Delta.");
            }

            _angle = true;
            return CadToolOutcome.Nothing;
        }

        if (_stage is Stage.Value or Stage.DynamicPoint)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "DE" or "DELTA":
                _mode = CadLengthenMode.Delta;
                _angle = false;
                _stage = Stage.Value;
                return CadToolOutcome.Nothing;
            case "P" or "PERCENT":
                _mode = CadLengthenMode.Percent;
                _stage = Stage.Value;
                return CadToolOutcome.Nothing;
            case "T" or "TOTAL":
                _mode = CadLengthenMode.Total;
                _stage = Stage.Value;
                return CadToolOutcome.Nothing;
            case "DY" or "DYNAMIC":
                _mode = CadLengthenMode.Dynamic;
                _stage = Stage.Objects;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_stage != Stage.Value)
        {
            return base.Number(env, value);
        }

        if (!double.IsFinite(value) || (_mode != CadLengthenMode.Delta && value <= 0) || (_mode == CadLengthenMode.Delta && value == 0))
        {
            return CadToolOutcome.Say(_mode == CadLengthenMode.Delta ? "LENGTHEN: promjena ne smije biti 0." : "LENGTHEN: vrijednost mora biti veća od 0.");
        }

        _value = value;
        _stage = Stage.Objects;
        return CadToolOutcome.Say("  " + ModeText());
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        switch (_stage)
        {
            case Stage.Start:
                return Describe(entity);
            case Stage.Objects:
                if (_mode == CadLengthenMode.Dynamic)
                {
                    if (!CadLengthen.TryLength(entity, out _))
                    {
                        return CadToolOutcome.Say("LENGTHEN: " + UnsupportedText(entity));
                    }

                    _entity = entity;
                    _pick = Cp(click);
                    _stage = Stage.DynamicPoint;
                    return CadToolOutcome.Nothing;
                }

                return Run(entity, CadLengthen.Apply(entity, Cp(click), _mode, ValueFor(entity)));
            default:
                return base.Pick(env, entity, click);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage != Stage.DynamicPoint || _entity is null)
        {
            return CadToolOutcome.Say("Kliknite objekt.");
        }

        var entity = _entity;
        _entity = null;
        _stage = Stage.Objects;
        return Run(entity, CadLengthen.Dynamic(entity, _pick, Cp(point)));
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage == Stage.DynamicPoint)
        {
            _stage = Stage.Objects;
            _entity = null;
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_stage != Stage.DynamicPoint || _entity is null)
        {
            return [];
        }

        var result = CadLengthen.Dynamic(_entity, _pick, Cp(cursor));
        return result.Success && result.Entity is { } e ? [e with { Id = 0 }] : [];
    }

    private double ValueFor(CadEntity entity)
        => _mode == CadLengthenMode.Delta && _angle && entity is CadArc arc ? arc.Radius * _value * Math.PI / 180.0 : _value;

    private static string UnsupportedText(CadEntity entity)
        => entity is CadPolyline { Closed: true }
            ? "zatvorena polilinija nema kraj."
            : "podržane su dužine, lukovi, otvorene polilinije i splineovi.";

    private static CadToolOutcome Describe(CadEntity entity)
    {
        if (!CadLengthen.TryLength(entity, out var length))
        {
            return CadToolOutcome.Say("LENGTHEN: " + UnsupportedText(entity));
        }

        return entity is CadArc arc
            ? CadToolOutcome.Say(Inv($"  Duljina: {length:0.####}, kut luka: {arc.SweepRadians * 180.0 / Math.PI:0.####}°"))
            : CadToolOutcome.Say(Inv($"  Duljina: {length:0.####}"));
    }

    private static CadToolOutcome Run(CadEntity entity, CadLengthenResult result)
    {
        if (!result.Success || result.Entity is null)
        {
            return CadToolOutcome.Say("LENGTHEN: " + result.Failure);
        }

        CadLengthen.TryLength(result.Entity, out var length);
        var description = Inv($"LENGTHEN: {entity.TypeName} #{entity.Id}, nova duljina {length:0.####}");
        return new CadToolOutcome(new CadToolEdit([], [], [result.Entity], description), "  " + description);
    }
}
