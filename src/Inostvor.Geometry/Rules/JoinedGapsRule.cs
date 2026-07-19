using Inostvor.Core.Model.Validation;
using Inostvor.Kernel;
using Inostvor.Sdk.Validation;

namespace Inostvor.Geometry.Rules;

/// <summary>
/// Prijavljuje automatski premoštene razmake iz detekcije kontura — korisnik mora
/// vidjeti što je spojeno, gdje i koliko. ZAMJETNI razmaci (≥ Tolerance.NoticeableGap)
/// prijavljuju se pojedinačno s lokacijom (zoom-to); MIKRO razmaci ispod praga su
/// numerička preciznost izvoza (regresija: DXFPAR0106 — 29 × "0 mm" utapa stvarne
/// nalaze) pa se prijavljuju JEDNOM agregiranom porukom. Evidencija spajanja
/// (ContourJoin) ostaje potpuna — mijenja se samo prikaz.
/// </summary>
internal sealed class JoinedGapsRule : IValidationRule
{
    public string Code => "AUTO_JOINED_GAP";

    public IEnumerable<ValidationIssue> Evaluate(ValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var microCount = 0;
        foreach (var join in context.Joins)
        {
            if (join.GapSize < Tolerance.NoticeableGap)
            {
                microCount++;
                continue;
            }

            var closing = join.IsClosingJoin ? " (spoj koji je zatvorio konturu)" : string.Empty;
            yield return new ValidationIssue(
                ValidationSeverity.Info,
                Code,
                FormattableString.Invariant(
                    $"Automatski premošten razmak od {join.GapSize:0.###} mm u konturi #{join.ContourId} na ({join.Location.X:0.###}, {join.Location.Y:0.###}){closing}."),
                join.ContourId,
                join.Location);
        }

        if (microCount > 0)
        {
            yield return new ValidationIssue(
                ValidationSeverity.Info,
                Code,
                FormattableString.Invariant(
                    $"Premošteno {microCount} mikro-razmaka (< {Tolerance.NoticeableGap} mm) — numerička preciznost izvoza datoteke, geometrija nije mijenjana."));
        }
    }
}
