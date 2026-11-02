using System.Globalization;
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

    // ---- Nadjačavanja stila po koti (DSTYLE) ----
    // Kota nosi vlastitu kopiju stila. Ono u čemu se razlikuje od stila istog naziva u tablici zapisuje se kao nadjačavanje stila
    // kote (kao u AutoCAD-u), pa preživi spremanje. Pokriveno je nadjačavanje najčešćih veličina; ostala svojstva po koti vrijede
    // u programu, a u datoteci slijede stil.

    internal static void AddOverrides(Dimension target, CadDimStyle own, CadDimStyle table)
    {
        void Add(DimensionStyleOverrideType type, object value) => target.StyleOverrides.Add(new DimensionStyleOverride(type, value));

        if (own.OverallScale != table.OverallScale)
        {
            Add(DimensionStyleOverrideType.DimScaleOverall, own.OverallScale);
        }

        if (own.LinearScale != table.LinearScale)
        {
            Add(DimensionStyleOverrideType.DimScaleLinear, own.LinearScale);
        }

        if (own.TextHeight != table.TextHeight)
        {
            Add(DimensionStyleOverrideType.TextHeight, own.TextHeight);
        }

        if (own.ArrowSize != table.ArrowSize)
        {
            Add(DimensionStyleOverrideType.ArrowSize, own.ArrowSize);
        }

        if (own.ExtensionOffset != table.ExtensionOffset)
        {
            Add(DimensionStyleOverrideType.ExtLineOffset, own.ExtensionOffset);
        }

        if (own.ExtensionExtend != table.ExtensionExtend)
        {
            Add(DimensionStyleOverrideType.ExtLineExtend, own.ExtensionExtend);
        }

        if (own.TextGap != table.TextGap)
        {
            Add(DimensionStyleOverrideType.TextOffset, own.TextGap);
        }

        if (own.CenterMarkSize != table.CenterMarkSize)
        {
            Add(DimensionStyleOverrideType.CenterMarkSize, own.CenterMarkSize);
        }

        if (own.Decimals != table.Decimals)
        {
            Add(DimensionStyleOverrideType.LengthPrecision, (short)own.Decimals);
        }

        if (own.AngularDecimals != table.AngularDecimals)
        {
            Add(DimensionStyleOverrideType.AngularPrecision, (short)own.AngularDecimals);
        }

        if (!string.Equals(own.Prefix, table.Prefix, StringComparison.Ordinal))
        {
            Add(DimensionStyleOverrideType.DimPrefix, own.Prefix ?? string.Empty);
        }

        if (!string.Equals(own.Suffix, table.Suffix, StringComparison.Ordinal))
        {
            Add(DimensionStyleOverrideType.DimSuffix, own.Suffix ?? string.Empty);
        }

        if (own.DimLineExtend != table.DimLineExtend)
        {
            Add(DimensionStyleOverrideType.DimLineExtend, own.DimLineExtend);
        }

        if (own.SuppressExtension1 != table.SuppressExtension1)
        {
            Add(DimensionStyleOverrideType.ExtLine1Off, own.SuppressExtension1);
        }

        if (own.SuppressExtension2 != table.SuppressExtension2)
        {
            Add(DimensionStyleOverrideType.ExtLine2Off, own.SuppressExtension2);
        }

        if (own.SuppressDimLine1 != table.SuppressDimLine1)
        {
            Add(DimensionStyleOverrideType.DimLine1Off, own.SuppressDimLine1);
        }

        if (own.SuppressDimLine2 != table.SuppressDimLine2)
        {
            Add(DimensionStyleOverrideType.DimLine2Off, own.SuppressDimLine2);
        }

        if (own.SuppressTrailingZeros != table.SuppressTrailingZeros)
        {
            Add(DimensionStyleOverrideType.SuppressLinearTrailingZeros, own.SuppressTrailingZeros);
        }

        if (own.DecimalSeparator != table.DecimalSeparator)
        {
            Add(DimensionStyleOverrideType.DecimalSeparator, own.DecimalSeparator);
        }

        if (own.TextAbove != table.TextAbove)
        {
            Add(
                DimensionStyleOverrideType.TextVerticalPlacement,
                own.TextAbove ? DimensionStyleTextVerticalPlacement.Above : DimensionStyleTextVerticalPlacement.Centered);
        }

        if (own.TextAligned != table.TextAligned)
        {
            Add(DimensionStyleOverrideType.TextInsideAlign, own.TextAligned);
            Add(DimensionStyleOverrideType.TextOutsideAlign, own.TextAligned);
        }

        if (own.Arrow != table.Arrow)
        {
            var block = ArrowBlock(own.Arrow);
            Add(DimensionStyleOverrideType.DimArrow1, block);
            Add(DimensionStyleOverrideType.DimArrow2, block);
        }
    }

    // ---- Dodatna svojstva kote koja DXF nema kao nadjačavanje (DIMDLI, prekid, font) ----
    // Zapisuju se kao prošireni podaci (XDATA) kote, aplikacija INOSTVOR_DIM, tekstualni zapisi "KLJUC=vrijednost".
    // Zapisuje se samo ono što se razlikuje od zadanog stila; drugi CAD programi ove podatke ignoriraju.

    private const string ExtraApp = "INOSTVOR_DIM";

    internal static void AddExtras(Dimension target, CadDimStyle own)
    {
        var d = CadDimStyle.Default;
        var records = new List<string>();
        if (own.BaselineSpacing != d.BaselineSpacing)
        {
            records.Add("DLI=" + own.BaselineSpacing.ToString("R", CultureInfo.InvariantCulture));
        }

        if (own.BreakSize != d.BreakSize)
        {
            records.Add("BRK=" + own.BreakSize.ToString("R", CultureInfo.InvariantCulture));
        }

        if (own.Font != d.Font)
        {
            records.Add("FNT=" + ((int)own.Font).ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrEmpty(own.FontFamily))
        {
            records.Add("FAM=" + own.FontFamily);
        }

        if (records.Count == 0)
        {
            return;
        }

        var xdata = new XData(new ApplicationRegistry(ExtraApp));
        foreach (var record in records)
        {
            xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, record));
        }

        target.XData.Add(xdata);
    }

    internal static CadDimStyle ApplyExtras(CadDimStyle style, Dimension source)
    {
        if (!source.XData.TryGetValue(ExtraApp, out var xdata))
        {
            return style;
        }

        var s = style;
        foreach (var record in xdata.XDataRecord)
        {
            if (record.Value is not string text)
            {
                continue;
            }

            var eq = text.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = text[..eq];
            var value = text[(eq + 1)..];
            var hasNumber = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number);
            switch (key)
            {
                case "DLI" when hasNumber && number > 0:
                    s = s with { BaselineSpacing = number };
                    break;
                case "BRK" when hasNumber && number >= 0:
                    s = s with { BreakSize = number };
                    break;
                case "FNT" when hasNumber && Enum.IsDefined((CadDimFont)(int)number):
                    s = s with { Font = (CadDimFont)(int)number };
                    break;
                case "FAM":
                    s = s with { FontFamily = value };
                    break;
                default:
                    break;
            }
        }

        return s;
    }

    internal static CadDimStyle ApplyOverrides(CadDimStyle style, Dimension source)
    {
        var s = style;
        foreach (var o in source.StyleOverrides.Values)
        {
            switch (o.Type)
            {
                case DimensionStyleOverrideType.DimScaleOverall:
                    s = s with { OverallScale = Positive(Num(o.Value), s.OverallScale) };
                    break;
                case DimensionStyleOverrideType.DimScaleLinear:
                    s = s with { LinearScale = Positive(Num(o.Value), s.LinearScale) };
                    break;
                case DimensionStyleOverrideType.TextHeight:
                    s = s with { TextHeight = Positive(Num(o.Value), s.TextHeight) };
                    break;
                case DimensionStyleOverrideType.ArrowSize:
                    s = s with { ArrowSize = Positive(Num(o.Value), s.ArrowSize) };
                    break;
                case DimensionStyleOverrideType.ExtLineOffset:
                    s = s with { ExtensionOffset = Num(o.Value) };
                    break;
                case DimensionStyleOverrideType.ExtLineExtend:
                    s = s with { ExtensionExtend = Num(o.Value) };
                    break;
                case DimensionStyleOverrideType.TextOffset:
                    s = s with { TextGap = Num(o.Value) };
                    break;
                case DimensionStyleOverrideType.CenterMarkSize:
                    s = s with { CenterMarkSize = Num(o.Value) };
                    break;
                case DimensionStyleOverrideType.LengthPrecision:
                    s = s with { Decimals = Math.Clamp((int)Num(o.Value), 0, 8) };
                    break;
                case DimensionStyleOverrideType.AngularPrecision:
                    s = s with { AngularDecimals = Math.Clamp((int)Num(o.Value), 0, 8) };
                    break;
                case DimensionStyleOverrideType.DimPrefix:
                    s = s with { Prefix = Convert.ToString(o.Value, CultureInfo.InvariantCulture) ?? string.Empty };
                    break;
                case DimensionStyleOverrideType.DimSuffix:
                    s = s with { Suffix = Convert.ToString(o.Value, CultureInfo.InvariantCulture) ?? string.Empty };
                    break;
                case DimensionStyleOverrideType.DimLineExtend:
                    s = s with { DimLineExtend = Num(o.Value) };
                    break;
                case DimensionStyleOverrideType.ExtLine1Off:
                    s = s with { SuppressExtension1 = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.ExtLine2Off:
                    s = s with { SuppressExtension2 = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.DimLine1Off:
                    s = s with { SuppressDimLine1 = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.DimLine2Off:
                    s = s with { SuppressDimLine2 = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.SuppressLinearTrailingZeros:
                    s = s with { SuppressTrailingZeros = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.DecimalSeparator:
                    s = s with { DecimalSeparator = o.Value is char c ? c : (char)Convert.ToInt32(o.Value, CultureInfo.InvariantCulture) };
                    break;
                case DimensionStyleOverrideType.TextVerticalPlacement:
                    s = s with
                    {
                        TextAbove = o.Value is DimensionStyleTextVerticalPlacement placement
                            ? placement != DimensionStyleTextVerticalPlacement.Centered
                            : Convert.ToInt32(o.Value, CultureInfo.InvariantCulture) != (int)DimensionStyleTextVerticalPlacement.Centered,
                    };
                    break;
                case DimensionStyleOverrideType.TextInsideAlign:
                    s = s with { TextAligned = Flag(o.Value) };
                    break;
                case DimensionStyleOverrideType.DimArrow1:
                    s = s with { Arrow = ArrowOfValue(o.Value, s.Arrow) };
                    break;
                default:
                    break;
            }
        }

        return s;
    }

    private static bool Flag(object value) => value is bool b ? b : Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;

    private static double Num(object value) => Convert.ToDouble(value, CultureInfo.InvariantCulture);

    private static netDxf.Blocks.Block ArrowBlock(CadDimArrow arrow) => arrow switch
    {
        CadDimArrow.ClosedBlank => DimensionArrowhead.ClosedBlank,
        CadDimArrow.Open => DimensionArrowhead.Open,
        CadDimArrow.Oblique => DimensionArrowhead.Oblique,
        CadDimArrow.None => DimensionArrowhead.None,
        CadDimArrow.Dot => DimensionArrowhead.Dot,
        CadDimArrow.DotBlank => DimensionArrowhead.DotBlank,
        CadDimArrow.Box => DimensionArrowhead.Box,
        CadDimArrow.BoxFilled => DimensionArrowhead.BoxFilled,
        _ => DimensionArrowhead.Closed,
    };

    private static CadDimArrow ArrowOf(netDxf.Blocks.Block? block) => ArrowOfName(block?.Name);

    private static CadDimArrow ArrowOfValue(object? value, CadDimArrow fallback) => value switch
    {
        netDxf.Blocks.Block block => ArrowOf(block),
        string name => ArrowOfName(name),
        _ => fallback,
    };

    private static CadDimArrow ArrowOfName(string? name)
    {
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

        if (Same(name, DimensionArrowhead.Dot.Name))
        {
            return CadDimArrow.Dot;
        }

        if (Same(name, DimensionArrowhead.DotBlank.Name))
        {
            return CadDimArrow.DotBlank;
        }

        if (Same(name, DimensionArrowhead.Box.Name))
        {
            return CadDimArrow.Box;
        }

        if (Same(name, DimensionArrowhead.BoxFilled.Name))
        {
            return CadDimArrow.BoxFilled;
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

        var cs = ApplyExtras(ApplyOverrides(style(d.Style), d), d);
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
