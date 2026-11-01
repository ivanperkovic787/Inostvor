using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Preslikavanje kota i stilova kota CAD ↔ netDxf (DIMENSION + DIMSTYLE). Piše se prava kota (definicijske točke, stil, tekst), a
/// netDxf izgradi anonimni blok s crtežom; čita se samo definicija (blok se ignorira), pa se kota može uređivati kao i prije spremanja.
/// Kut s dvije dužine i duljina luka nisu modelirani i čitač ih evidentira kao nepodržane.
/// </summary>
internal static class CadDimDxf
{
    private const double Tol = 1e-9;

    // ---- Stilovi ----

    internal static DimensionStyle ToNet(CadDimStyle s)
    {
        var d = new DimensionStyle(s.Name)
        {
            TextHeight = s.TextHeight,
            ArrowSize = s.ArrowSize,
            ExtLineOffset = s.ExtensionOffset,
            ExtLineExtend = s.ExtensionExtend,
            DimLineExtend = s.DimLineExtend,
            DimBaselineSpacing = s.BaselineSpacing,
            TextOffset = s.TextGap,
            CenterMarkSize = s.CenterMarkSize,
            LengthPrecision = (short)s.Decimals,
            AngularPrecision = (short)s.AngularDecimals,
            DimScaleLinear = s.LinearScale,
            DimScaleOverall = s.OverallScale,
            DimPrefix = s.Prefix ?? string.Empty,
            DimSuffix = s.Suffix ?? string.Empty,
            DecimalSeparator = s.DecimalSeparator,
            SuppressLinearTrailingZeros = s.SuppressTrailingZeros,
            TextVerticalPlacement = s.TextAbove ? DimensionStyleTextVerticalPlacement.Above : DimensionStyleTextVerticalPlacement.Centered,
            TextInsideAlign = s.TextAligned,
            TextOutsideAlign = s.TextAligned,
            ExtLine1Off = s.SuppressExtension1,
            ExtLine2Off = s.SuppressExtension2,
            DimLine1Off = s.SuppressDimLine1,
            DimLine2Off = s.SuppressDimLine2,
        };
        var arrow = ArrowBlock(s.Arrow);
        d.DimArrow1 = arrow;
        d.DimArrow2 = arrow;
        return d;
    }

    internal static CadDimStyle FromNet(DimensionStyle d)
    {
        var defaults = CadDimStyle.Default;
        var s = defaults with
        {
            Name = d.Name,
            TextHeight = Positive(d.TextHeight, defaults.TextHeight),
            ArrowSize = Positive(d.ArrowSize, defaults.ArrowSize),
            ExtensionOffset = d.ExtLineOffset,
            ExtensionExtend = d.ExtLineExtend,
            DimLineExtend = d.DimLineExtend,
            BaselineSpacing = Positive(d.DimBaselineSpacing, defaults.BaselineSpacing),
            TextGap = d.TextOffset,
            CenterMarkSize = d.CenterMarkSize,
            Decimals = Math.Clamp((int)d.LengthPrecision, 0, 8),
            AngularDecimals = Math.Clamp((int)d.AngularPrecision, 0, 8),
            LinearScale = Positive(d.DimScaleLinear, 1.0),
            OverallScale = Positive(d.DimScaleOverall, 1.0),
            Prefix = d.DimPrefix ?? string.Empty,
            Suffix = d.DimSuffix ?? string.Empty,
            DecimalSeparator = d.DecimalSeparator == '\0' ? '.' : d.DecimalSeparator,
            SuppressTrailingZeros = d.SuppressLinearTrailingZeros,
            TextAbove = d.TextVerticalPlacement != DimensionStyleTextVerticalPlacement.Centered,
            TextAligned = d.TextInsideAlign,
            SuppressExtension1 = d.ExtLine1Off,
            SuppressExtension2 = d.ExtLine2Off,
            SuppressDimLine1 = d.DimLine1Off,
            SuppressDimLine2 = d.DimLine2Off,
            Arrow = ArrowOf(d.DimArrow1),
        };
        return s;
    }

    private static double Positive(double value, double fallback) => value > Tol ? value : fallback;

    private static netDxf.Blocks.Block ArrowBlock(CadDimArrow arrow) => arrow switch
    {
        CadDimArrow.ClosedBlank => DimensionArrowhead.ClosedBlank,
        CadDimArrow.Open => DimensionArrowhead.Open,
        CadDimArrow.Oblique => DimensionArrowhead.Oblique,
        CadDimArrow.None => DimensionArrowhead.None,
        _ => DimensionArrowhead.Closed,
    };

    private static CadDimArrow ArrowOf(netDxf.Blocks.Block? block)
    {
        var name = block?.Name;
        if (string.IsNullOrEmpty(name) || Same(name, DimensionArrowhead.Closed.Name))
        {
            return CadDimArrow.ClosedFilled;
        }

        if (Same(name, DimensionArrowhead.ClosedBlank.Name))
        {
            return CadDimArrow.ClosedBlank;
        }

        if (Same(name, DimensionArrowhead.Open.Name))
        {
            return CadDimArrow.Open;
        }

        if (Same(name, DimensionArrowhead.Oblique.Name))
        {
            return CadDimArrow.Oblique;
        }

        return Same(name, DimensionArrowhead.None.Name) ? CadDimArrow.None : CadDimArrow.ClosedFilled;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- Pisanje ----

    internal static Dimension ToNet(CadDimension d, DimensionStyle style)
    {
        Dimension result;
        switch (d.Kind)
        {
            case CadDimKind.Linear:
            {
                var dim = new LinearDimension(V(d.P1), V(d.P2), 1.0, d.Rotation, style);
                dim.SetDimensionLinePosition(V(d.P3));
                result = dim;
                break;
            }

            case CadDimKind.Aligned:
            {
                var dim = new AlignedDimension(V(d.P1), V(d.P2), 1.0, style);
                dim.SetDimensionLinePosition(V(d.P3));
                result = dim;
                break;
            }

            case CadDimKind.Radius:
                result = new RadialDimension(V(d.P1), V(d.P2), style);
                break;
            case CadDimKind.Diameter:
                result = new DiametricDimension(V(d.P1), V(d.P2), style);
                break;
            case CadDimKind.Angular:
            {
                // netDxf mjeri kut od početnog do završnog kraka SUPROTNO od kazaljke; kotni luk kroz P4 odlučuje koji je smjer.
                var a2 = Angle(d.P1, d.P2);
                var a3 = Angle(d.P1, d.P3);
                var a4 = Angle(d.P1, d.P4);
                var ccw23 = Ccw(a2, a3);
                var inside = Ccw(a2, a4) <= ccw23 + Tol;
                var (start, end) = inside ? (d.P2, d.P3) : (d.P3, d.P2);
                var dim = new Angular3PointDimension(V(d.P1), V(start), V(end), 1.0, style);
                dim.SetDimensionLinePosition(V(d.P4));
                result = dim;
                break;
            }

            case CadDimKind.Arc:
            {
                // DXF zapis nema kotu duljine luka: sprema se kao kutna kota s tekstom duljine luka (pri učitavanju je obična kutna kota).
                var dim = new Angular3PointDimension(V(d.P1), V(d.P2), V(d.P3), 1.0, style);
                dim.SetDimensionLinePosition(V(d.P4));
                result = dim;
                break;
            }

            case CadDimKind.Ordinate:
            {
                var axis = d.OrdinateX ? OrdinateDimensionAxis.X : OrdinateDimensionAxis.Y;
                result = new OrdinateDimension(V(d.P3), V(d.P1), V(d.P2), axis, style);
                break;
            }

            default:
                throw new NotSupportedException("Nepoznata vrsta kote: " + d.Kind);
        }

        if (!string.IsNullOrEmpty(d.TextOverride))
        {
            result.UserText = d.TextOverride;
        }
        else if (d.Kind == CadDimKind.Arc)
        {
            result.UserText = d.DisplayText;
        }

        if (d.TextPosition is { } t)
        {
            result.TextReferencePoint = V(t);
            result.TextPositionManuallySet = true;
        }

        return result;
    }

    private static Vector2 V(CadPoint p) => new(p.X, p.Y);

    private static double Angle(CadPoint from, CadPoint to) => Math.Atan2(to.Y - from.Y, to.X - from.X);

    /// <summary>Kut od <paramref name="from"/> do <paramref name="to"/> suprotno od kazaljke, u [0, 2π).</summary>
    private static double Ccw(double from, double to)
    {
        var d = (to - from) % (2 * Math.PI);
        return d < 0 ? d + (2 * Math.PI) : d;
    }

    // ---- Čitanje ----

    /// <summary>Kota iz netDxf-a ili <c>false</c> s razlogom (nepodržana vrsta, ne-planarna kota).</summary>
    internal static bool TryRead(Dimension d, string layer, Func<DimensionStyle, CadDimStyle> style, IReadOnlyDictionary<string, double> rotated, out CadEntity? model, out string? reason)
    {
        model = null;
        reason = null;
        if (Math.Abs(d.Normal.X) > Tol || Math.Abs(d.Normal.Y) > Tol || d.Normal.Z < 1 - Tol || Math.Abs(d.Elevation) > Tol)
        {
            reason = "DIMENSION nije u ravnini XY (normala/elevacija) — CAD je 2D";
            return false;
        }

        var cs = style(d.Style);
        CadDimension? dim = null;
        switch (d)
        {
            case LinearDimension lin:
                dim = new CadDimension(0, layer, CadDimKind.Linear, cs, P(lin.FirstReferencePoint), P(lin.SecondReferencePoint), P(lin.DimLinePosition), default)
                {
                    Rotation = lin.Rotation,
                };
                break;
            case AlignedDimension ali when ali.Handle is not null && rotated.TryGetValue(ali.Handle, out var angle):
                // netDxf zakrenutu (linearnu) kotu učitava kao poravnanu; vrsta i kut dolaze iz sirovog zapisa (AcDbRotatedDimension, kod 50).
                dim = new CadDimension(0, layer, CadDimKind.Linear, cs, P(ali.FirstReferencePoint), P(ali.SecondReferencePoint), P(ali.DimLinePosition), default)
                {
                    Rotation = angle,
                };
                break;
            case AlignedDimension ali:
                dim = new CadDimension(0, layer, CadDimKind.Aligned, cs, P(ali.FirstReferencePoint), P(ali.SecondReferencePoint), P(ali.DimLinePosition), default);
                break;
            case RadialDimension rad:
                dim = new CadDimension(0, layer, CadDimKind.Radius, cs, P(rad.CenterPoint), P(rad.ReferencePoint), default, default);
                break;
            case DiametricDimension dia:
                dim = new CadDimension(0, layer, CadDimKind.Diameter, cs, P(dia.CenterPoint), P(dia.ReferencePoint), default, default);
                break;
            case Angular3PointDimension ang:
                dim = new CadDimension(0, layer, CadDimKind.Angular, cs, P(ang.CenterPoint), P(ang.StartPoint), P(ang.EndPoint), P(ang.ArcDefinitionPoint));
                break;
            case OrdinateDimension ord:
                dim = new CadDimension(0, layer, CadDimKind.Ordinate, cs, P(ord.FeaturePoint), P(ord.LeaderEndPoint), P(ord.Origin), default)
                {
                    OrdinateX = ord.Axis == OrdinateDimensionAxis.X,
                };
                break;
            default:
                reason = d.DimensionType.ToString() + " kota nije modelirana u CAD-u (podržane: linearna, poravnata, polumjer, promjer, kut s tri točke, ordinatna)";
                return false;
        }

        if (!string.IsNullOrEmpty(d.UserText))
        {
            dim = dim with { TextOverride = d.UserText };
        }

        if (d.TextPositionManuallySet)
        {
            dim = dim with { TextPosition = P(d.TextReferencePoint) };
        }

        model = dim;
        return true;
    }

    private static CadPoint P(Vector2 v) => new(v.X, v.Y);

    /// <summary>
    /// Sirovo skeniranje ASCII DXF-a: rukovatelj (kod 5) → kut (kod 50, stupnjevi) za sve DIMENSION zapise koji imaju podklasu
    /// AcDbRotatedDimension (linearne kote).
    /// </summary>
    internal static Dictionary<string, double> ScanRotated(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var lines = System.Text.Encoding.UTF8.GetString(bytes).Split('\n');
        var inDim = false;
        string? handle = null;
        var rotated = false;
        double? angle = null;

        void Flush()
        {
            if (inDim && rotated && handle is not null)
            {
                result[handle] = angle ?? 0;
            }

            inDim = false;
            handle = null;
            rotated = false;
            angle = null;
        }

        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1].Trim();
            if (code == "0")
            {
                Flush();
                inDim = value == "DIMENSION";
            }
            else if (!inDim)
            {
                continue;
            }
            else if (code == "5" && handle is null)
            {
                handle = value;
            }
            else if (code == "100" && value == "AcDbRotatedDimension")
            {
                rotated = true;
            }
            else if (code == "50" && angle is null
                && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a))
            {
                angle = a;
            }
        }

        Flush();
        return result;
    }
}
