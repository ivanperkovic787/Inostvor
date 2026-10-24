namespace Inostvor.Cad;

/// <summary>
/// B-spline/NURBS (izrez 6a neperiodicni, izrez 6b i periodicni). Model cuva IZVORNE podatke (stupanj, cvorove, kontrolne tocke, tezine, oznaku
/// zatvorenosti); <see cref="Approximation"/> je IZVEDENI podatak (lomljena linija unutar <see cref="Tolerance"/> od prave
/// krivulje) i koristi se samo za granice, udaljenost (odabir) i prikaz.
/// Nepromjenjiv; liste su kopije samo za citanje.
/// </summary>
/// <param name="Id">Interni identitet (dodjeljuje dokument).</param>
/// <param name="Layer">Sloj.</param>
/// <param name="Degree">Stupanj krivulje (1 ili vise).</param>
/// <param name="Knots">Puni vektor cvorova.</param>
/// <param name="ControlPoints">Kontrolne tocke (2D; citac prihvaca samo ravninske).</param>
/// <param name="Weights"><c>null</c> = neracionalni; inace jedna tezina po kontrolnoj tocki.</param>
/// <param name="Closed">Izvorna oznaka zatvorenosti (DXF kod 70, bit 1). Samo informacija; ne mijenja geometriju.</param>
/// <param name="Approximation">Izvedene tocke za prikaz/granice/odabir (najmanje 2), od pocetka do kraja krivulje.</param>
/// <param name="Tolerance">Najveca udaljenost aproksimacije od krivulje, u jedinicama crteza.</param>
/// <param name="Periodic">
/// Izrez 6b: izvorni zapis je PERIODICAN (kod 70 bit 2). Cvorovi, kontrolne tocke i tezine su tocno kako su zapisani u DXF-u
/// (standardni oblik n + p + 1, kao u uvozu POSLA); <see cref="Closed"/> je true, a <see cref="Approximation"/> zatvorena.
/// </param>
public sealed record CadSpline(
    int Id,
    string Layer,
    int Degree,
    IReadOnlyList<double> Knots,
    IReadOnlyList<CadPoint> ControlPoints,
    IReadOnlyList<double>? Weights,
    bool Closed,
    IReadOnlyList<CadPoint> Approximation,
    double Tolerance,
    bool Periodic = false) : CadEntity(Id, Layer)
{
    public IReadOnlyList<double> Knots { get; } = Array.AsReadOnly(Knots.ToArray());

    public IReadOnlyList<CadPoint> ControlPoints { get; } = Array.AsReadOnly(ControlPoints.ToArray());

    public IReadOnlyList<double>? Weights { get; } = Weights is null ? null : Array.AsReadOnly(Weights.ToArray());

    public IReadOnlyList<CadPoint> Approximation { get; } = Array.AsReadOnly(Approximation.ToArray());

    public override string TypeName => "SPLINE";

    public bool IsRational => Weights is not null;

    public override CadBounds Bounds
    {
        get
        {
            if (Approximation.Count == 0)
            {
                return new CadBounds(0, 0, 0, 0);
            }

            var box = new CadBounds(Approximation[0].X, Approximation[0].Y, Approximation[0].X, Approximation[0].Y);
            foreach (var p in Approximation)
            {
                box = box.Union(new CadBounds(p.X, p.Y, p.X, p.Y));
            }

            return box;
        }
    }

    public override double DistanceTo(CadPoint point)
    {
        if (Approximation.Count == 0)
        {
            return double.PositiveInfinity;
        }

        if (Approximation.Count == 1)
        {
            var dx = point.X - Approximation[0].X;
            var dy = point.Y - Approximation[0].Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        }

        var best = double.PositiveInfinity;
        for (var i = 1; i < Approximation.Count; i++)
        {
            best = Math.Min(best, CadArcMath.DistanceToSegment(Approximation[i - 1], Approximation[i], point));
        }

        return best;
    }
}
