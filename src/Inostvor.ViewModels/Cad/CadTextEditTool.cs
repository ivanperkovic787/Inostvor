using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// DDEDIT (ED): odaberite TEXT ili MTEXT; tekst se uređuje na samom crtežu (polje preko teksta, klik postavlja kursor na slovo).
/// Enter potvrđuje (MTEXT: Ctrl+Enter), Esc odustaje, klik izvan polja potvrđuje. Bez sučelja za uređivanje na crtežu tekst se upisuje
/// u naredbeni redak (<c>\n</c> = novi redak). Naredba se ponavlja za sljedeći tekst; Enter bez odabira je završava.
/// </summary>
internal sealed class CadTextEditTool : CadTool
{
    private CadText? _text;
    private bool _editingInPlace;

    /// <summary>Pokreće uređivanje na crtežu; vraća <c>false</c> kad sučelje to ne podržava (tada vrijedi naredbeni redak). Drugi argument se zove po završetku.</summary>
    public Func<CadText, Action, bool>? InPlaceEditor { get; init; }

    public override string Name => "DDEDIT";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override bool AcceptsFreeText => _text is not null && !_editingInPlace;

    /// <summary>Odabrani tekst se ističe crtkano dok se uređuje.</summary>
    public override IReadOnlyList<CadEntity> Emphasized => _text is null ? [] : [_text];

    public override string? EmphasisLinetype => "Dashed";

    public override string Prompt => _text is null
        ? "DDEDIT Odaberite tekst (Enter = kraj):"
        : _editingInPlace
            ? "DDEDIT Uredite tekst na crtežu (Enter = potvrdi, Esc = odustani):"
            : "DDEDIT Novi tekst (\\n = novi redak, Enter = bez promjene) <" + _text.Content.Replace("\n", "\\n", StringComparison.Ordinal) + ">:";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (entity is not CadText text)
        {
            return CadToolOutcome.Say("DDEDIT: odaberite TEXT ili MTEXT.");
        }

        if (_editingInPlace)
        {
            return CadToolOutcome.Nothing;
        }

        _text = text;
        if (InPlaceEditor is { } editor)
        {
            _editingInPlace = true;
            if (editor(text, EditFinished))
            {
                return CadToolOutcome.Nothing;
            }

            _editingInPlace = false;
        }

        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_text is not { } current || _editingInPlace)
        {
            return base.Text(env, keyword);
        }

        _text = null;
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return CadToolOutcome.Nothing;
        }

        var updated = current with { Content = keyword.Replace("\\n", "\n", StringComparison.Ordinal) };
        return new CadToolOutcome(new CadToolEdit([], [], [updated], "DDEDIT: " + current.TypeName + " #" + current.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), null);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_editingInPlace)
        {
            return CadToolOutcome.Nothing; // potvrda ide kroz polje na crtežu
        }

        if (_text is not null)
        {
            _text = null; // Enter = bez promjene, pa sljedeći tekst
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(null, null, End: true);
    }

    private void EditFinished()
    {
        _editingInPlace = false;
        _text = null;
    }
}
