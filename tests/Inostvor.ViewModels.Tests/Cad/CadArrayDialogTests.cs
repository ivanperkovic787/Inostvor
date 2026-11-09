using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Dijalog ARRAY: logika u ViewModelu (bez sučelja).</summary>
public sealed class CadArrayDialogTests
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

    private static (CadViewerViewModel Vm, List<int> Ids) OneCircle()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 5));
        var vm = Open(doc);
        return (vm, [.. vm.Document!.Entities.Select(e => e.Id)]);
    }

    [Fact]
    public void Rectangular_array_adds_rows_times_columns_minus_original()
    {
        var (vm, ids) = OneCircle();
        var state = new CadArrayDialogState { Kind = CadArrayDialogKind.Rectangular, ObjectIds = ids, Rows = 3, Columns = 4, RowOffset = 20, ColumnOffset = 30 };

        vm.ApplyArray(state).ShouldBeNull();

        vm.Document!.Entities.Count.ShouldBe(12);
    }

    [Fact]
    public void Polar_array_full_circle_keeps_requested_item_count()
    {
        var (vm, ids) = OneCircle();
        var state = new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, ObjectIds = ids, CenterX = 100, CenterY = 0, Items = 6, FillAngle = 360 };

        vm.ApplyArray(state).ShouldBeNull();

        vm.Document!.Entities.Count.ShouldBe(6);
    }

    [Fact]
    public void Array_without_objects_reports_a_problem_and_changes_nothing()
    {
        var (vm, _) = OneCircle();
        var state = new CadArrayDialogState { ObjectIds = [] };

        vm.ApplyArray(state).ShouldNotBeNull();

        vm.Document!.Entities.Count.ShouldBe(1);
    }

    [Fact]
    public void Item_count_is_null_for_invalid_parameters_and_exact_otherwise()
    {
        var (vm, ids) = OneCircle();

        vm.ArrayItemCount(new CadArrayDialogState { ObjectIds = ids, Rows = 0, Columns = 2 }).ShouldBeNull();
        vm.ArrayItemCount(new CadArrayDialogState { ObjectIds = ids, Rows = 2, Columns = 5 }).ShouldBe(10);
        vm.ArrayItemCount(new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, ObjectIds = ids, CenterX = 50, Items = 8 }).ShouldBe(8);
    }

    [Fact]
    public void Suggested_spacing_is_one_and_a_half_times_the_object_size()
    {
        var (vm, ids) = OneCircle();
        var state = new CadArrayDialogState { ObjectIds = ids };

        vm.SuggestArraySpacing(state);

        state.ColumnOffset.ShouldBe(15, 1e-6);
        state.RowOffset.ShouldBe(15, 1e-6);
    }

    [Fact]
    public void Polar_method_items_and_between_derives_the_fill_angle()
    {
        var full = new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, Method = CadArrayPolarMethod.ItemsAndBetween, Items = 6, AngleBetween = 60 };
        var partial = new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, Method = CadArrayPolarMethod.ItemsAndBetween, Items = 4, AngleBetween = 45 };

        full.ResolvePolar(out var items, out var fill, out _).ShouldBeTrue();
        items.ShouldBe(6);
        fill.ShouldBe(360, 1e-9);
        partial.ResolvePolar(out _, out var partialFill, out _).ShouldBeTrue();
        partialFill.ShouldBe(135, 1e-9);
    }

    [Fact]
    public void Polar_method_fill_and_between_derives_the_item_count()
    {
        var full = new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, Method = CadArrayPolarMethod.FillAndBetween, FillAngle = 360, AngleBetween = 90 };
        var partial = new CadArrayDialogState { Kind = CadArrayDialogKind.Polar, Method = CadArrayPolarMethod.FillAndBetween, FillAngle = 180, AngleBetween = 45 };

        full.ResolvePolar(out var fullItems, out _, out _).ShouldBeTrue();
        fullItems.ShouldBe(4);
        partial.ResolvePolar(out var partialItems, out _, out _).ShouldBeTrue();
        partialItems.ShouldBe(5);
    }

    [Fact]
    public void Polar_method_rejects_zero_between_angle()
    {
        var state = new CadArrayDialogState { Method = CadArrayPolarMethod.FillAndBetween, FillAngle = 90, AngleBetween = 0 };

        state.ResolvePolar(out _, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull();
    }

    [Fact]
    public void Polar_array_with_explicit_base_point_adds_the_items()
    {
        var (vm, ids) = OneCircle();
        var state = new CadArrayDialogState
        {
            Kind = CadArrayDialogKind.Polar,
            ObjectIds = ids,
            CenterX = 100,
            CenterY = 0,
            Method = CadArrayPolarMethod.ItemsAndBetween,
            Items = 6,
            AngleBetween = 60,
            UseDefaultBase = false,
            BaseX = 0,
            BaseY = 0,
        };

        vm.ApplyArray(state).ShouldBeNull();

        vm.Document!.Entities.Count.ShouldBe(6);
    }
}
