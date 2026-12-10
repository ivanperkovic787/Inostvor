namespace Inostvor.Core.Model.Project;

/// <summary>Način obrade posla: pojedinačno rezanje ili nesting (slaganje na lim).</summary>
public enum CuttingMode
{
    Individual = 0,
    Nesting = 1,
}

/// <summary>
/// Raspoloživi lim (zaliha): materijal + debljina + dimenzije + koliko ih ima. Nesting
/// bira lim odgovarajuće debljine i slaže dijelove; ako ne stane, traži sljedeći.
/// </summary>
public sealed record SheetStock
{
    /// <summary>Stabilan identitet lima (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Material { get; init; } = "";

    /// <summary>Debljina lima. [mm]</summary>
    public double ThicknessMm { get; init; }

    /// <summary>Širina lima. [mm]</summary>
    public double Width { get; init; }

    /// <summary>Visina lima. [mm]</summary>
    public double Height { get; init; }

    /// <summary>Koliko takvih limova imamo na raspolaganju (0 = neograničeno).</summary>
    public int Quantity { get; init; } = 1;

    /// <summary>Lim je uvezen kao ostatak (DXF <c>ostatak_ŠxVxdebljina</c>): u popisu se zove „Ostatak".</summary>
    public bool IsRemnant { get; init; }

    /// <summary>
    /// Izrezi ostatka (rupe od prije izrezanih pozicija) u koordinatama lima: svaki je zatvoren poligon kao ravni niz
    /// x0, y0, x1, y1, … Nepomični su i vidljivi na limu; prazno kod običnog lima.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<double>> Cutouts { get; init; } = [];

    /// <summary>
    /// Stvarni obris ostatka kad nije pravokutnik (npr. stepeničasti rez): zatvoren poligon x0, y0, x1, y1, … u koordinatama lima.
    /// Prazno = pravokutni lim. Iznutra je metal, izvan obrisa (unutar gabarita) materijala nema.
    /// </summary>
    public IReadOnlyList<double> Outline { get; init; } = [];
}
