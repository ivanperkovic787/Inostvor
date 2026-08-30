using Inostvor.Core.Model.Toolpath;
using Microsoft.UI.Xaml.Data;

namespace Inostvor.App.Controls;

/// <summary>ADR-040 A-7.2b: RuleScope → ljudska oznaka za ComboBox („Sve konture" / „Rupe" / „Vanjske" / „Otvorene").</summary>
public sealed partial class RuleScopeLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is RuleScope scope
            ? scope switch
            {
                RuleScope.All => "Sve konture",
                RuleScope.Hole => "Rupe",
                RuleScope.Outer => "Vanjske",
                RuleScope.Open => "Otvorene",
                _ => "Sve konture",
            }
            : "";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
