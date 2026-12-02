using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Inostvor.App;

/// <summary>
/// Ikone uz nazive naredbi u izbornicima CAD-a. Datotečne i uređivačke stavke dobivaju simbol iz sustavnog fonta; naredbe crtanja,
/// izmjene i kotiranja dobivaju iste crteže kao paleta (vektorski SVG u boji teme, s narančastim detaljima iz akcentne boje).
/// Ako se ikona ne može napraviti, stavka ostaje bez nje — izbornik se zbog toga nikad ne ruši.
/// </summary>
public sealed partial class MainWindow
{
    private sealed record MenuSvg(int Size, string[] Paths, (double X, double Y)[] Dots, string? Accent = null, double Rotate = 0);

    private static readonly Dictionary<string, MenuSvg> MenuSvgs = new()
    {
        ["LINE"] = new(20, ["M3,17 L17,3"], [(3, 17)]),
        ["PLINE"] = new(20, ["M2.5,16 L7,6 L12,13 L17.5,3.5"], [(7, 6)]),
        ["CIRCLE"] = new(20, ["M2.5,10 A7.5,7.5 0 1 0 17.5,10 A7.5,7.5 0 1 0 2.5,10"], [(10, 10)]),
        ["ARC"] = new(20, ["M3.5,15.5 A8,8 0 0 1 16.5,15.5"], [(3.5, 15.5)]),
        ["RECT"] = new(20, ["M3,5 H17 V15 H3 Z"], [(3, 15)]),
        ["ELLIPSE"] = new(20, ["M2,10 A8,5 0 1 0 18,10 A8,5 0 1 0 2,10"], [(2, 10), (18, 10), (10, 5)]),
        ["SPLINE"] = new(20, ["M2.5,14 C6,2 9,2 10,10 C11,18 14,18 17.5,6"], [(2.5, 14), (10, 10), (17.5, 6)]),
        ["POINT"] = new(20, [], [(10, 10)]),
        ["MOVE"] = new(20, ["M10,2 V18 M2,10 H18 M10,2 L7.5,4.5 M10,2 L12.5,4.5 M10,18 L7.5,15.5 M10,18 L12.5,15.5 M2,10 L4.5,7.5 M2,10 L4.5,12.5 M18,10 L15.5,7.5 M18,10 L15.5,12.5"], [(10, 10)]),
        ["COPY"] = new(20, ["M3,7 H12 V16 H3 Z M7,4 H17 V13 H12"], [(3, 16)]),
        ["ROTATE"] = new(20, ["M16,10 A6,6 0 1 1 10,4 M8,2 L10.5,4 L8,6"], [(10, 10)]),
        ["SCALE"] = new(20, ["M3,17 H17 V3 H3 Z", "~M3,17 H9 V11 H3 Z"], [], "M9,11 L15,5 M11.8,5 H15 V8.2"),
        ["ZOOM"] = new(20, ["M2.5,7.75 A5.25,5.25 0 1 0 13,7.75 A5.25,5.25 0 1 0 2.5,7.75 M11.5,11.5 L17,17 M5.5,7.8 H10 M7.8,5.5 V10"], []),
        ["MIRROR"] = new(20, ["M10,2 V18", "M8,5 L3,15 H8 Z", "M12,5 L17,15 H12 Z"], [(10, 10)]),
        ["OFFSET"] = new(20, ["M3,14 Q10,2 17,14", "M6,16.5 Q10,9 14,16.5"], [(10, 7.5)]),
        ["TRIM"] = new(20, ["M8,2.5 V17.5 M2,10 H8"], [], "M8,10 H18"),
        ["EXTEND"] = new(20, ["M16,2.5 V17.5 M2,10 H9"], [], "M9,10 H16"),
        ["POLYGON"] = new(20, ["M17.5,10 L13.75,16.5 L6.25,16.5 L2.5,10 L6.25,3.5 L13.75,3.5 Z"], [(10, 10)]),
        ["FILLET"] = new(20, ["M4,17 V9 M10,3 H17"], [], "M4,9 A6,6 0 0 1 10,3"),
        ["CHAMFER"] = new(20, ["M4,17 V10 M11,3 H17"], [], "M4,10 L11,3"),
        ["STRETCH"] = new(20, ["M2,6 H12 V14 H2 Z", "~M7,3.5 H16 V16.5 H7 Z"], [], "M12,10 H19 M16.4,7.4 L19,10 L16.4,12.6"),
        ["MATCHPROP"] = new(20, ["M8.8,8 V3 A1.2,1.2 0 0 1 11.2,3 V8 M7.5,8 H12.5 V10.5 H7.5 Z M7.5,10.5 H12.5 L13.5,17 Q10,18.5 6.5,17 Z"], [], "M10,12.8 V15.8", 45),
        ["PROPERTIES"] = new(20, ["M3,3 H17 V17 H3 Z M3,7 H17 M9,10.5 H15 M9,14 H15"], [(6, 10.5), (6, 14)]),
        ["DIMLINEAR"] = new(20, ["M3,3.5 V13.5 M17,3.5 V13.5 M3,10 H17 M3,10 L6,8.6 M3,10 L6,11.4 M17,10 L14,8.6 M17,10 L14,11.4"], [(3, 16), (17, 16)]),
        ["DIMALIGNED"] = new(20, ["M4.6,16.5 L1.8,13.1 M15.6,7.5 L12.8,4.1 M2.46,13.9 L13.46,4.9 M2.46,13.9 L5.49,12.85 M2.46,13.9 L4.09,11.15 M13.46,4.9 L11.83,7.65 M13.46,4.9 L10.43,5.95"], [(5, 17), (16, 8)]),
        ["DIMCONTINUE"] = new(20, ["M2,3 V14 M9,3 V14 M18,3 V14 M2,9 H18 M2,9 L4.6,7.8 M2,9 L4.6,10.2 M9,9 L6.4,7.8 M9,9 L6.4,10.2 M9,9 L11.6,7.8 M9,9 L11.6,10.2 M18,9 L15.4,7.8 M18,9 L15.4,10.2"], [(9, 16.7)]),
        ["DIMBASELINE"] = new(20, ["M3,5 V17 M10,5 V17 M17,5 V11 M3,14 H10 M3,8 H17 M3,14 L5.5,12.9 M3,14 L5.5,15.1 M10,14 L7.5,12.9 M10,14 L7.5,15.1 M3,8 L5.5,6.9 M3,8 L5.5,9.1 M17,8 L14.5,6.9 M17,8 L14.5,9.1"], [(3, 17.4)]),
        ["DIMRADIUS"] = new(20, ["M2,10.5 A7,7 0 1 0 16,10.5 A7,7 0 1 0 2,10.5", "M9,10.5 L13.95,5.55 M13.95,5.55 L11.2,6.2 M13.95,5.55 L13.3,8.3"], [(9, 10.5)]),
        ["DIMDIAMETER"] = new(20, ["M2,10.5 A7,7 0 1 0 16,10.5 A7,7 0 1 0 2,10.5", "M4.05,15.45 L13.95,5.55 M4.05,15.45 L4.7,12.7 M4.05,15.45 L6.8,14.8 M13.95,5.55 L13.3,8.3 M13.95,5.55 L11.2,6.2"], [(9, 10.5)]),
        ["DIMARC"] = new(20, ["M3.5,14 A8,8 0 0 1 16.5,14", "M6,9 A6,6 0 0 1 14,9"], [(10, 5.5)]),
        ["DIMCENTER"] = new(20, ["M2,10 A8,8 0 1 0 18,10 A8,8 0 1 0 2,10 M10,5.5 V14.5 M5.5,10 H14.5"], [(10, 10)]),
        ["DIMANGULAR"] = new(20, ["M3,16.5 H17.5 M3,16.5 L14,3.5 M11,16.5 A8,8 0 0 0 8.17,10.4"], [(3, 16.5)]),
        ["DIMORDINATE"] = new(20, ["M4,15 V6.5 L7.5,3 H17 M9,9 H15 M9,12 H13"], [(4, 15)]),
        ["DIMBREAK"] = new(20, ["M2,12 H7.5 M12.5,12 H18 M2,12 L4.6,10.8 M2,12 L4.6,13.2 M18,12 L15.4,10.8 M18,12 L15.4,13.2 M10,3 V18"], [(7.5, 12), (12.5, 12)]),
        ["DIMREGEN"] = new(20, ["M16,9 A6.5,6.5 0 0 0 4.5,7 M4,3.5 V7.5 H8 M4,11 A6.5,6.5 0 0 0 15.5,13 M16,16.5 V12.5 H12"], [(10, 10)]),
        ["DIMSTYLE"] = new(20, ["M2,5 H18 M2,10 H18 M2,15 H18"], [(6, 5), (13, 10), (8, 15)]),
        ["DIST"] = new(16, ["M3.2,12.8 L12.8,3.2"], [], "M1.2,10.8 L5.2,14.8 M10.8,1.2 L14.8,5.2"),
        ["AREA"] = new(16, ["M2,6 L8,2 L14,6 L13,14 H3 Z"], [], "M5,11 L11,5"),
        ["LIST"] = new(16, ["M5.25,3.5 H14.75 M5.25,8 H14.75 M5.25,12.5 H14.75"], [(2.8, 3.5), (2.8, 8), (2.8, 12.5)]),
        ["MASS"] = new(16, ["M3,8 A5,5 0 1 0 13,8 A5,5 0 1 0 3,8"], [], "M8,0.8 V15.2 M0.8,8 H15.2"),
        ["FILE_NEW"] = new(20, ["M4,2.5 H12 L16,6.5 V17.5 H4 Z M12,2.5 V6.5 H16"], [], "M10,10 V15 M7.5,12.5 H12.5"),
        ["FILE_OPEN"] = new(20, ["M2,16 V4 H8 L10,6 H16 V9"], [], "M2,16 L5,9.5 H19 L16,16 Z"),
        ["FILE_SAVE"] = new(20, ["M3,3 H14 L17,6 V17 H3 Z M6,3 V7 H12 V3"], [], "M6,11 H14 V17 H6 Z"),
        ["FILE_SAVEAS"] = new(20, ["M2,2 H10 L13,5 V8 M2,2 V15 H8 M5,2 V6 H9"], [], "M9,18 L10,14 L16,8 L18.5,10.5 L12.5,16.5 Z M14.5,9.5 L17,12"),
        ["FILE_PLOT"] = new(20, ["M5,7 V3 H15 V7 M5,14 H3 V7 H17 V14 H15 M5,11 H15 V17 H5 Z"], [], "M7.5,13 H12.5 V16"),
        ["FILE_BACK"] = new(20, ["M17,10 H4"], [], "M8.5,5 L4,10 L8.5,15"),
        ["ERASE"] = new(20, ["M4,6 H16 M8,6 V3.5 H12 V6 M5.5,6 L6.5,17 H13.5 L14.5,6"], [], "M8.5,9 V14 M11.5,9 V14"),

        // JOB izbornik: isti stil (obris u boji teksta, narančasti detalj).
        // UVOZ crteža: list sa strelicom koja ULAZI u list (isti oblik svugdje: izbornik, traka, panel Pozicije).
        ["JOB_DRAWING"] = new(20, ["M3,12 V3 H17 V17 H8"], [], "M3,17 L10.5,9.5 M10.5,14 V9.5 H6"),
        // Predlošci: ploča sa zaobljenim kutovima i rupom; narančaste kote a (dolje), b (desno) i d (kroz rupu).
        ["JOB_TEMPLATES"] = new(20, ["M4.5,2.5 H12.5 A1.5,1.5 0 0 1 14,4 V12 A1.5,1.5 0 0 1 12.5,13.5 H4.5 A1.5,1.5 0 0 1 3,12 V4 A1.5,1.5 0 0 1 4.5,2.5 Z", "M6,8 A2.5,2.5 0 1 0 11,8 A2.5,2.5 0 1 0 6,8 Z"], [], "M3,17.5 H14 M3,16 V19 M14,16 V19 M17.5,2.5 V13.5 M16,2.5 H19 M16,13.5 H19 M6.4,10.1 L10.6,5.9"),
        ["JOB_CAD"] = new(20, ["M10,5 L4,18.5 M10,5 L16,18.5 M10,5 V1.5"], [(10, 5)], "M4.2,12.2 A9,9 0 0 0 15.8,12.2"),
        ["JOB_CLOSE"] = new(20, ["M3,3 H17 V17 H3 Z"], [], "M7,7 L13,13 M13,7 L7,13"),
        // IZVOZ crteža: list sa strelicom koja IZLAZI iz lista.
        ["JOB_EXPORT"] = new(20, ["M3,2.5 H10 L13,5.5 V17.5 H3 Z M10,2.5 V5.5 H13"], [], "M8,11 H18 M14.5,7.5 L18,11 L14.5,14.5"),
        ["JOB_GCODE"] = new(20, ["M4,2.5 H12 L16,6.5 V17.5 H4 Z M12,2.5 V6.5 H16"], [], "M7,10 H13 M7,13 H11.5"),
        ["JOB_GCODE_VIEW"] = new(20, ["M1.5,10 Q10,2 18.5,10 Q10,18 1.5,10 Z"], [(10, 10)], "M7.5,10 A2.5,2.5 0 1 0 12.5,10 A2.5,2.5 0 1 0 7.5,10"),
        ["JOB_EDIT_CAD"] = new(20, ["M3,17 V13.5 L12.5,4 L16,7.5 L6.5,17 Z"], [], "M10.5,6 L14,9.5"),
        ["JOB_OPTIONS"] = new(20, ["M10,3 A7,7 0 1 0 10,17 A7,7 0 1 0 10,3"], [(10, 10)], "M10,3 V6 M10,14 V17 M3,10 H6 M14,10 H17"),
    };

    private (MenuFlyoutItem Item, string Key)[] _jobIconMap = [];
    private (MenuFlyoutItem Item, string Key)[] _cadIconMap = [];

    private void InitializeJobMenuIcons()
    {
        _jobIconMap =
        [
            (JobMenuNew, "FILE_NEW"), (JobMenuOpenProject, "FILE_OPEN"), (JobMenuOpenDrawing, "JOB_DRAWING"),
            (JobMenuTemplates, "JOB_TEMPLATES"), (JobMenuCad, "JOB_CAD"), (JobMenuSave, "FILE_SAVE"),
            (JobMenuSaveAs, "FILE_SAVEAS"), (JobMenuClose, "JOB_CLOSE"), (JobMenuExportParts, "JOB_EXPORT"),
            (JobMenuExportGCode, "JOB_GCODE"), (JobMenuPreviewGCode, "JOB_GCODE_VIEW"),
            (JobMenuEditInCad, "JOB_EDIT_CAD"), (JobMenuOptions, "JOB_OPTIONS"),
        ];

        // Ikone su SVG s „upečenom" bojom: na svaku promjenu teme trake (svijetla/tamna pozadina) crtaju se ponovno.
        _ = ApplySvgIconsAsync(_jobIconMap, JobToolbar);
        JobToolbar.ActualThemeChanged += (_, _) => _ = ApplySvgIconsAsync(_jobIconMap, JobToolbar);
    }

    private void InitializeCadMenuIcons()
    {
        // Sustavni simboli (Segoe Fluent Icons) za datoteku i uređivanje.
        (MenuFlyoutItem Item, string Glyph)[] glyphs =
        [
            (CadMenuNew, ""), (CadMenuOpen, ""), (CadMenuSave, ""), (CadMenuSaveAs, ""), (CadMenuBack, ""),
            (CadMenuUndo, ""), (CadMenuRedo, ""), (CadMenuSelectAll, ""), (CadMenuDelete, ""),
            (CadMenuFit, ""), (CadMenuOptions, ""),
        ];
        foreach (var (item, glyph) in glyphs)
        {
            item.Icon = new FontIcon { Glyph = glyph };
        }

        _ = LoadCadMenuSvgIconsAsync();
        InitializeJobMenuIcons();
    }

    private Task LoadCadMenuSvgIconsAsync()
    {
        _cadIconMap =
        [
            (CadMenuTemplate, "JOB_TEMPLATES"),
            (CadMenuLine, "LINE"), (CadMenuPline, "PLINE"), (CadMenuCircle, "CIRCLE"), (CadMenuArc, "ARC"), (CadMenuRect, "RECT"), (CadMenuEllipse, "ELLIPSE"), (CadMenuSpline, "SPLINE"), (CadMenuPoint, "POINT"),
            (CadMenuMove, "MOVE"), (CadMenuCopy, "COPY"), (CadMenuRotate, "ROTATE"), (CadMenuScale, "SCALE"), (CadMenuZoom, "ZOOM"),
            (CadMenuMirror, "MIRROR"), (CadMenuOffset, "OFFSET"), (CadMenuTrim, "TRIM"), (CadMenuMatchProp, "MATCHPROP"), (CadMenuProperties, "PROPERTIES"),
            (CadMenuExtend, "EXTEND"), (CadMenuPolygon, "POLYGON"), (CadMenuFillet, "FILLET"), (CadMenuChamfer, "CHAMFER"), (CadMenuStretch, "STRETCH"),
            (CadMenuDimLinear, "DIMLINEAR"), (CadMenuDimAligned, "DIMALIGNED"), (CadMenuDimContinue, "DIMCONTINUE"), (CadMenuDimBaseline, "DIMBASELINE"),
            (CadMenuDimRadius, "DIMRADIUS"), (CadMenuDimDiameter, "DIMDIAMETER"), (CadMenuDimArc, "DIMARC"), (CadMenuDimCenter, "DIMCENTER"),
            (CadMenuDimAngular, "DIMANGULAR"), (CadMenuDimOrdinate, "DIMORDINATE"), (CadMenuDimBreak, "DIMBREAK"), (CadMenuDimRegen, "DIMREGEN"),
            (CadMenuNew, "FILE_NEW"), (CadMenuOpen, "FILE_OPEN"), (CadMenuSave, "FILE_SAVE"), (CadMenuSaveAs, "FILE_SAVEAS"), (CadMenuPlot, "FILE_PLOT"), (CadMenuBack, "FILE_BACK"),
            (CadMenuDimStyle, "DIMSTYLE"), (CadMenuDist, "DIST"), (CadMenuArea, "AREA"), (CadMenuList, "LIST"), (CadMenuMass, "MASS"),
        ];
        CadMenuRow.ActualThemeChanged += (_, _) => _ = ApplySvgIconsAsync(_cadIconMap, CadMenuRow);
        return ApplySvgIconsAsync(_cadIconMap, CadMenuRow);
    }

    /// <summary>
    /// Boja obrisa ikone prema STVARNOJ temi trake u kojoj je izbornik (trake JOB-a i CAD-a mogu imati vlastitu svijetlu/tamnu
    /// pozadinu iz Opcija), a ne prema temi aplikacije — inače crni obrisi ostanu na tamnoj pozadini.
    /// </summary>
    internal static string IconPrimaryHex(FrameworkElement themeSource)
        => themeSource.ActualTheme == ElementTheme.Dark ? "#F2F2F2" : "#1C1C1C";

#pragma warning disable CA1031 // ikona je kozmetika: neuspjeh ne smije srušiti sučelje
    private static async Task ApplySvgIconsAsync((MenuFlyoutItem Item, string Key)[] map, FrameworkElement themeSource)
    {
        var primary = IconPrimaryHex(themeSource);
        var accent = Hex(Application.Current.Resources["CadAccentBrush"] as Brush, "#F28C28");
        foreach (var (item, key) in map)
        {
            try
            {
                if (!MenuSvgs.TryGetValue(key, out var svg))
                {
                    continue;
                }

                var source = new SvgImageSource();
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteString(BuildSvg(svg, primary, accent));
                    await writer.StoreAsync();
                    writer.DetachStream();
                }

                stream.Seek(0);
                await source.SetSourceAsync(stream);
                item.Icon = new ImageIcon { Source = source };
            }
            catch (Exception)
            {
                // stavka ostaje bez ikone
            }
        }
    }
#pragma warning restore CA1031

    private static string BuildSvg(MenuSvg svg, string primary, string accent)
    {
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var s = svg.Size;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 {s} {s}\">");
        if (svg.Rotate != 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({N(svg.Rotate)} {N(s / 2.0)} {N(s / 2.0)})\">");
        }

        sb.Append(CultureInfo.InvariantCulture, $"<g fill=\"none\" stroke=\"{primary}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
        foreach (var d in svg.Paths)
        {
            // Prefiks „~" = crtkani oblik (npr. okvir odabira).
            sb.Append(d.StartsWith('~')
                ? string.Create(CultureInfo.InvariantCulture, $"<path d=\"{d[1..]}\" stroke-dasharray=\"1.6 1.6\" stroke-linecap=\"butt\"/>")
                : string.Create(CultureInfo.InvariantCulture, $"<path d=\"{d}\"/>"));
        }

        sb.Append("</g>");
        if (svg.Accent is { } a)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{a}\" fill=\"none\" stroke=\"{accent}\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
        }

        foreach (var (x, y) in svg.Dots)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"{N(s * 0.105)}\" fill=\"{accent}\"/>");
        }

        if (svg.Rotate != 0)
        {
            sb.Append("</g>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string Hex(Brush? brush, string fallback)
        => brush is SolidColorBrush solid
            ? string.Create(CultureInfo.InvariantCulture, $"#{solid.Color.R:X2}{solid.Color.G:X2}{solid.Color.B:X2}")
            : fallback;
}
