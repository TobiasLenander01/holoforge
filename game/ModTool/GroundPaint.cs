// What the ground of a map is painted with. After the heights, the file of the ground holds two more trees of squares: how strong each
// layer (sand, rock, gravel ...) is, and one colour picture over everything. Both were painted for the old land: rock where its cliffs were,
// dry rivers in its valleys. On new land that looks like stains, so there only the bottom layer stays, and the colours run softly.
// On some maps the bottom layer is a picture for hills far away, which is blurry close up. Those get one more layer on top: the "cover".
//
// A project can also bring its own paint (PaintMask): a bottom layer everywhere, and other layers where the user wants them.
//
// Rules that hold for every map of the game that was looked at, and that the result has to keep:
// - a layer is described by squares; "finest" says no smaller square of that layer follows inside
// - 85 bits say in which parts of a square a layer is seen (1 whole, 4 quarters, 16, 64). A part that is hidden below another layer has no bit
// - the layers seen together in one part must be a combination the map has a shader for
// - a square that is not the finest repeats the bits of the smaller ones inside it, and where one of those is missing it has none
// - no square is there without at least one bit. So a layer that is hidden everywhere in a square has no square there at all
// - all squares of a node have one size and belong to one group of 4 x 4, ordered by layer, then going round
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Where the land is new: 0 outside, 1 a few metres inside.
sealed class NewLand
{
    public const int Cell = 4; const float Edge = 12; public readonly int x0, z0, nx, nz; readonly float[] part;

    public NewLand(GroundChange change)
    {
        const int close = 6, room = close + 2; int Down(float v) => (int)Math.Floor(v / Cell);
        x0 = Down(change.x0) - room; z0 = Down(change.z0) - room; nx = Down(change.x1) + room + 1 - x0; nz = Down(change.z1) + room + 1 - z0; x0 *= Cell; z0 *= Cell; part = new float[nx * nz]; if (change.tiles.Count == 0) return;
        var moved = new bool[nx * nz]; foreach (var t in change.tiles) for (int i = 0; i < t.Value.Length; i++) if (Math.Abs(t.Value[i]) > 0.3f) moved[(t.Key.Item2 * GroundChange.Side + i / GroundChange.Side - z0) / Cell * nx + (t.Key.Item1 * GroundChange.Side + i % GroundChange.Side - x0) / Cell] = true;
        // Where new land happens to run through the old ground there is no change, but the land is new all the same.
        var to = Distance(moved, nx, nz); var wide = to.Select(d => d <= close).ToArray(); var away = Distance(wide.Select(w => !w).ToArray(), nx, nz); var inside = away.Select(d => d > close).ToArray(); for (int i = 0; i < inside.Length; i++) inside[i] |= moved[i];
        var deep = Distance(inside.Select(w => !w).ToArray(), nx, nz); for (int i = 0; i < part.Length; i++) part[i] = Smooth(deep[i] * Cell / Edge);
    }

    public static float Smooth(float t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

    // How many cells it is to the nearest marked one.
    public static float[] Distance(bool[] mark, int nx, int nz)
    {
        const float a = 1, b = 1.4142f; var d = mark.Select(m => m ? 0f : 1e6f).ToArray(); void Try(int i, int x, int z, float by) { if (x >= 0 && z >= 0 && x < nx && z < nz) d[i] = Math.Min(d[i], d[z * nx + x] + by); }
        for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) { int i = z * nx + x; Try(i, x - 1, z, a); Try(i, x, z - 1, a); Try(i, x - 1, z - 1, b); Try(i, x + 1, z - 1, b); }
        for (int z = nz - 1; z >= 0; z--) for (int x = nx - 1; x >= 0; x--) { int i = z * nx + x; Try(i, x + 1, z, a); Try(i, x, z + 1, a); Try(i, x + 1, z + 1, b); Try(i, x - 1, z + 1, b); }
        return d;
    }

    public int Index(double x, double z) { int i = (int)Math.Floor((x - x0) / Cell), j = (int)Math.Floor((z - z0) / Cell); return i < 0 || j < 0 || i >= nx || j >= nz ? -1 : j * nx + i; }
    public float Of(int cell) => part[cell];
    public float At(double x, double z)
    {
        double fx = (x - x0) / Cell - 0.5, fz = (z - z0) / Cell - 0.5; int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz); if (i < 0 || j < 0 || i + 1 >= nx || j + 1 >= nz) return 0; float u = (float)(fx - i), v = (float)(fz - j); int p = j * nx + i;
        return (part[p] * (1 - u) + part[p + 1] * u) * (1 - v) + (part[p + nx] * (1 - u) + part[p + nx + 1] * u) * v;
    }
}

// Where the user wants which layer: rasters of a strength per channel, the finest first. A place takes the first raster that holds it.
// "HFPT", version, how many; each: x0, z0, step, w, h, channels, then the bytes, row by row. The corner of the first cell is at x0, z0.
sealed class PaintMask
{
    sealed class Raster { public float x0, z0, step; public int w, h, channels, at; }
    readonly byte[] d; readonly List<Raster> rasters = new List<Raster>(); public readonly int channels;

    public PaintMask(byte[] file)
    {
        var bad = new Exception("The painted ground of this project is damaged."); d = file; if (d.Length < 12 || d[0] != 'H' || d[1] != 'F' || d[2] != 'P' || d[3] != 'T' || BitConverter.ToInt32(d, 4) != 1) throw bad; int n = BitConverter.ToInt32(d, 8), p = 12; if (n < 1 || n > 16) throw bad;
        for (int i = 0; i < n; i++)
        {
            if (p + 24 > d.Length) throw bad; var r = new Raster { x0 = BitConverter.ToSingle(d, p), z0 = BitConverter.ToSingle(d, p + 4), step = BitConverter.ToSingle(d, p + 8), w = BitConverter.ToInt32(d, p + 12), h = BitConverter.ToInt32(d, p + 16), channels = BitConverter.ToInt32(d, p + 20), at = p + 24 };
            if (!(r.step >= 0.1f && r.step <= 1024) || r.w < 2 || r.h < 2 || r.w > 32768 || r.h > 32768 || r.channels < 1 || r.channels > 4 || i > 0 && r.channels != channels || r.at + (long)r.w * r.h * r.channels > d.Length) throw bad; channels = r.channels; rasters.Add(r); p = r.at + r.w * r.h * r.channels;
        }
        if (p != d.Length) throw bad;
    }

    public float At(double x, double z, int channel) // 0..1
    {
        if (channel >= channels) return 0; Raster r = rasters[rasters.Count - 1]; foreach (var q in rasters) if (x >= q.x0 && z >= q.z0 && x <= q.x0 + q.w * q.step && z <= q.z0 + q.h * q.step) { r = q; break; }
        double fx = Math.Max(0, Math.Min(r.w - 1.0001, (x - r.x0) / r.step - 0.5)), fz = Math.Max(0, Math.Min(r.h - 1.0001, (z - r.z0) / r.step - 0.5)); int i = (int)fx, j = (int)fz; float u = (float)(fx - i), v = (float)(fz - j); int p = r.at + (j * r.w + i) * channels + channel, down = r.w * channels;
        return ((d[p] * (1 - u) + d[p + channels] * u) * (1 - v) + (d[p + down] * (1 - u) + d[p + down + channels] * u) * v) / 255;
    }
}

// What is painted where: the layer below everything, those of the channels, and the silent ones that only make the combination known to the game.
sealed class PaintPlan
{
    public PaintMask mask; public int bottom; public int[] tops, silent = new int[0]; public float[][] colours; // colours: of the bottom, then of each top
    public long Set => tops.Concat(silent).Aggregate(1L << bottom, (s, l) => s | 1L << l);

    // The first channel lies on everything. If its layer is below another one in the game, that one gives way instead.
    public float Strength(int top, double x, double z) { float v = mask.At(x, z, top); for (int i = 0; i < top && v > 0; i++) if (tops[i] < tops[top]) v *= 1 - mask.At(x, z, i); return v; }

    // The combinations a map has shaders for, one bit per layer.
    public static HashSet<long> Known(byte[] d)
    {
        var bad = new Exception("The shaders of this ground are listed in a way the editor does not know."); int n = BitConverter.ToInt32(d, 8), at = BitConverter.ToInt32(d, 12); if (n < 1 || at != 32 || at + 88L * n > d.Length) throw bad; var all = new HashSet<long>();
        for (int i = 0; i < n; i++) { int count = BitConverter.ToInt32(d, at + 88 * i), list = BitConverter.ToInt32(d, at + 88 * i + 4); if (count < 1 || count > 63 || list < 0 || list + count > d.Length) throw bad; long set = 0; for (int k = 0; k < count; k++) { if (d[list + k] > 62) throw bad; set |= 1L << d[list + k]; } all.Add(set); }
        return all;
    }

    // One combination everywhere is the simplest way to never show an unknown one. Layers that are missing for it are added without any strength.
    public bool Complete(HashSet<long> known)
    {
        long want = Set, below = (1L << bottom) - 1; int Count(long v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }
        var best = known.Where(s => (s & want) == want && (s & below) == 0).OrderBy(Count).ThenBy(s => s).FirstOrDefault(); if (best == 0 || Count(best) - Count(want) > 3) return false; silent = Enumerable.Range(0, 63).Where(l => ((best & ~want) >> l & 1) == 1).ToArray(); return true;
    }
}

sealed class GroundPaint
{
    sealed class Square
    {
        public int layer, ix, iz; public float x0, z0, size; public bool finest, solid; public byte[] was, bits = new byte[85]; public int picture = -1; public byte[] pixels; // picture: where the original starts
        public bool Any => bits.Any(b => b != 0);
    }
    sealed class Node { public byte first; public float size; public int gx, gz; public List<Square> squares = new List<Square>(); public Node[] children; public bool Empty => squares.Count == 0 && children == null; }

    readonly byte[] d; readonly int start, side, edge, box, end; readonly Node root; readonly List<Node> nodes = new List<Node>(); int at, blanks;
    readonly Dictionary<(int, float, int, int), Square> find = new Dictionary<(int, float, int, int), Square>(); readonly int layers; readonly float corner, widest;
    static readonly int[] First = { 0, 1, 5, 21 }; // where the bits of 1, 4, 16 and 64 parts start
    static Exception Unknown() => new Exception("The paint of this ground is stored in a way the editor does not know.");

    // start: where the heights end.
    public GroundPaint(byte[] file, int start)
    {
        d = file; this.start = start; if (d[start] != 1) throw Unknown(); int size = I(start + 1); side = I(start + 5); edge = I(start + 9); end = start + 5 + size; if (side < 16 || side > 1024 || edge > 16 || (side - 2 * edge) % 8 != 0 || end > d.Length) throw Unknown();
        box = Box(start + 17); corner = F(box); widest = F(box + 8) - corner; if (corner != F(box + 4) || widest != F(box + 12) - corner) throw Unknown(); at = box + 32; root = Read(); if (at != end || nodes.Count + blanks != I(box + 16) || nodes.Sum(n => n.squares.Count) != I(box + 20) || nodes.Sum(n => n.squares.Count(s => !s.solid)) != I(box + 24)) throw Unknown();
        foreach (var s in nodes.SelectMany(n => n.squares)) { layers = Math.Max(layers, s.layer + 1); if (find.ContainsKey((s.layer, s.size, s.ix, s.iz))) throw Unknown(); find[(s.layer, s.size, s.ix, s.iz)] = s; }
        if (layers > 63) throw Unknown(); Place(root, widest / 4, 0, 0);
    }

    static readonly int[] Round = { 0, 1, 3, 2 }; static int Turn(int x, int z) => Round[(z >> 1 & 1) * 2 + (x >> 1 & 1)] * 4 + Round[(z & 1) * 2 + (x & 1)];
    void Place(Node n, float size, int gx, int gz)
    {
        n.size = size; n.gx = gx; n.gz = gz; for (int i = 0; i < n.squares.Count; i++) { var s = n.squares[i]; if (s.size != size || s.ix >> 2 != gx || s.iz >> 2 != gz || i > 0 && Order(n.squares[i - 1]) >= Order(s)) throw Unknown(); }
        if (n.children != null) for (int i = 0; i < 4; i++) Place(n.children[i], size / 2, gx * 2 + (i == 1 || i == 2 ? 1 : 0), gz * 2 + (i > 1 ? 1 : 0));
    }
    static int Order(Square s) => s.layer * 16 + Turn(s.ix, s.iz);

    int I(int p) => BitConverter.ToInt32(d, p); float F(int p) => BitConverter.ToSingle(d, p); int H(int p) => BitConverter.ToUInt16(d, p);
    int Box(int from) { for (int p = from; p < from + 40; p++) if (F(p) < -100 && F(p + 4) == F(p) && F(p + 8) == -F(p) && F(p + 12) == -F(p)) return p; throw Unknown(); } // the whole map, around the middle

    Node Read()
    {
        var n = new Node { first = d[at] }; int count = H(at + 1), pictures = H(at + 3); at += 7; if (count == 0) { blanks++; return n; } nodes.Add(n);
        for (int i = 0; i < count; i++, at += 30)
        {
            var s = new Square { layer = d[at], x0 = F(at + 1), z0 = F(at + 5), size = F(at + 9) - F(at + 1), finest = d[at + 17] != 0, solid = d[at + 18] != 0 }; if (s.size <= 0 || F(at + 13) - s.z0 != s.size) throw Unknown(); s.ix = (int)Math.Round((s.x0 - corner) / s.size); s.iz = (int)Math.Round((s.z0 - corner) / s.size);
            for (int b = 0; b < 85; b++) s.bits[b] = (byte)(d[at + 19 + b / 8] >> b % 8 & 1); s.was = (byte[])s.bits.Clone(); if (d[at + 29] >> 5 != 0) throw Unknown(); n.squares.Add(s);
        }
        if (d[at] != 1 || I(at + 1) != pictures * side * side || n.squares.Count(s => !s.solid) != pictures) throw Unknown(); at += 5; foreach (var s in n.squares.Where(s => !s.solid)) { s.picture = at; at += side * side; }
        byte more = d[at++]; if (more > 1) throw Unknown(); if (more == 1) n.children = Enumerable.Range(0, 4).Select(_ => Read()).ToArray(); return n;
    }

    // Everything seen in each part of a square, one bit per layer. A layer without a square of this size counts with its finest bigger one.
    long[] Seen(float size, int ix, int iz, bool original)
    {
        var all = new long[85];
        for (int l = 0; l < layers; l++)
        {
            Square s = null; float q = size; int x = ix, z = iz; while (!find.TryGetValue((l, q, x, z), out s) && q < widest) { q *= 2; x >>= 1; z >>= 1; } if (s == null) continue; var bits = original ? s.was : s.bits; long one = 1L << l;
            if (q == size) { for (int b = 0; b < 85; b++) if (bits[b] != 0) all[b] |= one; continue; }
            if (!s.finest) continue; int times = (int)Math.Round(q / size), ox = ix - x * times, oz = iz - z * times;
            for (int k = 0; k < 4; k++) for (int j = 0; j < 1 << k; j++) for (int i = 0; i < 1 << k; i++)
            {
                int n = times << k, ax = ((ox << k) + i) * 8 / n, bx = Math.Max(ax, (((ox << k) + i + 1) * 8 - 1) / n), az = ((oz << k) + j) * 8 / n, bz = Math.Max(az, (((oz << k) + j + 1) * 8 - 1) / n);
                bool any = false; for (int v = az; v <= bz; v++) for (int u = ax; u <= bx; u++) any |= bits[21 + v * 8 + u] != 0; if (any) all[First[k] + (j << k) + i] |= one;
            }
        }
        return all;
    }

    static int Count(long v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }
    IEnumerable<(float size, int ix, int iz)> Places() => find.Keys.Select(k => (k.Item2, k.Item3, k.Item4)).Distinct();

    // Where the base was hidden everywhere it has no square. Adds one, which is only kept when it gets to be seen.
    void Bottom()
    {
        var groups = new Dictionary<(float, int, int), Node>(); void All(Node n) { groups[(n.size, n.gx, n.gz)] = n; if (n.children != null) foreach (var c in n.children) All(c); } All(root);
        foreach (var s in find.Values.Where(s => s.layer == 0 && !s.finest).ToArray()) for (int i = 0; i < 4; i++)
        {
            float half = s.size / 2; int x = s.ix * 2 + i % 2, z = s.iz * 2 + i / 2; if (find.ContainsKey((0, half, x, z)) || !groups.TryGetValue((half, x >> 2, z >> 2), out var n)) continue;
            var add = new Square { layer = 0, ix = x, iz = z, x0 = s.x0 + i % 2 * half, z0 = s.z0 + i / 2 * half, size = half, finest = true, solid = true, was = new byte[85] }; if (n.squares.Count == 0) nodes.Add(n); n.squares.Add(add); n.squares.Sort((a, b) => Order(a).CompareTo(Order(b))); find[(0, half, x, z)] = add;
        }
    }

    // Makes room for the cover wherever the base is described on new land: a square of the same size, and all the bigger ones around it.
    void Cover(int cover, NewLand land)
    {
        var groups = new Dictionary<(float, int, int), Node>(); void All(Node n) { groups[(n.size, n.gx, n.gz)] = n; if (n.children != null) foreach (var c in n.children) All(c); } All(root);
        bool Room(float size, int x, int z, bool finest) // false: a bigger square is the finest there already, or there is no place for one
        {
            if (find.TryGetValue((cover, size, x, z), out var here)) return !here.finest; if (size < widest / 4 && !Room(size * 2, x >> 1, z >> 1, false)) return false; if (!groups.TryGetValue((size, x >> 2, z >> 2), out var n) || n.squares.Count == 0) return false;
            var add = new Square { layer = cover, ix = x, iz = z, x0 = corner + x * size, z0 = corner + z * size, size = size, finest = finest, was = new byte[85], pixels = new byte[side * side] }; n.squares.Add(add); n.squares.Sort((a, b) => Order(a).CompareTo(Order(b))); find[(cover, size, x, z)] = add; return true;
        }
        foreach (var s in find.Values.Where(s => s.layer == 0 && s.finest).ToArray())
        {
            bool on = false; for (float z = s.z0 + NewLand.Cell / 2; z < s.z0 + s.size && !on; z += NewLand.Cell) for (float x = s.x0 + NewLand.Cell / 2; x < s.x0 + s.size && !on; x += NewLand.Cell) { int c = land.Index(x, z); on = c >= 0 && land.Of(c) > 0.999f; }
            if (on) Room(s.size, s.ix, s.iz, true);
        }
    }

    // How strong the cover is at a place: soft patches, so the ground doesn't look like one carpet. step: size of a pixel; big ones can't show small patches.
    public static float Patches(double x, double z, double step)
    {
        double Spot(int i, int j) { uint h = (uint)i * 374761393u + (uint)j * 668265263u; h = (h ^ h >> 13) * 1274126177u; return ((h ^ h >> 16) & 0xFFFF) / 65535.0; }
        double Soft(double u, double v) { int i = (int)Math.Floor(u), j = (int)Math.Floor(v); double a = NewLand.Smooth((float)(u - i)), b = NewLand.Smooth((float)(v - j)); return (Spot(i, j) * (1 - a) + Spot(i + 1, j) * a) * (1 - b) + (Spot(i, j + 1) * (1 - a) + Spot(i + 1, j + 1) * a) * b; }
        double n = 0.6 * Soft(x / 43, z / 43) + 0.4 * Soft(x / 13 + 7.3, z / 13 + 2.9), shown = Math.Min(1, 8 / step); return (float)Math.Max(0.3, Math.Min(1, 0.8 + (n - 0.5) * 1.3 * shown));
    }

    public sealed class Outcome { public byte[] file; public int cleared, kept, covered, removed, rounds, combinations; }

    // Clears the old paint on new land. known = how many combinations the map has shaders for.
    // cover = layer to put on top of the base, 0 for none. Returns null when this ground can't be cleared safely.
    public Outcome Clear(NewLand land, int known, int cover = 0)
    {
        int pictures = Pictures(root); Bottom(); if (cover > 0) Cover(cover, land); var places = Places().ToArray(); var before = places.ToDictionary(p => p, p => Seen(p.size, p.ix, p.iz, true)); var fine = new HashSet<long>(before.Values.SelectMany(s => s.Skip(21))); var every = new HashSet<long>(before.Values.SelectMany(s => s)); var allowed = every.Count == known ? every : fine; var o = new Outcome { combinations = every.Count };
        fine.Remove(0); every.Remove(0); if (!fine.Contains(cover > 0 ? 1 | 1L << cover : 1)) return null; var squares = find.Values.OrderBy(s => s.size).ToArray(); int cells = land.nx * land.nz;

        // The base is seen in a cell when its finest square says so. Where it is hidden, whatever lies on it can only go when the base comes back.
        var based = new bool[cells]; var layersAt = new long[cells]; var fresh = new bool[cells]; for (int i = 0; i < cells; i++) fresh[i] = land.Of(i) > 0.999f;
        void Each(Square s, Action<int, List<int>> on)
        {
            float part = s.size / 8; if (s.x0 > land.x0 + land.nx * NewLand.Cell || s.z0 > land.z0 + land.nz * NewLand.Cell || s.x0 + s.size < land.x0 || s.z0 + s.size < land.z0) return; if (part < NewLand.Cell) throw Unknown(); int per = (int)Math.Round(part / NewLand.Cell);
            for (int b = 0; b < 64; b++)
            {
                int cx = (int)Math.Round((s.x0 + b % 8 * part - land.x0) / NewLand.Cell), cz = (int)Math.Round((s.z0 + b / 8 * part - land.z0) / NewLand.Cell); var list = new List<int>();
                for (int z = Math.Max(0, cz); z < Math.Min(land.nz, cz + per); z++) for (int x = Math.Max(0, cx); x < Math.Min(land.nx, cx + per); x++) list.Add(z * land.nx + x); if (list.Count == 0) continue; if (list.Count < per * per) list.Add(-1); on(b, list); // -1: reaches out of the changed land
            }
        }
        bool Whole(List<int> list, bool[] of) { foreach (int c in list) if (c < 0 || !of[c]) return false; return true; }
        foreach (var s in squares.Where(s => s.finest)) Each(s, (b, list) => { if (s.was[21 + b] != 0) foreach (int c in list) if (c >= 0) { layersAt[c] |= 1L << s.layer; based[c] |= s.layer == 0; } });

        // A part can only change as a whole, for every layer that is seen in it.
        var finest = squares.Where(s => s.finest).ToArray(); void Round(bool[] of) { foreach (var s in finest) Each(s, (b, list) => { if ((s.layer == 0 || s.was[21 + b] != 0) && !Whole(list, of)) foreach (int c in list) if (c >= 0) of[c] = false; }); }
        void Settle(bool[] of) { while (true) { int n = of.Count(v => v); Round(of); if (of.Count(v => v) == n) return; } }
        Settle(fresh); var clear = (bool[])fresh.Clone(); var open = Enumerable.Repeat(true, cells).ToArray(); long top = cover > 0 ? 1L << cover : 0; Dictionary<(float, int, int), long[]> after = null;
        for (; ; o.rounds++)
        {
            if (o.rounds > 200) return null;
            foreach (var s in squares)
            {
                Array.Copy(s.was, s.bits, 85); bool any = false; void Set(int b, bool now) { any |= now != (s.was[21 + b] != 0); s.bits[21 + b] = (byte)(now ? 1 : 0); }
                if (s.finest) Each(s, (b, list) => { if (Whole(list, clear)) Set(b, s.layer == 0 || s.layer == cover && Whole(list, open)); });
                else for (int i = 0; i < 4; i++) if (find.TryGetValue((s.layer, s.size / 2, s.ix * 2 + i % 2, s.iz * 2 + i / 2), out var small)) for (int b = 0; b < 16; b++) Set((i / 2 * 4 + b / 4) * 8 + i % 2 * 4 + b % 4, small.bits[5 + b] != 0);
                if (!any) continue;
                for (int k = 2; k >= 0; k--) for (int j = 0; j < 1 << k; j++) for (int i = 0; i < 1 << k; i++)
                {
                    int Low(int q) => First[k + 1] + (((2 * j + q / 2) << k + 1) + 2 * i + q % 2); int p = First[k] + (j << k) + i; bool changed = false, seen = false; for (int q = 0; q < 4; q++) { changed |= s.bits[Low(q)] != s.was[Low(q)]; seen |= s.bits[Low(q)] != 0; } if (changed) s.bits[p] = (byte)(seen ? 1 : 0);
                }
            }
            // Combinations the map has no shader for: give one spot in there its layers back, best one where the base is seen as well, because there the paint can go all the same.
            after = places.ToDictionary(p => p, p => Seen(p.size, p.ix, p.iz, false)); bool bad = false; float tried = 0;
            foreach (var p in places.OrderBy(p => p.size)) // small ones first: that often helps the bigger ones around them as well
            {
                if (bad && p.size > tried) break; tried = p.size; bool shut = false; long[] a = before[p], b = after[p]; for (int k = 3; k >= 0 && !shut; k--) for (int j = 0; j < 1 << k; j++) for (int i = 0; i < 1 << k; i++)
                {
                    int q = First[k] + (j << k) + i; if (a[q] == b[q] || allowed.Contains(b[q])) continue; bad = true; float part = p.size / (1 << k); int per = (int)Math.Round(part / NewLand.Cell), cx = (int)Math.Round((corner + p.ix * p.size + i * part - land.x0) / NewLand.Cell), cz = (int)Math.Round((corner + p.iz * p.size + j * part - land.z0) / NewLand.Cell); long gone = a[q] & ~b[q]; int best = -1, most = -1;
                    if ((b[q] & ~a[q] & top) != 0 && allowed.Contains(b[q] & ~top)) { shut = true; for (int z = Math.Max(0, cz); z < Math.Min(land.nz, cz + per); z++) for (int x = Math.Max(0, cx); x < Math.Min(land.nx, cx + per); x++) open[z * land.nx + x] = false; continue; } // fine without the cover
                    for (int z = Math.Max(0, cz); z < Math.Min(land.nz, cz + per); z++) for (int x = Math.Max(0, cx); x < Math.Min(land.nx, cx + per); x++) { int c = z * land.nx + x; if (!clear[c]) continue; int worth = (based[c] ? 100 : 0) + Math.Min(99, Count(layersAt[c] & gone)); if ((layersAt[c] & gone) == 0) worth = 0; if (worth > most) { most = worth; best = c; } }
                    if (best >= 0) clear[best] = false;
                }
            }
            if (!bad) break; Settle(clear);
        }
        for (int i = 0; i < cells; i++) if (land.Of(i) > 0.999f) { if (clear[i] || based[i]) o.cleared++; else o.kept++; if (cover > 0 && clear[i] && open[i]) o.covered++; }

        var edgeOf = cover > 0 ? NewLand.Distance(clear.Select((v, i) => !v || !open[i]).ToArray(), land.nx, land.nz) : null; // the cover comes in softly
        // The pictures. Their edge repeats what the neighbours have, so every pixel is worked out from its place on the map.
        foreach (var s in squares.Where(s => !s.solid))
        {
            float step = s.size / (side - 2 * edge); if (s.x0 - edge * step > land.x0 + land.nx * NewLand.Cell || s.z0 - edge * step > land.z0 + land.nz * NewLand.Cell || s.x0 + s.size + edge * step < land.x0 || s.z0 + s.size + edge * step < land.z0) continue;
            byte[] now = null; bool grown = cover > 0 && s.layer == cover; if (s.pixels != null) now = s.pixels; for (int z = 0; z < side; z++) for (int x = 0; x < side; x++)
            {
                double wx = s.x0 + (x - edge + 0.5) * step, wz = s.z0 + (z - edge + 0.5) * step; int c = land.Index(wx, wz); if (c < 0) continue; if (grown && clear[c] && open[c]) { int old = s.picture < 0 ? 0 : d[s.picture + z * side + x]; float t = NewLand.Smooth((edgeOf[c] - 0.5f) / 4); byte g = (byte)Math.Round(old * (1 - t) + 255 * Patches(wx, wz, step) * t); if (now == null) { if (g == old) continue; now = new byte[side * side]; Buffer.BlockCopy(d, s.picture, now, 0, now.Length); } now[z * side + x] = g; continue; }
                if (s.picture < 0) continue; bool all = clear[c] || fresh[c] && based[c]; float w = all ? 1 : based[c] ? land.At(wx, wz) : 0; if (w <= 0) continue;
                int was = d[s.picture + z * side + x]; float want = s.layer == 0 ? was + (255 - was) * w : was * (1 - w); byte v = (byte)Math.Round(want); if (v == was) continue; if (now == null) { now = new byte[side * side]; Buffer.BlockCopy(d, s.picture, now, 0, now.Length); } now[z * side + x] = v;
            }
            s.pixels = now;
        }
        foreach (var n in nodes) { o.removed += n.squares.RemoveAll(s => !s.Any); if (n.squares.Count == 0 && n.children != null) throw Unknown(); }
        if (Pictures(root) > pictures) return null; // the game keeps room for as many pictures as the map came with
        o.file = Write(); return o;
    }

    byte[] Write()
    {
        var m = new MemoryStream(d.Length); var w = new BinaryWriter(m); w.Write(d, 0, box + 32); Write(w, root); w.Flush(); int size = (int)m.Position - start - 5; w.Write(d, end, d.Length - end); w.Flush();
        m.Position = start + 1; w.Write(size); m.Position = box + 20; w.Write(nodes.Sum(n => n.squares.Count)); w.Write(nodes.Sum(n => n.squares.Count(s => !s.solid))); w.Flush(); return m.ToArray();
    }

    static int Pictures(Node n) => n.squares.Count(s => !s.solid) + (n.children?.Sum(Pictures) ?? 0);
    void Write(BinaryWriter w, Node n)
    {
        w.Write(n.first); w.Write((ushort)n.squares.Count); w.Write((ushort)n.squares.Count(s => !s.solid)); w.Write((ushort)Pictures(n)); if (n.Empty) return;
        foreach (var s in n.squares) { w.Write((byte)s.layer); w.Write(s.x0); w.Write(s.z0); w.Write(s.x0 + s.size); w.Write(s.z0 + s.size); w.Write(s.finest); w.Write(s.solid); var b = new byte[11]; for (int i = 0; i < 85; i++) b[i / 8] |= (byte)(s.bits[i] << i % 8); w.Write(b); }
        w.Write((byte)1); w.Write(n.squares.Count(s => !s.solid) * side * side); foreach (var s in n.squares.Where(s => !s.solid)) if (s.pixels != null) w.Write(s.pixels); else w.Write(d, s.picture, side * side);
        w.Write(n.children != null); if (n.children != null) foreach (var c in n.children) Write(w, c);
    }

    // Reads both files as they are and compares them: heights untouched, paint outside the new land untouched, and every rule kept.
    public static void Check(byte[] was, byte[] now, int start, NewLand land, int known, int cover = 0)
    {
        var bad = new Exception("The paint of the ground could not be changed safely, so no mod was made."); var a = new GroundPaint(was, start); var b = new GroundPaint(now, start); if (!Same(was, 0, now, 0, start) || a.d.Length - a.end != b.d.Length - b.end) throw bad;
        var every = new HashSet<long>(); var fine = new HashSet<long>(); var old = a.Places().ToDictionary(p => p, p => a.Seen(p.size, p.ix, p.iz, true)); foreach (var s in old.Values) for (int i = 0; i < 85; i++) { every.Add(s[i]); if (i > 20) fine.Add(s[i]); } var allowed = every.Count == known ? every : fine;
        allowed.Remove(0); foreach (var p in old.Keys) { var s = b.Seen(p.size, p.ix, p.iz, true); for (int i = 0; i < 85; i++) if (s[i] != old[p][i] && !allowed.Contains(s[i])) throw bad; }
        foreach (var s in b.find.Values)
        {
            if (!s.Any) throw bad; if (s.finest) continue;
            for (int i = 0; i < 4; i++) { var key = (s.layer, s.size / 2, s.ix * 2 + i % 2, s.iz * 2 + i / 2); if (!b.find.TryGetValue(key, out var small)) { if (a.find.ContainsKey(key) || s.layer == 0) for (int q = 0; q < 16; q++) if (s.bits[21 + (i / 2 * 4 + q / 4) * 8 + i % 2 * 4 + q % 4] != 0) throw bad; } else for (int q = 0; q < 16; q++) if (s.bits[21 + (i / 2 * 4 + q / 4) * 8 + i % 2 * 4 + q % 4] != small.bits[5 + q]) throw bad; }
        }
        foreach (var s in a.find.Values)
        {
            float step = s.size / (a.side - 2 * a.edge); bool near = s.x0 - a.edge * step <= land.x0 + land.nx * NewLand.Cell && s.z0 - a.edge * step <= land.z0 + land.nz * NewLand.Cell && s.x0 + s.size + a.edge * step >= land.x0 && s.z0 + s.size + a.edge * step >= land.z0; b.find.TryGetValue((s.layer, s.size, s.ix, s.iz), out var t);
            if (!near) { if (t == null || !t.bits.SequenceEqual(s.bits) || t.finest != s.finest || t.solid != s.solid || !s.solid && !Same(was, s.picture, now, t.picture, a.side * a.side)) throw bad; continue; }
            if (t == null) continue; if (t.solid != s.solid || !t.Any) throw bad; if (s.solid) continue;
            for (int i = 0; i < a.side * a.side; i++) if (was[s.picture + i] != now[t.picture + i] && land.Index(s.x0 + (i % a.side - a.edge + 0.5) * step, s.z0 + (i / a.side - a.edge + 0.5) * step) < 0) throw bad;
        }
        if (Pictures(b.root) > Pictures(a.root)) throw bad;
        foreach (var s in b.find.Values.Where(s => cover > 0 && s.layer == cover && !a.find.ContainsKey((s.layer, s.size, s.ix, s.iz))))
        {
            float step = s.size / (a.side - 2 * a.edge); if (s.solid) throw bad;
            for (int i = 0; i < a.side * a.side; i++) if (now[s.picture + i] != 0 && land.Index(s.x0 + (i % a.side - a.edge + 0.5) * step, s.z0 + (i / a.side - a.edge + 0.5) * step) < 0) throw bad;
        }
        if (b.find.Values.Any(s => (s.layer != 0 || !s.solid || !s.finest) && (cover == 0 || s.layer != cover) && !a.find.ContainsKey((s.layer, s.size, s.ix, s.iz)))) throw bad;
    }

    // Covers the entire map uniformly with layer 0 alone (cover == 0) or layer 0 + one cover layer (cover > 0).
    // Preserves the finest square resolution of ANY layer at every place (so areas where layer 0 was hidden under
    // buildings or cliffs never become coarser). When soft is true and cover > 0, density gently varies in [145..255].
    public Outcome CoverAll(int cover, bool soft = false)
    {
        int pictures = Pictures(root);
        var groups = new Dictionary<(float, int, int), Node>();
        void MapNodes(Node n) { groups[(n.size, n.gx, n.gz)] = n; if (n.children != null) foreach (var c in n.children) MapNodes(c); }
        MapNodes(root);

        // Collect every distinct square place (size, ix, iz) across all layers so no fine tile is ever lost.
        var allPlaces = new HashSet<(float size, int ix, int iz)>();
        foreach (var n in nodes) foreach (var s in n.squares) allPlaces.Add((s.size, s.ix, s.iz));
        // If any parent square has at least one child square, fill all 4 children (they always live in the same child node)
        // so every parent has all 85 bits set and no quadrant is ever left unpainted.
        foreach (var p in allPlaces.OrderByDescending(x => x.size).ToList())
        {
            float half = p.size / 2;
            bool hasChild = allPlaces.Contains((half, p.ix * 2, p.iz * 2)) || allPlaces.Contains((half, p.ix * 2 + 1, p.iz * 2))
                || allPlaces.Contains((half, p.ix * 2, p.iz * 2 + 1)) || allPlaces.Contains((half, p.ix * 2 + 1, p.iz * 2 + 1));
            if (!hasChild || !groups.TryGetValue((half, p.ix >> 1, p.iz >> 1), out var cn) || cn.squares.Count == 0) continue;
            for (int q = 0; q < 4; q++) allPlaces.Add((half, p.ix * 2 + q % 2, p.iz * 2 + q / 2));
        }

        int need = cover > 0 ? allPlaces.Count : 0;
        if (need > pictures) return null;
        var fullBits = Enumerable.Repeat((byte)1, 85).ToArray();
        byte[] solid255 = cover > 0 && !soft ? Enumerable.Repeat((byte)255, side * side).ToArray() : null;
        int removed = 0;
        var byNode = allPlaces.GroupBy(p => groups[(p.size, p.ix >> 2, p.iz >> 2)]).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var n in nodes)
        {
            removed += n.squares.Count;
            n.squares.Clear();
            if (!byNode.TryGetValue(n, out var list)) continue;
            foreach (var p in list)
            {
                float x0 = corner + p.ix * p.size, z0 = corner + p.iz * p.size;
                bool fin = !allPlaces.Contains((p.size / 2, p.ix * 2, p.iz * 2));
                n.squares.Add(new Square { layer = 0, ix = p.ix, iz = p.iz, x0 = x0, z0 = z0, size = p.size, finest = fin, solid = true, bits = (byte[])fullBits.Clone(), was = (byte[])fullBits.Clone() });
                if (cover > 0)
                {
                    byte[] px = solid255;
                    if (soft)
                    {
                        px = new byte[side * side];
                        float step = p.size / (side - 2 * edge);
                        for (int z = 0; z < side; z++) for (int x = 0; x < side; x++)
                        {
                            double wx = x0 + (x - edge + 0.5) * step, wz = z0 + (z - edge + 0.5) * step;
                            px[z * side + x] = (byte)Math.Round(145 + 110 * Math.Max(0, Math.Min(1, (Patches(wx, wz, step) - 0.3f) / 0.7f)));
                        }
                    }
                    n.squares.Add(new Square { layer = cover, ix = p.ix, iz = p.iz, x0 = x0, z0 = z0, size = p.size, finest = fin, solid = false, bits = (byte[])fullBits.Clone(), was = (byte[])fullBits.Clone(), pixels = px });
                }
            }
            n.squares.Sort((a, b) => Order(a).CompareTo(Order(b)));
        }
        return new Outcome { file = Write(), cleared = 1, covered = cover > 0 ? 1 : 0, removed = removed };
    }

    // Verifies the result of CoverAll: heights untouched, every active cell shows only {0} or {0, cover}, and all file rules hold.
    public static void CheckFull(byte[] was, byte[] now, int start, int cover)
    {
        var bad = new Exception("The paint of the ground could not be changed safely, so no mod was made.");
        var a = new GroundPaint(was, start); var b = new GroundPaint(now, start);
        if (!Same(was, 0, now, 0, start) || a.d.Length - a.end != b.d.Length - b.end) throw bad;
        if (Pictures(b.root) > Pictures(a.root)) throw bad;
        long want = cover > 0 ? (1L | (1L << cover)) : 1L;
        foreach (var s in b.find.Values)
        {
            if (!s.Any || (s.layer != 0 && s.layer != cover)) throw bad;
            if (s.layer == 0 && !s.solid) throw bad;
            if (cover > 0 && s.layer == cover && s.solid) throw bad;
            if (s.finest) continue;
            for (int i = 0; i < 4; i++)
            {
                var key = (s.layer, s.size / 2, s.ix * 2 + i % 2, s.iz * 2 + i / 2);
                if (!b.find.TryGetValue(key, out var small))
                {
                    for (int q = 0; q < 16; q++) if (s.bits[21 + (i / 2 * 4 + q / 4) * 8 + i % 2 * 4 + q % 4] != 0) throw bad;
                }
                else for (int q = 0; q < 16; q++) if (s.bits[21 + (i / 2 * 4 + q / 4) * 8 + i % 2 * 4 + q % 4] != small.bits[5 + q]) throw bad;
            }
        }
        foreach (var p in b.Places())
        {
            var seen = b.Seen(p.size, p.ix, p.iz, true);
            for (int i = 0; i < 85; i++) if (seen[i] != 0 && seen[i] != want) throw bad;
        }
    }
    // Every place that has squares, with the four parts of a square always complete.
    HashSet<(float size, int ix, int iz)> AllPlaces(Dictionary<(float, int, int), Node> groups)
    {
        void MapNodes(Node n) { groups[(n.size, n.gx, n.gz)] = n; if (n.children != null) foreach (var c in n.children) MapNodes(c); } MapNodes(root); var all = new HashSet<(float size, int ix, int iz)>(Places());
        foreach (var p in all.OrderByDescending(x => x.size).ToList())
        {
            float half = p.size / 2; var four = Enumerable.Range(0, 4).Select(q => (half, p.ix * 2 + q % 2, p.iz * 2 + q / 2)).ToArray(); if (!four.Any(all.Contains)) continue; if (!groups.ContainsKey((half, p.ix >> 1, p.iz >> 1))) throw Unknown(); foreach (var q in four) all.Add(q);
        }
        return all;
    }

    public sealed class Painted { public byte[] file; public int pictures, room, squares; public float finest; public readonly Dictionary<float, int> sizes = new Dictionary<float, int>(); }
    const float Coarse = 512; // no map describes a layer more than 8 times coarser than another one beside it

    // The paint of the project. The bottom layer is solid everywhere. Each other layer covers the map with squares of its own: big ones where
    // nothing changes, and small ones where the mask has detail, nearest to the playing field first, until the room for pictures is used up.
    public Painted CoverPainted(PaintPlan plan)
    {
        int room = Pictures(root); var groups = new Dictionary<(float, int, int), Node>(); var places = AllPlaces(groups); float top = widest / 4; for (int i = 0; i < 16; i++) if (!places.Contains((top, i % 4, i / 4))) return null;
        float small = places.Min(p => p.size); var field = places.Where(p => p.size == small).ToList(); double midX = field.Average(p => corner + (p.ix + 0.5) * small), midZ = field.Average(p => corner + (p.iz + 0.5) * small);
        bool Splits((float size, int ix, int iz) p) => places.Contains((p.size / 2, p.ix * 2, p.iz * 2)); int used = 0; var made = new Dictionary<(int, float, int, int), Square>();
        Square Make(int layer, (float size, int ix, int iz) p, bool solid) => new Square { layer = layer, ix = p.ix, iz = p.iz, x0 = corner + p.ix * p.size, z0 = corner + p.iz * p.size, size = p.size, finest = true, solid = solid, bits = Enumerable.Repeat((byte)1, 85).ToArray(), was = new byte[85] };

        var splits = new List<(int top, (float size, int ix, int iz) p, double worth)>();
        void Open(int k, IEnumerable<(float size, int ix, int iz)> fresh) // k: number of the channel, or -1 - number of the silent layer
        {
            var now = fresh.Select(p => (p, s: Make(k < 0 ? plan.silent[-1 - k] : plan.tops[k], p, false))).ToArray(); var worth = new double[now.Length];
            System.Threading.Tasks.Parallel.For(0, now.Length, i => { var s = now[i].s; s.pixels = k < 0 ? new byte[side * side] : Render(plan, k, s); worth[i] = !Splits(now[i].p) ? 0 : s.size > Coarse ? 1e9 : k < 0 ? 0 : Lost(plan, k, s); });
            for (int i = 0; i < now.Length; i++) { var s = now[i].s; made.Add((s.layer, s.size, s.ix, s.iz), s); used++; if (worth[i] < 0.25) continue; double dx = s.x0 + s.size / 2 - midX, dz = s.z0 + s.size / 2 - midZ; splits.Add((k, now[i].p, s.size > Coarse ? worth[i] : worth[i] / (1 + (dx * dx + dz * dz) / (700.0 * 700)))); }
        }
        var first = Enumerable.Range(0, 16).Select(i => (top, i % 4, i / 4)).ToArray(); for (int k = -plan.silent.Length; k < plan.tops.Length; k++) Open(k, first);
        while (splits.Count > 0 && used + 4 <= room)
        {
            int best = 0; for (int i = 1; i < splits.Count; i++) if (splits[i].worth > splits[best].worth) best = i; var (k, p, _) = splits[best]; splits.RemoveAt(best);
            made[(k < 0 ? plan.silent[-1 - k] : plan.tops[k], p.size, p.ix, p.iz)].finest = false; Open(k, Enumerable.Range(0, 4).Select(q => (p.size / 2, p.ix * 2 + q % 2, p.iz * 2 + q / 2)).ToArray());
        }
        if (splits.Any(s => s.p.size > Coarse)) return null; // too little room even for the big ones

        foreach (var n in nodes) n.squares.Clear(); foreach (var p in places) { var s = Make(plan.bottom, p, true); s.finest = !Splits(p); made.Add((s.layer, s.size, s.ix, s.iz), s); }
        foreach (var s in made.Values) groups[(s.size, s.ix >> 2, s.iz >> 2)].squares.Add(s); foreach (var n in nodes) { if (n.squares.Count == 0) throw Unknown(); n.squares.Sort((a, b) => Order(a).CompareTo(Order(b))); }
        if (nodes.Sum(n => n.squares.Count) != made.Count) return null; // a square fell into a part of the file that was empty before
        var o = new Painted { pictures = used, room = room, squares = made.Count, finest = made.Values.Where(s => plan.tops.Contains(s.layer)).Min(s => s.size) / (side - 2 * edge) }; foreach (var g in made.Values.Where(s => plan.tops.Contains(s.layer) && s.finest).GroupBy(s => s.size)) o.sizes[g.Key] = g.Count(); o.file = Write(); return o;
    }

    // The picture of a square: every pixel is the average of the ground it stands for, also those of the edge.
    byte[] Render(PaintPlan plan, int k, Square s)
    {
        float step = s.size / (side - 2 * edge); int n = Math.Max(1, Math.Min(6, (int)Math.Ceiling(step))); var px = new byte[side * side];
        for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) { float sum = 0; for (int i = 0; i < n * n; i++) sum += plan.Strength(k, s.x0 + (x - edge + (i % n + 0.5) / n) * step, s.z0 + (z - edge + (i / n + 0.5) / n) * step); px[z * side + x] = (byte)Math.Round(255 * sum / (n * n)); }
        return px;
    }

    float Pixel(byte[] px, int from, Square s, double x, double z) // as the game reads it: smooth between the pixels, 0..255
    {
        float step = s.size / (side - 2 * edge); double fx = (x - s.x0) / step + edge - 0.5, fz = (z - s.z0) / step + edge - 0.5; int i = Math.Max(0, Math.Min(side - 2, (int)Math.Floor(fx))), j = Math.Max(0, Math.Min(side - 2, (int)Math.Floor(fz))), p = from + j * side + i; float u = (float)(fx - i), v = (float)(fz - j);
        return (px[p] * (1 - u) + px[p + 1] * u) * (1 - v) + (px[p + side] * (1 - u) + px[p + side + 1] * u) * v;
    }

    // How far the picture is from the mask on average, 0..255.
    double Lost(PaintPlan plan, int k, Square s) { const int n = 128; double sum = 0; for (int i = 0; i < n * n; i++) { double x = s.x0 + (i % n + 0.5) * s.size / n, z = s.z0 + (i / n + 0.5) * s.size / n; sum += Math.Abs(Pixel(s.pixels, 0, s, x, z) - 255 * plan.Strength(k, x, z)); } return sum / (n * n); }

    // Reads the painted file again: heights untouched, one known combination everywhere, no gaps, no more pictures than there is room for, and the
    // strength of every layer is what the mask says. Returns the average difference near the playing field, 0..255.
    public static double CheckPainted(byte[] was, byte[] now, int start, PaintPlan plan, HashSet<long> known)
    {
        var bad = new Exception("The painted ground could not be written safely, so no mod was made."); var a = new GroundPaint(was, start); var b = new GroundPaint(now, start); if (!Same(was, 0, now, 0, start) || a.d.Length - a.end != b.d.Length - b.end || !Same(was, a.end, now, b.end, a.d.Length - a.end)) throw bad;
        if (Pictures(b.root) > Pictures(a.root) || a.nodes.Count != b.nodes.Count || a.blanks != b.blanks || !known.Contains(plan.Set)) throw bad; var places = new HashSet<(float, int, int)>(b.Places()); if (a.Places().Any(p => !places.Contains(p))) throw bad; float top = b.widest / 4;
        foreach (int l in new[] { plan.bottom }.Concat(plan.tops).Concat(plan.silent)) for (int i = 0; i < 16; i++) if (!b.find.ContainsKey((l, top, i % 4, i / 4))) throw bad;
        foreach (var s in b.find.Values)
        {
            if ((plan.Set >> s.layer & 1) == 0 || s.solid != (s.layer == plan.bottom) || s.bits.Any(v => v != 1) || s.finest && s.size > Coarse && places.Contains((s.size / 2, s.ix * 2, s.iz * 2))) throw bad; int parts = Enumerable.Range(0, 4).Count(q => b.find.ContainsKey((s.layer, s.size / 2, s.ix * 2 + q % 2, s.iz * 2 + q / 2))); if (parts != (s.finest ? 0 : 4)) throw bad;
            if (plan.silent.Contains(s.layer)) for (int i = 0; i < b.side * b.side; i++) if (now[s.picture + i] != 0) throw bad;
        }
        foreach (var p in b.Places()) if (b.Seen(p.size, p.ix, p.iz, true).Any(v => v != plan.Set)) throw bad;
        float small = places.Min(p => p.Item1); var field = b.find.Values.Where(s => s.layer == plan.bottom && s.size == small).ToList(); double off = 0; long count = 0;
        foreach (var f in field) for (int k = 0; k < plan.tops.Length; k++) for (int i = 0; i < 1024; i++) { double x = f.x0 + (i % 32 + 0.5) * f.size / 32, z = f.z0 + (i / 32 + 0.5) * f.size / 32; off += Math.Abs(b.Strength(plan.tops[k], x, z) - 255 * plan.Strength(k, x, z)); count++; }
        if (off / count > 6) throw bad; return off / count;
    }

    // Strength of a layer at a place, 0..255, from its finest square there.
    public float Strength(int layer, double x, double z)
    {
        Square best = null; for (float size = widest / 4; ; size /= 2) { int ix = (int)Math.Floor((x - corner) / size), iz = (int)Math.Floor((z - corner) / size); if (!find.TryGetValue((layer, size, ix, iz), out var s)) break; best = s; if (s.finest) break; }
        return best == null ? 0 : best.solid ? 255 : Pixel(d, best.picture, best, x, z);
    }
    public float Widest => widest;

    static bool Same(byte[] a, int p, byte[] b, int q, int n) { for (int i = 0; i < n; i++) if (a[p + i] != b[q + i]) return false; return true; }

    // Where the colours start.
    public int End => end;
}
