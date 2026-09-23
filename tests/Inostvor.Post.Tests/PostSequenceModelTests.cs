using System.Reflection;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// 042-1d — model sekvence kao PODATAK. Motor (1e) i migracija emittera (1f) još ne postoje, pa ovi
/// testovi ne mogu mjeriti G-kod. Mjere dvije stvari koje se mogu dokazati već sada i koje su cijela
/// svrha inkrementa:
///
/// <para>1. IZRAZIVOST — postojeća sekvenca se može opisati ovim tipovima, uključujući i ono što je
/// dosad postojalo samo kao poredak redaka u metodi i kao jedna zaboravljena dodjela <c>_lastFeed</c>.</para>
///
/// <para>2. NEMOĆ — model NE ZNA izvršiti ono što opisuje. To nije nedostatak nego ugovor: čim bi korak
/// mogao nositi izvršivu stvar, korisnička definicija postprocesora postala bi izvršavanje tuđeg koda,
/// što §4 izričito zabranjuje.</para>
///
/// <para>Sekvence niže su DOKAZNI PRIMJERCI, napisani u testu. Prave definicije (bazna, pa EC300)
/// nastaju tek u 042-1f odnosno 042-2 — ovdje bi bile prerano zaključana odluka.</para>
/// </summary>
public sealed class PostSequenceModelTests
{
    private static PostParameter From(PostParameterSource source, string path)
        => new() { Source = source, Path = path };

    /// <summary>Opis današnje sekvence iz <c>GCodePostBase</c>, korak po korak, bez ijedne izmjene.</summary>
    private static PostSequence BaseSequence() => new()
    {
        Name = "Plazma - probod i rez",
        Steps =
        [
            new PostSequenceStep
            {
                Kind = PostStepKind.RapidMove,
                Parameters = [From(PostParameterSource.MachineProfile, "SafeZ")],

                // BEZ ResetsModalMotion, iako brzi hod mijenja motion kod: emitirani G00 sam sebe
                // knjiži. Deklaracije su rezervirane za posljedice koje se u tekstu NE VIDE.
            },
            new PostSequenceStep
            {
                Kind = PostStepKind.Probe,
                Parameters = [From(PostParameterSource.MachineProfile, "ProbeMacro")],
                Effects = PostStepEffects.ResetsModalFeed,   // §13 — sada podatak, ne dodjela usred metode
            },
            new PostSequenceStep
            {
                Kind = PostStepKind.MoveToPierceHeight,
                Parameters = [From(PostParameterSource.Technology, "PierceHeight")],
            },
            new PostSequenceStep
            {
                Kind = PostStepKind.TorchOn,
                Parameters = [From(PostParameterSource.Dialect, "TorchOnCode")],
            },
            new PostSequenceStep
            {
                Kind = PostStepKind.Dwell,
                Parameters = [From(PostParameterSource.Technology, "PierceTime")],
            },
            new PostSequenceStep
            {
                Kind = PostStepKind.MoveToCutHeight,
                Parameters = [From(PostParameterSource.Technology, "CutHeight")],
            },
            new PostSequenceStep { Kind = PostStepKind.CutMotion },
            new PostSequenceStep
            {
                Kind = PostStepKind.TorchOff,
                Parameters = [From(PostParameterSource.Dialect, "TorchOffCode")],
            },
        ],
    };

    // ---- Izrazivost ----------------------------------------------------------------------------------

    /// <summary>
    /// Redoslijed koraka mora biti isti kao u emitteru — uključujući to da <c>Probe</c> stoji PRIJE
    /// spuštanja na visinu proboda. Sondiranje definira Z0; kad bi došlo poslije, visina proboda mjerila
    /// bi se od još nepoznate nule.
    /// </summary>
    [Fact]
    public void BaznaSekvenca_OpisujeDanasnjiRedoslijed()
        => BaseSequence().Steps.Select(s => s.Kind).ShouldBe(
        [
            PostStepKind.RapidMove,
            PostStepKind.Probe,
            PostStepKind.MoveToPierceHeight,
            PostStepKind.TorchOn,
            PostStepKind.Dwell,
            PostStepKind.MoveToCutHeight,
            PostStepKind.CutMotion,
            PostStepKind.TorchOff,
        ]);

    /// <summary>
    /// JEZGRA 1d: nuspojava putuje s korakom. Ovo je ona jedna činjenica koju je EC300 izgubio time što
    /// je prepisao metodu — sada je ne može izgubiti, jer ne živi u metodi.
    /// </summary>
    [Fact]
    public void Probe_DeklariraResetPosmaka()
        => BaseSequence().Steps.Single(s => s.Kind == PostStepKind.Probe)
            .Effects.HasFlag(PostStepEffects.ResetsModalFeed).ShouldBeTrue();

    /// <summary>
    /// Literal kao četvrti izvor, na stvarnom primjeru: EC300 nakon paljenja luka čeka 0.3 s. Ta
    /// vrijednost nije ni svojstvo stroja ni tehnologije — postoji samo u toj sekvenci.
    /// </summary>
    [Fact]
    public void Dwell_MozeBitiLiteral_BezStrojaITehnologije()
    {
        var step = new PostSequenceStep
        {
            Kind = PostStepKind.Dwell,
            Parameters = [new PostParameter { Source = PostParameterSource.Literal, Number = 0.3 }],
        };

        var p = step.Parameters.ShouldHaveSingleItem();
        p.Source.ShouldBe(PostParameterSource.Literal);
        p.Number.ShouldBe(0.3);
        p.Path.ShouldBeEmpty();
    }

    /// <summary>
    /// Pauza i kraj programa nisu dio sekvence jedne konture, ali MORAJU biti izrazivi istim modelom —
    /// inače bi ADR-027 i završetak programa opet tražili vlastiti put kroz kod.
    /// </summary>
    [Fact]
    public void PauzaIKraj_SuIzrazivi()
    {
        new PostSequenceStep { Kind = PostStepKind.OperatorPause }.Kind.ShouldBe(PostStepKind.OperatorPause);
        new PostSequenceStep { Kind = PostStepKind.EndProgram }.Kind.ShouldBe(PostStepKind.EndProgram);
    }

    /// <summary>Zaključan opseg 1d: deset vrsta koraka. Jedanaesta traži odluku, ne dopisivanje.</summary>
    [Fact]
    public void VrsteKoraka_SuZakljucane()
        => Enum.GetValues<PostStepKind>().Length.ShouldBe(10);

    // ---- Nemoć: model ne zna izvršavati --------------------------------------------------------------

    /// <summary>
    /// SDK ne smije referirati <c>Inostvor.Post</c>. Da smije, sekvenca bi mogla dohvatiti emitter i
    /// granica između ugovora i izvršenja pala bi u prvom trenutku kad je nekome zgodno.
    /// </summary>
    [Fact]
    public void Sdk_NeReferiraEmitter()
        => typeof(PostSequence).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .ShouldNotContain("Inostvor.Post");

    /// <summary>
    /// Nijedno svojstvo modela ne smije biti delegat (<c>Func</c>, <c>Action</c>, vlastiti delegat).
    /// Delegat je izvršiva stvar; sekvenca koja ga nosi više nije podatak nego kod u prerušenom obliku,
    /// a spremiti se ne može ni u jednom obliku koji bi editor iz §4 mogao učitati.
    /// </summary>
    [Fact]
    public void ModelNemaIzvrsivihClanova()
    {
        Type[] model = [typeof(PostSequence), typeof(PostSequenceStep), typeof(PostParameter)];

        foreach (var type in model)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                typeof(Delegate).IsAssignableFrom(property.PropertyType)
                    .ShouldBeFalse(FormattableString.Invariant($"{type.Name}.{property.Name} je delegat"));
            }
        }
    }

    /// <summary>
    /// Parametar se uspoređuje po VRIJEDNOSTI — dva opisa istog vezivanja su isti opis. Bitno za budući
    /// editor (usporedba izmjena) i za 1f, gdje se prijevod bazne sekvence provjerava usporedbom.
    ///
    /// <para>Sekvenca i korak NEMAJU tu jednakost jer nose liste; vidi napomenu uz <c>PostSequence</c>.</para>
    /// </summary>
    [Fact]
    public void Parametar_SeUsporedujePoVrijednosti()
        => From(PostParameterSource.MachineProfile, "SafeZ")
            .ShouldBe(From(PostParameterSource.MachineProfile, "SafeZ"));
}
