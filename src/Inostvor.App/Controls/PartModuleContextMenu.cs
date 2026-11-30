using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-037 kontekstni ruter (2·C-1) — JEDNO mjesto istine za izbornik modula nad Partom, dijele ga
/// Explorer (stablo) i galerija. Pozivatelj prvo učini Part aktivnim (Current, O2), a ovaj samo
/// prikaže izbornik: Single Part (aktivno) · Uredi/Nesting („uskoro", disabled). Mode/„← Natrag"
/// dolaze u 2·C-2/3; ovdje Single Part samo aktivira postojeći Single Part tab (selection-driven).
/// </summary>
internal static class PartModuleContextMenu
{
    public static void ShowFor(FrameworkElement target, Windows.Foundation.Point position)
    {
        ArgumentNullException.ThrowIfNull(target);

        var flyout = new MenuFlyout();
        var singlePart = new MenuFlyoutItem { Text = "Single Part" };
        singlePart.Click += (_, _) => EnterSinglePart();
        flyout.Items.Add(singlePart);
        var editInCad = new MenuFlyoutItem { Text = "Uredi u CAD-u" };
        // Desni klik postavlja Current na kliknutu poziciju: uređuje se UPRAVO ona, ne pozicija označena kvačicom u stablu.
        editInCad.Click += (_, _) => EditCurrentInCadAsync();
        flyout.Items.Add(editInCad);
        var nesting = new MenuFlyoutItem { Text = "Nesting" };
        nesting.Click += (_, _) => EnterNestingForCurrent();
        flyout.Items.Add(nesting);
        var saveTemplate = new MenuFlyoutItem { Text = "Spremi kao moj predložak" };
        saveTemplate.Click += (_, _) => SaveCurrentAsTemplateAsync();
        flyout.Items.Add(saveTemplate);

        // Brisanje je destruktivno, pa je odvojeno crtom od modula i ide UZ POTVRDU — isti obrazac i isti
        // put kao „Obriši" u stablu (JobViewModel.RemovePart), da brisanje iz galerije i iz stabla ne mogu
        // dati različit ishod (Undo korak, prljavost, čišćenje DXF izvora).
        flyout.Items.Add(new MenuFlyoutSeparator());
        var delete = new MenuFlyoutItem { Text = "Obriši" };
        delete.Click += (_, _) => DeleteCurrentAsync();
        flyout.Items.Add(delete);

        flyout.ShowAt(target, new FlyoutShowOptions { Position = position });
    }

    // ADR-035 Inc 2·C-2: „Single Part" ulazi u SinglePart MODE (layout swap). Pozicija (Current) je
    // već postavljena desnim klikom; mode ne dira Job state. (Do 2·C-2 je ovo biralo Single Part tab.)
    private static void EnterSinglePart()
        => App.Services.GetRequiredService<MainViewModel>().EnterSinglePartCommand.Execute(null);

    /// <summary>„Uredi u CAD-u" nad pozicijom na kojoj je otvoren izbornik (Current).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void event handler: neuhvaćena iznimka ruši proces; greška se logira.")]
    private static async void EditCurrentInCadAsync()
    {
        try
        {
            if (App.Services.GetRequiredService<ISelectionService>().Current is Inostvor.Core.Model.Project.Part current)
            {
                await App.Services.GetRequiredService<MainViewModel>().EditPartInCadAsync(current.Id).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<MainViewModel>>()
                .LogError(ex, "Uredi u CAD-u iz kontekstnog izbornika nije uspjelo.");
        }
    }

    /// <summary>
    /// „Spremi kao moj predložak": oblik iz kataloga sprema se s TRENUTNIM mjerama, DXF/DWG pozicija kao vlastiti crtež
    /// (kopija datoteke u biblioteku). Završava u „Moji predlošci / Općenito".
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void event handler: neuhvaćena iznimka ruši proces; greška se logira.")]
    private static async void SaveCurrentAsTemplateAsync()
    {
        try
        {
            if (App.Services.GetRequiredService<ISelectionService>().Current is not Inostvor.Core.Model.Project.Part current)
            {
                return;
            }

            var store = App.Services.GetRequiredService<UserTemplateStore>();
            var messages = App.Services.GetRequiredService<IMessageService>();
            var name = string.IsNullOrWhiteSpace(current.Name) ? "Predložak" : current.Name;
            if (current.Source.Kind == Inostvor.Core.Model.Project.PartSourceKind.Shape)
            {
                store.AddShape(name, null, current.Source.ShapeTemplateId, current.Source.ShapeParameters);
            }
            else
            {
                var source = App.Services.GetRequiredService<JobViewModel>().DxfSources
                    .FirstOrDefault(s => s.Id == current.Source.DxfSourceId);
                if (source is null || !File.Exists(source.SourcePath))
                {
                    await messages.ShowAsync("Moji predlošci", "Crtež ove pozicije nije pronađen na disku.").ConfigureAwait(true);
                    return;
                }

                store.AddDrawing(name, null, source.SourcePath);
            }

            await messages.ShowAsync("Moji predlošci", $"„{name}\" je spremljen u Moje predloške ({UserTemplateStore.DefaultGroup}).").ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<MainViewModel>>()
                .LogError(ex, "Spremanje pozicije kao predloška nije uspjelo.");
        }
    }

    /// <summary>
    /// „Nesting": ulaz u Nesting mode; ako je pozicija već na nekom limu, odmah se otvara prvi takav lim.
    /// </summary>
    private static void EnterNestingForCurrent()
    {
        var main = App.Services.GetRequiredService<MainViewModel>();
        var current = App.Services.GetRequiredService<ISelectionService>().Current as Inostvor.Core.Model.Project.Part;
        if (!main.EnterNestingModeCommand.CanExecute(null))
        {
            return;
        }

        main.EnterNestingModeCommand.Execute(null);
        if (current is not null
            && App.Services.GetRequiredService<JobViewModel>().NestingLayout?.Sheets
                .FirstOrDefault(s => s.Placements.Any(p => p.PartId == current.Id)) is { } sheet)
        {
            main.Nesting.OpenSheetById(sheet.Id);
        }
    }

    /// <summary>
    /// Briše dio na kojem je otvoren izbornik. Radi se nad <c>ISelectionService.Current</c>, koji je
    /// pozivatelj (stablo ili galerija) postavio prije prikaza izbornika — ruter ne prima Part izravno,
    /// pa ostaje isti za oba pozivatelja.
    ///
    /// <c>async void</c> je ovdje neizbježan (Click handler), zato je CIJELO tijelo u try/catch: iznimka
    /// odavde bi inače tvrdo srušila proces.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void event handler: neuhvaćena iznimka ruši proces; greška se logira i prijavljuje.")]
    private static async void DeleteCurrentAsync()
    {
        try
        {
            var selection = App.Services.GetRequiredService<ISelectionService>();
            var job = App.Services.GetRequiredService<JobViewModel>();

            if (selection.Current is not Inostvor.Core.Model.Project.Part current)
            {
                return;
            }

            var item = job.Parts.FirstOrDefault(p => p.Part.Id == current.Id);
            if (item is null)
            {
                return;
            }

            var messages = App.Services.GetRequiredService<IMessageService>();
            var confirmed = await messages.ConfirmAsync(
                "Obriši poziciju",
                $"Obrisati poziciju {item.Name} iz projekta?").ConfigureAwait(true);

            if (confirmed)
            {
                job.RemovePart(item);
            }
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<MainViewModel>>()
                .LogError(ex, "Brisanje pozicije iz kontekstnog izbornika nije uspjelo.");
        }
    }
}
