using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Stvarne ulazna i izlazna točka jednog komada na limu: gdje baklja probija i gdje ostaje nakon zadnjeg
/// lead-outa. Dolaze iz VEĆ TRANSFORMIRANOG toolpatha (<c>SheetProgram.Operations</c>) — ne računaju se ovdje.
/// </summary>
public sealed record PlacementPathEnds(Point2 Entry, Point2 Exit);

/// <summary>
/// Ulaz u strategiju redoslijeda komada na limu.
///
/// ZAŠTO SE GABARITI PREDAJU IZVANA: <c>Placement.BoundingBox</c> u modelu je IZVEDEN podatak koji zna
/// zastarjeti (N2d nalaz: okvir [394..594] uz crtež [294..494]) — ViewModel ga preračunava iz kontura pri
/// svakoj obnovi, ali ne upisuje natrag. Strategija zato prima SVJEŽE gabarite, a ne čita ih iz placementa.
///
/// ZAŠTO NE <c>Placement.Position</c>: to je TRANSLACIJA, a ne središte komada — DXF ne počinje u ishodištu.
/// </summary>
public sealed record SheetCutOrderInput
{
    public required IReadOnlyList<Placement> Placements { get; init; }

    /// <summary>Svježi gabarit po <c>Placement.Id</c>. Komad bez gabarita ide na kraj (determinističko).</summary>
    public required IReadOnlyDictionary<Guid, Aabb> Bounds { get; init; }

    /// <summary>
    /// Stvarne ulazne/izlazne točke po <c>Placement.Id</c>. PRAZNO kad putanja nije dostupna (lim nije spreman
    /// za G-kod) — strategije koje o njima ovise tada NE smiju izmišljati red.
    /// </summary>
    public IReadOnlyDictionary<Guid, PlacementPathEnds> PathEnds { get; init; }
        = new Dictionary<Guid, PlacementPathEnds>();
}

/// <summary>
/// Redoslijed rezanja KOMADA na limu (N4c). Namjerno ODVOJEN ugovor od <see cref="ICutOrderStrategy"/>, koji
/// slaže konture UNUTAR dijela: onaj radi nad <c>CutSequence</c> + <c>Contour</c> i interno razrješava
/// vlasništvo rupa preko <c>ContourKind</c> — pojmova kojih na razini placementa nema. Guranje placementa u
/// taj potpis značilo bi izmišljati lažne konture.
///
/// Strategija NIJE autoritet redoslijeda. Ona samo izračuna novu listu; autoritet postaje tek
/// <c>NestedSheet.Placements</c> nakon što je operater primijeni.
/// </summary>
public interface ISheetCutOrderStrategy
{
    /// <summary>Stabilan id (npr. "zig-zag"). Sprema se na lim kao trag zadnje primijenjene strategije.</summary>
    string Id { get; }

    /// <summary>Naziv za operatera.</summary>
    string DisplayName { get; }

    /// <summary>
    /// Nova lista — ISTI placementi, samo drugim redom. Geometrija, pozicije i identiteti se NE diraju.
    /// </summary>
    IReadOnlyList<Placement> Order(SheetCutOrderInput input);
}

/// <summary>Rezolucija po Id-u iz DI registracija; nepoznat Id → deterministički fallback, nikad iznimka.</summary>
public interface ISheetCutOrderStrategyProvider
{
    IReadOnlyList<ISheetCutOrderStrategy> Strategies { get; }

    ISheetCutOrderStrategy Resolve(string strategyId);
}
