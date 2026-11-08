using ACadSharp.Entities;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using Acs = ACadSharp;

namespace Inostvor.Cad.Dwg;

/// <summary>Ishod mapiranja: novi ACadSharp dokument i popis svega što NIJE moglo biti preslikano (svaki unos znači odbijanje zapisa).</summary>
internal sealed record DwgMapResult(Acs.CadDocument Document, IReadOnlyList<string> Unmapped);

/// <summary>
/// CAD model → svježi ACadSharp dokument (AC1018). Nikad ne mijenja izvorni <see cref="CadDocument"/>. Što se ne može preslikati ne
/// preskače se tiho: ulazi u <see cref="DwgMapResult.Unmapped"/>, a zapis se zbog toga odbija.
/// </summary>
internal static class DwgDocumentMapper
{
    public static DwgMapResult Map(CadDocument src)
    {
        ArgumentNullException.ThrowIfNull(src);
        var unmapped = new List<string>();
        var doc = new Acs.CadDocument();
        doc.Header.Version = Acs.ACadVersion.AC1018;
        doc.Header.InsUnits = src.SourceUnitsCode is { } u ? (UnitsType)u : UnitsType.Unitless;

        // Pogled pri spremanju (VPORT *Active): crtež se otvara u istom pogledu kao i DXF.
        if (src.SavedView is { IsValid: true } view)
        {
            const string activeName = "*Active";
            VPort vport;
            if (doc.VPorts.Contains(activeName))
            {
                vport = doc.VPorts[activeName];
            }
            else
            {
                vport = new VPort(activeName);
                doc.VPorts.Add(vport);
            }

            vport.Center = new XY(view.CenterX, view.CenterY);
            vport.ViewHeight = view.Height;
        }

        var linetypes = new LinetypeMapper(doc, unmapped);

        foreach (var l in src.Layers)
        {
            var isDefault = string.Equals(l.Name, CadDocument.DefaultLayerName, StringComparison.Ordinal);
            var layer = isDefault ? doc.Layers[CadDocument.DefaultLayerName] : new Layer(l.Name);
            layer.Color = new Acs.Color((short)(l.ColorIndex is >= 1 and <= 255 ? l.ColorIndex : 7));
            layer.IsOn = l.Visible;
            var flags = LayerFlags.None;
            if (l.Frozen)
            {
                flags |= LayerFlags.Frozen;
            }

            if (l.Locked)
            {
                flags |= LayerFlags.Locked;
            }

            layer.Flags = flags;
            layer.PlotFlag = l.Plot;
            layer.LineWeight = (Acs.LineWeightType)(short)l.LineweightHundredths;
            layer.LineType = linetypes.For(l.Linetype, "sloj " + l.Name) ?? doc.LineTypes[LineType.ContinuousName];
            if (!isDefault)
            {
                doc.Layers.Add(layer);
            }
        }

        Layer LayerOf(string name)
        {
            if (!doc.Layers.Contains(name))
            {
                unmapped.Add("sloj '" + name + "' nije definiran");
                doc.Layers.Add(new Layer(name));
            }

            return doc.Layers[name];
        }

        void Style(Entity target, CadEntity source)
        {
            if (source.Color is >= 1 and <= 255)
            {
                target.Color = new Acs.Color((short)source.Color);
            }

            if (source.Lineweight != CadEntity.ByLayerLineweight)
            {
                target.LineWeight = (Acs.LineWeightType)(short)source.Lineweight;
            }

            if (Math.Abs(source.LinetypeScale - 1.0) > 1e-9)
            {
                target.LineTypeScale = source.LinetypeScale;
            }

            if (!IsByLayer(source.Linetype))
            {
                var lt = linetypes.For(source.Linetype, source.TypeName + " #" + source.Id);
                if (lt is not null)
                {
                    target.LineType = lt;
                }
            }
        }

        foreach (var e in src.Entities)
        {
            Entity target;
            switch (e)
            {
                case CadLine l:
                    target = new Line { StartPoint = P(l.Start), EndPoint = P(l.End) };
                    break;
                case CadArc a:
                    target = new Arc { Center = P(a.Center), Radius = a.Radius, StartAngle = a.StartAngle * Math.PI / 180.0, EndAngle = a.EndAngle * Math.PI / 180.0 };
                    break;
                case CadCircle c:
                    target = new Circle { Center = P(c.Center), Radius = c.Radius };
                    break;
                case CadPointMark pm:
                    target = new Point { Location = P(pm.Position) };
                    break;
                case CadEllipse el:
                    target = new Ellipse
                    {
                        Center = P(el.Center),
                        MajorAxisEndPoint = P(el.MajorAxisEnd),
                        RadiusRatio = el.Ratio,
                        StartParameter = el.IsFull ? 0 : el.StartParameter,
                        EndParameter = el.IsFull ? 2 * Math.PI : el.EndParameter,
                    };
                    break;
                case CadPolyline p:
                    var lw = new LwPolyline { IsClosed = p.Closed };
                    foreach (var v in p.Vertices)
                    {
                        lw.Vertices.Add(new LwPolyline.Vertex(new XY(v.X, v.Y)) { Bulge = v.Bulge, StartWidth = v.StartWidth, EndWidth = v.EndWidth });
                    }

                    target = lw;
                    break;
                case CadSpline sp when CadSplineFit.IsWritable(sp):
                    var spline = new Spline { Degree = 3 };
                    foreach (var cp in sp.ControlPoints)
                    {
                        spline.ControlPoints.Add(P(cp));
                    }

                    foreach (var k in sp.Knots)
                    {
                        spline.Knots.Add(k);
                    }

                    if (sp.Closed)
                    {
                        spline.Flags |= SplineFlags.Closed;
                    }

                    target = spline;
                    break;
                case CadBlock b:
                    // Razbijena kota/tekst: kao DXF izvoz, otvorene polilinije poteza.
                    var strokeList = b.Strokes.Where(s => s.Count >= 2).ToList();
                    var blockId = b.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    for (var si = 0; si < strokeList.Count; si++)
                    {
                        var pl = new LwPolyline { IsClosed = false, Layer = LayerOf(b.Layer) };
                        foreach (var q in strokeList[si])
                        {
                            pl.Vertices.Add(new LwPolyline.Vertex(new XY(q.X, q.Y)));
                        }

                        if (b.Kind == CadBlockKind.Hatch)
                        {
                            // Šrafura ostaje jedan objekt: oznake skupa i postavke u XDATA (kao DXF).
                            if (!doc.AppIds.Contains(HatchApp))
                            {
                                doc.AppIds.Add(new AppId(HatchApp));
                            }

                            pl.ExtendedData.Add(
                                doc.AppIds[HatchApp],
                                new Acs.XData.ExtendedData(CadHatchCodec.Records(b, blockId, si, strokeList.Count).Select(r => (Acs.XData.ExtendedDataRecord)new Acs.XData.ExtendedDataString(r))));
                        }

                        doc.Entities.Add(pl);
                    }

                    continue;
                case CadVectorTextObject vt:
                    // Kao DXF izvoz: zatvorene polilinije kontura + prošireni podaci (XDATA) s parametrima teksta kad se mogu zapisati bez gubitka.
                    var records = VectorTextRecords(vt);
                    var ci = 0;
                    foreach (var contour in vt.Contours.Where(c => c.Count >= vt.MinContourPoints))
                    {
                        var cl = new LwPolyline { IsClosed = vt.ContoursClosed, Layer = LayerOf(vt.Layer) };
                        foreach (var q in contour)
                        {
                            cl.Vertices.Add(new LwPolyline.Vertex(new XY(q.X, q.Y)));
                        }

                        Style(cl, vt); // boja, tip i debljina linije teksta (kao DXF); prije je ostajalo ByLayer
                        if (records is not null)
                        {
                            if (!doc.AppIds.Contains(VectorTextApp))
                            {
                                doc.AppIds.Add(new AppId(VectorTextApp));
                            }

                            cl.ExtendedData.Add(
                                doc.AppIds[VectorTextApp],
                                new Acs.XData.ExtendedData(records[ci].Select(r => (Acs.XData.ExtendedDataRecord)new Acs.XData.ExtendedDataString(r))));
                        }

                        ci++;
                        doc.Entities.Add(cl);
                    }

                    continue;
                default:
                    unmapped.Add(e.TypeName + " #" + e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + " nije podržan u DWG izvozu");
                    continue;
            }

            target.Layer = LayerOf(e.Layer);
            Style(target, e);
            doc.Entities.Add(target);
        }

        return new DwgMapResult(doc, unmapped);
    }

    /// <summary>Naziv aplikacije proširenih podataka (isti kao u DXF-u).</summary>
    internal const string VectorTextApp = "INOSTVOR_VTEXT";

    internal const string HatchApp = "INOSTVOR_HATCH";

    /// <summary>Zapisi po konturi (za svaku konturu s najmanje 3 točke); <c>null</c> kad se parametri ne mogu zapisati bez gubitka (krivulja).</summary>
    internal static List<List<string>>? VectorTextRecords(CadVectorTextObject vt)
    {
        if (!vt.HasStorableCurve)
        {
            return null;
        }

        var count = vt.Contours.Count(c => c.Count >= vt.MinContourPoints);
        var id = vt.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return [.. Enumerable.Range(0, count).Select(i => CadVectorTextCodec.Records(vt, id, i, count))];
    }

    internal static bool IsByLayer(string? name) => string.IsNullOrEmpty(name) || string.Equals(name, "ByLayer", StringComparison.OrdinalIgnoreCase);

    private static XYZ P(CadPoint p) => new(p.X, p.Y, 0);

    /// <summary>
    /// Tipovi linije iz <see cref="CadLinetypeLibrary"/> postaju STVARNE definicije u LTYPE tablici (CENTER, HIDDEN, ... s uzorkom crta/razmak/točka),
    /// ne puna linija. Nepoznat naziv se ne degradira: bilježi se kao nepreslikan i zapis se odbija.
    /// </summary>
    private sealed class LinetypeMapper(Acs.CadDocument doc, List<string> unmapped)
    {
        private readonly Dictionary<string, LineType> _made = new(StringComparer.OrdinalIgnoreCase);

        public LineType? For(string? name, string where)
        {
            if (IsByLayer(name))
            {
                return null;
            }

            var def = CadLinetypeLibrary.Find(name);
            if (def is null)
            {
                unmapped.Add("tip linije '" + name + "' (" + where + ") nije u biblioteci tipova linije");
                return null;
            }

            if (def.Pattern.Count == 0)
            {
                return doc.LineTypes[LineType.ContinuousName];
            }

            if (_made.TryGetValue(def.Name, out var existing))
            {
                return existing;
            }

            var lt = new LineType(def.Name.ToUpperInvariant()) { Description = def.Description };
            for (var i = 0; i < def.Pattern.Count; i++)
            {
                var length = def.Pattern[i];
                lt.AddSegment(new LineType.Segment { Length = i % 2 == 0 ? (length <= 0.5 ? 0.0 : length) : -length });
            }

            doc.LineTypes.Add(lt);
            _made[def.Name] = lt;
            return lt;
        }
    }
}
