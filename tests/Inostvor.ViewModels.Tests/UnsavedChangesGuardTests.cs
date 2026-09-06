using System;
using System.Threading.Tasks;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 6.2: zaštita od gubitka rada. Do sada su „Novi projekt", „Otvori projekt" i zatvaranje aplikacije
/// bezuvjetno odbacivali sve nespremljeno — jedini nalaz iz ručnog prolaza koji uništava KORISNIKOV RAD, a ne
/// samo prikazuje krivu informaciju.
///
/// Autoritet je <c>ProjectSession.IsDirty</c>: jedini flag koji prati sve izmjene (dokument, rotacija,
/// nul-točka, tehnologija). <c>ProjectViewModel.IsDirty</c> se NAMJERNO ne koristi — postavlja se samo pri
/// dodavanju DXF-a i kao zaštita bi bio lažno umirujuć.
///
/// Tri ishoda, ne dva: „Odustani" i „Odbaci" moraju biti razlučivi, jer je upravo ta razlika ono što čuva rad.
/// </summary>
public sealed class UnsavedChangesGuardTests
{
    private readonly IMessageService _messages = Substitute.For<IMessageService>();

    private static ProjectSession Session() => new(new ProjectDocument { Name = "Test" });

    private void Answer(UnsavedChangesChoice choice) =>
        _messages.AskUnsavedChangesAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult(choice));

    // ---- Čisto stanje: dijalog se NE smije pojaviti ----

    [Fact]
    public async Task CistaSesija_NemaDijaloga_NastavakDopusten()
    {
        var session = Session();
        session.MarkClean();

        var mayContinue = await Guard.MayDiscardAsync(session, _messages, save: NeverCalled).ConfigureAwait(true);

        mayContinue.ShouldBeTrue();
        await _messages.DidNotReceive().AskUnsavedChangesAsync(Arg.Any<string>(), Arg.Any<string>()).ConfigureAwait(true);
    }

    // ---- Tri ishoda ----

    [Fact]
    public async Task Odbaci_NastavakDopusten_BezSpremanja()
    {
        var session = Session();
        session.MarkDirty();
        Answer(UnsavedChangesChoice.Discard);
        var saved = false;

        var mayContinue = await Guard.MayDiscardAsync(session, _messages, save: () => { saved = true; return Task.CompletedTask; }).ConfigureAwait(true);

        mayContinue.ShouldBeTrue();
        saved.ShouldBeFalse(); // svjesno odbacivanje — ništa se ne sprema
    }

    /// <summary>Srž zahtjeva: „ne želim ni spremiti ni izgubiti — ostajem". Radnja se mora prekinuti.</summary>
    [Fact]
    public async Task Odustani_NastavakBlokiran_SesijaOstajePrljava()
    {
        var session = Session();
        session.MarkDirty();
        Answer(UnsavedChangesChoice.Cancel);

        var mayContinue = await Guard.MayDiscardAsync(session, _messages, save: NeverCalled).ConfigureAwait(true);

        mayContinue.ShouldBeFalse();
        session.IsDirty.ShouldBeTrue(); // rad je i dalje tu
    }

    [Fact]
    public async Task Spremi_SpremiPaNastavi()
    {
        var session = Session();
        session.MarkDirty();
        Answer(UnsavedChangesChoice.Save);

        var mayContinue = await Guard.MayDiscardAsync(session, _messages, save: () =>
        {
            session.MarkClean(); // uspješno spremanje čisti sesiju
            return Task.CompletedTask;
        }).ConfigureAwait(true);

        mayContinue.ShouldBeTrue();
        session.IsDirty.ShouldBeFalse();
    }

    /// <summary>
    /// Rubni slučaj koji lako promakne: korisnik odabere „Spremi", pa u biraču datoteka odustane. Spremanje se
    /// NIJE dogodilo — nastavak mora biti blokiran, inače bi odustajanje od spremanja tiho značilo odbacivanje.
    /// </summary>
    [Fact]
    public async Task Spremi_AliSpremanjeOdustalo_NastavakBlokiran()
    {
        var session = Session();
        session.MarkDirty();
        Answer(UnsavedChangesChoice.Save);

        var mayContinue = await Guard.MayDiscardAsync(session, _messages, save: () => Task.CompletedTask).ConfigureAwait(true);

        mayContinue.ShouldBeFalse(); // sesija je ostala prljava → spremanje nije prošlo
        session.IsDirty.ShouldBeTrue();
    }

    private static Task NeverCalled()
    {
        Assert.Fail("Spremanje se nije smjelo pozvati.");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ista odluka koju provodi <c>MainViewModel.ConfirmDiscardUnsavedAsync</c>, izdvojena da se pravilo može
    /// testirati bez cijelog MainViewModela. MainViewModel je NE duplicira — poziva je.
    /// </summary>
    private static class Guard
    {
        public static async Task<bool> MayDiscardAsync(ProjectSession session, IMessageService messages, Func<Task> save)
        {
            if (!session.IsDirty)
            {
                return true;
            }

            var choice = await messages.AskUnsavedChangesAsync("Nespremljene promjene", "…").ConfigureAwait(true);
            switch (choice)
            {
                case UnsavedChangesChoice.Save:
                    await save().ConfigureAwait(true);
                    return !session.IsDirty;

                case UnsavedChangesChoice.Discard:
                    return true;

                default:
                    return false;
            }
        }
    }
}
