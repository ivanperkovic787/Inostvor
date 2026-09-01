using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-045 A-8.3: JEDINA (Core) validacija UREĐIVANJA <see cref="ConditionRuleDef"/>. Sprječava besmislen ili
/// kontradiktoran korisnički unos u editoru — pravila žive OVDJE, ne u VM-u/XAML-u. NE mijenja evaluator semantiku
/// (<c>ConditionRule</c>): valjano pravilo daje isti G-kod kao prije. Pravilo BEZ ijednog WHEN uvjeta je VALJANO
/// (globalni feed za sve poteze); UI ga samo označi kao „Svi potezi", ne kao grešku.
/// </summary>
public static class ConditionRuleDefValidator
{
    public static ValidationResult Validate(ConditionRuleDef rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        // THEN — feed je množitelj u (0, 1] (1–100 %); 0 % ne smije napraviti „pravilo koje zaustavlja rezanje".
        if (rule.FeedFactor <= 0.0 || rule.FeedFactor > 1.0)
        {
            errors.Add("Brzina rezanja mora biti između 1 % i 100 %.");
        }

        // THEN — udaljenosti oko kuta ne mogu biti negativne.
        if (rule.DistanceBeforeMm < 0.0 || rule.DistanceAfterMm < 0.0)
        {
            errors.Add("Udaljenost oko kuta ne može biti negativna.");
        }

        // Distance je smislen SAMO uz kut-uvjet (evaluator ga inače ignorira) — ne dopuštamo tihi gubitak unosa.
        if ((rule.DistanceBeforeMm > 0.0 || rule.DistanceAfterMm > 0.0) && rule.MaxCornerAngleDeg is null)
        {
            errors.Add("Udaljenost prije/poslije kuta može se koristiti samo uz uvjet kuta.");
        }

        // WHEN pragovi ne mogu biti negativni (uklj. NeverMatch = -1 sentinel — migracijski, ne normalno stanje editora).
        if (rule.MinSize is < 0.0 || rule.MaxSize is < 0.0 || rule.MaxArcDiameter is < 0.0 || rule.MaxCornerAngleDeg is < 0.0)
        {
            errors.Add("Uvjeti veličine/kuta ne mogu biti negativni.");
        }

        // Kontradikcija: min > max kad su OBA postavljena.
        if (rule.MinSize is { } min && rule.MaxSize is { } max && min > max)
        {
            errors.Add("Min. veličina ne može biti veća od maks. veličine.");
        }

        return errors.Count == 0 ? ValidationResult.Valid : new ValidationResult { Errors = errors };
    }
}
