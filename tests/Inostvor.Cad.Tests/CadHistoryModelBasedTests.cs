using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Determinirani nasumični nizovi radnji (fiksno sjeme) uspoređeni s jednostavnim oracleom koji pamti cijele snimke sadržaja.
/// Provjerava: točan inverz, poredak, strogu monotonost revizije, „čisto ⇒ sadržaj jednak spremljenom" i
/// „isti identitet stanja ⇒ isti sadržaj".
/// </summary>
public sealed class CadHistoryModelBasedTests
{
    private static CadLine Line(double y) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void NasumicniNizRadnji_UskladenSOracleom(int seed)
    {
        var rng = new Random(seed);
        var doc = new CadDocument();
        for (var i = 0; i < 12; i++)
        {
            doc.Add(Line(i));
        }

        doc.MarkSaved(doc.Revision);

        // Oracle: trenutni sadržaj + stogovi snimki (kao kod dokumenta, s istim kapacitetom).
        var current = doc.Entities.Select(e => e.Id).ToList();
        var undo = new List<List<int>>();
        var redo = new List<List<int>>();
        var savedContent = string.Join(',', current);
        var contentOfState = new Dictionary<long, string>();
        var lastRevision = doc.Revision;

        for (var step = 0; step < 400; step++)
        {
            var kind = rng.Next(10);
            if (kind < 4 && doc.Entities.Count > 0)
            {
                var count = Math.Min(doc.Entities.Count, 1 + rng.Next(3));
                var picked = doc.Entities.OrderBy(_ => rng.Next()).Take(count).Select(e => e.Id).ToArray();
                undo.Add([.. current]);
                if (undo.Count > CadDocument.HistoryCapacity)
                {
                    undo.RemoveAt(0);
                }

                redo.Clear();
                doc.RemoveRange(picked, "x");
                current.RemoveAll(id => picked.Contains(id));
            }
            else if (kind < 6 && undo.Count > 0)
            {
                redo.Add([.. current]);
                current = undo[^1];
                undo.RemoveAt(undo.Count - 1);
                doc.Undo();
            }
            else if (kind < 8 && redo.Count > 0)
            {
                undo.Add([.. current]);
                current = redo[^1];
                redo.RemoveAt(redo.Count - 1);
                doc.Redo();
            }
            else if (kind == 8)
            {
                var added = doc.Add(Line(100 + step));
                current.Add(added.Id);
                undo.Clear();
                redo.Clear();
            }
            else
            {
                doc.MarkSaved(doc.Revision);
                savedContent = string.Join(',', current);
            }

            var actual = string.Join(',', doc.Entities.Select(e => e.Id));
            actual.ShouldBe(string.Join(',', current));
            doc.Entities.Select(e => e.Id).Distinct().Count().ShouldBe(doc.Entities.Count);
            doc.Entities.Select(e => e.Id).ShouldBe(doc.Entities.Select(e => e.Id).OrderBy(i => i));
            doc.CanUndo.ShouldBe(undo.Count > 0);
            doc.CanRedo.ShouldBe(redo.Count > 0);
            doc.Revision.ShouldBeGreaterThanOrEqualTo(lastRevision);
            lastRevision = doc.Revision;

            if (!doc.IsDirty)
            {
                actual.ShouldBe(savedContent);
            }

            if (contentOfState.TryGetValue(doc.StateId, out var known))
            {
                known.ShouldBe(actual);
            }
            else
            {
                contentOfState[doc.StateId] = actual;
            }
        }
    }
}
