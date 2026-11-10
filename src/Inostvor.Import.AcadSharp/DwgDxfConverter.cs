using ACadSharp.IO;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// DWG → DXF za CAD modul (otvaranje DWG-a u pregledniku). Isti čitač, konfiguracija, pravila grešaka i opseg verzija kao
/// uvoz u JOB (R3-D11, R3-D12); izvorni DWG se samo čita.
/// </summary>
public static class DwgDxfConverter
{
    /// <summary>Pretvara <paramref name="dwgPath"/> u novu DXF datoteku <paramref name="dxfPath"/>. Vraća null ili tekst greške.</summary>
    public static string? ConvertToDxf(string dwgPath, string dxfPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dwgPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(dxfPath);
        try
        {
            var header = ReadHeaderVersion(dwgPath);
            if (header is not null && !SupportedCodes.Contains(header))
            {
                return $"DWG verzija {header} ({AutoCadName(header)}) nije podržana — podržane su AutoCAD R14 do 2018 (AC1014–AC1032). " +
                    "Otvorite crtež u AutoCADu i spremite ga kao noviji DWG ili kao DXF.";
            }

            var readPhase = Inostvor.Kernel.OpenProfile.Phase("DWG čitanje (ACadSharp DwgReader)");
            var (doc, errors) = AcadSharpImporter.Read(dwgPath);
            readPhase.Dispose();
            if (Inostvor.Kernel.OpenProfile.Enabled)
            {
                Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant(
                    $"DWG: veličina datoteke {new FileInfo(dwgPath).Length / 1048576.0:F1} MB, entiteta u modelu {doc.Entities.Count}, blokova {doc.BlockRecords.Count}, slojeva {doc.Layers.Count}, grešaka čitača {errors.Count}"));
            }

            if (errors.Count > 0)
            {
                return FormattableString.Invariant(
                    $"DWG nije pouzdano pročitan ({errors.Count} grešaka čitača; prva: {errors[0]}).");
            }

            var version = doc.Header.Version;
            if (!AcadSharpImporter.SupportedVersions.Contains(version))
            {
                return FormattableString.Invariant($"DWG verzija '{version}' nije podržana (podržano: AC1014 do AC1032).");
            }

            // XDATA se prenosi (Vector Text se po njemu ponovno sastavlja u uređiv objekt); pogled dolazi iz VPORT *Active.
            using (Inostvor.Kernel.OpenProfile.Phase("DWG→DXF zapis privremene datoteke (ACadSharp DxfWriter)"))
            {
                DxfWriter.Write(dxfPath, doc, false, new DxfWriterConfiguration { WriteXData = true }, null);
            }

            if (Inostvor.Kernel.OpenProfile.Enabled)
            {
                Inostvor.Kernel.OpenProfile.Note(FormattableString.Invariant($"privremeni DXF: {new FileInfo(dxfPath).Length / 1048576.0:F1} MB"));
            }

            return null;
        }
        catch (Exception ex)
        {
            return "Greška pri čitanju DWG-a: " + ex.Message;
        }
    }

    private static readonly HashSet<string> SupportedCodes = new(StringComparer.Ordinal)
        { "AC1014", "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

    private static string? ReadHeaderVersion(string path)
    {
        var buffer = new byte[6];
        using var stream = File.OpenRead(path);
        return stream.Read(buffer, 0, 6) == 6 && buffer[0] == (byte)'A' && buffer[1] == (byte)'C'
            ? System.Text.Encoding.ASCII.GetString(buffer)
            : null;
    }

    private static string AutoCadName(string code) => code switch
    {
        "AC1006" => "AutoCAD R10",
        "AC1009" => "AutoCAD R11/R12",
        "AC1012" => "AutoCAD R13",
        _ => "stariji/nepoznat format",
    };
}
