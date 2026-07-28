using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Shelf nesting (ADR-011 korak 2): čista geometrija — otisci → placementi. Dijelovi ostaju
/// unutar lima (rub), ne preklapaju se, prelijevaju na sljedeći lim, a preširoki se rotiraju
/// 0→90 ako profil dopušta; preveliki idu u Unplaced.
/// </summary>
public sealed class ShelfNestingStrategyTests
{
    private static NestingPart Part(int quantity, double width, double height)
        => new() { PartId = Guid.NewGuid(), Footprint = new Aabb(0, 0, width, height), Quantity = quantity };

    private static NestingLayout Nest(NestingProfile profile, SheetStock sheet, params NestingPart[] parts)
        => new ShelfNestingStrategy().Nest(new NestingInput { Parts = parts, Sheets = [sheet], Profile = profile });

    private static bool Overlap(Aabb a, Aabb b)
        => a.MinX < b.MaxX - 1e-6 && a.MaxX > b.MinX + 1e-6
        && a.MinY < b.MaxY - 1e-6 && a.MaxY > b.MinY + 1e-6;

    [Fact]
    public void UnutarLima_BezPreklapanja()
    {
        var profile = NestingProfile.Default with { MarginFromEdge = 10.0, SpacingBetweenParts = 5.0 };
        var sheet = new SheetStock { Width = 500.0, Height = 500.0 };

        var layout = Nest(profile, sheet, Part(5, 100.0, 80.0));

        layout.Unplaced.ShouldBeEmpty();
        var placements = layout.Sheets.SelectMany(s => s.Placements).ToList();
        placements.Count.ShouldBe(5);

        foreach (var p in placements)
        {
            p.BoundingBox.MinX.ShouldBeGreaterThanOrEqualTo(10.0 - 1e-6);
            p.BoundingBox.MinY.ShouldBeGreaterThanOrEqualTo(10.0 - 1e-6);
            p.BoundingBox.MaxX.ShouldBeLessThanOrEqualTo(490.0 + 1e-6);
            p.BoundingBox.MaxY.ShouldBeLessThanOrEqualTo(490.0 + 1e-6);
        }

        for (var i = 0; i < placements.Count; i++)
        {
            for (var j = i + 1; j < placements.Count; j++)
            {
                Overlap(placements[i].BoundingBox, placements[j].BoundingBox).ShouldBeFalse();
            }
        }
    }

    [Fact]
    public void PresirokoDio_RotiraNa90()
    {
        // Dio 200×50 preširok za lim širine 100; rotiran (50×200) stane.
        var profile = NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 };
        var sheet = new SheetStock { Width = 100.0, Height = 500.0 };

        var layout = Nest(profile, sheet, Part(1, 200.0, 50.0));

        layout.Unplaced.ShouldBeEmpty();
        var p = layout.Sheets.SelectMany(s => s.Placements).ShouldHaveSingleItem();
        p.RotationDegrees.ShouldBe(90.0);
        p.BoundingBox.Width.ShouldBe(50.0);
        p.BoundingBox.Height.ShouldBe(200.0);
    }

    [Fact]
    public void PrevelikoZaLim_Unplaced()
    {
        var sheet = new SheetStock { Width = 100.0, Height = 100.0 };

        var layout = Nest(NestingProfile.Default, sheet, Part(2, 300.0, 300.0));

        layout.Sheets.ShouldBeEmpty();
        layout.Unplaced.ShouldHaveSingleItem().Quantity.ShouldBe(2);
    }

    [Fact]
    public void ViseDijelova_PrelijeNaViseLimova()
    {
        var profile = NestingProfile.Default with { MarginFromEdge = 5.0, SpacingBetweenParts = 5.0 };
        var sheet = new SheetStock { Width = 120.0, Height = 120.0, Quantity = 0 }; // usable 110×110 → jedan 100×100 po limu; 0 = neograničeno

        var layout = Nest(profile, sheet, Part(3, 100.0, 100.0));

        layout.Unplaced.ShouldBeEmpty();
        layout.Sheets.Count.ShouldBe(3);
        layout.Sheets.ShouldAllBe(s => s.Placements.Count == 1);
        layout.Sheets[0].Utilization.ShouldBeGreaterThan(0.0);
    }

    [Fact]
    public void Deterministicki_DvaPokretanja_IstePozicije()
    {
        var profile = NestingProfile.Default;
        var sheet = new SheetStock { Width = 400.0, Height = 400.0 };

        var a = Nest(profile, sheet, Part(6, 90.0, 70.0));
        var b = Nest(profile, sheet, Part(6, 90.0, 70.0));

        var pa = a.Sheets.SelectMany(s => s.Placements).Select(p => (p.Position.X, p.Position.Y, p.RotationDegrees)).ToList();
        var pb = b.Sheets.SelectMany(s => s.Placements).Select(p => (p.Position.X, p.Position.Y, p.RotationDegrees)).ToList();
        pa.ShouldBe(pb); // ista geometrija (Id-evi su svjež identitet, ne geometrija)
    }

    [Fact]
    public void Provider_NalaziStrategijuPoId()
    {
        var provider = new NestingStrategyProvider([new ShelfNestingStrategy()]);

        provider.Strategies.Count.ShouldBe(1);
        provider.Find("inostvor.nesting.shelf").ShouldNotBeNull();
        provider.Find("nepostoji").ShouldBeNull();
    }
}
