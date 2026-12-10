using System.Globalization;
using Inostvor.Cad;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// DXF otvorenog lima: (1) lim izvornih dimenzija s izrezima pozicija i vodovima proboja, (2) ostatak iza reza ostatka
/// (najmanji pravokutnik koji obuhvaća cijeli ostatak, i kad je rez stepeničast).
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>Sloj obruba lima.</summary>
    internal const string SheetOutlineLayer = "LIM";

    /// <summary>Sloj izreza (konture postavljenih pozicija).</summary>
    internal const string SheetCutoutLayer = "REZ";

    /// <summary>Sloj vodova proboja (lead-in/out).</summary>
    internal const string SheetLeadLayer = "LEAD";

    /// <summary>Lim se može izvesti tek kad su na njemu postavljene pozicije (prazan lim: gumb zasivljen).</summary>
    public bool CanSaveSheetDrawing => OpenSheetBounds is not null && OpenSheetPlacements.Count > 0;

    /// <summary>Ostatak se može izvesti kad otvoreni lim ima korisni ostatak.</summary>
    public bool CanSaveRemnantDrawing => CanSaveSheetDrawing && OpenSheetRemnantPlan().Bounds is not null;

    /// <summary>Lim izvornih dimenzija s izrezima i vodovima; naziv <c>ostatak_ŠxVxdebljina_x%korisnost</c> (bez ekstenzije).</summary>
    public (string Name, CadDocument Document)? BuildSheetDrawing()
    {
        if (!CanSaveSheetDrawing || OpenSheetBounds is not { } sheet || OpenSheetGroupKey is not { } key)
        {
            return null;
        }

        var document = new CadDocument();
        document.AddLayer(new CadLayer(SheetOutlineLayer, 7));
        document.AddLayer(new CadLayer(SheetCutoutLayer, 1));
        document.AddLayer(new CadLayer(SheetLeadLayer, 4));

        document.Add(new CadPolyline(
            0,
            SheetOutlineLayer,
            [
                new CadVertex(sheet.MinX, sheet.MinY, 0),
                new CadVertex(sheet.MaxX, sheet.MinY, 0),
                new CadVertex(sheet.MaxX, sheet.MaxY, 0),
                new CadVertex(sheet.MinX, sheet.MaxY, 0),
            ],
            Closed: true));

        foreach (var placed in OpenSheetPlacements.OrderBy(p => p.CutOrder))
        {
            var transform = new PlacementTransform(placed.Placement);
            var contours = placed.Item.PreviewScene.Contours.Select(transform.Apply).ToList();
            MainViewModel.AddContours(document, contours, SheetCutoutLayer);
        }

        if (SheetToolpath is { } program)
        {
            foreach (var move in program.Sequences.SelectMany(s => s.Moves).Where(m => m.Kind is MoveKind.LeadIn or MoveKind.LeadOut))
            {
                MainViewModel.AddSegment(document, move.Geometry, SheetLeadLayer);
            }
        }

        var area = sheet.Width * sheet.Height;
        // Postotak koji se još može iskoristiti (slobodno), ne iskorišteni.
        // Ako je i ovaj lim sam ostatak: već neiskoristivo (izvan stepeničastog obrisa i stare rupe) se ne računa kao slobodno.
        var neiskoristivo = 0.0;
        if (OpenSheetStock is { IsRemnant: true } ostatak)
        {
            if (ostatak.Outline.Count >= 6)
            {
                neiskoristivo += Math.Max(0.0, area - RemnantObstacles.Area(ostatak.Outline));
            }

            neiskoristivo += ostatak.Cutouts.Sum(RemnantObstacles.Area);
        }

        var utilization = area > 0.0
            ? Math.Round(Math.Max(0.0, 100.0 - ((OpenSheetMetalAreaMm2 + neiskoristivo) / area * 100.0)))
            : 0.0;
        var name = string.Create(
            CultureInfo.InvariantCulture,
            $"ostatak_{Math.Round(sheet.Width)}x{Math.Round(sheet.Height)}x{key.ThicknessMm:0.##}_{utilization:0}%");
        return (name, document);
    }

    /// <summary>
    /// Stvarni obris ostatka (i stepeničastog) kao poligon u koordinatama lima: jedna linija reza od ruba do ruba + rubovi lima
    /// do gornjeg desnog kuta (ostatak ga uvijek sadrži). <c>null</c> kad linija nije od ruba do ruba ili ih je više (tada pravokutnik).
    /// </summary>
    internal static List<Inostvor.Kernel.Primitives.Point2>? RemnantPolygon(
        IReadOnlyList<IReadOnlyList<Inostvor.Kernel.Primitives.Point2>> lines, double width, double height)
    {
        if (lines.Count != 1 || lines[0].Count < 2)
        {
            return null;
        }

        const double Tol = 1e-6;
        var perimeter = 2.0 * (width + height);

        // Položaj na obodu lima, suprotno od kazaljke od (0,0); NaN kad točka nije na rubu.
        double Param(Inostvor.Kernel.Primitives.Point2 p)
        {
            if (Math.Abs(p.Y) <= Tol) { return Math.Clamp(p.X, 0, width); }
            if (Math.Abs(p.X - width) <= Tol) { return width + Math.Clamp(p.Y, 0, height); }
            if (Math.Abs(p.Y - height) <= Tol) { return width + height + (width - Math.Clamp(p.X, 0, width)); }
            if (Math.Abs(p.X) <= Tol) { return (2.0 * width) + height + (height - Math.Clamp(p.Y, 0, height)); }
            return double.NaN;
        }

        var line = lines[0].ToList();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var start = Param(line[0]);
            var end = Param(line[^1]);
            if (double.IsNaN(start) || double.IsNaN(end))
            {
                return null;
            }

            // Hod po obodu od kraja linije do njezina početka (CCW) mora proći kroz gornji desni kut (W,H).
            var corner = width + height;
            double Ahead(double from, double to) => ((to - from) % perimeter + perimeter) % perimeter;
            if (Ahead(end, corner) < Ahead(end, start))
            {
                var polygon = new List<Inostvor.Kernel.Primitives.Point2>(line);
                (double T, Inostvor.Kernel.Primitives.Point2 P)[] corners =
                [
                    (0.0, new(0, 0)), (width, new(width, 0)), (corner, new(width, height)), (corner + width, new(0, height)),
                ];
                foreach (var (t, point) in corners.OrderBy(c => Ahead(end, c.T)))
                {
                    var d = Ahead(end, t);
                    if (d > Tol && d < Ahead(end, start) - Tol)
                    {
                        polygon.Add(point);
                    }
                }

                return polygon;
            }

            line.Reverse();
        }

        return null;
    }

    /// <summary>Ostatak iza reza: pravokutnik max širine × max visine; naziv <c>ostatak_ŠxVxdebljina</c> (bez ekstenzije).</summary>
    public (string Name, CadDocument Document)? BuildRemnantDrawing()
    {
        if (!CanSaveSheetDrawing || OpenSheetGroupKey is not { } key || OpenSheetBounds is not { } sheetBox
            || OpenSheetRemnantPlan().Bounds is not { } box)
        {
            return null;
        }

        var sheetWidth = sheetBox.Width;
        var sheetHeight = sheetBox.Height;
        var document = new CadDocument();
        document.AddLayer(new CadLayer(SheetOutlineLayer, 7));
        var polygon = RemnantPolygon(OpenSheetRemnantPlan().CutLines, sheetWidth, sheetHeight);
        List<CadVertex> outline = polygon is null
            ? [new(0, 0, 0), new(box.Width, 0, 0), new(box.Width, box.Height, 0), new(0, box.Height, 0)]
            : [.. polygon.Select(p => new CadVertex(p.X - box.MinX, p.Y - box.MinY, 0))];
        document.Add(new CadPolyline(0, SheetOutlineLayer, outline, Closed: true));

        var name = string.Create(
            CultureInfo.InvariantCulture,
            $"ostatak_{Math.Round(box.Width)}x{Math.Round(box.Height)}x{key.ThicknessMm:0.##}");
        return (name, document);
    }
}
