using System.Globalization;
using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Pogled crteža (VPORT <c>*Active</c>: grupe 12/22 = središte, 40 = visina) čita se i zapisuje izravno u tekstu datoteke, kao i
/// <c>$INSUNITS</c> (<see cref="DxfHeaderScanner"/>): ne ovisi o tome koja netDxf svojstva stvarno završe u datoteci.
/// </summary>
internal static class DxfViewScanner
{
    private const string ActiveName = "*Active";

    /// <summary>Pogled iz sirovih bajtova ili <c>null</c> kad datoteka nema VPORT *Active s upotrebljivim pogledom.</summary>
    public static CadSavedView? Read(byte[] bytes) => Read(DxfText.Lines(bytes));

    /// <summary>Isto, nad već razloženim recima (dijeli se sa sirovim skenerima da se datoteka ne razlaže više puta).</summary>
    internal static CadSavedView? Read(IReadOnlyList<string> lines)
    {
        double? cx = null, cy = null, height = null;
        if (!TryFindActive(lines, out var start, out var end))
        {
            return null;
        }

        for (var i = start; i + 1 < end; i += 2)
        {
            var code = lines[i].Trim();
            if (!double.TryParse(lines[i + 1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                continue;
            }

            switch (code)
            {
                case "12":
                    cx = value;
                    break;
                case "22":
                    cy = value;
                    break;
                case "40":
                    height = value;
                    break;
            }
        }

        if (cx is null || cy is null || height is null)
        {
            return null;
        }

        var view = new CadSavedView(cx.Value, cy.Value, height.Value);
        return view.IsValid ? view : null;
    }

    /// <summary>Upisuje pogled u već zapisanu datoteku (zamjena vrijednosti grupa 12/22/40 u VPORT *Active); bez zapisa ne radi ništa.</summary>
    public static void Patch(string path, CadSavedView view)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var lines = text.Split('\n').ToList();
        var plain = lines.Select(l => l.TrimEnd('\r')).ToList();
        if (!TryFindActive(plain, out var start, out var end))
        {
            return;
        }

        var changed = false;
        for (var i = start; i + 1 < end; i += 2)
        {
            var value = plain[i].Trim() switch
            {
                "12" => view.CenterX,
                "22" => view.CenterY,
                "40" => view.Height,
                _ => (double?)null,
            };
            if (value is null)
            {
                continue;
            }

            var cr = lines[i + 1].EndsWith('\r') ? "\r" : string.Empty;
            lines[i + 1] = value.Value.ToString("R", CultureInfo.InvariantCulture) + cr;
            changed = true;
        }

        if (changed)
        {
            File.WriteAllBytes(path, Encoding.Latin1.GetBytes(string.Join('\n', lines)));
        }
    }

    /// <summary>Raspon (indeksi redaka parova grupa) zapisa VPORT s imenom *Active.</summary>
    private static bool TryFindActive(IReadOnlyList<string> lines, out int start, out int end)
    {
        start = end = 0;
        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            if (lines[i].Trim() != "0" || !string.Equals(lines[i + 1].Trim(), "VPORT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var j = i + 2;
            var active = false;
            while (j + 1 < lines.Count && lines[j].Trim() != "0")
            {
                if (lines[j].Trim() == "2" && string.Equals(lines[j + 1].Trim(), ActiveName, StringComparison.OrdinalIgnoreCase))
                {
                    active = true;
                }

                j += 2;
            }

            if (active)
            {
                start = i + 2;
                end = j;
                return true;
            }

            i = j - 2;
        }

        return false;
    }
}
