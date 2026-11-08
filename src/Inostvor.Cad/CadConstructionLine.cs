namespace Inostvor.Cad;

/// <summary>
/// Konstrukcijska (pomoćna) linija: XLINE (beskonačna u oba smjera kroz <see cref="Origin"/>) ili RAY (polupravac od <see cref="Origin"/>).
/// <see cref="Direction"/> je jedinični vektor. Samo pomoćna geometrija: hvata se snapom i može se odabrati, ali ne ulazi u okvir crteža.
/// </summary>
public sealed record CadConstructionLine(int Id, string Layer, CadPoint Origin, CadPoint Direction, bool IsRay) : CadEntity(Id, Layer)
{
    /// <summary>Doseg (jedinice crteža) kojim se beskonačna linija nadomješta konačnom dužinom pri snapu.</summary>
    public const double SnapReach = 1e6;

    public override string TypeName => IsRay ? "RAY" : "XLINE";

    /// <summary>Jedinični smjer; degeneriran smjer (nula) postaje vodoravan.</summary>
    public CadPoint Unit
    {
        get
        {
            var length = Math.Sqrt((Direction.X * Direction.X) + (Direction.Y * Direction.Y));
            return length > 1e-12 ? new CadPoint(Direction.X / length, Direction.Y / length) : new CadPoint(1, 0);
        }
    }

    /// <summary>Kut smjera u stupnjevima (0–360).</summary>
    public double AngleDegrees
    {
        get
        {
            var a = Math.Atan2(Unit.Y, Unit.X) * 180.0 / Math.PI;
            return a < 0 ? a + 360.0 : a;
        }
    }

    /// <summary>Nova linija kroz <paramref name="origin"/> i <paramref name="through"/> (smjer od prve prema drugoj točki); <c>null</c> ako se točke poklapaju.</summary>
    public static CadConstructionLine? Through(string layer, CadPoint origin, CadPoint through, bool isRay)
    {
        var dx = through.X - origin.X;
        var dy = through.Y - origin.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        return length > 1e-12 ? new CadConstructionLine(0, layer, origin, new CadPoint(dx / length, dy / length), isRay) : null;
    }

    /// <summary>Nova linija kroz <paramref name="origin"/> pod kutom <paramref name="degrees"/> od osi X.</summary>
    public static CadConstructionLine AtAngle(string layer, CadPoint origin, double degrees, bool isRay)
    {
        var r = degrees * Math.PI / 180.0;
        return new CadConstructionLine(0, layer, origin, new CadPoint(Math.Cos(r), Math.Sin(r)), isRay);
    }

    /// <summary>Konačna dužina koja nadomješta liniju: za RAY od ishodišta, za XLINE oko ishodišta, svaka strana duga <paramref name="reach"/>.</summary>
    public (CadPoint A, CadPoint B) Extent(double reach)
    {
        var u = Unit;
        var a = IsRay ? Origin : new CadPoint(Origin.X - (u.X * reach), Origin.Y - (u.Y * reach));
        var b = new CadPoint(Origin.X + (u.X * reach), Origin.Y + (u.Y * reach));
        return (a, b);
    }

    /// <summary>Okvir je sama ishodišna točka: beskonačna linija ne smije raširiti okvir crteža (zumiranje, okvir odabira).</summary>
    public override CadBounds Bounds => new(Origin.X, Origin.Y, Origin.X, Origin.Y);

    public override double DistanceTo(CadPoint point)
    {
        var u = Unit;
        var rx = point.X - Origin.X;
        var ry = point.Y - Origin.Y;
        var along = (rx * u.X) + (ry * u.Y);
        if (IsRay && along < 0)
        {
            return Math.Sqrt((rx * rx) + (ry * ry));
        }

        return Math.Abs((rx * u.Y) - (ry * u.X));
    }
}
