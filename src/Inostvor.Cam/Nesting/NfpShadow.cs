using System.Diagnostics;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Nesting;

/// <summary>
/// NFP konvolucijom je ZADANI put (povrat na Clipper kad vrati null ili praćenje ne uspije); <c>INOSTVOR_NFP_CONV=0</c> bira samo Clipper.
/// Dijagnostika iza env varijabli, zadano isključena:
/// <c>INOSTVOR_NFP_SHADOW=1</c> uz svaki Clipperov par računa i konvoluciju i mjeri vrijeme/alokacije/geometrijsku razliku (rezultat se NE koristi).
/// </summary>
internal static class NfpShadow
{
    /// <summary>Najveća dopuštena površina simetrične razlike [mm²] za „geometrijski jednako" (rešetka 1 µm).</summary>
    private const double MismatchMm2 = 0.01;

    /// <summary>Relativni prag: razlika ispod 1e-5 površine NFP-a je šum rešetke/mikro-listića Clipperove blok-unije.</summary>
    private const double MismatchRelative = 1e-5;

    internal static bool Enabled { get; } = Environment.GetEnvironmentVariable("INOSTVOR_NFP_SHADOW") == "1";

    /// <summary>
    /// ZADANO UKLJUČENO: NFP računa konvolucija + vlastito praćenje obrisa (povrat na Clipper kad vrati null ili praćenje ne uspije).
    /// <c>INOSTVOR_NFP_CONV=0</c> ručno bira isključivo Clipperov put.
    /// </summary>
    internal static bool UseConvolution => ConvolutionOverride ?? ConvolutionFromEnvironment;

    private static readonly bool ConvolutionFromEnvironment = ParseConvolution(Environment.GetEnvironmentVariable("INOSTVOR_NFP_CONV"));

    /// <summary>Vrijednost <c>INOSTVOR_NFP_CONV</c>: samo točno „0" isključuje konvoluciju; nepostavljeno (null) i sve ostalo = uključeno.</summary>
    internal static bool ParseConvolution(string? value) => value != "0";

    private static int _convolutionAccepted;
    private static int _convolutionFallbacks;

    /// <summary>Koliko je parova (od pokretanja procesa) riješila konvolucija — mjerni podatak i oslonac testova, ne ugovor.</summary>
    internal static int ConvolutionAccepted => Volatile.Read(ref _convolutionAccepted);

    /// <summary>Koliko je parova konvolucija vratila Clipperu (null) — mjerni podatak i oslonac testova, ne ugovor.</summary>
    internal static int ConvolutionFallbacks => Volatile.Read(ref _convolutionFallbacks);

    internal static void CountConvolution(bool accepted)
    {
        if (accepted)
        {
            Interlocked.Increment(ref _convolutionAccepted);
        }
        else
        {
            Interlocked.Increment(ref _convolutionFallbacks);
        }
    }

    /// <summary>SAMO ZA TESTOVE: konvolucija se ponaša kao da je vratila null (prisiljava povrat na Clipper). Globalno stanje — kao <see cref="ConvolutionOverride"/>.</summary>
    internal static bool SimulateConvolutionFailure { get; set; }

    /// <summary>
    /// SAMO ZA TESTOVE (usporedba cijelog rasporeda, <c>NfpLayoutEquivalenceTests</c>): prisilno uključuje/isključuje konvoluciju neovisno o env varijabli;
    /// <c>null</c> = prema <c>INOSTVOR_NFP_CONV</c>. Globalno stanje — testovi koji ga mijenjaju moraju raditi sami (kolekcija bez paralelizma).
    /// </summary>
    internal static bool? ConvolutionOverride { get; set; }

    /// <summary><c>INOSTVOR_NFP_PROFILE=1</c> — mjerenje faza NFP-a i obrnutih parova. Zadano isključeno.</summary>
    internal static bool Profile { get; } = Environment.GetEnvironmentVariable("INOSTVOR_NFP_PROFILE") == "1";

    /// <summary>
    /// <c>INOSTVOR_NFP_VERIFY=1</c> (uz <c>INOSTVOR_NFP_CONV=1</c>) — samo PROVJERA: praćenje obrisa se računa i uspoređuje s Clipper.Union (simetrična
    /// razlika, broj vrhova), a u rasporedu se koristi Clipperov rezultat. Zadano isključeno.
    /// </summary>
    internal static bool Verify { get; } = Environment.GetEnvironmentVariable("INOSTVOR_NFP_VERIFY") == "1";

    internal static void Compare(
        NestingPolygon stationary, NestingPolygon moving, IReadOnlyList<Point2> reference, long clipperTicks, long clipperAlloc)
    {
        var a0 = GC.GetAllocatedBytesForCurrentThread();
        var t0 = Stopwatch.GetTimestamp();
        var conv = ClipperAdapter.MinkowskiDiffConvolutionOuter(moving.Outline, stationary.Outline, out var segments);
        var convTicks = Stopwatch.GetTimestamp() - t0;
        var convAlloc = GC.GetAllocatedBytesForCurrentThread() - a0;
        var convDiff = conv is null ? 0.0 : ClipperAdapter.SymmetricDifferenceAreaMm2(conv, reference);

        var limit = Math.Max(MismatchMm2, MismatchRelative * ClipperAdapter.RingAreaMm2(reference));
        NfpArrangeStats.AddShadow(new NfpShadowSample(
            clipperTicks, clipperAlloc, convTicks, convAlloc, conv is not null, convDiff > limit, convDiff, segments));
    }
}
