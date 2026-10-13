using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Inostvor.Core.Model.Project;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R1 (ADR-047 §10.3): STVARNA granica adapter ↔ zajednička pretvorba, provjerena nad metapodacima assemblyja
/// (reference tipova i članova koje IL zaista koristi), ne nad imenima datoteka.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] AllowedCommonReferences = ["Inostvor.Core", "Inostvor.Kernel", "netstandard", "mscorlib"];

    private static readonly string[] ForbiddenAdapterTypes = ["Matrix3x2d", "SegmentTransform", "Tessellation", "Tolerance", "WarningCollector"];

    private static readonly string[] ForbiddenAdapterMembers =
    [
        "ImportedEntity::.ctor",
        "ImportWarning::.ctor",
        "ImportResult::Ok",
        "MathUtil::DegToRad",
        "MathUtil::NormalizeAngle",
    ];

    [Fact]
    public void Arhitektura_CommonBezVanjskihPaketa()
    {
        var references = typeof(CadConversion).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();

        var foreign = references
            .Where(n => !n.StartsWith("System", StringComparison.Ordinal) && !AllowedCommonReferences.Contains(n, StringComparer.Ordinal))
            .ToList();

        foreign.ShouldBeEmpty("Inostvor.Import.Common smije ovisiti samo o Core, Kernel i BCL-u; nađeno: " + string.Join(", ", foreign));
    }

    /// <summary>
    /// Adapter ne smije zadržati pravila: nijedna referenca na matrice, transformaciju i teselaciju segmenata,
    /// toleranciju ni pretvorbu kutova; ne gradi <c>ImportedEntity</c>, <c>ImportWarning</c> ni uspješan
    /// <c>ImportResult</c>. A MORA zvati zajedničku pretvorbu.
    /// </summary>
    [Fact]
    public void Arhitektura_AdapterBezPravila()
    {
        var (typeRefs, memberRefs) = References(typeof(NetDxfImporter).Assembly.Location);

        typeRefs.Intersect(ForbiddenAdapterTypes, StringComparer.Ordinal).ShouldBeEmpty("adapter koristi tip koji pripada pravilima pretvorbe");

        memberRefs.Intersect(ForbiddenAdapterMembers, StringComparer.Ordinal).ShouldBeEmpty("adapter poziva član koji pripada pravilima pretvorbe");

        memberRefs.ShouldContain("CadConversion::Convert", "adapter mora koristiti zajedničku pretvorbu");
    }

    [Fact]
    public void Arhitektura_AdapterNemaVlastitiWarningCollector()
    {
        using var stream = File.OpenRead(typeof(NetDxfImporter).Assembly.Location);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var defined = md.TypeDefinitions.Select(h => md.GetString(md.GetTypeDefinition(h).Name)).ToList();

        defined.ShouldNotContain("WarningCollector");
        defined.ShouldNotContain("CadConversion");
    }

    /// <summary>
    /// RG korak B (plan §6): ACIS se dekodira SAMO u <c>Import.Common/Acis</c>. Adapter ne referencira nijedan Acis tip
    /// ni član i ne definira vlastiti; svi Acis tipovi su internal (javna površina ostaje zamrznuta).
    /// </summary>
    [Fact]
    public void Arhitektura_AdapterNeDekodiraAcis()
    {
        var (typeRefs, memberRefs) = References(typeof(NetDxfImporter).Assembly.Location);
        typeRefs.Where(t => t.StartsWith("Acis", StringComparison.Ordinal)).ShouldBeEmpty("adapter referencira Acis tip");
        memberRefs.Where(m => m.StartsWith("Acis", StringComparison.Ordinal)).ShouldBeEmpty("adapter poziva Acis član");

        typeof(NetDxfImporter).Assembly.GetTypes()
            .Where(t => t.Name.Contains("Acis", StringComparison.OrdinalIgnoreCase) || t.Name.StartsWith("Sat", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ShouldBeEmpty("adapter definira vlastiti ACIS/SAT tip");

        typeof(global::Inostvor.Import.Common.Acis.AcisRegionReader).Assembly.GetTypes()
            .Where(t => string.Equals(t.Namespace, "Inostvor.Import.Common.Acis", StringComparison.Ordinal) && t.IsVisible)
            .Select(t => t.FullName)
            .ShouldBeEmpty("Acis tipovi moraju biti internal");
    }

    /// <summary>
    /// D-R1-3: par verzija pravila i kanonski identitet uvoza dižu se ZAJEDNO.
    /// E1 (B, namjerno): (1, 1, r1) → (2, 2, r2) — ispravak granica eliptičnog luka.
    /// </summary>
    [Fact]
    public void Verzija_ParFiksiran()
    {
        CadConversionRules.Version.ShouldBe(2);
        NetDxfImporter.ConversionRulesVersion.ShouldBe(2);

        new NetDxfImportIdentityProvider()
            .GetIdentity(ProjectDxfSource.Create("a.dxf", "a.dxf"))
            .Canonical()
            .ShouldBe("import=DXF:netDxf@r2+3.0.1");
    }

    private static (HashSet<string> TypeRefs, HashSet<string> MemberRefs) References(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();

        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in md.TypeReferences)
        {
            types.Add(md.GetString(md.GetTypeReference(handle).Name));
        }

        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in md.MemberReferences)
        {
            var member = md.GetMemberReference(handle);
            if (member.Parent.Kind == HandleKind.TypeReference)
            {
                var parent = md.GetTypeReference((TypeReferenceHandle)member.Parent);
                members.Add(md.GetString(parent.Name) + "::" + md.GetString(member.Name));
            }
        }

        return (types, members);
    }
}
