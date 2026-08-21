namespace Inostvor.Core.Model.Geometry;

/// <summary>
/// Identitet konture (ADR-024). Value object oko trenutačnog cjelobrojnog Id-a
/// (<see cref="Contour.Id"/>) — uveden odmah da kasnija promjena sheme identiteta
/// (npr. „Outer-0"/„Hole-2"/GUID) ne traži migraciju polja koja ga referenciraju.
/// </summary>
public readonly record struct ContourId(int Value);
