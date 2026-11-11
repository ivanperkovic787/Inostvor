using Inostvor.Cad;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>Rezultat izgradnje scene: scena + brojke za izvjestaj (sto je preskoceno / ogranicheno).</summary>
internal sealed record CadSceneResult(RenderScene Scene, int DrawnEntities, int SkippedDegenerate, int EllipsesOverCap);

/// <summary>
/// Most CAD model -> RenderScene (izrez 2). Svaki CAD entitet postaje tocno JEDNA kontura s Id = CadEntity.Id
/// (identitet za odabir), vrste <see cref="ContourKind.Unclassified"/> (nema Outer/Hole, dakle nema ispune).
/// Skrivenih/zamrznutih slojeva nema u sceni. Elipsa se SAMO PRIKAZUJE kao tesselirana lomljena linija; model
/// ostaje <see cref="CadEllipse"/>. Tolerancija i gornja granica segmenata su eksplicitne i mjerljive.
/// </summary>
internal static class CadSceneBuilder
{
    /// <summary>Najveca dopustena udaljenost lomljene linije elipse od prave elipse (mm).</summary>
    public const double EllipseChordTolerance = 0.005;

    /// <summary>Gornja granica broja segmenata po elipsi; ako tolerancija ne stane, elipsa se broji u EllipsesOverCap.</summary>
    public const int MaxEllipseSegments = 4096;

    /// <summary>Stil prikaza točaka (korisnička postavka, vrijedi za sve crteže); mijenja se iz Opcija.</summary>
    internal static CadPointStyle PointStyle
    {
        get => CadPointStyle.Current;
        set => CadPointStyle.Current = value;
    }

    private const int MinEllipseSegments = 16;
    private const double MinSegmentLength = 1e-4;

    /// <summary>Točka postaje jedna ili više kontura (oznaka po stilu točaka); sve nose Id točke.</summary>
    private static bool AddPointMark(List<Contour> contours, CadPointMark mark)
    {
        var style = PointStyle;
        var c = mark.Position;
        var h = Math.Max(style.Size, 1e-3) / 2.0;
        var parts = new List<List<ISegment>>();
        try
        {
            switch (style.Shape)
            {
                case CadPointShape.Dot:
                {
                    var s = new List<ISegment>();
                    AddArc(s, P(c), Math.Max(h * 0.15, 1e-3), 0.0, Math.Tau);
                    parts.Add(s);
                    break;
                }

                case CadPointShape.Plus:
                {
                    var a = new List<ISegment>();
                    AddLine(a, P(new CadPoint(c.X - h, c.Y)), P(new CadPoint(c.X + h, c.Y)));
                    var b = new List<ISegment>();
                    AddLine(b, P(new CadPoint(c.X, c.Y - h)), P(new CadPoint(c.X, c.Y + h)));
                    parts.Add(a);
                    parts.Add(b);
                    break;
                }

                case CadPointShape.Cross:
                {
                    var a = new List<ISegment>();
                    AddLine(a, P(new CadPoint(c.X - h, c.Y - h)), P(new CadPoint(c.X + h, c.Y + h)));
                    var b = new List<ISegment>();
                    AddLine(b, P(new CadPoint(c.X - h, c.Y + h)), P(new CadPoint(c.X + h, c.Y - h)));
                    parts.Add(a);
                    parts.Add(b);
                    break;
                }

                case CadPointShape.Tick:
                {
                    var a = new List<ISegment>();
                    AddLine(a, P(c), P(new CadPoint(c.X, c.Y + h)));
                    parts.Add(a);
                    break;
                }

                default:
                    break;
            }

            if (style.Circle)
            {
                var s = new List<ISegment>();
                AddArc(s, P(c), h, 0.0, Math.Tau);
                parts.Add(s);
            }

            if (style.Square)
            {
                var s = new List<ISegment>();
                var p1 = P(new CadPoint(c.X - h, c.Y - h));
                var p2 = P(new CadPoint(c.X + h, c.Y - h));
                var p3 = P(new CadPoint(c.X + h, c.Y + h));
                var p4 = P(new CadPoint(c.X - h, c.Y + h));
                AddLine(s, p1, p2);
                AddLine(s, p2, p3);
                AddLine(s, p3, p4);
                AddLine(s, p4, p1);
                parts.Add(s);
            }

            foreach (var segments in parts)
            {
                contours.Add(new Contour(mark.Id, new Polyline2(segments), mark.Layer, ContourKind.Unclassified, closedByTolerance: false));
            }

            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Doseg crtanja beskonačnih linija (XLINE/RAY): scena ima samo konačne dužine, pa se linija crta do ovog dosega od ishodišta.
    /// Računa se iz okvira ostale geometrije i ishodišta linija (nekoliko puta veći od crteža), da zumiranje cijelog crteža ostane razumno.
    /// </summary>
    private static double ConstructionReach(CadDocument document)
    {
        var any = false;
        double minX = 0, minY = 0, maxX = 0, maxY = 0;
        foreach (var entity in document.Entities)
        {
            var b = entity.Bounds;
            if (!double.IsFinite(b.MinX) || !double.IsFinite(b.MaxX) || !double.IsFinite(b.MinY) || !double.IsFinite(b.MaxY))
            {
                continue;
            }

            if (!any)
            {
                (minX, minY, maxX, maxY) = (b.MinX, b.MinY, b.MaxX, b.MaxY);
                any = true;
                continue;
            }

            minX = Math.Min(minX, b.MinX);
            minY = Math.Min(minY, b.MinY);
            maxX = Math.Max(maxX, b.MaxX);
            maxY = Math.Max(maxY, b.MaxY);
        }

        var size = any ? Math.Max(maxX - minX, maxY - minY) : 0.0;
        var offset = any ? Math.Max(Math.Max(Math.Abs(minX), Math.Abs(maxX)), Math.Max(Math.Abs(minY), Math.Abs(maxY))) : 0.0;
        return Math.Max(1000.0, 3.0 * (size + offset));
    }

    private static bool AddConstructionLine(List<Contour> contours, CadConstructionLine guide, double reach)
    {
        var (a, b) = guide.Extent(reach);
        try
        {
            var segments = new List<ISegment>();
            AddLine(segments, P(a), P(b));
            contours.Add(new Contour(guide.Id, new Polyline2(segments), guide.Layer, ContourKind.Unclassified, closedByTolerance: false));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Prikaz: slova TEXT/MTEXT ispunjena (kao TEXTFILL u AutoCAD-u). Samo prikaz; rezanje i izvoz ne ovise o njemu.</summary>
    internal static bool TextFill { get; set; }

    public static CadSceneResult Build(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var contoursPhase = Inostvor.Kernel.OpenProfile.Phase("scena: konture iz entiteta (BuildEntity + tesselacija)");
        var contours = new List<Contour>(document.Entities.Count);
        var widthFills = new Dictionary<int, SceneWidthFill>();
        var skipped = 0;
        var overCap = 0;
        double guideReach;
        lock (Stages)
        {
            Stages.Clear();
        }

        using (Inostvor.Kernel.OpenProfile.Phase("scena: ConstructionReach (granice svih entiteta, uključuje prvi Explode/Bounds)"))
        {
            guideReach = ConstructionReach(document);
        }

        var kinds = Inostvor.Kernel.OpenProfile.Enabled ? new Dictionary<string, KindStat>(StringComparer.Ordinal) : null;

        foreach (var entity in document.Entities)
        {
            if (document.FindLayer(entity.Layer) is not { IsDrawn: true })
            {
                continue;
            }

            if (entity is CadConstructionLine guide)
            {
                if (!AddConstructionLine(contours, guide, guideReach))
                {
                    skipped++;
                }

                continue;
            }

            if (entity is CadDimension dimension)
            {
                if (!AddDimension(contours, dimension, document))
                {
                    skipped++;
                }

                continue;
            }

            if (entity is CadPointMark mark)
            {
                if (!AddPointMark(contours, mark))
                {
                    skipped++;
                }

                continue;
            }

            // Ostali entiteti ovise SAMO o sebi (nepromjenjiv zapis): konture se pamte po instanci entiteta, pa pri promjeni
            // dokumenta (nova linija, brisanje, undo) ostaje poznato sve osim novog/izmijenjenog. Sprječava ponovnu tesselaciju
            // cijelog crteža (npr. vektorskog teksta) na svaki klik.
            long kindTicks = 0;
            long kindBytes = 0;
            if (kinds is not null)
            {
                kindTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                kindBytes = GC.GetAllocatedBytesForCurrentThread();
            }

            var built = EntityCache.GetValue(entity, BuildEntity);
            if (kinds is not null)
            {
                var name = entity.GetType().Name;
                if (!kinds.TryGetValue(name, out var stat))
                {
                    kinds[name] = stat = new KindStat();
                }

                stat.Count++;
                stat.Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - kindTicks;
                stat.Bytes += GC.GetAllocatedBytesForCurrentThread() - kindBytes;
                stat.Contours += built.Contours.Count;
                foreach (var c in built.Contours)
                {
                    stat.Segments += c.Polyline.Count;
                }
            }

            contours.AddRange(built.Contours);
            if (built.Fill is { } fill && (!fill.IsText || TextFill))
            {
                widthFills[entity.Id] = fill;
            }

            if (built.OverCap)
            {
                overCap++;
            }

            if (built.Skipped)
            {
                skipped++;
            }
        }

        LastContoursMilliseconds = timer.Elapsed.TotalMilliseconds;
        contoursPhase.Dispose();
        if (kinds is not null)
        {
            lock (Stages)
            {
                foreach (var (stage, s) in Stages.OrderByDescending(k => k.Value.Bytes))
                {
                    Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                        $"korak {stage}: poziva {s.Calls}, {System.Diagnostics.Stopwatch.GetElapsedTime(0, s.Ticks).TotalMilliseconds:F0} ms, {s.Bytes / 1048576.0:F0} MB (ova nit)"));
                }
            }

            foreach (var (name, stat) in kinds.OrderByDescending(k => k.Value.Bytes))
            {
                Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                    $"tesselacija po vrsti {name}: entiteta {stat.Count}, kontura {stat.Contours}, segmenata {stat.Segments}, {System.Diagnostics.Stopwatch.GetElapsedTime(0, stat.Ticks).TotalMilliseconds:F0} ms, {stat.Bytes / 1048576.0:F0} MB (ova nit)"));
            }
        }

        var stylePhase = Inostvor.Kernel.OpenProfile.Phase("scena: mape stila po entitetu (boja, debljina, linetype)");

        var layerWeights = document.Layers.ToDictionary(l => l.Name, l => l.LineweightHundredths, StringComparer.Ordinal);
        var layerColors = document.Layers.ToDictionary(l => l.Name, l => CadAci.ToRgb(l.ColorIndex), StringComparer.Ordinal);
        var contourColors = new Dictionary<int, uint>();
        var contourWeights = new Dictionary<int, int>();
        var layerLinetypes = document.Layers.ToDictionary(l => l.Name, l => l.Linetype, StringComparer.Ordinal);
        var contourLinetypes = new Dictionary<int, string>();
        var contourLinetypeScales = new Dictionary<int, double>();

        // Pomoćni slojevi članova umetanja s vlastitom bojom: ista svojstva kao osnovni sloj, samo boja je članova.
        foreach (var styled in contours.Select(c => c.Layer).Where(l => l.Contains(StyledLayerSeparator, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal))
        {
            var cut = styled.LastIndexOf(StyledLayerSeparator, StringComparison.Ordinal);
            var baseName = styled[..cut];
            if (!int.TryParse(styled[(cut + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var aci))
            {
                continue;
            }

            layerColors[styled] = CadAci.ToRgb(aci);
            if (layerWeights.TryGetValue(baseName, out var baseWeight))
            {
                layerWeights[styled] = baseWeight;
            }

            if (layerLinetypes.TryGetValue(baseName, out var baseLinetype))
            {
                layerLinetypes[styled] = baseLinetype;
            }
        }

        foreach (var entity in document.Entities)
        {
            if (CadEntityStyle.CanonicalLinetype(entity.Linetype) is { } linetype)
            {
                contourLinetypes[entity.Id] = linetype;
            }

            if (entity.LinetypeScale > 0 && Math.Abs(entity.LinetypeScale - 1.0) > 1e-12)
            {
                contourLinetypeScales[entity.Id] = entity.LinetypeScale;
            }

            if (entity.Color is >= 1 and <= 255)
            {
                contourColors[entity.Id] = CadAci.ToRgb(entity.Color);
            }

            if (entity.Lineweight >= 0)
            {
                contourWeights[entity.Id] = entity.Lineweight;
            }
        }

        stylePhase.Dispose();
        var sceneTimer = System.Diagnostics.Stopwatch.StartNew();
        var scenePhase = Inostvor.Kernel.OpenProfile.Phase("scena: RenderScene (segmenti + prostorni indeks)");
        var scene = new RenderScene(contours, [])
        {
            LayerColors = layerColors,
            LayerLineweights = layerWeights,
            ContourColors = contourColors,
            ContourLineweights = contourWeights,
            LayerLinetypes = layerLinetypes,
            ContourLinetypes = contourLinetypes,
            ContourLinetypeScales = contourLinetypeScales,
            ContourFillPolygons = widthFills,
            KeepSelectedStyle = true,
        };
        LastSceneMilliseconds = sceneTimer.Elapsed.TotalMilliseconds;
        scenePhase.Dispose();
        if (Inostvor.Kernel.OpenProfile.Enabled)
        {
            Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                $"scena: entiteta {document.Entities.Count}, kontura {contours.Count}, popuna širina {widthFills.Count}, preskočeno {skipped}, elipsa preko granice {overCap}; indeks: {RenderScene.LastPhases}"));
        }

        return new CadSceneResult(scene, contours.Count, skipped, overCap);
    }

    /// <summary>Dijagnostika: trajanje zadnjeg prikupljanja kontura i zadnje izgradnje <see cref="RenderScene"/> (segmenti + prostorni indeks), ms.</summary>
    internal static double LastContoursMilliseconds { get; private set; }

    internal static double LastSceneMilliseconds { get; private set; }

    private sealed class StageStat
    {
        public long Calls;
        public long Ticks;
        public long Bytes;
    }

    private static readonly Dictionary<string, StageStat> Stages = new(StringComparer.Ordinal);

    /// <summary>Dijagnostika: početak mjerenja koraka unutar BuildEntity (bez učinka kad je mjerenje isključeno).</summary>
    private static (long Ticks, long Bytes) StageBegin()
        => Inostvor.Kernel.OpenProfile.Enabled ? (System.Diagnostics.Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread()) : (0, 0);

    private static void StageEnd(string name, (long Ticks, long Bytes) start)
    {
        if (start.Ticks == 0)
        {
            return;
        }

        var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start.Ticks;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start.Bytes;
        lock (Stages)
        {
            if (!Stages.TryGetValue(name, out var s))
            {
                Stages[name] = s = new StageStat();
            }

            s.Calls++;
            s.Ticks += ticks;
            s.Bytes += bytes;
        }
    }

    private sealed class KindStat
    {
        public int Count;
        public int Contours;
        public long Segments;
        public long Ticks;
        public long Bytes;
    }

    /// <summary>Poligoni popune slova: Point2 kopije zatvorenih poteza, izgrađene pri prvom čitanju (isti sadržaj i redoslijed kao ranije).</summary>
    private sealed class LazyTextPolygons(IReadOnlyList<CadTextStroke> strokes) : IReadOnlyList<IReadOnlyList<Point2>>
    {
        private IReadOnlyList<IReadOnlyList<Point2>>? _items;

        private IReadOnlyList<IReadOnlyList<Point2>> Items => _items ??= strokes
            .Where(stroke => stroke.Closed && stroke.Points.Count >= 3)
            .Select(stroke => (IReadOnlyList<Point2>)[.. stroke.Points.Select(point => P(point))])
            .ToList();

        public int Count => Items.Count;

        public IReadOnlyList<Point2> this[int index] => Items[index];

        public IEnumerator<IReadOnlyList<Point2>> GetEnumerator() => Items.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private const string StyledLayerSeparator = "\u0001";

    private sealed record EntityScene(IReadOnlyList<Contour> Contours, SceneWidthFill? Fill, bool OverCap, bool Skipped);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadEntity, EntityScene> EntityCache = new();

    /// <summary>Konture jednog entiteta (bez kota i točaka, koji ovise o drugim podacima). Rezultat se pamti po instanci entiteta.</summary>
    private static EntityScene BuildEntity(CadEntity entity)
    {
        var contours = new List<Contour>(1);
        if (entity is CadInsert insert)
        {
            // Umetnuti blok: članovi se crtaju s Id-em umetanja (klik bilo gdje odabire cijeli blok); sloj "0" preuzima sloj umetanja.
            var polygons = new List<IReadOnlyList<Point2>>();
            var partsOverCap = false;
            var partsSkipped = false;
            var explodeStart = StageBegin();
            var explodedParts = insert.Explode();
            StageEnd("insert: Explode()", explodeStart);
            foreach (var part in explodedParts)
            {
                var partLayer = string.Equals(part.Layer, CadDocument.DefaultLayerName, StringComparison.Ordinal) ? insert.Layer : part.Layer;

                // Svi članovi dijele Id umetanja, pa se vlastita boja člana ne može čuvati po Id-u: nosi je pomoćni sloj "sloj\u0001ACI" (vidi Build).
                if (part.Color is >= 1 and <= 255 && insert.Color is not (>= 1 and <= 255))
                {
                    partLayer = partLayer + StyledLayerSeparator + part.Color.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var copyStart = StageBegin();
                var partCopy = part is CadText partText ? partText.WithIdentity(insert.Id, partLayer) : part with { Id = insert.Id, Layer = partLayer };
                StageEnd("insert: kopija dijela (with)", copyStart);
                var partScene = BuildEntity(partCopy);
                contours.AddRange(partScene.Contours);
                if (partScene.Fill is { IsText: false } partFill)
                {
                    polygons.AddRange(partFill.Polygons);
                }

                partsOverCap |= partScene.OverCap;
                partsSkipped |= partScene.Skipped;
            }

            return new EntityScene(contours, polygons.Count > 0 ? new SceneWidthFill(insert.Layer, polygons) : null, partsOverCap, partsSkipped);
        }

        if (entity is CadBlock block)
        {
            return new EntityScene(contours, null, false, !AddStrokes(contours, block.Strokes, block.Id, block.Layer));
        }

        if (entity is CadText cadText)
        {
            var strokesStart = StageBegin();
            var glyphStrokes = cadText.Strokes;
            StageEnd("tekst: Strokes (glifovi, prvi pristup instance)", strokesStart);
            // Zatvoreni potezi dobivaju prvu točku na kraju; niz se troši jednom u AddStrokes (bez međulista).
            var textStrokes = glyphStrokes.Select(s => s.Closed ? (IReadOnlyList<CadPoint>)[.. s.Points, s.Points[0]] : s.Points);

            // Poligoni popune slažu se tek kad ih netko pročita (samo uz uključenu ispunu teksta); sadržaj je isti kao prije.
            var hasPolygons = glyphStrokes.Any(stroke => stroke.Closed && stroke.Points.Count >= 3);
            SceneWidthFill? textFill = hasPolygons ? new SceneWidthFill(cadText.Layer, new LazyTextPolygons(glyphStrokes), EvenOdd: true, IsText: true) : null;
            var addStrokesStart = StageBegin();
            var textAdded = AddStrokes(contours, textStrokes, cadText.Id, cadText.Layer);
            StageEnd("tekst: AddStrokes (LineSeg + Polyline2 + Contour)", addStrokesStart);
            return new EntityScene(contours, textFill, false, !textAdded);
        }

        if (entity is CadVectorTextObject vectorText)
        {
            // Konture slova su zatvorene: prva se točka dodaje na kraj da se obris zatvori.
            var closed = vectorText.ContoursClosed
                ? vectorText.Contours.Select(c => (IReadOnlyList<CadPoint>)[.. c, c[0]])
                : vectorText.Contours;
            return new EntityScene(contours, null, false, !AddStrokes(contours, closed, vectorText.Id, vectorText.Layer));
        }

        var segments = new List<ISegment>();
        var overCap = false;
        try
        {
            switch (entity)
            {
                case CadLine line:
                    AddLine(segments, P(line.Start), P(line.End));
                    break;
                case CadArc arc:
                    AddArc(segments, P(arc.Center), arc.Radius, arc.StartAngle * Math.PI / 180.0, arc.SweepRadians);
                    break;
                case CadCircle circle:
                    AddArc(segments, P(circle.Center), circle.Radius, 0.0, Math.Tau);
                    break;
                case CadPolyline poly:
                    AddPolyline(segments, poly);
                    break;
                case CadEllipse ellipse:
                    overCap = AddEllipse(segments, ellipse);
                    break;
                case CadSpline spline:
                    AddSpline(segments, spline);
                    break;
                default:
                    return new EntityScene(contours, null, false, true);
            }

            if (segments.Count == 0)
            {
                return new EntityScene(contours, null, overCap, true);
            }

            contours.Add(new Contour(entity.Id, new Polyline2(segments), entity.Layer, ContourKind.Unclassified, closedByTolerance: false));
            SceneWidthFill? fill = null;
            if (entity is CadPolyline widePolyline && CadPolylineWidth.HasWidth(widePolyline))
            {
                var shapes = CadPolylineWidth.Polygons(widePolyline);
                fill = new SceneWidthFill(
                    entity.Layer,
                    [.. shapes.Select(shape => (IReadOnlyList<Point2>)[.. shape.Select(corner => P(corner))])]);
            }

            return new EntityScene(contours, fill, overCap, false);
        }
        catch (ArgumentException)
        {
            // Degeneriran ili nepovezan lanac: entitet se ne crta, ali se broji (nikad tiho).
            return new EntityScene([], null, false, true);
        }
    }

    /// <summary>Broj segmenata za elipsu uz zadanu toleranciju; <paramref name="capped"/> = tolerancija ne stane u granicu.</summary>
    public static int EllipseSegmentCount(CadEllipse e, double tolerance, int maxSegments, out bool capped)
    {
        var a = e.MajorRadius;
        var b = e.MinorRadius;
        capped = false;
        if (a <= 0 || b <= 0)
        {
            return MinEllipseSegments;
        }

        // Pocetna procjena iz sagitte: <= a^3 dt^2 / (8 b^2). Vrijedi samo dok je tetiva mala prema najmanjem radijusu
        // zakrivljenosti (b^2/a); za jako spljostene elipse je preoptimisticna, pa se MJERI i povecava dok ne stane.
        var dt = Math.Sqrt(8.0 * tolerance * b * b / (a * a * a));
        var n = (int)Math.Ceiling(e.SweepRadians / Math.Max(dt, 1e-9));
        n = Math.Clamp(n, MinEllipseSegments, maxSegments);

        // Mjerenje: udaljenost sredista tetive od tocke elipse u sredini parametra (konzervativno >= pravo odstupanje).
        while (MaxMidDeviation(e, n) > tolerance)
        {
            if (n >= maxSegments)
            {
                capped = true;
                break;
            }

            n = Math.Min(maxSegments, (int)Math.Ceiling(n * 1.5));
        }

        return n;
    }

    private static double MaxMidDeviation(CadEllipse e, int n)
    {
        var t0 = e.StartParameter;
        var sweep = e.SweepRadians;
        var max = 0.0;
        var prev = e.PointAt(t0);
        for (var i = 1; i <= n; i++)
        {
            var next = e.PointAt(t0 + (sweep * i / n));
            var mid = e.PointAt(t0 + (sweep * (i - 0.5) / n));
            var dx = mid.X - ((prev.X + next.X) / 2.0);
            var dy = mid.Y - ((prev.Y + next.Y) / 2.0);
            max = Math.Max(max, Math.Sqrt((dx * dx) + (dy * dy)));
            prev = next;
        }

        return max;
    }

    /// <summary>Tocke tesselacije elipse (za prikaz i za mjerenje odstupanja u testovima).</summary>
    public static IReadOnlyList<Point2> TessellateEllipse(CadEllipse e, double tolerance, int maxSegments, out bool capped)
    {
        var n = EllipseSegmentCount(e, tolerance, maxSegments, out capped);
        var points = new List<Point2>(n + 1);
        var t0 = e.StartParameter;
        var sweep = e.SweepRadians;
        for (var i = 0; i <= n; i++)
        {
            points.Add(P(e.PointAt(t0 + (sweep * i / n))));
        }

        if (e.IsFull)
        {
            points[^1] = points[0];
        }

        return points;
    }

    private static Point2 P(CadPoint p) => new(p.X, p.Y);

    private static void AddLine(List<ISegment> segments, Point2 a, Point2 b)
    {
        if (a.DistanceTo(b) < MinSegmentLength)
        {
            return;
        }

        segments.Add(new LineSeg(a, b));
    }

    private static void AddArc(List<ISegment> segments, Point2 center, double radius, double startRad, double sweepRad)
    {
        if (radius < Tolerance.Geometric || radius * Math.Abs(sweepRad) < MinSegmentLength)
        {
            return;
        }

        segments.Add(new ArcSeg(center, radius, startRad, sweepRad));
    }

    private static void AddPolyline(List<ISegment> segments, CadPolyline poly)
    {
        var n = poly.Vertices.Count;
        var count = n < 2 ? 0 : (poly.Closed ? n : n - 1);
        for (var i = 0; i < count; i++)
        {
            var v1 = poly.Vertices[i];
            var v2 = poly.Vertices[(i + 1) % n];
            var a = new Point2(v1.X, v1.Y);
            var b = new Point2(v2.X, v2.Y);
            var chord = a.DistanceTo(b);
            if (chord < MinSegmentLength)
            {
                continue;
            }

            if (Math.Abs(v1.Bulge) < 1e-12)
            {
                segments.Add(new LineSeg(a, b));
                continue;
            }

            // bulge = tan(sweep / 4); sweep > 0 = CCW.
            var sweep = 4.0 * Math.Atan(v1.Bulge);
            var radius = chord / (2.0 * Math.Sin(Math.Abs(sweep) / 2.0));
            var mid = new Point2((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0);
            var dirX = (b.X - a.X) / chord;
            var dirY = (b.Y - a.Y) / chord;
            var h = Math.Sqrt(Math.Max((radius * radius) - (chord * chord / 4.0), 0.0));
            var side = (sweep > 0 ? 1.0 : -1.0) * (Math.Abs(sweep) > Math.PI ? -1.0 : 1.0);
            var center = new Point2(mid.X - (dirY * h * side), mid.Y + (dirX * h * side));
            var start = Math.Atan2(a.Y - center.Y, a.X - center.X);
            segments.Add(new ArcSeg(center, radius, start, sweep));
        }
    }

    /// <summary>
    /// SPLINE: crta se IZVEDENA aproksimacija (tocke unutar <see cref="CadSpline.Tolerance"/> od prave krivulje); model
    /// ostaje <see cref="CadSpline"/>. Kratki koraci se spajaju (od prethodne prihvacene tocke), pa nema rupa u lancu.
    /// Zatvoreni spline kojem pocetak i kraj ne padaju u istu tocku dobiva segment zatvaranja.
    /// </summary>
    private static void AddSpline(List<ISegment> segments, CadSpline spline)
    {
        var points = spline.Approximation;
        if (points.Count < 2)
        {
            return;
        }

        var previous = P(points[0]);
        for (var i = 1; i < points.Count; i++)
        {
            var current = P(points[i]);
            if (previous.DistanceTo(current) < MinSegmentLength)
            {
                continue;
            }

            segments.Add(new LineSeg(previous, current));
            previous = current;
        }

        if (spline.Closed)
        {
            AddLine(segments, previous, P(points[0]));
        }
    }

    /// <summary>
    /// Kota: slika se izvodi iz podataka (<see cref="CadDimGeometry.Build"/>). Svaka kotna/pomoćna linija, strelica, kotni luk i potez
    /// teksta je zasebna kontura s ISTIM Id-jem kote, pa odabir/označavanje cijele kote radi kao za ostale entitete.
    /// Vraća false ako se ništa nije moglo nacrtati.
    /// </summary>
    private static bool AddStrokes(List<Contour> contours, IEnumerable<IReadOnlyList<CadPoint>> strokes, int id, string layer)
    {
        var added = 0;
        foreach (var poly in strokes)
        {
            // Gornja granica broja segmenata je poly.Count - 1: lista se ne udvostručuje, a sadržaj i redoslijed su isti.
            var segments = new List<ISegment>(Math.Max(poly.Count - 1, 0));
            if (poly.Count > 0)
            {
                var previous = P(poly[0]);
                for (var i = 1; i < poly.Count; i++)
                {
                    var current = P(poly[i]);
                    if (previous.DistanceTo(current) < MinSegmentLength)
                    {
                        continue;
                    }

                    segments.Add(new LineSeg(previous, current));
                    previous = current;
                }
            }

            if (segments.Count > 0)
            {
                contours.Add(new Contour(id, new Polyline2(segments), layer, ContourKind.Unclassified, closedByTolerance: false));
                added++;
            }
        }

        return added > 0;
    }

    private static bool AddDimension(List<Contour> contours, CadDimension dim, CadDocument document)
    {
        var graphic = CadDimGeometry.Build(dim, document.FindEntity);
        var added = 0;
        foreach (var poly in graphic.Lines.Concat(graphic.TextStrokes))
        {
            var segments = new List<ISegment>();
            if (poly.Count > 0)
            {
                var previous = P(poly[0]);
                for (var i = 1; i < poly.Count; i++)
                {
                    var current = P(poly[i]);
                    if (previous.DistanceTo(current) < MinSegmentLength)
                    {
                        continue;
                    }

                    segments.Add(new LineSeg(previous, current));
                    previous = current;
                }
            }

            if (segments.Count > 0)
            {
                contours.Add(new Contour(dim.Id, new Polyline2(segments), dim.Layer, ContourKind.Unclassified, closedByTolerance: false));
                added++;
            }
        }

        foreach (var arc in graphic.Arcs)
        {
            var segments = new List<ISegment>();
            try
            {
                AddArc(segments, P(arc.Center), arc.Radius, arc.StartRadians, arc.SweepRadians);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (segments.Count > 0)
            {
                contours.Add(new Contour(dim.Id, new Polyline2(segments), dim.Layer, ContourKind.Unclassified, closedByTolerance: false));
                added++;
            }
        }

        return added > 0;
    }

    /// <summary>Vraca true ako je elipsa morala biti ogranicena granicom segmenata.</summary>
    private static bool AddEllipse(List<ISegment> segments, CadEllipse e)
    {
        var points = TessellateEllipse(e, EllipseChordTolerance, MaxEllipseSegments, out var capped);
        for (var i = 1; i < points.Count; i++)
        {
            var a = segments.Count > 0 ? segments[^1].EndPoint : points[i - 1];
            AddLine(segments, a, points[i]);
        }

        return capped;
    }
}
