using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;

namespace Inostvor.Rendering.Scene;

/// <summary>
/// Nepromjenjiva scena za prikaz — izgrađena iz REZULTATA jezgre
/// (GeometryPipelineResult). Renderer NE sadrži CAM logiku: scena je isti
/// geometrijski model (Contour/Polyline2/ISegment) koji koristi CAM, plus
/// prostorni indeks za culling. Nova scena = novi objekt (invalidacija cachea).
/// </summary>
public sealed class RenderScene
{
    private readonly AabbTree<TopEntry> _spatialIndex = new();

    public RenderScene(
        IReadOnlyList<Contour> contours,
        IReadOnlyList<ValidationIssue> issues,
        IReadOnlyCollection<int>? excludedContourIds = null)
    {
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(issues);

        Contours = contours;
        Issues = issues;
        _excludedContourIds = excludedContourIds is { Count: > 0 } ? [.. excludedContourIds] : [];

        // DVORAZINSKI indeks: svaka kontura ima VLASTITO stablo segmenata (gradi se jednom i pamti po instanci konture), a gornje stablo
        // sadrži samo okvire kontura. Izmjena jedne konture (CAD: nova linija) više ne sortira desetke tisuća segmenata cijele scene.
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var allocStart = GC.GetAllocatedBytesForCurrentThread();
        var indexes = new List<ContourIndex>(contours.Count);
        var total = 0;
        var topItems = new List<(Aabb Box, TopEntry Item)>(contours.Count);
        var bounds = default(Aabb?);
        foreach (var contour in contours)
        {
            var index = ContourIndexes.GetValue(contour, static c => new ContourIndex(c));
            if (index.Bounds is not { } box)
            {
                continue;
            }

            indexes.Add(index);
            total += index.Items.Length;
            topItems.Add((box, new TopEntry(index, topItems.Count)));
            bounds = bounds is null ? box : bounds.Value.Union(box);
        }

        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();

        // Isti sadrzaj i redoslijed kao prije, ali bez kopiranja milijuna referenci pri svakoj promjeni: pogled nad nizovima segmenata kontura.
        var starts = new int[indexes.Count];
        var running = 0;
        for (var i = 0; i < starts.Length; i++)
        {
            starts[i] = running;
            running += indexes[i].Items.Length;
        }

        var segments = new SegmentView([.. indexes], starts, total);

        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();

        // ADR-M1: skupna balansirana izgradnja (O(n log² n)) na obje razine; inkrementalni Insert degradira na
        // O(n²) za velike scene s dugim lancima segmenata (tesselirani DXF obris → 15 min + crash).
        _spatialIndex.Build(topItems);

        Segments = segments;
        _contourBounds = bounds;
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        LastPhases = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"kontura {contours.Count}, segmenata {total}: pretraga {System.Diagnostics.Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds:F1} ms, lista {System.Diagnostics.Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds:F1} ms, gornje stablo {System.Diagnostics.Stopwatch.GetElapsedTime(t2, t3).TotalMilliseconds:F1} ms, alokacija {(GC.GetAllocatedBytesForCurrentThread() - allocStart) / 1048576.0:F1} MB");
    }

    /// <summary>Dijagnostika: faze zadnje izgradnje scene (pretraga indeksa kontura, lista segmenata, gornje stablo) — samo za mjerenje.</summary>
#pragma warning disable RS0016 // privremena dijagnostika, ne ulazi u PublicAPI
    public static string LastPhases { get; private set; } = string.Empty;
#pragma warning restore RS0016

    /// <summary>Samo-citajuci pogled na sve segmente scene (konture redom, segmenti unutar konture redom) bez zasebne kopije. Svaka kontura ima barem jedan segment.</summary>
    private sealed class SegmentView(ContourIndex[] indexes, int[] starts, int total) : IReadOnlyList<SceneSegment>
    {
        public int Count => total;

        public SceneSegment this[int index]
        {
            get
            {
                if ((uint)index >= (uint)total)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                var k = Array.BinarySearch(starts, index);
                if (k < 0)
                {
                    k = ~k - 1;
                }

                return indexes[k].Items[index - starts[k]];
            }
        }

        public IEnumerator<SceneSegment> GetEnumerator()
        {
            foreach (var contour in indexes)
            {
                foreach (var item in contour.Items)
                {
                    yield return item;
                }
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Segmenti jedne konture + njihovo vlastito stablo i okvir; nepromjenjivo nakon izgradnje, pa se dijeli među scenama.</summary>
    internal sealed class ContourIndex
    {
        public ContourIndex(Contour contour)
        {
            Contour = contour;
            var items = new SceneSegment[contour.Polyline.Count];
            Aabb? contourBounds = null;
            for (var i = 0; i < items.Length; i++)
            {
                var segment = new SceneSegment(contour, i, contour.Polyline[i]);
                var box = segment.Segment.Bounds;
                items[i] = segment;
                contourBounds = contourBounds is null ? box : contourBounds.Value.Union(box);
            }

            Items = items;
            Bounds = contourBounds;
        }

        private AabbTree<SceneSegment>? _tree;

        public Contour Contour { get; }

        public SceneSegment[] Items { get; }

        /// <summary>
        /// Stablo segmenata konture. Gradi se TEK pri prvom upitu (djelomično vidljiva kontura) iz istih okvira i istim redoslijedom kao i prije, pa je
        /// stablo (a time i rezultat svakog upita) identično; konture koje su uvijek posve unutar ili izvan prikaza nikad ga ne trebaju. Istodobna
        /// prva upotreba je bezopasna: gradi se isti sadržaj, a prvi objavljeni primjerak pobjeđuje.
        /// </summary>
        public AabbTree<SceneSegment> Tree => _tree ?? BuildTree();

        private AabbTree<SceneSegment> BuildTree()
        {
            var entries = new List<(Aabb Box, SceneSegment Item)>(Items.Length);
            foreach (var item in Items)
            {
                entries.Add((item.Segment.Bounds, item));
            }

            var tree = new AabbTree<SceneSegment>();
            tree.Build(entries);
            return Interlocked.CompareExchange(ref _tree, tree, null) ?? tree;
        }

        public Aabb? Bounds { get; }

        // Dijeljeni orijentirani indeks (postavljene konture komada koji se pomiče): 0 = još neprovjereno, 1 = dokazano upotrebljiv, 2 = nije.
        private int _orientedState;
        private Inostvor.Core.Services.PlacedContourOrigin? _origin;
        private Aabb[]? _worldBoxes;

        /// <summary>
        /// Isti rezultat kao <c>Tree.Query(visibleWorld, results)</c> (isti SKUP segmenata; redoslijed nije određen), ali iz DIJELJENOG orijentiranog
        /// stabla izvorne konture — bez izgradnje stabla za ovu instancu. Vraća <c>false</c> (a <paramref name="results"/> ostaje netaknut) kad
        /// sigurnost nije dokazana; pozivatelj tada koristi <see cref="Tree"/>.
        ///
        /// <para>DOKAZ nadskupa (po instanci, jednom): svjetski okvir svakog segmenta W_i leži unutar orijentiranog okvira B_i + pomak, prošireno za
        /// <see cref="ProofMargin"/> (provjera nad SVIM segmentima; NaN ili nepodudaranje broja segmenata ⇒ nije dokazano). Ako W_i siječe upit Q, onda B_i
        /// siječe Q − pomak proširen za <see cref="QueryMargin"/> (&gt; <see cref="ProofMargin"/>, razlika pokriva zaokruživanje pri računu upita), pa
        /// upit nad orijentiranim stablom vraća svaki segment koji bi vratilo svjetsko stablo. Zatim se kandidati filtriraju ISTIM testom kao čvor
        /// svjetskog stabla (<c>W_i.Intersects(Q)</c> nad svjetskim okvirom), pa je rezultat jednak, ne samo nadskup. Dokaz pokriva i lukove
        /// (okvir luka ovisi o kutnoj toleranciji ⇒ razlika zaokruživanja bi se uhvatila provjerom, ne pretpostavkom).</para>
        /// </summary>
        public bool TryQueryOriented(Aabb visibleWorld, List<SceneSegment> results, List<int> ids)
        {
            if (_orientedState == 0)
            {
                _orientedState = ProveOriented() ? 1 : 2;
            }

            if (_orientedState != 1)
            {
                return false;
            }

            var t = _origin!.Translation;
            var local = new Aabb(
                visibleWorld.MinX - t.X - QueryMargin,
                visibleWorld.MinY - t.Y - QueryMargin,
                visibleWorld.MaxX - t.X + QueryMargin,
                visibleWorld.MaxY - t.Y + QueryMargin);
            ids.Clear();
            _origin.Local.Query(local, ids);
            var boxes = _worldBoxes!;
            foreach (var id in ids)
            {
                if (boxes[id].Intersects(visibleWorld))
                {
                    results.Add(Items[id]);
                }
            }

            return true;
        }

        private const double ProofMargin = Inostvor.Kernel.Tolerance.Geometric / 10.0;

        private const double QueryMargin = Inostvor.Kernel.Tolerance.Geometric;

        private bool ProveOriented()
        {
            if (!Inostvor.Core.Services.PlacedContourOrigins.TryGet(Contour, out var origin) || origin.Local.SegmentCount != Items.Length)
            {
                return false;
            }

            var local = origin.Local.Boxes;
            var t = origin.Translation;
            var world = new Aabb[Items.Length];
            for (var i = 0; i < world.Length; i++)
            {
                var w = Items[i].Segment.Bounds;
                var b = local[i];
                var inside = w.MinX >= b.MinX + t.X - ProofMargin && w.MaxX <= b.MaxX + t.X + ProofMargin
                    && w.MinY >= b.MinY + t.Y - ProofMargin && w.MaxY <= b.MaxY + t.Y + ProofMargin;
                if (!inside)
                {
                    return false; // i NaN pada ovdje (usporedbe s NaN su neistinite)
                }

                world[i] = w;
            }

            _origin = origin;
            _worldBoxes = world;
            return true;
        }
    }

    /// <summary>Unos gornjeg stabla: indeks konture + njezin redni broj u sceni (stabilan poredak kontura istog Id-a: redoslijed u <see cref="Contours"/>).</summary>
    internal sealed class TopEntry(ContourIndex index, int ordinal)
    {
        public ContourIndex Index { get; } = index;

        public int Ordinal { get; } = ordinal;
    }

    /// <summary>Privremeni spremnici za <see cref="QueryVisibleOrdered"/> (renderer ih drzi izmedju framea; nema alokacija po frameu) + brojaci za dijagnostiku.</summary>
    internal sealed class OrderedQueryScratch
    {
        internal List<TopEntry> Hits { get; } = new(4096);

        internal long[] Keys { get; set; } = [];

        internal List<SceneSegment> Partial { get; } = new(256);

        internal List<int> Ids { get; } = new(256);

        public long SortTicks { get; internal set; }

        public int FullContours { get; internal set; }

        public int PartialContours { get; internal set; }
    }

    private static readonly Comparison<SceneSegment> BySegmentIndex = static (a, b) => a.SegmentIndex.CompareTo(b.SegmentIndex);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Contour, ContourIndex> ContourIndexes = new();

    private readonly HashSet<int> _excludedContourIds;
    private readonly Aabb? _contourBounds;

    /// <summary>
    /// Kopija za <see cref="WithSelection"/>: DIJELI nepromijenjenu geometriju (<see cref="Contours"/>, <see cref="Segments"/>,
    /// prostorni indeks, granice). Dijeljenje je sigurno jer se te strukture nakon konstruktora nikad ne mijenjaju
    /// (indeks se gradi samo u konstruktoru, upiti su samo-citajuci, <see cref="SceneSegment"/> je nepromjenjiv zapis).
    /// Preuzima i ostala svojstva scene (lim, gabarit reza, grupe ispune, iskljucene konture).
    /// </summary>
    private RenderScene(RenderScene source)
    {
        Contours = source.Contours;
        Issues = source.Issues;
        _excludedContourIds = source._excludedContourIds;
        _spatialIndex = source._spatialIndex;
        Segments = source.Segments;
        _contourBounds = source._contourBounds;
        Sheet = source.Sheet;
        MeasureLine = source.MeasureLine;
        SnapOverlay = source.SnapOverlay;
        Grips = source.Grips;
        Preview = source.Preview;
        _selectedContourIds.UnionWith(source._selectedContourIds);
        SelectionRect = source.SelectionRect;
        LayerColors = source.LayerColors;
        LayerLineweights = source.LayerLineweights;
        ContourColors = source.ContourColors;
        ContourLineweights = source.ContourLineweights;
        LayerLinetypes = source.LayerLinetypes;
        ContourLinetypes = source.ContourLinetypes;
        ContourLinetypeScales = source.ContourLinetypeScales;
        ContourFillPolygons = source.ContourFillPolygons;
        GridStep = source.GridStep;
        ShowLineweights = source.ShowLineweights;
        KeepSelectedStyle = source.KeepSelectedStyle;
        CutBounds = source.CutBounds;
        RemnantLines = source.RemnantLines;
        EmphasizeEmptyTravel = source.EmphasizeEmptyTravel;
        FillGroups = source.FillGroups;
        KeepSheetContourIds = source.KeepSheetContourIds;
        _excludedContours.UnionWith(source._excludedContours);
    }

    /// <summary>
    /// Izrez 7a: NOVA scena s istom geometrijom i istim prostornim indeksom (bez ponovne izgradnje, koja na velikim crtezima
    /// kosta stotinjak milisekundi), ali s drugim odabirom i okvirom selekcije. Izvorna scena ostaje nepromijenjena.
    /// Sve ostalo (lim, gabarit reza, grupe ispune, iskljucene konture) se prenosi kakvo jest.
    /// </summary>
    public RenderScene WithSelection(IReadOnlyCollection<int> selectedContourIds, SceneSelectionRect? selectionRect)
    {
        ArgumentNullException.ThrowIfNull(selectedContourIds);
        return new RenderScene(this)
        {
            SelectedContourIds = selectedContourIds,
            SelectionRect = selectionRect,
        };
    }

    /// <summary>Nova scena s dijeljenom geometrijom i drugim bojama pojedinih kontura (npr. original teksta koji se uređuje, prigušen ispod pregleda).</summary>
    public RenderScene WithContourColors(IReadOnlyDictionary<int, uint> contourColors)
    {
        ArgumentNullException.ThrowIfNull(contourColors);
        return new RenderScene(this) { ContourColors = contourColors };
    }

    /// <summary>
    /// Nesting N2b-1: ploha LIMA u svjetskim koordinatama (mm), ili <c>null</c> kad scena nije na limu.
    ///
    /// Zašto `init` svojstvo, a ne parametar konstruktora: konstruktor je u <c>PublicAPI.Shipped</c> i njegov
    /// potpis se ne dira. Svi postojeći pozivatelji ostaju nepromijenjeni i za njih je lim <c>null</c>.
    /// </summary>
    public Aabb? Sheet { get; init; }

    /// <summary>
    /// Korak B: gabarit STVARNOG REZA — pravokutnik oko svega što baklja odradi s upaljenim lukom (probodi,
    /// leadovi, rezni potezi), ili <c>null</c> kad na limu nema putanje.
    ///
    /// ODVOJEN OD <see cref="Sheet"/> I OD REFERENCE: lim je materijal, referenca je nul-točka i okvir
    /// materijala, a ovo je trag proizvodnje. Tri različite stvari koje se lako pobrkaju u jednu, pa svaka
    /// ima svoj kanal.
    ///
    /// NE ULAZI U <see cref="Bounds"/>: izveden je iz kontura koje su ionako u sceni, pa Zoom Extents ne bi
    /// dobio ništa novo — a leadovi koji izlaze izvan obrisa pokriveni su time što <see cref="Sheet"/> već
    /// drži kadar. Scena ga samo prenosi i ne zna kako je izračunat.
    /// </summary>
    public Aabb? CutBounds { get; init; }

    /// <summary>
    /// Linije zadnjih rezova za koristan ostatak lima (lomljene crte od ruba do ruba, koordinate lima), ili <c>null</c>
    /// kad ostatka nema. Samo prikaz — scena ih ne računa.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Point2>>? RemnantLines { get; init; }

    /// <summary>Kratki bljesak praznog hoda (prijelazi među komadima, plava crtkana linija) nakon preračuna putanje.</summary>
    public bool EmphasizeEmptyTravel { get; init; }

    /// <summary>
    /// Nesting N2b-2: ispuna po GRUPAMA, svaka sa svojom bojom — jedna grupa po postavljenoj poziciji na limu.
    /// Prazno (zadano) = jedna ispuna za cijelu scenu, kao dosad.
    ///
    /// Zašto grupe, a ne boja po konturi: konturni <c>Id</c> je jedinstven unutar JEDNOG dijela, pa dva
    /// različita dijela oba imaju konturu 0 — mapa po Id-u bi im dala istu boju. Grupa je ono što stvarno
    /// nosi boju: jedna postavljena pozicija.
    /// </summary>
    public IReadOnlyList<SceneFillGroup> FillGroups { get; init; } = [];

    /// <summary>
    /// Nesting N2d: okvir selekcije (rubber-band) dok operater vuče mišem, ili <c>null</c> kad se ne vuče.
    ///
    /// NAMJERNO NE ULAZI u <see cref="Bounds"/>: okvir je prolazni UI overlay, a `Bounds` hrani Zoom Extents.
    /// Da je uključen, pogled bi se preslagivao dok se okvir razvlači — ista bolest koju je N2b-2 riješio
    /// prestankom uklapanja kamere usred povlačenja.
    /// </summary>
    public SceneSelectionRect? SelectionRect { get; init; }

    /// <summary>CAD DIST: prolazna mjerna dužina (svjetske koordinate) ili <c>null</c>. Samo prikaz; ne ulazi u <see cref="Bounds"/>.</summary>
    public SceneMeasureLine? MeasureLine { get; init; }

    /// <summary>Nova scena s istom geometrijom i zadanom mjernom dužinom (<c>null</c> je uklanja). Zadržava lim i ostala svojstva.</summary>
    public RenderScene WithMeasureLine(SceneMeasureLine? line) => new(this) { MeasureLine = line };

    /// <summary>CAD osnap/tracking: prolazni pokazivači (marker snapa, zahvaćene točke, tragovi) ili <c>null</c>. Samo prikaz; ne ulazi u <see cref="Bounds"/>.</summary>
    public SceneSnapOverlay? SnapOverlay { get; init; }

    /// <summary>Nova scena s istom geometrijom i zadanim osnap pokazivačima (<c>null</c> ih uklanja).</summary>
    public RenderScene WithSnapOverlay(SceneSnapOverlay? overlay) => new(this) { SnapOverlay = overlay };

    /// <summary>CAD gripovi odabranih entiteta (kvadratići); prazno = bez gripova. Samo prikaz; ne ulaze u <see cref="Bounds"/>.</summary>
    public IReadOnlyList<SceneGrip> Grips { get; init; } = [];

    /// <summary>Nova scena s istom geometrijom i zadanim gripovima.</summary>
    public RenderScene WithGrips(IReadOnlyList<SceneGrip> grips)
    {
        ArgumentNullException.ThrowIfNull(grips);
        return new RenderScene(this) { Grips = grips };
    }

    /// <summary>CAD: boja po nazivu sloja (0xRRGGBB) za konture bez vrste; sloj bez zapisa crta se zadanom bojom.</summary>
    public IReadOnlyDictionary<string, uint> LayerColors { get; init; } = new Dictionary<string, uint>();

    /// <summary>CAD: debljina linije po nazivu sloja u stotinkama milimetra (≤ 0 = zadana); koristi se samo uz <see cref="ShowLineweights"/>.</summary>
    public IReadOnlyDictionary<string, int> LayerLineweights { get; init; } = new Dictionary<string, int>();

    /// <summary>CAD: boja (0xRRGGBB) pojedine konture po njezinom Id-u; nadjačava boju sloja. Kontura bez zapisa koristi boju sloja.</summary>
    public IReadOnlyDictionary<int, uint> ContourColors { get; init; } = new Dictionary<int, uint>();

    /// <summary>CAD: debljina linije pojedine konture po Id-u u stotinkama mm; nadjačava debljinu sloja (koristi se uz <see cref="ShowLineweights"/>).</summary>
    public IReadOnlyDictionary<int, int> ContourLineweights { get; init; } = new Dictionary<int, int>();

    /// <summary>CAD: tip linije po nazivu sloja (Continuous, Dashed, Center, DashDot, Dot); sloj bez zapisa crta se punom linijom.</summary>
    public IReadOnlyDictionary<string, string> LayerLinetypes { get; init; } = new Dictionary<string, string>();

    /// <summary>CAD: tip linije pojedine konture po Id-u; nadjačava tip sloja.</summary>
    public IReadOnlyDictionary<int, string> ContourLinetypes { get; init; } = new Dictionary<int, string>();

    /// <summary>CAD: mjerilo tipa linije (LTSCALE) pojedine konture po Id-u; bez zapisa je 1.</summary>
    public IReadOnlyDictionary<int, double> ContourLinetypeScales { get; init; } = new Dictionary<int, double>();

#pragma warning disable RS0016 // novi javni član; bilježi se u PublicAPI nakon stabilizacije (kao PlotRenderer)
    /// <summary>
    /// CAD: popunjeni oblici široke polilinije po Id-u konture (svjetske koordinate). Crtaju se bojom konture (ista kao obris) i
    /// pri ispisu; to je GEOMETRIJA širine (PLINE W/H), neovisna o debljini linije. Prazno = nema širokih polilinija.
    /// </summary>
    public IReadOnlyDictionary<int, SceneWidthFill> ContourFillPolygons { get; init; } = new Dictionary<int, SceneWidthFill>();
#pragma warning restore RS0016

    /// <summary>CAD GRID: razmak točaka mreže u jedinicama crteža; 0 = mreža isključena. Samo prikaz.</summary>
    public double GridStep { get; init; }

    /// <summary>CAD LWT: prikaži debljine linija slojeva.</summary>
    public bool ShowLineweights { get; init; }

    /// <summary>CAD: odabrani objekti zadržavaju svoju boju i tip linije (kontinuirani se crtaju isprekidano) umjesto žutog isticanja.</summary>
    public bool KeepSelectedStyle { get; init; }

    /// <summary>Nova scena s istom geometrijom i zadanim prikazom mreže (0 = bez mreže) i debljina linija.</summary>
    public RenderScene WithDisplay(double gridStep, bool showLineweights) => new(this) { GridStep = gridStep, ShowLineweights = showLineweights };

    /// <summary>CAD crtanje/izmjena: prolazni pregled rezultata naredbe (gumica, pomaknute kopije…) kao lomljene linije; prazno = nema pregleda. Ne ulazi u <see cref="Bounds"/>.</summary>
    public IReadOnlyList<ScenePreviewPath> Preview { get; init; } = [];

    /// <summary>Nova scena s istom geometrijom i zadanim pregledom naredbe (prazna lista ga uklanja).</summary>
    public RenderScene WithPreview(IReadOnlyList<ScenePreviewPath> preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return new RenderScene(this) { Preview = preview };
    }

    public IReadOnlyList<Contour> Contours { get; }

    public IReadOnlyList<ValidationIssue> Issues { get; }

    /// <summary>Kontura isključena iz reza (REZATI/NE REZATI) — crta se prigušeno.</summary>
    public bool IsExcluded(int contourId) => _excludedContourIds.Contains(contourId);

    /// <summary>
    /// Namjena „Zadrži lim" (samo prikaz): vanjske konture čija je UNUTRAŠNJOST otpad. Renderer ih ne ispunjava bojom
    /// komada nego bojom otpada, a lim oko njih ispunjava okvirom. Prazno (zadano) = „Zadrži komad" kao dosad.
    /// Geometrija i putanja se ne diraju.
    /// </summary>
    public IReadOnlyCollection<int> KeepSheetContourIds { get; init; } = [];

    /// <summary>Je li kontura označena „Zadrži lim".</summary>
    public bool IsKeepSheet(int contourId) => KeepSheetContourIds.Count > 0 && KeepSheetContourIds.Contains(contourId);

    private readonly HashSet<Contour> _excludedContours = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Izostavljene konture po INSTANCI — za scene s više dijelova (Nesting lim), gdje Id konture nije jedinstven
    /// (dva komada oba imaju konturu 2). Uspoređuje se po referenci, pa se komadi ne miješaju.
    /// </summary>
    public IReadOnlyCollection<Contour> ExcludedContours
    {
        get => _excludedContours;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _excludedContours = new HashSet<Contour>(value, ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>Je li kontura izostavljena — po Id-u (scena jednog dijela) ILI po instanci (scena lima).</summary>
    public bool IsExcluded(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return _excludedContourIds.Contains(contour.Id) || _excludedContours.Contains(contour);
    }

    private readonly HashSet<int> _selectedContourIds = [];

    /// <summary>
    /// Grafički odabir kontura (Single Part) — UI overlay u boji selekcije, preko prigušenog prikaza izostavljenih.
    /// Ne mijenja geometriju ni putanju. Prazno (zadano) = ništa se dodatno ne ističe.
    /// </summary>
    public IReadOnlyCollection<int> SelectedContourIds
    {
        get => _selectedContourIds;
        init => _selectedContourIds = [.. value];
    }

    /// <summary>Je li kontura u grafičkom odabiru.</summary>
    public bool IsContourSelected(int contourId) => _selectedContourIds.Contains(contourId);

    public IReadOnlyList<SceneSegment> Segments { get; }

#pragma warning disable RS0016 // novi javni član; bilježi se u PublicAPI nakon stabilizacije
    /// <summary>
    /// Je li ovo ISTA podloga kao <paramref name="other"/>: ista geometrija, odabir, boje, stilovi i prikaz. Razlikovati se smiju samo
    /// prolazni pokazivači (mjerna linija, osnap, pregled naredbe, gripovi, okvir selekcije) koje renderer crta kao preklop,
    /// pa se pri njihovoj promjeni podloga ne mora ponovno crtati.
    /// </summary>
    public bool SameBaseAs(RenderScene? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return ReferenceEquals(Segments, other.Segments)
            && ReferenceEquals(Contours, other.Contours)
            && ReferenceEquals(_excludedContourIds, other._excludedContourIds)
            && _excludedContours.SetEquals(other._excludedContours)
            && _selectedContourIds.SetEquals(other._selectedContourIds)
            && Equals(Sheet, other.Sheet)
            && Equals(CutBounds, other.CutBounds)
            && EmphasizeEmptyTravel == other.EmphasizeEmptyTravel
            && (RemnantLines is null
                ? other.RemnantLines is null
                : other.RemnantLines is not null
                    && RemnantLines.Count == other.RemnantLines.Count
                    && RemnantLines.Zip(other.RemnantLines, (a, b) => a.SequenceEqual(b)).All(x => x))
            && ReferenceEquals(FillGroups, other.FillGroups)
            && ReferenceEquals(KeepSheetContourIds, other.KeepSheetContourIds)
            && ReferenceEquals(ContourFillPolygons, other.ContourFillPolygons)
            && ReferenceEquals(LayerColors, other.LayerColors)
            && ReferenceEquals(LayerLineweights, other.LayerLineweights)
            && ReferenceEquals(ContourColors, other.ContourColors)
            && ReferenceEquals(ContourLineweights, other.ContourLineweights)
            && ReferenceEquals(LayerLinetypes, other.LayerLinetypes)
            && ReferenceEquals(ContourLinetypes, other.ContourLinetypes)
            && ReferenceEquals(ContourLinetypeScales, other.ContourLinetypeScales)
            && GridStep == other.GridStep
            && ShowLineweights == other.ShowLineweights
            && KeepSelectedStyle == other.KeepSelectedStyle;
    }
#pragma warning restore RS0016

    /// <summary>
    /// Granice cijele scene (za Zoom Extents). Uključuju i lim kad ga scena nosi — inače bi Zoom Extents na
    /// PRAZNOM limu (nijedna kontura) pao na zamjenski (0,0,1,1) i lim bi bio nevidljiv izvan kadra.
    /// </summary>
    public Aabb Bounds => (_contourBounds, Sheet) switch
    {
        ({ } contours, { } sheet) => contours.Union(sheet),
        ({ } contours, null) => contours,
        (null, { } sheet) => sheet,
        _ => new Aabb(0, 0, 1, 1),
    };

    public int SegmentCount => Segments.Count;

    /// <summary>Viewport culling: samo segmenti čiji AABB siječe vidljivo područje.</summary>
    public void QueryVisible(Aabb visibleWorld, ICollection<SceneSegment> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var hits = new List<TopEntry>();
        _spatialIndex.Query(visibleWorld, hits);
        List<SceneSegment>? partial = null;
        List<int>? ids = null;
        foreach (var hit in hits)
        {
            // Postavljene konture komada koji se pomiče: dijeljeno orijentirano stablo (isti SKUP segmenata, dokazan u TryQueryOriented);
            // sve ostalo i svaki slučaj bez dokaza ide starim putem (stablo konture). Redoslijed unutar konture nije određen ni u jednom putu —
            // renderer ih sortira po (Id konture, indeks segmenta).
            partial ??= new List<SceneSegment>(256);
            ids ??= new List<int>(256);
            partial.Clear();
            if (hit.Index.TryQueryOriented(visibleWorld, partial, ids))
            {
                foreach (var segment in partial)
                {
                    results.Add(segment);
                }
            }
            else
            {
                hit.Index.Tree.Query(visibleWorld, results);
            }
        }
    }

    /// <summary>
    /// Isti SKUP vidljivih segmenata kao <see cref="QueryVisible"/>, ali VEC U REDOSLIJEDU CRTANJA: konture po (Id, redni broj u sceni), segmenti
    /// unutar konture po indeksu. Konture ciji okvir lezi cijeli unutar vidljivog podrucja (svaki njihov segment sigurno sijece podrucje) uzimaju se
    /// izravno po indeksu bez upita u stablo; djelomicno vidljive konture idu kroz isti upit stabla kao dosad pa se samo poredaju po indeksu.
    /// Svaka kontura se obradjuje tocno jednom, pa nema duplikata ni izostavljenih segmenata. Ne mijenja prostorni indeks ni njegove upite.
    /// </summary>
    internal void QueryVisibleOrdered(Aabb visibleWorld, List<SceneSegment> results, OrderedQueryScratch scratch)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(scratch);
        var hits = scratch.Hits;
        hits.Clear();
        _spatialIndex.Query(visibleWorld, hits);
        var count = hits.Count;
        if (scratch.Keys.Length < count)
        {
            scratch.Keys = new long[Math.Max(count, scratch.Keys.Length * 2)];
        }

        var sortStart = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var i = 0; i < count; i++)
        {
            var entry = hits[i];
            scratch.Keys[i] = ((long)entry.Index.Contour.Id << 32) | (uint)entry.Ordinal;
        }

        var hitSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hits);
        MemoryExtensions.Sort(scratch.Keys.AsSpan(0, count), hitSpan);
        scratch.SortTicks = System.Diagnostics.Stopwatch.GetTimestamp() - sortStart;

        var full = 0;
        var partialCount = 0;
        var partial = scratch.Partial;
        for (var i = 0; i < count; i++)
        {
            var index = hits[i].Index;
            if (index.Bounds is { } box && visibleWorld.Contains(box))
            {
                results.AddRange(index.Items);
                full++;
                continue;
            }

            partial.Clear();
            if (!index.TryQueryOriented(visibleWorld, partial, scratch.Ids))
            {
                index.Tree.Query(visibleWorld, partial);
            }

            if (partial.Count > 1)
            {
                partial.Sort(BySegmentIndex);
            }

            results.AddRange(partial);
            partialCount++;
        }

        scratch.FullContours = full;
        scratch.PartialContours = partialCount;
    }

    public static RenderScene Empty { get; } = new([], []);
}

#pragma warning disable RS0016, RS0022 // novi javni tip; bilježi se u PublicAPI nakon stabilizacije
/// <summary>Popunjeni oblik široke CAD polilinije: sloj (za boju kad kontura nema vlastitu) i poligoni u svjetskim koordinatama.</summary>
public sealed record SceneWidthFill(string Layer, IReadOnlyList<IReadOnlyList<Point2>> Polygons, bool EvenOdd = false, bool IsText = false);
#pragma warning restore RS0016, RS0022

/// <summary>Jedan segment scene s referencom na konturu (za selekciju/isticanje).</summary>
public sealed record SceneSegment(Contour Contour, int SegmentIndex, ISegment Segment);

/// <summary>
/// Nesting N2b-2: skupina kontura koja se ispunjava JEDNOM bojom — u praksi jedna postavljena pozicija na
/// limu. Even-odd unutar grupe, pa rupe ostaju izrezane kao i inače.
///
/// Boja je <c>SkiaSharp.SKColor</c> jer je renderer ionako Skia-only; alternativa (sirovi ARGB uint) bila bi
/// neprozirna na svakom pozivnom mjestu radi čistoće koju nitko ne koristi.
/// </summary>
/// <param name="OutlineColor">
/// Naglašen VANJSKI obris grupe, ili <c>null</c> bez naglaska. N2b-2 ovime pokazuje PROBLEM (sudar / izvan
/// lima) — ispuna pritom OSTAJE boja pozicije, jer je ista boja u popisu, u traci i na limu dogovoreno
/// pravilo.
/// </param>
/// <param name="InnerOutlineColor">
/// DRUGI, tanji obris nacrtan PREKO vanjskog, ili <c>null</c>.
///
/// NALAZ IZ N2d SMOKEA (Ivan): „kad je part izvan lima ili se preklapa, kontura je crvena, pa kad se
/// selektira samo malo promijeni intenzitet te se teško primijeti da je selektirana."
///
/// Uzrok je bio u N2b-2: problem i odabir su DVA NEZAVISNA stanja, a oba su bila gurnuta u JEDAN kanal —
/// boju obrisa. Kad su istovremena, problem je po pravilu pobjeđivao i odabir je ostajao vidljiv samo kao
/// razlika u debljini (2.5 px prema 3.5 px), što se na ekranu ne razaznaje. Dva obrisa daju svakom stanju
/// svoj kanal: VANJSKI nosi problem, UNUTARNJI odabir. Ispuna se i dalje ne dira.
/// </param>
/// <param name="Label">
/// Kratak natpis u težištu grupe, ili <c>null</c>. Nesting N3 ovime prikazuje REDNI BROJ REZANJA.
///
/// Broj je izveden iz položaja u <c>NestedSheet.Placements</c> — scena ga samo prenosi i ne zna odakle
/// dolazi, pa isti mehanizam kasnije može nositi bilo koju kratku oznaku.
/// </param>
public sealed record SceneFillGroup(
    IReadOnlyList<Contour> Contours,
    SkiaSharp.SKColor Color,
    SkiaSharp.SKColor? OutlineColor = null,
    float OutlineWidth = 3.0f,
    SkiaSharp.SKColor? InnerOutlineColor = null,
    float InnerOutlineWidth = 1.5f,
    string? Label = null)
{
    /// <summary>
    /// N5.11 M3: grupa je ZAKLJUČANA — uz <see cref="Label"/> se crta mali lokot (odluka UI-ja: lokot uz redni broj).
    /// Bez natpisa nema ni lokota. Scena samo prenosi zastavicu.
    /// </summary>
    public bool Locked { get; init; }
}

/// <summary>
/// Nesting N2d: okvir selekcije u svjetskim koordinatama.
/// </summary>
/// <param name="IsCrossing">
/// CAD konvencija: povlačenje ULIJEVO je Crossing (hvata i ono što okvir samo dodirne), UDESNO je Window
/// (hvata samo ono što je cijelo unutra). Dva različita izbora moraju se i razlikovati na ekranu, inače
/// operater ne zna što će uhvatiti — zato Crossing crtamo ISPREKIDANO, a Window punom linijom.
/// </param>
public sealed record SceneSelectionRect(Aabb Bounds, bool IsCrossing);

/// <summary>CAD DIST: mjerna dužina od prve do druge točke u svjetskim koordinatama.</summary>
public sealed record SceneMeasureLine(Point2 Start, Point2 End);

/// <summary>
/// CAD osnap/tracking pokazivači u svjetskim koordinatama. <paramref name="Kind"/>: END, MID, CEN, QUA, INT, PER, TAN, NEA
/// ili TRK (točka s traga); prazno = bez markera. <paramref name="Acquired"/> su zahvaćene točke (+), <paramref name="Tracks"/> su
/// crtkani tragovi (dugačke dužine kroz zahvaćene točke).
/// </summary>
public sealed record SceneSnapOverlay(
    Point2? Marker, string Kind, IReadOnlyList<Point2> Acquired, IReadOnlyList<SceneTrackLine> Tracks);

/// <summary>CAD grip odabranog entiteta u svjetskim koordinatama: <paramref name="Hot"/> = odabran grip (crven), inače cijan.</summary>
public sealed record SceneGrip(Point2 Position, bool Hot);

/// <summary>Trag osnap trackinga: dužina u svjetskim koordinatama (VM je produži daleko izvan prikaza).</summary>
public sealed record SceneTrackLine(Point2 From, Point2 To);

/// <summary>Jedna lomljena linija pregleda naredbe (svjetske koordinate); kružnice i lukovi su već uzorkovani.</summary>
public sealed record ScenePreviewPath(IReadOnlyList<Point2> Points, uint? Rgb = null)
{
    /// <summary>Tip linije istaknutog objekta (Dashed, Center, ...); <c>null</c> = pregled se crta kao dosad.</summary>
    public string? Linetype { get; init; }

    /// <summary>Mjerilo tipa linije (LTSCALE) uz <see cref="Linetype"/>.</summary>
    public double LinetypeScale { get; init; } = 1.0;
}
