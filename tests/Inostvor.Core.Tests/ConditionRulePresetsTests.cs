using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.5c: preseti su SJEME za editor — zaključane početne vrijednosti (15 mm / 30° / 60 %), bez ikakve
/// veze s kerfom, debljinom ili tehnologijom. Preset NIJE tip pravila: nakon dodavanja korisnik ga slobodno mijenja,
/// pa ovdje testiramo samo (a) da su vrijednosti točno one zaključane i (b) da je svaki preset valjan po Core
/// validatoru. Evaluator se ne dira → PipelineVersion ostaje 9.
/// </summary>
public sealed class ConditionRulePresetsTests
{
    private static ConditionRuleDef Def(string label)
        => ConditionRulePresets.All.Single(p => p.Label == label).Def;

    [Fact]
    public void SviPreseti_ProlazeCoreValidator()
    {
        ConditionRulePresets.All.ShouldNotBeEmpty();
        foreach (var preset in ConditionRulePresets.All)
        {
            ConditionRuleDefValidator.Validate(preset.Def).IsValid
                .ShouldBeTrue($"preset „{preset.Label}\" nije valjan: {ConditionRuleDefValidator.Validate(preset.Def).FirstMessage}");
        }
    }

    [Fact]
    public void SviPreseti_ImajuJedinstvenuOznaku()
        => ConditionRulePresets.All.Select(p => p.Label).Distinct(StringComparer.Ordinal)
            .Count().ShouldBe(ConditionRulePresets.All.Count);

    [Fact]
    public void MaleKruzneRupe_ZakljucaneVrijednosti()
    {
        var def = Def("Male kružne rupe");

        def.Kind.ShouldBe(ContourKind.Hole);
        def.Shape.ShouldBe(ContourShape.Circular);
        def.MaxSize.ShouldBe(15.0);
        def.FeedFactor.ShouldBe(0.6);

        // Ostali uvjeti se NE postavljaju.
        def.MinSize.ShouldBeNull();
        def.MaxCornerAngleDeg.ShouldBeNull();
        def.DistanceBeforeMm.ShouldBe(0.0);
        def.DistanceAfterMm.ShouldBe(0.0);
    }

    [Fact]
    public void MaleRupeBiloKojiOblik_ZakljucaneVrijednosti()
    {
        var def = Def("Male rupe (bilo koji oblik)");

        def.Kind.ShouldBe(ContourKind.Hole);
        def.Shape.ShouldBeNull(); // „bilo koji oblik"
        def.MinSize.ShouldBe(15.0);
        def.MaxSize.ShouldBeNull();
        def.FeedFactor.ShouldBe(0.6);
        def.MaxCornerAngleDeg.ShouldBeNull();
    }

    [Fact]
    public void OstriKutovi_ZakljucaneVrijednosti_BezZona()
    {
        var def = Def("Oštri kutovi");

        def.MaxCornerAngleDeg.ShouldBe(30.0);
        def.FeedFactor.ShouldBe(0.6);

        // LOCK: distance 0/0 → evaluator usporava CIJELI potez uz oštar kut (ConditionRule, whole-move grana).
        def.DistanceBeforeMm.ShouldBe(0.0);
        def.DistanceAfterMm.ShouldBe(0.0);

        // Kut-preset ne ograničava vrstu/oblik konture.
        def.Kind.ShouldBeNull();
        def.Shape.ShouldBeNull();
        def.MinSize.ShouldBeNull();
        def.MaxSize.ShouldBeNull();
    }

    [Fact]
    public void PraznoPravilo_BezUvjeta_PunaBrzina()
    {
        var def = Def("Prazno pravilo");

        def.Kind.ShouldBeNull();
        def.Shape.ShouldBeNull();
        def.MinSize.ShouldBeNull();
        def.MaxSize.ShouldBeNull();
        def.MaxArcDiameter.ShouldBeNull();
        def.MaxCornerAngleDeg.ShouldBeNull();
        def.FeedFactor.ShouldBe(1.0);
    }

    /// <summary>
    /// LOCK (A-8.3.5c): <c>MaxArcDiameter</c> je POTEZNI uvjet (traži ArcSeg zadanog promjera), pa tiho ne okida kad
    /// arc-fitting nije proizveo lukove. „Mali kružni otvor" se izražava preko Shape = Kružni + MaxSize.
    /// </summary>
    [Fact]
    public void NijedanPreset_NeKoristi_MaxArcDiameter()
        => ConditionRulePresets.All.ShouldAllBe(p => p.Def.MaxArcDiameter == null);

    /// <summary>Preset je sjeme, ne tip: izmjena ne smije biti blokirana ni zabilježena nigdje u modelu.</summary>
    [Fact]
    public void Preset_NakonIzmjene_OstajeValjanIObicanConditionRuleDef()
    {
        var izmijenjen = Def("Male kružne rupe") with { MaxSize = 40.0, FeedFactor = 0.85, Shape = null };

        ConditionRuleDefValidator.Validate(izmijenjen).IsValid.ShouldBeTrue();
        izmijenjen.MaxSize.ShouldBe(40.0);
        izmijenjen.Shape.ShouldBeNull();
    }

    [Fact]
    public void Preseti_SuStabilnaLista_IstaReferencaPriSvakomCitanju()
        => ConditionRulePresets.All.ShouldBeSameAs(ConditionRulePresets.All);
}
