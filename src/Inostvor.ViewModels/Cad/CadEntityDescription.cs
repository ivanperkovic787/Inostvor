using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// E2: tekstualni opis koordinata pokazivača i svojstava odabranog entiteta. Čista funkcija nad modelom — ne mijenja dokument, ne računa
/// ništa osim duljine dužine. Sve mjere su u JEDINICAMA CRTEŽA (bez pretvorbe); kutovi su u stupnjevima. Prikaz je zaokružen na tri
/// decimale (bez nepotrebnih nula) i služi samo za informaciju, ne kao zamjena za precizno mjerenje.
/// </summary>
internal static class CadEntityDescription
{
    /// <summary>Koordinate pokazivača, npr. <c>X 12.5  Y 7.25 cm</c>.</summary>
    internal static string Cursor(double x, double y, string unit, CadUnitSettings? units = null)
        => units is null
            ? string.Create(CultureInfo.InvariantCulture, $"X {Num(x)}  Y {Num(y)} {unit}")
            : string.Create(CultureInfo.InvariantCulture, $"X {units.FormatLength(x)}  Y {units.FormatLength(y)} {unit}");

    /// <summary>
    /// Svojstva jednog entiteta. LINE, CIRCLE i ARC imaju svojstva; ostali tipovi (polilinija, elipsa, spline) zasad daju prazan tekst
    /// (tip, id i sloj već prikazuje <see cref="CadViewerViewModel.SelectionText"/>).
    /// </summary>
    /// <summary>Naslov odabranog objekta na vrhu Svojstava: hrvatski naziv i AutoCAD naziv u zagradi (npr. „Kutna kota (Angular Dimension)”).</summary>
    internal static string Title(CadEntity entity) => entity switch
    {
        CadDimension d => d.Kind switch
        {
            CadDimKind.Linear => "Linearna kota (Linear Dimension)",
            CadDimKind.Aligned => "Poravnata kota (Aligned Dimension)",
            CadDimKind.Radius => "Kota polumjera (Radius Dimension)",
            CadDimKind.Diameter => "Kota promjera (Diameter Dimension)",
            CadDimKind.Angular => "Kutna kota (Angular Dimension)",
            CadDimKind.Ordinate => "Ordinatna kota (Ordinate Dimension)",
            CadDimKind.Arc => "Kota duljine luka (Arc Length Dimension)",
            _ => "Kota (Dimension)",
        },
        CadLine => "Linija (Line)",
        CadCircle => "Kružnica (Circle)",
        CadPointMark => "Točka (Point)",
        CadArc => "Luk (Arc)",
        CadPolyline => "Polilinija (Polyline)",
        CadEllipse => "Elipsa (Ellipse)",
        CadSpline => "Spline (Spline)",
        CadVectorTextObject => "Vector Text (Vector Text)",
        CadText { IsMulti: true } => "Višeredni tekst (MText)",
        CadText => "Tekst (Text)",
        CadConstructionLine { IsRay: true } => "Polupravac (Ray)",
        CadConstructionLine => "Konstrukcijska linija (Xline)",
        CadInsert => "Blok (Insert)",
        _ => entity.TypeName,
    };

    internal static string Describe(CadEntity entity, string unit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity switch
        {
            CadLine l => string.Create(
                CultureInfo.InvariantCulture,
                $"od ({Num(l.Start.X)}, {Num(l.Start.Y)}) do ({Num(l.End.X)}, {Num(l.End.Y)}) · duljina {Num(Length(l))} {unit}"),
            CadPointMark pm => string.Create(
                CultureInfo.InvariantCulture,
                $"položaj ({Num(pm.Position.X)}, {Num(pm.Position.Y)})"),
            CadCircle c => string.Create(
                CultureInfo.InvariantCulture,
                $"središte ({Num(c.Center.X)}, {Num(c.Center.Y)}) · polumjer {Num(c.Radius)} {unit}"),
            CadArc a => DescribeArc(a, unit),
            CadText t => string.Create(
                CultureInfo.InvariantCulture,
                $"„{t.Content.ReplaceLineEndings(" / ")}” · font {t.Family} · visina {Num(t.Height)} {unit} · kut {Num(t.RotationDegrees)}°"),
            CadInsert ins => string.Create(
                CultureInfo.InvariantCulture,
                $"blok „{ins.BlockName}” · umetanje ({Num(ins.Insertion.X)}, {Num(ins.Insertion.Y)}) · mjerilo {Num(ins.Scale)}{(ins.Mirrored ? " (zrcaljeno)" : string.Empty)} · kut {Num(ins.RotationDegrees)}°"),
            CadConstructionLine g => string.Create(
                CultureInfo.InvariantCulture,
                $"{(g.IsRay ? "polupravac od" : "kroz")} ({Num(g.Origin.X)}, {Num(g.Origin.Y)}) · kut {Num(g.AngleDegrees)}°"),
            CadDimension d => string.Create(
                CultureInfo.InvariantCulture,
                $"{d.Kind} · izmjera {Num(d.Measurement)}{(d.Kind == CadDimKind.Angular ? "°" : " " + unit)} · stil {d.StyleName}"),
            CadVectorTextObject vt => string.Create(
                CultureInfo.InvariantCulture,
                $"„{vt.Spec.Text.ReplaceLineEndings(" / ")}” · font {vt.Spec.Family} · visina {Num(vt.Spec.Height)} {unit} · {vt.Contours.Count} kontura"),
            CadBlock b => string.Create(
                CultureInfo.InvariantCulture,
                $"{(b.Kind == CadBlockKind.Text ? "tekst kote" : b.Kind == CadBlockKind.Hatch ? "šrafura" : "strelica kote")} · {b.Strokes.Count} poteza"),
            _ => string.Empty,
        };
    }

    private static string DescribeArc(CadArc a, string unit)
    {
        var sweepDegrees = a.SweepRadians * 180.0 / Math.PI;
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"središte ({Num(a.Center.X)}, {Num(a.Center.Y)}) · polumjer {Num(a.Radius)} {unit} · kut {Num(a.StartAngle)}° → {Num(a.EndAngle)}° · raspon {Num(sweepDegrees)}°");

        // Model (i crtanje, odabir, gabarit) jednake početne i završne kutove tretira kao puni krug (SweepRadians); uvoz u Job isto, uz
        // upozorenje. To je dogovor, ne podatak iz datoteke — zato se uvijek naznači, a 360° se NE pretpostavlja za svaki luk.
        return IsEqualAngles(a) ? text + " (jednaki kutovi: tretira se kao puni krug)" : text;
    }

    /// <summary>Početni i završni kut se podudaraju (na cijeli okretaj) — jedini slučaj u kojem raspon od 360° NIJE izravno iz kutova.</summary>
    internal static bool IsEqualAngles(CadArc a) => (a.EndAngle - a.StartAngle) % 360.0 == 0.0;

    private static double Length(CadLine l)
    {
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Tri decimale, bez nepotrebnih nula; negativna nula se prikazuje kao 0.</summary>
    internal static string Num(double value)
    {
        var s = value.ToString("0.###", CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }
}
