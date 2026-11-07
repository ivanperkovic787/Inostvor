using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Vector Text u DXF-u: svaka kontura je zatvorena polilinija (točna geometrija za svaki CAD program), a prošireni podaci (XDATA, aplikacija
/// <c>INOSTVOR_VTEXT</c>) nose oznaku skupa (ID, IDX, CNT), a prva kontura i sve parametre iz kojih se tekst ponovno gradi (zapis:
/// <see cref="CadVectorTextCodec"/>). Pri čitanju se potpun skup kontura ponovno sastavlja u JEDAN Vector Text; nepotpun ili neispravan skup ostaje
/// kao obične polilinije uz upozorenje. Tekst na krivulji čija krivulja nije dužina, kružnica, luk ili polilinija ne može se zapisati bez gubitka pa se
/// prijavljuje prije izvoza (<see cref="CanStore"/>).
/// </summary>
internal static class CadVectorTextDxf
{
    internal const string AppName = "INOSTVOR_VTEXT";

    /// <summary>Ponovno sastavljen Vector Text i polilinija koja ga predstavlja (prva kontura).</summary>
    internal sealed record Group(CadVectorTextObject Text, Polyline2D First, IReadOnlyList<Polyline2D> Members);

    /// <summary>Parametri se mogu zapisati bez gubitka (krivulja je nepostojeća ili jednostavnog tipa).</summary>
    internal static bool CanStore(CadVectorTextObject text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.HasStorableCurve;
    }

    internal static XData Encode(CadVectorTextObject text, string id, int index, int count)
    {
        var xdata = new XData(new ApplicationRegistry(AppName));
        foreach (var record in CadVectorTextCodec.Records(text, id, index, count))
        {
            xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, record));
        }

        return xdata;
    }

    /// <summary>
    /// Potpuni skupovi kontura s oznakama Vector Texta kao jedan objekt po skupu. Nepotpuni ili neispravni skupovi se NE sastavljaju (ostaju
    /// obične polilinije), a razlog je u <paramref name="problems"/>.
    /// </summary>
    internal static List<Group> Scan(IEnumerable<Polyline2D> polylines, out List<(IReadOnlyList<Polyline2D> Members, string Reason)> problems)
    {
        ArgumentNullException.ThrowIfNull(polylines);
        problems = [];
        var byId = new Dictionary<string, List<(Polyline2D Poly, int Index, int Count, Dictionary<string, string> Fields)>>(StringComparer.Ordinal);
        foreach (var poly in polylines)
        {
            if (!poly.XData.TryGetValue(AppName, out var xdata))
            {
                continue;
            }

            var fields = CadVectorTextCodec.ReadFields(xdata.XDataRecord.Select(r => r.Value).OfType<string>());
            if (!fields.TryGetValue("ID", out var id) || !CadVectorTextCodec.TryInt(fields, "IDX", out var index)
                || !CadVectorTextCodec.TryInt(fields, "CNT", out var count) || count <= 0)
            {
                problems.Add(([poly], "oznaka Vector Texta je oštećena"));
                continue;
            }

            if (!byId.TryGetValue(id, out var list))
            {
                byId[id] = list = [];
            }

            list.Add((poly, index, count, fields));
        }

        var groups = new List<Group>();
        foreach (var (id, members) in byId)
        {
            var polys = members.Select(m => m.Poly).ToList();
            var count = members[0].Count;
            var indexes = members.Select(m => m.Index).Order().ToList();
            if (members.Any(m => m.Count != count) || members.Count != count || !indexes.SequenceEqual(Enumerable.Range(0, count)))
            {
                problems.Add((polys, $"Vector Text {id}: nepotpun skup kontura ({members.Count} od {count})"));
                continue;
            }

            var ordered = members.OrderBy(m => m.Index).ToList();
            var first = ordered[0];
            var spec = CadVectorTextCodec.ParseSpec(first.Fields, out var origin, out var axisX, out var axisY);
            if (spec is null)
            {
                problems.Add((polys, $"Vector Text {id}: parametri nisu valjani"));
                continue;
            }

            // Obrisi slova moraju biti zatvoreni; potezi Single Line fonta moraju ostati otvoreni.
            var openStrokes = first.Fields.TryGetValue("OP", out var op) && op == "1";
            var wantClosed = !openStrokes;
            if (members.Any(m => m.Poly.IsClosed != wantClosed))
            {
                problems.Add((polys, $"Vector Text {id}: kontura više nije " + (wantClosed ? "zatvorena" : "otvoren potez")));
                continue;
            }

            IReadOnlyList<IReadOnlyList<CadPoint>> contours = [.. ordered.Select(m => (IReadOnlyList<CadPoint>)[.. m.Poly.Vertexes.Select(v => new CadPoint(v.Position.X, v.Position.Y))])];
            var layer = first.Poly.Layer?.Name ?? CadDocument.DefaultLayerName;
            groups.Add(new Group(new CadVectorTextObject(0, layer, spec, origin, axisX, axisY, contours, openStrokes), first.Poly, [.. ordered.Select(m => m.Poly)]));
        }

        return groups;
    }
}
