using System.Text.Json;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Model Dio/Posao (V2): dio nosi geometriju (DXF ili oblik) + materijal/debljina/
/// tehnologija/kom/boja; projekt (.ino) drži listu dijelova + limove + mod. Aditivno na
/// ProjectDocument — stari projekti (bez novih polja) i dalje se učitavaju s defaultima.
/// </summary>
public sealed class PartJobModelTests
{
    [Fact]
    public void PartSource_FromDxf_iFromShape()
    {
        var dxf = PartSource.FromDxf(Guid.NewGuid());
        dxf.Kind.ShouldBe(PartSourceKind.Dxf);

        var shape = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 80.0 });
        shape.Kind.ShouldBe(PartSourceKind.Shape);
        shape.ShapeTemplateId.ShouldBe("inostvor.shape.ring");
        shape.ShapeParameters["outer"].ShouldBe(80.0);
    }

    [Fact]
    public void Projekt_SDijelovimaILimovima_JsonRoundTrip()
    {
        var doc = new ProjectDocument
        {
            Name = "Posao 1",
            Mode = CuttingMode.Nesting,
            Parts =
            [
                new Part
                {
                    Name = "Ploča",
                    Source = PartSource.FromShape("inostvor.shape.plate4holes", new Dictionary<string, double> { ["width"] = 130.0 }),
                    Material = "S235",
                    ThicknessMm = 8.0,
                    Quantity = 2,
                    Technology = TechnologySettings.Default with { KerfWidth = 1.6 },
                    Color = "#3366CC",
                    OriginOffset = new Point2(12.5, -7.0),
                    ExcludedContourIds = [new Core.Model.Geometry.ContourId(3), new Core.Model.Geometry.ContourId(7)],
                },
            ],
            Sheets = [new SheetStock { Material = "S235", ThicknessMm = 8.0, Width = 2000.0, Height = 1000.0, Quantity = 3 }],
        };

        var json = JsonSerializer.Serialize(doc);
        var back = JsonSerializer.Deserialize<ProjectDocument>(json)!;

        back.Mode.ShouldBe(CuttingMode.Nesting);
        var part = back.Parts.ShouldHaveSingleItem();
        part.Name.ShouldBe("Ploča");
        part.Source.Kind.ShouldBe(PartSourceKind.Shape);
        part.Source.ShapeParameters["width"].ShouldBe(130.0);
        part.ThicknessMm.ShouldBe(8.0);
        part.Quantity.ShouldBe(2);
        part.Technology.ShouldNotBeNull().KerfWidth.ShouldBe(1.6);
        part.OriginOffset.ShouldBe(new Point2(12.5, -7.0)); // ADR-021: nul-točka prežive round-trip
        part.ExcludedContourIds.Select(c => c.Value).ShouldBe([3, 7]); // ADR-024: „NE REZATI" prežive round-trip
        back.Sheets.ShouldHaveSingleItem().Width.ShouldBe(2000.0);
    }

    [Fact]
    public void Projekt_StariBezNovihPolja_UnatragKompatibilno()
    {
        // Stari .ino (JSON bez Parts/Sheets/Mode) → defaulti: prazno + Individual.
        const string json = """{"Name":"Stari","DxfSources":[]}""";

        var doc = JsonSerializer.Deserialize<ProjectDocument>(json)!;

        doc.Parts.ShouldBeEmpty();
        doc.Sheets.ShouldBeEmpty();
        doc.Mode.ShouldBe(CuttingMode.Individual);
    }
}
