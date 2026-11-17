using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;

namespace Inostvor.Post.Emission;

/// <summary>Sve što motoru treba, a ne piše u sekvenci — podaci tekuće emisije, ne postavke.</summary>
internal sealed record EmitContext
{
    public required MachineProfile Profile { get; init; }

    public required TechnologySettings Technology { get; init; }

    public required GCodeDialect Dialect { get; init; }

    /// <summary>Točka proboda tekuće konture (u koordinatama lima).</summary>
    public Point2 PiercePoint { get; init; } = Point2.Origin;

    /// <summary>Redni broj sekvence i ukupan broj — samo za tekst pauze (ADR-027).</summary>
    public int SequenceIndex { get; init; }

    public int TotalSequences { get; init; } = 1;

    /// <summary>
    /// ADR-046 §5.4: treba li OVA sekvenca referencirati visinu, prema
    /// <see cref="Inostvor.Core.Services.ReferencePlanner"/>.
    ///
    /// <para>Odluka dolazi IZVANA, kao podatak tekuće emisije — motor je ne računa i ne zna za
    /// prijeđeni put. Sam <see cref="PostStepKind.Probe"/> korak ostaje u sekvenci; mijenja se samo
    /// hoće li se izvesti. Time se čuva razlika „sekvenca ima deklariran Probe" naspram „Probe se u
    /// ovom probodu dogodio", koja bi se izgubila da se korak filtrira prije motora.</para>
    ///
    /// <para><c>true</c> je default jer je to zatečeno ponašanje (prag 0 = referenca pri svakom
    /// probodu), pa svi postojeći pozivi ostaju nepromijenjeni.</para>
    /// </summary>
    public bool ReferenceActive { get; init; } = true;
}

/// <summary>
/// Ishod izvođenja sekvence. Greška NIJE iznimka jer se ovdje mogu skupiti sve odjednom — korisnik koji
/// sastavi sekvenzu s tri krive putanje treba vidjeti sve tri, ne prvu.
/// </summary>
internal sealed record SequenceEmitResult(IReadOnlyList<string> Errors)
{
    public static readonly SequenceEmitResult Ok = new([]);

    public bool Succeeded => Errors.Count == 0;
}

/// <summary>
/// 042-1e — MOTOR: jedini koji zna kako deklarirani korak postaje redak G-koda.
///
/// <para><b>Granica:</b> <c>PostSequence</c> kaže ŠTO se treba dogoditi, motor KAKO, a
/// <see cref="EmitterState"/> nosi trenutno stanje. Motor ne donosi proizvodne odluke — ne bira
/// redoslijed, ne dodaje korake, ne zaključuje o stanju.</para>
///
/// <para><b>Dvije tvrde invarijante</b> (ADR-042 §14, dogovor uz 042-1e):</para>
///
/// <para>1. NEMA REZERVNE VRIJEDNOSTI. Neriješen parametar ne postaje 0 ni prazan niz, i korak se ne
/// preskače — emisija se prekida s greškom. Razlog je fizički: nula na mjestu visine proboda dala bi
/// sintaktički besprijekoran G-kod koji baklju vozi u lim. Zato se SVI parametri riješe PRIJE nego se
/// napiše ijedan redak; ako ijedan ne prođe, ne izađe ništa.</para>
///
/// <para>2. STANJE SE NE ZAKLJUČUJE. Motor primjenjuje isključivo ono što korak deklarira u
/// <see cref="PostStepEffects"/>. Nigdje ne stoji „ako je korak Probe, resetiraj posmak" — takvo bi
/// pravilo vratilo kvar iz §13 kroz druga vrata, samo iz nasljeđivanja u motor.</para>
///
/// <para><b>Iznimka koja to nije:</b> kad motor emitira redak s motion kodom, zapamti TAJ kod u
/// <see cref="EmitterState.LastMotionCode"/>. To nije zaključivanje nego knjiženje onoga što je upravo
/// napisano — isto što radi i današnji <c>EmitMove</c>. Deklaracije su za posljedice koje se u tekstu
/// NE VIDE, poput reseta posmaka nakon sondiranja.</para>
/// </summary>
internal static class PostSequenceEngine
{
    /// <summary>
    /// Izvede sekvencu. <paramref name="cutMotion"/> je poziv kojim vlasnik emisije ispisuje same
    /// rezne poteze na koraku <see cref="PostStepKind.CutMotion"/> — motor geometriju ne poznaje.
    ///
    /// <para>Delegat živi u POZIVU motora, nikad u podatku: <c>PostSequenceStep</c> ga ne može nositi
    /// (042-1d), pa korisnička definicija sekvence ne može postati izvršavanje koda.</para>
    /// </summary>
    public static SequenceEmitResult Emit(
        PostSequence sequence, EmitContext context, GCodeBuilder builder, EmitterState state,
        Action? cutMotion = null)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(state);

        // FAZA 1 — razrješavanje. Ništa se još ne piše.
        var resolved = new List<List<ResolvedValue>>(sequence.Steps.Count);
        var errors = new List<string>();
        foreach (var step in sequence.Steps)
        {
            resolved.Add(ResolveStep(step, context, errors));
        }

        if (errors.Count > 0)
        {
            return new SequenceEmitResult(errors);
        }

        // FAZA 2 — emisija. Od ovdje nadalje ništa ne može zakazati zbog podataka.
        for (var i = 0; i < sequence.Steps.Count; i++)
        {
            // KORAK KOJI SE NIJE DOGODIO NEMA POSLJEDICA. Jedini takav danas je Probe s praznim
            // makroom: stroj bez sonde ne sondira, pa ne može ni zaprljati posmak. Da se nuspojava
            // primijenila bezuvjetno, profil bez sonde dobio bi suvišan F i mach3_basic.tap bi se
            // pomaknuo — dakle ovo nije stilska sitnica nego razlika u izlazu.
            //
            // Ovo NIJE zaključivanje o stanju: motor i dalje ne zna zašto korak nešto radi, samo
            // primjenjuje deklaraciju onoga što se stvarno izvelo.
            if (EmitStep(sequence.Steps[i], resolved[i], context, builder, state, cutMotion))
            {
                ApplyEffects(sequence.Steps[i].Effects, state);
            }
        }

        return SequenceEmitResult.Ok;
    }

    /// <summary>JEDINO mjesto na kojem se dira modalno stanje mimo knjiženja emitiranog koda.</summary>
    private static void ApplyEffects(PostStepEffects effects, EmitterState state)
    {
        if (effects.HasFlag(PostStepEffects.ResetsModalFeed))
        {
            state.LastFeed = null;
        }

        if (effects.HasFlag(PostStepEffects.ResetsModalMotion))
        {
            state.LastMotionCode = null;
        }
    }

    // ---- Razrješavanje parametara --------------------------------------------------------------------

    /// <summary>Riješena vrijednost: točno jedno od dvoje je popunjeno.</summary>
    private readonly record struct ResolvedValue(double? Number, string? Text);

    private static List<ResolvedValue> ResolveStep(
        PostSequenceStep step, EmitContext context, List<string> errors)
    {
        var expected = ExpectedParameterCount(step.Kind);
        if (expected < 0)
        {
            errors.Add(FormattableString.Invariant($"Nepoznata vrsta koraka: {(int)step.Kind}."));
            return [];
        }

        // ADR-046 §5.5: Probe je JEDINI korak s promjenjivim brojem parametara — jedna semantička
        // operacija koja se zapisuje s 1..N redaka. Ostali koraci ostaju strogo fiksni; varijabilnost
        // je iznimka s razlogom, ne opće pravilo.
        var countOk = step.Kind == PostStepKind.Probe
            ? step.Parameters.Count >= 1
            : step.Parameters.Count == expected;

        if (!countOk)
        {
            errors.Add(step.Kind == PostStepKind.Probe
                ? FormattableString.Invariant(
                    $"Korak {step.Kind} trazi najmanje 1 parametar, a ima {step.Parameters.Count}.")
                : FormattableString.Invariant(
                    $"Korak {step.Kind} trazi {expected} parametara, a ima {step.Parameters.Count}."));
            return [];
        }

        var values = new List<ResolvedValue>(expected);
        foreach (var parameter in step.Parameters)
        {
            var value = Resolve(parameter, context);
            if (value is null)
            {
                errors.Add(FormattableString.Invariant(
                    $"Korak {step.Kind}: neprepoznat parametar {parameter.Source}.{parameter.Path}."));
                continue;
            }

            values.Add(value.Value);
        }

        return values;
    }

    /// <summary>
    /// Eksplicitna tablica, NE refleksija. Refleksija bi „radila" i za polje koje nikad nije bilo
    /// namijenjeno sekvenci, pa bi tiho otvorila cijeli model kao emisijsku površinu; ovako je skup
    /// dopuštenih vrijednosti izrečen i provjerljiv.
    /// </summary>
    private static ResolvedValue? Resolve(PostParameter parameter, EmitContext context)
        => parameter.Source switch
        {
            PostParameterSource.Literal =>
                parameter.Number is null && parameter.Text is null
                    ? null
                    : new ResolvedValue(parameter.Number, parameter.Text),

            PostParameterSource.MachineProfile => parameter.Path switch
            {
                "SafeZ" => new ResolvedValue(context.Profile.SafeZ, null),
                "ProbeMacro" => new ResolvedValue(null, context.Profile.ProbeMacro),
                _ => null,
            },

            PostParameterSource.Technology => parameter.Path switch
            {
                "PierceHeight" => new ResolvedValue(context.Technology.PierceHeight, null),
                "CutHeight" => new ResolvedValue(context.Technology.CutHeight, null),
                "PierceTime" => new ResolvedValue(context.Technology.PierceTime, null),
                _ => null,
            },

            PostParameterSource.Dialect => parameter.Path switch
            {
                "TorchOnCode" => new ResolvedValue(null, context.Dialect.TorchOnCode),
                "TorchOffCode" => new ResolvedValue(null, context.Dialect.TorchOffCode),
                "RapidCode" => new ResolvedValue(null, context.Dialect.RapidCode),
                "PauseCode" => new ResolvedValue(null, context.Dialect.PauseCode),
                _ => null,
            },

            _ => null,
        };

    /// <summary>Koliko vrijednosti koja vrsta koraka traži; <c>-1</c> znači da vrsta ne postoji.</summary>
    private static int ExpectedParameterCount(PostStepKind kind) => kind switch
    {
        PostStepKind.RapidMove => 1,            // sigurna visina
        PostStepKind.Probe => 1,                // NAJMANJE 1 (§5.5): makro ili inline slijed redaka
        PostStepKind.MoveToPierceHeight => 1,
        PostStepKind.TorchOn => 1,
        PostStepKind.Dwell => 1,
        PostStepKind.MoveToCutHeight => 1,
        PostStepKind.CutMotion => 0,            // geometrija ne dolazi iz sekvence
        PostStepKind.TorchOff => 1,
        PostStepKind.OperatorPause => 2,        // sigurna visina + naredba zastoja
        PostStepKind.EndProgram => 1,           // sigurna visina
        _ => -1,
    };

    // ---- Emisija -------------------------------------------------------------------------------------

    /// <summary>Vraća je li se korak doista izveo; preskočen korak ne nosi svoje nuspojave.</summary>
    private static bool EmitStep(
        PostSequenceStep step, List<ResolvedValue> values, EmitContext context,
        GCodeBuilder b, EmitterState state, Action? cutMotion)
    {
        var dialect = context.Dialect;

        switch (step.Kind)
        {
            case PostStepKind.RapidMove:
                RapidZ(b, state, dialect, values[0].Number!.Value);
                // JEDNA interpolirana niska: spajanje dviju s + daje string, a Invariant trazi
                // FormattableString. Ista zamka vec je jednom prosla kroz ManufacturingReportBuilder.
                var machinePoint = state.ToMachine(context.PiercePoint);
                b.Line(FormattableString.Invariant(
                    $"{dialect.RapidCode} X{b.Number(Machine(dialect, machinePoint.X))} Y{b.Number(Machine(dialect, machinePoint.Y))}"));
                state.LastMotionCode = dialect.RapidCode;
                break;

            case PostStepKind.Probe:
                // ADR-046 §5.4: plan kaže da u OVOM probodu nema referenciranja. Korak ostaje u
                // sekvenci kao deklaracija; ne izvodi se, pa po pravilu „korak koji se nije dogodio
                // nema posljedica" ne nosi ni ResetsModalFeed. To je namjerno: stroj nije sondirao,
                // pa nije ni zaprljao posmak, i sljedeći rez nastavlja s modalnim F.
                if (!context.ReferenceActive)
                {
                    return false;
                }

                // ADR-046 §5.5: JEDNA semantička operacija, 1..N konkretnih redaka. Jedan redak je
                // makro (`M31`), tri su inline slijed (`G31` → `G92` → `G28.1`). Motor ne zna što ti
                // redci znače — isto kao što ne zna što znači `M03`; oni su vrijednosti, ne logika.
                //
                // Prazan tekst znači „stroj nema sondu" — korak se ne emitira, ali NIJE greška.
                // Greška je neriješen parametar, a ne prazna vrijednost koja je legitimno stanje.
                // Kod više parametara prazni se preskaču: korak se smatra izvedenim ako je izašao
                // BAR JEDAN redak, pa djelomično popunjena sekvenca ne gubi svoje nuspojave.
                var probed = false;
                foreach (var value in values)
                {
                    if (value.Text is { Length: > 0 } line)
                    {
                        b.Line(line);
                        probed = true;
                    }
                }

                if (!probed)
                {
                    return false;
                }

                break;

            case PostStepKind.MoveToPierceHeight:
            case PostStepKind.MoveToCutHeight:
                RapidZ(b, state, dialect, values[0].Number!.Value);
                break;

            case PostStepKind.TorchOn:
            case PostStepKind.TorchOff:
                b.Line(values[0].Text ?? "");
                break;

            case PostStepKind.Dwell:
                b.Line(FormattableString.Invariant($"G04 P{b.Number(values[0].Number!.Value)}"));
                break;

            case PostStepKind.CutMotion:
                cutMotion?.Invoke();
                break;

            case PostStepKind.OperatorPause:
                b.BlankLine();
                RapidZ(b, state, dialect, values[0].Number!.Value);
                b.Comment(FormattableString.Invariant(
                    $"PAUZA nakon sekvence {context.SequenceIndex + 1}/{context.TotalSequences} - provjera zraka / potrosnog dijela; nastavak: Cycle Start"));
                b.Line(values[1].Text ?? "");
                break;

            case PostStepKind.EndProgram:
                b.BlankLine();
                RapidZ(b, state, dialect, values[0].Number!.Value);
                foreach (var line in dialect.FooterLines)
                {
                    b.Line(line);
                }

                break;

            default:
                // Nedostupno: nepoznata vrsta je odbijena u fazi razrješavanja.
                return false;
        }

        return true;
    }

    private static void RapidZ(GCodeBuilder b, EmitterState state, GCodeDialect dialect, double millimeters)
    {
        b.Line(FormattableString.Invariant($"{dialect.RapidCode} Z{b.Number(Machine(dialect, millimeters))}"));
        state.LastMotionCode = dialect.RapidCode;
    }

    /// <summary>
    /// Pretvorba u jedinice dijalekta. Ista pravila kao <c>GCodePostBase.U</c>; udvajanje je privremeno i
    /// nestaje u 042-1f, kad emitter prijeđe na sekvencu i ostane jedan izvor.
    /// </summary>
    private static double Machine(GCodeDialect dialect, double millimeters)
        => dialect.Units == UnitsMode.Inches ? millimeters / 25.4 : millimeters;
}
