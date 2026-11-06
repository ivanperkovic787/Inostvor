using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Naredbe pomagala za crtanje u naredbenom retku, s redoslijedom upita i opcijama kao u AutoCAD-u 2021:
/// <list type="bullet">
/// <item>SNAP: razmak snapa ili [ON/OFF/Aspect/Rotate/Style/Type]; Rotate traži baznu točku pa kut; Style [Standard/Isometric]; Type [Polar/Grid].</item>
/// <item>GRID: razmak mreže ili [ON/OFF/Snap/Major/aDaptive/Limits/Follow/Aspect].</item>
/// <item>ORTHO: [ON/OFF]. POLARANG: polarni prirast. POLARADDANG: dodatni kutovi (popis odvojen s ;, „.” briše).</item>
/// <item>POLAR: [ON/OFF] — ekvivalent F10/gumba POLAR (AutoCAD nema naredbu POLAR; kutovi se zadaju sistemskim varijablama POLARANG i POLARADDANG).</item>
/// </list>
/// Ne podržano i izričito javljeno: Isometric stil snapa (ISOPLANE), Major/aDaptive/Limits/Follow kod mreže, različiti razmak mreže po X i Y.
/// Promjene su jedan korak Undo/Redo-a (CadViewSettings), ne mijenjaju dokument.
/// </summary>
internal sealed class CadDrawingAidsTool(string command, CadViewerViewModel vm) : CadTool
{
    private enum Stage
    {
        Main,
        AspectX,
        AspectY,
        RotateBase,
        RotateAngle,
        Style,
        SnapType,
        GridAspectX,
        GridAspectY,
        Mode,
        Angle,
        AdditionalAngles,
    }

    private Stage _stage = command switch
    {
        "POLARANG" => Stage.Angle,
        "POLARADDANG" => Stage.AdditionalAngles,
        "ORTHO" or "POLAR" => Stage.Mode,
        _ => Stage.Main,
    };

    private double _first;
    private CadPoint _base = vm.SnapBasePoint;

    public override string Name => command;

    public override bool AcceptsNumber => _stage is Stage.Main or Stage.AspectX or Stage.AspectY or Stage.RotateAngle or Stage.GridAspectX or Stage.GridAspectY or Stage.Angle;

    public override bool AcceptsFreeText => _stage == Stage.AdditionalAngles;

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => (command, _stage) switch
    {
        ("SNAP", Stage.Main) => Inv($"SNAP Odredite razmak snapa ili [ON/OFF/Aspect/Rotate/Style/Type] <{Fmt(vm.SnapSpacingX)}>:"),
        ("SNAP", Stage.AspectX) => Inv($"SNAP Odredite vodoravni razmak <{Fmt(vm.SnapSpacingX)}>:"),
        ("SNAP", Stage.AspectY) => Inv($"SNAP Odredite okomiti razmak <{Fmt(vm.SnapSpacingY)}>:"),
        ("SNAP", Stage.RotateBase) => Inv($"SNAP Odredite baznu točku <{Fmt(vm.SnapBasePoint.X)},{Fmt(vm.SnapBasePoint.Y)}>:"),
        ("SNAP", Stage.RotateAngle) => Inv($"SNAP Odredite kut rotacije <{Fmt(vm.SnapAngleDegrees)}>:"),
        ("SNAP", Stage.Style) => "SNAP Unesite stil snap rešetke [Standard/Isometric] <S>:",
        ("SNAP", Stage.SnapType) => Inv($"SNAP Unesite vrstu snapa [Polar/Grid] <{(vm.IsPolarSnapType ? "Polar" : "Grid")}>:"),
        ("GRID", Stage.Main) => Inv($"GRID Odredite razmak mreže (X) ili [ON/OFF/Snap/Major/aDaptive/Limits/Follow/Aspect] <{Fmt(vm.GridStep)}>:"),
        ("GRID", Stage.GridAspectX) => Inv($"GRID Odredite vodoravni razmak mreže (X) <{Fmt(vm.GridStep)}>:"),
        ("GRID", Stage.GridAspectY) => Inv($"GRID Odredite okomiti razmak mreže (Y) <{Fmt(vm.GridStep)}>:"),
        ("ORTHO", _) => Inv($"ORTHO Unesite način [ON/OFF] <{(vm.IsOrthoOn ? "ON" : "OFF")}>:"),
        ("POLAR", _) => Inv($"POLAR Unesite način [ON/OFF] <{(vm.IsPolarOn ? "ON" : "OFF")}>:"),
        ("POLARANG", _) => Inv($"POLARANG Unesite novu vrijednost za POLARANG <{Fmt(vm.PolarIncrementDegrees)}>:"),
        ("POLARADDANG", _) => Inv($"POLARADDANG Unesite novu vrijednost za POLARADDANG <\"{string.Join(';', vm.PolarAdditionalAngles.Select(Fmt))}\">, ili . za nijednu:"),
        _ => command + ":",
    };

    public override Point2? BasePoint => null;

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage == Stage.RotateBase)
        {
            _base = Cp(point);
            _stage = Stage.RotateAngle;
            return CadToolOutcome.Nothing;
        }

        return CadToolOutcome.Say(command + ": točka se ovdje ne očekuje.");
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Main when command == "SNAP":
                return Done(vm.SetSnapSpacing(value, value), "Razmak snapa: " + Fmt(value));
            case Stage.Main when command == "GRID":
                return Done(vm.SetGridStep(value), "Razmak mreže: " + Fmt(value));
            case Stage.AspectX:
                _first = value;
                _stage = Stage.AspectY;
                return CadToolOutcome.Nothing;
            case Stage.AspectY:
                return Done(vm.SetSnapSpacing(_first, value), "Razmak snapa: " + Fmt(_first) + " × " + Fmt(value));
            case Stage.RotateAngle:
                return Done(vm.SetSnapRotation(_base, value), "Rotacija snapa: " + Fmt(CadDrawingAids.Normalize(value)) + "°");
            case Stage.GridAspectX:
                _first = value;
                _stage = Stage.GridAspectY;
                return CadToolOutcome.Nothing;
            case Stage.GridAspectY:
                return GridAspect(_first, value);
            case Stage.Angle:
                return Done(vm.SetPolarIncrement(value), "Polarni prirast: " + Fmt(value) + "°");
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        var k = keyword.Trim();
        switch (_stage)
        {
            case Stage.Main when command == "SNAP":
                return SnapMainKeyword(env, k);
            case Stage.Main when command == "GRID":
                return GridMainKeyword(env, k);
            case Stage.Style:
                if (Is(k, "STANDARD", 1))
                {
                    return Done(true, "Stil snapa: Standard");
                }

                if (Is(k, "ISOMETRIC", 1))
                {
                    return CadToolOutcome.Say(
                        "  SNAP Isometric nije podržan: INOSTVOR nema izometrijske ravnine (ISOPLANE). Zamjena: POLAR s prirastom 30° daje izometrijske smjerove.");
                }

                return base.Text(env, keyword);
            case Stage.SnapType:
                if (Is(k, "POLAR", 1))
                {
                    return Done(vm.SetSnapType(true), "Vrsta snapa: Polar (razmak " + Fmt(vm.SnapSpacingX) + " duž polarnog kuta; djeluje uz uključen POLAR)");
                }

                if (Is(k, "GRID", 1))
                {
                    return Done(vm.SetSnapType(false), "Vrsta snapa: Grid");
                }

                return base.Text(env, keyword);
            case Stage.Mode:
                if (k.Equals("ON", StringComparison.OrdinalIgnoreCase))
                {
                    return Done(SetMode(true), command + " uključen");
                }

                if (k.Equals("OFF", StringComparison.OrdinalIgnoreCase))
                {
                    return Done(SetMode(false), command + " isključen");
                }

                return base.Text(env, keyword);
            case Stage.AdditionalAngles:
                return AdditionalAngles(k);
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.AspectX:
                _first = vm.SnapSpacingX;
                _stage = Stage.AspectY;
                return CadToolOutcome.Nothing;
            case Stage.AspectY:
                return Done(vm.SetSnapSpacing(_first, vm.SnapSpacingY), "Razmak snapa: " + Fmt(_first) + " × " + Fmt(vm.SnapSpacingY));
            case Stage.RotateBase:
                _stage = Stage.RotateAngle;
                return CadToolOutcome.Nothing;
            case Stage.RotateAngle:
                return Done(vm.SetSnapRotation(_base, vm.SnapAngleDegrees), "Rotacija snapa: " + Fmt(vm.SnapAngleDegrees) + "°");
            case Stage.GridAspectX:
                _first = vm.GridStep;
                _stage = Stage.GridAspectY;
                return CadToolOutcome.Nothing;
            case Stage.GridAspectY:
                return GridAspect(_first, vm.GridStep);
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    private CadToolOutcome SnapMainKeyword(CadToolEnv env, string k)
    {
        if (k.Equals("ON", StringComparison.OrdinalIgnoreCase))
        {
            return Done(vm.SetSnapEnabled(true), "Snap uključen");
        }

        if (k.Equals("OFF", StringComparison.OrdinalIgnoreCase))
        {
            return Done(vm.SetSnapEnabled(false), "Snap isključen");
        }

        if (Is(k, "ASPECT", 1))
        {
            _stage = Stage.AspectX;
            return CadToolOutcome.Nothing;
        }

        if (Is(k, "ROTATE", 1))
        {
            _stage = Stage.RotateBase;
            return CadToolOutcome.Nothing;
        }

        if (Is(k, "STYLE", 1))
        {
            _stage = Stage.Style;
            return CadToolOutcome.Nothing;
        }

        if (Is(k, "TYPE", 1))
        {
            _stage = Stage.SnapType;
            return CadToolOutcome.Nothing;
        }

        if (Is(k, "LEGACY", 1))
        {
            return CadToolOutcome.Say("  SNAP Legacy: snap vrijedi samo dok naredba traži točku (ponašanje Legacy = No); opcija nema drugog učinka.");
        }

        return base.Text(env, k);
    }

    private CadToolOutcome GridMainKeyword(CadToolEnv env, string k)
    {
        if (k.Equals("ON", StringComparison.OrdinalIgnoreCase))
        {
            return Done(vm.SetGridEnabled(true), "Mreža uključena");
        }

        if (k.Equals("OFF", StringComparison.OrdinalIgnoreCase))
        {
            return Done(vm.SetGridEnabled(false), "Mreža isključena");
        }

        if (Is(k, "SNAP", 1))
        {
            return Done(vm.SetGridStep(vm.SnapSpacingX), "Razmak mreže = razmak snapa: " + Fmt(vm.SnapSpacingX));
        }

        if (Is(k, "ASPECT", 1))
        {
            _stage = Stage.GridAspectX;
            return CadToolOutcome.Nothing;
        }

        if (k.Length > 1 && k.EndsWith('X') && double.TryParse(k.AsSpan(0, k.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var factor))
        {
            return Done(vm.SetGridStep(factor * vm.SnapSpacingX), "Razmak mreže: " + Fmt(factor * vm.SnapSpacingX));
        }

        if (k.EndsWith('x') && double.TryParse(k.AsSpan(0, k.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var factorLower))
        {
            return Done(vm.SetGridStep(factorLower * vm.SnapSpacingX), "Razmak mreže: " + Fmt(factorLower * vm.SnapSpacingX));
        }

        if (Is(k, "MAJOR", 1) || Is(k, "ADAPTIVE", 2) || Is(k, "LIMITS", 1) || Is(k, "FOLLOW", 1))
        {
            return CadToolOutcome.Say(
                "  GRID " + k.ToUpperInvariant() + " nije podržano: mreža INOSTVOR-a je jedna točkasta mreža bez glavnih linija, prilagodbe, ograničenja i praćenja UCS-a.");
        }

        return base.Text(env, k);
    }

    private CadToolOutcome GridAspect(double x, double y)
    {
        if (Math.Abs(x - y) > 1e-12)
        {
            return CadToolOutcome.Say("  GRID Aspect: različit razmak po X i Y nije podržan (mreža ima jedan razmak). Snap može imati različite razmake: SNAP Aspect.");
        }

        return Done(vm.SetGridStep(x), "Razmak mreže: " + Fmt(x));
    }

    private CadToolOutcome AdditionalAngles(string text)
    {
        if (text.Length == 0)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var angles = new List<double>();
        if (text != ".")
        {
            foreach (var part in text.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var angle) || !double.IsFinite(angle))
                {
                    return CadToolOutcome.Say("  POLARADDANG: '" + part + "' nije kut. Zadajte kutove odvojene s ; (npr. 30;45) ili . za nijedan.");
                }

                angles.Add(angle);
            }
        }

        return Done(vm.SetPolarAdditionalAngles(angles), angles.Count == 0 ? "Dodatni polarni kutovi: nema" : "Dodatni polarni kutovi: " + string.Join(';', angles.Select(Fmt)));
    }

    private bool SetMode(bool on) => command == "ORTHO" ? vm.SetOrthoEnabled(on) : vm.SetPolarEnabled(on);

    private static CadToolOutcome Done(bool ok, string message)
        => ok ? new CadToolOutcome(null, "  " + message, End: true) : CadToolOutcome.Nothing;

    private static bool Is(string typed, string full, int minLength)
        => typed.Length >= minLength && typed.Length <= full.Length && full.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

    private static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
