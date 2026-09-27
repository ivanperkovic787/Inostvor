using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-046 §5.3: machine-agnostic planer RE-REFERENCIRANJA visine (touch-off) po PRIJEĐENOM PUTU.
///
/// <para><b>Zašto u jezgri:</b> odluka „treba li ponovno referencirati" određena je geometrijom
/// toolpatha — koliko je baklja prešla otkad je zadnji put referencirala. To je isti oblik odluke kao
/// periodična pauza (<see cref="PausePlanner"/>, ADR-027): jezgra kaže KADA, post kaže KAKO (makro,
/// inline <c>G31</c>, nešto treće). Ovaj razred ne zna ni za jednu G-code riječ.</para>
///
/// <para><b>Mjereno, ne pretpostavljeno.</b> 43 SheetCAM plazma posta nose prag u mm; svih 43 akumulira
/// u brzom hodu i u reznom potezu, 40 i duljinu luka, a 40 resetira brojač u trenutku emisije reference
/// — ne na granici konture, dijela ili operacije. Najčešći pragovi su 75 mm (15 postova) i 250 (10), dok
/// 6 postova koristi 0, što znači „prije svakog proboda".</para>
///
/// <para><b>Pravila (zaključano):</b>
/// <list type="bullet">
///   <item>Brojač je KONTINUIRAN kroz cijeli proizvodni program — na limu teče i preko prijelaza između
///   komada. Nema resetiranja na dio, operaciju ni konturu.</item>
///   <item>Broji se hod do točke proboda (od prethodnog kraja reza) + duljine svih reznih poteza,
///   <b>uključujući lukove</b>. Ovo je NAŠA semantička odluka: 3 od 43 posta duljinu luka ne broje, a mi
///   je brojimo jer <see cref="CutMove.Length"/> je već daje i izostavljanje bi bilo preslikavanje tuđeg
///   ograničenja.</item>
///   <item>Z se NE broji — ni korpus ga ne broji, a emitirani lanac ga ni nema.</item>
///   <item>Odluka se donosi PRIJE sekvence (u trenutku proboda); nakon reference brojač ide na 0.</item>
///   <item>PRVA sekvenca programa uvijek dobiva referencu, neovisno o pragu.</item>
///   <item><c>0</c> (ili manje) znači referencu prije svakog proboda — zatečeno ponašanje.</item>
/// </list></para>
///
/// <para><b>Zašto plan, a ne polje na sekvenci:</b> kadenca ovisi o STROJU, a <see cref="ToolpathProgram"/>
/// se kešira i fingerprintira (ADR-014/035). Upisati je u putanju značilo bi da isti dio na dva stroja
/// daje dva različita keširana toolpatha — stroj bi procurio u geometriju. Plan živi izvan programa,
/// jednako kao kod pauze.</para>
///
/// <para><b>Hod se računa iz LANCA SEKVENCI</b> (prethodni <c>EndPoint</c> → sljedeći
/// <c>PiercePoint</c>), a ne iz <c>ToolpathProgram.Rapids</c>. Razlog je provjeren u kodu: emitter
/// (<c>GCodePostBase</c>) tu listu uopće ne čita nego brzi hod sintetizira iz istog lanca. Da planer
/// broji iz <c>Rapids</c>, mogao bi se razići s programom koji je doista otišao na stroj.</para>
/// </summary>
public static class ReferencePlanner
{
    /// <summary>
    /// Početno stanje brojača. Beskonačnost umjesto „velikog broja" jer izražava namjeru: prije prvog
    /// proboda prag je po definiciji prekoračen, bez obzira koliko je velik.
    /// </summary>
    private const double AlreadyExceeded = double.PositiveInfinity;

    /// <summary>Indeksi sekvenci PRIJE kojih treba referencirati visinu (lokalni za ovaj program).</summary>
    public static IReadOnlyList<int> PlanReferences(ToolpathProgram program, double referenceDistanceMm)
    {
        ArgumentNullException.ThrowIfNull(program);

        var plan = new List<int>();
        Scan(program.Sequences, referenceDistanceMm, indexOffset: 0, Point2.Origin, AlreadyExceeded, plan);
        return plan;
    }

    /// <summary>
    /// Isto, za cijeli lim — indeksi su GLOBALNI kroz sve operacije, usklađeni s numeracijom koju
    /// emitter koristi (<c>startIndex + i</c>).
    ///
    /// <para>Ne duplicira akumulaciju: koristi isti <see cref="Scan"/>, samo mu prenosi stanje (poziciju
    /// baklje i brojač) iz operacije u operaciju. Time je „koliko je puta potrošio jedan
    /// <see cref="ToolpathProgram"/>" definirano na JEDNOM mjestu.</para>
    /// </summary>
    public static IReadOnlyList<int> PlanReferences(SheetProgram sheet, double referenceDistanceMm)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var plan = new List<int>();
        var position = Point2.Origin;
        var accumulated = AlreadyExceeded;
        var offset = 0;

        foreach (var operation in sheet.Operations)
        {
            var sequences = operation.Toolpath.Sequences;
            (position, accumulated) = Scan(sequences, referenceDistanceMm, offset, position, accumulated, plan);
            offset += sequences.Count;
        }

        return plan;
    }

    /// <summary>
    /// JEDINA semantika potrošnje puta. Vraća stanje nakon zadnje sekvence, pa ga pozivatelj za lim
    /// može prenijeti u sljedeću operaciju.
    /// </summary>
    /// <param name="indexOffset">Koliko je sekvenci već bilo prije ovih — pretvara lokalni u globalni indeks.</param>
    /// <param name="position">Gdje baklja stoji na ulazu (kraj prethodnog reza; na početku nul-točka).</param>
    /// <param name="accumulated">Prijeđeni put od zadnje reference.</param>
    private static (Point2 Position, double Accumulated) Scan(
        IReadOnlyList<CutSequence> sequences,
        double referenceDistanceMm,
        int indexOffset,
        Point2 position,
        double accumulated,
        List<int> plan)
    {
        // Negativan prag nije stanje modela nego neispravan unos; tumači se kao 0 (svaki probod), jer je
        // to sigurniji od dva moguća tumačenja — referencira se češće, ne rjeđe.
        var threshold = Math.Max(referenceDistanceMm, 0.0);

        for (var i = 0; i < sequences.Count; i++)
        {
            var sequence = sequences[i];

            // Hod do proboda. Isti lanac koji emitter stvarno emitira.
            accumulated += position.DistanceTo(sequence.PiercePoint);

            // Odluka se donosi PRIJE sekvence — u trenutku kad bi baklja probila lim.
            if (accumulated >= threshold)
            {
                plan.Add(indexOffset + i);
                accumulated = 0.0;
            }

            // Rez troši put jednako kao brzi hod; lukovi ulaze punom duljinom.
            accumulated += sequence.CutLength;
            position = sequence.EndPoint;
        }

        return (position, accumulated);
    }
}
