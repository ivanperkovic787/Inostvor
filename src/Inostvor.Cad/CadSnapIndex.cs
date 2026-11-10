using System.Runtime.CompilerServices;

namespace Inostvor.Cad;

/// <summary>
/// Predfilter za <see cref="CadSnap.Find"/>: po entitetu pamti okvir svih tocaka koje entitet moze ponuditi (okvir geometrije + sredista lukova,
/// kruznica, elipsi, zatvorenih likova + umetnute tocke teksta/bloka), pa pri pomaku misa prolaz kroz desetke tisuca entiteta svodi na jednostavnu
/// usporedbu brojeva. Ne mijenja rezultat: entitet se preskace samo kad bi stari kod za njega svejedno ostao bez ponude. Entiteti bez pouzdanog
/// okvira (XLINE/RAY, tocka s promjenjivim stilom, nepoznati tipovi) su UVIJEK kandidati. Predmemorija je vezana uz dokument i po entitetu se
/// osvjezava usporedbom referenci (entiteti su nepromjenjivi), pa ne ovisi o brojacu revizije.
/// </summary>
internal sealed class CadSnapIndex
{
    private static readonly ConditionalWeakTable<CadDocument, CadSnapIndex> Cache = new();

    [ThreadStatic]
    private static List<CadEntity>? _scratch;

    private CadEntity?[] _entities = [];
    private double[] _minX = [];
    private double[] _minY = [];
    private double[] _maxX = [];
    private double[] _maxY = [];
    private bool[] _always = [];

    public static CadSnapIndex For(CadDocument document)
    {
        var index = Cache.GetValue(document, static _ => new CadSnapIndex());
        index.Sync(document.Entities);
        return index;
    }

    /// <summary>Entiteti koji mogu ponuditi tocku unutar <paramref name="reach"/> od pokazivaca, u ORIGINALNOM redoslijedu. Lista se ponovno koristi pri sljedecem pozivu.</summary>
    public List<CadEntity> Candidates(CadPoint cursor, double reach)
    {
        var list = _scratch ??= new List<CadEntity>(256);
        list.Clear();
        var r = reach + (Math.Max(1.0, reach) * 1e-6); // sitna rezerva za numericke razlike okvira i uzorkovane geometrije
        var r2 = r * r;
        var cx = cursor.X;
        var cy = cursor.Y;
        for (var i = 0; i < _entities.Length; i++)
        {
            if (!_always[i])
            {
                var dx = Math.Max(Math.Max(_minX[i] - cx, cx - _maxX[i]), 0.0);
                var dy = Math.Max(Math.Max(_minY[i] - cy, cy - _maxY[i]), 0.0);
                if ((dx * dx) + (dy * dy) > r2)
                {
                    continue;
                }
            }

            list.Add(_entities[i]!);
        }

        return list;
    }

    private void Sync(IReadOnlyList<CadEntity> entities)
    {
        var n = entities.Count;
        if (n != _entities.Length)
        {
            _entities = new CadEntity?[n];
            _minX = new double[n];
            _minY = new double[n];
            _maxX = new double[n];
            _maxY = new double[n];
            _always = new bool[n];
        }

        for (var i = 0; i < n; i++)
        {
            var e = entities[i];
            if (!ReferenceEquals(_entities[i], e))
            {
                _entities[i] = e;
                Compute(i, e);
            }
        }
    }

    private void Compute(int i, CadEntity e)
    {
        _always[i] = true;
        if (e is not (CadLine or CadArc or CadCircle or CadPolyline or CadEllipse or CadSpline or CadText or CadInsert or CadBlock
            or CadVectorTextObject or CadDimension))
        {
            return; // nepoznat ili neogranicen tip (XLINE/RAY, tocka): uvijek kandidat
        }

        var b = e.Bounds;
        double minX = b.MinX, minY = b.MinY, maxX = b.MaxX, maxY = b.MaxY;

        void Include(double x, double y)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        switch (e)
        {
            case CadText text:
                Include(text.Insertion.X, text.Insertion.Y);
                break;
            case CadInsert insert:
                Include(insert.Insertion.X, insert.Insertion.Y);
                break;
            case CadCircle circle:
                Include(circle.Center.X, circle.Center.Y);
                break;
            case CadArc arc:
                Include(arc.Center.X, arc.Center.Y);
                break;
            case CadEllipse ellipse:
                Include(ellipse.Center.X, ellipse.Center.Y);
                break;
            case CadPolyline polyline:
                foreach (var prim in CadSnap.PrimsOfUncached(polyline))
                {
                    if (prim.IsArc)
                    {
                        Include(prim.Cx, prim.Cy);
                    }
                }

                break;
        }

        if (CadSnap.GeometricCenterOf(e) is { } center)
        {
            Include(center.X, center.Y);
        }

        if (double.IsNaN(minX) || double.IsNaN(minY) || double.IsNaN(maxX) || double.IsNaN(maxY))
        {
            return; // nepouzdan okvir: uvijek kandidat
        }

        _minX[i] = minX;
        _minY[i] = minY;
        _maxX[i] = maxX;
        _maxY[i] = maxY;
        _always[i] = false;
    }
}
