using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Uređivanje već postavljenog Vector Texta (dvoklik na tekst): kartica „Vector Text” se otvara popunjena parametrima objekta, a „U redu” ga
/// ponovno gradi (isti položaj, sloj i boja; jedan korak povijesti). Esc ili zatvaranje kartice odustaje. Uz to crtkani okvir (Bounding Box)
/// odabranog Vector Texta; gripovi su u <see cref="CadGrips"/>.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private CadVectorTextObject? _vectorTextEdit;

    /// <summary>Kartica je otvorena za uređivanje postavljenog teksta (dvoklik).</summary>
    public bool IsVectorTextEditing => _vectorTextEdit is not null;

    /// <summary>Otvara karticu za uređivanje Vector Texta s dane oznake. <c>false</c> ako je naredba aktivna ili objekt nije Vector Text.</summary>
    public bool BeginVectorTextEdit(int entityId)
    {
        if (_document is null || _tool is not null || _document.FindEntity(entityId) is not CadVectorTextObject text)
        {
            return false;
        }

        HookVectorText();
        var spec = text.Spec;
        var s = _vectorText;
        s.Families = (GlyphSource ?? CadGlyphs.Source)?.Families ?? s.Families;
        s.Text = spec.Text;
        s.Family = spec.Family;
        s.Height = spec.Height;
        s.Spacing = spec.SpacingFactor;
        s.ModeIndex = (int)spec.Mode;
        s.Alignment = spec.Alignment;
        s.Stretch = spec.Stretch;
        s.Margin = spec.Margin;
        s.VerticalStretch = spec.VerticalStretch;
        s.HorizontalStretch = spec.HorizontalStretch;
        s.Placement = spec.Placement;
        s.Offset = spec.Offset;
        s.OtherSide = spec.OtherSide;
        s.AlignToCurve = spec.AlignToCurve;
        s.Hint = "VTEXT Uredite tekst i kliknite „U redu” (Esc odustaje).";
        _vectorTextEdit = text;
        Raise(nameof(IsVectorTextEditing));
        Raise(nameof(IsVectorTextActive));
        Raise(nameof(IsVectorTextMainCardVisible)); // kartice vezane na ove svojstvo bez ovoga ostaju skrivene dok se tekst uređuje
        Raise(nameof(IsVectorTextCurveCardVisible));
        return true;
    }

    private void EndVectorTextEdit()
    {
        if (_vectorTextEdit is null)
        {
            return;
        }

        _vectorTextEdit = null;
        Raise(nameof(IsVectorTextEditing));
        Raise(nameof(IsVectorTextActive));
        Raise(nameof(IsVectorTextMainCardVisible));
        Raise(nameof(IsVectorTextCurveCardVisible));
    }

    private bool ConfirmVectorTextEdit()
    {
        if (_vectorTextEdit is not { } original || _document is null)
        {
            return false;
        }

        var s = _vectorText;
        if (!s.HasText)
        {
            Log("VTEXT: upišite tekst u kartici.");
            return false;
        }

        if (_document.FindEntity(original.Id) is not CadVectorTextObject current)
        {
            EndVectorTextEdit();
            return false; // objekt je u međuvremenu obrisan
        }

        var source = GlyphSource ?? CadGlyphs.Source;
        if (source is null)
        {
            Log("VTEXT: nema dostupnih fontova.");
            return false;
        }

        var spec = current.Spec with
        {
            Text = s.Text,
            Family = s.Family,
            Height = s.Height,
            SpacingFactor = s.Spacing,
            Mode = (CadVectorTextMode)s.ModeIndex,
            Alignment = s.Alignment,
            Stretch = s.Stretch,
            Margin = s.Margin,
            VerticalStretch = s.VerticalStretch,
            HorizontalStretch = s.HorizontalStretch,
            Placement = s.Placement,
            Offset = s.Offset,
            OtherSide = s.OtherSide,
            AlignToCurve = s.AlignToCurve,
        };
        if (spec.Mode == CadVectorTextMode.Box && (spec.BoxWidth <= 0 || spec.BoxHeight <= 0))
        {
            Log("VTEXT: ovaj tekst nije nastao u okviru pa nema zadane dimenzije okvira.");
            return false;
        }

        if (spec.Mode == CadVectorTextMode.Curve && spec.Curve is null)
        {
            Log("VTEXT: ovaj tekst nije nastao na krivulji pa nema krivulje.");
            return false;
        }

        var rebuilt = current.Regenerate(source, spec, out var failure);
        if (rebuilt is null)
        {
            Log("VTEXT: " + failure);
            return false;
        }

        EndVectorTextEdit();
        CommitToolEdit(new CadToolEdit([], [], [rebuilt], "Uređivanje: VTEXT"), selectAdded: false);
        return true;
    }

    /// <summary>Crtkani okviri odabranih Vector Textova (kad nema naredbe).</summary>
    private List<ScenePreviewPath> VectorTextFrames()
    {
        var frames = new List<ScenePreviewPath>();
        if (_document is null || _tool is not null || _selection.Count == 0 || _selection.Count > MaxGripEntities)
        {
            return frames;
        }

        foreach (var id in _selection.Ids)
        {
            if (_document.FindEntity(id) is not CadVectorTextObject text)
            {
                continue;
            }

            var corners = CadGrips.BoundingFrame(text);
            if (corners.Count != 4)
            {
                continue;
            }

            frames.Add(new ScenePreviewPath([.. corners.Append(corners[0]).Select(c => new Point2(c.X, c.Y))]) { Linetype = "Dashed" });
        }

        return frames;
    }
}
