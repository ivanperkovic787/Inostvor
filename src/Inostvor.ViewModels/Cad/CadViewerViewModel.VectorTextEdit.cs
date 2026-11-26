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
    private CadEntity? _vectorTextEditCurve; // nova krivulja odabrana tijekom uređivanja (null = zadržava se postojeća)
    private bool _vectorTextEditPicking;

    /// <summary>Uređivanje čeka klik na novu krivulju (korisnik je kliknuo „Odaberi krivulju”): klik se troši na odabir, ne na selekciju.</summary>
    private bool TryPickEditCurve(Point2 world)
    {
        if (!_vectorTextEditPicking || _vectorTextEdit is null || _document is null)
        {
            return false;
        }

        var scale = Viewport.Camera.Scale;
        var tolerance = scale > 0 ? PickRadiusPixels / scale : 1.0;
        var hit = CadHitTester.Pick(_document, new CadPoint(world.X, world.Y), tolerance);
        if (hit is null || hit is CadVectorTextObject || !CadCurvePath.TryCreate(hit, out var path) || path is null)
        {
            _vectorText.Problem = "Odaberite dužinu, luk, kružnicu ili polilinija.";
            return true; // klik je potrošen; čeka se valjana krivulja
        }

        _vectorTextEditCurve = hit;
        _vectorTextEditPicking = false;
        _vectorText.Hint = "VTEXT Promjene se vide uživo; Enter ili „Primijeni izmjene” potvrđuje (Esc odustaje).";
        UpdateVectorTextEditPreview();
        return true;
    }

    /// <summary>Kartica je otvorena za uređivanje postavljenog teksta (dvoklik).</summary>
    public bool IsVectorTextEditing => _vectorTextEdit is not null;

    private string _vectorTextEditBaseline = string.Empty;

    /// <summary>U kartici ima izmjena koje još nisu primijenjene na tekst (gumb „Primijeni izmjene” tada treba privući pažnju).</summary>
    public bool IsVectorTextEditDirty => _vectorTextEdit is not null
        && !string.Equals(VectorTextEditSignature(), _vectorTextEditBaseline, StringComparison.Ordinal);

    private string VectorTextEditSignature()
    {
        var s = _vectorText;
        return FormattableString.Invariant(
            $"{s.Text}|{s.Family}|{s.Height}|{s.Spacing}|{s.ModeIndex}|{s.Alignment}|{s.Stretch}|{s.Margin}|{s.VerticalStretch}|{s.HorizontalStretch}|{s.Placement}|{s.Offset}|{s.OtherSide}|{s.AlignToCurve}|{_vectorTextEditCurve?.Id}");
    }

    /// <summary>Kartica služi stvaranju novog teksta (ne uređivanju): tek tada se nude odabir krivulje i „Stvori”.</summary>
    public bool IsVectorTextCreating => _tool is CadVectorTextTool;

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
        s.SingleLineProbe = VectorTextGlyphs().IsSingleLine;
        s.Families = VectorTextGlyphs().Families;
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
        s.Hint = "VTEXT Promjene se vide uživo; Enter ili „Primijeni izmjene” potvrđuje (Esc odustaje).";
        _vectorTextEdit = text;
        _vectorTextEditCurve = null;
        _vectorTextEditBaseline = VectorTextEditSignature();
        UpdateVectorTextEditPreview();
        Raise(nameof(IsVectorTextEditDirty));
        Raise(nameof(IsVectorTextEditing));
        Raise(nameof(IsVectorTextCreating));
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
        _vectorTextEditCurve = null;
        _vectorTextEditPicking = false;
        _vectorText.Problem = string.Empty;
        _previewPaths = [];
        PushScene(keepView: true); // vraća boju originala i odabir

        Raise(nameof(IsVectorTextEditing));
        Raise(nameof(IsVectorTextActive));
        Raise(nameof(IsVectorTextMainCardVisible));
        Raise(nameof(IsVectorTextCurveCardVisible));
    }

    /// <summary>Pregled uređenog teksta uživo: gradi objekt iz kartice i crta ga preko originala; razlog neuspjeha ide u karticu.</summary>
    private void UpdateVectorTextEditPreview()
    {
        if (_vectorTextEdit is null)
        {
            return;
        }

        Raise(nameof(IsVectorTextEditDirty));
        var rebuilt = RebuildEditedVectorText(out var failure);
        _vectorText.Problem = rebuilt is null ? failure ?? string.Empty : string.Empty;
        List<ScenePreviewPath> paths = [];
        if (rebuilt is not null)
        {
            SamplePreview(rebuilt, paths);
        }

        if (_vectorText.IsCurve && (_vectorTextEditCurve ?? _vectorTextEdit.Spec.Curve) is { } curve)
        {
            List<ScenePreviewPath> own = [];
            SamplePreview(curve, own);
            paths.AddRange(own.Select(p => p with { Rgb = 0xFFFFD400u, Linetype = "Dashed" })); // odabrana krivulja: crtkana, žuta
        }

        if (paths.Count == 0 && _previewPaths.Count == 0)
        {
            return;
        }

        _previewPaths = paths;
        PushScene(keepView: true);
    }

    /// <summary>Objekt koji bi nastao primjenom kartice na uređivani tekst; <c>null</c> uz razlog u <paramref name="failure"/>.</summary>
    private CadVectorTextObject? RebuildEditedVectorText(out string? failure)
    {
        failure = null;
        if (_vectorTextEdit is not { } original || _document is null)
        {
            return null;
        }

        var s = _vectorText;
        if (!s.HasText)
        {
            failure = "Upišite tekst u kartici.";
            return null;
        }

        if (_document.FindEntity(original.Id) is not CadVectorTextObject current)
        {
            failure = "Objekt je u međuvremenu obrisan.";
            return null;
        }

        var source = VectorTextGlyphs();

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
            Curve = _vectorTextEditCurve ?? current.Spec.Curve,
        };
        if (spec.Mode == CadVectorTextMode.Box && (spec.BoxWidth <= 0 || spec.BoxHeight <= 0))
        {
            failure = "Ovaj tekst nije nastao u okviru pa nema zadane dimenzije okvira.";
            return null;
        }

        if (spec.Mode == CadVectorTextMode.Curve && spec.Curve is null)
        {
            failure = "Ovaj tekst nije nastao na krivulji pa nema krivulje.";
            return null;
        }

        return current.RegenerateWithMode(source, spec, out failure);
    }

    private bool ConfirmVectorTextEdit()
    {
        if (_vectorTextEdit is null || _document is null)
        {
            return false;
        }

        var rebuilt = RebuildEditedVectorText(out var failure);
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
