using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>Odjeljak „Općenito” u Properties: boja, tip linije, mjerilo tipa linije i debljina odabranih objekata (sloj ima vlastiti izbornik).</summary>
public sealed partial class CadViewerViewModel
{
    /// <summary>Retci „Općenito” za odabrane objekte (prazno kad nema odabira). Vrijednost je zajednička ili prazna kad se objekti razlikuju.</summary>
    public IReadOnlyList<CadGeneralPropertyRow> SelectionGeneralProperties
    {
        get
        {
            var entities = SelectedEntities();
            if (entities.Length == 0)
            {
                return [];
            }

            string Common(Func<CadEntity, string> get)
            {
                var values = entities.Select(get).Distinct(StringComparer.Ordinal).Take(2).ToList();
                return values.Count == 1 ? values[0] : string.Empty;
            }

            return
            [
                new(CadGeneralProperties.ColorKey, "Boja", Common(CadGeneralProperties.ColorText), CadGeneralProperties.ColorOptionsFor(_document?.Layers ?? [], _document?.Entities), true),
                new(CadGeneralProperties.LinetypeKey, "Tip linije", Common(CadGeneralProperties.LinetypeText), CadGeneralProperties.LinetypeOptions, false),
                new(CadGeneralProperties.LtScaleKey, "Mjerilo tipa linije", Common(CadGeneralProperties.LtScaleText), [], true),
                new(CadGeneralProperties.LineweightKey, "Debljina linije", Common(CadGeneralProperties.LineweightText), CadGeneralProperties.LineweightOptions, false),
                .. CadGeneralProperties.WidthRows(entities, _widthSegment),
            ];
        }
    }

    /// <summary>Segment (od 1) čije se širine uređuju u Properties kad je odabrana točno jedna polilinija.</summary>
    private int _widthSegment = 1;

    /// <summary>Postavlja svojstvo „Općenito” (COLOR, LINETYPE, LTSCALE, LINEWEIGHT) svim odabranim objektima na otključanim slojevima: jedan Undo. Vraća razlog odbijanja ili <c>null</c>.</summary>
    public string? SetSelectionGeneralProperty(string key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        if (_document is not { } doc || !CanChangeLayer)
        {
            return "Svojstva se ne mogu promijeniti: nema odabira ili je naredba u tijeku.";
        }

        if (key == CadGeneralProperties.SegmentKey)
        {
            // Izbor segmenta nije izmjena crteža: samo pomiče prikaz širina na drugi segment (bez koraka Undo).
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var chosen) || chosen < 1)
            {
                const string BadSegment = "Segment mora biti cijeli broj od 1 nadalje.";
                InquiryText = BadSegment;
                Raise(nameof(SelectionGeneralProperties));
                return BadSegment;
            }

            _widthSegment = chosen;
            Raise(nameof(SelectionGeneralProperties));
            return null;
        }

        var changed = new List<CadEntity>();
        foreach (var entity in SelectedEntities())
        {
            if (doc.FindLayer(entity.Layer) is not { Locked: false })
            {
                continue;
            }

            var (updated, error) = CadGeneralProperties.Apply(key, entity, text, _widthSegment);
            if (updated is null)
            {
                Log(error!);
                InquiryText = error!;
                Raise(nameof(SelectionGeneralProperties));
                return error;
            }

            if (updated != entity)
            {
                changed.Add(updated);
            }
        }

        if (changed.Count == 0)
        {
            Raise(nameof(SelectionGeneralProperties));
            return null;
        }

        var description = string.Create(CultureInfo.InvariantCulture, $"{key}: {changed.Count} objekata");
        if (!CommitToolEdit(new CadToolEdit([], [], changed, description), selectAdded: false))
        {
            return "Izmjena nije primijenjena.";
        }

        Log(description);
        return null;
    }
}
