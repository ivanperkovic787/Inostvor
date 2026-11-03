using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Traka „Object Properties” (kao AutoCAD): boja, tip i debljina linije. Bez odabira izbornici pokazuju i mijenjaju ZADANA svojstva
/// novih objekata (ByLayer na početku); s odabirom pokazuju zajednička svojstva odabranih objekata i mijenjaju njih (jedan Undo).
/// Zadana svojstva primjenjuju se na objekte nastale naredbama crtanja.
/// </summary>
public sealed partial class CadViewerViewModel
{
    // Predložak zadanih svojstava: ista pretvorba teksta kao u Properties (CadGeneralProperties), pa vrijede ista pravila unosa.
    private CadEntity _barStyle = new CadLine(0, CadDocument.DefaultLayerName, new CadPoint(0, 0), new CadPoint(1, 0));

    private bool BarShowsSelection => _document is not null && _selection.Count > 0 && CanChangeLayer;

    /// <summary>Retci COLOR, LINETYPE i LINEWEIGHT trake svojstava: vrijednost (zajednička ili prazna) i ponuđene vrijednosti.</summary>
    public IReadOnlyList<CadGeneralPropertyRow> ObjectBarProperties
    {
        get
        {
            var layers = (IEnumerable<CadLayer>?)_document?.Layers ?? [];
            var selected = BarShowsSelection ? SelectedEntities() : [];

            string Common(Func<CadEntity, string> get)
            {
                if (selected.Length == 0)
                {
                    return get(_barStyle);
                }

                var values = selected.Select(get).Distinct(StringComparer.Ordinal).Take(2).ToList();
                return values.Count == 1 ? values[0] : string.Empty;
            }

            var entities = (_document?.Entities ?? []).Concat([_barStyle]);
            var linetypes = new List<string> { "ByLayer", "Continuous" };
            foreach (var name in layers.Select(l => l.Linetype).Concat(entities.Select(e => e.Linetype)))
            {
                if (CadEntityStyle.CanonicalLinetype(name) is { } canonical && !linetypes.Contains(canonical, StringComparer.Ordinal))
                {
                    linetypes.Add(canonical);
                }
            }

            return
            [
                new(CadGeneralProperties.ColorKey, "Boja", Common(CadGeneralProperties.ColorText), CadGeneralProperties.ColorOptionsFor(layers, entities), true),
                new(CadGeneralProperties.LinetypeKey, "Tip linije", Common(CadGeneralProperties.LinetypeText), linetypes, false),
                new(CadGeneralProperties.LineweightKey, "Debljina linije", Common(CadGeneralProperties.LineweightText), CadGeneralProperties.LineweightOptions, false),
            ];
        }
    }

    /// <summary>
    /// Postavlja boju, tip ili debljinu s trake: odabranim objektima (ako ih ima i nema naredbe), inače zadano svojstvo novih objekata.
    /// Vraća razlog odbijanja ili <c>null</c>.
    /// </summary>
    public string? SetObjectBarProperty(string key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        if (_document is null)
        {
            return "Nema otvorenog crteža.";
        }

        if (BarShowsSelection)
        {
            var reason = SetSelectionGeneralProperty(key, text);
            Raise(nameof(ObjectBarProperties));
            return reason;
        }

        var (updated, error) = CadGeneralProperties.Apply(key, _barStyle, text);
        if (updated is null)
        {
            Log(error!);
            InquiryText = error!;
            Raise(nameof(ObjectBarProperties));
            return error;
        }

        _barStyle = updated;
        Log(string.Create(CultureInfo.InvariantCulture, $"Zadano za nove objekte: {key} = {text}"));
        Raise(nameof(ObjectBarProperties));
        return null;
    }

    /// <summary>Objekti nastali naredbom crtanja nose zadanu boju, tip i debljinu linije trake (samo ono što je još ByLayer; kote ne).</summary>
    private CadToolEdit WithObjectDefaults(CadTool tool, CadToolEdit edit)
    {
        if (Array.IndexOf(DrawToolNames, tool.Name) < 0
            || (_barStyle.Color == CadEntity.ByLayerColor
                && string.Equals(_barStyle.Linetype, CadEntity.ByLayerLinetype, StringComparison.Ordinal)
                && _barStyle.Lineweight == CadEntity.ByLayerLineweight))
        {
            return edit;
        }

        CadEntity Style(CadEntity e)
            => e is CadDimension
                ? e
                : e with
                {
                    Color = e.Color == CadEntity.ByLayerColor ? _barStyle.Color : e.Color,
                    Linetype = string.Equals(e.Linetype, CadEntity.ByLayerLinetype, StringComparison.Ordinal) ? _barStyle.Linetype : e.Linetype,
                    Lineweight = e.Lineweight == CadEntity.ByLayerLineweight ? _barStyle.Lineweight : e.Lineweight,
                };

        return edit with { Add = [.. edit.Add.Select(Style)], Replace = [.. edit.Replace.Select(Style)] };
    }
}
