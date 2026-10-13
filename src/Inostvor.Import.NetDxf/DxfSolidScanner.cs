using System.Text;
using netDxf;
using Inostvor.Import.Common;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// RG korak C-a (docs/design/RG-REGION-PLAN.md §4, §6): izravno čitanje DXF parova za tipove koje netDxf odbacuje —
/// <c>REGION</c>, <c>3DSOLID</c>, <c>BODY</c> — u sekcijama ENTITIES i BLOCKS.
/// <list type="bullet">
/// <item>SAMO struktura DXF-a: handle (5), sloj (8), paper space (67), ime bloka (2 u BLOCK), za REGION u ENTITIES
/// kodovi 1/3 uz uklanjanje DXF caret-escapea. Bez dešifriranja ACIS-a, bez geometrije, bez upozorenja (RG-9).</item>
/// <item>Nikad ne prekida uvoz: svaki problem daje <see cref="CadSolids.Failed"/> s opisom.</item>
/// </list>
/// </summary>
internal static class DxfSolidScanner
{
    private const string BinarySentinel = "AutoCAD Binary DXF";

    public static CadSolids Scan(string filePath, DxfDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        try
        {
            var bytes = File.ReadAllBytes(filePath);
            var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, BinarySentinel.Length));
            if (string.Equals(head, BinarySentinel, StringComparison.Ordinal))
            {
                return CadSolids.Failed("binarni DXF — izravno čitanje ACIS tijela nije podržano");
            }

            return ScanLines(Decode(bytes), name => LayerState(doc, name));
        }
        catch (Exception ex)
        {
            // Izravno čitanje je dodatak uvozu; njegov kvar ne smije promijeniti ishod uvoza (C-a: izlaz nepromijenjen).
            return CadSolids.Failed("izravno čitanje nije uspjelo: " + ex.Message);
        }
    }

    /// <summary>
    /// Čitanje nad recima datoteke (testabilno bez netDxf dokumenta). Vrijednost se reže samo za strukturne kodove;
    /// retci SAT-a (1/3) zadržavaju razmake.
    /// </summary>
    internal static CadSolids ScanLines(IReadOnlyList<string> lines, Func<string, (bool Found, bool Frozen, bool Visible)> layerState)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(layerState);

        var regions = new List<CadRegion>();
        var entities = new List<CadSolidEntity>();
        var blockSolids = new List<CadBlockSolid>();
        string? section = null;
        string? block = null;
        var expectSection = false;
        var expectBlock = false;
        Pending? current = null;

        void Flush()
        {
            if (current is null)
            {
                return;
            }

            var p = current;
            current = null;
            var layer = p.Layer ?? "0";
            if (p.BlockName is not null)
            {
                blockSolids.Add(new CadBlockSolid(p.BlockName, p.Type, p.Handle, layer));
                return;
            }

            var (found, frozen, visible) = layerState(layer);
            if (string.Equals(p.Type, "REGION", StringComparison.Ordinal))
            {
                regions.Add(new CadRegion(p.Handle, layer, frozen, visible, p.PaperSpace, p.Sat, found));
            }
            else
            {
                entities.Add(new CadSolidEntity(p.Type, p.Handle, layer, frozen, visible, p.PaperSpace));
            }
        }

        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            var code = lines[i].Trim();
            var raw = lines[i + 1].TrimEnd('\r');
            if (string.Equals(code, "0", StringComparison.Ordinal))
            {
                Flush();
                var type = raw.Trim();
                switch (type)
                {
                    case "SECTION":
                        expectSection = true;
                        continue;
                    case "ENDSEC":
                        section = null;
                        block = null;
                        continue;
                    case "BLOCK" when string.Equals(section, "BLOCKS", StringComparison.Ordinal):
                        block = null;
                        expectBlock = true;
                        continue;
                    case "ENDBLK":
                        block = null;
                        continue;
                }

                if (type is "REGION" or "3DSOLID" or "BODY")
                {
                    if (string.Equals(section, "ENTITIES", StringComparison.Ordinal))
                    {
                        current = new Pending(type, null);
                    }
                    else if (string.Equals(section, "BLOCKS", StringComparison.Ordinal))
                    {
                        current = new Pending(type, block ?? "");
                    }
                }

                continue;
            }

            if (expectSection && string.Equals(code, "2", StringComparison.Ordinal))
            {
                section = raw.Trim();
                expectSection = false;
                continue;
            }

            if (expectBlock && string.Equals(code, "2", StringComparison.Ordinal))
            {
                block = raw.Trim();
                expectBlock = false;
                continue;
            }

            if (current is null)
            {
                continue;
            }

            switch (code)
            {
                case "5":
                    current.Handle = raw.Trim();
                    break;
                case "8":
                    current.Layer = raw.Trim();
                    break;
                case "67":
                    current.PaperSpace = string.Equals(raw.Trim(), "1", StringComparison.Ordinal);
                    break;
                case "1" when current.BlockName is null:
                    current.Sat.Add(UnescapeCaret(raw));
                    break;
                case "3" when current.BlockName is null:
                    if (current.Sat.Count == 0)
                    {
                        current.Sat.Add(UnescapeCaret(raw));
                    }
                    else
                    {
                        current.Sat[^1] += UnescapeCaret(raw);
                    }

                    break;
            }
        }

        Flush();
        return new CadSolids(regions, entities, blockSolids, null);
    }

    /// <summary>DXF caret-escape (string kodiranje DXF-a, ne ACIS): <c>^ </c> → <c>^</c>, <c>^X</c> → znak X − 64.</summary>
    internal static string UnescapeCaret(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '^' && i + 1 < value.Length)
            {
                var next = value[i + 1];
                if (next == ' ')
                {
                    sb.Append('^');
                    i++;
                    continue;
                }

                if (next >= '@' && next <= '_')
                {
                    sb.Append((char)(next - 64));
                    i++;
                    continue;
                }
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>AC1021+ (2007+) je UTF-8; starije verzije: bajt-u-znak (strukturni kodovi i SAT su ASCII).</summary>
    private static string[] Decode(byte[] bytes)
    {
        var latin = Encoding.Latin1.GetString(bytes);
        var marker = latin.IndexOf("$ACADVER", StringComparison.Ordinal);
        var text = latin;
        if (marker >= 0)
        {
            var version = latin.AsSpan(marker, Math.Min(64, latin.Length - marker)).ToString();
            var at = version.IndexOf("AC", 2, StringComparison.Ordinal);
            if (at >= 0 && at + 6 <= version.Length
                && int.TryParse(version.AsSpan(at + 2, 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
                && number >= 1021)
            {
                text = Encoding.UTF8.GetString(bytes);
            }
        }

        return text.Split('\n');
    }

    /// <summary>RG-D (vlasnik 1a): sloj koji se ne nađe = vidljiv i nezamrznut (kao entitet bez sloja), uz oznaku za dijagnostiku.</summary>
    private static (bool Found, bool Frozen, bool Visible) LayerState(DxfDocument doc, string name)
        => doc.Layers.TryGetValue(name, out var layer) && layer is not null
            ? (true, layer.IsFrozen, layer.IsVisible)
            : (false, false, true);

    private sealed class Pending(string type, string? blockName)
    {
        public string Type { get; } = type;

        public string? BlockName { get; } = blockName;

        public string? Handle { get; set; }

        public string? Layer { get; set; }

        public bool PaperSpace { get; set; }

        public List<string> Sat { get; } = [];
    }
}
