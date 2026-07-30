using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// SelectionService (ADR-013 §11.3): neutralna selekcija payloada. Od početka nosi kolekciju
/// (načelo #10); Current je primarna. Svaka promjena javlja Changed.
/// </summary>
public sealed class SelectionServiceTests
{
    [Fact]
    public void Select_PostavljaPrimarnu_IJavlja()
    {
        var service = new SelectionService();
        var raised = 0;
        service.Changed += (_, _) => raised++;
        var payload = new object();

        service.SelectItem(payload);

        service.Current.ShouldBeSameAs(payload);
        service.SelectedItems.Count.ShouldBe(1);
        service.SelectedItems[0].ShouldBeSameAs(payload);
        raised.ShouldBe(1);
    }

    [Fact]
    public void Select_Null_Cisti()
    {
        var service = new SelectionService();
        service.SelectItem(new object());

        service.SelectItem(null);

        service.Current.ShouldBeNull();
        service.SelectedItems.ShouldBeEmpty();
    }

    [Fact]
    public void SetSelection_ViseStavki_CurrentJePrva()
    {
        var service = new SelectionService();
        var a = new object();
        var b = new object();

        service.SetSelection([a, b]);

        service.Current.ShouldBeSameAs(a);
        service.SelectedItems.Count.ShouldBe(2);
    }

    [Fact]
    public void SetSelection_Null_Baca()
    {
        var service = new SelectionService();
        Should.Throw<ArgumentNullException>(() => service.SetSelection(null!));
    }

    [Fact]
    public void Clear_PrazniIJavlja()
    {
        var service = new SelectionService();
        service.SelectItem(new object());
        var raised = 0;
        service.Changed += (_, _) => raised++;

        service.Clear();

        service.Current.ShouldBeNull();
        raised.ShouldBe(1);
    }
}
