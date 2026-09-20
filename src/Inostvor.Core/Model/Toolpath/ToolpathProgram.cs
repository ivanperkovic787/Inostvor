using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Toolpath;

/// <summary>Uloga poteza u sekvenci — simulacija i postprocesori razlikuju faze bez parsiranja.</summary>
public enum MoveKind
{
    LeadIn = 0,
    Cut = 1,
    LeadOut = 2,
    Overcut = 3,
}

/// <summary>
/// Jedan potez rezanja: geometrija (linija ili luk — first-class), uloga i posmak.
/// POTPUNO NEUTRALAN: nema G-koda, nema dijalekta, nema kontrolera. Postprocesor
/// (M7) je JEDINO mjesto gdje iz ovoga nastaje G-kod; simulacija (M6) koristi
/// isti model (Length + FeedRate ⇒ trajanje, Geometry.PointAt(t) ⇒ aktivna točka).
/// </summary>
/// <param name="Geometry">Linija ili luk u world koordinatama. [mm]</param>
/// <param name="Kind">Uloga poteza.</param>
/// <param name="FeedRate">Posmak. [mm/min]</param>
public sealed record CutMove(ISegment Geometry, MoveKind Kind, double FeedRate)
{
    public double Length => Geometry.Length;

    /// <summary>Trajanje poteza. [s]</summary>
    public double Duration => FeedRate > 0 ? Length / FeedRate * 60.0 : 0.0;

    /// <summary>
    /// ADR-040 A-6: efektivno primijenjeno Path Rule na ovaj potez (<c>null</c> = nijedno). ADITIVNO —
    /// ne dira geometriju ni feed-logiku; postprocesor/simulacija ga ignoriraju, samo preview/legenda ga čitaju.
    /// Init-svojstvo (NE ctor-param) pa svi postojeći <c>new CutMove(g, kind, feed)</c> ostaju nepromijenjeni.
    /// </summary>
    public PathRuleTag? Rule { get; init; }
}

/// <summary>
/// N4c: ŠTO je ovaj brzi hod u programu. Nije svojstvo geometrije nego značenja — ista crta od točke do
/// točke znači različite stvari operateru.
/// </summary>
public enum RapidKind
{
    /// <summary>Prijelaz između kontura ISTOG komada. Najčešći slučaj, pa je i default.</summary>
    WithinPart = 0,

    /// <summary>Vodeći hod iz nul-točke do prvog proboda — odakle baklja kreće.</summary>
    Leading = 1,

    /// <summary>
    /// Prijelaz s jednog komada na drugi na limu. Jedini brzi hod koji operater može skratiti mijenjanjem
    /// redoslijeda (N3), pa ga se isplati vidjeti odvojeno.
    /// </summary>
    BetweenParts = 2,
}

/// <summary>Brzi pomak (torch ugašen) — eksplicitno u programu radi simulacije.</summary>
public sealed record RapidMove(Point2 From, Point2 To)
{
    public double Length => From.DistanceTo(To);

    /// <summary>
    /// N4c: vrsta brzog hoda. Init-svojstvo s defaultom (isti obrazac kao <see cref="CutMove.Rule"/> i
    /// <see cref="CutSequence.PierceTime"/>) — postojeći <c>new RapidMove(from, to)</c> ostaju nepromijenjeni.
    ///
    /// SAMO PRIKAZ. Ne utječe na G-kod, statistiku ni simulaciju; postprocesor ga ne čita.
    /// </summary>
    public RapidKind Kind { get; init; } = RapidKind.WithinPart;
}

/// <summary>
/// Jedna sekvenca rezanja = jedan pierce: brzi dolazak, probijanje na PiercePoint,
/// pa neprekinuti niz poteza (lead-in → cut → overcut → lead-out).
/// </summary>
public sealed record CutSequence(
    int SourceContourId,
    Point2 PiercePoint,
    IReadOnlyList<CutMove> Moves)
{
    public Point2 EndPoint => Moves.Count > 0 ? Moves[^1].Geometry.EndPoint : PiercePoint;

    public double CutLength => Moves.Sum(m => m.Length);

    /// <summary>
    /// T2: trajanje probijanja OVE sekvence [s] — IZVEDENI IZVRŠNI SNAPSHOT tehnologije, točno kao što je
    /// <see cref="CutMove.FeedRate"/> snapshot <c>TechnologySettings.FeedRate</c>. Autoritet ostaje
    /// <c>TechnologySettings</c> na dijelu; ovdje stoji što stroj mora napraviti NA TOJ sekvenci.
    ///
    /// ZAŠTO: lim nosi sekvence više dijelova koji smiju imati RAZLIČITE tehnologije (grupa je
    /// Stroj+Materijal+Debljina, a <c>TechnologyProfileLookup</c> po tom ključu vraća više profila). Kad se lim
    /// spljošti u jedan <see cref="ToolpathProgram"/>, jedna globalna <c>Technology</c> više ne može opisati
    /// svaki pierce — pa bi „uzmi prvu" bio lažan podatak u vremenu simulacije i planiranju pauza.
    ///
    /// PISAC JE SAMO <c>ToolpathGenerator</c>. Nitko iz ovoga ne smije zaključivati o tehnologiji dijela.
    /// Zastarjeti ne može: <c>CacheKey.CanonicalTechnology</c> već sadrži <c>pierce=</c>, pa promjena
    /// tehnologije mijenja otisak → putanja se preračuna.
    ///
    /// DEFAULT NIJE ZA DESERIJALIZACIJU. Stari cache se ne učitava (bump <c>CacheKey.PipelineVersion</c>),
    /// pa default postoji isključivo zato da ~35 postojećih <c>new CutSequence(id, p, moves)</c> u testovima
    /// ostanu nepromijenjeni — isti obrazac kao <see cref="CutMove.Rule"/> (init-svojstvo, NE ctor-param).
    /// </summary>
    public double PierceTime { get; init; } = 0.6;
}

/// <summary>Sažeta statistika programa — izračunata jednom, bez parsiranja G-koda.</summary>
public sealed record ToolpathStatistics(
    double CutLength,
    double RapidLength,
    double CutTimeSeconds,
    double RapidTimeSeconds,
    double PierceTimeSeconds,
    int PierceCount)
{
    public double TotalTimeSeconds => CutTimeSeconds + RapidTimeSeconds + PierceTimeSeconds;
}

/// <summary>
/// Cijeli program: naizmjenično Rapids[i] → Sequences[i]. Rapids.Count == Sequences.Count
/// (prvi rapid kreće iz ishodišta stroja). Sve što treba simulaciji i postprocesoru.
/// </summary>
public sealed record ToolpathProgram(
    IReadOnlyList<CutSequence> Sequences,
    IReadOnlyList<RapidMove> Rapids,
    TechnologySettings Technology,
    ToolpathStatistics Statistics)
{
    public static ToolpathProgram Empty { get; } = new(
        [], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
}
