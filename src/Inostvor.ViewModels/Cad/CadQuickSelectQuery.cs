using System.Globalization;
using System.Text.RegularExpressions;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>Svojstvo po kojem Quick Select (QSELECT) filtrira objekte, kao u AutoCAD-u.</summary>
public enum CadQuickSelectProperty
{
    /// <summary>Bez svojstva: odabiru se svi objekti zadane vrste.</summary>
    None,
    Layer,

    /// <summary>Stvarna ACI boja (vlastita ili boja sloja za ByLayer).</summary>
    Color,

    /// <summary>Stvarni tip linije (vlastiti ili tip linije sloja za ByLayer).</summary>
    Linetype,

    /// <summary>Stvarna debljina linije u stotinkama mm (vlastita ili debljina sloja za ByLayer).</summary>
    Lineweight,

    /// <summary>Površina zatvorenog objekta.</summary>
    Area,

    /// <summary>Polumjer kružnice ili luka.</summary>
    Radius,
}

/// <summary>Operator usporedbe Quick Select-a.</summary>
public enum CadQuickSelectOperator
{
    Equal,
    NotEqual,
    GreaterThan,
    LessThan,

    /// <summary>Usporedba teksta s uzorkom: <c>*</c> = bilo koji niz, <c>?</c> = jedan znak (samo Layer/Linetype).</summary>
    Wildcard,
}

/// <summary>
/// Quick Select po uzoru na AutoCAD: područje (cijeli crtež ili trenutni odabir), vrsta objekta, svojstvo + operator + vrijednost,
/// način primjene (uključi/isključi) i dodavanje trenutnom odabiru.
/// </summary>
public sealed class CadQuickSelectQuery
{
    /// <summary><c>true</c> = filtrira se samo trenutni odabir; <c>false</c> = cijeli crtež.</summary>
    public bool ApplyToCurrentSelection { get; init; }

    /// <summary>Vrsta objekta (<c>TypeName</c>) ili <c>null</c> = sve vrste („Multiple").</summary>
    public string? TypeName { get; init; }

    public CadQuickSelectProperty Property { get; init; }

    public CadQuickSelectOperator Operator { get; init; }

    /// <summary>Vrijednost kao tekst (broj za Color/Lineweight/Area/Radius, tekst ili uzorak za Layer/Linetype).</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary><c>true</c> = „Exclude from new selection set": odabiru se objekti koji NE odgovaraju.</summary>
    public bool Exclude { get; init; }

    /// <summary><c>true</c> = „Append to current selection set": rezultat se dodaje postojećem odabiru.</summary>
    public bool AppendToSelection { get; init; }

    /// <summary>Odgovara li entitet vrsti, svojstvu, operatoru i vrijednosti (bez obrtanja za <see cref="Exclude"/>).</summary>
    public bool Matches(CadEntity entity, CadLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (TypeName is not null && !string.Equals(entity.TypeName, TypeName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        switch (Property)
        {
            case CadQuickSelectProperty.None:
                return true;
            case CadQuickSelectProperty.Layer:
                return TextMatches(entity.Layer);
            case CadQuickSelectProperty.Linetype:
                return TextMatches(entity.Linetype == CadEntity.ByLayerLinetype ? layer?.Linetype ?? CadLayer.ContinuousLinetype : entity.Linetype);
            case CadQuickSelectProperty.Color:
                return NumberMatches(entity.Color == CadEntity.ByLayerColor ? layer?.ColorIndex : entity.Color);
            case CadQuickSelectProperty.Lineweight:
                return NumberMatches(entity.Lineweight == CadEntity.ByLayerLineweight ? layer?.LineweightHundredths : entity.Lineweight);
            case CadQuickSelectProperty.Area:
                return NumberMatches(CadQuickSelectCriteria.AreaOf(entity));
            case CadQuickSelectProperty.Radius:
                return NumberMatches(entity switch { CadCircle c => c.Radius, CadArc a => a.Radius, _ => (double?)null });
            default:
                return false;
        }
    }

    private bool TextMatches(string actual)
    {
        var expected = Value.Trim();
        return Operator switch
        {
            CadQuickSelectOperator.Equal => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            CadQuickSelectOperator.NotEqual => !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            CadQuickSelectOperator.Wildcard => WildcardMatch(actual, expected),
            _ => false,
        };
    }

    private bool NumberMatches(double? actual)
    {
        if (actual is not { } a || !double.TryParse(Value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var expected))
        {
            return false;
        }

        const double tolerance = 1e-9;
        return Operator switch
        {
            CadQuickSelectOperator.Equal => Math.Abs(a - expected) <= tolerance,
            CadQuickSelectOperator.NotEqual => Math.Abs(a - expected) > tolerance,
            CadQuickSelectOperator.GreaterThan => a > expected,
            CadQuickSelectOperator.LessThan => a < expected,
            _ => false,
        };
    }

    /// <summary>Usporedba uzorka s <c>*</c> i <c>?</c> (bez razlikovanja velikih i malih slova).</summary>
    public static bool WildcardMatch(string text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(text, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }
}

/// <summary>Svojstva koja SELECTSIMILAR mora podudarati s odabranim objektom (SELECTSIMILAR → Settings), kao u AutoCAD-u.</summary>
[Flags]
public enum CadSelectSimilarProperties
{
    None = 0,
    Color = 1,
    Layer = 2,
    Linetype = 4,
    Lineweight = 8,

}
