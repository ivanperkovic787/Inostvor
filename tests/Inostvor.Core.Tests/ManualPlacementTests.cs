using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N5.3: <see cref="ManualPlacement.NextFreeCorner"/> — smještaj jednog ručno dodanog komada (gabaritno, 0°):
/// geometrijsko sidro reda, pomak preko zauzetog, novi red iznad svega, razmak i margina, „označiti, ne braniti".
/// </summary>
public sealed class ManualPlacementTests
{
    private const double S = 5.0;

    private static readonly Aabb Ploha = new(10, 10, 990, 490);

    [Fact]
    public void PrazanLim_KutKorisnePlohe()
        => ManualPlacement.NextFreeCorner(Ploha, [], 100, 100, S).ShouldBe(new Point2(10, 10));

    [Fact]
    public void DesnoOdSidra_UzTocnoRazmak()
        => ManualPlacement.NextFreeCorner(Ploha, [new Aabb(10, 10, 110, 110)], 100, 100, S).ShouldBe(new Point2(115, 10));

    [Fact]
    public void NultiRazmak_DodirJeDopusten()
        => ManualPlacement.NextFreeCorner(Ploha, [new Aabb(10, 10, 110, 110)], 100, 100, 0).ShouldBe(new Point2(110, 10));

    [Fact]
    public void NegativanRazmak_TretiraSeKaoNula()
        => ManualPlacement.NextFreeCorner(Ploha, [new Aabb(10, 10, 110, 110)], 100, 100, -3).ShouldBe(new Point2(110, 10));

    /// <summary>Sidro je najviši red (najveći MinY), ne zadnji u listi.</summary>
    [Fact]
    public void Sidro_NajvisiRed()
    {
        Aabb[] prepreke = [new(10, 115, 110, 215), new(10, 10, 110, 110), new(115, 10, 215, 110)];
        ManualPlacement.NextFreeCorner(Ploha, prepreke, 100, 100, S).ShouldBe(new Point2(115, 115));
    }

    /// <summary>Isti red: sidro je najdesniji; redoslijed liste (= redoslijed rezanja) ne mijenja rezultat.</summary>
    [Fact]
    public void Sidro_NeOvisiORedoslijeduListe()
    {
        Aabb[] prepreke = [new(115, 10, 215, 110), new(10, 10, 110, 110)];
        var naprijed = ManualPlacement.NextFreeCorner(Ploha, prepreke, 100, 100, S);
        var unatrag = ManualPlacement.NextFreeCorner(Ploha, [.. Enumerable.Reverse(prepreke)], 100, 100, S);

        naprijed.ShouldBe(new Point2(220, 10));
        unatrag.ShouldBe(naprijed);
    }

    /// <summary>Desno od sidra stoji viši komad iz nižeg reda — preskače se do prvog valjanog mjesta.</summary>
    [Fact]
    public void ZauzetoDesnoOdSidra_PreskaceSe()
    {
        Aabb[] prepreke = [new(10, 200, 110, 300), new(100, 150, 300, 400)];
        ManualPlacement.NextFreeCorner(Ploha, prepreke, 100, 100, S).ShouldBe(new Point2(305, 200));
    }

    /// <summary>Susjed udaljen TOČNO razmak je dopušten (nije sukob).</summary>
    [Fact]
    public void SusjedNaTocnoRazmaku_NijeSukob()
    {
        Aabb[] prepreke = [new(10, 200, 110, 300), new(220, 150, 320, 400)];
        ManualPlacement.NextFreeCorner(Ploha, prepreke, 100, 100, S).ShouldBe(new Point2(115, 200));
    }

    [Fact]
    public void RedPun_NoviRedIznadSvega()
    {
        var uska = new Aabb(10, 10, 200, 990);
        Aabb[] prepreke = [new(10, 10, 110, 110), new(120, 10, 180, 300)];
        ManualPlacement.NextFreeCorner(uska, prepreke, 100, 100, S).ShouldBe(new Point2(10, 305));
    }

    /// <summary>Nema mjesta ni u novom redu → ipak se vraća kandidat novog reda (komad se postavlja i označava).</summary>
    [Fact]
    public void NemaMjesta_VracaKandidatNovogReda()
    {
        var mala = new Aabb(10, 10, 150, 150);
        ManualPlacement.NextFreeCorner(mala, [new Aabb(10, 10, 110, 110)], 100, 100, S).ShouldBe(new Point2(10, 115));
    }

    /// <summary>Lim manji od dvostruke margine: degenerirana ploha — prvi komad u njen kut, sljedeći u novi red.</summary>
    [Fact]
    public void DegeneriranaPloha_NeRusiSe()
    {
        var tocka = new Aabb(10, 10, 10, 10);
        ManualPlacement.NextFreeCorner(tocka, [], 100, 100, S).ShouldBe(new Point2(10, 10));
        ManualPlacement.NextFreeCorner(tocka, [new Aabb(10, 10, 110, 110)], 100, 100, S).ShouldBe(new Point2(10, 115));
    }

    /// <summary>Novi komad viši od preostale visine u redu sidra ide u novi red, ne preko gornjeg ruba.</summary>
    [Fact]
    public void RedSidraPrenizak_IdeUNoviRed()
    {
        var niska = new Aabb(10, 10, 990, 200);
        ManualPlacement.NextFreeCorner(niska, [new Aabb(10, 120, 110, 170)], 50, 100, S).ShouldBe(new Point2(10, 175));
    }

    // ---- N5.3e: prelijevanje izvan lima prati širinu lima -------------------------------------------------

    private static readonly Aabb MalaPloha = new(10, 10, 250, 150);

    /// <summary>Sidro viri iznad lima: sljedeći komad ide desno od njega (red prelijevanja), ne u novi red.</summary>
    [Fact]
    public void Prelijevanje_PratiSirinuLima()
    {
        Aabb[] prepreke = [new(10, 10, 110, 110), new(115, 10, 215, 110), new(10, 115, 110, 215)];
        ManualPlacement.NextFreeCorner(MalaPloha, prepreke, 100, 100, S).ShouldBe(new Point2(115, 115));
    }

    /// <summary>Red prelijevanja pun po širini → novi red iznad svega.</summary>
    [Fact]
    public void Prelijevanje_PunRed_NoviRed()
    {
        Aabb[] prepreke = [new(10, 10, 110, 110), new(115, 10, 215, 110), new(10, 115, 110, 215), new(115, 115, 215, 215)];
        ManualPlacement.NextFreeCorner(MalaPloha, prepreke, 100, 100, S).ShouldBe(new Point2(10, 220));
    }

    /// <summary>Komad širi od plohe ne može u red prelijevanja → novi red (jedino moguće).</summary>
    [Fact]
    public void Prelijevanje_KomadSiriOdPlohe_NoviRed()
    {
        Aabb[] prepreke = [new(10, 10, 110, 110), new(10, 115, 110, 215)];
        ManualPlacement.NextFreeCorner(MalaPloha, prepreke, 300, 100, S).ShouldBe(new Point2(10, 220));
    }

    /// <summary>U redu prelijevanja i dalje vrijedi razmak i preskakanje zauzetog.</summary>
    [Fact]
    public void Prelijevanje_PreskaceZauzeto()
    {
        Aabb[] prepreke = [new(10, 10, 110, 110), new(10, 115, 60, 215), new(65, 100, 120, 300)];
        ManualPlacement.NextFreeCorner(MalaPloha, prepreke, 100, 100, S).ShouldBe(new Point2(125, 115));
    }
}
