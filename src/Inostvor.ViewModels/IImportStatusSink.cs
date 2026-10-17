using Inostvor.Core.Model.Import;

namespace Inostvor.ViewModels;

/// <summary>
/// R3-E2b (R3-D21): primatelj sažetka uvoza za statusnu traku. Uvoz kroz Explorer („Dodaj crtež") javlja isti sažetak
/// preskočenih entiteta kao uvoz kroz alatnu traku — korisnik ne smije zaključiti da je uvoz prošao bez upozorenja.
/// Implementira ga <see cref="MainViewModel"/> (vlasnik statusne trake).
/// </summary>
internal interface IImportStatusSink
{
    void ReportImported(IReadOnlyList<ImportedDrawing> imports);
}

/// <summary>Jedan uvezeni crtež: putanja i rezultat uvoza.</summary>
internal sealed record ImportedDrawing(string Path, ImportResult Result);
