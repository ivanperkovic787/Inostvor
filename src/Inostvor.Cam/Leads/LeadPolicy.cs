using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Kontekst policy-odluke o JEDNOM lead-in kandidatu koji je PROŠAO geometrijsku evaluaciju
/// (<see cref="LeadEvaluator"/>). Nosi samo veličine potrebne za PRAVILA — bez geometrije/indeksa.
/// </summary>
internal readonly record struct LeadInDecision(
    int RingCount,
    Vector2 CutTangent,     // pose.Tangent — smjer reza na točki prianjanja
    Vector2 LeadExitDir,    // izlazni smjer lead-ina (tangenta na kraju)
    bool IsReanchor,        // anchorEdge >= 0 (proboj re-usidren na sredinu brida)
    double GeometricScore); // eval.Score

/// <summary>
/// ADR-043 B-1: kontekst policy-odluke o JEDNOM lead-out kandidatu koji je PROŠAO geometrijsku evaluaciju.
/// Simetrično <see cref="LeadInDecision"/> — nosi samo veličine potrebne za PRAVILA.
///
/// <paramref name="IsTangentContinuation"/>: zamah luka NASTAVLJA rotacijski smisao reza (baklja izlazi „naprijed").
/// Suprotni predznak je zrcalna četvrtina oko iste točke — također tangentna u dodiru, ali odvodi izlaz ≈180° natrag.
/// <paramref name="IsCornerPierce"/>: proboj je re-usidren na sredinu brida (poligon/utor) — domena pravila #122.
/// </summary>
internal readonly record struct LeadOutDecision(
    bool IsTangentContinuation,
    bool IsCornerPierce,
    double DistFromLeadIn,
    double GeometricScore);

/// <summary>
/// ADR-043: lead-PRAVILA odvojena od mehanizma (<see cref="LeadPlacer"/>). Placer generira kandidate,
/// evaluira geometriju i vodi prostorni indeks; OVAJ sloj donosi ODLUKE koje su pravila (prihvat povrh
/// geometrije, scoring, izbor lead-outa). Deterministički, bez skrivenog stanja: isti ulaz → isti izlaz.
/// NE dodaje nove tipove leada — samo sadrži postojeća pravila na jednom, imenovanom, testabilnom mjestu.
/// </summary>
internal interface ILeadPolicy
{
    /// <summary>Treba li proboj re-usidriti na sredinu brida (vs originalni start prstena)?</summary>
    bool PreferReanchor(int ringCount, bool startIsSmooth);

    /// <summary>Policy filter POVRH geometrije: prihvatiti ovaj (geometrijski valjani) lead-in?</summary>
    bool AcceptLeadIn(in LeadInDecision d);

    /// <summary>Konačni score kandidata (geometrijski score + policy bonusi).</summary>
    double ScoreLeadIn(in LeadInDecision d, bool preferReanchor);

    /// <summary>Lead-out izbor: je li <paramref name="candidate"/> bolji od dosadašnjeg <paramref name="best"/>?</summary>
    bool LeadOutIsBetter(in LeadOutDecision candidate, in LeadOutDecision best);
}

/// <summary>
/// Zadana lead-politika — postojeća pravila iz LeadPlacera, preseljena 1:1 (ADR-043, behavior-preserving).
/// </summary>
internal sealed class DefaultLeadPolicy : ILeadPolicy
{
    /// <summary>Bonus scorea kad se rez NE mora re-usidriti (izbjegava nepotrebnu perturbaciju npr. kruga).</summary>
    private const double NoReanchorBonus = 0.25;

    // Proboj na SREDINU brida (tangentan „V") kod poligona/utora; iznimka: glatki start (krug) i
    // KERF-SPLITANE konture (>1 prsten) gdje bi pomak proboda mogao odvesti lead u most materijala.
    public bool PreferReanchor(int ringCount, bool startIsSmooth)
        => ringCount == 1 && !startIsSmooth;

    // G1 kontinuitet: anti-tangentni lead-in (dot<0) je geometrijski valjan (u otpadu), ali radi 180°
    // preokret na spoju lead-in→rez (baklja ide unatrag). Odbaci ga — ALI SAMO za JEDNOPRSTENASTE
    // konture, gdje je tangentni kandidat uvijek dostupan. Kod kerf-splitanih (>1 prsten) sadržavanje u
    // slugu dominira i jedini dobro-sadržani lead može biti anti-tangentan → NE filtriraj (ne gubi valjani lead).
    public bool AcceptLeadIn(in LeadInDecision d)
        => !(d.RingCount == 1 && d.LeadExitDir.Dot(d.CutTangent) < 0.0);

    public double ScoreLeadIn(in LeadInDecision d, bool preferReanchor)
        => d.GeometricScore + (preferReanchor == d.IsReanchor ? NoReanchorBonus : 0.0);

    /// <summary>
    /// ADR-043 B-1: izbor lead-outa ovisi o VRSTI proboda.
    ///
    /// GLATKA kontura (krug i sl., proboj na originalnom startu): baklja mora IZAĆI U TANGENTI — tangencijalni
    /// nastavak ima apsolutni prioritet. Zrcalna četvrtina je i dalje kandidat, ali samo kad nastavak ne prođe
    /// geometrijsku evaluaciju (tada ga placer uopće ne ponudi), pa nikad ne gubimo valjani lead-out.
    ///
    /// KUTNI proboj (re-usidren na sredinu brida — poligon/utor): ostaje pravilo #122 — lead-out mora s lead-inom
    /// tvoriti „V", dakle primarno ŠTO DALJE od lead-ina, tie-break po kvaliteti.
    /// </summary>
    public bool LeadOutIsBetter(in LeadOutDecision candidate, in LeadOutDecision best)
    {
        if (!candidate.IsCornerPierce)
        {
            return candidate.IsTangentContinuation != best.IsTangentContinuation
                ? candidate.IsTangentContinuation
                : candidate.GeometricScore > best.GeometricScore;
        }

        return candidate.DistFromLeadIn > best.DistFromLeadIn + Tolerance.Geometric
               || (candidate.DistFromLeadIn > best.DistFromLeadIn - Tolerance.Geometric
                   && candidate.GeometricScore > best.GeometricScore);
    }
}
