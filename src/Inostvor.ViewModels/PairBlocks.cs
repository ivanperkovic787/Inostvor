using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Parovi istih NEpravokutnih komada prije NFP-a (nalaz s probe: trokutasta rebra i ušice): komad i njegova kopija zakrenuta
/// za 180° slažu se „na preklop" (hipotenuza uz hipotenuzu, glava uz bazu) na najmanji okvir uz razmak lima. Ako par štedi
/// barem <see cref="MinGain"/> prostora u odnosu na dva samostalna komada, parovi se slažu u uredne redove (kao
/// <see cref="RectangularBlocks"/>), a NFP zatim slaže ostalo oko njih. Neparni komad ostaje NFP-u.
/// </summary>
internal static class PairBlocks
{
    /// <summary>Koliko par mora uštedjeti (udio površine okvira) da se isplati.</summary>
    public const double MinGain = 0.15;

    /// <summary>
    /// Komad čija je ispuna (površina obrisa / najmanji okvir) ispod ove granice ima šupljinu koja vrijedi više od uštede para
    /// (otvoreni prsten, „C"): par bi jedan drugome zauzeo šupljinu, pa u nju ne bi stalo ništa drugo. Takvi komadi ne idu u pakete —
    /// njihove šupljine slobodno punimo manjim komadima („Komad u rupi" / udubine). Nalaz s probe: 4 prstena u paru + prazne šupljine
    /// i prirubnice vani, dok je Deepnest istu stvar složio s prirubnicama unutar prstenova (jedan lim manje).
    /// </summary>
    public const double MinFillRatio = 0.30;

    private const int SamplesPerArc = 12;
    private const int OffsetSteps = 24;

    private static bool HasUsableCavity(Guid partId, Contour outer, double singleBoxArea)
    {
        if (singleBoxArea <= 0)
        {
            return false;
        }

        var points = Dense(partId, outer, 0.0);
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return Math.Abs(sum) / 2.0 / singleBoxArea < MinFillRatio;
    }

    public static List<Placement> Build(
        Guid sheetId,
        Aabb usable,
        double spacing,
        double startY,
        IReadOnlyList<RemainingPart> requested,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contours,
        IReadOnlyDictionary<(Guid PartId, double Kut), Aabb> bounds,
        IReadOnlyList<double> rotations)
    {
        var result = new List<Placement>();
        var cursorY = startY;
        foreach (var r in requested.Where(r => r.Quantity >= 2).OrderBy(r => r.PartId))
        {
            if (!contours.TryGetValue(r.PartId, out var c) || RectangularBlocks.IsRectangular(c) || Outer(c) is not { } outer)
            {
                continue;
            }

            var single = rotations
                .Where(k => bounds.ContainsKey((r.PartId, k)))
                .Select(k => bounds[(r.PartId, k)])
                .Select(b => b.Width * b.Height)
                .DefaultIfEmpty(0.0)
                .Min();
            if (single <= 0 || HasUsableCavity(r.PartId, outer, single))
            {
                continue;
            }

            Pair? best = null;
            foreach (var alpha in rotations.Where(k => k is 0.0 or 90.0))
            {
                var beta = Normalize(alpha + 180.0);
                if (!rotations.Any(k => Math.Abs(k - beta) < 1e-9))
                {
                    continue;
                }

                if (FindPair(r.PartId, outer, alpha, beta, spacing) is { } pair
                    && (best is null || pair.Box.Width * pair.Box.Height < best.Box.Width * best.Box.Height))
                {
                    best = pair;
                }
            }

            if (best is null || best.Box.Width * best.Box.Height > (1.0 - MinGain) * 2.0 * single)
            {
                continue;
            }

            var box = best.Box;
            var cols = (int)Math.Floor(((usable.Width + spacing) / (box.Width + spacing)) + 1e-9);
            var maxRows = (int)Math.Floor(((usable.MaxY - cursorY + spacing) / (box.Height + spacing)) + 1e-9);
            if (cols < 1 || maxRows < 1)
            {
                continue;
            }

            var pairs = Math.Min(r.Quantity / 2, cols * maxRows);
            if (pairs < 1)
            {
                continue;
            }

            var rows = (int)Math.Ceiling(pairs / (double)cols);
            for (var i = 0; i < pairs; i++)
            {
                var x = usable.MinX + ((i % cols) * (box.Width + spacing)) - box.MinX;
                var y = cursorY + ((i / cols) * (box.Height + spacing)) - box.MinY;
                result.Add(Make(r.PartId, sheetId, best.AlphaDegrees, new Point2(x, y), best.BoxA));
                result.Add(Make(r.PartId, sheetId, best.BetaDegrees, new Point2(x + best.Offset.X, y + best.Offset.Y), best.BoxB));
            }

            cursorY += rows * (box.Height + spacing);
        }

        return result;
    }

    /// <summary>
    /// Paket = dva ista komada „na preklop" kao JEDAN sintetički komad za NFP: komad A pod 0°, komad B pod 180° pomaknut za
    /// <see cref="Offset"/>; obris paketa je konveksna ljuska oba komada (gusto uzorkovani lukovi, pa stvarni metal ne viri
    /// van ljuske). NFP slaže pakete kao obične komade (s rotacijom θ), a <see cref="Expand"/> ih vraća u dva prava komada.
    /// </summary>
    public sealed record Package(Guid PartId, Guid PackageId, Point2 Offset, IReadOnlyList<Contour> Hull);

    /// <summary>
    /// Paket za poziciju ili <c>null</c>: nepravokutan komad, dopušteni kutovi zatvoreni na +180° (inače paket ne bi smio
    /// ležati u svakoj orijentaciji) i par štedi barem <see cref="MinGain"/> u odnosu na dva samostalna komada.
    /// </summary>
    public static Package? TryPackage(
        Guid partId,
        IReadOnlyList<Contour> contours,
        IReadOnlyDictionary<(Guid PartId, double Kut), Aabb> bounds,
        IReadOnlyList<double> rotations,
        double spacing)
    {
        if (!ClosedUnderHalfTurn(rotations) || RectangularBlocks.IsRectangular(contours) || Outer(contours) is not { } outer)
        {
            return null;
        }

        var single = rotations
            .Where(k => bounds.ContainsKey((partId, k)))
            .Select(k => bounds[(partId, k)])
            .Select(b => b.Width * b.Height)
            .DefaultIfEmpty(0.0)
            .Min();
        if (single <= 0 || HasUsableCavity(partId, outer, single) || FindPair(partId, outer, 0.0, 180.0, spacing) is not { } pair
            || pair.Box.Width * pair.Box.Height > (1.0 - MinGain) * 2.0 * single)
        {
            return null;
        }

        var points = Dense(partId, outer, 0.0);
        points.AddRange(Dense(partId, outer, 180.0).Select(p => new Point2(p.X + pair.Offset.X, p.Y + pair.Offset.Y)));
        var hull = ConvexHull(points);
        if (hull.Count < 3)
        {
            return null;
        }

        var segments = new List<ISegment>(hull.Count);
        for (var i = 0; i < hull.Count; i++)
        {
            segments.Add(new LineSeg(hull[i], hull[(i + 1) % hull.Count]));
        }

        return new Package(partId, Guid.NewGuid(), pair.Offset, [new Contour(0, new Polyline2(segments), "0", ContourKind.Outer, false)]);
    }

    /// <summary>Komad koji stoji u rupi/udubini domaćina: položaj i kut RELATIVNO na domaćina (domaćin = ishodište, 0°).</summary>
    public sealed record BlockGuest(Guid PartId, Point2 Position, double RotationDegrees);

    /// <summary>
    /// „Domaćin prvi": komad s velikom rupom/udubinom (prsten, okvir) zajedno s komadima koji u nju stanu, kao JEDAN kruti komad
    /// za NFP. Obris bloka je konveksna ljuska domaćina i gostiju, pa NFP ne može ništa drugo gurnuti u njegovu unutrašnjost.
    /// </summary>
    public sealed record HostBlock(Guid HostId, Guid BlockId, IReadOnlyList<BlockGuest> Guests, IReadOnlyList<Contour> Hull)
    {
        /// <summary>Koliko komada svake pozicije jedan blok nosi.</summary>
        public IEnumerable<(Guid PartId, int Count)> GuestCounts
            => Guests.GroupBy(g => g.PartId).Select(g => (g.Key, g.Count()));
    }

    /// <summary>Gost mora imati udio površine u okviru domaćina barem ovoliko da se blok isplati.</summary>
    public const double MinGuestShare = 0.10;

    /// <summary>
    /// Gradi blok za domaćina: <see cref="PartInHoleFiller.Fill"/> na virtualnom limu s jedinim domaćinom, a gosti su kandidati
    /// (najveći prvi, pa manji u preostali prostor). <c>null</c> kad nema gostiju, gost je zrcaljen ili blok ne bi imao smisla.
    /// </summary>
    /// <param name="available">Koliko komada svake pozicije smije ući u JEDAN blok (domaćin se ignorira).</param>
    /// <param name="holeRotations">Kutovi gostiju u rupi (već ograničeni).</param>
    /// <param name="sheetRotations">Dopušteni kutovi lima: kut gosta mora ostati dopušten uz svaki kut bloka.</param>
    public static HostBlock? TryHostBlock(
        Guid hostId,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contours,
        IReadOnlyDictionary<Guid, int> available,
        IReadOnlyList<double> holeRotations,
        IReadOnlyList<double> sheetRotations,
        double spacing,
        double holeSpacingPercent,
        double minHoleMm)
    {
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(available);
        if (!contours.TryGetValue(hostId, out var hostContours) || Outer(hostContours) is not { } hostOuter)
        {
            return null;
        }

        // Kut gosta g je upotrebljiv samo ako je θ + g dopušten za SVAKI dopušteni kut bloka θ.
        var guestRotations = holeRotations
            .Where(g => sheetRotations.All(t => sheetRotations.Any(o => Math.Abs(Normalize(t + g) - Normalize(o)) < 1e-6)))
            .ToList();
        if (guestRotations.Count == 0)
        {
            return null;
        }

        var candidates = available
            .Where(a => a.Key != hostId && a.Value > 0 && contours.ContainsKey(a.Key))
            .Select(a => new PartInHoleCandidate(a.Key, contours[a.Key], a.Value))
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var host = new Placement { PartId = hostId, SheetId = Guid.Empty, Position = default };
        var sheet = new NestedSheet
        {
            SheetStockId = Guid.Empty,
            PartSpacingMm = spacing,
            HoleSpacingPercent = holeSpacingPercent,
            Placements = [host],
        };
        var filled = PartInHoleFiller.Fill(
            sheet, new Dictionary<Guid, IReadOnlyList<Contour>> { [hostId] = hostContours }, candidates, guestRotations, minHoleMm, null);
        var guests = filled.Placements.Where(p => p.Id != host.Id).ToList();
        if (guests.Count == 0 || guests.Any(g => g.Mirror != MirrorMode.None))
        {
            return null;
        }

        var hostPoints = Dense(hostId, hostOuter, 0.0);
        var hostBox = BoxOf(hostPoints);
        var guestArea = 0.0;
        var points = new List<Point2>(hostPoints);
        foreach (var g in guests)
        {
            if (Outer(contours[g.PartId]) is not { } guestOuter)
            {
                return null;
            }

            var dense = Dense(g.PartId, guestOuter, g.RotationDegrees);
            guestArea += PolygonArea(dense);
            points.AddRange(dense.Select(p => new Point2(p.X + g.Position.X, p.Y + g.Position.Y)));
        }

        if (guestArea < MinGuestShare * hostBox.Width * hostBox.Height)
        {
            return null;
        }

        var hull = ConvexHull(points);
        if (hull.Count < 3)
        {
            return null;
        }

        var segments = new List<ISegment>(hull.Count);
        for (var i = 0; i < hull.Count; i++)
        {
            segments.Add(new LineSeg(hull[i], hull[(i + 1) % hull.Count]));
        }

        return new HostBlock(
            hostId,
            Guid.NewGuid(),
            [.. guests.Select(g => new BlockGuest(g.PartId, g.Position, Normalize(g.RotationDegrees)))],
            [new Contour(0, new Polyline2(segments), "0", ContourKind.Outer, false)]);
    }

    /// <summary>
    /// Blok na limu (kut θ, položaj T) → gosti (rezu se PRVI: unutarnje prije vanjskog) pa domaćin. Gost: kut θ + g.Kut,
    /// položaj T + R(θ)·g.Položaj. Zrcaljeni blok se ne raspakira u goste: vraća se samo domaćin, a <paramref name="returned"/>
    /// sadrži goste koje treba vratiti u preostalo.
    /// </summary>
    public static List<Placement> ExpandBlock(
        Placement block,
        HostBlock def,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contours,
        out IReadOnlyList<BlockGuest> returned)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(contours);
        var host = WithBounds(
            new Placement
            {
                PartId = def.HostId,
                SheetId = block.SheetId,
                RotationDegrees = Normalize(block.RotationDegrees),
                Mirror = block.Mirror,
                Position = block.Position,
            },
            contours[def.HostId]);
        var result = new List<Placement>(def.Guests.Count + 1);
        if (block.Mirror != MirrorMode.None)
        {
            returned = def.Guests;
            result.Add(host);
            return result;
        }

        returned = [];
        var theta = block.RotationDegrees * Math.PI / 180.0;
        var cos = Math.Cos(theta);
        var sin = Math.Sin(theta);
        foreach (var g in def.Guests)
        {
            var placement = new Placement
            {
                PartId = g.PartId,
                SheetId = block.SheetId,
                RotationDegrees = Normalize(block.RotationDegrees + g.RotationDegrees),
                Position = new Point2(
                    block.Position.X + (g.Position.X * cos) - (g.Position.Y * sin),
                    block.Position.Y + (g.Position.X * sin) + (g.Position.Y * cos)),
            };
            result.Add(WithBounds(placement, contours[g.PartId]));
        }

        result.Add(host);
        return result;
    }

    private static double PolygonArea(List<Point2> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return Math.Abs(sum) / 2.0;
    }

    /// <summary>Svaki dopušteni kut ima i svoj „+180°" par (npr. 0/180 ili 0/90/180/270).</summary>
    public static bool ClosedUnderHalfTurn(IReadOnlyList<double> rotations)
        => rotations.Any(k => Math.Abs(k) < 1e-9)
        && rotations.All(k => rotations.Any(o => Math.Abs(Normalize(k + 180.0) - Normalize(o)) < 1e-6));

    /// <summary>
    /// Paket na limu (rotacija θ, zrcaljenje M, položaj T) → dva prava komada: A = (M, θ, T); B = (M, θ+180°, T + R(θ)·M·offset).
    /// Ista kompozicija kao <see cref="PlacementTransform"/> (zrcaljenje → rotacija → translacija).
    /// </summary>
    public static (Placement A, Placement B) Expand(Placement package, Package def, IReadOnlyList<Contour> partContours)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(def);
        var theta = package.RotationDegrees * Math.PI / 180.0;
        var ox = package.Mirror == MirrorMode.Horizontal ? -def.Offset.X : def.Offset.X;
        var oy = package.Mirror == MirrorMode.Vertical ? -def.Offset.Y : def.Offset.Y;
        var shift = new Point2((ox * Math.Cos(theta)) - (oy * Math.Sin(theta)), (ox * Math.Sin(theta)) + (oy * Math.Cos(theta)));
        var a = new Placement
        {
            PartId = def.PartId,
            SheetId = package.SheetId,
            RotationDegrees = Normalize(package.RotationDegrees),
            Mirror = package.Mirror,
            Position = package.Position,
        };
        var b = a with
        {
            Id = Guid.NewGuid(),
            RotationDegrees = Normalize(package.RotationDegrees + 180.0),
            Position = new Point2(package.Position.X + shift.X, package.Position.Y + shift.Y),
        };
        return (WithBounds(a, partContours), WithBounds(b, partContours));
    }

    private static Placement WithBounds(Placement p, IReadOnlyList<Contour> contours)
        => PlacementOrientation.Bounds(p with { Position = default }, contours) is { } box
            ? p with { BoundingBox = new Aabb(box.MinX + p.Position.X, box.MinY + p.Position.Y, box.MaxX + p.Position.X, box.MaxY + p.Position.Y) }
            : p;

    /// <summary>Gusto uzorkovan obris (luk na tetive ≤ 1 mm) — ljuska paketa mora obuhvatiti stvarni metal.</summary>
    private static List<Point2> Dense(Guid partId, Contour outer, double rotation)
    {
        var transform = new PlacementTransform(new Placement { PartId = partId, SheetId = Guid.Empty, RotationDegrees = rotation });
        var points = new List<Point2>();
        foreach (var segment in outer.Polyline)
        {
            var moved = transform.Apply(segment);
            var steps = moved is LineSeg ? 1 : Math.Clamp((int)Math.Ceiling(moved.Length), SamplesPerArc, 4000);
            for (var i = 0; i < steps; i++)
            {
                points.Add(moved.PointAt(i / (double)steps));
            }
        }

        return points;
    }

    /// <summary>Konveksna ljuska (monotoni lanac), suprotno od kazaljke, bez kolinearnih točaka.</summary>
    private static List<Point2> ConvexHull(List<Point2> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3)
        {
            return sorted;
        }

        static double Cross(Point2 o, Point2 a, Point2 b) => ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));
        var hull = new List<Point2>(sorted.Count * 2);
        foreach (var p in sorted)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 1e-9)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(p);
        }

        var lower = hull.Count + 1;
        for (var i = sorted.Count - 2; i >= 0; i--)
        {
            var p = sorted[i];
            while (hull.Count >= lower && Cross(hull[^2], hull[^1], p) <= 1e-9)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(p);
        }

        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static Placement Make(Guid partId, Guid sheetId, double rotation, Point2 position, Aabb localBox) => new()
    {
        PartId = partId,
        SheetId = sheetId,
        RotationDegrees = rotation,
        Position = position,
        BoundingBox = new Aabb(localBox.MinX + position.X, localBox.MinY + position.Y, localBox.MaxX + position.X, localBox.MaxY + position.Y),
    };

    private sealed record Pair(double AlphaDegrees, double BetaDegrees, Point2 Offset, Aabb Box, Aabb BoxA, Aabb BoxB);

    /// <summary>
    /// Najbolji preklop: B (zakrenut za 180°) prilazi A-u s desna ili odozgo; za niz bočnih pomaka traži se najbliži položaj
    /// na razmaku, a bira se onaj s najmanjim zajedničkim okvirom.
    /// </summary>
    private static Pair? FindPair(Guid partId, Contour outer, double alpha, double beta, double spacing)
    {
        var a = Sample(partId, outer, alpha);
        var b = Sample(partId, outer, beta);
        if (a.Count < 3 || b.Count < 3)
        {
            return null;
        }

        var boxA = BoxOf(a);
        var boxB = BoxOf(b);
        Pair? best = null;
        foreach (var vertical in new[] { false, true })
        {
            var pa = vertical ? Swap(a) : a;
            var pb = vertical ? Swap(b) : b;
            var ba = BoxOf(pa);
            var bb = BoxOf(pb);
            var step = Math.Max(0.5, (ba.Width + bb.Width) / 60.0);
            for (var s = 0; s <= OffsetSteps; s++)
            {
                // Bočni pomak (okomito na smjer prilaza) kroz cijeli raspon u kojem se okviri preklapaju.
                var lateral = (ba.MinY - bb.MaxY) + ((ba.Height + bb.Height) * s / OffsetSteps);
                var far = ba.MaxX - bb.MinX + spacing + step;
                if (!Clear(pa, pb, new Point2(far, lateral), spacing))
                {
                    continue;
                }

                // Prilaz s desna dok ne dotakne (razmak), pa fino dotjerivanje bisekcijom.
                double free = far, hit = double.NaN;
                for (var d = far - step; d > ba.MinX - bb.MaxX - spacing; d -= step)
                {
                    if (!Clear(pa, pb, new Point2(d, lateral), spacing))
                    {
                        hit = d;
                        break;
                    }

                    free = d;
                }

                if (!double.IsNaN(hit))
                {
                    for (var k = 0; k < 12; k++)
                    {
                        var mid = (free + hit) / 2;
                        if (Clear(pa, pb, new Point2(mid, lateral), spacing))
                        {
                            free = mid;
                        }
                        else
                        {
                            hit = mid;
                        }
                    }
                }
                else
                {
                    // B prolazi pokraj A bez dodira u cijelom rasponu — taj bočni pomak nije preklop.
                    continue;
                }

                var offset = vertical ? new Point2(lateral, free) : new Point2(free, lateral);
                var shiftedB = new Aabb(boxB.MinX + offset.X, boxB.MinY + offset.Y, boxB.MaxX + offset.X, boxB.MaxY + offset.Y);
                var union = boxA.Union(shiftedB);
                if (best is null || union.Width * union.Height < best.Box.Width * best.Box.Height - 1e-9)
                {
                    best = new Pair(alpha, beta, offset, union, boxA, boxB);
                }
            }
        }

        return best;
    }

    private static Contour? Outer(IReadOnlyList<Contour> contours)
        => contours
            .Where(c => c.Kind == ContourKind.Outer)
            .OrderByDescending(c => c.Polyline.Bounds.Width * c.Polyline.Bounds.Height)
            .FirstOrDefault();

    /// <summary>Točke vanjskog obrisa u orijentiranim lokalnim koordinatama (ista transformacija kao crtanje, Position = 0).</summary>
    private static List<Point2> Sample(Guid partId, Contour outer, double rotation)
    {
        var transform = new PlacementTransform(new Placement { PartId = partId, SheetId = Guid.Empty, RotationDegrees = rotation });
        var points = new List<Point2>();
        foreach (var segment in outer.Polyline)
        {
            var moved = transform.Apply(segment);
            var steps = moved is LineSeg ? 1 : SamplesPerArc;
            for (var i = 0; i < steps; i++)
            {
                points.Add(moved.PointAt(i / (double)steps));
            }
        }

        return points;
    }

    private static List<Point2> Swap(List<Point2> points) => points.Select(p => new Point2(p.Y, p.X)).ToList();

    private static Aabb BoxOf(List<Point2> points)
        => new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));

    /// <summary>Poligon B pomaknut za <paramref name="offset"/> ne siječe A, nije u njemu i nije bliže od razmaka.</summary>
    private static bool Clear(List<Point2> a, List<Point2> b, Point2 offset, double spacing)
    {
        var limit = Math.Max(spacing, 0.0) - 1e-6;
        var na = a.Count;
        var nb = b.Count;
        for (var i = 0; i < na; i++)
        {
            var a1 = a[i];
            var a2 = a[(i + 1) % na];
            for (var j = 0; j < nb; j++)
            {
                var b1 = new Point2(b[j].X + offset.X, b[j].Y + offset.Y);
                var b2 = new Point2(b[(j + 1) % nb].X + offset.X, b[(j + 1) % nb].Y + offset.Y);
                if (SegmentDistance(a1, a2, b1, b2) < limit)
                {
                    return false;
                }
            }
        }

        var bFirst = new Point2(b[0].X + offset.X, b[0].Y + offset.Y);
        return !Inside(a, bFirst, default) && !Inside(b, a[0], offset);
    }

    private static bool Inside(List<Point2> poly, Point2 p, Point2 offset)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            double xi = poly[i].X + offset.X, yi = poly[i].Y + offset.Y, xj = poly[j].X + offset.X, yj = poly[j].Y + offset.Y;
            if ((yi > p.Y) != (yj > p.Y) && p.X < ((xj - xi) * (p.Y - yi) / (yj - yi)) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static double SegmentDistance(Point2 p1, Point2 p2, Point2 q1, Point2 q2)
    {
        if (Intersects(p1, p2, q1, q2))
        {
            return 0.0;
        }

        return Math.Min(
            Math.Min(PointSegment(p1, q1, q2), PointSegment(p2, q1, q2)),
            Math.Min(PointSegment(q1, p1, p2), PointSegment(q2, p1, p2)));
    }

    private static double PointSegment(Point2 p, Point2 a, Point2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 < 1e-18 ? 0.0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0.0, 1.0);
        double cx = a.X + (t * dx) - p.X, cy = a.Y + (t * dy) - p.Y;
        return Math.Sqrt((cx * cx) + (cy * cy));
    }

    private static bool Intersects(Point2 p1, Point2 p2, Point2 q1, Point2 q2)
    {
        static double Cross(Point2 o, Point2 a, Point2 b) => ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));
        double d1 = Cross(q1, q2, p1), d2 = Cross(q1, q2, p2), d3 = Cross(p1, p2, q1), d4 = Cross(p1, p2, q2);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    private static double Normalize(double degrees) => ((degrees % 360.0) + 360.0) % 360.0;
}
