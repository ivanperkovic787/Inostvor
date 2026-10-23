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
    private static readonly HashSet<string> Modelled = new(StringComparer.Ordinal) { "LINE", "ARC", "CIRCLE", "LWPOLYLINE", "ELLIPSE" };

    private const double Tol = 1e-9;

    public static CadReadResult Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return new CadReadResult(null, "Datoteka se ne može pročitati: " + ex.Message);
        }

        if (DxfEntityScanner.IsBinary(bytes))
        {
            return new CadReadResult(null, "Binarni DXF nije podržan u CAD-u (nepodržani entiteti ne bi se mogli evidentirati).");
        }

        DxfDocument source;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            source = DxfDocument.Load(stream);
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException is null ? string.Empty : " / " + ex.InnerException.Message;
            return new CadReadResult(null, "DXF se ne može učitati (stariji DXF R12 nije podržan u CAD-u; zasebna faza F6): " + ex.Message + inner);
        }

        try
        {
            return new CadReadResult(Build(path, source, DxfEntityScanner.Scan(bytes)), null);
        }
        catch (Exception ex)
        {
            return new CadReadResult(null, "Pretvorba DXF-a u CAD model nije uspjela: " + ex.Message + " [korak: " + ex.Data["step"] + "] @ " + FirstFrames(ex));
        }
    }

    private static string FirstFrames(Exception ex)
        => string.Join(" | ", (ex.StackTrace ?? string.Empty).Split('\n').Take(3).Select(l => l.Trim()));

    private static CadDocument Build(string path, DxfDocument source, IReadOnlyList<RawDxfEntity> raw)
    {
        var step = new string[1];
        try
        {
            return BuildCore(path, source, raw, step);
        }
        catch (Exception ex)
        {
            ex.Data["step"] = step[0];
            throw;
        }
    }

    private static CadDocument BuildCore(string path, DxfDocument source, IReadOnlyList<RawDxfEntity> raw, string[] step)
    {
        step[0] = "doc";
        var doc = new CadDocument(path);
        step[0] = "layers";

        foreach (var l in source.Layers)
        {
            if (l is null)
            {
                continue;
            }

            var layer = new CadLayer(l.Name, l.Color.Index, l.IsVisible, l.IsLocked, l.IsFrozen);
            if (doc.FindLayer(layer.Name) is null)
            {
                doc.AddLayer(layer);
            }
            else
            {
                doc.UpdateLayer(layer);
            }
        }

        step[0] = "entities";
        var seenModelled = 0;
        var flagged = 0;
        foreach (var e in source.Entities.All)
        {
            if (e is null)
            {
                continue; // netDxf zna vratiti null za zapis koji ne razumije (npr. REGION); sirovo skeniranje ga evidentira
            }

            if (!TryModel(e, out var model, out var reason))
            {
                if (reason is not null)
                {
                    flagged++;
                    doc.RegisterUnsupported(new UnsupportedEntity(TypeNameOf(e), e.Layer?.Name ?? "?", e.Handle, reason));
                }

                continue;
            }

            seenModelled++;
            doc.Add(model!);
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
        "SPLINE" => "SPLINE — nije modeliran; zatvoreni/periodički mijenja geometriju pri zapisu (spike R-4), očuvanje nije dokazano",
        _ => "tip nije modeliran u CAD-u (C1)",
    };

    // netDxf ne vraća REGION, a SPLINE/HATCH/... se u CAD ne modeliraju: TryModel prihvaća samo modelirane tipove;
    // za ostale vraća false BEZ razloga jer ih bilježi sirovo skeniranje (jedan zapis po entitetu, bez duplikata).
    private static bool TryModel(EntityObject e, out CadEntity? model, out string? reason)
    {
        model = null;
        reason = null;
        var layer = e.Layer?.Name ?? CadDocument.DefaultLayerName;

        switch (e)
        {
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

            case Polyline2D poly:
                if (!IsPlanar(e, poly.Elevation, poly.Elevation, out reason))
                {
                    return false;
                }

                model = new CadPolyline(0, layer,
                    [.. poly.Vertexes.Select(v => new CadVertex(v.Position.X, v.Position.Y, v.Bulge))], poly.IsClosed);
                return true;

            default:
                return false;
        }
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
        _ => e.Type.ToString(),
    };
}
