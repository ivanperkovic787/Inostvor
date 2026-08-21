using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Editor biblioteke tehnologija: odabir → učitavanje u editabilni omotač, uređivanje
/// polja (uklj. nova cut-chart polja) → spremanje gradi record čuvajući identitet i
/// polja koja editor ne izlaže. Logika je u ViewModelu (testabilno, bez XAML-a).
/// </summary>
public sealed class TechnologyLibraryViewModelTests
{
    private sealed class FakeRepo : ITechnologyRepository
    {
        private readonly List<TechnologyEntry> _items = [];

        public IReadOnlyList<TechnologyEntry> GetAll() => _items.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        public void Save(TechnologyEntry entry)
        {
            _items.RemoveAll(e => e.Id == entry.Id);
            _items.Add(entry);
        }

        public void Delete(Guid id) => _items.RemoveAll(e => e.Id == id);

        public void Seed(TechnologyEntry entry) => _items.Add(entry);

#pragma warning disable CS0067 // test-fake: event dio sučelja, ne okida se
        public event EventHandler? Changed;
#pragma warning restore CS0067
    }

    [Fact]
    public void New_KreiraEditor_SDefaultima()
    {
        var vm = new TechnologyLibraryViewModel(new FakeRepo());

        vm.NewCommand.Execute(null);

        vm.HasEditor.ShouldBeTrue();
        vm.Editor!.Name.ShouldBe("Nova tehnologija");
        vm.Editor.PierceHeight.ShouldBe(3.8);   // cut-chart default
        vm.Editor.CutHeight.ShouldBe(1.5);
        vm.Editor.ThcEnabled.ShouldBeTrue();
    }

    [Fact]
    public void Save_PersistiraSvaUredenaPolja()
    {
        var repo = new FakeRepo();
        var vm = new TechnologyLibraryViewModel(repo);

        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Steel 2 mm";
        vm.Editor.Material = "S235";
        vm.Editor.ThicknessMm = 2.0;
        vm.Editor.Amperage = 45;
        vm.Editor.KerfWidth = 1.3;
        vm.Editor.PierceHeight = 3.2;
        vm.Editor.CutHeight = 1.2;
        vm.Editor.ThcEnabled = false;
        vm.SaveCommand.Execute(null);

        var saved = repo.GetAll().ShouldHaveSingleItem();
        saved.Name.ShouldBe("Steel 2 mm");
        saved.Material.ShouldBe("S235");
        saved.ThicknessMm.ShouldBe(2.0);
        saved.Amperage.ShouldBe(45);
        saved.Settings.KerfWidth.ShouldBe(1.3);
        saved.Settings.PierceHeight.ShouldBe(3.2);
        saved.Settings.CutHeight.ShouldBe(1.2);
        saved.Settings.ThcEnabled.ShouldBeFalse();
    }

    [Fact]
    public void OdabirEntry_UcitavaUEditor()
    {
        var repo = new FakeRepo();
        var entry = new TechnologyEntry
        {
            Name = "Alu 4 mm",
            Amperage = 65,
            Settings = TechnologySettings.Default with { KerfWidth = 1.8, PierceHeight = 4.5 },
        };
        repo.Seed(entry);
        var vm = new TechnologyLibraryViewModel(repo);

        vm.SelectedEntry = vm.Entries.Single(e => e.Id == entry.Id);

        vm.HasEditor.ShouldBeTrue();
        vm.Editor!.Amperage.ShouldBe(65);
        vm.Editor.KerfWidth.ShouldBe(1.8);
        vm.Editor.PierceHeight.ShouldBe(4.5);
    }

    [Fact]
    public void ToEntry_CuvaIdentitetINeizlozenaPolja()
    {
        // Editor ne izlaže RapidRate ni Id — moraju preživjeti uređivanje.
        var entry = new TechnologyEntry
        {
            Name = "X",
            Settings = TechnologySettings.Default with { RapidRate = 12345.0 },
        };
        var editor = new TechnologyEditorViewModel(entry);
        editor.KerfWidth = 2.5;

        var result = editor.ToEntry();

        result.Id.ShouldBe(entry.Id);                       // identitet očuvan
        result.Settings.RapidRate.ShouldBe(12345.0);        // neizloženo polje očuvano
        result.Settings.KerfWidth.ShouldBe(2.5);            // uređeno polje primijenjeno
    }

    [Fact]
    public void Save_PaUredi_UpsertPoIstomIdu_BezDuplikata()
    {
        var repo = new FakeRepo();
        var vm = new TechnologyLibraryViewModel(repo);

        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Steel 3 mm";
        vm.SaveCommand.Execute(null);

        // Nakon spremanja editor je re-učitan iz persistiranog zapisa; izmijeni i spremi opet.
        vm.Editor!.FeedRate = 2200;
        vm.SaveCommand.Execute(null);

        var all = repo.GetAll();
        all.Count.ShouldBe(1);                    // isti Id → update, ne duplikat
        all[0].Settings.FeedRate.ShouldBe(2200);
    }

    [Fact]
    public void Delete_UklanjaIzRepozitorija()
    {
        var repo = new FakeRepo();
        var vm = new TechnologyLibraryViewModel(repo);
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Za brisanje";
        vm.SaveCommand.Execute(null);

        vm.DeleteCommand.Execute(null);

        repo.GetAll().ShouldBeEmpty();
        vm.HasEditor.ShouldBeFalse();
    }
}
