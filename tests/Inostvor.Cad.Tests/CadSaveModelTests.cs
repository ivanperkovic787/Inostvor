using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>MarkSavedTo (atomarno vezanje + spremljena revizija) i StateChanged (kada i s kojim stanjem se podiže).</summary>
public sealed class CadSaveModelTests
{
    private const string Hash = "ab12";

    private static string Full(string name) => Path.Combine(Path.GetTempPath(), name);

    /// <summary>Cist dokument sa slojem "0" (Add trazi postojeci sloj).</summary>
    private static CadDocument Empty()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("0"));
        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static CadDocument DocWithLine()
    {
        var doc = Empty();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        return doc;
    }

    [Fact]
    public void NoviDokument_NijeVezan()
    {
        var doc = new CadDocument(Full("izvor.dxf"));

        doc.FilePath.ShouldBeNull();
        doc.FileSha256.ShouldBeNull();
        doc.SourcePath.ShouldBe(Full("izvor.dxf"));
    }

    [Fact]
    public void MarkSavedTo_Atomarno_VezePutanjuHashIReviziju()
    {
        var doc = DocWithLine();

        doc.MarkSavedTo(Full("radna.dxf"), doc.Revision, Hash);

        doc.FilePath.ShouldBe(Path.GetFullPath(Full("radna.dxf")));
        doc.FileSha256.ShouldBe(Hash);
        doc.SavedRevision.ShouldBe(doc.Revision);
        doc.IsDirty.ShouldBeFalse();
        doc.SourcePath.ShouldBeNull("izvor se ne dira");
    }

    [Fact]
    public void MarkSavedTo_ZastarjelaRevizija_VezePutanju_AliDokumentOstajeDirty_SpremljenaJeSamoZapisanaRevizija()
    {
        var doc = DocWithLine();
        var written = doc.Revision;
        doc.Add(new CadLine(0, "0", new CadPoint(5, 5), new CadPoint(6, 6))); // izmjena tijekom zapisa

        doc.MarkSavedTo(Full("radna.dxf"), written, Hash);

        doc.FilePath.ShouldNotBeNull();
        doc.SavedRevision.ShouldBe(written);
        doc.Revision.ShouldBe(written + 1);
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void MarkSavedTo_NevaljanUlaz_NeMijenjaNista_INePodizeDogadaj()
    {
        var doc = DocWithLine();
        var raised = 0;
        doc.StateChanged += (_, _) => raised++;

        Should.Throw<ArgumentOutOfRangeException>(() => doc.MarkSavedTo(Full("a.dxf"), doc.Revision + 1, Hash));
        Should.Throw<ArgumentOutOfRangeException>(() => doc.MarkSavedTo(Full("a.dxf"), -1, Hash));
        Should.Throw<ArgumentException>(() => doc.MarkSavedTo(" ", doc.Revision, Hash));
        Should.Throw<ArgumentException>(() => doc.MarkSavedTo(Full("a.dxf"), doc.Revision, " "));

        doc.FilePath.ShouldBeNull();
        doc.FileSha256.ShouldBeNull();
        doc.IsDirty.ShouldBeTrue();
        raised.ShouldBe(0);
    }

    [Fact]
    public void StateChanged_PodizeSeSamoNaPrijelazu_INikadSPolovicnimStanjem()
    {
        var doc = Empty();
        var seen = new List<(bool Dirty, string? Path, long Saved)>();
        doc.StateChanged += (_, _) => seen.Add((doc.IsDirty, doc.FilePath, doc.SavedRevision));

        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));      // cist -> dirty: dogadaj
        doc.Add(new CadLine(0, "0", new CadPoint(2, 2), new CadPoint(3, 3)));      // vec dirty: bez dogadaja
        seen.Count.ShouldBe(1);
        seen[0].ShouldBe((true, null, 0L));

        doc.MarkSavedTo(Full("radna.dxf"), doc.Revision, Hash);                    // dirty -> cist + vezan: JEDAN dogadaj, dosljedno stanje
        seen.Count.ShouldBe(2);
        seen[1].Dirty.ShouldBeFalse();
        seen[1].Path.ShouldBe(Path.GetFullPath(Full("radna.dxf")));
        seen[1].Saved.ShouldBe(doc.Revision);

        doc.MarkSavedTo(Full("radna.dxf"), doc.Revision, Hash);                    // nista se ne mijenja: bez dogadaja
        doc.MarkSaved(doc.Revision);
        seen.Count.ShouldBe(2);
    }

    [Fact]
    public void StateChanged_PromjenaSamoPutanje_PodizeDogadaj()
    {
        var doc = DocWithLine();
        doc.MarkSavedTo(Full("a.dxf"), doc.Revision, Hash);
        var raised = 0;
        doc.StateChanged += (_, _) => raised++;

        doc.MarkSavedTo(Full("b.dxf"), doc.Revision, Hash);

        raised.ShouldBe(1);
        doc.FilePath.ShouldBe(Path.GetFullPath(Full("b.dxf")));
    }

    [Fact]
    public void StateChanged_ZastarjelaRevizija_NikadNePrikazujeSpremljenoStanje()
    {
        var doc = DocWithLine();
        var written = doc.Revision;
        doc.Add(new CadLine(0, "0", new CadPoint(5, 5), new CadPoint(6, 6)));
        var dirtyDuringEvent = new List<bool>();
        doc.StateChanged += (_, _) => dirtyDuringEvent.Add(doc.IsDirty);

        doc.MarkSavedTo(Full("radna.dxf"), written, Hash);

        dirtyDuringEvent.ShouldBe([true]);
    }

    [Fact]
    public void StateChanged_IznimkaObradivaca_PropagiraTekNakonDosljednePromjene()
    {
        var doc = Empty();
        var before = doc.Revision;
        doc.StateChanged += (_, _) => throw new InvalidOperationException("obradivac");

        Should.Throw<InvalidOperationException>(() => doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1))));

        doc.Entities.Count.ShouldBe(1);
        doc.Revision.ShouldBe(before + 1);
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Evidencija_NeDizeDogadaj()
    {
        var doc = Empty();
        var raised = 0;
        doc.StateChanged += (_, _) => raised++;

        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "A", "x"));
        doc.AddWarning("w");
        doc.RegisterEntityAttributeLoss(["boja"]);
        doc.RegisterLayerAttributeLoss("tip linije sloja");

        raised.ShouldBe(0);
    }
}
