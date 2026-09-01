using Inostvor.Core.Model.Geometry;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3.4: opcija za ComboBox uvjeta „Vrsta" — <see cref="Value"/> <c>null</c> znači „Bilo koja"
/// (uvjet se NE primjenjuje). Prikazne oznake žive u VM-u (ne u XAML converterima), pa je izbor determinističan
/// i testabilan; XAML samo veže <see cref="Label"/> i vraća <see cref="Value"/>.
/// </summary>
public sealed record ContourKindOption(string Label, ContourKind? Value);

/// <summary>ADR-045 A-8.3.4: opcija za ComboBox uvjeta „Oblik"; <c>null</c> = „Bilo koji" (uvjet se ne primjenjuje).</summary>
public sealed record ContourShapeOption(string Label, ContourShape? Value);
