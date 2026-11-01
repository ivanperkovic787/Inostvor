using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// MATCHPROP (MA): odaberite izvorni objekt, pa objekte kojima se svojstva prenose (Enter = gotovo). Prenose se sloj i, među kotama,
/// cijeli stil kote (sve vrijednosti kote). Svaki odredišni objekt je jedan korak Undo-a; sve unutar jedne naredbe je jedna skupina.
/// </summary>
internal sealed class CadMatchPropTool : CadTool
{
    private CadEntity? _source;
    private int _matched;

    public override string Name => "MATCHPROP";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => _source is null
        ? "MATCHPROP Odaberite izvorni objekt:"
        : "MATCHPROP Odaberite odredišni objekt (Enter = gotovo):";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (_source is null)
        {
            _source = entity;
            return CadToolOutcome.Say(Inv($"  Izvor: {entity.Layer}"));
        }

        if (entity.Id == _source.Id)
        {
            return CadToolOutcome.Say("  Izvorni objekt nije odredište.");
        }

        var updated = Match(_source, entity);
        if (updated is null)
        {
            return CadToolOutcome.Say("  Odredište već ima ista svojstva.");
        }

        var edit = new CadToolEdit([], [], [updated], "MATCHPROP", ContinueGroup: _matched > 0);
        _matched++;
        return new CadToolOutcome(edit, Inv($"  Prenesena svojstva: {_matched}"));
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    /// <summary>Odredište sa svojstvima izvora ili <c>null</c> kad nema razlike.</summary>
    internal static CadEntity? Match(CadEntity source, CadEntity target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var result = target;
        if (!string.Equals(result.Layer, source.Layer, StringComparison.Ordinal))
        {
            result = result with { Layer = source.Layer };
        }

        if (source is CadDimension sourceDim && result is CadDimension targetDim && targetDim.Style != sourceDim.Style)
        {
            result = targetDim.WithStyle(sourceDim.Style);
        }

        return ReferenceEquals(result, target) ? null : result;
    }
}
