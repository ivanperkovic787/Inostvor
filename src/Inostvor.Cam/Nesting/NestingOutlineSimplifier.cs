using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Nesting;

/// <summary>
/// A (<c>docs/design/A-POJEDNOSTAVLJENJE-OBRISA.md</c>): Douglas–Peucker za ZATVOREN tesselirani prsten.
///
/// <para><b>Jamstvo:</b> svaka točka ulaznog prstena (pa zbog konveksnosti udaljenosti i svaka točka njegovih bridova) je
/// najviše <c>t</c> od pojednostavljenog prstena. Zato je <c>Inflate(DP(O, t), S/2 + t)</c> nadskup od
/// <c>Inflate(O, S/2)</c> — pojednostavljeni nesting obris nikad ne smanjuje razmak.</para>
///
/// <para>Prsten se dijeli na dvije polovice (vrh 0 i njemu najdalji vrh); svaka se obrađuje iterativno (stog), bez
/// rekurzije. Redoslijed preostalih vrhova je izvorni.</para>
/// </summary>
internal static class NestingOutlineSimplifier
{
    public static List<Point2> DouglasPeucker(IReadOnlyList<Point2> ring, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(ring);

        var n = ring.Count;
        if (n < 4)
        {
            return [.. ring];
        }

        var far = 0;
        var farDistance = 0.0;
        for (var i = 1; i < n; i++)
        {
            var d = ring[i].DistanceTo(ring[0]);
            if (d > farDistance)
            {
                farDistance = d;
                far = i;
            }
        }

        var keep = new bool[n + 1];
        keep[0] = true;
        keep[far] = true;
        keep[n] = true;

        var stack = new Stack<(int From, int To)>();
        stack.Push((0, far));
        stack.Push((far, n));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            var a = ring[from % n];
            var b = ring[to % n];
            var maxDistance = -1.0;
            var index = -1;
            for (var i = from + 1; i < to; i++)
            {
                var d = DistanceToSegment(ring[i], a, b);
                if (d > maxDistance)
                {
                    maxDistance = d;
                    index = i;
                }
            }

            if (index >= 0 && maxDistance > tolerance)
            {
                keep[index] = true;
                stack.Push((from, index));
                stack.Push((index, to));
            }
        }

        var result = new List<Point2>();
        for (var i = 0; i < n; i++)
        {
            if (keep[i])
            {
                result.Add(ring[i]);
            }
        }

        return result;
    }

    private static double DistanceToSegment(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lengthSquared = (dx * dx) + (dy * dy);
        if (lengthSquared <= 0.0)
        {
            return p.DistanceTo(a);
        }

        var t = Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / lengthSquared, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * dx), a.Y + (t * dy)));
    }
}
