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
/// <see cref="Sha256"/> je hash STVARNO zapisane i provjerene odredišne datoteke (samo pri uspjehu).
/// </summary>
public sealed record CadWriteResult(bool Success, string? Error, IReadOnlyList<string> Warnings, string? Sha256 = null);

/// <summary>Završna zamjena privremene datoteke odredišnom. Odvojeno radi determinističkog testiranja neuspjeha (ubrizgavanje greške).</summary>
internal interface ICadFileCommitter
{
    void Commit(string tempPath, string destinationPath);
}

/// <summary>
/// Zadana zamjena: novo/prazno odredište (npr. prazna datoteka koju stvara FileSavePicker) -> premještanje; postojeće ne-prazno odredište ->
/// <c>File.Replace</c> uz sigurnosnu kopiju. Ako zamjena ne uspije, provjerava se je li odredište ostalo kakvo je bilo, a inače se vraća iz kopije.
/// Običan <c>File.Move</c> nije jamstvo očuvanja postojeće datoteke pri svim pogreškama, zato se ovdje nikad ne koristi nad postojećim sadržajem.
/// </summary>
internal sealed class AtomicFileCommitter : ICadFileCommitter
{
    public void Commit(string tempPath, string destinationPath)
    {
        var info = new FileInfo(destinationPath);
        if (!info.Exists || info.Length == 0)
        {
            File.Move(tempPath, destinationPath, overwrite: true);
            return;
        }

        var originalHash = CadBoundFile.TryHash(destinationPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? ".";
        var backup = Path.Combine(directory, "." + Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".bak");
        try
        {
            File.Replace(tempPath, destinationPath, backup, ignoreMetadataErrors: true);
        }
        catch
        {
            RestoreIfNeeded(destinationPath, backup, originalHash);
            throw;
        }

        TryDelete(backup);
    }

    private static void RestoreIfNeeded(string destination, string backup, string? originalHash)
    {
        try
        {
            if (!File.Exists(backup))
            {
                return;
            }

            var current = CadBoundFile.TryHash(destination);
            if (current is null || !string.Equals(current, originalHash, StringComparison.Ordinal))
            {
                File.Move(backup, destination, overwrite: true);
            }
            else
            {
                File.Delete(backup);
            }
        }
        catch (IOException)
        {
            // najbolji pokusaj: izvorna greska zamjene se i dalje prijavljuje
        }
        catch (UnauthorizedAccessException)
        {
            // najbolji pokusaj
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // best-effort
        }
        catch (UnauthorizedAccessException)
        {
            // best-effort
        }
    }
}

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
        bool acknowledgeExternalChange = false)
        => WriteCore(document, destinationPath, acknowledgeUnsupported, version, mode, acknowledgeExternalChange, new AtomicFileCommitter());

    internal static CadWriteResult WriteCore(
        CadDocument document,
        string destinationPath,
        bool acknowledgeUnsupported,
        CadDxfVersion version,
        CadSaveMode mode,
        bool acknowledgeExternalChange,
        ICadFileCommitter committer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(committer);

        var assessment = CadExportPolicy.Assess(document, destinationPath);
        if (!assessment.Allowed)
        {
            return new CadWriteResult(false, assessment.RefusalReason, []);
        }

        if (mode == CadSaveMode.Save)
        {
            if (document.FilePath is null)
            {
                return new CadWriteResult(false, "Dokument nije vezan uz datoteku; koristi Spremi kao.", assessment.Warnings);
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(Path.GetFullPath(destinationPath), document.FilePath, comparison))
            {
                return new CadWriteResult(false, "Spremi piše samo u vezanu datoteku; za drugu putanju koristi Spremi kao.", assessment.Warnings);
            }

            var bound = CadBoundFile.Check(document);
            if ((bound is CadBoundFileState.Missing or CadBoundFileState.Changed) && !acknowledgeExternalChange)
            {
                return new CadWriteResult(false,
                    "Vezana datoteka je izmijenjena izvana ili više ne postoji; prepisivanje zahtijeva izričitu potvrdu.", assessment.Warnings);
            }
        }

        if (assessment.RequiresAcknowledgement && !acknowledgeUnsupported)
        {
            return new CadWriteResult(false,
                document.HasUnsupported
                    ? "Crtež sadrži entitete koje CAD ne modelira; izvoz zahtijeva izričitu potvrdu gubitka."
                    : "Izvoz ne prenosi atribute koje CAD ne čuva (boja, tip linije, debljina ...); zahtijeva izričitu potvrdu gubitka.",
                assessment.Warnings);
        }

        // Revizija se snima PRIJE zapisa: izmjena nastala tijekom zapisa ne smije se oznaciti spremljenom.
        var revisionAtStart = document.Revision;

        // Jedinstveno ime u istoj mapi (isti volumen). Postojeći crtež na odredištu ostaje netaknut dok zapis ne uspije;
        // tuđa/stara privremena datoteka se nikad ne dira.
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? ".";
        var temp = Path.Combine(directory, "." + Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        string hash;
        try
        {
            var dxf = Build(document, version);
            if (!dxf.Save(temp))
            {
                TryDelete(temp);
                return new CadWriteResult(false, "netDxf nije zapisao datoteku.", assessment.Warnings);
            }

            hash = CadBoundFile.TryHash(temp) ?? throw new IOException("Privremena datoteka nije čitljiva.");
            committer.Commit(temp, destinationPath);

            var written = CadBoundFile.TryHash(destinationPath);
            if (!string.Equals(written, hash, StringComparison.Ordinal))
            {
                throw new IOException("Zapisana datoteka ne odgovara privremenoj (provjera SHA-256 nije prošla).");
            }
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            return new CadWriteResult(false, "Izvoz nije uspio: " + ex.Message, assessment.Warnings);
        }

        // Stanje dokumenta se mijenja tek ovdje, jednim atomarnim pozivom, i samo za Spremi / Spremi kao.
        if (mode != CadSaveMode.ExportCopy)
        {
            document.MarkSavedTo(destinationPath, revisionAtStart, hash);
        }

        return new CadWriteResult(true, null, assessment.Warnings, hash);
    }

    private static DxfDocument Build(CadDocument document, CadDxfVersion version)
    {
        // Izrez 6a: SPLINE se u CAD-u samo cita/prikazuje. Zapis nije dokazan (spike R-4: netDxf mijenja geometriju), a
        // pretvorba u polilinije bi tiho zamijenila krivulju — zato IZRIJEKOM odbijamo, nikad ne izostavljamo ni ne pretvaramo.
        var splines = document.Entities.OfType<CadSpline>().Count();
        if (splines > 0)
        {
            throw new NotSupportedException(
                $"Izvoz SPLINE entiteta (×{splines}) nije podržan; CAD ih za sada samo prikazuje. Izvoz je odbijen u cijelosti.");
        }

        var dxf = new DxfDocument(Map(version));
        foreach (var l in document.Layers)
        {
            var isDefault = string.Equals(l.Name, CadDocument.DefaultLayerName, StringComparison.Ordinal);
            var layer = isDefault ? dxf.Layers[CadDocument.DefaultLayerName] : new Layer(l.Name);
            layer.Color = new AciColor((short)l.ColorIndex);
            layer.IsVisible = l.Visible;
            layer.IsLocked = l.Locked;
            layer.IsFrozen = l.Frozen;
            if (!isDefault)
            {
                dxf.Layers.Add(layer);
            }
        }

        foreach (var e in document.Entities)
        {
            var layer = dxf.Layers[e.Layer];
            EntityObject entity = e switch
            {
                CadLine l => new Line(new Vector2(l.Start.X, l.Start.Y), new Vector2(l.End.X, l.End.Y)),
                CadArc a => new Arc(new Vector2(a.Center.X, a.Center.Y), a.Radius, a.StartAngle, a.EndAngle),
                CadCircle c => new Circle(new Vector2(c.Center.X, c.Center.Y), c.Radius),
                CadEllipse el => BuildEllipse(el),
                CadPolyline p => new Polyline2D(p.Vertices.Select(v => new Polyline2DVertex(v.X, v.Y, v.Bulge)).ToList(), p.Closed),
                _ => throw new NotSupportedException("Nepoznat CAD entitet: " + e.TypeName),
            };
            entity.Layer = layer;
            dxf.Entities.Add(entity);
        }

        return dxf;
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

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // best-effort čišćenje privremene datoteke
        }
    }
}
