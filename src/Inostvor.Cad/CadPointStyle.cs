namespace Inostvor.Cad;

/// <summary>Oblik oznake točke (kao PDMODE u AutoCAD-u).</summary>
public enum CadPointShape
{
    /// <summary>Mala točka.</summary>
    Dot,

    /// <summary>Bez prikaza (ostaje samo kružnica/kvadrat ako su uključeni).</summary>
    None,

    /// <summary>Znak plus.</summary>
    Plus,

    /// <summary>Znak X.</summary>
    Cross,

    /// <summary>Okomita crtica.</summary>
    Tick,
}

/// <summary>Stil prikaza objekata POINT (kao PDMODE/PDSIZE): oblik, dodatna kružnica/kvadrat i veličina u jedinicama crteža. Vrijedi za sve točke.</summary>
public sealed record CadPointStyle(CadPointShape Shape, bool Circle, bool Square, double Size)
{
    /// <summary>Zadani stil: plus veličine 3 jedinice.</summary>
    public static CadPointStyle Default { get; } = new(CadPointShape.Plus, false, false, 3.0);

    /// <summary>Stil koji se trenutno koristi za prikaz i odabir točaka (korisnička postavka, jedan za cijelu aplikaciju).</summary>
    public static CadPointStyle Current { get; set; } = Default;

    /// <summary>Ispravan stil: poznat oblik i konačna veličina veća od nule.</summary>
    public bool IsValid => Enum.IsDefined(Shape) && double.IsFinite(Size) && Size > 0;
}
