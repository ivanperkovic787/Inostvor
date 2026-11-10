namespace Inostvor.Cad.Dxf;

/// <summary>
/// Čita DWG u CAD model: pretvarač (DWG adapter) → privremeni DXF → <see cref="CadDxfReader"/>. Time CAD dobiva isto
/// modeliranje i evidenciju nepodržanih entiteta kao za DXF. Izvorni DWG se samo čita; privremeni DXF se uvijek briše.
/// <see cref="CadDocument.SourcePath"/> je DWG, pa ga zaštita izvornika čuva od prepisivanja.
/// </summary>
internal static class DwgCadReader
{
    public static CadReadResult Read(string path, Func<string, string, string?>? convert)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (convert is null)
        {
            return new CadReadResult(null, "DWG nije podržan u ovoj konfiguraciji (nema DWG pretvarača).");
        }

        if (!File.Exists(path))
        {
            return new CadReadResult(null, "Datoteka ne postoji: " + path);
        }

        var temp = Path.Combine(Path.GetTempPath(), "inostvor-dwg-" + Guid.NewGuid().ToString("N") + ".dxf");
        try
        {
            string? error;
            using (Inostvor.Kernel.OpenProfile.Phase("DWG → privremeni DXF (pretvarač, ukupno)"))
            {
                error = convert(path, temp);
            }

            if (error is not null)
            {
                return new CadReadResult(null, error);
            }

            CadReadResult result;
            using (Inostvor.Kernel.OpenProfile.Phase("privremeni DXF → CAD model (CadDxfReader, ukupno)"))
            {
                result = CadDxfReader.Read(temp, path);
            }
            if (result.Document is not null)
            {
                result.Document.AddWarning("Učitano iz DWG-a (preko privremenog DXF-a). Izvorni DWG se ne mijenja; spremanje je moguće kao DXF ili DWG (AutoCAD 2004).");
                result.Document.MarkSaved(result.Document.Revision);
            }

            return result;
        }
        catch (Exception ex)
        {
            return new CadReadResult(null, "DWG se ne može učitati: " + ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
