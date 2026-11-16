using System.Diagnostics;
using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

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
            _rotEquivalent = 0;
            _rotEq.Clear();
            _pairSet.Clear();
            _stationaryKeys.Clear();
            _movingKeys.Clear();
            _geometries.Clear();
            _rotations.Clear();
            _pairTicks = 0;
            _pairInputVertices = 0;
            _pairMaxTicks = 0;
            _shN = _shClipTicks = _shClipAlloc = 0;
            _shConvTicks = _shConvAlloc = _shConvOk = _shConvBad = _shConvSeg = 0;
            _shConvMax = 0;
            _tValjan = _tRejIfp = _tRejNfp = _tNfpTests = _tPip = _tBlizu = _tSame = _tRaw = _tDedup = _tBands = _tSrcV = _tSrcR = _tSrcP = 0;
            AllEvals.Clear();
            _tSegPairs = _tPairsTested = _tkV = _tkI = _tkP = _tkD = 0;
            _bN = _bPairs = _bWall = _bSum = _bCrit = _bIdeal = 0;
            _cvN = _cvScale = _cvCycles = _cvBuild = _cvUnion = _cvOuter = _cvIn = _cvSeg = _cvOut = 0;
            _rfN = _rfTicks = 0;
            Array.Clear(BatchHist);
        }
    }

    private static string DescribeProfile()
    {
        lock (Gate)
        {
            if (!ProfileEnabled || AllEvals.Count == 0)
            {
                return string.Empty;
            }

            var evals = AllEvals.OrderByDescending(e => e.GenTicks + e.CheckTicks).ToList();
            var totalTicks = (double)evals.Sum(e => e.GenTicks + e.CheckTicks);
            var top10 = Math.Max(1, evals.Count / 10);
            var topShare = evals.Take(top10).Sum(e => e.GenTicks + e.CheckTicks) / Math.Max(1.0, totalTicks);
            var median = evals[evals.Count / 2];
            var slowest = string.Join("; ", evals.Take(5).Select(e => string.Create(
                CultureInfo.InvariantCulture,
                $"{Ms(e.GenTicks):0}+{Ms(e.CheckTicks):0} ms (kand. {e.Candidates}, prov. {e.Checked}, NFP {e.Nfps}, traka {e.Bands})")));
            double v = Math.Max(1, _tValjan);
            return string.Create(
                CultureInfo.InvariantCulture,
                $" [Kandidati] pretraga {evals.Count}: generiranje {Ms(evals.Sum(e => e.GenTicks)):0} ms, provjera {Ms(evals.Sum(e => e.CheckTicks)):0} ms; "
                + $"medijan {Ms(median.GenTicks + median.CheckTicks):0} ms, najsporijih 10 % = {topShare * 100:0} % vremena; najsporije (gen+prov): {slowest}. "
                + $"Izvori sirovih kandidata: rub IFP {_tSrcR}, vrhovi NFP {_tSrcV}, presjeci {_tSrcP}; sirovih {_tRaw} → nakon dedup {_tDedup} ({(1 - (_tDedup / (double)Math.Max(1, _tRaw))) * 100:0.0} % duplikata); traka {_tBands}. "
                + $"Generiranje po dijelovima: vrhovi NFP {Ms(_tkV):0} ms, NFP×rub IFP {Ms(_tkI):0} ms, NFP×NFP {Ms(_tkP):0} ms, dedup+sort {Ms(_tkD):0} ms; "
                + $"parova NFP-ova obrađeno {_tPairsTested}, parova bridova testirano {_tSegPairs}. "
                + $"Paralelizam NFP-a ({Environment.ProcessorCount} jezgri): serija {_bN}, parova {_bPairs} (prosj. {_bPairs / (double)Math.Max(1, _bN):0.0} po seriji; veličine 1: {BatchHist[0]}, 2–3: {BatchHist[1]}, 4–7: {BatchHist[2]}, 8–15: {BatchHist[3]}, 16+: {BatchHist[4]}); "
                + $"zid {Ms(_bWall):0} ms, CPU {Ms(_bSum):0} ms (×{_bSum / (double)Math.Max(1, _bWall):0.0}), zbroj najduljih parova {Ms(_bCrit):0} ms, idealno uz sve jezgre {Ms(_bIdeal):0} ms. "
                + $"Provjere {_tValjan}: odbijeno izvan IFP {_tRejIfp}, odbijeno NFP-om {_tRejNfp} ({_tRejNfp / v * 100:0.0} %), valjanih {_tValjan - _tRejIfp - _tRejNfp}; "
                + $"NFP testova {_tNfpTests} (prosj. {_tNfpTests / v:0.0} po provjeri), PIP poziva {_tPip}, ε-rub poziva {_tBlizu}; "
                + $"isti blokator kao prethodni odbijeni kandidat: {_tSame} ({_tSame / (double)Math.Max(1, _tRejNfp) * 100:0.0} % odbijenih).");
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

    private static int _rotEquivalent;

    private static readonly HashSet<(NestingGeometryFingerprint, NestingGeometryFingerprint, MirrorMode, MirrorMode, double)> _rotEq = [];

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

            // Analiza: NFP(A@r1, B@r2) = R(r1)·NFP(A@0, B@(r2−r1)) — koliko izravnih parova ima istu (oblik, oblik, relativni kut) kao već izračunati.
            var rel = ((moving.RotationDegrees - stationary.RotationDegrees) % 360.0 + 360.0) % 360.0;
            if (!_rotEq.Add((stationary.Geometry, moving.Geometry, stationary.Mirror, moving.Mirror, Math.Round(rel, 3))))
            {
                _rotEquivalent++;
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

    private static long _cvN, _cvScale, _cvCycles, _cvBuild, _cvUnion, _cvOuter, _cvIn, _cvSeg, _cvOut;
    private static long _rfN, _rfTicks;

    /// <summary>Dijagnostika (<c>INOSTVOR_NFP_PROFILE=1</c>): faze jednog konvolucijskog NFP-a.</summary>
    public static void AddConvPhases(
        long scaleTicks, long cyclesTicks, long buildTicks, long unionTicks, long outerTicks, int inputVertices, int segments, int outputVertices)
    {
        lock (Gate)
        {
            _cvN++;
            _cvScale += scaleTicks;
            _cvCycles += cyclesTicks;
            _cvBuild += buildTicks;
            _cvUnion += unionTicks;
            _cvOuter += outerTicks;
            _cvIn += inputVertices;
            _cvSeg += segments;
            _cvOut += outputVertices;
        }
    }

    /// <summary>NFP par dobiven točkastom refleksijom već izračunatog obrnutog para (bez izračuna).</summary>
    public static void AddReflected(long ticks)
    {
        lock (Gate)
        {
            _rfN++;
            _rfTicks += ticks;
        }
    }

    private static string DescribeConv()
    {
        lock (Gate)
        {
            if (_cvN == 0)
            {
                return string.Empty;
            }

            double n = _cvN;
            return string.Create(
                CultureInfo.InvariantCulture,
                $" [Konvolucija] parova {_cvN}: priprema {Ms(_cvScale):0} ms, lanac {Ms(_cvCycles):0} ms, gradnja Paths64 {Ms(_cvBuild):0} ms, Clipper.Union {Ms(_cvUnion):0} ms, vanjski prsten {Ms(_cvOuter):0} ms; "
                + $"prosj. po paru {(Ms(_cvScale + _cvCycles + _cvBuild + _cvUnion + _cvOuter)) / n:0.00} ms; prosj. vrhova ulaz {_cvIn / n:0}, segmenata lanca {_cvSeg / n:0}, vrhova izlaz {_cvOut / n:0}.");
        }
    }

    private static long _shN, _shClipTicks, _shClipAlloc;
    private static long _shConvTicks, _shConvAlloc, _shConvOk, _shConvBad, _shConvSeg;
    private static double _shConvMax;

    /// <summary>Dijagnostika (<c>INOSTVOR_NFP_SHADOW=1</c>): zabilježi usporedbu Clipper / konvolucija za isti par.</summary>
    public static void AddShadow(NfpShadowSample s)
    {
        lock (Gate)
        {
            _shN++;
            _shClipTicks += s.ClipperTicks;
            _shClipAlloc += s.ClipperAlloc;
            _shConvTicks += s.ConvTicks;
            _shConvAlloc += s.ConvAlloc;
            if (s.ConvOk)
            {
                _shConvOk++;
                _shConvSeg += s.ConvSegments;
                _shConvMax = Math.Max(_shConvMax, s.ConvDiffMm2);
            }

            if (s.ConvMismatch)
            {
                _shConvBad++;
            }
        }
    }

    private static string DescribeShadow()
    {
        lock (Gate)
        {
            if (_shN == 0)
            {
                return string.Empty;
            }

            double n = _shN;
            var clip = Ms(_shClipTicks);
            var conv = Ms(_shConvTicks);
            return string.Create(
                CultureInfo.InvariantCulture,
                $" [Shadow] parova {_shN}. Clipper {clip:0} ms, {_shClipAlloc / n / 1024:0} KB/par. "
                + $"Konvolucija {conv:0} ms (×{clip / Math.Max(conv, 1e-9):0.0}), {_shConvAlloc / n / 1024:0} KB/par, uspjelo {_shConvOk}/{_shN}, neslaganja {_shConvBad}, max razlika {_shConvMax:0.0000} mm², prosj. segmenata {(_shConvOk > 0 ? _shConvSeg / (double)_shConvOk : 0):0}.");
        }
    }

    /// <summary>Dijagnostika faze kandidata (<c>INOSTVOR_NFP_PROFILE=1</c>): samo brojači, ne utječe na rezultat.</summary>
    internal static bool ProfileEnabled { get; } = Environment.GetEnvironmentVariable("INOSTVOR_NFP_PROFILE") == "1";

    internal readonly record struct EvalRecord(long GenTicks, long CheckTicks, long Candidates, long Checked, int Nfps, int Bands, long Raw);

    internal long ProfValjan;
    internal long ProfRejIfp;
    internal long ProfRejNfp;
    internal long ProfNfpTests;
    internal long ProfPip;
    internal long ProfBlizu;
    internal long ProfSameBlocker;
    internal long ProfRaw;
    internal long ProfDedup;
    internal long ProfBands;
    internal long ProfSrcVertices;
    internal long ProfSrcRub;
    internal long ProfSrcPairs;
    internal long ProfSegPairs;
    internal long ProfPairsTested;
    internal long ProfTicksVertices;
    internal long ProfTicksIfpEdges;
    internal long ProfTicksPairs;
    internal long ProfTicksDedup;
    private static long _tSegPairs, _tPairsTested, _tkV, _tkI, _tkP, _tkD;
    private static long _bN, _bPairs, _bWall, _bSum, _bCrit, _bIdeal;
    private static readonly long[] BatchHist = new long[5];

    /// <summary>Dijagnostika paralelizma (<c>INOSTVOR_NFP_PROFILE=1</c>): jedna serija nedostajućih NFP parova.</summary>
    internal static void AddBatch(int count, long wallTicks, long sumTicks, long maxTicks, int cores)
    {
        lock (Gate)
        {
            _bN++;
            _bPairs += count;
            _bWall += wallTicks;
            _bSum += sumTicks;
            _bCrit += maxTicks;
            _bIdeal += Math.Max(maxTicks, sumTicks / Math.Max(1, cores));
            BatchHist[count == 1 ? 0 : count <= 3 ? 1 : count <= 7 ? 2 : count <= 15 ? 3 : 4]++;
        }
    }
    internal int ProfLastBlocker = -1;
    internal List<EvalRecord> ProfEvals { get; } = [];

    private static readonly List<EvalRecord> AllEvals = [];
    private static long _tValjan, _tRejIfp, _tRejNfp, _tNfpTests, _tPip, _tBlizu, _tSame, _tRaw, _tDedup, _tBands, _tSrcV, _tSrcR, _tSrcP;

    internal static void Add(NfpArrangeStats s)
    {
        lock (Gate)
        {
            _tValjan += s.ProfValjan;
            _tRejIfp += s.ProfRejIfp;
            _tRejNfp += s.ProfRejNfp;
            _tNfpTests += s.ProfNfpTests;
            _tPip += s.ProfPip;
            _tBlizu += s.ProfBlizu;
            _tSame += s.ProfSameBlocker;
            _tRaw += s.ProfRaw;
            _tDedup += s.ProfDedup;
            _tBands += s.ProfBands;
            _tSrcV += s.ProfSrcVertices;
            _tSrcR += s.ProfSrcRub;
            _tSrcP += s.ProfSrcPairs;
            AllEvals.AddRange(s.ProfEvals);
            _tSegPairs += s.ProfSegPairs;
            _tPairsTested += s.ProfPairsTested;
            _tkV += s.ProfTicksVertices;
            _tkI += s.ProfTicksIfpEdges;
            _tkP += s.ProfTicksPairs;
            _tkD += s.ProfTicksDedup;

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
        long reflectedN;
        long reflectedTicks;
        int reflectable;
        int rotEquivalent;
        int stationaryVariants;
        int movingVariants;
        int geometries;
        int rotations;
        lock (Gate)
        {
            reflectable = _reflectable;
            rotEquivalent = _rotEquivalent;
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
            reflectedN = _rfN;
            reflectedTicks = _rfTicks;
        }

        var perPair = pairs > 0 ? Ms(pairTicks) / pairs : 0.0;
        var inVerts = pairs > 0 ? pairVertices / (double)pairs : 0.0;

        var avgVertices = Nfps > 0 ? Vertices / (double)Nfps : 0.0;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"[Mjerenje] NFP pretraga: {Searches}, ukupno {Ms(TotalTicks):0} ms = NFP parovi {Ms(NfpTicks):0} + kandidati {Ms(GenerateTicks):0} + provjera {Ms(CheckTicks):0}. "
            + $"Izračunato parova: {pairs} (CPU {Ms(pairTicks):0} ms, prosj. {perPair:0.0} ms, najdulji {Ms(pairMax):0} ms, prosj. ulaznih vrhova {inVerts:0}); reflektiranih (bez izračuna) {reflectedN} ({Ms(reflectedTicks):0} ms), izravnih {pairs}. "
            + $"Analiza parova: različitih oblika {geometries}, kutova {rotations}, varijanti nepomičnih {stationaryVariants} / pomičnih {movingVariants}, parova s već izračunatim obrnutim parom {reflectable}, izravnih parova s istim (oblik, oblik, relativni kut) kao već izračunat {rotEquivalent}. "
            + $"Premještanje u rupe: {rounds} krugova, {Ms(relocateTicks):0} ms. "
            + $"Komad×kut: {Evaluations}; NFP-ova {Nfps}, prosj. vrhova {avgVertices:0}; kandidata {Candidates}, provjereno {Checked}.")
            + DescribeShadow() + DescribeConv() + DescribeProfile();
    }
}

/// <summary>Dijagnostika: jedan usporedni uzorak (isti NFP par izračunat Clipperom i konvolucijom).</summary>
public sealed class NfpShadowSample(
    long clipperTicks, long clipperAlloc,
    long convTicks, long convAlloc, bool convOk, bool convMismatch, double convDiffMm2, int convSegments)
{
    public long ClipperTicks { get; } = clipperTicks;

    public long ClipperAlloc { get; } = clipperAlloc;

    public long ConvTicks { get; } = convTicks;

    public long ConvAlloc { get; } = convAlloc;

    public bool ConvOk { get; } = convOk;

    public bool ConvMismatch { get; } = convMismatch;

    public double ConvDiffMm2 { get; } = convDiffMm2;

    public int ConvSegments { get; } = convSegments;
}
