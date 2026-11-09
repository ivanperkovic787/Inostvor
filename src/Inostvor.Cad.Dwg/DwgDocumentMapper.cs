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
        doc.Header.CodePage = "ANSI_1250"; // srednjoeuropska stranica: č ć đ š ž (zadani ANSI_1252 gubi ć/č/đ)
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

        // INSERT/BLOCK: zapisna definicija po imenu (BlockRecord); članovi su podskup tipova koji se u blokovima podržavaju.
        var blockRecords = new Dictionary<string, BlockRecord>(StringComparer.OrdinalIgnoreCase);

        BlockRecord RecordOf(CadBlockDefinition definition)
        {
            if (blockRecords.TryGetValue(definition.Name, out var existing))
            {
                return existing;
            }

            var record = new BlockRecord(definition.Name);
            doc.BlockRecords.Add(record);
            record.BlockEntity.BasePoint = new XYZ(definition.BasePoint.X, definition.BasePoint.Y, 0);
            blockRecords[definition.Name] = record; // prije članova: zaštita od ciklusa
            foreach (var member in definition.Entities)
            {
                Entity? built = member switch
                {
                    CadLine l => new Line { StartPoint = P(l.Start), EndPoint = P(l.End) },
                    CadArc a => new Arc { Center = P(a.Center), Radius = a.Radius, StartAngle = a.StartAngle * Math.PI / 180.0, EndAngle = a.EndAngle * Math.PI / 180.0 },
                    CadCircle c => new Circle { Center = P(c.Center), Radius = c.Radius },
                    CadPointMark pm => new Point { Location = P(pm.Position) },
                    CadText t => BuildText(t),
                    CadInsert nested => InsertOf(nested),
                    CadPolyline p => PolylineOf(p),
                    _ => null, // elipse, splineovi, kote i ostalo se u blokove DWG-a zasad ne zapisuju
                };
                if (built is null)
                {
                    unmapped.Add(member.TypeName + " u bloku '" + definition.Name + "' nije podržan u DWG izvozu");
                    continue;
                }

                built.Layer = LayerOf(member.Layer);
                Style(built, member);
                record.Entities.Add(built);
            }

            return record;
        }

        Insert InsertOf(CadInsert x)
        {
            var scale = x.Scale > 0 ? x.Scale : 1.0;
            return new Insert(RecordOf(x.Definition))
            {
                InsertPoint = P(x.Insertion),
                XScale = scale,
                YScale = x.Mirrored ? -scale : scale,
                ZScale = scale,
                Rotation = x.RotationDegrees * Math.PI / 180.0,
            };
        }

        static LwPolyline PolylineOf(CadPolyline p)
        {
            var lw = new LwPolyline { IsClosed = p.Closed };
            foreach (var v in p.Vertices)
            {
                lw.Vertices.Add(new LwPolyline.Vertex(new XY(v.X, v.Y)) { Bulge = v.Bulge, StartWidth = v.StartWidth, EndWidth = v.EndWidth });
            }

            return lw;
        }

        foreach (var definition in src.BlockDefinitions)
        {
            if (!definition.IsAnonymous && CadBlockDefinition.IsValidName(definition.Name))
            {
                _ = RecordOf(definition);
            }
        }

        var dimensionBlocks = 0;
        foreach (var e in src.Entities)
        {
            Entity target;
            switch (e)
            {
                case CadInsert insertEntity:
                    target = InsertOf(insertEntity);
                    break;
                case CadConstructionLine guide:
                    target = guide.IsRay
                        ? new Ray { StartPoint = P(guide.Origin), Direction = new XYZ(guide.Unit.X, guide.Unit.Y, 0) }
                        : new XLine { FirstPoint = P(guide.Origin), Direction = new XYZ(guide.Unit.X, guide.Unit.Y, 0) };
                    break;
                case CadText text:
                    target = BuildText(text);
                    break;
                case CadDimension dim:
                    dimensionBlocks++;
                    target = BuildDimension(doc, dim, LayerOf(dim.Layer), dimensionBlocks);
                    break;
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

    /// <summary>Prava TEXT/MTEXT entitet; stil teksta nosi obitelj fonta kao naziv TTF datoteke (kao u AutoCAD-u), prazna obitelj = zadani stil.</summary>
    private static Entity BuildText(CadText t)
    {
        var style = StyleFor(t.Family);
        var height = t.Height > 0 ? t.Height : 1.0;
        var rotation = t.RotationDegrees * Math.PI / 180.0;
        if (t.IsMulti)
        {
            return new MText
            {
                Value = MTextValue(t.Content),
                InsertPoint = P(t.Insertion),
                Height = height,
                RectangleWidth = Math.Max(0.0, t.BoxWidth),
                LineSpacing = Math.Clamp(t.LineSpacing, 0.25, 4.0),
                AlignmentPoint = new XYZ(Math.Cos(rotation), Math.Sin(rotation), 0.0),
                AttachmentPoint = MTextAttachment(t.Horizontal, t.Vertical),
                Style = style,
            };
        }

        return new TextEntity
        {
            Value = t.Lines[0],
            InsertPoint = P(t.Insertion),
            AlignmentPoint = P(t.Insertion),
            Height = height,
            Rotation = rotation,
            WidthFactor = Math.Clamp(t.WidthFactor, 0.01, 100.0),
            ObliqueAngle = Math.Clamp(t.ObliqueDegrees, -85.0, 85.0) * Math.PI / 180.0,
            HorizontalAlignment = t.Horizontal switch
            {
                CadTextHorizontal.Center => TextHorizontalAlignment.Center,
                CadTextHorizontal.Right => TextHorizontalAlignment.Right,
                _ => TextHorizontalAlignment.Left,
            },
            VerticalAlignment = t.Vertical switch
            {
                CadTextVertical.Bottom => TextVerticalAlignmentType.Bottom,
                CadTextVertical.Middle => TextVerticalAlignmentType.Middle,
                CadTextVertical.Top => TextVerticalAlignmentType.Top,
                _ => TextVerticalAlignmentType.Baseline,
            },
            Style = style,
        };
    }

    /// <summary>Sadržaj MTEXT-a: posebni znakovi (\ { }) izbjegnuti, novi redovi kao \P.</summary>
    internal static string MTextValue(string? content)
    {
        var raw = (content ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        return raw.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("{", "\\{", StringComparison.Ordinal).Replace("}", "\\}", StringComparison.Ordinal)
            .Replace("\n", "\\P", StringComparison.Ordinal);
    }

    internal static AttachmentPointType MTextAttachment(CadTextHorizontal h, CadTextVertical v) => (v, h) switch
    {
        (CadTextVertical.Middle, CadTextHorizontal.Left) => AttachmentPointType.MiddleLeft,
        (CadTextVertical.Middle, CadTextHorizontal.Center) => AttachmentPointType.MiddleCenter,
        (CadTextVertical.Middle, CadTextHorizontal.Right) => AttachmentPointType.MiddleRight,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Left) => AttachmentPointType.BottomLeft,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Center) => AttachmentPointType.BottomCenter,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Right) => AttachmentPointType.BottomRight,
        (_, CadTextHorizontal.Center) => AttachmentPointType.TopCenter,
        (_, CadTextHorizontal.Right) => AttachmentPointType.TopRight,
        _ => AttachmentPointType.TopLeft,
    };

    private static TextStyle StyleFor(string family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return TextStyle.Default;
        }

        var name = "INOSTVOR_" + new string([.. family.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);
        return new TextStyle(name) { Filename = family + ".ttf" };
    }

    /// <summary>Naziv ACadSharp klase kote koja se zapisuje za zadanu vrstu (za provjeru zapisanog).</summary>
    internal static string DimensionTypeName(CadDimension d) => d.Kind switch
    {
        CadDimKind.Linear => nameof(DimensionLinear),
        CadDimKind.Aligned => nameof(DimensionAligned),
        CadDimKind.Radius => nameof(DimensionRadius),
        CadDimKind.Diameter => nameof(DimensionDiameter),
        CadDimKind.Ordinate => nameof(DimensionOrdinate),
        _ => nameof(DimensionAngular3Pt), // kut i duljina luka (kao u DXF-u: kutna kota s tekstom duljine luka)
    };

    /// <summary>
    /// Prava kota (DIMENSION): definicijske točke, stil i tekst + anonimni blok (*Dn) s crtežom kote (kotne i pomoćne linije, lukovi, strelice,
    /// tekst kao konture) koji CAD programi prikazuju; pri uređivanju kote program ju sam ponovno izgradi.
    /// </summary>
    private static Dimension BuildDimension(Acs.CadDocument doc, CadDimension d, Layer layer, int number)
    {
        var picture = CadDimGeometry.Build(d);
        var record = new BlockRecord("*D" + number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var part in CadExplode.Of(d, d.Layer) ?? [])
        {
            switch (part)
            {
                case CadLine l:
                    record.Entities.Add(new Line { StartPoint = P(l.Start), EndPoint = P(l.End), Layer = layer });
                    break;
                case CadArc a:
                    record.Entities.Add(new Arc { Center = P(a.Center), Radius = a.Radius, StartAngle = a.StartAngle * Math.PI / 180.0, EndAngle = a.EndAngle * Math.PI / 180.0, Layer = layer });
                    break;
                case CadBlock b:
                    foreach (var stroke in b.Strokes.Where(s => s.Count >= 2))
                    {
                        var pl = new LwPolyline { IsClosed = false, Layer = layer };
                        foreach (var q in stroke)
                        {
                            pl.Vertices.Add(new LwPolyline.Vertex(new XY(q.X, q.Y)));
                        }

                        record.Entities.Add(pl);
                    }

                    break;
                default:
                    break;
            }
        }

        doc.BlockRecords.Add(record);

        Dimension dim;
        switch (d.Kind)
        {
            case CadDimKind.Linear:
                dim = new DimensionLinear { FirstPoint = P(d.P1), SecondPoint = P(d.P2), DefinitionPoint = P(d.P3), Rotation = d.Rotation * Math.PI / 180.0 };
                break;
            case CadDimKind.Aligned:
                dim = new DimensionAligned { FirstPoint = P(d.P1), SecondPoint = P(d.P2), DefinitionPoint = P(d.P3) };
                break;
            case CadDimKind.Radius:
                dim = new DimensionRadius { DefinitionPoint = P(d.P1), AngleVertex = P(d.P2) };
                break;
            case CadDimKind.Diameter:
                dim = new DimensionDiameter { DefinitionPoint = P(d.P2), AngleVertex = new XYZ((2 * d.P1.X) - d.P2.X, (2 * d.P1.Y) - d.P2.Y, 0) };
                break;
            case CadDimKind.Ordinate:
                dim = new DimensionOrdinate { DefinitionPoint = P(d.P3), FeatureLocation = P(d.P1), LeaderEndpoint = P(d.P2), IsOrdinateTypeX = d.OrdinateX };
                break;
            default:
            {
                // Kut s tri točke: kut se mjeri od početnog do završnog kraka suprotno od kazaljke; točka kotnog luka (P4) odlučuje o smjeru (kao u DXF-u).
                var a2 = Math.Atan2(d.P2.Y - d.P1.Y, d.P2.X - d.P1.X);
                var a3 = Math.Atan2(d.P3.Y - d.P1.Y, d.P3.X - d.P1.X);
                var a4 = Math.Atan2(d.P4.Y - d.P1.Y, d.P4.X - d.P1.X);
                var inside = Ccw(a2, a4) <= Ccw(a2, a3) + 1e-9;
                var (start, end) = inside ? (d.P2, d.P3) : (d.P3, d.P2);
                dim = new DimensionAngular3Pt { AngleVertex = P(d.P1), FirstPoint = P(start), SecondPoint = P(end), DefinitionPoint = P(d.P4) };
                break;
            }
        }

        dim.Style = DimensionStyleFor(doc, d.Style);
        dim.Block = record;
        dim.Text = !string.IsNullOrEmpty(d.TextOverride) ? d.TextOverride : (d.Kind == CadDimKind.Arc ? d.DisplayText : string.Empty);
        if (d.TextPosition is { } tp)
        {
            dim.TextMiddlePoint = P(tp);
            dim.IsTextUserDefinedLocation = true;
        }
        else
        {
            var text = picture.TextStrokes.SelectMany(s => s).ToList();
            dim.TextMiddlePoint = text.Count > 0
                ? new XYZ((text.Min(q => q.X) + text.Max(q => q.X)) / 2, (text.Min(q => q.Y) + text.Max(q => q.Y)) / 2, 0)
                : P(d.P3);
        }

        return dim;
    }

    private static DimensionStyle DimensionStyleFor(Acs.CadDocument doc, CadDimStyle s)
    {
        DimensionStyle style;
        if (doc.DimensionStyles.Contains(s.Name))
        {
            style = doc.DimensionStyles[s.Name];
        }
        else
        {
            style = new DimensionStyle(s.Name);
            doc.DimensionStyles.Add(style);
        }

        style.TextHeight = s.TextHeight;
        style.ArrowSize = s.ArrowSize;
        return style;
    }

    /// <summary>Kut od <paramref name="from"/> do <paramref name="to"/> suprotno od kazaljke, u [0, 2π).</summary>
    private static double Ccw(double from, double to)
    {
        var d = (to - from) % (2 * Math.PI);
        return d < 0 ? d + (2 * Math.PI) : d;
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
