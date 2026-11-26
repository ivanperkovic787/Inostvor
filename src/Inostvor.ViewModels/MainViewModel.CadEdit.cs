using CommunityToolkit.Mvvm.Input;
using Inostvor.Cad;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels.Cad;
using Microsoft.Extensions.Logging;

namespace Inostvor.ViewModels;

/// <summary>
/// JOB ↔ CAD: „Uredi u CAD-u" (pozicija se otvara u CAD-u kao privremena kopija) i „Dodaj crtež u JOB".
/// Pozicija se prepoznaje po stabilnom <c>Part.Id</c>; JOB se mijenja tek kad korisnik u CAD-u izričito spremi u JOB.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Pozicija za uređivanje u CAD-u: točno jedna odabrana, inače aktivna (Current); više odabranih = nijedna.</summary>
    private Part? SelectedPartForCadEdit()
    {
        var selected = _selection.SelectedItems.OfType<Part>().ToList();
        return selected.Count switch
        {
            0 => _selection.Current as Part,
            1 => selected[0],
            _ => null,
        };
    }

    /// <summary>Naredba je dostupna samo kad postoji jedna određena pozicija i nismo već u CAD modu (inače je zasivljena).</summary>
    private bool CanEditSelectedPartInCad() => !IsCadMode && SelectedPartForCadEdit() is not null;

    /// <summary>Uredi u CAD-u: odabrana pozicija (desni klik na poziciju / JOB → Uredi).</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelectedPartInCad))]
    private async Task EditSelectedPartInCadAsync()
    {
        if (SelectedPartForCadEdit() is { } part)
        {
            await EditPartInCadAsync(part.Id).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Otvara poziciju <paramref name="partId"/> u CAD-u i prelazi u CAD mod. CAD dobiva privremenu kopiju; izvorna pozicija i izvorna
    /// DXF/DWG datoteka ostaju netaknute dok korisnik ne spremi u JOB. Parametarska pozicija se najprije potvrđuje (spremanjem postaje DXF).
    /// </summary>
    /// <returns><c>true</c> ako je pozicija prikazana u CAD-u.</returns>
    public async Task<bool> EditPartInCadAsync(Guid partId)
    {
        var item = _job.Parts.FirstOrDefault(p => p.Part.Id == partId);
        if (item is null)
        {
            return false;
        }

        if (_cadViewer.TryActivateEditSession(partId))
        {
            WorkspaceMode = WorkspaceMode.Cad;
            return true;
        }

        var isShape = item.Part.Source.Kind == PartSourceKind.Shape;
        if (isShape)
        {
            var proceed = await _messages.ConfirmAsync(
                "Uredi u CAD-u",
                "Pozicija je parametarski oblik. Spremanjem izmjena postaje DXF pozicija i parametri oblika se gube. Nastaviti?")
                .ConfigureAwait(true);
            if (!proceed)
            {
                return false;
            }
        }

        var sourcePath = isShape
            ? null
            : _job.DxfSources.FirstOrDefault(s => s.Id == item.Part.Source.DxfSourceId)?.SourcePath;

        var part = item.Part;
        var opened = await _cadViewer.OpenPartForEditAsync(
            partId,
            item.Name,
            sourcePath,
            () => ContoursToDocument(_partProcessor.Process(part, _job.DxfSources).Contours),
            isShape).ConfigureAwait(true);

        if (opened)
        {
            WorkspaceMode = WorkspaceMode.Cad;
        }

        return opened;
    }

    /// <summary>
    /// CAD → JOB: primjena izmjene. Prepisivanje zamjenjuje geometriju iste pozicije (<c>Part.Id</c>, klasifikacija, tehnologija i količina
    /// ostaju); nova pozicija pita klasifikaciju (dijalog) kao svaka nova pozicija. Oboje je JEDAN korak povijesti; potom se prelazi u JOB.
    /// </summary>
    private async Task<bool> CommitCadEditAsync(Guid partId, CadEditSaveChoice choice, string path, string name)
    {
        var item = _job.Parts.FirstOrDefault(p => p.Part.Id == partId);
        if (item is null)
        {
            await _messages.ShowAsync(
                "Spremanje u JOB",
                "Izvorna pozicija više ne postoji u JOB-u. Spremi crtež kao novi crtež u mapu ili ga dodaj u JOB kao novu poziciju.")
                .ConfigureAwait(true);
            return false;
        }

        try
        {
            if (choice == CadEditSaveChoice.OverwritePosition)
            {
                var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
                var fileName = name + ".dxf";
                _undoCoordinator.Transaction(() => _job.ReplaceOrConvertPartGeometry(item, fileName, bytes));
                _selection.SelectItem(item.Part);
                StatusText = $"Pozicija \"{name}\" ažurirana iz CAD-a.";
            }
            else
            {
                // Svaka nova pozicija pita klasifikaciju (stroj, materijal, debljina, količina); odustanak = ostaje u CAD-u.
                ImportClassification? classification = null;
                if (_importDialog is not null)
                {
                    classification = await _importDialog.AskAsync().ConfigureAwait(true);
                    if (classification is null)
                    {
                        return false;
                    }
                }

                (PartItemViewModel Item, bool IsNew) result = (item, false);
                _undoCoordinator.Transaction(() =>
                {
                    result = _job.AddPartCopyOf(item, path, name);
                    if (result.IsNew && classification is not null)
                    {
                        _job.ClassifyImportedParts([result.Item], classification);
                    }
                });
                _selection.SelectItem(result.Item.Part);
                StatusText = result.IsNew
                    ? $"Nova pozicija \"{name}\" dodana iz CAD-a."
                    : $"Isti crtež već postoji u JOB-u kao \"{result.Item.Name}\" — nova pozicija nije dodana.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Spremanje izmjene pozicije iz CAD-a u JOB nije uspjelo.");
            await _messages.ShowAsync("Spremanje u JOB nije uspjelo", ex.Message).ConfigureAwait(true);
            return false;
        }

        WorkspaceMode = WorkspaceMode.Job;
        return true;
    }

    /// <summary>„Dodaj crtež u JOB": privremeno izvezeni crtež iz CAD-a postaje nova pozicija (i kad je JOB prazan), uz uobičajenu klasifikaciju.</summary>
    private Task AddCadDrawingAsync(string path)
        => SendFilesToJobCoreAsync([path], recordProvenance: false);
}
