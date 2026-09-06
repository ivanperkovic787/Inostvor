using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Nalaz 3.1 (ručni prolaz 2026-09-03): spremanje tehnologije s praznim brojčanim poljem RUŠILO je aplikaciju —
/// prazan <c>NumberBox</c> daje <c>double.NaN</c>, a <c>JsonSerializer</c> ga ne može zapisati
/// (<see cref="ArgumentException"/> „positive and negative infinity cannot be written as valid JSON").
///
/// Ovo je JEDINA (Core) validacija uređivanja tehnologije — isti obrazac kao
/// <see cref="ConditionRuleDefValidator"/>: pravila žive u domeni, VM ih samo izlaže i gejta Spremi.
///
/// OPSEG: samo polja koja editor IZLAŽE. Polja koja se prenose nepromijenjena iz izvornika (RapidRate,
/// tolerancije, CutOrderStrategyId) NAMJERNO se ne validiraju — korisnik ih ne može ispraviti u UI-ju, pa bi
/// greška na njima trajno zaključala Spremi bez izlaza.
/// </summary>
public sealed class TechnologyEntryValidatorTests
{
    /// <summary>Valjana polazna točka: svako pojedino polje se onda kvari zasebno.</summary>
    private static TechnologyEntry Valid() => new()
    {
        Name = "Čelik 3 mm",
        ThicknessMm = 3.0,
        Amperage = 45.0,
        Settings = TechnologySettings.Default, // Kerf 1.5, Feed 750, PierceTime 0.6, visine 3.8/1.5, leadovi 4/2, overcut 0
    };

    private static ValidationResult Check(TechnologyEntry entry) => TechnologyEntryValidator.Validate(entry);

    /// <summary>Postavi JEDNO brojčano polje na zadanu vrijednost. Imena su ista kao oznake u editoru.</summary>
    private static TechnologyEntry With(string field, double value)
    {
        var e = Valid();
        var s = e.Settings;
        return field switch
        {
            "Debljina" => e with { ThicknessMm = value },
            "Amperaža" => e with { Amperage = value },
            "Kerf" => e with { Settings = s with { KerfWidth = value } },
            "Feed" => e with { Settings = s with { FeedRate = value } },
            "PierceDelay" => e with { Settings = s with { PierceTime = value } },
            "PierceVisina" => e with { Settings = s with { PierceHeight = value } },
            "CutVisina" => e with { Settings = s with { CutHeight = value } },
            "UlazDuljina" => e with { Settings = s with { LeadInLength = value } },
            "IzlazDuljina" => e with { Settings = s with { LeadOutLength = value } },
            "Overcut" => e with { Settings = s with { OvercutLength = value } },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Nepoznato polje u testnoj tablici."),
        };
    }

    /// <summary>
    /// Sva brojčana polja koja editor izlaže — ista lista kao 10 <c>NumberBox</c>-eva u TechnologyLibraryView.xaml.
    /// Ako se u editor doda novo brojčano polje, ono MORA doći i ovamo; inače se ista klasa kvara vrati na mala vrata.
    /// </summary>
    public static TheoryData<string> SvaBrojcanaPolja => new()
    {
        "Debljina", "Amperaža", "Kerf", "Feed", "PierceDelay",
        "PierceVisina", "CutVisina", "UlazDuljina", "IzlazDuljina", "Overcut",
    };

    // ---- Jezgra nalaza 3.1: NIJEDNO polje ne smije propustiti NaN ----

    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void PraznoPolje_NaN_JeNevaljano(string field)
        => Check(With(field, double.NaN)).IsValid.ShouldBeFalse();

    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void Beskonacno_JeNevaljano(string field)
    {
        Check(With(field, double.PositiveInfinity)).IsValid.ShouldBeFalse();
        Check(With(field, double.NegativeInfinity)).IsValid.ShouldBeFalse();
    }

    /// <summary>Poruka mora imenovati POLJE — inače korisnik ne zna gdje je prazno.</summary>
    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void PorukaNijeGenericka(string field)
        => Check(With(field, double.NaN)).FirstMessage.ShouldNotBeNullOrWhiteSpace();

    // ---- Predznak ----

    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void NegativnaVrijednost_JeNevaljana(string field)
        => Check(With(field, -1.0)).IsValid.ShouldBeFalse();

    // ---- Nula: dopuštena samo tamo gdje ima značenje ----

    /// <summary>Odluka korisnika: debljina 0 i feed 0 nemaju korisno značenje u tehnologiji rezanja.</summary>
    [Theory]
    [InlineData("Debljina")]
    [InlineData("Feed")]
    public void Nula_NijeDopustena_ZaDebljinuIFeed(string field)
        => Check(With(field, 0.0)).IsValid.ShouldBeFalse();

    /// <summary>Overcut 0 = isključeno; amperaža/kerf 0 su legitimni za procese koji ih ne koriste.</summary>
    [Theory]
    [InlineData("Amperaža")]
    [InlineData("Kerf")]
    [InlineData("PierceDelay")]
    [InlineData("PierceVisina")]
    [InlineData("CutVisina")]
    [InlineData("UlazDuljina")]
    [InlineData("IzlazDuljina")]
    [InlineData("Overcut")]
    public void Nula_JeDopustena_ZaOstalaPolja(string field)
        => Check(With(field, 0.0)).IsValid.ShouldBeTrue();

    // ---- Naziv ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void PrazanNaziv_JeNevaljan(string name)
        => Check(Valid() with { Name = name }).IsValid.ShouldBeFalse();

    // ---- Valjano stanje ----

    [Fact]
    public void PopunjenaTehnologija_JeValjana()
    {
        var result = Check(Valid());

        result.IsValid.ShouldBeTrue();
        result.FirstMessage.ShouldBeEmpty();
    }

    /// <summary>Zadane postavke MORAJU proći — inače se ne bi moglo spremiti ništa novo.</summary>
    [Fact]
    public void ZadanePostavke_UzDebljinuIFeed_Prolaze()
        => Check(new TechnologyEntry { Name = "X", ThicknessMm = 1.0 }).IsValid.ShouldBeTrue();

    /// <summary>Svaka greška se prijavljuje zasebno — korisnik vidi koliko ih ima, ne samo prvu.</summary>
    [Fact]
    public void ViseGresaka_SePrijavljujeZasebno()
    {
        var entry = Valid() with { Name = "", ThicknessMm = double.NaN };
        entry = entry with { Settings = entry.Settings with { FeedRate = -5.0 } };

        Check(entry).Errors.Count.ShouldBe(3);
    }

    /// <summary>Validator NE dira polja koja editor ne izlaže — ona bi trajno zaključala Spremi bez izlaza.</summary>
    [Fact]
    public void NeIzlozenaPolja_SeNeValidiraju()
    {
        var entry = Valid();
        entry = entry with { Settings = entry.Settings with { RapidRate = -1.0 } };

        Check(entry).IsValid.ShouldBeTrue();
    }
}
