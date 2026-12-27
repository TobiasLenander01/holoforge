// Reads and edits the collision file of a group of static objects.
// Every edit is made in place: the file keeps its exact size and layout.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

sealed class Havok
{
    public sealed class Tree { public int Nodes, Count, Domain; }
    public sealed class Copy { public int Shape, First, Count; public Tree Tree; }

    const int Stride = 128, HasRotation = 4, HasScale = 8;
    public readonly byte[] Data;
    public readonly bool Extra;
    public readonly List<Copy> Copies = new List<Copy>(); // one for walking into things, one for shots and sight
    readonly Dictionary<int, int> links = new Dictionary<int, int>();

    float F(int p) => BitConverter.ToSingle(Data, p);
    int I(int p) => BitConverter.ToInt32(Data, p);
    void Put(int p, float v) => BitConverter.GetBytes(v).CopyTo(Data, p);

    public Havok(byte[] data, byte[] meta)
    {
        Data = (byte[])data.Clone();
        int pack = BitConverter.ToUInt16(meta, 0) + BitConverter.ToInt32(meta, 4), size = BitConverter.ToInt32(meta, 8);
        if (pack + size + 8 > Data.Length || BitConverter.ToUInt32(Data, pack) != 0x57e0e057) throw new Exception("This collision file has an unknown layout.");
        int section = -1;
        for (int p = pack; p < pack + 0x200; p++) if (Encoding.ASCII.GetString(Data, p, 8) == "__data__") { section = p + 20; break; }
        if (section < 0) throw new Exception("This collision file has no data section.");
        int start = pack + I(section), pairsAndTriples = I(section + 4), pairs = I(section + 8);

        int table = pack + size, first = I(table), at = table + 8 + first, end = at + pairs;
        for (; at + 8 <= end; at += 8) if (I(at) != -1) links[start + I(at)] = start + I(at + 4);
        for (end = table + 8 + first + pairsAndTriples; at + 12 <= end; at += 12) if (I(at) != -1) links[start + I(at)] = start + I(at + 8);

        int root = links[links[start] + 0x10], list = links[root + 0x10], n = I(root + 0x18);
        for (int i = 0; i < n; i++)
        {
            int s = links[list + i * 8];
            if (!links.TryGetValue(s + 0x60, out int instances)) continue;
            var c = new Copy { Shape = s, First = instances, Count = I(s + 0x68) };
            if (links.TryGetValue(s + 0xC0, out int tree)) c.Tree = new Tree { Nodes = links[tree + 0x10], Count = I(tree + 0x18), Domain = tree + 0x20 };
            if (c.Tree == null || c.Tree.Count != c.Count * 2 - 1) throw new Exception("This collision file's search tree was not understood: " + c.Count + "/" + (c.Tree?.Count ?? -1));
            Copies.Add(c);
        }
        // A few files hold a third, shorter list whose links to the others are unknown. Those can be shown but not edited.
        Extra = Copies.RemoveAll(c => c.Count != Copies[0].Count) > 0;
        if (Copies.Count == 0) throw new Exception("This collision file holds no objects.");
    }

    public int Count => Copies[0].Count;

    bool Mirrored(Copy c, int i) => links.TryGetValue(c.First + i * Stride + 0x50, out int shape) && (Data[shape + 0x11] & 0x10) != 0;

    // Where the object is drawn, including its size.
    public Mat Get(int i, int copy = 0)
    {
        var c = Copies[copy]; int p = c.First + i * Stride; var o = new float[12]; float flip = Mirrored(c, i) ? -1 : 1;
        for (int r = 0; r < 4; r++) for (int k = 0; k < 3; k++) o[r * 3 + k] = F(p + r * 16 + k * 4) * (r < 3 ? F(p + 0x40 + r * 4) : 1) * (r == 0 ? flip : 1);
        return new Mat(o);
    }

    public float LowestPoint => Copies.Min(c => F(c.Tree.Domain + 4));

    void Set(Copy c, int i, Mat m)
    {
        int p = c.First + i * Stride; var v = (float[])m.V.Clone();
        if (Mirrored(c, i)) for (int k = 0; k < 3; k++) v[k] = -v[k];
        var scale = new float[3];
        for (int r = 0; r < 3; r++) scale[r] = (float)Math.Sqrt(v[r * 3] * v[r * 3] + v[r * 3 + 1] * v[r * 3 + 1] + v[r * 3 + 2] * v[r * 3 + 2]);
        for (int r = 0; r < 4; r++) for (int k = 0; k < 3; k++)
        {
            float value = r < 3 ? v[r * 3 + k] / scale[r] : v[9 + k]; int at = p + r * 16 + k * 4;
            if (Math.Abs(F(at) - value) > (r < 3 ? 2e-6f : 0)) { Put(at, value); if (r < 3) Data[p + 12] |= HasRotation; }
        }
        for (int r = 0; r < 3; r++) if (Math.Abs(F(p + 0x40 + r * 4) - scale[r]) > 2e-6f * Math.Max(1, scale[r])) { Put(p + 0x40 + r * 4, scale[r]); Data[p + 12] |= HasScale; }
    }

    // Moves objects and keeps the search tree right. Each box is carried along from where the game had it.
    public void Apply(Dictionary<int, Mat> edits)
    {
        for (int q = 0; q < Copies.Count; q++)
        {
            var c = Copies[q]; var leaves = Leaves(c);
            foreach (var e in edits) { var box = Carried(leaves[e.Key], Get(e.Key, q), e.Value); Set(c, e.Key, e.Value); leaves[e.Key] = box; }
            Rebuild(c, leaves);
        }
    }

    static float[] Carried(float[] box, Mat from, Mat to) => WorldBox(from.Inverse().Then(to), box);

    public static float[] WorldBox(Mat m, float[] b)
    {
        var o = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
        for (int k = 0; k < 8; k++)
        {
            var (x, y, z) = m.Point(b[(k & 1) * 3], b[1 + ((k >> 1) & 1) * 3], b[2 + ((k >> 2) & 1) * 3]); var p = new[] { x, y, z };
            for (int a = 0; a < 3; a++) { o[a] = Math.Min(o[a], p[a] - 0.05f); o[a + 3] = Math.Max(o[a + 3], p[a] + 0.05f); }
        }
        return o;
    }

    // Tree nodes are 6 bytes: a squeezed box inside the parent's box, then a link. Children sit at index + 1 and index + link * 2.
    int Link(Tree t, int n) { int p = t.Nodes + n * 6; return (Data[p + 3] & 0x7f) << 16 | BitConverter.ToUInt16(Data, p + 4); }
    bool Inner(Tree t, int n) => (Data[t.Nodes + n * 6 + 3] & 0x80) != 0;

    float[] Open(Tree t, int n, float[] parent)
    {
        var o = new float[6]; int p = t.Nodes + n * 6;
        for (int a = 0; a < 3; a++)
        {
            float d = (parent[a + 3] - parent[a]) / 226f; int lo = Data[p + a] >> 4, hi = Data[p + a] & 15;
            o[a] = parent[a] + lo * lo * d; o[a + 3] = parent[a + 3] - hi * hi * d;
        }
        return o;
    }

    float[] Domain(Copy c) => new[] { 0, 4, 8, 16, 20, 24 }.Select(k => F(c.Tree.Domain + k)).ToArray();

    public Dictionary<int, float[]> Leaves(Copy c)
    {
        var found = new Dictionary<int, float[]>(); var todo = new Stack<(int, float[])>(); todo.Push((0, Domain(c))); int seen = 0;
        while (todo.Count > 0)
        {
            var (n, parent) = todo.Pop();
            if (n >= c.Tree.Count || ++seen > c.Tree.Count) throw new Exception("This collision file's search tree is broken.");
            var box = Open(c.Tree, n, parent);
            if (Inner(c.Tree, n)) { todo.Push((n + 1, box)); todo.Push((n + Link(c.Tree, n) * 2, box)); } else found[Link(c.Tree, n)] = box;
        }
        if (found.Count != c.Count) throw new Exception("This collision file's search tree misses some objects.");
        return found;
    }

    void Rebuild(Copy c, Dictionary<int, float[]> leaves)
    {
        var t = c.Tree; var boxes = new float[t.Count][];
        for (int n = t.Count - 1; n >= 0; n--) // children always come after their parent
        {
            if (!Inner(t, n)) { boxes[n] = leaves[Link(t, n)]; continue; }
            float[] a = boxes[n + 1], b = boxes[n + Link(t, n) * 2];
            boxes[n] = Enumerable.Range(0, 6).Select(k => k < 3 ? Math.Min(a[k], b[k]) : Math.Max(a[k], b[k])).ToArray();
        }
        var domain = Domain(c); bool grew = false;
        for (int k = 0; k < 6; k++) if (k < 3 ? boxes[0][k] < domain[k] : boxes[0][k] > domain[k]) { domain[k] = boxes[0][k]; grew = true; }
        if (grew) for (int k = 0; k < 6; k++) { int off = k < 3 ? k * 4 : 16 + (k - 3) * 4; Put(t.Domain + off, domain[k]); Put(c.Shape + 0x80 + off, domain[k]); }

        var todo = new Stack<(int, float[])>(); todo.Push((0, domain));
        while (todo.Count > 0)
        {
            var (n, parent) = todo.Pop(); int p = t.Nodes + n * 6;
            for (int a = 0; a < 3; a++)
            {
                float size = parent[a + 3] - parent[a], slack = size * 1e-5f + 1e-4f;
                int Squeeze(float gap) { if (size <= 0) return 0; int q = (int)Math.Sqrt(Math.Max(0, (gap - slack) / size * 226f)); return Math.Min(15, q); }
                int lo = Squeeze(boxes[n][a] - parent[a]), hi = Squeeze(parent[a + 3] - boxes[n][a + 3]);
                Data[p + a] = (byte)(lo << 4 | hi);
            }
            var open = Open(t, n, parent);
            if (Inner(t, n)) { todo.Push((n + 1, open)); todo.Push((n + Link(t, n) * 2, open)); }
        }
    }

    // Compares with the original: untouched objects identical, every box still inside the tree.
    public void Check(Havok original, Dictionary<int, Mat> edits)
    {
        if (Data.Length != original.Data.Length) throw new Exception("The collision file changed size.");
        var allowed = new bool[Data.Length];
        for (int q = 0; q < Copies.Count; q++)
        {
            var c = Copies[q];
            foreach (int i in edits.Keys) for (int k = 0; k < 0x50; k++) allowed[c.First + i * Stride + k] = true;
            for (int n = 0; n < c.Tree.Count; n++) for (int k = 0; k < 3; k++) allowed[c.Tree.Nodes + n * 6 + k] = true;
            for (int k = 0; k < 32; k++) allowed[c.Tree.Domain + k] = allowed[c.Shape + 0x80 + k] = true;
            var now = Leaves(c); var before = original.Leaves(original.Copies[q]);
            for (int i = 0; i < c.Count; i++)
            {
                bool edited = edits.TryGetValue(i, out Mat m); var want = edited ? Carried(before[i], original.Get(i, q), m) : before[i]; var have = now[i];
                for (int a = 0; a < 3; a++) if (have[a] > want[a] + 0.01f || have[a + 3] < want[a + 3] - 0.01f) throw new Exception("The collision search tree lost an object.");
                if (edited) { var got = Get(i, q); for (int k = 0; k < 12; k++) if (Math.Abs(got.V[k] - m.V[k]) > 0.002f * Math.Max(1, Math.Abs(m.V[k]) / 100)) throw new Exception("An object's collision is not where it was placed."); }
            }
        }
        for (int k = 0; k < Data.Length; k++) if (!allowed[k] && Data[k] != original.Data[k]) throw new Exception("Something else in the collision file changed.");
    }
}
