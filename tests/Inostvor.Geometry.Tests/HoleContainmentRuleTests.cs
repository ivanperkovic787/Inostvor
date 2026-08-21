using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Validation;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Shouldly;
using Xunit;
using static Inostvor.Geometry.Tests.TestGeometry;

namespace Inostvor.Geometry.Tests;

/// <summary>
/// ADR-018: geometrijski backstop — rupa mora biti u cijelosti unutar vanjske konture i ne smije
/// sjeći ni dodirivati njezin rub. Radi na GENERIRANOJ geometriji, pa hvata slučajeve koje per-shape
/// Validate() propusti (npr. rupa u zaobljenom kutu pločice).
/// </summary>
public sealed class HoleContainmentRuleTests
{
    private static ShapeParameterSet Set(params (string Key, double Value)[] pairs)
        => new(pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));

    private static List<ValidationIssue> Run(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        var contours = new ContourClassifier().Classify(built.Contours);
        var context = new ValidationContext(contours, [], ContourBuildSettings.Default);
        return new HoleContainmentRule().Evaluate(context).ToList();
    }

    [Fact]
    public void Prsten_RupaUnutar_BezGreske()
        => Run(new RingTemplate().Generate(ShapeParameterSet.Empty)).ShouldBeEmpty();

    [Fact]
    public void Plocica_Default_RupeUnutar_BezGreske()
        => Run(new PlateWith4HolesTemplate().Generate(ShapeParameterSet.Empty)).ShouldBeEmpty();

    [Fact]
    public void Plocica_RupaUZaobljenomKutu_Greska()
    {
        // 100×100, R20, ⌀13, odmak 10 → rupa upada u odrezani zaobljeni kut (slučaj sa zaslona) —
        // per-shape Validate to sada hvata, ali i geometrijsko pravilo mora, neovisno o obliku.
        var entities = new PlateWith4HolesTemplate().Generate(
            Set(("width", 100.0), ("height", 100.0), ("corner", 20.0), ("hole", 13.0), ("edgeX", 10.0), ("edgeY", 10.0)));

        var issues = Run(entities);

        issues.ShouldNotBeEmpty();
        issues.ShouldAllBe(i => i.Code == "HOLE_OUTSIDE_OUTER" && i.Severity == ValidationSeverity.Error);
    }

    [Fact]
    public void Plocica_OstriKut_RupaPrelaziRavniRub_Greska()
    {
        // Bez zaobljenja (corner 0), rupa premala odmaka od ravnog ruba → siječe rub.
        var entities = new PlateWith4HolesTemplate().Generate(
            Set(("width", 100.0), ("height", 100.0), ("corner", 0.0), ("hole", 20.0), ("edgeX", 5.0), ("edgeY", 30.0)));

        Run(entities).ShouldContain(i => i.Code == "HOLE_OUTSIDE_OUTER");
    }

    [Fact]
    public void DvijeUdaljeneKonture_GabaritiSeNePreklapaju_BezGreske()
    {
        // Dva kvadrata daleko jedan od drugog → AABB predfiltar preskoči par (nema mogućeg dodira).
        // Behavior-preserving: i bez predfiltra rezultat je prazan jer se rubovi ne sijeku.
        Run([Entity("0", SquareLines(0, 0, 100)), Entity("0", SquareLines(500, 500, 100))]).ShouldBeEmpty();
    }

    [Fact]
    public void DvaPreklapajucaKvadrata_RuboviSeSijeku_Greska()
    {
        // Gabariti se preklapaju i rubovi se stvarno sijeku → predfiltar NE smije sakriti pravi dodir.
        Run([Entity("0", SquareLines(0, 0, 100)), Entity("0", SquareLines(50, 50, 100))])
            .ShouldContain(i => i.Code == "HOLE_OUTSIDE_OUTER");
    }

    [Fact]
    public void ViseParova_SvakiDodirTocnoJedanNalaz_BezDuplikata()
    {
        // A i B se preklapaju, B i C se preklapaju, A i C NE (nema preklapa po x). Segment-grid mora
        // dati TOČNO 2 nalaza (po jedan po dodirujućem paru) — bez duplikata i bez lažnog A–C.
        var issues = Run(
        [
            Entity("0", SquareLines(0, 0, 100)),
            Entity("0", SquareLines(50, 20, 100)),
            Entity("0", SquareLines(120, 40, 100)),
        ]);

        issues.Count(i => i.Code == "HOLE_OUTSIDE_OUTER").ShouldBe(2);
    }
}
