using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Središte objekta na koje se može osnapirati: kružnica, luk, elipsa i lučni segment polilinije.</summary>
internal static class CadCenterSource
{
    public static bool TryCenter(CadEntity entity, CadPoint click, out CadPoint center, out double radius)
    {
        center = default;
        radius = 0;
        switch (entity)
        {
            case CadCircle c:
                center = c.Center;
                radius = c.Radius;
                return true;
            case CadArc a:
                center = a.Center;
                radius = a.Radius;
                return true;
            case CadEllipse e:
                center = e.Center;
                radius = 0;
                return true;
            case CadPolyline p:
                var n = p.Vertices.Count;
                var count = p.Closed ? n : n - 1;
                var best = double.MaxValue;
                var found = false;
                for (var i = 0; i < count; i++)
                {
                    var v0 = p.Vertices[i];
                    var v1 = p.Vertices[(i + 1) % n];
                    if (Math.Abs(v0.Bulge) < 1e-12)
                    {
                        continue;
                    }

                    var dx = v1.X - v0.X;
                    var dy = v1.Y - v0.Y;
                    var chord = Math.Sqrt((dx * dx) + (dy * dy));
                    var theta = 4 * Math.Atan(v0.Bulge);
                    if (chord < 1e-12 || Math.Abs(Math.Sin(theta / 2)) < 1e-12)
                    {
                        continue;
                    }

                    var r = Math.Abs(chord / (2 * Math.Sin(theta / 2)));
                    var h = chord / 2 / Math.Tan(theta / 2);
                    var cx = ((v0.X + v1.X) / 2) - (dy / chord * h);
                    var cy = ((v0.Y + v1.Y) / 2) + (dx / chord * h);
                    var miss = Math.Abs(Math.Sqrt(((click.X - cx) * (click.X - cx)) + ((click.Y - cy) * (click.Y - cy))) - r);
                    if (miss < best)
                    {
                        best = miss;
                        center = new CadPoint(cx, cy);
                        radius = r;
                        found = true;
                    }
                }

                return found;
            default:
                return false;
        }
    }
}

/// <summary>CENTERAXES (CAX): klik na kružnicu/luk, pa pomak pokazivača određuje duljinu osi (od središta do pokazivača); sloj AXIS.</summary>
internal sealed class CadCenterAxesTool : CadTool
{
    private CadPoint _center;
    private bool _picked;

    public override string Name => "CENTERAXES";

    public override CadToolWants Wants => _picked ? CadToolWants.Point : CadToolWants.Entity;

    public override Point2? BasePoint => _picked ? new Point2(_center.X, _center.Y) : null;

    public override string Prompt => _picked
        ? "CENTERAXES Odmaknite pokazivač: osi do te udaljenosti od središta (manje od polumjera = unutar kružnice, više = preko nje):"
        : "CENTERAXES Odaberite kružnicu ili luk:";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_picked)
        {
            return CadToolOutcome.Nothing;
        }

        if (!CadCenterSource.TryCenter(entity, Cp(click), out var center, out _))
        {
            return CadToolOutcome.Say("CENTERAXES: odaberite kružnicu, luk ili elipsu.");
        }

        _center = center;
        _picked = true;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!_picked)
        {
            return CadToolOutcome.Say("CENTERAXES: najprije odaberite kružnicu ili luk.");
        }

        var lines = Axes(env.Layer, point);
        if (lines.Count == 0)
        {
            return CadToolOutcome.Say("CENTERAXES: osi su preduge ili prekratke; pomaknite pokazivač.");
        }

        return new CadToolOutcome(new CadToolEdit([], lines, [], "CENTERAXES"), "  CENTERAXES: osi postavljene.", End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor) => _picked ? Axes(env.Layer, cursor) : [];

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    private List<CadEntity> Axes(string layer, Point2 cursor)
    {
        var dx = cursor.X - _center.X;
        var dy = cursor.Y - _center.Y;
        var half = Math.Sqrt((dx * dx) + (dy * dy));
        if (!(half > 1e-9) || !double.IsFinite(half))
        {
            return [];
        }

        return
        [
            new CadLine(0, layer, new CadPoint(_center.X - half, _center.Y), new CadPoint(_center.X + half, _center.Y)),
            new CadLine(0, layer, new CadPoint(_center.X, _center.Y - half), new CadPoint(_center.X, _center.Y + half)),
        ];
    }
}

/// <summary>CENTERMARK (CMK): mali križić u središtu kružnice, luka, elipse ili lučnog segmenta polilinije; veličina je veličina točke (sloj AXIS). Klikovi se nižu, Enter završava.</summary>
internal sealed class CadCenterMarkTool(Func<double> size) : CadTool
{
    public override string Name => "CENTERMARK";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => Inv($"CENTERMARK Odaberite kružnicu, luk ili lučni segment (križić veličine {size():0.###}) ili Enter za kraj:");

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (!CadCenterSource.TryCenter(entity, Cp(click), out var c, out _))
        {
            return CadToolOutcome.Say("CENTERMARK: ovaj objekt nema središte.");
        }

        var arm = size();
        if (!(arm > 0) || !double.IsFinite(arm))
        {
            return CadToolOutcome.Say("CENTERMARK: veličina križića (veličina točke) mora biti veća od nule.");
        }

        CadEntity[] lines =
        [
            new CadLine(0, env.Layer, new CadPoint(c.X - arm, c.Y), new CadPoint(c.X + arm, c.Y)),
            new CadLine(0, env.Layer, new CadPoint(c.X, c.Y - arm), new CadPoint(c.X, c.Y + arm)),
        ];
        return new CadToolOutcome(new CadToolEdit([], lines, [], "CENTERMARK"), "  CENTERMARK: križić postavljen.");
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}

/// <summary>Postavke linije prekida (MECH_ZIGZAG): vrsta, visina simbola i produžetak izvan rubova.</summary>
internal sealed class CadZigzagSettings
{
    /// <summary>Val umjesto cik-cak crte.</summary>
    public bool Wave { get; set; }

    /// <summary>Visina simbola.</summary>
    public double Size { get; set; } = 4;

    /// <summary>Produžetak linije iza prve i druge točke.</summary>
    public double Extension { get; set; } = 3;
}

/// <summary>MECH_ZIGZAG (ZZ): linija tehničkog prekida. Točka A, točka B; na sredini je cik-cak ili val zadane visine, a linija se produžuje s obje strane.</summary>
internal sealed class CadZigzagTool(CadZigzagSettings settings) : CadTool
{
    private enum Stage
    {
        First,
        Second,
        Size,
        Extension,
    }

    private Stage _stage = Stage.First;
    private Point2 _a;

    public override string Name => "MECH_ZIGZAG";

    public override bool AcceptsNumber => _stage is Stage.Size or Stage.Extension;

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _stage == Stage.Second ? _a : null;

    public override string Prompt => _stage switch
    {
        Stage.First => Inv($"MECH_ZIGZAG Prva točka na rubu komada ili [Type/Size/Extension] <{(settings.Wave ? "Wave" : "ZigZag")}, visina {settings.Size:0.###}, produžetak {settings.Extension:0.###}>:"),
        Stage.Second => "MECH_ZIGZAG Suprotna točka na drugom rubu:",
        Stage.Size => Inv($"MECH_ZIGZAG Visina simbola <{settings.Size:0.###}>:"),
        _ => Inv($"MECH_ZIGZAG Produžetak izvan rubova <{settings.Extension:0.###}>:"),
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        var k = keyword.Trim().ToUpperInvariant();
        if (_stage != Stage.First)
        {
            return base.Text(env, keyword);
        }

        if (k.Length > 0 && "TYPE".StartsWith(k, StringComparison.Ordinal))
        {
            settings.Wave = !settings.Wave;
            return CadToolOutcome.Say("  Vrsta: " + (settings.Wave ? "Wave" : "ZigZag"));
        }

        if (k.Length > 0 && "SIZE".StartsWith(k, StringComparison.Ordinal))
        {
            _stage = Stage.Size;
            return CadToolOutcome.Nothing;
        }

        if (k.Length > 0 && "EXTENSION".StartsWith(k, StringComparison.Ordinal))
        {
            _stage = Stage.Extension;
            return CadToolOutcome.Nothing;
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_stage == Stage.Size)
        {
            if (!(value > 0) || !double.IsFinite(value))
            {
                return CadToolOutcome.Say("  MECH_ZIGZAG: visina mora biti veća od nule.");
            }

            settings.Size = value;
            _stage = Stage.First;
            return CadToolOutcome.Nothing;
        }

        if (_stage == Stage.Extension)
        {
            if (!(value >= 0) || !double.IsFinite(value))
            {
                return CadToolOutcome.Say("  MECH_ZIGZAG: produžetak ne smije biti negativan.");
            }

            settings.Extension = value;
            _stage = Stage.First;
            return CadToolOutcome.Nothing;
        }

        return base.Number(env, value);
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.First:
                _a = point;
                _stage = Stage.Second;
                return CadToolOutcome.Nothing;
            case Stage.Second:
                var poly = Build(env.Layer, _a, point);
                if (poly is null)
                {
                    return CadToolOutcome.Say("  MECH_ZIGZAG: točke su preblizu jedna drugoj za simbol te visine.");
                }

                return new CadToolOutcome(new CadToolEdit([], [poly], [], "MECH_ZIGZAG"), "  MECH_ZIGZAG: linija prekida postavljena.", End: true);
            default:
                return CadToolOutcome.Nothing;
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _stage == Stage.Second && Build(env.Layer, _a, cursor) is { } poly ? [poly] : [];

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage is Stage.Size or Stage.Extension)
        {
            _stage = Stage.First;
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(null, null, End: true);
    }

    private CadPolyline? Build(string layer, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var h = settings.Size;
        if (!(len > h * 1.01) || !(h > 0))
        {
            return null;
        }

        var ux = dx / len;
        var uy = dy / len;
        var nx = -uy;
        var ny = ux;
        var mx = (a.X + b.X) / 2;
        var my = (a.Y + b.Y) / 2;
        var ext = Math.Max(0, settings.Extension);

        CadVertex At(double along, double across, double bulge)
            => new(mx + (ux * along) + (nx * across), my + (uy * along) + (ny * across), bulge);

        var start = new CadVertex(a.X - (ux * ext), a.Y - (uy * ext), 0);
        var end = new CadVertex(b.X + (ux * ext), b.Y + (uy * ext), 0);
        List<CadVertex> vertices = settings.Wave
            ? [start, At(-h / 2, 0, -2), At(0, 0, 2), At(h / 2, 0, 0), end]
            : [start, At(-h / 2, 0, 0), At(-h / 6, h / 2, 0), At(h / 6, -h / 2, 0), At(h / 2, 0, 0), end];
        return new CadPolyline(0, layer, vertices, false);
    }
}
