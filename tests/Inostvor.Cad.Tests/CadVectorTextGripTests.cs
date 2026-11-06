using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Gripovi Vector Texta: 9 točaka na okviru, pomak, proporcionalno mjerilo, rastezanje po osi i crtkani okvir.</summary>
public sealed class CadVectorTextGripTests
{
    private const double Tol = 1e-6;

    private sealed class SquareSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch != 'A')
            {
                return null;
            }

            IReadOnlyList<CadPoint> shape = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([shape], 0.8);
        }
    }

    // Jedno slovo visine 10 i širine 6, donji lijevi kut okvira u (5, 5).
    private static CadVectorTextObject Make()
        => CadVectorTextObject.Create(
            new SquareSource(),
            new CadVectorTextSpec("A", "Fake", 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left),
            "0",
            new CadPoint(5, 5),
            new CadPoint(1, 0),
            new CadPoint(0, 1),
            out _).ShouldNotBeNull() with { Id = 3 };

    [Fact]
    public void Ima_devet_gripova_na_okviru()
    {
        var grips = CadGrips.Of(Make());

        grips.Count.ShouldBe(9);
        grips[0].X.ShouldBe(5, Tol);
        grips[0].Y.ShouldBe(5, Tol);
        grips[2].X.ShouldBe(11, Tol);
        grips[2].Y.ShouldBe(15, Tol);
        grips[8].X.ShouldBe(8, Tol);
        grips[8].Y.ShouldBe(10, Tol);
    }

    [Fact]
    public void Srednji_grip_pomice_cijeli_tekst()
    {
        var t = Make();

        var moved = (CadVectorTextObject)CadGrips.Stretch(t, 8, new CadPoint(18, 20))!;

        moved.Spec.ShouldBe(t.Spec);
        moved.Id.ShouldBe(3);
        moved.Bounds.MinX.ShouldBe(15, Tol);
        moved.Bounds.MinY.ShouldBe(15, Tol);
        (moved.Bounds.MaxY - moved.Bounds.MinY).ShouldBe(10, Tol);
    }

    [Fact]
    public void Kutni_grip_mijenja_mjerilo_proporcionalno_oko_suprotnog_kuta()
    {
        var t = Make();

        // gornji desni kut (11, 15) povučen na (17, 25): suprotni kut (5, 5) ostaje, faktor 2
        var scaled = (CadVectorTextObject)CadGrips.Stretch(t, 2, new CadPoint(17, 25))!;

        scaled.Bounds.MinX.ShouldBe(5, Tol);
        scaled.Bounds.MinY.ShouldBe(5, Tol);
        (scaled.Bounds.MaxX - scaled.Bounds.MinX).ShouldBe(12, Tol);
        (scaled.Bounds.MaxY - scaled.Bounds.MinY).ShouldBe(20, Tol);
        scaled.Spec.ShouldBe(t.Spec);
    }

    [Fact]
    public void Bocni_grip_rasteze_samo_po_jednoj_osi()
    {
        var t = Make();

        // desna strana (11, 10) povučena na (17, 10): širina 6 -> 12, visina ostaje
        var stretched = (CadVectorTextObject)CadGrips.Stretch(t, 5, new CadPoint(17, 10))!;

        stretched.Bounds.MinX.ShouldBe(5, Tol);
        (stretched.Bounds.MaxX - stretched.Bounds.MinX).ShouldBe(12, Tol);
        (stretched.Bounds.MaxY - stretched.Bounds.MinY).ShouldBe(10, Tol);
    }

    [Fact]
    public void Povlacenje_preko_suprotne_strane_nije_dopusteno()
    {
        CadGrips.Stretch(Make(), 2, new CadPoint(2, 2)).ShouldBeNull();
        CadGrips.Stretch(Make(), 5, new CadPoint(2, 10)).ShouldBeNull();
    }

    [Fact]
    public void Rastegnuti_tekst_ostaje_ponovno_izgradiv()
    {
        var t = Make();
        var stretched = (CadVectorTextObject)CadGrips.Stretch(t, 5, new CadPoint(17, 10))!;

        var rebuilt = stretched.Regenerate(new SquareSource(), stretched.Spec, out var failure).ShouldNotBeNull(failure);

        rebuilt.Bounds.MaxX.ShouldBe(stretched.Bounds.MaxX, Tol);
        rebuilt.Bounds.MaxY.ShouldBe(stretched.Bounds.MaxY, Tol);
    }

    [Fact]
    public void Zakrenuti_tekst_ima_gripove_na_zakrenutom_okviru()
    {
        var rotated = (CadVectorTextObject)CadTransforms.Rotate(Make(), new CadPoint(0, 0), Math.PI / 2)!;

        var frame = CadGrips.BoundingFrame(rotated);

        frame.Count.ShouldBe(4);
        var width = Math.Sqrt(Math.Pow(frame[1].X - frame[0].X, 2) + Math.Pow(frame[1].Y - frame[0].Y, 2));
        var height = Math.Sqrt(Math.Pow(frame[3].X - frame[0].X, 2) + Math.Pow(frame[3].Y - frame[0].Y, 2));
        width.ShouldBe(6, Tol);
        height.ShouldBe(10, Tol);
        CadGrips.Of(rotated).Count.ShouldBe(9);
    }

    [Fact]
    public void Okvir_postoji_samo_za_Vector_Text()
    {
        CadGrips.BoundingFrame(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(1, 1))).ShouldBeEmpty();
    }
}
