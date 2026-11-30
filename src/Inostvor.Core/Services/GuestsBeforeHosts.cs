using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Sigurnosno pravilo redoslijeda rezanja na limu: komad koji leži u RUPI drugog komada (gost) uvijek se reže
/// PRIJE tog komada (domaćina).
///
/// Zašto: kad se domaćin reže prvi, njegov unutarnji rez odvaja otpadni komad lima koji nosi goste, pa pada ili
/// se pomiče i gosti se režu na krivom mjestu (ili ih baklja pogodi u zraku). Pravilo vrijedi bez obzira na
/// odabranu strategiju redoslijeda — strategije ostaju slobodne za sve ostalo, a ovo je jedino ograničenje.
///
/// Stabilno: poredak koji je zadala strategija mijenja se samo koliko je nužno. Svaki gost se ubacuje točno
/// ispred svojeg domaćina (rekurzivno, pa vrijedi i za gosta u rupi gosta u rupi).
/// </summary>
internal static class GuestsBeforeHosts
{
    public static IReadOnlyList<Placement> Apply(
        IReadOnlyList<Placement> placements,
        IReadOnlyDictionary<Guid, PartResult> resultsByPart)
    {
        ArgumentNullException.ThrowIfNull(placements);
        ArgumentNullException.ThrowIfNull(resultsByPart);

        if (placements.Count < 2)
        {
            return placements;
        }

        // Rupe svakog komada u koordinatama lima (samo komadi koji ih imaju mogu biti domaćini).
        var holes = new Dictionary<Guid, List<Contour>>();
        var probes = new Dictionary<Guid, Point2>();
        foreach (var placement in placements)
        {
            if (!resultsByPart.TryGetValue(placement.PartId, out var result) || result.Contours.Count == 0)
            {
                continue;
            }

            var transform = new PlacementTransform(placement);

            var outer = result.Contours.FirstOrDefault(c => c.Kind == ContourKind.Outer) ?? result.Contours[0];
            if (outer.Polyline.Count > 0)
            {
                probes[placement.Id] = transform.Apply(outer.Polyline[0].StartPoint);
            }

            var own = result.Contours.Where(c => c.Kind == ContourKind.Hole).Select(c => transform.Apply(c)).ToList();
            if (own.Count > 0)
            {
                holes[placement.Id] = own;
            }
        }

        if (holes.Count == 0)
        {
            return placements;
        }

        // gosti[domaćin] = komadi čija je probna točka unutar neke rupe domaćina.
        var guests = new Dictionary<Guid, List<Placement>>();
        foreach (var host in placements)
        {
            if (!holes.TryGetValue(host.Id, out var hostHoles))
            {
                continue;
            }

            foreach (var candidate in placements)
            {
                if (candidate.Id == host.Id || !probes.TryGetValue(candidate.Id, out var probe))
                {
                    continue;
                }

                if (hostHoles.Any(hole => PointInPolygon.Contains(hole.Polyline, probe)))
                {
                    if (!guests.TryGetValue(host.Id, out var list))
                    {
                        list = [];
                        guests[host.Id] = list;
                    }

                    list.Add(candidate);
                }
            }
        }

        if (guests.Count == 0)
        {
            return placements;
        }

        var ordered = new List<Placement>(placements.Count);
        var done = new HashSet<Guid>();
        var visiting = new HashSet<Guid>();

        void Emit(Placement placement)
        {
            if (done.Contains(placement.Id) || !visiting.Add(placement.Id))
            {
                return;   // već ispisan ili ciklus (zaštita; geometrijski nije moguć)
            }

            if (guests.TryGetValue(placement.Id, out var inside))
            {
                foreach (var guest in inside)
                {
                    Emit(guest);
                }
            }

            visiting.Remove(placement.Id);
            if (done.Add(placement.Id))
            {
                ordered.Add(placement);
            }
        }

        foreach (var placement in placements)
        {
            Emit(placement);
        }

        return ordered;
    }
}
