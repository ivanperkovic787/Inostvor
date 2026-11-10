namespace Inostvor.Cad;

/// <summary>
/// Definicija bloka (BLOCK): ime, bazna točka i entiteti u koordinatama bloka (Id je 0, dodjeljuje se tek pri razbijanju).
/// Imena se uspoređuju bez obzira na velika/mala slova, kao u AutoCAD-u.
/// </summary>
public sealed record CadBlockDefinition(string Name, CadPoint BasePoint, IReadOnlyList<CadEntity> Entities, CadDrawingUnits Units = CadDrawingUnits.Unitless)
{
    /// <summary>Ime je dopušteno ako nije prazno i nema znakova koje AutoCAD zabranjuje (&lt; &gt; / \ " : ; ? * | , = `).</summary>
    public static bool IsValidName(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.IndexOfAny(['<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', ',', '=', '`']) < 0;

    /// <summary>Anonimni blokovi (npr. kote, šrafure u DXF-u) počinju znakom *; korisnik ih ne umeće.</summary>
    public bool IsAnonymous => Name.StartsWith('*');
}

/// <summary>
/// INSERT: umetnuta kopija bloka. Definicija je pohranjena u samom entitetu (crtež je samostalan, a razbijanje i prikaz ne traže
/// pretraživanje tablice). Transformacija točke bloka: <c>točka = Insertion + R(Rotation) · F? · (Scale · (p − BasePoint))</c>,
/// gdje je F zrcaljenje po osi Y bloka (<see cref="Mirrored"/>), kao negativno mjerilo u AutoCAD-u. Mjerilo je jednako po X i Y.
/// </summary>
public sealed record CadInsert(
    int Id,
    string Layer,
    CadBlockDefinition Definition,
    CadPoint Insertion,
    double Scale = 1.0,
    double RotationDegrees = 0.0,
    bool Mirrored = false) : CadEntity(Id, Layer)
{
    public override string TypeName => "INSERT";

    /// <summary>Ime umetnutog bloka.</summary>
    public string BlockName => Definition.Name;

    /// <summary>
    /// Entiteti bloka postavljeni na crtež (Id 0, na sloju kopije ostaje sloj entiteta iz bloka). Redoslijed: mjerilo, zrcaljenje,
    /// zakret, pomak — isti kao u formuli iznad. Entiteti čiji se tip ne može transformirati se izostavljaju.
    /// </summary>
    public IReadOnlyList<CadEntity> Explode() => ExplodeCache.GetValue(this, static insert => insert.BuildPartsProfiled());

    private List<CadEntity> BuildPartsProfiled()
    {
        var mark = CadBuildProfile.BeginInsert();
        try
        {
            return BuildParts();
        }
        finally
        {
            CadBuildProfile.EndInsert(mark);
        }
    }

    // Rezultat se pamti po instanci (zapis je nepromjenjiv): bez toga bi svaki pomak miša (snap, hover) iznova gradio i transformirao
    // cijeli blok, a tekstovi u njemu bi gubili svoj spremnik poteza i računali slova ispočetka.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadInsert, IReadOnlyList<CadEntity>> ExplodeCache = new();

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadInsert, System.Runtime.CompilerServices.StrongBox<CadBounds>> BoundsCache = new();

    private List<CadEntity> BuildParts()
    {
        var result = new List<CadEntity>(Definition.Entities.Count);
        var basePoint = Definition.BasePoint;
        var axisEnd = new CadPoint(basePoint.X + 1.0, basePoint.Y);
        var radians = RotationDegrees * Math.PI / 180.0;
        foreach (var source in Definition.Entities)
        {
            CadEntity? e = source with { Id = 0 };
            if (Math.Abs(Scale - 1.0) > 1e-12)
            {
                e = CadTransforms.Scale(e, basePoint, Scale);
            }

            if (e is not null && Mirrored)
            {
                e = CadTransforms.Mirror(e, basePoint, axisEnd); // zrcaljenje oko vodoravne osi kroz baznu točku (y → −y)
            }

            if (e is not null && Math.Abs(radians) > 1e-15)
            {
                e = CadTransforms.Rotate(e, basePoint, radians);
            }

            if (e is not null)
            {
                e = CadTransforms.Move(e, Insertion.X - basePoint.X, Insertion.Y - basePoint.Y);
            }

            if (e is not null)
            {
                result.Add(e);
            }
        }

        return result;
    }

    public override CadBounds Bounds => BoundsCache.GetValue(this, static insert => new System.Runtime.CompilerServices.StrongBox<CadBounds>(insert.ComputeBounds())).Value;

    private CadBounds ComputeBounds()
    {
        {
            var any = false;
            double minX = Insertion.X, minY = Insertion.Y, maxX = Insertion.X, maxY = Insertion.Y;
            foreach (var e in Explode())
            {
                var b = e.Bounds;
                if (!any)
                {
                    (minX, minY, maxX, maxY) = (b.MinX, b.MinY, b.MaxX, b.MaxY);
                    any = true;
                    continue;
                }

                minX = Math.Min(minX, b.MinX);
                minY = Math.Min(minY, b.MinY);
                maxX = Math.Max(maxX, b.MaxX);
                maxY = Math.Max(maxY, b.MaxY);
            }

            return new CadBounds(minX, minY, maxX, maxY);
        }
    }

    // Okviri dijelova (minX, minY, maxX, maxY) izgradjeni jednom po instanci. Samo za tipove ciji je Bounds zajamceno nadskup geometrije
    // (dužina, luk, kružnica, polilinija); ostali dobivaju beskonačan okvir pa se nikad ne preskaču. Rezultat ostaje identičan punom prolazu.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadInsert, double[]> PartBoxes = new();

    private static double[] BuildPartBoxes(CadInsert insert)
    {
        var parts = insert.Explode();
        var boxes = new double[parts.Count * 4];
        for (var i = 0; i < parts.Count; i++)
        {
            var o = i * 4;
            if (parts[i] is CadLine or CadArc or CadCircle or CadPolyline)
            {
                var b = parts[i].Bounds;
                (boxes[o], boxes[o + 1], boxes[o + 2], boxes[o + 3]) = (b.MinX, b.MinY, b.MaxX, b.MaxY);
            }
            else
            {
                (boxes[o], boxes[o + 1], boxes[o + 2], boxes[o + 3]) = (double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity);
            }
        }

        return boxes;
    }

    public override double DistanceTo(CadPoint point)
    {
        var best = double.PositiveInfinity;
        var parts = Explode();
        var boxes = PartBoxes.GetValue(this, static i => BuildPartBoxes(i));
        for (var i = 0; i < parts.Count; i++)
        {
            var o = i * 4;
            var dx = Math.Max(Math.Max(boxes[o] - point.X, point.X - boxes[o + 2]), 0.0);
            var dy = Math.Max(Math.Max(boxes[o + 1] - point.Y, point.Y - boxes[o + 3]), 0.0);
            if ((dx * dx) + (dy * dy) > best * best * (1.0 + 1e-9))
            {
                continue;
            }

            best = Math.Min(best, parts[i] is CadText text ? text.DistanceTo(point, best) : parts[i].DistanceTo(point));
        }

        return double.IsPositiveInfinity(best) ? Math.Sqrt(((point.X - Insertion.X) * (point.X - Insertion.X)) + ((point.Y - Insertion.Y) * (point.Y - Insertion.Y))) : best;
    }

    /// <summary>Mjerilo i zakret za mirrored: zrcaljenje oko osi pod kutom <paramref name="axisRadians"/> kroz <paramref name="axisPoint"/>.</summary>
    public CadInsert MirrorAbout(CadPoint axisPoint, double axisRadians)
    {
        // M = R(2φ)·F: novi zakret = 2φ − rot, zrcaljenje se obrće (F·R(θ) = R(−θ)·F).
        var cos = Math.Cos(2.0 * axisRadians);
        var sin = Math.Sin(2.0 * axisRadians);
        var dx = Insertion.X - axisPoint.X;
        var dy = Insertion.Y - axisPoint.Y;
        var mirroredInsertion = new CadPoint(
            axisPoint.X + (cos * dx) + (sin * dy),
            axisPoint.Y + (sin * dx) - (cos * dy));
        var rotation = ((2.0 * axisRadians * 180.0 / Math.PI) - RotationDegrees) % 360.0;
        if (rotation < 0)
        {
            rotation += 360.0;
        }

        return this with { Insertion = mirroredInsertion, RotationDegrees = rotation, Mirrored = !Mirrored };
    }
}
