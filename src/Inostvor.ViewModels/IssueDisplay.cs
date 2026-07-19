using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;

namespace Inostvor.ViewModels;

/// <summary>Prikazni omotač prijedloga popravka (ADR-007). RC1: samo prikaz, V2: Apply gumb.</summary>
public sealed record SuggestionDisplay(RepairKind Kind, string Title, string Description)
{
    public static SuggestionDisplay From(GeometryRepairSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return new SuggestionDisplay(suggestion.Kind, TitleFor(suggestion.Kind), suggestion.Description);
    }

    private static string TitleFor(RepairKind kind) => kind switch
    {
        RepairKind.BridgeIslands => "Premosti otoke jednim rezom",
        RepairKind.MergeIslands => "Sjedini otoke",
        RepairKind.WidenChannelToKerf => "Proširi na širinu kerfa",
        RepairKind.RemoveTinyHole => "Ukloni sitni detalj",
        RepairKind.ReplaceWithSingleSlot => "Zamijeni jednim prorezom",
        RepairKind.ExcludeFromCutting => "Isključi iz reza",
        _ => kind.ToString(),
    };
}

/// <summary>
/// Prikazni omotač nalaza za listu u UI-ju. Nalazi Manufacturing Reviewa
/// (ADR-007) uz osnovni nalaz nose i prijedloge popravka.
/// </summary>
public sealed record IssueDisplay(ValidationIssue Issue, IReadOnlyList<SuggestionDisplay> Suggestions)
{
    public IssueDisplay(ValidationIssue issue) : this(issue, []) { }

    public string Header => Issue.ContourId >= 0
        ? FormattableString.Invariant($"{SeverityLabel} · {Issue.Code} · kontura #{Issue.ContourId}")
        : FormattableString.Invariant($"{SeverityLabel} · {Issue.Code}");

    public string Message => Issue.Message;

    public bool HasSuggestions => Suggestions.Count > 0;

    private string SeverityLabel => Issue.Severity switch
    {
        ValidationSeverity.Error => "GREŠKA",
        ValidationSeverity.Warning => "UPOZORENJE",
        _ => "INFO",
    };
}
