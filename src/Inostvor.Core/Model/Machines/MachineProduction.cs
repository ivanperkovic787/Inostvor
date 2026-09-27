namespace Inostvor.Core.Model.Machines;

/// <summary>
/// PROIZVODNA EKVIVALENCIJA dvaju snapshota stroja (N4).
///
/// ZAŠTO NE `==` NA ZAPISU: <see cref="MachineProfile"/> je `record`, ali njegova ugrađena jednakost je
/// NEUPOTREBLJIVA za ovu svrhu — <see cref="MachineProfile.Capabilities"/> i <see cref="MachineProfile.Extra"/>
/// su sučelja (<c>IReadOnlyList</c>/<c>IReadOnlyDictionary</c>), pa se uspoređuju REFERENCOM: dva sadržajno
/// identična profila učitana iz dva različita mjesta bila bi „različita". Isto vrijedi za
/// <see cref="MachineProfile.DefaultTechnology"/>, koji i sam nosi kolekciju pravila.
///
/// ZAŠTO NE NOVA `Equals` SEMANTIKA NA TIPU: promjena jednakosti zapisa promijenila bi ponašanje svugdje
/// gdje se profil uspoređuje ili sprema u skup — a ovdje treba UŽI pojam od jednakosti.
///
/// ŠTO ULAZI U KLJUČ: samo ono što stvarno utječe na ispis G-koda. Mjereno u <c>Inostvor.Post</c> — jedina
/// polja profila koja postprocesor čita su:
/// <list type="bullet">
///   <item><c>PostProcessorId</c> — bira dodatak (prije nego postprocesor uopće nastane),</item>
///   <item><c>SafeZ</c> — `G0 Z` na tri mjesta u <c>GCodePostBase</c>,</item>
///   <item><c>ProbeMacro</c> — linija probe prije probijanja (base + EC300),</item>
///   <item><c>Name</c> — token `{MACHINE}` u zaglavlju programa,</item>
///   <item><c>ReferenceDistanceMm</c> — koliko se puta sonda emitira (ADR-046 §5.4).</item>
/// </list>
/// Sve ostalo (<c>Capabilities</c>, <c>Process</c>, <c>DefaultTechnology</c>, <c>TableWidth/Height</c>,
/// <c>Manufacturer</c>, <c>Extra</c>) postprocesor NE čita: <c>MachineProfile.Has(...)</c> u cijelom izvoru
/// nema nijedno pozivno mjesto, a tehnologija dolazi po operaciji iz dijela (ADR-034).
///
/// <c>Name</c> ulazi iako završava samo u komentaru zaglavlja: ako dva snapshota istog Id-a nose različito ime,
/// biblioteka je uređena između dviju klasifikacija — a to je isti drift koji tiho razilazi i <c>SafeZ</c>.
/// </summary>
public static class MachineProduction
{
    /// <summary>Jesu li dva snapshota stroja proizvodno ISTI (vidi opis tipa za popis polja).</summary>
    public static bool AreEquivalent(MachineProfile? a, MachineProfile? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        // SafeZ se uspoređuje TOČNO, bez tolerancije: obje vrijednosti su kopije iste izvorne brojke, pa je
        // svaka razlika stvaran drift biblioteke, a ne numerički šum.
        return a.Id == b.Id
            && a.SafeZ.Equals(b.SafeZ)
            && a.ReferenceDistanceMm.Equals(b.ReferenceDistanceMm)
            && string.Equals(a.PostProcessorId, b.PostProcessorId, StringComparison.Ordinal)
            && string.Equals(a.ProbeMacro, b.ProbeMacro, StringComparison.Ordinal)
            && string.Equals(a.Name, b.Name, StringComparison.Ordinal);
    }
}
