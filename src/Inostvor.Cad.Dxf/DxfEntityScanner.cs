using System.Globalization;
using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Entitet iz sekcije ENTITIES kako ga vidi sirovo skeniranje (tip, handle, sloj, paper space). <c>Flags</c> je DXF kod 70
/// za POLYLINE i SPLINE (SPLINE: bit 1 = zatvoren, bit 2 = periodican).
/// </summary>
internal sealed record RawDxfEntity(string Type, string? Handle, string Layer, bool PaperSpace, int Flags = 0);

/// <summary>
/// Sirovo skeniranje tekstualnog DXF-a: popis SVIH entiteta u sekciji ENTITIES, neovisno o tome što netDxf čita
/// (netDxf npr. ne čita REGION — spike R-4). Služi za dva cilja: evidenciju nepodržanih entiteta i kontrolu
/// da nijedan modelirani entitet nije tiho izgubljen pri čitanju.
/// Podentiteti (VERTEX, SEQEND, ATTRIB) se ne broje zasebno — pripadaju roditelju.
/// </summary>
internal static class DxfEntityScanner
{
    private const string BinarySentinel = "AutoCAD Binary DXF";

    public static bool IsBinary(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var n = Math.Min(bytes.Length, BinarySentinel.Length);
        return Encoding.ASCII.GetString(bytes, 0, n) == BinarySentinel;
    }

    /// <summary>Skenira bajtove (dekodiranje Latin1 čuva retke; strukturni kodovi su ASCII).</summary>
    public static IReadOnlyList<RawDxfEntity> Scan(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var text = Encoding.Latin1.GetString(bytes);
        return ScanLines(text.Split('\n').Select(l => l.TrimEnd('\r')).ToList());
    }

    internal static IReadOnlyList<RawDxfEntity> ScanLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<RawDxfEntity>();
        string? section = null;
        var expectSectionName = false;
        string? type = null;
        string? handle = null;
        string layer = "0";
        var paper = false;
        var flags = 0;

        void Flush()
        {
            if (type is not null && !IsSubEntity(type))
            {
                result.Add(new RawDxfEntity(type, handle, layer, paper, flags));
            }

            type = null;
            handle = null;
            layer = "0";
            paper = false;
            flags = 0;
        }

        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            if (!int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                continue;
            }

            var value = lines[i + 1].Trim();
            if (code == 0)
            {
                if (section == "ENTITIES")
                {
                    Flush();
                }

                if (value == "SECTION")
                {
                    expectSectionName = true;
                }
                else if (value == "ENDSEC")
                {
                    section = null;
                }
                else if (section == "ENTITIES")
                {
                    type = value;
                }

                continue;
            }

            if (code == 2 && expectSectionName)
            {
                section = value;
                expectSectionName = false;
                continue;
            }

            if (section != "ENTITIES" || type is null)
            {
                continue;
            }

            switch (code)
            {
                case 5:
                    handle ??= value;
                    break;
                case 8:
                    layer = value;
                    break;
                case 67:
                    paper = value == "1";
                    break;
                case 70 when type is "POLYLINE" or "SPLINE":
                    _ = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out flags);
                    break;
            }
        }

        return result;
    }

    private static bool IsSubEntity(string type) => type is "VERTEX" or "SEQEND" or "ATTRIB";
}
