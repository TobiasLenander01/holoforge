// One colour picture lies over the whole ground of a map, in squares of several sizes: the bands of its rocks, dry rivers, fields.
// New land gets the soft average of the usual colours there instead, without the lakes and scars of the old land. Every square keeps its size and place in the file, only colours change.
using System;
using System.Collections.Generic;
using System.Linq;

sealed class GroundColour
{
    sealed class Picture { public float x0, z0, size; public int at; }

    readonly byte[] d; readonly int side, edge, end, block; readonly List<Picture> pictures = new List<Picture>(); int at, nodes; // block: bytes for 4 x 4 pixels. Most maps keep 8 bytes of transparency before the 8 of the colours, some only the colours
    static Exception Unknown() => new Exception("The colours of this ground are stored in a way the editor does not know.");
    int I(int p) => BitConverter.ToInt32(d, p); float F(int p) => BitConverter.ToSingle(d, p); float Step(Picture p) => p.size / (side - 2 * edge);

    // start: where the paint of the ground ends. The bytes are changed in place.
    public GroundColour(byte[] file, int start)
    {
        d = file; if (start + 80 > d.Length || d[start] != 2) throw Unknown(); end = start + 5 + I(start + 1); side = I(start + 5); edge = I(start + 9); if (end > d.Length || side < 16 || side > 4096 || side % 4 != 0 || edge < 0 || edge > 16) throw Unknown();
        int box = Enumerable.Range(start + 17, 40).Where(p => F(p) < -100 && F(p + 4) == F(p) && F(p + 8) == -F(p) && F(p + 12) == -F(p)).DefaultIfEmpty(-1).First(); if (box < 0) throw Unknown(); foreach (int size in new[] { 16, 8 })
        {
            block = size; at = box + 32; nodes = 0; pictures.Clear(); bool fits; try { Read(F(box), F(box + 4), F(box + 8) - F(box)); fits = at == end && nodes == I(box + 24) && pictures.Count == I(box + 28); } catch (Exception) when (size == 16) { fits = false; }
            if (fits) return;
        }
        throw Unknown();
    }

    void Read(float x, float z, float size)
    {
        nodes++; if (at + 4 > end || d[at] > 1 || d[at + 1] > 1) throw Unknown(); bool has = d[at + 1] == 1; at += 3; if (has) { pictures.Add(new Picture { x0 = x, z0 = z, size = size, at = at }); at += side / 4 * (side / 4) * block; if (at >= end) throw Unknown(); }
        if (d[at] > 1) throw Unknown(); if (d[at++] == 0) return; float h = size / 2; Read(x, z, h); Read(x + h, z, h); Read(x + h, z + h, h); Read(x, z + h, h); // going round
    }

    // The two colours of a block, and those in between.
    void Palette(byte[] d, int p, float[] to)
    {
        for (int k = 0; k < 2; k++) { int v = BitConverter.ToUInt16(d, p + 2 * k); to[k * 3] = (v >> 11) * 255f / 31; to[k * 3 + 1] = (v >> 5 & 63) * 255f / 63; to[k * 3 + 2] = (v & 31) * 255f / 31; }
        for (int c = 0; c < 3; c++) { to[6 + c] = (2 * to[c] + to[3 + c]) / 3; to[9 + c] = (to[c] + 2 * to[3 + c]) / 3; }
        if (block == 8 && BitConverter.ToUInt16(d, p) <= BitConverter.ToUInt16(d, p + 2)) for (int c = 0; c < 3; c++) { to[6 + c] = (to[c] + to[3 + c]) / 2; to[9 + c] = 0; } // without transparency, the order of the two says how to mix them
    }

    float AlphaAt(int blockAt, int pixelIndex)
    {
        int a0 = d[blockAt], a1 = d[blockAt + 1];
        ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)d[blockAt + 2 + i] << (8 * i);
        int k = (int)((bits >> (3 * pixelIndex)) & 7);
        if (k == 0) return a0;
        if (k == 1) return a1;
        if (a0 > a1) return ((8 - k) * a0 + (k - 1) * a1) / 7f;
        return k == 6 ? 0f : k == 7 ? 255f : ((6 - k) * a0 + (k - 1) * a1) / 5f;
    }

    void StoreAlphaConst(int blockAt, byte alpha)
    {
        d[blockAt] = alpha; d[blockAt + 1] = alpha;
        for (int i = 2; i < 8; i++) d[blockAt + i] = 0;
    }

    void StoreAlpha(int blockAt, float[] alphas)
    {
        float min = 255f, max = 0f;
        for (int i = 0; i < 16; i++) { float v = Math.Max(0f, Math.Min(255f, alphas[i])); min = Math.Min(min, v); max = Math.Max(max, v); }
        byte lo = (byte)Math.Round(min), hi = (byte)Math.Round(max);
        if (hi == lo) { StoreAlphaConst(blockAt, hi); return; }
        d[blockAt] = hi; d[blockAt + 1] = lo;
        float[] ramp = new float[8]; ramp[0] = hi; ramp[1] = lo;
        for (int k = 1; k <= 6; k++) ramp[k + 1] = ((7 - k) * hi + k * lo) / 7f;
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            float v = Math.Max(0f, Math.Min(255f, alphas[i]));
            int best = 0; float bestErr = float.MaxValue;
            for (int k = 0; k < 8; k++) { float err = Math.Abs(v - ramp[k]); if (err < bestErr) { bestErr = err; best = k; } }
            bits |= (ulong)best << (3 * i);
        }
        for (int i = 0; i < 6; i++) d[blockAt + 2 + i] = (byte)(bits >> (8 * i));
    }

    static readonly int[] uneven = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }; // spreads what is left over, so soft colours show no steps
    void Store(int q, float[] pixels, float[] palette)
    {
        int first = 0, second = 0; for (int k = 0; k < 3; k++) { int most = k == 1 ? 63 : 31, shift = k == 0 ? 11 : k == 1 ? 5 : 0; float low = 255, high = 0; for (int i = 0; i < 16; i++) { low = Math.Min(low, pixels[i * 3 + k]); high = Math.Max(high, pixels[i * 3 + k]); } first |= Math.Min(most, (int)Math.Ceiling(high / 255 * most - 1e-3)) << shift; second |= Math.Max(0, (int)Math.Floor(low / 255 * most + 1e-3)) << shift; }
        d[q] = (byte)first; d[q + 1] = (byte)(first >> 8); d[q + 2] = (byte)second; d[q + 3] = (byte)(second >> 8); Palette(d, q, palette); float dx = palette[0] - palette[3], dy = palette[1] - palette[4], dz = palette[2] - palette[5], len = dx * dx + dy * dy + dz * dz;
        for (int z = 0; z < 4; z++) { int bits = 0; for (int x = 0; x < 4; x++) { int i = z * 4 + x; float t = len == 0 ? 0 : ((pixels[i * 3] - palette[3]) * dx + (pixels[i * 3 + 1] - palette[4]) * dy + (pixels[i * 3 + 2] - palette[5]) * dz) / len; int n = Math.Max(0, Math.Min(3, (int)Math.Floor(t * 3 + (uneven[i] + 0.5f) / 16))); bits |= (n == 3 ? 0 : n == 2 ? 2 : n == 1 ? 3 : 1) << 2 * x; } d[q + 4 + z] = (byte)bits; }
    }

    // The colour the plan wants at a place: that of the bottom, and over it those of the other layers as strong as they are painted.
    static void Wanted(PaintPlan plan, double x, double z, float[] to)
    {
        float tone = 0.9f + 0.2f * (GroundPaint.Patches(x, z, 1) - 0.3f) / 0.7f; for (int c = 0; c < 3; c++) to[c] = plan.colours[0][c] * tone;
        foreach (int k in Enumerable.Range(0, plan.tops.Length).OrderBy(i => plan.tops[i])) { float s = plan.Strength(k, x, z); if (s > 0) for (int c = 0; c < 3; c++) to[c] += (plan.colours[k + 1][c] - to[c]) * s; }
    }

    // Colours for ground that is painted by the project, over the whole map.
    public void Paint(PaintPlan plan)
    {
        System.Threading.Tasks.Parallel.ForEach(pictures, p =>
        {
            float step = Step(p); int n = Math.Max(1, Math.Min(4, (int)Math.Ceiling(step / 4))); var pixels = new float[48]; var palette = new float[12]; var one = new float[3];
            for (int bz = 0; bz < side / 4; bz++) for (int bx = 0; bx < side / 4; bx++)
            {
                Array.Clear(pixels, 0, 48); for (int i = 0; i < 16; i++) for (int j = 0; j < n * n; j++) { Wanted(plan, p.x0 + (bx * 4 + i % 4 - edge + (j % n + 0.5) / n) * step, p.z0 + (bz * 4 + i / 4 - edge + (j / n + 0.5) / n) * step, one); for (int c = 0; c < 3; c++) pixels[i * 3 + c] += one[c] / (n * n); }
                int blockStart = p.at + (bz * (side / 4) + bx) * block;
                if (block == 16) StoreAlphaConst(blockStart, 0);
                Store(blockStart + block - 8, pixels, palette);
            }
        });
    }

    // Only colours may differ, and they have to be the wanted ones. Returns the average difference, 0..255.
    public static double CheckPainted(byte[] was, byte[] now, int start, PaintPlan plan)
    {
        var bad = new Exception("The colours of the ground could not be changed safely, so no mod was made."); var a = new GroundColour(was, start); var b = new GroundColour(now, start); if (was.Length != now.Length || a.block != b.block || a.pictures.Count != b.pictures.Count) throw bad; int p = 0, wide = a.side / 4;
        foreach (var s in a.pictures) { for (; p < s.at; p++) if (was[p] != now[p]) throw bad; for (int i = 0; i < wide * wide; i++, p += a.block) if (a.block == 16) for (int px = 0; px < 16; px++) if (b.AlphaAt(p, px) != 0f) throw bad; }
        for (; p < was.Length; p++) if (was[p] != now[p]) throw bad;
        float small = b.pictures.Min(s => s.size); double off = 0; long count = 0; var palette = new float[12]; var one = new float[3];
        foreach (var s in b.pictures.Where(s => s.size == small)) for (int i = 0; i < 400; i++) { int x = b.edge + i % 20 * 12 + i / 20 % 4, z = b.edge + i / 20 * 12 + i % 4, q = s.at + (z / 4 * wide + x / 4) * b.block + b.block - 8; b.Palette(now, q, palette); int c = 3 * (now[q + 4 + z % 4] >> x % 4 * 2 & 3); Wanted(plan, s.x0 + (x - b.edge + 0.5) * b.Step(s), s.z0 + (z - b.edge + 0.5) * b.Step(s), one); for (int k = 0; k < 3; k++) off += Math.Abs(palette[c + k] - one[k]); count += 3; }
        if (off / count > 8) throw bad; return off / count;
    }

    // Median RGB (0..255) of TerrainColorTree texels inside [x0..x1] x [z0..z1]. Returns null if none fall inside.
    public float[] MedianRgb(float x0, float z0, float x1, float z1)
    {
        var rs = new List<float>(); var gs = new List<float>(); var bs = new List<float>(); var palette = new float[12];
        int wide = side / 4;
        foreach (var p in pictures.OrderBy(p => p.size))
        {
            if (p.x0 + p.size < x0 || p.x0 > x1 || p.z0 + p.size < z0 || p.z0 > z1) continue;
            float step = Step(p);
            int stride = Math.Max(4, side / 32);
            for (int pz = edge; pz < side - edge; pz += stride) for (int px = edge; px < side - edge; px += stride)
            {
                float wx = p.x0 + (px - edge + 0.5f) * step, wz = p.z0 + (pz - edge + 0.5f) * step;
                if (wx < x0 || wx > x1 || wz < z0 || wz > z1) continue;
                int q = p.at + (pz / 4 * wide + px / 4) * block + block - 8;
                Palette(d, q, palette); int c = 3 * (d[q + 4 + pz % 4] >> (px % 4 * 2) & 3);
                rs.Add(palette[c]); gs.Add(palette[c + 1]); bs.Add(palette[c + 2]);
            }
            if (rs.Count >= 512) break;
        }
        if (rs.Count == 0) return null;
        rs.Sort(); gs.Sort(); bs.Sort();
        int mid = rs.Count / 2;
        return new[] { rs[mid], gs[mid], bs[mid] };
    }

    // Returns how many blocks got other colours.
    // fade: what the transparency of the picture becomes on the new land, -1 leaves it. On Geonosis it is 0 only on the paths the artists painted, 255 elsewhere; on most other maps it is 0 nearly everywhere.
    public int Soften(NewLand land, int fade = -1)
    {
        const int cell = 16, room = 12, reach = 6; int x0 = land.x0 - room * cell, z0 = land.z0 - room * cell, nx = land.nx * NewLand.Cell / cell + 2 * room + 1, nz = land.nz * NewLand.Cell / cell + 2 * room + 1; var soft = new float[nx * nz * 3]; var known = new float[nx * nz]; var palette = new float[12];
        foreach (var p in pictures.OrderByDescending(p => p.size)) // smaller ones are more exact, and overwrite
        {
            float step = Step(p); for (int z = Math.Max(0, (int)((p.z0 - z0) / cell)); z < nz && z0 + z * cell < p.z0 + p.size; z++) for (int x = Math.Max(0, (int)((p.x0 - x0) / cell)); x < nx && x0 + x * cell < p.x0 + p.size; x++)
            {
                float r = 0, g = 0, b = 0; int n = 0; for (int k = 0; k < 16; k++)
                {
                    float wx = x0 + x * cell + 2 + k % 4 * 4, wz = z0 + z * cell + 2 + k / 4 * 4; if (wx < p.x0 || wz < p.z0 || wx >= p.x0 + p.size || wz >= p.z0 + p.size) continue;
                    int px = edge + (int)((wx - p.x0) / step), pz = edge + (int)((wz - p.z0) / step), blockStart = p.at + (pz / 4 * (side / 4) + px / 4) * block, q = blockStart + block - 8; Palette(d, q, palette); int c = 3 * (d[q + 4 + pz % 4] >> px % 4 * 2 & 3); r += palette[c]; g += palette[c + 1]; b += palette[c + 2];  n++;
                }
                if (n == 0) continue; int i = z * nx + x; soft[i * 3] = r / n; soft[i * 3 + 1] = g / n; soft[i * 3 + 2] = b / n; known[i] = 1;
            }
        }
        if (known.All(k => k == 0)) return 0; const float odd = 35, trust = 0.15f; var usual = new float[3]; for (int c = 0; c < 3; c++) { var all = Enumerable.Range(0, known.Length).Where(i => known[i] > 0).Select(i => soft[i * 3 + c]).OrderBy(v => v).ToArray(); usual[c] = all[all.Length / 2]; }
        for (int i = 0; i < known.Length; i++) { double off = 0; for (int c = 0; c < 3; c++) off += (soft[i * 3 + c] - usual[c]) * (soft[i * 3 + c] - usual[c]); if (known[i] > 0 && off < odd * odd) continue; known[i] = 0; for (int c = 0; c < 3; c++) soft[i * 3 + c] = 0; }
        for (int round = 0; round < 3; round++) { Blur(soft, 3); Blur(known, 1); }
        void Blur(float[] v, int per) { foreach (bool along in new[] { true, false }) { var was = (float[])v.Clone(); for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) for (int c = 0; c < per; c++) { float sum = 0; for (int k = -reach; k <= reach; k++) { int u = along ? Math.Max(0, Math.Min(nx - 1, x + k)) : x, w = along ? z : Math.Max(0, Math.Min(nz - 1, z + k)); sum += was[(w * nx + u) * per + c]; } v[(z * nx + x) * per + c] = sum / (2 * reach + 1); } } }
        float Soft(double wx, double wz, int c)
        {
            double fx = Math.Max(0, Math.Min(nx - 1.001, (wx - x0) / cell - 0.5)), fz = Math.Max(0, Math.Min(nz - 1.001, (wz - z0) / cell - 0.5)); int i = (int)fx, j = (int)fz; float u = (float)(fx - i), v = (float)(fz - j); float At(int a, int b) { int p = b * nx + a; return (soft[p * 3 + c] + usual[c] * trust) / (known[p] + trust); }
            return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
        }

        int changed = 0; var pixels = new float[48]; var alphaPixels = new float[16];
        foreach (var p in pictures)
        {
            float step = Step(p), out_ = edge * step; if (p.x0 - out_ > land.x0 + land.nx * NewLand.Cell || p.z0 - out_ > land.z0 + land.nz * NewLand.Cell || p.x0 + p.size + out_ < land.x0 || p.z0 + p.size + out_ < land.z0) continue;
            for (int bz = 0; bz < side / 4; bz++) for (int bx = 0; bx < side / 4; bx++)
            {
                double X(int i) => p.x0 + (bx * 4 + i - edge + 0.5) * step; double Z(int i) => p.z0 + (bz * 4 + i - edge + 0.5) * step; bool any = false; int blockStart = p.at + (bz * (side / 4) + bx) * block, q = blockStart + block - 8; if (X(3) < land.x0 || X(0) > land.x0 + land.nx * NewLand.Cell || Z(3) < land.z0 || Z(0) > land.z0 + land.nz * NewLand.Cell) continue;
                Palette(d, q, palette); for (int i = 0; i < 16; i++) { double wx = X(i % 4), wz = Z(i / 4); float w = land.At(wx, wz); int c = 3 * (d[q + 4 + i / 4] >> i % 4 * 2 & 3); any |= w > 0; for (int k = 0; k < 3; k++) pixels[i * 3 + k] = w <= 0 ? palette[c + k] : palette[c + k] * (1 - w) + Soft(wx, wz, k) * w; if (block == 16 && fade >= 0) { float oldA = AlphaAt(blockStart, i); alphaPixels[i] = w <= 0 ? oldA : oldA * (1 - w) + fade * w; } }
                if (!any) continue; changed++; if (block == 16 && fade >= 0) StoreAlpha(blockStart, alphaPixels); Store(q, pixels, palette);
            }
        }
        return changed;
    }

    // Everything but the colours of blocks that touch the new land has to be as it was.
    public static void Check(byte[] was, byte[] now, int start, NewLand land, int fade = -1)
    {
        var bad = new Exception("The colours of the ground could not be changed safely, so no mod was made."); var a = new GroundColour(was, start); var b = new GroundColour(now, start); if (was.Length != now.Length || a.pictures.Count != b.pictures.Count) throw bad; int p = 0;
        foreach (var s in a.pictures)
        {
            for (; p < s.at; p++) if (was[p] != now[p]) throw bad; float step = a.Step(s); int wide = a.side / 4;
            for (int i = 0; i < wide * wide; i++, p += a.block)
            {
                bool same = true; for (int k = 0; k < a.block; k++) if (was[p + k] != now[p + k]) { if (k < a.block - 8 && fade < 0) throw bad; same = false; } if (same) continue; // what comes before the last 8 bytes is not colour
                double x = s.x0 + (i % wide * 4 - a.edge) * step, z = s.z0 + (i / wide * 4 - a.edge) * step; if (x > land.x0 + land.nx * NewLand.Cell || z > land.z0 + land.nz * NewLand.Cell || x + 4 * step < land.x0 || z + 4 * step < land.z0) throw bad;
            }
        }
        for (; p < was.Length; p++) if (was[p] != now[p]) throw bad;
    }
}
