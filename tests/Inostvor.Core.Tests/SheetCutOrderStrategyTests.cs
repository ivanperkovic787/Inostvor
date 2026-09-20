using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N4c: strategije redoslijeda rezanja KOMADA na limu.
///
/// Strategija NIJE autoritet — ona samo izračuna listu. Autoritet postaje tek <c>NestedSheet.Placements</c>
/// nakon što operater primijeni rezultat. Zato je ovdje jedino pitanje: je li izračun ispravan i
/// determinističan.
/// </summary>
public sealed class SheetCutOrderStrategyTests
{
    private readonly List<Placement> _placements = [];
    private readonly Dictionary<Guid, Aabb> _bounds = [];
    private readonly Dictionary<Guid, PlacementPathEnds> _ends = [];
    private readonly Dictionary<string, Guid> _named = [];

    /// <summary>Komad 100×100 sa središtem u (cx, cy), pod imenom radi čitljivih tvrdnji.</summary>
    private void Add(string name, double cx, double cy, double w = 100, double h = 100, Guid? id = null)
    {
        var placement = new Placement
        {
            Id = id ?? Guid.NewGuid(),
            PartId = Guid.NewGuid(),
            SheetId = Guid.Empty,
            Position = new Point2(cx, cy),   // NAMJERNO isto kao centar — da se vidi ako ga tko koristi
        };

        _placements.Add(placement);
        _named[name] = placement.Id;
        _bounds[placement.Id] = new Aabb(cx - (w / 2), cy - (h / 2), cx + (w / 2), cy + (h / 2));
    }

    private void Path(string name, Point2 entry, Point2 exit)
        => _ends[_named[name]] = new PlacementPathEnds(entry, exit);

    private SheetCutOrderInput Input(bool withPath = false)
        => new()
        {
            Placements = _placements,
            Bounds = _bounds,
            PathEnds = withPath ? _ends : new Dictionary<Guid, PlacementPathEnds>(),
        };

    private IReadOnlyList<string> Names(IReadOnlyList<Placement> ordered)
        => [.. ordered.Select(p => _named.First(kv => kv.Value == p.Id).Key)];

    /// <summary>Tri reda po tri, namjerno DODANA izmiješano — da redoslijed ulaza ne može ništa objasniti.</summary>
    private void Grid3x3()
    {
        Add("C3", 500, 500); Add("A1", 100, 100); Add("B2", 300, 300);
        Add("A3", 500, 100); Add("C1", 100, 500); Add("B1", 100, 300);
        Add("A2", 300, 100); Add("C2", 300, 500); Add("B3", 500, 300);
    }

    // ---- Manual ----------------------------------------------------------------------------------

    [Fact]
    public void Manual_JeIdentitet()
    {
        Grid3x3();

        Names(new ManualSheetCutOrderStrategy().Order(Input()))
            .ShouldBe(["C3", "A1", "B2", "A3", "C1", "B1", "A2", "C2", "B3"]);
    }

    // ---- Red po red ------------------------------------------------------------------------------

    [Fact]
    public void RowByRow_OdozdoPremaGore_UnutarRedaLijevoDesno()
    {
        Grid3x3();

        Names(new RowByRowSheetCutOrderStrategy().Order(Input()))
            .ShouldBe(["A1", "A2", "A3", "B1", "B2", "B3", "C1", "C2", "C3"]);
    }

    /// <summary>
    /// Tolerancija je pola MEDIJANA visina, pa blago različite visine ne razbijaju red. Ovdje su svi komadi
    /// visoki 100 (tolerancija 50), a razlika u Y unutar reda je 20 — isti red.
    /// </summary>
    [Fact]
    public void RowByRow_BlagoRazlicitiY_OstajuIstiRed()
    {
        Add("lijevi", 100, 100);
        Add("srednji", 300, 115);
        Add("desni", 500, 90);
        Add("gornji", 100, 400);

        Names(new RowByRowSheetCutOrderStrategy().Order(Input()))
            .ShouldBe(["lijevi", "srednji", "desni", "gornji"]);
    }

    /// <summary>Različite VISINE mijenjaju toleranciju; različite ŠIRINE ne mijenjaju pravilo.</summary>
    [Fact]
    public void RowByRow_RazliciteSirine_NeMijenjajuPravilo()
    {
        Add("uski", 100, 100, w: 30);
        Add("siroki", 400, 100, w: 300);
        Add("gore", 100, 400);

        Names(new RowByRowSheetCutOrderStrategy().Order(Input()))
            .ShouldBe(["uski", "siroki", "gore"]);
    }

    /// <summary>Dva komada na istom mjestu: tie-break po <c>PlacementId</c> — deterministički, ne po ulazu.</summary>
    [Fact]
    public void RowByRow_IstaTocka_TieBreakPoId()
    {
        var veci = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var manji = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        Add("veci", 100, 100, id: veci);
        Add("manji", 100, 100, id: manji);

        Names(new RowByRowSheetCutOrderStrategy().Order(Input())).ShouldBe(["manji", "veci"]);
    }

    // ---- Cik-cak ---------------------------------------------------------------------------------

    [Fact]
    public void ZigZag_PrviRedLijevoDesno_DrugiObrnuto_TreciOpetLijevoDesno()
    {
        Grid3x3();

        Names(new ZigZagSheetCutOrderStrategy().Order(Input()))
            .ShouldBe(["A1", "A2", "A3", "B3", "B2", "B1", "C1", "C2", "C3"]);
    }

    /// <summary>
    /// Smjer prvog reda je FIKSAN. Da se izvodi iz rasporeda, isti bi lim davao različit rezultat ovisno o
    /// tome gdje slučajno leži prvi komad u listi.
    /// </summary>
    [Fact]
    public void ZigZag_SmjerPrvogReda_NeOvisiOUlazu()
    {
        Add("desni", 500, 100);
        Add("lijevi", 100, 100);
        Add("srednji", 300, 100);

        Names(new ZigZagSheetCutOrderStrategy().Order(Input())).ShouldBe(["lijevi", "srednji", "desni"]);
    }

    [Fact]
    public void ZigZag_JedanKomadURedu_BezObzira_NaSmjer()
    {
        Add("dolje", 100, 100);
        Add("sredina", 400, 400);
        Add("gore", 700, 700);

        Names(new ZigZagSheetCutOrderStrategy().Order(Input())).ShouldBe(["dolje", "sredina", "gore"]);
    }

    // ---- Najbliža pozicija -----------------------------------------------------------------------

    /// <summary>
    /// Kreće od (0,0) lima i mjeri do TOČKE PROBODA; nakon izbora pozicija postaje KRAJ tog komada. Zato B
    /// dolazi drugi iako mu je probod dalje od ishodišta nego C-u — jer A završava tik do njega.
    /// </summary>
    [Fact]
    public void NearestNeighbor_KreceIzNulTocke_PaPratiKrajPrethodnog()
    {
        Add("A", 100, 100); Path("A", new Point2(50, 50), new Point2(900, 900));
        Add("B", 900, 900); Path("B", new Point2(950, 950), new Point2(950, 950));
        Add("C", 300, 100); Path("C", new Point2(300, 100), new Point2(300, 100));

        Names(new NearestNeighborSheetCutOrderStrategy().Order(Input(withPath: true)))
            .ShouldBe(["A", "B", "C"]);
    }

    [Fact]
    public void NearestNeighbor_JednakaUdaljenost_TieBreakPoId()
    {
        var manji = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var veci = Guid.Parse("22222222-2222-2222-2222-222222222222");
        Add("veci", 100, 0, id: veci); Path("veci", new Point2(100, 0), new Point2(100, 0));
        Add("manji", 0, 100, id: manji); Path("manji", new Point2(0, 100), new Point2(0, 100));

        Names(new NearestNeighborSheetCutOrderStrategy().Order(Input(withPath: true)))
            .ShouldBe(["manji", "veci"]);
    }

    /// <summary>
    /// BEZ PUTANJE NEMA REDA: kad točke nisu dostupne (lim nije spreman za G-kod), strategija vraća ulaz
    /// nepromijenjen umjesto da složi red po izmišljenim točkama.
    /// </summary>
    [Fact]
    public void NearestNeighbor_BezPutanje_NeDiraRed()
    {
        Grid3x3();

        Names(new NearestNeighborSheetCutOrderStrategy().Order(Input(withPath: false)))
            .ShouldBe(["C3", "A1", "B2", "A3", "C1", "B1", "A2", "C2", "B3"]);
    }

    [Fact]
    public void NearestNeighbor_NepotpunePutanje_NeDiraRed()
    {
        Add("A", 100, 100); Path("A", new Point2(100, 100), new Point2(100, 100));
        Add("B", 500, 100);   // bez putanje

        Names(new NearestNeighborSheetCutOrderStrategy().Order(Input(withPath: true))).ShouldBe(["A", "B"]);
    }

    // ---- Rubni slučajevi -------------------------------------------------------------------------

    [Theory]
    [InlineData(ManualSheetCutOrderStrategy.StrategyId)]
    [InlineData(RowByRowSheetCutOrderStrategy.StrategyId)]
    [InlineData(ZigZagSheetCutOrderStrategy.StrategyId)]
    [InlineData(NearestNeighborSheetCutOrderStrategy.StrategyId)]
    public void PrazanLim_PrazanRezultat(string id)
        => Provider().Resolve(id).Order(Input()).ShouldBeEmpty();

    [Theory]
    [InlineData(ManualSheetCutOrderStrategy.StrategyId)]
    [InlineData(RowByRowSheetCutOrderStrategy.StrategyId)]
    [InlineData(ZigZagSheetCutOrderStrategy.StrategyId)]
    [InlineData(NearestNeighborSheetCutOrderStrategy.StrategyId)]
    public void JedanKomad_OstajeSam(string id)
    {
        Add("jedini", 100, 100); Path("jedini", new Point2(100, 100), new Point2(100, 100));

        Names(Provider().Resolve(id).Order(Input(withPath: true))).ShouldBe(["jedini"]);
    }

    /// <summary>Nijedna strategija ne smije izgubiti, udvostručiti ni promijeniti ijedan placement.</summary>
    [Theory]
    [InlineData(ManualSheetCutOrderStrategy.StrategyId)]
    [InlineData(RowByRowSheetCutOrderStrategy.StrategyId)]
    [InlineData(ZigZagSheetCutOrderStrategy.StrategyId)]
    [InlineData(NearestNeighborSheetCutOrderStrategy.StrategyId)]
    public void SvakaStrategija_MijenjaSamoRed_NikadSadrzaj(string id)
    {
        Grid3x3();
        foreach (var p in _placements)
        {
            _ends[p.Id] = new PlacementPathEnds(p.Position, p.Position);
        }

        var ordered = Provider().Resolve(id).Order(Input(withPath: true));

        ordered.Count.ShouldBe(_placements.Count);
        ordered.Select(p => p.Id).ToHashSet().SetEquals(_placements.Select(p => p.Id)).ShouldBeTrue();
        foreach (var p in ordered)
        {
            p.Position.ShouldBe(_placements.First(o => o.Id == p.Id).Position);   // geometrija netaknuta
        }
    }

    /// <summary>Dvostruki poziv mora dati identičan rezultat — nema oslanjanja na poredak hash skupova.</summary>
    [Theory]
    [InlineData(RowByRowSheetCutOrderStrategy.StrategyId)]
    [InlineData(ZigZagSheetCutOrderStrategy.StrategyId)]
    [InlineData(NearestNeighborSheetCutOrderStrategy.StrategyId)]
    public void Determinizam_DvaPozivaIstiRezultat(string id)
    {
        Grid3x3();
        foreach (var p in _placements)
        {
            _ends[p.Id] = new PlacementPathEnds(p.Position, p.Position);
        }

        var strategy = Provider().Resolve(id);
        Names(strategy.Order(Input(withPath: true))).ShouldBe(Names(strategy.Order(Input(withPath: true))));
    }

    /// <summary>Nepravilan raspored: nijedan komad nije u istom redu.</summary>
    [Fact]
    public void NepravilanRaspored_SvakiKomadSvojRed()
    {
        Add("a", 700, 100);
        Add("b", 100, 400);
        Add("c", 400, 700);

        Names(new RowByRowSheetCutOrderStrategy().Order(Input())).ShouldBe(["a", "b", "c"]);
    }

    // ---- Provider --------------------------------------------------------------------------------

    private static SheetCutOrderStrategyProvider Provider()
        => new([
            new ManualSheetCutOrderStrategy(),
            new RowByRowSheetCutOrderStrategy(),
            new ZigZagSheetCutOrderStrategy(),
            new NearestNeighborSheetCutOrderStrategy(),
        ]);

    [Fact]
    public void Provider_NepoznatId_VracaManual()
        => Provider().Resolve("ne-postoji").Id.ShouldBe(ManualSheetCutOrderStrategy.StrategyId);

    [Fact]
    public void Provider_NudiSveCetiri()
        => Provider().Strategies.Select(s => s.Id).OrderBy(s => s, StringComparer.Ordinal)
            .ShouldBe(["manual", "nearest-neighbor", "row-by-row", "zig-zag"]);
}
