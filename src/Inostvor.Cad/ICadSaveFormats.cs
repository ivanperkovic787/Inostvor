namespace Inostvor.Cad;

/// <summary>
/// Neobavezno proširenje <see cref="ICadDocumentSaver"/>: popis ekstenzija (npr. ".dxf", ".dwg") koje saver zna zapisati. Sučelje za odabir
/// putanje nudi samo te formate; saver bez ovog sučelja zapisuje isključivo DXF.
/// </summary>
public interface ICadSaveFormats
{
    IReadOnlyList<string> SaveExtensions { get; }
}
