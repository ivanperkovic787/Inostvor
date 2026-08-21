using Inostvor.Kernel;

namespace Inostvor.Core.Model.Geometry;

/// <summary>Postavke detekcije kontura.</summary>
public sealed record ContourBuildSettings
{
    /// <summary>
    /// Maksimalni razmak krajnjih točaka koji se automatski premošćuje. [mm]
    /// Svako premoštenje se bilježi u <see cref="ContourJoin"/>.
    /// </summary>
    public double JoinTolerance { get; init; } = Tolerance.DefaultContourJoin;

    /// <summary>
    /// ADR-026: skoro-zatvorena kontura čiji su VLASTITI krajevi unutar ovog praga zatvara se
    /// premošćivanjem (sintetički <c>LineSeg(kraj → početak)</c>). Odvojeno od <see cref="JoinTolerance"/>
    /// (koji vodi lančanje) — primjenjuje se ISKLJUČIVO na krajeve istog lanca, nikad kao spajanje
    /// susjednih kontura. Sliver zaštita (dijagonala gabarita ≥ 3× gap) sprječava degenerirane petlje. [mm]
    /// </summary>
    public double CloseGapTolerance { get; init; } = 1.0;

    /// <summary>
    /// Segmenti KRAĆI od ovoga odbacuju se pri gradnji konture — normalizacija ulaza (artefakti
    /// crteža ispod praktičnog minimuma za rezanje, npr. 0.0007 mm). Čisto uklanjanje: susjedni
    /// segmenti se NE spajaju, krajevi se NE mijenjaju, nema healinga; preostala rupa (&lt; ovog praga)
    /// upija je <see cref="JoinTolerance"/> u <c>Polyline2</c>. Determinističko. [mm]
    /// </summary>
    public double MinimumSegmentLength { get; init; } = 0.01;

    public static ContourBuildSettings Default { get; } = new();
}
