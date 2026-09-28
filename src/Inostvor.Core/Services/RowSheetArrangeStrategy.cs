using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.2a: deterministički raspored po REDOVIMA nad jednim postojećim limom.
///
/// <para><b>Zaključane odluke</b> (docs/design/N5-2-ARRANGE-INPUT.md, inventar N5.2a):</para>
/// <list type="bullet">
///   <item>interni poredak slaganja: <c>maxSide</c> ↓, <c>minSide</c> ↓, <c>Placement.Id</c> — FFD
///     heuristika. <c>Placement.Id</c> nije smislen poredak nego samo determinističan, i to je cijela
///     njegova svrha;</item>
///   <item><b>izlazni poredak liste je ORIGINALNI</b>, jer je on autoritet redoslijeda rezanja. Interni
///     poredak je samo heuristika i ne smije se preliti u rezultat;</item>
///   <item>rotacije se ispituju točno redom iz <c>AllowedRotationsDegrees</c> — poredak u profilu je
///     poredak preferencije, pa se ne sortira;</item>
///   <item>kandidati po komadu: <c>(cursorX, redY)</c> u tekućem redu, pa <c>(lijevi rub, noviRedY)</c>;</item>
///   <item>novi red: <b>maksimalni Y svih dosad postavljenih</b> + razmak, ne samo zadnjeg reda — inače
///     se redovi preklapaju kad su komadi različitih visina (VM je tu grešku već platio);</item>
///   <item>položaj se izvodi: <c>Position = željeniKut − OrientedBounds.Min</c>, nikad izravno;</item>
///   <item>razmak je euklidska udaljenost između gabarita ≥ <c>SpacingBetweenPartsMm</c>; prema rubu lima
///     razmaka NEMA (za to služi margina, već ugrađena u <c>UsableSheetBounds</c>).</item>
/// </list>
///
/// <para><b>Kandidat je vanjska petlja, rotacija unutarnja.</b> Ovo inventar nije izrijekom razrješio, pa
/// stoji zapisano: kandidati su uređeni po (Y ↑, X ↑), što JE bottom-left kriterij, i on je primaran.
/// Da je rotacija vanjska, preferirana rotacija mogla bi pobijediti niži Y — dakle komad bi otvorio novi
/// red umjesto da ostane u tekućem zakrenut, što je suprotno bottom-left pravilu.</para>
///
/// <para><b>All-or-nothing:</b> kandidatni raspored se gradi interno, ali javni rezultat je potpun ili
/// nikakav. Djelomična primjena nije blaža varijanta nego greška — komadi bi bili smješteni ne znajući
/// gdje ostaju oni koje algoritam nije dotakao.</para>
///
/// <para>Napisano ispočetka, bez pozivanja i bez mijenjanja <see cref="ShelfNestingStrategy"/>: ona ima
/// vlastitu semantiku više limova, troši zalihu i pogrešno tretira pomak gabarita.</para>
/// </summary>
public sealed class RowSheetArrangeStrategy : ISheetArrangeStrategy
{
    /// <summary>
    /// Geometrijska tolerancija za usporedbe. Konstrukcija reda daje razmak TOČNO jednak zadanom
    /// (<c>cursorX = prethodni.MaxX + razmak</c>), pa bi provjera bez tolerancije padala na
    /// zaokruživanju vlastitog izračuna.
    /// </summary>
    private const double Eps = 1e-9;

    /// <summary>Stabilan id (ADR-006). Konstanta jer ga provider koristi kao rezervni izbor.</summary>
    public const string StrategyId = "inostvor.arrange.rows";

    public string Id => StrategyId;

    public string DisplayName => "Po redovima";

    public SheetArrangeResult Arrange(SheetArrangeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Placements.Count == 0)
        {
            return SheetArrangeResult.NoChange();
        }

        var usable = input.UsableSheetBounds;

        // 1. STANE LI SVAKI SAM. Radi se PRIJE slaganja: „ne stane ni na prazan lim" je trajno nemoguće
        //    i operater na to reagira drukčije nego na kolektivni neuspjeh, pa se ishodi ne smiju
        //    pomiješati. Bez ove provjere bi takav komad završio kao `CannotArrangeAll`.
        foreach (var placement in input.Placements)
        {
            if (!StaneSam(input, placement.Id, usable))
            {
                return SheetArrangeResult.PieceDoesNotFit(placement.Id);
            }
        }

        // 2. FFD poredak — samo za slaganje.
        var poredak = input.Placements
            .Select(p => new Kandidat(p, MaxStranica(input, p.Id), MinStranica(input, p.Id)))
            .OrderByDescending(k => k.MaxStranica)
            .ThenByDescending(k => k.MinStranica)
            .ThenBy(k => k.Placement.Id)
            .ToList();

        // 3. Slaganje po redovima.
        var postavljeni = new List<Aabb>(poredak.Count);
        var smjesteni = new Dictionary<Guid, Smjestaj>(poredak.Count);

        var cursorX = usable.MinX;
        var redY = usable.MinY;

        foreach (var kandidat in poredak)
        {
            var smjestaj = Smjesti(input, usable, postavljeni, cursorX, redY, kandidat.Placement.Id);
            if (smjestaj is null)
            {
                // Nijedan kandidat ni u jednoj dopuštenoj orijentaciji — pojedinačno svi stanu (korak 1),
                // dakle uzrok je KOLEKTIVAN.
                return SheetArrangeResult.CannotArrangeAll();
            }

            smjesteni[kandidat.Placement.Id] = smjestaj.Value;
            postavljeni.Add(smjestaj.Value.Okvir);

            cursorX = smjestaj.Value.Okvir.MaxX + input.SpacingBetweenPartsMm;
            redY = smjestaj.Value.Okvir.MinY;
        }

        // 4. Rezultat u ORIGINALNOM poretku liste.
        var rezultat = new List<Placement>(input.Placements.Count);
        var promijenjeno = false;

        foreach (var izvorni in input.Placements)
        {
            var smjestaj = smjesteni[izvorni.Id];

            if (Math.Abs(izvorni.Position.X - smjestaj.Position.X) > Eps
                || Math.Abs(izvorni.Position.Y - smjestaj.Position.Y) > Eps
                || !izvorni.RotationDegrees.Equals(smjestaj.Rotacija))
            {
                promijenjeno = true;
            }

            rezultat.Add(izvorni with
            {
                Position = smjestaj.Position,
                RotationDegrees = smjestaj.Rotacija,
                BoundingBox = smjestaj.Okvir,
            });
        }

        return promijenjeno ? SheetArrangeResult.Success(rezultat) : SheetArrangeResult.NoChange();
    }

    /// <summary>
    /// Prvi valjani smještaj: kandidat je VANJSKA petlja, rotacija unutarnja (vidi opis razreda).
    ///
    /// <para><c>null</c> znači da ni tekući red ni novi red ne primaju komad u nijednoj dopuštenoj
    /// orijentaciji.</para>
    /// </summary>
    private static Smjestaj? Smjesti(
        SheetArrangeInput input,
        Aabb usable,
        List<Aabb> postavljeni,
        double cursorX,
        double redY,
        Guid placementId)
    {
        // Kandidat 1: tekući red. Uz uređenje (Y ↑, X ↑) on uvijek ima manji Y od novog reda, pa je
        // „tekući red prije novog" upravo bottom-left, a ne samo nalik njemu.
        if (Proba(input, usable, postavljeni, new Point2(cursorX, redY), placementId) is { } uRedu)
        {
            return uRedu;
        }

        // Kandidat 2: novi red IZNAD SVEGA postavljenog, ne samo iznad zadnjeg komada.
        var noviRedY = postavljeni.Count == 0
            ? usable.MinY
            : postavljeni.Max(b => b.MaxY) + input.SpacingBetweenPartsMm;

        return Proba(input, usable, postavljeni, new Point2(usable.MinX, noviRedY), placementId);
    }

    /// <summary>Isproba sve dopuštene rotacije na jednom kutu, točno redom iz profila.</summary>
    private static Smjestaj? Proba(
        SheetArrangeInput input,
        Aabb usable,
        List<Aabb> postavljeni,
        Point2 kut,
        Guid placementId)
    {
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Lokalni(input, placementId, rotacija);
            var okvir = new Aabb(kut.X, kut.Y, kut.X + lokalni.Width, kut.Y + lokalni.Height);

            if (!Unutar(usable, okvir) || Sudara(postavljeni, okvir, input.SpacingBetweenPartsMm))
            {
                continue;
            }

            // POLOŽAJ SE IZVODI, nikad ne postavlja izravno: `Position` je translacija ishodišta DIJELA,
            // a ono kod DXF-a ne leži u kutu gabarita.
            var position = new Point2(kut.X - lokalni.MinX, kut.Y - lokalni.MinY);
            return new Smjestaj(position, rotacija, okvir);
        }

        return null;
    }

    /// <summary>Stane li komad sam na praznu korisnu plohu u barem jednoj dopuštenoj orijentaciji.</summary>
    private static bool StaneSam(SheetArrangeInput input, Guid placementId, Aabb usable)
    {
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Lokalni(input, placementId, rotacija);
            if (lokalni.Width <= usable.Width + Eps && lokalni.Height <= usable.Height + Eps)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Unutar(Aabb usable, Aabb okvir)
        => okvir.MinX >= usable.MinX - Eps
        && okvir.MinY >= usable.MinY - Eps
        && okvir.MaxX <= usable.MaxX + Eps
        && okvir.MaxY <= usable.MaxY + Eps;

    /// <summary>
    /// Je li okvir preblizu bilo kojem postavljenom — EUKLIDSKA udaljenost između osno poravnanih
    /// okvira.
    ///
    /// <para>Namjerno NE <c>max(gapX, gapY) ≥ s</c>: to je Chebyshev metrika i konzervativno odbacuje
    /// položaje koji su stvarno dovoljno daleko. Važnije: N5.4 napuhuje obrise za pola razmaka i traži
    /// nepreklapanje, što daje euklidsku ≥ s — pa bi druga metrika značila da dvije izvedbe istog
    /// ugovora ne slažu isto gusto.</para>
    /// </summary>
    private static bool Sudara(List<Aabb> postavljeni, Aabb okvir, double razmak)
    {
        foreach (var drugi in postavljeni)
        {
            var gapX = Math.Max(drugi.MinX - okvir.MaxX, okvir.MinX - drugi.MaxX);
            var gapY = Math.Max(drugi.MinY - okvir.MaxY, okvir.MinY - drugi.MaxY);

            var dx = Math.Max(gapX, 0.0);
            var dy = Math.Max(gapY, 0.0);

            if ((dx * dx) + (dy * dy) < (razmak * razmak) - Eps)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gabarit iz ulaza. Nedostajući unos je povreda ugovora <c>ArrangeInput</c> — dakle greška
    /// pozivatelja koji je zapis sastavio, ne domenski neuspjeh, pa je iznimka.
    /// </summary>
    private static Aabb Lokalni(SheetArrangeInput input, Guid placementId, double rotacija)
    {
        var key = new SheetArrangeOrientationKey(placementId, rotacija);
        return input.OrientedBounds.TryGetValue(key, out var bounds)
            ? bounds
            : throw new InvalidOperationException(FormattableString.Invariant(
                $"ArrangeInput ne sadrži gabarit za placement {placementId} pri rotaciji {rotacija}."));
    }

    private static double MaxStranica(SheetArrangeInput input, Guid placementId)
    {
        var max = 0.0;
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Lokalni(input, placementId, rotacija);
            max = Math.Max(max, Math.Max(lokalni.Width, lokalni.Height));
        }

        return max;
    }

    private static double MinStranica(SheetArrangeInput input, Guid placementId)
    {
        var min = double.PositiveInfinity;
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Lokalni(input, placementId, rotacija);
            min = Math.Min(min, Math.Min(lokalni.Width, lokalni.Height));
        }

        return min;
    }

    private readonly record struct Kandidat(Placement Placement, double MaxStranica, double MinStranica);

    private readonly record struct Smjestaj(Point2 Position, double Rotacija, Aabb Okvir);
}
