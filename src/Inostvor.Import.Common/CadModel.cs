using Inostvor.Kernel.Primitives;

namespace Inostvor.Import.Common;

/// <summary>
/// R1 (ADR-047 §4.2, §10.3): neutralni CAD primitivi. Nose SIROVE vrijednosti točno kako ih daje parser — bez
/// preračuna, filtriranja i odluka. Sva pravila (OCS, INSERT, slojevi, jedinice, degeneracije, teselacija,
/// upozorenja) primjenjuje <see cref="CadConversion"/>.
/// </summary>
internal readonly record struct CadPoint3(double X, double Y, double Z);

/// <summary>Jedinice crteža kako ih parser prepoznaje; <see cref="Other"/> nosi izvorni naziv u <see cref="CadDocument.UnitsName"/>.</summary>
internal enum CadUnits
{
    Unitless,
    Millimeters,
    Centimeters,
    Meters,
    Inches,
    Feet,
    Other,
}

/// <summary>
/// Dokument: jedinice i entiteti modelskog prostora redoslijedom parsera.
/// RG: <see cref="Solids"/> nosi ACIS tijela koja adapter čita izravno iz DXF-a (parser ih odbacuje); pravila
/// (uvoz petlji, upozorenja) primjenjuje <see cref="CadConversion"/> (od koraka D, verzija pravila 3).
/// </summary>
internal sealed record CadDocument(CadUnits Units, string UnitsName, IReadOnlyList<CadEntity> Entities, CadSolids? Solids = null);

/// <summary>
/// RG (docs/design/RG-REGION-PLAN.md §4, §6): REGION iz sekcije ENTITIES kako ga adapter izravno pročita.
/// <see cref="SatLines"/> su kodovi 1 (kod 3 pripojen prethodnom retku) s UKLONJENIM DXF caret-escapeom; AutoCAD
/// zamjena znakova ACIS teksta NIJE uklonjena (to radi <c>Acis</c> u Common). <see cref="LayerName"/> je kod 8
/// (zadano „0"); stanje sloja iz tablice slojeva parsera; <see cref="PaperSpace"/> = kod 67 = 1.
/// </summary>
internal sealed record CadRegion(
    string? Handle, string LayerName, bool LayerFrozen, bool LayerVisible, bool PaperSpace, IReadOnlyList<string> SatLines,
    bool LayerFound = true);

/// <summary>RG: 3DSOLID ili BODY iz sekcije ENTITIES — nepodržano, bez geometrije.</summary>
internal sealed record CadSolidEntity(
    string TypeName, string? Handle, string LayerName, bool LayerFrozen, bool LayerVisible, bool PaperSpace);

/// <summary>RG: REGION, 3DSOLID ili BODY u definiciji bloka (ime iz koda 2 zapisa BLOCK); u ovoj fazi bez SAT-a.</summary>
internal sealed record CadBlockSolid(string BlockName, string TypeName, string? Handle, string LayerName);

/// <summary>
/// RG: sva izravno pročitana ACIS tijela, redom pojavljivanja u datoteci. <see cref="ScanError"/> je opis razloga ako
/// izravno čitanje nije bilo moguće (npr. binarni DXF) — tada su popisi prazni; uvoz se zbog toga NE prekida.
/// </summary>
internal sealed record CadSolids(
    IReadOnlyList<CadRegion> Regions,
    IReadOnlyList<CadSolidEntity> Entities,
    IReadOnlyList<CadBlockSolid> BlockSolids,
    string? ScanError)
{
    public static CadSolids Failed(string reason) => new([], [], [], reason);
}

/// <summary>
/// Zajednička svojstva svakog entiteta. <see cref="LayerName"/> je <c>null</c> kad entitet nema sloj (tada vrijedi
/// sloj „0" i ne provjerava se skrivenost). <see cref="TypeName"/> je naziv tipa u parseru (za poruku o nepodržanom).
/// </summary>
internal abstract record CadEntity(
    string? Handle,
    string? LayerName,
    bool LayerFrozen,
    bool LayerVisible,
    CadPoint3 Normal,
    string TypeName);

internal sealed record CadLine(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    CadPoint3 Start, CadPoint3 End)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

internal sealed record CadCircle(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    CadPoint3 Center, double Radius)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>
/// Kutovi kako ih daje parser; R3-C (R3-D13): jedinica je IZRIČITA (<see cref="AngleUnit"/> — netDxf stupnjevi, ACadSharp
/// radijani). Pretvorbu u radijane radi isključivo <see cref="CadConversion"/>.
/// </summary>
internal sealed record CadArc(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    CadPoint3 Center, double Radius, double StartAngle, double EndAngle, CadAngleUnit AngleUnit = CadAngleUnit.Degrees)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>R3-C (R3-D13): jedinica kuta kako je zapisana u izvoru.</summary>
internal enum CadAngleUnit
{
    /// <summary>Stupnjevi (netDxf: ARC StartAngle/EndAngle, INSERT Rotation).</summary>
    Degrees,

    /// <summary>Radijani (ACadSharp: Arc.StartAngle/EndAngle, Insert.Rotation).</summary>
    Radians,
}

/// <summary>Vrh 2D polilinije: položaj u OCS-u i bulge prema sljedećem vrhu.</summary>
internal readonly record struct CadPolylineVertex(double X, double Y, double Bulge);

internal sealed record CadPolyline2D(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    IReadOnlyList<CadPolylineVertex> Vertices, bool IsClosed)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

internal sealed record CadPolyline3D(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    IReadOnlyList<CadPoint3> Vertices, bool IsClosed)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>
/// SPLINE — R2 (docs/design/R2-TESELACIJA-PLAN.md §8c): SIROVI podaci krivulje (puni vektor čvorova, kontrolne točke,
/// težine; prazne težine = neracionalno). Evaluator je zajednički <see cref="NurbsCurve"/> u Common (R2-D2).
/// R3-B (docs/design/R3-DWG-PLAN.md §10.2): zatvorenost je IZRIČITA — <see cref="Closure"/> (otvoren / zatvoren /
/// nepoznato) i <see cref="ClosureSource"/> (odakle je vrijednost). Adapter predaje što parser kaže i kako to zna;
/// pravilo uzorkovanja zatvorenog splinea (R2-D6) i postupanje s nepoznatim primjenjuje <see cref="CadConversion"/>.
/// </summary>
internal sealed record CadSpline(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    int Degree, IReadOnlyList<double> Knots, IReadOnlyList<CadPoint3> ControlPoints, IReadOnlyList<double> Weights,
    CadClosure Closure, CadClosureSource ClosureSource, CadSplineForm Form = CadSplineForm.Standard)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>
/// R3 P-B (docs/design/R3-DWG-PLAN.md §12.3, §12.14): IZRIČIT oblik zapisa podataka splinea. Brojevi točaka i čvorova
/// tumače se SAMO pravilom vlastitog oblika.
/// </summary>
internal enum CadSplineForm
{
    /// <summary>Standardni NURBS: čvorova = n + p + 1, domena [t_p, t_n] (DXF, netDxf; uključujući DXF zapis periodičnog).</summary>
    Standard,

    /// <summary>
    /// Jedan period (AutoCAD/ACadSharp DWG): n točaka, n + 1 čvorova t0 … tn, period T = tn − t0. Točka P[k] pripada bazi
    /// koja počinje na čvoru t[k] (izmjereno P-A2). Pretvorba: <see cref="NurbsCurve.TryCreatePeriodic"/>.
    /// </summary>
    PeriodicOnePeriod,
}

/// <summary>R3-B: zatvorenost krivulje kako je adapter zna. <see cref="Unknown"/> nije „otvoren".</summary>
internal enum CadClosure
{
    /// <summary>Izvor kaže da je krivulja otvorena.</summary>
    Open,

    /// <summary>Izvor kaže da je krivulja zatvorena (uzorkovanje po R2-D6).</summary>
    Closed,

    /// <summary>Izvor ne daje pouzdan podatak. Postupanje je privremeno (R3-D7, čeka uzorak S1).</summary>
    Unknown,
}

/// <summary>R3-B: porijeklo vrijednosti <see cref="CadClosure"/>.</summary>
internal enum CadClosureSource
{
    /// <summary>Pravilo parsera (netDxf <c>Spline.IsClosed</c>: prva = zadnja kontrolna točka, |Δ| ≤ <c>MathHelper.Epsilon</c> po komponenti).</summary>
    ParserRule,

    /// <summary>Zastavica zapisana u datoteci (npr. DWG/DXF zatvoren/periodičan), kad je dokazano pouzdano čitljiva.</summary>
    SourceFlag,

    /// <summary>Nema izvora (uz <see cref="CadClosure.Unknown"/>).</summary>
    None,
}

/// <summary>
/// E1: IZRIČITA semantika granica eliptičnog luka. Adapter predaje vrijednost kakvu daje parser i kaže što ona znači;
/// pretvorbu u parametar radi isključivo <see cref="CadConversion"/>.
/// </summary>
internal enum CadEllipseBounds
{
    /// <summary>Polarni kut krajnje točke od središta, u stupnjevima, u lokalnom okviru elipse (netDxf <c>StartAngle</c>/<c>EndAngle</c>).</summary>
    PolarAngleDegrees,

    /// <summary>Parametar elipse t u radijanima, točka = (a·cos t, b·sin t) (DXF kodovi 41/42; ACadSharp <c>StartParameter</c>/<c>EndParameter</c>).</summary>
    ParameterRadians,
}

/// <summary>
/// ELLIPSE: <see cref="MajorAxisFull"/>/<see cref="MinorAxisFull"/> su PUNE duljine osi; <see cref="RotationDeg"/> je kut
/// velike osi. <see cref="Start"/>/<see cref="End"/> su granice luka sa semantikom <see cref="Bounds"/> (E1, ADR-047 §9).
/// </summary>
internal sealed record CadEllipse(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    CadPoint3 Center, double MajorAxisFull, double MinorAxisFull, double RotationDeg,
    CadEllipseBounds Bounds, double Start, double End, bool IsFull)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>
/// INSERT. Blok se razrješava LIJENO (<see cref="Block"/>) — tek kad pretvorba prođe provjeru sloja, OCS-a i dubine,
/// kao prije R1; time ni ciklični blokovi ne razmotavaju se pri čitanju.
/// </summary>
internal sealed record CadInsert(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    Lazy<CadBlock> Block, CadPoint3 Position, double ScaleX, double ScaleY, double Rotation,
    CadAngleUnit RotationUnit = CadAngleUnit.Degrees)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>Definicija bloka: ime, ishodište i entiteti redoslijedom parsera.</summary>
internal sealed record CadBlock(string Name, CadPoint3 Origin, IReadOnlyList<CadEntity> Entities);

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16): entitet koji je ADAPTER odbio s konkretnim razlogom (npr. periodični SPLINE
/// bez jednoznačnog ili ispravnog izvornog zapisa). Pretvorba javlja <c>DEGENERATE_ENTITY</c> s <see cref="Message"/> i ne
/// daje geometriju — nikad zamjenu iz drugog izvora.
/// </summary>
internal sealed record CadRejected(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName, string Message)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);

/// <summary>
/// Entitet koji pretvorba ne podržava (dobiva <c>UNSUPPORTED_ENTITY</c> nakon provjera sloja i OCS-a). R3-C (R3-D13):
/// neobavezni <see cref="Reason"/> ulazi u poruku; bez njega je poruka doslovno ista kao prije (DXF).
/// </summary>
internal sealed record CadUnsupported(
    string? Handle, string? LayerName, bool LayerFrozen, bool LayerVisible, CadPoint3 Normal, string TypeName,
    string? Reason = null)
    : CadEntity(Handle, LayerName, LayerFrozen, LayerVisible, Normal, TypeName);
