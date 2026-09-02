using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// ADR-043 B-1/B-2: na STVARNOJ geometriji (20 rupa) lead-out iz RUPE ne smije biti okret za ~180°.
/// B-1 je dao pravilo (tangencijalni nastavak ima prioritet), B-2 je dodao da se i POZICIJA proboda bira tako
/// da tangencijalni izlaz uopće stane — prije se birala samo po kvaliteti ULAZA, pa je znala završiti pri kraju
/// ravnog dijela, gdje odmah iza slijedi zavoj i izlaz više nema mjesta.
/// </summary>
public sealed class LeadOutOnHolesTests
{
    private const string Dxf = "100x100_20xHF.dxf";

    private static Vector2 StartDirection(ISegment segment)
        => (segment.PointAt(0.001) - segment.StartPoint).Normalized();

    private static Vector2 EndDirection(ISegment segment)
        => (segment.EndPoint - segment.PointAt(0.999)).Normalized();

    [Fact]
    public void RupeNemajuLeadOutUnatrag()
    {
        var chain = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), TechnologySettings.Default);
        var kinds = chain.Contours.ToDictionary(c => c.Id, c => c.Kind);

        var reversed = new List<int>();
        var checkedHoles = 0;

        foreach (var sequence in chain.Program.Sequences)
        {
            if (!kinds.TryGetValue(sequence.SourceContourId, out var kind) || kind != ContourKind.Hole)
            {
                continue;
            }

            var leadOuts = sequence.Moves.Where(m => m.Kind == MoveKind.LeadOut).ToArray();
            var cuts = sequence.Moves.Where(m => m.Kind == MoveKind.Cut).ToArray();
            if (leadOuts.Length == 0 || cuts.Length == 0)
            {
                continue; // bez izlaza (npr. uski utor, proboj na putanji) — izvan opsega ovog pravila
            }

            var leadOut = leadOuts[^1];
            var lastCut = cuts[^1];
            checkedHoles++;

            // Prijelaz rez → lead-out mora biti G1-kontinuiran; okret ≈180° je upravo prijavljeni defekt.
            if (StartDirection(leadOut.Geometry).Dot(EndDirection(lastCut.Geometry)) < 0.0)
            {
                reversed.Add(sequence.SourceContourId);
            }
        }

        checkedHoles.ShouldBeGreaterThan(0); // garda: test doista gleda rupe s lead-outom
        reversed.ShouldBeEmpty();
    }

    [Fact]
    public void RupeImajuLeadOut_GdjeGaGeometrijaDopusta()
    {
        // B-2 ne smije „riješiti" problem tako da lead-out jednostavno nestane na svim rupama.
        var chain = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), TechnologySettings.Default);
        var kinds = chain.Contours.ToDictionary(c => c.Id, c => c.Kind);

        var holesWithLeadOut = chain.Program.Sequences
            .Where(s => kinds.TryGetValue(s.SourceContourId, out var k) && k == ContourKind.Hole)
            .Count(s => s.Moves.Any(m => m.Kind == MoveKind.LeadOut));

        holesWithLeadOut.ShouldBeGreaterThan(0);
    }
}
