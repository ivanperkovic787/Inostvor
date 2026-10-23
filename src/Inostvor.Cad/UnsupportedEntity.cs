namespace Inostvor.Cad;

/// <summary>
/// Entitet iz izvornog crteža koji CAD NE MODELIRA vjerno (ADR-048 §1a t. 2). Evidentira se, nikad se ne odbacuje tiho.
/// </summary>
/// <param name="TypeName">DXF naziv tipa (npr. REGION, SPLINE, HATCH, INSERT).</param>
/// <param name="Layer">Sloj iz izvornika (ili "?" ako nije pročitan).</param>
/// <param name="Handle">DXF handle (kod 5) ako postoji.</param>
/// <param name="Reason">Kratko obrazloženje za korisnika.</param>
public sealed record UnsupportedEntity(string TypeName, string Layer, string? Handle, string Reason);

/// <summary>Sažetak nepodržanih entiteta po tipu — za upozorenje korisniku.</summary>
public sealed record UnsupportedTypeCount(string TypeName, int Count);
