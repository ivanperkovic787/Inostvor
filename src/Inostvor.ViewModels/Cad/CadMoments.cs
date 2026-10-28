using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Granični integrali (Greenov teorem) po obrubu lika: površina, statički momenti, momenti tromosti i opseg. Zbrajaju se po dijelovima
/// obruba; obilazak u suprotnom smjeru mijenja predznak svih osim opsega (<see cref="Reverse"/>). Sve u JEDINICAMA CRTEŽA.
/// <c>A = ½∮(x dy − y dx)</c>, <c>Sx = ∫x dA = ½∮x² dy</c>, <c>Sy = ∫y dA = −½∮y² dx</c>, <c>Iyy = ∫x² dA = ⅓∮x³ dy</c>,
/// <c>Ixx = ∫y² dA = −⅓∮y³ dx</c>, <c>Ixy = ∫xy dA = ½∮x²y dy</c>.
/// </summary>
internal readonly record struct Mom(double A, double Sx, double Sy, double Iyy, double Ixx, double Ixy, double L)
{
    public static Mom operator +(Mom a, Mom b)
        => new(a.A + b.A, a.Sx + b.Sx, a.Sy + b.Sy, a.Iyy + b.Iyy, a.Ixx + b.Ixx, a.Ixy + b.Ixy, a.L + b.L);

    /// <summary>Isti obrub u obrnutom smjeru: integrali mijenjaju predznak, opseg ostaje.</summary>
    public Mom Reverse() => new(-A, -Sx, -Sy, -Iyy, -Ixx, -Ixy, L);
}

/// <summary>Izračun graničnih integrala po vrsti obruba: dužina, luk, elipsa, polilinija (s lukovima) i niz točaka. Gauss–Legendre 5 točaka po podintervalu.</summary>
internal static class CadMoments
{
    private static readonly double[] Nodes = [0.0, 0.5384693101056831, -0.5384693101056831, 0.906179845938664, -0.906179845938664];
    private static readonly double[] Weights = [0.5688888888888889, 0.4786286704993665, 0.4786286704993665, 0.2369268850561891, 0.2369268850561891];

    private delegate (double X, double Y, double Dx, double Dy) Curve(double t);

    private static Mom Integrate(Curve f, double a, double b, int pieces)
    {
        double area = 0, sx = 0, sy = 0, iyy = 0, ixx = 0, ixy = 0, len = 0;
        var step = (b - a) / pieces;
        for (var p = 0; p < pieces; p++)
        {
            var mid = a + ((p + 0.5) * step);
            var half = step / 2.0;
            for (var k = 0; k < Nodes.Length; k++)
            {
                var (x, y, dx, dy) = f(mid + (half * Nodes[k]));
                var w = Weights[k] * half;
                area += w * 0.5 * ((x * dy) - (y * dx));
                sx += w * 0.5 * x * x * dy;
                sy -= w * 0.5 * y * y * dx;
                iyy += w * x * x * x * dy / 3.0;
                ixx -= w * y * y * y * dx / 3.0;
                ixy += w * 0.5 * x * x * y * dy;
                len += w * Math.Sqrt((dx * dx) + (dy * dy)) * Math.Sign(step);
            }
        }

        return new Mom(area, sx, sy, iyy, ixx, ixy, Math.Abs(len));
    }

    private static int Subdivisions(double sweepRadians) => Math.Max(1, (int)Math.Ceiling(Math.Abs(sweepRadians) / (Math.PI / 6.0)));

    internal static Mom Line(CadPoint p, CadPoint q)
    {
        var dx = q.X - p.X;
        var dy = q.Y - p.Y;
        return Integrate(t => (p.X + (t * dx), p.Y + (t * dy), dx, dy), 0.0, 1.0, 1);
    }

    /// <summary>Kružni luk sredine (cx, cy), polumjera r, od kuta t0 do t1 (radijani; t1 &lt; t0 = obilazak u smjeru kazaljke).</summary>
    internal static Mom Arc(double cx, double cy, double r, double t0, double t1)
        => Integrate(t => (cx + (r * Math.Cos(t)), cy + (r * Math.Sin(t)), -r * Math.Sin(t), r * Math.Cos(t)), t0, t1, Subdivisions(t1 - t0));

    internal static Mom Circle(CadCircle c) => Arc(c.Center.X, c.Center.Y, c.Radius, 0.0, 2.0 * Math.PI);

    internal static Mom Ellipse(CadEllipse e, double t0, double t1)
    {
        var ax = e.MajorAxisEnd.X;
        var ay = e.MajorAxisEnd.Y;
        var bx = -ay * e.Ratio;
        var by = ax * e.Ratio;
        return Integrate(
            t =>
            {
                var c = Math.Cos(t);
                var s = Math.Sin(t);
                return (e.Center.X + (ax * c) + (bx * s), e.Center.Y + (ay * c) + (by * s), (-ax * s) + (bx * c), (-ay * s) + (by * c));
            },
            t0, t1, Subdivisions(t1 - t0));
    }

    /// <summary>Polilinija: dužine i kružni lukovi (bulge); zatvorena dodaje završni segment do prvog vrha.</summary>
    internal static Mom Polyline(IReadOnlyList<CadVertex> v, bool closed)
    {
        var total = default(Mom);
        var count = closed ? v.Count : v.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % v.Count];
            total += a.Bulge == 0.0 ? Line(new CadPoint(a.X, a.Y), new CadPoint(b.X, b.Y)) : Bulge(a, b);
        }

        return total;
    }

    private static Mom Bulge(CadVertex a, CadVertex b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        if (chord <= 0.0)
        {
            return default;
        }

        var theta = 4.0 * Math.Atan(a.Bulge); // predznačeni središnji kut
        var r = chord / (2.0 * Math.Sin(Math.Abs(theta) / 2.0));
        var offset = (chord / 2.0) * (1.0 - (a.Bulge * a.Bulge)) / (2.0 * a.Bulge); // od polovišta tetive ulijevo od smjera
        var cx = ((a.X + b.X) / 2.0) + (-dy / chord * offset);
        var cy = ((a.Y + b.Y) / 2.0) + (dx / chord * offset);
        var t0 = Math.Atan2(a.Y - cy, a.X - cx);
        return Arc(cx, cy, r, t0, t0 + theta);
    }

    internal static Mom Points(IReadOnlyList<CadPoint> pts)
    {
        var total = default(Mom);
        for (var i = 1; i < pts.Count; i++)
        {
            total += Line(pts[i - 1], pts[i]);
        }

        return total;
    }

    /// <summary>
    /// Presjek s rupama: najveća kontura po površini je VANJSKA, sve ostale su rupe i oduzimaju se (moraju ležati unutar okvira vanjske).
    /// Orijentacija svake konture se normalizira (površina pozitivna), pa smjer crtanja ne utječe na rezultat.
    /// </summary>
    internal static bool TrySection(IReadOnlyList<(Mom M, CadBounds B)> contours, out Mom section, out CadBounds outer, out int holes, out string reason)
    {
        ArgumentNullException.ThrowIfNull(contours);
        section = default;
        outer = default;
        holes = 0;
        reason = string.Empty;
        if (contours.Count == 0)
        {
            reason = "nema kontura";
            return false;
        }

        var norm = contours.Select(c => (M: c.M.A < 0 ? c.M.Reverse() : c.M, c.B)).ToList();
        var outerIndex = 0;
        for (var i = 1; i < norm.Count; i++)
        {
            if (norm[i].M.A > norm[outerIndex].M.A)
            {
                outerIndex = i;
            }
        }

        var o = norm[outerIndex];
        var slack = 1e-9 * Math.Max(1.0, Math.Max(o.B.Width, o.B.Height));
        var padded = new CadBounds(o.B.MinX - slack, o.B.MinY - slack, o.B.MaxX + slack, o.B.MaxY + slack);
        section = o.M;
        for (var i = 0; i < norm.Count; i++)
        {
            if (i == outerIndex)
            {
                continue;
            }

            if (!padded.Contains(norm[i].B))
            {
                reason = "unutarnja kontura nije unutar vanjske (odaberite jednu vanjsku konturu i njezine rupe)";
                return false;
            }

            section += norm[i].M.Reverse();
            holes++;
        }

        outer = o.B;
        return true;
    }

    /// <summary>Integrali JEDNOG zatvorenog entiteta (kružnica, puna elipsa, zatvorena polilinija ≥ 3 vrha); ostalo se odbija uz razlog.</summary>
    internal static bool TryOf(CadEntity entity, out Mom mom, out string reason)
    {
        ArgumentNullException.ThrowIfNull(entity);
        mom = default;
        reason = string.Empty;
        switch (entity)
        {
            case CadCircle c:
                mom = Circle(c);
                return true;
            case CadEllipse e when e.IsFull:
                mom = Ellipse(e, e.StartParameter, e.StartParameter + (2.0 * Math.PI));
                return true;
            case CadPolyline p when p.Closed && p.Vertices.Count >= 3:
                mom = Polyline(p.Vertices, true);
                return true;
            default:
                reason = $"{entity.TypeName} #{entity.Id} nije zatvoren obris";
                return false;
        }
    }
}

/// <summary>Površinska svojstva lika (kao MASSPROP u AutoCAD-u) u jedinicama crteža: oko ishodišta i oko težišta, polumjeri tromosti, glavni momenti.</summary>
internal readonly record struct MassProps(
    double Area, double Perimeter, double Cx, double Cy,
    double IxxO, double IyyO, double IxyO,
    double IxxC, double IyyC, double IxyC,
    double RxC, double RyC, double I1, double I2, double AxisDegrees,
    double ExtentX = double.NaN, double ExtentY = double.NaN, double Wx = double.NaN, double Wy = double.NaN)
{
    internal static bool TryFrom(Mom m, out MassProps result) => TryFrom(m, null, out result);

    /// <summary>
    /// Uz <paramref name="bounds"/> (okvir VANJSKE konture) računa i najudaljenija vlakna od težišta te momente otpora presjeka
    /// <c>Wx = Ix/cy</c> i <c>Wy = Iy/cx</c> (cy, cx = najveća udaljenost vlakna od težišta u smjeru Y odnosno X).
    /// </summary>
    internal static bool TryFrom(Mom m, CadBounds? bounds, out MassProps result)
    {
        result = default;
        var sign = m.A < 0 ? -1.0 : 1.0;
        var area = Math.Abs(m.A);
        if (!(area > 0.0) || !double.IsFinite(area))
        {
            return false;
        }

        var cx = sign * m.Sx / area;
        var cy = sign * m.Sy / area;
        var ixxO = sign * m.Ixx;
        var iyyO = sign * m.Iyy;
        var ixyO = sign * m.Ixy;
        var ixxC = ixxO - (area * cy * cy);
        var iyyC = iyyO - (area * cx * cx);
        var ixyC = ixyO - (area * cx * cy);
        var avg = (ixxC + iyyC) / 2.0;
        var rad = Math.Sqrt((((ixxC - iyyC) / 2.0) * ((ixxC - iyyC) / 2.0)) + (ixyC * ixyC));

        // Moment oko osi kroz težište pod kutem θ: I(θ) = Ixx·cos²θ + Iyy·sin²θ − 2·Ixy·sinθ·cosθ. Os najmanjeg momenta:
        double I(double th) => (ixxC * Math.Cos(th) * Math.Cos(th)) + (iyyC * Math.Sin(th) * Math.Sin(th)) - (2.0 * ixyC * Math.Sin(th) * Math.Cos(th));
        var th0 = 0.5 * Math.Atan2(2.0 * ixyC, iyyC - ixxC);
        var th = I(th0) <= I(th0 + (Math.PI / 2.0)) ? th0 : th0 + (Math.PI / 2.0);
        var deg = th * 180.0 / Math.PI;
        while (deg > 90.0 + 1e-9)
        {
            deg -= 180.0;
        }

        while (deg <= -90.0 + 1e-9)
        {
            deg += 180.0;
        }

        result = new MassProps(
            area, m.L, cx, cy, ixxO, iyyO, ixyO, ixxC, iyyC, ixyC,
            Math.Sqrt(Math.Max(ixxC, 0.0) / area), Math.Sqrt(Math.Max(iyyC, 0.0) / area),
            avg + rad, avg - rad, deg);
        if (bounds is { } b)
        {
            var ey = Math.Max(Math.Abs(b.MaxY - cy), Math.Abs(cy - b.MinY));
            var ex = Math.Max(Math.Abs(b.MaxX - cx), Math.Abs(cx - b.MinX));
            result = result with
            {
                ExtentX = ex,
                ExtentY = ey,
                Wx = ey > 0.0 ? ixxC / ey : double.NaN,
                Wy = ex > 0.0 ? iyyC / ex : double.NaN,
            };
        }

        return true;
    }
}
