using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// ALIGN (2D): odabir objekata, pa parovi izvorišna/odredišna točka. Jedan par = pomak; dva para = pomak + zakretanje, a nakon njih pitanje
/// „Scale objects based on alignment points? [Yes/No] &lt;No&gt;” (jednoliko mjerilo = omjer odredišne i izvorišne udaljenosti). Treći par
/// (3D poravnanje u prostoru) NIJE podržan: model je ravninski, pa se treća izvorišna točka odbija porukom; Enter nastavlja. Jedan korak Undo.
/// </summary>
internal sealed class CadAlignTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private enum Stage
    {
        Source1,
        Destination1,
        Source2,
        Destination2,
        Source3,
        Scale,
    }

    private Stage _stage = Stage.Source1;
    private Point2 _s1;
    private Point2 _d1;
    private Point2 _s2;
    private Point2 _d2;

    public override string Name => "ALIGN";

    public override Point2? BasePoint => CurrentPhase == Phase.Select
        ? null
        : _stage switch
        {
            Stage.Destination1 => _s1,
            Stage.Destination2 => _s2,
            _ => null,
        };

    public override string Prompt => CurrentPhase == Phase.Select
        ? SelectPrompt
        : _stage switch
        {
            Stage.Source1 => "ALIGN Odredite prvu izvorišnu točku:",
            Stage.Destination1 => "ALIGN Odredite prvu odredišnu točku:",
            Stage.Source2 => "ALIGN Odredite drugu izvorišnu točku ili <nastavi>:",
            Stage.Destination2 => "ALIGN Odredite drugu odredišnu točku:",
            Stage.Source3 => "ALIGN Odredite treću izvorišnu točku ili <nastavi>:",
            _ => "ALIGN Skalirati objekte prema točkama poravnanja? [Yes/No] <No>:",
        };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Source1:
                _s1 = point;
                _stage = Stage.Destination1;
                return CadToolOutcome.Nothing;
            case Stage.Destination1:
                _d1 = point;
                _stage = Stage.Source2;
                return CadToolOutcome.Nothing;
            case Stage.Source2:
                _s2 = point;
                if (Distance(_s1, _s2) < 1e-9)
                {
                    return CadToolOutcome.Say("ALIGN: druga izvorišna točka mora biti različita od prve.");
                }

                _stage = Stage.Destination2;
                return CadToolOutcome.Nothing;
            case Stage.Destination2:
                _d2 = point;
                if (Distance(_d1, _d2) < 1e-9)
                {
                    return CadToolOutcome.Say("ALIGN: druga odredišna točka mora biti različita od prve.");
                }

                _stage = Stage.Source3;
                return CadToolOutcome.Nothing;
            case Stage.Source3:
                return CadToolOutcome.Say("ALIGN: treća točka (3D poravnanje) nije podržana u ravninskom modelu; pritisnite Enter za nastavak.");
            default:
                return CadToolOutcome.Say("Odgovorite Y ili N (Enter = N).");
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (CurrentPhase != Phase.Select && _stage == Stage.Scale)
        {
            if (keyword.Equals("Y", StringComparison.OrdinalIgnoreCase) || keyword.Equals("YES", StringComparison.OrdinalIgnoreCase))
            {
                return Build(scale: true);
            }

            if (keyword.Equals("N", StringComparison.OrdinalIgnoreCase) || keyword.Equals("NO", StringComparison.OrdinalIgnoreCase))
            {
                return Build(scale: false);
            }
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase == Phase.Select)
        {
            return base.Finish(env);
        }

        switch (_stage)
        {
            case Stage.Source2:
                return Build(scale: false, pairs: 1);
            case Stage.Source3:
                _stage = Stage.Scale;
                return CadToolOutcome.Nothing;
            case Stage.Scale:
                return Build(scale: false);
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (CurrentPhase == Phase.Select)
        {
            return [];
        }

        return _stage switch
        {
            Stage.Source2 => PreviewOf(e => CadArrayOps.Align(e, Cp(_s1), Cp(_d1), null, null, false)),
            Stage.Destination2 when Distance(_d1, cursor) > 1e-9 && Distance(_s1, _s2) > 1e-9 =>
                PreviewOf(e => CadArrayOps.Align(e, Cp(_s1), Cp(_d1), Cp(_s2), Cp(cursor), false)),
            _ => [],
        };
    }

    private CadToolOutcome Build(bool scale, int pairs = 2)
    {
        CadPoint? s2 = pairs == 2 ? Cp(_s2) : null;
        CadPoint? d2 = pairs == 2 ? Cp(_d2) : null;
        var (aligned, note) = Transform(e => CadArrayOps.Align(e, Cp(_s1), Cp(_d1), s2, d2, scale));
        if (aligned.Count == 0)
        {
            return new CadToolOutcome(null, "ALIGN: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"ALIGN ({aligned.Count}, {pairs} {(pairs == 1 ? "par" : "para")}{(scale ? ", mjerilo" : string.Empty)})");
        return new CadToolOutcome(
            new CadToolEdit([], [], aligned, description),
            CadMoveTool.CombineNotes("  " + description, note),
            End: true);
    }
}
