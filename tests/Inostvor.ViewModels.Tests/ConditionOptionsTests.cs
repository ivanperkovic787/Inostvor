using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.6c: izbornici uvjeta smiju nuditi SAMO vrijednosti koje pipeline doista proizvodi.
///
/// <see cref="ContourShape.Unknown"/>: <c>ContourClass.DetectShape</c> vraća isključivo Open/Polygonal/Circular.
/// <see cref="ContourKind.Unclassified"/>: <c>ToolpathGenerator.Generate</c> takvu konturu preskače prije evaluacije
/// pravila. Obje su dakle tehnički defaulti, ne korisnički izbori — pravilo s njima bilo bi tiho mrtvo.
///
/// Ostaju u domenskim enumima (legitimna interna stanja); mičemo ih samo iz PONUDE.
/// </summary>
public sealed class ConditionOptionsTests
{
    private static ConditionRuleEditorViewModel Vm(ConditionRuleDef? rule = null)
        => new(rule ?? new ConditionRuleDef { FeedFactor = 1.0 });

    [Fact]
    public void VrstaOpcije_NeNudeNeklasificiranu()
        => Vm().KindOptions.ShouldAllBe(o => o.Value != ContourKind.Unclassified);

    [Fact]
    public void OblikOpcije_NeNudeNepoznat()
        => Vm().ShapeOptions.ShouldAllBe(o => o.Value != ContourShape.Unknown);

    [Fact]
    public void VrstaOpcije_SadrzeBiloKojuIStvarneVrste()
    {
        var values = Vm().KindOptions.Select(o => o.Value).ToArray();

        values.ShouldBe([null, ContourKind.Open, ContourKind.Outer, ContourKind.Hole]);
    }

    /// <summary>
    /// A-8.3.10: „Oblik = Otvoreni" je izbačen jer je redundantan — <c>DetectShape</c> otvorenoj konturi vraća
    /// Open PRIJE analize geometrije, a Outer/Hole su uvijek zatvoreni, pa je to isti skup kontura kao
    /// „Vrsta = Otvorena putanja". Podjela: Vrsta = topologija, Oblik = geometrija ZATVORENE konture.
    /// </summary>
    [Fact]
    public void OblikOpcije_SamoZatvoreniOblici()
    {
        var values = Vm().ShapeOptions.Select(o => o.Value).ToArray();

        values.ShouldBe([null, ContourShape.Circular, ContourShape.Polygonal]);
    }

    [Fact]
    public void OblikOpcije_NeNudeOtvoreni()
        => Vm().ShapeOptions.ShouldAllBe(o => o.Value != ContourShape.Open);

    /// <summary>Legacy pravilo s Oblik = Otvoreni mora se otvoriti bez iznimke (isti fallback kao za Unknown).</summary>
    [Fact]
    public void LegacyOblik_Otvoreni_NePucaNegoPadaNaBiloKoji()
    {
        var vm = Vm(new ConditionRuleDef { Shape = ContourShape.Open, FeedFactor = 0.6 });

        Should.NotThrow(() => vm.SelectedShapeOption);
        vm.SelectedShapeOption.Value.ShouldBeNull();
        vm.ToConditionRuleDef().Shape.ShouldBe(ContourShape.Open); // model se ne dira tiho
    }

    // ---- Kompatibilnost: pravila spremljena PRIJE uklanjanja opcija ----

    /// <summary>
    /// Ključni rubni slučaj: <c>SelectedKindOption</c> se prije razrješavao s <c>First(...)</c>, pa bi spremljeno
    /// pravilo s uklonjenom vrijednošću bacilo <see cref="InvalidOperationException"/> pri otvaranju ruleseta —
    /// dakle PAD aplikacije, ne samo prazan ComboBox.
    /// </summary>
    [Fact]
    public void LegacyVrsta_Unclassified_NePucaNegoPadaNaBiloKoju()
    {
        var vm = Vm(new ConditionRuleDef { Kind = ContourKind.Unclassified, FeedFactor = 0.6 });

        Should.NotThrow(() => vm.SelectedKindOption);
        vm.SelectedKindOption.Value.ShouldBeNull();
        vm.SelectedKindOption.Label.ShouldBe("Bilo koja");
    }

    [Fact]
    public void LegacyOblik_Unknown_NePucaNegoPadaNaBiloKoji()
    {
        var vm = Vm(new ConditionRuleDef { Shape = ContourShape.Unknown, FeedFactor = 0.6 });

        Should.NotThrow(() => vm.SelectedShapeOption);
        vm.SelectedShapeOption.Value.ShouldBeNull();
        vm.SelectedShapeOption.Label.ShouldBe("Bilo koji");
    }

    /// <summary>Prikaz pada natrag, ali MODEL se ne dira tiho — vrijednost ostaje dok je korisnik ne promijeni.</summary>
    [Fact]
    public void LegacyVrijednost_OstajeUModeluDokKorisnikNePromijeni()
    {
        var vm = Vm(new ConditionRuleDef { Kind = ContourKind.Unclassified, FeedFactor = 0.6 });

        vm.ToConditionRuleDef().Kind.ShouldBe(ContourKind.Unclassified);
    }

    [Fact]
    public void SveOpcije_ImajuOznakuIDefiniciju()
    {
        var vm = Vm();

        vm.KindOptions.ShouldAllBe(o => !string.IsNullOrWhiteSpace(o.Label) && !string.IsNullOrWhiteSpace(o.Description));
        vm.ShapeOptions.ShouldAllBe(o => !string.IsNullOrWhiteSpace(o.Label) && !string.IsNullOrWhiteSpace(o.Description));
    }
}
