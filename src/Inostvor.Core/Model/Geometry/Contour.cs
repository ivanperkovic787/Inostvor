using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Geometry;

/// <summary>Vrsta konture nakon klasifikacije.</summary>
public enum ContourKind
{
    /// <summary>Zatvorena, ali još neklasificirana (izlaz ContourBuildera prije klasifikacije).</summary>
    Unclassified = 0,

    /// <summary>Otvorena kontura — krajevi se ne poklapaju unutar tolerancije spajanja.</summary>
    Open = 1,

    /// <summary>Vanjska (obodna) kontura dijela.</summary>
    Outer = 2,

    /// <summary>Rupa unutar dijela.</summary>
    Hole = 3,
}

/// <summary>
/// Neprekinuti lanac segmenata nastao detekcijom kontura. Nepromjenjiv;
/// klasifikacija i normalizacija orijentacije proizvode NOVE instance.
/// </summary>
public sealed class Contour
{
    public Contour(int id, Polyline2 polyline, string layer, ContourKind kind, bool closedByTolerance)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        ArgumentNullException.ThrowIfNull(layer);

        Id = id;
        Polyline = polyline;
        Layer = layer;
        Kind = kind;
        ClosedByTolerance = closedByTolerance;
    }

    /// <summary>Stabilan identifikator unutar jednog builda (determinizam izvještaja).</summary>
    public int Id { get; }

    public Polyline2 Polyline { get; }

    public string Layer { get; }

    public ContourKind Kind { get; }

    /// <summary>
    /// True ako je zatvorenost postignuta tolerancijom spajanja (krajevi se NE poklapaju
    /// egzaktno, ali je razmak ≤ tolerancije) — korisnik to mora moći vidjeti.
    /// </summary>
    public bool ClosedByTolerance { get; }

    public bool IsClosed => Kind is ContourKind.Outer or ContourKind.Hole
        || (Kind == ContourKind.Unclassified && Polyline.IsClosed) || ClosedByTolerance;

    public Aabb Bounds => Polyline.Bounds;

    public double Length => Polyline.Length;

    public int SegmentCount => Polyline.Count;

    /// <summary>
    /// Namjena „Rez po liniji": CAM reže po NOMINALNOJ geometriji (kerf 0), bez kompenzacije iz <see cref="Kind"/>.
    /// Zadano <c>false</c>. Postavlja je samo CAM-ulaz (<c>ContourPurposeMapper</c>); klasifikacija i geometrija se ne mijenjaju.
    /// </summary>
    public bool CutOnLine { get; init; }

    /// <summary>
    /// Zadana strana lead-in/out za CAM. <see cref="Project.LeadSide.Auto"/> = prema klasifikaciji. Postavlja je samo CAM-ulaz
    /// (<c>ContourPurposeMapper</c>); NE mijenja stranu kerfa, klasifikaciju ni geometriju.
    /// </summary>
    public Project.LeadSide LeadSide { get; init; }

    /// <summary>Nova instanca s drugom klasifikacijom.</summary>
    public Contour WithKind(ContourKind kind) => new(Id, Polyline, Layer, kind, ClosedByTolerance) { CutOnLine = CutOnLine, LeadSide = LeadSide };

    /// <summary>Nova instanca s obrnutim smjerom obilaska (za normalizaciju orijentacije).</summary>
    public Contour Reversed() => new(Id, Polyline.Reversed(), Layer, Kind, ClosedByTolerance) { CutOnLine = CutOnLine, LeadSide = LeadSide };

    /// <summary>Nova instanca označena (ili ne) za rez po nominalnoj liniji.</summary>
    public Contour WithCutOnLine(bool cutOnLine) => new(Id, Polyline, Layer, Kind, ClosedByTolerance) { CutOnLine = cutOnLine, LeadSide = LeadSide };

    /// <summary>Nova instanca sa zadanom stranom lead-in/out.</summary>
    public Contour WithLeadSide(Project.LeadSide leadSide) => new(Id, Polyline, Layer, Kind, ClosedByTolerance) { CutOnLine = CutOnLine, LeadSide = leadSide };
}
