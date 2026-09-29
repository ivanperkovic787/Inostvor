using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N5.4 korak 4.2 — zajedničke ulazne provjere NFP raspoređivača (<see cref="NfpArrangeContract"/>) i
/// jedini imenovani izvor tolerancije.
///
/// <para>Četiri ugovorne situacije: valjan ulaz, drugi razmak, kut kojega nema u skupu, placement bez
/// varijante. Tolerancija se ovdje NE provjerava — to je posao orkestracije (dizajn spajanja §3.2).</para>
/// </summary>
public sealed class NfpArrangeContractTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid Lim = new("00000000-0000-0000-0000-0000000000f0");

    private const double Razmak = 4.0;

    private sealed class LaznaGeometrija : INestingGeometryService
    {
        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Ne smije se zvati.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            Point2[] obris = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
            return NestingOutlineResult.Outline(new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(
                    new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")),
                    kut,
                    options.SpacingBetweenPartsMm,
                    options.TessellationToleranceMm),
            });
        }
    }

    private sealed class LaznaKolizija : INestingCollisionService
    {
        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            Point2[] obris = [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)];
            return new NfpRegion
            {
                Stationary = stationary.Key,
                Moving = moving.Key,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
            };
        }
    }

    /// <summary>Skup za dijelove A i B pod [0°, 90°], razmak 4.</summary>
    private static PreparedNfpSet Skup()
    {
        var producent = new PreparedNfpSetBuilder(new LaznaGeometrija(), new LaznaKolizija());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts =
                [
                    new NfpPartContours { PartId = A, Contours = [] },
                    new NfpPartContours { PartId = B, Contours = [] },
                ],
                RotationsDegrees = [0.0, 90.0],
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
            },
            CancellationToken.None);
        return producent.PreparePairs(razrjesenje, progress: null, CancellationToken.None);
    }

    private static SheetArrangeInput Ulaz(
        double razmak = Razmak,
        IReadOnlyList<double>? kutovi = null,
        IReadOnlyList<Guid>? dijelovi = null) => new()
    {
        UsableSheetBounds = new Aabb(0.0, 0.0, 1000.0, 500.0),
        SpacingBetweenPartsMm = razmak,
        AllowedRotationsDegrees = kutovi ?? [90.0, 0.0],   // poredak preferencije, ne sortirano
        Placements = [.. (dijelovi ?? [A, B, A]).Select(id => new Placement { PartId = id, SheetId = Lim })],
        OrientedBounds = new Dictionary<SheetArrangeOrientationKey, Aabb>(),
    };

    [Fact]
    public void ValjanUlaz_Prolazi()
        => Should.NotThrow(() => NfpArrangeContract.EnsureValid(Ulaz(), Skup()));

    [Fact]
    public void DrugiRazmak_Baca()
        => Should.Throw<InvalidOperationException>(() => NfpArrangeContract.EnsureValid(Ulaz(razmak: 10.0), Skup()));

    [Fact]
    public void KutKojegNemaUSkupu_Baca()
        => Should.Throw<InvalidOperationException>(
            () => NfpArrangeContract.EnsureValid(Ulaz(kutovi: [0.0, 90.0, 180.0]), Skup()));

    [Fact]
    public void PlacementBezVarijante_Baca()
        => Should.Throw<InvalidOperationException>(
            () => NfpArrangeContract.EnsureValid(Ulaz(dijelovi: [A, C]), Skup()));

    /// <summary>Jedini imenovani izvor tolerancije; default svojstva je upravo ta konstanta, vrijednost nepromijenjena.</summary>
    [Fact]
    public void DefaultTolerancija_JeImenovanaKonstanta()
    {
        NestingGeometryOptions.DefaultTessellationToleranceMm.ShouldBe(0.05);
        new NestingGeometryOptions().TessellationToleranceMm.ShouldBe(NestingGeometryOptions.DefaultTessellationToleranceMm);
    }
}
