using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.2: <see cref="ConditionRuleEditorViewModel"/> — VM sloj (bez XAML). Dokazuje da generički editor
/// reproducira CIJELI ConditionRuleDef prostor: NaN↔null (WHEN veličine), %↔FeedFactor bez gubitka, i da valjanost
/// delegira Core <c>ConditionRuleDefValidator</c> (bez duplikacije). <c>Name</c> pravila je opcionalan.
/// </summary>
public sealed class ConditionRuleEditorViewModelTests
{
    private static ConditionRuleEditorViewModel Vm(ConditionRuleDef rule) => new(rule);

    // ---- Round-trip legacy ekvivalenata (semantika A-8.2a) ----

    [Fact]
    public void SmallHole_RoundTrip()
    {
        var back = Vm(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20, FeedFactor = 0.6 }).ToConditionRuleDef();
        back.Kind.ShouldBe(ContourKind.Hole);
        back.MinSize.ShouldBe(20);
        back.FeedFactor.ShouldBe(0.6, 1e-9);
        back.MaxSize.ShouldBeNull();
    }

    [Fact]
    public void SmallCircle_RoundTrip()
    {
        var back = Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }).ToConditionRuleDef();
        back.MaxArcDiameter.ShouldBe(20);
        back.Kind.ShouldBeNull();
    }

    [Fact]
    public void SharpCorner_SDistancom_RoundTrip()
    {
        var back = Vm(new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.6, DistanceBeforeMm = 10, DistanceAfterMm = 8 }).ToConditionRuleDef();
        back.MaxCornerAngleDeg.ShouldBe(45);
        back.DistanceBeforeMm.ShouldBe(10);
        back.DistanceAfterMm.ShouldBe(8);
    }

    [Fact]
    public void ScopeKind_RoundTrip()
    {
        var back = Vm(new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20, FeedFactor = 0.6 }).ToConditionRuleDef();
        back.Kind.ShouldBe(ContourKind.Hole);
        back.MaxArcDiameter.ShouldBe(20);
    }

    [Fact]
    public void KombinacijaWhen_RoundTrip()
    {
        var back = Vm(new ConditionRuleDef { Kind = ContourKind.Outer, Shape = ContourShape.Circular, MinSize = 10, MaxSize = 50, FeedFactor = 0.5 }).ToConditionRuleDef();
        back.Kind.ShouldBe(ContourKind.Outer);
        back.Shape.ShouldBe(ContourShape.Circular);
        back.MinSize.ShouldBe(10);
        back.MaxSize.ShouldBe(50);
    }

    [Fact]
    public void SamoThen_BezWhen_RoundTrip_IValjan()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.8 });
        double.IsNaN(vm.MinSize).ShouldBeTrue();
        vm.Kind.ShouldBeNull();

        var back = vm.ToConditionRuleDef();
        back.MinSize.ShouldBeNull();
        back.MaxSize.ShouldBeNull();
        back.MaxArcDiameter.ShouldBeNull();
        back.MaxCornerAngleDeg.ShouldBeNull();
        back.Kind.ShouldBeNull();
        back.Shape.ShouldBeNull();
        back.FeedFactor.ShouldBe(0.8, 1e-9);
        vm.IsValid.ShouldBeTrue(); // globalni feed je valjan
    }

    // ---- NaN ↔ null EKSPLICITNO za svih 6 nullable WHEN polja ----

    [Fact]
    public void Null_PostajeNaN_UVm_ZaSve()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 }); // svi WHEN null
        double.IsNaN(vm.MinSize).ShouldBeTrue();
        double.IsNaN(vm.MaxSize).ShouldBeTrue();
        double.IsNaN(vm.MaxArcDiameter).ShouldBeTrue();
        double.IsNaN(vm.MaxCornerAngleDeg).ShouldBeTrue();
        vm.Kind.ShouldBeNull();
        vm.Shape.ShouldBeNull();
    }

    [Fact]
    public void NaN_PostajeNull_UModelu_ZaSve()
    {
        var vm = Vm(new ConditionRuleDef { MinSize = 1, MaxSize = 2, MaxArcDiameter = 3, MaxCornerAngleDeg = 4, FeedFactor = 0.6 });
        vm.MinSize = double.NaN;
        vm.MaxSize = double.NaN;
        vm.MaxArcDiameter = double.NaN;
        vm.MaxCornerAngleDeg = double.NaN;
        vm.Kind = null;
        vm.Shape = null;

        var back = vm.ToConditionRuleDef();
        back.MinSize.ShouldBeNull();
        back.MaxSize.ShouldBeNull();
        back.MaxArcDiameter.ShouldBeNull();
        back.MaxCornerAngleDeg.ShouldBeNull();
        back.Kind.ShouldBeNull();
        back.Shape.ShouldBeNull();
    }

    [Fact]
    public void Vrijednost_NeNaN_SeCuva()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 });
        vm.MinSize = 15;
        vm.ToConditionRuleDef().MinSize.ShouldBe(15);
    }

    // ---- % ↔ FeedFactor bez gubitka ----

    [Fact]
    public void FeedFactor_UPostotak()
        => Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }).FeedPercent.ShouldBe(60.0, 1e-9);

    [Fact]
    public void Postotak_UFeedFactor()
    {
        var vm = Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 });
        vm.FeedPercent = 75;
        vm.ToConditionRuleDef().FeedFactor.ShouldBe(0.75, 1e-9);
    }

    // ---- Valjanost = Core validator (bez duplikacije) ----

    [Theory]
    [InlineData(150.0)]
    [InlineData(0.0)]
    public void NevaljanFeed_IsValidFalse(double percent)
    {
        var vm = Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 });
        vm.FeedPercent = percent;
        vm.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void DistanceBezKuta_Nevaljano_PaValjano_KadSeDodaKut()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 });
        vm.DistanceBeforeMm = 5;
        vm.IsValid.ShouldBeFalse();
        vm.ValidationMessage.ShouldNotBeNullOrWhiteSpace();

        vm.MaxCornerAngleDeg = 45;
        vm.IsValid.ShouldBeTrue();
        vm.ValidationMessage.ShouldBe(string.Empty);
    }

    [Fact]
    public void MinVeciOdMax_Nevaljano()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 });
        vm.MinSize = 30;
        vm.MaxSize = 20;
        vm.IsValid.ShouldBeFalse();
    }

    // ---- A-8.3.4: opcije enum uvjeta (null = „Bilo koja/koji") ----

    // A-8.3.6c je PONIŠTIO raniji zahtjev „sve vrijednosti enuma, bez skrivenog filtriranja". Razlog: Unclassified i
    // Unknown pipeline nikad ne proizvede (odnosno preskoči prije evaluacije), pa bi pravilo s njima bilo tiho mrtvo.
    // Iscrpnost ponude sada se dokazuje u ConditionOptionsTests; ovdje ostaje samo ugovor o PRVOJ opciji.

    [Fact]
    public void KindOptions_PrvaJeBiloKoja_OznakeJedinstvene()
    {
        var options = Vm(new ConditionRuleDef { FeedFactor = 0.6 }).KindOptions;

        options[0].Value.ShouldBeNull();
        options[0].Label.ShouldBe("Bilo koja");
        options.Select(o => o.Label).ShouldBeUnique();
    }

    [Fact]
    public void ShapeOptions_PrvaJeBiloKoji_OznakeJedinstvene()
    {
        var options = Vm(new ConditionRuleDef { FeedFactor = 0.6 }).ShapeOptions;

        options[0].Value.ShouldBeNull();
        options[0].Label.ShouldBe("Bilo koji");
        options.Select(o => o.Label).ShouldBeUnique();
    }

    [Fact]
    public void SelectedOption_PratiVrijednost_INullZnaciBiloKoja()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 });
        vm.SelectedKindOption.Value.ShouldBeNull();
        vm.SelectedShapeOption.Value.ShouldBeNull();

        vm.Kind = ContourKind.Hole;
        vm.Shape = ContourShape.Circular;

        vm.SelectedKindOption.Value.ShouldBe(ContourKind.Hole);
        vm.SelectedKindOption.Label.ShouldBe("Rupa");
        vm.SelectedShapeOption.Value.ShouldBe(ContourShape.Circular);
        vm.SelectedShapeOption.Label.ShouldBe("Kružni");
    }

    [Fact]
    public void OdabirOpcije_MijenjaModel_IPovratakNaBiloKoju()
    {
        var vm = Vm(new ConditionRuleDef { FeedFactor = 0.6 });

        // Simulira ono što radi ComboBox SelectionChanged (code-behind): postavlja Value odabrane opcije.
        vm.Kind = vm.KindOptions.First(o => o.Value == ContourKind.Outer).Value;
        vm.ToConditionRuleDef().Kind.ShouldBe(ContourKind.Outer);

        vm.Kind = vm.KindOptions[0].Value; // „Bilo koja"
        vm.ToConditionRuleDef().Kind.ShouldBeNull();
    }

    // ---- Name je opcionalan (round-trip; prazno = null) ----

    [Fact]
    public void Name_RoundTrip_IPraznoPostajeNull()
    {
        Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6, Name = "Fini" }).ToConditionRuleDef().Name.ShouldBe("Fini");

        var vm = Vm(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6, Name = "X" });
        vm.Name = "   ";
        vm.ToConditionRuleDef().Name.ShouldBeNull();
    }
}
