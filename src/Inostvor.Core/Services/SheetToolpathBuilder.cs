using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N4b: STVARNA PUTANJA CIJELOG LIMA — od nul-točke lima, kroz sve komade, do zadnjeg reza.
///
/// VLASNIŠTVO. Autoritet je i dalje <c>NestedSheet.Placements</c> (jedino što se sprema). <c>SheetProgram</c> je
/// izveden iz njega, a sve ovdje je izvedeno iz <c>SheetProgram</c> — ništa se ne sprema i ništa se ne smije
/// čitati kao izvor istine. Redoslijed dolazi ISKLJUČIVO iz <c>Operations</c>, dakle iz N3 odluke operatera:
/// nema sortiranja, filtriranja ni preslagivanja.
///
/// ZAŠTO SE RAPIDI RAČUNAJU IZNOVA. Svaki dio nosi vlastiti lanac brzih pomaka koji kreće iz ishodišta TOG
/// DIJELA (<c>ToolpathGenerator</c>). Nakon transformacije na lim ta točka postaje mjesto na kojem stroj nikad
/// nije bio, pa bi konkatenacija lokalnih lanaca za svaki komad osim prvog unijela jedan izmišljeni skok i
/// izgubila jedan stvarni prijelaz. Zato se lanac gradi PONOVNO nad spljoštenim nizom sekvenci — istim
/// pravilom kao u generatoru, samo bez resetiranja na granici komada.
///
/// JEDAN ALGORITAM. <see cref="ChainRapids"/> je jedino mjesto koje zna kako nastaje brzi hod lima; koriste ga
/// i <see cref="Flatten"/> (prikaz i simulacija) i <c>SheetProgramComposer</c> (statistika koju post ispisuje
/// u zaglavlje). Da su dva, prvom bi se izmjenom razišli — a operater bi na ekranu i u programu vidio dvije
/// različite istine o istom limu.
/// </summary>
public static class SheetToolpathBuilder
{
    /// <summary>Nul-točka lima. Program uvijek kreće odavde; na kraju se NE vraća (odluka N4b).</summary>
    private static readonly Point2 SheetOrigin = new(0, 0);

    /// <summary>Sekvence svih operacija, u zadanom redoslijedu. Bez sortiranja — to je N3 odluka.</summary>
    public static IReadOnlyList<CutSequence> FlattenSequences(IReadOnlyList<ISheetOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var sequences = new List<CutSequence>();
        foreach (var operation in operations)
        {
            sequences.AddRange(operation.Toolpath.Sequences);
        }

        return sequences;
    }

    /// <summary>
    /// Globalni lanac brzih pomaka: <c>(0,0) lima → prvi probod</c>, pa <c>kraj sekvence → sljedeći probod</c>.
    ///
    /// GEOMETRIJSKI granica između komada nema poseban slučaj — ona u lancu i ne postoji, jer je kraj sekvence
    /// uvijek stvarna pozicija baklje bez obzira kojem dijelu pripada. Razlikuje se samo ZNAČENJE
    /// (<see cref="RapidKind"/>), i to isključivo radi prikaza.
    /// </summary>
    /// <param name="partStartIndices">
    /// Indeksi sekvenci kojima počinje NOVI komad (bez prve — ona je vodeći hod). Prazno = ne zna se za
    /// granice, pa su svi prijelazi unutar komada.
    /// </param>
    public static IReadOnlyList<RapidMove> ChainRapids(
        IReadOnlyList<CutSequence> sequences, IReadOnlySet<int>? partStartIndices = null)
    {
        ArgumentNullException.ThrowIfNull(sequences);

        var rapids = new List<RapidMove>(sequences.Count);
        var position = SheetOrigin;

        for (var i = 0; i < sequences.Count; i++)
        {
            var sequence = sequences[i];
            rapids.Add(new RapidMove(position, sequence.PiercePoint)
            {
                Kind = i == 0
                    ? RapidKind.Leading
                    : partStartIndices?.Contains(i) == true ? RapidKind.BetweenParts : RapidKind.WithinPart,
            });

            position = sequence.EndPoint;   // kraj lead-outa = stvarno mjesto na kojem baklja ostaje
        }

        return rapids;
    }

    /// <summary>
    /// Indeksi sekvenci kojima počinje novi komad. Prva operacija se preskače: njezin prvi hod je vodeći, ne
    /// prijelaz s komada na komad.
    /// </summary>
    private static HashSet<int> PartStartIndices(IReadOnlyList<ISheetOperation> operations)
    {
        var starts = new HashSet<int>();
        var index = 0;

        foreach (var operation in operations)
        {
            if (index > 0)
            {
                starts.Add(index);
            }

            index += operation.Toolpath.Sequences.Count;
        }

        return starts;
    }

    /// <summary>
    /// Statistika lima iz STVARNOG lanca. Zamjenjuje zbrajanje po-operacijskih statistika, koje je brojalo
    /// lokalne rapide dijelova umjesto prijelaza po limu.
    ///
    /// Per-operation statistike ostaju nepromijenjene i zadržavaju svoje značenje (vrijeme jednog dijela).
    /// </summary>
    public static SheetStatistics Aggregate(IReadOnlyList<ISheetOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var sequences = FlattenSequences(operations);
        return Aggregate(operations, sequences, ChainRapids(sequences, PartStartIndices(operations)));
    }

    /// <summary>
    /// Spljošteni program lima — <b>obični</b> <see cref="ToolpathProgram"/>, jer ga renderer i
    /// <c>SimulationEngine</c> već znaju čitati. <c>null</c> kad lim nema nijednu operaciju.
    /// </summary>
    public static ToolpathProgram? Flatten(SheetProgram sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (sheet.Operations.Count == 0)
        {
            return null;
        }

        var sequences = FlattenSequences(sheet.Operations);
        var rapids = ChainRapids(sequences, PartStartIndices(sheet.Operations));
        var statistics = Aggregate(sheet.Operations, sequences, rapids);

        return new ToolpathProgram(
            sequences,
            rapids,
            // TEHNOLOGIJA PRVE OPERACIJE — i to više nije prešutno uzimanje „prvoga jer mora nešto".
            //
            // Nakon T2 `PierceTime` NIJE ovdje autoritet: svaka sekvenca nosi svoj, pa simulacija i statistika
            // čitaju po sekvenci. Ostaju samo dva globalna čitatelja, oba po prirodi ne-po-sekvencna:
            //   RapidRate  — opisuje PRIJELAZ, a ne rez; fizički je svojstvo stroja,
            //   KerfWidth  — debljina crte reza na ekranu, čista vizualizacija.
            // Svi komadi lima pripadaju ISTOM stroju (N4 readiness to već jamči), pa RapidRate nije izbor
            // između suparnika. KerfWidth može odstupati kad dijelovi nose različite profile — to je razlika u
            // debljini crte, ne u podatku.
            sheet.Operations[0].Toolpath.Technology,
            new ToolpathStatistics(
                statistics.CutLength,
                statistics.RapidLength,
                statistics.CutTimeSeconds,
                statistics.RapidTimeSeconds,
                statistics.PierceTimeSeconds,
                statistics.PierceCount));
    }

    /// <summary>
    /// Korak B: GABARIT STVARNOG REZA — pravokutnik koji obuhvaća sve što baklja odradi s upaljenim lukom.
    ///
    /// ŠTO ULAZI: probodi i sve geometrije poteza (<c>lead-in</c>, rez, overcut, <c>lead-out</c>) — dakle sve
    /// iz sekvenci. Gabarit je zato redovito VEĆI od gabarita kontura: leadovi i overcut po definiciji izlaze
    /// izvan obrisa dijela. Upravo je to razlog zašto se ne računa iz kontura.
    ///
    /// ŠTO NE ULAZI:
    ///   • BRZI HODOVI — baklja je ugašena i prelijeće lim; vodeći hod kreće iz (0,0), pa bi njegovo
    ///     uključivanje svaki gabarit razvuklo do nul-točke i učinilo ga bezvrijednim.
    ///   • KERF — put je osovina reza. Stvarna širina zahvata je ±pola kerfa oko nje, ali toolpath tu
    ///     informaciju ne nosi geometrijski i ovdje se NE izmišlja.
    ///   • BILO KAKVA SIGURNOSNA MARGINA.
    ///
    /// OVO NIJE „minimalni potreban lim". To je zasebno pitanje koje traži i odnos prema rubu materijala,
    /// nul-točki i pravilima zalihe; ovdje stoji samo izmjereni trag trenutnog rasporeda.
    ///
    /// <c>null</c> kad nema nijedne sekvence — prazan lim NE dobiva izmišljen gabarit.
    /// </summary>
    public static Aabb? CutBounds(ToolpathProgram? program)
    {
        if (program is null || program.Sequences.Count == 0)
        {
            return null;
        }

        Aabb? bounds = null;
        foreach (var sequence in program.Sequences)
        {
            // Probod je fizička rupa u limu, dakle dio traga. U praksi leži na početku lead-ina pa ništa ne
            // mijenja; kad sekvenca nema poteza, on je jedino što o njoj znamo.
            var pierce = Aabb.FromCorners(sequence.PiercePoint, sequence.PiercePoint);
            bounds = bounds is null ? pierce : bounds.Value.Union(pierce);

            foreach (var move in sequence.Moves)
            {
                bounds = bounds.Value.Union(move.Geometry.Bounds);
            }
        }

        return bounds;
    }

    /// <summary>Zajednički izračun — sprječava da se isti niz spljošti i ulanča dvaput po pozivu.</summary>
    private static SheetStatistics Aggregate(
        IReadOnlyList<ISheetOperation> operations,
        IReadOnlyList<CutSequence> sequences,
        IReadOnlyList<RapidMove> rapids)
    {
        double cutLength = 0.0, cutTime = 0.0, pierceTime = 0.0;
        foreach (var sequence in sequences)
        {
            cutLength += sequence.CutLength;
            pierceTime += sequence.PierceTime;   // T2: po sekvenci, nikad `broj × globalna tehnologija`
            foreach (var move in sequence.Moves)
            {
                cutTime += move.Duration;
            }
        }

        var rapidLength = 0.0;
        foreach (var rapid in rapids)
        {
            rapidLength += rapid.Length;
        }

        // RapidRate opisuje stroj, a lim ima jedan stroj (N4 readiness). Bez operacija nema ni brzog hoda.
        var rapidRate = operations.Count > 0 ? operations[0].Toolpath.Technology.RapidRate : 0.0;
        var rapidTime = rapidRate > 0.0 ? rapidLength / rapidRate * 60.0 : 0.0;

        return new SheetStatistics(
            cutLength, rapidLength, cutTime, rapidTime, pierceTime, sequences.Count, operations.Count);
    }
}
