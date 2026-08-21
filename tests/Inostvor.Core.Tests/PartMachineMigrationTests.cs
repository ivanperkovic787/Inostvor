using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-033 §9: migracija starih projekata na Part-level stroj. Part bez stroja naslijedi legacy
/// Document.Machine; idempotentno; JOB s više strojeva preživljava bez implicitne normalizacije.
/// </summary>
public sealed class PartMachineMigrationTests
{
    private static MachineProfile Machine(string name) => new() { Name = name, PostProcessorId = "inostvor.post.mach3" };

    private static Part Part(string name, MachineProfile? machine = null) => new()
    {
        Name = name,
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Machine = machine,
    };

    [Fact]
    public void StariProjekt_PartBezStroja_NaslijediDocumentMachine()
    {
        var doc = new ProjectDocument { Name = "P", Machine = Machine("Everlast"), Parts = [Part("A"), Part("B")] };

        var migrated = PartMachineMigration.Apply(doc);

        migrated.Parts.ShouldAllBe(p => p.Machine != null && p.Machine.Name == "Everlast");
    }

    [Fact]
    public void Idempotentno_DrugiProlazNeMijenja()
    {
        var doc = new ProjectDocument { Name = "P", Machine = Machine("Everlast"), Parts = [Part("A")] };

        var once = PartMachineMigration.Apply(doc);
        var twice = PartMachineMigration.Apply(once);

        twice.ShouldBeSameAs(once); // ništa za migrirati → isti objekt (bez suvišne kopije)
    }

    [Fact]
    public void MultiMachine_PostojeciStrojNijePrepisan()
    {
        var doc = new ProjectDocument
        {
            Name = "P",
            Machine = Machine("Everlast"),
            Parts = [Part("A", Machine("Parkside")), Part("B") /* null → document */],
        };

        var migrated = PartMachineMigration.Apply(doc);

        migrated.Parts.Single(p => p.Name == "A").Machine!.Name.ShouldBe("Parkside"); // NE prepisan
        migrated.Parts.Single(p => p.Name == "B").Machine!.Name.ShouldBe("Everlast"); // null → document
    }

    [Fact]
    public void PraznoParts_VracaIsti()
    {
        var doc = new ProjectDocument { Name = "P", Machine = Machine("X") };

        PartMachineMigration.Apply(doc).ShouldBeSameAs(doc);
    }
}
