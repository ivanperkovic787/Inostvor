using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Dijalozi BLOCK/INSERT/WBLOCK i Quick Select: logika u ViewModelu (bez sučelja).</summary>
public sealed class CadBlockDialogTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static CadDocument TwoShapes()
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("REZ", 1));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        doc.Add(new CadCircle(0, "REZ", new CadPoint(50, 50), 5));
        return doc;
    }

    [Fact]
    public void QuickSelect_area_and_entity_color()
    {
        var layer = new CadLayer("0", 7);
        var small = new CadCircle(1, "0", new CadPoint(0, 0), 1);   // ~3.14
        var big = new CadCircle(2, "0", new CadPoint(0, 0), 10) { Color = 1 }; // ~314, vlastita crvena
        var line = new CadLine(3, "0", new CadPoint(0, 0), new CadPoint(1, 0));

        new CadQuickSelectCriteria(MinArea: 100).Matches(big, layer).ShouldBeTrue();
        new CadQuickSelectCriteria(MinArea: 100).Matches(small, layer).ShouldBeFalse();
        new CadQuickSelectCriteria(MaxArea: 10).Matches(small, layer).ShouldBeTrue();
        new CadQuickSelectCriteria(MinArea: 0).Matches(line, layer).ShouldBeFalse(); // otvoren objekt nema površinu

        new CadQuickSelectCriteria(ColorIndex: 1).Matches(big, layer).ShouldBeTrue();  // vlastita boja
        new CadQuickSelectCriteria(ColorIndex: 7).Matches(big, layer).ShouldBeFalse();
        new CadQuickSelectCriteria(ColorIndex: 7).Matches(small, layer).ShouldBeTrue(); // ByLayer
    }

    [Fact]
    public void QuickSelect_criteria_match_type_layer_and_exclude()
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(1, 0));
        var layer = new CadLayer("0", 7);

        new CadQuickSelectCriteria(TypeName: "LINE").Matches(line, layer).ShouldBeTrue();
        new CadQuickSelectCriteria(TypeName: "CIRCLE").Matches(line, layer).ShouldBeFalse();
        new CadQuickSelectCriteria(Layer: "0", ColorIndex: 7).Matches(line, layer).ShouldBeTrue();
        new CadQuickSelectCriteria(ColorIndex: 1).Matches(line, layer).ShouldBeFalse();
        new CadQuickSelectCriteria(TypeName: "LINE", Exclude: true).Matches(line, layer).ShouldBeFalse();
    }

    [Fact]
    public void QuickSelect_replaces_or_appends_to_selection()
    {
        var vm = Open(TwoShapes());

        vm.QuickSelect(new CadQuickSelectCriteria(TypeName: "LINE")).ShouldBe(1);
        vm.QuickSelect(new CadQuickSelectCriteria(Layer: "REZ", Mode: CadQuickSelectMode.Append)).ShouldBe(2);
        vm.QuickSelect(new CadQuickSelectCriteria(TypeName: "LINE", Exclude: true)).ShouldBe(1);
    }

    [Fact]
    public void CreateBlock_retain_keeps_objects_and_defines_block()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        var state = new CadBlockDialogState { Name = "PLOCA", ObjectIds = ids, Retention = CadBlockRetention.Retain };

        vm.CreateBlock(state).ShouldBeNull();

        vm.Document.Entities.Count.ShouldBe(2);
        vm.Document.FindBlockDefinition("PLOCA").ShouldNotBeNull().Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void CreateBlock_convert_replaces_objects_with_one_insert_in_one_undo_step()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        var state = new CadBlockDialogState { Name = "PLOCA", ObjectIds = ids, Retention = CadBlockRetention.ConvertToBlock };

        vm.CreateBlock(state).ShouldBeNull();

        vm.Document.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        vm.Document.Undo();
        vm.Document.Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void CreateBlock_delete_removes_objects_and_keeps_definition()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        var state = new CadBlockDialogState { Name = "PLOCA", ObjectIds = ids, Retention = CadBlockRetention.Delete };

        vm.CreateBlock(state).ShouldBeNull();

        vm.Document.Entities.ShouldBeEmpty();
        vm.Document.FindBlockDefinition("PLOCA").ShouldNotBeNull();
    }

    [Fact]
    public void CreateBlock_rejects_invalid_name_and_empty_selection()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();

        vm.CreateBlock(new CadBlockDialogState { Name = "A/B", ObjectIds = ids }).ShouldNotBeNull();
        vm.CreateBlock(new CadBlockDialogState { Name = "OK", ObjectIds = [] }).ShouldNotBeNull();
        vm.Document.FindBlockDefinition("OK").ShouldBeNull();
    }

    [Fact]
    public void InsertBlock_places_scaled_rotated_insert_and_can_explode()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        vm.CreateBlock(new CadBlockDialogState { Name = "PLOCA", ObjectIds = ids, Retention = CadBlockRetention.Delete }).ShouldBeNull();

        var state = new CadInsertDialogState { Name = "PLOCA", Scale = 2.0 };
        vm.InsertBlock(state, 100, 200, 90).ShouldBeNull();
        var insert = vm.Document.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        insert.Insertion.X.ShouldBe(100.0);
        insert.Insertion.Y.ShouldBe(200.0);
        insert.Scale.ShouldBe(2.0);
        insert.RotationDegrees.ShouldBe(90.0);

        var exploded = new CadInsertDialogState { Name = "PLOCA", Explode = true };
        vm.InsertBlock(exploded, 0, 0, 0).ShouldBeNull();
        vm.Document.Entities.OfType<CadInsert>().Count().ShouldBe(1);
        vm.Document.Entities.Count.ShouldBe(3); // 1 umetanje + 2 razbijena objekta
    }

    [Fact]
    public void InsertBlock_unknown_block_and_zero_scale_report_errors()
    {
        var vm = Open(TwoShapes());

        vm.InsertBlock(new CadInsertDialogState { Name = "NEMA" }, 0, 0, 0).ShouldNotBeNull();
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        vm.CreateBlock(new CadBlockDialogState { Name = "B1", ObjectIds = ids, Retention = CadBlockRetention.Retain }).ShouldBeNull();
        vm.InsertBlock(new CadInsertDialogState { Name = "B1", Scale = 0 }, 0, 0, 0).ShouldNotBeNull();
    }

    [Fact]
    public void Insert_units_factor_converts_between_known_units()
    {
        var doc = TwoShapes();
        doc.ChangeSourceUnits(CadDrawingUnits.Millimeters);
        var vm = Open(doc);

        var cm = new CadBlockDefinition("CM", new CadPoint(0, 0), [], CadDrawingUnits.Centimeters);
        var unknown = new CadBlockDefinition("X", new CadPoint(0, 0), [], CadDrawingUnits.Unitless);

        vm.InsertUnitsFactor(cm).ShouldBe(10.0, 1e-9);
        vm.InsertUnitsFactor(unknown).ShouldBe(1.0);
    }

    [Fact]
    public void WriteWblock_requires_path_and_objects()
    {
        var vm = Open(TwoShapes());

        vm.WriteWblock(new CadWblockDialogState { FilePath = string.Empty }).ShouldNotBeNull();
        vm.WriteWblock(new CadWblockDialogState { FilePath = "x.dxf", Source = CadWblockSource.Objects, ObjectIds = [] }).ShouldNotBeNull();
        vm.WriteWblock(new CadWblockDialogState { FilePath = "x.dxf", Source = CadWblockSource.Block, BlockName = "NEMA" }).ShouldNotBeNull();
    }

    [Fact]
    public void Block_commands_open_dialogs_and_dash_variants_start_tools()
    {
        var vm = Open(TwoShapes());
        var opened = new List<string>();
        vm.BlockDialogRequested += (_, _) => opened.Add("B");
        vm.InsertDialogRequested += (_, _) => opened.Add("I");
        vm.WblockDialogRequested += (_, _) => opened.Add("W");
        vm.QuickSelectRequested += (_, _) => opened.Add("Q");

        vm.QuickSelect(new CadQuickSelectCriteria(TypeName: "LINE")).ShouldBe(1); // BLOCK s odabirom otvara dijalog odmah (PICKFIRST)
        vm.EnterCoordinates("B").ShouldBeTrue();
        vm.EnterCoordinates("I").ShouldBeTrue();
        vm.EnterCoordinates("W").ShouldBeTrue();
        vm.EnterCoordinates("QSELECT").ShouldBeTrue();
        opened.ShouldBe(["B", "I", "W", "Q"]);

        vm.EnterCoordinates("-BLOCK").ShouldBeTrue();
        vm.ActiveToolName.ShouldBe("BLOCK");
    }

    [Fact]
    public void Dialog_pick_tools_return_point_and_objects()
    {
        var vm = Open(TwoShapes());
        double? x = null;
        double? y = null;

        vm.StartDialogPointPick("BLOCK", "Odredite baznu točku:", (px, py) => (x, y) = (px, py)).ShouldBeTrue();
        vm.PointerPressed(new Point2(7, 8), false, false).ShouldBeTrue();
        x.ShouldBe(7.0);
        y.ShouldBe(8.0);

        IReadOnlyList<int>? picked = null;
        vm.StartDialogObjectPick("BLOCK", ids => picked = ids).ShouldBeTrue();
        vm.QuickSelect(new CadQuickSelectCriteria(TypeName: "LINE"));
        vm.FinishTool();
        picked.ShouldNotBeNull().Count.ShouldBe(1);
    }

    [Fact]
    public void Block_without_selection_asks_for_objects_before_the_dialog()
    {
        var vm = Open(TwoShapes());
        var opened = 0;
        vm.BlockDialogRequested += (_, _) => opened++;
        vm.BlockDialog.Name = "STARO";
        vm.BlockDialog.ObjectIds = [1];

        vm.EnterCoordinates("BLOCK").ShouldBeTrue();

        opened.ShouldBe(0);
        vm.ActiveToolName.ShouldBe("BLOCK");
        vm.BlockDialog.Name.ShouldBeEmpty();
        vm.BlockDialog.ObjectIds.ShouldBeEmpty();
    }

    [Fact]
    public void CreateBlock_refuses_an_existing_block_name()
    {
        var vm = Open(TwoShapes());
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();

        vm.CreateBlock(new CadBlockDialogState { Name = "XYZ123", ObjectIds = ids, Retention = CadBlockRetention.Retain }).ShouldBeNull();
        var again = vm.CreateBlock(new CadBlockDialogState { Name = "xyz123", ObjectIds = ids, Retention = CadBlockRetention.Retain });

        again.ShouldNotBeNull();
        vm.Document.BlockDefinitions.Count(b => string.Equals(b.Name, "XYZ123", StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }
}
