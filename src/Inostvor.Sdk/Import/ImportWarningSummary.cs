using Inostvor.Core.Model.Import;

namespace Inostvor.Sdk.Import;

/// <summary>
/// R3-E E2 (R3-D21): sažetak entiteta koje uvoz NIJE pretvorio u geometriju (nepodržani, neispravni, REGION koji se ne
/// uvozi). Broji SVA zabilježena upozorenja tih kodova — ne samo prvih N iz loga — i javlja je li dosegnuta granica
/// upozorenja (tada je broj donja granica).
/// </summary>
public static class ImportWarningSummary
{
    private static readonly HashSet<string> SkippedCodes = new(StringComparer.Ordinal)
    {
        ImportWarningCodes.UnsupportedEntity,
        ImportWarningCodes.UnsupportedNormal,
        ImportWarningCodes.DegenerateEntity,
        ImportWarningCodes.RegionUnsupported,
    };

    /// <summary>Broj preskočenih entiteta (svi zabilježeni).</summary>
    public static int CountSkipped(ImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Warnings.Count(w => SkippedCodes.Contains(w.Code));
    }

    /// <summary>Je li uvoz dosegao granicu broja upozorenja (tada <see cref="CountSkipped"/> može biti manji od stvarnog).</summary>
    public static bool IsTruncated(ImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Warnings.Any(w => w.Code == ImportWarningCodes.WarningLimitReached);
    }

    /// <summary>Grupe preskočenih po (kod, poruka s razlogom), redoslijedom prve pojave.</summary>
    internal static IReadOnlyList<SkippedGroup> Groups(ImportResult result)
        => result.Warnings
            .Where(w => SkippedCodes.Contains(w.Code))
            .GroupBy(w => (w.Code, w.Message))
            .Select(g => new SkippedGroup(g.Key.Code, g.Key.Message, g.Count()))
            .ToList();

    internal sealed record SkippedGroup(string Code, string Message, int Count);
}
