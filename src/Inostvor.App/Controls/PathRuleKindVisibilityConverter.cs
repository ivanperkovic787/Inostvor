using Inostvor.Core.Model.Toolpath;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-040 A-5: PathRuleKind → Visibility po ConverterParameteru (naziv vrste). Za prikaz MALE SKICE
/// koncepta uz pravilo (krug / oštar kut) — vidljiva je samo skica koja odgovara odabranom tipu.
/// </summary>
public sealed partial class PathRuleKindVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is PathRuleKind kind && parameter is string name
           && string.Equals(kind.ToString(), name, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
