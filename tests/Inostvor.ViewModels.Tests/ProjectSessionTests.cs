using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ProjectSession (ADR-013 §1): kratkoživući izvor istine. Mutacija zamjenjuje dokument i
/// javlja promjenu; Dispose zatvara sesiju i otpušta pretplate; nakon Dispose mutacije bacaju.
/// </summary>
public sealed class ProjectSessionTests
{
    private static ProjectDocument Doc(string name = "Projekt") => new() { Name = name };

    [Fact]
    public void Ctor_Null_Baca()
        => Should.Throw<ArgumentNullException>(() => new ProjectSession(null!));

    [Fact]
    public void Document_VracaPocetni()
    {
        using var session = new ProjectSession(Doc("A"));
        session.Document.Name.ShouldBe("A");
        session.IsDisposed.ShouldBeFalse();
    }

    [Fact]
    public void Update_ZamjenjujeDokument_IJavlja()
    {
        using var session = new ProjectSession(Doc("A"));
        var raised = 0;
        session.DocumentChanged += (_, _) => raised++;

        session.Update(Doc("B"));

        session.Document.Name.ShouldBe("B");
        raised.ShouldBe(1);
    }

    [Fact]
    public void Mutate_PrimjenjujeFunkciju_IJavlja()
    {
        using var session = new ProjectSession(Doc("A"));
        var raised = 0;
        session.DocumentChanged += (_, _) => raised++;

        session.Mutate(d => d with { Name = "C" });

        session.Document.Name.ShouldBe("C");
        raised.ShouldBe(1);
    }

    [Fact]
    public void Update_Null_Baca()
    {
        using var session = new ProjectSession(Doc());
        Should.Throw<ArgumentNullException>(() => session.Update(null!));
    }

    [Fact]
    public void Dispose_ZatvaraSesiju_MutacijeBacaju()
    {
        var session = new ProjectSession(Doc());
        session.Dispose();

        session.IsDisposed.ShouldBeTrue();
        Should.Throw<ObjectDisposedException>(() => session.Update(Doc("X")));
        Should.Throw<ObjectDisposedException>(() => session.Mutate(d => d));
    }

    [Fact]
    public void Dispose_JeIdempotentan()
    {
        var session = new ProjectSession(Doc());
        session.Dispose();
        Should.NotThrow(session.Dispose);
    }

    [Fact]
    public void IsDirty_PocetnoCist_UpdateGaPrlja_MarkCleanCisti()
    {
        using var session = new ProjectSession(Doc());
        session.IsDirty.ShouldBeFalse();

        session.Update(Doc("B"));
        session.IsDirty.ShouldBeTrue();

        session.MarkClean();
        session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void MarkDirty_PrljaBezZamjeneDokumenta()
    {
        using var session = new ProjectSession(Doc("A"));

        session.MarkDirty();

        session.IsDirty.ShouldBeTrue();
        session.Document.Name.ShouldBe("A");
    }

    [Fact]
    public void Mutate_Prlja()
    {
        using var session = new ProjectSession(Doc());
        session.MarkClean();

        session.Mutate(d => d with { Name = "C" });

        session.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Dispose_OtpustaPretplate()
    {
        var session = new ProjectSession(Doc());
        var raised = 0;
        session.DocumentChanged += (_, _) => raised++;

        session.Dispose();

        // Nakon Dispose nema više notifikacija (a Update ionako baca).
        Should.Throw<ObjectDisposedException>(() => session.Update(Doc("Y")));
        raised.ShouldBe(0);
    }
}
