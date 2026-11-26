namespace Inostvor.Core.Model.Project;

/// <summary>
/// Strana na kojoj su lead-in/out (probod i ulaz). NEOVISNA o strani kerfa i o <see cref="ContourPurpose"/>:
/// mijenja samo gdje plamen ulazi, ne s koje strane se reže.
/// </summary>
public enum LeadSide
{
    /// <summary>Zadano: strana prema klasifikaciji (vanjska = izvana u otpad, rupa = iznutra u slug).</summary>
    Auto = 0,

    /// <summary>Lead-in/out unutar konture (unutarnja strana).</summary>
    Inside = 1,

    /// <summary>Lead-in/out izvan konture (vanjska strana).</summary>
    Outside = 2,
}
