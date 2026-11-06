using System.Globalization;
using ACadSharp.IO;
using Acs = ACadSharp;

namespace Inostvor.Cad.Dwg;

/// <summary>
/// DWG Save As v1 (<see cref="ICadDocumentSaver"/>): SAMO AC1018 (AutoCAD 2004). Tijek je postojeći <see cref="CadSavePipeline"/>
/// (privremena datoteka u istoj mapi, SHA-256, atomarna zamjena s povratom); ovdje je samo serijalizacija:
/// model → ACadSharp dokument → tok u memoriji → privremena datoteka → ponovno čitanje i usporedba s modelom.
/// Kote i SPLINE koji se ne može zapisati ODBIJAJU se; nepodržani objekti i atributi koji se gube traže izričitu potvrdu (kao u DXF-u).
/// </summary>
public sealed class DwgCadDocumentSaver : ICadDocumentSaver, ICadSaveFormats
{
    /// <summary>Tekst za korisnika: AutoCAD upozorava na DWG koji nije zapisan iz Autodeskovog softvera. Ne tvrdi ništa o podrijetlu ni TrustedDWG statusu.</summary>
    public const string ForeignDwgNotice =
        "AutoCAD pri otvaranju ove datoteke prikazuje upozorenje „Foreign DWG file” (datoteka nije zapisana Autodeskovim softverom i nema TrustedDWG oznaku). " +
        "To je očekivano za datoteke zapisane iz INOSTVOR-a. Datoteka se normalno otvara odabirom „Continue opening”.";

    public IReadOnlyList<string> SaveExtensions { get; } = [".dwg"];

    public CadExportAssessment Assess(CadDocument document, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var refusal = Refusal(document, destinationPath);
        if (refusal is not null)
        {
            return new CadExportAssessment(false, false, refusal, []);
        }

        return CadExportPolicy.Assess(document, destinationPath);
    }

    public CadBoundFileState CheckBoundFile(CadDocument document) => CadBoundFile.Check(document);

    public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(request);

        var refusal = Refusal(document, destinationPath);
        if (refusal is not null)
        {
            return new CadSaveResult(false, refusal, [], null);
        }

        var result = CadSavePipeline.Execute(document, destinationPath, request, Serialize, new AtomicFileCommitter());
        if (!result.Success)
        {
            return result;
        }

        var notice = string.IsNullOrEmpty(result.PostSaveNotice) ? ForeignDwgNotice : result.PostSaveNotice + Environment.NewLine + Environment.NewLine + ForeignDwgNotice;
        return result with { PostSaveNotice = notice };
    }

    /// <summary>Razlozi zbog kojih se DWG izvoz odbija u cijelosti (nema potvrde koja ih može zaobići); <c>null</c> kad nema prepreke.</summary>
    internal static string? Refusal(CadDocument document, string destinationPath)
    {
        if (!string.Equals(Path.GetExtension(destinationPath), ".dwg", StringComparison.OrdinalIgnoreCase))
        {
            return "DWG izvoz piše samo datoteke s ekstenzijom .dwg.";
        }

        var dims = document.Entities.OfType<CadDimension>().Count();
        if (dims > 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Crtež sadrži kote × {dims}. DWG izvoz kota nije podržan i odbijen je u cijelosti (ništa se ne izostavlja ni ne pretvara). Spremi kao DXF ili razbij kote (EXPLODE).");
        }

        var unmapped = DwgDocumentMapper.Map(document).Unmapped;
        if (unmapped.Count > 0)
        {
            return "DWG izvoz odbijen jer se sljedeće ne može preslikati: " + string.Join("; ", unmapped.Take(5)) + (unmapped.Count > 5 ? "; ..." : ".");
        }

        return null;
    }

    private static string? Serialize(CadDocument document, string tempPath)
    {
        var map = DwgDocumentMapper.Map(document);
        if (map.Unmapped.Count > 0)
        {
            return "DWG izvoz odbijen: " + string.Join("; ", map.Unmapped.Take(5));
        }

        var problems = new List<string>();
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            DwgWriter.Write(ms, map.Document, new DwgWriterConfiguration { WriteXData = true, CloseStream = false }, (_, e) =>
            {
                // Writer tiho preskače entitete koje ne zna zapisati i javlja to kao NotImplemented/NotSupported; svaka takva obavijest je greška.
                var kind = e.NotificationType.ToString();
                if (kind is "NotImplemented" or "NotSupported" or "Error")
                {
                    problems.Add(kind + ": " + e.Message);
                }
            });
            bytes = ms.ToArray();
        }

        if (problems.Count > 0)
        {
            return "DWG writer nije mogao zapisati sav sadržaj: " + string.Join("; ", problems.Take(3));
        }

        File.WriteAllBytes(tempPath, bytes);

        // Provjera zapisanog: ponovno čitanje privremene datoteke i usporedba s modelom PRIJE zamjene odredišta.
        var readProblems = new List<string>();
        Acs.CadDocument back;
        try
        {
            back = DwgReader.Read(tempPath, (s, e) =>
            {
                if (e.NotificationType.ToString() == "Error")
                {
                    readProblems.Add(e.Message);
                }
            });
        }
        catch (Exception ex)
        {
            return "Zapisani DWG se ne može ponovno pročitati: " + ex.Message;
        }

        if (readProblems.Count > 0)
        {
            return "Zapisani DWG ima greške pri čitanju: " + string.Join("; ", readProblems.Take(3));
        }

        if (back.Header.Version != Acs.ACadVersion.AC1018)
        {
            return "Zapisani DWG nije AC1018 (pročitano " + back.Header.Version + ").";
        }

        var expected = DwgSignature.Expected(document);
        var actual = DwgSignature.Actual(back);
        var diffs = DwgSignature.CompareTables(document, back);
        if (expected.Count != actual.Count)
        {
            diffs.Add(string.Create(CultureInfo.InvariantCulture, $"broj entiteta: model {expected.Count}, zapisano {actual.Count}"));
        }

        for (var i = 0; i < Math.Min(expected.Count, actual.Count) && diffs.Count < 5; i++)
        {
            if (!string.Equals(expected[i], actual[i], StringComparison.Ordinal))
            {
                diffs.Add("očekivano " + expected[i] + " / zapisano " + actual[i]);
            }
        }

        return diffs.Count == 0 ? null : "Provjera zapisanog DWG-a nije prošla (datoteka nije zamijenila odredište): " + string.Join(" | ", diffs.Take(5));
    }
}
