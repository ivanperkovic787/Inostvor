using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>QSELECT po uzoru na AutoCAD (područje, svojstvo, operator, uključi/isključi) i postavke SELECTSIMILAR.</summary>
public sealed partial class CadViewerViewModel
{
    /// <summary>Svojstva koja SELECTSIMILAR podudara s odabranim objektom (zadano sva).</summary>
    public CadSelectSimilarProperties SelectSimilarSettings { get; set; } =
        CadSelectSimilarProperties.Color | CadSelectSimilarProperties.Layer | CadSelectSimilarProperties.Linetype | CadSelectSimilarProperties.Lineweight;

    /// <summary>Svojstva po kojima je moguć Quick Select, ovisno o vrsti objekta (<c>null</c> = sve vrste).</summary>
    public static IReadOnlyList<CadQuickSelectProperty> QuickSelectProperties(string? typeName)
    {
        List<CadQuickSelectProperty> list =
        [
            CadQuickSelectProperty.Layer,
            CadQuickSelectProperty.Color,
            CadQuickSelectProperty.Linetype,
            CadQuickSelectProperty.Lineweight,
            CadQuickSelectProperty.Area,
        ];
        if (typeName is null || string.Equals(typeName, "CIRCLE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(typeName, "ARC", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(CadQuickSelectProperty.Radius);
        }

        return list;
    }

    /// <summary>Vrste objekata u trenutnom odabiru (za Quick Select područja „Current selection"), sortirano.</summary>
    public IReadOnlyList<string> QuickSelectTypesInSelection()
        => [.. SelectedEntities().Select(e => e.TypeName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Quick Select po upitu: filtrira cijeli crtež ili trenutni odabir (vidljivi, otključani slojevi), uključuje ili isključuje podudarne
    /// objekte i zamjenjuje ili dopunjuje odabir. Vraća broj odabranih objekata.
    /// </summary>
    public int QuickSelect(CadQuickSelectQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_document is null)
        {
            return 0;
        }

        IEnumerable<CadEntity> scope = query.ApplyToCurrentSelection ? SelectedEntities() : _document.Entities;
        var ids = new List<int>();
        foreach (var entity in scope)
        {
            var layer = _document.FindLayer(entity.Layer);
            if (layer is { Visible: false } or { Locked: true } or { Frozen: true })
            {
                continue;
            }

            if (query.Matches(entity, layer) != query.Exclude)
            {
                ids.Add(entity.Id);
            }
        }

        if (query.AppendToSelection)
        {
            ids.AddRange(_selection.Ids);
        }

        _selection.Set(ids.Distinct());
        OnSelectionChanged();
        Log(FormattableString.Invariant($"QSELECT: odabrano {_selection.Count}"));
        return _selection.Count;
    }
}
