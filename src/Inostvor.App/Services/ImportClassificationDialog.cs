using Inostvor.App.Controls;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace Inostvor.App.Services;

/// <summary>
/// ADR-033 korak 4: WinUI dijalog klasifikacije uvoza. Strojevi iz biblioteke strojeva; materijali su
/// distinktni materijali biblioteke tehnologija (§6.1). „Uvezi" je onemogućen dok stroj nije odabran ako
/// biblioteka strojeva nije prazna (§10 — vezano na <see cref="ImportClassificationViewModel.CanImport"/>).
/// </summary>
public sealed class ImportClassificationDialog : IImportClassificationDialog
{
    private readonly IMachineProfileRepository _machines;
    private readonly ITechnologyRepository _technologies;
    private readonly Func<XamlRoot?> _xamlRoot;

    public ImportClassificationDialog(
        IMachineProfileRepository machines, ITechnologyRepository technologies, Func<XamlRoot?> xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(machines);
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(xamlRoot);
        _machines = machines;
        _technologies = technologies;
        _xamlRoot = xamlRoot;
    }

    public async Task<ImportClassification?> AskAsync()
    {
        var root = _xamlRoot();
        if (root is null)
        {
            return null;
        }

        var materials = _technologies.GetAll()
            .Select(t => t.Material)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Nudi se zadani stroj/materijal iz Opcija > JOB (ili zadnji korišten) te zadnja debljina i količina; sve se može promijeniti.
        var machines = _machines.GetAll();
        var offered = JobDefaults.OfferedMachineId is Guid id ? machines.FirstOrDefault(m => m.Id == id) : null;
        var vm = new ImportClassificationViewModel(
            machines, materials, offered, JobDefaults.OfferedMaterial, JobDefaults.LastThicknessMm, JobDefaults.LastQuantity);
        var dialog = new ContentDialog
        {
            Title = "Klasifikacija uvoza",
            XamlRoot = root,
            PrimaryButtonText = "Uvezi",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            Content = new ImportClassificationView(vm),
        };

        // §10: „Uvezi" onemogućen dok stroj nije odabran (kad biblioteka strojeva postoji).
        dialog.SetBinding(ContentDialog.IsPrimaryButtonEnabledProperty, new Binding
        {
            Source = vm,
            Path = new PropertyPath(nameof(ImportClassificationViewModel.CanImport)),
            Mode = BindingMode.OneWay,
        });

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return null;
        }

        var classification = vm.ToClassification();
        JobDefaults.RememberLast(classification.Machine?.Id, classification.Material, classification.ThicknessMm, Math.Max(1, classification.Quantity));
        return classification;
    }
}
