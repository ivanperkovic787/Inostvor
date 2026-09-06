namespace Inostvor.Core.Abstractions;

/// <summary>
/// Apstrakcija dijaloga poruka (potvrda/obavijest) — servisni seam za komande UI-a
/// (ADR-013 rev.2, načelo #5). Drži ViewModele/providere testabilnima: potvrdu brisanja i
/// slične interakcije mockamo, a konkretna WinUI implementacija (ContentDialog) živi u App sloju.
/// </summary>
public interface IMessageService
{
    /// <summary>Pita korisnika za potvrdu (OK/Odustani); vraća true ako je potvrđeno.</summary>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>Prikazuje obavijest (jedan gumb).</summary>
    Task ShowAsync(string title, string message);

    /// <summary>
    /// Nalaz 6.2: pita što učiniti s nespremljenim promjenama prije destruktivne radnje
    /// (zatvaranje aplikacije, novi projekt, otvaranje drugog projekta).
    ///
    /// Zaseban od <see cref="ConfirmAsync"/> jer ima TRI ishoda; guranje trećeg stanja u <c>bool</c> značilo bi
    /// da „Odustani" i „Odbaci" izgledaju isto pozivatelju, a razlika među njima je upravo ono što čuva rad.
    /// </summary>
    Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string title, string message);
}
