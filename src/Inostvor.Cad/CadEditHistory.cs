namespace Inostvor.Cad;

/// <summary>Uklonjeni entitet i njegov položaj u listi entiteta PRIJE radnje (osnova točnog inverza).</summary>
internal sealed record CadRemovedItem(int Index, CadEntity Entity);

/// <summary>
/// Jedna korisnička radnja brisanja. <see cref="Items"/> su poredane UZLAZNO po <see cref="CadRemovedItem.Index"/>;
/// <see cref="StateBefore"/>/<see cref="StateAfter"/> su identiteti stanja (vidi <c>CadDocument.StateId</c>) prije i poslije radnje.
/// </summary>
internal sealed record CadHistoryStep(string Description, IReadOnlyList<CadRemovedItem> Items, long StateBefore, long StateAfter);
