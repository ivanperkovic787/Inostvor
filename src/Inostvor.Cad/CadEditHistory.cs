namespace Inostvor.Cad;

/// <summary>Uklonjeni entitet i njegov položaj u listi entiteta PRIJE radnje (osnova točnog inverza).</summary>
internal sealed record CadRemovedItem(int Index, CadEntity Entity);

/// <summary>
/// Jedna korisnička radnja. Brisanje (<c>RemoveRange</c>): <see cref="Items"/> su poredane UZLAZNO po <see cref="CadRemovedItem.Index"/>.
/// Crtanje i izmjena (<c>ApplyEdit</c>): <see cref="Before"/> i <see cref="After"/> su cijeli popisi entiteta (iste nepromjenjive
/// instance) prije i poslije radnje; <see cref="Items"/> je tada prazan. <see cref="StateBefore"/>/<see cref="StateAfter"/> su
/// identiteti stanja (vidi <c>CadDocument.StateId</c>) prije i poslije radnje.
/// </summary>
internal sealed record CadHistoryStep(string Description, IReadOnlyList<CadRemovedItem> Items, long StateBefore, long StateAfter)
{
    /// <summary>Popis entiteta PRIJE radnje (samo za korake crtanja/izmjene); <c>null</c> za brisanje.</summary>
    public IReadOnlyList<CadEntity>? Before { get; init; }

    /// <summary>Popis entiteta POSLIJE radnje (samo za korake crtanja/izmjene); <c>null</c> za brisanje.</summary>
    public IReadOnlyList<CadEntity>? After { get; init; }

    /// <summary>Koliko je entiteta radnja uklonila (za brojač <c>RemovedEntityCount</c>; zamjena i dodavanje se ne broje).</summary>
    public int RemovedCount { get; init; }

    /// <summary>Tablica slojeva PRIJE radnje (samo za izmjene slojeva/stilova koje se bilježe u povijest); inače <c>null</c> = slojevi se ne diraju.</summary>
    public IReadOnlyList<CadLayer>? LayersBefore { get; init; }

    /// <summary>Tablica slojeva POSLIJE radnje (vidi <see cref="LayersBefore"/>).</summary>
    public IReadOnlyList<CadLayer>? LayersAfter { get; init; }

    /// <summary>Tablica stilova kotiranja PRIJE radnje (samo za izmjene slojeva/stilova koje se bilježe u povijest); inače <c>null</c>.</summary>
    public IReadOnlyList<CadDimStyle>? StylesBefore { get; init; }

    /// <summary>Tablica stilova kotiranja POSLIJE radnje (vidi <see cref="StylesBefore"/>).</summary>
    public IReadOnlyList<CadDimStyle>? StylesAfter { get; init; }

    /// <summary>Postavke crtanja PRIJE radnje (samo korak promjene postavki); inače <c>null</c>.</summary>
    public CadViewSettings? SettingsBefore { get; init; }

    /// <summary>Postavke crtanja POSLIJE radnje (vidi <see cref="SettingsBefore"/>).</summary>
    public CadViewSettings? SettingsAfter { get; init; }

    public bool IsSnapshot => Before is not null;
}
