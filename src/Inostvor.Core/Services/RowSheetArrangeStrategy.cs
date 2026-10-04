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
public sealed class RowSheetArrangeStrategy : ISheetArrangeStrategy, ISheetFillStrategy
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

        // N6.1 (F1): ista petlja kao Fill, uz pravilo „na neuspjeh STANI" — ishodi točno kao prije izdvajanja.
        var slaganje = Slozi(input, preskoci: false);
        if (slaganje.NeStaneSam is { } neStane)
        {
            return SheetArrangeResult.PieceDoesNotFit(neStane);
        }

        if (slaganje.Kolektivno)
        {
            return SheetArrangeResult.CannotArrangeAll();
        }

        var smjesteni = slaganje.Smjesteni;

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
    /// N6.1 (D2, F1): POPUNI — ista petlja kao <see cref="Arrange"/>, ali komad koji ne stane sam ili nema kandidata ide
    /// u preostale, a slaganje nastavlja (kursor reda se ne pomiče). Smješteni se vraćaju u ULAZNOM poretku.
    /// </summary>
    public SheetFillResult Fill(SheetArrangeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        FixedPlacements.EnsureValid(input);

        var slaganje = Slozi(input, preskoci: true);
        return SheetFillResults.Iz(input, slaganje.Smjesteni.ToDictionary(
            k => k.Key, k => (k.Value.Position, k.Value.Rotacija, k.Value.Okvir)));
    }

    /// <summary>Ishod jedne petlje: smješteni, te (samo kad se ne preskače) prvi uzrok zaustavljanja.</summary>
    private sealed record Slaganje(Dictionary<Guid, Smjestaj> Smjesteni, Guid? NeStaneSam, bool Kolektivno);

    /// <summary>
    /// JEDINA petlja slaganja (izdvojena u N6.1 bez promjene koraka): (1) stane li svaki sam, (2) FFD poredak,
    /// (3) slaganje po redovima. <paramref name="preskoci"/> = false: prvi neuspjeh zaustavlja (Arrange);
    /// true: neuspjeli komad se preskače (Fill).
    /// </summary>
    private static Slaganje Slozi(SheetArrangeInput input, bool preskoci)
    {
        var usable = input.UsableSheetBounds;

        // 1. STANE LI SVAKI SAM. Radi se PRIJE slaganja: „ne stane ni na prazan lim" je trajno nemoguće
        //    i operater na to reagira drukčije nego na kolektivni neuspjeh, pa se ishodi ne smiju
        //    pomiješati. Bez ove provjere bi takav komad završio kao `CannotArrangeAll`.
        var neStaju = new HashSet<Guid>();
        foreach (var placement in input.Placements)
        {
            if (!StaneSam(input, placement.Id, usable))
            {
                if (!preskoci)
                {
                    return new Slaganje([], placement.Id, false);
                }

                neStaju.Add(placement.Id);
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
            if (neStaju.Contains(placement.Id))
            {
                continue;   // samo u Fill: komad koji ne stane sam ide u preostale bez pokušaja
            }

            // N5.13 R1b: s fiksnima svaki kandidat traži od dna (razine), bez kursora; bez fiksnih isti put kao uvijek.
            var smjestaj = sFiksnima
                ? SmjestiOdDna(input, usable, postavljeni, placement.Id)
                : Smjesti(input, usable, postavljeni, cursorX, redY, placement.Id);
            if (smjestaj is null)
            {
                // Nijedan kandidat ni u jednoj dopuštenoj orijentaciji — pojedinačno svi stanu (korak 1),
                // dakle uzrok je KOLEKTIVAN. Fill: komad u preostale, kursor ostaje.
                if (!preskoci)
                {
                    return new Slaganje(smjesteni, null, true);
                }

                continue;
            }

            smjesteni[placement.Id] = smjestaj.Value;
            postavljeni.Add(smjestaj.Value.Okvir);

            cursorX = smjestaj.Value.Okvir.MaxX + input.SpacingBetweenPartsMm;
            redY = smjestaj.Value.Okvir.MinY;
        }

        return new Slaganje(smjesteni, null, false);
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
    /// N5.13 R1b: smještaj kad na limu postoje FIKSNI komadi. Bez fiksnih se ne koristi (<see cref="Smjesti"/> ostaje
    /// bajtno isti put).
    ///
    /// <para>Za SVAKI kandidat iznova, bez kursora prethodnog komada (jedan monotoni kursor ne doseže niže zone koje se
    /// otvore iza prepreke — i uz R1 je mogao javiti lažni „ne stane", primjer B u <c>N5-13-ANALIZA-R1B.md</c>):</para>
    /// <list type="number">
    ///   <item><b>razine</b> = dno plohe ∪ { vrh svakog postavljenog okvira (fiksni i već smješteni) + razmak }, bez
    ///     duplikata, samo one na koje komad stane po visini, UZLAZNO;</item>
    ///   <item>na svakoj razini skeniranje slijeva udesno: proba svih rotacija, na sukobu skok na desni rub sukobljenog
    ///     + razmak („preskoči zauzeto", N5.3); prvo mjesto koje stane je smještaj;</item>
    ///   <item>razina je iscrpljena kad skeniranje dođe do desnog ruba bez smještaja; nijedna razina → <c>null</c>.</item>
    /// </list>
    /// <para>Konačno: razina ≤ broj postavljenih + 1, a na razini svaki skok prelazi desni rub barem jednog okvira, pa x
    /// strogo raste. Smješteni se ne pomiču; nema vraćanja ni iteracije među kandidatima.</para>
    /// </summary>
    private static Smjestaj? SmjestiOdDna(
        SheetArrangeInput input,
        Aabb usable,
        List<Aabb> postavljeni,
        Guid placementId)
    {
        var razmak = input.SpacingBetweenPartsMm;
        var minVisina = input.AllowedRotationsDegrees.Min(r => Lokalni(input, placementId, r).Height);

        var razine = new List<double>(postavljeni.Count + 1);
        foreach (var y in postavljeni.Select(o => o.MaxY + razmak).Prepend(usable.MinY).Order())
        {
            if (y < usable.MinY - Eps || y + minVisina > usable.MaxY + Eps)
            {
                continue;
            }

            if (razine.Count == 0 || y > razine[^1] + Eps)
            {
                razine.Add(y);
            }
        }

        foreach (var y in razine)
        {
            var x = usable.MinX;
            while (x <= usable.MaxX + Eps)
            {
                if (Proba(input, usable, postavljeni, new Point2(x, y), placementId) is { } smjestaj)
                {
                    return smjestaj;
                }

                if (SljedeciX(input, postavljeni, x, y, placementId) is not { } sljedeci)
                {
                    break;   // ništa ne smeta, a komad ne stane u plohu na ovoj razini — razina je iscrpljena
                }

                x = sljedeci;   // sukob znači desni rub + razmak > x, pa x strogo raste
            }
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
