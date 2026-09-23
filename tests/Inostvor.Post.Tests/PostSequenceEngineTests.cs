using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Post.Emission;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// 042-1e — motor koji izvodi deklaraciju.
///
/// <para>Mjera uspjeha nije G-kod cijelog programa (<c>GCodePostBase</c> se u 1e ne dira), nego to da
/// deklarirana sekvenca dâ ISTE RETKE koje danas ispisuje proceduralni <c>EmitPierceSequence</c>. Ako
/// to vrijedi, 1f je zamjena jednog puta drugim, a ne pisanje nove emisije — i kad nešto pukne u 1f,
/// znamo da nije u motoru.</para>
///
/// <para>Druga polovica testova čuva ono zbog čega motor uopće smije postojati: da ne pogađa. Neriješen
/// parametar mora srušiti emisiju, a ne postati nula, i stanje se smije mijenjati samo onako kako korak
/// deklarira.</para>
/// </summary>
public sealed class PostSequenceEngineTests
{
    private static readonly MachineProfile ProbingPlasma = new()
    {
        Name = "Golden Probe Plasma",
        PostProcessorId = "inostvor.post.mach3",
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    private static GCodeDialect Dialect => new Mach3PostPlugin().DefaultDialect;

    private static EmitContext Context(MachineProfile? profile = null) => new()
    {
        Profile = profile ?? ProbingPlasma,
        Technology = TechnologySettings.Default with { PierceTime = 0.6 },
        Dialect = Dialect,
        PiercePoint = new Point2(10, 15),
        SequenceIndex = 0,
        TotalSequences = 2,
    };

    private static PostParameter From(PostParameterSource source, string path)
        => new() { Source = source, Path = path };

    private static PostSequenceStep Step(PostStepKind kind, params PostParameter[] parameters)
        => new() { Kind = kind, Parameters = parameters };

    /// <summary>Sekvenca koja pokriva sve korake iz dogovora za 1e, redoslijedom današnjeg emittera.</summary>
    private static PostSequence FullSequence() => new()
    {
        Name = "Dokazna",
        Steps =
        [
            Step(PostStepKind.RapidMove, From(PostParameterSource.MachineProfile, "SafeZ")),
            new PostSequenceStep
            {
                Kind = PostStepKind.Probe,
                Parameters = [From(PostParameterSource.MachineProfile, "ProbeMacro")],
                Effects = PostStepEffects.ResetsModalFeed,
            },
            Step(PostStepKind.MoveToPierceHeight, From(PostParameterSource.Technology, "PierceHeight")),
            Step(PostStepKind.TorchOn, From(PostParameterSource.Dialect, "TorchOnCode")),
            Step(PostStepKind.Dwell, From(PostParameterSource.Technology, "PierceTime")),
            Step(PostStepKind.MoveToCutHeight, From(PostParameterSource.Technology, "CutHeight")),
            Step(PostStepKind.CutMotion),
            Step(PostStepKind.TorchOff, From(PostParameterSource.Dialect, "TorchOffCode")),
            Step(
                PostStepKind.OperatorPause,
                From(PostParameterSource.MachineProfile, "SafeZ"),
                From(PostParameterSource.Dialect, "PauseCode")),
        ],
    };

    private static (SequenceEmitResult Result, string GCode, EmitterState State) Run(
        PostSequence sequence, EmitContext? context = null, Action<GCodeBuilder>? cutMotion = null)
    {
        var builder = new GCodeBuilder(Dialect);
        var state = new EmitterState();
        var result = PostSequenceEngine.Emit(
            sequence, context ?? Context(), builder, state,
            cutMotion is null ? null : () => cutMotion(builder));

        return (result, builder.ToString(), state);
    }

    // ---- Izvođenje -----------------------------------------------------------------------------------

    /// <summary>
    /// JEZGRA 1e: deklaracija daje doslovno iste retke kao današnja metoda. Očekivanje je prepisano iz
    /// <c>mach3_probe.tap</c>, dakle iz već ovjerene zlatne datoteke, a ne izvedeno iz motora.
    /// </summary>
    [Fact]
    public void PunaSekvenca_DajeIsteRetkeKaoDanasnjiEmitter()
    {
        var (result, gcode, _) = Run(FullSequence(), cutMotion: b => b.Line("G01 X10 Y20 F3000"));

        result.Succeeded.ShouldBeTrue();
        gcode.ShouldBe(
            "G00 Z10\n"
            + "G00 X10 Y15\n"
            + "M31\n"
            + "G00 Z3.8\n"
            + "M03\n"
            + "G04 P0.6\n"
            + "G00 Z1.5\n"
            + "G01 X10 Y20 F3000\n"
            + "M05\n"
            + "\n"
            + "G00 Z10\n"
            + "(PAUZA nakon sekvence 1/2 - provjera zraka / potrosnog dijela; nastavak: Cycle Start)\n"
            + "M0\n");
    }

    /// <summary>
    /// Nul-točka lima djeluje i ovdje: motor je čita iz stanja, ne iz sekvence. Sekvenca o limu ne zna
    /// ništa i ne smije znati.
    /// </summary>
    [Fact]
    public void BrziHod_OduzimaNulTockuIzStanja()
    {
        var builder = new GCodeBuilder(Dialect);
        var state = new EmitterState();
        state.Reset(new Point2(50, 25));

        PostSequenceEngine.Emit(
            new PostSequence
            {
                Name = "Samo hod",
                Steps = [Step(PostStepKind.RapidMove, From(PostParameterSource.MachineProfile, "SafeZ"))],
            },
            Context(), builder, state);

        builder.ToString().ShouldContain("G00 X-40 Y-10");
    }

    /// <summary>
    /// Prazan <c>ProbeMacro</c> je legitimno stanje (stroj bez sonde), ne greška — korak se preskače, a
    /// emisija teče dalje. Time ista sekvenca opisuje i stroj sa sondom i onaj bez nje.
    /// </summary>
    [Fact]
    public void PrazanProbeMacro_PreskaceKorakBezGreske()
    {
        var (result, gcode, _) = Run(
            FullSequence(),
            Context(ProbingPlasma with { ProbeMacro = "" }),
            b => b.Line("G01 X10 Y20 F3000"));

        result.Succeeded.ShouldBeTrue();
        gcode.ShouldNotContain("M31");
        gcode.ShouldContain("G00 Z3.8");   // sekvenca se nastavila
    }

    /// <summary>Literal se koristi bez ijednog modela — EC300 dwell 0.3 kroz motor.</summary>
    [Fact]
    public void Dwell_IzLiterala()
    {
        var (result, gcode, _) = Run(new PostSequence
        {
            Name = "Literal dwell",
            Steps =
            [
                new PostSequenceStep
                {
                    Kind = PostStepKind.Dwell,
                    Parameters = [new PostParameter { Source = PostParameterSource.Literal, Number = 0.3 }],
                },
            ],
        });

        result.Succeeded.ShouldBeTrue();
        gcode.ShouldBe("G04 P0.3\n");
    }

    // ---- Stanje: samo ono što je deklarirano ---------------------------------------------------------

    [Fact]
    public void DeklariranReset_ResetiraPosmak()
    {
        var builder = new GCodeBuilder(Dialect);
        var state = new EmitterState { LastFeed = 3000.0 };

        PostSequenceEngine.Emit(
            new PostSequence
            {
                Name = "Sonda s deklaracijom",
                Steps =
                [
                    new PostSequenceStep
                    {
                        Kind = PostStepKind.Probe,
                        Parameters = [From(PostParameterSource.MachineProfile, "ProbeMacro")],
                        Effects = PostStepEffects.ResetsModalFeed,
                    },
                ],
            },
            Context(), builder, state);

        state.LastFeed.ShouldBeNull();
    }

    /// <summary>
    /// NAJVREDNIJI TEST INKREMENTA. Isti korak <c>Probe</c>, ista naredba <c>M31</c> u izlazu — ali bez
    /// deklaracije motor NE SMIJE resetirati posmak.
    ///
    /// <para>Da ovaj test padne, značilo bi da smo implicitno pravilo samo preselili iz
    /// <c>GCodePostBase</c> u motor: sekvenca bi opet bila ukras, a istina bi opet živjela u kodu koji
    /// nitko ne može promijeniti podatkom.</para>
    /// </summary>
    [Fact]
    public void BezDeklaracije_MotorNeZakljucujeOResetu()
    {
        var builder = new GCodeBuilder(Dialect);
        var state = new EmitterState { LastFeed = 3000.0 };

        PostSequenceEngine.Emit(
            new PostSequence
            {
                Name = "Sonda bez deklaracije",
                Steps = [Step(PostStepKind.Probe, From(PostParameterSource.MachineProfile, "ProbeMacro"))],
            },
            Context(), builder, state);

        builder.ToString().ShouldBe("M31\n");   // naredba je ista...
        state.LastFeed.ShouldBe(3000.0);        // ...ali stanje nije dirano
    }

    /// <summary>Isto pravilo za motion kod: bez deklaracije nema poništavanja.</summary>
    [Fact]
    public void BezDeklaracije_MotionKodOstaje()
    {
        var builder = new GCodeBuilder(Dialect);
        var state = new EmitterState { LastMotionCode = "G01" };

        PostSequenceEngine.Emit(
            new PostSequence
            {
                Name = "Sonda",
                Steps = [Step(PostStepKind.Probe, From(PostParameterSource.MachineProfile, "ProbeMacro"))],
            },
            Context(), builder, state);

        state.LastMotionCode.ShouldBe("G01");
    }

    // ---- Greške: nikad rezervna vrijednost -----------------------------------------------------------

    /// <summary>
    /// Nepoznat put je greška, i to greška koja NE PROPUŠTA G-kod. Fallback na nulu ovdje bi dao
    /// sintaktički ispravan program koji baklju spušta na Z0 — dakle u lim.
    /// </summary>
    [Fact]
    public void NepoznatPut_JeGreskaINeEmitiraNista()
    {
        var (result, gcode, _) = Run(new PostSequence
        {
            Name = "Tipfeler",
            Steps = [Step(PostStepKind.RapidMove, From(PostParameterSource.MachineProfile, "SafeZed"))],
        });

        result.Succeeded.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldContain("SafeZed");
        gcode.ShouldBeEmpty();
    }

    /// <summary>
    /// Greška u zadnjem koraku poništava CIJELU sekvencu, ne samo taj korak. Polovično emitiran probod
    /// je opasniji od nijednog: baklja bi ostala upaljena bez definiranog kraja.
    /// </summary>
    [Fact]
    public void GreskaUZadnjemKoraku_PonistavaCijeluSekvencu()
    {
        var (result, gcode, _) = Run(new PostSequence
        {
            Name = "Dobar pa los",
            Steps =
            [
                Step(PostStepKind.RapidMove, From(PostParameterSource.MachineProfile, "SafeZ")),
                Step(PostStepKind.TorchOn, From(PostParameterSource.Dialect, "NepostojeciKod")),
            ],
        });

        result.Succeeded.ShouldBeFalse();
        gcode.ShouldBeEmpty();
    }

    /// <summary>Sve greške odjednom — tko sastavi tri krive putanje treba vidjeti tri, ne prvu.</summary>
    [Fact]
    public void ViseGresaka_SePrijavljujuZajedno()
    {
        var (result, _, _) = Run(new PostSequence
        {
            Name = "Dvije greske",
            Steps =
            [
                Step(PostStepKind.RapidMove, From(PostParameterSource.MachineProfile, "Krivo1")),
                Step(PostStepKind.TorchOn, From(PostParameterSource.Dialect, "Krivo2")),
            ],
        });

        result.Errors.Count.ShouldBe(2);
    }

    [Fact]
    public void NepoznataVrstaKoraka_JeGreska()
    {
        var (result, _, _) = Run(new PostSequence
        {
            Name = "Izmisljeni korak",
            Steps = [new PostSequenceStep { Kind = (PostStepKind)99 }],
        });

        result.Succeeded.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldContain("99");
    }

    /// <summary>Krivi broj parametara je greška, a ne tihi izbor prvog ili nadopuna praznim.</summary>
    [Fact]
    public void KriviBrojParametara_JeGreska()
    {
        var (result, _, _) = Run(new PostSequence
        {
            Name = "Bez parametra",
            Steps = [Step(PostStepKind.MoveToPierceHeight)],
        });

        result.Succeeded.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldContain("MoveToPierceHeight");
    }

    /// <summary>Literal koji ne nosi nijednu vrijednost nije „nula" nego nepotpuna deklaracija.</summary>
    [Fact]
    public void PrazanLiteral_JeGreska()
    {
        var (result, _, _) = Run(new PostSequence
        {
            Name = "Prazan literal",
            Steps =
            [
                new PostSequenceStep
                {
                    Kind = PostStepKind.Dwell,
                    Parameters = [new PostParameter { Source = PostParameterSource.Literal }],
                },
            ],
        });

        result.Succeeded.ShouldBeFalse();
    }
}
