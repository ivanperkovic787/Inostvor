using netDxf;
using netDxf.Entities;
using Inostvor.Import.Common;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16a, §12.16b): povezuje netDxf <see cref="Spline"/> sa sirovim zapisom
/// (<see cref="DxfPeriodicSplineIndex"/>) po pravilima P1–P5, P6′, P7′. Odbija SAMO konkretno nejednoznačno ili neispravno;
/// nikad ne nagađa par i nikad ne vraća netDxf geometriju za prepoznati periodični zapis.
/// <c>null</c> iz <see cref="Resolve"/> = današnji put (netDxf podaci, bez promjene).
/// </summary>
internal sealed class PeriodicSplineResolver
{
    private const string InvalidPrefix = "Periodični SPLINE: izvorni podaci nečitljivi ili neispravni (";
    private const string InvalidSuffix = ") — preskočen.";

    private readonly DxfPeriodicSplineIndex _index;
    private readonly HashSet<string> _netHandles;
    private readonly List<RawSplineRecord> _unpaired;
    private readonly HashSet<(int Degree, string Layer)> _unpairedKeys;

    public PeriodicSplineResolver(DxfPeriodicSplineIndex index, IEnumerable<Spline> netSplines)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(netSplines);
        _index = index;
        _netHandles = new HashSet<string>(netSplines.Select(s => s.Handle).OfType<string>(), StringComparer.OrdinalIgnoreCase);

        // P6′: periodični zapisi bez JEDNOZNAČNOG para: bez handlea, handle bez para u netDxf dokumentu, ili dvostruki handle
        // (P5 — tada netDxf može drugu kopiju preimenovati, pa ona ne smije proći današnjim putem: ključ za P7′b).
        _unpaired = index.IsAvailable
            ? index.Records
                .Where(r => r.Periodic && (r.Handle is null || !_netHandles.Contains(r.Handle) || index.ByHandle[r.Handle].Count > 1))
                .OrderBy(r => r.Order)
                .ToList()
            : [];
        _unpairedKeys = _unpaired.Where(r => r.Degree is not null)
            .Select(r => (r.Degree!.Value, (r.Layer ?? "0").ToUpperInvariant()))
            .ToHashSet();
    }

    /// <summary>Sakuplja netDxf splineove crteža i svih definicija blokova (INSERT-i dijele objekt bloka).</summary>
    public static List<Spline> CollectSplines(DxfDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Entities.All.OfType<Spline>()
            .Concat(doc.Blocks.SelectMany(b => b.Entities.OfType<Spline>()))
            .Distinct()
            .ToList();
    }

    /// <summary>P1–P5, P7′ za jedan netDxf spline. <c>null</c> = današnji put.</summary>
    public CadEntity? Resolve(Spline spline, string? handle, string? layerName, bool frozen, bool visible, CadPoint3 normal, string typeName)
    {
        ArgumentNullException.ThrowIfNull(spline);
        CadRejected Reject(string reason)
            => new(handle, layerName, frozen, visible, normal, typeName, InvalidPrefix + reason + InvalidSuffix);

        if (!_index.IsAvailable)
        {
            // Bez sirovih podataka: netDxf-ov periodični zapis je dokazano mogao biti preoblikovan (S1) — odbija se;
            // ostalo ide današnjim putem.
            return spline.IsClosedPeriodic ? Reject("izvorni podaci nedostupni: " + _index.FailureReason) : null;
        }

        if (handle is null || !_index.ByHandle.TryGetValue(handle, out var matches))
        {
            // P7′: bez para u indeksu — odbija se samo uz konkretnu dvosmislenost.
            if (spline.IsClosedPeriodic)
            {
                return Reject("izvorni podaci nedostupni");
            }

            return _unpairedKeys.Contains((spline.Degree, (layerName ?? "0").ToUpperInvariant()))
                ? Reject("moguć par nepovezanog periodičnog zapisa (isti stupanj i sloj)")
                : null;
        }

        if (matches.Count != 1)
        {
            return Reject("dvostruki handle"); // P5
        }

        var raw = matches[0];
        if (!raw.Periodic)
        {
            // P2: neperiodičan — današnji put; proturječje s netDxf-om se ne nagađa.
            return spline.IsClosedPeriodic ? Reject("proturječni podaci (netDxf periodičan, zapis nije)") : null;
        }

        if (raw.Degree != spline.Degree || !string.Equals(raw.Layer ?? "0", layerName ?? "0", StringComparison.OrdinalIgnoreCase))
        {
            return Reject("povezivanje nejednoznačno (stupanj/sloj)"); // P4
        }

        if (raw.Problem is not null)
        {
            return Reject(raw.Problem); // V-DXF
        }

        // P3: sirovi standardni zapis, zatvoren po zastavici (bit 1 provjeren u čitaču).
        return new CadSpline(handle, layerName, frozen, visible, normal, typeName,
            raw.Degree!.Value, raw.Knots, raw.Points, raw.Weights, CadClosure.Closed, CadClosureSource.SourceFlag);
    }

    /// <summary>P6′: odbijeni nepovezani periodični zapisi (redom datoteke), za kraj dokumenta.</summary>
    public IEnumerable<CadEntity> UnpairedRejections(Func<string, (bool Frozen, bool Visible)> layerState)
    {
        ArgumentNullException.ThrowIfNull(layerState);
        foreach (var r in _unpaired)
        {
            var layer = r.Layer ?? "0";
            var (frozen, visible) = layerState(layer);
            yield return new CadRejected(r.Handle, layer, frozen, visible, new CadPoint3(0, 0, 1), "Spline",
                "Periodični SPLINE bez jednoznačnog para — preskočen.");
        }
    }
}
