using Inostvor.Core.Model.Machines;
using Inostvor.Post.Emission;
using Inostvor.Sdk.Post;

namespace Inostvor.Post.Plugins;

/// <summary>
/// EC300 (DigitalDream) — Mach3 dijalekt sa specifičnom pierce sekvencom:
/// dodatni G04 P0.3 nakon paljenja luka (stabilizacija prije glavnog dwella;
/// EC300 firmware nema pouzdan G31, touch-off ide kroz ProbeMacro profila).
/// OBIČAN plugin — ista pravila kao svi budući kontroleri.
///
/// <para><b>ZAMRZNUT (2026-09-23).</b> Hardver je povučen iz pogona, pa nijedna tvrdnja o ponašanju ovog
/// kontrolera više nije provjerljiva. Sekvenca se zato NE MIJENJA — ni da se „popravi". Konkretno,
/// <c>Probe</c> namjerno nema <see cref="PostStepEffects.ResetsModalFeed"/>: da UCCNC nakon G31 zadržava
/// probni posmak utvrđeno je na UC300ETH-u (vidi ADR-042 §13), a EC300 je drugi firmware koji, po vlastitoj
/// dokumentaciji, G31 nema pouzdan. Dodati deklaraciju „jer je vjerojatno" značilo bi izmisliti ponašanje
/// stroja iz koda — upravo ono što ADR-042 sprječava.</para>
///
/// <para>Zadržan je jer u zlatnoj mreži igra ulogu DRUGOG kontrolera: dokazuje da <c>PostSequence</c> nosi
/// stvarnu razliku između dva stroja (§12), a ta uloga ne traži hardver. Referentni kontroler za sve
/// nove odluke je UC300ETH (CNCdrive / UCCNC), jedini u pogonu.</para>
/// </summary>
internal sealed class Ec300PostPlugin : IPostProcessorPlugin
{
    public string Id => "inostvor.post.ec300";

    public string DisplayName => "EC300 (Mach3 dijalekt)";

    public GCodeDialect DefaultDialect { get; } = new()
    {
        Name = "EC300",
        FileExtension = ".tap",
        Decimals = 3,
        HeaderLines =
        [
            "( Inostvor - {POST} - {MACHINE} )",
            "( Sekvenci: {SEQUENCES} | Rez: {CUTLENGTH} mm | Vrijeme: {TOTALTIME} s )",
        ],
        FooterLines = ["M05", "M30"],
    };

    public IPostProcessor Create(GCodeDialect dialect, MachineProfile profile)
        => new Ec300Post(dialect, profile);

    private sealed class Ec300Post(GCodeDialect dialect, MachineProfile profile) : GCodePostBase(dialect, profile)
    {
        /// <summary>
        /// 042-1f — PRVI DOKAZ IZRAZIVOSTI: EC300 se od osnovne sekvence razlikuje u JEDNOM koraku
        /// (dodatni <c>G04 P0.3</c> za stabilizaciju luka). Sada je to doista jedan korak više, a ne
        /// prepisan cijeli postupak — što je bio jedini raspoloživ način dok je sekvenca bila metoda.
        ///
        /// <para><b>NAMJERNO BEZ <c>ResetsModalFeed</c> na <c>Probe</c>.</b> To je kvar iz ADR-042 §13,
        /// a ne propust ovog prijevoda: EC300 danas ne obnavlja posmak nakon sondiranja. 042-1f mora
        /// biti bajt-identičan, pa se zatečeno ponašanje prevodi kakvo jest. Popravak je OTKAZAN (§13.3 — nema
        /// hardvera, nema provjere); da se izvodi,
        /// se ovdje dodaje JEDNA deklaracija, bez ijedne druge izmjene — upravo to je poanta cijelog
        /// lanca: ispravak kontrolerskog ponašanja postaje promjena podatka.</para>
        ///
        /// <para>0.3 je literal jer nije ni svojstvo stroja ni tehnologije — postoji samo ovdje.</para>
        /// </summary>
        private static readonly PostSequence Ec300PierceSequence = new()
        {
            Name = "Probod (EC300)",
            Steps =
            [
                new PostSequenceStep
                {
                    Kind = PostStepKind.Probe,
                    Parameters = [Bind(PostParameterSource.MachineProfile, "ProbeMacro")],
                },
                new PostSequenceStep
                {
                    Kind = PostStepKind.MoveToPierceHeight,
                    Parameters = [Bind(PostParameterSource.Technology, "PierceHeight")],
                },
                new PostSequenceStep
                {
                    Kind = PostStepKind.TorchOn,
                    Parameters = [Bind(PostParameterSource.Dialect, "TorchOnCode")],
                },
                new PostSequenceStep { Kind = PostStepKind.Dwell, Parameters = [Literal(0.3)] },
                new PostSequenceStep
                {
                    Kind = PostStepKind.Dwell,
                    Parameters = [Bind(PostParameterSource.Technology, "PierceTime")],
                },
                new PostSequenceStep
                {
                    Kind = PostStepKind.MoveToCutHeight,
                    Parameters = [Bind(PostParameterSource.Technology, "CutHeight")],
                },
            ],
        };

        protected override PostSequence PierceSequence => Ec300PierceSequence;
    }
}
