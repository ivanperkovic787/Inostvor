// =====================================================================================================
// R3-A — KOPIJA C0.1 spikea za ACadSharp 3.8.0 (izvorni C0-1-DwgReadSpike = 2.3.1-beta ostaje osnovica).
// Razlike od izvornika: projectDir/ulaz, Layer.IsOn se NE zaobilazi (mjeri se je li R13/R14 greška popravljena),
// dodan odjeljak „R3-A mjerenja" (SPLINE zastavice/zatvorenost, REGION/3DSOLID/ACIS, proxy, POLYLINE, normale,
// slojevi DWG prema referentnom DXF-u, jedinice) i test oštećenih KOPIJA DWG-a (samo u izlaz/).
// C0.1 — IZOLIRANI SPIKE: može li ACadSharp pročitati DWG dovoljno vjerno za 2D CNC rezanje?
//
// Put koji se mjeri (realni put buduće integracije, ROADMAP-FAZE C0/F2):
//     DWG ──ACadSharp DwgReader──► CadDocument ──ACadSharp DxfWriter──► privremeni DXF (izlaz/)
//         ──postojeći INOSTVOR uvoz (netDxf) + ContourBuilder + ContourClassifier──► konture B
// Referenca:
//     DXF iz istog crteža ──isti INOSTVOR uvoz──► konture A
// Usporedba je NA RAZINI KONTURA (jedna polilinija = više linija i lukova), ne po broju entiteta.
//
// SIGURNOST IZVORNIKA: izvorne datoteke se samo čitaju. Sve što spike piše ide u izlaz/<vrijeme>/.
// SHA-256 svakog izvora mjeri se prije i poslije — izvještaj dokazuje da se ništa nije promijenilo.
// =====================================================================================================
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Geometry;
using Inostvor.Import.NetDxf;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;
// ACadSharp.Entities ima VLASTITI entitet Tolerance — alias razrješava dvosmislenost (isti obrazac kao NetDxfImporter).
using Tolerance = Inostvor.Kernel.Tolerance;
using Microsoft.Extensions.DependencyInjection;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var spikeDir = AppContext.BaseDirectory;
var repoRoot = FindRepoRoot(spikeDir);
var projectDir = Path.Combine(repoRoot, "spikes", "R3A-DwgReadSpike380");
var outDir = Path.Combine(projectDir, "izlaz", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
Directory.CreateDirectory(outDir);

// Parovi: (DWG, referentni DXF ili null). Početni par iz repozitorija + sve iz ulaz/ (nije u gitu).
var pairs = new List<(string Dwg, string? Dxf, string Label)>
{
    (Path.Combine(repoRoot, "tests", "TestData", "ByVendor", "fi55.dwg"),
     Path.Combine(repoRoot, "tests", "TestData", "ByVendor", "fi55.dxf"), "fi55 (repozitorij)"),
};
// Isti korpus kao osnovica (C0.2) — samo čitanje iz mape izvornog spikea.
// R3-A dopuna (S1/S2/S6): opcionalni argument = druga ulazna mapa (samo čitanje); bez argumenta isti korpus kao osnovica.
var inputDir = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(repoRoot, "spikes", "C0-1-DwgReadSpike", "ulaz");
if (Directory.Exists(inputDir))
{
    foreach (var dwg in Directory.GetFiles(inputDir, "*.dwg").Order(StringComparer.OrdinalIgnoreCase))
    {
        var dxf = Path.ChangeExtension(dwg, ".dxf");
        var stem = Path.GetFileNameWithoutExtension(dwg);
        var label = stem + " (ulaz)";
        if (!File.Exists(dxf))
        {
            // C0.2: „ime_2018.dwg" nema vlastiti DXF — referenca je DXF istog crteža bez sufiksa godine.
            var m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*)_(\d{4})$");
            var baseDxf = m.Success ? Path.Combine(Path.GetDirectoryName(dwg)!, m.Groups[1].Value + ".dxf") : null;
            if (baseDxf is not null && File.Exists(baseDxf))
            {
                dxf = baseDxf;
                label = stem + " (ulaz; ref. " + Path.GetFileName(baseDxf) + ")";
            }
        }

        pairs.Add((dwg, File.Exists(dxf) ? dxf : null, label));
    }
}

var services = new ServiceCollection().AddInostvorImport().AddInostvorGeometry().BuildServiceProvider();
var importer = services.GetRequiredService<IDxfImporter>();
var builder = services.GetRequiredService<IContourBuilder>();
var classifier = services.GetRequiredService<IContourClassifier>();

const double TolExactMm = 0.01;       // lučno-linijske konture: obje strane imaju iste analitičke segmente
const double TolTessellatedMm = 0.05; // konture sa SPLINE/ELLIPSE: dvije RAZLIČITE teselacije iste krivulje (netDxf vs ACadSharp)
var summary = new List<string>();
var NoTess = new HashSet<(long, long)>();
var report = new StringBuilder();
report.AppendLine("# R3-A — rezultati spikea, ACadSharp 3.8.0 (strojno generirano; osnovica: C0-1-DwgReadSpike / 2.3.1-beta)");
report.AppendLine();
report.AppendLine($"- Vrijeme: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
report.AppendLine($"- .NET runtime: {Environment.Version} ({System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription})");
report.AppendLine($"- OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
report.AppendLine($"- ACadSharp: {typeof(CadDocument).Assembly.GetName().Version} " +
                  $"({typeof(CadDocument).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion})");
report.AppendLine($"- INOSTVOR uvoz: {importer.Name}");
report.AppendLine($"- Izlazna mapa: {outDir}");
report.AppendLine();

var headerEnd = report.Length;
foreach (var (dwgPath, dxfPath, label) in pairs)
{
    report.AppendLine($"## {label}");
    report.AppendLine();
    if (!File.Exists(dwgPath))
    {
        report.AppendLine($"DWG ne postoji: `{dwgPath}` — preskočeno.");
        report.AppendLine();
        continue;
    }

    var shaDwgBefore = Sha(dwgPath);
    var shaDxfBefore = dxfPath is null ? null : Sha(dxfPath);

    report.AppendLine("| Datoteka | Veličina | Zaglavlje / $ACADVER | SHA-256 |");
    report.AppendLine("|---|---|---|---|");
    report.AppendLine($"| `{Path.GetFileName(dwgPath)}` | {new FileInfo(dwgPath).Length} | {DwgMagic(dwgPath)} | `{shaDwgBefore[..16]}…` |");
    if (dxfPath is not null)
    {
        report.AppendLine($"| `{Path.GetFileName(dxfPath)}` | {new FileInfo(dxfPath).Length} | {DxfVersion(dxfPath)} | `{shaDxfBefore![..16]}…` |");
    }
    else
    {
        report.AppendLine("| (nema referentnog DXF-a) | — | — | — |");
    }

    report.AppendLine();

    // ---- 1) ACadSharp čita DWG -------------------------------------------------------------------
    var dwgNotes = new List<NotificationEventArgs>();
    CadDocument? dwgDoc = null;
    string? dwgEntitySig = null;
    string? refEntitySig = null;
    try
    {
        dwgDoc = DwgReader.Read(dwgPath, (_, e) => dwgNotes.Add(e));
    }
    catch (Exception ex)
    {
        report.AppendLine($"**DwgReader iznimka:** `{ex.GetType().Name}: {ex.Message}`");
    }

    report.AppendLine($"ACadSharp DWG verzija dokumenta: **{dwgDoc?.Header.Version}**");
    report.AppendLine();
    if (dwgDoc is not null)
    {
        report.AppendLine("Entiteti modelskog prostora (ACadSharp, DWG):");
        report.AppendLine();
        AppendCounts(report, dwgDoc.Entities.Select(e => e.GetType().Name));
        dwgEntitySig = Signature(dwgDoc.Entities);
    }

    AppendNotifications(report, "DwgReader", dwgNotes);
    if (dwgDoc is not null)
    {
        R3aMeasurements(report, dwgDoc, dxfPath);
    }

    R3aCorruptCopies(report, dwgPath, outDir);

    // Referentni DXF kroz ACadSharp — samo kao kontrola brojanja (ne koristi se za konture).
    if (dxfPath is not null)
    {
        var refNotes = new List<NotificationEventArgs>();
        try
        {
            var refDoc = DxfReader.Read(dxfPath, (_, e) => refNotes.Add(e));
            report.AppendLine("Entiteti modelskog prostora (ACadSharp, referentni DXF):");
            report.AppendLine();
            AppendCounts(report, refDoc.Entities.Select(e => e.GetType().Name));
            refEntitySig = Signature(refDoc.Entities);
        }
        catch (Exception ex)
        {
            report.AppendLine($"**DxfReader (referenca) iznimka:** `{ex.GetType().Name}: {ex.Message}`");
        }

        AppendNotifications(report, "DxfReader (referenca)", refNotes);
    }

    // ---- 2) A: referentni DXF kroz postojeći INOSTVOR uvoz -------------------------------------------
    var a = dxfPath is null ? null : Analyze("A — referentni DXF (INOSTVOR uvoz)", dxfPath);

    // ---- 3) B (C0.1b): ACadSharp entiteti IZRAVNO u INOSTVOR geometriju (bez netDxf-a) ----------------
    //   Ista gradnja kontura i klasifikacija kao A. Mjeri čitanje ACadSharpa, ne netDxf kompatibilnost.
    var dwgVersion = dwgDoc?.Header.Version.ToString() ?? "—"; // prije kontrole C (ona mijenja verziju u memoriji)
    SideResult? b = null;
    ConversionLog? log = null;
    if (dwgDoc is not null)
    {
        // C0.2 nalaz: ACadSharp 2.3.1-beta za R13/R14 DWG vraća Layer.IsOn=False za uključene slojeve
        // (boja +7; referentni DXF istog crteža: 70=0, 62=7). Za te verzije IsOn se ne koristi; Frozen se i dalje poštuje.
        // R3-A: zaobilaženje se NE primjenjuje — mjeri se popravlja li 3.8.0 grešku (vidi „R3-A mjerenja → slojevi").
        log = new ConversionLog { IgnoreLayerIsOn = false };
        var (unitName, unitScale) = DwgUnits(dwgDoc);
        log.Units = unitName;
        log.Scale = unitScale;
        var entities = ConvertEntities(dwgDoc.Entities, unitScale, log);
        b = AnalyzeEntities("B — DWG izravno (ACadSharp → INOSTVOR geometrija)", entities, unitName, unitScale, log.Warnings, log.TessPoints);
    }

    // ---- 4) C (kontrola): ACadSharp zapis DXF 2004 → postojeći netDxf uvoz -----------------------------
    //   SAMO dijagnostika kompatibilnosti (ne dokaz vjernosti). Piše isključivo u izlaz/.
    string controlLine = "nije izvedeno (DWG nije pročitan)";
    if (dwgDoc is not null)
    {
        var controlDxf = Path.Combine(outDir, Path.GetFileNameWithoutExtension(dwgPath) + ".kontrola-ac1018.dxf");
        if (string.Equals(Path.GetFullPath(controlDxf), Path.GetFullPath(dwgPath), StringComparison.OrdinalIgnoreCase)
            || (dxfPath is not null && string.Equals(Path.GetFullPath(controlDxf), Path.GetFullPath(dxfPath), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Izlaz bi prepisao izvornik — prekid.");
        }

        var writeNotes = new List<NotificationEventArgs>();
        try
        {
            dwgDoc.Header.Version = ACadVersion.AC1018; // samo u memoriji; izvorni DWG se ne dira
            using (var writer = new DxfWriter(controlDxf, dwgDoc, false))
            {
                writer.OnNotification += (_, e) => writeNotes.Add(e);
                writer.Write();
            }

            var control = importer.Import(controlDxf);
            controlLine = control.Success
                ? $"netDxf PRIHVATIO AC1018 DXF ({control.Entities.Count} entiteta, {control.Warnings.Count} upozorenja)"
                : $"netDxf ODBIO AC1018 DXF — {control.Error}";
        }
        catch (Exception ex)
        {
            controlLine = $"iznimka pri zapisu/uvozu: {ex.GetType().Name}: {ex.Message}";
        }

        if (writeNotes.Count > 0)
        {
            controlLine += $" · notifikacije pisača: {string.Join("; ", writeNotes.Select(n => n.Message).Distinct().Take(5))}";
        }
    }

    // ---- 5) ispis strana -------------------------------------------------------------------------------
    if (log is not null)
    {
        report.AppendLine("### Pretvorba B (ACadSharp → INOSTVOR)");
        report.AppendLine();
        report.AppendLine($"- Jedinice DWG zaglavlja: {log.Units} (×{log.Scale} → mm)");
        report.AppendLine($"- Pretvoreno: {(log.Converted.Count == 0 ? "ništa" : string.Join(", ", log.Converted.OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}×{kv.Value}")))}");
        report.AppendLine($"- NEPODRŽANO u spikeu (preskočeno): {(log.Unsupported.Count == 0 ? "ništa" : string.Join(", ", log.Unsupported.OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}×{kv.Value}")))}");
        report.AppendLine($"- Neuspjele pretvorbe: {(log.Failed.Count == 0 ? "nema" : string.Join("; ", log.Failed.Take(20)))}");
        if (log.IgnoreLayerIsOn)
        {
            report.AppendLine("- OGRANIČENJE R13/R14: Layer.IsOn iz ACadSharpa nepouzdan — ignoriran; isključeni (OFF) slojevi se u ovoj verziji NE prepoznaju, zamrznuti da.");
        }

        report.AppendLine($"- Skriveni/zamrznuti sloj (preskočeno): {(log.Hidden.Count == 0 ? "ništa" : string.Join(", ", log.Hidden.Select(kv => $"{kv.Key}×{kv.Value}")))}");
        foreach (var detail in log.InsertDetails)
        {
            report.AppendLine($"- {detail}");
        }
        report.AppendLine();
    }

    foreach (var side in new[] { a, b })
    {
        if (side is null)
        {
            continue;
        }

        report.AppendLine($"### {side.Name}");
        report.AppendLine();
        report.AppendLine($"- Uvoz uspio: {side.Success}{(side.Error is null ? "" : " — " + side.Error)}");
        report.AppendLine($"- Jedinice: {side.Units} (×{side.Scale} → mm)");
        report.AppendLine($"- Entiteti: {side.EntityCount}; segmenata: {side.SegmentCount}");
        report.AppendLine($"- Tipovi izvora: {string.Join(", ", side.SourceTypes.Select(kv => $"{kv.Key}×{kv.Value}"))}");
        report.AppendLine($"- Upozorenja: {(side.Warnings.Count == 0 ? "nema" : string.Join("; ", side.Warnings.GroupBy(w => w).Select(g => g.Count() > 1 ? $"{g.Key} (×{g.Count()})" : g.Key)))}");
        report.AppendLine($"- Konture: {side.Contours.Count} (vanjske {side.Contours.Count(c => c.Kind == ContourKind.Outer)}, " +
                          $"rupe {side.Contours.Count(c => c.Kind == ContourKind.Hole)}, otvorene {side.Contours.Count(c => !c.IsClosed)})");
        report.AppendLine($"- Ukupni gabarit: {Box(side.TotalBounds)}");
        report.AppendLine();
        report.AppendLine("| # | Vrsta | Zatvorena | Smjer | Segmenti (L/A, puni krugovi) | Duljina mm | Površina mm² | Gabarit |");
        report.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var c in side.Contours.OrderBy(c => c.Bounds.MinX).ThenBy(c => c.Bounds.MinY))
        {
            report.AppendLine($"| {c.Index} | {c.Kind} | {c.IsClosed} | {c.Orientation} | {c.Lines}/{c.Arcs}, {c.FullCircles} | {c.Length:0.####} | {c.Area:0.####} | {Box(c.Bounds)} |");
        }

        report.AppendLine();
    }

    report.AppendLine($"Kontrolni put C (ACadSharp → DXF AC1018 → netDxf): {controlLine}");
    report.AppendLine();

    // ---- 6) usporedba A ↔ B i presuda --------------------------------------------------------------
    var verdict = "NEPOTVRĐENO";
    var reason = "";
    var stemName = Path.GetFileNameWithoutExtension(dwgPath);
    var expectEmpty = stemName.StartsWith("N1_", StringComparison.OrdinalIgnoreCase);
    if (expectEmpty)
    {
        // Unaprijed definirano (C0.2 N1): crtež bez rezne geometrije — ispravan ishod je NULA reznih entiteta na obje strane.
        var aEmpty = a is not null && a.EntityCount == 0;
        var bEmpty = b is not null && b.EntityCount == 0;
        verdict = aEmpty && bEmpty ? "PROLAZ (očekivano bez rezne geometrije)" : "NE PROLAZI";
        reason = $"A: uvoz {(a?.Success == true ? "uspio" : "neuspio")}, {a?.EntityCount ?? 0} reznih entiteta; B: {b?.EntityCount ?? 0} reznih entiteta. " +
                 "Budući importer mora ovo ODBITI (ADR-047 D6); današnji DXF uvoz vraća uspjeh s 0 entiteta";
    }
    else if (a is null || !a.Success)
    {
        reason = a is null ? "nema referentnog DXF-a" : "referenca se ne može uvesti (" + a.Error + ")";
    }
    else if (b is null)
    {
        reason = "DWG nije pročitan";
    }
    else if (a.Contours.Count == 0 || b.Contours.Count == 0)
    {
        reason = $"prazna geometrija (A={a.Contours.Count}, B={b.Contours.Count} kontura) — prazno nije prolaz";
        if (a.Contours.Count > 0 && b.Contours.Count == 0)
        {
            verdict = "NE PROLAZI";
        }
    }
    else
    {
        var cmp = Compare(a, b);
        var heightRatio = a.TotalBounds.Height > 0 ? b.TotalBounds.Height / a.TotalBounds.Height : double.NaN;
        var widthRatio = a.TotalBounds.Width > 0 ? b.TotalBounds.Width / a.TotalBounds.Width : double.NaN;
        report.AppendLine("### Usporedba A ↔ B (na razini kontura)");
        report.AppendLine();
        report.AppendLine($"- Broj kontura: A={a.Contours.Count}, B={b.Contours.Count}");
        report.AppendLine($"- Pomak ukupnog gabarita (B−A): dX={b.TotalBounds.MinX - a.TotalBounds.MinX:0.######}, dY={b.TotalBounds.MinY - a.TotalBounds.MinY:0.######}");
        report.AppendLine($"- Mjerilo B/A: širina {widthRatio:0.######}, visina {heightRatio:0.######}");
        report.AppendLine($"- Uparene: {cmp.Matched.Count}; neuparene A: {cmp.UnmatchedA.Count}; neuparene B: {cmp.UnmatchedB.Count}");
        report.AppendLine($"- Hausdorff max: lučno-linijske konture **{cmp.MaxHausdorffExact:0.######} mm**, konture s teseliranim krivuljama **{cmp.MaxHausdorffTessellated:0.######} mm**");
        report.AppendLine($"- Najveća |Δ| duljine: {cmp.MaxDLength:0.######} mm; površine: {cmp.MaxDArea:0.######} mm²");
        report.AppendLine($"- Razlike vrste/zatvorenosti: {cmp.KindMismatches}; smjera: {cmp.OrientationMismatches}; broja lukova: {cmp.ArcMismatches}");
        report.AppendLine();
        report.AppendLine("| A# | B# | Vrsta A/B | Smjer A/B | Lukovi A/B | Teselirano | ΔDuljina | ΔPovršina | Hausdorff mm |");
        report.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var m in cmp.Matched)
        {
            report.AppendLine($"| {m.A.Index} | {m.B.Index} | {m.A.Kind}/{m.B.Kind} | {m.A.Orientation}/{m.B.Orientation} | {m.A.Arcs}/{m.B.Arcs} | {(m.Tessellated ? "da" : "ne")} | {m.B.Length - m.A.Length:0.######} | {m.B.Area - m.A.Area:0.######} | {m.Hausdorff:0.######} |");
        }

        foreach (var u in cmp.UnmatchedA)
        {
            report.AppendLine($"| {u.Index} | — | {u.Kind}/— | | {u.Arcs}/— | | | | NEUPARENA (samo A) |");
        }

        foreach (var u in cmp.UnmatchedB)
        {
            report.AppendLine($"| — | {u.Index} | —/{u.Kind} | | —/{u.Arcs} | | | | NEUPARENA (samo B) |");
        }

        report.AppendLine();

        var pass = cmp.UnmatchedA.Count == 0 && cmp.UnmatchedB.Count == 0 && a.Contours.Count == b.Contours.Count
                   && cmp.KindMismatches == 0 && cmp.OrientationMismatches == 0
                   && cmp.MaxHausdorffExact <= TolExactMm && cmp.MaxHausdorffTessellated <= TolTessellatedMm
                   && cmp.Matched.Where(m => !m.Tessellated).All(m => m.A.Arcs == m.B.Arcs);
        verdict = pass ? "PROLAZ" : "NE PROLAZI";
        reason = pass ? "sve uparene, unutar tolerancija" : "vidi tablicu";

        // C0.2 U1: apsolutna provjera jedinica — poznata fizička dimenzija, neovisno o usporedbi A↔B.
        if (stemName.StartsWith("units_inches_line4in", StringComparison.OrdinalIgnoreCase))
        {
            var lenA = a.Contours.Sum(c => c.Length);
            var lenB = b.Contours.Sum(c => c.Length);
            var okA = Math.Abs(lenA - 101.6) <= 0.001;
            var okB = Math.Abs(lenB - 101.6) <= 0.001;
            report.AppendLine($"Apsolutna provjera jedinica (4 in = 101,6 mm): A = {lenA:0.######} mm {(okA ? "✔" : "✘")}, B = {lenB:0.######} mm {(okB ? "✔" : "✘")}");
            report.AppendLine();
            if (!okA || !okB)
            {
                verdict = "NE PROLAZI";
                reason = "poznata dimenzija nije dobivena";
            }
        }
    }

    var level1 = dwgDoc is null ? "✘ DWG nije pročitan"
        : refEntitySig is null ? "— (nema čitljive reference za usporedbu entiteta)"
        : dwgEntitySig == refEntitySig ? "✔ isti tipovi i broj entiteta kao referentni DXF"
        : $"≠ DWG [{dwgEntitySig}] / ref [{refEntitySig}]";
    var level2 = log is null ? "—"
        : log.Unsupported.Count == 0 && log.Failed.Count == 0 ? "✔ sve pretvoreno"
        : $"nepodržano u spikeu: {string.Join(", ", log.Unsupported.Select(kv => $"{kv.Key}×{kv.Value}"))}{(log.Failed.Count > 0 ? $"; neuspjelo: {log.Failed.Count}" : "")}";
    report.AppendLine($"Razina 1 — čitanje (ACadSharp): {level1}");
    report.AppendLine($"Razina 2 — pretvorba (spike): {level2}");
    report.AppendLine();
    report.AppendLine($"**Presuda (razina 3 — usporedba): {verdict}** — {reason}. (Tolerancije: lučno-linijske {TolExactMm} mm, teselirane {TolTessellatedMm} mm; isti broj kontura, vrste, smjer; isti broj lukova gdje nema teselacije.)");
    report.AppendLine();
    summary.Add($"| {label} | {dwgVersion} | {(dxfPath is null ? "—" : DxfVersion(dxfPath))} | {level1.Split(' ')[0]} | {(log is null ? "—" : log.Unsupported.Count == 0 && log.Failed.Count == 0 ? "✔" : string.Join(", ", log.Unsupported.Select(kv => $"{kv.Key}×{kv.Value}")))} | {a?.Contours.Count.ToString(CultureInfo.InvariantCulture) ?? "—"} | {b?.Contours.Count.ToString(CultureInfo.InvariantCulture) ?? "—"} | **{verdict}** |");

    // ---- 5) Izvornici netaknuti -----------------------------------------------------------------
    var dwgSame = Sha(dwgPath) == shaDwgBefore;
    var dxfSame = dxfPath is null || Sha(dxfPath) == shaDxfBefore;
    report.AppendLine($"Izvornici nepromijenjeni (SHA-256 prije = poslije): DWG {dwgSame}, DXF {dxfSame}");
    report.AppendLine();
}

report.Insert(headerEnd, "| Crtež | DWG | Ref. DXF | R1 čitanje | R2 pretvorba (nepodržano u spikeu) | Konture A | Konture B | R3 presuda |\n|---|---|---|---|---|---|---|---|\n" + string.Join("\n", summary) + "\n\n");
report.Insert(headerEnd, "## Sažetak\n\n");
var reportPath = Path.Combine(outDir, "rezultati.md");
File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
Console.WriteLine(report.ToString());
Console.WriteLine($"Rezultati zapisani: {reportPath}");
return 0;

// =====================================================================================================
// ---------------------------------------------------------------------------------------------------
// R3-A — dodatna mjerenja (samo čitanje; ništa se ne pretvara u INOSTVOR model osim postojećeg puta B).
// ---------------------------------------------------------------------------------------------------

static void R3aMeasurements(StringBuilder report, CadDocument doc, string? dxfPath)
{
    report.AppendLine("### R3-A mjerenja (ACadSharp 3.8.0)");
    report.AppendLine();

    var all = new List<(string Owner, Entity E)>();
    foreach (var e in doc.Entities)
    {
        all.Add(("*Model_Space", e));
    }

    foreach (var br in doc.BlockRecords)
    {
        if (br.Name.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        foreach (var e in br.Entities)
        {
            all.Add((br.Name, e));
        }
    }

    var inBlocks = all.Where(x => x.Owner != "*Model_Space").GroupBy(x => x.E.GetType().Name)
        .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}×{g.Count()}").ToList();
    report.AppendLine($"- Entiteti u definicijama blokova (uklj. *Paper_Space): {(inBlocks.Count == 0 ? "nema" : string.Join(", ", inBlocks))}");

    // ---- jedinice ----
    var dxfIns = dxfPath is null ? "—" : RawHeaderInt(dxfPath, "$INSUNITS")?.ToString(CultureInfo.InvariantCulture) ?? "nema";
    report.AppendLine($"- Jedinice: DWG Header.InsUnits = {doc.Header.InsUnits}; referentni DXF $INSUNITS = {dxfIns}");

    // ---- REGION / 3DSOLID / BODY (ModelerGeometry) ----
    var modelers = all.Where(x => x.E is ModelerGeometry).ToList();
    report.AppendLine($"- ModelerGeometry (REGION/3DSOLID/BODY): {modelers.Count}");
    foreach (var (owner, e) in modelers.Take(20))
    {
        var mg = (ModelerGeometry)e;
        object? data = mg.AcisData;
        object? text;
        try
        {
            text = mg.GetAcisText();
        }
        catch (Exception ex)
        {
            text = "iznimka " + ex.GetType().Name;
        }

        var first = text is string s ? s.Split('\n').FirstOrDefault()?.Trim() ?? "" : "";
        report.AppendLine($"  - {owner} {e.GetType().Name} {Hex(e)}: IsBinaryAcisData={mg.IsBinaryAcisData}, ModelerFormatVersion={mg.ModelerFormatVersion}, AcisData={Describe(data)}, GetAcisText={Describe(text)}, prvi redak: `{Trunc(first, 60)}`");
    }

    // ---- proxy / nepoznati ----
    var proxies = all.Where(x => x.E is ProxyEntity or UnknownEntity).ToList();
    report.AppendLine($"- ProxyEntity/UnknownEntity: {proxies.Count}");
    foreach (var (owner, e) in proxies.Take(20))
    {
        var detail = e switch
        {
            ProxyEntity p => $"ProxyEntity ClassId={p.ClassId}, ProxyClassId={p.ProxyClassId}, DrawingFormat={p.DrawingFormat}",
            UnknownEntity u => $"UnknownEntity DxfClass={u.DxfClass?.ToString() ?? "null"}",
            _ => e.GetType().Name,
        };
        report.AppendLine($"  - {owner} {Hex(e)}: {detail}");
    }

    // ---- stari POLYLINE ----
    var polys = all.Where(x => x.E is Polyline2D or Polyline3D || x.E.GetType().Name.Contains("Poly", StringComparison.Ordinal) && x.E is not LwPolyline).ToList();
    report.AppendLine($"- Stari POLYLINE i srodni (Polyline2D/3D, PolyfaceMesh, PolygonMesh): {polys.Count}");
    foreach (var (owner, e) in polys.Take(20))
    {
        var vertices = R3Prop(e, "Vertices") as System.Collections.ICollection;
        report.AppendLine($"  - {owner} {e.GetType().Name} {Hex(e)}: vrhova={vertices?.Count.ToString(CultureInfo.InvariantCulture) ?? "?"}, Flags={R3Prop(e, "Flags") ?? "?"}, IsClosed={R3Prop(e, "IsClosed") ?? "?"}");
    }

    // ---- normale različite od +Z ----
    var tilted = new List<string>();
    foreach (var (owner, e) in all)
    {
        if (Vec(R3Prop(e, "Normal")) is { } n && (Math.Abs(n.X) > 1e-12 || Math.Abs(n.Y) > 1e-12 || Math.Abs(n.Z - 1) > 1e-12))
        {
            tilted.Add($"{owner} {e.GetType().Name} {Hex(e)}: ({n.X:0.######}, {n.Y:0.######}, {n.Z:0.######})");
        }
    }

    report.AppendLine($"- Entiteti s normalom ≠ (0,0,1): {tilted.Count}{(tilted.Count == 0 ? "" : " — " + string.Join("; ", tilted.Take(15)))}");

    // ---- SPLINE: zastavice prema geometriji (pravilo netDxf: |Δ| ≤ 1e-12 po komponenti, prva = zadnja kontrolna točka) ----
    var splines = all.Where(x => x.E is Spline).ToList();
    var dxfFlags = dxfPath is null ? null : RawSplineFlags(dxfPath);
    var dxfData = dxfPath is null ? null : RawSplineData(dxfPath);
    report.AppendLine($"- SPLINE: {splines.Count}");
    foreach (var (owner, e) in splines.Take(40))
    {
        var s = (Spline)e;
        var cps = s.ControlPoints;
        var n = cps.Count;
        var gap = n >= 2 ? Math.Sqrt(Sq(cps[0].X - cps[n - 1].X) + Sq(cps[0].Y - cps[n - 1].Y) + Sq(cps[0].Z - cps[n - 1].Z)) : double.NaN;
        var geomClosed = n >= 2 && Math.Abs(cps[0].X - cps[n - 1].X) <= 1e-12 && Math.Abs(cps[0].Y - cps[n - 1].Y) <= 1e-12 && Math.Abs(cps[0].Z - cps[n - 1].Z) <= 1e-12;
        var rational = s.Weights.Count == n && s.Weights.Any(w => Math.Abs(w - 1.0) > 1e-12);
        string poly;
        try
        {
            poly = s.PolygonalVertexes(64).Count.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            poly = "iznimka " + ex.GetType().Name;
        }

        var handle = Hex(e);
        var dxf70 = dxfFlags is null ? "—" : dxfFlags.TryGetValue(handle, out var f) ? f.ToString(CultureInfo.InvariantCulture) : "handle nije u DXF-u";
        report.AppendLine($"  - {owner} {handle}: Flags={s.Flags}, Flags1={s.Flags1}, IsClosed={s.IsClosed}, IsPeriodic={s.IsPeriodic}, stupanj={s.Degree}, cp={n}, čvorova={s.Knots.Count}, fit={s.FitPoints.Count}, HasValidKnotCount={s.HasValidKnotCount}, racionalan={rational}, |P0−Pn|={gap:0.###E+0}, geometrijski zatvoren={geomClosed}, PolygonalVertexes(64)={poly}, DXF 70={dxf70}");
        // Sirovi podaci DWG (ACadSharp) prema DXF-u istog crteža (po handleu): jesu li čvorovi, kontrolne točke i težine isti?
        if (dxfData is not null && dxfData.TryGetValue(handle, out var raw))
        {
            static double MaxDiff(IReadOnlyList<double> a, IReadOnlyList<double> b)
                => a.Count != b.Count ? double.NaN : a.Count == 0 ? 0 : a.Zip(b, (x, y) => Math.Abs(x - y)).Max();
            var dwgCp = cps.SelectMany(c => new[] { c.X, c.Y, c.Z }).ToList();
            var dwgW = s.Weights.Count == 0 ? Enumerable.Repeat(1.0, n).ToList() : s.Weights.ToList();
            var dxfW = raw.Weights.Count == 0 ? Enumerable.Repeat(1.0, raw.ControlPoints.Count / 3).ToList() : raw.Weights;
            report.AppendLine($"    · DWG↔DXF: stupanj {s.Degree}/{raw.Degree}, čvorova {s.Knots.Count}/{raw.Knots.Count} max|Δ|={MaxDiff(s.Knots, raw.Knots):0.###E+0}, cp {n}/{raw.ControlPoints.Count / 3} max|Δ|={MaxDiff(dwgCp, raw.ControlPoints):0.###E+0}, težine {s.Weights.Count}/{raw.Weights.Count} max|Δ|={MaxDiff(dwgW, dxfW):0.###E+0}, fit {s.FitPoints.Count}/{raw.FitCount}");
        }
    }

    // ---- slojevi: DWG (ACadSharp) prema referentnom DXF-u (sirovi 70/62; isključen = 62 < 0) ----
    var dxfLayers = dxfPath is null ? null : RawLayers(dxfPath);
    var layerLines = new List<string>();
    var mismatch = 0;
    foreach (var layer in doc.Layers)
    {
        string refText = "—";
        if (dxfLayers is not null)
        {
            if (dxfLayers.TryGetValue(layer.Name, out var raw))
            {
                var dxfOn = raw.Color >= 0;
                var dxfFrozen = (raw.Flags & 1) != 0;
                var dwgFrozen = layer.Flags.ToString().Contains("Frozen", StringComparison.Ordinal);
                var same = dxfOn == layer.IsOn && dxfFrozen == dwgFrozen;
                mismatch += same ? 0 : 1;
                refText = $"DXF 70={raw.Flags}, 62={raw.Color} → uključen={dxfOn}, zamrznut={dxfFrozen} · {(same ? "ISTO" : "RAZLIKA")}";
            }
            else
            {
                refText = "nema u DXF-u";
            }
        }

        layerLines.Add($"  - `{layer.Name}`: IsOn={layer.IsOn}, Flags={layer.Flags}, Color={layer.Color} · {refText}");
    }

    report.AppendLine($"- Slojevi: {layerLines.Count}, razlika uključenosti/zamrzavanja prema referentnom DXF-u: {(dxfLayers is null ? "—" : mismatch.ToString(CultureInfo.InvariantCulture))}");
    foreach (var line in layerLines.Take(30))
    {
        report.AppendLine(line);
    }

    report.AppendLine();
}

/// <summary>R3-A: oštećene KOPIJE DWG-a (samo u izlaz/). Izvornik se samo čita. Svako čitanje ima rok 30 s.</summary>
static void R3aCorruptCopies(StringBuilder report, string dwgPath, string outDir)
{
    var bytes = File.ReadAllBytes(dwgPath);
    var flipped = (byte[])bytes.Clone();
    for (var i = bytes.Length / 2; i < Math.Min(bytes.Length, (bytes.Length / 2) + 64); i++)
    {
        flipped[i] ^= 0xFF;
    }

    var variants = new (string Name, byte[] Data)[]
    {
        ("odrezan-pola", bytes[..(bytes.Length / 2)]),
        ("odrezan-256B", bytes[..Math.Min(256, bytes.Length)]),
        ("ostecen-64B-sredina", flipped),
    };

    report.AppendLine("Oštećene KOPIJE (izlaz/; izvornik netaknut):");
    report.AppendLine();
    foreach (var (name, data) in variants)
    {
        var copy = Path.Combine(outDir, Path.GetFileNameWithoutExtension(dwgPath) + "." + name + ".dwg");
        if (string.Equals(Path.GetFullPath(copy), Path.GetFullPath(dwgPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Kopija bi prepisala izvornik — prekid.");
        }

        File.WriteAllBytes(copy, data);
        foreach (var crc in new[] { false, true })
        {
            var notes = new List<NotificationEventArgs>();
            var task = Task.Run(() =>
            {
                try
                {
                    var d = DwgReader.Read(copy, new DwgReaderConfiguration { CrcCheck = crc }, (_, e) => notes.Add(e));
                    return $"pročitano: {d.Entities.Count()} entiteta model. prostora, notifikacija Error={notes.Count(x => x.NotificationType == NotificationType.Error)}";
                }
                catch (Exception ex)
                {
                    return $"iznimka {ex.GetType().Name}: {Trunc(ex.Message.ReplaceLineEndings(" "), 120)}";
                }
            });
            var result = task.Wait(TimeSpan.FromSeconds(30)) ? task.Result : "ZASTOJ > 30 s (čitanje nije završilo)";
            report.AppendLine($"- {name}, CrcCheck={crc}: {result}");
        }
    }

    report.AppendLine();
}

static string Hex(Entity e) => e.Handle.ToString("X", CultureInfo.InvariantCulture);

static double Sq(double v) => v * v;

static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";

static string Describe(object? o) => o switch
{
    null => "null",
    string s => $"string[{s.Length}]",
    byte[] b => $"byte[{b.Length}]",
    System.Collections.ICollection c => $"{o.GetType().Name}[{c.Count}]",
    _ => o.GetType().Name,
};

/// <summary>Svojstvo po imenu, najizvedenije (izbjegava AmbiguousMatchException kod skrivenih svojstava).</summary>
static object? R3Prop(object target, string name)
{
    static int Depth(Type? d) { var n = 0; for (; d is not null; d = d.BaseType) { n++; } return n; }
    return target.GetType().GetProperties()
        .Where(p => p.Name == name && p.GetIndexParameters().Length == 0)
        .OrderByDescending(p => Depth(p.DeclaringType))
        .FirstOrDefault()?.GetValue(target);
}

static (double X, double Y, double Z)? Vec(object? v)
{
    if (v is null)
    {
        return null;
    }

    double? Get(string n)
    {
        var t = v.GetType();
        var value = t.GetProperty(n)?.GetValue(v) ?? t.GetField(n)?.GetValue(v);
        return value is double d ? d : null;
    }

    var x = Get("X");
    var y = Get("Y");
    var z = Get("Z");
    return x is null || y is null || z is null ? null : (x.Value, y.Value, z.Value);
}

/// <summary>Kod 70 svakog SPLINE-a po handleu iz sirovog DXF teksta (isti postupak kao R3SplineClosureMeasurementTests).</summary>
static Dictionary<string, int> RawSplineFlags(string path)
{
    var lines = File.ReadAllLines(path, Encoding.Latin1);
    var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i + 1 < lines.Length; i += 2)
    {
        if (lines[i].Trim() != "0" || lines[i + 1].Trim() != "SPLINE")
        {
            continue;
        }

        string? handle = null;
        int? flags = null;
        for (var j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
        {
            var code = lines[j].Trim();
            if (code == "5" && handle is null)
            {
                handle = lines[j + 1].Trim();
            }
            else if (code == "70" && flags is null && int.TryParse(lines[j + 1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var f))
            {
                flags = f;
            }
        }

        if (handle is not null)
        {
            result.TryAdd(handle, flags ?? 0);
        }
    }

    return result;
}

/// <summary>Sirovi SPLINE podaci iz DXF teksta po handleu: 71 stupanj, 40 čvorovi, 41 težine, 10/20/30 kontrolne točke, 74 broj fit točaka.</summary>
static Dictionary<string, (int Degree, List<double> Knots, List<double> Weights, List<double> ControlPoints, int FitCount)> RawSplineData(string path)
{
    var lines = File.ReadAllLines(path, Encoding.Latin1);
    var result = new Dictionary<string, (int, List<double>, List<double>, List<double>, int)>(StringComparer.OrdinalIgnoreCase);
    static double D(string v) => double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
    for (var i = 0; i + 1 < lines.Length; i += 2)
    {
        if (lines[i].Trim() != "0" || lines[i + 1].Trim() != "SPLINE")
        {
            continue;
        }

        string? handle = null;
        int degree = 0, fit = 0;
        var knots = new List<double>();
        var weights = new List<double>();
        var cps = new List<double>();
        for (var j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
        {
            var v = lines[j + 1].Trim();
            switch (lines[j].Trim())
            {
                case "5": handle ??= v; break;
                case "71": degree = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "74": fit = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "40": knots.Add(D(v)); break;
                case "41": weights.Add(D(v)); break;
                case "10": case "20": case "30": cps.Add(D(v)); break;
            }
        }

        if (handle is not null)
        {
            result.TryAdd(handle, (degree, knots, weights, cps, fit));
        }
    }

    return result;
}

/// <summary>Tablica LAYER iz sirovog DXF teksta: ime → (70, 62).</summary>
static Dictionary<string, (int Flags, int Color)> RawLayers(string path)
{
    var lines = File.ReadAllLines(path, Encoding.Latin1);
    var result = new Dictionary<string, (int Flags, int Color)>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i + 1 < lines.Length; i += 2)
    {
        if (lines[i].Trim() != "0" || lines[i + 1].Trim() != "LAYER")
        {
            continue;
        }

        string? name = null;
        int flags = 0, color = 7;
        for (var j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
        {
            var code = lines[j].Trim();
            var value = lines[j + 1].Trim();
            if (code == "2" && name is null)
            {
                name = value;
            }
            else if (code == "70")
            {
                _ = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out flags);
            }
            else if (code == "62")
            {
                _ = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out color);
            }
        }

        if (name is not null)
        {
            result.TryAdd(name, (flags, color));
        }
    }

    return result;
}

/// <summary>Cjelobrojna varijabla zaglavlja (npr. $INSUNITS) iz sirovog DXF teksta.</summary>
static int? RawHeaderInt(string path, string variable)
{
    var lines = File.ReadAllLines(path, Encoding.Latin1);
    for (var i = 0; i + 3 < lines.Length; i++)
    {
        if (lines[i].Trim() == "9" && lines[i + 1].Trim() == variable
            && int.TryParse(lines[i + 3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
        {
            return v;
        }

        if (lines[i].Trim() == "ENDSEC" && i > 0 && lines[i - 1].Trim() == "0")
        {
            return null;
        }
    }

    return null;
}

SideResult Analyze(string name, string dxf)
{
    var import = importer.Import(dxf);
    if (!import.Success)
    {
        return new SideResult(name, false, import.Error, import.SourceUnits, import.UnitScaleToMm, 0, 0,
            new Dictionary<string, int>(), import.Warnings.Select(w => $"{w.Code}: {w.Message}").ToList(), [], default);
    }

    var built = builder.Build(import.Entities, ContourBuildSettings.Default);
    var contours = classifier.Classify(built.Contours);
    var infos = contours.Select((c, i) => ContourInfo.From(i + 1, c, NoTess)).ToList();
    var total = infos.Count == 0 ? default : infos.Skip(1).Aggregate(infos[0].Bounds, (acc, c) => acc.Union(c.Bounds));
    return new SideResult(
        name, true, null, import.SourceUnits, import.UnitScaleToMm, import.Entities.Count, import.TotalSegmentCount,
        import.Entities.GroupBy(e => e.SourceType).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
        import.Warnings.Select(w => $"{w.Code}: {w.Message}").ToList(), infos, total);
}

SideResult AnalyzeEntities(
    string name, List<ImportedEntity> entities, string units, double scale, List<string> warnings, IReadOnlySet<(long, long)> tess)
{
    var built = builder.Build(entities, ContourBuildSettings.Default);
    var contours = classifier.Classify(built.Contours);
    var infos = contours.Select((c, i) => ContourInfo.From(i + 1, c, tess)).ToList();
    var total = infos.Count == 0 ? default : infos.Skip(1).Aggregate(infos[0].Bounds, (acc, c) => acc.Union(c.Bounds));
    return new SideResult(
        name, true, null, units, scale, entities.Count, entities.Sum(e => e.Segments.Count),
        entities.GroupBy(e => e.SourceType).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
        warnings, infos, total);
}

/// <summary>Jedinice iz DWG zaglavlja (refleksijom — ime svojstva se razlikuje među verzijama ACadSharpa).</summary>
static (string Name, double Scale) DwgUnits(CadDocument doc)
{
    var value = doc.Header.GetType().GetProperties().FirstOrDefault(p => p.Name == "InsUnits")?.GetValue(doc.Header)?.ToString() ?? "nepoznato";
    var scale = value switch
    {
        "Inches" => 25.4,
        "Feet" => 304.8,
        "Centimeters" => 10.0,
        "Meters" => 1000.0,
        _ => 1.0, // Millimeters, Unitless (INOSTVOR pretpostavlja mm), nepoznato
    };
    return (value, scale);
}

/// <summary>
/// C0.1b — ACadSharp entiteti modelskog prostora → INOSTVOR <see cref="ImportedEntity"/> (isti oblik kao izlaz
/// postojećeg uvoza). Pravila preslikana iz NetDxfImporter-a (luk s jednakim kutovima = puni krug, OCS ±Z,
/// duplicirani vrh polyline se preskače, SPLINE adaptivno 32→256 uz konvergenciju duljine 1e-3).
/// Podržano: LINE, ARC, CIRCLE, LWPOLYLINE, SPLINE. Sve ostalo se BROJI kao nepodržano — nikad tiho.
/// </summary>
static List<ImportedEntity> ConvertEntities(IEnumerable<Entity> entities, double unitScale, ConversionLog log)
{
    var output = new List<ImportedEntity>();
    var root = Matrix3x2d.CreateScale(unitScale, unitScale);
    var stack = new HashSet<string>(StringComparer.Ordinal);
    foreach (var e in entities)
    {
        MapEntity(e, root, null, string.Empty, 0, stack, output, log);
    }

    return output;
}

/// <summary>
/// C0.2: rekurzivna pretvorba (preslikana pravila NetDxfImporter-a): sloj „0" u bloku nasljeđuje sloj INSERT-a,
/// skriveni/zamrznuti sloj se preskače uz upozorenje, OCS ±Z, INSERT: p' = Ins + Rot·Scale·(p − Base), dubina ≤ 32,
/// ciklični blok se preskače. Nepodržani tipovi se BROJE (po putanji kroz blokove), nikad tiho.
/// </summary>
static void MapEntity(
    Entity e, Matrix3x2d parent, string? inheritedLayer, string prefix, int depth,
    HashSet<string> stack, List<ImportedEntity> output, ConversionLog log)
{
    var type = prefix + e.GetType().Name;
    var own = e.Layer?.Name ?? "0";
    var layer = own == "0" && inheritedLayer is not null ? inheritedLayer : own;
    var handle = e.Handle.ToString("X", CultureInfo.InvariantCulture);
    if (e.Layer is not null && IsHiddenLayer(e.Layer, log.IgnoreLayerIsOn, out var raw))
    {
        log.Warnings.Add($"HIDDEN_LAYER_SKIPPED: entitet na skrivenom/zamrznutom sloju '{own}' preskočen ({raw}).");
        ConversionLog.Count(log.Hidden, type);
        return;
    }

    try
    {
        if (e is Insert insert)
        {
            MapInsert(insert, parent, layer, prefix, depth, stack, output, log, handle);
            return;
        }

        List<ISegment>? segments = e switch
        {
            Arc arc => ArcLike(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartAngle, arc.EndAngle, false, arc.Normal.X, arc.Normal.Y, arc.Normal.Z, parent, log, handle),
            Circle circle => ArcLike(circle.Center.X, circle.Center.Y, circle.Radius, 0, 0, true, circle.Normal.X, circle.Normal.Y, circle.Normal.Z, parent, log, handle),
            Line line => LineLike(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y, parent, log, handle),
            LwPolyline poly => Poly(poly, parent, log, handle),
            Spline spline => SplineSegs(spline, parent, log, handle),
            Ellipse ellipse => EllipseSegs(ellipse, parent, log, handle),
            _ => null,
        };

        if (segments is null)
        {
            ConversionLog.Count(log.Unsupported, type);
            return;
        }

        if (segments.Count == 0)
        {
            return; // degeneriran — upozorenje je već zapisano
        }

        output.Add(new ImportedEntity(segments, layer, type.ToUpperInvariant(), handle));
        ConversionLog.Count(log.Converted, type);
    }
    catch (Exception ex)
    {
        log.Failed.Add($"{type} {handle}: {ex.GetType().Name}: {ex.Message}");
    }
}

static void MapInsert(
    Insert insert, Matrix3x2d parent, string layer, string prefix, int depth,
    HashSet<string> stack, List<ImportedEntity> output, ConversionLog log, string handle)
{
    if (depth >= 32)
    {
        log.Warnings.Add("INSERT_DEPTH_EXCEEDED: dubina > 32 — grana preskočena.");
        return;
    }

    var block = insert.Block;
    var name = block.Name;
    if (!stack.Add(name))
    {
        log.Warnings.Add($"CYCLIC_BLOCK: ciklična referenca bloka '{name}' — grana preskočena.");
        return;
    }

    try
    {
        var m = Ocs(insert.Normal.X, insert.Normal.Y, insert.Normal.Z, parent, log, handle);
        if (m is null)
        {
            return;
        }

        var bp = block.BlockEntity.BasePoint;
        var local = Matrix3x2d.CreateTranslation(-bp.X, -bp.Y)
                  * Matrix3x2d.CreateScale(insert.XScale, insert.YScale)
                  * Matrix3x2d.CreateRotation(insert.Rotation)
                  * Matrix3x2d.CreateTranslation(insert.InsertPoint.X, insert.InsertPoint.Y);
        ConversionLog.Count(log.Converted, prefix + "Insert");
        log.InsertDetails.Add($"{prefix}INSERT '{name}': točka ({insert.InsertPoint.X:0.###}, {insert.InsertPoint.Y:0.###}), skala ({insert.XScale:0.###}, {insert.YScale:0.###}), rotacija {insert.Rotation * 180 / Math.PI:0.###}°, baza ({bp.X:0.###}, {bp.Y:0.###}), normala Z {insert.Normal.Z:0.###}");
        foreach (var child in block.Entities)
        {
            MapEntity(child, local * m.Value, layer, prefix + "INSERT/", depth + 1, stack, output, log);
        }
    }
    finally
    {
        stack.Remove(name);
    }
}

/// <summary>Skriveni (IsOn = false) ili zamrznuti sloj — refleksijom (imena svojstava se razlikuju po verzijama).</summary>
static bool IsHiddenLayer(object layer, bool ignoreIsOn, out string raw)
{
    var t = layer.GetType();
    // Layer skriva naslijeđeno svojstvo (npr. Flags) — GetProperty(name) baca AmbiguousMatchException; uzmi najizvedenije.
    object? Prop(string name) => t.GetProperties()
        .Where(p => p.Name == name && p.GetIndexParameters().Length == 0)
        .OrderByDescending(p => Depth(p.DeclaringType))
        .FirstOrDefault()?.GetValue(layer);
    static int Depth(Type? d) { var n = 0; for (; d is not null; d = d.BaseType) { n++; } return n; }
    var isOn = Prop("IsOn") as bool?;
    var flags = Prop("Flags")?.ToString() ?? string.Empty;
    // Sirove vrijednosti u izvještaj — da se lažno skriven sloj (npr. R14) može dijagnosticirati bez nagađanja.
    raw = $"IsOn={isOn?.ToString() ?? "?"}, Flags={flags}, Color={Prop("Color")?.ToString() ?? "?"}";
    return (!ignoreIsOn && isOn == false) || flags.Contains("Frozen", StringComparison.Ordinal);
}

/// <summary>
/// ELLIPSE: isto uzorkovanje kao NetDxfImporter.SampleEllipse (korak iz najmanjeg polumjera zakrivljenosti b²/a,
/// tolerancija 0,01 mm, 8 … 4096 tetiva). ACadSharp daje glavnu os kao vektor i omjer, parametre u radijanima.
/// </summary>
static List<ISegment> EllipseSegs(Ellipse ellipse, Matrix3x2d parent, ConversionLog log, string handle)
{
    var m = Ocs(ellipse.Normal.X, ellipse.Normal.Y, ellipse.Normal.Z, parent, log, handle);
    if (m is null)
    {
        return [];
    }

    // Ime svojstva glavne osi razlikuje se po verzijama ACadSharpa (master: MajorAxisEndPoint; 2.3.1-beta: EndPoint).
    var major = MajorAxis(ellipse);
    if (major is null)
    {
        log.Failed.Add($"Ellipse {handle}: ne nalazim glavnu os (MajorAxisEndPoint/EndPoint) u ovoj verziji ACadSharpa");
        return [];
    }

    var a = Math.Sqrt((major.Value.X * major.Value.X) + (major.Value.Y * major.Value.Y));
    var b = a * ellipse.RadiusRatio;
    if (a < Tolerance.Geometric || b < Tolerance.Geometric)
    {
        log.Warnings.Add("DEGENERATE_ENTITY: ELLIPSE bez upotrebljive geometrije preskočena.");
        return [];
    }

    var start = ellipse.StartParameter;
    var range = MathUtil.NormalizeAngle(ellipse.EndParameter - start);
    var full = range < Tolerance.Angular;
    if (full)
    {
        range = Math.Tau;
    }

    var ratio = Math.Min(0.01 / ((b * b) / a), 1.0);
    var maxStep = 2.0 * Math.Acos(1.0 - ratio);
    var steps = Math.Clamp((int)Math.Ceiling(range / maxStep), 8, Tessellation.MaxChordsPerArc);
    var rotation = Math.Atan2(major.Value.Y, major.Value.X);
    var cosR = Math.Cos(rotation);
    var sinR = Math.Sin(rotation);
    var points = new List<Point2>(steps + 1);
    for (var i = 0; i <= steps; i++)
    {
        var t = start + (range * i / steps);
        var ex = a * Math.Cos(t);
        var ey = b * Math.Sin(t);
        points.Add(new Point2(ellipse.Center.X + (ex * cosR) - (ey * sinR), ellipse.Center.Y + (ex * sinR) + (ey * cosR)));
    }

    var segments = new List<ISegment>();
    var previous = m.Value.TransformPoint(points[0]);
    var first = previous;
    for (var i = 1; i < points.Count; i++)
    {
        var current = m.Value.TransformPoint(points[i]);
        if (previous.DistanceTo(current) >= Tolerance.Geometric)
        {
            segments.Add(new LineSeg(previous, current));
            log.TessPoints.Add(ContourInfo.Key(previous));
            previous = current;
        }
    }

    if (full && previous.DistanceTo(first) >= Tolerance.Geometric)
    {
        segments.Add(new LineSeg(previous, first));
    }

    log.Warnings.Add("ELLIPSE_TESSELLATED: ELLIPSE tesselirana u linijske segmente.");
    return segments;
}

static (double X, double Y)? MajorAxis(Ellipse ellipse)
{
    foreach (var name in new[] { "MajorAxisEndPoint", "EndPoint" })
    {
        var value = typeof(Ellipse).GetProperties().FirstOrDefault(p => p.Name == name && p.DeclaringType == typeof(Ellipse))?.GetValue(ellipse)
            ?? typeof(Ellipse).GetProperties().FirstOrDefault(p => p.Name == name)?.GetValue(ellipse);
        if (value is null)
        {
            continue;
        }

        var t = value.GetType();
        double Read(string member) => Convert.ToDouble(
            t.GetProperties().FirstOrDefault(p => p.Name == member)?.GetValue(value) ?? t.GetField(member)?.GetValue(value),
            CultureInfo.InvariantCulture);
        return (Read("X"), Read("Y"));
    }

    return null;
}

/// <summary>Potpis entiteta modelskog prostora (tip×broj, sortirano) — za razinu 1 (čitanje).</summary>
static string Signature(IEnumerable<Entity> entities)
    => string.Join(", ", entities.GroupBy(e => e.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}×{g.Count()}"));

static Matrix3x2d? Ocs(double nx, double ny, double nz, Matrix3x2d units, ConversionLog log, string handle)
{
    if (Math.Abs(nx) > Tolerance.Relative || Math.Abs(ny) > Tolerance.Relative)
    {
        log.Failed.Add($"{handle}: proizvoljna 3D normala ({nx:0.###}, {ny:0.###}, {nz:0.###}) — preskočeno");
        return null;
    }

    return nz < 0 ? Matrix3x2d.CreateScale(-1.0, 1.0) * units : units;
}

static List<ISegment> LineLike(double x1, double y1, double x2, double y2, Matrix3x2d m, ConversionLog log, string handle)
{
    var a = m.TransformPoint(new Point2(x1, y1));
    var b = m.TransformPoint(new Point2(x2, y2));
    if (a.DistanceTo(b) < Tolerance.Geometric)
    {
        log.Warnings.Add("DEGENERATE_ENTITY: LINE nulte duljine preskočena.");
        return [];
    }

    return [new LineSeg(a, b)];
}

static List<ISegment> ArcLike(
    double cx, double cy, double r, double startRad, double endRad, bool full,
    double nx, double ny, double nz, Matrix3x2d units, ConversionLog log, string handle)
{
    var m = Ocs(nx, ny, nz, units, log, handle);
    if (m is null)
    {
        return [];
    }

    if (r < Tolerance.Geometric)
    {
        log.Warnings.Add("DEGENERATE_ENTITY: luk/krug polumjera ~0 preskočen.");
        return [];
    }

    var start = full ? 0.0 : startRad;
    var sweep = full ? Math.Tau : MathUtil.NormalizeAngle(endRad - startRad);
    if (sweep * r < Tolerance.Geometric)
    {
        sweep = Math.Tau;
        log.Warnings.Add("ARC_EQUAL_ANGLES: ARC s jednakim kutovima tretiran kao puni krug.");
    }

    var segments = SegmentTransform.Transform(new ArcSeg(new Point2(cx, cy), r, start, sweep), m.Value, 0.01, out _);
    return segments.ToList();
}

static List<ISegment> Poly(LwPolyline poly, Matrix3x2d units, ConversionLog log, string handle)
{
    var m = Ocs(poly.Normal.X, poly.Normal.Y, poly.Normal.Z, units, log, handle);
    var vertices = poly.Vertices;
    if (m is null || vertices.Count < 2)
    {
        if (m is not null)
        {
            log.Warnings.Add("DEGENERATE_ENTITY: LWPOLYLINE s manje od 2 vrha preskočena.");
        }

        return [];
    }

    var segments = new List<ISegment>();
    var pairs = poly.IsClosed ? vertices.Count : vertices.Count - 1;
    for (var i = 0; i < pairs; i++)
    {
        var v0 = vertices[i];
        var v1 = vertices[(i + 1) % vertices.Count];
        var a = new Point2(v0.Location.X, v0.Location.Y);
        var b = new Point2(v1.Location.X, v1.Location.Y);
        if (a.DistanceTo(b) < Tolerance.Geometric)
        {
            log.Warnings.Add("DEGENERATE_ENTITY: Duplicirani vrh polyline preskočen.");
            continue;
        }

        ISegment local = Math.Abs(v0.Bulge) < Tolerance.Angular ? new LineSeg(a, b) : ArcSeg.FromBulge(a, b, v0.Bulge);
        segments.AddRange(SegmentTransform.Transform(local, m.Value, 0.01, out _));
    }

    return segments;
}

/// <summary>
/// SPLINE u spikeu: ACadSharp 2.3.1-beta NEMA PolygonalVertexes/IsClosed (postoje tek na master grani), pa se NURBS
/// krivulja računa ovdje (de Boor nad ControlPoints/Knots/Weights/Degree, jednoliko po parametru). Uzorkovanje kao
/// INOSTVOR uvoz: 32 → 256, konvergencija duljine 1e-3. Spline samo s fit točkama → neuspjela pretvorba (zapisano).
/// Zatvorenost: ako se prva i zadnja točka poklapaju, kontura je zatvorena sama od sebe.
/// </summary>
static List<ISegment> SplineSegs(Spline spline, Matrix3x2d units, ConversionLog log, string handle)
{
    var cps = spline.ControlPoints;
    var knots = spline.Knots;
    var degree = Convert.ToInt32(spline.Degree, CultureInfo.InvariantCulture);
    var n = cps.Count;
    if (n < 2 || degree < 1 || knots.Count < n + degree + 1)
    {
        log.Failed.Add($"Spline {handle}: nema kontrolnih točaka/čvorova (samo fit točke?) — cp={n}, čvorova={knots.Count}, stupanj={degree}");
        return [];
    }

    var weights = spline.Weights.Count == n ? spline.Weights.ToList() : Enumerable.Repeat(1.0, n).ToList();
    var u0 = knots[degree];
    var u1 = knots[n];

    Point2 Eval(double u)
    {
        var k = degree;
        for (var i = degree; i < n; i++)
        {
            if (knots[i] <= u && knots[i] < knots[i + 1])
            {
                k = i;
            }
        }

        var dx = new double[degree + 1];
        var dy = new double[degree + 1];
        var dw = new double[degree + 1];
        for (var j = 0; j <= degree; j++)
        {
            var cp = cps[j + k - degree];
            var w = weights[j + k - degree];
            dx[j] = cp.X * w;
            dy[j] = cp.Y * w;
            dw[j] = w;
        }

        for (var r = 1; r <= degree; r++)
        {
            for (var j = degree; j >= r; j--)
            {
                var left = knots[j + k - degree];
                var right = knots[j + 1 + k - r];
                var alpha = right - left == 0 ? 0 : (u - left) / (right - left);
                dx[j] = ((1 - alpha) * dx[j - 1]) + (alpha * dx[j]);
                dy[j] = ((1 - alpha) * dy[j - 1]) + (alpha * dy[j]);
                dw[j] = ((1 - alpha) * dw[j - 1]) + (alpha * dw[j]);
            }
        }

        return new Point2(dx[degree] / dw[degree], dy[degree] / dw[degree]);
    }

    List<Point2> Sample(int precision)
    {
        var pts = new List<Point2>(precision + 1);
        for (var i = 0; i <= precision; i++)
        {
            pts.Add(Eval(u0 + ((u1 - u0) * i / precision)));
        }

        return pts;
    }

    static double Len(List<Point2> pts)
    {
        var len = 0.0;
        for (var i = 1; i < pts.Count; i++)
        {
            len += pts[i - 1].DistanceTo(pts[i]);
        }

        return len;
    }

    var precision = 32;
    var points = Sample(precision);
    var length = Len(points);
    while (precision < 256)
    {
        precision *= 2;
        var refined = Sample(precision);
        var refinedLength = Len(refined);
        var converged = Math.Abs(refinedLength - length) <= Math.Max(refinedLength, 1.0) * 1e-3;
        points = refined;
        length = refinedLength;
        if (converged)
        {
            break;
        }
    }

    var world = points.Select(units.TransformPoint).ToList();
    var segments = new List<ISegment>();
    for (var i = 1; i < world.Count; i++)
    {
        if (world[i - 1].DistanceTo(world[i]) < Tolerance.Geometric)
        {
            continue;
        }

        segments.Add(new LineSeg(world[i - 1], world[i]));
        log.TessPoints.Add(ContourInfo.Key(world[i - 1]));
    }

    log.Warnings.Add("SPLINE_TESSELLATED: SPLINE tesseliran u linijske segmente.");
    return segments;
}

static Comparison Compare(SideResult a, SideResult b)
{
    var freeB = b.Contours.ToList();
    var matched = new List<Match>();
    var unmatchedA = new List<ContourInfo>();
    foreach (var ca in a.Contours.OrderByDescending(c => c.Length))
    {
        var best = freeB
            .Select(cb => (cb, d: ca.Bounds.Center.DistanceTo(cb.Bounds.Center) + Math.Abs(ca.Length - cb.Length)))
            .OrderBy(x => x.d)
            .FirstOrDefault();
        if (best.cb is null || best.d > Math.Max(1.0, 0.05 * ca.Length))
        {
            unmatchedA.Add(ca);
            continue;
        }

        freeB.Remove(best.cb);
        matched.Add(new Match(ca, best.cb, Hausdorff(ca.Samples, best.cb.Samples), best.cb.Tessellated || ca.Tessellated));
    }

    var exact = matched.Where(m => !m.Tessellated).ToList();
    var tess = matched.Where(m => m.Tessellated).ToList();
    return new Comparison(
        matched, unmatchedA, freeB,
        exact.Count == 0 ? 0 : exact.Max(m => m.Hausdorff),
        tess.Count == 0 ? 0 : tess.Max(m => m.Hausdorff),
        matched.Count == 0 ? 0 : matched.Max(m => Math.Abs(m.A.Length - m.B.Length)),
        matched.Count == 0 ? 0 : matched.Max(m => Math.Abs(m.A.Area - m.B.Area)),
        matched.Count(m => m.A.Kind != m.B.Kind || m.A.IsClosed != m.B.IsClosed),
        matched.Count(m => m.A.IsClosed && m.A.Orientation != m.B.Orientation),
        exact.Count(m => m.A.Arcs != m.B.Arcs));
}

static double Hausdorff(IReadOnlyList<Point2> p, IReadOnlyList<Point2> q)
    => Math.Max(OneSided(p, q), OneSided(q, p));

static double OneSided(IReadOnlyList<Point2> from, IReadOnlyList<Point2> to)
{
    var worst = 0.0;
    foreach (var pt in from)
    {
        var best = double.MaxValue;
        for (var i = 0; i + 1 < to.Count; i++)
        {
            best = Math.Min(best, new LineSeg(to[i], to[i + 1]).DistanceTo(pt));
        }

        if (to.Count == 1)
        {
            best = pt.DistanceTo(to[0]);
        }

        worst = Math.Max(worst, best);
    }

    return worst;
}

static string FindRepoRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
    {
        dir = dir.Parent;
    }

    return dir?.FullName ?? throw new InvalidOperationException("Inostvor.sln nije pronađen iznad " + start);
}

static string Sha(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
}

static string DwgMagic(string path)
{
    using var stream = File.OpenRead(path);
    var buffer = new byte[6];
    var read = stream.Read(buffer, 0, 6);
    return Encoding.ASCII.GetString(buffer, 0, read);
}

static string DxfVersion(string path)
{
    using var reader = new StreamReader(path);
    string? line;
    while ((line = reader.ReadLine()) is not null)
    {
        if (line.Trim() == "$ACADVER")
        {
            reader.ReadLine();
            return reader.ReadLine()?.Trim() ?? "?";
        }
    }

    return "(nema $ACADVER — R12 ili binarni?)";
}

static void AppendCounts(StringBuilder sb, IEnumerable<string> names)
{
    foreach (var g in names.GroupBy(n => n).OrderBy(g => g.Key, StringComparer.Ordinal))
    {
        sb.AppendLine($"- {g.Key}: {g.Count()}");
    }

    sb.AppendLine();
}

static void AppendNotifications(StringBuilder sb, string source, List<NotificationEventArgs> notes)
{
    sb.AppendLine($"Notifikacije {source}: {notes.Count}");
    foreach (var g in notes.GroupBy(n => $"{n.NotificationType}: {n.Message}").OrderByDescending(g => g.Count()).Take(40))
    {
        sb.AppendLine($"- [{g.Count()}×] {g.Key}");
    }

    sb.AppendLine();
}

static string Box(Aabb b) => $"[{b.MinX:0.###}, {b.MinY:0.###}] – [{b.MaxX:0.###}, {b.MaxY:0.###}] ({b.Width:0.###} × {b.Height:0.###})";

sealed record SideResult(
    string Name, bool Success, string? Error, string Units, double Scale, int EntityCount, int SegmentCount,
    IReadOnlyDictionary<string, int> SourceTypes, IReadOnlyList<string> Warnings, IReadOnlyList<ContourInfo> Contours, Aabb TotalBounds);

sealed record Match(ContourInfo A, ContourInfo B, double Hausdorff, bool Tessellated);

sealed record Comparison(
    IReadOnlyList<Match> Matched, IReadOnlyList<ContourInfo> UnmatchedA, IReadOnlyList<ContourInfo> UnmatchedB,
    double MaxHausdorffExact, double MaxHausdorffTessellated, double MaxDLength, double MaxDArea,
    int KindMismatches, int OrientationMismatches, int ArcMismatches);

sealed record ContourInfo(
    int Index, ContourKind Kind, bool IsClosed, int Lines, int Arcs, int FullCircles,
    double Length, double Area, Aabb Bounds, IReadOnlyList<Point2> Samples, string Orientation, bool Tessellated)
{
    /// <summary>Uzorci: krajevi svakog segmenta + 32 točke po luku — dovoljno za Hausdorff i površinu.</summary>
    public static ContourInfo From(int index, Contour c, IReadOnlySet<(long, long)> tessellatedPoints)
    {
        var tessellated = tessellatedPoints.Count > 0 && c.Polyline.Any(sg => tessellatedPoints.Contains(Key(sg.StartPoint)));
        var samples = new List<Point2>();
        var lines = 0;
        var arcs = 0;
        var full = 0;
        foreach (var s in c.Polyline)
        {
            var steps = 1;
            if (s is ArcSeg arc)
            {
                arcs++;
                if (arc.IsFullCircle)
                {
                    full++;
                }

                steps = 32;
            }
            else
            {
                lines++;
            }

            for (var i = 0; i <= steps; i++)
            {
                if (i == 0 && samples.Count > 0)
                {
                    continue;
                }

                samples.Add(s.PointAt((double)i / steps));
            }
        }

        var area = 0.0;
        var signed = 0.0;
        if (c.IsClosed && samples.Count > 2)
        {
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                var q = samples[(i + 1) % samples.Count];
                area += (p.X * q.Y) - (q.X * p.Y);
            }

            signed = area;
            area = Math.Abs(area) / 2.0;
        }

        var orientation = !c.IsClosed ? "—" : signed > 0 ? "CCW" : "CW";
        return new ContourInfo(index, c.Kind, c.IsClosed, lines, arcs, full, c.Length, area, c.Bounds, samples, orientation, tessellated);
    }

    /// <summary>Ključ točke za prepoznavanje teseliranih vrhova (zaokruženo na 1e-6 mm).</summary>
    public static (long, long) Key(Point2 p) => ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6));
}

sealed class ConversionLog
{
    public bool IgnoreLayerIsOn { get; init; }

    public string Units { get; set; } = "";

    public double Scale { get; set; } = 1.0;

    public Dictionary<string, int> Converted { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> Unsupported { get; } = new(StringComparer.Ordinal);

    public List<string> Failed { get; } = [];

    public List<string> Warnings { get; } = [];

    public HashSet<(long, long)> TessPoints { get; } = [];

    public Dictionary<string, int> Hidden { get; } = new(StringComparer.Ordinal);

    public List<string> InsertDetails { get; } = [];

    public static void Count(Dictionary<string, int> map, string key) => map[key] = map.GetValueOrDefault(key) + 1;
}
