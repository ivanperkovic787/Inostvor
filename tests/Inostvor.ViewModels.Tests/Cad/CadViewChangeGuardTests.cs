using Inostvor.Core.Abstractions;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Promjena samo pogleda (zoom/pan) čini crtež „nespremljenim" za zatvaranje, ali ne za Undo.</summary>
public sealed class CadViewChangeGuardTests
{
    [Fact]
    public async Task PromjenaSamoPogleda_PriOdbacivanjuPitaZaSpremanje()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.CleanDoc(), null, null, messages, out _);
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();
        messages.Asks.ShouldBe(0); // bez promjene pogleda nema pitanja

        vm.Viewport.Pan(40, 25);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();
        messages.Asks.ShouldBe(1);
    }

    [Fact]
    public async Task PromjenaSamoPogleda_Odustani_BlokiraOdbacivanje()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.CleanDoc(), null, null, messages, out _);
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.Viewport.Pan(40, 25);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();
    }
}
