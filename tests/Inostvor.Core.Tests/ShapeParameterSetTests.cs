using Inostvor.Core.Abstractions;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-017: ShapeParameterSet je nepromjenjiv, numerički skup vrijednosti — dom defaulta/validacije
/// i (kompatibilan) ulaz u fingerprint. Get/With/FromDefaults se ponašaju deterministički.
/// </summary>
public sealed class ShapeParameterSetTests
{
    private static readonly ShapeParameterDefinition[] Defs =
    [
        new() { Key = "outer", DisplayName = "Vanjski promjer", Type = ParameterType.Length, Unit = "mm", Default = 100 },
        new() { Key = "holes", DisplayName = "Broj rupa", Type = ParameterType.Count, Default = 4 },
    ];

    [Fact]
    public void Get_VracaVrijednostIliFallback()
    {
        var set = new ShapeParameterSet(new Dictionary<string, double> { ["outer"] = 120 });

        set.Get("outer", 0).ShouldBe(120);
        set.Get("inner", 50).ShouldBe(50); // nema ključa → fallback
        set.Contains("outer").ShouldBeTrue();
        set.Contains("inner").ShouldBeFalse();
    }

    [Fact]
    public void With_VracaNoviSkup_IzvorniNetaknut()
    {
        var original = new ShapeParameterSet(new Dictionary<string, double> { ["outer"] = 100 });

        var changed = original.With("outer", 200);

        changed.Get("outer", 0).ShouldBe(200);
        original.Get("outer", 0).ShouldBe(100); // nepromjenjivost
    }

    [Fact]
    public void FromDefaults_KoristiDefaultVrijednostiDefinicija()
    {
        var set = ShapeParameterSet.FromDefaults(Defs);

        set.Get("outer", -1).ShouldBe(100);
        set.Get("holes", -1).ShouldBe(4);
        set.Values.Count.ShouldBe(2);
    }

    [Fact]
    public void Ctor_KopiraIzvor_NaknadnaPromjenaNeUtjece()
    {
        var source = new Dictionary<string, double> { ["outer"] = 100 };
        var set = new ShapeParameterSet(source);

        source["outer"] = 999; // mijenjamo izvorni dictionary NAKON konstrukcije

        set.Get("outer", 0).ShouldBe(100); // skup je zadržao svoju kopiju
    }

    [Fact]
    public void Empty_JePrazan()
        => ShapeParameterSet.Empty.Values.ShouldBeEmpty();
}
