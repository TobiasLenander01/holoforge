// Pictures for the texture and model tools: reading PNG/JPG, resizing, and the game's texture formats.
// BC1/BC3/BC7 go through Frosty's own dxtex.dll (graphics card when there is one, else the slower processor path). BC4/BC5 are simple enough to do here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed class Pic
{
    public readonly int W, H; public readonly byte[] Px; // RGBA, top row first
    public Pic(int w, int h, byte[] px = null) { W = w; H = h; Px = px ?? new byte[w * h * 4]; }
    public bool HasAlpha { get { for (int i = 3; i < Px.Length; i += 4) if (Px[i] < 250) return true; return false; } }

    public static Pic Load(string file)
    {
        try
        {
            using (var s = File.OpenRead(file))
            {
                var frame = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
                if (frame.PixelWidth > 16384 || frame.PixelHeight > 16384) throw new Exception("big");
                return From(frame);
            }
        }
        catch (Exception e) { throw new Exception(e.Message == "big" ? $"The picture {Path.GetFileName(file)} is too large. Use at most 16384 pixels per side." : $"The picture {Path.GetFileName(file)} could not be read. Use PNG or JPG."); }
    }

    static Pic From(BitmapSource source)
    {
        var b = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0); var p = new Pic(b.PixelWidth, b.PixelHeight); b.CopyPixels(p.Px, p.W * 4, 0); Swap(p.Px); return p;
    }

    public void Save(string file)
    {
        var px = (byte[])Px.Clone(); Swap(px); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4)));
        using (var s = File.Create(file)) e.Save(s);
    }

    static void Swap(byte[] p) { for (int i = 0; i < p.Length; i += 4) { byte t = p[i]; p[i] = p[i + 2]; p[i + 2] = t; } }

    static readonly float[] ToLinear = Enumerable.Range(0, 256).Select(i => { double v = i / 255.0; return (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)); }).ToArray();
    static readonly float[] Plain = Enumerable.Range(0, 256).Select(i => i / 255f).ToArray();
    static byte Back(float v, bool srgb) { double x = v < 0 ? 0 : v > 1 ? 1 : v; if (srgb) x = x <= 0.0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055; return (byte)(x * 255 + 0.5); }

    // Averages when shrinking and blends when growing. srgb: colours are mixed as light, so pictures don't darken.
    public Pic Resize(int w, int h, bool srgb)
    {
        if (w == W && h == H) return this;
        var (ax, bx) = (Weights(W, w), Weights(H, h)); var mid = new float[w * H * 4];
        Parallel.For(0, H, y => { for (int x = 0; x < w; x++) for (int c = 0; c < 4; c++) { float v = 0; var t = srgb && c < 3 ? ToLinear : Plain; foreach (var (i, k) in ax[x]) v += t[Px[(y * W + i) * 4 + c]] * k; mid[(y * w + x) * 4 + c] = v; } });
        var o = new Pic(w, h);
        Parallel.For(0, h, y => { for (int x = 0; x < w; x++) for (int c = 0; c < 4; c++) { float v = 0; foreach (var (i, k) in bx[y]) v += mid[(i * w + x) * 4 + c] * k; o.Px[(y * w + x) * 4 + c] = Back(v, srgb && c < 3); } });
        return o;
    }

    static (int, float)[][] Weights(int from, int to)
    {
        double step = (double)from / to, reach = Math.Max(1, step);
        return Enumerable.Range(0, to).Select(x =>
        {
            double mid = (x + 0.5) * step - 0.5; var l = new List<(int, float)>(); double sum = 0;
            if (step >= 1 && step == Math.Floor(step)) return Enumerable.Range(0, (int)step).Select(i => (x * (int)step + i, (float)(1 / step))).ToArray();
            for (int i = (int)Math.Ceiling(mid - reach); i <= mid + reach; i++) { double k = 1 - Math.Abs(i - mid) / reach; if (k <= 0) continue; l.Add((Math.Max(0, Math.Min(from - 1, i)), (float)k)); sum += k; }
            return l.Select(p => (p.Item1, (float)(p.Item2 / sum))).ToArray();
        }).ToArray();
    }

    public Pic Map(Action<byte[], int> change) { var o = new Pic(W, H, (byte[])Px.Clone()); Parallel.For(0, H, y => { for (int x = 0; x < W; x++) change(o.Px, (y * W + x) * 4); }); return o; }
}

static class Codec
{
    struct Blob { public IntPtr data; public long size; public byte[] Take() { if (size <= 0) throw new Exception("A picture could not be converted for the game."); var b = new byte[size]; Marshal.Copy(data, b, 0, (int)size); return b; } }
    struct Options { public int type, format; public bool mips; public int mipFilter; public bool resize; public int filter, width, height; }
    [DllImport("thirdparty/dxtex.dll")] static extern void ConvertDDSToImage(byte[] data, long size, int kind, ref Blob result);
    [DllImport("thirdparty/dxtex.dll")] static extern void ConvertImageToDDS(byte[] data, long size, int kind, Options options, ref Blob result);
    [DllImport("thirdparty/dxtex.dll")] static extern void ReleaseBlob(Blob blob);

    // "BC7", "BC4", "RGBA8"... or null when the format can't be written.
    public static string Kind(string pixelFormat)
    {
        string f = pixelFormat.ToUpperInvariant();
        return f.StartsWith("BC7") ? "BC7" : f.StartsWith("BC1") || f == "NORMALDXT1" ? "BC1" : f == "BC3_UNORM" || f == "BC3_SRGB" ? "BC3" : f.StartsWith("BC4") ? "BC4" : f == "BC5_UNORM" || f == "NORMALDXN" ? "BC5" : f == "R8_UNORM" || f == "L8" ? "R8" : f.StartsWith("R8G8B8A8_") ? "RGBA8" : null;
    }
    static int Block(string kind) => kind == "BC1" || kind == "BC4" ? 8 : 16;
    public static int Size(string kind, int w, int h) => kind == "R8" ? w * h : kind == "RGBA8" ? w * h * 4 : ((w + 3) / 4) * ((h + 3) / 4) * Block(kind);

    // All pictures at once: blocks don't depend on each other, so the mips share one call to the converter.
    public static List<byte[]> Encode(string kind, IList<Pic> pics)
    {
        if (kind == "RGBA8") return pics.Select(p => (byte[])p.Px.Clone()).ToList();
        if (kind == "R8") return pics.Select(p => { var o = new byte[p.W * p.H]; for (int i = 0; i < o.Length; i++) o[i] = p.Px[i * 4]; return o; }).ToList();
        var blocks = pics.SelectMany(Cut).ToArray(); byte[] all;
        // The converter takes a fully transparent picture for an opaque one, so give it one visible block more. It is cut off again below.
        if (kind != "BC4" && kind != "BC5" && !blocks.Any(b => Enumerable.Range(0, 16).Any(i => b[i * 4 + 3] != 0))) blocks = blocks.Concat(new[] { Enumerable.Repeat((byte)255, 64).ToArray() }).ToArray();
        if (kind == "BC4" || kind == "BC5")
        {
            int size = Block(kind); all = new byte[blocks.Length * size];
            Parallel.For(0, blocks.Length, i => { Pack4(blocks[i], 0, all, i * size); if (size == 16) Pack4(blocks[i], 1, all, i * size + 8); });
        }
        else
        {
            var (w, h, tga) = Tga(blocks); var r = new Blob(); ConvertImageToDDS(tga, tga.Length, 1, new Options { format = kind == "BC7" ? 98 : kind == "BC3" ? 77 : 71 }, ref r);
            byte[] dds = r.Take(); ReleaseBlob(r); int head = 128 + (BitConverter.ToInt32(dds, 84) == 0x30315844 ? 20 : 0); all = new byte[Size(kind, w, h)];
            if (dds.Length != head + all.Length) throw new Exception("A picture could not be converted for the game."); Buffer.BlockCopy(dds, head, all, 0, all.Length);
        }
        var result = new List<byte[]>(); int at = 0; foreach (var p in pics) { var o = new byte[Size(kind, p.W, p.H)]; Buffer.BlockCopy(all, at, o, 0, o.Length); at += o.Length; result.Add(o); }
        return result;
    }

    public static Pic Decode(string kind, byte[] data, int w, int h, int start = 0)
    {
        var p = new Pic(w, h); int size = Size(kind, w, h); if (start + size > data.Length) throw new Exception("A game picture is shorter than expected.");
        if (kind == "RGBA8") { Buffer.BlockCopy(data, start, p.Px, 0, size); return p; }
        if (kind == "R8") { for (int i = 0; i < size; i++) { p.Px[i * 4] = p.Px[i * 4 + 1] = p.Px[i * 4 + 2] = data[start + i]; p.Px[i * 4 + 3] = 255; } return p; }
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        if (kind == "BC4" || kind == "BC5")
        {
            Parallel.For(0, bw * bh, b =>
            {
                var a = Open4(data, start + b * Block(kind)); var g = kind == "BC5" ? Open4(data, start + b * 16 + 8) : a;
                for (int i = 0; i < 16; i++) { int x = b % bw * 4 + i % 4, y = b / bw * 4 + i / 4; if (x >= w || y >= h) continue; int q = (y * w + x) * 4; p.Px[q] = a[i]; p.Px[q + 1] = g[i]; p.Px[q + 2] = kind == "BC5" ? Blue(a[i], g[i]) : a[i]; p.Px[q + 3] = 255; }
            });
            return p;
        }
        byte[] dds = new byte[148 + size]; void Put(int at, int v) => BitConverter.GetBytes(v).CopyTo(dds, at);
        Put(0, 0x20534444); Put(4, 124); Put(8, 0x81007); Put(12, bh * 4); Put(16, bw * 4); Put(20, size); Put(24, 1); Put(28, 1); Put(76, 32); Put(80, 4); Put(84, 0x30315844); Put(108, 0x1000); Put(128, kind == "BC7" ? 98 : kind == "BC3" ? 77 : 71); Put(132, 3); Put(140, 1);
        Buffer.BlockCopy(data, start, dds, 148, size); var r = new Blob(); ConvertDDSToImage(dds, dds.Length, 1, ref r); byte[] tga = r.Take(); ReleaseBlob(r);
        if (tga.Length < 18 + bw * bh * 64 || tga[2] != 2 || tga[16] != 32) throw new Exception("A game picture could not be read.");
        bool down = (tga[17] & 0x20) != 0; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int s = 18 + ((down ? y : bh * 4 - 1 - y) * bw * 4 + x) * 4, q = (y * w + x) * 4; p.Px[q] = tga[s + 2]; p.Px[q + 1] = tga[s + 1]; p.Px[q + 2] = tga[s]; p.Px[q + 3] = tga[s + 3]; }
        return p;
    }

    // Reads converted data back as the game would and compares it with what was asked for.
    public static void Check(string kind, byte[] data, Pic want)
    {
        var back = Decode(kind, data, want.W, want.H); double error = 0; int n = kind == "BC4" || kind == "R8" ? 1 : kind == "BC5" ? 2 : kind == "BC1" ? 3 : 4;
        for (int i = 0; i < back.Px.Length; i += 4) for (int k = 0; k < n; k++) error += Math.Abs(back.Px[i + k] - want.Px[i + k]);
        if (error / (back.Px.Length / 4 * n) > 14) throw new Exception("A picture could not be converted for the game.");
    }

    public static byte Blue(byte r, byte g) { double x = r / 127.5 - 1, y = g / 127.5 - 1; return (byte)(Math.Sqrt(Math.Max(0, 1 - x * x - y * y)) * 127.5 + 127.5); }

    static IEnumerable<byte[]> Cut(Pic p)
    {
        for (int by = 0; by < p.H; by += 4) for (int bx = 0; bx < p.W; bx += 4)
        {
            var b = new byte[64]; for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) Buffer.BlockCopy(p.Px, (Math.Min(p.H - 1, by + y) * p.W + Math.Min(p.W - 1, bx + x)) * 4, b, (y * 4 + x) * 4, 4);
            yield return b;
        }
    }

    static (int, int, byte[]) Tga(byte[][] blocks)
    {
        int across = Math.Min(blocks.Length, 1024), w = across * 4, h = (blocks.Length + across - 1) / across * 4; var t = new byte[18 + w * h * 4];
        t[2] = 2; t[12] = (byte)w; t[13] = (byte)(w >> 8); t[14] = (byte)h; t[15] = (byte)(h >> 8); t[16] = 32; t[17] = 0x28;
        Parallel.For(0, blocks.Length, b => { for (int i = 0; i < 16; i++) { int q = 18 + ((b / across * 4 + i / 4) * w + b % across * 4 + i % 4) * 4; var s = blocks[b]; t[q] = s[i * 4 + 2]; t[q + 1] = s[i * 4 + 1]; t[q + 2] = s[i * 4]; t[q + 3] = s[i * 4 + 3]; } });
        return (w, h, t);
    }

    // BC4: two end values and sixteen 3-bit steps between them.
    static byte[] Ramp(byte a, byte b) { var r = new byte[8]; r[0] = a; r[1] = b; if (a > b) for (int i = 1; i < 7; i++) r[i + 1] = (byte)(((7 - i) * a + i * b + 3) / 7); else { for (int i = 1; i < 5; i++) r[i + 1] = (byte)(((5 - i) * a + i * b + 2) / 5); r[7] = 255; } return r; }

    static void Pack4(byte[] block, int channel, byte[] o, int at)
    {
        byte lo = 255, hi = 0; for (int i = 0; i < 16; i++) { byte v = block[i * 4 + channel]; if (v < lo) lo = v; if (v > hi) hi = v; }
        int bestError = int.MaxValue; ulong bestBits = 0; byte ba = hi, bb = lo;
        for (int inset = 0; inset <= Math.Min(3, (hi - lo) / 8); inset++)
        {
            byte a = (byte)(hi - inset), b = (byte)(lo + inset); var ramp = Ramp(a, b); int error = 0; ulong bits = 0; int n = a > b ? 8 : 1;
            for (int i = 0; i < 16; i++) { int v = block[i * 4 + channel], best = 0, d = int.MaxValue; for (int k = 0; k < n; k++) { int e = Math.Abs(ramp[k] - v); if (e < d) { d = e; best = k; } } error += d * d; bits |= (ulong)best << (i * 3); }
            if (error < bestError) { bestError = error; bestBits = bits; ba = a; bb = b; }
        }
        o[at] = ba; o[at + 1] = bb; for (int i = 0; i < 6; i++) o[at + 2 + i] = (byte)(bestBits >> (i * 8));
    }

    static byte[] Open4(byte[] d, int at) { var ramp = Ramp(d[at], d[at + 1]); ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)d[at + 2 + i] << (i * 8); return Enumerable.Range(0, 16).Select(i => ramp[(int)(bits >> (i * 3)) & 7]).ToArray(); }
}
