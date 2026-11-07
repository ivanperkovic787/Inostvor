namespace Inostvor.Cad;

/// <summary>Raspored Vector Texta: ravna linija, tekst u okviru (Bounding Box) ili tekst na krivulji.</summary>
public enum CadVectorTextMode
{
    Straight = 0,
    Box = 1,
    Curve = 2,
}

/// <summary>Margina teksta u okviru: None = tekst do ruba, Normal = 80% okvira, Wide = 60% okvira.</summary>
public enum CadBoxMargin
{
    None = 0,
    Normal = 1,
    Wide = 2,
}

/// <summary>Okomito popunjavanje okvira kad širina ograničava tekst: bez, povećaj razmak redaka ili rastegni znakove po visini.</summary>
public enum CadBoxVerticalStretch
{
    None = 0,
    LineSpace = 1,
    Characters = 2,
}

/// <summary>Vodoravno popunjavanje okvira kad visina ograničava tekst: bez, razmaci između riječi, razmak između slova (kerning) ili širina znakova.</summary>
public enum CadBoxHorizontalStretch
{
    None = 0,
    WordSpace = 1,
    Kerning = 2,
    CharSize = 3,
}

/// <summary>
/// Sve što je potrebno da se Vector Text ponovno izgradi (uređivanje teksta, fonta, visine...). Zadaje se u LOKALNOM okviru objekta:
/// ravna linija počinje u (0, 0) bez zakreta, okvir ima donji lijevi kut u (0, 0) i širinu/visinu, a krivulja je <see cref="Curve"/> kakva je bila
/// pri stvaranju. Pomak, zakret, mjerilo i zrcaljenje objekta mijenjaju samo okvir (<see cref="CadVectorTextObject.Origin"/> i osi), pa ostaje uređiv.
/// </summary>
public sealed record CadVectorTextSpec(
    string Text,
    string Family,
    double Height,
    double SpacingFactor,
    CadVectorTextMode Mode,
    CadTextAlignment Alignment,
    double BoxWidth = 0,
    double BoxHeight = 0,
    bool Stretch = false,
    CadEntity? Curve = null,
    CadTextPlacement Placement = CadTextPlacement.Above,
    double Offset = 0,
    bool OtherSide = false,
    bool AlignToCurve = true,
    CadBoxMargin Margin = CadBoxMargin.None,
    CadBoxVerticalStretch VerticalStretch = CadBoxVerticalStretch.None,
    CadBoxHorizontalStretch HorizontalStretch = CadBoxHorizontalStretch.None);

/// <summary>
/// Vector Text kao JEDAN objekt: zatvorene konture slova za rez (bez ispune) uz parametre iz kojih su nastale. Odabire se, miče, kopira,
/// zakreće, zrcali i briše kao cjelina; EXPLODE ga razbija u zatvorene polilinije (slova ostaju zatvorene konture), a svaki sljedeći EXPLODE
/// već postojeće polilinije u dužine i lukove. Konture su u svjetskim koordinatama; <see cref="Origin"/>, <see cref="AxisX"/> i <see cref="AxisY"/> su okvir
/// koji lokalne koordinate parametara preslikava u svijet (općenita afina preslikavanja, uključujući zrcaljenje).
/// </summary>
public sealed record CadVectorTextObject(
    int Id,
    string Layer,
    CadVectorTextSpec Spec,
    CadPoint Origin,
    CadPoint AxisX,
    CadPoint AxisY,
    IReadOnlyList<IReadOnlyList<CadPoint>> Contours,
    bool OpenStrokes = false) : CadEntity(Id, Layer)
{
    public override string TypeName => "VTEXT";

    /// <summary>
    /// Parametri se mogu zapisati u datoteku bez gubitka: tekst nije na krivulji, ili je krivulja dužina, kružnica, luk ili polilinija.
    /// Inače se tekst sprema samo kao konture (izvoz to prijavljuje unaprijed).
    /// </summary>
    public bool HasStorableCurve => Spec.Curve is null or CadLine or CadCircle or CadArc or CadPolyline or CadSpline;

    /// <summary>Jednolinijski font: konture su otvoreni potezi (jedna crta po slovu), ne zatvoreni obrisi (rezanje po sredini linije).</summary>
    public bool IsSingleLine => OpenStrokes;

    /// <summary>Najmanji broj točaka konture koja se zapisuje i crta: obris 3, potez 2.</summary>
    public int MinContourPoints => IsSingleLine ? 2 : 3;

    /// <summary>Konture se zatvaraju (obrisi slova); potezi Single Line fonta ostaju otvoreni.</summary>
    public bool ContoursClosed => !IsSingleLine;

    /// <summary>Lokalna točka u svjetske koordinate.</summary>
    public CadPoint ToWorld(CadPoint local)
        => new(Origin.X + (local.X * AxisX.X) + (local.Y * AxisY.X), Origin.Y + (local.X * AxisX.Y) + (local.Y * AxisY.Y));

    public override CadBounds Bounds
    {
        get
        {
            var any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (var contour in Contours)
            {
                foreach (var p in contour)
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

            return new CadBounds(minX, minY, maxX, maxY);
        }
    }

    public override double DistanceTo(CadPoint point)
    {
        var best = double.PositiveInfinity;
        foreach (var contour in Contours)
        {
            for (var i = 1; i < contour.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(contour[i - 1], contour[i], point));
            }

            if (contour.Count > 2 && ContoursClosed)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(contour[^1], contour[0], point));
            }
        }

        return best;
    }

    /// <summary>Kopija preslikana afinim preslikavanjem (pomak, zakret, mjerilo, zrcaljenje); parametri ostaju, mijenja se samo okvir.</summary>
    public CadVectorTextObject Map(Func<CadPoint, CadPoint> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        var o = transform(Origin);
        var x = transform(new CadPoint(Origin.X + AxisX.X, Origin.Y + AxisX.Y));
        var y = transform(new CadPoint(Origin.X + AxisY.X, Origin.Y + AxisY.Y));
        return this with
        {
            Origin = o,
            AxisX = new CadPoint(x.X - o.X, x.Y - o.Y),
            AxisY = new CadPoint(y.X - o.X, y.Y - o.Y),
            Contours = [.. Contours.Select(c => (IReadOnlyList<CadPoint>)[.. c.Select(transform)])],
        };
    }

    /// <summary>
    /// Konture za zadane parametre u lokalnom okviru (bez okvira objekta). Neuspjeh (npr. znak kojeg font nema, tekst dulji od krivulje) vraća
    /// <see cref="CadVectorTextResult.Failure"/> s razlogom.
    /// </summary>
    public static CadVectorTextResult GenerateLocal(ICadGlyphSource source, CadVectorTextSpec spec)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(spec);
        var style = new CadVectorTextStyle(spec.Family, spec.Height, spec.SpacingFactor);
        switch (spec.Mode)
        {
            case CadVectorTextMode.Box:
                return CadVectorText.InBox(source, spec.Text, style, new CadPoint(0, 0), spec.BoxWidth, spec.BoxHeight, spec.Alignment, spec.Stretch, spec.Margin, spec.VerticalStretch, spec.HorizontalStretch);
            case CadVectorTextMode.Curve:
                if (spec.Curve is null || !CadCurvePath.TryCreate(spec.Curve, out var path) || path is null)
                {
                    return CadVectorTextResult.Fail("Krivulja teksta nije valjana.");
                }

                return CadVectorText.OnCurve(source, spec.Text, style, path, spec.Placement, spec.Alignment, spec.Offset, spec.OtherSide, spec.AlignToCurve);
            default:
                return CadVectorText.Straight(source, spec.Text, style, new CadPoint(0, 0), spec.Alignment, 0);
        }
    }

    /// <summary>Novi objekt: konture se generiraju lokalno i smještaju okvirom. <c>null</c> uz razlog u <paramref name="failure"/> ako generiranje ne uspije.</summary>
    public static CadVectorTextObject? Create(
        ICadGlyphSource source, CadVectorTextSpec spec, string layer, CadPoint origin, CadPoint axisX, CadPoint axisY, out string? failure)
    {
        var local = GenerateLocal(source, spec);
        if (!local.Success)
        {
            failure = local.Failure;
            return null;
        }

        var shell = new CadVectorTextObject(0, layer, spec, origin, axisX, axisY, [], source.IsSingleLine(spec.Family));
        var contours = Close(local.Contours.Select(c => (IReadOnlyList<CadPoint>)[.. c.Select(shell.ToWorld)]), shell.IsSingleLine);
        if (contours.Count == 0)
        {
            failure = "Tekst nema vidljivih kontura.";
            return null;
        }

        failure = null;
        return shell with { Contours = contours };
    }

    /// <summary>Ponovno gradi konture iz novih parametara, uz isti okvir, id, sloj i stil. <c>null</c> uz razlog ako ne uspije.</summary>
    public CadVectorTextObject? Regenerate(ICadGlyphSource source, CadVectorTextSpec spec, out string? failure)
    {
        var created = Create(source, spec, Layer, Origin, AxisX, AxisY, out failure);
        return created is null ? null : created with { Id = Id, Color = Color, Linetype = Linetype, LinetypeScale = LinetypeScale, Lineweight = Lineweight };
    }

    /// <summary>
    /// Kao <see cref="Regenerate"/>, ali pri promjeni načina (npr. ravan tekst postaje tekst na krivulji i obrnuto) okvir se prilagođava:
    /// tekst na krivulji se računa izravno u svjetskim koordinatama (okvir je jedinični u ishodištu), pa stari pomak ravnog teksta ne smije ostati.
    /// Pri povratku s krivulje na ravan tekst ili okvir polazi se od donjeg lijevog kuta dosadašnjih kontura.
    /// </summary>
    public CadVectorTextObject? RegenerateWithMode(ICadGlyphSource source, CadVectorTextSpec spec, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var wasCurve = Spec.Mode == CadVectorTextMode.Curve;
        var isCurve = spec.Mode == CadVectorTextMode.Curve;
        if (wasCurve == isCurve && !isCurve)
        {
            // Tekst na krivulji se uvijek gradi iznova u svjetskim koordinatama (nova krivulja ili već pomaknut okvir ne smiju ostaviti tekst "nigdje").
            return Regenerate(source, spec, out failure);
        }

        var origin = isCurve ? new CadPoint(0, 0) : new CadPoint(Bounds.MinX, Bounds.MinY);
        var created = Create(source, spec, Layer, origin, new CadPoint(1, 0), new CadPoint(0, 1), out failure);
        return created is null ? null : created with { Id = Id, Color = Color, Linetype = Linetype, LinetypeScale = LinetypeScale, Lineweight = Lineweight };
    }

    /// <summary>
    /// Razbijanje (EXPLODE): svaka kontura postaje zatvorena polilinija na zadanom sloju, bez ponovljene zadnje točke. Id je 0 (dodjeljuje ga dokument).
    /// </summary>
    public IReadOnlyList<CadEntity> ToPolylines(string layer)
    {
        var result = new List<CadEntity>(Contours.Count);
        foreach (var contour in Contours)
        {
            if (contour.Count >= MinContourPoints)
            {
                result.Add(new CadPolyline(0, layer, [.. contour.Select(p => new CadVertex(p.X, p.Y, 0.0))], ContoursClosed));
            }
        }

        return result;
    }

    private static List<IReadOnlyList<CadPoint>> Close(IEnumerable<IReadOnlyList<CadPoint>> contours, bool singleLine)
    {
        // Kao u CadBlock.ToLines: bez uzastopnih duplikata i bez ponovljene prve točke na kraju; manje od 3 točke nije kontura.
        var result = new List<IReadOnlyList<CadPoint>>();
        foreach (var contour in contours)
        {
            var points = new List<CadPoint>(contour.Count);
            foreach (var p in contour)
            {
                if (points.Count == 0 || Math.Abs(p.X - points[^1].X) > 1e-9 || Math.Abs(p.Y - points[^1].Y) > 1e-9)
                {
                    points.Add(p);
                }
            }

            // Potez Single Line fonta ostaje otvoren (zadnja točka može ležati na prvoj, npr. slovo O).
            if (!singleLine && points.Count > 1 && Math.Abs(points[0].X - points[^1].X) <= 1e-9 && Math.Abs(points[0].Y - points[^1].Y) <= 1e-9)
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count >= (singleLine ? 2 : 3))
            {
                result.Add(points);
            }
        }

        return result;
    }
}
