using System.Globalization;
using ACadSharp.Entities;
using ACadSharp.Tables;
using Acs = ACadSharp;

namespace Inostvor.Cad.Dwg;

/// <summary>
/// Potpisi sadržaja za provjeru zapisanog DWG-a: OČEKIVANI izravno iz CAD modela, STVARNI iz ponovno pročitanog DWG-a. Razlika u bilo čemu
/// (broj entiteta, geometrija, bulge/širine, slojevi, boja, tip linije, debljina, jedinice) znači da zapis nije vjeran i spremanje se odbija.
/// </summary>
internal static class DwgSignature
{
    private const double Quantum = 1e-9;

    public static List<string> Expected(CadDocument src)
    {
        var list = new List<string>();
        foreach (var e in src.Entities)
        {
            var style = Style(
                e.Layer, e.Color, DwgDocumentMapper.IsByLayer(e.Linetype) ? "BYLAYER" : LinetypeName(e.Linetype), e.Lineweight, e.LinetypeScale);
            switch (e)
            {
                case CadLine x:
                    list.Add($"{style} LINE ({F(x.Start.X)},{F(x.Start.Y)})->({F(x.End.X)},{F(x.End.Y)})");
                    break;
                case CadArc x:
                    list.Add($"{style} ARC ({F(x.Center.X)},{F(x.Center.Y)}) r={F(x.Radius)} a={F(x.StartAngle * Math.PI / 180.0)}..{F(x.EndAngle * Math.PI / 180.0)}");
                    break;
                case CadCircle x:
                    list.Add($"{style} CIRCLE ({F(x.Center.X)},{F(x.Center.Y)}) r={F(x.Radius)}");
                    break;
                case CadPointMark x:
                    list.Add($"{style} POINT ({F(x.Position.X)},{F(x.Position.Y)})");
                    break;
                case CadEllipse x:
                    list.Add($"{style} ELLIPSE ({F(x.Center.X)},{F(x.Center.Y)}) maj=({F(x.MajorAxisEnd.X)},{F(x.MajorAxisEnd.Y)}) r={F(x.Ratio)} t={F(x.IsFull ? 0 : x.StartParameter)}..{F(x.IsFull ? 2 * Math.PI : x.EndParameter)}");
                    break;
                case CadPolyline x:
                    list.Add($"{style} LWPOLY closed={x.Closed} " + string.Join(";", x.Vertices.Select(v => $"{F(v.X)},{F(v.Y)},b{F(v.Bulge)},w{F(v.StartWidth)}/{F(v.EndWidth)}")));
                    break;
                case CadSpline x when CadSplineFit.IsWritable(x):
                    list.Add($"{style} SPLINE deg=3 n={I(x.ControlPoints.Count)} cp0=({F(x.ControlPoints[0].X)},{F(x.ControlPoints[0].Y)}) cpN=({F(x.ControlPoints[^1].X)},{F(x.ControlPoints[^1].Y)}) knots={I(x.Knots.Count)} closed={x.Closed}");
                    break;
                case CadDimension x:
                    list.Add($"{style} DIM {DwgDocumentMapper.DimensionTypeName(x)}");
                    break;
                case CadText x:
                    list.Add($"{style} {(x.IsMulti ? "MTEXT" : "TEXT")} ({F(x.Insertion.X)},{F(x.Insertion.Y)}) h={F(x.Height)} \"{(x.IsMulti ? DwgDocumentMapper.MTextValue(x.Content) : x.Lines[0])}\"");
                    break;
                case CadConstructionLine x:
                    list.Add($"{style} {(x.IsRay ? "RAY" : "XLINE")} ({F(x.Origin.X)},{F(x.Origin.Y)}) dir=({F(x.Unit.X)},{F(x.Unit.Y)})");
                    break;
                case CadInsert x:
                    list.Add($"{style} INSERT {x.BlockName} ({F(x.Insertion.X)},{F(x.Insertion.Y)}) s={F(x.Scale)} r={F(x.RotationDegrees * Math.PI / 180.0)} m={x.Mirrored}");
                    break;
                case CadBlock x:
                    var bs = Style(e.Layer, CadEntity.ByLayerColor, "BYLAYER", CadEntity.ByLayerLineweight, 1.0);
                    foreach (var s in x.Strokes.Where(s => s.Count >= 2))
                    {
                        list.Add($"{bs} LWPOLY closed=False " + string.Join(";", s.Select(q => $"{F(q.X)},{F(q.Y)},b0,w0/0")));
                    }

                    break;
                case CadVectorTextObject vt:
                    var vs = style;
                    var vtRecords = DwgDocumentMapper.VectorTextRecords(vt);
                    var ci = 0;
                    foreach (var cont in vt.Contours.Where(k => k.Count >= vt.MinContourPoints))
                    {
                        var xd = vtRecords is null ? string.Empty : " XD=" + Digest(vtRecords[ci]);
                        list.Add($"{vs} LWPOLY closed={(vt.ContoursClosed ? "True" : "False")} " + string.Join(";", cont.Select(q => $"{F(q.X)},{F(q.Y)},b0,w0/0")) + xd);
                        ci++;
                    }

                    break;
                default:
                    list.Add("NEPRESLIKANO " + e.TypeName);
                    break;
            }
        }

        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public static List<string> Actual(Acs.CadDocument doc)
    {
        var list = new List<string>();
        foreach (var e in doc.Entities)
        {
            var style = Style(
                e.Layer?.Name ?? "?",
                e.Color.IsByLayer ? CadEntity.ByLayerColor : e.Color.Index,
                e.LineType is null || string.Equals(e.LineType.Name, "ByLayer", StringComparison.OrdinalIgnoreCase) ? "BYLAYER" : LinetypeName(e.LineType.Name),
                e.LineWeight == Acs.LineWeightType.ByLayer ? CadEntity.ByLayerLineweight : (int)e.LineWeight,
                e.LineTypeScale);
            list.Add(e switch
            {
                Line x => $"{style} LINE ({F(x.StartPoint.X)},{F(x.StartPoint.Y)})->({F(x.EndPoint.X)},{F(x.EndPoint.Y)})",
                Arc x => $"{style} ARC ({F(x.Center.X)},{F(x.Center.Y)}) r={F(x.Radius)} a={F(x.StartAngle)}..{F(x.EndAngle)}",
                Circle x => $"{style} CIRCLE ({F(x.Center.X)},{F(x.Center.Y)}) r={F(x.Radius)}",
                Point x => $"{style} POINT ({F(x.Location.X)},{F(x.Location.Y)})",
                Ellipse x => $"{style} ELLIPSE ({F(x.Center.X)},{F(x.Center.Y)}) maj=({F(x.MajorAxisEndPoint.X)},{F(x.MajorAxisEndPoint.Y)}) r={F(x.RadiusRatio)} t={F(x.StartParameter)}..{F(x.EndParameter)}",
                LwPolyline x => $"{style} LWPOLY closed={x.IsClosed} " + string.Join(";", x.Vertices.Select(v => $"{F(v.Location.X)},{F(v.Location.Y)},b{F(v.Bulge)},w{F(v.StartWidth)}/{F(v.EndWidth)}")) + XData(x),
                Spline x when x.ControlPoints.Count > 0 => $"{style} SPLINE deg={I(x.Degree)} n={I(x.ControlPoints.Count)} cp0=({F(x.ControlPoints[0].X)},{F(x.ControlPoints[0].Y)}) cpN=({F(x.ControlPoints[^1].X)},{F(x.ControlPoints[^1].Y)}) knots={I(x.Knots.Count)} closed={x.Flags.HasFlag(SplineFlags.Closed)}",
                Dimension x => $"{style} DIM {x.GetType().Name}",
                TextEntity x => $"{style} TEXT ({F(x.InsertPoint.X)},{F(x.InsertPoint.Y)}) h={F(x.Height)} \"{x.Value}\"",
                MText x => $"{style} MTEXT ({F(x.InsertPoint.X)},{F(x.InsertPoint.Y)}) h={F(x.Height)} \"{x.Value}\"",
                Ray x =>$"{style} RAY ({F(x.StartPoint.X)},{F(x.StartPoint.Y)}) dir=({F(x.Direction.X)},{F(x.Direction.Y)})",
                XLine x => $"{style} XLINE ({F(x.FirstPoint.X)},{F(x.FirstPoint.Y)}) dir=({F(x.Direction.X)},{F(x.Direction.Y)})",
                Insert x => $"{style} INSERT {x.Block.Name} ({F(x.InsertPoint.X)},{F(x.InsertPoint.Y)}) s={F(x.XScale)} r={F(x.Rotation)} m={x.YScale < 0}",
                _ => "NEPOZNATO " + e.GetType().Name,
            });
        }

        list.Sort(StringComparer.Ordinal);
        return list;
    }

    /// <summary>Usporedba slojeva, jedinica i tipova linije; prazan popis = sve se podudara.</summary>
    public static List<string> CompareTables(CadDocument src, Acs.CadDocument back)
    {
        var diffs = new List<string>();
        var expectedUnits = src.SourceUnitsCode is { } u ? (Acs.Types.Units.UnitsType)u : Acs.Types.Units.UnitsType.Unitless;
        if (back.Header.InsUnits != expectedUnits)
        {
            diffs.Add($"jedinice crteža: očekivano {expectedUnits}, pročitano {back.Header.InsUnits}");
        }

        foreach (var l in src.Layers)
        {
            if (!back.Layers.Contains(l.Name))
            {
                diffs.Add("sloj nedostaje: " + l.Name);
                continue;
            }

            var b = back.Layers[l.Name];
            var color = l.ColorIndex is >= 1 and <= 255 ? l.ColorIndex : 7;
            if (b.Color.Index != color)
            {
                diffs.Add($"sloj {l.Name}: boja {b.Color.Index} != {color}");
            }

            if (b.Flags.HasFlag(LayerFlags.Frozen) != l.Frozen)
            {
                diffs.Add($"sloj {l.Name}: zamrznut");
            }

            if (b.Flags.HasFlag(LayerFlags.Locked) != l.Locked)
            {
                diffs.Add($"sloj {l.Name}: zaključan");
            }

            if (b.IsOn != l.Visible)
            {
                diffs.Add($"sloj {l.Name}: vidljivost");
            }

            if (b.PlotFlag != l.Plot)
            {
                diffs.Add($"sloj {l.Name}: ispis");
            }

            if ((int)b.LineWeight != l.LineweightHundredths)
            {
                diffs.Add($"sloj {l.Name}: debljina {(int)b.LineWeight} != {l.LineweightHundredths}");
            }

            var expectedLt = LinetypeName(l.Linetype);
            if (!string.Equals(LinetypeName(b.LineType?.Name), expectedLt, StringComparison.Ordinal))
            {
                diffs.Add($"sloj {l.Name}: tip linije {b.LineType?.Name} != {expectedLt}");
            }
        }

        // Uzorak svakog zapisanog tipa linije mora odgovarati biblioteci (CENTER/HIDDEN nisu degradirani u punu liniju).
        foreach (var lt in back.LineTypes)
        {
            var def = CadLinetypeLibrary.Find(lt.Name);
            if (def is null || def.Pattern.Count == 0)
            {
                continue;
            }

            var got = lt.Segments.Select(s => s.Length).ToList();
            var want = def.Pattern.Select((len, i) => i % 2 == 0 ? (len <= 0.5 ? 0.0 : len) : -len).ToList();
            if (got.Count != want.Count || got.Zip(want).Any(p => Math.Abs(p.First - p.Second) > 1e-9))
            {
                diffs.Add($"tip linije {lt.Name}: uzorak se ne podudara s bibliotekom");
            }
        }

        return diffs;
    }

    /// <summary>Normalizirani naziv: poznati naziv iz biblioteke (velika slova), "CONTINUOUS" za punu, inače naziv u velikim slovima.</summary>
    private static string LinetypeName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "CONTINUOUS";
        }

        var def = CadLinetypeLibrary.Find(name);
        return (def?.Name ?? name).ToUpperInvariant();
    }

    private static string Style(string layer, int color, string linetype, int lineweight, double scale)
        => string.Create(CultureInfo.InvariantCulture, $"[{layer}|c{(color is >= 1 and <= 255 ? color : 256)}|{linetype}|w{lineweight}|s{F(scale)}]");

    /// <summary>Sažetak zapisa Vector Texta pročitanih iz DWG-a (prazno kad entitet nema te podatke).</summary>
    private static string XData(Entity e)
        => e.ExtendedData.TryGet(DwgDocumentMapper.VectorTextApp, out var data)
            ? " XD=" + Digest(data.Records.Select(r => r.RawValue).OfType<string>())
            : string.Empty;

    private static string Digest(IEnumerable<string> records)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", records))));

    private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

    // "+ 0.0" pretvara -0 u 0: inače se "-0" i "0" razlikuju u tekstu i mijenjaju redoslijed sortiranja potpisa (npr. dva RAY-a iz iste točke).
    private static string F(double v) => ((Math.Round(v / Quantum) * Quantum) + 0.0).ToString("0.#########", CultureInfo.InvariantCulture);
}
