using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Dijeljeno razlaganje tekstualnog DXF-a u retke. Rezultat je identičan ranijem
/// <c>Latin1.GetString(bytes).Split('\n').Select(l =&gt; l.TrimEnd('\r')).ToList()</c> (uključujući završni prazni element), ali bez
/// jednog velikog međuniza znakova i polja iz Split-a; kratki retci (kodovi grupa, česte vrijednosti) dijele istu instancu stringa.
/// </summary>
internal static class DxfText
{
    private const int MaxPooledLength = 8;
    private const int MaxPoolEntries = 4096;

    public static List<string> Lines(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var result = new List<string>(bytes.Length / 8);
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        var lookup = pool.GetAlternateLookup<ReadOnlySpan<char>>();
        Span<char> buffer = stackalloc char[MaxPooledLength];

        var start = 0;
        while (true)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', start);
            var end = newline < 0 ? bytes.Length : newline;
            while (end > start && bytes[end - 1] == (byte)'\r')
            {
                end--;
            }

            result.Add(Make(bytes, start, end - start, buffer, pool, lookup));
            if (newline < 0)
            {
                break;
            }

            start = newline + 1;
        }

        return result;
    }

    private static string Make(
        byte[] bytes,
        int start,
        int length,
        Span<char> buffer,
        Dictionary<string, string> pool,
        Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> lookup)
    {
        if (length == 0)
        {
            return string.Empty;
        }

        if (length > MaxPooledLength)
        {
            return Encoding.Latin1.GetString(bytes, start, length);
        }

        var chars = buffer[..length];
        Encoding.Latin1.GetChars(bytes.AsSpan(start, length), chars);
        if (lookup.TryGetValue(chars, out var existing))
        {
            return existing;
        }

        var text = new string(chars);
        if (pool.Count < MaxPoolEntries)
        {
            pool[text] = text;
        }

        return text;
    }
}
