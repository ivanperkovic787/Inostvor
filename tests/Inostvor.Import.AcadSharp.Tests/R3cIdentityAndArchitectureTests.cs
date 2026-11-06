using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Import.Common;
using Shouldly;
using Xunit;

namespace Inostvor.Import.AcadSharp.Tests;

/// <summary>
/// R3-C T-C8 (identitet, plan §13.6) i T-C9 (arhitektura, §13.3): adapter bez pravila, bez evaluatora i bez aritmetike;
/// Common bez ACadSharpa; aplikacija i drugi produkcijski projekti ne referenciraju DWG adapter.
/// </summary>
public sealed class R3cIdentityAndArchitectureTests
{
    // Isto kao netDxf adapter (Import.Common.Tests ArchitectureTests) + NurbsCurve.
    private static readonly string[] ForbiddenAdapterTypes = ["Matrix3x2d", "SegmentTransform", "Tessellation", "Tolerance", "WarningCollector", "NurbsCurve"];

    private static readonly string[] ForbiddenAdapterMembers =
    [
        "ImportedEntity::.ctor",
        "ImportWarning::.ctor",
        "ImportResult::Ok",
        "MathUtil::DegToRad",
        "MathUtil::NormalizeAngle",
        "CadConversion::SampleSpline",
        "CadConversion::TryCreateCurve",
    ];

    // ACadSharp evaluatori i transformacije — adapter ih nikad ne zove (plan §13.4).
    private static readonly string[] ForbiddenAcadSharpMembers =
    [
        "Spline::PolygonalVertexes", "Spline::TryPolygonalVertexes", "Spline::PointOnSpline", "Spline::TryPointOnSpline",
        "Spline::UpdateFromFitPoints", "Arc::PolygonalVertexes", "Circle::PolygonalVertexes", "Ellipse::PolygonalVertexes",
        "Ellipse::get_MajorAxis", "Ellipse::get_MinorAxis", "Ellipse::get_Rotation", "Arc::get_Sweep",
        "Ellipse::get_IsFullEllipse", "Ellipse::get_MinorAxisEndPoint", "Ellipse::PolarCoordinateRelativeToCenter", "Ellipse::GetEndVertices",
        "Insert::Explode", "Insert::GetTransform", "Entity::ApplyTransform", "Hatch::Explode",
        "Spline::get_IsClosed", "Spline::get_IsPeriodic",
    ];

    private static string AdapterPath => typeof(AcadSharpImporter).Assembly.Location;

    // ------------------------------------------------------------------ T-C8

    [Fact]
    public void TC8_KanonskiRedak_DwgNeDijeliKljucSDxf()
    {
        var source = new ProjectDxfSource(Guid.Parse("11111111-2222-3333-4444-555555555555"), "a.dwg", "C:/x/a.dwg", "abc123");
        var dwg = AcadSharpImportModule.CreateIdentityProvider();
        dwg.GetIdentity(source).Canonical().ShouldBe("import=DWG:ACadSharp.a2@r7+3.8.0");

        var dxf = new FixedIdentity(new ImportIdentity("DXF", "netDxf", 7, "3.0.1"));
        dxf.GetIdentity(source).Canonical().ShouldBe("import=DXF:netDxf@r7+3.0.1");

        var technology = Inostvor.Core.Model.Toolpath.TechnologySettings.Default;
        CacheKey.ComputeInputHash([source], technology, dwg).ShouldNotBe(CacheKey.ComputeInputHash([source], technology, dxf));

        // Revizija adaptera i verzija paketa mijenjaju ključ.
        CacheKey.ComputeInputHash([source], technology, new AcadSharpImportIdentityProvider("3.8.1", 7))
            .ShouldNotBe(CacheKey.ComputeInputHash([source], technology, dwg));
    }

    /// <summary>D-R1-3: verzija pravila DWG puta = verzija zajedničke pretvorbe (7, B1); DXF identitet se ne mijenja (R3-D13).</summary>
    [Fact]
    public void TC8_ParVerzijaPravila()
    {
        CadConversionRules.Version.ShouldBe(7);
        AcadSharpImporter.ConversionRulesVersion.ShouldBe(CadConversionRules.Version);
        AcadSharpImportIdentityProvider.PackageVersionOf(typeof(global::ACadSharp.CadDocument).Assembly).ShouldBe("3.8.0");
    }

    [Fact]
    public void TC8_Plugin_SamoDwg()
    {
        var plugin = AcadSharpImportModule.CreatePlugin();
        plugin.FileExtensions.ShouldHaveSingleItem().ShouldBe(".dwg");
        plugin.CreateImporter().ShouldBeOfType<AcadSharpImporter>();
    }

    // ------------------------------------------------------------------ T-C9

    [Fact]
    public void TC9_AdapterBezPravilaIEvaluatora()
    {
        var (typeRefs, memberRefs) = References(AdapterPath);
        typeRefs.Intersect(ForbiddenAdapterTypes, StringComparer.Ordinal).ShouldBeEmpty("adapter koristi tip koji pripada pravilima pretvorbe");
        memberRefs.Intersect(ForbiddenAdapterMembers, StringComparer.Ordinal).ShouldBeEmpty("adapter poziva član koji pripada pravilima pretvorbe");
        memberRefs.Intersect(ForbiddenAcadSharpMembers, StringComparer.Ordinal).ShouldBeEmpty("adapter koristi ACadSharp evaluator ili izvedenu vrijednost");
        memberRefs.ShouldContain("CadConversion::Convert", "adapter mora koristiti zajedničku pretvorbu");

        using var stream = File.OpenRead(AdapterPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var defined = md.TypeDefinitions.Select(h => md.GetString(md.GetTypeDefinition(h).Name)).ToList();
        defined.ShouldNotContain("WarningCollector");
        defined.ShouldNotContain("CadConversion");
        defined.ShouldNotContain("NurbsCurve");
    }

    /// <summary>
    /// Adapter (čitač) nema aritmetike nad vrijednostima: u IL-u čitača i njegovih lambda/zatvarača nema
    /// <c>add/sub/mul/div/rem/neg</c>. Usporedbe (granice opsega) su dopuštene.
    /// </summary>
    [Fact]
    public void TC9_CitacBezAritmetike()
    {
        var reader = typeof(AcadSharpCadReader);
        var types = new[] { reader }.Concat(reader.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)).ToList();
        var arithmetic = new HashSet<short>
        {
            OpCodes.Add.Value, OpCodes.Add_Ovf.Value, OpCodes.Add_Ovf_Un.Value, OpCodes.Sub.Value, OpCodes.Sub_Ovf.Value,
            OpCodes.Sub_Ovf_Un.Value, OpCodes.Mul.Value, OpCodes.Mul_Ovf.Value, OpCodes.Mul_Ovf_Un.Value, OpCodes.Div.Value,
            OpCodes.Div_Un.Value, OpCodes.Rem.Value, OpCodes.Rem_Un.Value, OpCodes.Neg.Value,
        };

        var found = new List<string>();
        var methods = 0;
        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                         .Cast<MethodBase>()
                         .Concat(type.GetConstructors(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)))
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il is null)
                {
                    continue;
                }

                methods++;
                foreach (var op in OpCodesOf(il))
                {
                    if (arithmetic.Contains(op))
                    {
                        found.Add(type.Name + "." + method.Name);
                    }
                }
            }
        }

        methods.ShouldBeGreaterThan(5);
        found.ShouldBeEmpty("aritmetika u adapteru: " + string.Join(", ", found.Distinct()));
    }

    [Fact]
    public void TC9_CommonBezAcadSharpa()
        => typeof(CadConversion).Assembly.GetReferencedAssemblies().Select(a => a.Name).ShouldNotContain("ACadSharp");

    /// <summary>
    /// R3-C granica 3 → R3-E E2 (B, namjerno; plan §16.6 E-T10): DWG adapter smije referencirati SAMO kompozicijski
    /// korijen (<c>Inostvor.App</c>); nijedan drugi produkcijski projekt ne referencira ni adapter ni ACadSharp paket.
    /// </summary>
    [Fact]
    public void TC9_SamoKompozicijskiKorijen_ReferenciraDwgAdapter()
    {
        var src = Path.Combine(TestFiles.RepoRoot, "src");
        var referencing = Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !string.Equals(Path.GetFileName(p), "Inostvor.Import.AcadSharp.csproj", StringComparison.Ordinal))
            .Where(p =>
            {
                // InternalsVisibleTo (Common → adapter) nije referenca; traže se ProjectReference i PackageReference.
                var text = File.ReadAllText(p);
                return text.Contains("Inostvor.Import.AcadSharp.csproj", StringComparison.Ordinal)
                    || text.Contains("PackageReference Include=\"ACadSharp\"", StringComparison.Ordinal);
            })
            .Select(p => Path.GetFileName(p))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        // DWG Save As v1: izvoz (Inostvor.Cad.Dwg) koristi ACadSharp DwgWriter kao PAKET; adapter uvoza (Import.AcadSharp) referencira samo App.
        referencing.ShouldBe(AppAndDwgWriter);

        // Izvozni projekt ne smije referencirati adapter uvoza, a uvozni adapter i CAD model ne smiju referencirati izvozni projekt.
        File.ReadAllText(Path.Combine(src, "Inostvor.Cad.Dwg", "Inostvor.Cad.Dwg.csproj")).ShouldNotContain("Inostvor.Import.AcadSharp");
        File.ReadAllText(Path.Combine(src, "Inostvor.Cad", "Inostvor.Cad.csproj")).ShouldNotContain("ProjectReference Include=\"..\\Inostvor.Cad.Dwg");
        File.ReadAllText(Path.Combine(src, "Inostvor.Cad.Dxf", "Inostvor.Cad.Dxf.csproj")).ShouldNotContain("Inostvor.Cad.Dwg");
        File.ReadAllText(Path.Combine(src, "Inostvor.App", "Inostvor.App.csproj")).ShouldContain("Inostvor.Cad.Dwg.csproj");

        var app = File.ReadAllText(Path.Combine(src, "Inostvor.App", "Inostvor.App.csproj"));
        app.ShouldNotContain("PackageReference Include=\"ACadSharp\"");
        File.ReadAllText(Path.Combine(src, "Inostvor.App", "App.xaml.cs")).ShouldContain("AddInostvorDwgImport()");
    }

    private static readonly string[] AppAndDwgWriter = ["Inostvor.App.csproj", "Inostvor.Cad.Dwg.csproj"];

    // ------------------------------------------------------------------ pomoćno

    private sealed class FixedIdentity(ImportIdentity identity) : IImportIdentityProvider
    {
        public ImportIdentity GetIdentity(ProjectDxfSource source) => identity;
    }

    private static readonly Dictionary<short, OpCode> OpCodeTable = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    /// <summary>Hoda IL ispravno (operandi se preskaču), da bajtovi operanda ne daju lažne pogotke.</summary>
    private static IEnumerable<short> OpCodesOf(byte[] il)
    {
        var i = 0;
        while (i < il.Length)
        {
            short value = il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i];
            var code = OpCodeTable[value];
            i += code.Size;
            i += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                _ => 4,
            };
            yield return value;
        }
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
