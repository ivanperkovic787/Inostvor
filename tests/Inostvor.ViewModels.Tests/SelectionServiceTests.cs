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

    [Fact] // ADR-037 O2: SetActive mijenja SAMO Current; SelectedItems ostaju (Selection={A,B}, Current=C je valjano)
    public void SetActive_MijenjaCurrent_NeMijenjaSelection()
    {
        var service = new SelectionService();
        var a = new object();
        var b = new object();
        var c = new object();
        service.SetSelection([a, b]);
        var raised = 0;
        service.Changed += (_, _) => raised++;

        service.SetActive(c); // desni klik na C (izvan selekcije)

        service.Current.ShouldBeSameAs(c);          // Current = C
        service.SelectedItems.Count.ShouldBe(2);    // Selection nepromijenjen
        service.SelectedItems[0].ShouldBeSameAs(a);
        service.SelectedItems[1].ShouldBeSameAs(b);
        raised.ShouldBe(1);
    }

    [Fact] // SetActive na člana selekcije — Current se pomakne, Selection isti
    public void SetActive_NaClanaSelekcije_SamoCurrent()
    {
        var service = new SelectionService();
        var a = new object();
        var b = new object();
        service.SetSelection([a, b]); // Current = a

        service.SetActive(b);

        service.Current.ShouldBeSameAs(b);
        service.SelectedItems.Count.ShouldBe(2);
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
