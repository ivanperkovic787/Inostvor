using System.ComponentModel;
using System.Runtime.CompilerServices;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Workspace;

namespace Inostvor.App;

/// <summary>
/// ADR-035 Inc 2·C-3: prezentacijski <see cref="ICanvasHost"/> za Single Part — prikaz dijela na LIMU
/// (sheet obris + placed konture + placed toolpath) kroz isti reusable CanvasView kao Job. NE
/// reimplementira nesting/toolpath/rotaciju: čita gotovi rezultat iz <see cref="SinglePartViewModel"/>
/// (preko Single Part panela) i slaže <see cref="RenderScene"/>. Vlastiti Viewport/Simulation, odvojeni
/// od Joba (jedan izvor istine po workspaceu). Simulacija (play/stop) dolazi u 2·C-3b.
/// </summary>
public sealed class SinglePartHost : ICanvasHost
{
    private readonly SinglePartPanelViewModel? _panel;

    public SinglePartHost(WorkspaceViewModel workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);

        _panel = workspace.Panels.FirstOrDefault(p => p.Title == "Single Part")?.Content as SinglePartPanelViewModel;
        if (_panel is not null)
        {
            // Panel je selection-driven: kad se Current (SinglePartViewModel) promijeni, presложi scenu.
            _panel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SinglePartPanelViewModel.Current))
                {
                    Rebuild();
                }
            };
        }

        Viewport.RedrawRequested += (_, _) => UpdateHudScale();
        Rebuild();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new(); // 2·C-3: bez programa → transport skriven

    private ToolpathProgram? _lastToolpath;
    public ToolpathProgram? LastToolpath { get => _lastToolpath; private set => Set(ref _lastToolpath, value); }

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
        var vm = _panel?.Current;
        if (vm?.Layout is not { Sheets.Count: > 0 } layout || layout.Sheets[0].Placements.Count == 0)
        {
            Viewport.SetScene(RenderScene.Empty);
            LastToolpath = null;
            HudName = string.Empty;
            HudFootprint = string.Empty;
            HudStage = string.Empty;
            return;
        }

        var sheet = layout.Sheets[0];
        var transform = new PlacementTransform(sheet.Placements[0]);

        var contours = new List<Contour>(vm.PartContours.Count + 1) { SheetOutline(sheet) };
        foreach (var contour in vm.PartContours)
        {
            contours.Add(transform.Apply(contour)); // dio na STVARNOM placementu
        }

        Viewport.SetScene(new RenderScene(contours, []));
        LastToolpath = vm.PlacedToolpath; // null → nema putanje; host NE izmišlja/ne pokreće CAM
        HudName = vm.PartName;
        HudFootprint = FormattableString.Invariant($"{sheet.Width:0.#} × {sheet.Height:0.#} mm");
        HudStage = vm.PlacedToolpath is null ? "Nema putanje" : "Putanja spremna";
    }

    private void UpdateHudScale()
        => (HudScale, HudScaleBarPixels) = ScaleBar.Compute(Viewport.Camera.Scale);

    private static Contour SheetOutline(NestedSheet sheet)
    {
        var w = sheet.Width;
        var h = sheet.Height;
        ISegment[] segments =
        [
            new LineSeg(new Point2(0, 0), new Point2(w, 0)),
            new LineSeg(new Point2(w, 0), new Point2(w, h)),
            new LineSeg(new Point2(w, h), new Point2(0, h)),
            new LineSeg(new Point2(0, h), new Point2(0, 0)),
        ];

        // Kind=Open → NIJE ispunjen (DrawFill puni samo Outer/Hole) — crta se kao pravokutni obris lima.
        return new Contour(int.MinValue, new Polyline2(segments), "SHEET", ContourKind.Open, false);
    }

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
