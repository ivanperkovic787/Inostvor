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

    private string? _lastMotionCode;
    private double? _lastFeed;

    /// <summary>
    /// C: nul-točka lima — točka koju stroj vidi kao <c>X0 Y0</c>. Postavlja se na ulazu u svaki
    /// <c>Generate</c>, kao i ostalo stanje emisije, pa ne može procuriti između poziva.
    ///
    /// <c>(0,0)</c> za Single Part (<c>Generate(ToolpathProgram)</c>): ondje je nul-točka VEĆ ugrađena u
    /// geometriju kroz <c>Part.OriginOffset</c>, pa bi drugi pomak bio dvostruko računanje.
    /// </summary>
    private Point2 _workOrigin = Point2.Origin;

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
        _lastMotionCode = null;
        _lastFeed = null;
        _workOrigin = Point2.Origin;   // C: Single Part nosi nulu u geometriji, ne u emisiji

        var count = program.Sequences.Count;
        EmitProgramStart(builder, count, program.Statistics.CutLength, program.Statistics.TotalTimeSeconds);
        EmitBody(builder, program.Sequences, program.Technology, 0, count, pauseAfter);
        EmitProgramEnd(builder, count, program.Statistics.CutLength, program.Statistics.TotalTimeSeconds);

        return new PostResult(builder.ToString(), Dialect.FileExtension, warnings);
    }

    public PostResult Generate(SheetProgram sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var builder = new GCodeBuilder(Dialect);
        var warnings = new List<string>();
        CollectDialectWarnings(warnings);
        _lastMotionCode = null;
        _lastFeed = null;
        _workOrigin = sheet.WorkOrigin;   // C: jedino mjesto gdje lim → stroj pomak stupa na snagu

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
            EmitBody(builder, program.Sequences, program.Technology, index, total, noPause);
            index += program.Sequences.Count;
        }

        EmitProgramEnd(builder, total, sheet.Statistics.CutLength, sheet.Statistics.TotalTimeSeconds);

        return new PostResult(builder.ToString(), Dialect.FileExtension, warnings);
    }

    /// <summary>Jezgra emisije: niz sekvenci uz zadanu tehnologiju (visine/dwell). Dijeli ju dio i lim.</summary>
    private void EmitBody(
        GCodeBuilder builder, IReadOnlyList<CutSequence> sequences, TechnologySettings technology,
        int startIndex, int total, HashSet<int> pauseAfterGlobalIndex)
    {
        for (var i = 0; i < sequences.Count; i++)
        {
            var sequence = sequences[i];
            builder.BlankLine();
            builder.Comment(FormattableString.Invariant(
                $"Sekvenca {startIndex + i + 1}/{total} - kontura #{sequence.SourceContourId}"));

            EmitRapidToPierce(builder, sequence);
            EmitPierceSequence(builder, technology, sequence);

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
        _lastMotionCode = Dialect.RapidCode;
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
            $"{Dialect.RapidCode} X{b.Number(X(sequence.PiercePoint.X))} Y{b.Number(Y(sequence.PiercePoint.Y))}"));
        _lastMotionCode = Dialect.RapidCode;
    }

    /// <summary>Kontrolerska sekvenca probijanja — hook za nadjačavanje (EC300, laser M-kodovi…).</summary>
    protected virtual void EmitPierceSequence(GCodeBuilder b, TechnologySettings technology, CutSequence sequence)
    {
        if (Profile.ProbeMacro.Length > 0)
        {
            b.Line(Profile.ProbeMacro);

            // ProbeMacro (npr. M31 → G31 probing) MIJENJA aktivni feed u kontroleru:
            // UCCNC nakon izlaska iz G31 zadržava probni feed. Zato feed stanje
            // proglašavamo "prljavim" — prvi rezni potez ove sekvence mora PONOVNO
            // emitirati F. Bez ProbeMacroa modalni feed ostaje netaknut (golden).
            _lastFeed = null;
        }

        b.Line(FormattableString.Invariant($"{Dialect.RapidCode} Z{b.Number(U(technology.PierceHeight))}"));
        b.Line(Dialect.TorchOnCode);
        b.Line(FormattableString.Invariant($"G04 P{b.Number(technology.PierceTime)}"));
        b.Line(FormattableString.Invariant($"{Dialect.RapidCode} Z{b.Number(U(technology.CutHeight))}"));
        _lastMotionCode = Dialect.RapidCode;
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
                var emitCode = !Dialect.ModalMotionCodes || _lastMotionCode != code;
                var words = new List<string>();
                if (emitCode)
                {
                    words.Add(code);
                }

                words.Add("X" + b.Number(X(line.EndPoint.X)));
                words.Add("Y" + b.Number(Y(line.EndPoint.Y)));
                AppendFeed(b, words, move.FeedRate);
                b.Line(string.Join(' ', words));
                _lastMotionCode = code;
                break;
            }

            case ArcSeg arc:
            {
                var code = arc.IsCcw ? Dialect.ArcCcwCode : Dialect.ArcCwCode;
                var words = new List<string>
                {
                    code,
                    "X" + b.Number(X(arc.EndPoint.X)),
                    "Y" + b.Number(Y(arc.EndPoint.Y)),
                    // Inkrementalno: I/J su VEKTOR (razlika dviju točaka), pa nul-točka lima na njih ne
                    // djeluje — pomak ishodišta se pokrati. Apsolutno: I/J su POLOŽAJ središta, dakle
                    // ista koordinata kao X/Y i mora proći kroz istu pretvorbu u sustav stroja.
                    "I" + b.Number(Dialect.ArcCenterMode == ArcCenterMode.Absolute
                        ? X(arc.Center.X)
                        : U(arc.Center.X - arc.StartPoint.X)),
                    "J" + b.Number(Dialect.ArcCenterMode == ArcCenterMode.Absolute
                        ? Y(arc.Center.Y)
                        : U(arc.Center.Y - arc.StartPoint.Y)),
                };
                AppendFeed(b, words, move.FeedRate);
                b.Line(string.Join(' ', words));
                _lastMotionCode = code;
                break;
            }
        }
    }

    private void AppendFeed(GCodeBuilder b, List<string> words, double feedMmMin)
    {
        var feed = U(feedMmMin);
        if (!Dialect.EmitFeedOnlyOnChange || _lastFeed != feed)
        {
            words.Add("F" + b.Number(feed));
            _lastFeed = feed;
        }
    }

    /// <summary>Pretvorba jedinica: mm → dijalekt (inch: /25.4).</summary>
    protected double U(double millimeters)
        => Dialect.Units == UnitsMode.Inches ? millimeters / 25.4 : millimeters;

    /// <summary>
    /// C: APSOLUTNA X u sustavu stroja — koordinata lima umanjena za nul-točku, pa pretvorena u jedinice.
    ///
    /// Redoslijed je bitan: pomak se radi u milimetrima, a tek onda ide pretvorba. Obrnuto bi značilo
    /// oduzimanje milimetara od inča.
    /// </summary>
    protected double X(double sheetMillimeters) => U(sheetMillimeters - _workOrigin.X);

    /// <inheritdoc cref="X"/>
    protected double Y(double sheetMillimeters) => U(sheetMillimeters - _workOrigin.Y);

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
