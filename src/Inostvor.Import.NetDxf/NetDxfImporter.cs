// ============================================================================
// netDxf ADAPTER (izolacija biblioteke). R1 (ADR-047 §10.3): ovdje su SAMO otvaranje datoteke, provjere
// formata/verzije/EOF/vremenskog limita i pretvaranje grešaka parsera u ImportResult.Fail. Preslikavanje netDxf
// tipova u neutralne primitive je u NetDxfCadReader, a SVA pravila rezne geometrije u Inostvor.Import.Common
// (CadConversion). Uz izvoznik oznaka, ovo su jedine datoteke koje dodiruju netDxf API.
// Pretpostavljena netDxf 3.x API površina (verifikacija na prvom Windows buildu):
//   - DxfDocument.Load(path), DxfDocument.CheckDxfFileVersion(path, out bool)
//   - doc.Entities.All : IEnumerable<EntityObject>
//   - doc.DrawingVariables.InsUnits : netDxf.Units.DrawingUnits
//   - Line, Arc (stupnjevi, uvijek CCW), Circle, Polyline2D (Vertexes: Position/Bulge,
//     IsClosed), Polyline3D, Spline (Degree, Knots, ControlPoints, Weights, IsClosed — R2: bez PolygonalVertexes), Ellipse
//     (MajorAxis/MinorAxis = PUNE duljine osi, Rotation/StartAngle/EndAngle stupnjevi,
//     IsFullEllipse), Insert (Block.Origin/Entities, Position, Scale, Rotation)
//   - EntityObject.Layer (Name/IsVisible/IsFrozen), .Handle, .Normal
// Svako odstupanje API-ja lomi se ISKLJUČIVO ovdje — popravak je lokalan.
//
// POZNATA OGRANIČENJA netDxf-a (utvrđena na prvom buildu):
//   1. SPLINE samo s fit točkama (bez kontrolnih točaka i knot vektora) se NE
//      učitava. AutoCAD takve splineove piše legalno i sam izračuna krivulju.
//      Ako korisnici na to naiđu, rješenje je drugi importer kroz isti plugin
//      kontrakt (ADR-002), ne zaobilaženje ovdje.
//   2. Odrezana datoteka (bez završnog EOF markera) tjera parser u BESKONAČNO
//      čekanje. Zato uvoz ima predprovjeru strukture (HasEofMarker) i tvrdi
//      timeout (LoadWithTimeout) — aplikacija se nikad ne smije zamrznuti.
// ============================================================================
using netDxf;
using netDxf.Header;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// <see cref="IDxfImporter"/> implementacija nad netDxf bibliotekom.
/// Podržava DXF AutoCad2000+ (netDxf ograničenje — R12 zahtijeva drugi importer).
/// Sva geometrija izlazi u milimetrima, world koordinatama, s razriješenim
/// INSERT transformacijama i nasljeđivanjem layera (pravila: <see cref="CadConversion"/>).
/// </summary>
internal sealed class NetDxfImporter : IDxfImporter
{
    /// <summary>
    /// F0 (ADR-047 §5.4): ručna verzija NAŠIH pravila uvoza/pretvorbe (OCS, blokovi, jedinice, teselacija, slojevi, degeneracije).
    /// POVEĆATI pri svakoj promjeni ovog importera koja može promijeniti <c>ImportedEntity</c>; tada se NE dira
    /// <c>CacheKey.PipelineVersion</c> (on pokriva sve nakon <c>ImportedEntity</c>).
    /// R1 (D-R1-3): uključuje i zajedničku pretvorbu — promjena <c>CadConversionRules.Version</c> MORA podići i ovu
    /// vrijednost (zaštitni test fiksira par).
    /// </summary>
    // v2: E1 — usklađeno s CadConversionRules.Version 2 (granice eliptičnog luka).
    // v3: RG — usklađeno s CadConversionRules.Version 3 (REGION, 3DSOLID/BODY; docs/design/RG-REGION-PLAN.md).
    // v4: R2 — usklađeno s CadConversionRules.Version 4 (vlastiti evaluator splinea; docs/design/R2-TESELACIJA-PLAN.md).
    // v5: R3 P-C — usklađeno s CadConversionRules.Version 5 (periodični DXF SPLINE).
    // v6: Common v5.1 — usklađeno s CadConversionRules.Version 6 (docs/design/R3-DWG-PLAN.md §16.19).
    // v7: B1 — usklađeno s CadConversionRules.Version 7 (SPLINE po ogradi zakrivljenosti; §16.20).
    internal const int ConversionRulesVersion = 7;

    private readonly ImportSettings _settings;

    public NetDxfImporter(ImportSettings? settings = null)
    {
        _settings = settings ?? ImportSettings.Default;
        CadConversionRules.RequireRuleTolerance(_settings); // I-5: fail-fast, ne tek pri uvozu
    }

    public string Name => "netDxf";

    public ImportResult Import(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ImportResult.Fail("Putanja datoteke nije zadana.");
        }

        if (!File.Exists(filePath))
        {
            return ImportResult.Fail(FormattableString.Invariant($"Datoteka ne postoji: {filePath}"));
        }

        try
        {
            var version = DxfDocument.CheckDxfFileVersion(filePath, out _);
            if (version == DxfVersion.Unknown)
            {
                // Razlikuj STVARNO ne-DXF smeće od valjanog ali MINIMALNOG DXF-a bez
                // HEADER sekcije ($ACADVER nedostaje) — "entities-only" izvoz starih
                // CAM/nesting programa (regresija: DXFPAR10.DXF). AutoCAD takve čita,
                // netDxf ne — poruka mora reći ISTINU i uputiti na rješenje.
                return ImportResult.Fail(LooksLikeHeaderlessDxf(filePath)
                    ? "DXF bez HEADER sekcije ($ACADVER nedostaje) — stari \"entities-only\" izvoz. netDxf parser ga ne podržava: otvoriti u CAD-u i spremiti kao DXF 2000 ili noviji."
                    : "Datoteka nije prepoznata kao DXF.");
            }

            if (version < DxfVersion.AutoCad2000)
            {
                return ImportResult.Fail(FormattableString.Invariant(
                    $"DXF verzija '{version}' nije podržana netDxf parserom (minimalno AutoCad2000). Starije datoteke (R12/R13/R14) spremiti u noviji format ili koristiti drugi importer."));
            }

            // OBRANA 1: struktura. Odrezana datoteka (bez završnog EOF markera) tjera
            // netDxf parser u beskonačno čekanje — hvatamo je prije nego uđe u parser.
            if (!HasEofMarker(filePath))
            {
                return ImportResult.Fail(
                    "DXF datoteka je nepotpuna (nedostaje završni EOF marker) — vjerojatno oštećena ili prekinut prijenos.");
            }

            var doc = LoadWithTimeout(filePath);
            if (doc is null)
            {
                return ImportResult.Fail("netDxf nije uspio učitati datoteku (oštećena ili nevaljana struktura).");
            }

            // R1: čitanje neutralnog modela i zajednička pretvorba ostaju u ISTOM try/catch opsegu kao prije —
            // iznimka bilo gdje u njima daje istu Fail poruku.
            // RG: ACIS tijela koja netDxf odbacuje čitaju se izravno i prilažu dokumentu; pravila su u CadConversion.
            // Čitanje nikad ne baca.
            // R3 P-C: periodični SPLINE iz izvornog zapisa — čitač samo ako dokument ima SPLINE (zasebno od REGION-a).
            var splines = PeriodicSplineResolver.CollectSplines(doc);
            var periodic = splines.Count == 0 ? null : new PeriodicSplineResolver(DxfPeriodicSplineReader.Read(filePath), splines);
            var document = NetDxfCadReader.Read(doc, periodic) with { Solids = DxfSolidScanner.Scan(filePath, doc) };
            return CadConversion.Convert(document, _settings);
        }
        catch (TimeoutException ex)
        {
            return ImportResult.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            // Import je granica sustava: parser iznimke postaju Fail rezultat (Baseline v1.1).
            return ImportResult.Fail(FormattableString.Invariant($"Greška pri čitanju DXF-a: {ex.Message}"));
        }
    }

    /// <summary>
    /// Prepoznaje valjani ali MINIMALNI DXF bez HEADER sekcije: počinje group codeom
    /// "0"/"SECTION" i sadrži ENTITIES — struktura koju CheckDxfFileVersion odbija
    /// (nema $ACADVER), a stvarni je DXF (stari "entities-only" izvozi).
    /// </summary>
    private static bool LooksLikeHeaderlessDxf(string filePath)
    {
        const int HeadBytes = 2048;

        using var stream = File.OpenRead(filePath);
        var count = (int)Math.Min(HeadBytes, stream.Length);
        if (count == 0)
        {
            return false;
        }

        var buffer = new byte[count];
        stream.ReadExactly(buffer);
        var head = System.Text.Encoding.ASCII.GetString(buffer);

        return head.Contains("SECTION", StringComparison.Ordinal)
            && head.Contains("ENTITIES", StringComparison.Ordinal);
    }

    /// <summary>
    /// OBRANA 1: brza provjera da datoteka završava DXF EOF markerom. Čita samo
    /// zadnjih nekoliko stotina bajtova — jeftino i hvata odrezane datoteke.
    /// </summary>
    private static bool HasEofMarker(string filePath)
    {
        const int TailBytes = 512;

        using var stream = File.OpenRead(filePath);
        var length = stream.Length;
        if (length == 0)
        {
            return false;
        }

        var count = (int)Math.Min(TailBytes, length);
        stream.Seek(-count, SeekOrigin.End);
        var buffer = new byte[count];
        stream.ReadExactly(buffer);

        var tail = System.Text.Encoding.ASCII.GetString(buffer);
        foreach (var line in tail.Split('\n'))
        {
            if (line.Trim().Equals("EOF", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// OBRANA 2: tvrdi vremenski limit. Nijedna predprovjera ne može pokriti sve
    /// načine na koje parser može zapeti na patološkom ulazu, pa uvoz koji premaši
    /// limit prekidamo jasnom porukom — aplikacija se NIKAD ne zamrzava.
    ///
    /// Napomena: netDxf nema mehanizam prekida, pa dretva ostaje visjeti dok proces
    /// traje. To je prihvatljivo (jedna zaglavljena dretva umjesto zamrznute
    /// aplikacije); alternativa bi bio zaseban proces, što V1 ne opravdava.
    /// </summary>
    private DxfDocument? LoadWithTimeout(string filePath)
    {
        if (_settings.TimeoutSeconds <= 0)
        {
            return DxfDocument.Load(filePath);
        }

        var task = Task.Run(() => DxfDocument.Load(filePath));
        if (task.Wait(TimeSpan.FromSeconds(_settings.TimeoutSeconds)))
        {
            return task.Result;
        }

        throw new TimeoutException(FormattableString.Invariant(
            $"Uvoz DXF-a prekinut nakon {_settings.TimeoutSeconds} s — datoteka je prevelika ili oštećena."));
    }
}
