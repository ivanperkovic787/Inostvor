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
        FixedPlacements.EnsureValid(input);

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

        // 2. FFD poredak — samo za slaganje. Zajedničko pravilo (NestingPlacementOrder), isto kao NFP.
        var poredak = NestingPlacementOrder.Ffd(input);

        // 3. Slaganje po redovima.
        // N5.11: fiksni komadi su od početka „postavljeni" — sudar s njima provjerava isti `Sudara`.
        var postavljeni = new List<Aabb>(poredak.Count + input.Fixed.Count);
        postavljeni.AddRange(input.Fixed.Select(f => FixedPlacements.Okvir(input, f)));
        var smjesteni = new Dictionary<Guid, Smjestaj>(poredak.Count);
        var sFiksnima = input.Fixed.Count > 0;

        var cursorX = usable.MinX;
        var redY = usable.MinY;

        foreach (var placement in poredak)
        {
            var smjestaj = sFiksnima
                ? SmjestiOkoFiksnih(input, usable, postavljeni, cursorX, redY, placement.Id)
                : Smjesti(input, usable, postavljeni, cursorX, redY, placement.Id);
            if (smjestaj is null)
            {
                // Nijedan kandidat ni u jednoj dopuštenoj orijentaciji — pojedinačno svi stanu (korak 1),
                // dakle uzrok je KOLEKTIVAN.
                return SheetArrangeResult.CannotArrangeAll();
            }

            smjesteni[placement.Id] = smjestaj.Value;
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

    /// <summary>
    /// N5.11 M1: smještaj kad na limu postoje FIKSNI komadi. Bez fiksnih se ne koristi (<see cref="Smjesti"/> ostaje
    /// bajtno isti put).
    ///
    /// <list type="number">
    ///   <item>tekući red: od kursora udesno; komad koji se sudara s nekim okvirom preskače ga — sljedeći x je najmanji
    ///     desni rub sukobljenih okvira + razmak (pravilo „preskoči zauzeto" kao <c>ManualPlacement</c>, N5.3);</item>
    ///   <item>red ne prima komad → NOVI RED iznad okvira koji SIJEKU tekući red (pojas visine najnižeg dopuštenog
    ///     gabarita komada, uz razmak), od lijevog ruba — ne iznad svega na limu;</item>
    ///   <item>ponavlja se dok red stane po visini. Kvaliteta: ispravno, ne optimalno (kvalitetan put je NFP).</item>
    /// </list>
    /// </summary>
    private static Smjestaj? SmjestiOkoFiksnih(
        SheetArrangeInput input,
        Aabb usable,
        List<Aabb> postavljeni,
        double cursorX,
        double redY,
        Guid placementId)
    {
        var razmak = input.SpacingBetweenPartsMm;
        var minVisina = input.AllowedRotationsDegrees.Min(r => Lokalni(input, placementId, r).Height);
        var x = cursorX;
        var y = redY;

        while (y + minVisina <= usable.MaxY + Eps)
        {
            while (x <= usable.MaxX + Eps)
            {
                if (Proba(input, usable, postavljeni, new Point2(x, y), placementId) is { } smjestaj)
                {
                    return smjestaj;
                }

                if (SljedeciX(input, postavljeni, x, y, placementId) is not { } sljedeci)
                {
                    break;   // nijedan okvir ne smeta — komad ne stane u plohu na ovom redu; pomak udesno ne pomaže
                }

                x = sljedeci;   // sukob znači desni rub + razmak > x, pa x strogo raste
            }

            var presijecaju = postavljeni
                .Where(o => o.MaxY > y - razmak + Eps && o.MinY < y + minVisina + razmak - Eps)
                .ToList();
            if (presijecaju.Count == 0)
            {
                return null;   // ništa ne smeta, a komad svejedno ne stane — viši redovi ne pomažu
            }

            // N5.12 R1: sljedeći red na NAJNIŽOJ stepenici (najmanji MaxY + razmak među okvirima u pojasu), ne iznad
            // najvišega. Visoka prepreka u pojasu (zaključana prečka, blok) inače gura cijeli red iznad sebe: lažni
            // „ne stane" (P1) ili prazna traka pokraj bloka (P2). Stepenica je > y, jer svaki ima MaxY > y − razmak,
            // pa y strogo raste i petlja završava. Put BEZ fiksnih (`Smjesti`) se ne dira.
            y = presijecaju.Min(o => o.MaxY) + razmak;
            x = usable.MinX;
        }

        return null;
    }

    /// <summary>Najmanji „desni rub + razmak" među okvirima sukobljenima s komadom na (x, y) u bilo kojoj rotaciji.</summary>
    private static double? SljedeciX(SheetArrangeInput input, List<Aabb> postavljeni, double x, double y, Guid placementId)
    {
        double? sljedeci = null;
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Lokalni(input, placementId, rotacija);
            var okvir = new Aabb(x, y, x + lokalni.Width, y + lokalni.Height);
            foreach (var drugi in postavljeni)
            {
                if (PreBlizu(drugi, okvir, input.SpacingBetweenPartsMm))
                {
                    var rub = drugi.MaxX + input.SpacingBetweenPartsMm;
                    if (rub > x + Eps && (sljedeci is null || rub < sljedeci))
                    {
                        sljedeci = rub;
                    }
                }
            }
        }

        return sljedeci;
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
            if (PreBlizu(drugi, okvir, razmak))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Jedan par okvira: euklidska udaljenost manja od razmaka (isti izraz kao prije N5.11).</summary>
    private static bool PreBlizu(Aabb drugi, Aabb okvir, double razmak)
    {
        var gapX = Math.Max(drugi.MinX - okvir.MaxX, okvir.MinX - drugi.MaxX);
        var gapY = Math.Max(drugi.MinY - okvir.MaxY, okvir.MinY - drugi.MaxY);

        var dx = Math.Max(gapX, 0.0);
        var dy = Math.Max(gapY, 0.0);

        return (dx * dx) + (dy * dy) < (razmak * razmak) - Eps;
    }

    /// <summary>Gabarit iz ulaza — zajednički dohvat (<see cref="NestingPlacementOrder.Bounds"/>).</summary>
    private static Aabb Lokalni(SheetArrangeInput input, Guid placementId, double rotacija)
        => NestingPlacementOrder.Bounds(input, placementId, rotacija);

    private readonly record struct Smjestaj(Point2 Position, double Rotacija, Aabb Okvir);
}
