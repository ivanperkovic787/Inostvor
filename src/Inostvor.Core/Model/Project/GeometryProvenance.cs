namespace Inostvor.Core.Model.Project;

/// <summary>
/// G3 — PODRIJETLO geometrije dijela: odakle je JOB-ova kopija došla (izvorna datoteka na disku) i koji je
/// sadržaj te datoteke bio kad je kopija nastala ili zadnji put usklađena.
///
/// <para>Ide uz DIO, ne uz verziju geometrije: buduće JOB verzije (G5) mijenjaju <c>DxfSourceId</c>, a podrijetlo
/// ostaje isto dok ga korisnik izričito ne promijeni (ROADMAP-FAZE §2.4 t. 5).</para>
///
/// <para>Samo zapis — nikad se ne koristi za čitanje geometrije. Geometrija se uvijek čita iz JOB-ove kopije
/// (G2). <c>null</c> na dijelu = izvor nepoznat (stari projekti, oblici iz kataloga).</para>
/// </summary>
public sealed record GeometryProvenance
{
    /// <summary>Puna putanja izvorne datoteke u trenutku uvoza / zadnjeg usklađivanja.</summary>
    public required string OriginalPath { get; init; }

    /// <summary>Format izvorne datoteke (npr. „DXF").</summary>
    public string Format { get; init; } = "DXF";

    /// <summary>SHA-256 sadržaja izvorne datoteke kad je JOB-ova kopija nastala ili zadnji put usklađena.</summary>
    public string Sha256 { get; init; } = "";

    /// <summary>Trenutak uvoza / zadnjeg usklađivanja (UTC).</summary>
    public DateTime RecordedAtUtc { get; init; }
}
