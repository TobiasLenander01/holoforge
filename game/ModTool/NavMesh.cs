// Where computer players can walk and drive: flat pieces ("areas") that touch each other at their edges, and a search tree over them.
// The file is read in place and only heights are changed, so it keeps its size and everything this code does not know stays as it was.
// One file can hold several maps for different kinds of units. Numbers are stored with the highest byte first.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

sealed class NavMesh
{
    // at: position in the file. corners: how many; the first is at + 72, then one every 32 bytes. Corner i and the next one make side i, which can lead to another area.
    public sealed class Area { public int at, corners; public float low, high; }
    public sealed class Graph { public int at, tree; public double cost; public readonly List<Area> areas = new List<Area>(); public readonly Dictionary<int, Area> byPlace = new Dictionary<int, Area>(); } // byPlace: how links and the tree name an area

    public readonly byte[] d; public readonly List<Graph> graphs = new List<Graph>(); readonly List<(int start, int end)> parts = new List<(int, int)>();
    const int Link = 0, X = 8, Y = 12, Z = 16, Cost = 24; const float Room = 0.0002f; // the tree keeps this much room around the areas

    static Exception Unknown() => new Exception("The routes of computer players on this map are stored in a way the editor does not know.");
    public uint U(int p) => (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
    [StructLayout(LayoutKind.Explicit)] struct Bits { [FieldOffset(0)] public uint u; [FieldOffset(0)] public float f; }
    public float F(int p) => new Bits { u = U(p) }.f;
    void Put(int p, uint v) { d[p] = (byte)(v >> 24); d[p + 1] = (byte)(v >> 16); d[p + 2] = (byte)(v >> 8); d[p + 3] = (byte)v; }
    void Put(int p, float v) => Put(p, new Bits { f = v }.u);
    public int Corner(Area a, int i) => a.at + 72 + 32 * (i % a.corners);

    public NavMesh(byte[] file)
    {
        d = file; if (d.Length == 0 || d.Length % 4 != 0) throw Unknown();
        for (int start = 0; start < d.Length;)
        {
            if (start + 48 > d.Length || U(start) != 0xffffffff || U(start + 4) != 2) throw Unknown(); long end = start + 24L + U(start + 8); if (end > d.Length || U(start + 24 + 4) + 36 != end - start || U(start + 24 + 8) != 1) throw Unknown();
            if (Sum(start, (int)end) != U(start + 12) || U(start + 36) != 0xffffffff || U(start + 40) != 43) throw Unknown(); int at = start + 48;
            for (uint n = U(start + 44); n > 0; n--) at = Read(at, (int)end); if (at != end) throw Unknown(); parts.Add((start, (int)end)); start = (int)end;
        }
    }

    uint Sum(int start, int end) { uint sum = 0; for (int p = start + 24; p < end; p += 4) sum += U(p); return sum; }

    int Read(int at, int end)
    {
        if (at + 336 > end || U(at) != 43 || U(at + 16) != 0 || U(at + 20) != 0 || U(at + 28) != 0 || U(at + 80) != 1) throw Unknown(); // no extra links, and Y is up
        var g = new Graph { at = at, cost = 1000.0 / F(at + 36) }; long areas = at + 336L + U(at + 8), stop = areas + U(at + 12); if (stop > end || U(at + 32) != stop - at) throw Unknown();
        int p = at + 336; while (p < areas) { if (p + 72 > areas) throw Unknown(); var a = new Area { at = p, corners = (int)(U(p + 56) & 127) }; p += 72 + 32 * a.corners; if (a.corners < 3 || p > areas) throw Unknown(); Heights(a); g.areas.Add(a); g.byPlace[a.at - at] = a; }
        g.tree = p; if (g.areas.Count > 0 && (p + 28 > stop || U(p + 24) + 28 != stop - p)) throw Unknown();
        foreach (var a in g.areas) for (int i = 0; i < a.corners; i++) if (Neighbour(g, a, i, out bool broken) == null && broken) throw Unknown();
        if (g.areas.Count > 0) { int seen = 0; if (Walk(p + 28, (int)stop, _ => seen++) != stop || seen != g.areas.Count) throw Unknown(); } graphs.Add(g); return (int)stop;

        int Walk(int q, int last, Action<Area> leaf)
        {
            if (q + 4 > last) throw Unknown(); uint v = U(q); if (v >> 31 == 1) { leaf(g.byPlace.TryGetValue((int)(v & 0x7fffffff), out var a) ? a : throw Unknown()); return q + 4; }
            if ((v >> 28) > 2 || Walk(q + 12, last, leaf) != q + (int)(v & 0xfffffff)) throw Unknown(); return Walk(q + (int)(v & 0xfffffff), last, leaf);
        }
    }

    public Area Neighbour(Graph g, Area a, int side, out bool broken) { int p = Corner(a, side); Area to = null; ulong link = (ulong)U(p + Link) << 32 | U(p + Link + 4); broken = link != 0 && (link > int.MaxValue || !g.byPlace.TryGetValue((int)link, out to)); return to; }
    void Heights(Area a) { a.low = float.MaxValue; a.high = float.MinValue; for (int i = 0; i < a.corners; i++) { float y = F(Corner(a, i) + Y); a.low = Math.Min(a.low, y); a.high = Math.Max(a.high, y); } }

    // Moves every corner up by what "up" gives for its place (null: it stands on nothing known), and then everything that was worked out from the corners. Returns how many areas changed.
    public int Follow(Func<double, double, double, double?> up)
    {
        int count = 0;
        foreach (var g in graphs)
        {
            var rise = Rises(g, up); if (rise.Values.All(v => v == 0)) continue; var before = g.areas.ToDictionary(a => a, a => (a.low, a.high)); var changed = new HashSet<Area>();
            foreach (var a in g.areas)
            {
                var was = Enumerable.Range(0, a.corners).Select(i => Point(Corner(a, i) + X)).ToArray(); bool any = false;
                for (int i = 0; i < a.corners; i++) { int p = Corner(a, i) + Y; float y = F(p), to = (float)(y + rise[was[i]]); if (to != y) { Put(p, to); any = true; } }
                if (!any) continue; changed.Add(a); Heights(a); Middle(a, was);
            }
            if (changed.Count == 0) continue; count += changed.Count;
            foreach (var a in g.areas) for (int i = 0; i < a.corners; i++) { var to = Neighbour(g, a, i, out _); if (to != null && (changed.Contains(a) || changed.Contains(to))) Put(Corner(a, i) + Cost, (uint)Math.Floor(Far(Point(a.at + 32), Point(to.at + 32)) * g.cost) + 1); }
            var (all, now) = Tree(g, g.tree + 28, before); if (all.low != now.low) { Put(g.at + 60, now.low); Put(g.tree + 4, now.low - Room); } if (all.high != now.high) { Put(g.at + 72, now.high); Put(g.tree + 16, now.high + Room); }
        }
        if (count > 0) foreach (var (start, end) in parts) Put(start + 12, Sum(start, end)); return count;
    }

    // Areas that meet share a corner, so each place gets one answer. A place nothing is known about goes along with the places around it, step by step from the known ones.
    // A group of areas without any known place (a ship in the sky) stays where it is.
    Dictionary<(double, double, double), double> Rises(Graph g, Func<double, double, double, double?> up)
    {
        var known = new Dictionary<(double, double, double), double>(); var open = new HashSet<(double, double, double)>(); var left = new List<(double, double, double)[]>();
        foreach (var a in g.areas)
        {
            bool all = true; var c = new (double, double, double)[a.corners]; for (int i = 0; i < a.corners; i++) { var p = c[i] = Point(Corner(a, i) + X); if (known.ContainsKey(p)) continue; if (open.Contains(p)) { all = false; continue; } var v = up(p.Item1, p.Item2, p.Item3); if (v == null) { open.Add(p); all = false; } else known[p] = v.Value; }
            if (!all) left.Add(c);
        }
        while (left.Count > 0)
        {
            var found = new Dictionary<(double, double, double), (double sum, int n)>(); foreach (var c in left) { var have = c.Where(known.ContainsKey).ToList(); if (have.Count == 0) continue; double mean = have.Average(p => known[p]); foreach (var p in c) if (!known.ContainsKey(p)) { found.TryGetValue(p, out var f); found[p] = (f.sum + mean, f.n + 1); } }
            if (found.Count == 0) break; foreach (var f in found) known[f.Key] = f.Value.sum / f.Value.n; left.RemoveAll(c => c.All(known.ContainsKey));
        }
        foreach (var c in left) foreach (var p in c) known[p] = 0; return known;
    }

    // The search tree splits the areas in two again and again: how far the first half reaches up, and the second half down. The halves may overlap.
    ((float low, float high) was, (float low, float high) now) Tree(Graph g, int p, Dictionary<Area, (float low, float high)> before)
    {
        uint v = U(p); if (v >> 31 == 1) { var leaf = g.byPlace[(int)(v & 0x7fffffff)]; return (before[leaf], (leaf.low, leaf.high)); }
        var a = Tree(g, p + 12, before); var b = Tree(g, p + (int)(v & 0xfffffff), before);
        if ((v >> 28) == 1) { if (a.was.high != a.now.high) Put(p + 4, a.now.high + Room); if (b.was.low != b.now.low) Put(p + 8, b.now.low - Room); }
        return ((Math.Min(a.was.low, b.was.low), Math.Max(a.was.high, b.was.high)), (Math.Min(a.now.low, b.now.low), Math.Max(a.now.high, b.now.high)));
    }

    (double x, double y, double z) Point(int p) => (F(p), F(p + 4), F(p + 8));
    static double Far((double x, double y, double z) a, (double x, double y, double z) b) => Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y) + (a.z - b.z) * (a.z - b.z));
    static (double x, double y, double z) Cross((double x, double y, double z) o, (double x, double y, double z) a, (double x, double y, double z) b) { double ax = a.x - o.x, ay = a.y - o.y, az = a.z - o.z, bx = b.x - o.x, by = b.y - o.y, bz = b.z - o.z; return (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx); }

    // The centre of gravity of an area.
    static (double x, double y, double z) Centre((double x, double y, double z)[] c)
    {
        double x = 0, y = 0, z = 0, all = 0; for (int i = 1; i + 1 < c.Length; i++) { double size = Far(Cross(c[0], c[i], c[i + 1]), (0, 0, 0)); all += size; x += size * (c[0].x + c[i].x + c[i + 1].x) / 3; y += size * (c[0].y + c[i].y + c[i + 1].y) / 3; z += size * (c[0].z + c[i].z + c[i + 1].z) / 3; }
        return all > 0 ? (x / all, y / all, z / all) : (c.Average(p => p.x), c.Average(p => p.y), c.Average(p => p.z));
    }

    // Centre, reach, and the corner that shows best how the area is tilted: the one farthest from its first side.
    void Middle(Area a, (double x, double y, double z)[] was)
    {
        var now = Enumerable.Range(0, a.corners).Select(i => Point(Corner(a, i) + X)).ToArray(); var from = Centre(was); var to = Centre(now); int p = a.at + 32; // moved by the difference, so the game's own rounding stays
        Put(p, (float)(F(p) + to.x - from.x)); Put(p + 4, (float)(F(p + 4) + to.y - from.y)); Put(p + 8, (float)(F(p + 8) + to.z - from.z)); var c = Point(p); Put(p + 12, (float)now.Max(q => Far(q, c)));
        double side = Far(now[0], now[1]); if (side == 0) return; double Off(int i) => Far(Cross(now[0], now[1], now[i]), (0, 0, 0)) / side; int best = (int)(U(a.at + 60) >> 24 & 127); if (best >= a.corners) return;
        for (int i = 2; i < a.corners; i++) if (Off(i) > Off(best) + 0.001) best = i; Put(a.at + 60, U(a.at + 60) & 0x80ffffff | (uint)best << 24);
    }

    // Reads the result again: the same areas and links as before, every box around what it holds, and no change where none belongs.
    public static void Check(NavMesh a, NavMesh b)
    {
        var bad = new Exception("The routes of computer players could not be changed safely, so no mod was made."); if (a.d.Length != b.d.Length || a.graphs.Count != b.graphs.Count) throw bad; var may = new HashSet<int>(); foreach (var (start, _) in a.parts) may.Add(start + 12);
        for (int n = 0; n < a.graphs.Count; n++)
        {
            Graph g = a.graphs[n], h = b.graphs[n]; if (g.areas.Count != h.areas.Count) throw bad; if (g.areas.Count == 0) continue; foreach (int p in new[] { g.at + 60, g.at + 72, g.tree + 4, g.tree + 16 }) may.Add(p);
            foreach (var x in h.areas)
            {
                foreach (int p in new[] { x.at + 32, x.at + 36, x.at + 40, x.at + 44, x.at + 60 }) may.Add(p); if (((a.U(x.at + 60) ^ b.U(x.at + 60)) & 0x80ffffff) != 0) throw bad; var c = b.Point(x.at + 32); float reach = b.F(x.at + 44); if (float.IsNaN(reach) || float.IsInfinity(reach)) throw bad;
                for (int i = 0; i < x.corners; i++)
                {
                    int p = b.Corner(x, i), q = b.Corner(x, i + 1); may.Add(p + Y); may.Add(p + Cost); if (Far(b.Point(p + X), c) > reach + 0.01) throw bad; var to = b.Neighbour(h, x, i, out bool broken); if (broken) throw bad; if (to == null) continue; bool met = false;
                    for (int k = 0; k < to.corners && !met; k++) met = b.Neighbour(h, to, k, out _) == x && Same(b.Corner(to, k), q) && Same(b.Corner(to, k + 1), p); if (!met && Met(a, g, x, i)) throw bad;
                }
            }
            Inside(h.tree + 28, b.F(h.tree + 4), b.F(h.tree + 16));
            void Inside(int p, float low, float high)
            {
                uint v = b.U(p); if (v >> 31 == 1) { var x = h.byPlace[(int)(v & 0x7fffffff)]; if (x.low < low || x.high > high) throw bad; return; }
                bool up = (v >> 28) == 1; if (up) { may.Add(p + 4); may.Add(p + 8); } Inside(p + 12, low, up ? Math.Min(high, b.F(p + 4)) : high); Inside(p + (int)(v & 0xfffffff), up ? Math.Max(low, b.F(p + 8)) : low, high);
            }
        }
        for (int p = 0; p < a.d.Length; p += 4) if (a.U(p) != b.U(p) && !may.Contains(p)) throw bad;
        bool Same(int p, int q) => b.U(p + X) == b.U(q + X) && b.U(p + Y) == b.U(q + Y) && b.U(p + Z) == b.U(q + Z);
        bool Met(NavMesh m, Graph g, Area x, int i) { var to = m.Neighbour(g, g.byPlace[x.at - g.at], i, out _); for (int k = 0; k < to.corners; k++) if (m.Neighbour(g, to, k, out _)?.at == x.at && m.F(m.Corner(to, k) + Y) == m.F(m.Corner(x, i + 1) + Y) && m.F(m.Corner(to, k + 1) + Y) == m.F(m.Corner(x, i) + Y)) return true; return false; }
    }
}
