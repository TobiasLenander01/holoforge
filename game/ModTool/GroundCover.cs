// Shapes laid over the ground, all in one file per map: flat ones painted onto it (paths, craters), solid ones (tracks, shorelines)
// and water. A second file holds the same water as the game's physics sees it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FrostySdk.Managers;

sealed class GroundCover
{
    public sealed class Piece { public string name; public int box, vertices, stride, count, indices, triangles; public bool changed; } // box: lowest corner, highest corner, and the same for the square it belongs to

    public readonly string resource; public readonly byte[] d; public readonly List<Piece>[] lists = { new List<Piece>(), new List<Piece>(), new List<Piece>() }; public List<Piece> Flat => lists[0]; public List<Piece> Solid => lists[1]; public IEnumerable<Piece> Water => lists[2].Where(p => !p.name.Contains("Cable"));
    int at; int I() { at += 4; return BitConverter.ToInt32(d, at - 4); }
    string S() { int end = Array.IndexOf(d, (byte)0, at); string s = Encoding.UTF8.GetString(d, at, end - at); at = end + 1; return s; }
    public float F(int p) => BitConverter.ToSingle(d, p);
    public void Put(int p, float v) => BitConverter.GetBytes(v).CopyTo(d, p);

    public GroundCover(string resource, byte[] file)
    {
        this.resource = resource; d = file; at = 13; var bad = new Exception("The paths and water of this map are stored in a way the editor does not know.");
        foreach (var list in lists)
        {
            int n = I(); var from = new List<(int first, int start, int size)>();
            for (int i = 0; i < n; i++) { var names = Enumerable.Range(0, 5).Select(_ => S()).ToArray(); int first = I(), triangles = I(); var p = new Piece { name = names.FirstOrDefault(s => s != "") ?? "", triangles = triangles, box = at }; at += 52; from.Add((first, I(), I())); at += 3; list.Add(p); }
            if (n == 0) continue; int bytes = I(), indexBytes = I(), vertices = at, indices = at + bytes; at = indices + indexBytes; if (at > d.Length) throw bad;
            for (int i = 0; i < n; i++)
            {
                var p = list[i]; p.vertices = vertices + from[i].start; p.indices = indices + 4 * from[i].first; if (p.triangles == 0) continue; int top = 0; for (int k = 0; k < p.triangles * 3; k++) top = Math.Max(top, BitConverter.ToInt32(d, p.indices + 4 * k));
                p.count = top + 1; p.stride = from[i].size / p.count; if (p.stride * p.count != from[i].size || p.stride < 12 || p.stride > 80 || from[i].start + from[i].size > bytes) throw bad; int z = list == Flat ? 4 : 8; // the flat ones have no height of their own
                for (int k = 0; k < p.count; k++) { int v = p.vertices + k * p.stride; if (F(v) < F(p.box) - 0.1f || F(v) > F(p.box + 12) + 0.1f || F(v + z) < F(p.box + 8) - 0.1f || F(v + z) > F(p.box + 20) + 0.1f) throw bad; }
            }
        }
        if (at != d.Length) throw bad;
    }

    // Water and ground can both change this file in one go, so they share it while a mod is made.
    static ExportContext owner; static GroundCover open;
    public static GroundCover Open(ExportContext c)
    {
        if (owner == c) return open; owner = c; string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1).ToLower(); return open = Load(home);
    }
    public static GroundCover Load(string home) { var res = Game.Am.EnumerateRes((uint)ResourceType.TerrainDecals).FirstOrDefault(r => r.Name.ToLower().StartsWith(home)); return res == null ? null : new GroundCover(res.Name, (byte[])Game.ReadAll(Game.Am.GetRes(res)).Clone()); }

    void Heights(Piece p, float low, float high) { Put(p.box + 4, low); Put(p.box + 16, high); Put(p.box + 28, low); Put(p.box + 40, high); }

    // Moves the solid shapes with the ground below them, and makes room around the flat ones so they are not skipped while in view.
    public bool Follow(GroundChange change)
    {
        bool any = false;
        foreach (var p in Flat.Concat(Solid).Where(p => p.triangles > 0))
        {
            if (F(p.box) > change.x1 || F(p.box + 12) < change.x0 || F(p.box + 8) > change.z1 || F(p.box + 20) < change.z0) continue;
            if (Solid.Contains(p))
            {
                float low = float.MaxValue, high = float.MinValue; bool moved = false; for (int k = 0; k < p.count; k++) { int v = p.vertices + k * p.stride; double by = change.At(F(v), F(v + 8)); if (by != 0) { Put(v + 4, (float)(F(v + 4) + by)); moved = true; } low = Math.Min(low, F(v + 4)); high = Math.Max(high, F(v + 4)); }
                if (moved) { Heights(p, low, high); any = true; }
            }
            else
            {
                double down = 0, up = 0; for (int z = (int)Math.Floor(F(p.box + 8)); z <= F(p.box + 20) + 1; z++) for (int x = (int)Math.Floor(F(p.box)); x <= F(p.box + 12) + 1; x++) { double by = change.At(x, (double)z); down = Math.Min(down, by); up = Math.Max(up, by); }
                if (down < 0 || up > 0) { Heights(p, (float)(F(p.box + 4) + down), (float)(F(p.box + 16) + up)); any = true; }
            }
        }
        return any;
    }

    public void MoveWater(float by, Func<Piece, bool> which = null) { foreach (var p in Water.Where(p => p.triangles > 0 && (which == null || which(p)))) { for (int k = 0; k < p.count; k++) { int v = p.vertices + k * p.stride + 4; Put(v, F(v) + by); } Heights(p, F(p.box + 4) + by, F(p.box + 16) + by); } }

    // Hides old tracks, paths and blast streaks below the ground on bare planets.
    public bool HideOld()
    {
        bool any = false;
        foreach (var p in Flat.Concat(Solid).Where(p => p.triangles > 0))
        {
            if (Solid.Contains(p)) for (int k = 0; k < p.count; k++) Put(p.vertices + k * p.stride + 4, -1000f);
            Heights(p, -1000f, -999f); any = true;
        }
        return any;
    }
}

// The physics of the water: a compressed mesh, stored twice (once for 32-bit and once for 64-bit programs).
// Its heights are all relative to a few stored corner points, so moving those moves the water exactly.
static class WaterPhysics
{
    public static List<int> Heights(byte[] d) // where those corner heights are in the file
    {
        var bad = new Exception("The water of this map is stored in a way the editor does not know."); int I(int p) => BitConverter.ToInt32(d, p); float F(int p) => BitConverter.ToSingle(d, p); var found = new List<int>(); var packs = new List<int>();
        for (int p = 0; p + 64 < d.Length; p += 4) if (BitConverter.ToUInt32(d, p) == 0x57e0e057) packs.Add(p); if (packs.Count == 0) throw bad;
        var data = packs.Select(p => { for (int q = p; q < p + 512; q++) if (Encoding.ASCII.GetString(d, q, 8) == "__data__") return q + 20; throw bad; }).ToList(); int last = packs.Count - 1, table = packs[last] + I(data[last]) + I(data[last] + 16);
        for (int i = 0; i < packs.Count; i++) if (I(table + 4 * i) != I(data[i] + 4)) throw bad; int at = table + 4 * packs.Count;
        for (int i = 0; i < packs.Count; i++)
        {
            int start = packs[i] + I(data[i]), word = d[packs[i] + 16], list = word == 4 ? 44 : 48, before = found.Count; var links = new Dictionary<int, int>(); if (word != 4 && word != 8) throw bad;
            for (int q = 0; q + 8 <= I(data[i] + 8); q += 8) if (I(at + q) != -1) links[start + I(at + q)] = start + I(at + q + 4); at += I(data[i] + 4);
            foreach (int box in links.Keys.Select(p => p + 16).Where(p => links.ContainsKey(p + list) && links.ContainsKey(p + list + 8 + word)).ToList())
            {
                int first = links[box + list], n = I(box + list + word); if (n < 1 || n > 5000 || first + 96 * n > d.Length) continue; bool fits = true; // the parts together have to fill the box of the whole
                for (int k = 0; k < 3 && fits; k++) { float low = float.MaxValue, high = float.MinValue; for (int s = first; s < first + 96 * n; s += 96) { low = Math.Min(low, F(s + 16 + 4 * k)); high = Math.Max(high, F(s + 32 + 4 * k)); } fits = low == F(box + 4 * k) && high == F(box + 16 + 4 * k); }
                if (!fits) continue; if (found.Count > before) throw bad; for (int s = first; s < first + 96 * n; s += 96) found.AddRange(new[] { s + 20, s + 36, s + 52 }); found.AddRange(new[] { box + 4, box + 20 });
            }
            if (found.Count == before) throw bad;
        }
        return found;
    }
}
