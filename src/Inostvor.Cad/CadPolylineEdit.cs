namespace Inostvor.Cad;

/// <summary>
/// Čiste operacije uređivanja polilinije za PEDIT: smjer (Reverse), zatvaranje/otvaranje, širina, pomak/umetanje/brisanje vrha te
/// pretvorba dužine i luka u polilineju. Entiteti su nepromjenjivi: svaka operacija vraća NOVU polilineju (isti Id, sloj, boja, tip
/// i debljina linije) ili <c>null</c> s razlogom, a izvornik se nikad ne mijenja. Model je isti kao kod PLINE W/H: svaki segment ima
/// bulge i početnu/završnu širinu vrha na kojem počinje; kod zatvorene polilinije zadnji vrh nosi podatke zatvarajućeg segmenta.
/// </summary>
public static class CadPolylineEdit
{
    private const double Eps = 1e-9;
    private const double Tau = 2 * Math.PI;

    /// <summary>Broj segmenata polilinije (zatvorena ima jedan više od otvorene s istim brojem vrhova).</summary>
    public static int SegmentCount(CadPolyline polyline)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        return polyline.Vertices.Count < 2 ? 0 : (polyline.Closed ? polyline.Vertices.Count : polyline.Vertices.Count - 1);
    }

    /// <summary>
    /// Obrće smjer: redoslijed vrhova se okreće, a svaki segment zadržava oblik. Luk ostaje luk (bulge mijenja predznak), a početna i
    /// završna širina segmenta zamjenjuju mjesta. Zatvorena polilinija zadržava prvi vrh kao početni; otvorena ima zadnji vrh bez
    /// podataka segmenta.
    /// </summary>
    public static CadPolyline Reverse(CadPolyline polyline)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        return polyline.Vertices.Count < 2 ? polyline : Rebuild(polyline, ReverseVertices(polyline.Vertices, polyline.Closed), polyline.Closed);
    }

    /// <summary>
    /// Zatvara otvorenu polilineju ravnim segmentom od zadnjeg prema prvom vrhu. Ako zadnji vrh već leži na prvom, duplikat se uklanja
    /// i zatvara postojeći zadnji segment (luk ostaje luk). Zatvarajući segment dobiva širinu kraja prethodnog segmenta (neprekinuta
    /// širina), osim ako zadnji vrh već nosi vlastite podatke. Susjedni segmenti se ne mijenjaju.
    /// </summary>
    public static CadPolyline? TryClose(CadPolyline polyline, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        reason = null;
        var v = polyline.Vertices;
        if (polyline.Closed)
        {
            reason = "Polilinija je već zatvorena.";
            return null;
        }

        if (v.Count < 3)
        {
            reason = "Za zatvaranje su potrebna barem 3 vrha.";
            return null;
        }

        var list = v.ToList();
        var last = list[^1];
        if (Math.Abs(last.X - list[0].X) <= Eps && Math.Abs(last.Y - list[0].Y) <= Eps)
        {
            if (list.Count < 4)
            {
                reason = "Za zatvaranje su potrebna barem 3 različita vrha.";
                return null;
            }

            list.RemoveAt(list.Count - 1); // zadnji segment već završava u prvom vrhu: samo ga zatvori
            return Rebuild(polyline, list, closed: true);
        }

        if (last.StartWidth <= Eps && last.EndWidth <= Eps && Math.Abs(last.Bulge) <= Eps)
        {
            var w = Math.Max(list[^2].EndWidth, 0);
            list[^1] = last with { StartWidth = w, EndWidth = w };
        }

        return Rebuild(polyline, list, closed: true);
    }

    /// <summary>Otvara zatvorenu polilineju: briše zatvarajući segment, svi ostali segmenti (bulge, širine) ostaju.</summary>
    public static CadPolyline? TryOpen(CadPolyline polyline, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        reason = null;
        if (!polyline.Closed)
        {
            reason = "Polilinija je već otvorena.";
            return null;
        }

        var list = polyline.Vertices.ToList();
        if (list.Count > 0)
        {
            list[^1] = new CadVertex(list[^1].X, list[^1].Y, 0, 0, 0); // podaci zatvarajućeg segmenta više ne postoje
        }

        return Rebuild(polyline, list, closed: false);
    }

    /// <summary>Postavlja početnu i završnu širinu SVIH segmenata (kao PLINE W/H). Širina 0 uklanja širinu.</summary>
    public static CadPolyline? TrySetWidth(CadPolyline polyline, double start, double end, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        if (!ValidWidth(start) || !ValidWidth(end))
        {
            reason = "Širina mora biti broj veći ili jednak 0.";
            return null;
        }

        reason = null;
        var list = polyline.Vertices.ToList();
        var count = SegmentCount(polyline);
        for (var i = 0; i < count; i++)
        {
            list[i] = list[i] with { StartWidth = start, EndWidth = end };
        }

        return Rebuild(polyline, list, polyline.Closed);
    }

    /// <summary>Postavlja širinu jednog segmenta (onog koji počinje na vrhu <paramref name="vertex"/>).</summary>
    public static CadPolyline? TrySetSegmentWidth(CadPolyline polyline, int vertex, double start, double end, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        if (!ValidWidth(start) || !ValidWidth(end))
        {
            reason = "Širina mora biti broj veći ili jednak 0.";
            return null;
        }

        if (vertex < 0 || vertex >= SegmentCount(polyline))
        {
            reason = "Iz ovog vrha ne počinje nijedan segment.";
            return null;
        }

        reason = null;
        var list = polyline.Vertices.ToList();
        list[vertex] = list[vertex] with { StartWidth = start, EndWidth = end };
        return Rebuild(polyline, list, polyline.Closed);
    }

    /// <summary>Pomiče vrh na novu točku. Bulge i širine segmenata ostaju (luk se oblikom prilagođava novoj tetivi, kut luka ostaje).</summary>
    public static CadPolyline? TryMoveVertex(CadPolyline polyline, int index, CadPoint to, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        if (index < 0 || index >= polyline.Vertices.Count)
        {
            reason = "Vrh ne postoji.";
            return null;
        }

        if (!double.IsFinite(to.X) || !double.IsFinite(to.Y))
        {
            reason = "Točka nije valjana.";
            return null;
        }

        reason = null;
        var list = polyline.Vertices.ToList();
        list[index] = list[index] with { X = to.X, Y = to.Y };
        return Rebuild(polyline, list, polyline.Closed);
    }

    /// <summary>
    /// Umeće vrh u segment koji počinje na vrhu <paramref name="segment"/>. Ravan segment: vrh ide točno u zadanu točku, a širina se
    /// linearno dijeli. Lučni segment: točka se projicira na luk i luk se dijeli na dva luka ISTE kružnice (bulge se preračunava,
    /// geometrija ostaje ista); točka mora biti unutar raspona luka. Na zadnjem vrhu otvorene polilinije dodaje se novi ravni segment.
    /// </summary>
    public static CadPolyline? TryInsertVertex(CadPolyline polyline, int segment, CadPoint at, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        reason = null;
        var v = polyline.Vertices;
        var n = v.Count;
        if (!double.IsFinite(at.X) || !double.IsFinite(at.Y))
        {
            reason = "Točka nije valjana.";
            return null;
        }

        if (segment < 0 || segment >= n)
        {
            reason = "Vrh ne postoji.";
            return null;
        }

        var list = v.ToList();
        if (!polyline.Closed && segment == n - 1)
        {
            var width = n >= 2 ? Math.Max(v[n - 2].EndWidth, 0) : 0;
            list[n - 1] = list[n - 1] with { Bulge = 0, StartWidth = width, EndWidth = width };
            list.Add(new CadVertex(at.X, at.Y, 0, 0, 0));
            return Rebuild(polyline, list, closed: false);
        }

        var v1 = v[segment];
        var v2 = v[(segment + 1) % n];
        var a = new CadPoint(v1.X, v1.Y);
        var b = new CadPoint(v2.X, v2.Y);
        var sw = Math.Max(v1.StartWidth, 0);
        var ew = Math.Max(v1.EndWidth, 0);
        CadVertex first;
        CadVertex inserted;
        if (Math.Abs(v1.Bulge) <= 1e-12 || !CadArcMath.TryBulgeArc(a, b, v1.Bulge, out var cx, out var cy, out var r, out var start, out var sweep))
        {
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len2 = (dx * dx) + (dy * dy);
            var t = len2 <= 0 ? 0.5 : Math.Clamp((((at.X - a.X) * dx) + ((at.Y - a.Y) * dy)) / len2, 0, 1);
            var w = sw + ((ew - sw) * t);
            first = v1 with { Bulge = 0, StartWidth = sw, EndWidth = w };
            inserted = new CadVertex(at.X, at.Y, 0, w, ew);
        }
        else
        {
            var angle = Math.Atan2(at.Y - cy, at.X - cx);
            var d = Normalize(angle - start);
            if (d > sweep + Eps)
            {
                reason = "Točka umetanja mora biti na strani luka (unutar njegovog raspona).";
                return null;
            }

            var frac = Math.Clamp(d / sweep, 0, 1);
            var t = v1.Bulge > 0 ? frac : 1 - frac;
            if (t < 1e-6 || t > 1 - 1e-6)
            {
                reason = "Točka umetanja se poklapa s postojećim vrhom.";
                return null;
            }

            var sign = v1.Bulge > 0 ? 1.0 : -1.0;
            var theta1 = sweep * t;
            var theta2 = sweep - theta1;
            var w = sw + ((ew - sw) * t);
            first = v1 with { Bulge = sign * Math.Tan(theta1 / 4), StartWidth = sw, EndWidth = w };
            inserted = new CadVertex(cx + (r * Math.Cos(angle)), cy + (r * Math.Sin(angle)), sign * Math.Tan(theta2 / 4), w, ew);
        }

        list[segment] = first;
        list.Insert(segment + 1, inserted);
        return Rebuild(polyline, list, polyline.Closed);
    }

    /// <summary>
    /// Briše vrh. Dva susjedna segmenta zamjenjuje jedan RAVAN segment (bulge 0) od prethodnog do sljedećeg vrha, sa širinom početka
    /// prvog i kraja drugog segmenta. Brisanje krajnjeg vrha otvorene polilinije skraćuje je za jedan segment. Najmanje 2 vrha
    /// (otvorena) odnosno 3 (zatvorena) moraju ostati.
    /// </summary>
    public static CadPolyline? TryDeleteVertex(CadPolyline polyline, int index, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        reason = null;
        var v = polyline.Vertices;
        var n = v.Count;
        if (index < 0 || index >= n)
        {
            reason = "Vrh ne postoji.";
            return null;
        }

        if (n - 1 < (polyline.Closed ? 3 : 2))
        {
            reason = polyline.Closed ? "Zatvorena polilinija mora zadržati barem 3 vrha." : "Polilinija mora zadržati barem 2 vrha.";
            return null;
        }

        var list = v.ToList();
        if (!polyline.Closed && index == 0)
        {
            list.RemoveAt(0);
        }
        else if (!polyline.Closed && index == n - 1)
        {
            list.RemoveAt(n - 1);
            list[^1] = new CadVertex(list[^1].X, list[^1].Y, 0, 0, 0);
        }
        else
        {
            var prev = (index - 1 + n) % n;
            var removed = v[index];
            list[prev] = list[prev] with { Bulge = 0, EndWidth = removed.EndWidth };
            list.RemoveAt(index);
        }

        return Rebuild(polyline, list, polyline.Closed);
    }

    /// <summary>Indeks vrha najbližeg zadanoj točki (−1 kad polilinija nema vrhova).</summary>
    public static int NearestVertex(CadPolyline polyline, CadPoint point)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var best = -1;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < polyline.Vertices.Count; i++)
        {
            var dx = polyline.Vertices[i].X - point.X;
            var dy = polyline.Vertices[i].Y - point.Y;
            var d = (dx * dx) + (dy * dy);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }

        return best;
    }

    /// <summary>Pretvara dužinu ili luk u polilineju (isti Id, sloj i svojstva); polilinija se vraća kakva jest. Ostalo nije podržano.</summary>
    public static CadPolyline? TryFromEntity(CadEntity entity, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(entity);
        reason = null;
        switch (entity)
        {
            case CadPolyline polyline:
                return polyline;
            case CadLine line:
                return CadEntityStyle.CopyFrom(
                    new CadPolyline(line.Id, line.Layer, [new CadVertex(line.Start.X, line.Start.Y, 0), new CadVertex(line.End.X, line.End.Y, 0)], false), line);
            case CadArc arc:
                if (!TryArcVertices(arc, out var vertices))
                {
                    reason = "Puni krug se ne može pretvoriti u polilineju.";
                    return null;
                }

                return CadEntityStyle.CopyFrom(new CadPolyline(arc.Id, arc.Layer, vertices, false), arc);
            default:
                reason = entity.TypeName + " se ne može pretvoriti u polilineju.";
                return null;
        }
    }

    /// <summary>Vrhovi luka kao jedan lučni segment (bulge = tan(kut/4)); <c>false</c> za (gotovo) puni krug ili neispravan polumjer.</summary>
    internal static bool TryArcVertices(CadArc arc, out CadVertex[] vertices)
    {
        vertices = [];
        var sweep = arc.SweepRadians;
        if (!double.IsFinite(arc.Radius) || arc.Radius <= 0 || sweep >= Tau - 1e-3 || sweep <= 1e-9)
        {
            return false;
        }

        var a1 = arc.StartAngle * Math.PI / 180.0;
        var a2 = a1 + sweep;
        vertices =
        [
            new CadVertex(arc.Center.X + (arc.Radius * Math.Cos(a1)), arc.Center.Y + (arc.Radius * Math.Sin(a1)), Math.Tan(sweep / 4)),
            new CadVertex(arc.Center.X + (arc.Radius * Math.Cos(a2)), arc.Center.Y + (arc.Radius * Math.Sin(a2)), 0),
        ];
        return true;
    }

    /// <summary>Obrnuti redoslijed vrhova (vidi <see cref="Reverse"/>); otvoreni popis završava vrhom bez podataka segmenta.</summary>
    internal static CadVertex[] ReverseVertices(IReadOnlyList<CadVertex> v, bool closed)
    {
        var n = v.Count;
        var result = new CadVertex[n];
        for (var j = 0; j < n; j++)
        {
            var k = closed ? (n - j) % n : n - 1 - j;
            var pos = v[k];
            if (closed || k > 0)
            {
                var prev = v[(k - 1 + n) % n];
                result[j] = new CadVertex(pos.X, pos.Y, prev.Bulge == 0 ? 0 : -prev.Bulge, prev.EndWidth, prev.StartWidth);
            }
            else
            {
                result[j] = new CadVertex(pos.X, pos.Y, 0, 0, 0);
            }
        }

        return result;
    }

    /// <summary>Širina u točki segmenta na udjelu <paramref name="u"/> (duljine, a kod luka kuta); izvan [0,1] vraća krajnju vrijednost.</summary>
    internal static double LerpWidth(double start, double end, double u)
    {
        var a = Math.Max(start, 0);
        var b = Math.Max(end, 0);
        return u <= 0 ? a : u >= 1 ? b : a + ((b - a) * u);
    }

    /// <summary>
    /// Širine novog kraja segmenta koji se PRODUŽUJE faktorom <paramref name="factor"/> (nova/stara duljina, a kod luka kuta; ≥ 1):
    /// nagib suženja se nastavlja linearno, a širina se nikad ne spušta ispod 0. Za produženje na kraju mijenja se završna, na početku početna širina.
    /// </summary>
    internal static (double Start, double End) ExtendedWidths(CadVertex segment, double factor, bool atEnd)
    {
        var sw = Math.Max(segment.StartWidth, 0);
        var ew = Math.Max(segment.EndWidth, 0);
        return atEnd
            ? (sw, Math.Max(0, sw + ((ew - sw) * factor)))
            : (Math.Max(0, sw - ((ew - sw) * (factor - 1))), ew);
    }

    /// <summary>
    /// Dodjeljuje širine dijelu polilinije <paramref name="piece"/> nastalom izrezom izvornika od parametra <paramref name="t0"/> do
    /// <paramref name="t1"/> (cijeli broj k = vrh k, razlomak = udio segmenta; zatvorena polilinija smije prijeći vrh 0): rubni segmenti
    /// dobivaju širinu interpoliranu na mjestu reza, unutarnji svoju. Izvornik bez širine vraća dio nepromijenjen. <c>null</c> kad
    /// broj vrhova dijela ne odgovara rasponu (širina se ne smije tiho izgubiti).
    /// </summary>
    internal static CadPolyline? WithRangeWidths(CadPolyline piece, CadPolyline source, double t0, double t1)
    {
        if (!CadPolylineWidth.HasWidth(source))
        {
            return piece;
        }

        var m = SegmentCount(source);
        var i0 = (int)Math.Floor(t0 + 1e-12);
        var i1 = Math.Max(i0, (int)Math.Ceiling(t1 - 1e-12) - 1);
        var count = i1 - i0 + 1;
        if (m == 0 || piece.Vertices.Count != count + 1)
        {
            return null;
        }

        var list = piece.Vertices.ToList();
        for (var k = 0; k < count; k++)
        {
            var v = source.Vertices[(i0 + k) % m];
            var u0 = k == 0 ? t0 - i0 : 0;
            var u1 = k == count - 1 ? t1 - i1 : 1;
            list[k] = list[k] with { StartWidth = LerpWidth(v.StartWidth, v.EndWidth, u0), EndWidth = LerpWidth(v.StartWidth, v.EndWidth, u1) };
        }

        return CadEntityStyle.CopyFrom(new CadPolyline(piece.Id, piece.Layer, list, false), piece);
    }

    private static CadPolyline Rebuild(CadPolyline source, IReadOnlyList<CadVertex> vertices, bool closed)
        => CadEntityStyle.CopyFrom(new CadPolyline(source.Id, source.Layer, vertices, closed), source);

    private static bool ValidWidth(double width) => double.IsFinite(width) && width >= 0;

    private static double Normalize(double angle)
    {
        var a = angle % Tau;
        return a < 0 ? a + Tau : a;
    }
}
