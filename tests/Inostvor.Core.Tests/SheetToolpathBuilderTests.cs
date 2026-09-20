using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N4b: stvarna putanja cijelog lima — od nul-točke lima, kroz sve komade, do zadnjeg reza.
///
/// JEZGRA: rapidi se NE konkateniraju iz operacija. Svaki dio nosi lanac koji kreće iz ishodišta TOG dijela;
/// nakon transformacije na lim ta točka je mjesto na kojem stroj nikad nije bio. Zato se lanac gradi iznova,
/// bez resetiranja na granici komada.
/// </summary>
public sealed class SheetToolpathBuilderTests
{
    private const double Feed = 60.0;        // 60 mm/min → 1 mm = 1 s, pa su trajanja čitljiva
    private const double RapidRate = 60.0;

    /// <summary>Sekvenca s probodom u <paramref name="pierce"/> i rezom do <paramref name="end"/>.</summary>
    private static CutSequence Seq(int id, Point2 pierce, Point2 end, double pierceTime = 0.6)
        => new(id, pierce, [new CutMove(new LineSeg(pierce, end), MoveKind.Cut, Feed)])
        {
            PierceTime = pierceTime,
        };

    /// <summary>
    /// Operacija jednog komada. <c>Rapids</c> su NAMJERNO besmisleni (svi iz lokalnog ishodišta) — tako svaki
    /// test odmah pokaže ako ih netko konkatenira umjesto da ulanča iznova.
    /// </summary>
    private static PlacementOperation Op(params CutSequence[] sequences)
        => new()
        {
            PlacementId = Guid.NewGuid(),
            Toolpath = new ToolpathProgram(
                sequences,
                [.. sequences.Select(s => new RapidMove(new Point2(0, 0), s.PiercePoint))],
                TechnologySettings.Default with { FeedRate = Feed, RapidRate = RapidRate },
                new ToolpathStatistics(0, 9999, 0, 9999, 0, sequences.Length)),
        };

    private static SheetProgram Sheet(params ISheetOperation[] operations)
        => new()
        {
            SheetId = Guid.NewGuid(),
            Operations = operations,
            Statistics = SheetToolpathBuilder.Aggregate(operations),
        };

    /// <summary>Dva komada: A na (100,0)→(200,0) i (300,0)→(400,0); B na (1000,0)→(1100,0).</summary>
    private static SheetProgram TwoParts()
        => Sheet(
            Op(Seq(1, new Point2(100, 0), new Point2(200, 0)),
               Seq(2, new Point2(300, 0), new Point2(400, 0))),
            Op(Seq(3, new Point2(1000, 0), new Point2(1100, 0))));

    [Fact]
    public void PrviRapid_KreceIzNulTockeLima()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Rapids[0].From.ShouldBe(new Point2(0, 0));
        path.Rapids[0].To.ShouldBe(new Point2(100, 0));
    }

    [Fact]
    public void SvakiRapid_SpajaKrajPrethodneSaSljedecimProbodom()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Rapids.Count.ShouldBe(path.Sequences.Count);
        for (var i = 0; i < path.Rapids.Count; i++)
        {
            path.Rapids[i].To.ShouldBe(path.Sequences[i].PiercePoint);
            path.Rapids[i].From.ShouldBe(i == 0 ? new Point2(0, 0) : path.Sequences[i - 1].EndPoint);
        }
    }

    /// <summary>
    /// GRANICA KOMADA NEMA POSEBAN SLUČAJ: prijelaz A→B je isti izraz kao prijelaz unutar A. Da se lokalni
    /// lanci konkateniraju, ovaj bi rapid kretao iz (0,0) dijela B umjesto s kraja zadnjeg reza dijela A.
    /// </summary>
    [Fact]
    public void PrijelazIzmeduKomada_KreceSKrajaPrethodnogReza()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Rapids[2].From.ShouldBe(new Point2(400, 0));   // kraj zadnjeg reza komada A
        path.Rapids[2].To.ShouldBe(new Point2(1000, 0));    // prvi probod komada B
    }

    [Fact]
    public void ZadnjaTocka_JeZadnjiRez_BezPovratkaNaNulTocku()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Sequences[^1].EndPoint.ShouldBe(new Point2(1100, 0));
        path.Rapids.Count.ShouldBe(path.Sequences.Count);   // nema dodatnog rapida natrag na (0,0)
    }

    /// <summary>
    /// Redoslijed je posljedica <c>Operations</c> (dakle N3), a ne prostornog sortiranja: obrnuta operacija
    /// obrće i lanac, iako su pozicije iste.
    /// </summary>
    [Fact]
    public void N3Redoslijed_MijenjaLanac()
    {
        var a = Op(Seq(1, new Point2(100, 0), new Point2(200, 0)));
        var b = Op(Seq(2, new Point2(1000, 0), new Point2(1100, 0)));

        var forward = SheetToolpathBuilder.Flatten(Sheet(a, b)).ShouldNotBeNull();
        var reversed = SheetToolpathBuilder.Flatten(Sheet(b, a)).ShouldNotBeNull();

        forward.Rapids[0].To.ShouldBe(new Point2(100, 0));
        reversed.Rapids[0].To.ShouldBe(new Point2(1000, 0));
        reversed.Rapids[1].From.ShouldBe(new Point2(1100, 0));   // kraj B, a ne (0,0)
    }

    /// <summary>
    /// Statistika brzog hoda dolazi iz STVARNOG lanca. Lokalni rapidi operacija namjerno tvrde 9999 mm svaki —
    /// da zbrajanje po operacijama odmah ispliva ako ga netko vrati.
    /// </summary>
    [Fact]
    public void StatistikaBrzogHoda_DolaziIzStvarnogLanca()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        // 0→100 (100) + 200→300 (100) + 400→1000 (600) = 800 mm
        path.Statistics.RapidLength.ShouldBe(800.0, 1e-9);
        path.Statistics.RapidTimeSeconds.ShouldBe(800.0, 1e-9);   // 60 mm/min → 1 mm = 1 s
    }

    /// <summary>Composer mora davati ISTU statistiku kao putanja — jedan algoritam, ne dva.</summary>
    [Fact]
    public void Composer_IPutanja_DajuIstuStatistiku()
    {
        var sheet = TwoParts();
        var path = SheetToolpathBuilder.Flatten(sheet).ShouldNotBeNull();

        sheet.Statistics.RapidLength.ShouldBe(path.Statistics.RapidLength);
        sheet.Statistics.RapidTimeSeconds.ShouldBe(path.Statistics.RapidTimeSeconds);
        sheet.Statistics.CutLength.ShouldBe(path.Statistics.CutLength);
        sheet.Statistics.PierceTimeSeconds.ShouldBe(path.Statistics.PierceTimeSeconds);
        sheet.Statistics.TotalTimeSeconds.ShouldBe(path.Statistics.TotalTimeSeconds);
    }

    /// <summary>
    /// T2 + N4b: pierce vrijeme je PO SEKVENCI i ostaje takvo nakon spljoštenja. Tehnologija programa
    /// (koja nakon spljoštenja dolazi iz prve operacije) na njega ne smije utjecati.
    /// </summary>
    [Fact]
    public void Spljostavanje_NeKoristiTehnologijuPrvogKomadaZaPierce()
    {
        var sheet = Sheet(
            Op(Seq(1, new Point2(100, 0), new Point2(200, 0), pierceTime: 0.5)),
            Op(Seq(2, new Point2(1000, 0), new Point2(1100, 0), pierceTime: 1.2)));

        var path = SheetToolpathBuilder.Flatten(sheet).ShouldNotBeNull();

        path.Sequences[0].PierceTime.ShouldBe(0.5);
        path.Sequences[1].PierceTime.ShouldBe(1.2);
        path.Statistics.PierceTimeSeconds.ShouldBe(1.7, 1e-9);   // zbroj, a ne 2 × tehnologija prvog
    }

    /// <summary>Lead-in i lead-out ostaju u sekvencama — spljoštenje ih ne dira.</summary>
    [Fact]
    public void LeadoviOstajuUSekvencama()
    {
        var pierce = new Point2(100, 0);
        var sequence = new CutSequence(1, pierce,
        [
            new CutMove(new LineSeg(pierce, new Point2(105, 0)), MoveKind.LeadIn, Feed),
            new CutMove(new LineSeg(new Point2(105, 0), new Point2(200, 0)), MoveKind.Cut, Feed),
            new CutMove(new LineSeg(new Point2(200, 0), new Point2(205, 0)), MoveKind.LeadOut, Feed),
        ]);

        var path = SheetToolpathBuilder.Flatten(Sheet(Op(sequence))).ShouldNotBeNull();

        var moves = path.Sequences.ShouldHaveSingleItem().Moves;
        moves[0].Kind.ShouldBe(MoveKind.LeadIn);
        moves[^1].Kind.ShouldBe(MoveKind.LeadOut);
        path.Sequences[0].EndPoint.ShouldBe(new Point2(205, 0));   // lanac kreće s kraja LEAD-OUTA
    }

    /// <summary>Single Part (jedan komad): lanac je identičan onome koji generator već proizvodi.</summary>
    [Fact]
    public void JedanKomad_LanacJeNepromijenjen()
    {
        var path = SheetToolpathBuilder.Flatten(Sheet(
            Op(Seq(1, new Point2(10, 0), new Point2(20, 0)),
               Seq(2, new Point2(30, 0), new Point2(40, 0))))).ShouldNotBeNull();

        // Uspoređuju se KRAJNJE TOČKE, ne cijeli zapis: `RapidMove` od N4c nosi i `Kind`, koji je predmet
        // zasebnog testa. Usporedba zapisa bi ovdje mjerila dvije stvari odjednom.
        path.Rapids[0].From.ShouldBe(new Point2(0, 0));
        path.Rapids[0].To.ShouldBe(new Point2(10, 0));
        path.Rapids[1].From.ShouldBe(new Point2(20, 0));
        path.Rapids[1].To.ShouldBe(new Point2(30, 0));
    }

    [Fact]
    public void LimBezOperacija_NemaPutanje()
        => SheetToolpathBuilder.Flatten(Sheet()).ShouldBeNull();

    // ---- N4c: tri vrste brzog hoda -------------------------------------------------------------------

    /// <summary>
    /// Vodeći hod, prijelaz unutar komada i prijelaz IZMEĐU komada su tri različite stvari za operatera —
    /// samo treću može skratiti mijenjanjem redoslijeda. Zato se razlikuju u modelu, a ne tek u boji.
    /// </summary>
    [Fact]
    public void TriVrsteBrzogHoda_OznaceneSuTocno()
    {
        // Komad A: dvije sekvence (jedan prijelaz UNUTAR). Komad B: jedna.
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Rapids[0].Kind.ShouldBe(RapidKind.Leading);        // (0,0) lima → prvi probod
        path.Rapids[1].Kind.ShouldBe(RapidKind.WithinPart);     // unutar komada A
        path.Rapids[2].Kind.ShouldBe(RapidKind.BetweenParts);   // A → B
    }

    /// <summary>Broj prijelaza među komadima = broj komada − 1. Prvi komad se doseže vodećim hodom.</summary>
    [Fact]
    public void BrojPrijelazaIzmeduKomada_JeBrojKomadaMinusJedan()
    {
        var sheet = Sheet(
            Op(Seq(1, new Point2(100, 0), new Point2(200, 0))),
            Op(Seq(2, new Point2(300, 0), new Point2(400, 0))),
            Op(Seq(3, new Point2(500, 0), new Point2(600, 0))),
            Op(Seq(4, new Point2(700, 0), new Point2(800, 0))));

        var path = SheetToolpathBuilder.Flatten(sheet).ShouldNotBeNull();

        path.Rapids.Count(r => r.Kind == RapidKind.BetweenParts).ShouldBe(3);
        path.Rapids.Count(r => r.Kind == RapidKind.Leading).ShouldBe(1);
    }

    /// <summary>Jedan komad na limu: nema nijednog prijelaza među komadima — kao u Single Partu.</summary>
    [Fact]
    public void JedanKomad_NemaPrijelazaIzmeduKomada()
    {
        var path = SheetToolpathBuilder.Flatten(Sheet(
            Op(Seq(1, new Point2(10, 0), new Point2(20, 0)),
               Seq(2, new Point2(30, 0), new Point2(40, 0))))).ShouldNotBeNull();

        path.Rapids.ShouldNotContain(r => r.Kind == RapidKind.BetweenParts);
        path.Rapids[0].Kind.ShouldBe(RapidKind.Leading);
        path.Rapids[1].Kind.ShouldBe(RapidKind.WithinPart);
    }

    /// <summary>Oznaka je SAMO prikaz — ne smije mijenjati ni geometriju ni statistiku.</summary>
    [Fact]
    public void OznakaVrste_NeMijenjaGeometrijuNiStatistiku()
    {
        var path = SheetToolpathBuilder.Flatten(TwoParts()).ShouldNotBeNull();

        path.Statistics.RapidLength.ShouldBe(800.0, 1e-9);
        path.Rapids[2].From.ShouldBe(new Point2(400, 0));
        path.Rapids[2].To.ShouldBe(new Point2(1000, 0));
    }
}
