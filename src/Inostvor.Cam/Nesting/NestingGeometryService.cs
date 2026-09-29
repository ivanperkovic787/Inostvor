using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Nesting;

/// <summary>
/// N1: <see cref="INestingGeometryService"/> nad postojećim geometrijskim cjevovodom.
///
/// <para>Put je namjerno isti kojim već ide sve ostalo — <c>IPartGeometryResolver</c> →
/// <c>IGeometryPipeline</c> — pa nesting ne dobiva drugi izvor istine o geometriji dijela. Razlika je
/// samo što se ovdje kontura ne baca nakon računanja okvira.</para>
///
/// <para>Živi u <c>Inostvor.Cam</c> jer je to jedini projekt koji smije vidjeti Clipper (ADR-001).
/// Jezgra poznaje samo ugovor.</para>
/// </summary>
internal sealed class NestingGeometryService : INestingGeometryService
{
    private readonly IPartGeometryResolver _resolver;
    private readonly IGeometryPipeline _pipeline;

    public NestingGeometryService(IPartGeometryResolver resolver, IGeometryPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(pipeline);
        _resolver = resolver;
        _pipeline = pipeline;
    }

    public NestingPolygon? Resolve(
        Part part,
        IReadOnlyList<ProjectDxfSource> dxfSources,
        NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.SpacingBetweenPartsMm);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.TessellationToleranceMm, 0.0);

        var entities = _resolver.Resolve(part.Source, dxfSources);
        var contours = _pipeline.Process(entities, ContourBuildSettings.Default).Contours;

        // N5.4: isti put kao FromContours pod 0° — Resolve je samo „razriješi, pa taj ulaz".
        return Build(part.Id, contours, 0.0, options);
    }

    /// <summary>
    /// N5.4: obris iz VEĆ RAZRIJEŠENIH kontura, pod zadanim kutom — bez drugog uvoza.
    ///
    /// <para><b>Zašto ovaj ulaz, a ne <see cref="Resolve"/>:</b> <c>PartProcessor</c> pomiče geometriju
    /// za nul-točku (ADR-021) prije cjevovoda, a <see cref="Resolve"/> ne. <c>Placement.Position</c>,
    /// canvas i gabaritni raspoređivač žive u okviru <c>PartResult.Contours</c>; NFP iz
    /// <see cref="Resolve"/> bio bi za dio s pomaknutom nul-točkom pomaknut za taj offset.</para>
    /// </summary>
    public NestingPolygon? FromContours(
        Guid partId,
        IReadOnlyList<Contour> contours,
        double rotationDegrees,
        NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.SpacingBetweenPartsMm);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.TessellationToleranceMm, 0.0);
        if (!double.IsFinite(rotationDegrees))
        {
            throw new ArgumentOutOfRangeException(nameof(rotationDegrees), rotationDegrees, "Kut mora biti konačan broj.");
        }

        return Build(partId, contours, rotationDegrees, options);
    }

    /// <summary>
    /// Kut u [0, 360). Normalizira se PRIJE transformacije, da 360° i 0° daju i isti ključ i istu
    /// geometriju — inače bi ključ rekao „isto", a <c>cos(2π)</c> dao drukčije bitove.
    /// </summary>
    internal static double NormalizeDegrees(double degrees)
    {
        var d = degrees % 360.0;
        if (d < 0.0)
        {
            d += 360.0;
        }

        // -0.0 i 360.0 (zaokruživanje kod malih negativnih) svode se na 0.
        return d >= 360.0 || d == 0.0 ? 0.0 : d;
    }

    /// <summary>
    /// Vanjska kontura u zadanoj orijentaciji.
    ///
    /// <para><b>0° vraća ISTU instancu, bez <see cref="PlacementTransform.Apply(Contour)"/>.</b>
    /// Transformacija rekonstruira lukove iz start/end/središta, pa bi zadnji bitovi mogli odstupiti —
    /// a <see cref="Resolve"/> mora ostati bitovno isti kao prije N5.4. Zaključano testom.</para>
    ///
    /// <para>Za ostale kutove: <see cref="PlacementTransform"/> je JEDINI izvor transformacije.
    /// <c>Placement</c> je lokalan i nosi samo kut: <c>SheetId = Guid.Empty</c>, <c>Position = (0,0)</c>,
    /// bez zrcaljenja.</para>
    /// </summary>
    internal static Contour Orient(Contour outer, double normalizedDegrees)
    {
        if (normalizedDegrees == 0.0)
        {
            return outer;
        }

        var placement = new Placement
        {
            PartId = Guid.Empty,
            SheetId = Guid.Empty,
            Position = Point2.Origin,
            RotationDegrees = normalizedDegrees,
        };

        return new PlacementTransform(placement).Apply(outer);
    }

    private static NestingPolygon? Build(
        Guid partId,
        IReadOnlyList<Contour> contours,
        double rotationDegrees,
        NestingGeometryOptions options)
    {
        // VIŠE vanjskih kontura = više tijela. Odbija se umjesto da se uzme najveće: ispustiti tijelo
        // znači da bi se komadi na limu preklapali. Pozivatelj ostaje na okviru — lošije, ali ispravno.
        Contour? outer = null;
        foreach (var contour in contours)
        {
            if (contour.Kind != ContourKind.Outer)
            {
                continue;
            }

            if (outer is not null)
            {
                return null;
            }

            outer = contour;
        }

        if (outer is null)
        {
            return null;
        }

        // Otisak s NEROTIRANE konture: rotacija je zasebno polje ključa.
        var fingerprint = NestingGeometryFingerprinter.Of(outer);
        var degrees = NormalizeDegrees(rotationDegrees);
        var oriented = Orient(outer, degrees);

        var polygon = Tessellate(oriented.Polyline, options.TessellationToleranceMm);
        if (polygon.Count < 3)
        {
            return null;   // degenerirana kontura nije poligon
        }

        // POLOVICA razmaka, ne cijeli: `SpacingBetweenParts` je UKUPAN razmak između dva komada
        // (ShelfNestingStrategy: `cursorX += w + spacing`). Dodir dvaju napuhanih obrisa zato mora
        // značiti pun razmak između stvarnih kontura.
        var outline = options.SpacingBetweenPartsMm > 0.0
            ? Inflate(polygon, options.SpacingBetweenPartsMm / 2.0)
            : polygon;

        if (outline is null || outline.Count < 3)
        {
            return null;
        }

        var normalized = Normalize(outline);

        return new NestingPolygon
        {
            PartId = partId,
            Outline = normalized,
            Bounds = Aabb.FromPoints(normalized),

            // N5.4 §0: ključ nosi OTISAK KONTURE, ne PartId — parametarski oblik se regenerira s istim
            // Id-om, pa bi PartId-ključ nakon izmjene dimenzija vraćao NFP stare geometrije.
            Key = new NestingGeometryKey(
                fingerprint,
                RotationDegrees: degrees,
                options.SpacingBetweenPartsMm,
                options.TessellationToleranceMm),
        };
    }

    /// <summary>Polyline → točke, lukovi u tetive. Bez ponovljene zadnje točke.</summary>
    private static List<Point2> Tessellate(Polyline2 polyline, double tolerance)
    {
        var points = new List<Point2>(polyline.Count * 2);
        foreach (var segment in polyline)
        {
            switch (segment)
            {
                case ArcSeg arc:
                    var arcPoints = Tessellation.TessellateArc(arc, tolerance);
                    for (var i = 0; i < arcPoints.Count - 1; i++)
                    {
                        points.Add(arcPoints[i]);
                    }

                    break;

                default:
                    points.Add(segment.StartPoint);
                    break;
            }
        }

        // Zatvorena kontura: zadnji segment završava u prvoj točki, pa se kraj ne dodaje zasebno.
        // Ako ipak jest dupliciran (tolerancija spajanja), makni ga.
        if (points.Count > 1 && points[0].AlmostEquals(points[^1], tolerance))
        {
            points.RemoveAt(points.Count - 1);
        }

        return points;
    }

    /// <summary>
    /// Napuhivanje kroz <see cref="ClipperAdapter"/> — jedino mjesto koje dodiruje Clipper.
    ///
    /// <para>Očekuje se JEDAN prsten. Više prstenova znači da je offset razbio obris (patološki ulaz);
    /// tada se uzima onaj najveće površine, jer je to jedini koji može biti vanjski obris.</para>
    /// </summary>
    private static List<Point2>? Inflate(IReadOnlyList<Point2> ccwPolygon, double deltaMm)
    {
        var rings = ClipperAdapter.InflateClosed(ccwPolygon, deltaMm);
        if (rings.Count == 0)
        {
            return null;
        }

        if (rings.Count == 1)
        {
            return rings[0];
        }

        List<Point2>? largest = null;
        var largestArea = double.NegativeInfinity;
        foreach (var ring in rings)
        {
            var area = Math.Abs(SignedArea(ring));
            if (area > largestArea)
            {
                largestArea = area;
                largest = ring;
            }
        }

        return largest;
    }

    /// <summary>
    /// DETERMINIZAM (isti princip kao <c>KerfOffsetService</c>): prsten se rotira tako da počinje
    /// leksikografski najmanjom točkom, a orijentacija se normalizira na CCW.
    ///
    /// <para>Bez ovoga isti ulaz može dati isti oblik s drugom početnom točkom, ovisno o verziji
    /// Clippera. Raspored se sprema u projekt i kasnije će se NFP keširati po ovoj geometriji, pa
    /// nestabilan redoslijed točaka znači nestabilan lim.</para>
    /// </summary>
    private static List<Point2> Normalize(List<Point2> ring)
    {
        if (SignedArea(ring) < 0.0)
        {
            ring.Reverse();
        }

        var start = 0;
        for (var i = 1; i < ring.Count; i++)
        {
            if (ring[i].X < ring[start].X
                || (ring[i].X.Equals(ring[start].X) && ring[i].Y < ring[start].Y))
            {
                start = i;
            }
        }

        if (start == 0)
        {
            return ring;
        }

        var rotated = new List<Point2>(ring.Count);
        for (var i = 0; i < ring.Count; i++)
        {
            rotated.Add(ring[(start + i) % ring.Count]);
        }

        return rotated;
    }

    /// <summary>Shoelace; pozitivno = CCW.</summary>
    private static double SignedArea(List<Point2> ring)
    {
        var sum = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return sum / 2.0;
    }
}
