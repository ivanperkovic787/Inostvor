using System.Reflection;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Povijest brisanja CAD dokumenta: <c>RemoveRange</c>, <c>Undo</c>, <c>Redo</c> (točan inverz, revizije, kapacitet, atomarnost).</summary>
public sealed class CadHistoryTests
{
    private static CadLine Line(double y = 0) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    private static CadDocument Doc(int n)
    {
        var doc = new CadDocument();
        for (var i = 0; i < n; i++)
        {
            doc.Add(Line(i));
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static int[] Ids(CadDocument doc) => [.. doc.Entities.Select(e => e.Id)];

    private static List<CadEntity> RawEntities(CadDocument doc)
        => (List<CadEntity>)typeof(CadDocument).GetField("_entities", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(doc)!;

    [Fact]
    public void RemoveRange_Jedan_UklanjaEntitet_PodizeReviziju_ZaJedan()
    {
        var doc = Doc(3);
        var revision = doc.Revision;
        var id = doc.Entities[1].Id;

        var removed = doc.RemoveRange([id], "Brisanje: LINE");

        removed.ToArray().ShouldBe(new[] { id });
        doc.Entities.Count.ShouldBe(2);
        doc.FindEntity(id).ShouldBeNull();
        doc.Revision.ShouldBe(revision + 1);
        doc.RemovedEntityCount.ShouldBe(1);
        doc.CanUndo.ShouldBeTrue();
        doc.CanRedo.ShouldBeFalse();
        doc.UndoDescription.ShouldBe("Brisanje: LINE");
        doc.RedoDescription.ShouldBeNull();
    }

    [Fact]
    public void RemoveRange_Vise_JednaRadnja_RevizijaPlusK_JedanUndo()
    {
        var doc = Doc(5);
        var revision = doc.Revision;
        var original = Ids(doc);

        doc.RemoveRange([doc.Entities[0].Id, doc.Entities[2].Id, doc.Entities[4].Id], "Brisanje odabira (3)");

        doc.Revision.ShouldBe(revision + 3);
        doc.RemovedEntityCount.ShouldBe(3);
        doc.Entities.Count.ShouldBe(2);

        doc.Undo();

        Ids(doc).ShouldBe(original);
        doc.CanUndo.ShouldBeFalse();
        doc.CanRedo.ShouldBeTrue();
        doc.RemovedEntityCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 4 })]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 1, 2 })]
    [InlineData(new[] { 0, 4 })]
    [InlineData(new[] { 0, 2, 4 })]
    [InlineData(new[] { 0, 1, 2, 3, 4 })]
    public void UndoRedo_VracaIsteInstanceNaIstePolozaje(int[] positions)
    {
        var doc = Doc(5);
        var originalEntities = doc.Entities.ToArray();
        var ids = positions.Select(p => originalEntities[p].Id).ToArray();
        var remaining = originalEntities.Where((_, i) => !positions.Contains(i)).Select(e => e.Id).ToArray();

        doc.RemoveRange(ids, "x");
        Ids(doc).ShouldBe(remaining);

        var restored = doc.Undo();
        restored.ToArray().ShouldBe(ids);
        doc.Entities.Count.ShouldBe(5);
        for (var i = 0; i < 5; i++)
        {
            doc.Entities[i].ShouldBeSameAs(originalEntities[i]);
        }

        var removedAgain = doc.Redo();
        removedAgain.ToArray().ShouldBe(ids);
        Ids(doc).ShouldBe(remaining);
    }

    [Fact]
    public void RemoveRange_Duplicirani_INepostojeciIdevi_Preskacu_Se()
    {
        var doc = Doc(3);
        var revision = doc.Revision;
        var id = doc.Entities[1].Id;

        var removed = doc.RemoveRange([id, id, 9999], "x");

        removed.ToArray().ShouldBe(new[] { id });
        doc.Revision.ShouldBe(revision + 1);
        doc.Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void RemoveRange_NistaZaUkloniti_NeStvaraKorakNiReviziju()
    {
        var doc = Doc(3);
        var revision = doc.Revision;

        doc.RemoveRange([], "x").ShouldBeEmpty();
        doc.RemoveRange([9999], "x").ShouldBeEmpty();

        doc.Revision.ShouldBe(revision);
        doc.CanUndo.ShouldBeFalse();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void RemoveRange_PrazanOpis_Baca()
    {
        var doc = Doc(2);

        Should.Throw<ArgumentException>(() => doc.RemoveRange([doc.Entities[0].Id], " "));

        doc.Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void UndoIRedo_SvakiPodizeReviziju_ZaJedan()
    {
        var doc = Doc(3);
        doc.RemoveRange([doc.Entities[0].Id, doc.Entities[1].Id], "x");
        var revision = doc.Revision;

        doc.Undo();
        doc.Revision.ShouldBe(revision + 1);

        doc.Redo();
        doc.Revision.ShouldBe(revision + 2);
    }

    [Fact]
    public void RemovedEntityCount_PratiUndoIRedo()
    {
        var doc = Doc(4);
        doc.RemoveRange([doc.Entities[0].Id, doc.Entities[1].Id], "x");
        doc.RemovedEntityCount.ShouldBe(2);

        doc.Undo();
        doc.RemovedEntityCount.ShouldBe(0);

        doc.Redo();
        doc.RemovedEntityCount.ShouldBe(2);
    }

    [Fact]
    public void RemoveRange_NakonUndoa_CistiRedo()
    {
        var doc = Doc(4);
        doc.RemoveRange([doc.Entities[0].Id], "a");
        doc.Undo();
        doc.CanRedo.ShouldBeTrue();

        doc.RemoveRange([doc.Entities[1].Id], "b");

        doc.CanRedo.ShouldBeFalse();
        doc.UndoDescription.ShouldBe("b");
    }

    [Fact]
    public void Add_NakonUndoa_DobivaSvjezId()
    {
        var doc = Doc(3);
        var oldIds = Ids(doc);
        doc.RemoveRange([doc.Entities[2].Id], "x");
        doc.Undo();

        var added = doc.Add(Line(99));

        oldIds.ShouldNotContain(added.Id);
        Ids(doc).Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public void Kapacitet_StoPrvaRadnjaIzbacujeNajstariju()
    {
        var doc = Doc(CadDocument.HistoryCapacity + 1);
        for (var i = 0; i < CadDocument.HistoryCapacity + 1; i++)
        {
            doc.RemoveRange([doc.Entities[0].Id], "radnja " + i);
        }

        doc.UndoDescription.ShouldBe("radnja " + CadDocument.HistoryCapacity);
        var undone = 0;
        while (doc.CanUndo)
        {
            doc.Undo();
            undone++;
        }

        undone.ShouldBe(CadDocument.HistoryCapacity);
        doc.Entities.Count.ShouldBe(CadDocument.HistoryCapacity);
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Undo_BezPovijesti_Baca()
    {
        var doc = Doc(2);

        Should.Throw<InvalidOperationException>(() => doc.Undo());
        Should.Throw<InvalidOperationException>(() => doc.Redo());
    }

    [Fact]
    public void Undo_OstecenoStanje_BacaBezPromjene_AKorakOstaje()
    {
        var doc = Doc(3);
        var removed = doc.Entities[1];
        doc.RemoveRange([removed.Id], "x");
        var raw = RawEntities(doc);
        raw.Add(removed);
        var revision = doc.Revision;
        var count = doc.Entities.Count;

        Should.Throw<InvalidOperationException>(() => doc.Undo());

        doc.Revision.ShouldBe(revision);
        doc.Entities.Count.ShouldBe(count);
        doc.RemovedEntityCount.ShouldBe(1);
        doc.CanUndo.ShouldBeTrue();
        doc.CanRedo.ShouldBeFalse();

        raw.Remove(removed);
        doc.Undo();
        doc.Entities.Count.ShouldBe(3);
    }

    [Fact]
    public void Redo_OstecenoStanje_BacaBezPromjene_AKorakOstaje()
    {
        var doc = Doc(3);
        var target = doc.Entities[1];
        doc.RemoveRange([target.Id], "x");
        doc.Undo();
        var raw = RawEntities(doc);
        raw.Remove(target);
        var revision = doc.Revision;

        Should.Throw<InvalidOperationException>(() => doc.Redo());

        doc.Revision.ShouldBe(revision);
        doc.Entities.Count.ShouldBe(2);
        doc.CanRedo.ShouldBeTrue();
        doc.CanUndo.ShouldBeFalse();

        raw.Insert(1, target);
        doc.Redo();
        doc.Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void Undo_IznimkaRukovatelja_ModelJeVecDosljedan_IRedoRadi()
    {
        var doc = Doc(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        EventHandler thrower = (_, _) => throw new InvalidOperationException("rukovatelj");
        doc.StateChanged += thrower;

        Should.Throw<InvalidOperationException>(() => doc.Undo()).Message.ShouldBe("rukovatelj");

        doc.StateChanged -= thrower;
        doc.Entities.Count.ShouldBe(3);
        doc.CanUndo.ShouldBeFalse();
        doc.CanRedo.ShouldBeTrue();
        doc.IsDirty.ShouldBeFalse();

        doc.Redo();
        doc.Entities.Count.ShouldBe(2);
    }

    [Fact]
    public void Redo_IznimkaRukovatelja_ModelJeVecDosljedan_IUndoRadi()
    {
        var doc = Doc(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        doc.Undo();
        EventHandler thrower = (_, _) => throw new InvalidOperationException("rukovatelj");
        doc.StateChanged += thrower;

        Should.Throw<InvalidOperationException>(() => doc.Redo()).Message.ShouldBe("rukovatelj");

        doc.StateChanged -= thrower;
        doc.Entities.Count.ShouldBe(2);
        doc.CanRedo.ShouldBeFalse();
        doc.CanUndo.ShouldBeTrue();
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();
        doc.Entities.Count.ShouldBe(3);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void RemoveRange_NedovoljnoProstoraUReviziji_BacaBezPromjene()
    {
        var doc = Doc(3);
        typeof(CadDocument).GetField("_revision", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(doc, long.MaxValue - 1);

        Should.Throw<OverflowException>(() => doc.RemoveRange([doc.Entities[0].Id, doc.Entities[1].Id], "x"));

        doc.Entities.Count.ShouldBe(3);
        doc.Revision.ShouldBe(long.MaxValue - 1);
        doc.RemovedEntityCount.ShouldBe(0);
        doc.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void StateChanged_PodizeSeSamoNaPrijelazuPrljavosti()
    {
        var doc = Doc(3);
        var raised = 0;
        doc.StateChanged += (_, _) => raised++;

        doc.RemoveRange([doc.Entities[0].Id], "a");
        raised.ShouldBe(1);

        doc.RemoveRange([doc.Entities[0].Id], "b");
        raised.ShouldBe(1);

        doc.Undo();
        raised.ShouldBe(1);

        doc.Undo();
        raised.ShouldBe(2);
    }
}
