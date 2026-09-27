using System.Text;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests.SheetCamRepro;

/// <summary>
/// EKSPERIMENT (ADR-042/046 ulaz, nije proizvodni kod): isti <c>ToolpathProgram</c>, isti
/// <c>MachineProfile</c>, ista <c>TechnologySettings</c> — mijenja se SAMO post.
///
/// <para>Cilj nije „vidjeti pet .tap datoteka" nego odgovoriti što <c>PostProcessorId</c> treba
/// predstavljati: koliko je razlika među postovima zapravo DIJALEKT, a koliko ponašanje stroja, procesa
/// ili puka reprezentacija iste odluke.</para>
///
/// <para>Izlaz ide u <c>artifacts/sheetcam-repro/</c> u korijenu repozitorija, zajedno s izvještajem.</para>
/// </summary>
public sealed class SheetCamReproTests
{
    /// <summary>ISTI stroj za svih pet — jedina razlika među izlazima smije biti post.</summary>
    private static MachineProfile Machine() => new()
    {
        Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Name = "Eksperiment Plasma",
        PostProcessorId = "n/a",
        SafeZ = 10.0,
        ProbeMacro = "M31",
        TouchOff = TouchOffMode.Macro,
    };

    private static SheetCamInput Input() => new()
    {
        Program = GoldenTestProgram.Build(),
        Machine = Machine(),
    };

    private static string ArtifactDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("Korijen repozitorija nije pronađen.");
        }

        var path = Path.Combine(dir.FullName, "artifacts", "sheetcam-repro");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string FileNameFor(SheetCamPost post)
        => post.SourceFile.Replace(".scpost", "", StringComparison.Ordinal)
                          .Replace(' ', '-')
                          .ToUpperInvariant()
                          .ToLowerInvariant() + ".tap";

    /// <summary>Provlači isti ulaz kroz svih pet i zapisuje izlaze + izvještaj.</summary>
    [Fact]
    public void ProvuciIstiUlazKrozSvihPet()
    {
        var dir = ArtifactDir();
        var input = Input();
        var outputs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var post in Reproductions.All)
        {
            var gcode = post.Run(input);
            outputs[post.SourceFile] = gcode;
            File.WriteAllText(Path.Combine(dir, FileNameFor(post)), gcode);
        }

        File.WriteAllText(Path.Combine(dir, "IZVJESTAJ.md"), BuildReport(input, outputs));

        outputs.Count.ShouldBe(5);
        outputs.Values.ShouldAllBe(g => g.Length > 0);
    }

    /// <summary>
    /// NALAZ KOJI JE CIJELI SMISAO EKSPERIMENTA: dijalektni kostur je isti u svih pet.
    ///
    /// <para>Uspoređuje se SKUP emitiranih G/M riječi, ne redoslijed ni formati — upravo ono što bi
    /// razlikovalo dva jezika kontrolera. Ako ovaj test ikad padne, netko je našao stvarnu dijalektnu
    /// razliku i tvrdnja „PostProcessor = G-code dijalekt" dobiva uporište.</para>
    /// </summary>
    [Fact]
    public void DijalektniKostur_JeIstiUSvihPet()
    {
        var input = Input();
        var zajednicki = new[] { "G00", "G01", "G02", "G03", "G04", "G21", "G90", "M03", "M05", "M30" };

        foreach (var post in Reproductions.All)
        {
            var gcode = post.Run(input);
            foreach (var word in zajednicki)
            {
                // G02/G03 ovise o smjeru luka; u ovom ulazu postoji samo jedan luk.
                if (word is "G02" or "G03")
                {
                    continue;
                }

                gcode.ShouldContain(word, Case.Sensitive,
                    FormattableString.Invariant($"{post.SourceFile} ne emitira {word}"));
            }
        }
    }

    /// <summary>
    /// Stroj bez Z osi: nijedan redak ne smije nositi Z riječ. To je razlika koja NIJE dijalekt nego
    /// oprema stroja — a u SheetCAM-u je rješava zaseban post.
    /// </summary>
    [Fact]
    public void BezZOsi_NemaNijedneZRijeci()
    {
        var gcode = new Mach3PlasmaNoZ().Run(Input());

        // Komentari se preskaču: naziv izvorne datoteke doslovno sadrži „ no Z". Traži se Z kao RIJEČ
        // G-koda, dakle Z iza kojega slijedi broj.
        var naredbe = gcode.Split('\n').Where(l => !l.TrimStart().StartsWith('('));

        naredbe.ShouldAllBe(line => !System.Text.RegularExpressions.Regex.IsMatch(line, @"\sZ-?\d"));
    }

    /// <summary>
    /// MJERENJE, ne tvrdnja o identičnosti.
    ///
    /// <para>Prvotno je ovaj test tvrdio da su izlazi identični i PAO je — ispravno. UCCNC-ov guard
    /// blokira rapid na visinu proboda, pa se izlazi razlikuju. Ali razlika je mjerljiva i uska: nakon
    /// uklanjanja PRAZNIH redaka i retka sa nazivom posta, oba programa su znak po znak ista.</para>
    ///
    /// <para>Znači: guard u UCCNC-u u ovom scenariju ne mijenja nijednu naredbu, nego samo uklanja prazan
    /// redak koji bi nastao kad `G00` i `Z` budu modalno potisnuti. Nijedna RIJEČ G-koda se ne razlikuje —
    /// a upravo to je pitanje na koje eksperiment odgovara.</para>
    /// </summary>
    [Fact]
    public void UccncIMach3_RazlikujuSeSamoUPraznimRedcima()
    {
        var input = Input();

        var mach3 = new Mach3Plasma().Run(input);
        var uccnc = new UccncPlasma().Run(input);

        Naredbe(mach3).ShouldBe(Naredbe(uccnc));

        // Razlika postoji i nije nula — evidentira se, ne prešućuje.
        Praznih(mach3).ShouldBeGreaterThan(Praznih(uccnc));

        static IReadOnlyList<string> Naredbe(string gcode) =>
        [
            .. gcode.Split('\n')
                .Where(l => l.Length > 0)
                .Where(l => !l.Contains("Post processor:", StringComparison.Ordinal)),
        ];

        static int Praznih(string gcode) => gcode.Split('\n').Count(l => l.Length == 0);
    }

    /// <summary>
    /// Koliko bi se puta <c>M31</c> pojavio da je kadenca implementirana — mjera, ne procjena.
    /// Na ovom ulazu (rez ~141 mm) prag od 250 mm prijeđe se samo na početku.
    /// </summary>
    [Fact]
    public void KadencaM31_BiSePojavilaBarJednom()
    {
        var post = new UccncPlasma();
        post.Run(Input());

        post.ExpectedReferences.ShouldBeGreaterThan(0);
    }

    private static string BuildReport(SheetCamInput input, Dictionary<string, string> outputs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Eksperiment — isti ulaz kroz pet SheetCAM postova");
        sb.AppendLine();
        sb.AppendLine("Generirano iz `SheetCamReproTests`. **Nije proizvodni kod.**");
        sb.AppendLine();
        sb.AppendLine("## Pretpostavke");
        sb.AppendLine();
        sb.AppendLine("- SheetCAM-ov redoslijed poziva NIJE poznat iz Lua datoteka; pretpostavljen je i");
        sb.AppendLine("  identičan za svih pet (vidi `SheetCamPost.Run`). Izlazi su usporedivi MEĐUSOBNO,");
        sb.AppendLine("  ali se NE SMIJU uspoređivati sa stvarnim SheetCAM izlazom.");
        sb.AppendLine("- Modalno potiskivanje implementirano je po Lua API semantici");
        sb.AppendLine("  (`ModalText`/`ModalNumber`/`NonModalNumber`).");
        sb.AppendLine("- Predgrijavanje i završna odgoda su 0 (plazma bez preheata).");
        sb.AppendLine();
        sb.AppendLine("## Ulaz");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- sekvenci: {input.Program.Sequences.Count}, duljina reza: {input.Program.Statistics.CutLength:0.0} mm"));
        sb.AppendLine(FormattableString.Invariant(
            $"- SafeZ {input.SafeZ}, PierceHeight {input.PierceHeight}, CutHeight {input.CutHeight}, PierceTime {input.PierceDelay}, Feed {input.FeedRate}"));
        sb.AppendLine();
        sb.AppendLine("## Reprodukcija po postu");
        sb.AppendLine();
        sb.AppendLine("| post | redaka | rupe |");
        sb.AppendLine("|---|---|---|");

        foreach (var post in Reproductions.All)
        {
            var lines = outputs[post.SourceFile].TrimEnd('\n').Split('\n').Length;
            var gaps = post.KnownGaps.Count == 0 ? "—" : string.Join("<br>", post.KnownGaps);
            sb.AppendLine(FormattableString.Invariant($"| `{post.SourceFile}` | {lines} | {gaps} |"));
        }

        return sb.ToString();
    }
}

/// <summary>
/// Odvojeno pitanje od reprodukcije: može li NAŠ <see cref="PostSequence"/> model izraziti ono što ovi
/// postovi rade? Ovdje se ništa ne uljepšava — ako model ne može, to je rezultat.
/// </summary>
public sealed class ModelExpressivenessTests
{
    /// <summary>
    /// <c>Mach3 plasma</c> i <c>UCCNC plasma</c> sekvenca probijanja izražava se postojećim koracima
    /// bez ostatka: probe → visina proboda → baklja → dwell → visina reza.
    /// </summary>
    [Fact]
    public void OsnovniProbod_JeIzraziv()
    {
        var sequence = new PostSequence
        {
            Name = "Probod (Mach3/UCCNC)",
            Steps =
            [
                new PostSequenceStep { Kind = PostStepKind.Probe },
                new PostSequenceStep { Kind = PostStepKind.MoveToPierceHeight },
                new PostSequenceStep { Kind = PostStepKind.TorchOn },
                new PostSequenceStep { Kind = PostStepKind.Dwell },
                new PostSequenceStep { Kind = PostStepKind.MoveToCutHeight },
            ],
        };

        sequence.Steps.Count.ShouldBe(5);
    }

    /// <summary>
    /// <b>NIJE IZRAZIVO.</b> <c>Mach3 THC pre-pierce</c> traži TRI odvojena retka —
    /// <c>G31</c> → <c>G92</c> → <c>G28.1</c> — svaki s vlastitim parametrima (dubina i posmak
    /// sondiranja, hod sklopke).
    ///
    /// <para>Model ima samo <see cref="PostStepKind.Probe"/>, koji emitira JEDAN redak iz jednog niza
    /// (<c>MachineProfile.ProbeMacro</c>). Tri se retka mogu PROKRIJUMČARITI kao jedan niz s ugrađenim
    /// <c>\n</c>, ali to nije izražavanje nego zaobilaženje: G-kod strukture završava u tekstualnom polju
    /// profila stroja, numeriranje redaka (<c>UseLineNumbers</c>) puca jer broj ide samo na početak, a
    /// parametri sondiranja nemaju gdje živjeti kao brojevi.</para>
    ///
    /// <para>Ovo je izravan test tvrdnje ADR-046: odluka „referenciraj visinu prije proboda" jest ista
    /// kao kod UCCNC-a, ali njezina reprezentacija ovdje ne stane u postojeći model.</para>
    /// </summary>
    [Fact]
    public void InlineTouchOff_NijeIzraziv_JedanKorakJedanRedak()
    {
        var kinds = Enum.GetValues<PostStepKind>();

        // Nema koraka koji bi nosio proizvoljnu naredbu s brojčanim parametrima.
        kinds.ShouldNotContain(k => k.ToString().Contains("Raw", StringComparison.Ordinal));
        kinds.ShouldNotContain(k => k.ToString().Contains("Command", StringComparison.Ordinal));

        // Probe je jedini kandidat, a nosi JEDAN tekstualni parametar — makro, ne slijed.
        var probe = new PostSequenceStep
        {
            Kind = PostStepKind.Probe,
            Parameters = [new PostParameter { Source = PostParameterSource.MachineProfile, Path = "ProbeMacro" }],
        };

        probe.Parameters.Count.ShouldBe(1);
        probe.Parameters[0].Source.ShouldBe(PostParameterSource.MachineProfile);
    }

    /// <summary>
    /// <b>NIJE IZRAZIVO.</b> Kadenca <c>M31</c> po prijeđenom putu: <see cref="PostStepKind.Probe"/> je
    /// BEZUVJETAN po probodu — nema pojma uvjeta ni akumulatora. Ista odluka postoji u jezgri za pauzu
    /// (<c>PausePlanner</c>, ADR-027) i ondje joj je mjesto.
    /// </summary>
    [Fact]
    public void KadencaPoPutu_NijeIzraziva()
    {
        var step = new PostSequenceStep { Kind = PostStepKind.Probe };

        // Korak nema ni uvjet ni prag — samo vrstu, parametre i posljedice na modalno stanje.
        typeof(PostSequenceStep).GetProperties()
            .Select(p => p.Name)
            .ShouldBe(["Kind", "Parameters", "Effects"], ignoreOrder: true);

        step.Effects.ShouldBe(PostStepEffects.None);
    }
}
