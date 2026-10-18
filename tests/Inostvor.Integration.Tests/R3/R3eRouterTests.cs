using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Import.AcadSharp;
using Inostvor.Import.NetDxf;
using Inostvor.Integration.Tests.R0;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3-E E1 (docs/design/R3-DWG-PLAN.md §16.6, §16.10–16.11): usmjerivač uvoza i identiteta. E-T1 izbor po ekstenziji,
/// E-T2 konkurentska registracija (fail-fast), E-T3 neovisnost o redoslijedu, E-T4 identitet i cache ključ DXF-a
/// bajt-isti, E-T5 DI kompozicija, E-T9 svih R0 crteža kroz usmjerivač = izravni netDxf, E-T10 Sdk bez adaptera.
/// </summary>
public sealed class R3eRouterTests
{
    private static ImportRouter BothFormats() => new([new NetDxfImportPlugin(), new AcadSharpImportPlugin()]);

    private static string Dopuna(string name) => Path.Combine(IntegrationChain.ByVendor("dwg dopuna"), name);

    // ------------------------------------------------------------------ E-T1

    [Theory]
    [InlineData("a.dxf", "netDxf")]
    [InlineData("A.DXF", "netDxf")]
    [InlineData("b.dwg", "ACadSharp")]
    [InlineData("B.DWG", "ACadSharp")]
    [InlineData(@"C:\mapa.dwg\crtez.Dxf", "netDxf")]
    public void ET1_IzborPoEkstenziji_BezObziraNaVelikaSlova(string path, string importer)
        => BothFormats().ImporterFor(path).ShouldNotBeNull().Name.ShouldBe(importer);

    [Fact]
    public void ET1_PodrzaneEkstenzije_IzPlugina()
        => BothFormats().SupportedExtensions.ShouldBe(BothExtensions);

    private static readonly string[] BothExtensions = [".dwg", ".dxf"];

    [Theory]
    [InlineData("crtez.txt")]
    [InlineData("crtez")]
    [InlineData("crtez.dxf.bak")]
    public void ET1_NepoznataEkstenzija_FailBezEntiteta(string name)
    {
        var router = BothFormats();
        router.ImporterFor(name).ShouldBeNull();
        var result = router.Import(name);
        result.Success.ShouldBeFalse();
        result.Entities.ShouldBeEmpty();
        result.Error!.ShouldContain("nije podržan");
    }

    [Fact]
    public void ET1_PraznaPutanja_IstaPorukaKaoPrije()
        => BothFormats().Import(" ").Error.ShouldBe(new NetDxfImporter().Import(" ").Error);

    /// <summary>Stvarne datoteke: rezultat kroz usmjerivač = rezultat izravnog importera (i za velika slova ekstenzije).</summary>
    [Theory]
    [InlineData("DXFPAR10.DXF")]                          // DXF velikim slovima (headerless — kontrolirani Fail)
    [InlineData("fi55.dxf")]
    [InlineData("examples dwg dxf/DXFPART1.DWG")]         // DWG velikim slovima
    [InlineData("dwg dopuna/insert_scale2_rot90.dwg")]
    public void ET1_StvarneDatoteke_IstiRezultatKaoIzravniImporter(string relative)
    {
        var path = IntegrationChain.ByVendor(relative);
        IDxfImporter direct = relative.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ? new NetDxfImporter() : new AcadSharpImporter();
        Signature(BothFormats().Import(path)).ShouldBe(Signature(direct.Import(path)));
    }

    // ------------------------------------------------------------------ E-T2 / E-T3

    [Fact]
    public void ET2_DvaPluginaIstaEkstenzija_GreskaPriIzgradnji_ObaRedoslijeda()
    {
        var a = new FakePlugin("plugin.a", ".dxf");
        var b = new FakePlugin("plugin.b", ".dxf");
        Should.Throw<InvalidOperationException>(() => new ImportRouter([a, b])).Message.ShouldContain("'plugin.a' i 'plugin.b'");
        Should.Throw<InvalidOperationException>(() => new ImportRouter([b, a])).Message.ShouldContain("'plugin.b' i 'plugin.a'");
    }

    [Fact]
    public void ET2_StvarniNetDxfIKonkurentZaDxf_VelikaSlova_Greska()
        => Should.Throw<InvalidOperationException>(() => new ImportRouter([new NetDxfImportPlugin(), new FakePlugin("tudji.dxf", ".DXF")]))
            .Message.ShouldContain("inostvor.import.netdxf");

    [Fact]
    public void ET2_PluginBezIdentiteta_Greska()
        => Should.Throw<InvalidOperationException>(() => new ImportRouter([new FakePluginWithoutIdentity("bez.identiteta", ".abc")]))
            .Message.ShouldContain("IImportIdentitySource");

    [Theory]
    [InlineData("dxf")]
    [InlineData(".")]
    [InlineData("")]
    public void ET2_NeispravnaEkstenzija_Greska(string extension)
        => Should.Throw<InvalidOperationException>(() => new ImportRouter([new FakePlugin("los", extension)]));

    [Fact]
    public void ET2_BezPlugina_Greska()
        => Should.Throw<InvalidOperationException>(() => new ImportRouter([]));

    [Fact]
    public void ET3_RedoslijedRegistracije_NeMijenjaIzbor()
    {
        var first = new ImportRouter([new NetDxfImportPlugin(), new AcadSharpImportPlugin()]);
        var second = new ImportRouter([new AcadSharpImportPlugin(), new NetDxfImportPlugin()]);
        foreach (var path in new[] { "a.dxf", "a.DXF", "b.dwg", "b.DWG" })
        {
            second.ImporterFor(path)!.GetType().ShouldBe(first.ImporterFor(path)!.GetType());
        }

        second.SupportedExtensions.ShouldBe(first.SupportedExtensions);
    }

    // ------------------------------------------------------------------ E-T4

    [Fact]
    public void ET4_Identitet_DxfBajtIstiKaoPrije_DwgVlastiti()
    {
        var router = BothFormats();
        Canonical(router, "a.dxf").ShouldBe("import=DXF:netDxf@r6+3.0.1");
        Canonical(router, "A.DXF").ShouldBe("import=DXF:netDxf@r6+3.0.1");
        Canonical(router, "b.dwg").ShouldBe("import=DWG:ACadSharp.a2@r6+3.8.0");
        Canonical(router, "B.DWG").ShouldBe("import=DWG:ACadSharp.a2@r6+3.8.0");
        Should.Throw<InvalidOperationException>(() => router.GetIdentity(ProjectDxfSource.Create("c.txt", "c.txt")));
    }

    /// <summary>Cache ključ projekta s DXF izvorima: usmjerivač = dosadašnji izravni netDxf identitet (bajt-isto).</summary>
    [Fact]
    public void ET4_CacheKljucDxf_IstiKaoPrije_DwgRazlicit()
    {
        var dxf = new ProjectDxfSource(Guid.Parse("11111111-2222-3333-4444-555555555555"), "Nosac.dxf", "C:/x/Nosac.dxf", "abc123");
        var dwg = dxf with { FileName = "Nosac.dwg", SourcePath = "C:/x/Nosac.dwg" };
        var technology = TechnologySettings.Default;

        var before = CacheKey.ComputeInputHash([dxf], technology, new NetDxfImportIdentityProvider());
        CacheKey.ComputeInputHash([dxf], technology, BothFormats()).ShouldBe(before);
        CacheKey.ComputeInputHash([dwg], technology, BothFormats()).ShouldNotBe(before);
    }

    // ------------------------------------------------------------------ E-T5

    [Fact]
    public void ET5_DI_OboRedoslijeda_IstiUsmjerivac_DvaPlugina()
    {
        foreach (var dwgFirst in new[] { false, true })
        {
            var services = new ServiceCollection();
            if (dwgFirst)
            {
                services.AddInostvorDwgImport().AddInostvorImport();
            }
            else
            {
                services.AddInostvorImport().AddInostvorDwgImport();
            }

            services.AddInostvorImport(); // idempotentno: ponovni poziv ne dodaje drugi plugin
            using var provider = services.BuildServiceProvider();

            var importer = provider.GetRequiredService<IDxfImporter>().ShouldBeOfType<ImportRouter>();
            provider.GetRequiredService<IImportIdentityProvider>().ShouldBeSameAs(importer);
            provider.GetServices<IImportPlugin>().Count().ShouldBe(2);
            importer.ImporterFor("x.dxf").ShouldBeOfType<NetDxfImporter>();
            importer.ImporterFor("x.dwg").ShouldBeOfType<AcadSharpImporter>();

            importer.Import(Dopuna("insert_scale2_rot90.dxf")).Success.ShouldBeTrue();
            importer.Import(Dopuna("insert_scale2_rot90.dwg")).Success.ShouldBeTrue();
        }
    }

    /// <summary>Stanje aplikacije u E1 (samo AddInostvorImport): DXF kao prije, DWG nije podržan (jasna poruka).</summary>
    [Fact]
    public void ET5_SamoDxfModul_KaoAplikacijaUE1()
    {
        using var provider = new ServiceCollection().AddInostvorImport().BuildServiceProvider();
        var importer = provider.GetRequiredService<IDxfImporter>();
        importer.Name.ShouldBe("netDxf");
        Signature(importer.Import(Dopuna("insert_scale2_rot90.dxf"))).ShouldBe(Signature(new NetDxfImporter().Import(Dopuna("insert_scale2_rot90.dxf"))));
        var dwg = importer.Import(Dopuna("insert_scale2_rot90.dwg"));
        dwg.Success.ShouldBeFalse();
        dwg.Error!.ShouldContain("nije podržan");
        provider.GetRequiredService<IMarkerDxfExporter>().ShouldNotBeNull();
    }

    [Fact]
    public void ET5_DI_KonkurentskaRegistracijaDxf_GreskaPriRazrjesavanju()
    {
        var services = new ServiceCollection().AddInostvorImport();
        services.AddSingleton<IImportPlugin>(new FakePlugin("tudji.dxf", ".dxf"));
        using var provider = services.BuildServiceProvider();
        Should.Throw<InvalidOperationException>(() => provider.GetRequiredService<IDxfImporter>()).Message.ShouldContain("tudji.dxf");
    }

    // ------------------------------------------------------------------ E-T9

    /// <summary>Svi R0 crteži kroz usmjerivač (oba plugina registrirana) daju BAJT-ISTE L1/L2 zapise kao izravni netDxf.</summary>
    [Fact]
    public void ET9_SviR0Crtezi_KrozUsmjerivac_IstiKaoIzravniNetDxf()
    {
        var router = BothFormats();
        var files = R0Baseline.ReadManifest();
        files.Count.ShouldBe(153);
        var different = new List<string>();
        foreach (var relative in files)
        {
            var absolute = R0Baseline.AbsolutePath(relative);
            var direct = R0Canonical.Compute(relative, absolute);
            var routed = R0Canonical.Compute(relative, absolute, router);
            if (!string.Equals(direct.L1, routed.L1, StringComparison.Ordinal) || !string.Equals(direct.L2, routed.L2, StringComparison.Ordinal))
            {
                different.Add(relative);
            }
        }

        different.ShouldBeEmpty();
    }

    // ------------------------------------------------------------------ E-T10

    [Fact]
    public void ET10_Sdk_BezAdapteraIGeometrije()
    {
        var references = typeof(ImportRouter).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
        references.Where(n => n.StartsWith("Inostvor.", StringComparison.Ordinal))
            .ShouldAllBe(n => n == "Inostvor.Core" || n == "Inostvor.Kernel");
        references.ShouldNotContain("ACadSharp");
        references.ShouldNotContain("netDxf");
    }

    // ------------------------------------------------------------------ pomoćno

    private static string Canonical(ImportRouter router, string fileName)
        => router.GetIdentity(ProjectDxfSource.Create(fileName, fileName)).Canonical();

    private static string Signature(ImportResult r)
        => r.Success
            ? "OK|" + r.Warnings.Count + "|" + string.Join("|", r.Entities.Select(e => e.SourceType + ":" + string.Join(";", e.Segments.Select(s =>
                FormattableString.Invariant($"{s.StartPoint.X:R},{s.StartPoint.Y:R}>{s.EndPoint.X:R},{s.EndPoint.Y:R}")))))
            : "FAIL|" + r.Error;

    private class FakePluginWithoutIdentity(string id, string extension) : IImportPlugin
    {
        public string Id => id;

        public string Name => id;

        public Version Version => new(1, 0, 0);

        public IReadOnlyList<string> FileExtensions { get; } = [extension];

        public void Initialize(IPluginHost host)
        {
        }

        public IDxfImporter CreateImporter() => new FakeImporter(id);
    }

    private sealed class FakePlugin(string id, string extension) : FakePluginWithoutIdentity(id, extension), IImportIdentitySource
    {
        public IImportIdentityProvider CreateIdentityProvider() => new FakeIdentity(new ImportIdentity("FAKE", Id, 1, "0.0.1"));
    }

    private sealed class FakeIdentity(ImportIdentity identity) : IImportIdentityProvider
    {
        public ImportIdentity GetIdentity(ProjectDxfSource source) => identity;
    }

    private sealed class FakeImporter(string name) : IDxfImporter
    {
        public string Name => name;

        public ImportResult Import(string filePath) => ImportResult.Fail("lažni importer");
    }
}
