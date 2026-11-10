using Inostvor.Kernel.Primitives;

namespace Inostvor.Kernel.Spatial;

/// <summary>
/// Binarni AABB tree (BVH) s inkrementalnim umetanjem: silazak do najboljeg brata
/// minimizacijom porasta opsega (perimetar je za 2D bolja metrika od površine jer
/// ispravno tretira degenerirane, tanke kutije poput vodoravnih linija).
/// ODLUKA M1: bez rebalansirajućih rotacija — korektnost upita ne ovisi o balansu,
/// samo performanse; benchmark AabbTreeBenchmarks čuva prag. Rotacije se dodaju
/// tek ako mjerenja na stvarnim dokumentima pokažu degradaciju.
/// </summary>
public sealed class AabbTree<T> : ISpatialIndex<T>
{
    private sealed class Node
    {
        public Aabb Box;
        public T? Item;
        public Node? Left;
        public Node? Right;
        public Node? Parent;

        public bool IsLeaf => Left is null;
    }

    private Node? _root;

    public int Count { get; private set; }

    public void Insert(Aabb bounds, T item)
    {
        var leaf = new Node { Box = bounds, Item = item };
        Count++;

        if (_root is null)
        {
            _root = leaf;
            return;
        }

        // Silazak: u svakom čvoru odaberi dijete čiji opseg manje naraste dodavanjem kutije.
        var sibling = _root;
        while (!sibling.IsLeaf)
        {
            var left = sibling.Left!;
            var right = sibling.Right!;
            var costLeft = Aabb.Union(left.Box, bounds).Perimeter - left.Box.Perimeter;
            var costRight = Aabb.Union(right.Box, bounds).Perimeter - right.Box.Perimeter;
            sibling = costLeft <= costRight ? left : right;
        }

        var oldParent = sibling.Parent;
        var newParent = new Node
        {
            Box = Aabb.Union(sibling.Box, bounds),
            Left = sibling,
            Right = leaf,
            Parent = oldParent,
        };
        sibling.Parent = newParent;
        leaf.Parent = newParent;

        if (oldParent is null)
        {
            _root = newParent;
        }
        else if (ReferenceEquals(oldParent.Left, sibling))
        {
            oldParent.Left = newParent;
        }
        else
        {
            oldParent.Right = newParent;
        }

        // Refit AABB-ova prema korijenu.
        for (var node = oldParent; node is not null; node = node.Parent)
        {
            node.Box = Aabb.Union(node.Left!.Box, node.Right!.Box);
        }
    }

    /// <summary>
    /// Skupno gradi BALANSIRANO stablo iz svih stavki odjednom (top-down median split po osi s
    /// najvećim rasponom centroida). O(n log² n) i otporno na patološki ulazni redoslijed — dugi
    /// lanac prostorno-sekvencijalnih segmenata (npr. tesselirani DXF obris) rušio bi inkrementalni
    /// <see cref="Insert"/> na O(n²). Determinizam: izjednačeni centroidi razrješavaju se ulaznim
    /// indeksom, pa isti ulaz uvijek daje identično stablo. Zamjenjuje postojeći sadržaj.
    /// </summary>
    public void Build(IReadOnlyList<(Aabb Box, T Item)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        Clear();
        if (items.Count == 0)
        {
            return;
        }

        var entries = new Entry[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            entries[i] = new Entry(items[i].Box, items[i].Item, items[i].Box.Center, i);
        }

        _root = BuildRange(entries, 0, entries.Length, parent: null);
        Count = items.Count;
    }

    private static Node BuildRange(Entry[] entries, int lo, int hi, Node? parent)
    {
        if (hi - lo == 1)
        {
            var leaf = entries[lo];
            return new Node { Box = leaf.Box, Item = leaf.Item, Parent = parent };
        }

        // Raspon centroida → os s većim rasponom (bolji split).
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        for (var i = lo; i < hi; i++)
        {
            var c = entries[i].Centroid;
            minX = Math.Min(minX, c.X);
            maxX = Math.Max(maxX, c.X);
            minY = Math.Min(minY, c.Y);
            maxY = Math.Max(maxY, c.Y);
        }

        var splitOnX = maxX - minX >= maxY - minY;
        var node = new Node { Parent = parent };
        var mid = lo + ((hi - lo) / 2);

        // Dovoljno je podijeliti po medijanu (ne sortirati cijeli raspon): poredak (centroid, ulazni indeks) je potpun, pa su lijeva
        // i desna polovica jednoznačne i stablo je ISTO kao nakon potpunog sortiranja; svako dijete ionako samo ponovno računa svoj raspon.
        Select(entries, lo, hi, mid, splitOnX);
        if (hi - lo >= ParallelThreshold)
        {
            // Lijeva i desna polovica rade nad razdvojenim dijelovima niza i ne dijele stanje, pa se veliki rasponi grade paralelno (isto stablo).
            Node? left = null;
            Node? right = null;
            Parallel.Invoke(
                () => left = BuildRange(entries, lo, mid, node),
                () => right = BuildRange(entries, mid, hi, node));
            node.Left = left;
            node.Right = right;
        }
        else
        {
            node.Left = BuildRange(entries, lo, mid, node);
            node.Right = BuildRange(entries, mid, hi, node);
        }

        node.Box = Aabb.Union(node.Left!.Box, node.Right!.Box);
        return node;
    }

    private const int ParallelThreshold = 8192;

    private readonly record struct Entry(Aabb Box, T? Item, Point2 Centroid, int Index);

    private static int Compare(in Entry a, in Entry b, bool onX)
    {
        var c = onX ? a.Centroid.X.CompareTo(b.Centroid.X) : a.Centroid.Y.CompareTo(b.Centroid.Y);
        return c != 0 ? c : a.Index.CompareTo(b.Index);
    }

    /// <summary>Quickselect: nakon poziva je a[k] element koji bi bio na mjestu k nakon sortiranja, lijevo od k su manji, desno veći (poredak je potpun).</summary>
    private static void Select(Entry[] a, int lo, int hi, int k, bool onX)
    {
        var l = lo;
        var r = hi - 1;
        while (l < r)
        {
            var m = l + ((r - l) >> 1);
            var pivot = a[l];
            var b = a[m];
            var c = a[r];
            if (Compare(pivot, b, onX) > 0)
            {
                (pivot, b) = (b, pivot);
            }

            if (Compare(b, c, onX) > 0)
            {
                b = c;
                if (Compare(pivot, b, onX) > 0)
                {
                    b = pivot;
                }
            }

            pivot = b; // medijan od tri

            var i = l;
            var j = r;
            while (i <= j)
            {
                while (Compare(a[i], pivot, onX) < 0)
                {
                    i++;
                }

                while (Compare(pivot, a[j], onX) < 0)
                {
                    j--;
                }

                if (i <= j)
                {
                    (a[i], a[j]) = (a[j], a[i]);
                    i++;
                    j--;
                }
            }

            if (k <= j)
            {
                r = j;
            }
            else if (k >= i)
            {
                l = i;
            }
            else
            {
                return;
            }
        }
    }

    public void Query(Aabb area, ICollection<T> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (_root is null)
        {
            return;
        }

        var stack = new Stack<Node>();
        stack.Push(_root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!node.Box.Intersects(area))
            {
                continue;
            }

            if (node.IsLeaf)
            {
                results.Add(node.Item!);
            }
            else
            {
                stack.Push(node.Left!);
                stack.Push(node.Right!);
            }
        }
    }

    public void Query(Point2 point, ICollection<T> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (_root is null)
        {
            return;
        }

        var stack = new Stack<Node>();
        stack.Push(_root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!node.Box.Contains(point, Tolerance.Geometric))
            {
                continue;
            }

            if (node.IsLeaf)
            {
                results.Add(node.Item!);
            }
            else
            {
                stack.Push(node.Left!);
                stack.Push(node.Right!);
            }
        }
    }

    public void Clear()
    {
        _root = null;
        Count = 0;
    }
}
