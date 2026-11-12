namespace Inostvor.Cad;

/// <summary>Vrste object snapa (kao u AutoCAD-u). Zastavice se kombiniraju.</summary>
[Flags]
public enum CadSnapKinds
{
    None = 0,

    /// <summary>Krajnje točke dužina, lukova, vrhovi polilinija, krajevi otvorenih splineova i eliptičnih lukova.</summary>
    Endpoint = 1,

    /// <summary>Sredine dužina, lukova (i lukova polilinija) i segmenata polilinije.</summary>
    Midpoint = 2,

    /// <summary>Središta kružnica, lukova, elipsi i lukova polilinija.</summary>
    Center = 4,

    /// <summary>Kvadranti (0°, 90°, 180°, 270°) kružnica i lukova; krajevi osi elipse.</summary>
    Quadrant = 8,

    /// <summary>Sjecišta dva entiteta (i polilinije sa samom sobom).</summary>
    Intersection = 16,

    /// <summary>Nožište okomice iz bazne točke na entitet (treba baznu točku).</summary>
    Perpendicular = 32,

    /// <summary>Diralište tangente iz bazne točke na kružnicu ili luk (treba baznu točku).</summary>
    Tangent = 64,

    /// <summary>Najbliža točka na entitetu.</summary>
    Nearest = 128,

    /// <summary>Produžetak dužine preko njezina kraja; vodič nastaje kad se pokazivač zadrži na krajnjoj točki (OTRACK).</summary>
    Extension = 256,

    /// <summary>Paralela s dužinom kroz baznu točku; vodič nastaje kad se pokazivač zadrži na dužini (treba baznu točku).</summary>
    Parallel = 512,

    /// <summary>Prividno (produženo) sjecište pravaca dviju dužina koje se u stvarnosti ne dodiruju.</summary>
    ApparentIntersection = 1024,

    /// <summary>Geometrijsko središte (težište) zatvorenih likova: zatvorena polilinija (i s lukovima), kružnica, puna elipsa.</summary>
    GeometricCenter = 2048,

    /// <summary>Čvor: položaj objekta POINT (naredba POINT).</summary>
    Node = 4096,

    All = Endpoint | Midpoint | Center | Quadrant | Intersection | Perpendicular | Tangent | Nearest
        | Extension | Parallel | ApparentIntersection | GeometricCenter | Node,
}

/// <summary>
/// Vodič snapa: polupravac iz <see cref="Origin"/> u smjeru <see cref="Direction"/> (<see cref="Ray"/> = true, produžetak)
/// ili cijeli pravac kroz <see cref="Origin"/> (paralela). <see cref="Direction"/> je jedinični vektor.
/// </summary>
public readonly record struct CadSnapGuide(CadPoint Origin, CadPoint Direction, bool Ray, CadSnapKinds Kind);

/// <summary>Pogodak snapa: točka, vrsta, entitet na kojem leži (jedan od dvaju kod sjecišta) i vodič koji je pogođen (EXT/PAR).</summary>
public readonly record struct CadSnapResult(CadPoint Point, CadSnapKinds Kind, int EntityId, CadSnapGuide? Guide = null);

/// <summary>
/// Object snap nad <see cref="CadDocument"/>: najbolja točka hvatanja u blizini pokazivača. Čista geometrija (bez stanja).
/// Prvenstvo: (1) END, MID, QUA, sjecište i središte kad je pokazivač kod same točke; (2) PER, TAN i središte kad je pokazivač
/// NA entitetu; (3) NEA. Unutar razine pobjeđuje točka najbliža pokazivaču. PER i TAN rade samo uz baznu točku.
/// Elipse i splineovi su za sjecišta/PER/NEA aproksimirani lomljenom linijom.
/// </summary>
public static class CadSnap
{
    internal const int MaxNearItems = 48;
    private const double ApparentReachFactor = 40;
    private const int EllipseSegments = 72;
    private const double TwoPi = 2 * Math.PI;
    private const double Eps = 1e-9;

    /// <summary>
    /// Najbolja točka hvatanja unutar <paramref name="tolerance"/> (jedinice crteža) od <paramref name="cursor"/> za tražene
    /// <paramref name="kinds"/>; <c>null</c> ako je nema. Skriveni i zamrznuti slojevi se ne hvataju (zaključani da).
    /// </summary>
    public static CadSnapResult? Find(
        CadDocument document, CadPoint cursor, double tolerance, CadSnapKinds kinds, CadPoint? basePoint = null,
        IReadOnlyList<CadSnapGuide>? guides = null, bool includeDimensions = true,
        CadEntity? deferredTangent = null, bool deferTangent = false, bool tangentAnyObject = false)
        => FindCore(true, document, cursor, tolerance, kinds, basePoint, guides, includeDimensions, deferredTangent, deferTangent, tangentAnyObject);

    /// <summary>Isto kao <see cref="Find"/>, ali prolazi SVE entitete (bez predfiltra po okvirima) — referenca za usporedbu u testovima.</summary>
    internal static CadSnapResult? FindUnindexed(
        CadDocument document, CadPoint cursor, double tolerance, CadSnapKinds kinds, CadPoint? basePoint = null,
        IReadOnlyList<CadSnapGuide>? guides = null, bool includeDimensions = true,
        CadEntity? deferredTangent = null, bool deferTangent = false, bool tangentAnyObject = false)
        => FindCore(false, document, cursor, tolerance, kinds, basePoint, guides, includeDimensions, deferredTangent, deferTangent, tangentAnyObject);

    // Dijagnostika zadnjeg poziva Find na ovoj niti (samo brojači; ne utječu na rezultat).
    [ThreadStatic] private static int _dc, _dd, _dpe, _dp, _di, _dpl, _dt, _do;

    internal static int DiagCandidates { get => _dc; private set => _dc = value; }

    internal static int DiagDistance { get => _dd; private set => _dd = value; }

    internal static int DiagPrimsEntities { get => _dpe; private set => _dpe = value; }

    internal static int DiagPrims { get => _dp; private set => _dp = value; }

    internal static int DiagInsert { get => _di; private set => _di = value; }

    internal static int DiagPolyline { get => _dpl; private set => _dpl = value; }

    internal static int DiagText { get => _dt; private set => _dt = value; }

    internal static int DiagOther { get => _do; private set => _do = value; }

    /// <summary>Sažetak zadnjeg Find poziva za dijagnostiku hovera.</summary>
    public static string DiagSummary()
        => $"kandidata {_dc}, udaljenosti {_dd} (blok {_di}, polilinija {_dpl}, tekst {_dt}, ostalo {_do}), primitiva {_dp} iz {_dpe} entiteta; faze ms/MB: "
           + string.Join(", ", PhaseNames.Select((n, i) => FormattableString.Invariant($"{n} {(_phT is null ? 0 : _phT[i] * 1000.0 / System.Diagnostics.Stopwatch.Frequency):F1}/{(_phB is null ? 0 : _phB[i] / 1048576.0):F1}")))
           + FormattableString.Invariant($"; najsporiji blok {_slowT * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F2} ms: {_slowInfo}");

    // Dijagnostika: najsporiji INSERT zadnjeg Find poziva (vrijeme DistanceTo i sastav dijelova po tipu).
    [ThreadStatic] private static long _slowT;
    [ThreadStatic] private static string? _slowInfo;

    private static string DescribeInsert(CadInsert insert)
    {
        var counts = new SortedDictionary<string, (int N, long Seg)>(StringComparer.Ordinal);
        foreach (var part in insert.Explode())
        {
            var seg = part switch
            {
                CadPolyline p => p.Vertices.Count,
                CadBlock b => b.Strokes.Sum(s => s.Count),
                _ => 0,
            };
            var name = part.GetType().Name;
            counts.TryGetValue(name, out var c);
            counts[name] = (c.N + 1, c.Seg + seg);
        }

        return string.Join(", ", counts.Select(kv => kv.Value.Seg > 0
            ? FormattableString.Invariant($"{kv.Key} {kv.Value.N} (točaka {kv.Value.Seg})")
            : FormattableString.Invariant($"{kv.Key} {kv.Value.N}")));
    }

    private static readonly string[] PhaseNames =["sloj", "okvir", "udaljenost", "primitivi", "doseg", "središta", "težišta", "ponude", "izvedene"];

    [ThreadStatic] private static long[]? _phT, _phB;

    private static void PhaseReset()
    {
        _phT ??= new long[PhaseNames.Length];
        _phB ??= new long[PhaseNames.Length];
        Array.Clear(_phT);
        Array.Clear(_phB);
    }

    private static void PhaseAdd(int i, ref long t, ref long b)
    {
        var nt = System.Diagnostics.Stopwatch.GetTimestamp();
        var nb = GC.GetAllocatedBytesForCurrentThread();
        _phT![i] += nt - t;
        _phB![i] += nb - b;
        t = nt;
        b = nb;
    }

    private static CadSnapResult? FindCore(
        bool useIndex, CadDocument document, CadPoint cursor, double tolerance, CadSnapKinds kinds, CadPoint? basePoint,
        IReadOnlyList<CadSnapGuide>? guides, bool includeDimensions, CadEntity? deferredTangent, bool deferTangent, bool tangentAnyObject = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (kinds == CadSnapKinds.None || !(tolerance > 0) || !double.IsFinite(cursor.X) || !double.IsFinite(cursor.Y))
        {
            return null;
        }

        var best = new Best();
        var near = new List<Item>();
        var reach = tolerance * ApparentReachFactor;
        var reachable = (kinds & CadSnapKinds.ApparentIntersection) != 0 ? new List<(CadEntity E, Prim P)>() : null;
        var perReach = (kinds & CadSnapKinds.Perpendicular) != 0 && basePoint is not null;
        var perFar = perReach ? new List<(CadEntity E, Prim P, double D)>() : null;

        // Predfilter: entitet cije su sve ponudjene tocke (okvir + sredista) dalje od pokazivaca nego doseg ne moze ponuditi nista, pa se preskace
        // BEZ racunanja udaljenosti, sredista i primitiva. Redoslijed ostalih entiteta je nepromijenjen.
        IReadOnlyList<CadEntity> candidates = useIndex
            ? CadSnapIndex.For(document).Candidates(cursor, Math.Max(reach, tolerance))
            : document.Entities;
        DiagCandidates = candidates.Count;
        DiagDistance = 0;
        DiagPrimsEntities = 0;
        DiagPrims = 0;
        DiagInsert = 0;
        DiagPolyline = 0;
        DiagText = 0;
        DiagOther = 0;
        PhaseReset();
        _slowT = 0;
        _slowInfo = string.Empty;
        long phT =System.Diagnostics.Stopwatch.GetTimestamp(), phB = GC.GetAllocatedBytesForCurrentThread();
        foreach (var e in candidates)
        {
            var drawn = document.FindLayer(e.Layer) is { IsDrawn: true } && (includeDimensions || e is not CadDimension);
            PhaseAdd(0, ref phT, ref phB); // sloj
            if (!drawn)
            {
                continue;
            }

            var far = IsFarFromBounds(e, cursor, Math.Max(reach, tolerance));
            PhaseAdd(1, ref phT, ref phB); // okvir skupih
            if (far)
            {
                continue; // skupi objekti (tekst, blok) daleko od pokazivača: ne računa se udaljenost do svakog poteza
            }

            DiagDistance++;
            switch (e)
            {
                case CadInsert:
                    DiagInsert++;
                    break;
                case CadPolyline:
                    DiagPolyline++;
                    break;
                case CadText or CadVectorTextObject:
                    DiagText++;
                    break;
                default:
                    DiagOther++;
                    break;
            }

            var insertStart = e is CadInsert ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            var hover = e.DistanceTo(cursor);
            if (e is CadInsert slowCandidate)
            {
                var elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - insertStart;
                if (elapsed > _slowT)
                {
                    _slowT = elapsed;
                    _slowInfo = DescribeInsert(slowCandidate);
                }
            }

            PhaseAdd(2, ref phT, ref phB); // udaljenost
            var isNear = hover <= tolerance;
            // Za „prividna" sjecišta i PER izvan dosega pokazivača ne grade se primitivi skupih objekata (slova teksta, blokovi): to je
            // bila glavna alokacija pri pomaku miša (stotine MB u sekundi), a sjecišta s potezima slova nisu korisna.
            var heavy = e is CadText or CadInsert or CadBlock;
            var prims = isNear || (hover <= reach && !heavy && (reachable is not null || perFar is not null)) ? PrimsOf(e) : null;
            if (prims is not null)
            {
                DiagPrimsEntities++;
                DiagPrims += prims.Count;
            }

            PhaseAdd(3, ref phT, ref phB); // primitivi

            if (perFar is not null && prims is not null && !isNear && hover <= reach && e is CadLine or CadPolyline)
            {
                foreach (var pr in prims)
                {
                    if (!pr.IsArc)
                    {
                        perFar.Add((e, pr, PrimDistance(pr, cursor)));
                    }
                }
            }

            if (reachable is not null && prims is not null && hover <= reach && reachable.Count < MaxNearItems)
            {
                foreach (var pr in prims)
                {
                    if (!pr.IsArc)
                    {
                        reachable.Add((e, pr));
                    }
                }
            }

            PhaseAdd(4, ref phT, ref phB); // reachable/perFar

            if ((kinds & CadSnapKinds.Center) != 0)
            {
                foreach (var c in CentersOf(e, prims))
                {
                    var dc = Dist(c, cursor);
                    if (dc <= tolerance)
                    {
                        best.Offer(0, dc, c, CadSnapKinds.Center, e.Id);
                    }
                    else if (isNear)
                    {
                        // Polilinija s više lukova: ponuda ide po udaljenosti do TOG luka, ne do cijele polilinije
                        // (inače je svaki luk izjednačen i pobjeđuje prvi, npr. desni umjesto lijevog kraja zaobljenja).
                        var dh = hover;
                        if (e is CadPolyline && prims is not null)
                        {
                            foreach (var pr in prims)
                            {
                                if (pr.IsArc && pr.Cx == c.X && pr.Cy == c.Y)
                                {
                                    dh = Math.Max(hover, PrimDistance(pr, cursor));
                                    break;
                                }
                            }
                        }

                        best.Offer(1, dh, c, CadSnapKinds.Center, e.Id);
                    }
                }
            }

            PhaseAdd(5, ref phT, ref phB); // središta

            if ((kinds & CadSnapKinds.GeometricCenter) != 0 && GeometricCenterOf(e) is { } geo)
            {
                var dg = Dist(geo, cursor);
                if (dg <= tolerance)
                {
                    best.Offer(0, dg, geo, CadSnapKinds.GeometricCenter, e.Id);
                }
                else if (isNear)
                {
                    best.Offer(1, hover, geo, CadSnapKinds.GeometricCenter, e.Id);
                }
            }

            PhaseAdd(6, ref phT, ref phB); // težišta

            if (!isNear || prims is null)
            {
                continue;
            }

            OfferPoints(best, kinds, e, prims, cursor, tolerance);
            _ = CollectNear(near, e, prims, cursor, tolerance);

            PhaseAdd(7, ref phT, ref phB); // ponude točaka bliskih entiteta
        }

        phT = System.Diagnostics.Stopwatch.GetTimestamp();
        phB = GC.GetAllocatedBytesForCurrentThread();
        OfferDerived(best, kinds, near, cursor, tolerance, basePoint, deferredTangent, deferTangent, tangentAnyObject);
        PhaseAdd(8, ref phT, ref phB); // izvedene točke (INT, PER, TAN, NEA)
        if (perFar is not null && basePoint is { } pb && best.Result is null && perFar.Count > 0)
        {
            // PER bez linije pod pokazivačem: okomica na produžetak najbliže ravne linije (najniža razina — svaki pravi snap ima prednost).
            // Pokazivač mora biti uz sam produžetak pravca (unutar tolerancije), ne samo "negdje blizu" dužine.
            foreach (var pick in perFar.OrderBy(x => x.D))
            {
                var dx = pick.P.X2 - pick.P.X1;
                var dy = pick.P.Y2 - pick.P.Y1;
                var len2 = (dx * dx) + (dy * dy);
                if (len2 <= 0)
                {
                    continue;
                }

                var lineDist = Math.Abs(((cursor.X - pick.P.X1) * dy) - ((cursor.Y - pick.P.Y1) * dx)) / Math.Sqrt(len2);
                if (lineDist > tolerance)
                {
                    continue;
                }

                var t = (((pb.X - pick.P.X1) * dx) + ((pb.Y - pick.P.Y1) * dy)) / len2;
                var foot = new CadPoint(pick.P.X1 + (t * dx), pick.P.Y1 + (t * dy));
                if (Dist(foot, cursor) > tolerance)
                {
                    continue; // podnožje okomice daleko od pokazivača: ne nudi se (doseg je tolerancija pokazivača, ne ApparentReach: inače PER "skače" daleko od miša)
                }

                best.Offer(3, pick.D, foot, CadSnapKinds.Perpendicular, pick.E.Id);
                break;
            }
        }

        if (reachable is not null)
        {
            OfferApparent(best, reachable, cursor, tolerance);
        }

        if (guides is not null)
        {
            OfferGuides(best, kinds, guides, cursor, tolerance);
        }

        return best.Result;
    }

    // Gruba provjera okvira za skupe entitete: ako je pokazivač dalje od okvira nego doseg, entitet ne može ponuditi nijednu točku.
    private static bool IsFarFromBounds(CadEntity e, CadPoint cursor, double reach)
    {
        if (e is not (CadText or CadInsert or CadBlock))
        {
            return false;
        }

        var b = e.Bounds;
        double minX = b.MinX, minY = b.MinY, maxX = b.MaxX, maxY = b.MaxY;
        if (e is CadText text)
        {
            minX = Math.Min(minX, text.Insertion.X);
            minY = Math.Min(minY, text.Insertion.Y);
            maxX = Math.Max(maxX, text.Insertion.X);
            maxY = Math.Max(maxY, text.Insertion.Y);
        }

        var dx = Math.Max(Math.Max(minX - cursor.X, cursor.X - maxX), 0.0);
        var dy = Math.Max(Math.Max(minY - cursor.Y, cursor.Y - maxY), 0.0);
        return (dx * dx) + (dy * dy) > reach * reach;
    }

    // ---------------------------------------------------------------- točke entiteta (END, MID, QUA)

    private static void OfferPoints(Best best, CadSnapKinds kinds, CadEntity e, List<Prim> prims, CadPoint cursor, double tol)
    {
        if ((kinds & CadSnapKinds.Node) != 0 && e is CadPointMark mark)
        {
            OfferNear(best, 0, mark.Position, CadSnapKinds.Node, e.Id, cursor, tol);
        }

        if ((kinds & CadSnapKinds.Node) != 0 && e is CadInsert insertedBlock)
        {
            OfferNear(best, 0, insertedBlock.Insertion, CadSnapKinds.Node, e.Id, cursor, tol); // INS (zaseban snap) kasnije; zasad kao čvor
        }

        if ((kinds & CadSnapKinds.Node) != 0 && e is CadText insertedText)
        {
            OfferNear(best, 0, insertedText.Insertion, CadSnapKinds.Node, e.Id, cursor, tol);
        }

        if ((kinds & CadSnapKinds.Endpoint) != 0)
        {
            foreach (var p in EndpointsOf(e))
            {
                OfferNear(best, 0, p, CadSnapKinds.Endpoint, e.Id, cursor, tol);
            }
        }

        if ((kinds & CadSnapKinds.Midpoint) != 0)
        {
            foreach (var p in MidpointsOf(e, prims))
            {
                OfferNear(best, 0, p, CadSnapKinds.Midpoint, e.Id, cursor, tol);
            }
        }

        if ((kinds & CadSnapKinds.Quadrant) != 0)
        {
            foreach (var p in QuadrantsOf(e))
            {
                OfferNear(best, 0, p, CadSnapKinds.Quadrant, e.Id, cursor, tol);
            }
        }
    }

    private static void OfferNear(Best best, int tier, CadPoint p, CadSnapKinds kind, int id, CadPoint cursor, double tol)
    {
        var d = Dist(p, cursor);
        if (d <= tol)
        {
            best.Offer(tier, d, p, kind, id);
        }
    }

    private static List<CadPoint> EndpointsOf(CadEntity e)
    {
        var result = new List<CadPoint>();
        switch (e)
        {
            case CadLine l:
                result.Add(l.Start);
                result.Add(l.End);
                break;
            case CadArc a:
                var s = ToRad(a.StartAngle);
                result.Add(OnCircle(a.Center, a.Radius, s));
                result.Add(OnCircle(a.Center, a.Radius, s + a.SweepRadians));
                break;
            case CadPolyline p:
                foreach (var v in p.Vertices)
                {
                    result.Add(new CadPoint(v.X, v.Y));
                }

                break;
            case CadEllipse el when !el.IsFull:
                result.Add(el.PointAt(el.StartParameter));
                result.Add(el.PointAt(el.StartParameter + el.SweepRadians));
                break;
            case CadSpline sp when !sp.Closed && sp.Approximation.Count >= 2:
                result.Add(sp.Approximation[0]);
                result.Add(sp.Approximation[^1]);
                break;
        }

        return result;
    }

    private static List<CadPoint> MidpointsOf(CadEntity e, List<Prim> prims)
    {
        var result = new List<CadPoint>();
        switch (e)
        {
            case CadLine l:
                result.Add(new CadPoint((l.Start.X + l.End.X) / 2, (l.Start.Y + l.End.Y) / 2));
                break;
            case CadArc a:
                result.Add(OnCircle(a.Center, a.Radius, ToRad(a.StartAngle) + (a.SweepRadians / 2)));
                break;
            case CadPolyline:
                foreach (var pr in prims)
                {
                    result.Add(pr.IsArc
                        ? OnCircle(new CadPoint(pr.Cx, pr.Cy), pr.R, pr.Start + (pr.Sweep / 2))
                        : new CadPoint((pr.X1 + pr.X2) / 2, (pr.Y1 + pr.Y2) / 2));
                }

                break;
            case CadEllipse el when !el.IsFull:
                result.Add(el.PointAt(el.StartParameter + (el.SweepRadians / 2)));
                break;
        }

        return result;
    }

    private static List<CadPoint> QuadrantsOf(CadEntity e)
    {
        var result = new List<CadPoint>();
        switch (e)
        {
            case CadCircle c:
                for (var k = 0; k < 4; k++)
                {
                    result.Add(OnCircle(c.Center, c.Radius, k * Math.PI / 2));
                }

                break;
            case CadArc a:
                var start = Normalize(ToRad(a.StartAngle));
                for (var k = 0; k < 4; k++)
                {
                    var ang = k * Math.PI / 2;
                    if (CadArcMath.InSweep(ang, start, a.SweepRadians))
                    {
                        result.Add(OnCircle(a.Center, a.Radius, ang));
                    }
                }

                break;
            case CadEllipse el:
                var es = Normalize(el.StartParameter);
                for (var k = 0; k < 4; k++)
                {
                    var t = k * Math.PI / 2;
                    if (el.IsFull || CadArcMath.InSweep(t, es, el.SweepRadians))
                    {
                        result.Add(el.PointAt(t));
                    }
                }

                break;
        }

        return result;
    }

    private static List<CadPoint> CentersOf(CadEntity e, List<Prim>? prims)
    {
        var result = new List<CadPoint>();
        switch (e)
        {
            case CadCircle c:
                result.Add(c.Center);
                break;
            case CadArc a:
                result.Add(a.Center);
                break;
            case CadEllipse el:
                result.Add(el.Center);
                break;
            case CadPolyline when prims is not null:
                foreach (var pr in prims)
                {
                    if (pr.IsArc)
                    {
                        result.Add(new CadPoint(pr.Cx, pr.Cy));
                    }
                }

                break;
        }

        return result;
    }

    /// <summary>
    /// Geometrijsko središte zatvorenog lika: kružnica i puna elipsa → središte; zatvorena polilinija → težište ploštine
    /// (Greenov poučak: poligon kroz vrhove + kružni odsječci za segmente s bulgeom). Otvoreni entiteti ga nemaju (<c>null</c>).
    /// </summary>
    internal static CadPoint? GeometricCenterOf(CadEntity e)
    {
        switch (e)
        {
            case CadCircle c:
                return c.Center;
            case CadEllipse { IsFull: true } el:
                return el.Center;
            case CadPolyline { Closed: true, Vertices.Count: >= 3 } p:
                return PolylineCentroid(p);
            default:
                return null;
        }
    }

    private static CadPoint? PolylineCentroid(CadPolyline p)
    {
        var n = p.Vertices.Count;
        double area = 0, cx = 0, cy = 0;
        for (var i = 0; i < n; i++)
        {
            var a = p.Vertices[i];
            var b = p.Vertices[(i + 1) % n];
            var cross = (a.X * b.Y) - (b.X * a.Y);
            area += cross / 2;
            cx += (a.X + b.X) * cross / 6;
            cy += (a.Y + b.Y) * cross / 6;

            // Kružni odsječak između tetive i luka (predznak prati predznak bulgea).
            if (Math.Abs(a.Bulge) < 1e-12)
            {
                continue;
            }

            var p1 = new CadPoint(a.X, a.Y);
            var p2 = new CadPoint(b.X, b.Y);
            if (!CadArcMath.TryBulgeArc(p1, p2, a.Bulge, out var ox, out var oy, out var r, out _, out _))
            {
                continue;
            }

            var theta = 4 * Math.Atan(a.Bulge); // predznačen kut luka
            var absTheta = Math.Abs(theta);
            var segmentArea = r * r / 2 * (theta - Math.Sin(theta));
            if (Math.Abs(absTheta - Math.Sin(absTheta)) < 1e-14)
            {
                continue;
            }

            var chord = Dist(p1, p2);
            var midX = (p1.X + p2.X) / 2;
            var midY = (p1.Y + p2.Y) / 2;
            var sagitta = a.Bulge * chord / 2;
            var mx = midX + ((p2.Y - p1.Y) / chord * sagitta);
            var my = midY - ((p2.X - p1.X) / chord * sagitta);
            var ux = (mx - ox) / r;
            var uy = (my - oy) / r;
            var d = 4 * r * Math.Pow(Math.Sin(absTheta / 2), 3) / (3 * (absTheta - Math.Sin(absTheta)));
            area += segmentArea;
            cx += segmentArea * (ox + (d * ux));
            cy += segmentArea * (oy + (d * uy));
        }

        if (Math.Abs(area) < 1e-12)
        {
            return null;
        }

        return new CadPoint(cx / area, cy / area);
    }

    // ---------------------------------------------------------------- APP, EXT, PAR

    private static void OfferApparent(Best best, List<(CadEntity E, Prim P)> segs, CadPoint cursor, double tol)
    {
        for (var i = 0; i < segs.Count; i++)
        {
            for (var j = i + 1; j < segs.Count; j++)
            {
                if (segs[i].E.Id == segs[j].E.Id)
                {
                    continue;
                }

                var a = segs[i].P;
                var b = segs[j].P;
                var rx = a.X2 - a.X1;
                var ry = a.Y2 - a.Y1;
                var sx = b.X2 - b.X1;
                var sy = b.Y2 - b.Y1;
                var denom = (rx * sy) - (ry * sx);
                if (Math.Abs(denom) < Eps)
                {
                    continue;
                }

                var qx = b.X1 - a.X1;
                var qy = b.Y1 - a.Y1;
                var t = ((qx * sy) - (qy * sx)) / denom;
                var u = ((qx * ry) - (qy * rx)) / denom;
                var onA = t >= -Eps && t <= 1 + Eps;
                var onB = u >= -Eps && u <= 1 + Eps;
                if (onA && onB)
                {
                    continue; // pravo sjecište — to je INT
                }

                OfferNear(best, 0, new CadPoint(a.X1 + (t * rx), a.Y1 + (t * ry)), CadSnapKinds.ApparentIntersection, segs[i].E.Id, cursor, tol);
            }
        }
    }

    private static void OfferGuides(Best best, CadSnapKinds kinds, IReadOnlyList<CadSnapGuide> guides, CadPoint cursor, double tol)
    {
        foreach (var g in guides)
        {
            if ((kinds & g.Kind) == 0)
            {
                continue;
            }

            var t = ((cursor.X - g.Origin.X) * g.Direction.X) + ((cursor.Y - g.Origin.Y) * g.Direction.Y);
            if (g.Ray && t <= tol)
            {
                continue; // produžetak se računa tek PREKO krajnje točke
            }

            var foot = new CadPoint(g.Origin.X + (t * g.Direction.X), g.Origin.Y + (t * g.Direction.Y));
            var d = Dist(foot, cursor);
            if (d <= tol)
            {
                best.Offer(1, d, foot, g.Kind, 0, g);
            }
        }
    }

    /// <summary>
    /// Vodiči produžetka za krajnju točku <paramref name="endpoint"/>: za svaku dužinu (i ravni segment krajnje točke otvorene
    /// polilinije) koja tu završava, polupravac preko kraja. Lukovi se zasad ne produžuju.
    /// </summary>
    public static IReadOnlyList<CadSnapGuide> ExtensionGuides(CadDocument document, CadPoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new List<CadSnapGuide>();
        foreach (var e in document.Entities)
        {
            if (document.FindLayer(e.Layer) is not { IsDrawn: true })
            {
                continue;
            }

            switch (e)
            {
                case CadLine l:
                    AddExtension(result, endpoint, l.Start, l.End);
                    AddExtension(result, endpoint, l.End, l.Start);
                    break;
                case CadPolyline { Closed: false, Vertices.Count: >= 2 } p:
                    var n = p.Vertices.Count;
                    if (p.Vertices[0].Bulge == 0)
                    {
                        AddExtension(result, endpoint, new CadPoint(p.Vertices[0].X, p.Vertices[0].Y), new CadPoint(p.Vertices[1].X, p.Vertices[1].Y));
                    }

                    if (p.Vertices[n - 2].Bulge == 0)
                    {
                        AddExtension(result, endpoint, new CadPoint(p.Vertices[n - 1].X, p.Vertices[n - 1].Y), new CadPoint(p.Vertices[n - 2].X, p.Vertices[n - 2].Y));
                    }

                    break;
            }
        }

        return result;
    }

    private static void AddExtension(List<CadSnapGuide> output, CadPoint endpoint, CadPoint end, CadPoint other)
    {
        if (Dist(end, endpoint) > 1e-6)
        {
            return;
        }

        var dx = end.X - other.X;
        var dy = end.Y - other.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        if (len > 0)
        {
            output.Add(new CadSnapGuide(end, new CadPoint(dx / len, dy / len), true, CadSnapKinds.Extension));
        }
    }

    /// <summary>
    /// Smjer ravne dužine (ili ravnog segmenta polilinije) ispod pokazivača, kao jedinični vektor; <c>null</c> ako pokazivač nije
    /// na ravnom dijelu unutar <paramref name="tolerance"/>. Za paralelu: zadržavanje na dužini zahvaća njezin smjer.
    /// </summary>
    public static CadPoint? LineDirectionAt(CadDocument document, CadPoint cursor, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(document);
        var best = double.PositiveInfinity;
        CadPoint? direction = null;
        foreach (var e in document.Entities)
        {
            if (document.FindLayer(e.Layer) is not { IsDrawn: true } || e is not (CadLine or CadPolyline) || e.DistanceTo(cursor) > tolerance)
            {
                continue;
            }

            foreach (var pr in PrimsOf(e))
            {
                if (pr.IsArc)
                {
                    continue;
                }

                var d = PrimDistance(pr, cursor);
                var dx = pr.X2 - pr.X1;
                var dy = pr.Y2 - pr.Y1;
                var len = Math.Sqrt((dx * dx) + (dy * dy));
                if (d <= tolerance && d < best && len > 0)
                {
                    best = d;
                    direction = new CadPoint(dx / len, dy / len);
                }
            }
        }

        return direction;
    }

    // ---------------------------------------------------------------- INT, PER, TAN, NEA

    private static void OfferDerived(
        Best best, CadSnapKinds kinds, List<Item> near, CadPoint cursor, double tol, CadPoint? basePoint,
        CadEntity? deferredTangent = null, bool deferTangent = false, bool tangentAnyObject = false)
    {
        if ((kinds & CadSnapKinds.Intersection) != 0)
        {
            var hits = new List<CadPoint>();
            for (var i = 0; i < near.Count; i++)
            {
                for (var j = i + 1; j < near.Count; j++)
                {
                    if (!CanPair(near[i], near[j]))
                    {
                        continue;
                    }

                    hits.Clear();
                    Intersect(near[i].P, near[j].P, hits);
                    foreach (var h in hits)
                    {
                        OfferNear(best, 0, h, CadSnapKinds.Intersection, near[i].E.Id, cursor, tol);
                    }
                }
            }
        }

        foreach (var item in near)
        {
            if ((kinds & CadSnapKinds.Perpendicular) != 0 && basePoint is { } bp
                && NearestOf(Perpendiculars(item.P, bp), cursor) is { } foot)
            {
                best.Offer(1, item.Dist, foot, CadSnapKinds.Perpendicular, item.E.Id);
            }

            if ((kinds & CadSnapKinds.Tangent) != 0)
            {
                OfferTangent(best, item, cursor, basePoint, deferredTangent, deferTangent, tangentAnyObject);
            }

            if ((kinds & CadSnapKinds.Nearest) != 0)
            {
                best.Offer(2, item.Dist, NearestOn(item.P, cursor), CadSnapKinds.Nearest, item.E.Id);
            }
        }
    }

    /// <summary>
    /// TAN kao u AutoCAD-u. Bez bazne točke (prva točka) tangenta je ODGOĐENA: nudi se najbliža točka kružnice/luka, a stvarna točka
    /// dodira računa se kad je poznata druga točka. S odgođenom prvom kružnicom druga točka je točka dodira ZAJEDNIČKE tangente.
    /// Inače je to klasična tangenta iz bazne točke na kružnicu.
    /// </summary>
    private static void OfferTangent(Best best, Item item, CadPoint cursor, CadPoint? basePoint, CadEntity? deferred, bool deferTangent, bool anyObject = false)
    {
        // Kružnica kroz tri uvjeta (CIRCLE 3P): TAN vrijedi na svakom objektu (dužina, kružnica, luk, segment polilinije) i na svakoj točki;
        // nudi se najbliža točka objekta, a stvarna točka dodira dolazi iz rješenja kružnice.
        if (anyObject)
        {
            best.Offer(1, item.Dist, NearestOn(item.P, cursor), CadSnapKinds.Tangent, item.E.Id);
            return;
        }

        var isCircle = item.P.IsArc && item.E is CadCircle or CadArc;
        if (basePoint is null)
        {
            if (deferTangent && isCircle)
            {
                best.Offer(1, item.Dist, NearestOn(item.P, cursor), CadSnapKinds.Tangent, item.E.Id);
            }

            return;
        }

        if (deferred is not null && CadTangent.TryCircle(deferred, out var c1, out var r1))
        {
            if (isCircle && item.E.Id != deferred.Id)
            {
                var touches = new List<CadPoint>();
                foreach (var (_, t2) in CadTangent.CommonTangents(c1, r1, new CadPoint(item.P.Cx, item.P.Cy), item.P.R))
                {
                    AddIfInSweep(touches, item.P, t2.X, t2.Y);
                }

                if (NearestOf(touches, cursor) is { } common)
                {
                    best.Offer(1, item.Dist, common, CadSnapKinds.Tangent, item.E.Id);
                }
            }

            return;
        }

        if (NearestOf(Tangents(item.P, basePoint.Value), cursor) is { } touch)
        {
            best.Offer(1, item.Dist, touch, CadSnapKinds.Tangent, item.E.Id);
        }
    }

    private static bool CanPair(Item a, Item b)
    {
        if (a.E.Id != b.E.Id)
        {
            return true;
        }

        // Isti entitet: samo polilinija i to NE susjedni segmenti (dijele vrh). Elipsa i spline su uzorkovani — susjedni uzorci se dodiruju.
        if (a.E is not CadPolyline poly)
        {
            return false;
        }

        var lo = Math.Min(a.Index, b.Index);
        var hi = Math.Max(a.Index, b.Index);
        return hi - lo > 1 && !(poly.Closed && lo == 0 && hi == a.Count - 1);
    }

    private static CadPoint? NearestOf(List<CadPoint> points, CadPoint cursor)
    {
        CadPoint? best = null;
        var bestD = double.PositiveInfinity;
        foreach (var p in points)
        {
            var d = Dist(p, cursor);
            if (d < bestD)
            {
                bestD = d;
                best = p;
            }
        }

        return best;
    }

    private static List<CadPoint> Perpendiculars(Prim pr, CadPoint b)
    {
        var result = new List<CadPoint>();
        if (!pr.IsArc)
        {
            var dx = pr.X2 - pr.X1;
            var dy = pr.Y2 - pr.Y1;
            var len2 = (dx * dx) + (dy * dy);
            if (len2 > 0)
            {
                var t = (((b.X - pr.X1) * dx) + ((b.Y - pr.Y1) * dy)) / len2;
                // Podnožje može pasti i na produžetak dužine (kao AutoCAD): pokazivač je već na toj dužini, pa je jasno koju liniju korisnik misli.
                result.Add(new CadPoint(pr.X1 + (t * dx), pr.Y1 + (t * dy)));
            }

            return result;
        }

        var ux = b.X - pr.Cx;
        var uy = b.Y - pr.Cy;
        var d = Math.Sqrt((ux * ux) + (uy * uy));
        if (d < Eps)
        {
            return result;
        }

        ux /= d;
        uy /= d;
        AddIfInSweep(result, pr, pr.Cx + (pr.R * ux), pr.Cy + (pr.R * uy));
        AddIfInSweep(result, pr, pr.Cx - (pr.R * ux), pr.Cy - (pr.R * uy));
        return result;
    }

    private static List<CadPoint> Tangents(Prim pr, CadPoint b)
    {
        var result = new List<CadPoint>();
        if (!pr.IsArc)
        {
            return result;
        }

        var dx = b.X - pr.Cx;
        var dy = b.Y - pr.Cy;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d <= pr.R * (1 + 1e-9))
        {
            return result;
        }

        var theta = Math.Atan2(dy, dx);
        var phi = Math.Acos(pr.R / d);
        foreach (var a in new[] { theta + phi, theta - phi })
        {
            AddIfInSweep(result, pr, pr.Cx + (pr.R * Math.Cos(a)), pr.Cy + (pr.R * Math.Sin(a)));
        }

        return result;
    }

    private static CadPoint NearestOn(Prim pr, CadPoint p)
    {
        if (!pr.IsArc)
        {
            var dx = pr.X2 - pr.X1;
            var dy = pr.Y2 - pr.Y1;
            var len2 = (dx * dx) + (dy * dy);
            var t = len2 <= 0 ? 0 : Math.Clamp((((p.X - pr.X1) * dx) + ((p.Y - pr.Y1) * dy)) / len2, 0, 1);
            return new CadPoint(pr.X1 + (t * dx), pr.Y1 + (t * dy));
        }

        var vx = p.X - pr.Cx;
        var vy = p.Y - pr.Cy;
        var angle = CadArcMath.Angle(pr.Cx, pr.Cy, p.X, p.Y);
        if (CadArcMath.InSweep(angle, pr.Start, pr.Sweep))
        {
            var len = Math.Sqrt((vx * vx) + (vy * vy));
            return len < Eps
                ? OnCircle(new CadPoint(pr.Cx, pr.Cy), pr.R, pr.Start)
                : new CadPoint(pr.Cx + (pr.R * vx / len), pr.Cy + (pr.R * vy / len));
        }

        var s = OnCircle(new CadPoint(pr.Cx, pr.Cy), pr.R, pr.Start);
        var en = OnCircle(new CadPoint(pr.Cx, pr.Cy), pr.R, pr.Start + pr.Sweep);
        return Dist(s, p) <= Dist(en, p) ? s : en;
    }

    private static void AddIfInSweep(List<CadPoint> list, Prim pr, double x, double y)
    {
        if (CadArcMath.InSweep(CadArcMath.Angle(pr.Cx, pr.Cy, x, y), pr.Start, pr.Sweep))
        {
            list.Add(new CadPoint(x, y));
        }
    }

    // ---------------------------------------------------------------- sjecišta primitiva

    internal static void Intersect(Prim a, Prim b, List<CadPoint> output)
    {
        if (!a.IsArc && !b.IsArc)
        {
            SegSeg(a, b, output);
        }
        else if (!a.IsArc)
        {
            SegArc(a, b, output);
        }
        else if (!b.IsArc)
        {
            SegArc(b, a, output);
        }
        else
        {
            ArcArc(a, b, output);
        }
    }

    private static void SegSeg(Prim a, Prim b, List<CadPoint> output)
    {
        var rx = a.X2 - a.X1;
        var ry = a.Y2 - a.Y1;
        var sx = b.X2 - b.X1;
        var sy = b.Y2 - b.Y1;
        var denom = (rx * sy) - (ry * sx);
        if (Math.Abs(denom) < Eps)
        {
            return;
        }

        var qx = b.X1 - a.X1;
        var qy = b.Y1 - a.Y1;
        var t = ((qx * sy) - (qy * sx)) / denom;
        var u = ((qx * ry) - (qy * rx)) / denom;
        if (t >= -Eps && t <= 1 + Eps && u >= -Eps && u <= 1 + Eps)
        {
            output.Add(new CadPoint(a.X1 + (t * rx), a.Y1 + (t * ry)));
        }
    }

    private static void SegArc(Prim seg, Prim arc, List<CadPoint> output)
    {
        var dx = seg.X2 - seg.X1;
        var dy = seg.Y2 - seg.Y1;
        var fx = seg.X1 - arc.Cx;
        var fy = seg.Y1 - arc.Cy;
        var qa = (dx * dx) + (dy * dy);
        if (qa <= 0)
        {
            return;
        }

        var qb = 2 * ((fx * dx) + (fy * dy));
        var qc = (fx * fx) + (fy * fy) - (arc.R * arc.R);
        var disc = (qb * qb) - (4 * qa * qc);
        if (disc < 0)
        {
            return;
        }

        var root = Math.Sqrt(disc);
        var roots = disc == 0 ? new[] { -qb / (2 * qa) } : new[] { (-qb - root) / (2 * qa), (-qb + root) / (2 * qa) };
        foreach (var t in roots)
        {
            if (t < -Eps || t > 1 + Eps)
            {
                continue;
            }

            AddIfInSweep(output, arc, seg.X1 + (t * dx), seg.Y1 + (t * dy));
        }
    }

    private static void ArcArc(Prim a, Prim b, List<CadPoint> output)
    {
        var dx = b.Cx - a.Cx;
        var dy = b.Cy - a.Cy;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d < Eps || d > a.R + b.R + Eps || d < Math.Abs(a.R - b.R) - Eps)
        {
            return;
        }

        var along = ((a.R * a.R) - (b.R * b.R) + (d * d)) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, (a.R * a.R) - (along * along)));
        var mx = a.Cx + (along * dx / d);
        var my = a.Cy + (along * dy / d);
        foreach (var sign in new[] { 1.0, -1.0 })
        {
            var x = mx + (sign * h * -dy / d);
            var y = my + (sign * h * dx / d);
            if (CadArcMath.InSweep(CadArcMath.Angle(a.Cx, a.Cy, x, y), a.Start, a.Sweep)
                && CadArcMath.InSweep(CadArcMath.Angle(b.Cx, b.Cy, x, y), b.Start, b.Sweep))
            {
                output.Add(new CadPoint(x, y));
            }

            if (h < Eps)
            {
                break;
            }
        }
    }

    // ---------------------------------------------------------------- primitivi

    // Skupi (nepromjenjivi) entiteti: primitivi se grade jednom po instanci. Pozivatelji ih samo čitaju (AddRange kopira).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadEntity, List<Prim>> HeavyPrimCache = new();

    /// <summary>Proračun LRU-a za INSERT/BLOCK: procjena memorije primitiva (ne jamstvo za cijeli heap).</summary>
    internal const long BlockCacheBudgetBytes = 256L * 1024 * 1024;

    // INSERT i BLOCK mogu imati desetke tisuća primitiva (≈4,7 MB po bloku), pa su u ograničenom LRU-u; izbačen zapis se po potrebi
    // iznova gradi iz nepromjenjivog entiteta i daje identičnu listu.
    private static readonly CadPrimLru BlockLru = new(BlockCacheBudgetBytes);

    internal static CadPrimLru BlockCache => BlockLru;

    internal static List<Prim> PrimsOf(CadEntity e)
    {
        // Entiteti su nepromjenjivi, pa se primitivi po instanci pamte (poziv ih samo čita ili kopira). Polilinije su ovdje jer ih je pri
        // hoveru na punom prikazu tisuće u dosegu pokazivača, a svaki poziv iznova gradio desetke MB istih primitiva.
        if (e is CadInsert or CadBlock)
        {
            return BlockLru.GetOrAdd(e, static x => BuildPrims(x));
        }

        if (e is CadText or CadPolyline)
        {
            return HeavyPrimCache.GetValue(e, static x => BuildPrims(x));
        }

        return BuildPrims(e);
    }

    /// <summary>Primitivi bez pamćenja (za jednokratne prolaze kroz cijeli crtež, npr. gradnju indeksa).</summary>
    internal static List<Prim> PrimsOfUncached(CadEntity e) => BuildPrims(e);

    private static List<Prim> BuildPrims(CadEntity e)
    {
        var result = new List<Prim>(Math.Max(CountHint(e), 0));
        AppendPrims(e, result);
        return result;
    }

    /// <summary>Točan (ili donja granica) broj primitiva za predalokaciju liste; ne utječe na sadržaj ni redoslijed.</summary>
    private static int CountHint(CadEntity e) => e switch
    {
        CadLine or CadArc or CadCircle => 1,
        CadPolyline p when p.Vertices.Count >= 2 => p.Closed ? p.Vertices.Count : p.Vertices.Count - 1,
        CadBlock b => b.Strokes.Sum(s => Math.Max(s.Count - 1, 0)),
        CadInsert i => i.Explode().Sum(part => CountHint(part)),
        CadText t => t.Strokes.Sum(s => Math.Max(s.Closed ? s.Points.Count : s.Points.Count - 1, 0)),
        CadVectorTextObject v => v.Contours.Sum(c => Math.Max(v.ContoursClosed ? c.Count : c.Count - 1, 0)),
        _ => 0,
    };

    private static void AppendPrims(CadEntity e, List<Prim> result)
    {
        switch (e)
        {
            case CadLine l:
                result.Add(Prim.Seg(l.Start, l.End));
                break;
            case CadArc a:
                result.Add(Prim.Arc(a.Center, a.Radius, Normalize(ToRad(a.StartAngle)), a.SweepRadians));
                break;
            case CadConstructionLine guide:
                var (guideA, guideB) = guide.Extent(CadConstructionLine.SnapReach);
                result.Add(Prim.Seg(guideA, guideB));
                break;
            case CadCircle c:
                result.Add(Prim.Arc(c.Center, c.Radius, 0, TwoPi));
                break;
            case CadPolyline p when p.Vertices.Count >= 2:
                var count = p.Closed ? p.Vertices.Count : p.Vertices.Count - 1;
                for (var i = 0; i < count; i++)
                {
                    var v1 = p.Vertices[i];
                    var v2 = p.Vertices[(i + 1) % p.Vertices.Count];
                    var a1 = new CadPoint(v1.X, v1.Y);
                    var a2 = new CadPoint(v2.X, v2.Y);
                    result.Add(CadArcMath.TryBulgeArc(a1, a2, v1.Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                        ? Prim.Arc(new CadPoint(cx, cy), r, st, sw)
                        : Prim.Seg(a1, a2));
                }

                break;
            case CadEllipse el:
                var sweep = el.SweepRadians;
                var prev = el.PointAt(el.StartParameter);
                for (var i = 1; i <= EllipseSegments; i++)
                {
                    var next = el.PointAt(el.StartParameter + (sweep * i / EllipseSegments));
                    result.Add(Prim.Seg(prev, next));
                    prev = next;
                }

                break;
            case CadSpline sp:
                for (var i = 0; i + 1 < sp.Approximation.Count; i++)
                {
                    result.Add(Prim.Seg(sp.Approximation[i], sp.Approximation[i + 1]));
                }

                break;
            case CadBlock block:
                foreach (var stroke in block.Strokes)
                {
                    for (var i = 1; i < stroke.Count; i++)
                    {
                        result.Add(Prim.Seg(stroke[i - 1], stroke[i]));
                    }
                }

                break;
            case CadInsert insert:
                foreach (var part in insert.Explode())
                {
                    // Dijelovi se ne pamte zasebno (HeavyPrimCache): lista bloka ih već sadrži, pa bi se isti primitivi držali dvaput.
                    AppendPrims(part, result);
                }

                break;
            case CadText text:
                foreach (var stroke in text.Strokes)
                {
                    var textSegments = stroke.Closed ? stroke.Points.Count : stroke.Points.Count - 1;
                    for (var k = 0; k < textSegments; k++)
                    {
                        result.Add(Prim.Seg(stroke.Points[k], stroke.Points[(k + 1) % stroke.Points.Count]));
                    }
                }

                break;
            case CadVectorTextObject vtext:
                foreach (var vtContour in vtext.Contours)
                {
                    var vtSegments = vtext.ContoursClosed ? vtContour.Count : vtContour.Count - 1;
                    for (var k = 0; k < vtSegments; k++)
                    {
                        result.Add(Prim.Seg(vtContour[k], vtContour[(k + 1) % vtContour.Count]));
                    }
                }

                break;
            case CadDimension dim:
                // Kota se hvata kao i druga geometrija: pomoćne i kotna linija, strelice i kotni luk (tekst se ne hvata).
                var picture = CadDimGeometry.Build(dim);
                foreach (var poly in picture.Lines)
                {
                    for (var i = 1; i < poly.Count; i++)
                    {
                        result.Add(Prim.Seg(poly[i - 1], poly[i]));
                    }
                }

                foreach (var arc in picture.Arcs)
                {
                    result.Add(Prim.Arc(arc.Center, arc.Radius, Normalize(arc.StartRadians), arc.SweepRadians));
                }

                break;
        }
    }

    internal static double PrimDistance(Prim pr, CadPoint p)
        => pr.IsArc
            ? CadArcMath.DistanceToArc(pr.Cx, pr.Cy, pr.R, pr.Start, pr.Sweep, p)
            : CadArcMath.DistanceToSegment(new CadPoint(pr.X1, pr.Y1), new CadPoint(pr.X2, pr.Y2), p);

    private static CadPoint OnCircle(CadPoint c, double r, double angle)
        => new(c.X + (r * Math.Cos(angle)), c.Y + (r * Math.Sin(angle)));

    private static double ToRad(double degrees) => degrees * Math.PI / 180.0;

    private static double Normalize(double angle)
    {
        var a = angle % TwoPi;
        return a < 0 ? a + TwoPi : a;
    }

    private static double Dist(CadPoint a, CadPoint b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    internal readonly record struct Prim(bool IsArc, double X1, double Y1, double X2, double Y2, double Cx, double Cy, double R, double Start, double Sweep)
    {
        public static Prim Seg(CadPoint a, CadPoint b) => new(false, a.X, a.Y, b.X, b.Y, 0, 0, 0, 0, 0);

        public static Prim Arc(CadPoint c, double r, double start, double sweep) => new(true, 0, 0, 0, 0, c.X, c.Y, r, start, sweep);
    }

    internal readonly record struct Item(CadEntity E, Prim P, int Index, int Count, double Dist);

    /// <summary>
    /// Dodaje u <paramref name="near"/> primitive entiteta unutar tolerancije, redom, do <see cref="MaxNearItems"/> elemenata ukupno.
    /// Lista se puni samo ovdje, pa kad je puna rezultat se više ne može promijeniti: prekida se bez daljnjih poziva PrimDistance.
    /// </summary>
    internal static int CollectNear(List<Item> near, CadEntity e, List<Prim> prims, CadPoint cursor, double tolerance)
    {
        if (near.Count >= MaxNearItems)
        {
            return 0;
        }

        for (var i = 0; i < prims.Count; i++)
        {
            var d = PrimDistance(prims[i], cursor);
            if (d <= tolerance)
            {
                near.Add(new Item(e, prims[i], i, prims.Count, d));
                if (near.Count >= MaxNearItems)
                {
                    return i + 1;
                }
            }
        }

        return prims.Count;
    }

    private sealed class Best
    {
        private bool _has;
        private int _tier;
        private double _score;
        private CadSnapResult _result;

        public CadSnapResult? Result => _has ? _result : null;

        public void Offer(int tier, double score, CadPoint p, CadSnapKinds kind, int id, CadSnapGuide? guide = null)
        {
            if (_has && (tier > _tier || (tier == _tier && score >= _score)))
            {
                return;
            }

            _has = true;
            _tier = tier;
            _score = score;
            _result = new CadSnapResult(p, kind, id, guide);
        }
    }
}
