namespace Inostvor.Cad;

/// <summary>
/// Jedinice crteža prema <c>$INSUNITS</c> izvorne datoteke (E1a). Samo INFORMACIJA: CAD ne skalira geometriju ni pri čitanju ni pri
/// spremanju. <see cref="Unitless"/> = zaglavlje izričito deklarira 0; <see cref="Undeclared"/> = varijable <c>$INSUNITS</c> uopće nema
/// u zaglavlju (netDxf obje situacije čita kao „bez jedinica", pa ih razlikuje sirovo čitanje zaglavlja).
/// </summary>
public enum CadDrawingUnits
{
    /// <summary><c>$INSUNITS = 0</c> (izričito bez jedinica).</summary>
    Unitless = 0,

    /// <summary>U zaglavlju nema varijable <c>$INSUNITS</c> (ili zapis nije čitljiv).</summary>
    Undeclared,

    Millimeters,

    Centimeters,

    Meters,

    Inches,

    Feet,

    /// <summary>Deklarirana vrijednost koju CAD ne prepoznaje (npr. kilometri, nepoznat kod); ime je u <see cref="CadDocument.SourceUnitsName"/>.</summary>
    Other,
}

/// <summary>Oznake i pretvorba <c>$INSUNITS</c> koda u <see cref="CadDrawingUnits"/> (isti skup jedinica kao uvoz u Job).</summary>
public static class CadDrawingUnitsInfo
{
    /// <summary>Kratka oznaka za prikaz mjera; <c>jed.</c> (jedinice crteža) za sve čija veličina nije potvrđena.</summary>
    public static string Label(CadDrawingUnits units) => units switch
    {
        CadDrawingUnits.Millimeters => "mm",
        CadDrawingUnits.Centimeters => "cm",
        CadDrawingUnits.Meters => "m",
        CadDrawingUnits.Inches => "in",
        CadDrawingUnits.Feet => "ft",
        _ => "jed.",
    };

    /// <summary>Kod iz zaglavlja (<c>null</c> = varijable nema) → jedinice. DXF: 0 bez jedinica, 1 inči, 2 stope, 4 mm, 5 cm, 6 m.</summary>
    public static CadDrawingUnits FromInsUnitsCode(int? code) => code switch
    {
        null => CadDrawingUnits.Undeclared,
        0 => CadDrawingUnits.Unitless,
        1 => CadDrawingUnits.Inches,
        2 => CadDrawingUnits.Feet,
        4 => CadDrawingUnits.Millimeters,
        5 => CadDrawingUnits.Centimeters,
        6 => CadDrawingUnits.Meters,
        _ => CadDrawingUnits.Other,
    };

    /// <summary>Veličina jedne jedinice u milimetrima; <c>null</c> kad nije poznata (bez jedinica, nedeklarirano, ostalo).</summary>
    public static double? MillimetersPerUnit(CadDrawingUnits units) => units switch
    {
        CadDrawingUnits.Millimeters => 1.0,
        CadDrawingUnits.Centimeters => 10.0,
        CadDrawingUnits.Meters => 1000.0,
        CadDrawingUnits.Inches => 25.4,
        CadDrawingUnits.Feet => 304.8,
        _ => null,
    };

    /// <summary>
    /// Kod koji CAD zapisuje u <c>$INSUNITS</c> za poznate jedinice (obrnuto od <see cref="FromInsUnitsCode"/>): 0 bez jedinica, 1 inči,
    /// 2 stope, 4 mm, 5 cm, 6 m. <c>null</c> za <see cref="CadDrawingUnits.Undeclared"/> (nema koda; zapisuje se 0 jer DXF zapis ne
    /// može izostaviti varijablu) i za <see cref="CadDrawingUnits.Other"/> (kod je izvorni podatak dokumenta, ne izvodi se).
    /// </summary>
    public static int? KnownInsUnitsCode(CadDrawingUnits units) => units switch
    {
        CadDrawingUnits.Unitless => 0,
        CadDrawingUnits.Inches => 1,
        CadDrawingUnits.Feet => 2,
        CadDrawingUnits.Millimeters => 4,
        CadDrawingUnits.Centimeters => 5,
        CadDrawingUnits.Meters => 6,
        _ => null,
    };
}
