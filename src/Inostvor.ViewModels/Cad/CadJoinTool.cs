using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// JOIN: spaja odabrane dužine, lukove i otvorene polilinije koji se dodiruju u polilinije (vidi <see cref="CadJoin"/>). Rezultat
/// zamjenjuje izvorne objekte kao JEDAN korak Undo/Redo; ako ništa nije moguće spojiti, nema nikakve izmjene i ispisuje se razlog.
/// Opcije: F tolerancija spoja, W što je s različitim širinama na spoju (zadano: odbij).
/// </summary>
internal sealed class CadJoinTool() : CadSelectTool([])
{
    internal const string HelpMessage =
        "JOIN spaja objekte koji se dodiruju u polilinije (jedan korak Undo).\n"
        + "  Spaja: dužine, lukove i otvorene polilinije; lukovi ostaju lukovi, smjer se prilagođava automatski.\n"
        + "  Zatvoreni lanac daje zatvorenu polilineju. Spoj se ne izvodi ako se u točki susreću više od dva kraja.\n"
        + "  F: tolerancija spoja. W: različite širine na spoju — odbij (zadano) ili zadrži širinu svakog segmenta.\n"
        + "  Ne spaja: kružnice, elipse, splineove, kote ni zatvorene polilinije.";

    private double _fuzz = CadJoin.DefaultTolerance;
    private bool _awaitFuzz;
    private CadJoinWidthMode _widths = CadJoinWidthMode.Refuse;

    public override string Name => "JOIN";

    public override string? HelpText => HelpMessage;

    public override bool AcceptsNumber => _awaitFuzz;

    public override string Prompt => Inv(
        $"JOIN Odaberite objekte za spajanje (klik ili okvir) ili [ALL/P/F(uzz) {_fuzz:0.######}/W(idth): {(_widths == CadJoinWidthMode.Refuse ? "odbij" : "zadrži")}], pa Enter:");

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!_awaitFuzz)
        {
            return base.Number(env, value);
        }

        _awaitFuzz = false;
        if (!double.IsFinite(value) || value <= 0)
        {
            return CadToolOutcome.Say("JOIN: tolerancija mora biti veća od 0.");
        }

        _fuzz = value;
        return CadToolOutcome.Say(Inv($"  Tolerancija spoja: {_fuzz:0.######}"));
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        switch (keyword)
        {
            case "F" or "FUZZ":
                _awaitFuzz = true;
                return CadToolOutcome.Say(Inv($"JOIN: upišite toleranciju spoja <{_fuzz:0.######}>:"));
            case "W" or "WIDTH":
                _widths = _widths == CadJoinWidthMode.Refuse ? CadJoinWidthMode.Keep : CadJoinWidthMode.Refuse;
                return CadToolOutcome.Say(_widths == CadJoinWidthMode.Refuse
                    ? "  Različite širine na spoju: spoj se odbija."
                    : "  Različite širine na spoju: širine segmenata se zadržavaju (skok širine je dopušten).");
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        ArgumentNullException.ThrowIfNull(env);
        var outcome = Run(env.Selected, _fuzz, _widths);
        return outcome.Edit is null ? new CadToolOutcome(null, outcome.Message) : outcome;
    }

    /// <summary>Spaja zadane objekte; bez izmjene (samo poruka s razlogom) kad ništa nije moguće spojiti.</summary>
    internal static CadToolOutcome Run(IReadOnlyList<CadEntity> chosen, double tolerance = CadJoin.DefaultTolerance, CadJoinWidthMode widths = CadJoinWidthMode.Refuse)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say("JOIN: odaberite barem dva objekta (klik ili okvir), pa Enter.");
        }

        var result = CadJoin.Join(chosen, tolerance, widths);
        var notes = result.Notes.Select(n => "  " + n).ToList();
        if (result.Groups.Count == 0)
        {
            var head = chosen.Count < 2
                ? "JOIN: potrebna su barem dva objekta; ništa nije promijenjeno."
                : "JOIN: objekti se ne mogu spojiti (krajevi se ne dodiruju ili nisu podržani); ništa nije promijenjeno.";
            return CadToolOutcome.Say(string.Join('\n', new[] { head }.Concat(notes)));
        }

        var remove = new List<int>();
        var replace = new List<CadEntity>();
        var joined = 0;
        foreach (var group in result.Groups)
        {
            replace.Add(group.Result);
            joined += group.SourceIds.Count;
            remove.AddRange(group.SourceIds.Where(id => id != group.Result.Id));
        }

        var description = Inv($"JOIN ({joined} → {result.Groups.Count})");
        var message = string.Join('\n', new[] { "  " + description }.Concat(notes));
        return new CadToolOutcome(new CadToolEdit(remove, [], replace, description), message, End: true);
    }
}
