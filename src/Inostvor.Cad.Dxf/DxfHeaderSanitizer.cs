using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// netDxf i u R2000/R2004 datoteke upisuje zaglavne varijable iz AutoCAD 2007+ ($LASTSAVEDBY, $DIMFXL, $DIMFXLON, $DIMTXTDIRECTION,
/// $DIMLTYPE, $DIMLTEX1/2). Stariji CAM/CAD programi (npr. Lantek) takve datoteke odbijaju s „InvalidHeaderData". Ovdje se te
/// varijable uklanjaju iz sekcije HEADER; ostatak datoteke ostaje bajt-za-bajt isti (Latin1 round-trip).
/// </summary>
internal static class DxfHeaderSanitizer
{
    private static readonly HashSet<string> Newer = new(StringComparer.OrdinalIgnoreCase)
    {
        "$LASTSAVEDBY", "$DIMFXL", "$DIMFXLON", "$DIMTXTDIRECTION", "$DIMLTYPE", "$DIMLTEX1", "$DIMLTEX2",
    };

    /// <summary>Vraća <c>null</c> kad je sve u redu, inače tekst pogreške.</summary>
    public static string? Patch(string path)
    {
        try
        {
            var latin1 = Encoding.Latin1;
            var lines = latin1.GetString(File.ReadAllBytes(path)).Split('\n');
            var result = new List<string>(lines.Length);
            var inHeader = false;
            var skipping = false;

            for (var i = 0; i + 1 < lines.Length; i += 2)
            {
                var code = lines[i].Trim();
                var value = lines[i + 1].Trim();

                if (code == "2" && value == "HEADER")
                {
                    inHeader = true;
                }
                else if (code == "0" && value == "ENDSEC")
                {
                    inHeader = false;
                    skipping = false;
                }

                if (inHeader && code == "9")
                {
                    skipping = Newer.Contains(value);
                }

                if (!skipping)
                {
                    result.Add(lines[i]);
                    result.Add(lines[i + 1]);
                }
            }

            // Neparan rep (npr. završni prazan red) se čuva.
            if (lines.Length % 2 == 1)
            {
                result.Add(lines[^1]);
            }

            File.WriteAllBytes(path, latin1.GetBytes(string.Join('\n', result)));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Zaglavlje DXF-a nije očišćeno: " + ex.Message;
        }
    }
}
