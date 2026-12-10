using netDxf;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>Ciljna verzija DXF-a (zadano R2004 — odluka vlasnika D7, ADR-048 §1a).</summary>
public enum CadDxfVersion
{
    R2000,
    R2004,
    R2007,
    R2010,
    R2013,
    R2018,
}

/// <summary>
/// Ishod izvoza. <see cref="Warnings"/> sadrži popis onoga što NIJE zapisano (nepodržani entiteti, atributi);
/// <see cref="Sha256"/> je hash STVARNO zapisane i provjerene odredišne datoteke (samo pri uspjehu);
/// <see cref="PostSaveNotice"/> je napomena uz USPJEŠNO spremanje (npr. pomoćna datoteka koja nije obrisana), inače <c>null</c>.
/// </summary>
public sealed record CadWriteResult(bool Success, string? Error, IReadOnlyList<string> Warnings, string? Sha256 = null, string? PostSaveNotice = null);

/// <summary>
/// Izvozi CAD model u NOVU DXF datoteku (ADR-048 §1a t. 1, 3). Izvor se ne prepisuje; nepodržani entiteti i atributi ne nestaju bez
/// izričite potvrde. Piše privremenu datoteku, računa njezin SHA-256, zamjenjuje odredište (<see cref="AtomicFileCommitter"/>) i provjerava
/// da odredište ima isti hash; tek TADA mijenja stanje dokumenta (<see cref="CadDocument.MarkSavedTo"/>), uvijek s revizijom snimljenom
/// PRIJE zapisa. Neuspjeh ne mijenja ni putanju ni spremljenu reviziju. netDxf piše 15 značajnih znamenki (spike R-4).
/// </summary>
public static class CadDxfWriter
{
    public static CadWriteResult Write(
        CadDocument document,
        string destinationPath,
        bool acknowledgeUnsupported = false,
        CadDxfVersion version = CadDxfVersion.R2004,
        CadSaveMode mode = CadSaveMode.SaveAs,
        bool acknowledgeExternalChange = false,
        bool acknowledgeOverwriteSource = false)
        => WriteCore(document, destinationPath, acknowledgeUnsupported, version, mode, acknowledgeExternalChange, new AtomicFileCommitter(), acknowledgeOverwriteSource);

    internal static CadWriteResult WriteCore(
        CadDocument document,
        string destinationPath,
        bool acknowledgeUnsupported,
        CadDxfVersion version,
        CadSaveMode mode,
        bool acknowledgeExternalChange,
        ICadFileCommitter committer,
        bool acknowledgeOverwriteSource = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(committer);

        // Tijek spremanja je format-neutralan (CadSavePipeline); ovdje ostaje samo netDxf serijalizacija.
        var result = CadSavePipeline.Execute(
            document,
            destinationPath,
            new CadSaveRequest(mode, acknowledgeUnsupported, acknowledgeExternalChange, acknowledgeOverwriteSource),
            (doc, temp) =>
            {
                if (!Build(doc, version).Save(temp))
                {
                    return "netDxf nije zapisao datoteku.";
                }

                // Oznaka zatvorenosti splinea (kod 70, bit 1) čuva se iz modela, ne iz poklapanja krajnjih točaka.
                var splineError = DxfSplineFlagPatcher.Patch(temp, [.. doc.Entities.OfType<CadSpline>().Select(s => new DxfSplineFlagPatcher.SplineSpec(s.Closed, s.Knots, s.ControlPoints.Count))]);
                if (splineError is not null)
                {
                    return splineError;
                }

                // R2000/R2004: bez zaglavnih varijabli iz 2007+ (Lantek i slični ih odbijaju kao InvalidHeaderData).
                if (version is CadDxfVersion.R2000 or CadDxfVersion.R2004 && DxfHeaderSanitizer.Patch(temp) is { } headerError)
                {
                    return headerError;
                }

                // Pogled pri spremanju (VPORT *Active): AutoCAD i naš čitač otvaraju crtež u istom pogledu.
                if (doc.SavedView is { IsValid: true } view)
                {
                    DxfViewScanner.Patch(temp, view);
                }

                return null;
            },
            committer);

        return new CadWriteResult(result.Success, result.Error, result.Warnings, result.Sha256, result.PostSaveNotice);
    }

    /// <summary>Tip linije sloja: poznati nazivi se mapiraju na ugrađene definicije, nepoznati se zapisuju kao Continuous.</summary>
    private static Linetype LinetypeFor(string name)
    {
        var def = CadLinetypeLibrary.Find(name);
        if (def is null || def.Pattern.Count == 0)
        {
            return Linetype.Continuous;
        }

        Linetype? builtIn = def.Name switch
        {
            "Dashed" => Linetype.Dashed,
            "Center" => Linetype.Center,
            "DashDot" => Linetype.DashDot,
            "Dot" => Linetype.Dot,
            _ => null,
        };
        if (builtIn is not null)
        {
            return builtIn;
        }

        // Ostali tipovi iz biblioteke: crta = +duljina, razmak = −duljina, točka = 0 (netDxf pri dodavanju u dokument zadržava istoimeni zapis).
        var segments = new List<LinetypeSegment>(def.Pattern.Count);
        for (var i = 0; i < def.Pattern.Count; i++)
        {
            var length = def.Pattern[i];
            segments.Add(new LinetypeSimpleSegment(i % 2 == 0 ? (length <= 0.5 ? 0.0 : length) : -length));
        }

        return new Linetype(def.Name.ToUpperInvariant(), segments, def.Description);
    }

    private static DxfDocument Build(CadDocument document, CadDxfVersion version)
    {
        // Izrez 6a: SPLINE se u CAD-u samo cita/prikazuje. Zapis nije dokazan (spike R-4: netDxf mijenja geometriju), a
        // pretvorba u polilinije bi tiho zamijenila krivulju — zato IZRIJEKOM odbijamo, nikad ne izostavljamo ni ne pretvaramo.
        var splines = document.Entities.OfType<CadSpline>().Count(s => !CadSplineFit.IsWritable(s));
        if (splines > 0)
        {
            throw new NotSupportedException(
                $"Izvoz SPLINE entiteta (×{splines}) nije podržan; CAD ih za sada samo prikazuje. Izvoz je odbijen u cijelosti.");
        }

        var dxf = new DxfDocument(Map(version));

        // E1b: deklarirane jedinice se čuvaju (samo zaglavlje, koordinate se ne diraju). Undeclared / bez podatka → 0, jer netDxf ne može
        // izostaviti varijablu (provjereno: UnitsProbe); pri ponovnom čitanju to je Unitless. Kod za Other je izvorni, ne rekonstruiran.
        dxf.DrawingVariables.InsUnits = (netDxf.Units.DrawingUnits)(document.SourceUnitsCode ?? 0);

        foreach (var l in document.Layers)
        {
            var isDefault = string.Equals(l.Name, CadDocument.DefaultLayerName, StringComparison.Ordinal);
            var layer = isDefault ? dxf.Layers[CadDocument.DefaultLayerName] : new Layer(l.Name);
            layer.Color = new AciColor((short)l.ColorIndex);
            layer.IsVisible = l.Visible;
            layer.IsLocked = l.Locked;
            layer.IsFrozen = l.Frozen;
            layer.Linetype = LinetypeFor(l.Linetype);
            layer.Lineweight = (Lineweight)(short)l.LineweightHundredths;
            layer.Plot = l.Plot;
            if (!isDefault)
            {
                dxf.Layers.Add(layer);
            }
        }

        // Kote: prava DIMENSION s blokom crteža koji gradi netDxf; stilovi se zapisuju u DIMSTYLE tablicu.
        dxf.BuildDimensionBlocks = true;
        var netStyles = new Dictionary<string, netDxf.Tables.DimensionStyle>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in document.DimStyles)
        {
            netStyles[s.Name] = CadDimDxf.ToNet(s);
        }

        var textStyles = new Dictionary<string, TextStyle>(StringComparer.OrdinalIgnoreCase);
        if (document.TextStyle is { } drawingTextStyle)
        {
            _ = dxf.TextStyles.Add(CadDxfText.TableStyle(drawingTextStyle));
        }

        // Definicije blokova (BLOCK): zapisuju se i kad nema umetanja, da ih INSERT u AutoCAD-u može koristiti.
        var blocks = new Dictionary<string, netDxf.Blocks.Block>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in document.BlockDefinitions)
        {
            if (!definition.IsAnonymous && CadBlockDefinition.IsValidName(definition.Name))
            {
                _ = dxf.Blocks.Add(BlockFor(definition, dxf, blocks, textStyles));
            }
        }

        foreach (var e in document.Entities)
        {
            var layer = dxf.Layers[e.Layer];
            if (e is CadBlock block)
            {
                // Blok (razbijena kota) se u DXF-u sprema kao otvorene polilinije svojih poteza; pri učitavanju je to obična geometrija.
                // Šrafura (HATCH) uz to nosi oznake skupa i postavke (INOSTVOR_HATCH), pa se pri otvaranju ponovno sastavlja u jedan objekt.
                var writable = block.Strokes.Where(s => s.Count >= 2).ToList();
                var hatchId = block.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                for (var si = 0; si < writable.Count; si++)
                {
                    var poly = new Polyline2D(writable[si].Select(p => new Polyline2DVertex(p.X, p.Y)).ToList(), false) { Layer = layer };
                    ApplyStyle(poly, e);
                    if (block.Kind == CadBlockKind.Hatch)
                    {
                        poly.XData.Add(CadHatchDxf.Encode(block, hatchId, si, writable.Count));
                    }

                    dxf.Entities.Add(poly);
                }

                continue;
            }

            if (e is CadVectorTextObject vectorText)
            {
                // Vector Text: svaka kontura je zatvorena polilinija; prošireni podaci (INOSTVOR_VTEXT) nose parametre pa se potpun skup pri
                // ponovnom otvaranju vraća u jedan uređiv tekst. Tekst čija se krivulja ne može zapisati sprema se samo kao konture
                // (to je prijavljeno prije izvoza, CadExportPolicy).
                var contours = vectorText.Contours.Where(k => k.Count >= vectorText.MinContourPoints).ToList();
                var store = CadVectorTextDxf.CanStore(vectorText);
                for (var i = 0; i < contours.Count; i++)
                {
                    var poly = new Polyline2D(contours[i].Select(p => new Polyline2DVertex(p.X, p.Y)).ToList(), vectorText.ContoursClosed) { Layer = layer };
                    ApplyStyle(poly, e);
                    if (store)
                    {
                        poly.XData.Add(CadVectorTextDxf.Encode(vectorText, vectorText.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), i, contours.Count));
                    }

                    dxf.Entities.Add(poly);
                }

                continue;
            }

            EntityObject entity = e switch
            {
                CadDimension dim => BuildDimension(dim, document, netStyles),
                CadLine l => new Line(new Vector2(l.Start.X, l.Start.Y), new Vector2(l.End.X, l.End.Y)),
                CadArc a => new Arc(new Vector2(a.Center.X, a.Center.Y), a.Radius, a.StartAngle, a.EndAngle),
                CadCircle c => new Circle(new Vector2(c.Center.X, c.Center.Y), c.Radius),
                CadPointMark pm => new netDxf.Entities.Point(new Vector2(pm.Position.X, pm.Position.Y)),
                CadEllipse el => BuildEllipse(el),
                CadSpline sp => BuildSpline(sp),
                CadConstructionLine guide => BuildGuide(guide),
                CadText text => BuildText(text, textStyles),
                CadInsert insert => BuildInsert(insert, dxf, blocks, textStyles),
                CadPolyline p => new Polyline2D(p.Vertices.Select(v => new Polyline2DVertex(v.X, v.Y, v.Bulge) { StartWidth = v.StartWidth, EndWidth = v.EndWidth }).ToList(), p.Closed),
                _ => throw new NotSupportedException("Nepoznat CAD entitet: " + e.TypeName),
            };
            entity.Layer = layer;
            ApplyStyle(entity, e);
            dxf.Entities.Add(entity);
        }

        return dxf;
    }

    /// <summary>Boja, tip linije, debljina i mjerilo tipa linije entiteta (ByLayer ostaje zadano).</summary>
    private static void ApplyStyle(EntityObject target, CadEntity source)
    {
        if (source.Color is >= 1 and <= 255)
        {
            target.Color = new AciColor((short)source.Color);
        }

        if (CadEntityStyle.CanonicalLinetype(source.Linetype) is { } linetype)
        {
            target.Linetype = LinetypeFor(linetype);
        }

        if (source.Lineweight != CadEntity.ByLayerLineweight)
        {
            target.Lineweight = (Lineweight)(short)source.Lineweight;
        }

        if (Math.Abs(source.LinetypeScale - 1.0) > 1e-9)
        {
            target.LinetypeScale = source.LinetypeScale;
        }
    }

    /// <summary>Kota s pripadnim stilom; razlike kote prema stilu istog naziva u tablici zapisuju se kao nadjačavanja stila kote.</summary>
    private static Dimension BuildDimension(CadDimension dim, CadDocument document, Dictionary<string, netDxf.Tables.DimensionStyle> netStyles)
    {
        var netStyle = netStyles.TryGetValue(dim.Style.Name, out var found) ? found : (netStyles[dim.Style.Name] = CadDimDxf.ToNet(dim.Style));
        var result = CadDimDxf.ToNet(dim, netStyle);
        if (document.FindDimStyle(dim.Style.Name) is { } table && table != dim.Style)
        {
            CadDimDxf.AddOverrides(result, dim.Style, table);
        }

        CadDimDxf.AddExtras(result, dim.Style);

        return result;
    }

    /// <summary>Konstrukcijska linija: XLINE ili RAY (ishodište i jedinični smjer).</summary>
    /// <summary>TEXT ili MTEXT sa stilom po obitelji fonta; novi redovi MTEXT-a idu kao \P, a posebni znakovi (\ { }) se pišu uz oznaku izbjegavanja.</summary>
    private static EntityObject BuildText(CadText t, Dictionary<string, TextStyle> styles)
    {
        var style = CadDxfText.StyleFor(t.Family, styles);
        var height = t.Height > 0 ? t.Height : 1.0;
        var position = new Vector2(t.Insertion.X, t.Insertion.Y);
        if (t.IsMulti)
        {
            var raw = (t.Content ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
            var escaped = raw.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("{", "\\{", StringComparison.Ordinal).Replace("}", "\\}", StringComparison.Ordinal)
                .Replace("\n", "\\P", StringComparison.Ordinal);
            return new MText(escaped, position, height, Math.Max(0.0, t.BoxWidth), style)
            {
                Rotation = t.RotationDegrees,
                AttachmentPoint = CadDxfText.ToAttachment(t.Horizontal, t.Vertical),
                LineSpacingFactor = Math.Clamp(t.LineSpacing, 0.25, 4.0),
            };
        }

        return new netDxf.Entities.Text(t.Lines[0], position, height, style)
        {
            Rotation = t.RotationDegrees,
            WidthFactor = Math.Clamp(t.WidthFactor, 0.01, 100.0),
            ObliqueAngle = Math.Clamp(t.ObliqueDegrees, -85.0, 85.0),
            Alignment = CadDxfText.ToAlignment(t.Horizontal, t.Vertical),
        };
    }

    /// <summary>INSERT: umetnuti blok s mjerilom, zakretom i zrcaljenjem (negativno Y mjerilo); definicija se zapisuje jednom po imenu.</summary>
    private static Insert BuildInsert(CadInsert insert, DxfDocument dxf, Dictionary<string, netDxf.Blocks.Block> blocks, Dictionary<string, TextStyle> textStyles)
    {
        var block = BlockFor(insert.Definition, dxf, blocks, textStyles);
        var s = insert.Scale > 0 ? insert.Scale : 1.0;
        return new Insert(block, new Vector3(insert.Insertion.X, insert.Insertion.Y, 0))
        {
            Scale = new Vector3(s, insert.Mirrored ? -s : s, s),
            Rotation = insert.RotationDegrees,
        };
    }

    private static netDxf.Blocks.Block BlockFor(CadBlockDefinition definition, DxfDocument dxf, Dictionary<string, netDxf.Blocks.Block> blocks, Dictionary<string, TextStyle> textStyles)
    {
        if (blocks.TryGetValue(definition.Name, out var existing))
        {
            return existing;
        }

        var block = new netDxf.Blocks.Block(definition.Name) { Origin = new Vector3(definition.BasePoint.X, definition.BasePoint.Y, 0) };
        blocks[definition.Name] = block; // prije članova: zaštita od ciklusa
        foreach (var member in definition.Entities)
        {
            EntityObject? built = member switch
            {
                CadLine l => new Line(new Vector2(l.Start.X, l.Start.Y), new Vector2(l.End.X, l.End.Y)),
                CadArc a => new Arc(new Vector2(a.Center.X, a.Center.Y), a.Radius, a.StartAngle, a.EndAngle),
                CadCircle c => new Circle(new Vector2(c.Center.X, c.Center.Y), c.Radius),
                CadPointMark pm => new netDxf.Entities.Point(new Vector2(pm.Position.X, pm.Position.Y)),
                CadEllipse el => BuildEllipse(el),
                CadSpline sp => BuildSpline(sp),
                CadText text => BuildText(text, textStyles),
                CadInsert nested => BuildInsert(nested, dxf, blocks, textStyles),
                CadPolyline p => new Polyline2D(p.Vertices.Select(v => new Polyline2DVertex(v.X, v.Y, v.Bulge) { StartWidth = v.StartWidth, EndWidth = v.EndWidth }).ToList(), p.Closed),
                _ => null, // kote, razbijeni blokovi i konstrukcijske linije se u blokovima ne zapisuju
            };
            if (built is null)
            {
                continue;
            }

            built.Layer = dxf.Layers.Contains(member.Layer) ? dxf.Layers[member.Layer] : dxf.Layers[CadDocument.DefaultLayerName];
            ApplyStyle(built, member);
            block.Entities.Add(built);
        }

        return block;
    }

    private static EntityObject BuildGuide(CadConstructionLine g)
    {
        var origin = new Vector3(g.Origin.X, g.Origin.Y, 0);
        var direction = new Vector3(g.Unit.X, g.Unit.Y, 0);
        return g.IsRay ? new netDxf.Entities.Ray(origin, direction) : new netDxf.Entities.XLine(origin, direction);
    }

    /// <summary>Čisti kubični spline (vidi <see cref="CadSplineFit.IsWritable"/>): kontrolne točke i čvorovi se zapisuju točno kako su u modelu.</summary>
    private static Spline BuildSpline(CadSpline s)
    {
        var control = s.ControlPoints.Select(p => new Vector3(p.X, p.Y, 0)).ToList();
        var weights = s.ControlPoints.Select(_ => 1.0).ToList();
        return new Spline(control, weights, s.Knots.ToList(), (short)s.Degree, false);
    }

    /// <summary>Parametri t → polarni kutovi u stupnjevima (netDxf): θ = atan2(b·sin t, a·cos t).</summary>
    private static Ellipse BuildEllipse(CadEllipse el)
    {
        var a = el.MajorRadius;
        var b = el.MinorRadius;
        var ellipse = new Ellipse(new Vector2(el.Center.X, el.Center.Y), 2 * a, 2 * b) { Rotation = el.RotationDegrees };
        if (!el.IsFull)
        {
            ellipse.StartAngle = ToPolarDegrees(el.StartParameter, a, b);
            ellipse.EndAngle = ToPolarDegrees(el.StartParameter + el.SweepRadians, a, b);
        }

        return ellipse;
    }

    private static double ToPolarDegrees(double t, double a, double b)
    {
        var deg = Math.Atan2(b * Math.Sin(t), a * Math.Cos(t)) * 180.0 / Math.PI;
        return deg < 0 ? deg + 360.0 : deg;
    }

    private static DxfVersion Map(CadDxfVersion v) => v switch
    {
        CadDxfVersion.R2000 => DxfVersion.AutoCad2000,
        CadDxfVersion.R2004 => DxfVersion.AutoCad2004,
        CadDxfVersion.R2007 => DxfVersion.AutoCad2007,
        CadDxfVersion.R2010 => DxfVersion.AutoCad2010,
        CadDxfVersion.R2013 => DxfVersion.AutoCad2013,
        CadDxfVersion.R2018 => DxfVersion.AutoCad2018,
        _ => throw new ArgumentOutOfRangeException(nameof(v)),
    };
}
