namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3.8/9: jedna stavka legende Path Rules na crtežu. Nosi tekst i podatak je li pravilo išta
/// pogodilo, da UI može razliku prikazati BOJOM umjesto simbolom — pravilo bez pogodaka nije greška, samo se
/// na ovom dijelu nema što obojati. Zasivljena stavka + „ne pogađa nijednu konturu" u tekstu je dovoljno
/// objašnjenje; trokutić je uklonjen jer je sugerirao problem.
/// </summary>
public sealed record RuleLegendItem(string Text, bool HasMatches);
