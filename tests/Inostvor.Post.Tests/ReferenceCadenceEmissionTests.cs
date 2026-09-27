using Inostvor.Core.Model.Machines;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// ADR-046 §5.4 — R-2: kadenca re-referenciranja spojena na emisiju.
///
/// <para>Zlatni program ima dvije sekvence: probod u (10,15) s rezom 105 mm, pa probod u (100,0).
/// Ukupan put do drugog proboda je reda 200 mm, pa prag od 1000 mm sigurno ne prekoračuje — time je
/// druga sekvenca bez reference, a prva je ima uvijek.</para>
/// </summary>
public sealed class ReferenceCadenceEmissionTests
{
    private static int Count(string text, string needle) => text.Split(needle).Length - 1;

    private static MachineProfile Profile(double referenceDistanceMm)
        => BuiltInMachineProfiles.Mach3Plasma with
        {
            ProbeMacro = "M31",
            ReferenceDistanceMm = referenceDistanceMm,
        };

    private static string Emit(MachineProfile profile)
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, profile).Generate(GoldenTestProgram.Build()).GCode;
    }

    /// <summary>
    /// UGOVOR MIGRACIJE: prag 0 je zatečeno ponašanje — sonda prije svakog proboda. O ovome ovise svi
    /// postojeći goldeni.
    /// </summary>
    [Fact]
    public void PragNula_SondaPrijeSvakogProboda()
        => Count(Emit(Profile(0.0)), "M31").ShouldBe(2);

    /// <summary>Default profila je 0, pa profil koji se ne dira mora dati isto.</summary>
    [Fact]
    public void ProfilBezPostavljenogPraga_PonasaSeKaoNula()
    {
        var bezPostavke = BuiltInMachineProfiles.Mach3Plasma with { ProbeMacro = "M31" };

        Emit(bezPostavke).ShouldBe(Emit(Profile(0.0)));
    }

    /// <summary>Velik prag: referencira se samo prvi probod, jer prvi uvijek referencira.</summary>
    [Fact]
    public void VelikPrag_SamoPrviProbod()
        => Count(Emit(Profile(1000.0)), "M31").ShouldBe(1);

    /// <summary>
    /// JEZGRA INKREMENTA, prva polovica: preskočen <c>Probe</c> ne smije primijeniti svoj
    /// <c>ResetsModalFeed</c>.
    ///
    /// <para>Uz prag 0 svaka sekvenca sondira, pa se posmak resetira i <c>F3000</c> izlazi dvaput
    /// (postojeće ponašanje, zaključano u <c>PostArchitectureTests</c>). Uz velik prag druga sekvenca ne
    /// sondira — stroj nije dirao posmak, pa se <c>F</c> ne smije ponovno emitirati.</para>
    /// </summary>
    [Fact]
    public void PreskocenProbe_NeResetiraPosmak()
    {
        Count(Emit(Profile(0.0)), "F3000").ShouldBe(2);      // sondira → reset → F po sekvenci
        Count(Emit(Profile(1000.0)), "F3000").ShouldBe(1);   // ne sondira → F ostaje modalan
    }

    /// <summary>
    /// JEZGRA INKREMENTA, druga polovica: drugi rez doista NASTAVLJA bez <c>F</c>, a ne da je <c>F</c>
    /// otišao nekamo drugdje. Provjerava se sam redak reza nakon drugog proboda.
    /// </summary>
    [Fact]
    public void RezNakonPreskocenogProbea_NemaVlastitiF()
    {
        var lines = Emit(Profile(1000.0)).Split('\n');

        // Druga sekvenca je LUK, i to G03 — sweep zlatnog programa je pozitivan (CCW). Traže se oba
        // koda da test ne ovisi o smjeru fixture geometrije.
        var luk = lines.Single(l =>
            l.StartsWith("G02", StringComparison.Ordinal) || l.StartsWith("G03", StringComparison.Ordinal));

        luk.ShouldNotContain("F");
    }

    /// <summary>
    /// Prag mora doista dolaziti iz PROFILA STROJA, a ne biti konstanta u postu — dva profila, isti
    /// program, različit broj sondiranja.
    /// </summary>
    [Fact]
    public void PragDolaziIzProfilaStroja()
        => Emit(Profile(0.0)).ShouldNotBe(Emit(Profile(1000.0)));

    /// <summary>
    /// Stroj bez sonde ostaje bez sonde bez obzira na prag — prazan makro je i dalje samostalan razlog
    /// za preskakanje, neovisan o kadenci.
    /// </summary>
    [Fact]
    public void BezProbeMakroa_PragNistaNeMijenja()
    {
        var bezSonde = BuiltInMachineProfiles.Mach3Plasma with { ReferenceDistanceMm = 0.0 };

        Emit(bezSonde).ShouldNotContain("M31");
        Count(Emit(bezSonde), "F3000").ShouldBe(1);   // nema sondiranja → nema reseta posmaka
    }
}
