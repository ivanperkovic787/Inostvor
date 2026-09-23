using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Sdk.Post;

/// <summary>
/// Rezultat postprocesiranja: tekst G-koda + metapodaci.
///
/// <para><b>Razlika koju treba poštovati (042-1f):</b> <see cref="Warnings"/> znači „program postoji,
/// ali pogledaj ovo"; <see cref="Errors"/> znači „program NIJE proizvodno valjan". Uz greške je
/// <see cref="GCode"/> prazan — namjerno, jer je djelomičan program opasniji od nikakvog.</para>
/// </summary>
public sealed record PostResult(string GCode, string FileExtension, IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Razlozi zbog kojih se program NE SMIJE predati stroju — npr. sekvenca traži vrijednost koja ne
    /// postoji.
    ///
    /// <para>Nisu iznimke jer od 042-4 sekvenca postaje korisnički PODATAK: neispravna konfiguracija je
    /// očekivano stanje koje treba prijaviti, a ne kvar programa. Iznimka ostaje rezervirana za ono što
    /// u ispravnom radu ne može nastupiti.</para>
    /// </summary>
    public IReadOnlyList<string> Errors { get; init; } = [];
}

/// <summary>
/// Postprocesor: FORMATIRA gotov ToolpathProgram u G-kod. STROGA GRANICA
/// ODGOVORNOSTI (zahtjev vlasnika projekta): smije formatirati, emitirati
/// naredbe, dodati zaglavlje/završetak i kontrolerske sekvence — NIKAD ne
/// smije mijenjati redoslijed rezanja, leadove, kerf ili geometriju. Program
/// je 100% gotov prije ulaska ovamo.
/// </summary>
public interface IPostProcessor
{
    /// <summary>Emitira jedan dio.</summary>
    PostResult Generate(ToolpathProgram program);

    /// <summary>Emitira cijeli lim (ADR-012) — isti emitter, sve operacije redom.</summary>
    PostResult Generate(SheetProgram sheet);

    /// <summary>
    /// ADR-027: emitira dio uz operatersku pauzu (M0) na sigurnim točkama prema <see cref="PausePolicy"/>.
    /// Default (za pluginove koji ne podržavaju pauzu) delegira na verziju bez pauze — nula prekida.
    /// </summary>
    PostResult Generate(ToolpathProgram program, PausePolicy pausePolicy) => Generate(program);
}

/// <summary>
/// Plugin postprocesora (ADR-004): Mach3, EC300 i SVI budući (Mach4, LinuxCNC,
/// GRBL, EdingCNC, Fanuc, Haas, Siemens, ESS, Masso, PlanetCNC…) implementiraju
/// ISTI kontrakt, bez privilegija. Dodavanje kontrolera = nova registracija,
/// nula izmjena jezgre.
/// </summary>
public interface IPostProcessorPlugin
{
    /// <summary>Stabilan id, npr. "inostvor.post.mach3".</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>Zadani dijalekt — polazna točka koju profil/korisnik (i budući editor) smije prilagoditi.</summary>
    GCodeDialect DefaultDialect { get; }

    /// <summary>Stvori postprocesor za KONKRETAN stroj (dijalekt + profil su odvojeni pojmovi).</summary>
    IPostProcessor Create(GCodeDialect dialect, MachineProfile profile);
}

/// <summary>Katalog registriranih postprocesora (DI); rezolucija po id-u.</summary>
public interface IPostProcessorCatalog
{
    IReadOnlyList<IPostProcessorPlugin> Plugins { get; }

    IPostProcessorPlugin? Find(string id);
}
