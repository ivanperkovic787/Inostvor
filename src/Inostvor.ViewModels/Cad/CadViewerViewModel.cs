using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Inostvor.Cad;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// C1 izrez 2: SAMO-CITANJE CAD pregledac u postojecem prozoru (ADR-048 §14). Vlastiti Viewport/Simulation, odvojeni od
/// JOB-a; nikad ne dira JOB, ne sprema, ne crta, ne uredjuje. Dokument se ucitava kroz <see cref="ICadDocumentLoader"/>
/// (bez ovisnosti o DXF adapteru). Nepodrzani entiteti se NE prikazuju i to je uvijek vidljivo u
/// <see cref="UnsupportedNotice"/>.
/// </summary>
public sealed class CadViewerViewModel : ICanvasHost, ICanvasPointerHandler
{
    private const double PickRadiusPixels = 6.0;

    private readonly ICadDocumentLoader _loader;
    private readonly CadSelection _selection = new();
    private CadSceneResult? _built;

    public CadViewerViewModel(ICadDocumentLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        Viewport.RedrawRequested += (_, _) => UpdateHudScale();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new();

    // ---- ICanvasHost: CAD nema putanju/pravila/referencu ----

    public ToolpathProgram? LastToolpath => null;

    public IReadOnlyList<RuleLegendItem> RuleLegend => [];

    public bool HasRuleLegend => false;

    public ReferenceFrame? Reference => null;

    public bool HasHud => !string.IsNullOrEmpty(_hudName);

    private string _hudName = string.Empty;

    public string HudName
    {
        get => _hudName;
        private set
        {
            if (Set(ref _hudName, value))
            {
                Raise(nameof(HasHud));
            }
        }
    }

    private string _hudFootprint = string.Empty;

    public string HudFootprint { get => _hudFootprint; private set => Set(ref _hudFootprint, value); }

    private string _hudStage = string.Empty;

    public string HudStage { get => _hudStage; private set => Set(ref _hudStage, value); }

    private string _hudScale = string.Empty;

    public string HudScale { get => _hudScale; private set => Set(ref _hudScale, value); }

    private double _hudScaleBarPixels;

    public double HudScaleBarPixels { get => _hudScaleBarPixels; private set => Set(ref _hudScaleBarPixels, value); }

    // ---- stanje pregledaca ----

    private CadDocument? _document;

    /// <summary>Otvoreni dokument (samo za citanje) ili <c>null</c>.</summary>
    public CadDocument? Document
    {
        get => _document;
        private set
        {
            if (Set(ref _document, value))
            {
                Raise(nameof(HasDocument));
            }
        }
    }

    public bool HasDocument => _document is not null;

    private string? _error;

    /// <summary>Jasna poruka o neuspjelom otvaranju; <c>null</c> = nema greske.</summary>
    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
            {
                Raise(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    private string _unsupportedNotice = string.Empty;

    /// <summary>
    /// Obavijest o entitetima koji NISU prikazani (tip x broj) — prazna samo kad ih nema. Ne smije se tiho izgubiti.
    /// </summary>
    public string UnsupportedNotice
    {
        get => _unsupportedNotice;
        private set
        {
            if (Set(ref _unsupportedNotice, value))
            {
                Raise(nameof(HasUnsupportedNotice));
            }
        }
    }

    public bool HasUnsupportedNotice => _unsupportedNotice.Length > 0;

    private string _warningsText = string.Empty;

    /// <summary>Upozorenja iz citanja i izgradnje scene (preskoceni degenerirani entiteti, ogranicene elipse...).</summary>
    public string WarningsText
    {
        get => _warningsText;
        private set
        {
            if (Set(ref _warningsText, value))
            {
                Raise(nameof(HasWarnings));
            }
        }
    }

    public bool HasWarnings => _warningsText.Length > 0;

    private string _selectionText = string.Empty;

    /// <summary>Opis odabira, npr. „LINE #12 · sloj CUT"; „Odabrano: 3" za vise.</summary>
    public string SelectionText { get => _selectionText; private set => Set(ref _selectionText, value); }

    public int SelectedCount => _selection.Count;

    /// <summary>Ucitava datoteku SAMO ZA CITANJE. Neuspjeh = jasna greska + prazna scena; izvor se nikad ne mijenja.</summary>
    public void Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        CadLoadResult result;
        try
        {
            result = _loader.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            result = new CadLoadResult(null, $"Datoteka se ne moze otvoriti: {ex.Message}");
        }

        _selection.Clear();
        if (!result.Succeeded)
        {
            Document = null;
            _built = null;
            Error = string.IsNullOrWhiteSpace(result.Error) ? "Datoteka se ne moze otvoriti." : result.Error;
            UnsupportedNotice = string.Empty;
            WarningsText = string.Empty;
            HudName = string.Empty;
            HudFootprint = string.Empty;
            HudStage = string.Empty;
            SelectionText = string.Empty;
            Raise(nameof(SelectedCount));
            Viewport.SetScene(RenderScene.Empty);
            return;
        }

        var document = result.Document!;
        Document = document;
        Error = null;
        _built = CadSceneBuilder.Build(document);

        UnsupportedNotice = BuildUnsupportedNotice(document);
        WarningsText = BuildWarnings(document, _built);

        HudName = Path.GetFileName(path);
        HudStage = "CAD pregled (samo citanje)";
        HudFootprint = document.DrawnBounds() is { } b
            ? string.Create(CultureInfo.InvariantCulture, $"{b.Width:0.#} × {b.Height:0.#} mm")
            : string.Empty;

        UpdateSelectionText();
        Raise(nameof(SelectedCount));
        PushScene(keepView: false);
    }

    /// <summary>Zatvara dokument i prazni scenu (izlazak iz CAD moda). Ne dira JOB.</summary>
    public void Close()
    {
        _selection.Clear();
        Document = null;
        _built = null;
        Error = null;
        UnsupportedNotice = string.Empty;
        WarningsText = string.Empty;
        HudName = string.Empty;
        HudFootprint = string.Empty;
        HudStage = string.Empty;
        SelectionText = string.Empty;
        Raise(nameof(SelectedCount));
        Viewport.SetScene(RenderScene.Empty);
    }

    /// <summary>Uklopi pogled na cijeli crtez.</summary>
    public void Fit() => Viewport.ZoomExtents();

    /// <summary>Id-evi odabranih entiteta (za testove i prikaz).</summary>
    public IReadOnlyCollection<int> SelectedIds => _selection.Ids;

    internal CadSceneResult? LastBuild => _built;

    // ---- ICanvasPointerHandler: klik = odabir, Ctrl+klik = prebaci ----

    public bool PointerPressed(Point2 world) => PointerPressed(world, ctrl: false);

    public bool PointerPressed(Point2 world, bool ctrl) => PointerPressed(world, ctrl, shift: false);

    /// <summary>
    /// Shift+klik = cijela kontura (lanac spojenih entiteta, tolerancija <see cref="CadChains.DefaultTolerance"/>).
    /// Shift+Ctrl+klik prebacuje cijeli lanac: ako je sav odabran, uklanja ga; inace ga dodaje.
    /// </summary>
    public bool PointerPressed(Point2 world, bool ctrl, bool shift)
    {
        if (_document is null || _built is null)
        {
            return false;
        }

        var scale = Viewport.Camera.Scale;
        var tolerance = scale > 0 ? PickRadiusPixels / scale : 1.0;
        var hit = CadHitTester.Pick(_document, new CadPoint(world.X, world.Y), tolerance);

        if (hit is null)
        {
            // Klik u prazno bez Ctrl-a ponistava odabir; s Ctrl-om ga ne dira.
            if (!ctrl && _selection.Count > 0)
            {
                _selection.Clear();
                OnSelectionChanged();
            }

            return true;
        }

        if (shift)
        {
            var chain = CadChains.ConnectedIds(_document, hit.Id);
            if (ctrl && chain.All(_selection.Contains))
            {
                _selection.Set(_selection.Ids.Except(chain).ToArray());
            }
            else if (ctrl)
            {
                _selection.Set(_selection.Ids.Union(chain).ToArray());
            }
            else
            {
                _selection.Set(chain);
            }
        }
        else if (ctrl)
        {
            _selection.Toggle(hit.Id);
        }
        else
        {
            _selection.Set([hit.Id]);
        }

        OnSelectionChanged();
        return true;
    }

    public void PointerMoved(Point2 world)
    {
    }

    public void PointerReleased(Point2 world)
    {
    }

    /// <summary>Delete u CAD pregledu nema znacenje (nema uredjivanja) — i ne smije stici do JOB-a.</summary>
    public void DeleteRequested()
    {
    }

    private void OnSelectionChanged()
    {
        UpdateSelectionText();
        Raise(nameof(SelectedCount));
        PushScene(keepView: true);
    }

    private void UpdateSelectionText()
    {
        if (_document is null || _selection.Count == 0)
        {
            SelectionText = string.Empty;
            return;
        }

        if (_selection.Count == 1)
        {
            var id = _selection.Ids.First();
            var e = _document.FindEntity(id);
            SelectionText = e is null
                ? string.Empty
                : string.Create(CultureInfo.InvariantCulture, $"{e.TypeName} #{e.Id} · sloj {e.Layer}");
            return;
        }

        SelectionText = string.Create(CultureInfo.InvariantCulture, $"Odabrano: {_selection.Count}");
    }

    private void PushScene(bool keepView)
    {
        if (_built is null)
        {
            return;
        }

        var scene = new RenderScene(_built.Scene.Contours, [])
        {
            SelectedContourIds = [.. _selection.Ids],
        };

        if (keepView)
        {
            Viewport.SetSceneKeepingView(scene);
        }
        else
        {
            Viewport.SetScene(scene);
        }
    }

    internal static string BuildUnsupportedNotice(CadDocument document)
    {
        var summary = document.UnsupportedSummary();
        if (summary.Count == 0)
        {
            return string.Empty;
        }

        var parts = summary.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.TypeName} × {s.Count}"));
        return "NIJE prikazano (nepodrzani entiteti): " + string.Join(", ", parts);
    }

    private static string BuildWarnings(CadDocument document, CadSceneResult built)
    {
        var lines = new List<string>(document.Warnings);
        if (built.SkippedDegenerate > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Preskoceno degeneriranih entiteta: {built.SkippedDegenerate}."));
        }

        if (built.EllipsesOverCap > 0)
        {
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Elipsa prikazana s ogranicenim brojem segmenata (tolerancija nije postignuta): {built.EllipsesOverCap}."));
        }

        return string.Join(Environment.NewLine, lines);
    }

    private void UpdateHudScale() => (HudScale, HudScaleBarPixels) = ScaleBar.Compute(Viewport.Camera.Scale);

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
