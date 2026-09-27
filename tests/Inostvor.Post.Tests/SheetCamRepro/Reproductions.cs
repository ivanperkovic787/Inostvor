namespace Inostvor.Post.Tests.SheetCamRepro;

/// <summary>
/// Pet reprodukcija stvarnih SheetCAM postova iz <c>C:\Dev\sheetcam_postprocesori</c>.
///
/// <para>Svaka klasa prati strukturu svoje Lua datoteke funkciju po funkciju. Gdje je nešto namjerno
/// izostavljeno, stoji <c>RUPA</c> komentar i unos u <see cref="SheetCamPost.KnownGaps"/> — ti se unosi
/// pojavljuju u izvještaju i cijeli su smisao eksperimenta.</para>
/// </summary>
internal static class Reproductions
{
    public static IReadOnlyList<SheetCamPost> All =>
    [
        new Mach3Plasma(),
        new UccncPlasma(),
        new Mach3PlasmaNoZ(),
        new Mach3ThcPrePierce(),
        new UccncPlasmaWithScriber(),
    ];
}

/// <summary>Bazna linija — <c>Mach3 plasma.scpost</c>. Generički plazma post bez THC-a.</summary>
internal sealed class Mach3Plasma : SheetCamPost
{
    public override string SourceFile => "Mach3 plasma.scpost";

    /// <summary>Lua: <c>firstPierceTime</c>, dodatna odgoda prvog proboda. Ovdje 0, kao i u izvorniku.</summary>
    private double _firstPierce;

    protected override void OnInit()
    {
        Post.Text(" (Filename: inostvor-experiment)\n");
        Post.Text(" (Post processor: ", SourceFile, ")\n");
        Post.Text(" (Date: 2026-09-27)\n");
        Post.Text(" G21 (Units: Metric)\n");
        Post.Text(" G53 G90 G91.1 G40\n F1\n S500\n");
        _firstPierce = 0.0;
    }

    protected override void OnRapid()
    {
        Post.ModalText(" G00");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Eol();
    }

    protected override void OnMove()
    {
        Post.ModalText(" G01");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnArc()
    {
        Post.ModalText(ArcAngle < 0 ? " G03" : " G02");
        Post.NonModalNumber(" X", EndX, "0.0000");
        Post.NonModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Text(" I");
        Post.Number(ArcCentreX - CurrentX, "0.0000");
        Post.Text(" J");
        Post.Number(ArcCentreY - CurrentY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnPenDown()
    {
        if (In.Preheat > 0.001)
        {
            Post.ModalText(" G00");
            Post.ModalNumber(" Z", In.CutHeight, "0.0000");
            Post.Text("\n G04 P");
            Post.Number(In.Preheat, "0.###");
            Post.Eol();
        }

        Post.ModalText(" G00");
        Post.ModalNumber(" Z", In.PierceHeight, "0.0000");
        Post.Text("\n M03\n");
        if (In.PierceDelay > 0.001)
        {
            Post.Text(" G04 P");
            Post.Number(In.PierceDelay + _firstPierce, "0.###");
            _firstPierce = 0.0;
            Post.Eol();
        }
    }

    protected override void OnPenUp()
    {
        Post.Text(" M05\n");
        if (In.EndDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.EndDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnFinish() => Post.Text(" M05 M30\n");

    protected override void OnToolChange()
    {
        Post.Text(" M06 T");
        Post.Number(1, "0");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Text("  (Plasma)\n");
    }
}

/// <summary>
/// <c>UCCNC plasma.scpost</c>. Dijalekt je znak po znak isti kao Mach3 plasma; razlikuju se ČETIRI stvari,
/// i sve su ponašanje stroja.
/// </summary>
internal sealed class UccncPlasma : SheetCamPost
{
    public override string SourceFile => "UCCNC plasma.scpost";

    /// <summary>
    /// RUPA E — kadenca <c>M31</c> po prijeđenom putu (<c>refDistance = 250</c>) NIJE emitirana.
    ///
    /// <para>Namjerno: implementirati je značilo bi mijenjati jezgru upravo zato da bismo dokazali da
    /// jezgru treba mijenjati. Put se ipak akumulira, pa izvještaj može reći KOLIKO bi se puta
    /// <c>M31</c> pojavio.</para>
    /// </summary>
    public override IReadOnlyList<string> KnownGaps =>
    [
        FormattableString.Invariant(
            $"M31 kadenca po refDistance=250 mm nije emitirana; na ovom ulazu bi se pojavila {ExpectedReferences}x"),
    ];

    private const double RefDistance = 250.0;

    private double _dist;

    public int ExpectedReferences { get; private set; }

    protected override void OnInit()
    {
        Post.Text(" (Filename: inostvor-experiment)\n");
        Post.Text(" (Post processor: ", SourceFile, ")\n");
        Post.Text(" (Date: 2026-09-27)\n");
        Post.Text(" G21 (Units: Metric)\n");
        Post.Text(" G53 G90 G91.1 G40\n F1\n S500\n");
        _dist = 9999999.0;
    }

    protected override void OnRapid()
    {
        var len = Math.Sqrt(((EndX - CurrentX) * (EndX - CurrentX)) + ((EndY - CurrentY) * (EndY - CurrentY)));
        _dist += len;

        // Razlika prema Mach3 #2: blokira spust na visinu proboda (odradi ga OnPenDown).
        if (len < 0.001 && EndZ < CurrentZ && Math.Abs(EndZ - In.PierceHeight) < 1e-9)
        {
            return;
        }

        Post.ModalText(" G00");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Eol();
    }

    protected override void OnMove()
    {
        _dist += Math.Sqrt(((EndX - CurrentX) * (EndX - CurrentX)) + ((EndY - CurrentY) * (EndY - CurrentY)));
        Post.ModalText(" G01");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnArc()
    {
        var radius = Math.Sqrt(
            ((CurrentX - ArcCentreX) * (CurrentX - ArcCentreX)) + ((CurrentY - ArcCentreY) * (CurrentY - ArcCentreY)));
        _dist += radius * Math.Abs(ArcAngle);

        Post.ModalText(ArcAngle < 0 ? " G03" : " G02");
        Post.NonModalNumber(" X", EndX, "0.0000");
        Post.NonModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Text(" I");
        Post.Number(ArcCentreX - CurrentX, "0.0000");
        Post.Text(" J");
        Post.Number(ArcCentreY - CurrentY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnPenDown()
    {
        if (_dist >= RefDistance)
        {
            _dist = 0.0;
            ExpectedReferences++;
            // RUPA E: ovdje Lua emitira " M31\n". Namjerno izostavljeno — vidi KnownGaps.
        }

        if (In.Preheat > 0.001)
        {
            Post.ModalText(" G00");
            Post.ModalNumber(" Z", In.CutHeight, "0.0000");
            Post.Text("\n G04 P");
            Post.Number(In.Preheat, "0.###");
            Post.Eol();
        }

        Post.ModalText(" G00");
        Post.ModalNumber(" Z", In.PierceHeight, "0.0000");
        Post.Text("\n M03\n");
        if (In.PierceDelay > 0.001)
        {
            Post.Text(" G04 P");
            Post.Number(In.PierceDelay, "0.###");   // Razlika #3: bez firstPierce
            Post.Eol();
        }
    }

    protected override void OnPenUp()
    {
        Post.Text(" M05\n");
        if (In.EndDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.EndDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnFinish() => Post.Text(" M05 M30\n");

    protected override void OnToolChange()
    {
        Post.Text(" M06 T");
        Post.Number(1, "0");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Text("  (Plasma)\n");
        // Razlika #4: upozorenja o nultom posmaku su u izvorniku zakomentirana.
    }
}

/// <summary>
/// <c>Mach3 plasma no Z.scpost</c> — stroj bez Z osi. Baklja se ne spušta; visine proboda i reza
/// ne postoje u izlazu.
/// </summary>
internal sealed class Mach3PlasmaNoZ : SheetCamPost
{
    public override string SourceFile => "Mach3 plasma no Z.scpost";

    protected override void OnInit()
    {
        Post.Text(" (Filename: inostvor-experiment)\n");
        Post.Text(" (Post processor: ", SourceFile, ")\n");
        Post.Text(" (Date: 2026-09-27)\n");
        Post.Text(" G21 (Units: Metric)\n");
        Post.Text(" G53 G90 G91.1 G40\n F1\n S500\n");
    }

    protected override void OnRapid()
    {
        if (Math.Sqrt(((CurrentX - EndX) * (CurrentX - EndX)) + ((CurrentY - EndY) * (CurrentY - EndY))) < 0.001)
        {
            return;
        }

        Post.ModalText(" G00");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.Eol();
    }

    protected override void OnMove()
    {
        if (Math.Sqrt(((CurrentX - EndX) * (CurrentX - EndX)) + ((CurrentY - EndY) * (CurrentY - EndY))) < 0.001)
        {
            return;
        }

        Post.ModalText(" G01");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnArc()
    {
        Post.ModalText(ArcAngle < 0 ? " G03" : " G02");
        Post.NonModalNumber(" X", EndX, "0.0000");
        Post.NonModalNumber(" Y", EndY, "0.0000");
        Post.Text(" I");
        Post.Number(ArcCentreX - CurrentX, "0.0000");
        Post.Text(" J");
        Post.Number(ArcCentreY - CurrentY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnPenDown()
    {
        if (In.Preheat > 0.001)
        {
            Post.Text(" G04 P");
            Post.Number(In.Preheat, "0.###");
            Post.Eol();
        }

        Post.Text(" M03\n");
        if (In.PierceDelay > 0.001)
        {
            Post.Text(" G04 P");
            Post.Number(In.PierceDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnPenUp()
    {
        Post.Text(" M05\n");
        if (In.EndDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.EndDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnFinish() => Post.Text(" M05 M30\n");

    /// <summary>Izvornik ima PRAZAN OnToolChange — stroj nema izmjenu alata.</summary>
    protected override void OnToolChange()
    {
    }
}

/// <summary>
/// <c>Mach3 THC pre-pierce.scpost</c> — ISTA procesna odluka (referenciraj visinu prije proboda), ali
/// druga REPREZENTACIJA: umjesto makroa, inline slijed <c>G31</c> → <c>G92</c> → <c>G28.1</c>.
///
/// <para>Ovo je test tvrdnje ADR-046: ako jezgra odlučuje „referenciraj", a post bira kako to zapisati,
/// onda se ova tri retka moraju moći izraziti unutar postojećeg modela. Vidi
/// <c>ModelExpressivenessTests</c>.</para>
/// </summary>
internal sealed class Mach3ThcPrePierce : SheetCamPost
{
    public override string SourceFile => "Mach3 THC pre-pierce.scpost";

    /// <summary>Vrijednosti iz izvornika: brzina i dubina sondiranja te hod sklopke.</summary>
    private const double ProbeDistance = -50.0;

    private const double ProbeFeed = 1000.0;

    private const double SwitchOffset = 3.0;

    protected override void OnInit()
    {
        Post.Text(" (Filename: inostvor-experiment)\n");
        Post.Text(" (Post processor: ", SourceFile, ")\n");
        Post.Text(" (Date: 2026-09-27)\n");
        Post.Text(" G21 (Units: Metric)\n");
        Post.Text(" G53 G90 G91.1 G40\n F1\n S500\n");
    }

    protected override void OnRapid()
    {
        Post.ModalText(" G00");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Eol();
    }

    protected override void OnMove()
    {
        Post.ModalText(" G01");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    protected override void OnArc()
    {
        Post.ModalText(ArcAngle < 0 ? " G03" : " G02");
        Post.NonModalNumber(" X", EndX, "0.0000");
        Post.NonModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Text(" I");
        Post.Number(ArcCentreX - CurrentX, "0.0000");
        Post.Text(" J");
        Post.Number(ArcCentreY - CurrentY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    /// <summary>Touch-off kao TRI retka, ne kao jedan makro — jezgra razlike prema ostalima.</summary>
    protected override void OnPenDown()
    {
        Post.Text(" G31 Z");
        Post.Number(ProbeDistance, "0.0000");
        Post.Text(" F");
        Post.Number(ProbeFeed, "0.0###");
        Post.Eol();

        Post.Text(" G92 Z");
        Post.Number(SwitchOffset, "0.0000");
        Post.Eol();

        Post.Text(" G28.1 Z");
        Post.Number(0.0, "0.0000");
        Post.Eol();

        Post.ResetModal();   // nakon G92 je modalno stanje osi nepouzdano

        Post.ModalText(" G00");
        Post.ModalNumber(" Z", In.PierceHeight, "0.0000");
        Post.Text("\n M03\n");
        if (In.PierceDelay > 0.001)
        {
            Post.Text(" G04 P");
            Post.Number(In.PierceDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnPenUp()
    {
        Post.Text(" M05\n");
        if (In.EndDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.EndDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnFinish() => Post.Text(" M05 M30\n");

    protected override void OnToolChange()
    {
        Post.Text(" M06 T");
        Post.Number(1, "0");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Text("  (Plasma)\n");
    }
}

/// <summary>
/// <c>UCCNC plasma with scriber.scpost</c> — reproducirana SAMO grana baklje.
///
/// <para>Marker grana nije reproducibilna i to je REZULTAT, ne propust: traži pojmove kojih u
/// INOSTVOR toolpathu nema.</para>
/// </summary>
internal sealed class UccncPlasmaWithScriber : SheetCamPost
{
    public override string SourceFile => "UCCNC plasma with scriber.scpost";

    public override IReadOnlyList<string> KnownGaps =>
    [
        "toolClass == MarkerTool: pojam drugog alata u toolpathu ne postoji",
        "scriberX/Y/Z: offset alata po osi ne postoji u modelu",
        "scriberAxis: prebacivanje NAZIVA osi (Z -> A) ne postoji",
        "M08/M09 za graver: drugi aktuator uz baklju ne postoji",
        "M31 kadenca po refDistance=250 mm nije emitirana (isto kao UCCNC plasma)",
    ];

    protected override void OnInit()
    {
        Post.Text(" (Filename: inostvor-experiment)\n");
        Post.Text(" (Post processor: ", SourceFile, ")\n");
        Post.Text(" (Date: 2026-09-27)\n");
        Post.Text(" G21 (Units: Metric)\n");

        // RAZLIKA: drugi redoslijed, BEZ G91.1 i BEZ S500 — a I/J su i dalje inkrementalni.
        Post.Text(" F1\n G53 G90 G40\n");
    }

    protected override void OnRapid()
    {
        Post.ModalText(" G00");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Eol();
    }

    protected override void OnMove()
    {
        Post.ModalText(" G01");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    /// <summary>RAZLIKA: X/Y su ovdje MODALNI (drugdje NonModal), pa se ponovljena vrijednost izostavlja.</summary>
    protected override void OnArc()
    {
        Post.ModalText(ArcAngle < 0 ? " G03" : " G02");
        Post.ModalNumber(" X", EndX, "0.0000");
        Post.ModalNumber(" Y", EndY, "0.0000");
        Post.ModalNumber(" Z", EndZ, "0.0000");
        Post.Text(" I");
        Post.Number(ArcCentreX - CurrentX, "0.0000");
        Post.Text(" J");
        Post.Number(ArcCentreY - CurrentY, "0.0000");
        Post.ModalNumber(" F", In.FeedRate, "0.0###");
        Post.Eol();
    }

    /// <summary>Grana baklje: visina proboda PRIJE predgrijavanja (obrnuto od Mach3/UCCNC plasma).</summary>
    protected override void OnPenDown()
    {
        Post.ModalText(" G00");
        Post.Text(" Z");
        Post.Number(In.PierceHeight, "0.0000");
        Post.Eol();

        if (In.Preheat > 0)
        {
            Post.Text("\n G04 P");
            Post.Number(In.Preheat, "0.###");
            Post.Eol();
        }

        Post.Text("\n M03\n");
        if (In.PierceDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.PierceDelay, "0.###");
            Post.Eol();
        }
    }

    protected override void OnPenUp()
    {
        Post.Text(" M05\n");
        if (In.EndDelay > 0)
        {
            Post.Text(" G04 P");
            Post.Number(In.EndDelay, "0.###");
            Post.Eol();
        }
    }

    /// <summary>RAZLIKA: odmicanje na sigurnu visinu PRIJE kraja programa.</summary>
    protected override void OnFinish()
    {
        EndZ = In.SafeZ;
        OnRapid();
        Post.Text(" M05 M30\n");
    }

    /// <summary>Izvornik NEMA M06 — izmjena alata mijenja os i offsete, a to ovdje ne postoji.</summary>
    protected override void OnToolChange()
    {
    }
}
