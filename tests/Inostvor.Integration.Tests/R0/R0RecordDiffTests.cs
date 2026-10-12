using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.R0;

/// <summary>R0 (plan §4.3c): usporedba zapisa imenuje ključ, polje, staru i novu vrijednost te Δ — ne samo „hash različit".</summary>
public sealed class R0RecordDiffTests
{
    private const string Base =
        "#R0 L1 v1\n" +
        "file\ta.dxf\n" +
        "status\tOK\n" +
        "units\tMillimeters\t1\n" +
        "entity\t0\tLINE\t0\t2A\t1\n" +
        "seg\t0\t0\tL\t0\t0\t10\t0\n" +
        "entity\t1\tARC\t0\t2B\t1\n" +
        "seg\t1\t0\tA\t5\t5\t5\t0\t3.141592653589793\n";

    [Fact]
    public void Identicno_BezRazlika()
        => R0RecordDiff.Compare(Base, Base).IsIdentical.ShouldBeTrue();

    [Fact]
    public void PromijenjenaKoordinata_ImenujeSegmentPoljeIDeltu()
    {
        var changed = Base.Replace("seg\t0\t0\tL\t0\t0\t10\t0", "seg\t0\t0\tL\t0\t0\t10.5\t0", StringComparison.Ordinal);

        var d = R0RecordDiff.Compare(Base, changed).Differences.ShouldHaveSingleItem();

        d.Key.ShouldBe("seg 0 0");
        d.Field.ShouldBe("x2");
        d.Expected.ShouldBe("10");
        d.Actual.ShouldBe("10.5");
        d.Delta.GetValueOrDefault().ShouldBe(0.5);
    }

    [Fact]
    public void PromijenjenLuk_ImenujePoljeLuka()
    {
        var changed = Base.Replace("\t3.141592653589793\n", "\t-3.141592653589793\n", StringComparison.Ordinal);

        var d = R0RecordDiff.Compare(Base, changed).Differences.ShouldHaveSingleItem();

        d.Key.ShouldBe("seg 1 0");
        d.Field.ShouldBe("sweep");
    }

    [Fact]
    public void PromijenjenSloj_ImenujeEntitetIPolje()
    {
        var changed = Base.Replace("entity\t1\tARC\t0\t", "entity\t1\tARC\tREZ\t", StringComparison.Ordinal);

        var d = R0RecordDiff.Compare(Base, changed).Differences.ShouldHaveSingleItem();

        d.Key.ShouldBe("entity 1");
        d.Field.ShouldBe("sloj");
        d.Delta.ShouldBeNull();
    }

    [Fact]
    public void UklonjenZapis_Nedostaje_DodanZapis_Visak()
    {
        var removed = Base.Replace("seg\t1\t0\tA\t5\t5\t5\t0\t3.141592653589793\n", "", StringComparison.Ordinal);
        var added = Base + "seg\t1\t1\tL\t0\t0\t1\t1\n";

        R0RecordDiff.Compare(Base, removed).Differences.ShouldHaveSingleItem().Kind.ShouldBe("nedostaje:seg");
        R0RecordDiff.Compare(Base, added).Differences.ShouldHaveSingleItem().Kind.ShouldBe("visak:seg");
    }

    [Fact]
    public void IstiZapisiDrugiPoredak_JavljaPoredak()
    {
        var swapped =
            "#R0 L1 v1\nfile\ta.dxf\nstatus\tOK\nunits\tMillimeters\t1\n" +
            "entity\t1\tARC\t0\t2B\t1\nseg\t1\t0\tA\t5\t5\t5\t0\t3.141592653589793\n" +
            "entity\t0\tLINE\t0\t2A\t1\nseg\t0\t0\tL\t0\t0\t10\t0\n";

        R0RecordDiff.Compare(Base, swapped).Differences.ShouldHaveSingleItem().Kind.ShouldBe("poredak");
    }

    [Fact]
    public void Izvjestaj_SadrziKljucPoljeIVrijednosti()
    {
        var changed = Base.Replace("\t10\t0\n", "\t11\t0\n", StringComparison.Ordinal);

        var report = R0RecordDiff.Compare(Base, changed).Report();

        report.ShouldContain("seg 0 0 x2: očekivano 10, dobiveno 11, Δ=1");
    }
}
