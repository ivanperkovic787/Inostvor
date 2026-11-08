using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Šrafura u DXF-u: svaka linija je otvorena polilinija (točna geometrija za svaki CAD program), a prošireni podaci (XDATA, aplikacija
/// <c>INOSTVOR_HATCH</c>) nose oznaku skupa (ID, IDX, CNT), a prva linija i postavke te područja (<see cref="CadHatchCodec"/>). Pri čitanju se potpun
/// skup linija ponovno sastavlja u JEDAN blok šrafure; nepotpun ili neispravan skup ostaje kao obične polilinije uz upozorenje.
/// </summary>
internal static class CadHatchDxf
{
    internal const string AppName = "INOSTVOR_HATCH";

    /// <summary>Ponovno sastavljena šrafura i polilinija koja je predstavlja (prva linija).</summary>
    internal sealed record Group(CadBlock Block, Polyline2D First, IReadOnlyList<Polyline2D> Members);

    internal static XData Encode(CadBlock block, string id, int index, int count)
    {
        var xdata = new XData(new ApplicationRegistry(AppName));
        foreach (var record in CadHatchCodec.Records(block, id, index, count))
        {
            xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, record));
        }

        return xdata;
    }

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

            var fields = CadHatchCodec.ReadFields(xdata.XDataRecord.Select(r => r.Value).OfType<string>());
            if (!fields.TryGetValue("ID", out var id) || !CadHatchCodec.TryInt(fields, "IDX", out var index)
                || !CadHatchCodec.TryInt(fields, "CNT", out var count) || count <= 0)
            {
                problems.Add(([poly], "oznaka šrafure je oštećena"));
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
                problems.Add((polys, $"šrafura {id}: nepotpun skup linija ({members.Count} od {count})"));
                continue;
            }

            var ordered = members.OrderBy(m => m.Index).ToList();
            IReadOnlyList<IReadOnlyList<CadPoint>> strokes = [.. ordered.Select(m => (IReadOnlyList<CadPoint>)[.. m.Poly.Vertexes.Select(v => new CadPoint(v.Position.X, v.Position.Y))])];
            var layer = ordered[0].Poly.Layer?.Name ?? CadDocument.DefaultLayerName;
            // Postavke su u prvoj liniji, a dijelovi područja (RG...) raspoređeni po svim linijama.
            var merged = new Dictionary<string, string>(ordered[0].Fields, StringComparer.Ordinal);
            foreach (var member in ordered.Skip(1))
            {
                foreach (var (key, value) in member.Fields.Where(kv => kv.Key.StartsWith("RG", StringComparison.Ordinal)))
                {
                    merged[key] = value;
                }
            }

            var definition = CadHatchCodec.Parse(merged);
            groups.Add(new Group(new CadBlock(0, layer, CadBlockKind.Hatch, strokes, definition), ordered[0].Poly, [.. ordered.Select(m => m.Poly)]));
        }

        return groups;
    }
}
