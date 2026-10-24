using System.Globalization;

namespace Inostvor.Cad.Tests;

/// <summary>Ishod usporedbe dva CAD dokumenta: popis razlika i najveće geometrijsko odstupanje (mm).</summary>
internal sealed record CadComparison(IReadOnlyList<string> Differences, double MaxDeviationMm, int EntitiesCompared)
{
    public bool Equivalent => Differences.Count == 0;

    public string Describe() => Differences.Count == 0
        ? "jednaki"
        : string.Join(Environment.NewLine, Differences.Take(20));
}

/// <summary>
/// Samo za testove (izrez provjere vjernosti DXF zapisa): usporedba po SVOJSTVIMA tipa, ne po broju entiteta.
/// Entiteti se uspoređuju redom; Id se ignorira (dokument ga dodjeljuje). Ne mijenja nijedan dokument.
/// </summary>
internal sealed class CadDocumentComparer
{
    private readonly double _tol;
    private readonly List<string> _diffs = [];
    private double _max;

    private CadDocumentComparer(double tolerance) => _tol = tolerance;

    public static CadComparison Compare(CadDocument expected, CadDocument actual, double toleranceMm)
    {
        var c = new CadDocumentComparer(toleranceMm);
        c.CompareLayers(expected, actual);
        var n = 0;
        if (expected.Entities.Count != actual.Entities.Count)
        {
            c._diffs.Add($"broj entiteta: {expected.Entities.Count} != {actual.Entities.Count}");
        }
        else
        {
            for (var i = 0; i < expected.Entities.Count; i++)
            {
                c.CompareEntity(i, expected.Entities[i], actual.Entities[i]);
                n++;
            }
        }

        return new CadComparison(c._diffs.AsReadOnly(), c._max, n);
    }

    private static string F(double v) => v.ToString("G9", CultureInfo.InvariantCulture);

    private void Dev(string what, double deviation)
    {
        if (double.IsNaN(deviation) || deviation > _tol)
        {
            _diffs.Add($"{what}: odstupanje {F(deviation)} > {F(_tol)}");
        }

        if (!double.IsNaN(deviation) && deviation > _max)
        {
            _max = deviation;
        }
    }

    private void Pt(string what, CadPoint a, CadPoint b) => Dev(what, Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)));

    private void CompareLayers(CadDocument a, CadDocument b)
    {
        foreach (var la in a.Layers)
        {
            var lb = b.FindLayer(la.Name);
            if (lb is null)
            {
                _diffs.Add($"sloj '{la.Name}' nedostaje");
                continue;
            }

            if (la.ColorIndex != lb.ColorIndex || la.Visible != lb.Visible || la.Locked != lb.Locked || la.Frozen != lb.Frozen)
            {
                _diffs.Add($"sloj '{la.Name}': {la} != {lb}");
            }
        }

        foreach (var lb in b.Layers.Where(lb => a.FindLayer(lb.Name) is null))
        {
            _diffs.Add($"sloj '{lb.Name}' je nastao viška");
        }
    }

    private static CadPoint ArcPoint(CadArc a, double deg)
    {
        var r = deg * Math.PI / 180.0;
        return new CadPoint(a.Center.X + (a.Radius * Math.Cos(r)), a.Center.Y + (a.Radius * Math.Sin(r)));
    }

    private void CompareEntity(int i, CadEntity e, CadEntity g)
    {
        var tag = $"#{i} {e.TypeName}";
        if (e.GetType() != g.GetType())
        {
            _diffs.Add($"{tag}: tip {e.TypeName} != {g.TypeName}");
            return;
        }

        if (!string.Equals(e.Layer, g.Layer, StringComparison.OrdinalIgnoreCase))
        {
            _diffs.Add($"{tag}: sloj '{e.Layer}' != '{g.Layer}'");
        }

        switch (e)
        {
            case CadLine l:
                var l2 = (CadLine)g;
                Pt(tag + " početak", l.Start, l2.Start);
                Pt(tag + " kraj", l.End, l2.End);
                break;
            case CadCircle c:
                var c2 = (CadCircle)g;
                Pt(tag + " središte", c.Center, c2.Center);
                Dev(tag + " polumjer", Math.Abs(c.Radius - c2.Radius));
                break;
            case CadArc a:
                var a2 = (CadArc)g;
                Pt(tag + " središte", a.Center, a2.Center);
                Dev(tag + " polumjer", Math.Abs(a.Radius - a2.Radius));
                Pt(tag + " početna točka", ArcPoint(a, a.StartAngle), ArcPoint(a2, a2.StartAngle));
                Pt(tag + " završna točka", ArcPoint(a, a.EndAngle), ArcPoint(a2, a2.EndAngle));
                break;
            case CadPolyline p:
                var p2 = (CadPolyline)g;
                if (p.Closed != p2.Closed)
                {
                    _diffs.Add($"{tag}: zatvorenost {p.Closed} != {p2.Closed}");
                }

                if (p.Vertices.Count != p2.Vertices.Count)
                {
                    _diffs.Add($"{tag}: broj vrhova {p.Vertices.Count} != {p2.Vertices.Count}");
                    break;
                }

                for (var k = 0; k < p.Vertices.Count; k++)
                {
                    Pt($"{tag} vrh {k}", new CadPoint(p.Vertices[k].X, p.Vertices[k].Y), new CadPoint(p2.Vertices[k].X, p2.Vertices[k].Y));
                    Dev($"{tag} bulge {k}", Math.Abs(p.Vertices[k].Bulge - p2.Vertices[k].Bulge));
                }

                break;
            case CadEllipse el:
                CompareEllipse(tag, el, (CadEllipse)g);
                break;
            default:
                _diffs.Add($"{tag}: tip nije obuhvaćen usporedbom");
                break;
        }
    }

    private void CompareEllipse(string tag, CadEllipse a, CadEllipse b)
    {
        Pt(tag + " središte", a.Center, b.Center);
        Dev(tag + " velika poluos", Math.Abs(a.MajorRadius - b.MajorRadius));
        Dev(tag + " mala poluos", Math.Abs(a.MinorRadius - b.MinorRadius));
        if (a.IsFull != b.IsFull)
        {
            _diffs.Add($"{tag}: puna elipsa {a.IsFull} != {b.IsFull}");
            return;
        }

        if (a.IsFull)
        {
            // Puna elipsa: os može biti zakrenuta za 180° a oblik je isti -> razlika kuta mod 180°, izražena u mm na velikoj poluosi.
            var d = Math.Abs(a.RotationDegrees - b.RotationDegrees) % 180.0;
            d = Math.Min(d, 180.0 - d);
            Dev(tag + " zakret osi", a.MajorRadius * d * Math.PI / 180.0);
            return;
        }

        Dev(tag + " raspon", Math.Abs(a.SweepRadians - b.SweepRadians) * a.MajorRadius);
        foreach (var f in new[] { 0.0, 0.5, 1.0 })
        {
            Pt($"{tag} točka luka {F(f)}", a.PointAt(a.StartParameter + (a.SweepRadians * f)), b.PointAt(b.StartParameter + (b.SweepRadians * f)));
        }
    }
}
