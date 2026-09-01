namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-040: vrsta path-pravila (feed modifikator) — STABILAN javni ugovor. Interne CAM implementacije
/// (SmallCircleRule/SharpCornerRule) mapira <c>PathRuleFactory</c>; ovaj enum je deklarativni/serijalizabilni.
/// </summary>
public enum PathRuleKind
{
    /// <summary>Mali krug: <c>Threshold</c> = promjer [mm].</summary>
    SmallCircle = 0,

    /// <summary>Oštar kut: <c>Threshold</c> = unutarnji kut [°].</summary>
    SharpCorner = 1,

    /// <summary>ADR-040 A-7.2: mali otvor (zatvorena RUPA) — <c>Threshold</c> = najmanja dimenzija otvora [mm].
    /// Hvata i ne-kružne male otvore (kvadrat, prorez) koje SmallCircle promašuje; koristi postojeći Hole-kind.</summary>
    SmallHole = 2,
}

/// <summary>
/// ADR-040 A-7.2b: opseg (scope) primjene pravila po vrsti konture — koristi postojeću <c>Contour.Kind</c>
/// klasifikaciju. <see cref="All"/> = 0 = dosadašnje ponašanje (backward-compat default za stare <c>.ino</c>).
/// </summary>
public enum RuleScope
{
    /// <summary>Sve konture (bez ograničenja) — identično ponašanju prije A-7.2b.</summary>
    All = 0,

    /// <summary>Samo zatvorene rupe (<c>ContourKind.Hole</c>).</summary>
    Hole = 1,

    /// <summary>Samo vanjske (obodne) konture (<c>ContourKind.Outer</c>).</summary>
    Outer = 2,

    /// <summary>Samo otvorene putanje (<c>ContourKind.Open</c>).</summary>
    Open = 3,
}

/// <summary>
/// ADR-040 A-3/A-7.1: DEKLARATIVNA definicija jednog path-pravila. <paramref name="Threshold"/> je prag ovisan o
/// vrsti (promjer za SmallCircle, kut za SharpCorner); <paramref name="FeedFactor"/> je množitelj feeda (0..1].
/// <see cref="DistanceBeforeMm"/>/<see cref="DistanceAfterMm"/> (A-7.1) su OPCIJSKE: za SharpCorner &gt; 0 znače
/// „uspori samo toliko mm prije/poslije kuta" (distance-varijanta); 0 = cijeli potez (A-1, behavior-preserving).
/// Serijalizabilno (.ino) i kanonizabilno (fingerprint). NE zna za G-kod ni CAM izvedbu.
/// </summary>
public sealed record PathRuleDef(PathRuleKind Kind, double Threshold, double FeedFactor)
{
    /// <summary>A-7.1: mm PRIJE oštrog kuta koje treba usporiti (0 = cijeli potez). Relevantno za SharpCorner.</summary>
    public double DistanceBeforeMm { get; init; }

    /// <summary>A-7.1: mm POSLIJE oštrog kuta koje treba usporiti (0 = cijeli potez). Relevantno za SharpCorner.</summary>
    public double DistanceAfterMm { get; init; }

    /// <summary>A-7.2b: na koje se konture pravilo primjenjuje (default <see cref="RuleScope.All"/> = dosadašnje ponašanje).</summary>
    public RuleScope AppliesTo { get; init; }
}

/// <summary>
/// ADR-040 A-3 / ADR-045 A-8.2b.3: imenovani skup path-pravila kao SNAPSHOT u <see cref="TechnologySettings"/>
/// (kopija, ne živa referenca — ADR-031). Od A-8.2b.3 <see cref="Rules"/> su PLOSNATI <see cref="ConditionRuleDef"/>
/// (WHEN→THEN) — legacy <see cref="PathRuleDef"/> više NIJE storage model (živi samo kroz migraciju i FromLegacy).
/// Redoslijed <see cref="Rules"/> je deterministički (deklarirani redoslijed). <see cref="Id"/>/<see cref="Name"/> su
/// PROVENANCE (biblioteka); fingerprint vode PARAMETRI, ne Id. <see cref="Empty"/> = prazan (ne mijenja fingerprint).
/// </summary>
public sealed record PathRuleSet
{
    public string? Id { get; init; }

    public string? Name { get; init; }

    public IReadOnlyList<ConditionRuleDef> Rules { get; init; } = [];

    /// <summary>Prazan skup — bez pravila (zadano). Ne ulazi u <c>CanonicalTechnology</c>.</summary>
    public static PathRuleSet Empty { get; } = new();

    public bool IsEmpty => Rules.Count == 0;
}
