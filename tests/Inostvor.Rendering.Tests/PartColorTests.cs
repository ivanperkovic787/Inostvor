using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// Nesting N1: boja pozicije. Tri svojstva koja aplikacija stvarno koristi — stabilnost, razlikovanje i
/// kontrast. Sva tri su tiha: da ijedno otkaže, aplikacija bi se i dalje pokretala, samo bi popis i lim
/// pokazivali različite boje ili bi pozicija nestala na svijetloj podlozi.
/// </summary>
public sealed class PartColorTests
{
    /// <summary>
    /// Popis u Nestingu i raspored na limu grade se neovisno. Da boja nije funkcija samo `Part.Id`, isti
    /// dio bi na ta dva mjesta izgledao drukčije i vizualna veza koju cijela odluka nosi bi pala.
    /// </summary>
    [Fact]
    public void IstiDio_IstaBoja()
    {
        var id = Guid.NewGuid();

        PartColor.For(id).ShouldBe(PartColor.For(id));
    }

    /// <summary>
    /// Zlatni kut postoji da susjedne pozicije ne dobiju sličnu nijansu. Ovo je donja granica: barem se
    /// moraju razlikovati.
    /// </summary>
    [Fact]
    public void RazlicitiDijelovi_RazliciteBoje()
    {
        var boje = Enumerable.Range(0, 50).Select(_ => PartColor.For(Guid.NewGuid())).ToList();

        boje.Distinct().Count().ShouldBeGreaterThan(40);
    }

    /// <summary>
    /// Zahtjev „samo ne bijelu radi kontrasta". Ispunjen je KONSTRUKCIJOM — fiksni S = 62 %, L = 58 % —
    /// a ne provjerom u kodu. Ovaj test čuva tu konstrukciju: tko god kasnije dirne zasićenje ili
    /// svjetlinu, ovdje će puknuti prije nego što pozicije poblijede.
    /// </summary>
    [Fact]
    public void NikadBijela_NitiBlijeda()
    {
        foreach (var boja in Enumerable.Range(0, 200).Select(_ => PartColor.For(Guid.NewGuid(), 0xFF)))
        {
            var min = Math.Min(boja.Red, Math.Min(boja.Green, boja.Blue));
            var max = Math.Max(boja.Red, Math.Max(boja.Green, boja.Blue));

            max.ShouldBeLessThan((byte)0xF0);        // nije bijela ni gotovo-bijela
            (max - min).ShouldBeGreaterThan(40);     // ima stvarnu nijansu, nije siva
        }
    }
}
