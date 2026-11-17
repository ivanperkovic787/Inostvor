using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Zaključava ZADANU NFP putanju: konvolucija + vlastito praćenje je zadana, <c>INOSTVOR_NFP_CONV=0</c> bira samo Clipper,
/// a kad konvolucija vrati null par se automatski računa Clipperom. Globalne zastavice mijenjaju se samo u kolekciji bez paralelizma.
/// </summary>
[Collection(NfpGlobalFlagDefinition.Name)]
public sealed class NfpDefaultPathTests
{
    private static readonly NestingGeometryOptions Opcije = new()
    {
        SpacingBetweenPartsMm = 5.0,
        TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
    };

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("0", false)]
    public void ParseConvolution_SamoTocnoNulaIskljucuje(string? value, bool expected)
        => NfpShadow.ParseConvolution(value).ShouldBe(expected);

    [Fact]
    public void Zadano_JeKonvolucija_KadEnvNijePostavljen()
    {
        var env = Environment.GetEnvironmentVariable("INOSTVOR_NFP_CONV");
        NfpShadow.ConvolutionOverride.ShouldBeNull();
        NfpShadow.UseConvolution.ShouldBe(NfpShadow.ParseConvolution(env));
        if (env is null)
        {
            NfpShadow.UseConvolution.ShouldBeTrue("bez env varijable konvolucija je zadana");
        }
    }

    [Fact]
    public void ZadaniPut_RacunaKonvolucijom_BezPovrataNaClipper()
    {
        if (Environment.GetEnvironmentVariable("INOSTVOR_NFP_CONV") == "0")
        {
            return;   // razvojni stroj je ručno prebacio na Clipper — zadano se ovdje ne može provjeriti
        }

        var (a, b) = Par();
        var prijeP = NfpShadow.ConvolutionAccepted;
        var prijeF = NfpShadow.ConvolutionFallbacks;

        var region = new NestingCollisionService().GetForbiddenTranslations(a, b);

        region.Outline.Count.ShouldBeGreaterThan(2);
        (NfpShadow.ConvolutionAccepted - prijeP).ShouldBe(1, "zadano riješi par konvolucijom");
        (NfpShadow.ConvolutionFallbacks - prijeF).ShouldBe(0);
    }

    [Fact]
    public void RucniPrekidac_NulaBiraSamoClipper()
    {
        var (a, b) = Par();
        var prijeP = NfpShadow.ConvolutionAccepted;
        var prijeF = NfpShadow.ConvolutionFallbacks;
        NfpShadow.ConvolutionOverride = NfpShadow.ParseConvolution("0");
        try
        {
            NfpShadow.UseConvolution.ShouldBeFalse();
            var region = new NestingCollisionService().GetForbiddenTranslations(a, b);

            region.Outline.Count.ShouldBeGreaterThan(2);
            NfpShadow.ConvolutionAccepted.ShouldBe(prijeP, "konvolucija se ne poziva");
            NfpShadow.ConvolutionFallbacks.ShouldBe(prijeF, "ni povrat se ne broji — Clipper je izravan izbor");
        }
        finally
        {
            NfpShadow.ConvolutionOverride = null;
        }
    }

    [Fact]
    public void Fallback_KadKonvolucijaVratiNull_ParSeRacunaClipperom_IstiRezultatKaoRucniClipper()
    {
        var (a, b) = Par();

        NfpShadow.ConvolutionOverride = false;
        NfpRegion clipper;
        try
        {
            clipper = new NestingCollisionService().GetForbiddenTranslations(a, b);
        }
        finally
        {
            NfpShadow.ConvolutionOverride = null;
        }

        var prijeP = NfpShadow.ConvolutionAccepted;
        var prijeF = NfpShadow.ConvolutionFallbacks;
        NfpShadow.ConvolutionOverride = true;
        NfpShadow.SimulateConvolutionFailure = true;
        try
        {
            var povrat = new NestingCollisionService().GetForbiddenTranslations(a, b);

            (NfpShadow.ConvolutionFallbacks - prijeF).ShouldBe(1, "konvolucija je vratila null → povrat");
            NfpShadow.ConvolutionAccepted.ShouldBe(prijeP);
            povrat.Outline.Count.ShouldBe(clipper.Outline.Count);
            for (var i = 0; i < clipper.Outline.Count; i++)
            {
                povrat.Outline[i].ShouldBe(clipper.Outline[i], $"vrh {i}: povrat mora biti Clipperov rezultat");
            }
        }
        finally
        {
            NfpShadow.SimulateConvolutionFailure = false;
            NfpShadow.ConvolutionOverride = null;
        }
    }

    [Fact]
    public void ZadaniPut_GeometrijskiJednakClipperu()
    {
        var (a, b) = Par();

        NfpShadow.ConvolutionOverride = true;
        NfpShadow.SimulateConvolutionFailure = false;
        NfpRegion conv;
        NfpRegion clipper;
        try
        {
            conv = new NestingCollisionService().GetForbiddenTranslations(a, b);
            NfpShadow.ConvolutionOverride = false;
            clipper = new NestingCollisionService().GetForbiddenTranslations(a, b);
        }
        finally
        {
            NfpShadow.ConvolutionOverride = null;
        }

        var razlika = ClipperAdapter.SymmetricDifferenceAreaMm2(conv.Outline, clipper.Outline);
        var limit = Math.Max(0.01, ClipperAdapter.RoundingLimitMm2(clipper.Outline));
        razlika.ShouldBeLessThan(limit);
    }

    [Fact]
    public void Otkazivanje_PoslijeKonvolucije_BacaINeKeshira()
    {
        var (a, b) = Par();
        var servis = new NestingCollisionService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => servis.GetForbiddenTranslations(a, b, cts.Token));
        servis.CachedPairs.ShouldBe(0);
    }

    // ---- Pomoćno ---------------------------------------------------------------------------------------------

    private static (NestingPolygon A, NestingPolygon B) Par()
    {
        var servis = new NestingGeometryService(Resolver(), Pipeline());
        var a = servis.FromContours(Guid.NewGuid(), Prsten(100.0, 60.0), 0.0, Opcije).Polygon!;
        var b = servis.FromContours(Guid.NewGuid(), Prsten(80.0, 40.0), 0.0, Opcije).Polygon!;
        return (a, b);
    }

    private static IReadOnlyList<Contour> Prsten(double vanjski, double unutarnji)
    {
        var part = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = vanjski, ["inner"] = unutarnji }),
        };
        return Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours;
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new CircleTemplate(), new RectangleTemplate() }));

    private static GeometryPipeline Pipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));
}
