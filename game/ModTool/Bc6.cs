// BC6H (unsigned) pictures: HDR colours in 4x4 blocks of 16 bytes, the format of the game's skies.
// Reads every block mode; writes the single-line 10-bit mode, which is enough for smooth skies.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Frosty.Core;

static class Bc6
{
    // Per mode: bits of the base colour, bits of each offset (r, g, b), two regions, then the order of the fields in the block.
    // "r0:9-0" means bits 0..9 of red of end point 0; "r0:10-11" with the higher number last is stored back to front.
    static readonly string[] Layout =
    {
        "10 5 5 5 2 g2:4 b2:4 b3:4 r0:9-0 g0:9-0 b0:9-0 r1:4-0 g3:4 g2:3-0 g1:4-0 b3:0 g3:3-0 b1:4-0 b3:1 b2:3-0 r2:4-0 b3:2 r3:4-0 b3:3",
        "7 6 6 6 2 g2:5 g3:4 g3:5 r0:6-0 b3:0 b3:1 b2:4 g0:6-0 b2:5 b3:2 g2:4 b0:6-0 b3:3 b3:5 b3:4 r1:5-0 g2:3-0 g1:5-0 g3:3-0 b1:5-0 b2:3-0 r2:5-0 r3:5-0",
        "11 5 4 4 2 r0:9-0 g0:9-0 b0:9-0 r1:4-0 r0:10 g2:3-0 g1:3-0 g0:10 b3:0 g3:3-0 b1:3-0 b0:10 b3:1 b2:3-0 r2:4-0 b3:2 r3:4-0 b3:3",
        "11 4 5 4 2 r0:9-0 g0:9-0 b0:9-0 r1:3-0 r0:10 g3:4 g2:3-0 g1:4-0 g0:10 g3:3-0 b1:3-0 b0:10 b3:1 b2:3-0 r2:3-0 b3:0 b3:2 r3:3-0 g2:4 b3:3",
        "11 4 4 5 2 r0:9-0 g0:9-0 b0:9-0 r1:3-0 r0:10 b2:4 g2:3-0 g1:3-0 g0:10 b3:0 g3:3-0 b1:4-0 b0:10 b2:3-0 r2:3-0 b3:1 b3:2 r3:3-0 b3:4 b3:3",
        "9 5 5 5 2 r0:8-0 b2:4 g0:8-0 g2:4 b0:8-0 b3:4 r1:4-0 g3:4 g2:3-0 g1:4-0 b3:0 g3:3-0 b1:4-0 b3:1 b2:3-0 r2:4-0 b3:2 r3:4-0 b3:3",
        "8 6 5 5 2 r0:7-0 g3:4 b2:4 g0:7-0 b3:2 g2:4 b0:7-0 b3:3 b3:4 r1:5-0 g2:3-0 g1:4-0 b3:0 g3:3-0 b1:4-0 b3:1 b2:3-0 r2:5-0 r3:5-0",
        "8 5 6 5 2 r0:7-0 b3:0 b2:4 g0:7-0 g2:5 g2:4 b0:7-0 g3:5 b3:4 r1:4-0 g3:4 g2:3-0 g1:5-0 g3:3-0 b1:4-0 b3:1 b2:3-0 r2:4-0 b3:2 r3:4-0 b3:3",
        "8 5 5 6 2 r0:7-0 b3:1 b2:4 g0:7-0 b2:5 g2:4 b0:7-0 b3:5 b3:4 r1:4-0 g3:4 g2:3-0 g1:4-0 b3:0 g3:3-0 b1:5-0 b2:3-0 r2:4-0 b3:2 r3:4-0 b3:3",
        "6 6 6 6 2 r0:5-0 g3:4 b3:0 b3:1 b2:4 g0:5-0 g2:5 b2:5 b3:2 g2:4 b0:5-0 g3:5 b3:3 b3:5 b3:4 r1:5-0 g2:3-0 g1:5-0 g3:3-0 b1:5-0 b2:3-0 r2:5-0 r3:5-0",
        "10 10 10 10 1 r0:9-0 g0:9-0 b0:9-0 r1:9-0 g1:9-0 b1:9-0",
        "11 9 9 9 1 r0:9-0 g0:9-0 b0:9-0 r1:8-0 r0:10 g1:8-0 g0:10 b1:8-0 b0:10",
        "12 8 8 8 1 r0:9-0 g0:9-0 b0:9-0 r1:7-0 r0:10-11 g1:7-0 g0:10-11 b1:7-0 b0:10-11",
        "16 4 4 4 1 r0:9-0 g0:9-0 b0:9-0 r1:3-0 r0:10-15 g1:3-0 g0:10-15 b1:3-0 b0:10-15",
    };
    static readonly int[] ModeOf = { 0, 1, 2, 10, 0, 1, 3, 11, 0, 1, 4, 12, 0, 1, 5, 13, 0, 1, 6, -1, 0, 1, 7, -1, 0, 1, 8, -1, 0, 1, 9, -1 };
    static readonly ushort[] Shapes = { 0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000, 0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C };
    static readonly byte[] Anchor = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2 };
    static readonly int[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 }, Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };
    static readonly float[] ToFloat = new float[0x7C00];
    static readonly (int bits, int[] delta, bool two, int[] at)[] Modes = new (int, int[], bool, int[])[14];

    static Bc6()
    {
        for (int i = 0; i < ToFloat.Length; i++) ToFloat[i] = HalfUtils.Unpack((ushort)i);
        for (int m = 0; m < 14; m++)
        {
            var w = Layout[m].Split(' '); var at = new List<int>(); // each block bit: end point * 3 + colour, times 32, plus bit number
            for (int k = 5; k < w.Length; k++)
            {
                int slot = ((w[k][1] - '0') * 3 + "rgb".IndexOf(w[k][0])) * 32; var range = w[k].Substring(3).Split('-');
                int a = int.Parse(range[range.Length - 1]), b = int.Parse(range[0]);
                for (int i = a; ; i += Math.Sign(b - a)) { at.Add(slot + i); if (i == b) break; }
            }
            Modes[m] = (int.Parse(w[0]), new[] { int.Parse(w[1]), int.Parse(w[2]), int.Parse(w[3]) }, w[4] == "2", at.ToArray());
        }
    }

    static int Unquantise(int v, int bits) => bits >= 15 ? v : v == 0 ? 0 : v == (1 << bits) - 1 ? 0xFFFF : ((v << 16) + 0x8000) >> bits;

    // 16 colours, linear light, red green blue.
    public static void ReadBlock(byte[] data, int offset, float[] rgb)
    {
        ulong lo = BitConverter.ToUInt64(data, offset), hi = BitConverter.ToUInt64(data, offset + 8); int at = 0;
        int Bit() { int b = (int)((at < 64 ? lo >> at : hi >> (at - 64)) & 1); at++; return b; }
        int Bits(int n) { int v = 0; for (int i = 0; i < n; i++) v |= Bit() << i; return v; }
        int mode = ModeOf[(int)(lo & 31)]; if (mode < 0) { Array.Clear(rgb, 0, 48); return; }
        var m = Modes[mode]; at = mode < 2 ? 2 : 5; var e = new int[12];
        foreach (int slot in m.at) e[slot >> 5] |= Bit() << (slot & 31);
        int shape = m.two ? Bits(5) : 0, ends = m.two ? 4 : 2;
        if (mode != 10) for (int i = 1; i < ends; i++) for (int c = 0; c < 3; c++) { int s = 32 - m.delta[c]; e[i * 3 + c] = (e[c] + (e[i * 3 + c] << s >> s)) & ((1 << m.bits) - 1); }
        for (int i = 0; i < ends * 3; i++) e[i] = Unquantise(e[i], m.bits);
        for (int p = 0; p < 16; p++)
        {
            int region = m.two ? Shapes[shape] >> p & 1 : 0, n = m.two ? 3 : 4; if (p == 0 || (m.two && p == Anchor[shape])) n--;
            int w = (m.two ? Weights3 : Weights4)[Bits(n)];
            for (int c = 0; c < 3; c++) rgb[p * 3 + c] = ToFloat[(e[region * 6 + c] * (64 - w) + e[region * 6 + 3 + c] * w + 32 >> 6) * 31 >> 6];
        }
    }

    static int Quantise(float v) // half float number as 10-bit end point
    {
        int half = v <= 0 || float.IsNaN(v) ? 0 : v >= 65504 ? 0x7BFF : HalfUtils.Pack(v), best = Math.Min(1023, half * 1024 / 0x7C00);
        int Off(int q) => Math.Abs((Unquantise(q, 10) * 31 >> 6) - half);
        while (best > 0 && Off(best - 1) < Off(best)) best--; while (best < 1023 && Off(best + 1) < Off(best)) best++; return best;
    }

    public static byte[] Write(float[] rgb, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4); var output = new byte[bw * bh * 16];
        Parallel.For(0, bh, by =>
        {
            var p = new float[48];
            for (int bx = 0; bx < bw; bx++)
            {
                for (int i = 0; i < 16; i++) { int s = (Math.Min(height - 1, by * 4 + i / 4) * width + Math.Min(width - 1, bx * 4 + i % 4)) * 3; for (int c = 0; c < 3; c++) p[i * 3 + c] = rgb[s + c]; }
                WriteBlock(p, output, (by * bw + bx) * 16);
            }
        });
        return output;
    }

    static void WriteBlock(float[] p, byte[] output, int offset)
    {
        // The line through the colours, in half float space where steps look even.
        var h = new float[48]; var mean = new float[3]; for (int i = 0; i < 48; i++) { h[i] = p[i] <= 0 ? 0 : HalfUtils.Pack(Math.Min(65504, p[i])); mean[i % 3] += h[i] / 16; }
        var axis = new[] { 1f, 1f, 1f };
        for (int turn = 0; turn < 4; turn++)
        {
            var next = new float[3]; for (int i = 0; i < 16; i++) { float d = 0; for (int c = 0; c < 3; c++) d += (h[i * 3 + c] - mean[c]) * axis[c]; for (int c = 0; c < 3; c++) next[c] += d * (h[i * 3 + c] - mean[c]); }
            float size = Math.Max(Math.Abs(next[0]), Math.Max(Math.Abs(next[1]), Math.Abs(next[2]))); if (size < 1e-6) break; for (int c = 0; c < 3; c++) axis[c] = next[c] / size;
        }
        float dot = axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2], min = 0, max = 0;
        for (int i = 0; i < 16; i++) { float d = 0; for (int c = 0; c < 3; c++) d += (h[i * 3 + c] - mean[c]) * axis[c]; d /= dot; min = Math.Min(min, d); max = Math.Max(max, d); }
        int[] a = new int[3], b = new int[3];
        for (int c = 0; c < 3; c++) { a[c] = Quantise(HalfUtils.Unpack((ushort)Math.Max(0, Math.Min(0x7BFF, mean[c] + axis[c] * min)))); b[c] = Quantise(HalfUtils.Unpack((ushort)Math.Max(0, Math.Min(0x7BFF, mean[c] + axis[c] * max)))); }
        var pick = new int[16];
        for (int i = 0; i < 16; i++)
        {
            float best = float.MaxValue;
            for (int w = 0; w < 16; w++) { float d = 0; for (int c = 0; c < 3; c++) { float v = (Unquantise(a[c], 10) * (64 - Weights4[w]) + Unquantise(b[c], 10) * Weights4[w] + 32 >> 6) * 31 >> 6; d += (v - h[i * 3 + c]) * (v - h[i * 3 + c]); } if (d < best) { best = d; pick[i] = w; } }
        }
        if (pick[0] > 7) { var t = a; a = b; b = t; for (int i = 0; i < 16; i++) pick[i] = 15 - pick[i]; }
        ulong lo = 3, hi = 0; int at = 5;
        void Put(int v, int n) { for (int i = 0; i < n; i++, at++) if ((v >> i & 1) == 1) { if (at < 64) lo |= 1ul << at; else hi |= 1ul << (at - 64); } }
        foreach (var e in new[] { a, b }) for (int c = 0; c < 3; c++) Put(e[c], 10);
        for (int i = 0; i < 16; i++) Put(pick[i], i == 0 ? 3 : 4);
        BitConverter.GetBytes(lo).CopyTo(output, offset); BitConverter.GetBytes(hi).CopyTo(output, offset + 8);
    }
}
