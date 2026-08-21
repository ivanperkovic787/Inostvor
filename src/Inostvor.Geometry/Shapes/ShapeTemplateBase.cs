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

    public abstract ShapeCategory Category { get; }

    public abstract IReadOnlyList<ShapeParameterDefinition> Parameters { get; }

    public virtual IReadOnlyList<string> Validate(ShapeParameterSet values) => [];

    public abstract IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values);

    /// <summary>Vrijednost parametra uz fallback na default, clamp na [Min, Max] i zaokruživanje za Count.</summary>
    protected double Val(ShapeParameterSet values, string key)
    {
        var p = Parameters.First(q => string.Equals(q.Key, key, StringComparison.Ordinal));
        var raw = values.Get(key, p.Default);
        var clamped = Math.Clamp(raw, p.Min ?? double.NegativeInfinity, p.Max ?? double.PositiveInfinity);
        return p.Type == ParameterType.Count ? Math.Round(clamped) : clamped;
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

        // Kad r dosegne pola stranice (npr. slot: r = širina/2), ravni brid te stranice iščezne
        // (duljina 0). Preskačemo takve degenerirane bridove — susjedni lukovi se tada spajaju
        // izravno (krajevi im se točno poklapaju), pa kontura ostaje zatvorena („stadion").
        var horizontalFlat = w - (2.0 * r); // duljina vodoravnih (donji/gornji) bridova
        var verticalFlat = h - (2.0 * r);   // duljina okomitih (lijevi/desni) bridova

        var segments = new List<ISegment>(8);
        if (Positive(horizontalFlat))
        {
            segments.Add(new LineSeg(new Point2(x + r, y), new Point2(x + w - r, y)));         // donji brid
        }

        segments.Add(new ArcSeg(new Point2(x + w - r, y + r), r, -q, q));                       // DR kut
        if (Positive(verticalFlat))
        {
            segments.Add(new LineSeg(new Point2(x + w, y + r), new Point2(x + w, y + h - r)));  // desni brid
        }

        segments.Add(new ArcSeg(new Point2(x + w - r, y + h - r), r, 0.0, q));                  // GR kut
        if (Positive(horizontalFlat))
        {
            segments.Add(new LineSeg(new Point2(x + w - r, y + h), new Point2(x + r, y + h)));  // gornji brid
        }

        segments.Add(new ArcSeg(new Point2(x + r, y + h - r), r, q, q));                        // GL kut
        if (Positive(verticalFlat))
        {
            segments.Add(new LineSeg(new Point2(x, y + h - r), new Point2(x, y + r)));          // lijevi brid
        }

        segments.Add(new ArcSeg(new Point2(x + r, y + r), r, Math.PI, q));                      // DL kut

        return new ImportedEntity(segments, "0", "SHAPE/RRECT", null);
    }
}
