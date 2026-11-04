using System.Globalization;
using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Čini zapisane SPLINE entitete vjernima modelu: oznaka zatvorenosti (kod 70, bit 1) i periodičnosti (bit 2) te čvorovi (kodovi 72 i 40).
/// netDxf zatvorenost izvodi iz kontrolnih točaka, zatvorene splineove označava kao periodičke i zapisuje im drugačije čvorove, pa se
/// tekstualna datoteka ispravlja nakon zapisa (isti pristup kao <see cref="DxfViewScanner"/>). Oznaka se ne izvodi iz poklapanja
/// prve i zadnje točke: čuva se točno ono što model kaže. Redoslijed SPLINE zapisa u ENTITIES jednak je redoslijedu u modelu.
/// </summary>
internal static class DxfSplineFlagPatcher
{
    private const int ClosedBit = 1;
    private const int PeriodicBit = 2;

    /// <summary>Podaci modela koji moraju završiti u datoteci.</summary>
    internal sealed record SplineSpec(bool Closed, IReadOnlyList<double> Knots, int ControlCount);

    /// <summary>Vraća <c>null</c> kad je sve u redu, inače opis problema (zapis se tada odbija).</summary>
    public static string? Patch(string path, IReadOnlyList<SplineSpec> specs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(specs);
        if (specs.Count == 0)
        {
            return null;
        }

        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var raw = text.Split('\n');
        var lines = raw.Select(l => l.TrimEnd('\r')).ToList();

        var output = new List<string>(lines.Count + 64);
        string? section = null;
        var expectName = false;
        var index = -1;
        SplineSpec? spec = null;
        var wroteKnots = false;
        var flagsSeen = false;
        var controlSeen = 0;
        var done = 0;
        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1].Trim();
            if (code == "0")
            {
                if (spec is not null)
                {
                    var closeError = Finish(spec, flagsSeen, controlSeen, ref done);
                    if (closeError is not null)
                    {
                        return closeError;
                    }
                }

                spec = null;
                if (value == "SECTION")
                {
                    expectName = true;
                }
                else if (value == "ENDSEC")
                {
                    section = null;
                }
                else if (section == "ENTITIES" && value == "SPLINE")
                {
                    index++;
                    if (index >= specs.Count)
                    {
                        return "netDxf je zapisao više SPLINE zapisa nego što model ima; zatvorenost se ne može sigurno upisati.";
                    }

                    spec = specs[index];
                    wroteKnots = false;
                    flagsSeen = false;
                    controlSeen = 0;
                }

                output.Add(lines[i]);
                output.Add(lines[i + 1]);
                continue;
            }

            if (code == "2" && expectName)
            {
                section = value;
                expectName = false;
            }

            if (spec is null)
            {
                output.Add(lines[i]);
                output.Add(lines[i + 1]);
                continue;
            }

            switch (code)
            {
                case "70":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags))
                    {
                        return "netDxf je zapisao neočekivane SPLINE zapise; oznaka zatvorenosti se ne može sigurno upisati.";
                    }

                    var wanted = (spec.Closed ? flags | ClosedBit : flags & ~ClosedBit) & ~PeriodicBit;
                    flagsSeen = true;
                    output.Add(lines[i]);
                    output.Add(wanted.ToString(CultureInfo.InvariantCulture));
                    break;

                case "72":
                    output.Add(lines[i]);
                    output.Add(spec.Knots.Count.ToString(CultureInfo.InvariantCulture));
                    break;

                case "10":
                    controlSeen++;
                    output.Add(lines[i]);
                    output.Add(lines[i + 1]);
                    break;

                case "40":
                    if (!wroteKnots)
                    {
                        wroteKnots = true;
                        foreach (var knot in spec.Knots)
                        {
                            output.Add(lines[i]);
                            output.Add(knot.ToString("R", CultureInfo.InvariantCulture));
                        }
                    }

                    break;

                default:
                    output.Add(lines[i]);
                    output.Add(lines[i + 1]);
                    break;
            }
        }

        if (spec is not null)
        {
            var closeError = Finish(spec, flagsSeen, controlSeen, ref done);
            if (closeError is not null)
            {
                return closeError;
            }
        }

        if (index + 1 != specs.Count || done != specs.Count)
        {
            return $"netDxf je zapisao {index + 1} SPLINE zapisa, a model ima {specs.Count}; zatvorenost se ne može sigurno upisati.";
        }

        // Neparan broj redaka (završni prazni redak) se čuva.
        if (lines.Count % 2 == 1)
        {
            output.Add(lines[^1]);
        }

        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(string.Join(eol, output)));
        return null;
    }

    private static string? Finish(SplineSpec spec, bool flagsSeen, int controlSeen, ref int done)
    {
        if (!flagsSeen || controlSeen != spec.ControlCount)
        {
            return $"netDxf je zapisao SPLINE s {controlSeen} kontrolnih točaka, a model ima {spec.ControlCount}; zapis se odbija.";
        }

        done++;
        return null;
    }
}
