using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Inostvor.App;

/// <summary>
/// Prozor „Ostatak": scenarij zadnjeg reza (s piktogramima) i pravila (razmak, minimalne širine, zaobljenje kuta).
/// Zaseban prozor, ne modalni dijalog: može se micati i lim ostaje vidljiv dok se bira.
/// </summary>
public sealed partial class MainWindow
{
    private Window? _remnantWindow;
    private bool _remnantCloseHooked;

    /// <summary>Redoslijed u prozoru → scenarij.</summary>
    private static readonly (RemnantMode Mode, string Text)[] RemnantChoices =
    [
        (RemnantMode.None, "Bez ostatka"),
        (RemnantMode.Vertical, "Okomita crta — ostatak desno"),
        (RemnantMode.Horizontal, "Vodoravna crta — ostatak gore"),
        (RemnantMode.LShape, "L-crta — jedan ostatak desno i gore"),
        (RemnantMode.TwoTopFull, "Dva ostatka — gore preko cijele širine + desno"),
        (RemnantMode.TwoRightFull, "Dva ostatka — desno preko cijele visine + gore"),
        (RemnantMode.Stepped, "Stepenasta crta — zaobilazi najistureniji komad"),
        (RemnantMode.Manual, "Slobodna linija — klikaj točke na limu (polilinija, kao PLINE); desni klik ili ESC = kraj, višak izvan lima se odreže"),
    ];

    /// <summary>
    /// Piktogram lima 96 × 72: komadi (crveno), ostatak (zeleno) i podebljane crte reza (narančasto).
    /// Lim je (4,4)–(92,68); komadi lijevo dolje; crte na x = 64 i y = 24.
    /// </summary>
    private static Canvas RemnantPictogram(RemnantMode mode)
    {
        var canvas = new Canvas { Width = 96, Height = 72 };
        var sheet = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x4A, 0x4A, 0x4A));
        var remnant = new SolidColorBrush(ColorHelper.FromArgb(0xB0, 0x3C, 0xB3, 0x71));
        var parts = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xA8, 0x4A, 0x4A));
        var cut = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0xA7, 0x3B));

        void Rect(double x1, double y1, double x2, double y2, Brush fill)
            => Add(new Rectangle { Width = x2 - x1, Height = y2 - y1, Fill = fill }, x1, y1);

        void Add(UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            canvas.Children.Add(e);
        }

        void Poly(Brush? fill, Brush? stroke, double thickness, params (double X, double Y)[] pts)
        {
            var points = new PointCollection();
            foreach (var (x, y) in pts)
            {
                points.Add(new Point(x, y));
            }

            if (fill is not null)
            {
                canvas.Children.Add(new Polygon { Points = points, Fill = fill });
            }
            else
            {
                canvas.Children.Add(new Polyline { Points = points, Stroke = stroke, StrokeThickness = thickness });
            }
        }

        Rect(4, 4, 92, 68, sheet);

        switch (mode)
        {
            case RemnantMode.Vertical:
                Rect(64, 4, 92, 68, remnant);
                break;
            case RemnantMode.Horizontal:
                Rect(4, 4, 92, 24, remnant);
                break;
            case RemnantMode.LShape:
                Poly(remnant, null, 0, (4, 4), (92, 4), (92, 68), (64, 68), (64, 24), (4, 24));
                break;
            case RemnantMode.TwoTopFull:
                Rect(4, 4, 92, 24, remnant);
                Rect(64, 24, 92, 68, remnant);
                break;
            case RemnantMode.TwoRightFull:
                Rect(64, 4, 92, 68, remnant);
                Rect(4, 4, 64, 24, remnant);
                break;
            case RemnantMode.Stepped:
                Poly(remnant, null, 0, (4, 4), (92, 4), (92, 68), (64, 68), (64, 40), (38, 40), (38, 26), (4, 26));
                break;
            case RemnantMode.Manual:
                Poly(remnant, null, 0, (4, 4), (92, 4), (92, 40), (60, 26), (40, 38), (4, 22));
                break;
            default:
                break;
        }

        // komadi
        if (mode == RemnantMode.Manual)
        {
            Rect(4, 44, 58, 68, parts);
        }
        else if (mode == RemnantMode.Stepped)
        {
            Rect(4, 32, 34, 68, parts);
            Rect(35, 46, 60, 68, parts);
        }
        else
        {
            Rect(4, 30, 58, 68, parts);
        }

        // podebljane crte reza
        switch (mode)
        {
            case RemnantMode.Vertical:
                Poly(null, cut, 3, (64, 4), (64, 68));
                break;
            case RemnantMode.Horizontal:
                Poly(null, cut, 3, (4, 24), (92, 24));
                break;
            case RemnantMode.LShape:
                Poly(null, cut, 3, (4, 24), (64, 24), (64, 68));
                break;
            case RemnantMode.TwoTopFull:
                Poly(null, cut, 3, (4, 24), (92, 24));
                Poly(null, cut, 3, (64, 24), (64, 68));
                break;
            case RemnantMode.TwoRightFull:
                Poly(null, cut, 3, (64, 4), (64, 68));
                Poly(null, cut, 3, (4, 24), (64, 24));
                break;
            case RemnantMode.Stepped:
                Poly(null, cut, 3, (4, 26), (38, 26), (38, 40), (64, 40), (64, 68));
                break;
            case RemnantMode.Manual:
                Poly(null, cut, 3, (4, 22), (40, 38), (60, 26), (92, 40));
                break;
            default:
                break;
        }

        return canvas;
    }

#pragma warning disable SYSLIB1054 // LibraryImport traži unsafe blokove u projektu; ovdje je samo jedan jednostavan poziv
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);
#pragma warning restore SYSLIB1054

    private static void SetOwner(nint child, nint owner)
    {
        const int GwlpHwndParent = -8;   // za top-level prozor to postavlja VLASNIKA (ne roditelja)
        _ = SetWindowLongPtr(child, GwlpHwndParent, owner);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "void iz događaja: neuhvaćena iznimka ruši proces; greška se logira.")]
    private void OnRemnantClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_remnantWindow is not null)
            {
                _remnantWindow.Activate();
                return;
            }

            var nesting = ViewModel.Nesting;
            if (!nesting.CanEditRemnant)
            {
                return;
            }

            var current = nesting.GetRemnantOptions();
            var currentMode = nesting.GetRemnantMode();

            var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MinWidth = 380 };
            foreach (var (choiceMode, choiceText) in RemnantChoices)
            {
                list.Items.Add(new ListViewItem
                {
                    Tag = choiceMode,
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        Children =
                        {
                            RemnantPictogram(choiceMode),
                            new TextBlock { Text = choiceText, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 240, TextWrapping = TextWrapping.Wrap },
                        },
                    },
                });
            }

            list.SelectedIndex = Math.Max(0, Array.FindIndex(RemnantChoices, c => c.Mode == currentMode));

            NumberBox Field(string header, double value) => new()
            {
                Header = header,
                Value = value,
                Minimum = 0,
                SmallChange = 5,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                Width = 230,
            };

            var offset = Field("Razmak crte od komada (mm)", current.OffsetMm);
            var minWidth = Field("Min. širina korisnog ostatka (mm)", current.MinWidthMm);
            var minX = Field("Min. širina trake X (mm)", current.MinStripXMm);
            var minY = Field("Min. širina trake Y (mm)", current.MinStripYMm);
            var radius = Field("Zaobljenje kuta, radijus (mm, 0 = bez)", current.CornerRadiusMm);

            static double V(NumberBox b) => double.IsFinite(b.Value) ? Math.Max(0.0, b.Value) : 0.0;

            var include = new CheckBox
            {
                Content = "Rez ostatka uključi u G-code",
                IsChecked = current.IncludeCutInGCode,
            };

            RemnantMode SelectedMode() => list.SelectedItem is ListViewItem { Tag: RemnantMode m } ? m : RemnantMode.None;

            RemnantOptions CurrentOptions() => new()
            {
                OffsetMm = V(offset),
                MinWidthMm = V(minWidth),
                MinStripXMm = V(minX),
                MinStripYMm = V(minY),
                CornerRadiusMm = V(radius),
                IncludeCutInGCode = include.IsChecked == true,
                ManualPath = nesting.GetRemnantOptions().ManualPath,
            };

            // Interaktivni pretpregled: svaka promjena scenarija ili pravila odmah crta NEPRIMIJENJENU liniju na limu.
            // Tek Primijeni je sprema; zatvaranje prozora bez Primijeni vraća prikaz na primijenjenu liniju.
            var closingAfterApply = false;
            void Preview()
            {
                if (!closingAfterApply)
                {
                    nesting.SetRemnantPreview(SelectedMode(), CurrentOptions());
                }
            }

            list.SelectionChanged += (_, _) => Preview();
            foreach (var box in new[] { offset, minWidth, minX, minY, radius })
            {
                box.ValueChanged += (_, _) => Preview();
            }

            var keepManualPick = false;
            var window = new Window { Title = "Ostatak" };

            void Apply()
            {
                var mode = SelectedMode();
                var options = CurrentOptions();
                closingAfterApply = true;

                if (mode == RemnantMode.Manual)
                {
                    // Spremi pravila, pa čekaj klikove na limu; linija se postavlja tek na desni klik ili ESC.
                    // Dijalog se zatvara, a unos linije ostaje aktivan (zatvaranje ga ovdje NE prekida).
                    nesting.ApplyRemnantSettings(nesting.GetRemnantMode(), options);
                    NestingSheetHost.BeginRemnantLinePick();
                    keepManualPick = true;
                }
                else
                {
                    NestingSheetHost.CancelRemnantLinePick();
                    nesting.ApplyRemnantSettings(mode, options);
                }

                window.Close();
            }

            var apply = new Button { Content = "Primijeni", HorizontalAlignment = HorizontalAlignment.Stretch };
            apply.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            apply.Click += (_, _) => Apply();

            var close = new Button { Content = "Zatvori", HorizontalAlignment = HorizontalAlignment.Stretch };
            close.Click += (_, _) => window.Close();

            var fields = new StackPanel
            {
                Spacing = 8,
                Children = { offset, minWidth, minX, minY, radius, include, apply, close },
            };
            var body = new Grid
            {
                Padding = new Thickness(16),
                ColumnSpacing = 24,
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Auto },
                },
                Children = { list, fields },
            };
            Grid.SetColumn(list, 0);
            Grid.SetColumn(fields, 1);

            // Sadržaj u ScrollVieweru: na malom prozoru ili velikom DPI-ju ništa nije odrezano, nego se klizi.
            window.Content = new ScrollViewer
            {
                Content = body,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Enabled,
            };

            window.Closed += (_, _) =>
            {
                _remnantWindow = null;
                nesting.ClearRemnantPreview();   // neprimijenjena linija nestaje; primijenjena ostaje
                if (!keepManualPick)
                {
                    NestingSheetHost.CancelRemnantLinePick();
                }
            };
            if (!_remnantCloseHooked)
            {
                _remnantCloseHooked = true;
                Closed += (_, _) => _remnantWindow?.Close();   // zatvaranjem INOSTVOR-a zatvara se i prozor Ostatak
            }
            _remnantWindow = window;

            // AppWindow.Resize/Move rade u FIZIČKIM pikselima, a sadržaj je u DIP-ovima: veličina se množi s mjerilom
            // zaslona (inače je na 125-175 % prozor premalen i desni stupac je odrezan), pa se prozor smješta
            // iznad glavnog i drži unutar radne površine zaslona (prije je znao pobjeći izvan programa).
            var scale = (Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var width = Math.Min((int)(760 * scale), area.Width - 40);
            var height = Math.Min((int)(660 * scale), area.Height - 40);
            var x = AppWindow.Position.X + (AppWindow.Size.Width - width) / 2;
            var y = AppWindow.Position.Y + (AppWindow.Size.Height - height) / 2;
            x = Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - width));
            y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Y + area.Height - height));
            window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
            if (window.AppWindow.Presenter is OverlappedPresenter presenter)
            {
                // NE „uvijek na vrhu": prozor je prije lebdio iznad svih programa (i kad je INOSTVOR u pozadini).
                presenter.IsAlwaysOnTop = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
            }

            // VLASNIK = glavni prozor (Win32 owner): prozor Ostatak je uvijek iznad INOSTVOR-a, ali se skriva i vraća s njim
            // (minimiziranje, drugi program u prvom planu) i ne lebdi iznad drugih programa.
            SetOwner(WinRT.Interop.WindowNative.GetWindowHandle(window), WinRT.Interop.WindowNative.GetWindowHandle(this));

            window.Activate();
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Prozor Ostatak nije uspio.");
        }
    }
}
