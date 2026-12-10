using System.ComponentModel;
using System.Runtime.CompilerServices;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels;
using SkiaSharp;

namespace Inostvor.App;

/// <summary>
/// Nesting N2b-1: prezentacijski <see cref="ICanvasHost"/> za JEDAN lim. Prikazuje praznu plohu lima kroz
/// isti reusable <c>CanvasView</c> koji koriste Job i Single Part — nema drugog canvasa ni drugog renderera.
///
/// N4b: host crta i STVARNU PUTANJU lima (<see cref="LastToolpath"/>) — od nul-točke lima do zadnjeg reza.
///
/// Lim ide u <see cref="RenderScene.Sheet"/>, NE kao kontura. U Single Partu je lim dosad bio pravokutna
/// kontura ubačena u scenu, pa se crtao linijom kao i rez — a lim je podloga. Zbog toga i `Bounds` scene
/// uključuje lim, pa Zoom Extents radi i kad na limu još ništa ne stoji.
/// </summary>
public sealed class NestingSheetHost : ICanvasHost, ICanvasPointerHandler, ICanvasHoverHandler
{
    /// <summary>Problem (sudar ili izvan lima) — crven OBRIS. Ispuna ostaje boja pozicije.</summary>
    private static readonly SKColor ProblemOutline = new(0xF4, 0x47, 0x47);

    /// <summary>S1: povreda razmaka (bliže od S, bez dodira) — amber OBRIS. Upozorenje; crveni problem ima prednost.</summary>
    private static readonly SKColor SpacingOutline = new(0xFF, 0xB0, 0x20);

    /// <summary>Odabran komad — svijetao, deblji obris: „ovo ćeš pomaknuti ili ukloniti".</summary>
    private static readonly SKColor SelectedOutline = new(0xFF, 0xFF, 0xFF);

    /// <summary>
    /// OREOL ODABIRA (nalaz Ivana: „označeni komad je stvarno teško razlikovat").
    ///
    /// <para>Uzrok nije bio kontrast nego POKLAPANJE: rezna putanja leži TOČNO na vanjskoj konturi i crta se
    /// preko nje, pa je bijeli obris od 3.5 px ostajao skriven ispod crvene linije. Deblja bijela linija sama
    /// ne pomaže — i nju bi crvena prekrila po sredini.</para>
    ///
    /// <para>Zato širok POLUPROZIRAN pojas koji viri s OBJE strane rezne putanje, pa se vidi i ondje gdje je
    /// putanja pokriva. Poluprozirno namjerno: puna bijela te širine ugasila bi geometriju ispod sebe.</para>
    /// </summary>
    private static readonly SKColor SelectedGlow = new(0xFF, 0xFF, 0xFF, 0x66);

    private const float SelectedGlowWidth = 9.0f;

    /// <summary>Oštra bijela jezgra po istoj putanji — daje rub oreolu, da ne izgleda kao mrlja.</summary>
    private const float SelectedCoreWidth = 3.5f;

    private const float ProblemOutlineWidth = 2.5f;

    private readonly NestingViewModel _nesting;

    /// <summary>Stabilne postavljene konture po poziciji (korak 1); vlasnik je ovaj host, odbacivo.</summary>
    private readonly PlacedContourCache _placedContours = new();

    private static readonly SKColor RemnantEdgeColor = new(0xFF, 0x9F, 0x1C);
    private SheetStock? _remnantContoursOf;
    private (List<Contour> Outline, List<Contour> Cutouts) _remnantContours = ([], []);

    /// <summary>Konture obrisa i izreza ostatka; izgrađuju se jednom po zalihi (scena se obnavlja pri svakom pomaku miša).</summary>
    private (List<Contour> Outline, List<Contour> Cutouts) RemnantContours(SheetStock stock)
    {
        if (ReferenceEquals(_remnantContoursOf, stock))
        {
            return _remnantContours;
        }

        static Contour? Build(IReadOnlyList<double> flat, int id)
        {
            if (flat.Count < 6)
            {
                return null;
            }

            var points = new List<Inostvor.Kernel.Primitives.Point2>(flat.Count / 2);
            for (var i = 0; i + 1 < flat.Count; i += 2)
            {
                points.Add(new Inostvor.Kernel.Primitives.Point2(flat[i], flat[i + 1]));
            }

            var segments = new List<Inostvor.Kernel.Primitives.ISegment>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if (a.DistanceTo(b) > 1e-9)
                {
                    segments.Add(new Inostvor.Kernel.Primitives.LineSeg(a, b));
                }
            }

            return segments.Count < 3
                ? null
                : new Contour(id, new Inostvor.Kernel.Primitives.Polyline2(segments), "REMNANT", ContourKind.Outer, false);
        }

        var outline = new List<Contour>();
        if (Build(stock.Outline, -1) is { } edge)
        {
            outline.Add(edge);
        }

        var cutouts = new List<Contour>();
        for (var i = 0; i < stock.Cutouts.Count; i++)
        {
            if (Build(stock.Cutouts[i], -2 - i) is { } cut)
            {
                cutouts.Add(cut);
            }
        }

        _remnantContoursOf = stock;
        _remnantContours = (outline, cutouts);
        return _remnantContours;
    }

    // Bljesak praznog hoda: putanja je preračunata (nova instanca) → prijelazi među komadima nakratko jače svijetle.
    private ToolpathProgram? _seenToolpath;
    private bool _flashEmptyTravel;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _flashTimer;

    public NestingSheetHost(NestingViewModel nesting)
    {
        ArgumentNullException.ThrowIfNull(nesting);
        _nesting = nesting;
        _nesting.SnapOnRelease = true;   // Paket C-3: ručno povlačenje se hvata na dopušteni položaj pri otpuštanju

        _nesting.PropertyChanged += (_, e) =>
        {
            // SAMO odabir. Promjenu samog lima (otvaranje, zatvaranje, pomicanje komada) pokriva
            // PlacementsChanged — da se sluša i OpenSheet, svaki pomak miša dao bi DVIJE pune obnove scene.
            //
            // N2d: sluša se SKUP, ne izvedeni `SelectedPlacementId`. Izvedeni bi ostao `null` i kad se
            // selekcija promijeni s tri komada na pet — obris bi tada zaostao za stvarnim stanjem.
            if (e.PropertyName == nameof(NestingViewModel.SelectedPlacementIds)
                || e.PropertyName == nameof(NestingViewModel.SelectionBand))
            {
                Rebuild();
            }
        };

        // N2b-2: JEDNA obavijest po promjeni rasporeda. Prije se slušao CollectionChanged, a obnova kolekcije
        // je Clear + N dodavanja → N+1 punih obnova scene po jednom pomaku miša. To je bilo trzanje.
        _nesting.PlacementsChanged += (_, _) => Rebuild();

        Viewport.RedrawRequested += (_, _) => UpdateHudScale();
        Rebuild();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewportViewModel Viewport { get; } = new();

    /// <summary>Bez programa → transport skriven. N2b-1 nema što simulirati.</summary>
    public SimulationViewModel Simulation { get; } = new();

    /// <summary>
    /// N4b: STVARNA PUTANJA CIJELOG LIMA — vodeći hod iz (0,0) lima, pa probod, lead-in, rez i lead-out svakog
    /// komada redom, s prijelazima između njih. Renderer i simulacija dobivaju običan <c>ToolpathProgram</c>,
    /// pa ih nije trebalo mijenjati: sloj <c>Toolpath</c> crta rapide, <c>Leads</c> leadove, <c>Markers</c>
    /// probode, a <c>SimulationEngine</c> vozi baklju kroz cijeli lim.
    ///
    /// <c>null</c> dok lim nije otvoren ili nije spreman za G-kod. Tijekom povlačenja komada ostaje ZAMRZNUT
    /// (ViewModel ga preračunava tek na otpuštanju), pa gesta ostaje glatka.
    /// </summary>
    /// <summary>ViewModel lima (za prekidač putanje u CanvasView-u).</summary>
    public NestingViewModel Nesting => _nesting;

    public ToolpathProgram? LastToolpath
        => _nesting is { IsPathVisible: true, CanTogglePath: true, OpenSheetPathCreated: true } ? _nesting.SheetToolpath : null;

    public IReadOnlyList<RuleLegendItem> RuleLegend => [];

    public bool HasRuleLegend => false;

    /// <summary>
    /// Referenca na limu: okvir STVARNOG LIMA + njegova nul-točka.
    ///
    /// Zašto override, a ne default: bez njega renderer crta okvir oko <c>scene.Bounds</c>, a to je gabarit
    /// POSTAVLJENIH KOMADA — okvir bi se stezao i širio sa svakim pomaknutim komadom i ne bi opisivao ništa
    /// stvarno. Lim je ono na što se nul-točka odnosi i što stroj vidi.
    ///
    /// Dimenzije dolaze iz <c>OpenSheetBounds</c>, koji ih razrješava kroz <c>NestedSheetSize.Resolve</c> —
    /// dakle iz ZALIHE za pravi lim, iz upisanih vrijednosti za virtualni radni okvir, i <c>null</c> kad je
    /// zaliha obrisana. Ovdje se ta semantika samo prenosi; host je ne tumači i ne dopunjuje.
    ///
    /// <see cref="ReferenceFrame.Origin"/> je NUL-TOČKA LIMA (C) — točka koju stroj vidi kao X0 Y0. Dok je
    /// u ishodištu, to je ujedno i mjesto iz kojeg <c>SheetToolpathBuilder</c> pušta prvi brzi hod.
    ///
    /// Okvir i nul-točka su NEOVISNI: pomicanje nule pomiče križ, ali ne i okvir lima — lim fizički stoji
    /// gdje je stajao, mijenja se samo odakle se njegove koordinate broje prema stroju.
    /// </summary>
    public ReferenceFrame? Reference => _nesting.OpenSheetBounds is { } sheetBounds
        ? new ReferenceFrame(sheetBounds, _nesting.SheetWorkOrigin ?? Point2.Origin, _nesting.SheetWorkRotationDegrees)
        : null;

    private string _hudName = string.Empty;
    public string HudName
    {
        get => _hudName;
        private set { if (Set(ref _hudName, value)) { Raise(nameof(HasHud)); } }
    }

    private string _hudFootprint = string.Empty;
    public string HudFootprint { get => _hudFootprint; private set => Set(ref _hudFootprint, value); }

    private string _hudStage = string.Empty;
    public string HudStage { get => _hudStage; private set => Set(ref _hudStage, value); }

    private string _hudScale = string.Empty;
    public string HudScale { get => _hudScale; private set => Set(ref _hudScale, value); }

    private double _hudScaleBarPixels;
    public double HudScaleBarPixels { get => _hudScaleBarPixels; private set => Set(ref _hudScaleBarPixels, value); }

    public bool HasHud => !string.IsNullOrEmpty(HudName);

    public void Rebuild()
    {
        // N2c: ploha lima dolazi iz ZALIHE (razriješeno u ViewModelu), ne iz kopije u rasporedu.
        if (_nesting.OpenSheetBounds is not { } sheetBounds)
        {
            HudName = string.Empty;
            HudFootprint = string.Empty;
            HudStage = string.Empty;
            _seenToolpath = null;
            _placedContours.Clear();
            Simulation.SetProgram(null);
            Viewport.SetScene(RenderScene.Empty);
            return;
        }

        // Nova putanja (preračun nakon rasporeda, redoslijeda, pomaka) → isti program ide i u simulaciju (Play,
        // Stop, klizač, brzina) i u bljesak praznog hoda. Instanca se uspoređuje referencom: putanja je zamrznuta
        // tijekom povlačenja komada, pa Rebuild na svaki pomak miša ne resetira simulaciju.
        var toolpath = LastToolpath;
        if (!ReferenceEquals(toolpath, _seenToolpath))
        {
            _seenToolpath = toolpath;
            Simulation.SetProgram(toolpath);
            if (toolpath is not null && toolpath.Rapids.Any(r => r.Kind == RapidKind.BetweenParts))
            {
                StartEmptyTravelFlash();
            }
        }

        HudName = _nesting.OpenSheetTitle;

        // Korak B: uz dimenziju LIMA stoji i gabarit STVARNOG REZA — dvije mjere na istom mjestu, jer se
        // čitaju jedna uz drugu („ovoliko imam / ovoliko trošim"). Gabarit nestaje kad putanje nema.
        //
        // To NIJE minimalni potreban lim: ne zna za rub materijala, nul-točku ni pravila zalihe. Zato i piše
        // „rez", a ne „potrebno".
        var sheetFootprint =
            FormattableString.Invariant($"{sheetBounds.Width:0.#} × {sheetBounds.Height:0.#} mm");

        // Gabarit reza ide na CIJELE milimetre: desetinka bi tvrdila preciznost koju mjera nema (nema kerfa
        // ni tolerancije stroja). Dimenzija lima zadržava svoj format — ona je podatak o sirovini.
        HudFootprint = _nesting.SheetCutBounds is { } cut
            ? FormattableString.Invariant($"{sheetFootprint} · rez {cut.Width:0} × {cut.Height:0} mm")
            : sheetFootprint;

        // N2b-2: postavljeni komadi. Svaki je vlastita grupa ispune, pa nosi SVOJU boju — istu koju ima u
        // popisu grupa i u traci (`PartColor`). Problematičan komad (sudar / izvan lima) dobiva crvenkastu
        // ispunu: problem nadjačava identitet, a obris i dalje nosi vrstu konture.
        var contours = new List<Contour>();
        var excludedContours = new List<Contour>();   // izostavljene po INSTANCI (Id nije jedinstven preko komada)
        var groups = new List<SceneFillGroup>();
        var problems = 0;
        var spacing = 0;
        double selMinX = double.MaxValue, selMinY = double.MaxValue, selMaxX = double.MinValue, selMaxY = double.MinValue;

        foreach (var placed in _nesting.OpenSheetPlacements)
        {
            // Korak 1: nepomaknuti komadi zadržavaju ISTE instance kontura između obnova scene, pa predmemorije vezane uz
            // instancu (indeks segmenata scene, lukovi za prikaz) ostaju valjane. Pomak/rotacija/zrcaljenje/nova geometrija
            // dijela daju nove konture samo te pozicije — vidi PlacedContourCache.
            var placedContours = _placedContours.Get(placed.Placement, placed.Item.PreviewScene.Contours);
            contours.AddRange(placedContours);

            // Izostavljanje je stanje DIJELA (Part.ExcludedContourIds) — na limu: iscrtkano, rupa ispunjena metalom.
            excludedContours.AddRange(placedContours.Where(c => placed.Item.IsContourExcluded(c.Id)));

            // ISPUNA JE UVIJEK BOJA POZICIJE — ista u popisu grupa, u traci i na limu. To je pravilo, pa ni
            // problem ni odabir je ne smiju zamijeniti: prije je komad sa sudarom postajao crven i gubio
            // identitet, što je značilo da boja mjestimično prestaje značiti „koja je ovo pozicija".
            var isSelected = _nesting.SelectedPlacementIds.Contains(placed.Placement.Id);
            if (isSelected)
            {
                foreach (var c in placedContours)
                {
                    var b = c.Bounds;
                    selMinX = Math.Min(selMinX, b.MinX);
                    selMinY = Math.Min(selMinY, b.MinY);
                    selMaxX = Math.Max(selMaxX, b.MaxX);
                    selMaxY = Math.Max(selMaxY, b.MaxY);
                }
            }

            var fill = PartColor.For(placed.Item.Part.Id);

            // N2d nalaz (Ivan): problem i odabir su DVA NEZAVISNA stanja i moraju imati DVA kanala. Dok su
            // dijelila boju obrisa, crveno je gutalo bijelo — odabrani crveni komad razlikovao se od
            // neodabranog samo debljinom linije, što se na ekranu ne razaznaje.
            //
            // Sada: VANJSKI obris nosi problem, UNUTARNJI (tanji, preko njega) nosi odabir. Komad koji je i
            // problematičan i odabran dobiva crveni obrub s bijelom linijom unutra — oba stanja čitljiva
            // istovremeno. Ispuna se i dalje ne dira: ona je identitet pozicije.
            // Renderer crta VANJSKI pa UNUTARNJI obris po istoj putanji, pa je unutarnji uvijek vidljiv kao
            // jezgra unutar vanjskog. Ta dva prolaza ovdje nose različit teret ovisno o stanju:
            //   problem          → crveno izvana (odabir, ako ga ima, dolazi kao bijela jezgra)
            //   samo odabir      → široki bijeli OREOL izvana + oštra bijela jezgra (vidi SelectedGlow)
            //   ništa            → bez obrisa
            SKColor? outline;
            float outlineWidth;
            SKColor? innerOutline;

            if (placed.HasProblem)
            {
                outline = ProblemOutline;
                outlineWidth = isSelected ? ProblemOutlineWidth + 3.0f : ProblemOutlineWidth; // da bijelo stane unutra
                innerOutline = isSelected ? SelectedOutline : null;
            }
            else if (placed.HasSpacingViolation)
            {
                // S1: isti kanal kao problem (vanjski obris), druga boja; odabir ostaje bijela jezgra.
                outline = SpacingOutline;
                outlineWidth = isSelected ? ProblemOutlineWidth + 3.0f : ProblemOutlineWidth;
                innerOutline = isSelected ? SelectedOutline : null;
            }
            else if (isSelected)
            {
                outline = SelectedGlow;
                outlineWidth = SelectedGlowWidth;
                innerOutline = SelectedOutline;
            }
            else
            {
                outline = null;
                outlineWidth = 0f;
                innerOutline = null;
            }

            groups.Add(new SceneFillGroup(
                placedContours, fill, outline, outlineWidth, innerOutline, SelectedCoreWidth,
                // N3: redni broj rezanja. Host ga samo prenosi — izveden je iz poretka u rasporedu.
                Label: placed.CutOrder.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                // N5.11 M3: lokot uz redni broj — zaključan komad automatski raspoređivači ne miču.
                Locked = placed.IsLocked,
            });

            if (placed.HasProblem)
            {
                problems++;
            }

            if (placed.HasSpacingViolation)
            {
                spacing++;
            }
        }

        // Ostatak lima: stvarni (npr. stepeničasti) obris i izrezi od prije izrezanih pozicija. Nepomični su i nisu dio rasporeda.
        if (_nesting.OpenSheetStock is { IsRemnant: true } remnantStock)
        {
            var (outlineContours, cutoutContours) = RemnantContours(remnantStock);
            if (cutoutContours.Count > 0)
            {
                groups.Insert(0, new SceneFillGroup(cutoutContours, new SKColor(0x6E, 0x6E, 0x78, 0xB4), new SKColor(0xB0, 0xB0, 0xB8), 1.5f));
            }

            if (outlineContours.Count > 0)
            {
                groups.Insert(0, new SceneFillGroup(outlineContours, new SKColor(0, 0, 0, 0), RemnantEdgeColor, 2.5f));
            }
        }

        // Zoom Selected na limu: gabarit odabranih komada (inače se uklapa cijeli lim ako ništa nije odabrano).
        Viewport.SelectionBounds = selMinX <= selMaxX
            ? new Aabb(selMinX, selMinY, selMaxX, selMaxY)
            : null;

        _placedContours.Prune();   // obrisana pozicija / zamijenjen dio ne ostaju zadržani

        // „za provjeru", NE „s problemom": oznaka je gabaritna i daje lažne uzbune na konkavnim oblicima
        // (odluka Ivana). Crveno znači „pogledaj mogući sudar ili izlazak", ne „greška" — i ništa ne brani.
        // S1: razmak se broji ZASEBNO i prikazuje samo kad ga ima.
        var razmakTekst = spacing > 0 ? FormattableString.Invariant($" · {spacing} razmak") : string.Empty;
        HudStage = contours.Count == 0
            ? "Prazan lim"
            : problems == 0
                ? FormattableString.Invariant($"{_nesting.OpenSheetPlacements.Count} kom na limu{razmakTekst}")
                : FormattableString.Invariant(
                    $"{_nesting.OpenSheetPlacements.Count} kom na limu · {problems} za provjeru{razmakTekst}");

        if (IsPickingRemnant)
        {
            HudStage = (_remnantPoints.Count == 0
                ? "OSTATAK: klikni PRVU točku linije reza (možeš dodati više točaka — krivudava linija)"
                : FormattableString.Invariant($"OSTATAK: točaka {_remnantPoints.Count} — klikni sljedeću točku")
                    + "\nDesni klik ili ESC = kraj; višak izvan lima se odreže") + "\n\n" + HudStage;
        }

        // Iskoristivost otvorenog lima i na platnu (isti tekst kao u Svojstvima lima). Prazan red ispred: jedna
        // linija malo odmaknuta od broja komada, da se jasnije čita.
        if (_nesting.OpenSheetUtilizationLabel is { Length: > 0 } iskoristivost)
        {
            HudStage += "\n\n" + iskoristivost;
        }

        if (_nesting.OpenSheetUtilizationWithoutRemnantLabel is { Length: > 0 } bezOstatka)
        {
            HudStage += "\n" + bezOstatka;
        }

        if (_nesting.OpenSheetMassLabel is { Length: > 0 } mase)
        {
            HudStage += "\n" + mase;
        }

        // Podaci o rezanju TEKUĆEG lima (kao u Single Partu), odvojeni praznim redom. Prazan hod = prijelazi među
        // komadima (plava crtkana linija) — jedino što operater može skratiti redoslijedom rezanja.
        if (toolpath is not null)
        {
            var stat = toolpath.Statistics;
            var total = TimeSpan.FromSeconds(Math.Round(stat.TotalTimeSeconds));
            var between = toolpath.Rapids.Where(r => r.Kind == RapidKind.BetweenParts).Sum(r => r.Length);
            HudStage += FormattableString.Invariant(
                $"\n\nProcijenjeno vrijeme: {(int)total.TotalMinutes}:{total.Seconds:00}")
                + FormattableString.Invariant($"\nBroj probijanja: {stat.PierceCount}")
                + FormattableString.Invariant($"\nDuljina reza: {stat.CutLength:0.#} mm")
                + FormattableString.Invariant($"\nPrazan hod: {between:0.#} mm (svi brzi hodovi {stat.RapidLength:0.#} mm)");
        }

        // Lim leži u ishodištu: (0,0) je njegov donji lijevi kut, kao i u `Placement.Position`.
        //
        // KAMERA SE NE DIRA: `SetScene` bi uklopio pogled, a scena se mijenja na svaki pomak miša — granice
        // rastu čim komad prijeđe rub lima, pa bi se lim „sam smanjivao" pod rukom. Uklapanje na otvaranju
        // lima radi `MainWindow` (RequestFit na prijelaz zatvoreno → otvoreno).
        Viewport.SetSceneKeepingView(new RenderScene(contours, [])
        {
            Sheet = sheetBounds,
            FillGroups = groups,
            ExcludedContours = excludedContours,

            // Korak B: gabarit STVARNOG REZA. Host ga ne računa — dolazi gotov iz ViewModela, izveden iz iste
            // putanje koja se crta, pa se okvir i putanja ne mogu razići.
            CutBounds = _nesting.SheetCutBounds,
            RemnantLines = IsPickingRemnant && _remnantPoints.Count > 0 ? [RemnantPreview()] : _nesting.OpenSheetRemnantLines,
            EmphasizeEmptyTravel = _flashEmptyTravel,
            SelectionRect = _nesting.SelectionBand is { } band
                ? new SceneSelectionRect(band.Bounds, band.IsCrossing)
                : null,
        });
    }

    /// <summary>Uključi bljesak praznog hoda na ~1 s, pa ga ugasi i ponovno iscrtaj scenu.</summary>
    private void StartEmptyTravelFlash()
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            return;
        }

        _flashEmptyTravel = true;
        if (_flashTimer is null)
        {
            _flashTimer = queue.CreateTimer();
            _flashTimer.IsRepeating = false;
            _flashTimer.Interval = TimeSpan.FromMilliseconds(1000);
            _flashTimer.Tick += (_, _) =>
            {
                _flashEmptyTravel = false;
                Rebuild();
            };
        }

        _flashTimer.Stop();
        _flashTimer.Start();
    }

    // ---- ICanvasPointerHandler: geste lijeve tipke u svjetskim koordinatama (N2b-2) ----------------------

    /// <summary>
    /// N2c: tolerancija ruba lima je 6 PIKSELA, a ViewModel radi u milimetrima — pretvorbu radi host, jer
    /// jedino on ima kameru. Time pogodna zona ostaje jednako široka bez obzira na zumiranje.
    /// </summary>
    private const double SheetEdgeTolerancePixels = 6.0;

    /// <summary>
    /// N2d: koliko se mora pomaknuti da gesta prestane biti klik i postane okvir selekcije. Kao i rub lima, i
    /// ovo je u PIKSELIMA — prag mora biti jednak na svakom zumu, jer mjeri podrhtavanje ruke, a ne udaljenost
    /// na limu.
    /// </summary>
    private const double SelectionBandThresholdPixels = 3.0;

    // Prostoručna polilinija ostatka: unos točaka klikom; desni klik ili ESC završava.
    private readonly List<Point2> _remnantPoints = [];
    private Point2? _hover;
    private bool _pickCapture;

    /// <summary>Unos linije reza ostatka je u tijeku.</summary>
    public bool IsPickingRemnant { get; private set; }

    /// <summary>Počinje unos linije reza ostatka: niz klikova na limu; desni klik ili ESC završava, a višak se reže na rubovima lima.</summary>
    public void BeginRemnantLinePick()
    {
        IsPickingRemnant = true;
        _remnantPoints.Clear();
        Rebuild();
    }

    /// <summary>Prekida unos linije ostatka bez primjene.</summary>
    public void CancelRemnantLinePick()
    {
        if (IsPickingRemnant)
        {
            IsPickingRemnant = false;
            _remnantPoints.Clear();
            Rebuild();
        }
    }

    /// <summary>Završava unos (desni klik / ESC): s barem dvije točke postavlja polilinija, inače prekida.</summary>
    public void FinishRemnantLinePick()
    {
        if (!IsPickingRemnant)
        {
            return;
        }

        IsPickingRemnant = false;
        var points = _remnantPoints.ToList();
        _remnantPoints.Clear();
        if (points.Count >= 2)
        {
            _nesting.SetRemnantManualPath(points);
        }

        Rebuild();
    }

    /// <summary>Pretpregled: unesene točke + točka ispod miša (crta prati pokazivač).</summary>
    private List<Point2> RemnantPreview()
    {
        var points = new List<Point2>(_remnantPoints);
        if (_hover is { } h && (points.Count == 0 || h.DistanceTo(points[^1]) > 1e-6))
        {
            points.Add(h);
        }

        if (points.Count < 2)
        {
            points.AddRange(points.ToList());   // jedna točka → nulta dužina, da crtač ima valjanu liniju
        }

        return points;
    }

    public void PointerHovered(Point2? world)
    {
        _hover = world;
        if (IsPickingRemnant && _remnantPoints.Count > 0)
        {
            Rebuild();
        }
    }

    public bool PointerPressed(Point2 world)
    {
        if (IsPickingRemnant)
        {
            if (_remnantPoints.Count == 0 || world.DistanceTo(_remnantPoints[^1]) > 1e-6)
            {
                _remnantPoints.Add(world);
            }

            _pickCapture = true;
            Rebuild();
            return true;
        }

        var scale = Viewport.Camera.Scale;
        var tolerance = scale > 0 ? SheetEdgeTolerancePixels / scale : 0.0;
        var threshold = scale > 0 ? SelectionBandThresholdPixels / scale : 0.0;
        return _nesting.BeginDrag(world, tolerance, threshold);
    }

    public void PointerMoved(Point2 world)
    {
        if (!_pickCapture)
        {
            _nesting.DragTo(world);
        }
    }

    public void PointerReleased(Point2 world)
    {
        if (_pickCapture)
        {
            _pickCapture = false;
            return;
        }

        _nesting.EndDrag(world);
    }

    public void DeleteRequested() => _nesting.RemoveSelectedPlacement();

    private void UpdateHudScale()
        => (HudScale, HudScaleBarPixels) = ScaleBar.Compute(Viewport.Camera.Scale);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
