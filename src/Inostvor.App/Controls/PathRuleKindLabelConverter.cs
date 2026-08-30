using Inostvor.Core.Model.Toolpath;
using Microsoft.UI.Xaml.Data;

namespace Inostvor.App.Controls;

/// <summary>ADR-040 A-5: PathRuleKind → ljudska oznaka za ComboBox („Mali krug" / „Oštar kut"), bez P1/P2.</summary>
public sealed partial class PathRuleKindLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is PathRuleKind kind
            ? kind switch
            {
                PathRuleKind.SmallCircle => "Mali krug",
                PathRuleKind.SharpCorner => "Oštar kut",
                PathRuleKind.SmallHole => "Mali otvor",
                _ => "Pravilo",
            }
            : "";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
