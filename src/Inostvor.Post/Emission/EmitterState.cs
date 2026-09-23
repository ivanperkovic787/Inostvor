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

    /// <summary>Početak nove emisije — jedina točka na kojoj stanje nastaje.</summary>
    public void Reset(Point2 workOrigin)
    {
        LastMotionCode = null;
        LastFeed = null;
        WorkOrigin = workOrigin;
    }
}
