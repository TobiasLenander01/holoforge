using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Pictures and the block formats of the game's textures. A picture is RGBA, 8 bits each, top row first.
//   var (rgba, w, h) = Bc.Load("picture.png");  rgba = Bc.Resize(rgba, w, h, 1024, 1024, srgb: true);
//   byte[] chunk = Bc.EncodeMips("BC7_SRGB", rgba, 1024, 1024, mips: 11);   byte[] back = Bc.Decode("BC7_SRGB", chunk, 0, 1024, 1024);
// Formats: BC1 (also with 1 bit alpha: BC1A), BC3, BC4, BC5, BC7, with or without _UNORM / _SRGB behind it. BC3A and similar names count as BC3.
static class Bc
{
    public static int BlockSize(string format) => Kind(format) is int k && (k == 1 || k == 4) ? 8 : 16;
    public static bool Srgb(string format) => format.EndsWith("SRGB");
    public static bool Supported(string format) => format.StartsWith("BC") && format.Length > 2 && "13457".IndexOf(format[2]) >= 0;
    public static int MipSize(string format, int w, int h) => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * BlockSize(format);
    static int Kind(string format) => Supported(format) ? format[2] - '0' : throw new Exception("Textures of the type " + format + " cannot be changed.");

    // ---------- pictures ----------

    public static (byte[] rgba, int w, int h) Load(string file)
    {
        BitmapSource b;
        try { using (var s = File.OpenRead(file)) b = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
        catch (Exception e) when (!(e is FileNotFoundException)) { throw new Exception($"\"{Path.GetFileName(file)}\" could not be read as a picture. Please use a PNG or JPG file."); }
        if (b.Format != PixelFormats.Bgra32) b = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var d = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(d, b.PixelWidth * 4, 0); Swap(d); return (d, b.PixelWidth, b.PixelHeight);
    }

    public static void Save(string file, byte[] rgba, int w, int h)
    {
        var d = (byte[])rgba.Clone(); Swap(d); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, d, w * 4)));
        using (var s = File.Create(file)) png.Save(s);
    }

    static void Swap(byte[] d) { for (int i = 0; i < d.Length; i += 4) { byte t = d[i]; d[i] = d[i + 2]; d[i + 2] = t; } }

    static readonly float[] Linear = Enumerable.Range(0, 256).Select(i => { double c = i / 255.0; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }).ToArray();
    static readonly byte[] Gamma = Enumerable.Range(0, 65536).Select(i => { double c = i / 65535.0; return (byte)(255 * (c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) + 0.5); }).ToArray();
    static float[] ToFloat(byte[] d, bool srgb) { var f = new float[d.Length]; for (int i = 0; i < d.Length; i++) f[i] = srgb && (i & 3) != 3 ? Linear[d[i]] : d[i] / 255f; return f; }
    static byte[] ToBytes(float[] f, bool srgb) { var d = new byte[f.Length]; for (int i = 0; i < d.Length; i++) { float v = f[i] < 0 ? 0 : f[i] > 1 ? 1 : f[i]; d[i] = srgb && (i & 3) != 3 ? Gamma[(int)(v * 65535 + 0.5f)] : (byte)(v * 255 + 0.5f); } return d; }

    // Bicubic (Catmull-Rom), widened when making the picture smaller. The four channels are independent of each other.
    public static byte[] Resize(byte[] rgba, int w, int h, int toW, int toH, bool srgb)
    {
        if (w == toW && h == toH) return (byte[])rgba.Clone();
        var a = ToFloat(rgba, srgb); var b = new float[toW * h * 4]; var c = new float[toW * toH * 4]; var x = Weights(w, toW); var y = Weights(h, toH);
        Parallel.For(0, h, j => { for (int i = 0; i < toW; i++) for (int k = 0; k < x[i].w.Length; k++) { int s = (j * w + Clamp(x[i].from + k, w)) * 4, t = (j * toW + i) * 4; float v = x[i].w[k]; for (int q = 0; q < 4; q++) b[t + q] += a[s + q] * v; } });
        Parallel.For(0, toH, j => { for (int k = 0; k < y[j].w.Length; k++) { int s = Clamp(y[j].from + k, h) * toW * 4, t = j * toW * 4; float v = y[j].w[k]; for (int i = 0; i < toW * 4; i++) c[t + i] += b[s + i] * v; } });
        return ToBytes(c, srgb);
    }
    static int Clamp(int i, int n) => i < 0 ? 0 : i >= n ? n - 1 : i;
    static (int from, float[] w)[] Weights(int n, int to)
    {
        double step = (double)n / to, wide = Math.Max(1, step);
        return Enumerable.Range(0, to).Select(i =>
        {
            double at = (i + 0.5) * step - 0.5; int from = (int)Math.Ceiling(at - 2 * wide), last = (int)Math.Floor(at + 2 * wide); var w = new double[last - from + 1];
            for (int k = 0; k < w.Length; k++) { double t = Math.Abs(from + k - at) / wide; w[k] = t < 1 ? (1.5 * t - 2.5) * t * t + 1 : t < 2 ? ((-0.5 * t + 2.5) * t - 4) * t + 2 : 0; }
            double sum = w.Sum(); return (from, w.Select(v => (float)(v / sum)).ToArray());
        }).ToArray();
    }

    // The next smaller mip: half the size, averaged in linear light when srgb.
    public static byte[] Half(byte[] rgba, int w, int h, bool srgb)
    {
        int W = Math.Max(1, w / 2), H = Math.Max(1, h / 2); var a = ToFloat(rgba, srgb); var b = new float[W * H * 4];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int x0 = Math.Min(x * 2, w - 1), x1 = Math.Min(x0 + 1, w - 1), y0 = Math.Min(y * 2, h - 1) * w, y1 = Math.Min(y * 2 + 1, h - 1) * w; for (int q = 0; q < 4; q++) b[(y * W + x) * 4 + q] = (a[(y0 + x0) * 4 + q] + a[(y0 + x1) * 4 + q] + a[(y1 + x0) * 4 + q] + a[(y1 + x1) * 4 + q]) / 4; }
        return ToBytes(b, srgb);
    }

    // ---------- whole textures ----------

    public static byte[] EncodeMips(string format, byte[] rgba, int w, int h, int mips)
    {
        var all = new MemoryStream();
        for (int m = 0; m < mips; m++) { var d = Encode(format, rgba, w, h); all.Write(d, 0, d.Length); if (m + 1 < mips) { rgba = Half(rgba, w, h, Srgb(format)); w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); } }
        return all.ToArray();
    }

    public static byte[] Encode(string format, byte[] rgba, int w, int h)
    {
        int kind = Kind(format), size = BlockSize(format), across = Math.Max(1, (w + 3) / 4), down = Math.Max(1, (h + 3) / 4); var o = new byte[across * down * size]; bool cut = format.StartsWith("BC1A");
        Parallel.For(0, down, by =>
        {
            var p = new float[64];
            for (int bx = 0; bx < across; bx++)
            {
                for (int i = 0; i < 16; i++) { int s = (Math.Min(by * 4 + (i >> 2), h - 1) * w + Math.Min(bx * 4 + (i & 3), w - 1)) * 4; for (int q = 0; q < 4; q++) p[i * 4 + q] = rgba[s + q]; }
                int at = (by * across + bx) * size;
                if (kind == 1) Colour(p, o, at, cut); else if (kind == 3) { Single(p, 3, o, at); Colour(p, o, at + 8, false); } else if (kind == 4) Single(p, 0, o, at); else if (kind == 5) { Single(p, 0, o, at); Single(p, 1, o, at + 8); } else Mode6(p, o, at);
            }
        });
        return o;
    }

    public static byte[] Decode(string format, byte[] d, int offset, int w, int h)
    {
        int kind = Kind(format), size = BlockSize(format), across = Math.Max(1, (w + 3) / 4), down = Math.Max(1, (h + 3) / 4); var o = new byte[w * h * 4];
        if (offset + across * down * size > d.Length) throw new Exception("The texture is shorter than its size says.");
        Parallel.For(0, down, by =>
        {
            var p = new byte[64];
            for (int bx = 0; bx < across; bx++)
            {
                int at = offset + (by * across + bx) * size;
                if (kind == 7) Read7(d, at, p); else { for (int i = 0; i < 64; i++) p[i] = (byte)((i & 3) == 3 ? 255 : 0); if (kind == 1) ReadColour(d, at, p, true); else if (kind == 3) { ReadColour(d, at + 8, p, false); ReadSingle(d, at, p, 3); } else { ReadSingle(d, at, p, 0); if (kind == 5) ReadSingle(d, at + 8, p, 1); } }
                for (int i = 0; i < 16; i++) { int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2); if (x < w && y < h) Buffer.BlockCopy(p, i * 4, o, (y * w + x) * 4, 4); }
            }
        });
        return o;
    }

    // ---------- encoding one block ----------

    // The line through the colours (n channels) with the least error: its two ends.
    static void Line(float[] p, bool[] use, int n, float[] a, float[] b)
    {
        var mid = new float[4]; var cov = new float[16]; int count = 0;
        for (int i = 0; i < 16; i++) if (use == null || use[i]) { count++; for (int q = 0; q < n; q++) mid[q] += p[i * 4 + q]; }
        if (count == 0) return; for (int q = 0; q < n; q++) mid[q] /= count;
        for (int i = 0; i < 16; i++) if (use == null || use[i]) for (int q = 0; q < n; q++) for (int r = 0; r < n; r++) cov[q * 4 + r] += (p[i * 4 + q] - mid[q]) * (p[i * 4 + r] - mid[r]);
        var v = new float[4]; int big = 0; for (int q = 1; q < n; q++) if (cov[q * 5] > cov[big * 5]) big = q; for (int q = 0; q < n; q++) v[q] = cov[big * 4 + q];
        for (int k = 0; k < 6; k++) { var t = new float[4]; float len = 0; for (int q = 0; q < n; q++) { for (int r = 0; r < n; r++) t[q] += cov[q * 4 + r] * v[r]; len = Math.Max(len, Math.Abs(t[q])); } if (len < 1e-6f) break; for (int q = 0; q < n; q++) v[q] = t[q] / len; }
        float sq = 0, lo = float.MaxValue, hi = float.MinValue; for (int q = 0; q < n; q++) sq += v[q] * v[q]; if (sq < 1e-9f) sq = 1;
        for (int i = 0; i < 16; i++) if (use == null || use[i]) { float d = 0; for (int q = 0; q < n; q++) d += (p[i * 4 + q] - mid[q]) * v[q]; d /= sq; lo = Math.Min(lo, d); hi = Math.Max(hi, d); }
        for (int q = 0; q < n; q++) { a[q] = Fit(mid[q] + v[q] * lo); b[q] = Fit(mid[q] + v[q] * hi); }
    }
    static float Fit(float v) => v < 0 ? 0 : v > 255 ? 255 : v;

    // Better ends for the weights chosen (least squares). share[i]: part of b in pixel i, 0 to 1.
    static bool Refine(float[] p, bool[] use, float[] share, int n, float[] a, float[] b)
    {
        float aa = 0, ab = 0, bb = 0; var x = new float[4]; var y = new float[4];
        for (int i = 0; i < 16; i++) if (use == null || use[i]) { float s = share[i], r = 1 - s; aa += r * r; ab += r * s; bb += s * s; for (int q = 0; q < n; q++) { x[q] += r * p[i * 4 + q]; y[q] += s * p[i * 4 + q]; } }
        float det = aa * bb - ab * ab; if (det < 1e-4f) return false;
        for (int q = 0; q < n; q++) { a[q] = Fit((x[q] * bb - y[q] * ab) / det); b[q] = Fit((y[q] * aa - x[q] * ab) / det); }
        return true;
    }

    static readonly int[] W4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 }, W3 = { 0, 9, 18, 27, 37, 46, 55, 64 }, W2 = { 0, 21, 43, 64 };

    static void Mode6(float[] p, byte[] o, int at)
    {
        float[] a = new float[4], b = new float[4], share = new float[16]; int[] ea = new int[4], eb = new int[4], idx = new int[16], bestA = new int[4], bestB = new int[4], bestI = new int[16]; float best = float.MaxValue; var pal = new int[64];
        Line(p, null, 4, a, b);
        for (int round = 0; round < 3; round++)
        {
            float was = best; int[] now = null;
            for (int bits = 0; bits < 4; bits++)
            {
                int pa = bits & 1, pb = bits >> 1; for (int q = 0; q < 4; q++) { ea[q] = Seven(a[q], pa); eb[q] = Seven(b[q], pb); }
                float e = Pick(p, ea, eb, pal, idx, best); if (e < best) { best = e; Array.Copy(ea, bestA, 4); Array.Copy(eb, bestB, 4); Array.Copy(idx, bestI, 16); now = bestI; }
            }
            if (now == null || best == 0 || best > was * 0.999f) break;
            for (int i = 0; i < 16; i++) share[i] = W4[bestI[i]] / 64f; if (!Refine(p, null, share, 4, a, b)) break;
        }
        if (bestI[0] > 7) { var t = bestA; bestA = bestB; bestB = t; for (int i = 0; i < 16; i++) bestI[i] = 15 - bestI[i]; }
        int pos = at * 8; Put(o, ref pos, 64, 7); for (int q = 0; q < 4; q++) { Put(o, ref pos, bestA[q] >> 1, 7); Put(o, ref pos, bestB[q] >> 1, 7); }
        Put(o, ref pos, bestA[0] & 1, 1); Put(o, ref pos, bestB[0] & 1, 1); for (int i = 0; i < 16; i++) Put(o, ref pos, bestI[i], i == 0 ? 3 : 4);
    }
    static int Seven(float v, int low) { int i = (int)((v - low) / 2 + 0.5f); return (i < 0 ? 0 : i > 127 ? 127 : i) * 2 + low; }
    static float Pick(float[] p, int[] a, int[] b, int[] pal, int[] idx, float limit)
    {
        float sq = 0, sum = 0; for (int q = 0; q < 4; q++) { float d = b[q] - a[q]; sq += d * d; for (int k = 0; k < 16; k++) pal[k * 4 + q] = (a[q] * (64 - W4[k]) + b[q] * W4[k] + 32) >> 6; }
        for (int i = 0; i < 16; i++)
        {
            int guess = 0; if (sq > 0) { float d = 0; for (int q = 0; q < 4; q++) d += (p[i * 4 + q] - a[q]) * (b[q] - a[q]); guess = (int)(d / sq * 15 + 0.5f); guess = guess < 0 ? 0 : guess > 15 ? 15 : guess; }
            float least = float.MaxValue; for (int k = Math.Max(0, guess - 1); k <= Math.Min(15, guess + 1); k++) { float e = 0; for (int q = 0; q < 4; q++) { float d = p[i * 4 + q] - pal[k * 4 + q]; e += d * d; } if (e < least) { least = e; idx[i] = k; } }
            sum += least; if (sum >= limit) return float.MaxValue;
        }
        return sum;
    }
    static void Put(byte[] o, ref int pos, int v, int n) { for (int i = 0; i < n; i++, pos++) if ((v >> i & 1) != 0) o[pos >> 3] |= (byte)(1 << (pos & 7)); }

    static int To565(float[] c) => (int)(c[0] / 255 * 31 + 0.5f) << 11 | (int)(c[1] / 255 * 63 + 0.5f) << 5 | (int)(c[2] / 255 * 31 + 0.5f);
    static void From565(int v, int[] pal, int k) { int r = v >> 11, g = v >> 5 & 63, b = v & 31; pal[k * 3] = r << 3 | r >> 2; pal[k * 3 + 1] = g << 2 | g >> 4; pal[k * 3 + 2] = b << 3 | b >> 2; }
    static int Palette(int c0, int c1, int[] pal, bool four)
    {
        From565(c0, pal, 0); From565(c1, pal, 1);
        for (int q = 0; q < 3; q++) { int a = pal[q], b = pal[3 + q]; if (four) { pal[6 + q] = (2 * a + b) / 3; pal[9 + q] = (a + 2 * b) / 3; } else { pal[6 + q] = (a + b) / 2; pal[9 + q] = 0; } }
        return four ? 4 : 3;
    }

    static void Colour(float[] p, byte[] o, int at, bool cut)
    {
        float[] a = new float[4], b = new float[4], share = new float[16]; var pal = new int[12]; int[] idx = new int[16], bestI = new int[16]; float best = float.MaxValue; int best0 = 0, best1 = 0; bool[] use = null;
        if (cut) for (int i = 0; i < 16; i++) if (p[i * 4 + 3] < 128) { use = Enumerable.Range(0, 16).Select(k => p[k * 4 + 3] >= 128).ToArray(); break; }
        bool four = use == null; Line(p, use, 3, a, b);
        for (int round = 0; round < 4; round++)
        {
            int c0 = To565(a), c1 = To565(b); if (four ? c0 < c1 : c0 > c1) { int t = c0; c0 = c1; c1 = t; } int n = c0 == c1 && four ? 1 : Palette(c0, c1, pal, four); if (n == 1) Palette(c0, c1, pal, true);
            float sum = 0; for (int i = 0; i < 16; i++)
            {
                if (use != null && !use[i]) { idx[i] = 3; continue; }
                float least = float.MaxValue; for (int k = 0; k < n; k++) { float r = p[i * 4] - pal[k * 3], g = p[i * 4 + 1] - pal[k * 3 + 1], l = p[i * 4 + 2] - pal[k * 3 + 2], e = r * r + g * g + l * l; if (e < least) { least = e; idx[i] = k; } } sum += least;
            }
            if (sum >= best) break; best = sum; best0 = c0; best1 = c1; Array.Copy(idx, bestI, 16); if (sum == 0) break;
            for (int i = 0; i < 16; i++) share[i] = idx[i] == 0 ? 0 : idx[i] == 1 ? 1 : !four ? 0.5f : idx[i] == 2 ? 1 / 3f : 2 / 3f; if (!Refine(p, use, share, 3, a, b)) break;
        }
        o[at] = (byte)best0; o[at + 1] = (byte)(best0 >> 8); o[at + 2] = (byte)best1; o[at + 3] = (byte)(best1 >> 8); for (int i = 0; i < 16; i++) o[at + 4 + (i >> 2)] |= (byte)(bestI[i] << (i & 3) * 2);
    }

    static void Eight(int a, int b, int[] pal) { pal[0] = a; pal[1] = b; if (a > b) for (int k = 1; k < 7; k++) pal[k + 1] = ((7 - k) * a + k * b) / 7; else { for (int k = 1; k < 5; k++) pal[k + 1] = ((5 - k) * a + k * b) / 5; pal[6] = 0; pal[7] = 255; } }

    static void Single(float[] p, int channel, byte[] o, int at)
    {
        float lo = 255, hi = 0, lo2 = 255, hi2 = 0; for (int i = 0; i < 16; i++) { float v = p[i * 4 + channel]; lo = Math.Min(lo, v); hi = Math.Max(hi, v); if (v > 0 && v < 255) { lo2 = Math.Min(lo2, v); hi2 = Math.Max(hi2, v); } }
        var pal = new int[8]; int[] idx = new int[16], bestI = new int[16]; float best = float.MaxValue; int bestA = 0, bestB = 0;
        void Try(int a, int b) { Eight(a, b, pal); float sum = 0; for (int i = 0; i < 16; i++) { float least = float.MaxValue; for (int k = 0; k < 8; k++) { float d = p[i * 4 + channel] - pal[k]; if (d * d < least) { least = d * d; idx[i] = k; } } sum += least; } if (sum < best) { best = sum; bestA = a; bestB = b; Array.Copy(idx, bestI, 16); } }
        int l = (int)lo, h = (int)hi; Try(h, l); if (best > 0 && h - l > 8) for (int s = (h - l) / 16 + 1, i = 0; i < 9 && best > 0; i++) Try(Math.Max(h - i / 3 * s, 1), Math.Min(l + i % 3 * s, Math.Max(h - i / 3 * s, 1) - 1));
        if (best > 0 && (lo == 0 || hi == 255) && hi2 >= lo2) Try((int)lo2, (int)hi2);
        o[at] = (byte)bestA; o[at + 1] = (byte)bestB; int pos = (at + 2) * 8; for (int i = 0; i < 16; i++) Put(o, ref pos, bestI[i], 3);
    }

    // ---------- decoding one block ----------

    static void ReadColour(byte[] d, int at, byte[] p, bool cut)
    {
        int c0 = d[at] | d[at + 1] << 8, c1 = d[at + 2] | d[at + 3] << 8; var pal = new int[12]; bool four = !cut || c0 > c1; Palette(c0, c1, pal, four);
        for (int i = 0; i < 16; i++) { int k = d[at + 4 + (i >> 2)] >> (i & 3) * 2 & 3; for (int q = 0; q < 3; q++) p[i * 4 + q] = (byte)pal[k * 3 + q]; if (!four && k == 3) p[i * 4 + 3] = 0; }
    }

    static void ReadSingle(byte[] d, int at, byte[] p, int channel) { var pal = new int[8]; Eight(d[at], d[at + 1], pal); int pos = (at + 2) * 8; for (int i = 0; i < 16; i++) p[i * 4 + channel] = (byte)pal[Get(d, ref pos, 3)]; }
    static int Get(byte[] d, ref int pos, int n) { int v = 0; for (int i = 0; i < n; i++, pos++) v |= (d[pos >> 3] >> (pos & 7) & 1) << i; return v; }

    // Per mode: parts, partition bits, rotation bits, index selection bits, colour bits, alpha bits, a p bit per end, a p bit per part, index bits, second index bits.
    static readonly int[][] Modes = { new[] { 3, 4, 0, 0, 4, 0, 1, 0, 3, 0 }, new[] { 2, 6, 0, 0, 6, 0, 0, 1, 3, 0 }, new[] { 3, 6, 0, 0, 5, 0, 0, 0, 2, 0 }, new[] { 2, 6, 0, 0, 7, 0, 1, 0, 2, 0 }, new[] { 1, 0, 2, 1, 5, 6, 0, 0, 2, 3 }, new[] { 1, 0, 2, 0, 7, 8, 0, 0, 2, 2 }, new[] { 1, 0, 0, 0, 7, 7, 1, 0, 4, 0 }, new[] { 2, 6, 0, 0, 5, 5, 1, 0, 2, 0 } };
    static void Read7(byte[] d, int at, byte[] p)
    {
        int mode = 0; while (mode < 8 && (d[at] >> mode & 1) == 0) mode++; if (mode == 8) { Array.Clear(p, 0, 64); return; }
        var m = Modes[mode]; int pos = at * 8 + mode + 1, parts = m[0], part = Get(d, ref pos, m[1]), turn = Get(d, ref pos, m[2]), swap = Get(d, ref pos, m[3]); var e = new int[parts * 2, 4];
        for (int q = 0; q < 4; q++) for (int k = 0; k < parts * 2; k++) e[k, q] = Get(d, ref pos, q < 3 ? m[4] : m[5]);
        int extra = m[6] | m[7]; if (extra == 1) { var low = new int[parts * 2]; for (int k = 0; k < parts * 2; k++) low[k] = m[6] == 1 || (k & 1) == 0 ? Get(d, ref pos, 1) : low[k - 1]; for (int k = 0; k < parts * 2; k++) for (int q = 0; q < 4; q++) e[k, q] = e[k, q] << 1 | low[k]; }
        for (int k = 0; k < parts * 2; k++) for (int q = 0; q < 4; q++) { int bits = (q < 3 ? m[4] : m[5]) + extra; if (q == 3 && m[5] == 0) e[k, q] = 255; else { int v = e[k, q] << 8 - bits; e[k, q] = v | v >> bits; } }
        var one = new int[16]; var two = new int[16]; var of = new int[16];
        for (int i = 0; i < 16; i++) { of[i] = parts == 1 ? 0 : parts == 2 ? P2[part] >> i & 1 : (int)(P3[part] >> i * 2 & 3); bool anchor = i == 0 || parts == 2 && i == A2[part] || parts == 3 && (i == A3[part] || i == B3[part]); one[i] = Get(d, ref pos, anchor ? m[8] - 1 : m[8]); }
        if (m[9] > 0) for (int i = 0; i < 16; i++) two[i] = Get(d, ref pos, i == 0 ? m[9] - 1 : m[9]);
        int[] w1 = m[8] == 2 ? W2 : m[8] == 3 ? W3 : W4, w2 = m[9] == 2 ? W2 : W3;
        for (int i = 0; i < 16; i++)
        {
            int c = w1[one[i]], a = m[9] > 0 ? w2[two[i]] : c; if (swap == 1) { int t = c; c = a; a = t; } int k = of[i] * 2;
            for (int q = 0; q < 4; q++) { int w = q < 3 ? c : a; p[i * 4 + q] = (byte)(e[k, q] * (64 - w) + e[k + 1, q] * w + 32 >> 6); }
            if (turn > 0) { byte t = p[i * 4 + 3]; p[i * 4 + 3] = p[i * 4 + turn - 1]; p[i * 4 + turn - 1] = t; }
        }
    }

    // Which part a pixel belongs to, and the pixels whose index has one bit less (fixed tables of the format).
    static readonly int[] P2 = { 0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000, 0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C, 0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660, 0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22 };
    static readonly uint[] P3 = { 0xAA685050, 0x6A5A5040, 0x5A5A4200, 0x5450A0A8, 0xA5A50000, 0xA0A05050, 0x5555A0A0, 0x5A5A5050, 0xAA550000, 0xAA555500, 0xAAAA5500, 0x90909090, 0x94949494, 0xA4A4A4A4, 0xA9A59450, 0x2A0A4250, 0xA5945040, 0x0A425054, 0xA5A5A500, 0x55A0A0A0, 0xA8A85454, 0x6A6A4040, 0xA4A45000, 0x1A1A0500, 0x0050A4A4, 0xAAA59090, 0x14696914, 0x69691400, 0xA08585A0, 0xAA821414, 0x50A4A450, 0x6A5A0200, 0xA9A58000, 0x5090A0A8, 0xA8A09050, 0x24242424, 0x00AA5500, 0x24924924, 0x24499224, 0x50A50A50, 0x500AA550, 0xAAAA4444, 0x66660000, 0xA5A0A5A0, 0x50A050A0, 0x69286928, 0x44AAAA44, 0x66666600, 0xAA444444, 0x54A854A8, 0x95809580, 0x96969600, 0xA85454A8, 0x80959580, 0xAA141414, 0x96960000, 0xAAAA1414, 0xA05050A0, 0xA0A5A5A0, 0x96000000, 0x40804080, 0xA9A8A9A8, 0xAAAAAA44, 0x2A4A5254 };
    static readonly int[] A2 = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2, 15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15 };
    static readonly int[] A3 = { 3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15, 8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3 };
    static readonly int[] B3 = { 15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8, 15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8 };
}
