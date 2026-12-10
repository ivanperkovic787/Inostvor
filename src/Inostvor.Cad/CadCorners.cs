namespace Inostvor.Cad;

/// <summary>
/// Ishod FILLET/CHAMFER-a: <see cref="Replace"/> su izmijenjeni postojeći entiteti (zadržavaju Id), <see cref="Add"/> su novi
/// entiteti (Id 0): luk zaobljenja odnosno dužina ukošenja. <see cref="Failure"/> je razlog neuspjeha (crtež se ne mijenja).
/// </summary>
public sealed record CadCornerResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Replace, IReadOnlyList<CadEntity> Add)
{
    public static CadCornerResult Fail(string reason) => new(false, reason, [], []);
}

/// <summary>Način zadavanja ukošenja: dvije udaljenosti ili udaljenost i kut (CHAMMODE).</summary>
public enum CadChamferMethod
{
    Distance,
    Angle,
}

/// <summary>
/// FILLET i CHAMFER kao u AutoCAD-u. Dvije dužine: pravci kroz njih se sijeku u kutu, a klikovi određuju koji se dio svake dužine
/// zadržava (onaj na strani klika). Uz Trim se dužine skrate ili produže do dodirnih točaka, bez Trim-a ostaju netaknute. Polumjer
/// odnosno udaljenosti 0 daju oštar kut (dužine se produže/skrate do sjecišta). Polilinija (opcija Polyline) obrađuje sve vrhove.
/// FILLET podržava dužine, lukove, kružnice i polilinije (i s lukovima); CHAMFER, kao u AutoCAD-u, samo dužine i polilinije (vrhovi uz lučne segmente se preskaču).
/// </summary>
public static partial class CadCorners
{
    private const double Eps = 1e-9;

    private sealed record Corner(CadPoint Intersection, CadPoint DirA, CadPoint DirB, double Theta);

    // ------------------------------------------------------------------------------------------------ dužine

    /// <summary>Zaobljenje dviju dužina polumjerom <paramref name="radius"/> (0 = oštar kut).</summary>
    public static CadCornerResult FilletLines(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, double radius, bool trim)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (!double.IsFinite(radius) || radius < 0)
        {
            return CadCornerResult.Fail("Polumjer ne smije biti negativan.");
        }

        if (first is CadSpline or CadEllipse || second is CadSpline or CadEllipse)
        {
            foreach (var candidate in new[] { first, second })
            {
                if (candidate is CadSpline sp && !CadNurbs.TryValidate(sp, out var why))
                {
                    return CadCornerResult.Fail("FILLET: " + why + " Objekt je ostao nepromijenjen.");
                }
            }

            return radius <= Eps
                ? FilletZero(first, pickFirst, second, pickSecond, trim)
                : FilletSpline(first, pickFirst, second, pickSecond, radius, trim);
        }

        if (first is not CadLine || second is not CadLine)
        {
            return FilletCurves(first, pickFirst, second, pickSecond, radius, trim);
        }

        if (!TryCorner(first, pickFirst, second, pickSecond, out var a, out var b, out var corner, out var error))
        {
            return CadCornerResult.Fail(error!);
        }

        var tangent = radius <= Eps ? 0 : radius / Math.Tan(corner.Theta / 2);
        if (!FarEnough(a, corner.Intersection, corner.DirA, tangent) || !FarEnough(b, corner.Intersection, corner.DirB, tangent))
        {
            return CadCornerResult.Fail("Polumjer je prevelik za odabrane dužine (dodirna točka pada izvan dužine).");
        }

        var t1 = Along(corner.Intersection, corner.DirA, tangent);
        var t2 = Along(corner.Intersection, corner.DirB, tangent);
        var add = new List<CadEntity>();
        if (radius > Eps)
        {
            var bisX = corner.DirA.X + corner.DirB.X;
            var bisY = corner.DirA.Y + corner.DirB.Y;
            var bisLen = Math.Sqrt((bisX * bisX) + (bisY * bisY));
            var distance = radius / Math.Sin(corner.Theta / 2);
            var center = new CadPoint(corner.Intersection.X + (bisX / bisLen * distance), corner.Intersection.Y + (bisY / bisLen * distance));
            var angle1 = AngleDegrees(center, t1);
            var angle2 = AngleDegrees(center, t2);
            var turn = ((t1.X - center.X) * (t2.Y - center.Y)) - ((t1.Y - center.Y) * (t2.X - center.X));
            var arc = turn > 0
                ? new CadArc(0, first.Layer, center, radius, angle1, angle2)
                : new CadArc(0, first.Layer, center, radius, angle2, angle1);
            add.Add(CadEntityStyle.CopyFrom(arc, first));
        }

        return Build(a, b, corner, t1, t2, add, trim);
    }

    /// <summary>Ukošenje dviju dužina: udaljenosti <paramref name="distance1"/>, <paramref name="distance2"/> ili udaljenost i kut (u stupnjevima, prema prvoj dužini).</summary>
    public static CadCornerResult ChamferLines(
        CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, CadChamferMethod method, double distance1, double distanceOrAngle, bool trim)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (!double.IsFinite(distance1) || !double.IsFinite(distanceOrAngle) || distance1 < 0 || (method == CadChamferMethod.Distance && distanceOrAngle < 0))
        {
            return CadCornerResult.Fail("Udaljenosti ne smiju biti negativne.");
        }

        if (!TryCorner(first, pickFirst, second, pickSecond, out var a, out var b, out var corner, out var error))
        {
            return CadCornerResult.Fail(error!);
        }

        double d2;
        if (method == CadChamferMethod.Angle)
        {
            var alpha = distanceOrAngle * Math.PI / 180.0;
            if (alpha <= Eps || alpha + corner.Theta >= Math.PI - Eps)
            {
                return CadCornerResult.Fail("Kut ukošenja nije moguć za ovaj kut između dužina.");
            }

            d2 = distance1 * Math.Sin(alpha) / Math.Sin(corner.Theta + alpha);
        }
        else
        {
            d2 = distanceOrAngle;
        }

        if (!FarEnough(a, corner.Intersection, corner.DirA, distance1) || !FarEnough(b, corner.Intersection, corner.DirB, d2))
        {
            return CadCornerResult.Fail("Udaljenosti su prevelike za odabrane dužine.");
        }

        var c1 = Along(corner.Intersection, corner.DirA, distance1);
        var c2 = Along(corner.Intersection, corner.DirB, d2);
        var add = new List<CadEntity>();
        if (Distance(c1, c2) > Eps)
        {
            add.Add(CadEntityStyle.CopyFrom(new CadLine(0, first.Layer, c1, c2), first));
        }

        return Build(a, b, corner, c1, c2, add, trim);
    }

    private static CadCornerResult Build(CadLine a, CadLine b, Corner corner, CadPoint ta, CadPoint tb, List<CadEntity> add, bool trim)
    {
        var replace = new List<CadEntity>();
        if (trim)
        {
            replace.Add(MoveNearEnd(a, corner, corner.DirA, ta));
            replace.Add(MoveNearEnd(b, corner, corner.DirB, tb));
        }

        return new CadCornerResult(true, null, replace, add);
    }

    /// <summary>Kraj dužine bliži kutu (manja koordinata duž smjera zadržavanja) premješta u točku <paramref name="to"/>.</summary>
    private static CadLine MoveNearEnd(CadLine line, Corner corner, CadPoint dir, CadPoint to)
    {
        var s1 = Dot(line.Start, corner.Intersection, dir);
        var s2 = Dot(line.End, corner.Intersection, dir);
        return s1 <= s2 ? line with { Start = to } : line with { End = to };
    }

    private static bool FarEnough(CadLine line, CadPoint intersection, CadPoint dir, double along)
    {
        var far = Math.Max(Dot(line.Start, intersection, dir), Dot(line.End, intersection, dir));
        return far > along + Eps;
    }

    private static double Dot(CadPoint p, CadPoint origin, CadPoint dir) => ((p.X - origin.X) * dir.X) + ((p.Y - origin.Y) * dir.Y);

    private static CadPoint Along(CadPoint origin, CadPoint dir, double distance) => new(origin.X + (dir.X * distance), origin.Y + (dir.Y * distance));

    private static bool TryCorner(
        CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, out CadLine a, out CadLine b, out Corner corner, out string? error)
    {
        a = null!;
        b = null!;
        corner = null!;
        if (first is not CadLine la || second is not CadLine lb)
        {
            error = "Ukošenje je moguće samo među dužinama (kao u AutoCAD-u); za lukove i kružnice koristite FILLET, za polilinije opciju Polyline.";
            return false;
        }

        a = la;
        b = lb;
        if (a.Id != 0 && a.Id == b.Id)
        {
            error = "Odaberite dvije različite dužine.";
            return false;
        }

        var ua = Unit(a.Start, a.End);
        var ub = Unit(b.Start, b.End);
        if (ua is null || ub is null)
        {
            error = "Dužina nulte duljine.";
            return false;
        }

        var d1 = ua.Value;
        var d2 = ub.Value;
        var cross = (d1.X * d2.Y) - (d1.Y * d2.X);
        if (Math.Abs(cross) < 1e-9)
        {
            error = "Dužine su usporedne: nemaju zajednički kut.";
            return false;
        }

        var wx = b.Start.X - a.Start.X;
        var wy = b.Start.Y - a.Start.Y;
        var t = ((wx * d2.Y) - (wy * d2.X)) / cross;
        var intersection = new CadPoint(a.Start.X + (d1.X * t), a.Start.Y + (d1.Y * t));
        var keepA = KeepDirection(a, d1, intersection, pickFirst);
        var keepB = KeepDirection(b, d2, intersection, pickSecond);
        var cos = Math.Clamp((keepA.X * keepB.X) + (keepA.Y * keepB.Y), -1.0, 1.0);
        var theta = Math.Acos(cos);
        if (theta < 1e-6 || theta > Math.PI - 1e-6)
        {
            error = "Dužine su na istom pravcu.";
            return false;
        }

        corner = new Corner(intersection, keepA, keepB, theta);
        error = null;
        return true;
    }

    /// <summary>Smjer od kuta prema dijelu dužine koji se zadržava: strana na kojoj je klik; bez razlike (klik u kutu) strana dužeg kraja.</summary>
    private static CadPoint KeepDirection(CadLine line, CadPoint dir, CadPoint intersection, CadPoint pick)
    {
        var s = Dot(pick, intersection, dir);
        if (Math.Abs(s) < Eps)
        {
            var far = Math.Abs(Dot(line.Start, intersection, dir)) >= Math.Abs(Dot(line.End, intersection, dir)) ? line.Start : line.End;
            s = Dot(far, intersection, dir);
        }

        return s >= 0 ? dir : new CadPoint(-dir.X, -dir.Y);
    }

    // ------------------------------------------------------------------------------------------------ polilinija

    /// <summary>Zaobljuje sve vrhove polilinije bez lukova (otvorene: unutarnje). Vrhovi sa suviše kratkim stranicama se preskaču; <paramref name="count"/> je broj zaobljenih.</summary>
    public static CadCornerResult FilletPolyline(CadPolyline polyline, double radius, out int count)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        count = 0;
        if (double.IsFinite(radius) && radius <= Eps && radius >= 0)
        {
            // R = 0: sva zaobljenja (lukovi među dužinama) nestaju, vrhovi postaju oštri.
            return SharpenPolyline(polyline, out count);
        }

        if (!double.IsFinite(radius) || radius < 0)
        {
            return CadCornerResult.Fail("Polumjer ne smije biti negativan.");
        }

        if (polyline.Vertices.Any(vertex => Math.Abs(vertex.Bulge) > 1e-12))
        {
            return FilletPolylineWithArcs(polyline, radius, out count);
        }

        return PolylineCorners(polyline, theta => radius / Math.Tan(theta / 2), (_, first) => first, out count, rounded: true);
    }

    /// <summary>Ukosi sve vrhove polilinije bez lukova udaljenostima <paramref name="distance1"/> (prema prethodnom vrhu) i <paramref name="distance2"/> (prema sljedećem).</summary>
    public static CadCornerResult ChamferPolyline(CadPolyline polyline, double distance1, double distance2, out int count)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        count = 0;
        if (!double.IsFinite(distance1) || !double.IsFinite(distance2) || distance1 < 0 || distance2 < 0 || (distance1 <= Eps && distance2 <= Eps))
        {
            return CadCornerResult.Fail("Udaljenosti ukošenja moraju biti veće od nule.");
        }

        return PolylineCorners(polyline, _ => distance1, (_, _) => distance2, out count, rounded: false);
    }

    private static CadCornerResult PolylineCorners(CadPolyline p, Func<double, double> firstDistance, Func<double, double, double> secondDistance, out int count, bool rounded)
    {
        count = 0;
        var v = p.Vertices;
        var n = v.Count;
        if (n < 3)
        {
            return CadCornerResult.Fail("Polilinija nema vrhova za obradu.");
        }

        var dist1 = new double[n];
        var dist2 = new double[n];
        var dirPrev = new CadPoint[n];
        var dirNext = new CadPoint[n];
        var theta = new double[n];
        var active = new bool[n];
        for (var i = 0; i < n; i++)
        {
            if (!p.Closed && (i == 0 || i == n - 1))
            {
                continue;
            }

            if (Math.Abs(v[i].Bulge) > 1e-12 || Math.Abs(v[(i - 1 + n) % n].Bulge) > 1e-12)
            {
                continue; // uz lučni segment ukošenje se ne radi (kao u AutoCAD-u); obrađuju se samo vrhovi među dužinama
            }

            var prev = v[(i - 1 + n) % n];
            var next = v[(i + 1) % n];
            var toPrev = Unit(new CadPoint(v[i].X, v[i].Y), new CadPoint(prev.X, prev.Y));
            var toNext = Unit(new CadPoint(v[i].X, v[i].Y), new CadPoint(next.X, next.Y));
            if (toPrev is null || toNext is null)
            {
                continue;
            }

            var cross = (toPrev.Value.X * toNext.Value.Y) - (toPrev.Value.Y * toNext.Value.X);
            if (Math.Abs(cross) < 1e-9)
            {
                continue; // vrh u pravcu: nema kuta
            }

            var cos = Math.Clamp((toPrev.Value.X * toNext.Value.X) + (toPrev.Value.Y * toNext.Value.Y), -1.0, 1.0);
            theta[i] = Math.Acos(cos);
            dirPrev[i] = toPrev.Value;
            dirNext[i] = toNext.Value;
            dist1[i] = firstDistance(theta[i]);
            dist2[i] = rounded ? dist1[i] : secondDistance(theta[i], dist1[i]);
            active[i] = true;
        }

        // Stranica između dva obrađena vrha mora primiti obje udaljenosti; inače se preskače vrh s većom udaljenošću.
        for (var guard = 0; guard < n * 2; guard++)
        {
            var changed = false;
            var segments = p.Closed ? n : n - 1;
            for (var s = 0; s < segments; s++)
            {
                var i = s;
                var j = (s + 1) % n;
                var length = Distance(new CadPoint(v[i].X, v[i].Y), new CadPoint(v[j].X, v[j].Y));
                var used = (active[i] ? dist2[i] : 0) + (active[j] ? dist1[j] : 0);
                if (used > length + 1e-9)
                {
                    var drop = active[i] && (!active[j] || dist2[i] >= dist1[j]) ? i : j;
                    active[drop] = false;
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        // Širine: svaki segment zadržava svoj raspon širina, skraćen na dio koji preostaje nakon zaobljenja/ukosa (linearno po duljini).
        // Novi luk/ukos prelazi s završne širine prethodnog segmenta na početnu širinu sljedećeg (bez skoka). Širina 0 ostaje 0.
        var segCount = p.Closed ? n : n - 1;
        var segStartWidth = new double[n];
        var segEndWidth = new double[n];
        for (var s = 0; s < segCount; s++)
        {
            var j = (s + 1) % n;
            var length = Distance(new CadPoint(v[s].X, v[s].Y), new CadPoint(v[j].X, v[j].Y));
            var u0 = active[s] && length > Eps ? dist2[s] / length : 0;
            var u1 = active[j] && length > Eps ? 1 - (dist1[j] / length) : 1;
            segStartWidth[s] = CadPolylineEdit.LerpWidth(v[s].StartWidth, v[s].EndWidth, u0);
            segEndWidth[s] = CadPolylineEdit.LerpWidth(v[s].StartWidth, v[s].EndWidth, u1);
        }

        var result = new List<CadVertex>();
        for (var i = 0; i < n; i++)
        {
            if (!active[i])
            {
                result.Add(i < segCount ? v[i] with { StartWidth = segStartWidth[i], EndWidth = segEndWidth[i] } : v[i]);
                continue;
            }

            var origin = new CadPoint(v[i].X, v[i].Y);
            var t1 = Along(origin, dirPrev[i], dist1[i]);
            var t2 = Along(origin, dirNext[i], dist2[i]);
            var bulge = 0.0;
            if (rounded)
            {
                var turn = (-dirPrev[i].X * dirNext[i].Y) - (-dirPrev[i].Y * dirNext[i].X);
                var sweep = Math.PI - theta[i];
                bulge = Math.Tan(sweep / 4) * (turn > 0 ? 1 : -1);
            }

            result.Add(new CadVertex(t1.X, t1.Y, bulge, segEndWidth[(i - 1 + n) % n], segStartWidth[i]));
            result.Add(new CadVertex(t2.X, t2.Y, 0, segStartWidth[i], segEndWidth[i]));
            count++;
        }

        if (count == 0)
        {
            return CadCornerResult.Fail("Nijedan vrh nije obrađen (stranice su prekratke ili su vrhovi u pravcu).");
        }

        var updated = CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, result, p.Closed), p);
        return new CadCornerResult(true, null, [updated], []);
    }

    // ------------------------------------------------------------------------------------------------ pomoćno

    private static CadPoint? Unit(CadPoint from, CadPoint to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        return length < Eps ? null : new CadPoint(dx / length, dy / length);
    }

    private static double Distance(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double AngleDegrees(CadPoint center, CadPoint p)
    {
        var angle = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180.0 / Math.PI;
        return angle < 0 ? angle + 360.0 : angle;
    }
}
