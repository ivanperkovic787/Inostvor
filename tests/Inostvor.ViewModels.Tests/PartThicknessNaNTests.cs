using System.Collections.Generic;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 3.1, drugi ulaz istog razreda kvara: „Debljina" u Properties je isti obrazac kao polja u editoru
/// tehnologije — <c>NumberBox</c> → <c>double</c> → model. Ovdje NaN ne ruši spremanje TEHNOLOGIJE nego
/// spremanje PROJEKTA (<c>ProjectStore</c> serijalizira <c>Part</c>).
///
/// Odluka: nevaljan unos se ODBIJA (model ostaje netaknut), a ne tiho pretvara u 0 — nula bi bila izmišljena
/// vrijednost koju korisnik nikad nije upisao.
/// </summary>
public sealed class PartThicknessNaNTests
{
    private const string RingId = "inostvor.shape.ring";

    private static PartItemViewModel Item(double thickness = 3.0)
    {
        var part = new Part
        {
            Name = "P",
            Source = PartSource.FromShape(RingId, new Dictionary<string, double>()),
            Material = "čelik",
            ThicknessMm = thickness,
        };
        return new PartItemViewModel(part, new PartStageResolver());
    }

    [Fact]
    public void PraznoPolje_NeUpisujeNaNUModel()
    {
        var item = Item(3.0);

        item.ThicknessMm = double.NaN;

        double.IsFinite(item.Part.ThicknessMm).ShouldBeTrue();
        item.Part.ThicknessMm.ShouldBe(3.0);
    }

    /// <summary>Prikaz se mora vratiti na zadnju valjanu vrijednost — inače polje i model razilaze u tišini.</summary>
    [Fact]
    public void PraznoPolje_VracaPrikazNaZadnjuValjanu()
    {
        var item = Item(3.0);

        item.ThicknessMm = double.NaN;

        item.ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void Beskonacno_SeOdbija()
    {
        var item = Item(3.0);

        item.ThicknessMm = double.PositiveInfinity;
        item.Part.ThicknessMm.ShouldBe(3.0);

        item.ThicknessMm = double.NegativeInfinity;
        item.Part.ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void NegativnaDebljina_SeOdbija()
    {
        var item = Item(3.0);

        item.ThicknessMm = -2.0;

        item.Part.ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void ValjanaVrijednost_ProlaziKaoIPrije()
    {
        var item = Item(3.0);

        item.ThicknessMm = 5.0;

        item.Part.ThicknessMm.ShouldBe(5.0);
    }

    /// <summary>Nula je legitimna „još neklasificirano" vrijednost u dijelu (za razliku od tehnologije).</summary>
    [Fact]
    public void Nula_JeDopustena()
    {
        var item = Item(3.0);

        item.ThicknessMm = 0.0;

        item.Part.ThicknessMm.ShouldBe(0.0);
    }
}
