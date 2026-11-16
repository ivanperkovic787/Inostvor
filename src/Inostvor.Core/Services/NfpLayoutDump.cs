using System.Globalization;
using System.Text;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Dijagnostika (<c>INOSTVOR_NFP_DUMP=&lt;datoteka&gt;</c>): za svaku NFP pretragu (Presloži/Popuni) dopisuje u datoteku raspored po komadu —
/// <c>PartId;X;Y;kut</c> redom ulaznih komada (ili <c>-</c> kad nije smješten). Služi za usporedbu rasporeda Clipperovog puta i puta s
/// konvolucijom na stvarnim poslovima (<c>artifacts/nfp/compare-dump.ps1</c>). Zadano isključeno; ne mijenja rezultat.
/// </summary>
internal static class NfpLayoutDump
{
    private static readonly string? FilePath =
        Environment.GetEnvironmentVariable("INOSTVOR_NFP_DUMP") is { Length: > 0 } p ? p : null;

    private static readonly object Gate = new();

    private static int _search;

    internal static void Write(SheetArrangeInput input, IReadOnlyDictionary<Guid, (Point2 Polozaj, double Kut, Aabb Okvir)> placed, bool skipUnplaced)
    {
        if (FilePath is null)
        {
            return;
        }

        var sb = new StringBuilder();
        lock (Gate)
        {
            var b = input.UsableSheetBounds;
            sb.Append(CultureInfo.InvariantCulture, $"# pretraga {++_search} preskoci={skipUnplaced} komada={input.Placements.Count} smjesteno={placed.Count} lim=({b.MinX:R};{b.MinY:R};{b.MaxX:R};{b.MaxY:R}) razmak={input.SpacingBetweenPartsMm:R}\n");
            foreach (var p in input.Placements)
            {
                if (placed.TryGetValue(p.Id, out var s))
                {
                    sb.Append(CultureInfo.InvariantCulture, $"{p.PartId};{s.Polozaj.X:R};{s.Polozaj.Y:R};{s.Kut:R}\n");
                }
                else
                {
                    sb.Append(CultureInfo.InvariantCulture, $"{p.PartId};-;-;-\n");
                }
            }

            File.AppendAllText(FilePath, sb.ToString());
        }
    }
}
