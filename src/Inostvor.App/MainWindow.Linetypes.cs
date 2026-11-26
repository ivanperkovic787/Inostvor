using System.Globalization;
using Inostvor.App.Services;
using Inostvor.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>Upravitelj tipova linije (LINETYPE/LT): ugrađena biblioteka, uvoz .lin datoteke i ručno dodavanje korisničkih tipova.</summary>
public sealed partial class MainWindow
{
    private static readonly char[] PatternSeparators = [' ', ',', ';', '\t'];

    private Window? _linetypeWindow;

    private void OpenLinetypeManager()
    {
        try
        {
            if (_linetypeWindow is not null)
            {
                _linetypeWindow.Activate();
                return;
            }

            var user = new List<CadLinetypeDef>(CadLinetypeLibrary.UserDefined);
            var list = new ListView { Height = 280, SelectionMode = ListViewSelectionMode.Single };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.85 };
            var delete = new Button { Content = "Obriši odabrani", IsEnabled = false };
            var import = new Button { Content = "Učitaj .lin…" };

            void Refill()
            {
                list.Items.Clear();
                foreach (var def in CadLinetypeLibrary.Available)
                {
                    var builtIn = CadLinetypeLibrary.IsBuiltIn(def.Name);
                    var text = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            BuildGeneralOptionContent(KeyLinetype, def.Name, 150),
                            new TextBlock { Text = def.Name + (builtIn ? string.Empty : "  (korisnički)"), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = def.Description, FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center },
                        },
                    };
                    list.Items.Add(new ListViewItem { Tag = def.Name, Content = text });
                }

                delete.IsEnabled = false;
            }

            void Commit(string message)
            {
                CadLinetypeStore.SaveAndApply(user);
                Refill();
                status.Text = message;
            }

            list.SelectionChanged += (_, _) =>
                delete.IsEnabled = list.SelectedItem is ListViewItem { Tag: string name } && !CadLinetypeLibrary.IsBuiltIn(name);

            delete.Click += (_, _) =>
            {
                if (list.SelectedItem is ListViewItem { Tag: string name } && user.RemoveAll(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) > 0)
                {
                    Commit("Obrisan tip „" + name + "”. Objekti i slojevi koji su ga koristili crtaju se punom linijom.");
                }
            };

            // Ime, opis i uzorak u .lin zapisu: brojevi odvojeni razmakom ili zarezom (+ crta, − razmak, 0 točka).
            var newName = new TextBox { PlaceholderText = "Naziv (npr. MOJA_OSNA)", Width = 170 };
            var newDescription = new TextBox { PlaceholderText = "Opis (nije obavezno)", Width = 170 };
            var newPattern = new TextBox { PlaceholderText = "Uzorak: 12 -6 0 -6", Width = 170 };
            var add = new Button { Content = "Dodaj" };

            string AddTypes(CadLinetypeImportResult result)
            {
                var added = 0;
                var warnings = new List<string>(result.Warnings);
                foreach (var def in result.Types)
                {
                    if (CadLinetypeLibrary.Find(def.Name) is not null || user.Any(d => string.Equals(d.Name, def.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        warnings.Add("Tip '" + def.Name + "' već postoji, preskočen.");
                        continue;
                    }

                    user.Add(def);
                    added++;
                }

                var message = string.Create(CultureInfo.InvariantCulture, $"Dodano tipova linije: {added}.");
                return warnings.Count == 0 ? message : message + " " + string.Join(" ", warnings.Take(5)) + (warnings.Count > 5 ? " …" : string.Empty);
            }

            add.Click += (_, _) =>
            {
                var name = newName.Text.Trim();
                var numbers = string.Join(',', newPattern.Text.Split(PatternSeparators, StringSplitOptions.RemoveEmptyEntries));
                var text = "*" + name + "," + newDescription.Text.Trim() + "\nA," + numbers;
                var result = CadLinetypeFile.Parse(text);
                var message = AddTypes(result);
                if (result.Types.Count > 0 && message.StartsWith("Dodano tipova linije: 1", StringComparison.Ordinal))
                {
                    newName.Text = newDescription.Text = newPattern.Text = string.Empty;
                }

                Commit(message);
            };

            import.Click += async (_, _) =>
            {
                try
                {
                    var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    picker.FileTypeFilter.Add(".lin");
                    var file = await picker.PickSingleFileAsync();
                    if (file is null)
                    {
                        return;
                    }

                    Commit(AddTypes(CadLinetypeFile.Parse(await File.ReadAllTextAsync(file.Path))));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                {
                    status.Text = "Datoteku nije moguće pročitati: " + ex.Message;
                }
            };

            var panel = new StackPanel { Spacing = 8, Width = 560 };
            panel.Children.Add(list);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { import, delete } });
            panel.Children.Add(new TextBlock { Text = "Novi tip linije", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { newName, newDescription } });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { newPattern, add } }); // Dodaj uvijek vidljiv (nije odrezan zdesna)
            panel.Children.Add(new TextBlock
            {
                Text = "Uzorak kao u .lin datoteci: pozitivan broj = crta, negativan = razmak, 0 = točka (jedinice crteža pri LTSCALE 1).",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Opacity = 0.7,
            });
            panel.Children.Add(status);
            Refill();

            // Pomičan prozor (ne modalni dijalog): ostaje iznad glavnog prozora, ali se može povući s puta i ne blokira crtež.
            var window = new Window { Title = "Upravitelj tipova linije", Content = new ScrollViewer { Content = new Grid { Padding = new Thickness(12), Children = { panel } } } };
            _linetypeWindow = window;
            window.Closed += (_, _) => _linetypeWindow = null;
            Controls.LayerManagerWindow.SetOwner(window, this);
            var scale = Controls.LayerManagerWindow.DpiScale(window);
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(620 * scale), (int)(640 * scale)));
            window.AppWindow.Move(new Windows.Graphics.PointInt32(
                AppWindow.Position.X + (int)(80 * scale), AppWindow.Position.Y + (int)(120 * scale)));
            window.Activate();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }
}
