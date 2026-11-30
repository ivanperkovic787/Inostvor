using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Komponira SheetProgram po limu (ADR-012): za svaki placement uzme toolpath dijela (lookup po
/// PartId — NEOVISNO o redoslijedu ulaza), transformira na poziciju i doda kao operaciju.
/// Redoslijed operacija = redoslijed placementa. Statistika lima je AGREGAT operacija.
/// </summary>
public sealed class SheetProgramComposer : ISheetProgramComposer
{
    private readonly IToolpathTransformService _transform;

    public SheetProgramComposer(IToolpathTransformService transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        _transform = transform;
    }

    public IReadOnlyList<SheetProgram> Compose(NestingLayout layout, IReadOnlyList<PartResult> parts)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(parts);

        var byPart = parts.ToDictionary(p => p.PartId);
        var programs = new List<SheetProgram>();

        foreach (var sheet in layout.Sheets)
        {
            var operations = new List<ISheetOperation>();

            // Sigurnosno pravilo: komad u rupi drugog komada reže se PRIJE tog komada (inače otpadni komad lima
            // s gostima padne). Vrijedi za svaku strategiju redoslijeda.
            var ordered = GuestsBeforeHosts.Apply(sheet.Placements, byPart);
            foreach (var placement in ordered)
            {
                if (!byPart.TryGetValue(placement.PartId, out var result))
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant($"Placement referencira dio bez rezultata: {placement.PartId}."));
                }

                foreach (var toolpath in result.Toolpaths)
                {
                    operations.Add(new PlacementOperation
                    {
                        PlacementId = placement.Id,
                        Toolpath = _transform.Transform(toolpath.Program, placement),
                    });
                }
            }

            programs.Add(new SheetProgram
            {
                SheetId = sheet.Id,
                Placements = ordered,
                Operations = operations,

                // C: nul-točka se SAMO PRENOSI iz rasporeda. Composer je ne tumači i ne primjenjuje —
                // operacije ostaju u koordinatama lima, a pomak radi tek post pri emisiji.
                WorkOrigin = sheet.WorkOrigin,
                WorkRotationDegrees = sheet.WorkRotationDegrees,

                // N4b: statistika iz STVARNOG lanca po limu, ne zbroj po-operacijskih statistika.
                //
                // Zbrajanje je brojalo lokalne brze pomake svakog dijela — a oni kreću iz ishodišta TOG dijela,
                // pa su na limu izmišljeni: stroj ondje nikad nije bio. Istodobno nijedan stvarni prijelaz s
                // komada na komad nije bio uračunat. Mjereno na stvarnom limu (14 komada, 288 sekvenci):
                // nedostajalo je 3 479.8 mm, odnosno 21.8 % brzog hoda.
                //
                // Post ovu statistiku ispisuje u zaglavlje programa, pa je to bila i brojka koju operater čita.
                // `SheetToolpathBuilder` je JEDINO mjesto s tim izračunom — dijeli ga s putanjom na ekranu.
                Statistics = SheetToolpathBuilder.Aggregate(operations),
            });
        }

        return programs;
    }
}
