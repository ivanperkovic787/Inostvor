using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-049: postavke „komad u rupi" u <see cref="NestingProfile.Settings"/> (bez promjene oblika profila, pa stari projekti
/// ostaju identični). Zadano ISKLJUČENO; minimalna uporabiva širina prostora zadano 20 mm.
/// </summary>
public static class PartInHoleSettings
{
    internal const string EnabledKey = "nesting.partInHole";

    internal const string MinSizeKey = "nesting.partInHole.minMm";

    private const double DefaultMinSize = 20.0;

    /// <summary>Je li smještaj komada u rupe uključen. Bez ključa = isključeno.</summary>
    public static bool IsEnabled(NestingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Settings.TryGetValue(EnabledKey, out var value) && value == "1";
    }

    /// <summary>Minimalna uporabiva širina prostora za smještaj [mm]; neispravna ili nepostojeća vrijednost daje 20.</summary>
    public static double MinSizeMm(NestingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Settings.TryGetValue(MinSizeKey, out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) && value > 0.0
            ? value
            : DefaultMinSize;
    }

    /// <summary>Kopija profila s uključenom/isključenom opcijom.</summary>
    public static NestingProfile WithEnabled(NestingProfile profile, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return With(profile, EnabledKey, enabled ? "1" : "0");
    }

    /// <summary>Kopija profila s novom minimalnom veličinom [mm]; vrijednost mora biti konačna i veća od nule.</summary>
    public static NestingProfile WithMinSizeMm(NestingProfile profile, double minMm)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!double.IsFinite(minMm) || minMm <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(minMm), minMm, "Minimalna veličina rupe mora biti veća od nule.");
        }

        return With(profile, MinSizeKey, minMm.ToString("R", CultureInfo.InvariantCulture));
    }

    private static NestingProfile With(NestingProfile profile, string key, string value)
    {
        var settings = new Dictionary<string, string>(profile.Settings, StringComparer.Ordinal) { [key] = value };
        return profile with { Settings = settings };
    }
}

/// <summary>Pozicija koja se smije smjestiti u rupe: geometrija i broj preostalih komada.</summary>
public sealed class PartInHoleCandidate(Guid partId, IReadOnlyList<Contour> contours, int remaining)
{
    public Guid PartId { get; } = partId;

    public IReadOnlyList<Contour> Contours { get; } = contours ?? throw new ArgumentNullException(nameof(contours));

    public int Remaining { get; } = remaining;
}

/// <summary>Ishod <see cref="PartInHoleFiller"/>: novi redoslijed rezanja lima i koliko je čega smješteno.</summary>
public sealed class PartInHoleResult
{
    internal PartInHoleResult(
        IReadOnlyList<Placement> placements,
        int placedTotal,
        IReadOnlyDictionary<Guid, int> placedByPart,
        bool budgetExhausted,
        IReadOnlyCollection<Guid>? movedIds = null,
        IReadOnlyCollection<Guid>? hostIds = null,
        int gapPlaced = 0)
    {
        Placements = placements;
        PlacedTotal = placedTotal;
        PlacedByPart = placedByPart;
        BudgetExhausted = budgetExhausted;
        MovedIds = movedIds ?? [];
        HostIds = hostIds ?? [];
        GapPlaced = gapPlaced;
    }

    /// <summary>Koliko je od <see cref="PlacedTotal"/> smješteno u slobodne praznine između komada (ne u rupe).</summary>
    public int GapPlaced { get; }

    /// <summary>Relocate: <see cref="Placement.Id"/> komada koji su premješteni u rupe.</summary>
    public IReadOnlyCollection<Guid> MovedIds { get; }

    /// <summary>Relocate: <see cref="Placement.Id"/> domaćina čije su rupe dobile komade.</summary>
    public IReadOnlyCollection<Guid> HostIds { get; }

    /// <summary>Cijeli novi redoslijed rezanja lima: svaki smješteni komad stoji PRIJE komada u čijoj je rupi.</summary>
    public IReadOnlyList<Placement> Placements { get; }

    /// <summary>Koliko je novih komada smješteno u rupe.</summary>
    public int PlacedTotal { get; }

    /// <summary>Smješteno po poziciji (<see cref="Placement.PartId"/>).</summary>
    public IReadOnlyDictionary<Guid, int> PlacedByPart { get; }

    /// <summary>Pretraga je stala na granici broja provjera (rezultat je valjan, ali možda nepotpun).</summary>
    public bool BudgetExhausted { get; }
}

/// <summary>
/// ADR-049: smješta preostale komade u rupe već postavljenih komada.
///
/// <para><b>Valjanost</b> svakog kandidata odlučuje isključivo <see cref="PlacedMetal.Overlaps"/> (pravi oblik, even-odd preko
/// obrisa i rupa) uz razmak <see cref="NestedSheet.PartSpacingMm"/> prema SVIM komadima lima
/// (<see cref="PlacedMetal.MinimumDistance"/>). Rešetka položaja je samo generator kandidata.</para>
///
/// <para><b>Pravila prve verzije:</b> više komada u istoj rupi je dopušteno (svaki novi se provjerava prema već smještenima);
/// bez rekurzije — domaćini su isključivo komadi koji su već bili na limu, rupe novosmještenih komada se ne koriste;
/// rupa je kandidat samo ako je njezin najmanji gabarit umanjen za razmak s obje strane ≥ minimalne veličine;
/// REDOSLIJED REZANJA: smješteni komad ide PRIJE domaćina (unutarnje se reže prije vanjskog).</para>
/// </summary>
public static class PartInHoleFiller
{
    /// <summary>Gornja granica provjera kandidata po pozivu — pretraga je deterministična, bez mjerenja vremena.</summary>
    private const int MaxEvaluations = 20_000;

    /// <summary>Relocate: proračun po komadu (da jedan neuspješan komad ne potroši sve) i ukupni strop.</summary>
    private const int RelocatePerPartLimit = 6_000;

    private const int RelocateTotalLimit = 150_000;

    /// <summary>
    /// Udubine imaju VLASTITI proračun (okvir domaćina je velik pa jedno područje troši tisuće pokušaja; zajednički limit bi
    /// komadu dopustio isprobati tek 1–2 područja): po komadu i ukupno po pozivu. Deterministično, bez mjerenja vremena.
    /// </summary>
    private const int PocketPerPartLimit = 8_000;

    private const int PocketTotalLimit = 60_000;

    private const int MaxStepsPerAxis = 40;

    /// <summary>Praznine: gornja granica provjera po komadu i ukupno po pozivu (deterministično, bez mjerenja vremena).</summary>
    private const int GapEvaluationsPerUnit = 30_000;

    private const int GapEvaluationsTotal = 400_000;

    private const double Eps = 1e-6;

    /// <param name="sheet">Lim s postavljenim komadima (redoslijed rezanja je <see cref="NestedSheet.Placements"/>).</param>
    /// <param name="contoursByPart">Konture svake pozicije koja se pojavljuje na limu (domaćini).</param>
    /// <param name="candidates">Pozicije koje se smiju smjestiti, s preostalim brojem komada.</param>
    /// <param name="rotations">Dopuštene rotacije [°], po preferenciji.</param>
    /// <param name="minHoleMm">Minimalna uporabiva širina prostora za smještaj [mm] (nakon razmaka).</param>
    /// <param name="usable">Korisna ploha lima; <c>null</c> = bez dodatne provjere izlaska.</param>
    /// <param name="includeGaps">
    /// Uz rupe traži i slobodne praznine između postavljenih komada (i uz rub lima). Komad koji ne stane u rupu pokušava se
    /// smjestiti u prazninu; rezultat je i dalje valjan samo ako ne siječe nijedan komad i drži razmak. Zahtijeva <paramref name="usable"/>.
    /// Komadi u prazninama režu se NA KRAJU (nemaju domaćina).
    /// </param>
    public static PartInHoleResult Fill(
        NestedSheet sheet,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contoursByPart,
        IReadOnlyList<PartInHoleCandidate> candidates,
        IReadOnlyList<double> rotations,
        double minHoleMm,
        Aabb? usable,
        bool includeGaps = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contoursByPart);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(rotations);

        var spacing = Math.Max(0.0, sheet.PartSpacingMm);
        var innerSpacing = sheet.HoleSpacingMm;
        var inserted = new Dictionary<Guid, List<Placement>>();
        var placedByPart = new Dictionary<Guid, int>();
        var metals = new List<PlacedMetal>(sheet.Placements.Count + 8);
        var holes = new List<(Guid HostId, Region Region)>();

        foreach (var host in sheet.Placements)
        {
            if (!contoursByPart.TryGetValue(host.PartId, out var contours))
            {
                continue;
            }

            metals.Add(PlacedMetal.From(host, contours));
            foreach (var region in FreeRegions(new PlacementTransform(host), contours, innerSpacing, minHoleMm))
            {
                holes.Add((host.Id, region));
            }
        }

        // Najmanja rupa prva (tijesnije uklapanje); izjednačenje zadržava redoslijed rezanja domaćina.
        var orderedHoles = holes.Select((h, i) => (h.HostId, Box: h.Region.Box, h.Region.Pocket, h.Region.FreeArea, Index: i))
            .OrderBy(h => h.Pocket)
            .ThenBy(h => h.Box.Width * h.Box.Height)
            .ThenBy(h => h.Index)
            .ToList();

        // Veći komadi prvi (FFD po gabaritu), svaki komad zasebno.
        var units = new List<PartInHoleCandidate>();
        foreach (var candidate in candidates.OrderByDescending(c => AreaAtZero(c.Contours)))
        {
            for (var i = 0; i < candidate.Remaining; i++)
            {
                units.Add(candidate);
            }
        }

        var evaluations = 0;
        var pocketEvaluations = 0;
        var gapEvaluations = 0;
        var exhausted = false;
        var total = 0;
        var gapTotal = 0;
        var appended = new List<Placement>();
        var noGapFor = new HashSet<Guid>();   // pozicija koja nigdje ne stane ne stane ni sljedeći put (komadi se samo dodaju)

        foreach (var unit in units)
        {
            if (exhausted)
            {
                break;
            }

            var placed = false;
            var unitArea = OuterArea(unit.Contours);
            foreach (var hole in orderedHoles)
            {
                bool hitBudget;
                (Placement Placement, PlacedMetal Metal)? found;
                if (hole.Pocket)
                {
                    // Udubina: vlastiti proračun, a komad veći od slobodne površine okvira ne može stati.
                    if (pocketEvaluations >= PocketTotalLimit || unitArea > hole.FreeArea)
                    {
                        continue;
                    }

                    found = TryPlaceInHole(
                        sheet, unit, hole.Box, rotations, innerSpacing, usable, metals, PocketTotalLimit, ref pocketEvaluations, out hitBudget, spacing);
                    if (found is null)
                    {
                        continue;
                    }
                }
                else
                {
                    found = TryPlaceInHole(
                        sheet, unit, hole.Box, rotations, innerSpacing, usable, metals, MaxEvaluations, ref evaluations, out hitBudget, spacing);
                    exhausted |= hitBudget;
                    if (found is null)
                    {
                        if (exhausted)
                        {
                            break;
                        }

                        continue;
                    }
                }

                if (!inserted.TryGetValue(hole.HostId, out var list))
                {
                    inserted[hole.HostId] = list = [];
                }

                list.Add(found.Value.Placement);
                metals.Add(found.Value.Metal);
                placedByPart[unit.PartId] = placedByPart.GetValueOrDefault(unit.PartId) + 1;
                total++;
                placed = true;
                break;
            }

            if (placed || exhausted || !includeGaps || usable is not { } plate || noGapFor.Contains(unit.PartId))
            {
                continue;
            }

            var gap = TryPlaceInGap(sheet, unit, rotations, spacing, plate, metals, ref gapEvaluations, out var gapBudget);
            exhausted |= gapBudget && gapEvaluations >= GapEvaluationsTotal;
            if (gap is null)
            {
                noGapFor.Add(unit.PartId);
                continue;
            }

            appended.Add(gap.Value.Placement);
            metals.Add(gap.Value.Metal);
            placedByPart[unit.PartId] = placedByPart.GetValueOrDefault(unit.PartId) + 1;
            total++;
            gapTotal++;
        }

        var ordered = new List<Placement>(sheet.Placements.Count + total);
        foreach (var existing in sheet.Placements)
        {
            if (inserted.TryGetValue(existing.Id, out var before))
            {
                ordered.AddRange(before);
            }

            ordered.Add(existing);
        }

        ordered.AddRange(appended);
        return new PartInHoleResult(ordered, total, placedByPart, exhausted, gapPlaced: gapTotal);
    }

    /// <summary>
    /// Premješta VEĆ postavljene komade u rupe drugih komada (automatski dio „Komad u rupi"). Premještaju se samo komadi koji
    /// nisu zaključani, nisu zrcaljeni, u svojoj rupi nemaju drugi komad i već nisu u rupi. Najveći prvi; komad zadržava svoj
    /// <see cref="Placement.Id"/>. Ishod: <see cref="PartInHoleResult.PlacedTotal"/> = broj premještenih komada.
    /// </summary>
    public static PartInHoleResult Relocate(
        NestedSheet sheet,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contoursByPart,
        IReadOnlyList<double> rotations,
        double minHoleMm,
        Aabb? usable,
        IReadOnlyCollection<Guid>? immovableIds = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contoursByPart);
        ArgumentNullException.ThrowIfNull(rotations);

        var spacing = Math.Max(0.0, sheet.PartSpacingMm);
        var innerSpacing = sheet.HoleSpacingMm;
        var metalOf = new Dictionary<Guid, PlacedMetal>();
        var holes = new List<(Guid HostId, Aabb Box, int Index, bool Pocket, double FreeArea, bool Fresh)>();
        var hostsWithHoles = new HashSet<Guid>();

        foreach (var host in sheet.Placements)
        {
            if (!contoursByPart.TryGetValue(host.PartId, out var contours))
            {
                continue;
            }

            metalOf[host.Id] = PlacedMetal.From(host, contours);
            foreach (var region in FreeRegions(new PlacementTransform(host), contours, innerSpacing, minHoleMm))
            {
                holes.Add((host.Id, region.Box, holes.Count, region.Pocket, region.FreeArea, false));

            }
        }

        // Domaćin čija prava rupa VEĆ sadrži komad se NE premješta (komadi u njegovoj rupi režu se prije njega). Komad s
        // PRAZNOM rupom (prirubnica, ušica…) smije u rupu drugog komada — inače okviri ostaju prazni čim svi sitni komadi
        // imaju rupe (nalaz s probe). Rupe i udubine premještenog komada tada prestaju vrijediti (vidi preskakanje niže).
        foreach (var hole in holes.Where(h => !h.Pocket))
        {
            if (metalOf.Any(kv => kv.Key != hole.HostId && hole.Box.Contains(kv.Value.Bounds)))
            {
                hostsWithHoles.Add(hole.HostId);
            }
        }

        // Prvo prave rupe (najmanja prva), tek onda udubine.
        var orderedHoles = holes.OrderBy(h => h.Pocket).ThenBy(h => h.Box.Width * h.Box.Height).ThenBy(h => h.Index).ToList();
        var candidates = sheet.Placements
            .Where(p => !p.LockedByUser
                && (immovableIds is null || !immovableIds.Contains(p.Id))
                && p.Mirror == MirrorMode.None
                && metalOf.ContainsKey(p.Id)
                && !hostsWithHoles.Contains(p.Id)
                && !holes.Any(h => !h.Pocket && h.HostId != p.Id && h.Box.Contains(metalOf[p.Id].Bounds)))
            .OrderByDescending(p => metalOf[p.Id].Bounds.Width * metalOf[p.Id].Bounds.Height)
            .ToList();

        var relocated = new Dictionary<Guid, Placement>();
        var inserted = new Dictionary<Guid, List<Placement>>();
        var placedByPart = new Dictionary<Guid, int>();
        var evaluations = 0;
        var pocketEvaluations = 0;
        var exhausted = false;

        foreach (var candidate in candidates)
        {
            if (exhausted)
            {
                break;
            }

            var unit = new PartInHoleCandidate(candidate.PartId, contoursByPart[candidate.PartId], 1);
            var unitArea = OuterArea(unit.Contours);
            var perCandidate = 0;
            var perCandidatePocket = 0;
            var holesBudgetHit = false;
            var pocketsBudgetHit = false;
            var others = metalOf.Where(kv => kv.Key != candidate.Id).Select(kv => kv.Value).ToList();

            foreach (var hole in orderedHoles)
            {
                if (hole.HostId == candidate.Id || (!hole.Fresh && relocated.ContainsKey(hole.HostId)))
                {
                    continue;
                }

                if (hole.Pocket
                    ? pocketsBudgetHit || pocketEvaluations + perCandidatePocket >= PocketTotalLimit || unitArea > hole.FreeArea
                    : holesBudgetHit)
                {
                    continue;
                }

                bool budgetHit;
                var found = hole.Pocket
                    ? TryPlaceInHole(
                        sheet, unit, hole.Box, rotations, innerSpacing, usable, others, PocketPerPartLimit, ref perCandidatePocket, out budgetHit, spacing)
                    : TryPlaceInHole(
                        sheet, unit, hole.Box, rotations, innerSpacing, usable, others, RelocatePerPartLimit, ref perCandidate, out budgetHit, spacing);
                if (found is null)
                {
                    if (budgetHit)
                    {
                        // Ovom komadu je proračun (rupa odnosno udubina) potrošen; ostali komadi imaju vlastiti.
                        if (hole.Pocket)
                        {
                            pocketsBudgetHit = true;
                        }
                        else
                        {
                            holesBudgetHit = true;
                        }
                    }

                    continue;
                }

                var moved = found.Value.Placement with { Id = candidate.Id };
                relocated[candidate.Id] = moved;
                metalOf[candidate.Id] = PlacedMetal.From(moved, unit.Contours);
                if (!inserted.TryGetValue(hole.HostId, out var list))
                {
                    inserted[hole.HostId] = list = [];
                }

                list.Add(moved);
                placedByPart[candidate.PartId] = placedByPart.GetValueOrDefault(candidate.PartId) + 1;

                // Premješteni komad nosi svoje rupe i udubine NA NOVO MJESTO: komadi koji slijede (manji) smiju u njih, a rupe na
                // starom mjestu ostaju preskočene. Bez toga sitni komadi završe u većoj rupi domaćina (npr. okvira), a ne u
                // tijesnoj rupi prirubnice koja je u istom prolazu preseljena.
                var fresh = FreeRegions(new PlacementTransform(moved), unit.Contours, innerSpacing, minHoleMm).ToList();
                if (fresh.Count > 0)
                {
                    foreach (var region in fresh)
                    {
                        holes.Add((candidate.Id, region.Box, holes.Count, region.Pocket, region.FreeArea, true));
                    }

                    orderedHoles = holes.OrderBy(h => h.Pocket).ThenBy(h => h.Box.Width * h.Box.Height).ThenBy(h => h.Index).ToList();
                }

                break;
            }

            evaluations += perCandidate;
            pocketEvaluations += perCandidatePocket;
            exhausted |= evaluations > RelocateTotalLimit;
        }

        var ordered = new List<Placement>(sheet.Placements.Count);
        foreach (var existing in sheet.Placements)
        {
            // Komadi umetnuti u udubinu domaćina koji je poslije i sam premješten ostaju na mjestu starog domaćina.
            if (inserted.TryGetValue(existing.Id, out var before))
            {
                ordered.AddRange(before);
            }

            if (relocated.ContainsKey(existing.Id))
            {
                continue;
            }

            ordered.Add(existing);
        }

        return new PartInHoleResult(ordered, relocated.Count, placedByPart, exhausted, [.. relocated.Keys], [.. inserted.Keys]);
    }

    /// <summary>
    /// Redoslijed rezanja: svaki komad koji leži u rupi drugog komada ide PRIJE tog komada (najmanja obuhvatna rupa je
    /// domaćin; unutarnji među sobom i ostali zadržavaju zatečeni poredak). Bez komada u rupama vraća isti poredak.
    /// </summary>
    public static IReadOnlyList<Placement> InnerBeforeHost(
        NestedSheet sheet,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contoursByPart)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contoursByPart);

        var holes = new List<(Guid HostId, Aabb Box)>();
        foreach (var host in sheet.Placements)
        {
            if (!contoursByPart.TryGetValue(host.PartId, out var contours))
            {
                continue;
            }

            var transform = new PlacementTransform(host);
            foreach (var contour in contours)
            {
                if (contour.Kind == ContourKind.Hole && contour.Polyline.Count > 0)
                {
                    holes.Add((host.Id, BoxOf(transform.Apply(contour))));
                }
            }
        }

        var innerOf = new Dictionary<Guid, List<Placement>>();
        var isInner = new HashSet<Guid>();
        foreach (var piece in sheet.Placements)
        {
            // Gabarit iz geometrije, ne iz zapisanog BoundingBox-a (izvedeni podatak može biti zastario).
            if (!contoursByPart.TryGetValue(piece.PartId, out var pieceContours))
            {
                continue;
            }

            var pieceBox = PlacedMetal.From(piece, pieceContours).Bounds;
            var best = holes
                .Where(h => h.HostId != piece.Id && h.Box.Contains(pieceBox))
                .OrderBy(h => h.Box.Width * h.Box.Height)
                .Select(h => ((Guid HostId, Aabb Box)?)h)
                .FirstOrDefault();
            if (best is null)
            {
                continue;
            }

            if (!innerOf.TryGetValue(best.Value.HostId, out var list))
            {
                innerOf[best.Value.HostId] = list = [];
            }

            list.Add(piece);
            isInner.Add(piece.Id);
        }

        if (innerOf.Count == 0)
        {
            return sheet.Placements;
        }

        var ordered = new List<Placement>(sheet.Placements.Count);
        var emitted = new HashSet<Guid>();

        void Emit(Placement p)
        {
            if (!emitted.Add(p.Id))
            {
                return;
            }

            if (innerOf.TryGetValue(p.Id, out var inner))
            {
                foreach (var i in inner)
                {
                    Emit(i);
                }
            }

            ordered.Add(p);
        }

        foreach (var p in sheet.Placements)
        {
            if (!isInner.Contains(p.Id))
            {
                Emit(p);
            }
        }

        // Ciklus (komad čiji je domaćin njegov unutarnji) ne postoji u geometriji, ali ništa ne smije nestati.
        foreach (var p in sheet.Placements)
        {
            Emit(p);
        }

        return ordered;
    }

    /// <summary>
    /// Praznine: kandidatski položaji su lijevi/donji rub lima i položaji uz rubove postavljenih komada (desno/iznad s razmakom te
    /// lijevo/ispod s razmakom i veličinom komada), pa se prazan prostor između komada nalazi i kad je puno manji od koraka rešetke.
    /// Redoslijed je (Y, X) kao i kod rupa; valjanost opet odlučuje <see cref="IsValid"/> (pravi oblik + razmak prema SVIM komadima).
    /// </summary>
    private static (Placement Placement, PlacedMetal Metal)? TryPlaceInGap(
        NestedSheet sheet,
        PartInHoleCandidate unit,
        IReadOnlyList<double> rotations,
        double spacing,
        Aabb plate,
        List<PlacedMetal> metals,
        ref int totalEvaluations,
        out bool hitBudget)
    {
        hitBudget = false;
        var unitEvaluations = 0;
        (Placement Placement, PlacedMetal Metal)? best = null;

        foreach (var rotation in rotations)
        {
            var probe = new Placement { PartId = unit.PartId, SheetId = sheet.Id, RotationDegrees = rotation };
            if (PlacementOrientation.Bounds(probe, unit.Contours) is not { } box)
            {
                continue;
            }

            var maxX = plate.MaxX - box.Width;
            var maxY = plate.MaxY - box.Height;
            if (maxX < plate.MinX - Eps || maxY < plate.MinY - Eps)
            {
                continue;
            }

            var xs = AxisCandidates(plate.MinX, maxX, spacing, box.Width, metals, horizontal: true);
            var ys = AxisCandidates(plate.MinY, maxY, spacing, box.Height, metals, horizontal: false);

            (Placement Placement, PlacedMetal Metal)? found = null;
            foreach (var y in ys)
            {
                foreach (var x in xs)
                {
                    if (unitEvaluations >= GapEvaluationsPerUnit || totalEvaluations >= GapEvaluationsTotal)
                    {
                        hitBudget = true;
                        return best;
                    }

                    unitEvaluations++;
                    totalEvaluations++;
                    var placement = MoveToKnownBounds(probe, box, new Point2(x, y));
                    var metal = PlacedMetal.From(placement, unit.Contours);
                    if (IsValid(metal, plate, spacing, metals))
                    {
                        found = (placement, metal);
                        break;
                    }
                }

                if (found is not null)
                {
                    break;
                }
            }

            if (found is { } hit && (best is null || Smaller(hit.Placement.BoundingBox, best.Value.Placement.BoundingBox)))
            {
                best = hit;
            }
        }

        return best;
    }

    private static List<double> AxisCandidates(
        double min, double max, double spacing, double size, List<PlacedMetal> metals, bool horizontal)
    {
        var raw = new List<double>(metals.Count * 2 + 2) { min, max };
        foreach (var metal in metals)
        {
            var lo = horizontal ? metal.Bounds.MinX : metal.Bounds.MinY;
            var hi = horizontal ? metal.Bounds.MaxX : metal.Bounds.MaxY;
            raw.Add(hi + spacing);
            raw.Add(lo - spacing - size);
        }

        raw.Sort();
        var result = new List<double>(raw.Count);
        foreach (var value in raw)
        {
            if (value < min - Eps || value > max + Eps)
            {
                continue;
            }

            var clamped = Math.Clamp(value, min, Math.Max(min, max));
            if (result.Count == 0 || clamped - result[^1] > Eps)
            {
                result.Add(clamped);
            }
        }

        return result;
    }

    private static (Placement Placement, PlacedMetal Metal)? TryPlaceInHole(
        NestedSheet sheet,
        PartInHoleCandidate unit,
        Aabb hole,
        IReadOnlyList<double> rotations,
        double spacing,
        Aabb? usable,
        List<PlacedMetal> metals,
        int limit,
        ref int evaluations,
        out bool hitBudget,
        double? outerSpacing = null)
    {
        hitBudget = false;
        var ax0 = hole.MinX + spacing;
        var ay0 = hole.MinY + spacing;
        var ax1 = hole.MaxX - spacing;
        var ay1 = hole.MaxY - spacing;

        (Placement Placement, PlacedMetal Metal)? best = null;

        foreach (var rotation in rotations)
        {
            var probe = new Placement { PartId = unit.PartId, SheetId = sheet.Id, RotationDegrees = rotation };
            if (PlacementOrientation.Bounds(probe, unit.Contours) is not { } box)
            {
                continue;
            }

            if (box.Width > (ax1 - ax0) + Eps || box.Height > (ay1 - ay0) + Eps)
            {
                continue;
            }

            // Prvi valjani po (Y, X) za ovu rotaciju; između rotacija pobjeđuje manji (Y, X), izjednačenje raniji kut.
            var found = FirstValid(probe, unit, box, (ax0, ay0, ax1, ay1), spacing, usable, metals, limit, ref evaluations, out var budget, outerSpacing);
            if (found is { } hit && (best is null || Smaller(hit.Placement.BoundingBox, best.Value.Placement.BoundingBox)))
            {
                best = hit;
            }

            if (budget)
            {
                hitBudget = true;
                return best;
            }
        }

        return best;
    }

    private static (Placement Placement, PlacedMetal Metal)? FirstValid(
        Placement probe,
        PartInHoleCandidate unit,
        Aabb box,
        (double X0, double Y0, double X1, double Y1) area,
        double spacing,
        Aabb? usable,
        List<PlacedMetal> metals,
        int limit,
        ref int evaluations,
        out bool hitBudget,
        double? outerSpacing = null)
    {
        hitBudget = false;
        foreach (var y in Steps(area.Y0, area.Y1 - box.Height, box.Height))
        {
            foreach (var x in Steps(area.X0, area.X1 - box.Width, box.Width))
            {
                if (++evaluations > limit)
                {
                    hitBudget = true;
                    return null;
                }

                var placement = MoveToKnownBounds(probe, box, new Point2(x, y));
                var metal = PlacedMetal.From(placement, unit.Contours);
                if (IsValid(metal, usable, spacing, metals, outerSpacing))
                {
                    return (placement, metal);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Isto što <see cref="PlacementOrientation.MoveTo"/> (ISTE operacije istim redom, pa bit-identičan rezultat), ali s već
    /// poznatim gabaritom probe-a (<paramref name="bounds"/> = <see cref="PlacementOrientation.Bounds"/> od <paramref name="probe"/>).
    /// <c>MoveTo</c> bi ga za svaki pokušaj ponovno izračunao transformacijom CIJELE geometrije komada, a on je isti za sve pokušaje.
    /// </summary>
    private static Placement MoveToKnownBounds(Placement probe, Aabb bounds, Point2 corner)
    {
        var dx = corner.X - bounds.MinX;
        var dy = corner.Y - bounds.MinY;

        return probe with
        {
            Position = new Point2(probe.Position.X + dx, probe.Position.Y + dy),
            BoundingBox = new Aabb(bounds.MinX + dx, bounds.MinY + dy, bounds.MaxX + dx, bounds.MaxY + dy),
        };
    }

    /// <summary>
    /// <paramref name="spacing"/> = razmak prema komadu čiji je gabarit u odnosu „unutar" (rupa/udubina domaćina); prema SVIM
    /// ostalim komadima vrijedi <paramref name="outerSpacing"/> (puni razmak lima) kad je zadan. Isto pravilo koristi i oznaka
    /// povrede razmaka (S1), pa komad u rupi više ne završi 9 mm od susjeda izvan domaćina (S1 ga tada označi narančastim).
    /// </summary>
    private static bool IsValid(PlacedMetal candidate, Aabb? usable, double spacing, List<PlacedMetal> metals, double? outerSpacing = null)
    {
        if (usable is { } plot && !plot.Contains(candidate.Bounds))
        {
            return false;
        }

        var cb = candidate.Bounds;
        foreach (var other in metals)
        {
            var ob = other.Bounds;
            var need = outerSpacing is { } outer && !(ob.Contains(cb) || cb.Contains(ob)) ? Math.Max(outer, spacing) : spacing;

            // Brzo odbacivanje: gabariti dalji od razmaka ne mogu ni sjeći ni biti preblizu.
            if (ob.MinX > cb.MaxX + need || ob.MaxX < cb.MinX - need
                || ob.MinY > cb.MaxY + need || ob.MaxY < cb.MinY - need)
            {
                continue;
            }

            if (candidate.Overlaps(other))
            {
                return false;
            }

            if (need > 0.0 && candidate.MinimumDistance(other, need) < need - Eps)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Položaji lijevog/donjeg ruba: od <paramref name="from"/> do <paramref name="to"/>, uvijek uključujući krajeve.</summary>
    private static IEnumerable<double> Steps(double from, double to, double size)
    {
        if (to < from - Eps)
        {
            yield break;
        }

        to = Math.Max(to, from);
        var span = to - from;
        if (span <= Eps)
        {
            yield return from;
            yield break;
        }

        var step = Math.Max(1.0, size / 6.0);

        // Najmanje 2 podintervala: uz uzak prozor (komad gotovo ispunjava rupu) rubni položaji su zbog tesselacije kružnica
        // često za djelić milimetra preblizu stijenki, a jedini valjan je SREDINA prozora (podloška Ø56 u rupi Ø75).
        var count = Math.Min(MaxStepsPerAxis, Math.Max(2, (int)Math.Ceiling(span / step)));
        for (var i = 0; i < count; i++)
        {
            yield return from + (span * i / count);
        }

        yield return to;
    }

    private static bool Smaller(Aabb a, Aabb b)
    {
        if (Math.Abs(a.MinY - b.MinY) > Eps)
        {
            return a.MinY < b.MinY;
        }

        return a.MinX < b.MinX - Eps;
    }

    /// <summary>
    /// Najveći omjer površine vanjske konture i površine njezina okvira do kojeg se komad smatra UDUBLJENIM (potkova, „C", trokut).
    /// Kvadrat/krug ga ne dostižu (1,0 odnosno 0,785), pa kompaktni komadi ne postaju „domaćini".
    /// </summary>
    private const double PocketMaxFillRatio = 0.7;

    /// <summary>
    /// Područja domaćina u koja se smije smjestiti manji komad: (1) svaka rupa (kontura tipa Hole) dovoljno široka nakon razmaka;
    /// (2) UDUBINE — okvir vanjske konture izrazito udubljenog komada (potkova, slovo C, trokut). Udubina nije rupa i glavni
    /// NFP slagač je ne vidi (prati samo vanjski obris zabranjenog područja), pa je ovdje obrađuje isti točni test preklapanja kao i
    /// rupe: komad je valjan samo ako ne siječe nijedan postavljeni komad i drži razmak, pa je slobodan prostor unutar okvira udubina.
    /// </summary>
    /// <summary>Proračun po paru (komad, područje) u mjerenju: velikodušan, ali ograničen da mjerenje ne traje beskonačno.</summary>
    private const int MeasurePerPairLimit = 20_000;

    private const int MeasureTotalLimit = 2_000_000;

    /// <summary>
    /// DIJAGNOSTIKA (ne mijenja raspored): nad gotovim rasporedom mjeri koliko bi se komada moglo dodatno uklopiti u rupe i
    /// udubine drugih komada uz zadani razmak. Razlikuje (A) geometrijski slobodnu površinu područja, (B) površinu komada koji
    /// STVARNO stanu (točna provjera preklapanja i razmaka, pohlepno, najveći prvi, bez ograničenja proračuna Relocate) i
    /// (C) površinu koja je već iskorištena. Ne koristi se u proizvodnji.
    /// </summary>
    public static string MeasureMissed(
        NestedSheet sheet,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contoursByPart,
        IReadOnlyList<double> rotations,
        double minHoleMm,
        Aabb? usable,
        Func<Guid, string>? nameOf = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contoursByPart);
        ArgumentNullException.ThrowIfNull(rotations);

        string Name(Guid partId) => nameOf?.Invoke(partId) ?? partId.ToString("N")[..6];
        var inv = CultureInfo.InvariantCulture;
        var spacing = Math.Max(0.0, sheet.PartSpacingMm);
        var innerSpacing = sheet.HoleSpacingMm;
        var metalOf = new Dictionary<Guid, PlacedMetal>();
        var areaOf = new Dictionary<Guid, double>();
        var regions = new List<(Guid HostId, Guid PartId, Aabb Box, bool Pocket, double Area)>();
        var hostsWithHoles = new HashSet<Guid>();

        foreach (var host in sheet.Placements)
        {
            if (!contoursByPart.TryGetValue(host.PartId, out var contours))
            {
                continue;
            }

            metalOf[host.Id] = PlacedMetal.From(host, contours);
            areaOf[host.Id] = OuterArea(contours);
            var transform = new PlacementTransform(host);
            foreach (var contour in contours)
            {
                if (contour.Kind != ContourKind.Hole || contour.Polyline.Count == 0)
                {
                    continue;
                }

                var moved = transform.Apply(contour);
                var box = BoxOf(moved);
                if (Math.Min(box.Width, box.Height) - (2.0 * innerSpacing) >= minHoleMm)
                {
                    regions.Add((host.Id, host.PartId, box, false, Math.Abs(PolygonArea(moved))));
                    hostsWithHoles.Add(host.Id);
                }
            }

            foreach (var region in FreeRegions(transform, contours, innerSpacing, minHoleMm))
            {
                if (region.Pocket)
                {
                    regions.Add((host.Id, host.PartId, region.Box, true, region.FreeArea));
                }
            }
        }

        var used = new double[regions.Count];
        var insideSome = new HashSet<Guid>();
        for (var i = 0; i < regions.Count; i++)
        {
            foreach (var p in sheet.Placements)
            {
                if (p.Id == regions[i].HostId || !metalOf.TryGetValue(p.Id, out var m))
                {
                    continue;
                }

                if (regions[i].Box.Contains(m.Bounds))
                {
                    used[i] += areaOf[p.Id];
                    insideSome.Add(p.Id);
                }
            }
        }

        var totalPieceArea = areaOf.Values.Sum();
        var geomTotal = regions.Sum(r => r.Area);
        var occupied = used.Sum();

        // Pohlepno: najveći komadi prvi, u područja po istom redoslijedu kao u Relocate (prave rupe, pa udubine; manja prva).
        var order = Enumerable.Range(0, regions.Count)
            .OrderBy(i => regions[i].Pocket)
            .ThenBy(i => regions[i].Box.Width * regions[i].Box.Height)
            .ToList();
        var candidates = sheet.Placements
            .Where(p => !p.LockedByUser && p.Mirror == MirrorMode.None && metalOf.ContainsKey(p.Id)
                && !hostsWithHoles.Contains(p.Id) && !insideSome.Contains(p.Id))
            .OrderByDescending(p => areaOf[p.Id])
            .ToList();

        var movedPieces = new List<(Placement Piece, int Region)>();
        var movedHosts = new HashSet<Guid>();
        var evaluations = 0;
        var budgetPairs = 0;
        var capped = false;
        var neverFits = 0;
        foreach (var candidate in candidates)
        {
            if (evaluations >= MeasureTotalLimit)
            {
                capped = true;
                break;
            }

            var unit = new PartInHoleCandidate(candidate.PartId, contoursByPart[candidate.PartId], 1);
            var others = metalOf.Where(kv => kv.Key != candidate.Id).Select(kv => kv.Value).ToList();
            var fitted = false;
            foreach (var i in order)
            {
                var region = regions[i];
                if (region.HostId == candidate.Id
                    || (region.Pocket && movedHosts.Contains(region.HostId))
                    || areaOf[candidate.Id] > region.Area - used[i])
                {
                    continue;
                }

                var pair = 0;
                var found = TryPlaceInHole(
                    sheet, unit, region.Box, rotations, innerSpacing, usable, others, MeasurePerPairLimit, ref pair, out var hit, spacing);
                evaluations += pair;
                if (hit)
                {
                    budgetPairs++;
                }

                if (found is null)
                {
                    continue;
                }

                used[i] += areaOf[candidate.Id];
                metalOf[candidate.Id] = found.Value.Metal;
                movedPieces.Add((candidate, i));
                movedHosts.Add(candidate.Id);
                fitted = true;
                break;
            }

            if (!fitted)
            {
                neverFits++;
            }
        }

        var movedArea = movedPieces.Sum(m => areaOf[m.Piece.Id]);
        var minX = metalOf.Values.Min(m => m.Bounds.MinX);
        var maxX = metalOf.Values.Max(m => m.Bounds.MaxX);
        var minY = metalOf.Values.Min(m => m.Bounds.MinY);
        var maxY = metalOf.Values.Max(m => m.Bounds.MaxY);
        var width = usable is { } u ? u.Width : maxX - minX;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Create(inv, $"=== Mjerenje zatvorenih udubina i rupa (razmak {spacing:0.##} mm, min. prostor {minHoleMm:0.##} mm) ==="));
        sb.AppendLine(string.Create(inv, $"Komada na limu: {sheet.Placements.Count}; zbroj površina komada: {totalPieceArea / 100.0:0} cm2; zauzeti raspon Y: {maxY - minY:0} mm, širina plohe: {width:0} mm."));
        sb.AppendLine(string.Create(inv, $"Područja (prave rupe + udubine): {regions.Count} (rupa {regions.Count(r => !r.Pocket)}, udubina {regions.Count(r => r.Pocket)})."));
        sb.AppendLine(string.Create(inv, $"A) geometrijski slobodna površina područja: {geomTotal / 100.0:0} cm2; već iskorišteno (C): {occupied / 100.0:0} cm2 ({(geomTotal > 0 ? occupied / geomTotal * 100.0 : 0):0.#} %)."));
        sb.AppendLine(string.Create(inv, $"B) komadi koji bi dodatno STVARNO stali uz razmak: {movedPieces.Count} komada, {movedArea / 100.0:0} cm2 = {(totalPieceArea > 0 ? movedArea / totalPieceArea * 100.0 : 0):0.#} % svih komada; iskoristivost B/(A-C) = {(geomTotal - occupied > 0 ? movedArea / (geomTotal - occupied) * 100.0 : 0):0.#} %."));
        sb.AppendLine(string.Create(inv, $"Gornja procjena skraćenja lima (B / širina): {(width > 0 ? movedArea / width : 0):0} mm od ukupno {maxY - minY:0} mm."));
        sb.AppendLine(string.Create(inv, $"Kandidata za premještaj (izvan područja): {candidates.Count}; nigdje ne staje: {neverFits}. Provjera: {evaluations}; parova na granici proračuna: {budgetPairs}{(capped ? "; PREKINUTO na ukupnoj granici" : string.Empty)}."));
        sb.AppendLine("--- Propušteni komadi (komad -> područje) ---");
        foreach (var m in movedPieces.OrderByDescending(m => areaOf[m.Piece.Id]).Take(40))
        {
            var r = regions[m.Region];
            sb.AppendLine(string.Create(inv, $"  {Name(m.Piece.PartId)} ({areaOf[m.Piece.Id] / 100.0:0.#} cm2) -> {(r.Pocket ? "udubina" : "rupa")} u {Name(r.PartId)} (površina {r.Area / 100.0:0.#} cm2)"));
        }

        sb.AppendLine("--- Najveća područja po preostaloj geometrijskoj površini ---");
        foreach (var i in Enumerable.Range(0, regions.Count).OrderByDescending(i => regions[i].Area - used[i]).Take(15))
        {
            var r = regions[i];
            var fits = movedPieces.Count(m => m.Region == i);
            sb.AppendLine(string.Create(inv, $"  {(r.Pocket ? "udubina" : "rupa")} u {Name(r.PartId)}: površina {r.Area / 100.0:0.#} cm2, preostalo {(r.Area - used[i]) / 100.0:0.#} cm2, okvir {r.Box.Width:0}x{r.Box.Height:0} mm, dodatno stalo: {fits}"));
        }

        return sb.ToString();
    }

    private readonly record struct Region(Aabb Box, bool Pocket, double FreeArea);

    private static IEnumerable<Region> FreeRegions(
        PlacementTransform transform, IReadOnlyList<Contour> contours, double spacing, double minHoleMm)
    {
        Aabb? outerBox = null;
        var outerArea = 0.0;
        foreach (var contour in contours)
        {
            if (contour.Polyline.Count == 0)
            {
                continue;
            }

            if (contour.Kind == ContourKind.Hole)
            {
                var box = BoxOf(transform.Apply(contour));
                if (Math.Min(box.Width, box.Height) - (2.0 * spacing) >= minHoleMm)
                {
                    yield return new Region(box, false, 0.0);
                }
            }
            else if (contour.Kind == ContourKind.Outer)
            {
                var box = BoxOf(transform.Apply(contour));
                outerBox = outerBox is null ? box : outerBox.Value.Union(box);
                outerArea += PolygonArea(contour);
            }
        }

        if (outerBox is not { } ob)
        {
            yield break;
        }

        var boxArea = ob.Width * ob.Height;
        if (boxArea <= Eps
            || outerArea > PocketMaxFillRatio * boxArea
            || boxArea - outerArea < minHoleMm * minHoleMm
            || Math.Min(ob.Width, ob.Height) - (2.0 * spacing) < minHoleMm)
        {
            yield break;
        }

        yield return new Region(ob, true, boxArea - outerArea);
    }

    /// <summary>Površina vanjskih kontura komada (rotacija je ne mijenja) — gornja granica za brzo odbacivanje udubina.</summary>
    private static double OuterArea(IReadOnlyList<Contour> contours)
    {
        var area = 0.0;
        foreach (var contour in contours)
        {
            if (contour.Kind == ContourKind.Outer && contour.Polyline.Count > 0)
            {
                area += PolygonArea(contour);
            }
        }

        return area;
    }

    /// <summary>Apsolutna površina zatvorene konture po vrhovima segmenata (luk se zamjenjuje tetivom — dovoljno za omjer ispune).</summary>
    private static double PolygonArea(Contour contour)
    {
        var sum = 0.0;
        Point2? first = null;
        Point2? previous = null;
        foreach (var vertex in contour.Polyline.Vertices)
        {
            first ??= vertex;
            if (previous is { } p)
            {
                sum += (p.X * vertex.Y) - (vertex.X * p.Y);
            }

            previous = vertex;
        }

        if (first is { } f && previous is { } l)
        {
            sum += (l.X * f.Y) - (f.X * l.Y);
        }

        return Math.Abs(sum) / 2.0;
    }

    private static double AreaAtZero(IReadOnlyList<Contour> contours)
    {
        Aabb? box = null;
        foreach (var contour in contours)
        {
            box = box is null ? BoxOf(contour) : box.Value.Union(BoxOf(contour));
        }

        return box is { } b ? b.Width * b.Height : 0.0;
    }

    private static Aabb BoxOf(Contour contour)
    {
        var box = contour.Polyline[0].Bounds;
        for (var i = 1; i < contour.Polyline.Count; i++)
        {
            box = box.Union(contour.Polyline[i].Bounds);
        }

        return box;
    }
}
