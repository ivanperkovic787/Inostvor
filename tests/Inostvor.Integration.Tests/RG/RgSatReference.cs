using System.Globalization;
using System.Text;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Integration.Tests.RG;

/// <summary>
/// RG korak A (docs/design/RG-REGION-PLAN.md): NEOVISNO testno čitanje ACIS (SAT 400) podataka entiteta REGION
/// izravno iz DXF teksta. Nije produkcijski kod i ne smije to postati: služi kao referenca s kojom se u koraku B
/// uspoređuje produkcijski parser (dvije neovisne implementacije istog formata).
/// Pokriva samo ono što je izmjereno na <c>LUBANJA_sub</c>: tekstualni SAT, ENTITIES, kod 1 (+ kod 3 kao nastavak).
/// </summary>
internal static class RgSatReference
{
    /// <summary>DXF caret-escape: <c>^ </c> → <c>^</c>, <c>^X</c> → kontrolni znak (X − 64).</summary>
    public static string UnescapeCaret(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '^')
            {
                sb.Append(value[i]);
                continue;
            }

            if (i + 1 >= value.Length)
            {
                throw new FormatException("Caret na kraju retka.");
            }

            var next = value[++i];
            if (next == ' ')
            {
                sb.Append('^');
            }
            else if (next >= '@' && next <= '_')
            {
                sb.Append((char)(next - 64));
            }
            else
            {
                throw new FormatException("Neispravan caret niz: ^" + next);
            }
        }

        return sb.ToString();
    }

    /// <summary>AutoCAD zamjena znakova ACIS teksta: svaki znak osim razmaka c → 159 − c (involucija).</summary>
    public static string Decrypt(string value)
    {
        var chars = new char[value.Length];
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == ' ')
            {
                chars[i] = ' ';
                continue;
            }

            if (c >= 159)
            {
                throw new FormatException("Znak izvan raspona ACIS zamjene: " + ((int)c).ToString(CultureInfo.InvariantCulture));
            }

            chars[i] = (char)(159 - c);
        }

        return new string(chars);
    }

    /// <summary>Svi REGION entiteti iz sekcije ENTITIES, redom pojavljivanja.</summary>
    public static List<RgRawRegion> ReadRegions(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var result = new List<RgRawRegion>();
        string? section = null;
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1];
            if (!string.Equals(code, "0", StringComparison.Ordinal))
            {
                continue;
            }

            var type = value.Trim();
            if (string.Equals(type, "SECTION", StringComparison.Ordinal) && i + 3 < lines.Length)
            {
                section = lines[i + 3].Trim();
                continue;
            }

            if (!string.Equals(section, "ENTITIES", StringComparison.Ordinal) || !string.Equals(type, "REGION", StringComparison.Ordinal))
            {
                continue;
            }

            string handle = "";
            string layer = "";
            var encoded = new List<string>();
            for (var j = i + 2; j + 1 < lines.Length && !string.Equals(lines[j].Trim(), "0", StringComparison.Ordinal); j += 2)
            {
                var c = lines[j].Trim();
                var v = lines[j + 1];
                switch (c)
                {
                    case "5":
                        handle = v.Trim();
                        break;
                    case "8":
                        layer = v.Trim();
                        break;
                    case "1":
                        encoded.Add(v);
                        break;
                    case "3":
                        if (encoded.Count == 0)
                        {
                            throw new FormatException("REGION " + handle + ": kod 3 prije koda 1.");
                        }

                        encoded[^1] += v;
                        break;
                }
            }

            result.Add(new RgRawRegion(handle, layer, encoded));
        }

        return result;
    }
}

/// <summary>Sirovi REGION: handle, sloj i KODIRANI SAT retci (kako stoje u DXF-u).</summary>
internal sealed record RgRawRegion(string Handle, string Layer, IReadOnlyList<string> EncodedLines)
{
    public List<string> DecodedLines()
        => EncodedLines.Select(l => RgSatReference.Decrypt(RgSatReference.UnescapeCaret(l))).ToList();
}

/// <summary>Jedna uporaba ruba u petlji, već orijentirana smjerom obilaska (sense coedge-a ⊕ sense ruba).</summary>
internal sealed record RgEdgeUse(int StartVertex, int EndVertex, Point2 Start, Point2 End, double StartZ, string CurveType, bool CoedgeReversed, bool EdgeReversed);

/// <summary>Jedna petlja jednog REGION-a (u izmjerenom podskupu: točno jedna po REGION-u).</summary>
internal sealed record RgLoop(string Handle, string Layer, double NormalZ, IReadOnlyList<RgEdgeUse> Edges);

/// <summary>Zapisi jednog SAT tijela i činjenice potrebne za inventuru (RG-2) i sljedivost (RG-3b).</summary>
internal sealed class RgSatBody
{
    private static readonly char[] Separators = [' ', '\n', '\r', '\t'];

    private RgSatBody(string versionLine, string productLine, List<string[]> records)
    {
        VersionLine = versionLine;
        ProductLine = productLine;
        Records = records;
    }

    public string VersionLine { get; }

    public string ProductLine { get; }

    public List<string[]> Records { get; }

    public static RgSatBody Parse(IReadOnlyList<string> decodedLines)
    {
        if (decodedLines.Count < 4)
        {
            throw new FormatException("SAT ima manje od 4 retka.");
        }

        var text = string.Join('\n', decodedLines.Skip(3));
        var records = text.Split('#')
            .Select(r => r.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            .Where(t => t.Length > 0)
            .ToList();
        return new RgSatBody(decodedLines[0], decodedLines[1], records);
    }

    public static int RefIndex(string reference)
    {
        if (reference.Length < 2 || reference[0] != '$')
        {
            throw new FormatException("Nije SAT referenca: " + reference);
        }

        return int.Parse(reference.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    public string[] Record(string reference) => Records[RefIndex(reference)];

    public string[] Expect(string reference, string type)
    {
        var r = Record(reference);
        if (!string.Equals(r[0], type, StringComparison.Ordinal))
        {
            throw new FormatException("Očekivan zapis " + type + " na " + reference + ", nađen " + r[0]);
        }

        return r;
    }

    public static double Num(string value) => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>body → lump → shell → face → loop; strukturne činjenice (jedinstvenost) vraća odvojeno.</summary>
    public (string[] Body, string[] Lump, string[] Shell, string[] Face, string[] Loop, string[] Surface) Chain()
    {
        var body = Records[0];
        if (!string.Equals(body[0], "body", StringComparison.Ordinal))
        {
            throw new FormatException("Prvi zapis nije body.");
        }

        var lump = Expect(body[2], "lump");
        var shell = Expect(lump[3], "shell");
        var face = Expect(shell[4], "face");
        var loop = Expect(face[3], "loop");
        var surface = Record(face[6]);
        return (body, lump, shell, face, loop, surface);
    }

    /// <summary>Obilazak petlje po <c>next</c> od prvog coedge-a; krajevi iz vrhova, orijentirani smjerom obilaska.</summary>
    public RgLoop ReadLoop(string handle, string layer, double scale)
    {
        var (_, _, _, _, loop, surface) = Chain();
        var normalZ = string.Equals(surface[0], "plane-surface", StringComparison.Ordinal) ? Num(surface[7]) : double.NaN;
        var first = RefIndex(loop[3]);
        var index = first;
        var edges = new List<RgEdgeUse>();
        do
        {
            var coedge = Records[index];
            if (!string.Equals(coedge[0], "coedge", StringComparison.Ordinal))
            {
                throw new FormatException("Očekivan coedge, nađen " + coedge[0]);
            }

            var edge = Expect(coedge[5], "edge");
            var coedgeReversed = string.Equals(coedge[6], "reversed", StringComparison.Ordinal);
            var edgeReversed = string.Equals(edge[6], "reversed", StringComparison.Ordinal);
            var v1 = RefIndex(edge[2]);
            var v2 = RefIndex(edge[3]);
            var flip = coedgeReversed ^ edgeReversed;
            var start = flip ? v2 : v1;
            var end = flip ? v1 : v2;
            var (sp, sz) = VertexPoint(start, scale);
            var (ep, _) = VertexPoint(end, scale);
            edges.Add(new RgEdgeUse(start, end, sp, ep, sz, Record(edge[5])[0], coedgeReversed, edgeReversed));
            index = RefIndex(coedge[2]);
            if (edges.Count > Records.Count)
            {
                throw new FormatException("Petlja se ne zatvara (obilazak dulji od broja zapisa).");
            }
        }
        while (index != first);

        return new RgLoop(handle, layer, normalZ, edges);
    }

    private (Point2 Point, double Z) VertexPoint(int vertex, double scale)
    {
        var v = Records[vertex];
        if (!string.Equals(v[0], "vertex", StringComparison.Ordinal))
        {
            throw new FormatException("Očekivan vertex, nađen " + v[0]);
        }

        var p = Expect(v[3], "point");
        return (new Point2(Num(p[2]) * scale, Num(p[3]) * scale), Num(p[4]) * scale);
    }
}
