using Inostvor.Core.Model.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// A1: potrošnja zalihe. Jedan izvedeni izračun koji čitaju i sučelje i Manufacturing Report — da zaglavlje
/// grupe i izvještaj ne bi mogli reći različitu stvar o istoj zalihi.
///
/// Prekoračenje je NALAZ, ne greška: ovdje se samo broji i uspoređuje. Ništa se ne briše, ne blokira i ne
/// preuređuje — to je zaključana granica (Ivan).
/// </summary>
public sealed class StockConsumptionTests
{
    private static SheetStock Stock(int quantity)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = quantity };

    private static NestingLayout Layout(params NestedSheet[] sheets) => new() { Sheets = sheets };

    private static NestedSheet SheetOf(SheetStock stock, Guid machineId = default)
        => new() { SheetStockId = stock.Id, MachineId = machineId };

    [Fact]
    public void JedanLimIzZaliheOdJednog_NijePrekoracenje()
    {
        var stock = Stock(1);

        var usage = StockConsumption.Evaluate(Layout(SheetOf(stock)), [stock]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(1);
        usage.Available.ShouldBe(1);
        usage.IsOverConsumed.ShouldBeFalse();
    }

    /// <summary>
    /// JEZGRA nalaza: ista zaliha otvorena iz DVIJE strojne grupe daje dva lima u rasporedu — i to je fizički
    /// ispravno, jer jedan lim ne može ići na dva stroja. Ono što je nedostajalo je da netko to prebroji.
    /// </summary>
    [Fact]
    public void DvijeGrupe_IstaZalihaOdJednog_JePrekoracenje()
    {
        var stock = Stock(1);
        var layout = Layout(SheetOf(stock, Guid.NewGuid()), SheetOf(stock, Guid.NewGuid()));

        var usage = StockConsumption.Evaluate(layout, [stock]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(2);
        usage.Available.ShouldBe(1);
        usage.IsOverConsumed.ShouldBeTrue();
    }

    /// <summary><c>Quantity = 0</c> znači NEOGRANIČENO, ne „nema zalihe". Takva se zaliha ne može prekoračiti.</summary>
    [Fact]
    public void Neograniceno_NikadNijePrekoraceno()
    {
        var stock = Stock(0);
        var layout = Layout(SheetOf(stock), SheetOf(stock), SheetOf(stock), SheetOf(stock), SheetOf(stock));

        var usage = StockConsumption.Evaluate(layout, [stock]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(5);
        usage.IsUnlimited.ShouldBeTrue();
        usage.IsOverConsumed.ShouldBeFalse();
    }

    /// <summary>
    /// Smanjenje zalihe ispod već raspoređenog broja: ništa se NE briše i ništa se ne premješta. Izvede se
    /// posljedica i pokaže — isti princip kao kod smanjenja dimenzija lima u N2c.
    /// </summary>
    [Fact]
    public void SmanjenaZaliha_LimoviOstaju_StanjeJePrekoraceno()
    {
        var stock = Stock(3);
        var layout = Layout(SheetOf(stock), SheetOf(stock), SheetOf(stock));

        var smanjena = stock with { Quantity = 1 };
        var usage = StockConsumption.Evaluate(layout, [smanjena]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(3);   // raspored je netaknut
        usage.Available.ShouldBe(1);
        usage.IsOverConsumed.ShouldBeTrue();
        layout.Sheets.Count.ShouldBe(3);  // izračun ništa ne mijenja
    }

    /// <summary>
    /// Lim čija je zaliha obrisana je ZASEBNO nevaljano stanje („Lim bez zalihe", N2c) i ne smije se pomiješati
    /// s prekoračenjem — inače bi brisanje zalihe lažno prijavljivalo da je raspored iznad zalihe.
    /// </summary>
    [Fact]
    public void LimBezZalihe_NeUlaziUPotrosnju()
    {
        var postojeca = Stock(1);
        var obrisana = Stock(1);
        var layout = Layout(SheetOf(postojeca), SheetOf(obrisana));

        var usage = StockConsumption.Evaluate(layout, [postojeca]).ShouldHaveSingleItem();

        usage.StockId.ShouldBe(postojeca.Id);
        usage.Materialized.ShouldBe(1);
        usage.IsOverConsumed.ShouldBeFalse();
    }

    /// <summary>Virtualni radni okvir (Single Part) nije zaliha i ne smije trošiti ništa.</summary>
    [Fact]
    public void VirtualniOkvir_NeTrosiZalihu()
    {
        var stock = Stock(1);
        var virtualni = new NestedSheet { SheetStockId = Guid.Empty, Width = 120, Height = 70 };

        var usage = StockConsumption.Evaluate(Layout(virtualni), [stock]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(0);
        usage.IsOverConsumed.ShouldBeFalse();
    }

    /// <summary>
    /// Zaliha bez ijednog raspoređenog lima ipak dobiva redak. Pozivatelj time ne mora razlikovati „nema
    /// retka" od „nula limova" — jedna grana manje na svakom mjestu koje ovo čita.
    /// </summary>
    [Fact]
    public void PrazanRaspored_SvakaZalihaDobivaRedakSNulom()
    {
        var a = Stock(2);
        var b = Stock(5);

        var usage = StockConsumption.Evaluate(null, [a, b]);

        usage.Count.ShouldBe(2);
        usage.ShouldAllBe(u => u.Materialized == 0 && !u.IsOverConsumed);
    }

    [Fact]
    public void For_VracaJednuZalihu_IliNullKadJeNema()
    {
        var stock = Stock(1);
        var layout = Layout(SheetOf(stock));

        StockConsumption.For(stock.Id, layout, [stock])!.Materialized.ShouldBe(1);
        StockConsumption.For(Guid.NewGuid(), layout, [stock]).ShouldBeNull();
    }
}
