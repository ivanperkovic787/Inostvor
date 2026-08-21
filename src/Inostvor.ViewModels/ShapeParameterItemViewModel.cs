using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Abstractions;

namespace Inostvor.ViewModels;

/// <summary>
/// Jedan uredivi parametar oblika u Properties panelu (ADR-017 A4): metapodaci iz
/// <see cref="ShapeParameterDefinition"/> (naziv, jedinica, raspon) + živa numerička vrijednost.
/// Promjena <see cref="Value"/> (commit iz NumberBox-a) javlja se roditelju koji regenerira dio.
/// </summary>
public sealed partial class ShapeParameterItemViewModel : ObservableObject
{
    private readonly Action<ShapeParameterItemViewModel>? _onCommit;

    public ShapeParameterItemViewModel(
        ShapeParameterDefinition definition, double value, Action<ShapeParameterItemViewModel>? onCommit = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        _value = value;
        _onCommit = onCommit;
    }

    public ShapeParameterDefinition Definition { get; }

    public string Key => Definition.Key;

    public string DisplayName => Definition.DisplayName;

    /// <summary>Jedinica za prikaz ("mm", "°"); prazno ako nema.</summary>
    public string Unit => Definition.Unit ?? "";

    /// <summary>Donja granica za NumberBox (−∞ ako nije zadana).</summary>
    public double Minimum => Definition.Min ?? double.NegativeInfinity;

    /// <summary>Gornja granica za NumberBox (+∞ ako nije zadana).</summary>
    public double Maximum => Definition.Max ?? double.PositiveInfinity;

    [ObservableProperty]
    private double _value;

    partial void OnValueChanged(double value) => _onCommit?.Invoke(this);
}
