// The ground heights of a map as the game keeps them: squares of samples in several sizes, the coarse ones covering the whole map
// and the finest ones the playing field. Reads the file in place, so a change touches only the bytes it has to.
using System;
using System.Collections.Generic;
using System.Linq;

// Height changes in metres on a 1 m grid, in tiles of 64 x 64. Between grid points they are blended.
// File: "GRD1", number of tiles, then for each tile: x, z (whole numbers, tile covers x*64..x*64+63), 4096 floats, row by row along z.
sealed class GroundChange
{
    public const int Side = 64; public readonly Dictionary<(int, int), float[]> tiles = new Dictionary<(int, int), float[]>(); public float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;

    public static GroundChange Read(byte[] b)
    {
        var bad = new Exception("The ground changes of this project are damaged."); if (b.Length < 8 || BitConverter.ToUInt32(b, 0) != 0x31445247) throw bad; int n = BitConverter.ToInt32(b, 4); if (n < 0 || n > 100000 || b.Length != 8 + (long)n * (8 + Side * Side * 4)) throw bad;
        var g = new GroundChange();
        for (int t = 0, at = 8; t < n; t++, at += 8 + Side * Side * 4)
        {
            int x = BitConverter.ToInt32(b, at), z = BitConverter.ToInt32(b, at + 4); var v = new float[Side * Side]; Buffer.BlockCopy(b, at + 8, v, 0, v.Length * 4); if (Math.Abs(x) > 1000 || Math.Abs(z) > 1000 || g.tiles.ContainsKey((x, z)) || v.Any(q => float.IsNaN(q) || Math.Abs(q) > 5000)) throw bad;
            if (v.All(q => q == 0)) continue; g.tiles[(x, z)] = v; g.x0 = Math.Min(g.x0, x * Side - 1); g.z0 = Math.Min(g.z0, z * Side - 1); g.x1 = Math.Max(g.x1, (x + 1) * Side); g.z1 = Math.Max(g.z1, (z + 1) * Side);
        }
        return g;
    }

    float At(int x, int z) => tiles.TryGetValue((x >> 6, z >> 6), out var t) ? t[(z & 63) * Side + (x & 63)] : 0;
    public double At(double x, double z)
    {
        int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z); double u = x - ix, v = z - iz; double a = At(ix, iz); if (u == 0 && v == 0) return a;
        return (a * (1 - u) + At(ix + 1, iz) * u) * (1 - v) + (At(ix, iz + 1) * (1 - u) + At(ix + 1, iz + 1) * u) * v;
    }
}

sealed partial class HeightTree
{
    public sealed class Node
    {
        public int level, box, pairs = -1, data = -1, occluder, detail; public bool away; public readonly List<Node> children = new List<Node>(); // positions in the file; away = kept somewhere else
        public float x0, y0, z0, x1, y1, z1;
    }

    public readonly int End; // where the heights end and the paint of the ground starts
    public readonly byte[] d; public readonly int side, edge, pairDepth, occluderDepth, detailSide, patches; public readonly float tall; public readonly Node root; public readonly List<Node> nodes = new List<Node>(); int at;
    uint U() { at += 4; return BitConverter.ToUInt32(d, at - 4); }
    float F() { at += 4; return BitConverter.ToSingle(d, at - 4); }
    bool B() => d[at++] != 0;

    public HeightTree(byte[] file)
    {
        d = file; at = 26; if (d[at++] != 0) throw Unknown(); int size = (int)U(), start = at;
        side = (int)U(); at += 12; tall = F(); at += 8 + 1 + 4; pairDepth = (int)U(); occluderDepth = (int)U(); detailSide = (int)U(); at += 4; patches = (int)U(); at += 4 + 8 + 8; edge = (int)U();
        if (side < 9 || side > 1025 || edge > 16 || Inner % (1 << pairDepth - 1) != 0 || Inner % (1 << occluderDepth - 1) != 0 || patches < 1 || Inner % patches != 0 || detailSide < patches) throw Unknown();
        pairBytes = Enumerable.Range(0, pairDepth).Sum(k => 4 << 2 * k); occluderBytes = Enumerable.Range(0, occluderDepth).Sum(k => 2 * ((1 << k) + 1) * ((1 << k) + 1));
        root = Read(0); if (at != start + size) throw Unknown(); End = at;
    }

    readonly int pairBytes, occluderBytes;
    static Exception Unknown() => new Exception("The ground of this map is stored in a way the editor does not know.");
    public int Inner => side - 2 * edge - 1;
    public float Step(Node n) => (n.x1 - n.x0) / Inner;
    public int Sample(Node n, int x, int z) => BitConverter.ToUInt16(d, n.data + 2 * (z * side + x));

    Node Read(int level)
    {
        var n = new Node { level = level, box = at, x0 = F(), y0 = F(), z0 = F(), x1 = F(), y1 = F(), z1 = F() }; nodes.Add(n); if (B()) return n;
        bool pairs = B(), has = B(); B(); bool here = B(); if (pairs) { n.pairs = at; at += pairBytes; }
        if (has && here) { n.data = at; at += 2 * side * side; n.pairs = at; at += pairBytes; n.occluder = at; at += occluderBytes; n.detail = at; at += detailSide * detailSide; } else n.away = has;
        if (B()) for (int i = 0; i < 4; i++) n.children.Add(Read(level + 1)); return n;
    }

    // Returns how many samples could not go as far as asked, because the map has a lowest and highest possible ground.
    public int Apply(GroundChange change)
    {
        if (nodes.Any(n => n.away)) throw new Exception("The ground of this map can't be changed."); clipped = 0; Learn(); if (change.tiles.Count > 0) Apply(root, change); return clipped;
    }
    int clipped;

    int Get(int p) => BitConverter.ToUInt16(d, p);
    void Put(int p, int v) { d[p] = (byte)v; d[p + 1] = (byte)(v >> 8); }
    int PairLevel(int k) { int p = 0; for (int i = 0; i < k; i++) p += 4 << 2 * i; return p; } // coarse first, each with a low and a high value

    // A stored low/high pair follows the new heights tightly, without carrying stale slack from old cliffs or closed holes.
    void Move(int p, int low, int high, int newLow, int newHigh)
    {
        if (newHigh == 0) { int a = Get(p), b = Get(p + 2); Put(p, Math.Min(a, newLow)); Put(p + 2, Math.Max(b, newHigh)); return; }
        Put(p, newLow); Put(p + 2, newHigh);
    }

    (int, int) Range(byte[] f, Node n, int x0, int z0, int x1, int z1)
    {
        int low = 65535, high = 0; for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) { int v = BitConverter.ToUInt16(f, n.data + 2 * (z * side + x)); if (v == 0) continue; if (v < low) low = v; if (v > high) high = v; } // 0 = hole
        return low > high ? (0, 0) : (low, high);
    }

    // The original bytes of a node's heights and pairs while it is being changed.
    byte[] Keep(int p, int n) { var b = new byte[n]; Buffer.BlockCopy(d, p, b, 0, n); return b; }

    bool Apply(Node n, GroundChange c)
    {
        float step = Step(n), reach = edge * step; if (n.x1 + reach < c.x0 || n.x0 - reach > c.x1 || n.z1 + reach < c.z0 || n.z0 - reach > c.z1 || n.pairs < 0 && n.children.Count == 0) return false;
        int cells = 1 << pairDepth - 1, finest = n.pairs + PairLevel(pairDepth - 1); var old = n.pairs < 0 ? null : Keep(n.pairs, pairBytes); var before = n.children.Select(k => k.pairs < 0 ? null : Keep(k.pairs, pairBytes)).ToArray();
        int[] shifted = null; bool any = false; foreach (var k in n.children) any |= Apply(k, c); int OldPair(int level, int i) => BitConverter.ToUInt16(old, PairLevel(level) + i * 2);

        if (n.data >= 0)
        {
            var was = Keep(n.data, 2 * side * side); var moved = new int[side * side]; bool own = false; double unit = 65535.0 / tall;
            for (int z = 0; z < side; z++) for (int x = 0; x < side; x++)
            {
                int p = n.data + 2 * (z * side + x), v = Get(p); if (v == 0) continue; double by = c.At(n.x0 + (x - edge) * (double)step, n.z0 + (z - edge) * (double)step) * unit; if (by == 0) continue;
                double want = v + by; int now = (int)Math.Max(1, Math.Min(65535, Math.Round(want))); if (Math.Abs(now - want) > 1) clipped++; if (now == v) continue; Put(p, now); moved[z * side + x] = now - v; own = true;
            }
            if (own)
            {
                any = true; shifted = moved; int cell = Inner / cells;
                for (int z = 0; z < cells; z++) for (int x = 0; x < cells; x++)
                {
                    if (n.children.Count > 0 && n.children[z * 2 < cells ? (x * 2 < cells ? 0 : 1) : x * 2 < cells ? 3 : 2].pairs >= 0) continue; // comes from the smaller square below
                    int ax = edge + x * cell, az = edge + z * cell; bool touched = false; for (int j = az; j <= az + cell && !touched; j++) for (int i = ax; i <= ax + cell; i++) if (moved[j * side + i] != 0) { touched = true; break; } if (!touched) continue;
                    int lo = 65535, hi = 0; for (int j = az; j <= az + cell; j++) for (int i = ax; i <= ax + cell; i++) { int v = BitConverter.ToUInt16(was, 2 * (j * side + i)); if (v == 0) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                    var (a, b) = Range(d, n, ax, az, ax + cell, az + cell); Move(finest + 4 * (z * cells + x), lo, hi, a, b);
                }
                Occluders(n, moved); Detail(n, moved);
            }
        }
        if (!any || n.pairs < 0) return any;
        // Bigger squares repeat the values of the smaller ones.
        for (int i = 0; i < n.children.Count; i++) if (before[i] != null)
        {
            int half = cells / 2, ox = i == 1 || i == 2 ? half : 0, oz = i > 1 ? half : 0, from = PairLevel(pairDepth - 2); if (pairDepth < 2) throw Unknown();
            for (int z = 0; z < half; z++) for (int x = 0; x < half; x++) { int s = from + 4 * (z * half + x), q = n.children[i].pairs + s; int lo = BitConverter.ToUInt16(before[i], s), hi = BitConverter.ToUInt16(before[i], s + 2), a = Get(q), b = Get(q + 2); if (a != lo || b != hi) Move(finest + 4 * ((oz + z) * cells + ox + x), lo, hi, a, b); }
        }
        // Its own samples, also those on the border of two patches, have to stay inside the values as well, as they were before.
        if (shifted != null) for (int z = 0; z < cells; z++) for (int x = 0; x < cells; x++)
        {
            int size = Inner / cells, ax = edge + x * size, az = edge + z * size, i = 2 * (z * cells + x), p = finest + 2 * i, was0 = 65535, was1 = 0, a = 65535, b = 0;
            for (int j = az; j <= az + size; j++) for (int q = ax; q <= ax + size; q++) { int v = Get(n.data + 2 * (j * side + q)), w = v - shifted[j * side + q]; if (v == 0) continue; was0 = Math.Min(was0, w); was1 = Math.Max(was1, w); a = Math.Min(a, v); b = Math.Max(b, v); }
            if (b == 0) continue; if (OldPair(pairDepth - 1, i) <= was0 && a < Get(p)) Put(p, a); if (OldPair(pairDepth - 1, i + 1) >= was1 && b > Get(p + 2)) Put(p + 2, b);
        }
        for (int k = pairDepth - 2; k >= 0; k--) for (int z = 0; z < 1 << k; z++) for (int x = 0; x < 1 << k; x++)
        {
            int lo = 65535, hi = 0, a = 65535, b = 0; for (int q = 0; q < 4; q++) { int i = 2 * (((2 * z + q / 2) << k + 1) + 2 * x + q % 2), p = n.pairs + PairLevel(k + 1) + 2 * i; lo = Math.Min(lo, OldPair(k + 1, i)); hi = Math.Max(hi, OldPair(k + 1, i + 1)); a = Math.Min(a, Get(p)); b = Math.Max(b, Get(p + 2)); }
            if (a != lo || b != hi) Move(n.pairs + PairLevel(k) + 4 * ((z << k) + x), lo, hi, a, b);
        }
        Height(n, n.box + 4, OldPair(0, 0), Get(n.pairs)); Height(n, n.box + 16, OldPair(0, 1), Get(n.pairs + 2)); return true;
    }

    // The box around a square ends tightly at its lowest and highest sample.
    void Height(Node n, int p, int was, int now)
    {
        if (was == now) return; float unit = tall / 65535; BitConverter.GetBytes(now * unit).CopyTo(d, p);
    }

    // A rough version of the ground, never above it, that the game uses to skip things hidden behind hills. It has to go down with the ground, or
    // things would disappear, and should go up with it, or hills hide nothing and the game spends its time on ground that nobody sees.
    // Two ways are safe for a whole square: move by the least that the ground around moved, or take the lowest ground around. The higher one hides more.
    void Occluders(Node n, int[] moved)
    {
        int p = n.occluder;
        for (int k = 0; k < occluderDepth; k++)
        {
            int cells = 1 << k, cell = Inner / cells, side1 = cells + 1; var follow = new int[side1 * side1]; var lowest = new int[side1 * side1]; long a = 0, b = 0; bool any = false;
            for (int z = 0; z <= cells; z++) for (int x = 0; x <= cells; x++)
            {
                int by = int.MaxValue, low = int.MaxValue, i = z * side1 + x, old = Get(p + 2 * i);
                for (int j = Math.Max(0, edge + (z - 1) * cell); j <= Math.Min(side - 1, edge + (z + 1) * cell); j++) for (int q = Math.Max(0, edge + (x - 1) * cell); q <= Math.Min(side - 1, edge + (x + 1) * cell); q++) { int m = moved[j * side + q]; by = Math.Min(by, m); any |= m != 0; low = Math.Min(low, Sample(n, q, j)); }
                a += follow[i] = old == 0 ? 0 : Math.Max(0, Math.Min(65535, old + by)); b += lowest[i] = low;
            }
            if (any) { var best = b > a ? lowest : follow; for (int i = 0; i < best.Length; i++) Put(p + 2 * i, best[i]); } p += 2 * side1 * side1;
        }
    }

    // How finely each patch is drawn: 0 for flat ground to 255. How much a map gives to how uneven a patch is differs from map to map and from size to size, so it is
    // learned from the map: for each size and unevenness, more than nine in ten of its own patches have at most this value.
    const int Bins = 24; readonly Dictionary<int, byte[]> learned = new Dictionary<int, byte[]>();
    static int Bin(int off) => off <= 0 ? 0 : Math.Min(Bins - 1, 1 + (int)(Math.Log(off, 2) * 1.6));
    int Uneven(Node n, int ax, int az, int cell) // how far the samples are from a flat patch between its corners, -1 with a hole
    {
        int a = Sample(n, ax, az), b = Sample(n, ax + cell, az), c = Sample(n, ax, az + cell), e = Sample(n, ax + cell, az + cell); float most = 0;
        for (int j = 0; j <= cell; j++) for (int i = 0; i <= cell; i++) { int v = Sample(n, ax + i, az + j); if (v == 0) return -1; float u = i / (float)cell, w = j / (float)cell; most = Math.Max(most, Math.Abs(v - ((a * (1 - u) + b * u) * (1 - w) + (c * (1 - u) + e * u) * w))); }
        return (int)Math.Round(most);
    }
    void Learn()
    {
        if (learned.Count > 0) return; int cell = Inner / patches, border = (detailSide - patches) / 2;
        foreach (var level in nodes.Where(n => n.data >= 0).GroupBy(n => n.level))
        {
            var seen = new int[Bins, 256]; var count = new int[Bins]; foreach (var n in level) for (int z = 0; z < patches; z++) for (int x = 0; x < patches; x++) { int off = Uneven(n, edge + x * cell, edge + z * cell, cell); if (off < 0) continue; int b = Bin(off); seen[b, d[n.detail + (z + border) * detailSide + x + border]]++; count[b]++; }
            var values = new byte[Bins]; int last = 0; for (int b = 0; b < Bins; b++) { if (count[b] >= 50) { int sum = 0, v = 0; while (v < 255 && (sum += seen[b, v]) < 0.9 * count[b]) v++; last = Math.Max(last, v); } values[b] = (byte)last; }
            learned[level.Key] = values;
        }
    }
    void Detail(Node n, int[] moved)
    {
        int cell = Inner / patches, border = (detailSide - patches) / 2, last = side - 1 - cell; var values = learned[n.level];
        for (int z = 0; z < detailSide; z++) for (int x = 0; x < detailSide; x++)
        {
            int ax = Math.Max(0, Math.Min(last, edge + (x - border) * cell)), az = Math.Max(0, Math.Min(last, edge + (z - border) * cell)); bool touched = false; for (int j = az; j <= az + cell && !touched; j++) for (int i = ax; i <= ax + cell; i++) if (moved[j * side + i] != 0) { touched = true; break; }
            if (!touched) continue;
            int off = Uneven(n, ax, az, cell);
            int smoothCap = n.level >= 6 ? Math.Min(255, off / 2) : Math.Min(255, off);
            d[n.detail + z * detailSide + x] = off < 0 ? (byte)255 : (byte)Math.Min(values[Bin(off)], smoothCap);
        }
    }

    // For checks: patches whose samples are all inside the stored low/high values, square by square.
    public IEnumerable<bool> Held(Node n)
    {
        int cells = 1 << pairDepth - 1, cell = Inner / cells, finest = n.pairs + PairLevel(pairDepth - 1); for (int z = 0; z < cells; z++) for (int x = 0; x < cells; x++) { var (lo, hi) = Range(d, n, edge + x * cell, edge + z * cell, edge + (x + 1) * cell, edge + (z + 1) * cell); int p = finest + 4 * (z * cells + x); yield return hi == 0 || Get(p) <= lo && Get(p + 2) >= hi; }
    }
    // Places where the rough ground sticks out above the real one by more than a step, at its own points.
    public int Above(Node n)
    {
        int p = n.occluder, bad = 0; for (int k = 0; k < occluderDepth; k++) { int cells = 1 << k, cell = Inner / cells; for (int z = 0; z <= cells; z++) for (int x = 0; x <= cells; x++, p += 2) if (Get(p) > Sample(n, edge + x * cell, edge + z * cell) + 1) bad++; } return bad;
    }

    // Sets tessellation detail to max (255) on patches overlapping covered regions so VisualTerrain underneath never simplifies above an overlay mesh.
    public void MaximizeDetail(Func<float, float, bool> covered)
    {
        int border = (detailSide - patches) / 2;
        foreach (var n in nodes)
        {
            if (n.data < 0 || n.detail <= 0) continue;
            float pStep = (n.x1 - n.x0) / patches;
            for (int z = 0; z < detailSide; z++) for (int x = 0; x < detailSide; x++)
            {
                float wx = n.x0 + (x - border + 0.5f) * pStep, wz = n.z0 + (z - border + 0.5f) * pStep;
                if (covered(wx, wz)) d[n.detail + z * detailSide + x] = 255;
            }
        }
    }

    // The ground at a point, or null where there is none.
    public float? Height(float x, float z)
    {
        var n = Finest(x, z); if (n == null) return null; float step = Step(n), fx = (x - n.x0) / step + edge, fz = (z - n.z0) / step + edge; int gx = Math.Min((int)fx, side - 2), gz = Math.Min((int)fz, side - 2); float u = fx - gx, v = fz - gz;
        int a = Sample(n, gx, gz), b = Sample(n, gx + 1, gz), c = Sample(n, gx, gz + 1), e = Sample(n, gx + 1, gz + 1); if (a == 0 || b == 0 || c == 0 || e == 0) return null; // hole
        return ((a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + e * u) * v) / 65535 * tall;
    }

    // The smallest square with heights at a point, or null.
    public Node Finest(float x, float z) => Finest(root, x, z);
    static Node Finest(Node n, float x, float z)
    {
        if (n.x1 > n.x0 && !(x >= n.x0 && x <= n.x1 && z >= n.z0 && z <= n.z1)) return null; var best = n.data >= 0 && x >= n.x0 && x <= n.x1 && z >= n.z0 && z <= n.z1 ? n : null;
        foreach (var k in n.children) { var f = Finest(k, x, z); if (f != null && (best == null || f.level > best.level)) best = f; } return best;
    }
}
