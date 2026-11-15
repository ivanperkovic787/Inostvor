using System.Diagnostics;
using System.Globalization;
using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>
/// Dijagnostika NFP pretraga jedne operacije (Popuni): gdje odlazi vrijeme. Samo mjerenje — ne mijenja rezultat. Zbroj svih pretraga od
/// zadnjeg <see cref="Reset"/> dostupan je u <see cref="Total"/> (pišu pozadinske dretve, čita UI nakon završetka).
/// </summary>
public sealed class NfpArrangeStats
{
    private static readonly object Gate = new();

    private static NfpArrangeStats _total = new();

    private static long _relocateTicks;

    private static int _relocateRounds;

    internal NfpArrangeStats()
    {
    }

    /// <summary>Zbroj svih pretraga od zadnjeg <see cref="Reset"/>.</summary>
    public static NfpArrangeStats Total
    {
        get
        {
            lock (Gate)
            {
                return _total;
            }
        }
    }

    /// <summary>Počinje novo mjerenje (zove se na početku operacije).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _total = new NfpArrangeStats();
            _relocateTicks = 0;
            _relocateRounds = 0;
            _pairs = 0;
            _reflectable = 0;
            _pairSet.Clear();
            _stationaryKeys.Clear();
            _movingKeys.Clear();
            _geometries.Clear();
            _rotations.Clear();
            _pairTicks = 0;
            _pairInputVertices = 0;
            _pairMaxTicks = 0;
        }
    }

    /// <summary>Zabilježi jedan krug „premjesti u rupe" (trajanje <see cref="PartInHoleFiller"/>.Relocate).</summary>
    public static void AddRelocate(long ticks)
    {
        lock (Gate)
        {
            _relocateTicks += ticks;
            _relocateRounds++;
        }
    }

    private static int _pairs;

    private static int _reflectable;

    private static readonly HashSet<(NestingGeometryKey, NestingGeometryKey)> _pairSet = [];

    private static readonly HashSet<NestingGeometryKey> _stationaryKeys = [];

    private static readonly HashSet<NestingGeometryKey> _movingKeys = [];

    private static readonly HashSet<NestingGeometryFingerprint> _geometries = [];

    private static readonly HashSet<double> _rotations = [];

    private static long _pairTicks;

    private static long _pairInputVertices;

    private static long _pairMaxTicks;

    /// <summary>Zabilježi jedan stvarno izračunat NFP par (keš promašaj): trajanje i ukupan broj vrhova oba obrisa.</summary>
    public static void AddPair(long ticks, int inputVertices, NestingGeometryKey stationary, NestingGeometryKey moving)
    {
        lock (Gate)
        {
            // Analiza broja parova: koliko je parova čiji je OBRNUTI par (moving, stationary) već izračunat (točna refleksija
            // NFP(B,A) = −NFP(A,B)), te koliko je različitih varijanti u ulozi nepomičnog / pomičnog.
            if (_pairSet.Contains((moving, stationary)))
            {
                _reflectable++;
            }

            _pairSet.Add((stationary, moving));
            _stationaryKeys.Add(stationary);
            _movingKeys.Add(moving);
            _geometries.Add(stationary.Geometry);
            _geometries.Add(moving.Geometry);
            _rotations.Add(moving.RotationDegrees);
            _pairs++;
            _pairTicks += ticks;
            _pairInputVertices += inputVertices;
            if (ticks > _pairMaxTicks)
            {
                _pairMaxTicks = ticks;
            }
        }
    }

    internal static void Add(NfpArrangeStats s)
    {
        lock (Gate)
        {
            _total.Searches++;
            _total.TotalTicks += s.TotalTicks;
            _total.NfpTicks += s.NfpTicks;
            _total.GenerateTicks += s.GenerateTicks;
            _total.CheckTicks += s.CheckTicks;
            _total.Evaluations += s.Evaluations;
            _total.Nfps += s.Nfps;
            _total.Vertices += s.Vertices;
            _total.Candidates += s.Candidates;
            _total.Checked += s.Checked;
        }
    }

    /// <summary>Broj NFP pretraga (jedan lim = 1, a s „komad u rupi" do 4).</summary>
    internal int Searches { get; set; }

    internal long TotalTicks { get; set; }

    /// <summary>Dohvat/izračun NFP-ova parova (uključuje paralelni izračun nedostajućih).</summary>
    internal long NfpTicks { get; set; }

    /// <summary>Generiranje kandidata (vrhovi NFP-ova + presjeci NFP × NFP i NFP × rub).</summary>
    internal long GenerateTicks { get; set; }

    /// <summary>Provjera valjanosti kandidata redom (Y, X) do prvog valjanog.</summary>
    internal long CheckTicks { get; set; }

    /// <summary>Broj (komad × kut) pretraga.</summary>
    internal int Evaluations { get; set; }

    internal long Nfps { get; set; }

    internal long Vertices { get; set; }

    internal long Candidates { get; set; }

    internal long Checked { get; set; }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>Jedan red za statusnu traku.</summary>
    public string Describe()
    {
        long relocateTicks;
        int rounds;
        int pairs;
        long pairTicks;
        long pairVertices;
        long pairMax;
        int reflectable;
        int stationaryVariants;
        int movingVariants;
        int geometries;
        int rotations;
        lock (Gate)
        {
            reflectable = _reflectable;
            stationaryVariants = _stationaryKeys.Count;
            movingVariants = _movingKeys.Count;
            geometries = _geometries.Count;
            rotations = _rotations.Count;
            relocateTicks = _relocateTicks;
            rounds = _relocateRounds;
            pairs = _pairs;
            pairTicks = _pairTicks;
            pairVertices = _pairInputVertices;
            pairMax = _pairMaxTicks;
        }

        var perPair = pairs > 0 ? Ms(pairTicks) / pairs : 0.0;
        var inVerts = pairs > 0 ? pairVertices / (double)pairs : 0.0;

        var avgVertices = Nfps > 0 ? Vertices / (double)Nfps : 0.0;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"[Mjerenje] NFP pretraga: {Searches}, ukupno {Ms(TotalTicks):0} ms = NFP parovi {Ms(NfpTicks):0} + kandidati {Ms(GenerateTicks):0} + provjera {Ms(CheckTicks):0}. "
            + $"Izračunato parova: {pairs} (CPU {Ms(pairTicks):0} ms, prosj. {perPair:0.0} ms, najdulji {Ms(pairMax):0} ms, prosj. ulaznih vrhova {inVerts:0}). "
            + $"Analiza parova: različitih oblika {geometries}, kutova {rotations}, varijanti nepomičnih {stationaryVariants} / pomičnih {movingVariants}, parova s već izračunatim obrnutim parom {reflectable}. "
            + $"Premještanje u rupe: {rounds} krugova, {Ms(relocateTicks):0} ms. "
            + $"Komad×kut: {Evaluations}; NFP-ova {Nfps}, prosj. vrhova {avgVertices:0}; kandidata {Candidates}, provjereno {Checked}.");
    }
}
