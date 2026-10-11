using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Project;

/// <summary>Izvor geometrije dijela: uvezeni DXF ili parametarski oblik iz kataloga.</summary>
public enum PartSourceKind
{
    Dxf = 0,
    Shape = 1,
}

/// <summary>
/// Odakle dolazi geometrija dijela — ILI referenca na DXF izvor u projektu (po Id-u),
/// ILI parametarski oblik (id templatea + vrijednosti parametara). Oboje se generira u
/// iste konture i teče kroz isti cjevovod (entity-šav), pa dio ne zna razliku nizvodno.
/// </summary>
public sealed record PartSource
{
    public PartSourceKind Kind { get; init; }

    /// <summary>Za Kind=Dxf: stabilan Id <see cref="ProjectDxfSource"/> u projektu.</summary>
    public Guid DxfSourceId { get; init; }

    /// <summary>Za Kind=Shape: id oblika (npr. "inostvor.shape.ring").</summary>
    public string ShapeTemplateId { get; init; } = "";

    /// <summary>Za Kind=Shape: vrijednosti parametara oblika.</summary>
    public IReadOnlyDictionary<string, double> ShapeParameters { get; init; } =
        new Dictionary<string, double>(StringComparer.Ordinal);

    public static PartSource FromDxf(Guid dxfSourceId)
        => new() { Kind = PartSourceKind.Dxf, DxfSourceId = dxfSourceId };

    public static PartSource FromShape(string shapeTemplateId, IReadOnlyDictionary<string, double> parameters)
        => new() { Kind = PartSourceKind.Shape, ShapeTemplateId = shapeTemplateId, ShapeParameters = parameters };
}

/// <summary>
/// Jedan dio u poslu: geometrija (DXF ili oblik) + materijal/debljina (biraju tehnologiju)
/// + količina + boja (za prepoznavanje na limu). Tehnologija je UGRAĐENA kopija (samodostatnost
/// kao i projekt), a <see cref="TechnologyId"/> pamti iz koje je bibliotečne stavke došla.
/// </summary>
public sealed record Part
{
    /// <summary>Stabilan identitet dijela (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    public required PartSource Source { get; init; }

    public string Material { get; init; } = "";

    /// <summary>Debljina lima dijela. [mm]</summary>
    public double ThicknessMm { get; init; }

    /// <summary>
    /// ADR-033: stroj ovog dijela — UGRAĐENA kopija <see cref="MachineProfile"/> (snapshot, kao tehnologija).
    /// JEDINI proizvodni autoritet stroja na razini dijela; JOB smije imati Partove s različitim strojevima
    /// (Manufacturing Group = Machine+Material+Thickness). <c>null</c> = neklasificiran (prazna biblioteka strojeva).
    /// NIKAD se ne čita <see cref="ProjectDocument.Machine"/> u proizvodnji — samo migracijski izvor/seed.
    /// </summary>
    public MachineProfile? Machine { get; init; }

    /// <summary>Id tehnologije iz biblioteke iz koje su parametri kopirani (Empty = ručno).</summary>
    public Guid TechnologyId { get; init; }

    /// <summary>
    /// Ugrađena kopija parametara rezanja (kerf, feed, visine, leadovi…) za ovaj dio, ILI
    /// <c>null</c> dok tehnologija nije dodijeljena (ADR-016). Tehnologija je PROIZVODNA odluka,
    /// ne svojstvo geometrije: bez nje se računa samo geometrija/validacija (nema putanje reza).
    /// </summary>
    public TechnologySettings? Technology { get; init; }

    /// <summary>
    /// ADR-031: proveniencija primijenjene tehnologije (iz kojeg profila/verzije/statusa je snapshot nastao),
    /// ILI <c>null</c> ako je ručno/nedodijeljeno. Sam snapshot parametara je <see cref="Technology"/>; ovo je
    /// trag podrijetla za čitljivost i SOFT „biblioteka je novija" signal. Biblioteka živa, posao zamrznut.
    /// </summary>
    public TechnologyProvenance? TechnologyProvenance { get; init; }

    /// <summary>Potreban broj komada.</summary>
    public int Quantity { get; init; } = 1;

    /// <summary>Boja za prikaz/ispunu na limu (hex "#RRGGBB" ili prazno = automatska).</summary>
    public string Color { get; init; } = "";

    /// <summary>
    /// Referentna nul-točka (ADR-021): točka u IZVORNOJ geometriji koja se mapira na (0,0). Geometrija
    /// se pri obradi pomiče za −<see cref="OriginOffset"/>. Default (0,0) = izvorni koordinatni sustav.
    /// </summary>
    public Point2 OriginOffset { get; init; }

    /// <summary>
    /// Konture ISKLJUČENE iz reza (ADR-024 „NE REZATI"): geometrija/kontura/validacija/review OSTAJU,
    /// samo se NE generira putanja za njih (processor odlučuje rezati/ne-rezati). Default prazno.
    /// </summary>
    public IReadOnlyList<ContourId> ExcludedContourIds { get; init; } = [];

    /// <summary>
    /// Nalaz 7.5: otisak CAM-ulaza (<see cref="Abstractions.PartProcessingFingerprint"/>) ZA KOJI je operater
    /// izričito potvrdio da rezultat smije odstupati od DXF-a (rupe uže od kerfa nestaju, kerf ostavlja most).
    /// <c>null</c> = nije potvrđeno.
    ///
    /// Potvrda vrijedi SAMO dok je jednaka trenutnom otisku. Promjena tehnologije, kerfa, debljine, geometrije
    /// ili „NE REZATI" odluka mijenja otisak → potvrda tiho prestaje vrijediti i pita se ponovno. Time je
    /// nemoguće da potvrda preživi ono što je potvrđivala.
    ///
    /// NAMJERNO NIJE dio <c>PartProcessingFingerprint</c> — inače bi potvrda mijenjala ono što potvrđuje.
    /// Podjela je čista: otisak kaže ŠTO će CAM napraviti, ovo polje kaže da je operater TAJ rezultat vidio i
    /// prihvatio. Potvrda ide na DIO, ne na pojedinačni komad: isti CAM ulaz daje isti rezultat za svih N komada.
    /// </summary>
    public string? DeviationAcknowledgedFingerprint { get; init; }

    /// <summary>
    /// ADR-035: ORIJENTACIJA PRIPREME za Single Part rez [°], normalizirano na [0, 360). Operaterska
    /// proizvodna odluka „u kojoj orijentaciji režem ovaj dio kad je sâm na limu" — layout-odluka koja
    /// PRLJA putanju (placement invariant), NE svojstvo geometrije i NIJE isto što i <see cref="Placement.RotationDegrees"/>
    /// (rotacija na limu pri nestingu; apsolutna, vlasnik = nester). Rotacija se primjenjuje TOČNO JEDNOM:
    /// Single Part layout čita ovo polje; nester čita placement (može biti seedan odavde, ali ga onda posjeduje).
    /// Default 0 = izvorna orijentacija (postojeći projekti bez polja → 0).
    /// </summary>
    public double RotationDegrees { get; init; }

    /// <summary>
    /// G3: podrijetlo geometrije (izvorna datoteka i njezin hash pri uvozu). <c>null</c> = izvor nepoznat
    /// (stari projekti, oblici iz kataloga). NAMJERNO nije dio <c>PartProcessingFingerprint</c>: podrijetlo ne
    /// mijenja ono što CAM radi — geometrija se uvijek čita iz JOB-ove kopije.
    /// </summary>
    public GeometryProvenance? Provenance { get; init; }
}
