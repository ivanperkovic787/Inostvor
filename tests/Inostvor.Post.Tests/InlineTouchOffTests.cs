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
/// ADR-046 §5.5 — višeredni <see cref="PostStepKind.Probe"/>.
///
/// <para>Dokazuje se MEHANIZAM, ne konkretan kontroler: tri literala stoje za bilo koji inline slijed.
/// Konkretni UCCNC inline touch-off je zaseban, kasniji posao — ovdje se samo pokazuje da ga model može
/// izraziti.</para>
///
/// <para>Granica koju testovi čuvaju: motor ne zna što ti redci znače. `G31`/`G92`/`G28.1` ovdje su
/// obične niske, jednako kao `M31` — emitiraju se doslovno, redoslijedom, i motor ih ne parsira.</para>
/// </summary>
public sealed class InlineTouchOffTests
{
    private static readonly MachineProfile Plasma = new()
    {
        Name = "Inline Probe Plasma",
        PostProcessorId = "inostvor.post.mach3",
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    private static EmitContext Context(MachineProfile? profile = null) => new()
    {
        Profile = profile ?? Plasma,
        Technology = TechnologySettings.Default,
        Dialect = new Mach3PostPlugin().DefaultDialect,
        PiercePoint = new Point2(10, 15),
    };

    private static PostParameter Text(string value)
        => new() { Source = PostParameterSource.Literal, Text = value };

    private static PostSequence Only(PostSequenceStep step)
        => new() { Name = "Test", Steps = [step] };

    private static (string GCode, EmitterState State, SequenceEmitResult Result) Run(
        PostSequenceStep step, MachineProfile? profile = null)
    {
        var builder = new GCodeBuilder(Context(profile).Dialect);
        var state = new EmitterState();
        state.Reset(Point2.Origin);
        state.LastFeed = 3000.0;
        state.LastMotionCode = "G01";

        var result = PostSequenceEngine.Emit(Only(step), Context(profile), builder, state);
        return (builder.ToString(), state, result);
    }

    // ---- Mehanizam -----------------------------------------------------------------------------------

    /// <summary>JEZGRA §5.5: jedna semantička operacija, tri konkretna retka, u zadanom redoslijedu.</summary>
    [Fact]
    public void TriLiterala_DajuTriUzastopnaRetka()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [Text("G31 Z-50 F1000"), Text("G92 Z3"), Text("G28.1")],
        };

        var (gcode, _, result) = Run(step);

        result.Succeeded.ShouldBeTrue();
        gcode.TrimEnd('\n').Split('\n').ShouldBe(["G31 Z-50 F1000", "G92 Z3", "G28.1"]);
    }

    /// <summary>
    /// Nuspojave pripadaju CIJELOM koraku, ne pojedinoj naredbi, i primjenjuju se JEDNOM.
    ///
    /// <para>Da se primjenjivale po retku, ishod bi bio isti — zato se ne mjeri broj primjena nego to da
    /// je stanje nakon koraka očišćeno, uz izričit komentar da per-command efekti nisu potrebni: naš
    /// emitter drži modalnim samo posmak i motion kod, a koordinate uvijek ispisuje, pa <c>G92</c>
    /// nema što pokvariti.</para>
    /// </summary>
    [Fact]
    public void Efekti_SePrimjenjujuJednom_ZaCijeliKorak()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [Text("G31 Z-50 F1000"), Text("G92 Z3"), Text("G28.1")],
            Effects = PostStepEffects.ResetsModalFeed | PostStepEffects.ResetsModalMotion,
        };

        var (_, state, _) = Run(step);

        state.LastFeed.ShouldBeNull();
        state.LastMotionCode.ShouldBeNull();
    }

    /// <summary>Bez deklariranih efekata modalno stanje ostaje netaknuto, koliko god redaka izašlo.</summary>
    [Fact]
    public void BezDeklariranihEfekata_StanjeOstaje()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [Text("G31 Z-50 F1000"), Text("G92 Z3")],
        };

        var (_, state, _) = Run(step);

        state.LastFeed.ShouldBe(3000.0);
        state.LastMotionCode.ShouldBe("G01");
    }

    // ---- Zatečeni slučaj s jednim parametrom ---------------------------------------------------------

    /// <summary>
    /// Jedan parametar je poseban slučaj raspona 1..N — izlaz mora ostati identičan onome prije §5.5.
    /// Golden datoteke to pokrivaju na razini cijelog programa; ovdje se pokriva sam korak.
    /// </summary>
    [Fact]
    public void JedanMakro_OstajeJedanRedak()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [new PostParameter { Source = PostParameterSource.MachineProfile, Path = "ProbeMacro" }],
            Effects = PostStepEffects.ResetsModalFeed,
        };

        var (gcode, state, _) = Run(step);

        gcode.ShouldBe("M31\n");
        state.LastFeed.ShouldBeNull();
    }

    /// <summary>
    /// Prazan makro i dalje znači „stroj nema sondu": korak se ne izvodi i NE nosi svoje nuspojave.
    /// Ovo je pravilo iz 042-1f („korak koji se nije dogodio nema posljedica") i §5.5 ga ne mijenja.
    /// </summary>
    [Fact]
    public void PrazanMakro_NemaRedakaNiEfekata()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [new PostParameter { Source = PostParameterSource.MachineProfile, Path = "ProbeMacro" }],
            Effects = PostStepEffects.ResetsModalFeed,
        };

        var (gcode, state, result) = Run(step, Plasma with { ProbeMacro = "" });

        result.Succeeded.ShouldBeTrue();   // prazno nije greška
        gcode.ShouldBeEmpty();
        state.LastFeed.ShouldBe(3000.0);   // nije sondirao → nije zaprljao posmak
    }

    /// <summary>
    /// Djelomično popunjen slijed: prazni redci se preskaču, a korak se SMATRA izvedenim jer je izašao
    /// bar jedan redak — pa nuspojave vrijede. Suprotno bi značilo da jedan prazan literal tiho ukine
    /// reset posmaka nakon stvarnog sondiranja.
    /// </summary>
    [Fact]
    public void PrazniRedciSePreskacu_AliKorakJeIzveden()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [Text("G31 Z-50 F1000"), Text(""), Text("G28.1")],
            Effects = PostStepEffects.ResetsModalFeed,
        };

        var (gcode, state, _) = Run(step);

        gcode.TrimEnd('\n').Split('\n').ShouldBe(["G31 Z-50 F1000", "G28.1"]);
        state.LastFeed.ShouldBeNull();
    }

    // ---- Granice -------------------------------------------------------------------------------------

    /// <summary>Probe bez ijednog parametra je NEISPRAVNA sekvenca, ne prazna sonda.</summary>
    [Fact]
    public void BezParametara_JeGreska()
    {
        var (gcode, _, result) = Run(new PostSequenceStep { Kind = PostStepKind.Probe });

        result.Succeeded.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.Contains("najmanje 1", StringComparison.Ordinal));
        gcode.ShouldBeEmpty();
    }

    /// <summary>
    /// Varijabilnost je IZNIMKA za Probe, ne opće pravilo — ostali koraci i dalje traže točan broj.
    /// Bez ovoga bi se labavljenje tiho proširilo na cijeli model.
    /// </summary>
    [Fact]
    public void OstaliKoraci_ZadrzavajuTocanBrojParametara()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Dwell,
            Parameters =
            [
                new PostParameter { Source = PostParameterSource.Literal, Number = 0.3 },
                new PostParameter { Source = PostParameterSource.Literal, Number = 0.4 },
            ],
        };

        var (_, _, result) = Run(step);

        result.Succeeded.ShouldBeFalse();
    }

    /// <summary>
    /// Motor ne zna što emitira. Isti korak s izmišljenim naredbama daje iste retke — dokaz da nema
    /// nikakvog prepoznavanja `G31`/`G92`/`G28.1`.
    /// </summary>
    [Fact]
    public void MotorNePrepoznajeNaredbe()
    {
        var izmisljene = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [Text("XYZZY 1"), Text("PLUGH 2")],
        };

        var (gcode, _, result) = Run(izmisljene);

        result.Succeeded.ShouldBeTrue();
        gcode.TrimEnd('\n').Split('\n').ShouldBe(["XYZZY 1", "PLUGH 2"]);
    }
}
