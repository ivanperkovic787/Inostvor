using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Sdk.Import;

namespace Inostvor.ViewModels;

/// <summary>
/// R3-E E2 (R3-D20): formati crteža koje aplikacija uvozi. Ekstenzije za birače dolaze iz usmjerivača uvoza
/// (<see cref="ImportRouter.SupportedExtensions"/>) — jedan izvor istine; bez usmjerivača (testovi s lažnim
/// importerom) ostaje dosadašnji <c>.dxf</c>. Format izvora određuje se samo po ekstenziji.
/// </summary>
internal static class ImportFormats
{
    /// <summary>Natpis komande za dodavanje crteža (Explorer).</summary>
    public const string AddDrawingLabel = "Dodaj crtež (DXF/DWG)";

    private static readonly string[] DxfOnly = [".dxf"];

    public static IReadOnlyList<string> Extensions(IDxfImporter? importer)
        => importer is ImportRouter router ? router.SupportedExtensions : DxfOnly;

    /// <summary>Format po ekstenziji, velikim slovima bez točke (<c>.dwg</c> → <c>DWG</c>); bez ekstenzije → <c>DXF</c>.</summary>
    public static string FormatOf(string path)
    {
        var extension = Path.GetExtension(path ?? string.Empty);
        return extension.Length > 1 ? extension[1..].ToUpperInvariant() : "DXF";
    }

    /// <summary>
    /// R3-E2b: statusna poruka za skup uvezenih crteža (Explorer, višestruki odabir). Jedan crtež → isto kao
    /// <see cref="LoadedStatus(string, ImportResult)"/>; više → zbroj preskočenih entiteta SVIH crteža.
    /// </summary>
    public static string LoadedStatus(IReadOnlyList<ImportedDrawing> imports)
    {
        ArgumentNullException.ThrowIfNull(imports);
        var ok = imports.Where(i => i.Result.Success).ToList();
        var failed = imports.Count - ok.Count;
        if (ok.Count == 1 && failed == 0)
        {
            return LoadedStatus(ok[0].Path, ok[0].Result);
        }

        var skipped = ok.Sum(i => ImportWarningSummary.CountSkipped(i.Result));
        var more = ok.Any(i => ImportWarningSummary.IsTruncated(i.Result)) ? "+" : string.Empty;
        var status = FormattableString.Invariant($"Učitano crteža: {ok.Count}");
        if (skipped > 0)
        {
            status += FormattableString.Invariant($" — preskočeno entiteta: {skipped}{more} (nepodržano ili neispravno, razlozi u konzoli)");
        }

        if (failed > 0)
        {
            status += FormattableString.Invariant($" · neuspješno: {failed} (detalji u konzoli)");
        }

        return status;
    }

    /// <summary>R3-D21: statusna poruka uvoza sa sažetkom SVIH preskočenih entiteta (razlozi su u konzoli/logu).</summary>
    public static string LoadedStatus(string path, ImportResult result)
    {
        var name = Path.GetFileName(path);
        var skipped = ImportWarningSummary.CountSkipped(result);
        if (skipped == 0)
        {
            return FormattableString.Invariant($"Učitano: {name}");
        }

        var more = ImportWarningSummary.IsTruncated(result) ? "+" : string.Empty;
        return FormattableString.Invariant($"Učitano: {name} — preskočeno entiteta: {skipped}{more} (nepodržano ili neispravno, razlozi u konzoli)");
    }
}
