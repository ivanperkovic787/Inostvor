using netDxf;
using netDxf.Entities;

namespace Inostvor.Cad.Dxf;

/// <summary>Ishod čitanja: dokument ili poruka greške (Result obrazac, bez iznimki preko granice).</summary>
public sealed record CadReadResult(CadDocument? Document, string? Error)
{
    public bool Success => Document is not null;
}

/// <summary>
/// Čita DXF u CAD model (ADR-048 §4, §1a). Modelira LINE, ARC, CIRCLE, ELLIPSE i LWPOLYLINE (model space, OCS normala +Z).
/// SVE ostalo — uključujući REGION, SPLINE, HATCH, TEXT, DIMENSION i INSERT (stari 2D POLYLINE se čita kao polilinija) — evidentira se kao
/// <see cref="UnsupportedEntity"/>; ništa ne nestaje tiho. Izvorna datoteka se samo čita.
/// </summary>
public static class CadDxfReader
{
    private static readonly HashSet<string> Modelled = new(StringComparer.Ordinal) { "LINE", "ARC", "CIRCLE", "LWPOLYLINE", "ELLIPSE", "SPLINE", "DIMENSION", "POINT", "XLINE", "RAY", "TEXT", "MTEXT", "INSERT" };

    private const double Tol = 1e-9;

    public static CadReadResult Read(string path) => Read(path, null);

    /// <summary>
    /// <paramref name="sourcePath"/> (kad je zadan) postaje <see cref="CadDocument.SourcePath"/> umjesto <paramref name="path"/> —
    /// za DWG koji se čita preko privremenog DXF-a, da zaštita izvornika vrijedi za pravu (DWG) datoteku.
    /// </summary>
    internal static CadReadResult Read(string path, string? sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[] bytes;
        try
        {
            using (Inostvor.Kernel.OpenProfile.Phase("DXF: čitanje bajtova (File.ReadAllBytes)"))
            {
                bytes = File.ReadAllBytes(path);
            }
        }
        catch (Exception ex)
        {
            return new CadReadResult(null, "Datoteka se ne može pročitati: " + ex.Message);
        }

        if (DxfEntityScanner.IsBinary(bytes))
        {
            return new CadReadResult(null, "Binarni DXF nije podržan u CAD-u (nepodržani entiteti ne bi se mogli evidentirati).");
        }

        // OBRANA 1: netDxf parser na odrezanoj datoteci (bez EOF markera) ulazi u BESKONACNO cekanje
        // (isti uzrok kao u NetDxfImporter). Bez ove provjere otvaranje oštecene datoteke zamrzava aplikaciju.
        if (!HasEofMarker(bytes))
        {
            return new CadReadResult(null, "DXF datoteka je nepotpuna (nedostaje završni EOF marker) — vjerojatno oštećena ili prekinut prijenos.");
        }

        DxfDocument source;
        try
        {
            // OBRANA 2: tvrdi vremenski limit; netDxf nema prekid, pa se kod prekoračenja dretva napušta.
            using (Inostvor.Kernel.OpenProfile.Phase("DXF: netDxf DxfDocument.Load (parser)"))
            {
                var task = Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    return DxfDocument.Load(stream);
                });
                if (!task.Wait(LoadTimeout))
                {
                    return new CadReadResult(null, "Učitavanje DXF-a je prekinuto zbog vremenskog limita (datoteka je vjerojatno oštećena).");
                }

                source = task.Result;
            }

            if (Inostvor.Kernel.OpenProfile.Enabled)
            {
                Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                    $"netDxf: DXF {bytes.Length / 1048576.0:F1} MB, entiteta u modelu {source.Entities.All.Count()}, blokova {source.Blocks.Count}, slojeva {source.Layers.Count}"));
            }
        }
        catch (Exception ex)
        {
            if (ex is AggregateException { InnerException: { } agg })
            {
                ex = agg;
            }

            var inner = ex.InnerException is null ? string.Empty : " / " + ex.InnerException.Message;
            return new CadReadResult(null, "DXF se ne može učitati (stariji DXF R12 nije podržan u CAD-u; zasebna faza F6): " + ex.Message + inner);
        }

        try
        {
            IReadOnlyList<RawDxfEntity> raw;
            int? insUnits;
            IReadOnlyList<string> lines;
            using (Inostvor.Kernel.OpenProfile.Phase("DXF: sirovi pregled (razlaganje redaka + DxfEntityScanner + zaglavlje)"))
            {
                // Datoteka se razlaže u retke jednom i dijeli između skenera (prije su to radila tri skenera zasebno).
                lines = DxfText.Lines(bytes);
                raw = DxfEntityScanner.ScanLines(lines);
                insUnits = DxfHeaderScanner.ReadInsUnits(lines);
            }

            CadDocument document;
            using (Inostvor.Kernel.OpenProfile.Phase("DXF: netDxf → CAD model (Build)"))
            {
                document = Build(sourcePath ?? path, source, raw, insUnits);
            }

            using (Inostvor.Kernel.OpenProfile.Phase("DXF: pogled iz datoteke (DxfViewScanner)"))
            {
                document.SavedView = DxfViewScanner.Read(lines); // pogled iz datoteke (VPORT *Active), ne ulazi u reviziju
            }

            if (Inostvor.Kernel.OpenProfile.Enabled)
            {
                Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                    $"CAD model: entiteta {document.Entities.Count}, sirovih zapisa {raw.Count}, slojeva {document.Layers.Count}"));
            }

            return new CadReadResult(document, null);
        }
        catch (Exception ex)
        {
            return new CadReadResult(null, "Pretvorba DXF-a u CAD model nije uspjela: " + ex.Message + " [korak: " + ex.Data["step"] + "] @ " + FirstFrames(ex));
        }
    }

    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Provjerava da zadnjih ~512 bajtova sadrži liniju "EOF" (jeftino, hvata odrezane datoteke).</summary>
    internal static bool HasEofMarker(byte[] bytes)
    {
        var count = Math.Min(512, bytes.Length);
        if (count == 0)
        {
            return false;
        }

        var tail = System.Text.Encoding.ASCII.GetString(bytes, bytes.Length - count, count);
        return tail.Split('\n').Any(l => l.Trim().Equals("EOF", StringComparison.Ordinal));
    }

    private static string FirstFrames(Exception ex)
        => string.Join(" | ", (ex.StackTrace ?? string.Empty).Split('\n').Take(3).Select(l => l.Trim()));

    private static CadDocument Build(string path, DxfDocument source, IReadOnlyList<RawDxfEntity> raw, int? insUnits)
    {
        var step = new string[1];
        try
        {
            return BuildCore(path, source, raw, insUnits, step);
        }
        catch (Exception ex)
        {
            ex.Data["step"] = step[0];
            throw;
        }
    }

    private static CadDocument BuildCore(string path, DxfDocument source, IReadOnlyList<RawDxfEntity> raw, int? insUnits, string[] step)
    {
        step[0] = "doc";
        var doc = new CadDocument(path);

        // E1a: jedinice izvora (samo informacija, bez skaliranja). Kod iz sirovog zaglavlja je mjerodavan jer netDxf ne razlikuje „nema
        // varijable" od deklariranog 0; ime se uzima samo za neprepoznate vrijednosti (npr. 7 → Kilometers, 99 → "99").
        step[0] = "units";
        var units = CadDrawingUnitsInfo.FromInsUnitsCode(insUnits);
        doc.SetSourceUnits(units, units == CadDrawingUnits.Other ? ((netDxf.Units.DrawingUnits)insUnits!.Value).ToString() : null, insUnits);
        step[0] = "textstyle";
        if (source.TextStyles.TryGetValue(CadTextStyle.TableName, out var tableStyle) && CadDxfText.FromTable(tableStyle) is { } drawingTextStyle)
        {
            doc.SetTextStyle(drawingTextStyle);
        }

        step[0] = "layers";

        foreach (var l in source.Layers)
        {
            if (l is null)
            {
                continue;
            }

            if (string.IsNullOrEmpty(l.Name))
            {
                continue;
            }

            foreach (var lost in LayerAttributesLost(l))
            {
                doc.RegisterLayerAttributeLoss(lost);
            }

            var layer = new CadLayer(
                l.Name, l.Color?.Index ?? 7, l.IsVisible, l.IsLocked, l.IsFrozen,
                string.IsNullOrWhiteSpace(l.Linetype?.Name) ? CadLayer.ContinuousLinetype : l.Linetype.Name,
                (int)l.Lineweight,
                l.Plot);
            if (doc.FindLayer(layer.Name) is null)
            {
                doc.AddLayer(layer);
            }
            else
            {
                doc.UpdateLayer(layer);
            }
        }

        step[0] = "dimstyles";
        CadDimStyle StyleOf(netDxf.Tables.DimensionStyle ds)
        {
            var mapped = CadDimDxf.FromNet(ds);
            if (mapped.Validate() is not null)
            {
                mapped = CadDimStyle.Default with { Name = ds.Name };
            }

            return doc.FindDimStyle(mapped.Name) ?? doc.AddDimStyle(mapped);
        }

        foreach (var ds in source.DimensionStyles)
        {
            if (ds is null || string.Equals(ds.Name, netDxf.Tables.DimensionStyle.Default.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue; // „Standard" se uvodi tek kad ga neka kota koristi
            }

            var mapped = CadDimDxf.FromNet(ds);
            if (doc.FindDimStyle(mapped.Name) is null)
            {
                StyleOf(ds);
            }
            else if (mapped.Validate() is null)
            {
                doc.UpdateDimStyle(mapped);
            }
        }

        step[0] = "entities";
        var seenModelled = 0;
        var flagged = 0;
        var splines = SplineContext.Create(raw);
        var rotatedDims = source.Entities.Dimensions.Any() ? CadDimDxf.ScanRotated(File.ReadAllBytes(path)) : new Dictionary<string, double>();
        var netSplineHandles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Vector Text: potpuni skupovi kontura s oznakama INOSTVOR_VTEXT vraćaju se kao jedan uređiv objekt; ostale se čitaju kao obične polilinije.
        var vectorTexts = new Dictionary<EntityObject, CadVectorTextDxf.Group>(ReferenceEqualityComparer.Instance);
        var textGroups = CadVectorTextDxf.Scan(source.Entities.Polylines2D, out var textProblems);
        foreach (var group in textGroups)
        {
            // Sve konture skupa pripadaju grupi; prva je nosi (ostale se samo broje).
            foreach (var member in group.Members)
            {
                vectorTexts[member] = group;
            }
        }

        foreach (var (_, reason) in textProblems)
        {
            doc.AddWarning(reason + " — učitano kao obične zatvorene polilinije (tekst se ne može uređivati).");
        }

        // Šrafura: potpuni skupovi linija s oznakama INOSTVOR_HATCH vraćaju se kao jedan objekt.
        var hatches = new Dictionary<EntityObject, CadHatchDxf.Group>(ReferenceEqualityComparer.Instance);
        var hatchGroups = CadHatchDxf.Scan(source.Entities.Polylines2D, out var hatchProblems);
        foreach (var hatchGroup in hatchGroups)
        {
            foreach (var member in hatchGroup.Members)
            {
                hatches[member] = hatchGroup;
            }
        }

        foreach (var (_, reason) in hatchProblems)
        {
            doc.AddWarning(reason + " — učitano kao obične polilinije.");
        }

        // INSERT/BLOCK: definicije se čitaju prema potrebi (uz zaštitu od ciklusa i dubine); umetanje nosi svoju definiciju.
        var blockCache = new Dictionary<string, CadBlockDefinition?>(StringComparer.OrdinalIgnoreCase);

        CadBlockDefinition? DefinitionOf(netDxf.Blocks.Block block, int depth)
        {
            if (blockCache.TryGetValue(block.Name, out var cached))
            {
                return cached;
            }

            blockCache[block.Name] = null; // zaštita od rekurzije (blok koji umeće samog sebe)
            if (depth > 8 || block.Name.StartsWith('*') || !CadBlockDefinition.IsValidName(block.Name))
            {
                return null;
            }

            var members = new List<CadEntity>();
            var skipped = 0;
            foreach (var be in block.Entities)
            {
                if (be is null)
                {
                    continue;
                }

                if (be is Insert nested)
                {
                    if (TryModelInsert(nested, depth + 1, out var nestedModel, out _) && nestedModel is not null)
                    {
                        members.Add(ApplyEntityStyle(nestedModel, be));
                    }
                    else
                    {
                        skipped++;
                    }

                    continue;
                }

                if (TryModel(be, splines, StyleOf, rotatedDims, out var m, out _) && m is not null)
                {
                    members.Add(ApplyEntityStyle(m, be));
                }
                else
                {
                    skipped++;
                }
            }

            if (skipped > 0)
            {
                doc.AddWarning($"Blok „{block.Name}\": {skipped} entiteta nije modelirano i izostavljeno je iz bloka.");
            }

            var definition = new CadBlockDefinition(block.Name, new CadPoint(block.Origin.X, block.Origin.Y), members);
            blockCache[block.Name] = definition;
            doc.DefineBlock(definition, fromFile: true);
            return definition;
        }

        bool TryModelInsert(Insert insert, int depth, out CadInsert? model, out string? reason)
        {
            model = null;
            if (!IsPlanar(insert, insert.Position.Z, insert.Position.Z, out reason))
            {
                return false;
            }

            double sx = insert.Scale.X, sy = insert.Scale.Y;
            var ax = Math.Abs(sx);
            var ay = Math.Abs(sy);
            if (!double.IsFinite(sx) || !double.IsFinite(sy) || ax < 1e-12 || ay < 1e-12)
            {
                reason = "INSERT s nultim mjerilom";
                return false;
            }

            if (Math.Abs(ax - ay) > 1e-9 * Math.Max(ax, ay))
            {
                reason = "INSERT s neujednačenim mjerilom (X ≠ Y) nije podržan";
                return false;
            }

            var definition = DefinitionOf(insert.Block, depth);
            if (definition is null)
            {
                reason = "INSERT bloka koji se ne može pročitati (anonimni, neispravan naziv ili preduboko ugniježđen)";
                return false;
            }

            // R(rot)·diag(sx, sy): (−,−) = zakret +180°; (+,−) = zrcaljenje po Y; (−,+) = zrcaljenje po Y uz zakret +180°.
            var rotation = insert.Rotation + (sx < 0 ? 180.0 : 0.0);
            rotation = ((rotation % 360.0) + 360.0) % 360.0;
            var mirrored = (sx < 0) != (sy < 0);
            if (sx < 0 && sy < 0)
            {
                mirrored = false;
            }

            model = new CadInsert(0, insert.Layer?.Name ?? CadDocument.DefaultLayerName, definition, new CadPoint(insert.Position.X, insert.Position.Y), ax, rotation, mirrored);
            return true;
        }

        foreach (var e in source.Entities.All)
        {
            if (e is null)
            {
                continue; // netDxf zna vratiti null za zapis koji ne razumije (npr. REGION); sirovo skeniranje ga evidentira
            }

            if (e is Insert insertEntity)
            {
                if (TryModelInsert(insertEntity, 0, out var insertModel, out var insertReason) && insertModel is not null)
                {
                    seenModelled++;
                    doc.Add(ApplyEntityStyle(insertModel, e));
                    doc.RegisterEntityAttributeLoss(EntityAttributesLost(e));
                }
                else
                {
                    flagged++;
                    doc.RegisterUnsupported(new UnsupportedEntity("INSERT", e.Layer?.Name ?? "?", e.Handle, insertReason ?? "INSERT nije modeliran"));
                }

                continue;
            }

            if (hatches.TryGetValue(e, out var hatchOwner))
            {
                seenModelled++;
                if (ReferenceEquals(e, hatchOwner.First))
                {
                    doc.Add(ApplyEntityStyle(hatchOwner.Block, e));
                    doc.RegisterEntityAttributeLoss(EntityAttributesLost(e));
                }

                continue;
            }

            if (vectorTexts.TryGetValue(e, out var textGroup))
            {
                seenModelled++;
                if (ReferenceEquals(e, textGroup.First))
                {
                    doc.Add(ApplyEntityStyle(textGroup.Text, e));
                    doc.RegisterEntityAttributeLoss(EntityAttributesLost(e));
                }

                continue;
            }

            if (e is Spline netSpline && netSpline.Handle is not null)
            {
                netSplineHandles.Add(netSpline.Handle);
            }

            if (!TryModel(e, splines, StyleOf, rotatedDims, out var model, out var reason))
            {
                if (reason is not null)
                {
                    flagged++;
                    doc.RegisterUnsupported(new UnsupportedEntity(TypeNameOf(e), e.Layer?.Name ?? "?", e.Handle, reason));
                }

                continue;
            }

            seenModelled++;
            doc.Add(ApplyEntityStyle(model!, e));
            doc.RegisterEntityAttributeLoss(EntityAttributesLost(e));
        }

        // Izrez 6b: periodicni sirovi zapis koji netDxf nije dao kao entitet ne smije nestati — evidentira se s razlogom.
        foreach (var r in splines.UnpairedPeriodic(netSplineHandles))
        {
            flagged++;
            doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", r.Layer, r.Handle,
                "SPLINE nepodržan: periodički zapis (kod 70 bit 2) bez jednoznačnog para u učitanom crtežu."));
        }

        // Kontrola: broj modeliranih tipova u sirovom skenu (model space) mora odgovarati onome što je netDxf dao,
        // uključujući one izbačene zbog normale/Z (njih evidentiramo). Nesklad = upozorenje, ne tiha promjena.
        step[0] = "check";
        var rawModelled = raw.Count(r => !r.PaperSpace && IsModelledRaw(r));
        if (rawModelled != seenModelled + flagged)
        {
            doc.AddWarning($"Nesklad brojeva entiteta: sirovo skeniranje {rawModelled} (LINE/ARC/CIRCLE/LWPOLYLINE u model spaceu), " +
                           $"pročitano {seenModelled} + označeno nepodržanim {flagged}. Provjeri crtež prije izvoza.");
        }

        step[0] = "raw";
        foreach (var r in raw)
        {
            if (r.PaperSpace && r.Type == "VIEWPORT")
            {
                // Okvir prikaza zadanog layouta (netDxf/AutoCAD ga pišu uvijek) — nije geometrija crteža.
                continue;
            }

            if (r.PaperSpace)
            {
                doc.RegisterUnsupported(new UnsupportedEntity(r.Type, r.Layer, r.Handle, "paper space (CAD prikazuje samo model space)"));
            }
            else if (!IsModelledRaw(r))
            {
                doc.RegisterUnsupported(new UnsupportedEntity(r.Type, r.Layer, r.Handle, ReasonFor(r.Type)));
            }
        }

        // Ucitani crtez nije izmjena korisnika: trenutna revizija je spremljena.
        doc.MarkSaved(doc.Revision);
        return doc;
    }

    /// <summary>
    /// LINE/ARC/CIRCLE/LWPOLYLINE, te „stari" 2D POLYLINE (netDxf ga čita kao Polyline2D; spike R-4: vrhovi isti).
    /// POLYLINE s oznakama 3D/mreža/polyface ili krivuljnim ugađanjem (bitovi 2, 4, 8, 16, 64) nije modeliran.
    /// </summary>
    internal static bool IsModelledRaw(RawDxfEntity r)
        => Modelled.Contains(r.Type) || (r.Type == "POLYLINE" && (r.Flags & (2 | 4 | 8 | 16 | 64)) == 0);

    private static string ReasonFor(string type) => type switch
    {
        "REGION" or "3DSOLID" or "BODY" => "ACIS tijelo — CAD ga ne modelira i netDxf ga ne zapisuje (spike R-4)",
        _ => "tip nije modeliran u CAD-u (C1)",
    };

    /// <summary>
    /// Izrez „gubitak atributa": atributi entiteta koje model ne cuva. Eksplicitna vrijednost JEDNAKA ucinkovitoj vrijednosti sloja
    /// nije gubitak. ByBlock i 24-bitna boja se NE svode na vrijednost (ucinak nije utvrdiv) — prijavljuje se samo da se eksplicitno
    /// zadan atribut ne prenosi. Sve se odnosi na modelirane entitete.
    /// </summary>
    private static List<string> EntityAttributesLost(EntityObject e)
    {
        // Boja (ACI), podržani tip linije, debljina i mjerilo tipa linije entiteta sada se ČUVAJU u modelu (ApplyEntityStyle).
        // Gubitak ostaje samo za ono što model ne zna: 24-bitna boja, ByBlock i tipovi linije izvan podržanog popisa.
        var lost = new List<string>();

        var color = e.Color;
        if (color.UseTrueColor)
        {
            lost.Add("boja (24-bitna)");
        }
        else if (color.IsByBlock)
        {
            lost.Add("boja (ByBlock)");
        }

        var lt = e.Linetype?.Name;
        if (lt is not null && !string.Equals(lt, "ByLayer", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(lt, "ByBlock", StringComparison.OrdinalIgnoreCase))
            {
                lost.Add("tip linije (ByBlock)");
            }
            else if (CadEntityStyle.CanonicalLinetype(lt) is null)
            {
                lost.Add("tip linije");
            }
        }

        if (e.Lineweight == Lineweight.ByBlock)
        {
            lost.Add("debljina (ByBlock)");
        }

        if (!e.IsVisible)
        {
            lost.Add("nevidljiv entitet");
        }

        return lost;
    }

    /// <summary>Prenosi boju (ACI), podržani tip linije, debljinu i mjerilo tipa linije entiteta u model; ByLayer/ByBlock/nepodržano ostaje ByLayer.</summary>
    private static CadEntity ApplyEntityStyle(CadEntity model, EntityObject e)
    {
        var color = e.Color;
        var colorIndex = color.UseTrueColor || color.IsByBlock || color.IsByLayer || color.Index is < 1 or > 255
            ? CadEntity.ByLayerColor
            : color.Index;
        var linetype = CadEntityStyle.CanonicalLinetype(e.Linetype?.Name) ?? CadEntity.ByLayerLinetype;
        var weight = e.Lineweight == Lineweight.ByLayer || e.Lineweight == Lineweight.ByBlock ? CadEntity.ByLayerLineweight : (int)e.Lineweight;
        var scale = double.IsFinite(e.LinetypeScale) && e.LinetypeScale > 0 ? e.LinetypeScale : 1.0;
        return model with { Color = colorIndex, Linetype = linetype, Lineweight = weight, LinetypeScale = scale };
    }

    /// <summary>Svojstva sloja koja CadLayer ne cuva (samo 24-bitna boja; tip linije, debljina i ispis se čuvaju).</summary>
    private static List<string> LayerAttributesLost(netDxf.Tables.Layer l)
    {
        var lost = new List<string>();
        if (l.Color?.UseTrueColor == true)
        {
            lost.Add("24-bitna boja sloja");
        }

        return lost;
    }

    // netDxf ne vraća REGION, a SPLINE/HATCH/... se u CAD ne modeliraju: TryModel prihvaća samo modelirane tipove;
    // za ostale vraća false BEZ razloga jer ih bilježi sirovo skeniranje (jedan zapis po entitetu, bez duplikata).
    private static bool TryModel(EntityObject e, SplineContext splines, Func<netDxf.Tables.DimensionStyle, CadDimStyle> styleOf, IReadOnlyDictionary<string, double> rotatedDims, out CadEntity? model, out string? reason)
    {
        model = null;
        reason = null;
        var layer = e.Layer?.Name ?? CadDocument.DefaultLayerName;

        switch (e)
        {
            case Dimension dimension:
                return CadDimDxf.TryRead(dimension, layer, styleOf, rotatedDims, out model, out reason);

            case Line line:
                if (!IsPlanar(e, line.StartPoint.Z, line.EndPoint.Z, out reason))
                {
                    return false;
                }

                model = new CadLine(0, layer, new CadPoint(line.StartPoint.X, line.StartPoint.Y), new CadPoint(line.EndPoint.X, line.EndPoint.Y));
                return true;

            case Arc arc:
                if (!IsPlanar(e, arc.Center.Z, arc.Center.Z, out reason))
                {
                    return false;
                }

                model = new CadArc(0, layer, new CadPoint(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle, arc.EndAngle);
                return true;

            case netDxf.Entities.Point point:
                if (!IsPlanar(e, point.Position.Z, point.Position.Z, out reason))
                {
                    return false;
                }

                model = new CadPointMark(0, layer, new CadPoint(point.Position.X, point.Position.Y));
                return true;

            case Circle circle:
                if (!IsPlanar(e, circle.Center.Z, circle.Center.Z, out reason))
                {
                    return false;
                }

                model = new CadCircle(0, layer, new CadPoint(circle.Center.X, circle.Center.Y), circle.Radius);
                return true;

            case Ellipse ellipse:
                if (!IsPlanar(e, ellipse.Center.Z, ellipse.Center.Z, out reason))
                {
                    return false;
                }

                return TryModelEllipse(ellipse, layer, out model, out reason);

            case Spline spline:
                return TryModelSpline(spline, layer, splines, out model, out reason);

            case netDxf.Entities.Text netText:
                return TryModelText(netText, layer, out model, out reason);

            case netDxf.Entities.MText netMText:
                return TryModelMText(netMText, layer, out model, out reason);

            case netDxf.Entities.XLine xline:
                return TryModelGuide(e, xline.Origin, xline.Direction, isRay: false, layer, out model, out reason);

            case netDxf.Entities.Ray ray:
                return TryModelGuide(e, ray.Origin, ray.Direction, isRay: true, layer, out model, out reason);

            case Polyline2D poly:
                if (!IsPlanar(e, poly.Elevation, poly.Elevation, out reason))
                {
                    return false;
                }

                model = new CadPolyline(0, layer,
                    [.. poly.Vertexes.Select(v => new CadVertex(v.Position.X, v.Position.Y, v.Bulge, Math.Max(v.StartWidth, 0), Math.Max(v.EndWidth, 0)))], poly.IsClosed);
                return true;

            default:
                return false;
        }
    }

    /// <summary>TEXT: položaj, visina, zakret, faktor širine, nagib, poravnanje i font stila. Razvučeni (Fit/Aligned) tekst se čita kao lijevo poravnat.</summary>
    private static bool TryModelText(netDxf.Entities.Text t, string layer, out CadEntity? model, out string? reason)
    {
        model = null;
        if (!IsPlanar(t, t.Position.Z, t.Position.Z, out reason))
        {
            return false;
        }

        var (h, v) = CadDxfText.FromAlignment(t.Alignment);
        model = new CadText(
            0, layer, new CadPoint(t.Position.X, t.Position.Y), t.Value ?? string.Empty, t.Height, t.Rotation, CadDxfText.FamilyOf(t.Style),
            t.WidthFactor, t.ObliqueAngle, h, v);
        return true;
    }

    /// <summary>MTEXT: položaj, visina, zakret, širina okvira, razmak redaka, točka prihvata i font stila; oblikovni kodovi se odbacuju (PlainText).</summary>
    private static bool TryModelMText(netDxf.Entities.MText t, string layer, out CadEntity? model, out string? reason)
    {
        model = null;
        if (!IsPlanar(t, t.Position.Z, t.Position.Z, out reason))
        {
            return false;
        }

        var (h, v) = CadDxfText.FromAttachment(t.AttachmentPoint);
        model = new CadText(
            0, layer, new CadPoint(t.Position.X, t.Position.Y), t.PlainText(), t.Height, t.Rotation, CadDxfText.FamilyOf(t.Style),
            1.0, 0.0, h, v, IsMulti: true, BoxWidth: t.RectangleWidth, LineSpacing: t.LineSpacingFactor);
        return true;
    }

    /// <summary>XLINE/RAY (konstrukcijska linija): ishodište i smjer u ravnini XY; smjer se normalizira.</summary>
    private static bool TryModelGuide(EntityObject e, Vector3 origin, Vector3 direction, bool isRay, string layer, out CadEntity? model, out string? reason)
    {
        model = null;
        if (!IsPlanar(e, origin.Z, origin.Z, out reason))
        {
            return false;
        }

        var length = Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y));
        if (!double.IsFinite(length) || length < Tol || Math.Abs(direction.Z) > Tol * Math.Max(1.0, length))
        {
            reason = (isRay ? "RAY" : "XLINE") + " s neispravnim smjerom (nula ili izvan ravnine XY)";
            return false;
        }

        model = new CadConstructionLine(0, layer, new CadPoint(origin.X, origin.Y), new CadPoint(direction.X / length, direction.Y / length), isRay);
        return true;
    }

    /// <summary>
    /// netDxf Ellipse: pune duljine osi, rotacija u stupnjevima, granice luka kao POLARNI kutovi u stupnjevima
    /// (isto tumačenje kao u uvozu, test T-E1). Pretvara se u DXF oblik: vektor velike osi, omjer i parametri t.
    /// </summary>
    private static bool TryModelEllipse(Ellipse ellipse, string layer, out CadEntity? model, out string? reason)
    {
        model = null;
        reason = null;
        var a = ellipse.MajorAxis / 2.0;
        var b = ellipse.MinorAxis / 2.0;
        if (!double.IsFinite(a) || !double.IsFinite(b) || !(a > Tol) || !(b > Tol) || b > a * (1 + Tol))
        {
            reason = "ELLIPSE s neispravnim osima (nula, nije konačno ili mala os veća od velike)";
            return false;
        }

        var rot = ellipse.Rotation * Math.PI / 180.0;
        var major = new CadPoint(a * Math.Cos(rot), a * Math.Sin(rot));
        var ratio = Math.Min(1.0, b / a);
        double start = 0;
        double end = 2 * Math.PI;
        if (!ellipse.IsFullEllipse)
        {
            start = ToParameter(ellipse.StartAngle, a, b);
            end = ToParameter(ellipse.EndAngle, a, b);
            if (end <= start)
            {
                end += 2 * Math.PI;
            }
        }

        model = new CadEllipse(0, layer, new CadPoint(ellipse.Center.X, ellipse.Center.Y), major, ratio, start, end);
        return true;
    }

    /// <summary>
    /// SPLINE (izrez 6a neperiodicni, izrez 6b periodicni). Periodicnost se odlucuje iz SIROVOG zapisa (kod 70 bit 2), nikad iz
    /// netDxf-a koji periodicni zapis moze preoblikovati (nalaz S1). PERIODICNI se gradi iz sirovih podataka „jedan period"
    /// (isti put kao uvoz POSLA: standardni NurbsCurve.TryCreate, zatvoreno uzorkovanje); netDxf geometrija se za njih nikad ne koristi. Sve sto se ne moze
    /// dokazati (nema jednoznacnog para, stupanj/sloj se ne podudaraju, neispravni sirovi ili matematicki podaci, fit-tocke bez
    /// kontrolnih, Z != 0, normala != +Z, vise od 4096 tetiva) ostaje NEPODRZANO s konkretnim razlogom; nista se ne crta skraceno.
    /// </summary>
    private static bool TryModelSpline(Spline spline, string layer, SplineContext context, out CadEntity? model, out string? reason)
    {
        model = null;
        var raw = context.Find(spline.Handle);
        if (raw is null && (context.AnyPeriodic || spline.IsClosedPeriodic))
        {
            reason = "SPLINE nepodržan: ne može se jednoznačno povezati sa sirovim zapisom, a crtež sadrži periodički SPLINE.";
            return false;
        }

        if (raw is not null && (raw.Flags & 2) != 0)
        {
            return TryModelPeriodic(spline, raw, layer, out model, out reason);
        }

        if (spline.IsClosedPeriodic)
        {
            reason = "SPLINE nepodržan: proturječni podaci (netDxf periodičan, sirovi zapis nije).";
            return false;
        }

        var controlPoints = (spline.ControlPoints ?? []).ToArray();
        var maxZ = 0.0;
        foreach (var p in controlPoints)
        {
            maxZ = Math.Max(maxZ, Math.Abs(p.Z));
        }

        if (!IsPlanar(spline, maxZ, maxZ, out reason))
        {
            return false;
        }

        if (controlPoints.Length == 0)
        {
            reason = "SPLINE nepodržan: nema kontrolnih točaka (samo fit-točke).";
            return false;
        }

        var xyz = new double[controlPoints.Length * 3];
        for (var i = 0; i < controlPoints.Length; i++)
        {
            xyz[3 * i] = controlPoints[i].X;
            xyz[(3 * i) + 1] = controlPoints[i].Y;
            xyz[(3 * i) + 2] = controlPoints[i].Z;
        }

        var knots = (spline.Knots ?? []).ToArray();
        var weights = NonUnitWeights((spline.Weights ?? []).ToArray());
        if (!Inostvor.Import.Common.SplineSampler.TrySample(spline.Degree, knots, xyz, weights, out var xy, out var problem))
        {
            reason = "SPLINE nepodržan: " + (problem ?? "odbijen") + " Ništa nije nacrtano skraćeno.";
            return false;
        }

        var closed = raw is not null ? (raw.Flags & 1) != 0 : spline.IsClosed;
        model = new CadSpline(0, layer, spline.Degree, knots,
            [.. controlPoints.Select(p => new CadPoint(p.X, p.Y))], weights, closed, ToPoints(xy),
            Inostvor.Import.Common.SplineSampler.ChordTolerance);
        reason = null;
        return true;
    }

    private static bool TryModelPeriodic(Spline spline, RawDxfEntity raw, string layer, out CadEntity? model, out string? reason)
    {
        model = null;
        var data = raw.Spline;
        if (data is null || data.Problem is not null)
        {
            reason = "SPLINE nepodržan: periodički zapis nije valjan (" + (data?.Problem ?? "podaci nedostaju") + ").";
            return false;
        }

        if (data.Degree != spline.Degree || !string.Equals(raw.Layer, layer, StringComparison.OrdinalIgnoreCase))
        {
            reason = "SPLINE nepodržan: periodički zapis se ne može jednoznačno povezati (stupanj/sloj).";
            return false;
        }

        var maxZ = 0.0;
        for (var i = 2; i < data.PointsXyz.Length; i += 3)
        {
            maxZ = Math.Max(maxZ, Math.Abs(data.PointsXyz[i]));
        }

        if (!IsPlanar(spline, maxZ, maxZ, out reason))
        {
            return false;
        }

        var weights = NonUnitWeights(data.Weights);
        // Kao u JOB-u (PeriodicSplineResolver P3): DXF periodicni zapis je STANDARDNI NURBS (n + p + 1 cvorova), zatvoren po zastavici.
        if (!Inostvor.Import.Common.SplineSampler.TrySample(data.Degree!.Value, data.Knots, data.PointsXyz, weights, out var xy, out var problem, closed: true))
        {
            reason = "SPLINE nepodržan: " + (problem ?? "odbijen") + " Ništa nije nacrtano skraćeno.";
            return false;
        }

        var control = new CadPoint[data.PointsXyz.Length / 3];
        for (var i = 0; i < control.Length; i++)
        {
            control[i] = new CadPoint(data.PointsXyz[3 * i], data.PointsXyz[(3 * i) + 1]);
        }

        model = new CadSpline(0, layer, data.Degree.Value, data.Knots, control, weights, true, ToPoints(xy),
            Inostvor.Import.Common.SplineSampler.ChordTolerance, Periodic: true);
        reason = null;
        return true;
    }

    /// <summary>Sve težine 1 (ili nema težina) = neracionalni (isto pravilo kao NurbsCurve.TryCreate); inace kopija.</summary>
    private static double[]? NonUnitWeights(double[] weights)
        => weights.Length > 0 && weights.Any(x => x != 1.0) ? weights : null;

    private static CadPoint[] ToPoints(double[] xy)
    {
        var points = new CadPoint[xy.Length / 2];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new CadPoint(xy[2 * i], xy[(2 * i) + 1]);
        }

        return points;
    }

    /// <summary>Sirovi SPLINE zapisi modela po handleu (jednoznacan par) i zastavica „u crtezu postoji periodicni".</summary>
    private sealed class SplineContext
    {
        private readonly Dictionary<string, RawDxfEntity> _byHandle;
        private readonly List<RawDxfEntity> _periodic;

        private SplineContext(Dictionary<string, RawDxfEntity> byHandle, List<RawDxfEntity> periodic)
        {
            _byHandle = byHandle;
            _periodic = periodic;
        }

        public bool AnyPeriodic => _periodic.Count > 0;

        /// <summary>
        /// Periodicni sirovi zapisi s handleom koje netDxf NIJE dao kao entitet (ne postoji netDxf spline s tim handleom). Zapisi bez
        /// handlea i s dvostrukim handleom pokriveni su netDxf entitetima koji se odbijaju pojedinacno, pa se ovdje ne broje dvaput.
        /// </summary>
        public IEnumerable<RawDxfEntity> UnpairedPeriodic(HashSet<string> netHandles)
            => _periodic.Where(r => r.Handle is not null && !netHandles.Contains(r.Handle));

        public static SplineContext Create(IReadOnlyList<RawDxfEntity> raw)
        {
            var groups = raw.Where(r => !r.PaperSpace && r.Type == "SPLINE").ToList();
            var unique = groups
                .Where(r => r.Handle is not null)
                .GroupBy(r => r.Handle!, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            return new SplineContext(unique, [.. groups.Where(r => (r.Flags & 2) != 0)]);
        }

        public RawDxfEntity? Find(string? handle)
            => handle is not null && _byHandle.TryGetValue(handle, out var r) ? r : null;
    }

    /// <summary>Polarni kut θ (stupnjevi, lokalni okvir elipse) → parametar t = atan2(a·sin θ, b·cos θ).</summary>
    private static double ToParameter(double polarDegrees, double a, double b)
    {
        var theta = polarDegrees * Math.PI / 180.0;
        return Math.Atan2(a * Math.Sin(theta), b * Math.Cos(theta));
    }

    private static bool IsPlanar(EntityObject e, double z1, double z2, out string? reason)
    {
        reason = null;
        var n = e.Normal;
        if (Math.Abs(n.X) > Tol || Math.Abs(n.Y) > Tol || n.Z < 1 - Tol)
        {
            reason = "normala OCS nije +Z — CAD ne modelira zrcaljene/nagnute entitete";
            return false;
        }

        if (Math.Abs(z1) > Tol || Math.Abs(z2) > Tol)
        {
            reason = "koordinata Z ≠ 0 — CAD je 2D";
            return false;
        }

        return true;
    }

    private static string TypeNameOf(EntityObject e) => e switch
    {
        Line => "LINE",
        Arc => "ARC",
        Circle => "CIRCLE",
        Polyline2D => "LWPOLYLINE",
        Ellipse => "ELLIPSE",
        Spline => "SPLINE",
        Dimension => "DIMENSION",
        _ => e.Type.ToString(),
    };
}
