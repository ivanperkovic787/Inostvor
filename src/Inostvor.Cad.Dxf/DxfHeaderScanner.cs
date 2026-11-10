using System.Globalization;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Sirovo čitanje <c>$INSUNITS</c> iz sekcije HEADER tekstualnog DXF-a (E1a). Potrebno jer netDxf varijablu koje nema u zaglavlju čita
/// kao „bez jedinica", pa se ne može razlikovati od izričito deklariranog 0. Čita SAMO sekciju HEADER (vrijednost iz drugih sekcija se
/// ne uzima); nikad ne baca iznimku zbog sadržaja datoteke.
/// </summary>
internal static class DxfHeaderScanner
{
    /// <summary>Vrijednost <c>$INSUNITS</c> ili <c>null</c> kad je zaglavlje nema (ili zapis nije čitljiv cijeli broj).</summary>
    public static int? ReadInsUnits(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return ReadInsUnits(DxfText.Lines(bytes));
    }

    internal static int? ReadInsUnits(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        string? section = null;
        var expectSectionName = false;

        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            if (!int.TryParse(lines[i].AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                continue;
            }

            var value = lines[i + 1].AsSpan().Trim();
            if (code == 0)
            {
                if (value.SequenceEqual("SECTION"))
                {
                    expectSectionName = true;
                }
                else if (value.SequenceEqual("ENDSEC"))
                {
                    if (section == "HEADER")
                    {
                        return null; // zaglavlje je završilo bez $INSUNITS
                    }

                    section = null;
                }

                continue;
            }

            if (code == 2 && expectSectionName)
            {
                section = value.ToString();
                expectSectionName = false;
                if (section != "HEADER")
                {
                    return null; // HEADER je uvijek prva sekcija; ako je prva druga, zaglavlja nema
                }

                continue;
            }

            if (section == "HEADER" && code == 9 && value.SequenceEqual("$INSUNITS"))
            {
                if (i + 3 < lines.Count
                    && int.TryParse(lines[i + 2].AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var groupCode)
                    && groupCode == 70
                    && int.TryParse(lines[i + 3].AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var units))
                {
                    return units;
                }

                return null;
            }
        }

        return null;
    }
}
