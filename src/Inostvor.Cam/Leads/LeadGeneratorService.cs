using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Cam;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Dispečer lead strategija: bira registriranu strategiju po stilu. Nove
/// strategije (Tangential, Loop, Corner, PierceOnScrap — i buduće plugin
/// strategije) dodaju se REGISTRACIJOM, bez izmjene ovog servisa ili jezgre.
/// Nepoznat/neregistriran stil → bez leada (konzervativno, nikad pogrešan lead).
///
/// SIGURNOSNA GARANCIJA (regresija s test1.dxf): lead smije rezati ISKLJUČIVO
/// otpad. Strategija predlaže geometriju, servis je verificira (LeadContainment);
/// ako ne stane, duljina se prepolavlja dok ne stane, a ispod minimuma lead se
/// IZOSTAVLJA (pierce direktno na putanji). Vrijedi za SVE strategije, uključujući
/// buduće pluginove — garancija je u servisu, ne u povjerenju prema strategiji.
/// </summary>
internal sealed class LeadGeneratorService
{
    /// <summary>Ispod ove duljine lead više nema smisla — pierce na konturi je manja šteta. [mm]</summary>
    private const double MinLeadLength = 0.5;

    private readonly Dictionary<LeadStyle, ILeadStrategy> _strategies;

    public LeadGeneratorService(IEnumerable<ILeadStrategy> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        _strategies = [];
        foreach (var strategy in strategies)
        {
            _strategies[strategy.Style] = strategy; // zadnja registracija pobjeđuje (override plugin)
        }
    }

    public IReadOnlyList<CutMove> BuildLeadIn(
        LeadStyle style, LeadContext context, IReadOnlyList<IReadOnlyList<Point2>> rings)
        => Build(style, context, rings, static (s, c) => s.BuildLeadIn(c));

    public IReadOnlyList<CutMove> BuildLeadOut(
        LeadStyle style, LeadContext context, IReadOnlyList<IReadOnlyList<Point2>> rings)
        => Build(style, context, rings, static (s, c) => s.BuildLeadOut(c));

    private IReadOnlyList<CutMove> Build(
        LeadStyle style,
        LeadContext context,
        IReadOnlyList<IReadOnlyList<Point2>> rings,
        Func<ILeadStrategy, LeadContext, IReadOnlyList<CutMove>> build)
    {
        if (style == LeadStyle.None || !_strategies.TryGetValue(style, out var strategy))
        {
            return [];
        }

        var length = context.Length;
        while (length >= MinLeadLength)
        {
            var moves = build(strategy, context with { Length = length });
            if (LeadContainment.CutsOnlyScrap(moves, context.Contour.Kind, rings))
            {
                return moves;
            }

            length /= 2.0;
        }

        return []; // ni minimalni lead ne stane — bolje bez leada nego rezati dio
    }
}
