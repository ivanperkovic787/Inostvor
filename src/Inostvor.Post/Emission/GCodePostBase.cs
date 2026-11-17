using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;

namespace Inostvor.Post.Emission;

/// <summary>
/// Zajednička emisijska jezgra: sve što je FORMAT dolazi iz deklarativnog
/// GCodeDialecta; sve što je KONTROLERSKA SEKVENCA je virtualni hook
/// (EmitPierceSequence, EmitCutEnd…) koji konkretni postprocesor smije
/// nadjačati. Program se emitira TOČNO onim redoslijedom kojim je došao —
/// postprocesor nikad ne mijenja redoslijed, leadove, kerf ni geometriju.
///
/// ISTI emitter emitira JEDAN dio (<see cref="ToolpathProgram"/>) ILI cijeli lim
/// (<see cref="SheetProgram"/>, ADR-012) preko zajedničke <c>EmitBody</c> — bez
/// dupliciranja. Za lim se svaka operacija emitira svojom tehnologijom.
///
/// NAPOMENA O DETERMINIZMU: ugrađeni dijalekti namjerno NE koriste {DATE}
/// placeholder — isti program mora dati bajt-identičan izlaz (golden testovi).
/// </summary>
internal class GCodePostBase : IPostProcessor
{
    public GCodePostBase(GCodeDialect dialect, MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(profile);
        Dialect = dialect;
        Profile = profile;
    }

    protected GCodeDialect Dialect { get; }

    protected MachineProfile Profile { get; }

    /// <summary>
    /// 042-1c: modalno stanje emisije. <c>protected</c> namjerno — postprocesor koji nadjača sekvencu
    /// mora ga moći održavati (ADR-042 §13); dok je bilo privatno, EC300 ga nije mogao ni vidjeti.
    /// Postavlja se na ulazu u svaki <c>Generate</c>, pa ne može procuriti između poziva.
    /// </summary>
    protected EmitterState State { get; } = new();

    /// <summary>
    /// Greške tekuće emisije (042-1f). Odvojene od upozorenja jer znače da program NIJE proizvodno
    /// valjan; prazni se na ulazu u svaki <c>Generate</c>, kao i modalno stanje.
    /// </summary>
    private readonly List<string> _errors = [];

    public PostResult Generate(ToolpathProgram program) => Generate(program, PausePolicy.Disabled);

    public PostResult Generate(ToolpathProgram program, PausePolicy pausePolicy)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(pausePolicy);

        // ADR-027: pauza je machine-agnostic odluka (PausePlanner) — post samo emitira M0 na tim
        // sigurnim točkama. Isključena politika → prazan skup → izlaz identičan verziji bez pauze.
        var pauseAfter = PausePlanner.PlanPauses(program, pausePolicy).ToHashSet();

        var builder = new GCodeBuilder(Dialect);
        var warnings = new List<string>();
        CollectDialectWarnings(warnings);
        // C: Single Part nosi nul-točku u geometriji, ne u emisiji — zato Origin.
        State.Reset(Point2.Origin);
        _errors.Clear();

        // ADR-046 §5.4: kadenca re-referenciranja je odluka jezgre; post samo pita gdje.
        // Prag 0 (default) → svaka sekvenca, što je zatečeno ponašanje.
        var references = ReferencePlanner.PlanReferences(program, Profile.ReferenceDistanceMm).ToHashSet();

        var count = program.Sequences.Count;
        EmitProgramStart(builder, count, program.Statistics.CutLength, program.Statistics.TotalTimeSeconds);
        EmitBody(builder, program.Sequences, program.Technology, 0, count, pauseAfter, references);
        EmitProgramEnd(builder, count, program.Statistics.CutLength, program.Statistics.TotalTimeSeconds);

        return Result(builder, warnings);
    }

    public PostResult Generate(SheetProgram sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var builder = new GCodeBuilder(Dialect);
        var warnings = new List<string>();
        CollectDialectWarnings(warnings);
        // C: jedino mjesto gdje pomak lim → stroj stupa na snagu.
        State.Reset(sheet.WorkOrigin, sheet.WorkRotationDegrees);
        _errors.Clear();

        // ADR-046 §5.4: brojač je KONTINUIRAN kroz cijeli lim — teče i preko prijelaza između komada.
        // Zato jedan plan za cijeli SheetProgram s globalnim indeksima, a ne plan po operaciji.
        var references = ReferencePlanner.PlanReferences(sheet, Profile.ReferenceDistanceMm).ToHashSet();

        var total = sheet.Operations.Sum(op => op.Toolpath.Sequences.Count);
        EmitProgramStart(builder, total, sheet.Statistics.CutLength, sheet.Statistics.TotalTimeSeconds);

        // Lim se emitira BEZ operaterske pauze i to je odluka, ne privremeno stanje (N4).
        //
        // ADR-027 definira M0 nad JEDNIM dijelom: interval se broji po sekvencama toga dijela. Na limu je
        // prirodna jedinica dvojbena (sekvenca? komad?), a odgovor mijenja i kada stroj stane i koliko puta —
        // dakle fizičko ponašanje. Sheet-level pauza zato traži vlastitu odluku i NIJE dio N4.
        //
        // Do tada: prazan skup znači „nikad ne umeći M0", pa je izlaz za lim bit-identičan onome prije N4.
        var noPause = new HashSet<int>();
        var index = 0;
        foreach (var operation in sheet.Operations)
        {
            var program = operation.Toolpath;
            EmitBody(builder, program.Sequences, program.Technology, index, total, noPause, references);
            index += program.Sequences.Count;
        }

        EmitProgramEnd(builder, total, sheet.Statistics.CutLength, sheet.Statistics.TotalTimeSeconds);

        return Result(builder, warnings);
    }

    /// <summary>
    /// Sastavljanje rezultata. Uz greške G-kod izlazi PRAZAN, i to je odluka, ne posljedica: djelomičan
    /// program je opasniji od nikakvog jer izgleda upotrebljivo, a nema definiran kraj reza.
    /// </summary>
    private PostResult Result(GCodeBuilder builder, List<string> warnings)
        => _errors.Count > 0
            ? new PostResult("", Dialect.FileExtension, warnings) { Errors = [.. _errors] }
            : new PostResult(builder.ToString(), Dialect.FileExtension, warnings);

    /// <summary>Jezgra emisije: niz sekvenci uz zadanu tehnologiju (visine/dwell). Dijeli ju dio i lim.</summary>
    private void EmitBody(
        GCodeBuilder builder, IReadOnlyList<CutSequence> sequences, TechnologySettings technology,
        int startIndex, int total, HashSet<int> pauseAfterGlobalIndex, HashSet<int> referenceAtGlobalIndex)
    {
        for (var i = 0; i < sequences.Count; i++)
        {
            var sequence = sequences[i];
            builder.BlankLine();
            builder.Comment(FormattableString.Invariant(
                $"Sekvenca {startIndex + i + 1}/{total} - kontura #{sequence.SourceContourId}"));

            EmitRapidToPierce(builder, sequence);
            EmitPierceSequence(
                builder, technology, sequence, referenceAtGlobalIndex.Contains(startIndex + i));

            foreach (var move in sequence.Moves)
            {
                EmitMove(builder, move);
            }

            EmitCutEnd(builder);

            // ADR-027: operaterska pauza SAMO na sigurnoj točki (baklja ugašena nakon EmitCutEnd) i
            // nikad nakon zadnje sekvence programa (nema smisla na kraju).
            var globalIndex = startIndex + i;
            if (pauseAfterGlobalIndex.Contains(globalIndex) && globalIndex < total - 1)
            {
                EmitOperatorPause(builder, globalIndex, total);
            }
        }
    }

    /// <summary>
    /// ADR-027: operaterska pauza na sigurnoj točki — glava se digne na sigurnu visinu, pa program
    /// stop (M0). Nastavak preko Cycle Start. Hook (virtual) za dijalekt-specifične varijante.
    /// </summary>
    protected virtual void EmitOperatorPause(GCodeBuilder b, int afterSequenceIndex, int total)
    {
        b.BlankLine();
        b.Line(FormattableString.Invariant($"{Dialect.RapidCode} Z{b.Number(U(Profile.SafeZ))}"));
        b.Comment(FormattableString.Invariant(
            $"PAUZA nakon sekvence {afterSequenceIndex + 1}/{total} - provjera zraka / potrosnog dijela; nastavak: Cycle Start"));
        b.Line(Dialect.PauseCode);
        State.LastMotionCode = Dialect.RapidCode;
    }

    /// <summary>Zaglavlje (deklarativno, sa supstitucijom) + modovi (G21/G20, G90).</summary>
    protected virtual void EmitProgramStart(GCodeBuilder b, int sequenceCount, double cutLength, double totalTimeSeconds)
    {
        foreach (var line in Dialect.HeaderLines)
        {
            EmitTemplateLine(b, Substitute(line, sequenceCount, cutLength, totalTimeSeconds));
        }

        var units = Dialect.Units == UnitsMode.Millimeters ? "G21" : "G20";
        b.Line(units + " G90");

        // Režim središta luka se OBJAVLJUJE jednom, uz ostale modalne postavke. Prazno = ne emitiraj
        // ništa; za Incremental je to ispravno jer je takav i default kontrolera, pa postojeći dijalekti
        // daju bajt-identičan izlaz kao prije 042-1b.
        if (Dialect.ArcCenterModeCode.Length > 0)
        {
            b.Line(Dialect.ArcCenterModeCode);
        }
    }

    /// <summary>
    /// Proturječja u dijalektu koja se NE smiju tiho propustiti. Ne bacaju iznimku (dijalekt je podatak,
    /// ne ponašanje) — izlaze kao upozorenje uz rezultat, prije nego program ode na stroj.
    /// </summary>
    private void CollectDialectWarnings(List<string> warnings)
    {
        if (Dialect.ArcCenterMode == ArcCenterMode.Absolute && Dialect.ArcCenterModeCode.Length == 0)
        {
            warnings.Add(FormattableString.Invariant(
                $"Dijalekt {Dialect.Name} emitira apsolutne I/J koordinate sredista luka, ali nema definiranu modalnu naredbu (G90.1). Kontroler ce ih procitati kao inkrementalne pomake i luk ce biti pogresan."));
        }
    }

    /// <summary>
    /// Redak zaglavlja/podnožja koji je KOMENTAR mora poštovati EmitComments — inače
    /// bi kontroler koji ne podnosi komentare dobio neispravan G-kod.
    /// </summary>
    private void EmitTemplateLine(GCodeBuilder b, string line)
    {
        var isComment = Dialect.CommentStart.Length > 0
            && line.TrimStart().StartsWith(Dialect.CommentStart, StringComparison.Ordinal);

        if (!isComment)
        {
            b.Line(line);
            return;
        }

        if (!Dialect.EmitComments)
        {
            return;
        }

        b.Line(line);
    }

    protected virtual void EmitRapidToPierce(GCodeBuilder b, CutSequence sequence)
    {
        b.Line(FormattableString.Invariant($"{Dialect.RapidCode} Z{b.Number(U(Profile.SafeZ))}"));
        b.Line(FormattableString.Invariant(
            $"{Dialect.RapidCode} X{b.Number(MachineX(sequence.PiercePoint))} Y{b.Number(MachineY(sequence.PiercePoint))}"));
        State.LastMotionCode = Dialect.RapidCode;
    }

    /// <summary>
    /// 042-1f: KONTROLERSKA SEKVENCA PROBIJANJA KAO PODATAK.
    ///
    /// <para>Dosad je ovo bila <c>virtual</c> metoda, pa je kontroler koji se razlikuje u jednom retku
    /// morao prepisati cijeli postupak — i pritom tiho izgubiti ono što u njemu nije vidio (ADR-042 §13).
    /// Sada se nadjačava OVAJ PODATAK, a postupak je jedan jedini, u motoru.</para>
    ///
    /// <para><c>Probe</c> je izričito označen s <see cref="PostStepEffects.ResetsModalFeed"/>. Motor iz
    /// same vrste koraka ne zaključuje ništa: bez ove deklaracije posmak se ne bi resetirao (o tome
    /// postoji i test). UCCNC nakon izlaska iz G31 zadržava probni posmak, pa bi izostanak ponovnog
    /// <c>F</c> značio da stroj prvi rez vozi brzinom sondiranja.</para>
    /// </summary>
    protected virtual PostSequence PierceSequence => BasePierceSequence;

    private static readonly PostSequence BasePierceSequence = new()
    {
        Name = "Probod (osnovni)",
        Steps =
        [
            new PostSequenceStep
            {
                Kind = PostStepKind.Probe,
                Parameters = [Bind(PostParameterSource.MachineProfile, "ProbeMacro")],
                Effects = PostStepEffects.ResetsModalFeed,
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

    protected static PostParameter Bind(PostParameterSource source, string path)
        => new() { Source = source, Path = path };

    protected static PostParameter Literal(double value)
        => new() { Source = PostParameterSource.Literal, Number = value };

    /// <summary>
    /// Izvede <see cref="PierceSequence"/> kroz jedini motor. Greške razrješavanja NE prekidaju emisiju
    /// ovdje, nego se skupljaju i na kraju pretvaraju u <c>PostResult.Errors</c> uz prazan G-kod —
    /// korisnik tako vidi sve pogreške sekvence odjednom, a ne prvu pa opet prvu.
    /// </summary>
    /// <param name="referenceActive">
    /// ADR-046 §5.4: treba li OVA sekvenca referencirati visinu. Odluku je donijela jezgra
    /// (<see cref="ReferencePlanner"/>); ovdje se samo prosljeđuje motoru kao podatak emisije.
    /// </param>
    private void EmitPierceSequence(
        GCodeBuilder b, TechnologySettings technology, CutSequence sequence, bool referenceActive)
    {
        var result = PostSequenceEngine.Emit(
            PierceSequence,
            new EmitContext
            {
                Profile = Profile,
                Technology = technology,
                Dialect = Dialect,
                PiercePoint = sequence.PiercePoint,
                ReferenceActive = referenceActive,
            },
            b,
            State);

        if (!result.Succeeded)
        {
            _errors.AddRange(result.Errors);
        }
    }

    /// <summary>Kraj reza — hook (gašenje luka/vretena/lasera).</summary>
    protected virtual void EmitCutEnd(GCodeBuilder b)
    {
        b.Line(Dialect.TorchOffCode);
    }

    protected virtual void EmitProgramEnd(GCodeBuilder b, int sequenceCount, double cutLength, double totalTimeSeconds)
    {
        b.BlankLine();
        b.Line(FormattableString.Invariant($"{Dialect.RapidCode} Z{b.Number(U(Profile.SafeZ))}"));
        foreach (var line in Dialect.FooterLines)
        {
            EmitTemplateLine(b, Substitute(line, sequenceCount, cutLength, totalTimeSeconds));
        }
    }

    private void EmitMove(GCodeBuilder b, CutMove move)
    {
        switch (move.Geometry)
        {
            case LineSeg line:
            {
                var code = Dialect.LinearCode;
                var emitCode = !Dialect.ModalMotionCodes || State.LastMotionCode != code;
                var words = new List<string>();
                if (emitCode)
                {
                    words.Add(code);
                }

                words.Add("X" + b.Number(MachineX(line.EndPoint)));
                words.Add("Y" + b.Number(MachineY(line.EndPoint)));
                AppendFeed(b, words, move.FeedRate);
                b.Line(string.Join(' ', words));
                State.LastMotionCode = code;
                break;
            }

            case ArcSeg arc:
            {
                var code = arc.IsCcw ? Dialect.ArcCcwCode : Dialect.ArcCwCode;
                var words = new List<string>
                {
                    code,
                    "X" + b.Number(MachineX(arc.EndPoint)),
                    "Y" + b.Number(MachineY(arc.EndPoint)),
                    // Inkrementalno: I/J su VEKTOR (razlika dviju točaka), pa nul-točka lima na njih ne
                    // djeluje — pomak ishodišta se pokrati, ali ROTACIJA sustava stroja ga okreće. Apsolutno: I/J su
                    // POLOŽAJ središta, dakle ista koordinata kao X/Y i mora proći kroz istu pretvorbu u sustav stroja.
                    "I" + b.Number(Dialect.ArcCenterMode == ArcCenterMode.Absolute
                        ? MachineX(arc.Center)
                        : MachineVectorX(arc.Center, arc.StartPoint)),
                    "J" + b.Number(Dialect.ArcCenterMode == ArcCenterMode.Absolute
                        ? MachineY(arc.Center)
                        : MachineVectorY(arc.Center, arc.StartPoint)),
                };
                AppendFeed(b, words, move.FeedRate);
                b.Line(string.Join(' ', words));
                State.LastMotionCode = code;
                break;
            }
        }
    }

    private void AppendFeed(GCodeBuilder b, List<string> words, double feedMmMin)
    {
        var feed = U(feedMmMin);
        if (!Dialect.EmitFeedOnlyOnChange || State.LastFeed != feed)
        {
            words.Add("F" + b.Number(feed));
            State.LastFeed = feed;
        }
    }

    /// <summary>Pretvorba jedinica: mm → dijalekt (inch: /25.4).</summary>
    protected double U(double millimeters)
        => Dialect.Units == UnitsMode.Inches ? millimeters / 25.4 : millimeters;

    /// <summary>
    /// C: APSOLUTNA X u sustavu stroja — točka lima umanjena za nul-točku (i zarotirana), pa pretvorena u jedinice.
    ///
    /// Redoslijed je bitan: pomak se radi u milimetrima, a tek onda ide pretvorba. Obrnuto bi značilo
    /// oduzimanje milimetara od inča.
    /// </summary>
    protected double MachineX(Point2 sheetPoint) => U(State.ToMachine(sheetPoint).X);

    /// <summary>
    /// C: APSOLUTNA Y u sustavu stroja — vidi <see cref="MachineX"/>. Uz rotaciju sustava stroja (<c>WorkRotationDegrees</c>)
    /// X i Y se vežu, pa se točka preslikava cijela, a ne koordinata po koordinata.
    /// </summary>
    protected double MachineY(Point2 sheetPoint) => U(State.ToMachine(sheetPoint).Y);

    /// <summary>X komponenta vektora <c>to − from</c> u sustavu stroja (samo rotacija).</summary>
    protected double MachineVectorX(Point2 to, Point2 from) => U(State.ToMachineVector(to.X - from.X, to.Y - from.Y).X);

    /// <summary>Y komponenta vektora <c>to − from</c> u sustavu stroja (samo rotacija).</summary>
    protected double MachineVectorY(Point2 to, Point2 from) => U(State.ToMachineVector(to.X - from.X, to.Y - from.Y).Y);

    private string Substitute(string template, int sequenceCount, double cutLength, double totalTimeSeconds)
        => template
            .Replace("{POST}", Dialect.Name, StringComparison.Ordinal)
            .Replace("{MACHINE}", Profile.Name, StringComparison.Ordinal)
            .Replace("{UNITS}", Dialect.Units == UnitsMode.Millimeters ? "mm" : "inch", StringComparison.Ordinal)
            .Replace("{SEQUENCES}", sequenceCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{CUTLENGTH}", cutLength.ToString("0.#", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{TOTALTIME}", totalTimeSeconds.ToString("0.#", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{DATE}", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
