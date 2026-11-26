using Inostvor.Core.Model.Simulation;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Viewport;
using SkiaSharp;

namespace Inostvor.Rendering.Skia;

/// <summary>
/// Crta scenu na SKCanvas. NEMA CAM logike — isključivo prikaz stanja iz jezgre.
/// Redoslijed rada po frameu: culling (AabbTree) → sub-pixel LOD → crtanje
/// (lukovi iz display cachea). Renderer je stateless osim display cachea koji
/// se veže uz scenu i mijenja s njom.
/// </summary>
public sealed class SceneRenderer : IDisposable
{
    private static readonly SKColor BackgroundColor = new(0x1E, 0x1E, 0x1E);
    private static readonly SKColor OuterColor = new(0x4E, 0xC9, 0xB0);       // teal — vanjske
    private static readonly SKColor HoleColor = new(0x56, 0x9C, 0xD6);        // plava — rupe
    private static readonly SKColor OpenColor = new(0xD1, 0x9A, 0x66);        // narančasta — otvorene
    private static readonly SKColor VirtualSheetOutlineColor = new(0x8C, 0x96, 0xA0); // neutralno sivo-plava — okvir lima, ne miješa se s pierce/lead
    private static readonly SKColor UnclassifiedColor = new(0x80, 0x80, 0x80);
    private static readonly SKColor HighlightColor = new(0xFF, 0xD7, 0x00);   // žuta — selekcija
    private static readonly SKColor ErrorMarkerColor = new(0xF4, 0x47, 0x47);

    private static readonly SKColor FillColor = new(0x4E, 0xC9, 0xB0, 0x24);  // teal, poluprozirno — „proizvod"

    // N2b-1: lim je PODLOGA, ne rez. Nijansu svjetliji od pozadine (0x1E) da se obojene pozicije na njemu
    // vide, ali dovoljno neutralan da ne natkriljuje geometriju. Rub je još jedan korak svjetliji, da se
    // granica lima jasno čita i kad je dio preko nje.
    private static readonly SKColor SheetFillColor = new(0x2D, 0x2D, 0x2D);
    private static readonly SKColor SheetEdgeColor = new(0x55, 0x55, 0x55);

    private readonly SKPaint _sheetFill = new() { IsAntialias = false, Style = SKPaintStyle.Fill, Color = SheetFillColor };
    private readonly SKPaint _sheetEdge = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = SheetEdgeColor,
    };

    /// <summary>
    /// Korak B: gabarit stvarnog reza. Crtkani zeleni okvir + natpis s mjerom.
    ///
    /// Namjerno NE liči na referencu lima (puna bijela crta s osima): to su dvije različite tvrdnje —
    /// „ovoliko materijala imam" i „ovoliko ga trošim" — pa ih operater mora razlikovati na prvi pogled.
    /// Crtkano jer okvir ne postoji fizički; zeleno jer se ta boja u sceni ne koristi ni za što drugo.
    /// </summary>
    private static readonly SKColor CutBoundsColor = new(0x7C, 0xE0, 0x7C);

    private readonly SKPaint _cutBoundsStroke = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1.5f,
        Color = CutBoundsColor,
        PathEffect = SKPathEffect.CreateDash([8f, 6f], 0f),
    };

    private readonly SKPaint _cutBoundsText = new() { IsAntialias = true, Color = CutBoundsColor };

    /// <summary>Linija zadnjeg reza za koristan ostatak: puna narančasta crta (stvarni rez, za razliku od crtkanog gabarita).</summary>
    private static readonly SKColor RemnantColor = new(0xFF, 0xA7, 0x3B);

    private readonly SKPaint _remnantStroke = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 2.0f,
        Color = RemnantColor,
    };

    private readonly SKPaint _remnantText = new() { IsAntialias = true, Color = RemnantColor };

    /// <summary>N2b-2: naglašen vanjski obris postavljenog komada (odabran / s problemom).</summary>
    private readonly SKPaint _groupOutline = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
    };

    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = FillColor };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
    private readonly SKPaint _gridPaint = new() { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = new SKColor(0x6A, 0x6A, 0x6A) };
    private readonly SKPaint _highlightStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.8f, Color = HighlightColor };

    // Izrez 7d: isti izgled kao _highlightStroke, ali s OBLIM spojem — koristi se samo za prorijedjeni niz odabranih
    // kontura (tupi kutovi, bez miter siljaka na oštrim zavojima). _highlightStroke se ne mijenja.
    private readonly SKPaint _selectionRunStroke = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 2.8f,
        Color = HighlightColor,
        StrokeJoin = SKStrokeJoin.Round,
    };

    // ADR-024: NE REZATI kontura — iscrtkano sivo (jasan signal „neće se rezati"), i deblje kad je odabrana.
    private readonly SKPaint _excludedStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, Color = new(0x9A, 0x9A, 0x9A),
        PathEffect = SKPathEffect.CreateDash([5f, 4f], 0f),
    };

    private readonly SKPaint _excludedHighlightStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.8f, Color = new(0xC8, 0xC8, 0xC8),
        PathEffect = SKPathEffect.CreateDash([6f, 4f], 0f),
    };
    private readonly SKPaint _markerStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = ErrorMarkerColor };

    private static readonly SKColor RapidColor = new(0x6A, 0x6A, 0x6A);
    private static readonly SKColor CutPathColor = new(0xE8, 0x4D, 0x4D);      // crvena — rez
    private static readonly SKColor LeadColor = new(0x98, 0xC3, 0x79);          // zelena — leadovi
    private static readonly SKColor TorchOnColor = new(0xFF, 0xA5, 0x00);
    private static readonly SKColor TorchOffColor = new(0x9C, 0x9C, 0x9C);

    // Nalaz 6.3: PRVI brzi hod (nul-točka → prvi probod) jedini je potez koji operatera zanima prije starta —
    // odakle baklja kreće. Dosad se crtao identično kao prijelazi između kontura pa se u njima gubio. Razlika je
    // SAMO u boji: crtkanje i debljina ostaju isti, da se ne čita kao druga vrsta poteza.
    private static readonly SKColor FirstRapidColor = new(0xC6, 0x78, 0xDD); // ljubičasta — ne koristi se drugdje u paleti

    private readonly SKPaint _rapidStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, Color = RapidColor,
        PathEffect = SKPathEffect.CreateDash([6f, 4f], 0f),
    };

    private readonly SKPaint _firstRapidStroke = new()
    {
        // Mrvicu deblja od ostalih rapida (1.8 vs 1.0) — sama boja se na sivoj pozadini nedovoljno isticala.
        // Uzorak crtkanja ostaje identičan, da se i dalje čita kao brzi hod, a ne kao druga vrsta poteza.
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, Color = FirstRapidColor,
        PathEffect = SKPathEffect.CreateDash([6f, 4f], 0f),
    };

    /// <summary>
    /// N4c: prijelaz S KOMADA NA KOMAD. Jedini brzi hod koji operater može skratiti mijenjanjem redoslijeda
    /// (N3), pa mora biti prepoznatljiv na prvi pogled — na limu s 288 sekvenci utapao bi se među prijelazima
    /// unutar komada, kojih je desetak puta više.
    /// </summary>
    private static readonly SKColor BetweenPartsRapidColor = new(0x4F, 0xC3, 0xF7); // cijan

    private readonly SKPaint _emptyTravelFlashStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4.5f, Color = new SKColor(0xB3, 0xE9, 0xFF),
        PathEffect = SKPathEffect.CreateDash([12f, 6f], 0f),
    };

    private readonly SKPaint _betweenPartsRapidStroke = new()
    {
        // Deblja (2.0) i s DULJIM crticama (12/6 umjesto 6/4): razlikuje se i po boji i po ritmu, pa se vidi
        // i kad crta prelazi preko obojenih komada gdje sama boja gubi kontrast.
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.0f, Color = BetweenPartsRapidColor,
        PathEffect = SKPathEffect.CreateDash([12f, 6f], 0f),
    };

    private readonly SKPaint _toolpathStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f };

    // ADR-040 A-6: diskretan jantarni „halo" ispod reznog segmenta pogođenog Path Rule-om — prigušen i
    // poluprozirn (crvena putanja ostaje na vrhu, samo suptilno naznačimo zahvaćene dionice; bez šarenila).
    private static readonly SKColor RuleAccentColor = new(0xD9, 0xA0, 0x4A, 0x9C); // jantarna, ~61% alpha
    private readonly SKPaint _ruleHalo = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4.2f, StrokeCap = SKStrokeCap.Round,
        Color = RuleAccentColor,
    };
    // Nalaz 9.2: pojas STVARNE širine reza (kerf). Širina se postavlja po frameu iz tehnologije programa
    // (mm × camera.Scale), za razliku od svih ostalih poteza koji su fiksni u pikselima — zato je ovdje
    // StrokeWidth namjerno neinicijaliziran. Round cap/join: mlaz je okrugao, pa su i krajevi i kutovi
    // zaobljeni; oštri spoj bi lagao o materijalu u kutu.
    private static readonly SKColor KerfBandColor = new(0xD0, 0x50, 0x50, 0x66); // prigušeno crveno, ~40% alpha
    private readonly SKPaint _kerfBand = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        Color = KerfBandColor,
    };

    private readonly SKPaint _torchFill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _torchRing = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.0f };

    // ADR-023 Faza B: preview markeri (pierce/start + smjer reza + lead ulaz) — projekcija ToolpathProgram-a.
    private static readonly SKColor PierceColor = new(0xFF, 0xA5, 0x00);   // narančasta — probijanje
    private static readonly SKColor ArrowColor = new(0xF0, 0xF0, 0xF0);    // svijetla — smjer reza
    private readonly SKPaint _pierceStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = PierceColor };
    private readonly SKPaint _pierceFill = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = PierceColor };
    private readonly SKPaint _arrowPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ArrowColor };
    private readonly SKPaint _leadArrowPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = LeadColor };

    // ADR-020: viewport referenca — footprint (AABB) + origin (0,0) križ + dimenzije.
    private static readonly SKColor FootprintColor = new(0x70, 0x70, 0x70);
    private static readonly SKColor OriginXColor = new(0xE0, 0x66, 0x66);   // X+ crvenkasto (CAD konvencija)
    private static readonly SKColor OriginYColor = new(0x66, 0xE0, 0x66);   // Y+ zelenkasto
    private static readonly SKColor DimTextColor = new(0xB0, 0xB0, 0xB0);

    private readonly SKPaint _footprintStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, Color = FootprintColor,
        PathEffect = SKPathEffect.CreateDash([4f, 3f], 0f),
    };

    // NUL-TOČKA I MJERE SU 2× VEĆE (odluka Ivana, nalaz iz stvarnog rasporeda): na limu 600×600 s četrnaest
    // pozicija križ nul-točke se gubio među putanjama, a mjere lima i gabarita reza bile su nečitljive.
    // Sve je u PIKSELIMA i ne skalira se zumom, pa je jedina poluga sama veličina.
    private readonly SKPaint _originXStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3.2f, Color = OriginXColor };
    private readonly SKPaint _originYStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3.2f, Color = OriginYColor };
    private readonly SKPaint _originDot = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = OriginXColor };

    /// <summary>Ispuna vrha Y+ strelice. X+ koristi <see cref="_originDot"/> — ista boja, ista uloga.</summary>
    private readonly SKPaint _originYFill = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = OriginYColor };

    private readonly SKPaint _dimTextPaint = new() { IsAntialias = true, Color = DimTextColor };
    private readonly SKFont _dimFont = new() { Size = 20f };

    // N2d: okvir selekcije (rubber-band). Window = PUNA linija, Crossing = ISPREKIDANA — CAD konvencija, i
    // jedini način da operater tijekom povlačenja zna hoće li uhvatiti i ono što okvir samo dodiruje.
    // Ispuna je vrlo blijeda: okvir mora biti čitljiv preko lima, a ne skrivati komade ispod sebe.
    private static readonly SKColor BandColor = new(0x7A, 0xC6, 0xFF);
    private readonly SKPaint _bandWindowStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, Color = BandColor,
    };

    private readonly SKPaint _bandCrossingStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, Color = BandColor,
        PathEffect = SKPathEffect.CreateDash([6f, 4f], 0f),
    };

    private readonly SKPaint _measureStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = new SKColor(0xFF, 0xD2, 0x3F),
        PathEffect = SKPathEffect.CreateDash([8f, 5f], 0f),
    };

    private readonly SKPaint _previewStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, Color = new SKColor(0x5F, 0xE0, 0xFF),
        PathEffect = SKPathEffect.CreateDash([6f, 4f], 0f),
    };

    // Pregled u boji vlastitog entiteta (npr. rubovi rezanja kod TRIM-a): puna, deblja linija.
    private readonly SKPaint _previewOwnStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f };

    private readonly SKPaint _measureTextPaint = new() { IsAntialias = true, Color = new SKColor(0xFF, 0xD2, 0x3F) };
    private readonly SKFont _measureFont = new() { Size = 12f };

    private readonly SKPaint _snapStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, Color = new SKColor(0xFF, 0xE0, 0x3A),
    };

    private readonly SKPaint _snapHalo = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(0xFF, 0xE0, 0x3A, 0x38) };
    private readonly SKPaint _snapLabelBack = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(0x1B, 0x1B, 0x1B, 0xE0) };
    private readonly SKPaint _snapLabelText = new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(0xFF, 0xE0, 0x3A) };
    private readonly SKFont _snapLabelFont = new() { Size = 12f };

    private readonly SKPaint _trackStroke = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, Color = new SKColor(0x9A, 0xD6, 0xFF, 0xC0),
        PathEffect = SKPathEffect.CreateDash([5f, 4f], 0f),
    };

    private readonly SKPaint _bandFill = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(0x7A, 0xC6, 0xFF, 0x22),
    };

    // N3: redni broj rezanja na komadu.
    //
    // MAGENTA, i to namjerno: to je jedina boja koje u sceni nema nigdje drugdje. Dvije prethodne nisu radile
    // iz istog razloga — bile su boja koja u sceni već nešto znači:
    //   bijela  = geometrija (DXF) i strelice smjera → broj je tonuo u njih,
    //   jantarna ≈ narančasta reza, koja okružuje svaki komad → broj se stapao s vlastitim obrubom.
    // Podloga je NEPROZIRNA; dok je propuštala (alpha 0xC0), boja pozicije se miješala u natpis.
    //
    // Bijela ostaje rezervirana za geometriju — ako strelice smjera jednom dobiju vlastitu boju, magenta je
    // već zauzeta i ne treba je dirati.
    private readonly SKPaint _labelPaint = new() { IsAntialias = true, Color = new SKColor(0xFF, 0x2F, 0xD0) };
    private readonly SKPaint _labelBackdrop = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(0x10, 0x10, 0x10),
    };

    private readonly SKFont _labelFont = new() { Size = 19f, Embolden = true };

    // N5.11 M3: luk lokota (tijelo se puni s `_labelPaint`) — ista magenta kao broj, da se čitaju kao jedna oznaka.
    private readonly SKPaint _lockShackle = new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, Color = new SKColor(0xFF, 0x2F, 0xD0),
    };

    private const float LockWidth = 11f;
    private const float LockGap = 4f;

    private DisplayTessellation _display = new();
    private IReadOnlyList<SceneSegment>? _displayOwner;
    private readonly List<SceneSegment> _visibleBuffer = new(4096);
    private readonly RenderScene.OrderedQueryScratch _orderedScratch = new();
    private bool _visibleOrdered; // _visibleBuffer je vec u redoslijedu crtanja (QueryVisibleOrdered) — sortiranje segmenata se preskace

    // Izrez 7c: stanje prorjedjivanja (koristi se SAMO kad je DecimateSubPixel ukljucen).

    // Skupno crtanje pojedinačnih linija iste olovke (boja + debljina): redoslijed crtanja je sačuvan jer se paket ispisuje prije svakog drugog crtanja.
    private const int LineBatchCapacity = 8192; // točaka (parovi)
    private readonly SKPoint[] _lineBatch = new SKPoint[LineBatchCapacity];
    private int _lineBatchCount;
    private SKPaint? _lineBatchPaint;
    private SKColor _lineBatchColor;
    private float _lineBatchWidth;

    // Pri vrlo velikom zumu krajevi duzine su desetci milijuna piksela: float i Skiin rasterizator tada gube ili brisu liniju.
    // Takve duzine se prije crtanja izrezu na vidljivo podrucje (Liang-Barsky, double).
    private static bool ClipHugeSegment(ref SKPoint a, ref SKPoint b, SKRect view)
    {
        const float huge = 1e6f;
        if (MathF.Abs(a.X) < huge && MathF.Abs(a.Y) < huge && MathF.Abs(b.X) < huge && MathF.Abs(b.Y) < huge)
        {
            return true;
        }

        double x0 = a.X, y0 = a.Y, dx = (double)b.X - a.X, dy = (double)b.Y - a.Y;
        double xmin = view.Left - 64, xmax = view.Right + 64, ymin = view.Top - 64, ymax = view.Bottom + 64;
        double t0 = 0, t1 = 1;
        double[] p = [-dx, dx, -dy, dy];
        double[] q = [x0 - xmin, xmax - x0, y0 - ymin, ymax - y0];
        for (var i = 0; i < 4; i++)
        {
            if (p[i] == 0)
            {
                if (q[i] < 0)
                {
                    return false;
                }

                continue;
            }

            var t = q[i] / p[i];
            if (p[i] < 0)
            {
                if (t > t1)
                {
                    return false;
                }

                t0 = Math.Max(t0, t);
            }
            else
            {
                if (t < t0)
                {
                    return false;
                }

                t1 = Math.Min(t1, t);
            }
        }

        a = new SKPoint((float)(x0 + (t0 * dx)), (float)(y0 + (t0 * dy)));
        b = new SKPoint((float)(x0 + (t1 * dx)), (float)(y0 + (t1 * dy)));
        return true;
    }

    private void AddBatchLine(SKCanvas canvas, SKPaint paint, SKColor color, float width, SKPoint a, SKPoint b)
    {
        if (!ClipHugeSegment(ref a, ref b, canvas.LocalClipBounds))
        {
            return;
        }

        if (_lineBatchCount > 0
            && (!ReferenceEquals(_lineBatchPaint, paint) || _lineBatchColor != color || _lineBatchWidth != width))
        {
            FlushLineBatch(canvas);
        }

        if (_lineBatchCount == 0)
        {
            _lineBatchPaint = paint;
            _lineBatchColor = color;
            _lineBatchWidth = width;
        }

        _lineBatch[_lineBatchCount++] = a;
        _lineBatch[_lineBatchCount++] = b;
        if (_lineBatchCount == LineBatchCapacity)
        {
            FlushLineBatch(canvas);
        }
    }

    private void FlushLineBatch(SKCanvas canvas)
    {
        if (_lineBatchCount == 0 || _lineBatchPaint is null)
        {
            _lineBatchCount = 0;
            return;
        }

        var flushStart = Diagnostics is not null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var paint = _lineBatchPaint;
        var currentColor = paint.Color;
        var currentWidth = paint.StrokeWidth;
        paint.Color = _lineBatchColor;
        paint.StrokeWidth = _lineBatchWidth;
        if (_lineBatchCount == LineBatchCapacity)
        {
            canvas.DrawPoints(SKPointMode.Lines, _lineBatch, paint);
        }
        else
        {
            var exact = new SKPoint[_lineBatchCount];
            Array.Copy(_lineBatch, exact, _lineBatchCount);
            canvas.DrawPoints(SKPointMode.Lines, exact, paint);
        }

        paint.Color = currentColor;
        paint.StrokeWidth = currentWidth;
        _lineBatchCount = 0;
        if (Diagnostics is not null)
        {
            _dxFlushTicks += System.Diagnostics.Stopwatch.GetTimestamp() - flushStart;
            _dxFlushCount++;
        }
    }
    private readonly SKPath _runPath = new();
    private long[] _sortKeys = [];
    private SceneSegment[] _sortItems = [];
    private int _sortedCount = -1; // -1 = niz za ovaj frame jos nije sortiran

    // ADR-023: vidljivost slojeva (Display Options). Default = svi implementirani slojevi.
    private ViewportLayers _layers =
        ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Toolpath | ViewportLayers.Leads
        | ViewportLayers.Markers | ViewportLayers.Reference | ViewportLayers.Selection | ViewportLayers.Rules
        | ViewportLayers.Sheet;   // N2b-1: bezopasno po defaultu — crta se samo kad scena NOSI lim

    /// <summary>Vidljivi slojevi viewporta (ADR-023) — Display Options prebacuje ove bitove.</summary>
    /// <summary>
    /// Nalaz 9.2: prikaz reza u STVARNOJ širini kerfa (SheetCAM-ov toggle). Isključeno = današnji prikaz,
    /// tanka linija sa strelicama. Uključeno = pojas širine kerfa ISPOD te linije, na svemu što reže
    /// (rez, overcut, lead-in, lead-out) — rapidi ne režu, pa ih nema.
    ///
    /// Putanja koju crtamo VEĆ JEST kerf-kompenzirana središnjica (<c>KerfOffsetService</c>: Outer +kerf/2
    /// van, Hole −kerf/2 unutra), pa je pojas doslovno isti potez druge debljine — nema nove geometrije ni
    /// ijednog CAM izračuna. Otvorene konture nemaju kompenzaciju (režu se po središnjici, odluka V1), pa je
    /// ondje pojas centriran na samu geometriju — fizički točno, ali izgleda drugačije nego kod zatvorenih.
    /// </summary>
    public bool ShowKerfWidth { get; set; }

    /// <summary>
    /// Nesting N1: zamjena boje podloge. Zadano (null) = <c>BackgroundColor</c>, pa se canvas ne mijenja.
    /// Sličice u Nestingu postavljaju PROZIRNU podlogu, jer stoje na svijetloj kartici — tamna ploha ondje
    /// guta sitnu geometriju. Podloga se inače uvijek čisti, pa je bez ovoga bila zapečena u bitmap.
    /// </summary>
    public SKColor? BackgroundOverride { get; set; }

    /// <summary>Korisničke boje lima (ispuna i rub), 0xRRGGBB. <c>null</c> = zadana boja.</summary>
    public void SetSheetColors(int? fill, int? edge)
    {
        _sheetFill.Color = ToSk(fill, SheetFillColor);
        _sheetEdge.Color = ToSk(edge, SheetEdgeColor);
    }

    private SceneElementColors? _elementColors;

    /// <summary>
    /// Korisničke boje elemenata prikaza (GRID, okviri odabira, pregled, gripovi). <c>null</c> ili pojedino polje
    /// <c>null</c> = zadana boja.
    /// </summary>
    public SceneElementColors? ElementColors
    {
        get => _elementColors;
        set
        {
            _elementColors = value;
            _gridPaint.Color = ToSk(value?.Grid, new SKColor(0x6A, 0x6A, 0x6A));
            var window = ToSk(value?.SelectionWindow, BandColor);
            var crossing = ToSk(value?.SelectionCrossing, BandColor);
            _bandWindowStroke.Color = window;
            _bandCrossingStroke.Color = crossing;
            _previewStroke.Color = ToSk(value?.Preview, new SKColor(0x5F, 0xE0, 0xFF));
            _gripFill.Color = ToSk(value?.Grip, new SKColor(0x00, 0xFF, 0xFF));
            _gripHotFill.Color = ToSk(value?.GripHot, new SKColor(0xFF, 0x20, 0x20));
        }
    }

    private static SKColor ToSk(int? rgb, SKColor fallback)
        => rgb is { } v ? new SKColor((byte)((v >> 16) & 0xFF), (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF)) : fallback;

    /// <summary>
    /// Nesting N1: boja ispune POZICIJE (<see cref="PartColor"/>). Zadano (null) = neutralni teal, pa se
    /// canvas i galerija ne mijenjaju. Nesting ovime daje svakoj poziciji vlastitu boju, istu onu koju će
    /// nositi i na limu. Obris ostaje po vrsti konture — boja govori KOJA je pozicija, obris ŠTO je unutar nje.
    /// </summary>
    public SKColor? FillOverride { get; set; }

    public ViewportLayers Layers
    {
        get => _layers;
        set => _layers = value;
    }

    /// <summary>Statistika zadnjeg framea (dijagnostika/benchmark).</summary>
    public int LastVisibleCount { get; private set; }

    public int LastDrawnCount { get; private set; }

    /// <summary>
    /// Izrez 7c/7d (dijagnostika): broj crtanih linijskih primitiva zadnjeg framea u prolazu geometrije i u overlayima
    /// isticanja/odabira — svaki <c>DrawLine</c>, svaka tetiva luka i svaki segment prorijedjenog niza. Za usporedbu s/bez <see cref="DecimateSubPixel"/>.
    /// </summary>
    public int LastPrimitiveCount { get; private set; }

    /// <summary>
    /// Brzi put crtanja za CAD pregled (zadano ISKLJUCENO). GEOMETRIJSKI VJERAN: svaki segment, i sub-pixel, crta se kao zasebna linija s
    /// TOCNIM krajevima — nema prorjedjivanja, spajanja ni izostavljanja tocaka. Ubrzanje dolazi iz grupiranja (konture u redoslijedu
    /// konture i indeksa) i skupne predaje linija iste olovke Skiji (jedan <c>DrawPoints</c>), uz sacuvan redoslijed crtanja.
    /// Ukljucuje ga samo CAD pregled; JOB, Single Part i Nesting sličice ga ne diraju. Ne mijenja
    /// <see cref="DisplayTessellation.ShouldCull"/>.
    /// </summary>
    public bool DecimateSubPixel { get; set; }

    /// <summary>Dijagnostika (samo kad je postavljeno, npr. uz INOSTVOR_TRACE=1): vremena faza sporih kadrova.</summary>
    public static Action<string>? Diagnostics { get; set; }

    public void Draw(
        SKCanvas canvas,
        Camera2D camera,
        RenderScene scene,
        int highlightedContourId,
        Point2? issueMarker,
        ToolpathProgram? toolpath = null,
        SimulationState? simulation = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(scene);

        // Display cache prati scenu — nova scena invalidira cache (bez ručnog čišćenja).
        // Predmemorija vrijedi dok je GEOMETRIJA ista (With* kopije dijele Segments). Ključ po objektu scene bi je bacao pri svakom
        // pomaku miša tijekom naredbe (gumena linija stvara novu scenu), pa bi se svi lukovi ponovno tesselirali.
        // Korak 1: zapisi su vezani uz instancu konture i pamte svoj luk, pa su valjani i u novoj sceni dok god konture
        // postoje (nesting host zadržava instance nepomaknutih komada). Odbacuje se tek kad zapisa ima previše — ograničeno
        // zadržavanje; izvor istine je uvijek geometrija luka.
        if (!ReferenceEquals(_displayOwner, scene.Segments))
        {
            if (_display.CachedEntryCount > DisplayTessellation.MaxRetainedEntries)
            {
                _display = new DisplayTessellation();
            }

            _displayOwner = scene.Segments;
        }

        var trace = Diagnostics is not null;
        var tStart = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        _dxSortTicks = 0;
        _dxRasterTicks = 0;
        _dxFlushTicks = 0;
        _dxFlushCount = 0;
        canvas.Clear(BackgroundOverride ?? BackgroundColor);
        _sortedCount = -1;
        if (scene.GridStep > 0)
        {
            DrawGrid(canvas, camera, scene.GridStep);
        }

        // ADR-023: redoslijed crtanja je FIKSAN ovdje; vidljivost gejta `_layers` (Flags zastavica).
        var showSelection = _layers.HasFlag(ViewportLayers.Selection) && highlightedContourId >= 0;

        // N2b-1: lim je PRVI — podloga na kojoj sve ostalo leži. Sve iznad se crta preko njega.
        if (_layers.HasFlag(ViewportLayers.Sheet) && scene.Sheet is { } sheet)
        {
            DrawSheet(canvas, camera, sheet);
        }

        // ADR-016: „proizvod" — zatvorene konture ispunjene poluprozirno (rupe izrezane, even-odd),
        // ISPOD obrisa i putanje.
        if (_layers.HasFlag(ViewportLayers.Fill))
        {
            DrawFill(canvas, camera, scene);
        }

        // CAD: široke polilinije (PLINE W/H) su stvarna popunjena geometrija, ispod obrisa i oznaka.
        if (_layers.HasFlag(ViewportLayers.Geometry) && scene.ContourFillPolygons.Count > 0)
        {
            DrawWidthFills(canvas, camera, scene);
        }

        // Culling: samo segmenti u vidljivom svijetu (+mala margina za debljinu linije).
        var tBeforeQuery = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        _visibleBuffer.Clear();
        var queryArea = camera.VisibleWorldBounds().Inflate(2.0 / camera.Scale);
        _visibleOrdered = DecimateSubPixel && UseGroupedSort;
        if (_visibleOrdered)
        {
            // Isti skup segmenata kao QueryVisible, ali vec u redoslijedu crtanja (konture po Id-u i rednom broju, segmenti po indeksu): nema sortiranja segmenata.
            scene.QueryVisibleOrdered(queryArea, _visibleBuffer, _orderedScratch);
        }
        else
        {
            scene.QueryVisible(queryArea, _visibleBuffer);
        }

        LastVisibleCount = _visibleBuffer.Count;
        _denseHairline = DecimateSubPixel && _visibleBuffer.Count > DenseHairlineSegments;
        var tAfterQuery = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        var drawn = 0;
        var primitives = 0;
        if (_layers.HasFlag(ViewportLayers.Geometry))
        {
            if (DecimateSubPixel)
            {
                // 7d: odabrane konture crta overlay odabira (ispod), pa ih prvi prolaz preskace — samo ako se overlay stvarno crta.
                var skipSelected = _layers.HasFlag(ViewportLayers.Selection) && scene.SelectedContourIds.Count > 0;
                drawn = DrawGeometryDecimated(canvas, camera, scene, showSelection, highlightedContourId, skipSelected, out primitives);
            }
            else
            {
                foreach (var item in _visibleBuffer)
                {
                    if (DisplayTessellation.ShouldCull(item.Contour.Kind, item.Segment, camera.Scale))
                    {
                        continue; // LOD: ispod praga piksela (osim Unclassified/CAD)
                    }

                    var paint = PaintFor(scene, item, showSelection, highlightedContourId);
                    primitives += DrawSegment(canvas, camera, item, paint);
                    drawn++;
                }
            }
        }

        var tAfterGeometry = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        // N2b-2: naglašeni obris GRUPE (odabrani komad, komad s problemom) — IZNAD geometrije, inače bi ga
        // obični obris kontura prekrio. Crta se samo kad grupa traži naglasak.
        if (_layers.HasFlag(ViewportLayers.Fill))
        {
            foreach (var group in scene.FillGroups)
            {
                if (group.OutlineColor is { } outline)
                {
                    DrawGroupOutline(canvas, camera, group.Contours, outline, group.OutlineWidth);
                }

                // Unutarnji obris IDE POSLIJE vanjskog, po istoj putanji: tanja linija preko deblje daje
                // dvostruki obrub, pa se odabir vidi i na komadu koji je već crven zbog problema.
                if (group.InnerOutlineColor is { } inner)
                {
                    DrawGroupOutline(canvas, camera, group.Contours, inner, group.InnerOutlineWidth);
                }

                // N3: redni broj rezanja — POSLJEDNJI unutar grupe, da ga ni ispuna ni obris ne prekriju.
                if (!string.IsNullOrEmpty(group.Label))
                {
                    DrawGroupLabel(canvas, camera, group.Contours, group.Label, group.Locked);
                }
            }
        }

        if (_layers.HasFlag(ViewportLayers.Toolpath) && toolpath is not null)
        {
            DrawToolpath(canvas, camera, toolpath,
                _layers.HasFlag(ViewportLayers.Leads), _layers.HasFlag(ViewportLayers.Rules),
                scene.EmphasizeEmptyTravel);
        }

        // Korak B: gabarit stvarnog reza. Gejtan je sa `Toolpath` sloj jer JEST svojstvo putanje — tko ugasi
        // putanju, ugasio je i njezin gabarit. Scena ga nosi gotovog; renderer ga ne računa.
        if (_layers.HasFlag(ViewportLayers.Toolpath) && scene.CutBounds is { } cut)
        {
            DrawCutBounds(canvas, camera, cut);
        }

        if (scene.RemnantLines is { Count: > 0 } remnants)
        {
            foreach (var remnant in remnants.Where(l => l.Count >= 2))
            {
                DrawRemnantLine(canvas, camera, remnant);
            }
        }

        // ADR-023 Faza B: preview markeri (pierce/start + smjer) — samo kad putanja postoji.
        if (_layers.HasFlag(ViewportLayers.Markers) && toolpath is not null)
        {
            DrawMarkers(canvas, camera, toolpath);
        }

        if (simulation is not null)
        {
            DrawTorch(canvas, camera, simulation);
        }

        if (issueMarker is { } marker)
        {
            var p = camera.WorldToScreen(marker);
            canvas.DrawCircle((float)p.X, (float)p.Y, 9f, _markerStroke);
            canvas.DrawLine((float)p.X - 14f, (float)p.Y, (float)p.X + 14f, (float)p.Y, _markerStroke);
            canvas.DrawLine((float)p.X, (float)p.Y - 14f, (float)p.X, (float)p.Y + 14f, _markerStroke);
        }

        // Selection overlay (UI-owned): istaknuta kontura preko svega (čitljivost pri gustoj sceni).
        if (showSelection)
        {
            var overlay = scene.IsExcluded(highlightedContourId) ? _excludedHighlightStroke : _highlightStroke;
            foreach (var item in _visibleBuffer)
            {
                if (item.Contour.Id == highlightedContourId && !DisplayTessellation.ShouldCull(item.Contour.Kind, item.Segment, camera.Scale))
                {
                    primitives += DrawSegment(canvas, camera, item, overlay);
                }
            }
        }

        // Grafički odabir kontura (Single Part): isti overlay kao jednostruko isticanje, za SKUP kontura. Izostavljena
        // odabrana kontura zadržava iscrtkanost (vidi se i da je odabrana i da se ne reže).
        if (_layers.HasFlag(ViewportLayers.Selection) && scene.SelectedContourIds.Count > 0)
        {
            if (DecimateSubPixel)
            {
                // 7d: isti overlay, ali prorijedjen (sub-pixel segmenti iste konture u jedan niz) — prvi prolaz ih nije crtao.
                _ = DrawGeometryDecimated(canvas, camera, scene, false, -1, false, out var overlayPrimitives, selectedOnly: true);
                primitives += overlayPrimitives;
            }
            else
            {
                foreach (var item in _visibleBuffer)
                {
                    if (scene.IsContourSelected(item.Contour.Id) && !DisplayTessellation.ShouldCull(item.Contour.Kind, item.Segment, camera.Scale))
                    {
                        primitives += DrawSegment(canvas, camera, item,
                            scene.IsExcluded(item.Contour) ? _excludedHighlightStroke : _highlightStroke);
                    }
                }
            }
        }

        if (!DeferDynamicOverlays)
        {
            DrawDynamicOverlays(canvas, camera, scene);
        }

        LastPrimitiveCount = primitives;
        LastDrawnCount = drawn;

        if (trace)
        {
            var tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            var total = System.Diagnostics.Stopwatch.GetElapsedTime(tStart, tEnd).TotalMilliseconds;
            if (total > 50)
            {
                var geometryMs = System.Diagnostics.Stopwatch.GetElapsedTime(tAfterQuery, tAfterGeometry).TotalMilliseconds;
                var sortMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxSortTicks).TotalMilliseconds;
                var rasterMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxRasterTicks).TotalMilliseconds;
                var flushMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxFlushTicks).TotalMilliseconds;
                Diagnostics!(FormattableString.Invariant(
                    $"scena/raspodjela: geometrija {geometryMs:F0} ms = sortiranje {sortMs:F0} + Skia crtanje (procjena uzorkom) {rasterMs:F0} + ispis nizova u Skiji {flushMs:F0} ({_dxFlushCount} nizova) + preostalo (petlja po segmentu) {Math.Max(0, geometryMs - sortMs - rasterMs - flushMs):F0}; segmenti po grani: izbačeni {_dxCulled}, sub-pixel niz {_dxSub}, isprekidani {_dxDash}, izravno {_dxDirect}; promjena konture u petlji {_dxSwitch}; grupirano sortiranje {(UseGroupedSort ? "da" : "ne")}; poredani upit {(_visibleOrdered ? "da" : "ne")} (sortiranje kontura {System.Diagnostics.Stopwatch.GetElapsedTime(0, _visibleOrdered ? _orderedScratch.SortTicks : 0).TotalMilliseconds:F1} ms, izravne konture {(_visibleOrdered ? _orderedScratch.FullContours : 0)}, djelomične {(_visibleOrdered ? _orderedScratch.PartialContours : 0)}); scena: kontura {scene.Contours.Count}, segmenata ukupno {scene.SegmentCount}, vidljivih {_visibleBuffer.Count}, antialiasing {(_stroke.IsAntialias ? "da" : "ne")}, hairline {(_denseHairline ? "da" : "ne")}"));
                Diagnostics!(FormattableString.Invariant(
                    $"scena: ukupno {total:F0} ms = podloga/ispuna {System.Diagnostics.Stopwatch.GetElapsedTime(tStart, tBeforeQuery).TotalMilliseconds:F0}, upit vidljivih {System.Diagnostics.Stopwatch.GetElapsedTime(tBeforeQuery, tAfterQuery).TotalMilliseconds:F0}, geometrija {System.Diagnostics.Stopwatch.GetElapsedTime(tAfterQuery, tAfterGeometry).TotalMilliseconds:F0}, ostalo {System.Diagnostics.Stopwatch.GetElapsedTime(tAfterGeometry, tEnd).TotalMilliseconds:F0}; vidljivih segmenata {_visibleBuffer.Count}, nacrtano {drawn}, primitiva {primitives}"));
            }
        }

        if (_sortedCount >= 0)
        {
            Array.Clear(_sortItems, 0, _sortedCount); // ne drzi reference na segmente scene izmedju framea
            _sortedCount = -1;
        }
    }

    /// <summary>
    /// Kad je istina, <see cref="Draw"/> NE crta prolazne pokazivače (okvir selekcije, mjerna linija, pregled naredbe, osnap, gripovi) —
    /// pozivatelj ih crta zasebno kroz <see cref="DrawDynamicOverlays"/> preko predmemorirane podloge. Zadano ISKLJUČENO (isto ponašanje kao prije).
    /// </summary>
    public bool DeferDynamicOverlays { get; set; }

    /// <summary>Prolazni pokazivači scene: okvir selekcije, mjerna linija, pregled naredbe, osnap marker, gripovi (nad podlogom).</summary>
    public void DrawDynamicOverlays(SKCanvas canvas, Camera2D camera, RenderScene scene)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(scene);

        // N2d: okvir selekcije je POSLJEDNJI — prolazni overlay koji mora biti čitljiv preko svega, uključujući
        // komade koje upravo obuhvaća.
        if (_layers.HasFlag(ViewportLayers.Selection) && scene.SelectionRect is { } band)
        {
            DrawSelectionRect(canvas, camera, band);
        }

        if (_layers.HasFlag(ViewportLayers.Selection) && scene.MeasureLine is { } measure)
        {
            var a = camera.WorldToScreen(measure.Start);
            var b = camera.WorldToScreen(measure.End);
            canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, _measureStroke);
            canvas.DrawCircle((float)a.X, (float)a.Y, 3.5f, _measureStroke);
            canvas.DrawCircle((float)b.X, (float)b.Y, 3.5f, _measureStroke);
            DrawMeasureLabel(canvas, a, b, measure);
        }

        if (_layers.HasFlag(ViewportLayers.Selection) && scene.Preview.Count > 0)
        {
            DrawPreview(canvas, camera, scene.Preview);
        }

        if (_layers.HasFlag(ViewportLayers.Selection) && scene.SnapOverlay is { } snap)
        {
            DrawSnapOverlay(canvas, camera, snap);
        }

        if (_layers.HasFlag(ViewportLayers.Selection) && scene.Grips.Count > 0)
        {
            DrawGrips(canvas, camera, scene.Grips);
        }
    }

    /// <summary>Popunjava poligone širine polilinija bojom objekta (boja objekta, pa sloja), kao i obris iste konture.</summary>
    private static void DrawWidthFills(SKCanvas canvas, Camera2D camera, RenderScene scene)
    {
        var visible = camera.VisibleWorldBounds();
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var path = new SKPath();
        foreach (var (id, fill) in scene.ContourFillPolygons)
        {
            var hasColor = scene.ContourColors.TryGetValue(id, out var rgb) || scene.LayerColors.TryGetValue(fill.Layer, out rgb);
            paint.Color = hasColor ? new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : new SKColor(0xFF, 0xFF, 0xFF);
            path.Reset();
            path.FillType = fill.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding; // slova: rupe (npr. u „o“) ostaju prazne
            var any = false;
            foreach (var polygon in fill.Polygons)
            {
                if (polygon.Count < 3)
                {
                    continue;
                }

                var minX = double.PositiveInfinity;
                var minY = double.PositiveInfinity;
                var maxX = double.NegativeInfinity;
                var maxY = double.NegativeInfinity;
                foreach (var q in polygon)
                {
                    minX = Math.Min(minX, q.X);
                    minY = Math.Min(minY, q.Y);
                    maxX = Math.Max(maxX, q.X);
                    maxY = Math.Max(maxY, q.Y);
                }

                if (maxX < visible.MinX || minX > visible.MaxX || maxY < visible.MinY || minY > visible.MaxY)
                {
                    continue;
                }

                var first = camera.WorldToScreen(polygon[0]);
                path.MoveTo((float)first.X, (float)first.Y);
                for (var i = 1; i < polygon.Count; i++)
                {
                    var p = camera.WorldToScreen(polygon[i]);
                    path.LineTo((float)p.X, (float)p.Y);
                }

                path.Close();
                any = true;
            }

            if (any)
            {
                canvas.DrawPath(path, paint);
            }
        }
    }

    /// <summary>
    /// DIST: duljina na sredini linije, poravnata s linijom (nikad naopako). Veličina slova je razmjerna duljini linije
    /// na ekranu (uz granice čitljivosti); prekratka linija ne dobiva oznaku. Živi koliko i sama linija.
    /// </summary>
    private void DrawMeasureLabel(SKCanvas canvas, Point2 a, Point2 b, SceneMeasureLine measure)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var screenLength = Math.Sqrt((dx * dx) + (dy * dy));
        var worldLength = Math.Sqrt(Math.Pow(measure.End.X - measure.Start.X, 2) + Math.Pow(measure.End.Y - measure.Start.Y, 2));
        if (screenLength < MeasureLabelMinLinePixels || worldLength <= 0 || !double.IsFinite(worldLength))
        {
            return;
        }

        var size = (float)Math.Clamp(screenLength * MeasureLabelFontPerLine, MeasureLabelMinFont, MeasureLabelMaxFont);
        _measureFont.Size = size;
        var label = worldLength.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var angle = Math.Atan2(dy, dx);
        if (angle > Math.PI / 2 || angle < -Math.PI / 2)
        {
            angle += Math.PI; // tekst se uvijek čita slijeva nadesno
        }

        canvas.Save();
        canvas.Translate((float)((a.X + b.X) / 2), (float)((a.Y + b.Y) / 2));
        canvas.RotateRadians((float)angle);
        canvas.DrawText(label, 0f, -(size * 0.35f), SKTextAlign.Center, _measureFont, _measureTextPaint);
        canvas.Restore();
    }

    private const double MeasureLabelMinLinePixels = 40;
    private const double MeasureLabelFontPerLine = 0.07;
    private const double MeasureLabelMinFont = 10;
    private const double MeasureLabelMaxFont = 34;

    /// <summary>CAD gripovi: popunjeni kvadratići veličine snap markera (cijan; odabrani crveni).</summary>
    private void DrawGrips(SKCanvas canvas, Camera2D camera, IReadOnlyList<SceneGrip> grips)
    {
        const float h = 7f;
        foreach (var grip in grips)
        {
            var s = camera.WorldToScreen(grip.Position);
            var x = (float)s.X;
            var y = (float)s.Y;
            canvas.DrawRect(x - h, y - h, 2 * h, 2 * h, grip.Hot ? _gripHotFill : _gripFill);
            canvas.DrawRect(x - h, y - h, 2 * h, 2 * h, _gripOutline);
        }
    }

    private readonly SKPaint _gripFill = new() { IsAntialias = false, Style = SKPaintStyle.Fill, Color = new SKColor(0x00, 0xFF, 0xFF) };
    private readonly SKPaint _gripHotFill = new() { IsAntialias = false, Style = SKPaintStyle.Fill, Color = new SKColor(0xFF, 0x20, 0x20) };
    private readonly SKPaint _gripOutline = new() { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = new SKColor(0x20, 0x20, 0x20) };

    /// <summary>CAD naredbe: pregled rezultata (gumica, pomaknute/zrcaljene kopije…) kao crtkane lomljene linije.</summary>
    private void DrawPreview(SKCanvas canvas, Camera2D camera, IReadOnlyList<ScenePreviewPath> paths)
    {
        foreach (var path in paths)
        {
            var points = path.Points;
            if (points.Count < 2)
            {
                continue;
            }

            var paint = _previewStroke;
            if (path.Rgb is { } rgb)
            {
                _previewOwnStroke.Color = new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                paint = _previewOwnStroke;
            }

            if (path.Linetype is { } linetype && LinetypePatterns.TryGetValue(linetype, out var pattern))
            {
                var unit = (float)((path.LinetypeScale > 0 ? path.LinetypeScale : 1.0) * camera.Scale);
                var period = 0f;
                foreach (var p in pattern)
                {
                    period += p * unit;
                }

                if (period >= 4f && float.IsFinite(period))
                {
                    var intervals = new float[pattern.Length];
                    for (var i = 0; i < pattern.Length; i++)
                    {
                        intervals[i] = Math.Max(0.5f, pattern[i] * unit);
                    }

                    _runPath.Reset();
                    var first = camera.WorldToScreen(points[0]);
                    _runPath.MoveTo((float)first.X, (float)first.Y);
                    for (var i = 1; i < points.Count; i++)
                    {
                        var q = camera.WorldToScreen(points[i]);
                        _runPath.LineTo((float)q.X, (float)q.Y);
                    }

                    var previousEffect = paint.PathEffect;
                    using var dash = SKPathEffect.CreateDash(intervals, 0f);
                    paint.PathEffect = dash;
                    canvas.DrawPath(_runPath, paint);
                    paint.PathEffect = previousEffect;
                    _runPath.Reset();
                    continue;
                }
            }

            var previous = camera.WorldToScreen(points[0]);
            for (var i = 1; i < points.Count; i++)
            {
                var current = camera.WorldToScreen(points[i]);
                canvas.DrawLine((float)previous.X, (float)previous.Y, (float)current.X, (float)current.Y, paint);
                previous = current;
            }
        }
    }

    /// <summary>CAD osnap/tracking: tragovi (crtkano), zahvaćene točke (+) i marker snapa po vrsti (veličina u pikselima).</summary>
    private static string SnapName(string kind) => kind switch
    {
        "END" => "Endpoint",
        "MID" => "Midpoint",
        "CEN" => "Center",
        "QUA" => "Quadrant",
        "INT" => "Intersection",
        "APP" => "Apparent Intersection",
        "EXT" => "Extension",
        "PER" => "Perpendicular",
        "TAN" => "Tangent",
        "PAR" => "Parallel",
        "NEA" => "Nearest",
        _ => kind,
    };

    /// <summary>Naziv vrste snapa uz marker (kao oznaka koja prati pokazivač); pozadina je tamna radi čitljivosti preko crteža.</summary>
    private void DrawSnapLabel(SKCanvas canvas, string kind, float x, float y)
    {
        var text = SnapName(kind);
        var width = _snapLabelFont.MeasureText(text);
        canvas.DrawRect(x - 3f, y - 12f, width + 6f, 16f, _snapLabelBack);
        canvas.DrawText(text, x, y, SKTextAlign.Left, _snapLabelFont, _snapLabelText);
    }

    private void DrawSnapOverlay(SKCanvas canvas, Camera2D camera, SceneSnapOverlay snap)
    {
        foreach (var t in snap.Tracks)
        {
            var a = camera.WorldToScreen(t.From);
            var b = camera.WorldToScreen(t.To);
            canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, _trackStroke);
        }

        foreach (var p in snap.Acquired)
        {
            var s = camera.WorldToScreen(p);
            var x = (float)s.X;
            var y = (float)s.Y;
            canvas.DrawLine(x - 4, y, x + 4, y, _snapStroke);
            canvas.DrawLine(x, y - 4, x, y + 4, _snapStroke);
        }

        if (snap.Marker is not { } m)
        {
            return;
        }

        var c = camera.WorldToScreen(m);
        var cx = (float)c.X;
        var cy = (float)c.Y;
        const float h = 7f;
        canvas.DrawCircle(cx, cy, h + 4f, _snapHalo);
        DrawSnapLabel(canvas, snap.Kind, cx + h + 8f, cy + h + 14f);
        switch (snap.Kind)
        {
            case "END":
                canvas.DrawRect(cx - h, cy - h, 2 * h, 2 * h, _snapStroke);
                break;
            case "MID":
                canvas.DrawLine(cx - h, cy + h, cx + h, cy + h, _snapStroke);
                canvas.DrawLine(cx + h, cy + h, cx, cy - h, _snapStroke);
                canvas.DrawLine(cx, cy - h, cx - h, cy + h, _snapStroke);
                break;
            case "CEN":
                canvas.DrawCircle(cx, cy, h, _snapStroke);
                break;
            case "QUA":
                canvas.DrawLine(cx - h, cy, cx, cy - h, _snapStroke);
                canvas.DrawLine(cx, cy - h, cx + h, cy, _snapStroke);
                canvas.DrawLine(cx + h, cy, cx, cy + h, _snapStroke);
                canvas.DrawLine(cx, cy + h, cx - h, cy, _snapStroke);
                break;
            case "INT":
                canvas.DrawLine(cx - h, cy - h, cx + h, cy + h, _snapStroke);
                canvas.DrawLine(cx - h, cy + h, cx + h, cy - h, _snapStroke);
                break;
            case "PER":
                canvas.DrawLine(cx - h, cy + h, cx + h, cy + h, _snapStroke);
                canvas.DrawLine(cx - h, cy - h, cx - h, cy + h, _snapStroke);
                canvas.DrawLine(cx - h, cy, cx, cy, _snapStroke);
                canvas.DrawLine(cx, cy, cx, cy + h, _snapStroke);
                break;
            case "TAN":
                canvas.DrawCircle(cx, cy, h - 1, _snapStroke);
                canvas.DrawLine(cx - h - 1, cy - h - 1, cx + h + 1, cy - h - 1, _snapStroke);
                break;
            case "NEA":
                canvas.DrawLine(cx - h, cy - h, cx + h, cy - h, _snapStroke);
                canvas.DrawLine(cx + h, cy - h, cx - h, cy + h, _snapStroke);
                canvas.DrawLine(cx - h, cy + h, cx + h, cy + h, _snapStroke);
                canvas.DrawLine(cx + h, cy + h, cx - h, cy - h, _snapStroke);
                break;
            default:
                canvas.DrawLine(cx - 5, cy - 5, cx + 5, cy + 5, _snapStroke);
                canvas.DrawLine(cx - 5, cy + 5, cx + 5, cy - 5, _snapStroke);
                break;
        }
    }

    /// <summary>Olovka za segment geometrije (istaknut / izostavljen / po vrsti konture). Izdvojeno iz petlje bez promjene logike.</summary>
    private SKPaint PaintFor(RenderScene scene, SceneSegment item, bool showSelection, int highlightedContourId)
    {
        var highlighted = showSelection && item.Contour.Id == highlightedContourId;
        var excluded = scene.IsExcluded(item.Contour); // Id (jedan dio) ili instanca (lim)
        if (excluded)
        {
            return highlighted ? _excludedHighlightStroke : _excludedStroke; // NE REZATI — iscrtkano
        }

        if (highlighted)
        {
            return _highlightStroke;
        }

        var unclassified = item.Contour.Kind == ContourKind.Unclassified;
        var rgbFound = false;
        uint layerRgb = 0;
        if (unclassified)
        {
            rgbFound = scene.ContourColors.TryGetValue(item.Contour.Id, out layerRgb)
                || scene.LayerColors.TryGetValue(item.Contour.Layer, out layerRgb);
        }

        _stroke.Color = rgbFound
            ? new SKColor((byte)(layerRgb >> 16), (byte)(layerRgb >> 8), (byte)layerRgb)
            : IsVirtualSheetOutline(item.Contour) || scene.IsKeepSheet(item.Contour.Id) ? VirtualSheetOutlineColor : ColorFor(item.Contour.Kind);
        var hundredths = 0;
        var weightFound = scene.ShowLineweights && unclassified
            && (scene.ContourLineweights.TryGetValue(item.Contour.Id, out hundredths)
                || scene.LayerLineweights.TryGetValue(item.Contour.Layer, out hundredths));
        _stroke.StrokeWidth = weightFound && hundredths > 0
            ? Math.Max(1.5f, hundredths / 100f * 3f) // 0,25 mm ≈ 1 px, 1 mm ≈ 3 px (prikaz, ne mjera)
            : (_denseHairline ? 0f : 1.5f);
        return _stroke;
    }

    // Vrlo guste scene (desetci tisuća vidljivih segmenata, npr. tekst): obični potez debljine 1,5 px u Skiji košta ~1,2 µs po segmentu, a „hairline"
    // (debljina 0 = 1 px, također antialiasiran) višestruko manje. Vrijedi samo za zadanu debljinu (bez težina linija) i samo za guste kadrove.
    private const int DenseHairlineSegments = 40000;
    private bool _denseHairline;

    /// <summary>
    /// Izrez 7c/7d: prolaz s prorjedjivanjem sub-pixel segmenata. Vidljivi segmenti se (jednom po frameu) poredaju po
    /// (kontura, indeks segmenta) jer redoslijed iz prostornog indeksa nije redoslijed konture; zatim se uzastopni
    /// sub-pixel segmenti iste konture skupljaju u jedan niz. Sve ostalo se crta kao i dosad.
    /// <list type="bullet">
    /// <item>Prvi prolaz (<paramref name="selectedOnly"/> = false): crta sve, a odabrane konture preskace kad
    /// <paramref name="skipSelected"/> (njih crta overlay odabira); preskocene ipak broji u <c>drawn</c>.</item>
    /// <item>Overlay odabira (<paramref name="selectedOnly"/> = true): crta SAMO odabrane konture olovkom odabira.</item>
    /// </list>
    /// </summary>
    private int DrawGeometryDecimated(
        SKCanvas canvas,
        Camera2D camera,
        RenderScene scene,
        bool showSelection,
        int highlightedContourId,
        bool skipSelected,
        out int primitives,
        bool selectedOnly = false)
    {
        var ordered = _visibleOrdered;
        if (!ordered && _sortedCount < 0)
        {
            var count = _visibleBuffer.Count;
            if (_sortKeys.Length < count)
            {
                _sortKeys = new long[count];
                _sortItems = new SceneSegment[count];
            }

            // Ključ: (Id konture, redni broj cachea konture, indeks segmenta). Konture ISTOG entiteta (npr. dijelovi INSERT-a imaju isti Id)
            // ranije su imale jednake ključeve za jednake indekse, pa ih je nestabilno sortiranje prepleralo i svaki se segment crtao kao
            // zaseban niz. Sada je svaka kontura uzastopna (redoslijed među konturama istog entiteta = redoslijed nastanka). Redoslijed po Id-u
            // i po indeksu unutar konture je nepromijenjen. Ako neka kontura ima ≥ 2^20 segmenata, koristi se stari ključ.
            var grouped = UseGroupedSort;
            Contour? lastContour = null;
            var lastSequence = 0;
            for (var i = 0; i < count; i++)
            {
                var item = _visibleBuffer[i];
                _sortItems[i] = item;
                if (grouped)
                {
                    if (!ReferenceEquals(item.Contour, lastContour))
                    {
                        lastContour = item.Contour;
                        lastSequence = ContourOrder.For(lastContour).Sequence & 0xFFF;
                        if (lastContour.Polyline.Count >= (1 << 20))
                        {
                            grouped = false;
                            i = -1; // ponovi s jednostavnim ključem
                            continue;
                        }
                    }

                    _sortKeys[i] = ((long)item.Contour.Id << 32) | (((uint)lastSequence << 20) | (uint)item.SegmentIndex);
                }
                else
                {
                    _sortKeys[i] = ((long)item.Contour.Id << 32) | (uint)item.SegmentIndex;
                }
            }

            var sortStart = Diagnostics is not null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Array.Sort(_sortKeys, _sortItems, 0, count);
            if (Diagnostics is not null)
            {
                _dxSortTicks = System.Diagnostics.Stopwatch.GetTimestamp() - sortStart;
            }

            _sortedCount = count;
        }

        var drawn = 0;
        primitives = 0;
        var dxCulled = 0;
        var dxSub = 0;
        var dxDash = 0;
        var dxDirect = 0;
        ResetDashRun();

        // Sve što ovisi samo o konturi (odabir, olovka, uzorak linije) računa se JEDNOM po konturi, a ne po segmentu: segmenti su poredani
        // po konturi, a slova teksta imaju desetke tisuća segmenata (rječnici i provjere po segmentu su bili glavni trošak kadra).
        Contour? cachedContour = null;
        var cachedSelected = false;
        var cachedKeepStyle = false;
        var cachedReady = false;
        SKPaint? cachedPaint = null;
        var cachedPatternFound = false;
        var cachedPattern = Array.Empty<float>();
        var cachedPatternScale = 1.0;
        var cachedColor = default(SKColor);
        var cachedWidth = 0f;
        var cachedKind = ContourKind.Unclassified;
        var dxSwitch = 0;
        var pixelScale = camera.Scale;
        var itemCount = ordered ? _visibleBuffer.Count : _sortedCount;
        for (var i = 0; i < itemCount; i++)
        {
            var item = ordered ? _visibleBuffer[i] : _sortItems[i];
            if (!ReferenceEquals(item.Contour, cachedContour))
            {
                cachedContour = item.Contour;
                dxSwitch++;
                cachedKind = cachedContour.Kind;
                cachedSelected = (selectedOnly || skipSelected) && scene.IsContourSelected(cachedContour.Id);
                cachedKeepStyle = selectedOnly && scene.KeepSelectedStyle && cachedContour.Kind == ContourKind.Unclassified && !scene.IsExcluded(cachedContour);
                cachedReady = false;
            }

            // Sub-pixel odluka je ista kao DisplayTessellation.IsSubPixel/ShouldCull (dijagonala * skala < prag), samo bez dohvata segmenta.
            var sub = DisplayTessellation.IsSubPixel(item.Segment, pixelScale);
            if (cachedKind != ContourKind.Unclassified && sub)
            {
                dxCulled++;
                continue;
            }

            var selected = cachedSelected;
            if (selectedOnly && !selected)
            {
                continue;
            }

            drawn++;
            if (skipSelected && selected)
            {
                continue; // crta ga overlay odabira
            }

            // CAD: odabrani objekt zadržava vlastitu boju i tip linije (kontinuirani se crta isprekidano), pa se promjena svojstava odmah vidi.
            var keepStyle = cachedKeepStyle;
            if (!cachedReady)
            {
                cachedPaint = selectedOnly
                    ? (scene.IsExcluded(item.Contour) ? _excludedHighlightStroke : (keepStyle ? PaintFor(scene, item, false, -1) : _selectionRunStroke))
                    : PaintFor(scene, item, showSelection, highlightedContourId);
                cachedPatternFound = TryLinetypePattern(scene, item, out cachedPattern, out cachedPatternScale);
                cachedColor = cachedPaint.Color; // zajednička olovka se prepisuje za sljedeću konturu, pa se boja/debljina bilježe odmah
                cachedWidth = cachedPaint.StrokeWidth;
                cachedReady = true;
            }

            var paint = cachedPaint!;
            var hasPattern = false;
            var linetypePattern = SelectionDashPattern;
            var linetypeScale = 1.0;
            if (cachedKind == ContourKind.Unclassified
                && (ReferenceEquals(paint, _stroke) || ReferenceEquals(paint, _highlightStroke) || (selectedOnly && ReferenceEquals(paint, _selectionRunStroke)))
                && (!sub || (keepStyle && item.Segment is LineSeg)))
            {
                if (!keepStyle && cachedPatternFound)
                {
                    hasPattern = true;
                    linetypePattern = cachedPattern;
                    linetypeScale = cachedPatternScale;
                }

                if (!hasPattern && keepStyle)
                {
                    // Odabrani objekt (i kontinuirani i s vlastitim tipom linije): odabir se uvijek vidi kao isti fiksni crtkani uzorak (u pikselima).
                    linetypePattern = SelectionDashPattern;
                    linetypeScale = 1.0 / Math.Max(camera.Scale, 1e-9);
                    hasPattern = true;
                }
            }

            if (hasPattern)
            {
                dxDash++;
                FlushLineBatch(canvas);
                primitives += AddToDashRun(canvas, camera, item, paint, linetypePattern, linetypeScale);
                continue;
            }

            if (cachedKind == ContourKind.Unclassified && sub && item.Segment is LineSeg)
            {
                // GEOMETRIJSKI VJERNO: svaki (i sub-pixel) segment ostaje zasebna linija s TOČNIM krajevima — nema prorjeđivanja ni spajanja točaka.
                // Dobitak je samo u predaji Skiji: linije iste olovke idu u jedan DrawPoints(Lines) uz sačuvan redoslijed crtanja.
                dxSub++;
                var a = camera.WorldToScreen(item.Segment.StartPoint);
                var b = camera.WorldToScreen(item.Segment.EndPoint);
                AddBatchLine(canvas, paint, cachedColor, cachedWidth, new SKPoint((float)a.X, (float)a.Y), new SKPoint((float)b.X, (float)b.Y));
                primitives++;
            }
            else
            {
                dxDirect++;
                FlushLineBatch(canvas);
                if (Diagnostics is not null && (++_dxSampleCounter & (DxSampleEvery - 1)) == 0)
                {
                    // Dijagnostika: svaki 64. poziv se mjeri, a ukupna rasterizacija procjenjuje množenjem (bez mjerenja po segmentu).
                    var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    primitives += DrawSegment(canvas, camera, item, paint);
                    _dxRasterTicks += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * DxSampleEvery;
                }
                else
                {
                    primitives += DrawSegment(canvas, camera, item, paint);
                }
            }
        }

        FlushLineBatch(canvas);
        primitives += FlushDashRun(canvas);
        _dxCulled = dxCulled;
        _dxSub = dxSub;
        _dxDash = dxDash;
        _dxDirect = dxDirect;
        _dxSwitch = dxSwitch;
        return drawn;
    }

    // Dijagnostika (samo uz Diagnostics != null): trošak sortiranja po kadru i procjena trošenja u Skiji (uzorkovanjem).
    private const int DxSampleEvery = 64;
    private long _dxSortTicks;
    private long _dxRasterTicks;
    private long _dxFlushTicks;
    private int _dxFlushCount;
    private int _dxCulled;
    private int _dxSub;
    private int _dxDash;
    private int _dxDirect;
    private int _dxSwitch;
    private int _dxSampleCounter;

    // Prekidači samo za A/B mjerenje (okolišna varijabla INOSTVOR_FLAT=0 / INOSTVOR_GROUP=0); zadano je uključeno. Ne mijenjaju geometriju.
    private static readonly bool UseGroupedSort = Environment.GetEnvironmentVariable("INOSTVOR_GROUP") != "0";

    // Uzorci tipova linija u jedinicama crteža (kao acad.lin pri LTSCALE 1): crta, razmak, ... (točka ≈ 0,5).
    private static IReadOnlyDictionary<string, float[]> LinetypePatterns => Scene.LinetypePatternLibrary.Patterns;

    // Uzorak odabira kontinuirane linije u pikselima (kao crtkano isticanje u AutoCAD-u).
    private static readonly float[] SelectionDashPattern = [6f, 4f];

    private readonly SKPath _dashRunPath = new();
    private bool _dashRunHasPoint;
    private int _dashRunCount;
    private float[]? _dashRunIntervals;
    private float _dashRunPhase;
    private SKColor _dashRunColor;
    private SKPaint? _dashRunPaint;
    private float _dashRunWidth;
    private Contour? _dashRunContour;
    private int _dashRunLastIndex;
    private bool _dashRunLastShort;

    /// <summary>Uzorak tipa linije konture (njezin, inače sloja) i LTSCALE; <c>false</c> = puna linija (Continuous ili nepoznat tip).</summary>
    private static bool TryLinetypePattern(RenderScene scene, SceneSegment item, out float[] pattern, out double ltScale)
    {
        ltScale = 1.0;
        pattern = [];
        if (!(scene.ContourLinetypes.TryGetValue(item.Contour.Id, out var name) || scene.LayerLinetypes.TryGetValue(item.Contour.Layer, out name))
            || !LinetypePatterns.TryGetValue(name, out var found))
        {
            return false;
        }

        pattern = found;
        ltScale = scene.ContourLinetypeScales.TryGetValue(item.Contour.Id, out var s) && s > 0 ? s : 1.0;
        return true;
    }

    /// <summary>
    /// Isprekidana kontura se crta kao JEDAN put (linije i tetive lukova uzastopnih segmenata), pa uzorak teče preko vrhova i kroz lukove;
    /// crtkanje po tetivi bi svaku kratku tetivu nacrtalo punom. Faza na početku niza = duljina prethodnih (možda nevidljivih) segmenata.
    /// </summary>
    private int AddToDashRun(SKCanvas canvas, Camera2D camera, SceneSegment item, SKPaint paint, float[] pattern, double ltScale)
    {
        var drawn = 0;

        // Tesselirane krivulje (spline, elipsa) su niz kratkih tetiva: uzorak mora teći kroz njih, inače svaka tetiva počne iznova i crta izgleda puna.
        if (item.Segment is LineSeg chainLine
            && _dashRunHasPoint
            && _dashRunIntervals is { Length: > 0 } chainIntervals
            && _dashRunLastShort
            && ReferenceEquals(_dashRunContour, item.Contour)
            && item.SegmentIndex == _dashRunLastIndex + 1)
        {
            var chainFrom = camera.WorldToScreen(chainLine.StartPoint);
            var chainTo = camera.WorldToScreen(chainLine.EndPoint);
            var chainLength = Math.Sqrt(Math.Pow(chainTo.X - chainFrom.X, 2) + Math.Pow(chainTo.Y - chainFrom.Y, 2));
            if (chainLength < chainIntervals[0])
            {
                _dashRunPath.LineTo((float)chainTo.X, (float)chainTo.Y);
                _dashRunCount++;
                _dashRunLastIndex = item.SegmentIndex;
                return 0;
            }
        }

        // Svaki segment (i svaki luk) započinje uzorak iznova (AutoCAD PLINEGEN=0).
        {
            drawn += FlushDashRun(canvas);
            _dashRunColor = paint.Color;
            _dashRunWidth = paint.StrokeWidth;
            _dashRunPaint = paint; // olovka konture (obična ili istaknuta): istaknuta kontura zadržava tip linije

            var unit = (float)(ltScale * camera.Scale);
            var period = 0f;
            foreach (var p in pattern)
            {
                period += p * unit;
            }

            if (period >= 4f && float.IsFinite(period))
            {
                var intervals = new float[pattern.Length];
                for (var i = 0; i < pattern.Length; i++)
                {
                    intervals[i] = Math.Max(0.5f, pattern[i] * unit);
                }

                _dashRunIntervals = intervals;
                _dashRunPhase = 0; // kao AutoCAD (PLINEGEN=0): uzorak počinje crtom na svakom vrhu, pa kut nikad nije prazan
            }
            else
            {
                _dashRunIntervals = null; // pri velikom smanjenju crte bi se spojile: puna linija
                _dashRunPhase = 0;
            }

            _dashRunPath.Reset();
        }

        switch (item.Segment)
        {
            case LineSeg line:
            {
                var a = camera.WorldToScreen(line.StartPoint);
                var b = camera.WorldToScreen(line.EndPoint);
                _dashRunPath.MoveTo((float)a.X, (float)a.Y);

                _dashRunPath.LineTo((float)b.X, (float)b.Y);
                _dashRunCount++;
                break;
            }

            case ArcSeg arc:
            {
                var segmentId = HashCode.Combine(item.Contour.Id, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item.Contour), item.SegmentIndex);
                var points = _display.GetArcPoints(segmentId, arc, camera.Scale);
                var first = camera.WorldToScreen(points[0]);
                _dashRunPath.MoveTo((float)first.X, (float)first.Y);

                for (var i = 1; i < points.Count; i++)
                {
                    var current = camera.WorldToScreen(points[i]);
                    _dashRunPath.LineTo((float)current.X, (float)current.Y);
                }

                _dashRunCount += points.Count - 1;
                break;
            }

            default:
                return drawn;
        }

        FitDashPatternToSegment();
        _dashRunHasPoint = true;
        _dashRunContour = item.Contour;
        _dashRunLastIndex = item.SegmentIndex;
        using (var measure = new SKPathMeasure(_dashRunPath, false))
        {
            _dashRunLastShort = item.Segment is LineSeg && _dashRunIntervals is { Length: > 0 } fitted && measure.Length < fitted[0];
        }

        return drawn;
    }

    /// <summary>
    /// Uzorak se po segmentu prilagođava tako da segment počinje I završava punom crtom iste duljine (kao u AutoCAD-u): razmaci i
    /// ostale crte se blago rastegnu ili stisnu, pa su svi kutovi jednaki. Prekratak segment ostaje jedna crta.
    /// </summary>
    private void FitDashPatternToSegment()
    {
        if (_dashRunIntervals is not { Length: > 1 } intervals)
        {
            return;
        }

        float length;
        using (var measure = new SKPathMeasure(_dashRunPath, false))
        {
            length = measure.Length;
        }

        var first = intervals[0];
        var period = 0f;
        foreach (var interval in intervals)
        {
            period += interval;
        }

        var rest = period - first;
        if (!float.IsFinite(length) || length <= first + 0.5f || rest <= 0f)
        {
            return;
        }

        var floor = Math.Max(1, (int)Math.Floor((length - first) / period));
        var best = 0f;
        var bestDistance = float.MaxValue;
        for (var n = floor; n <= floor + 1; n++)
        {
            var factor = (((length - first) / n) - first) / rest;
            if (factor is >= 0.3f and <= 3f && Math.Abs(factor - 1f) < bestDistance)
            {
                best = factor;
                bestDistance = Math.Abs(factor - 1f);
            }
        }

        if (best <= 0f)
        {
            return;
        }

        for (var i = 1; i < intervals.Length; i++)
        {
            intervals[i] = Math.Max(0.5f, intervals[i] * best);
        }
    }

    /// <summary>Iscrta skupljeni isprekidani put (olovka se privremeno namješta za tu konturu i vraća); vraća broj linijskih primitiva.</summary>
    private int FlushDashRun(SKCanvas canvas)
    {
        var drawn = 0;
        if (_dashRunHasPoint && _dashRunPaint is { } pen)
        {
            var color = pen.Color;
            var width = pen.StrokeWidth;
            var previousEffect = pen.PathEffect;
            pen.Color = _dashRunColor;
            pen.StrokeWidth = _dashRunWidth;
            var effect = _dashRunIntervals is null ? null : SKPathEffect.CreateDash(_dashRunIntervals, _dashRunPhase);
            pen.PathEffect = effect;
            canvas.DrawPath(_dashRunPath, pen);
            pen.PathEffect = previousEffect;
            effect?.Dispose();
            pen.Color = color;
            pen.StrokeWidth = width;
            drawn = _dashRunCount;
        }

        ResetDashRun();
        return drawn;
    }

    private void ResetDashRun()
    {
        _dashRunPath.Reset();
        _dashRunHasPoint = false;
        _dashRunCount = 0;
        _dashRunIntervals = null;
        _dashRunPaint = null;
        _dashRunContour = null;
        _dashRunLastIndex = -1;
        _dashRunLastShort = false;
    }

    private void DrawSelectionRect(SKCanvas canvas, Camera2D camera, SceneSelectionRect band)
    {
        var min = camera.WorldToScreen(new Point2(band.Bounds.MinX, band.Bounds.MinY));
        var max = camera.WorldToScreen(new Point2(band.Bounds.MaxX, band.Bounds.MaxY));

        // Y raste prema gore u svijetu, a prema dolje na ekranu — pravokutnik se zato normalizira, inače bi
        // SKRect bio izvrnut i Skia ga ne bi nacrtala.
        var rect = new SKRect(
            (float)Math.Min(min.X, max.X), (float)Math.Min(min.Y, max.Y),
            (float)Math.Max(min.X, max.X), (float)Math.Max(min.Y, max.Y));

        canvas.DrawRect(rect, _bandFill);
        canvas.DrawRect(rect, band.IsCrossing ? _bandCrossingStroke : _bandWindowStroke);
    }

    /// <summary>
    /// Samo OZNAKA ISHODIŠTA (križ osi X+/Y+ sa strelicama i natpisom „0,0") u zadanoj svjetskoj točki — bez footprinta i dimenzija.
    /// Za CAD pregled, gdje je ishodište crteža jedina referenca koja ima smisla. Poštuje sloj <see cref="ViewportLayers.Reference"/>.
    /// </summary>
    public void DrawOrigin(SKCanvas canvas, Camera2D camera, Point2 originPoint)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(camera);
        if (!_layers.HasFlag(ViewportLayers.Reference))
        {
            return;
        }

        DrawOriginMarker(canvas, camera, originPoint);
    }

    private void DrawOriginMarker(SKCanvas canvas, Camera2D camera, Point2 originPoint, int rotationDegrees = 0)
    {
        // Origin (0,0) križ: kratke osi X+ (desno) i Y+ (gore) + „0,0" label (ADR-022) da se ne izgubi.
        // U Single Partu „0,0" = nul-točka dijela na svojoj placed poziciji (reference.Origin), inače svjetska nula.
        var origin = camera.WorldToScreen(originPoint);
        var ox = (float)origin.X;
        var oy = (float)origin.Y;
        const float axis = 52f;   // 2× (vidi komentar uz _originXStroke)
        if (rotationDegrees != 0 || camera.QuarterTurns != 0)
        {
            DrawRotatedOriginMarker(canvas, camera, originPoint, axis, rotationDegrees);
            return;
        }

        canvas.DrawLine(ox, oy, ox + axis, oy, _originXStroke);
        canvas.DrawLine(ox, oy, ox, oy - axis, _originYStroke);
        canvas.DrawCircle(ox, oy, 5f, _originDot);

        // STRELICE NA VRHOVIMA OSI (odluka Ivana): bez njih su dva jednaka kraka, pa se iz same slike ne vidi
        // koji je X a koji Y — boja to govori tek onome tko konvenciju već zna. Vrh pokriva kraj linije.
        DrawAxisHead(canvas, ox + axis, oy, dx: -1f, dy: 0f, _originDot);   // X+ → desno
        DrawAxisHead(canvas, ox, oy - axis, dx: 0f, dy: 1f, _originYFill);  // Y+ → gore (zaslonski Y je obrnut)
        DrawAxisLetter(canvas, "X", ox + axis, oy, 1f, 0f);
        DrawAxisLetter(canvas, "Y", ox, oy - axis, 0f, -1f);

        // Natpis ide DESNO-DOLJE od križa, izvan obje osi: X+ je desno, Y+ gore, pa je taj kvadrant prazan.
        canvas.DrawText("0,0", ox + 10f, oy + 20f, SKTextAlign.Left, _dimFont, _dimTextPaint);
    }

    /// <summary>Slovo osi („X"/„Y") iza vrha strelice, u smjeru osi (<paramref name="dirX"/>, <paramref name="dirY"/> su zaslonski jedinični smjer).</summary>
    private void DrawAxisLetter(SKCanvas canvas, string letter, float tipX, float tipY, float dirX, float dirY)
    {
        const float gap = 12f;
        canvas.DrawText(letter, tipX + (dirX * gap), tipY + (dirY * gap) + 5f, SKTextAlign.Center, _dimFont, _dimTextPaint);
    }

    /// <summary>
    /// Oznaka ishodišta kad je koordinatni sustav stroja ZAROTIRAN (90/180/270). Os X stroja ide u smjeru <c>(cosθ, sinθ)</c> u koordinatama lima,
    /// os Y u <c>(−sinθ, cosθ)</c>; zaslonski Y je obrnut. Zadani sustav (0°) crta stari kod, bez ove metode.
    /// </summary>
    private void DrawRotatedOriginMarker(SKCanvas canvas, Camera2D camera, Point2 originPoint, float axis, int rotationDegrees)
    {
        var (cx, cy) = rotationDegrees switch
        {
            90 => (0.0, 1.0),
            180 => (-1.0, 0.0),
            270 => (0.0, -1.0),
            _ => (1.0, 0.0),
        };

        var o = camera.WorldToScreen(originPoint);
        var ox = (float)o.X;
        var oy = (float)o.Y;

        // Smjerovi na zaslonu: osi stroja u svijetu su X = (cx, cy), Y = (−cy, cx); kamera ih (uz moguću rotaciju pogleda) preslika
        // na zaslon, pa se smjer čita kao razlika slika dviju točaka — bez ručnog računanja predznaka.
        var xt = camera.WorldToScreen(new Point2(originPoint.X + cx, originPoint.Y + cy));
        var yt = camera.WorldToScreen(new Point2(originPoint.X - cy, originPoint.Y + cx));
        // Smjerovi su višekratnici 90°, pa se zaokružuju na -1/0/1 (otporno na pogrešku zaokruživanja).
        var xsx = (float)Math.Round((xt.X - o.X) / camera.Scale);
        var xsy = (float)Math.Round((xt.Y - o.Y) / camera.Scale);
        var ysx = (float)Math.Round((yt.X - o.X) / camera.Scale);
        var ysy = (float)Math.Round((yt.Y - o.Y) / camera.Scale);

        canvas.DrawLine(ox, oy, ox + (xsx * axis), oy + (xsy * axis), _originXStroke);
        canvas.DrawLine(ox, oy, ox + (ysx * axis), oy + (ysy * axis), _originYStroke);
        canvas.DrawCircle(ox, oy, 5f, _originDot);
        DrawAxisHead(canvas, ox + (xsx * axis), oy + (xsy * axis), dx: -xsx, dy: -xsy, _originDot);
        DrawAxisHead(canvas, ox + (ysx * axis), oy + (ysy * axis), dx: -ysx, dy: -ysy, _originYFill);
        DrawAxisLetter(canvas, "X", ox + (xsx * axis), oy + (xsy * axis), xsx, xsy);
        DrawAxisLetter(canvas, "Y", ox + (ysx * axis), oy + (ysy * axis), ysx, ysy);

        // Natpis u kvadrantu izvan obje osi: duž X stroja prema van, a od Y stroja natrag — kao u zadanom crtežu.
        var lx = (xsx * 10f) - (ysx * 20f);
        var ly = (xsy * 10f) - (ysy * 20f);
        canvas.DrawText("0,0", ox + lx, oy + ly, lx >= 0f ? SKTextAlign.Left : SKTextAlign.Right, _dimFont, _dimTextPaint);
    }

    /// <summary>
    /// ADR-020: viewport referenca (Geometry mode) — footprint (AABB) oko dijela, origin (0,0) križ i
    /// dimenzije „Š × V mm". Crta se PREKO scene; glavni canvas je uključuje, sličice (thumbnaili) ne.
    /// </summary>
    public void DrawReference(SKCanvas canvas, Camera2D camera, RenderScene scene, ReferenceFrame? reference = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(scene);

        // Prazna scena BEZ zadanog okvira nema što referencirati. S okvirom (prazan lim u nestingu) se crta: ishodište i osi moraju
        // biti vidljivi i prije prvog komada, jer operater upravo na praznom limu bira nul-točku i rotaciju.
        if (!_layers.HasFlag(ViewportLayers.Reference) || (scene.SegmentCount == 0 && reference is null))
        {
            return;
        }

        // ADR-035 (2·C-3b1b): override ILI default — bez posebnog Job/Single-Part slučaja u rendereru.
        // Zadan → njegov Bounds/Origin (Single Part: bbox dijela + nul-točka na limu); null → scena + (0,0).
        var bounds = reference?.Bounds ?? scene.Bounds;
        var originPoint = reference?.Origin ?? new Point2(0.0, 0.0);

        // Footprint (AABB): svjetski kutovi u zaslon (zaslon Y je obrnut, MaxY je gore).
        var topLeft = camera.WorldToScreen(new Point2(bounds.MinX, bounds.MaxY));
        var bottomRight = camera.WorldToScreen(new Point2(bounds.MaxX, bounds.MinY));
        canvas.DrawRect(
            SKRect.Create(
                (float)topLeft.X, (float)topLeft.Y,
                (float)(bottomRight.X - topLeft.X), (float)(bottomRight.Y - topLeft.Y)),
            _footprintStroke);

        // Dimenzije iznad gornjeg brida. Odmak prati veličinu fonta — inače bi veći natpis sjeo na sam brid.
        var label = FormattableString.Invariant($"{bounds.Width:0.#} × {bounds.Height:0.#} mm");
        canvas.DrawText(label, (float)topLeft.X + 2f, (float)topLeft.Y - 8f, SKTextAlign.Left, _dimFont, _dimTextPaint);

        DrawOriginMarker(canvas, camera, originPoint, reference?.RotationDegrees ?? 0);
    }

    /// <summary>
    /// Trokutasti vrh osi u točki (<paramref name="tipX"/>, <paramref name="tipY"/>). <c>dx</c>/<c>dy</c> je
    /// jedinični vektor PREMA BAZI (dakle suprotno od smjera osi), pa jedna metoda pokriva oba kraka.
    /// </summary>
    private static void DrawAxisHead(SKCanvas canvas, float tipX, float tipY, float dx, float dy, SKPaint fill)
    {
        const float head = 10f;  // duljina vrha
        const float wing = 5f;   // poluširina baze

        var baseX = tipX + (dx * head);
        var baseY = tipY + (dy * head);

        // Okomica na smjer osi — normala (−dy, dx).
        using var path = new SKPath();
        path.MoveTo(tipX, tipY);
        path.LineTo(baseX - (dy * wing), baseY + (dx * wing));
        path.LineTo(baseX + (dy * wing), baseY - (dx * wing));
        path.Close();
        canvas.DrawPath(path, fill);
    }

    /// <summary>
    /// Ispuna zatvorenih kontura (Outer/Hole) jednim SKPath-om s EvenOdd pravilom — rupe unutar
    /// vanjske se poništavaju (ostaju prazne). Otvorene konture se ne ispunjavaju. Gradi se u
    /// zaslonskom prostoru po frameu (scena jednog dijela je mala).
    /// </summary>
    /// <summary>
    /// N2b-1: ploha lima. Zaslonski Y je obrnut u odnosu na svjetski, pa gornji rub pravokutnika nastaje iz
    /// <c>MaxY</c> — isti obrazac koji već koristi crtanje footprinta.
    /// </summary>
    /// <summary>GRID: točke u cijelim višekratnicima koraka; ako bi bile pregusto (&lt; 8 px) korak se množi s 10.</summary>
    private void DrawGrid(SKCanvas canvas, Camera2D camera, double step)
    {
        if (!(step > 0) || !double.IsFinite(step) || !(camera.Scale > 0))
        {
            return;
        }

        var spacing = step;
        for (var i = 0; i < 12 && spacing * camera.Scale < 8; i++)
        {
            spacing *= 10;
        }

        var view = camera.VisibleWorldBounds();
        var firstX = Math.Floor(view.MinX / spacing);
        var lastX = Math.Ceiling(view.MaxX / spacing);
        var firstY = Math.Floor(view.MinY / spacing);
        var lastY = Math.Ceiling(view.MaxY / spacing);
        if ((lastX - firstX + 1) * (lastY - firstY + 1) > 90000)
        {
            return;
        }

        var points = new List<SKPoint>();
        for (var gx = firstX; gx <= lastX; gx++)
        {
            for (var gy = firstY; gy <= lastY; gy++)
            {
                var screen = camera.WorldToScreen(new Point2(gx * spacing, gy * spacing));
                points.Add(new SKPoint((float)screen.X, (float)screen.Y));
            }
        }

        canvas.DrawPoints(SKPointMode.Points, [.. points], _gridPaint);
    }

    private void DrawSheet(SKCanvas canvas, Camera2D camera, Aabb sheet)
    {
        var topLeft = camera.WorldToScreen(new Point2(sheet.MinX, sheet.MaxY));
        var bottomRight = camera.WorldToScreen(new Point2(sheet.MaxX, sheet.MinY));
        var rect = new SKRect((float)topLeft.X, (float)topLeft.Y, (float)bottomRight.X, (float)bottomRight.Y);

        canvas.DrawRect(rect, _sheetFill);
        canvas.DrawRect(rect, _sheetEdge);
    }

    /// <summary>
    /// Korak B: okvir gabarita reza + mjera ISPOD donjeg brida.
    ///
    /// Natpis ide dolje jer referenca lima svoj već piše iznad gornjeg brida (ADR-020) — da su oba gore,
    /// preklapali bi se na limu koji je rasporedom gotovo popunjen, i operater ne bi znao koja je mjera čija.
    /// </summary>
    private void DrawCutBounds(SKCanvas canvas, Camera2D camera, Aabb cut)
    {
        var topLeft = camera.WorldToScreen(new Point2(cut.MinX, cut.MaxY));
        var bottomRight = camera.WorldToScreen(new Point2(cut.MaxX, cut.MinY));

        canvas.DrawRect(
            new SKRect((float)topLeft.X, (float)topLeft.Y, (float)bottomRight.X, (float)bottomRight.Y),
            _cutBoundsStroke);

        // CIJELI MILIMETRI (odluka Ivana). Desetinka je ovdje lažna preciznost: gabarit ne nosi kerf ni
        // toleranciju stroja, pa „546.2" sugerira točnost koju mjera nema. Lim zadržava svoje formatiranje
        // (ADR-020) — ono je dimenzija sirovine, ne izvedena mjera.
        var label = FormattableString.Invariant($"rez {cut.Width:0} × {cut.Height:0} mm");
        canvas.DrawText(
            label, (float)topLeft.X + 2f, (float)bottomRight.Y + 20f, SKTextAlign.Left, _dimFont, _cutBoundsText);
    }

    /// <summary>Zadnji rez za koristan ostatak (lomljena crta od ruba do ruba lima) s natpisom „ostatak".</summary>
    private void DrawRemnantLine(SKCanvas canvas, Camera2D camera, IReadOnlyList<Point2> line)
    {
        using var path = new SKPath();
        for (var i = 0; i < line.Count; i++)
        {
            var p = camera.WorldToScreen(line[i]);
            if (i == 0)
            {
                path.MoveTo((float)p.X, (float)p.Y);
            }
            else
            {
                path.LineTo((float)p.X, (float)p.Y);
            }
        }

        canvas.DrawPath(path, _remnantStroke);

        var start = camera.WorldToScreen(line[0]);
        canvas.DrawText("ostatak", (float)start.X + 4f, (float)start.Y - 6f, SKTextAlign.Left, _dimFont, _remnantText);
    }

    private void DrawFill(SKCanvas canvas, Camera2D camera, RenderScene scene)
    {
        // N2b-2: kad scena nosi grupe, svaka se ispunjava SVOJOM bojom (jedna grupa = jedna postavljena
        // pozicija na limu). Inače: jedna ispuna za cijelu scenu, kao dosad.
        if (scene.FillGroups.Count > 0)
        {
            foreach (var group in scene.FillGroups)
            {
                DrawFillGroup(canvas, camera, group.Contours, group.Color, scene); // lim: izostavljene po instanci
            }

            return;
        }

        // Izostavljena RUPA se ne reže → ostaje metal: ne ulazi u even-odd ispunu (obris joj ostaje iscrtkan).
        // Samo prikaz; geometrija i putanja se ne diraju. Grupe (Nesting) ne nose izostavljanje — ondje bez promjene.
        DrawFillGroup(canvas, camera, scene.Contours, FillOverride ?? FillColor, scene);
    }

    /// <summary>
    /// N3: redni broj rezanja u SREDIŠTU gabarita grupe.
    ///
    /// Veličina je FIKSNA u pikselima, ne u milimetrima: oznaka je čitljiva podjednako na zumiranom i
    /// odzumljenom pogledu, kao i mjerna traka i HUD. Podloga iza broja je NEPROZIRNA — dok je propuštala
    /// boju pozicije, natpis se gubio na zelenim i plavim komadima.
    /// </summary>
    private void DrawGroupLabel(
        SKCanvas canvas, Camera2D camera, IReadOnlyList<Contour> contours, string label, bool locked)
    {
        Aabb? bounds = null;
        foreach (var contour in contours)
        {
            if (contour.Kind is not (ContourKind.Outer or ContourKind.Hole))
            {
                continue;
            }

            bounds = bounds is null ? contour.Bounds : bounds.Value.Union(contour.Bounds);
        }

        if (bounds is not { } box)
        {
            return;
        }

        var center = camera.WorldToScreen(new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0));
        var textWidth = _labelFont.MeasureText(label);
        var icon = locked ? LockWidth + LockGap : 0f;   // N5.11 M3: lokot LIJEVO od broja, ista podloga
        var width = icon + textWidth;
        var x = (float)center.X - (width / 2.0f);
        var y = (float)center.Y + (_labelFont.Size / 2.8f);   // optičko centriranje po visini znaka

        var pad = 4.0f;
        canvas.DrawRoundRect(
            new SKRect(x - pad, y - _labelFont.Size + 1f, x + width + pad, y + pad),
            3f, 3f, _labelBackdrop);

        if (locked)
        {
            DrawLock(canvas, x, y);
        }

        canvas.DrawText(label, x + icon, y, _labelFont, _labelPaint);
    }

    /// <summary>N5.11 M3: mali lokot (tijelo + luk) s lijevim rubom u <paramref name="x"/>, dnom na osnovnoj liniji teksta.</summary>
    private void DrawLock(SKCanvas canvas, float x, float baseline)
    {
        var body = new SKRect(x, baseline - 8f, x + LockWidth, baseline);
        canvas.DrawRoundRect(body, 1.5f, 1.5f, _labelPaint);

        var shackle = new SKRect(x + 2.2f, baseline - 14f, x + LockWidth - 2.2f, baseline - 4f);
        canvas.DrawArc(shackle, 180f, 180f, false, _lockShackle);
    }

    /// <summary>
    /// N2b-2: naglašen VANJSKI obris grupe. Samo <see cref="ContourKind.Outer"/> — rupe ne nose naglasak,
    /// jer se naglašava komad kao cjelina, a ne što je u njemu.
    /// </summary>
    private void DrawGroupOutline(
        SKCanvas canvas, Camera2D camera, IReadOnlyList<Contour> contours, SKColor color, float width)
    {
        _groupOutline.Color = color;
        _groupOutline.StrokeWidth = width;

        foreach (var contour in contours)
        {
            if (contour.Kind != ContourKind.Outer)
            {
                continue;
            }

            using var path = new SKPath();
            if (AppendClosedContour(path, camera, contour))
            {
                canvas.DrawPath(path, _groupOutline);
            }
        }
    }

    private void DrawFillGroup(
        SKCanvas canvas, Camera2D camera, IReadOnlyList<Contour> contours, SKColor color, RenderScene? exclusions = null)
    {
        // „Zadrži lim": vanjska kontura je rub lima (ne reže se), a unutarnje se režu normalno — ispuna je zato ista kao
        // inače (lim ispunjen, rupe prozirne); razlika je samo u boji obruba (v. VirtualSheetOutlineColor).
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        var any = false;
        foreach (var contour in contours)
        {
            if (contour.Kind is not (ContourKind.Outer or ContourKind.Hole))
            {
                continue;
            }

            if (contour.Kind == ContourKind.Hole && exclusions is not null && exclusions.IsExcluded(contour))
            {
                continue; // izostavljena rupa = metal
            }

            if (AppendClosedContour(path, camera, contour))
            {
                any = true;
            }
        }

        if (any)
        {
            _fill.Color = color;
            canvas.DrawPath(path, _fill);
        }
    }

    private static bool AppendClosedContour(SKPath path, Camera2D camera, Contour contour)
    {
        var started = false;
        Point2 previousWorld = default;
        for (var i = 0; i < contour.Polyline.Count; i++)
        {
            foreach (var world in SegmentPoints(contour.Polyline[i], camera.Scale))
            {
                if (started && world.Equals(previousWorld))
                {
                    continue; // kraj segmenta == početak sljedećeg — bez dupliciranja točke
                }

                var s = camera.WorldToScreen(world);
                if (!started)
                {
                    path.MoveTo((float)s.X, (float)s.Y);
                    started = true;
                }
                else
                {
                    path.LineTo((float)s.X, (float)s.Y);
                }

                previousWorld = world;
            }
        }

        if (started)
        {
            path.Close();
        }

        return started;
    }

    private static IReadOnlyList<Point2> SegmentPoints(ISegment segment, double scale) => segment switch
    {
        LineSeg line => [line.StartPoint, line.EndPoint],
        ArcSeg arc => Kernel.Tessellation.TessellateArc(arc, DisplayTessellation.WorldChordTolerance(scale)),
        _ => [],
    };

    /// <summary>
    /// Overlay putanje iz NEUTRALNOG IR-a: rapids crtkano, rez crveno, leadovi zeleno. Leadovi su
    /// zaseban sloj (ADR-023) — <paramref name="drawLeads"/> ih gejta neovisno o rezu. Kad je
    /// <paramref name="drawRules"/> uključen (ADR-040 A-6), rezni segmenti s <see cref="CutMove.Rule"/>
    /// dobivaju diskretan jantarni halo ISPOD crvene — renderer SAMO čita tag, nikad ne rekalkulira pravilo.
    /// </summary>
    private void DrawToolpath(SKCanvas canvas, Camera2D camera, ToolpathProgram toolpath, bool drawLeads, bool drawRules, bool emphasizeEmptyTravel)
    {
        // N4c: olovka se bira po ZNAČENJU poteza (RapidKind), ne po položaju u listi. Prije je vodeći hod bio
        // „indeks 0" — pretpostavka koja je vrijedila samo dok je program opisivao jedan dio. Sada program
        // može opisivati cijeli lim, gdje postoji i treća vrsta: prijelaz s komada na komad.
        foreach (var rapidMove in toolpath.Rapids)
        {
            var a = camera.WorldToScreen(rapidMove.From);
            var b = camera.WorldToScreen(rapidMove.To);
            var paint = rapidMove.Kind switch
            {
                RapidKind.Leading => _firstRapidStroke,
                RapidKind.BetweenParts => _betweenPartsRapidStroke,
                _ => _rapidStroke,
            };

            // Bljesak praznog hoda: prijelazi između komada nakratko deblji i svjetliji (nakon preračuna putanje).
            if (emphasizeEmptyTravel && rapidMove.Kind == RapidKind.BetweenParts)
            {
                canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, _emptyTravelFlashStroke);
                continue;
            }

            canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, paint);
        }

        // Nalaz 9.2: širina pojasa je u SVJETSKIM jedinicama — kerf [mm] × mjerilo kamere. Zato se mijenja
        // sa zoomom, za razliku od svih ostalih poteza. Kerf 0 (npr. otvorene konture u tehnologiji bez
        // kompenzacije) → nema se što prikazati.
        var kerfPx = (float)(toolpath.Technology.KerfWidth * camera.Scale);
        var drawKerf = ShowKerfWidth && kerfPx > 0.5f;
        if (drawKerf)
        {
            _kerfBand.StrokeWidth = kerfPx;
        }

        foreach (var sequence in toolpath.Sequences)
        {
            foreach (var move in sequence.Moves)
            {
                var isCut = move.Kind is MoveKind.Cut or MoveKind.Overcut;
                if (!isCut && !drawLeads)
                {
                    continue; // Leads sloj isključen — ne crtaj lead/ostale ne-rezne modove
                }

                // 9.2: SVE što reže ide u punoj širini — rez, overcut i leadovi. Ispod svega ostalog, da
                // putanja i halo pravila ostanu čitljivi na vrhu.
                if (drawKerf)
                {
                    DrawGeometry(canvas, camera, move.Geometry, _kerfBand);
                }

                // A-6: prvo jantarni halo (ispod), pa normalna crvena/zelena putanja na vrhu.
                if (drawRules && isCut && move.Rule is not null)
                {
                    DrawGeometry(canvas, camera, move.Geometry, _ruleHalo);
                }

                _toolpathStroke.Color = isCut ? CutPathColor : LeadColor;
                DrawGeometry(canvas, camera, move.Geometry, _toolpathStroke);
            }
        }
    }

    /// <summary>
    /// Preview markeri (ADR-023 Faza B) IZ ToolpathProgram-a (MoveKind, nikad G-kod): pierce/start svake
    /// sekvence + strelica smjera na dovoljno dugim reznim/lead modovima. Bez CAM logike.
    /// </summary>
    private void DrawMarkers(SKCanvas canvas, Camera2D camera, ToolpathProgram toolpath)
    {
        foreach (var sequence in toolpath.Sequences)
        {
            // Pierce / start reza: prsten + točka na mjestu probijanja.
            var pierce = camera.WorldToScreen(sequence.PiercePoint);
            canvas.DrawCircle((float)pierce.X, (float)pierce.Y, 5f, _pierceStroke);
            canvas.DrawCircle((float)pierce.X, (float)pierce.Y, 1.8f, _pierceFill);

            foreach (var move in sequence.Moves)
            {
                var isCut = move.Kind is MoveKind.Cut or MoveKind.Overcut;
                if (!isCut && move.Kind != MoveKind.LeadIn)
                {
                    continue; // strelice samo na rezu i ulaznom leadu
                }

                if (move.Geometry.Length * camera.Scale < 22.0)
                {
                    continue; // prekratko na ekranu — bez strelice (čitljivost)
                }

                DrawDirectionArrow(canvas, camera, move.Geometry, isCut ? _arrowPaint : _leadArrowPaint);
            }
        }
    }

    /// <summary>Mala strelica smjera na sredini segmenta (smjer iz PointAt uzoraka).</summary>
    private static void DrawDirectionArrow(SKCanvas canvas, Camera2D camera, ISegment segment, SKPaint paint)
    {
        var mid = camera.WorldToScreen(segment.PointAt(0.5));
        var before = camera.WorldToScreen(segment.PointAt(0.42));
        var after = camera.WorldToScreen(segment.PointAt(0.58));

        var dx = after.X - before.X;
        var dy = after.Y - before.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        if (len < 1e-6)
        {
            return;
        }

        dx /= len;
        dy /= len;
        // Nalaz 9.3: 8 → 10 px. Veličina je u EKRANSKIM pikselima (crta se nakon WorldToScreen), pa je ista
        // na svakom mjerilu — zato je i djelovala jednako sitno na zumiranom i odzumiranom prikazu.
        // Prag iz DrawMarkers (segment mora biti ≥ 22 px na ekranu) NAMJERNO ostaje nepromijenjen: odluka je
        // vidjeti jedan korak prije nego što se dira i odnos strelica/segment.
        const float size = 10f;
        var perpX = -dy;
        var perpY = dx;

        var tipX = (float)(mid.X + (dx * size * 0.5));
        var tipY = (float)(mid.Y + (dy * size * 0.5));
        var baseX = mid.X - (dx * size * 0.5);
        var baseY = mid.Y - (dy * size * 0.5);

        using var path = new SKPath();
        path.MoveTo(tipX, tipY);
        path.LineTo((float)(baseX + (perpX * size * 0.45)), (float)(baseY + (perpY * size * 0.45)));
        path.LineTo((float)(baseX - (perpX * size * 0.45)), (float)(baseY - (perpY * size * 0.45)));
        path.Close();
        canvas.DrawPath(path, paint);
    }

    private void DrawTorch(SKCanvas canvas, Camera2D camera, SimulationState state)
    {
        var p = camera.WorldToScreen(state.Position);
        _torchFill.Color = state.TorchOn ? TorchOnColor : TorchOffColor;
        _torchRing.Color = _torchFill.Color;
        canvas.DrawCircle((float)p.X, (float)p.Y, 4f, _torchFill);
        canvas.DrawCircle((float)p.X, (float)p.Y, 8f, _torchRing);
    }

    private static void DrawGeometry(SKCanvas canvas, Camera2D camera, ISegment geometry, SKPaint paint)
    {
        switch (geometry)
        {
            case LineSeg line:
            {
                var a = camera.WorldToScreen(line.StartPoint);
                var b = camera.WorldToScreen(line.EndPoint);
                canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, paint);
                break;
            }

            case ArcSeg arc:
            {
                // Toolpath overlay nije u display cacheu (mijenja se s tehnologijom, ne sa scenom) —
                // izravna tessellacija po zoomu; broj lukova putanje je malen u odnosu na scenu.
                var points = Kernel.Tessellation.TessellateArc(arc, DisplayTessellation.WorldChordTolerance(camera.Scale));
                var previous = camera.WorldToScreen(points[0]);
                for (var i = 1; i < points.Count; i++)
                {
                    var current = camera.WorldToScreen(points[i]);
                    canvas.DrawLine((float)previous.X, (float)previous.Y, (float)current.X, (float)current.Y, paint);
                    previous = current;
                }

                break;
            }
        }
    }

    /// <summary>Crta segment; vraca broj linijskih primitiva (1 za liniju, broj tetiva za luk).</summary>
    private int DrawSegment(SKCanvas canvas, Camera2D camera, SceneSegment item, SKPaint paint)
    {
        switch (item.Segment)
        {
            case LineSeg line:
            {
                var a = camera.WorldToScreen(line.StartPoint);
                var b = camera.WorldToScreen(line.EndPoint);
                canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, paint);
                return 1;
            }

            case ArcSeg arc:
            {
                // Globalno jedinstven id segmenta za cache: (kontura << 16) | indeks.
                var segmentId = HashCode.Combine(item.Contour.Id, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item.Contour), item.SegmentIndex);
                var points = _display.GetArcPoints(segmentId, arc, camera.Scale);
                var previous = camera.WorldToScreen(points[0]);
                for (var i = 1; i < points.Count; i++)
                {
                    var current = camera.WorldToScreen(points[i]);
                    canvas.DrawLine((float)previous.X, (float)previous.Y, (float)current.X, (float)current.Y, paint);
                    previous = current;
                }

                return points.Count - 1;
            }

            default:
                return 0;
        }
    }

    /// <summary>Virtualni radni okvir lima (Single Part): Id int.MinValue, sloj „SHEET".</summary>
    private static bool IsVirtualSheetOutline(Contour contour)
        => contour.Id == int.MinValue && string.Equals(contour.Layer, "SHEET", StringComparison.Ordinal);

    private static SKColor ColorFor(ContourKind kind) => kind switch
    {
        ContourKind.Outer => OuterColor,
        ContourKind.Hole => HoleColor,
        ContourKind.Open => OpenColor,
        _ => UnclassifiedColor,
    };

    public void Dispose()
    {
        _fill.Dispose();
        _gridPaint.Dispose();
        _snapHalo.Dispose();
        _snapLabelBack.Dispose();
        _snapLabelText.Dispose();
        _snapLabelFont.Dispose();
        _sheetFill.Dispose();
        _sheetEdge.Dispose();
        _cutBoundsStroke.Dispose();
        _cutBoundsText.Dispose();
        _groupOutline.Dispose();
        _stroke.Dispose();
        _highlightStroke.Dispose();
        _excludedStroke.Dispose();
        _excludedHighlightStroke.Dispose();
        _markerStroke.Dispose();
        _rapidStroke.Dispose();
        _firstRapidStroke.Dispose();
        _betweenPartsRapidStroke.Dispose();
        _emptyTravelFlashStroke.Dispose();
        _toolpathStroke.Dispose();
        _ruleHalo.Dispose();
        _torchFill.Dispose();
        _torchRing.Dispose();
        _pierceStroke.Dispose();
        _pierceFill.Dispose();
        _arrowPaint.Dispose();
        _leadArrowPaint.Dispose();
        _kerfBand.Dispose();
        _footprintStroke.Dispose();
        _originXStroke.Dispose();
        _originYStroke.Dispose();
        _originDot.Dispose();
        _originYFill.Dispose();
        _dimTextPaint.Dispose();
        _dimFont.Dispose();
        _bandWindowStroke.Dispose();
        _bandCrossingStroke.Dispose();
        _measureStroke.Dispose();
        _previewStroke.Dispose();
        _previewOwnStroke.Dispose();
        _measureTextPaint.Dispose();
        _measureFont.Dispose();
        _snapStroke.Dispose();
        _gripFill.Dispose();
        _gripHotFill.Dispose();
        _gripOutline.Dispose();
        _trackStroke.Dispose();
        _bandFill.Dispose();
        _labelPaint.Dispose();
        _labelBackdrop.Dispose();
        _labelFont.Dispose();
        _lockShackle.Dispose();
        _runPath.Dispose();
        _dashRunPath.Dispose();
        _selectionRunStroke.Dispose();    }
}
