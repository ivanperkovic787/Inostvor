using System;
using System.Linq;
using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-043 B-1: na GLATKOJ konturi (krug) lead-out mora biti TANGENCIJALNI NASTAVAK rotacijskog smisla reza —
/// baklja izlazi „naprijed", a ne ≈180° natrag. Zrcalna („V") četvrtina ostaje pravilo SAMO za kutni proboj (#122).
/// Geometrija kandidata se ne dira; testira se ODLUKA (LeadOutDecision + DefaultLeadPolicy) i njezin učinak.
/// </summary>
public sealed class LeadOutContinuationTests
{
    private const double Feed = 1000.0;

    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy(), new NearestNeighborCutOrderStrategy()]));

    private static TechnologySettings Tech => TechnologySettings.Default with
    {
        FeedRate = Feed,
        KerfWidth = 1.0,
        LeadInStyle = LeadStyle.Arc,
        LeadOutStyle = LeadStyle.Arc,
        LeadInLength = 3.0,
        LeadOutLength = 3.0,
    };

    // Smjer na KRAJU segmenta (numerički, bez oslanjanja na tip geometrije).
    private static Vector2 EndDirection(ISegment segment)
        => (segment.EndPoint - segment.PointAt(0.999)).Normalized();

    // Smjer na POČETKU segmenta.
    private static Vector2 StartDirection(ISegment segment)
        => (segment.PointAt(0.001) - segment.StartPoint).Normalized();

    // ---- Policy: čista odluka ----

    private static readonly DefaultLeadPolicy Policy = new();

    [Fact]
    public void GlatkaKontura_NastavakPobjedjujeZrcalni_CakIUzLosijiScore()
    {
        var continuation = new LeadOutDecision(IsTangentContinuation: true, IsCornerPierce: false, DistFromLeadIn: 0.1, GeometricScore: 0.0);
        var mirrored = new LeadOutDecision(IsTangentContinuation: false, IsCornerPierce: false, DistFromLeadIn: 99.0, GeometricScore: 99.0);

        Policy.LeadOutIsBetter(continuation, mirrored).ShouldBeTrue();   // nastavak preuzima
        Policy.LeadOutIsBetter(mirrored, continuation).ShouldBeFalse();  // zrcalni ne otima primat
    }

    [Fact]
    public void GlatkaKontura_MedjuNastavcima_OdlucujeScore()
    {
        var better = new LeadOutDecision(true, false, 1.0, 5.0);
        var worse = new LeadOutDecision(true, false, 9.0, 1.0);

        Policy.LeadOutIsBetter(better, worse).ShouldBeTrue();
        Policy.LeadOutIsBetter(worse, better).ShouldBeFalse();
    }

    [Fact]
    public void KutniProboj_ZadrzavaVPravilo_DaljeOdLeadIna()
    {
        // #122: na kutnom probodu i dalje pobjeđuje udaljeniji, bez obzira na kontinuitet.
        var far = new LeadOutDecision(IsTangentContinuation: false, IsCornerPierce: true, DistFromLeadIn: 10.0, GeometricScore: 0.0);
        var near = new LeadOutDecision(IsTangentContinuation: true, IsCornerPierce: true, DistFromLeadIn: 1.0, GeometricScore: 9.0);

        Policy.LeadOutIsBetter(far, near).ShouldBeTrue();
        Policy.LeadOutIsBetter(near, far).ShouldBeFalse();
    }

    // ---- Učinak kroz generator: krug ----

    [Fact]
    public void KruznaRupa_LeadOut_NastavljaUTangenti()
    {
        var program = Generator().Generate(Contours(("0", [FullCircle(50, 50, 10)])), Tech);
        var moves = program.Sequences.SelectMany(s => s.Moves).ToArray();

        var lastCut = moves.Last(m => m.Kind == MoveKind.Cut);
        var leadOut = moves.Single(m => m.Kind == MoveKind.LeadOut);

        var cutEnd = EndDirection(lastCut.Geometry);
        var outStart = StartDirection(leadOut.Geometry);

        // Prijelaz rez → lead-out mora biti G1-kontinuiran (nastavak), ne preokret.
        outStart.Dot(cutEnd).ShouldBeGreaterThan(0.9);
    }

    [Fact]
    public void KruznaRupa_LeadOut_NeIzlaziUnatrag()
    {
        var program = Generator().Generate(Contours(("0", [FullCircle(50, 50, 10)])), Tech);
        var moves = program.Sequences.SelectMany(s => s.Moves).ToArray();

        var lastCut = moves.Last(m => m.Kind == MoveKind.Cut);
        var leadOut = moves.Single(m => m.Kind == MoveKind.LeadOut);

        // Regresijski uvjet iz prijave: izlaz NE smije biti ≈180° u odnosu na smjer reza.
        EndDirection(leadOut.Geometry).Dot(EndDirection(lastCut.Geometry)).ShouldBeGreaterThan(-0.5);
    }

    [Fact]
    public void KruznaRupa_LeadOut_PostojiIPocinjeNaKrajuReza()
    {
        var program = Generator().Generate(Contours(("0", [FullCircle(50, 50, 10)])), Tech);
        var moves = program.Sequences.SelectMany(s => s.Moves).ToArray();

        var lastCut = moves.Last(m => m.Kind == MoveKind.Cut);
        var leadOut = moves.Single(m => m.Kind == MoveKind.LeadOut);

        leadOut.Geometry.StartPoint.AlmostEquals(lastCut.Geometry.EndPoint, 1e-6).ShouldBeTrue();
    }
}
