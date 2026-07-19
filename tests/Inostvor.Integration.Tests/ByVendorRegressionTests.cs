using Inostvor.Core.Model.Geometry;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Regresijski testovi nad STVARNIM proizvodnim DXF-ovima (tests/TestData/ByVendor,
/// AutoCAD 2000/2002). Pravilo repozitorija: svaka datoteka ima vlastiti test.
///
/// Vrijednosti su pinane prema izlazu koji je Ivan VIZUALNO VERIFICIRAO u
/// aplikaciji (RC1 Faza 1 smoke test, 2026-07-17) — od tada svaka promjena broja
/// kontura, klasifikacije ili sekvenci ruši test, što je i svrha.
/// </summary>
public sealed class ByVendorRegressionTests
{
    [Fact]
    public void Lubanja_21Kontura_1Vanjska20Rupa()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("LUBANJA_VW_200x190.dxf"));

        // Verificirano u aplikaciji: 1700 entiteta, 2465 segmenata; bez jedinica → mm.
        r.Import.Entities.Count.ShouldBe(1700);
        r.Import.TotalSegmentCount.ShouldBe(2465);

        r.Contours.Count.ShouldBe(21);
        r.Contours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1);
        r.Contours.Count(c => c.Kind == ContourKind.Hole).ShouldBe(20);
        r.Contours.Count(c => c.Kind == ContourKind.Open).ShouldBe(0);

        r.Report.HasErrors.ShouldBeFalse();

        // DOKUMENTIRANO STVARNO STANJE (otvoreno pitanje Faze 4): 22 sekvence za
        // 21 konturu — kerf offset jedne uske rupe razdvaja se na 2 prstena
        // (2 pierca u istom prorezu). Ako se odlučimo da je to bug, popravak
        // prvo mijenja OVAJ broj — test je sidro te odluke.
        r.Program.Sequences.Count.ShouldBe(22);

        r.GCode.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Fi55_JedanKrug_JednaSekvenca()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("fi55.dxf"));

        // ⌀55 mm: JEDAN CIRCLE entitet → jedna vanjska kontura → jedna sekvenca.
        r.Contours.Count.ShouldBe(1);
        r.Contours[0].Kind.ShouldBe(ContourKind.Outer);
        r.Report.HasErrors.ShouldBeFalse();
        r.Program.Sequences.Count.ShouldBe(1);

        // Krug mora izaći kao lukovi (G02/G03), ne kao poligon linija.
        (r.GCode.Contains("G02", StringComparison.Ordinal) || r.GCode.Contains("G03", StringComparison.Ordinal))
            .ShouldBeTrue("krug se mora emitirati kao G02/G03 luk");
    }

    [Fact]
    public void Ploca100x100_ImportIPutanjaBezGresaka()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("100x100_20xHF.dxf"));

        // 56 linija + 8 krugova; točan broj kontura pinat će se nakon vizualne
        // verifikacije (Faza 4) — do tada invarijante koje moraju vrijediti uvijek.
        r.Contours.ShouldNotBeEmpty();
        r.Contours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1);
        r.Report.HasErrors.ShouldBeFalse();
        r.Program.Sequences.Count.ShouldBeGreaterThanOrEqualTo(r.Contours.Count);
        r.GCode.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Jedan_ImportIPutanjaBezGresaka()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("1.dxf"));

        r.Contours.ShouldNotBeEmpty();
        r.Report.HasErrors.ShouldBeFalse();
        r.GCode.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void NewDxf_R12_UredanNeuspjehSJasnomPorukom()
    {
        // AC1009 (R12) NIJE podržan netDxf parserom — import mora uredno pasti
        // s objašnjenjem (Result pattern), nikad iznimkom.
        var result = IntegrationChain.ImportFile(IntegrationChain.ByVendor("New.dxf"));

        result.Success.ShouldBeFalse();
        result.Error.ShouldNotBeNull();
        result.Error.ShouldContain("AutoCad2000");
    }

    [Fact]
    public void Dxfpar10_BezHeadera_PorukaGovoriIstinu()
    {
        // REGRESIJA: DXFPAR10.DXF je VALJAN minimalni DXF bez HEADER sekcije
        // ("entities-only" izvoz starog CAM programa; AutoCAD ga čita). Poruka je
        // tvrdila "nije prepoznata kao DXF" — mora reći da JE DXF, bez zaglavlja,
        // i uputiti na rješenje (spremiti kao DXF 2000+).
        var result = IntegrationChain.ImportFile(IntegrationChain.ByVendor("DXFPAR10.DXF"));

        result.Success.ShouldBeFalse();
        result.Error.ShouldNotBeNull();
        result.Error.ShouldContain("HEADER");
        result.Error.ShouldContain("2000");
        result.Error.ShouldNotContain("nije prepoznata");
    }

    [Fact]
    public void Lubanja_PuniLanac_Deterministican()
    {
        // Ista datoteka, dva neovisna prolaza kroz CIJELI lanac → bajt-identičan G-kod.
        var path = IntegrationChain.ByVendor("LUBANJA_VW_200x190.dxf");

        var first = IntegrationChain.RunFull(path);
        var second = IntegrationChain.RunFull(path);

        second.GCode.ShouldBe(first.GCode);
    }
}
