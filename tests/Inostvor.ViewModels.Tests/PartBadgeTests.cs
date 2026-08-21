using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-022: badge je IZVEDEN iz backend stanja (Status/Stage) s prioritetom Error &gt; Warning &gt; faza.
/// Glif je uvijek distinktan (nosi info neovisno o boji); Kind je stabilan identitet.
/// </summary>
public sealed class PartBadgeTests
{
    [Fact]
    public void Error_ImaPrioritetNadSvim()
    {
        // I kad je faza „spremno", greška validacije nadjačava (rez blokiran).
        var badge = PartBadge.From(PartStage.ToolpathReady, PartStatus.Error);
        badge.Kind.ShouldBe(BadgeKind.Error);
        badge.Glyph.ShouldBe("✖");
    }

    [Fact]
    public void Warning_NadjacavaFazu_AliNeError()
    {
        var badge = PartBadge.From(PartStage.ToolpathReady, PartStatus.Warning);
        badge.Kind.ShouldBe(BadgeKind.Warning);
        badge.Glyph.ShouldBe("⚠");
    }

    [Theory]
    [InlineData(PartStage.ToolpathReady, BadgeKind.Ready, "◉")]
    [InlineData(PartStage.AwaitingToolpath, BadgeKind.AwaitingToolpath, "◎")]
    [InlineData(PartStage.GeometryReady, BadgeKind.Geometry, "○")]
    public void Faza_OdredjujeBadgeKadNemaGreske(PartStage stage, BadgeKind kind, string glyph)
    {
        var badge = PartBadge.From(stage, PartStatus.Ready);
        badge.Kind.ShouldBe(kind);
        badge.Glyph.ShouldBe(glyph);
    }

    [Fact]
    public void SvakiKind_ImaDistinktanGlif_INepraznuBoju()
    {
        (BadgeKind, PartStage, PartStatus)[] cases =
        [
            (BadgeKind.Error, PartStage.GeometryReady, PartStatus.Error),
            (BadgeKind.Warning, PartStage.GeometryReady, PartStatus.Warning),
            (BadgeKind.Ready, PartStage.ToolpathReady, PartStatus.Ready),
            (BadgeKind.AwaitingToolpath, PartStage.AwaitingToolpath, PartStatus.Ready),
            (BadgeKind.Geometry, PartStage.GeometryReady, PartStatus.Ready),
        ];

        var glyphs = new HashSet<string>();
        foreach (var (kind, stage, status) in cases)
        {
            var badge = PartBadge.From(stage, status);
            badge.Kind.ShouldBe(kind);
            badge.ColorHex.ShouldStartWith("#");
            glyphs.Add(badge.Glyph).ShouldBeTrue(); // svaki glif jedinstven
        }

        glyphs.Count.ShouldBe(5);
    }
}
