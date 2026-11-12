namespace Inostvor.Cad;

/// <summary>Vrsta kote.</summary>
public enum CadDimKind
{
    /// <summary>Linearna kota (DIMLINEAR): vodoravna, okomita ili zakrenuta.</summary>
    Linear,

    /// <summary>Poravnata kota (DIMALIGNED): kotna linija je usporedna s dužinom između ishodišta.</summary>
    Aligned,

    /// <summary>Polumjer (DIMRADIUS).</summary>
    Radius,

    /// <summary>Promjer (DIMDIAMETER).</summary>
    Diameter,

    /// <summary>Kut (DIMANGULAR).</summary>
    Angular,

    /// <summary>Ordinatna kota (DIMORDINATE): X ili Y koordinata značajke od ishodišta.</summary>
    Ordinate,

    /// <summary>Duljina luka (DIMARC): <c>P1</c> = središte, <c>P2</c>/<c>P3</c> = početak i kraj luka (suprotno od kazaljke), <c>P4</c> = točka kotnog luka.</summary>
    Arc,
}

/// <summary>
/// Veza definicijske točke kote s geometrijom (asocijativnost). <see cref="KeyIndex"/> je položaj u popisu ključnih točaka entiteta
/// (<see cref="CadKeyPoints"/>); <see cref="WholeEntity"/> znači „cijela kružnica/luk" (polumjer i promjer).
/// </summary>
public sealed record CadDimLink(int EntityId, int KeyIndex)
{
    /// <summary>Veza na cijeli krug/luk, a ne na jednu točku.</summary>
    public const int WholeEntity = -1;
}

/// <summary>
/// Kota (DIMENSION). Pohranjuje se kao PODACI (definicijske točke, stil, tekst, veze), a crta se izvodi iz njih
/// (<see cref="CadDimGeometry"/>); zato se kota može uređivati, premještati, ponovno izračunati i spremiti u DXF kao prava kota.
/// Značenje točaka po vrsti:
/// <list type="bullet">
/// <item><description>Linear/Aligned: <c>P1</c>, <c>P2</c> = ishodišta pomoćnih linija, <c>P3</c> = točka na kotnoj liniji; <see cref="Rotation"/> = smjer kotne linije (samo Linear).</description></item>
/// <item><description>Radius: <c>P1</c> = središte, <c>P2</c> = točka na luku/kružnici; <c>P3</c>, <c>P4</c> se ne koriste.</description></item>
/// <item><description>Diameter: <c>P1</c> = središte, <c>P2</c> = točka na kružnici (nasuprotna točka je 2·P1 − P2).</description></item>
/// <item><description>Angular: <c>P1</c> = vrh kuta, <c>P2</c>, <c>P3</c> = točke na krakovima, <c>P4</c> = točka kroz koju prolazi kotni luk.</description></item>
/// <item><description>Ordinate: <c>P1</c> = značajka, <c>P2</c> = kraj vodilice, <c>P3</c> = ishodište mjerenja; <see cref="OrdinateX"/> = mjeri se X.</description></item>
/// </list>
/// </summary>
public sealed record CadDimension(int Id, string Layer, CadDimKind Kind, CadDimStyle Style, CadPoint P1, CadPoint P2, CadPoint P3, CadPoint P4)
    : CadEntity(Id, Layer)
{
    /// <summary>Naziv sloja na koji idu sve nove kote (stvara se pri prvoj naredbi kotiranja).</summary>
    public const string DimensionLayerName = "DIMENSION";

    /// <summary>Boja sloja kota: cijan (AutoCAD indeks 4).</summary>
    public const int DimensionLayerColor = 4;

    /// <summary>Sloj kota: cijan, zadana debljina linije, vrsta linije Continuous.</summary>
    public static CadLayer DimensionLayer => new(DimensionLayerName, DimensionLayerColor);

    /// <summary>Naziv sloja osnih križića (DIMCENTER); stvara se pri prvom pokretanju naredbe.</summary>
    public const string AxisLayerName = "AXIS";

    /// <summary>Sloj osi (osni križići DIMCENTER i osi RECT+): magenta (ACI 6), tip linije CENTER; stvara se pri prvom korištenju.</summary>
    public static CadLayer AxisLayer => new(AxisLayerName, 6, Linetype: "CENTER");

    /// <summary>Kut kotne linije u stupnjevima (samo Linear): 0 = vodoravna kota, 90 = okomita.</summary>
    public double Rotation { get; init; }

    /// <summary>
    /// Samo polumjer: udaljenost od središta na kojoj počinje kotna linija (skraćena linija ne ide do središta); 0 = do središta (zadano).
    /// </summary>
    public double LineStart { get; init; }

    /// <summary>Zamjenski tekst; <c>null</c> ili prazno = izmjereno. „&lt;&gt;" u tekstu zamjenjuje izmjerenu vrijednost; jedan razmak = bez teksta.</summary>
    public string? TextOverride { get; init; }

    /// <summary>Ručno postavljeno središte teksta; <c>null</c> = automatski položaj.</summary>
    public CadPoint? TextPosition { get; init; }

    /// <summary>Ordinatna kota mjeri X (inače Y).</summary>
    public bool OrdinateX { get; init; }

    /// <summary>
    /// Objekti na čijim se presjecištima kotne i pomoćne linije prekidaju (DIMBREAK); širina prekida je <see cref="CadDimStyle.BreakSize"/>.
    /// Prekidi se izvode pri crtanju (slika kote), pa prate geometriju; DXF ih ne čuva (u datoteci je kota bez prekida).
    /// </summary>
    public IReadOnlyList<int> BreakIds { get; init; } = [];

    /// <summary>Veza točke P1 s geometrijom ili <c>null</c>.</summary>
    public CadDimLink? Link1 { get; init; }

    /// <summary>Veza točke P2 s geometrijom ili <c>null</c>.</summary>
    public CadDimLink? Link2 { get; init; }

    /// <summary>Veza točke P3 s geometrijom ili <c>null</c> (kut: drugi krak; ordinata: ishodište se ne veže).</summary>
    public CadDimLink? Link3 { get; init; }

    /// <summary>Veza vrha kuta s geometrijom ili <c>null</c> (zasad se ne koristi: vrh se izvodi iz krakova).</summary>
    public CadDimLink? Link4 { get; init; }

    /// <summary>Naziv stila kote.</summary>
    public string StyleName => Style.Name;

    public override string TypeName => "DIMENSION";

    /// <summary>Kotni luk kuta (početak i raspon u radijanima, suprotno od kazaljke); <c>false</c> za druge vrste ili degeneriran kut.</summary>
    public bool TryGetAngularArc(out double startRadians, out double sweepRadians)
    {
        startRadians = 0;
        sweepRadians = 0;
        return Kind == CadDimKind.Angular && CadDimGeometry.AngularArc(this, out startRadians, out sweepRadians);
    }

    /// <summary>Izmjerena vrijednost: duljina, polumjer, promjer, kut u stupnjevima ili ordinata (predznak čuva smjer od ishodišta).</summary>
    public double Measurement => CadDimGeometry.Measure(this);

    /// <summary>Tekst kote kakav se crta (izmjera s prefiksom/sufiksom stila ili zamjenski tekst).</summary>
    public string DisplayText => CadDimGeometry.TextOf(this);

    public override CadBounds Bounds => CadDimGeometry.Build(this).Bounds;

    public override double DistanceTo(CadPoint point) => CadDimGeometry.Build(this).DistanceTo(point);

    /// <summary>Sve veze zajedno, uz indeks točke (1 = P1 … 4 = P4).</summary>
    public IEnumerable<(int Point, CadDimLink Link)> Links()
    {
        if (Link1 is { } a)
        {
            yield return (1, a);
        }

        if (Link2 is { } b)
        {
            yield return (2, b);
        }

        if (Link3 is { } c)
        {
            yield return (3, c);
        }

        if (Link4 is { } d)
        {
            yield return (4, d);
        }
    }

    /// <summary>Kopija s postavljenom vezom za zadanu točku (1–4).</summary>
    public CadDimension WithLink(int point, CadDimLink? link) => point switch
    {
        1 => this with { Link1 = link },
        2 => this with { Link2 = link },
        3 => this with { Link3 = link },
        4 => this with { Link4 = link },
        _ => throw new ArgumentOutOfRangeException(nameof(point)),
    };

    /// <summary>Kopija bez ikakvih veza (kota više ne prati geometriju).</summary>
    public CadDimension WithoutLinks() => this with { Link1 = null, Link2 = null, Link3 = null, Link4 = null };

    /// <summary>Kopija s drugim stilom.</summary>
    public CadDimension WithStyle(CadDimStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return this with { Style = style };
    }
}
