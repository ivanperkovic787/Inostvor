using System.Runtime.CompilerServices;

namespace Inostvor.Cad;

/// <summary>Vodoravno poravnanje teksta u odnosu na točku umetanja.</summary>
public enum CadTextHorizontal
{
    Left = 0,
    Center = 1,
    Right = 2,
}

/// <summary>
/// Okomito poravnanje teksta u odnosu na točku umetanja: bazna linija (TEXT), dno bloka, sredina bloka ili vrh bloka (visina velikog slova).
/// Dno bloka je zadnja bazna linija (izdanci ispod linije se ne uračunavaju).
/// </summary>
public enum CadTextVertical
{
    Baseline = 0,
    Bottom = 1,
    Middle = 2,
    Top = 3,
}

/// <summary>Jedan potez izgleda teksta u svjetskim koordinatama: zatvoreni obris slova (TrueType) ili otvoreni potez (ugrađeni jednolinijski font).</summary>
public sealed record CadTextStroke(IReadOnlyList<CadPoint> Points, bool Closed);

/// <summary>
/// Pravi tekst crteža: TEXT (jedan redak) ili MTEXT (više redaka, opcionalno prelamanje na <see cref="BoxWidth"/>). Zapisuje se u DXF/DWG kao TEXT/MTEXT,
/// a u crtežu se crta konturama slova (TrueType obrisi sistemskog fonta; bez fonta ugrađeni jednolinijski font), pa se EXPLODE-om dobivaju konture za rezanje.
/// Konture se računaju iz parametara (ne spremaju se) i pamte po instanci.
/// </summary>
public sealed record CadText(
    int Id,
    string Layer,
    CadPoint Insertion,
    string Content,
    double Height,
    double RotationDegrees,
    string Family,
    double WidthFactor = 1.0,
    double ObliqueDegrees = 0.0,
    CadTextHorizontal Horizontal = CadTextHorizontal.Left,
    CadTextVertical Vertical = CadTextVertical.Baseline,
    bool IsMulti = false,
    double BoxWidth = 0.0,
    double LineSpacing = 1.0) : CadEntity(Id, Layer)
{
    /// <summary>Naziv sloja na kojem tekst nastaje (ACI 30), kao u zahtjevu: sloj TEXT.</summary>
    public const string TextLayerName = "TEXT";

    /// <summary>ACI boja sloja TEXT.</summary>
    public const int TextLayerColor = 30;

    /// <summary>Razmak baznih linija MTEXT-a za <see cref="LineSpacing"/> = 1 (u visinama slova), kao u AutoCAD-u.</summary>
    public const double LinePitch = 5.0 / 3.0;

    private static readonly ConditionalWeakTable<CadText, IReadOnlyList<CadTextStroke>> Cache = new();

    public override string TypeName => IsMulti ? "MTEXT" : "TEXT";

    /// <summary>Retci teksta nakon prelamanja (TEXT: uvijek jedan redak, novi redovi postaju razmaci).</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var normalized = (Content ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (!IsMulti)
            {
                return [normalized.Replace('\n', ' ')];
            }

            var result = new List<string>();
            foreach (var paragraph in normalized.Split('\n'))
            {
                if (!(BoxWidth > 0))
                {
                    result.Add(paragraph);
                    continue;
                }

                Wrap(paragraph, result);
            }

            return result;
        }
    }

    /// <summary>Potezi teksta u svjetskim koordinatama (pamte se po instanci).</summary>
    public IReadOnlyList<CadTextStroke> Strokes => Cache.GetValue(this, static t => t.BuildProfiled());

    private List<CadTextStroke> BuildProfiled()
    {
        var mark = CadBuildProfile.Begin();
        var result = Build();
        CadBuildProfile.EndText(mark);
        return result;
    }

    /// <summary>
    /// Kopija s drugim Id-em i slojem. Potezi ne ovise o Id-u ni sloju (Build ih ne čita), pa kopija dijeli već izračunate
    /// poteze izvorne instance umjesto da ih ponovno generira; rezultat je identičan.
    /// </summary>
    public CadText WithIdentity(int id, string layer)
    {
        var copy = this with { Id = id, Layer = layer };
        var strokes = Strokes;
        Cache.GetValue(copy, _ => strokes);
        return copy;
    }

    private static readonly ConditionalWeakTable<CadText, System.Runtime.CompilerServices.StrongBox<CadBounds>> BoundsCache = new();

    public override CadBounds Bounds => BoundsCache.GetValue(this, static t => new System.Runtime.CompilerServices.StrongBox<CadBounds>(t.ComputeBounds())).Value;

    private CadBounds ComputeBounds()
    {
        {
            var any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (var stroke in Strokes)
            {
                foreach (var p in stroke.Points)
                {
                    if (!any)
                    {
                        (minX, minY, maxX, maxY) = (p.X, p.Y, p.X, p.Y);
                        any = true;
                        continue;
                    }

                    minX = Math.Min(minX, p.X);
                    minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X);
                    maxY = Math.Max(maxY, p.Y);
                }
            }

            return any ? new CadBounds(minX, minY, maxX, maxY) : new CadBounds(Insertion.X, Insertion.Y, Insertion.X, Insertion.Y);
        }
    }

    public override double DistanceTo(CadPoint point) => DistanceTo(point, double.PositiveInfinity);

    // Okviri (po instanci, zapis je nepromjenjiv): [0..3] = cijeli tekst zajedno s točkom umetanja, zatim po 4 broja za svaki potez.
    private static readonly ConditionalWeakTable<CadText, double[]> TextBoxes = new();

    private double[] BuildTextBoxes()
    {
        var strokes = Strokes;
        var boxes = new double[(strokes.Count + 1) * 4];
        double allMinX = Insertion.X, allMinY = Insertion.Y, allMaxX = Insertion.X, allMaxY = Insertion.Y;
        for (var s = 0; s < strokes.Count; s++)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var p in strokes[s].Points)
            {
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
            }

            var o = (s + 1) * 4;
            (boxes[o], boxes[o + 1], boxes[o + 2], boxes[o + 3]) = (minX, minY, maxX, maxY);
            allMinX = Math.Min(allMinX, minX);
            allMinY = Math.Min(allMinY, minY);
            allMaxX = Math.Max(allMaxX, maxX);
            allMaxY = Math.Max(allMaxY, maxY);
        }

        (boxes[0], boxes[1], boxes[2], boxes[3]) = (allMinX, allMinY, allMaxX, allMaxY);
        return boxes;
    }

    private static bool BoxFarther(double[] b, int o, CadPoint p, double bound)
    {
        var dx = Math.Max(Math.Max(b[o] - p.X, p.X - b[o + 2]), 0.0);
        var dy = Math.Max(Math.Max(b[o + 1] - p.Y, p.Y - b[o + 3]), 0.0);
        return (dx * dx) + (dy * dy) > bound * bound * (1.0 + 1e-9);
    }

    /// <summary>
    /// Udaljenost do teksta kad pozivatelj već ima bolju udaljenost <paramref name="bestSoFar"/>: rezultat <c>r</c> zadovoljava
    /// <c>min(bestSoFar, r) == min(bestSoFar, prava udaljenost)</c>. Potezi (i cijeli tekst) čiji je okvir dalje od najbolje udaljenosti se preskaču.
    /// </summary>
    internal double DistanceTo(CadPoint point, double bestSoFar)
    {
        var boxes = TextBoxes.GetValue(this, static t => t.BuildTextBoxes());
        if (BoxFarther(boxes, 0, point, bestSoFar))
        {
            return double.PositiveInfinity; // sigurno dalje od bestSoFar, pa ne mijenja minimum pozivatelja
        }

        var best = CadArcMath.DistanceToSegment(Insertion, Insertion, point);
        var strokeIndex = 0;
        foreach (var stroke in Strokes)
        {
            strokeIndex++;
            if (BoxFarther(boxes, strokeIndex * 4, point, Math.Min(best, bestSoFar)))
            {
                continue;
            }

            var pts = stroke.Points;
            for (var i = 1; i < pts.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(pts[i - 1], pts[i], point));
            }

            if (stroke.Closed && pts.Count > 2)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(pts[^1], pts[0], point));
            }
        }

        return best;
    }

    /// <summary>EXPLODE: svaki potez postaje polilinija na zadanom sloju (obris slova zatvorena, potez otvorena). Id je 0.</summary>
    public IReadOnlyList<CadEntity> ToPolylines(string layer)
    {
        var result = new List<CadEntity>(Strokes.Count);
        foreach (var stroke in Strokes)
        {
            if (stroke.Points.Count >= (stroke.Closed ? 3 : 2))
            {
                result.Add(new CadPolyline(0, layer, [.. stroke.Points.Select(p => new CadVertex(p.X, p.Y, 0.0))], stroke.Closed));
            }
        }

        return result;
    }

    private void Wrap(string paragraph, List<string> output)
    {
        var words = paragraph.Split(' ');
        var current = string.Empty;
        foreach (var word in words)
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && Measure(candidate) > BoxWidth)
            {
                output.Add(current);
                current = word;
            }
            else
            {
                current = candidate;
            }
        }

        output.Add(current);
    }

    private double Measure(string line) => LineGeometry(line).Width * (WidthFactor > 0 ? WidthFactor : 1.0);

    /// <summary>Potezi retka u lokalnom okviru (bazna linija y = 0, početak x = 0), bez širinskog faktora i nagiba.</summary>
    private (List<(List<CadPoint> Points, bool Closed)> Strokes, double Width) LineGeometry(string line)
    {
        // Raspored slova ovisi samo o (redak, font, visina), a ne o položaju, zakretu ni mjerilu — te veličine se primjenjuju tek u Build.
        // Zato kopije istog teksta (ARRAY, umetnuti blokovi) dijele jedan izračun; rezultat se samo čita, pa je identičan izračunu iz početka.
        var cacheable = line.Length is > 0 and <= MaxCachedLineLength && Height > 0;
        var key = (line, Family, Height);
        if (cacheable && LineCache.TryGetValue(key, out var cached))
        {
            CadBuildProfile.LineCacheHit();
            return cached;
        }

        var mark = CadBuildProfile.Begin();
        var result = LineGeometryCore(line);
        CadBuildProfile.EndLine(mark, line, Family, Height);
        if (cacheable && LineCache.Count < MaxCachedLines)
        {
            LineCache.TryAdd(key, result);
        }

        return result;
    }

    // Ograničen spremnik (broj unosa i duljina retka): najviše nekoliko tisuća različitih kombinacija, bez čišćenja jer se ne širi dalje.
    private const int MaxCachedLines = 4096;
    private const int MaxCachedLineLength = 512;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Line, string Family, double Height), (List<(List<CadPoint> Points, bool Closed)> Strokes, double Width)> LineCache = new();

    private (List<(List<CadPoint> Points, bool Closed)> Strokes, double Width) LineGeometryCore(string line)
    {
        var strokes = new List<(List<CadPoint>, bool)>();
        if (line.Length == 0 || !(Height > 0))
        {
            return (strokes, 0.0);
        }

        if (CadGlyphs.TryLayout(line, Family, Height, default, 0.0, 0.0, 1.0, out var layout, out var width))
        {
            foreach (var contour in layout)
            {
                var pts = new List<CadPoint>(contour.Count);
                foreach (var p in contour)
                {
                    var q = new CadPoint(p.X + (width / 2.0), p.Y + (Height / 2.0));
                    if (pts.Count == 0 || Math.Abs(q.X - pts[^1].X) > 1e-9 || Math.Abs(q.Y - pts[^1].Y) > 1e-9)
                    {
                        pts.Add(q);
                    }
                }

                if (pts.Count > 1 && Math.Abs(pts[0].X - pts[^1].X) <= 1e-9 && Math.Abs(pts[0].Y - pts[^1].Y) <= 1e-9)
                {
                    pts.RemoveAt(pts.Count - 1);
                }

                if (pts.Count >= 3)
                {
                    strokes.Add((pts, true));
                }
            }

            return (strokes, width);
        }

        var fallbackWidth = CadStrokeFont.Width(line, Height);
        foreach (var stroke in CadStrokeFont.Layout(line, Height, default, 0.0))
        {
            if (stroke.Count >= 2)
            {
                var moved = new List<CadPoint>(stroke.Count);
                moved.AddRange(stroke.Select(p => new CadPoint(p.X + (fallbackWidth / 2.0), p.Y + (Height / 2.0))));
                strokes.Add((moved, false));
            }
        }

        return (strokes, fallbackWidth);
    }

    private List<CadTextStroke> Build()
    {
        var result = new List<CadTextStroke>();
        if (!(Height > 0) || !double.IsFinite(Height))
        {
            return result;
        }

        var lines = Lines;
        var wf = WidthFactor > 0 ? WidthFactor : 1.0;
        var tan = Math.Tan(ObliqueDegrees * Math.PI / 180.0);
        var pitch = LinePitch * Height * (LineSpacing > 0 ? LineSpacing : 1.0);
        var blockHeight = ((lines.Count - 1) * pitch) + Height;
        var firstBaseline = Vertical switch
        {
            CadTextVertical.Bottom => (lines.Count - 1) * pitch,
            CadTextVertical.Middle => (blockHeight / 2.0) - Height,
            CadTextVertical.Top => -Height,
            _ => 0.0,
        };
        var rotation = RotationDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rotation);
        var sin = Math.Sin(rotation);

        for (var i = 0; i < lines.Count; i++)
        {
            var (strokes, width) = LineGeometry(lines[i]);
            var scaledWidth = width * wf;
            var dx = Horizontal switch
            {
                CadTextHorizontal.Center => -scaledWidth / 2.0,
                CadTextHorizontal.Right => -scaledWidth,
                _ => 0.0,
            };
            var dy = firstBaseline - (i * pitch);
            foreach (var (points, closed) in strokes)
            {
                var world = new List<CadPoint>(points.Count);
                foreach (var p in points)
                {
                    var lx = dx + (p.X * wf) + (tan * p.Y);
                    var ly = dy + p.Y;
                    world.Add(new CadPoint(Insertion.X + (lx * cos) - (ly * sin), Insertion.Y + (lx * sin) + (ly * cos)));
                }

                result.Add(new CadTextStroke(world, closed));
            }
        }

        return result;
    }
}
