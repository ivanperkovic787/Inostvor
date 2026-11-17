using Inostvor.Kernel.Primitives;

namespace Inostvor.Post.Emission;

/// <summary>
/// 042-1c: MODALNO STANJE jedne emisije, izvučeno iz privatnih polja <see cref="GCodePostBase"/>.
///
/// <para><b>Zašto postoji:</b> ADR-042 §13. Dok su <c>_lastFeed</c> i <c>_lastMotionCode</c> bili
/// <c>private</c>, konkretan postprocesor koji nadjača sekvencu nije ih mogao ni pročitati ni postaviti.
/// EC300 je tako prepisivanjem <c>EmitPierceSequence</c> tiho izgubio reset posmaka nakon probe makroa —
/// i nije ga mogao vratiti, jer polje nije bilo dosegljivo. Nasljeđivanje ne može održati stanje koje
/// ne vidi.</para>
///
/// <para><b>Što ovo NIJE:</b> ovo nije sekvenca ni njezin motor (042-1d/1e). Ovdje se ništa ne odlučuje —
/// samo se pamti ono što je modalno, tj. što G-kod NE ponavlja jer kontroler to već zna.</para>
///
/// <para>Stanje je vezano uz JEDAN poziv <c>Generate</c> i na njegovu se ulazu uvijek resetira, pa ne
/// može procuriti između dva programa.</para>
/// </summary>
internal sealed class EmitterState
{
    /// <summary>
    /// Zadnji emitirani motion kod (G00/G01/G02/G03) ili <c>null</c> ako ga još nije bilo. Uz
    /// <c>Dialect.ModalMotionCodes</c> uzastopni isti kod se ne ponavlja.
    /// </summary>
    public string? LastMotionCode { get; set; }

    /// <summary>
    /// Zadnji emitirani posmak u jedinicama DIJALEKTA (ne nužno mm/min) ili <c>null</c> kad je stanje
    /// posmaka „prljavo" pa ga prvi sljedeći rezni potez mora ponovno emitirati.
    ///
    /// <para><c>null</c> nakon probe makroa NIJE optimizacija nego ispravnost: UCCNC nakon izlaska iz
    /// G31 zadržava probni posmak, pa bi izostanak ponovnog <c>F</c> značio da stroj prvi rez vozi
    /// brzinom sondiranja.</para>
    /// </summary>
    public double? LastFeed { get; set; }

    /// <summary>
    /// C: nul-točka lima — točka koju stroj vidi kao <c>X0 Y0</c>. Single Part je nosi već ugrađenu u
    /// geometriju (<c>Part.OriginOffset</c>), pa je ondje <see cref="Point2.Origin"/>; drugi pomak bio bi
    /// dvostruko računanje.
    /// </summary>
    public Point2 WorkOrigin { get; set; } = Point2.Origin;

    /// <summary>
    /// Rotacija koordinatnog sustava stroja: kut OS-ZA X stroja mjeren suprotno od kazaljke na satu od osi X lima
    /// (0, 90, 180, 270). 0 = zadano (X udesno, Y gore). Npr. ishodište gore lijevo, X dolje, Y udesno = 270.
    /// </summary>
    public int WorkRotationDegrees { get; set; }

    /// <summary>Početak nove emisije — jedina točka na kojoj stanje nastaje.</summary>
    public void Reset(Point2 workOrigin, int workRotationDegrees = 0)
    {
        LastMotionCode = null;
        LastFeed = null;
        WorkOrigin = workOrigin;
        WorkRotationDegrees = workRotationDegrees;
    }

    /// <summary>
    /// Točka lima → sustav stroja [mm]: <c>R(−θ)·(p − WorkOrigin)</c>. Za 0° je račun jednak starom (<c>p − WorkOrigin</c>), bez ikakve
    /// trigonometrije; ostali kutovi su točni umnošci 90°, pa nema grešaka zaokruživanja.
    /// </summary>
    public (double X, double Y) ToMachine(Point2 p) => ToMachineVector(p.X - WorkOrigin.X, p.Y - WorkOrigin.Y);

    /// <summary>Vektor (razlika točaka, npr. I/J luka) → sustav stroja: samo rotacija, bez pomaka ishodišta.</summary>
    public (double X, double Y) ToMachineVector(double dx, double dy) => WorkRotationDegrees switch
    {
        90 => (dy, -dx),
        180 => (-dx, -dy),
        270 => (-dy, dx),
        _ => (dx, dy),
    };
}
