using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// MATCHPROP (MA): izvorni objekt se bira klikom (istaknut je žutom bojom), a odredišni klikom i/ili okvirom (slijeva udesno = Window,
/// zdesna ulijevo = Crossing); svako takvo biranje odmah prenosi svojstva. Enter = gotovo. Prenose se sloj i, među kotama, cijeli stil
/// kote. Sve unutar jedne naredbe je jedna skupina u Undo-u.
/// </summary>
internal sealed class CadMatchPropTool : CadTool
{
    private CadEntity? _source;
    private int _matched;

    public override string Name => "MATCHPROP";

    public override CadToolWants Wants => _source is null ? CadToolWants.Entity : CadToolWants.Selection;

    public override bool AppliesOnSelection => _source is not null;

    public override bool SupportsPreviousSelection => _source is not null;

    public override IReadOnlyList<CadEntity> Emphasized => _source is null ? [] : [_source];

    public override uint? EmphasisRgb => 0xFFFFFF00u;

    public override string Prompt => _source is null
        ? "MATCHPROP Odaberite izvorni objekt:"
        : "MATCHPROP Odaberite odredišne objekte (klik, okvir ili [ALL/P], Enter = gotovo):";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _source = entity;
        return CadToolOutcome.Say(Inv($"  Izvor: {entity.Layer}"));
    }

    public override CadToolOutcome SelectionPicked(CadToolEnv env, IReadOnlyList<CadEntity> picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        if (_source is null)
        {
            return CadToolOutcome.Nothing;
        }

        List<CadEntity> updated = [];
        foreach (var entity in picked)
        {
            if (entity.Id != _source.Id && Match(_source, entity) is { } changed)
            {
                updated.Add(changed);
            }
        }

        if (updated.Count == 0)
        {
            return CadToolOutcome.Say("  Nema objekata za promjenu.");
        }

        var edit = new CadToolEdit([], [], updated, "MATCHPROP", ContinueGroup: _matched > 0);
        _matched += updated.Count;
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

        if (result.Color != source.Color || result.Linetype != source.Linetype
            || Math.Abs(result.LinetypeScale - source.LinetypeScale) > 1e-12 || result.Lineweight != source.Lineweight)
        {
            result = CadEntityStyle.CopyFrom(result, source);
        }

        if (source is CadDimension sourceDim && result is CadDimension targetDim && targetDim.Style != sourceDim.Style)
        {
            result = targetDim.WithStyle(sourceDim.Style);
        }

        return ReferenceEquals(result, target) ? null : result;
    }
}
