namespace Inostvor.ViewModels.Cad;

/// <summary>Redak Properties panela CAD-a: naslov skupine (<see cref="IsHeader"/>) ili par naziv–vrijednost. Samo prikaz.</summary>
public sealed record CadPropertyRow(string Name, string Value, bool IsHeader = false);
