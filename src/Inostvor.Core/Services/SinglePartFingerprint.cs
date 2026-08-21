using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-032: otisci po fazi za DIRTY-lanac Single Parta. Uzvodni otisak ulazi u nizvodni → promjena uzvodno
/// mijenja sve nizvodno. „Part toolpath" otisak je <see cref="Inostvor.Core.Abstractions.PartProcessingFingerprint"/>
/// (ADR-014; već pokriva geometriju/nul-točku/isključenja/tehnologiju).
///
/// PLACEMENT INVARIANT (odluka D): <see cref="SheetProgram"/> otisak ovisi o placementu (pozicija, rotacija,
/// mirror) ali NE o dimenzijama lima — pa promjena SAMO dimenzije lima (uz nepromijenjen placement) NE mijenja
/// otisak i ne regenerira putanju. Rotacija/pozicija/nul-točka mijenjaju otisak → Toolpath i G-code su dirty.
/// </summary>
public static class SinglePartFingerprint
{
    /// <summary>Otisak SHEET PROGRAMA (izlazna putanja) = part-toolpath otisak + placement (bez dimenzija lima).</summary>
    public static string SheetProgram(string partToolpathFingerprint, Placement placement)
    {
        ArgumentNullException.ThrowIfNull(partToolpathFingerprint);
        ArgumentNullException.ThrowIfNull(placement);

        var s = new StringBuilder();
        s.Append("pt=").Append(partToolpathFingerprint).Append('\n');
        s.Append("pos=").Append(Inv(placement.Position.X)).Append(',').Append(Inv(placement.Position.Y)).Append('\n');
        s.Append("rot=").Append(Inv(placement.RotationDegrees)).Append('\n');
        s.Append("mirror=").Append(placement.Mirror).Append('\n');
        return Hash(s.ToString());
    }

    /// <summary>
    /// ADR-035 Inc 1 — KLJUČ VALJANOSTI per-part toolpath cachea. Ugovor (i NIŠTA više):
    /// <c>sheetProgramFingerprint</c> (= geometrija + placement + debljina + tehnologija-snapshot; ADR-014
    /// preko <see cref="SheetProgram"/>) + <c>material</c> + <c>pipelineVersion</c>.
    ///
    /// <c>material</c> je EKSPLICITAN jer <see cref="Inostvor.Core.Abstractions.PartProcessingFingerprint"/>
    /// (ADR-014) namjerno IZOSTAVLJA materijal, a ADR-034 veže tehnologiju uz Material+Thickness — pa promjena
    /// materijala mora invalidirati putanju. <c>Machine</c> NAMJERNO NIJE u ključu (ADR-034: mijenja samo G-code).
    /// Save/Load: podudaran ključ → cache valjan (Ready smije ostati); nepodudaran → odbaci → ponovni izračun.
    /// </summary>
    public static string ToolpathValidity(string sheetProgramFingerprint, string material, int pipelineVersion)
    {
        ArgumentNullException.ThrowIfNull(sheetProgramFingerprint);
        ArgumentNullException.ThrowIfNull(material);

        var s = new StringBuilder();
        s.Append("sp=").Append(sheetProgramFingerprint).Append('\n');
        s.Append("material=").Append(material.Trim()).Append('\n');
        s.Append("pipeline=").Append(pipelineVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return Hash(s.ToString());
    }

    /// <summary>Otisak G-CODE-a = sheet-program otisak + stroj + postprocesor + politika pauze.</summary>
    public static string GCode(string sheetProgramFingerprint, Guid machineId, string postProcessorId, PausePolicy pause)
    {
        ArgumentNullException.ThrowIfNull(sheetProgramFingerprint);
        ArgumentNullException.ThrowIfNull(postProcessorId);
        ArgumentNullException.ThrowIfNull(pause);

        var s = new StringBuilder();
        s.Append("sp=").Append(sheetProgramFingerprint).Append('\n');
        s.Append("machine=").Append(machineId).Append('\n');
        s.Append("post=").Append(postProcessorId).Append('\n');
        s.Append("pause=").Append(pause.Enabled).Append(':').Append(Inv(pause.IntervalMinutes))
            .Append(':').Append(pause.PauseAtSafePoint).Append('\n');
        return Hash(s.ToString());
    }

    private static string Inv(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Hash(string canonical)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
}
