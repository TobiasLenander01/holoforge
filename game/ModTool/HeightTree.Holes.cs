// Holes in the ground were made for the caves and cellars of a map. Empty land has none, so nobody falls through it.
using System;
using System.Collections.Generic;
using System.Linq;

sealed partial class HeightTree
{
    // Closes every hole with ground that runs smoothly from edge to edge. Returns how many samples that took.
    public int Close()
    {
        Learn(); var closed = new List<(float x, float z, int v)>(); var coarse = new Dictionary<(int, int), float>(); float coarseStep = 0;
        foreach (var level in nodes.Where(n => n.data >= 0).GroupBy(n => n.level).OrderBy(g => g.Key))
        {
            // Squares next to each other share samples, so all squares of one size are done together.
            float step = Step(level.First()); (int, int) Key(Node n, int x, int z) => ((int)Math.Round(n.x0 / step) + x - edge, (int)Math.Round(n.z0 / step) + z - edge);
            var holes = new Dictionary<(int, int), int>(); foreach (var n in level) for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) if (Sample(n, x, z) == 0 && !holes.ContainsKey(Key(n, x, z))) holes[Key(n, x, z)] = holes.Count;
            var now = new Dictionary<(int, int), float>(); if (holes.Count == 0) { coarse = now; coarseStep = step; continue; }
            var rim = new Dictionary<(int, int), float>(); foreach (var n in level) for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) { int v = Sample(n, x, z); if (v == 0) continue; var (i, j) = Key(n, x, z); if (holes.ContainsKey((i - 1, j)) || holes.ContainsKey((i + 1, j)) || holes.ContainsKey((i, j - 1)) || holes.ContainsKey((i, j + 1))) rim[(i, j)] = v; }
            if (rim.Count == 0) { if (level.Any(n => Range(d, n, 0, 0, side - 1, side - 1).Item2 > 0) || coarse.Count == 0) throw Unknown(); }
            var keys = holes.Keys.ToArray(); var h = new float[keys.Length]; var near = new int[keys.Length * 4]; var fixedRim = new float[keys.Length * 4]; float middle = rim.Count > 0 ? rim.Values.Average() : coarse.Values.Average();
            for (int q = 0; q < keys.Length; q++)
            {
                var (i, j) = keys[q]; h[q] = coarseStep > 0 && coarse.TryGetValue(((int)Math.Round(i * step / coarseStep), (int)Math.Round(j * step / coarseStep)), out float c) ? c : middle;
                for (int s = 0; s < 4; s++) { var k = (i + (s == 0 ? -1 : s == 1 ? 1 : 0), j + (s == 2 ? -1 : s == 3 ? 1 : 0)); near[q * 4 + s] = holes.TryGetValue(k, out int at) ? at : rim.TryGetValue(k, out fixedRim[q * 4 + s]) ? -1 : -2; }
            }
            // Every sample becomes the average of its neighbours, again and again, until nothing moves any more.
            for (int round = 0; round < 6000; round++)
            {
                float most = 0; for (int q = 0; q < h.Length; q++) { float sum = 0; int count = 0; for (int s = q * 4; s < q * 4 + 4; s++) if (near[s] != -2) { sum += near[s] < 0 ? fixedRim[s] : h[near[s]]; count++; } if (count == 0) continue; float by = (sum / count - h[q]) * 1.9f; h[q] += by; most = Math.Max(most, Math.Abs(by)); }
                if (most < 0.3f) break;
            }
            foreach (var n in level)
            {
                var touched = new int[side * side]; bool any = false; for (int z = 0; z < side; z++) for (int x = 0; x < side; x++) if (holes.TryGetValue(Key(n, x, z), out int q)) { int v = (int)Math.Max(1, Math.Min(65535, Math.Round(h[q]))); Put(n.data + 2 * (z * side + x), v); touched[z * side + x] = 1; any = true; } if (any) { Detail(n, touched); d[n.box + 27] = 0; } // that byte tells the game to look for holes in this square: set for every square of the game that has some, and for no other
            }
            for (int q = 0; q < keys.Length; q++) { now[keys[q]] = h[q]; closed.Add((keys[q].Item1 * step, keys[q].Item2 * step, (int)Math.Max(1, Math.Min(65535, Math.Round(h[q]))))); }
            coarse = now; coarseStep = step;
        }
        if (closed.Count > 0) Widen(root, closed); return closed.Count;
    }

    // Changes of the ground are kept per metre, and the finest squares have two samples per metre. Puts those in between on a straight line,
    // so that no trace of an old cliff stays in new land. Returns the biggest step this took, in metres.
    public float Even()
    {
        int most = 0; foreach (var n in nodes.Where(n => n.data >= 0 && Step(n) < 0.99f))
        {
            float step = Step(n); int per = (int)Math.Round(1 / step), ox = (int)Math.Round(n.x0 / step) - edge, oz = (int)Math.Round(n.z0 / step) - edge; if (Math.Abs(per * step - 1) > 0.001f) throw Unknown(); int Down(int v) => v - (v % per + per) % per;
            var was = Keep(n.data, 2 * side * side); var moved = new int[side * side];
            // A whole metre just outside this square belongs to the square next to it.
            int Whole(int i, int j) { int x = i - ox, z = j - oz; if (x >= 0 && z >= 0 && x < side && z < side) return BitConverter.ToUInt16(was, 2 * (z * side + x)); var o = Finest(i * step, j * step); if (o == null || Math.Abs(Step(o) - step) > 0.001f) return 0; return Sample(o, (int)Math.Round((i * step - o.x0) / step) + edge, (int)Math.Round((j * step - o.z0) / step) + edge); }
            for (int z = 0; z < side; z++) for (int x = 0; x < side; x++)
            {
                int i = ox + x, j = oz + z, a = Down(i), b = Down(j); if (a == i && b == j) continue; float u = (i - a) / (float)per, v = (j - b) / (float)per; int p = Whole(a, b), q = u > 0 ? Whole(a + per, b) : p, r = v > 0 ? Whole(a, b + per) : p, s = u > 0 && v > 0 ? Whole(a + per, b + per) : u > 0 ? q : r; if (p == 0 || q == 0 || r == 0 || s == 0) continue;
                int at = z * side + x, old = BitConverter.ToUInt16(was, 2 * at), now = (int)Math.Round((p * (1 - u) + q * u) * (1 - v) + (r * (1 - u) + s * u) * v); if (now == old) continue; Put(n.data + 2 * at, now); moved[at] = now - old; most = Math.Max(most, Math.Abs(now - old));
            }
            Occluders(n, moved);
        }
        return most / 65535f * tall;
    }

    // Every low/high value and box that covers a closed hole has to cover the new ground as well.
    void Widen(Node n, List<(float x, float z, int v)> all)
    {
        if (n.x1 > n.x0) all = all.Where(p => p.x >= n.x0 && p.x <= n.x1 && p.z >= n.z0 && p.z <= n.z1).ToList(); if (all.Count == 0) return; float unit = tall / 65535;
        if (n.pairs >= 0)
        {
            for (int k = 0; k < pairDepth; k++)
            {
                int cells = 1 << k; float size = (n.x1 - n.x0) / cells; foreach (var (px, pz, v) in all)
                {
                    float fx = (px - n.x0) / size, fz = (pz - n.z0) / size; for (int z = Math.Max(0, (int)Math.Ceiling(fz) - 1); z <= Math.Min(cells - 1, (int)fz); z++) for (int x = Math.Max(0, (int)Math.Ceiling(fx) - 1); x <= Math.Min(cells - 1, (int)fx); x++)
                    { int p = n.pairs + PairLevel(k) + 4 * (z * cells + x), lo = Get(p), hi = Get(p + 2); bool none = lo == 0 && hi == 0 || lo > hi; if (none || v < lo) Put(p, v); if (none || v > hi) Put(p + 2, v); }
                }
            }
            float y0 = BitConverter.ToSingle(d, n.box + 4), y1 = BitConverter.ToSingle(d, n.box + 16), low = all.Min(p => p.v) * unit, high = all.Max(p => p.v) * unit; bool empty = y0 >= y1; if (empty || low < y0) BitConverter.GetBytes(low).CopyTo(d, n.box + 4); if (empty || high > y1) BitConverter.GetBytes(high).CopyTo(d, n.box + 16);
        }
        foreach (var k in n.children) Widen(k, all);
    }
}
