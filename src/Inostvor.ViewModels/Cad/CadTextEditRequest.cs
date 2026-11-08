using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Zahtjev za uređivanje teksta na samom crtežu (DDEDIT): sučelje otvara polje za unos preko teksta (u okviru njegovih granica),
/// a po završetku poziva <see cref="Complete"/> s novim sadržajem (<c>null</c> = odustajanje).
/// </summary>
public sealed class CadTextEditRequest
{
    private readonly Action<string?> _complete;
    private bool _done;

    public CadTextEditRequest(CadBounds bounds, double textHeight, string content, string family, bool multiline, Action<string?> complete)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(complete);
        Bounds = bounds;
        TextHeight = textHeight;
        Content = content;
        Family = family;
        Multiline = multiline;
        _complete = complete;
    }

    /// <summary>Granice teksta u koordinatama crteža.</summary>
    public CadBounds Bounds { get; }

    /// <summary>Visina slova u jedinicama crteža.</summary>
    public double TextHeight { get; }

    /// <summary>Trenutni sadržaj (retci odvojeni znakom novog retka).</summary>
    public string Content { get; }

    /// <summary>Font teksta (obitelj); prazno = ugrađeni jednolinijski. Polje za unos koristi isti font kad je instaliran.</summary>
    public string Family { get; }

    /// <summary>MTEXT: polje prima više redaka.</summary>
    public bool Multiline { get; }

    /// <summary>Završava uređivanje: <paramref name="newContent"/> je novi sadržaj ili <c>null</c> za odustajanje. Drugi poziv se ignorira.</summary>
    public void Complete(string? newContent)
    {
        if (_done)
        {
            return;
        }

        _done = true;
        _complete(newContent);
    }
}
