using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// DIMSCALE / DIMLFAC u naredbenom retku: upit „Unesite novu vrijednost &lt;trenutna&gt;" (kao sistemska varijabla u AutoCAD-u). Mijenja
/// zadanu vrijednost TRENUTNOG stila za nove kote (kao korak Undo-a); postojeće kote zadržavaju svoje vrijednosti (DIMUPDATE ih izjednačuje
/// sa stilom, a pojedinačna kota mijenja se u Properties). Enter bez broja zadržava trenutnu vrijednost.
/// </summary>
internal sealed class CadDimVarTool(string variable, Func<double> current, Func<double, string?> apply) : CadTool
{
    public override string Name => variable;

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => true;

    public override string Prompt => variable + " Unesite novu vrijednost za " + variable + " <" + CadDimProperties.FormatNumber(current()) + ">:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point) => CadToolOutcome.Say("Zadajte broj.");

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        var error = apply(value);
        return error is null
            ? new CadToolOutcome(null, "  " + variable + " = " + CadDimProperties.FormatNumber(value), End: true)
            : CadToolOutcome.Say(error);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}
