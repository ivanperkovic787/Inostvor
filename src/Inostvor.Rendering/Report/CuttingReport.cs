#pragma warning disable CS1591, RS0016 // izvještaj rezanja: javni API se ne bilježi u PublicAPI dok se ne stabilizira
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Rendering.Report;

/// <summary>Jedna pozicija na limu u izvještaju: redni broj rezanja, naziv, gabarit, neto površina, masa i oblik (konture u koordinatama lima).</summary>
public sealed record CuttingReportPart(
    int Number,
    string Name,
    double WidthMm,
    double HeightMm,
    double NetAreaMm2,
    double? MassKg,
    IReadOnlyList<Contour> Contours);

/// <summary>
/// Podaci A4 izvještaja rezanja JEDNOG lima. Gradi ih ViewModel (jedan izvor istine), a <see cref="CuttingReportRenderer"/> ih samo crta.
/// Mase su <c>null</c> kad gustoća materijala nije zadana (mase se ne računaju).
/// </summary>
public sealed record CuttingReport
{
    public string JobName { get; init; } = "";

    /// <summary>„Lim 2 od 5" ili „Lim 1".</summary>
    public string SheetLabel { get; init; } = "";

    /// <summary>Broj ponavljanja ovog lima (koliko se puta isti program reže). Zadano 1.</summary>
    public int RepeatCount { get; init; } = 1;

    public double SheetWidthMm { get; init; }

    public double SheetHeightMm { get; init; }

    public string Material { get; init; } = "";

    public double ThicknessMm { get; init; }

    public string Machine { get; init; } = "";

    public string Technology { get; init; } = "";

    /// <summary>Trenutak ispisa (datum i vrijeme sa sekundama).</summary>
    public DateTime PrintedAt { get; init; }

    public IReadOnlyList<CuttingReportPart> Parts { get; init; } = [];

    /// <summary>Linije reza ostatka (koordinate lima), crtaju se narančasto isprekidano.</summary>
    public IReadOnlyList<IReadOnlyList<Point2>> RemnantLines { get; init; } = [];

    /// <summary>Procijenjeno ukupno vrijeme jednog lima. [s] <c>null</c> = putanja nije izračunata.</summary>
    public double? TotalTimeSeconds { get; init; }

    public int PierceCount { get; init; }

    public double CutLengthMm { get; init; }

    /// <summary>Svi brzi hodovi. [mm]</summary>
    public double RapidLengthMm { get; init; }

    /// <summary>Prazan hod između komada (plava crtkana linija). [mm]</summary>
    public double EmptyTravelMm { get; init; }

    public double? PartsMassKg { get; init; }

    public double? RemnantMassKg { get; init; }

    public double? ScrapMassKg { get; init; }

    public double? SheetMassKg { get; init; }

    /// <summary>Iskoristivost lima. [%]</summary>
    public double UtilizationPercent { get; init; }

    /// <summary>Iskoristivost bez ostatka. [%] <c>null</c> kad ostatka nema.</summary>
    public double? UtilizationWithoutRemnantPercent { get; init; }

    /// <summary>Površina korisnog ostatka. [mm²] 0 = nema.</summary>
    public double RemnantAreaMm2 { get; init; }

    /// <summary>Slika logotipa (PNG/JPEG) za okvir gore lijevo; <c>null</c> = prazan okvir s natpisom „LOGO".</summary>
    public byte[]? LogoImage { get; init; }
}
