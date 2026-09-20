using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N4: prijedlog naziva za G-kod LIMA. Lim nema vlastito ime i ne dobiva ga zbog naziva datoteke — sve
/// sastavnice su postojeći podaci. Naziv je uređiv i ne utječe na sadržaj (ADR-032).
/// </summary>
public sealed class GCodeNamingSheetTests
{
    private static readonly DateTime Date = new(2026, 9, 18, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void PuniPodaci_SlazuSveSastavnice()
        => GCodeNaming.SuggestSheet("Ino1", "Plasma 1", "Čelik", 5.0, 2, Date)
            .ShouldBe("Ino1-Plasma1-Čelik-5mm-Lim2-20260918");

    [Fact]
    public void DecimalnaDebljina_IdeInvarijantno()
        => GCodeNaming.SuggestSheet("Ino1", "Plasma", "Čelik", 5.5, 1, Date)
            .ShouldBe("Ino1-Plasma-Čelik-5.5mm-Lim1-20260918");

    /// <summary>Nedostajuće sastavnice se preskaču, kao i u part-varijanti — prijedlog ostaje valjan naziv.</summary>
    [Fact]
    public void BezProjektaIMaterijala_PreskaceIh()
        => GCodeNaming.SuggestSheet("", "Plasma", "", 0.0, 1, Date)
            .ShouldBe("Plasma-Lim1-20260918");

    /// <summary>Znakovi nedopušteni u nazivu datoteke se uklanjaju (isti <c>Clean</c> kao dosad).</summary>
    [Fact]
    public void NedopusteniZnakovi_SeUklanjaju()
        => GCodeNaming.SuggestSheet("Ino/1", "Plasma: 2", "Č elik", 5.0, 3, Date)
            .ShouldBe("Ino1-Plasma2-Čelik-5mm-Lim3-20260918");

    /// <summary>Part-varijanta se NIJE promijenila — dva su prijedloga neovisna.</summary>
    [Fact]
    public void PartVarijanta_NepromijenjenaN4Om()
        => GCodeNaming.Suggest("Ino1", "Poz1", "Standard", Date).ShouldBe("Ino1-Poz1-Standard-20260918");
}
