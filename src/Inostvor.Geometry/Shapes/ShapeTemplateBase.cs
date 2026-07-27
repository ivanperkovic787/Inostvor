using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Zajednička osnova parametarskih oblika: čitanje parametra uz fallback na default i
/// clamp na [Min, Max], te helperi za gradnju čestih entiteta (krug, pravokutnik).
/// Konkretni oblik definira parametre i sastavlja entitete iz tih helpera.
/// </summary>
internal abstract class ShapeTemplateBase : IShapeTemplate
{
    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    public abstract IReadOnlyList<ShapeParameter> Parameters { get; }

    public virtual IReadOnlyList<string> Validate(IReadOnlyDictionary<string, double> values) => [];

    public abstract IReadOnlyList<ImportedEntity> Generate(IReadOnlyDictionary<string, double> values);

    /// <summary>Vrijednost parametra uz fallback na default, clamp na raspon i zaokruživanje za cijele brojeve.</summary>
    protected double Val(IReadOnlyDictionary<string, double> values, string key)
    {
        var p = Parameters.First(q => string.Equals(q.Key, key, StringComparison.Ordinal));
        var raw = values.TryGetValue(key, out var x) ? x : p.Default;
        var clamped = Math.Clamp(raw, p.Min, p.Max);
        return p.IsInteger ? Math.Round(clamped) : clamped;
    }

    /// <summary>Puni krug kao jedan entitet (ArcSeg sweep 2π), sloj "0".</summary>
    protected static ImportedEntity Circle(Point2 center, double diameter)
        => new([new ArcSeg(center, diameter / 2.0, 0.0, Math.Tau)], "0", "SHAPE/CIRCLE", null);

    /// <summary>Zatvoreni pravokutnik (4 linije) s donjim-lijevim kutom u (x, y).</summary>
    protected static ImportedEntity Rect(double x, double y, double w, double h)
        => new(
        [
            new LineSeg(new Point2(x, y), new Point2(x + w, y)),
            new LineSeg(new Point2(x + w, y), new Point2(x + w, y + h)),
            new LineSeg(new Point2(x + w, y + h), new Point2(x, y + h)),
            new LineSeg(new Point2(x, y + h), new Point2(x, y)),
        ], "0", "SHAPE/RECT", null);

    protected static bool Positive(double value) => value > Tolerance.Geometric;

    /// <summary>
    /// Zatvoreni pravokutnik sa zaobljenim kutovima (4 linije + 4 tangentna četvrt-luka),
    /// CCW, donji-lijevi kut okvira u (x, y). Radijus se clampira na pola manje stranice;
    /// r ≤ 0 daje oštri pravokutnik. Krajevi segmenata se točno poklapaju (builder zatvara).
    /// </summary>
    protected static ImportedEntity RoundedRect(double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2.0);
        if (!Positive(r))
        {
            return Rect(x, y, w, h);
        }

        const double q = Math.PI / 2.0;
        var segments = new List<ISegment>(8)
        {
            new LineSeg(new Point2(x + r, y), new Point2(x + w - r, y)),                       // donji brid
            new ArcSeg(new Point2(x + w - r, y + r), r, -q, q),                                 // DR kut
            new LineSeg(new Point2(x + w, y + r), new Point2(x + w, y + h - r)),                // desni brid
            new ArcSeg(new Point2(x + w - r, y + h - r), r, 0.0, q),                            // GR kut
            new LineSeg(new Point2(x + w - r, y + h), new Point2(x + r, y + h)),                // gornji brid
            new ArcSeg(new Point2(x + r, y + h - r), r, q, q),                                  // GL kut
            new LineSeg(new Point2(x, y + h - r), new Point2(x, y + r)),                        // lijevi brid
            new ArcSeg(new Point2(x + r, y + r), r, Math.PI, q),                                // DL kut
        };

        return new ImportedEntity(segments, "0", "SHAPE/RRECT", null);
    }
}
