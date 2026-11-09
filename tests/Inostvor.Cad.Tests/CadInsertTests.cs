using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>BLOCK/INSERT: geometrija umetanja (mjerilo, zrcaljenje, zakret), transformacije, EXPLODE i DXF krug.</summary>
public sealed class CadInsertTests : IDisposable
{
    private const double Tol = 1e-9;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-insert-" + Guid.NewGuid().ToString("N"));

    public CadInsertTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CadBlockDefinition LineBlock(string name = "B1", double baseX = 0, double baseY = 0)
        => new(name, new CadPoint(baseX, baseY), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 5))]);

    private static CadLine OnlyLine(IReadOnlyList<CadEntity> parts) => parts.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();

    [Fact]
    public void Explode_applies_insertion_scale_and_rotation()
    {
        var block = new CadBlockDefinition("B", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0))]);
        var insert = new CadInsert(1, "GEO", block, new CadPoint(5, 5), Scale: 2.0, RotationDegrees: 90.0);

        var line = OnlyLine(insert.Explode());

        line.Start.X.ShouldBe(5.0, Tol);
        line.Start.Y.ShouldBe(5.0, Tol);
        line.End.X.ShouldBe(5.0, 1e-9);
        line.End.Y.ShouldBe(25.0, 1e-9);
    }

    [Fact]
    public void Explode_uses_base_point_as_origin()
    {
        var insert = new CadInsert(1, "0", LineBlock(baseX: 2, baseY: 1), new CadPoint(100, 200));

        var line = OnlyLine(insert.Explode());

        line.Start.X.ShouldBe(98.0, Tol);
        line.Start.Y.ShouldBe(199.0, Tol);
        line.End.X.ShouldBe(108.0, Tol);
        line.End.Y.ShouldBe(204.0, Tol);
    }

    [Fact]
    public void Mirrored_insert_flips_Y_of_block()
    {
        var insert = new CadInsert(1, "0", LineBlock(), new CadPoint(0, 0), Mirrored: true);

        var line = OnlyLine(insert.Explode());

        line.End.X.ShouldBe(10.0, Tol);
        line.End.Y.ShouldBe(-5.0, Tol);
    }

    [Fact]
    public void Bounds_cover_exploded_geometry()
    {
        var insert = new CadInsert(1, "0", LineBlock(), new CadPoint(100, 100), Scale: 2.0);

        var bounds = insert.Bounds;

        bounds.MinX.ShouldBe(100.0, Tol);
        bounds.MinY.ShouldBe(100.0, Tol);
        bounds.MaxX.ShouldBe(120.0, Tol);
        bounds.MaxY.ShouldBe(110.0, Tol);
    }

    [Fact]
    public void Move_scale_rotate_mirror_keep_the_exploded_geometry_consistent()
    {
        var insert = new CadInsert(1, "0", LineBlock(), new CadPoint(10, 20), Scale: 1.5, RotationDegrees: 30.0);
        var reference = OnlyLine(insert.Explode());

        var moved = OnlyLine(((CadInsert)CadTransforms.Move(insert, 3, 4)!).Explode());
        moved.Start.X.ShouldBe(reference.Start.X + 3, 1e-9);
        moved.End.Y.ShouldBe(reference.End.Y + 4, 1e-9);

        // Zrcaljenje oko osi X: stvarna linija i linija iz umetanja moraju dati istu sliku.
        var expectedMirror = (CadLine)CadTransforms.Mirror(reference, new CadPoint(0, 0), new CadPoint(1, 0))!;
        var mirroredInsert = (CadInsert)CadTransforms.Mirror(insert, new CadPoint(0, 0), new CadPoint(1, 0))!;
        var mirroredLine = OnlyLine(mirroredInsert.Explode());
        mirroredLine.Start.X.ShouldBe(expectedMirror.Start.X, 1e-9);
        mirroredLine.Start.Y.ShouldBe(expectedMirror.Start.Y, 1e-9);
        mirroredLine.End.X.ShouldBe(expectedMirror.End.X, 1e-9);
        mirroredLine.End.Y.ShouldBe(expectedMirror.End.Y, 1e-9);

        // Zakret oko ishodišta.
        var expectedRotated = (CadLine)CadTransforms.Rotate(reference, new CadPoint(0, 0), 0.7)!;
        var rotatedLine = OnlyLine(((CadInsert)CadTransforms.Rotate(insert, new CadPoint(0, 0), 0.7)!).Explode());
        rotatedLine.End.X.ShouldBe(expectedRotated.End.X, 1e-9);
        rotatedLine.End.Y.ShouldBe(expectedRotated.End.Y, 1e-9);

        // Mjerilo oko ishodišta.
        var expectedScaled = (CadLine)CadTransforms.Scale(reference, new CadPoint(0, 0), 2.0)!;
        var scaledLine = OnlyLine(((CadInsert)CadTransforms.Scale(insert, new CadPoint(0, 0), 2.0)!).Explode());
        scaledLine.Start.X.ShouldBe(expectedScaled.Start.X, 1e-9);
        scaledLine.End.Y.ShouldBe(expectedScaled.End.Y, 1e-9);
    }

    [Fact]
    public void Explode_command_returns_geometry_and_layer_zero_takes_insert_layer()
    {
        var block = new CadBlockDefinition("B", new CadPoint(0, 0),
            [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0)), new CadLine(0, "OSTALO", new CadPoint(0, 1), new CadPoint(1, 1))]);
        var insert = new CadInsert(1, "GEO", block, new CadPoint(0, 0));

        var parts = CadExplode.Of(insert, "TRENUTNI").ShouldNotBeNull();

        parts.Count.ShouldBe(2);
        parts[0].Layer.ShouldBe("GEO");
        parts[1].Layer.ShouldBe("OSTALO");
    }

    [Fact]
    public void Nested_insert_is_exploded_one_level_at_a_time()
    {
        var inner = LineBlock("INNER");
        var outer = new CadBlockDefinition("OUTER", new CadPoint(0, 0), [new CadInsert(0, "0", inner, new CadPoint(1, 1))]);
        var insert = new CadInsert(1, "0", outer, new CadPoint(10, 10));

        var first = insert.Explode().ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        first.Insertion.X.ShouldBe(11.0, Tol);
        first.Insertion.Y.ShouldBe(11.0, Tol);
        OnlyLine(first.Explode()).End.X.ShouldBe(21.0, Tol);
    }

    [Fact]
    public void Block_name_validation_follows_autocad_rules()
    {
        CadBlockDefinition.IsValidName("PLOCA_1").ShouldBeTrue();
        CadBlockDefinition.IsValidName(string.Empty).ShouldBeFalse();
        CadBlockDefinition.IsValidName("A/B").ShouldBeFalse();
        CadBlockDefinition.IsValidName("A:B").ShouldBeFalse();
    }

    [Fact]
    public void Document_replaces_block_definition_with_the_same_name_ignoring_case()
    {
        var doc = new CadDocument();
        doc.DefineBlock(LineBlock("Blok"));
        doc.DefineBlock(LineBlock("BLOK", baseX: 5));

        doc.BlockDefinitions.ShouldHaveSingleItem().BasePoint.X.ShouldBe(5.0, Tol);
        doc.FindBlockDefinition("blok").ShouldNotBeNull();
    }

    [Theory]
    [InlineData(1.0, 0.0, false)]
    [InlineData(2.5, 33.0, false)]
    [InlineData(1.0, 0.0, true)]
    [InlineData(0.5, 120.0, true)]
    public void Dxf_round_trip_keeps_definition_and_placement(double scale, double rotation, bool mirrored)
    {
        var doc = new CadDocument();
        var definition = new CadBlockDefinition("PLOCICA", new CadPoint(1, 2),
        [
            new CadLine(0, "0", new CadPoint(1, 2), new CadPoint(11, 2)),
            new CadCircle(0, "0", new CadPoint(6, 7), 3),
        ]);
        doc.DefineBlock(definition);
        doc.Add(new CadInsert(0, "0", definition, new CadPoint(40, 50), scale, rotation, mirrored));
        var path = Path.Combine(_dir, "insert.dxf");

        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var back = read.Document!.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        read.Document.HasUnsupported.ShouldBeFalse();
        back.BlockName.ShouldBe("PLOCICA");
        back.Insertion.X.ShouldBe(40.0, 1e-6);
        back.Insertion.Y.ShouldBe(50.0, 1e-6);
        back.Scale.ShouldBe(scale, 1e-9);
        back.RotationDegrees.ShouldBe(rotation, 1e-6);
        back.Mirrored.ShouldBe(mirrored);
        back.Definition.Entities.Count.ShouldBe(2);
        back.Definition.BasePoint.X.ShouldBe(1.0, 1e-9);

        // Isti oblik na crtežu prije i poslije (granice umetanja).
        back.Bounds.MinX.ShouldBe(doc.Entities[0].Bounds.MinX, 1e-6);
        back.Bounds.MaxY.ShouldBe(doc.Entities[0].Bounds.MaxY, 1e-6);
        read.Document.BlockDefinitions.Count.ShouldBe(1);
    }

}
