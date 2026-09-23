using Inostvor.Core.Model.Machines;
using Inostvor.Post.Emission;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// 042-1f — produkcijski postprocesor od sada prolazi kroz <see cref="PostSequenceEngine"/>.
///
/// <para>Glavno mjerilo su zlatne datoteke: šest njih mora ostati bajt-identično, što
/// <c>GoldenFileTests</c> i <c>GoldenEdgeCaseTests</c> već provjeravaju. Ovdje se čuva ONO ŠTO GOLDEN
/// NE VIDI — da je izlaz isti iz PRAVOG razloga, a ne slučajno.</para>
///
/// <para>Konkretno: zlatna datoteka ne razlikuje „posmak je obnovljen jer to sekvenca deklarira" od
/// „posmak je obnovljen jer motor pogađa što Probe znači". Ta razlika je cijeli ADR-042 §13.</para>
/// </summary>
public sealed class PierceSequenceMigrationTests
{
    private static readonly MachineProfile ProbingPlasma = new()
    {
        Name = "Golden Probe Plasma",
        PostProcessorId = "inostvor.post.mach3",
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    private static readonly MachineProfile PlainPlasma = new()
    {
        Name = "Plain Plasma",
        PostProcessorId = "inostvor.post.mach3",
        SafeZ = 10.0,
    };

    private static List<string> Mach3(MachineProfile profile)
    {
        var plugin = new Mach3PostPlugin();
        return [.. plugin.Create(plugin.DefaultDialect, profile)
            .Generate(GoldenTestProgram.Build()).GCode
            .Split('\n').Select(l => l.TrimEnd('\r'))];
    }

    private static List<string> Ec300(MachineProfile profile)
    {
        var plugin = new Ec300PostPlugin();
        return [.. plugin.Create(plugin.DefaultDialect, profile)
            .Generate(GoldenTestProgram.Build()).GCode
            .Split('\n').Select(l => l.TrimEnd('\r'))];
    }

    // ---- Osnovni probod ------------------------------------------------------------------------------

    /// <summary>Blok proboda, redak po redak, onakav kakav je bio i prije migracije.</summary>
    [Fact]
    public void OsnovniProbod_ImaIstiBlok()
    {
        var lines = Mach3(ProbingPlasma);
        var start = lines.IndexOf("M31");

        start.ShouldBeGreaterThan(0);
        lines.GetRange(start, 5).ShouldBe(["M31", "G00 Z3.8", "M03", "G04 P0.6", "G00 Z1.5"]);
    }

    /// <summary>
    /// Deklarirani <c>ResetsModalFeed</c> doista djeluje kroz produkcijski put: obje sekvence nose svoj
    /// <c>F</c>. Da je deklaracija ispala iz bazne sekvence, ovo bi palo — i <c>mach3_probe.tap</c> s njim.
    /// </summary>
    [Fact]
    public void ProbeMacro_ObnavljaPosmakUObjeSekvence()
        => Mach3(ProbingPlasma).Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(2);

    /// <summary>
    /// JEZGRA 1f. Bez sonde nema ni njezine posljedice: korak se preskače, pa se ne primjenjuje ni
    /// njegov <c>ResetsModalFeed</c> — iako ga bazna sekvenca deklarira.
    ///
    /// <para>Ovo je razlika koju je migracija mogla najlakše pokvariti. Bezuvjetna primjena nuspojave
    /// dala bi profilu bez sonde suvišan <c>F</c> u drugoj sekvenci i pomaknula <c>mach3_basic.tap</c>.
    /// Pravilo je zato: korak koji se nije dogodio nema posljedica.</para>
    /// </summary>
    [Fact]
    public void BezSonde_NemaRetkaNiLaznogReseta()
    {
        var lines = Mach3(PlainPlasma);

        lines.ShouldNotContain("M31");
        lines.Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(1);   // posmak ostao modalan
    }

    // ---- EC300: razlika je podatak, ne metoda --------------------------------------------------------

    /// <summary>EC300 dodaje točno jedan korak — i u izlazu je to točno jedan redak više.</summary>
    [Fact]
    public void Ec300_ImaDodatniDwell()
    {
        var lines = Ec300(ProbingPlasma);
        var start = lines.IndexOf("M31");

        lines.GetRange(start, 6).ShouldBe(["M31", "G00 Z3.8", "M03", "G04 P0.3", "G04 P0.6", "G00 Z1.5"]);
    }

    /// <summary>
    /// EC300 i dalje NE obnavlja posmak (ADR-042 §13) — jer to njegova sekvenca ne deklarira, a motor
    /// ne pogađa. Popravak je 042-2 i tada se ovaj test mijenja svjesno, uz komentar.
    /// </summary>
    [Fact]
    public void Ec300_JosUvijekNeObnavljaPosmak()
    {
        var lines = Ec300(ProbingPlasma);

        lines.Count(l => l == "M31").ShouldBe(2);
        lines.Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>
    /// Razlika između dva kontrolera je od sada razlika DVIJU LISTA KORAKA, a ne dvaju postupaka — cilj
    /// iz ADR-042 §12. Ovdje se ta tvrdnja izriče točno: uklone li se zaglavlje (nosi ime dijalekta) i
    /// umetnuti <c>G04 P0.3</c>, ostaje TOČNO JEDNA razlika u cijelom programu.
    ///
    /// <para>I ta jedna razlika je §13: EC300 ne obnavlja posmak, pa luk druge sekvence ostaje bez
    /// <c>F</c>. Dakle nije stvar prijevoda nego zatečenog kvara — i kad ga 042-2 popravi, ovaj će test
    /// pasti. To je namjera: tada se razlika svodi na nulu i tvrdnja se mijenja u „nema razlike osim
    /// jednog koraka".</para>
    /// </summary>
    [Fact]
    public void RazlikaKontrolera_JeJedanKorakIJedanNepopravljeniKvar()
    {
        var mach3 = Mach3(ProbingPlasma).Skip(1).ToList();                             // bez zaglavlja
        var ec300 = Ec300(ProbingPlasma).Skip(1).Where(l => l != "G04 P0.3").ToList();  // bez dodatnog dwella

        ec300.Count.ShouldBe(mach3.Count);

        var razlike = mach3.Zip(ec300).Where(p => p.First != p.Second).ToList();

        razlike.Count.ShouldBe(1);
        razlike[0].First.ShouldBe("G03 X100 Y20 I0 J10 F3000");   // Mach3: posmak obnovljen nakon sonde
        razlike[0].Second.ShouldBe("G03 X100 Y20 I0 J10");        // EC300: nije (ADR-042 13)
    }

    // ---- Greške sekvence kroz produkcijski put -------------------------------------------------------

    /// <summary>Postprocesor s namjerno neispravnom sekvencom — postoji samo za ovaj test.</summary>
    private sealed class BrokenPost(GCodeDialect dialect, MachineProfile profile)
        : GCodePostBase(dialect, profile)
    {
        protected override PostSequence PierceSequence { get; } = new()
        {
            Name = "Neispravna",
            Steps =
            [
                new PostSequenceStep
                {
                    Kind = PostStepKind.MoveToPierceHeight,
                    Parameters = [Bind(PostParameterSource.Technology, "VisinaKojeNema")],
                },
            ],
        };
    }

    /// <summary>
    /// Neispravna sekvenca ne smije proizvesti G-kod. Ovo je razlog zbog kojeg <c>Errors</c> uopće
    /// postoji odvojeno od <c>Warnings</c>: rezervna vrijednost na mjestu visine proboda dala bi
    /// program koji izgleda ispravno, a baklju vodi u lim.
    /// </summary>
    [Fact]
    public void NeispravnaSekvenca_DajeGreskeIPrazanGKod()
    {
        var plugin = new Mach3PostPlugin();
        var result = new BrokenPost(plugin.DefaultDialect, ProbingPlasma).Generate(GoldenTestProgram.Build());

        result.Errors.ShouldNotBeEmpty();
        result.Errors[0].ShouldContain("VisinaKojeNema");
        result.GCode.ShouldBeEmpty();
        result.Warnings.ShouldBeEmpty();   // greška NIJE upozorenje
    }

    /// <summary>Ispravan postprocesor nema grešaka — inače bi novo polje bilo šum, a ne signal.</summary>
    [Fact]
    public void IspravnaSekvenca_NemaGresaka()
    {
        var plugin = new Mach3PostPlugin();

        plugin.Create(plugin.DefaultDialect, ProbingPlasma)
            .Generate(GoldenTestProgram.Build())
            .Errors.ShouldBeEmpty();
    }
}
