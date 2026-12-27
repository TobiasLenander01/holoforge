// The picture of the sky and the blurred copy of it that colours the fog. Both go around the horizon from left to right;
// a direction (turn angle a, 0 = +z, 90 = +x) is at u = PanoramicRotation - a / 360. Up and down is by angle, 1 = straight up.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Frosty.Core;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json.Linq;

// Linear light, red green blue.
sealed class Light3 { public int w, h; public float[] p; public Light3(int w, int h) { this.w = w; this.h = h; p = new float[w * h * 3]; } }

static class SkyPicture
{
    static AssetManager Am => Game.Am;
    static Texture TextureOf(EbxAssetEntry e) { dynamic root = Am.GetEbx(e, true).RootObject; return Am.GetResAs<Texture>(Am.GetResEntry((ulong)root.Resource)); }
    static string Format(Texture t) { string f = t.PixelFormat; return f.StartsWith("BC6U") ? "BC6" : f.StartsWith("R9G9B9E5") ? "E5" : f.StartsWith("R32G32B32A32_FLOAT") ? "F32" : f.StartsWith("R16G16B16A16_FLOAT") ? "F16" : null; }
    static int Size(string f, int w, int h) => f == "BC6" ? (w + 3) / 4 * ((h + 3) / 4) * 16 : w * h * (f == "E5" ? 4 : f == "F16" ? 8 : 16);

    static string Why(Texture t) => Format(t) == null ? "this map has no sky picture of its own" : t.Type != TextureType.TT_2d || t.FirstMip != 0 || t.MipSizes[0] != Size(Format(t), t.Width, t.Height) ? "its sky picture has an unknown layout" : null;

    // Reads the biggest size, taking one block out of several where that is enough.
    static Light3 Read(Texture t, int width)
    {
        string f = Format(t); var data = Game.ReadAll(t.Data); int step = Math.Max(1, t.Width / width); var o = new Light3(t.Width / step, Math.Max(1, t.Height / step)); int bw = (t.Width + 3) / 4;
        Parallel.For(0, o.h, y =>
        {
            var b = new float[48];
            for (int x = 0; x < o.w; x++)
            {
                int sx = x * step, sy = y * step, at = (y * o.w + x) * 3;
                if (f == "BC6")
                {
                    Bc6.ReadBlock(data, (sy / 4 * bw + sx / 4) * 16, b);
                    if (step >= 4) for (int c = 0; c < 3; c++) { float s = 0; for (int k = 0; k < 16; k++) s += b[k * 3 + c]; o.p[at + c] = s / 16; } else Array.Copy(b, (sy % 4 * 4 + sx % 4) * 3, o.p, at, 3);
                }
                else if (f == "E5") { uint v = BitConverter.ToUInt32(data, (sy * t.Width + sx) * 4); float e = (float)Math.Pow(2, (int)(v >> 27) - 24); for (int c = 0; c < 3; c++) o.p[at + c] = (v >> 9 * c & 511) * e; }
                else for (int c = 0; c < 3; c++) o.p[at + c] = f == "F16" ? HalfUtils.Unpack(BitConverter.ToUInt16(data, (sy * t.Width + sx) * 8 + c * 2)) : BitConverter.ToSingle(data, (sy * t.Width + sx) * 16 + c * 4);
            }
        });
        return o;
    }

    static byte[] Write(string f, Light3 i)
    {
        if (f == "BC6") return Bc6.Write(i.p, i.w, i.h); var o = new byte[Size(f, i.w, i.h)];
        for (int n = 0; n < i.w * i.h; n++)
        {
            float r = i.p[n * 3], g = i.p[n * 3 + 1], b = i.p[n * 3 + 2];
            if (f == "E5")
            {
                float top = Math.Max(r, Math.Max(g, b)); int e = top <= 0 ? 0 : Math.Max(0, Math.Min(31, (int)Math.Floor(Math.Log(top, 2)) + 16)); double k = Math.Pow(2, 24 - e); if (Math.Round(top * k) > 511 && e < 31) { e++; k /= 2; }
                uint Q(float v) => (uint)Math.Max(0, Math.Min(511, Math.Round(v * k))); BitConverter.GetBytes(Q(r) | Q(g) << 9 | Q(b) << 18 | (uint)e << 27).CopyTo(o, n * 4);
            }
            else for (int c = 0; c < 4; c++) { float v = c == 3 ? 1 : i.p[n * 3 + c]; if (f == "F16") BitConverter.GetBytes(HalfUtils.Pack(Math.Min(65504, v))).CopyTo(o, n * 8 + c * 2); else BitConverter.GetBytes(v).CopyTo(o, n * 16 + c * 4); }
        }
        return o;
    }

    static float Shade(float[] p, int i) => p[i * 3] * 0.2126f + p[i * 3 + 1] * 0.7152f + p[i * 3 + 2] * 0.0722f;
    // Average brightness without the sun itself, which can be hundreds of times brighter than the sky.
    static float Level(Light3 i) { var all = Enumerable.Range(0, i.w * i.h).Select(k => Shade(i.p, k)).ToArray(); var sorted = (float[])all.Clone(); Array.Sort(sorted); float cap = 4 * sorted[sorted.Length / 2] + 1e-6f; return Math.Max(1e-6f, all.Average(v => Math.Min(v, cap))); }
    static double[] Row(Light3 i, double from, double to) { var s = new double[3]; int n = 0; for (int y = (int)(from * i.h); y < Math.Max((int)(from * i.h) + 1, (int)(to * i.h)); y++) for (int x = 0; x < i.w; x++, n++) for (int c = 0; c < 3; c++) s[c] += Math.Min(i.p[(y * i.w + x) * 3 + c], 8); return s.Select(v => Math.Round(v / n, 5)).ToArray(); }

    public static object Describe(object component, string file, string name)
    {
        dynamic sky = component; EbxAssetEntry entry = Game.Target(sky.PanoramicTexture), fog = Game.Target(sky.SkyGradientTexture); var t = TextureOf(entry); string why = Why(t); if (Format(t) == null) return null;
        var i = Read(t, 1024); float level = Level(i), gain = 0.45f / level; var q = new byte[i.w * i.h * 3]; for (int k = 0; k < q.Length; k++) q[k] = (byte)(255 * Math.Pow(Math.Min(1, i.p[k] * gain / (1 + i.p[k] * gain * 0.45f)), 1 / 2.2) + 0.5);
        var e = new JpegBitmapEncoder { QualityLevel = 88 }; e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(i.w, i.h, 96, 96, PixelFormats.Rgb24, null, q, i.w * 3))); using (var s = File.Create(file)) e.Save(s);
        double[] haze = null; if (fog != null) try { var g = TextureOf(fog); if (Format(g) != null) haze = Row(Read(g, 256), 0.46, 0.5); } catch (Exception) { }
        bool all = (float)sky.PanoramicUVMinY < -0.5f;
        return new { image = name, picture = entry.Name, width = (int)t.Width, height = (int)t.Height, from = (float)sky.PanoramicUVMinY, to = (float)sky.PanoramicUVMaxY, level = Math.Round(level, 5), top = Row(i, 0, all ? 0.1 : 0.2), horizon = Row(i, all ? 0.44 : 0.88, all ? 0.5 : 1), haze, replace = why == null, why };
    }

    // ---- the user's picture ----

    public static Light3 Load(string file)
    {
        try
        {
            var bytes = File.ReadAllBytes(file); if (bytes.Length > 10 && bytes[0] == '#' && bytes[1] == '?') return Radiance(bytes);
            var frame = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if ((long)frame.PixelWidth * frame.PixelHeight > 150000000) throw new Exception("too big"); var b = new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0); var o = new Light3(b.PixelWidth, b.PixelHeight);
            int stride = (o.w * 3 + 3) & ~3; var raw = new byte[stride * o.h]; b.CopyPixels(raw, stride, 0); var linear = Enumerable.Range(0, 256).Select(v => v <= 10 ? v / 3294.6f : (float)Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4)).ToArray();
            for (int y = 0; y < o.h; y++) for (int x = 0; x < o.w; x++) for (int c = 0; c < 3; c++) o.p[(y * o.w + x) * 3 + c] = linear[raw[y * stride + x * 3 + 2 - c]];
            return o;
        }
        catch (Exception e) when (!(e is OutOfMemoryException)) { throw new Exception("The sky picture could not be read. Use PNG, JPG or HDR."); }
    }

    static Light3 Radiance(byte[] d)
    {
        int at = 0; string Line() { var s = new StringBuilder(); while (d[at] != '\n') s.Append((char)d[at++]); at++; return s.ToString().TrimEnd('\r'); }
        while (Line() != "") { } var size = Line().Split(' '); if (size.Length != 4 || size[0] != "-Y" || size[2] != "+X") throw new Exception("layout"); var o = new Light3(int.Parse(size[3]), int.Parse(size[1])); if ((long)o.w * o.h > 150000000 || o.w < 1) throw new Exception("too big");
        var row = new byte[o.w * 4];
        for (int y = 0; y < o.h; y++)
        {
            if (o.w >= 8 && o.w < 32768 && d[at] == 2 && d[at + 1] == 2 && d[at + 2] < 128)
            {
                at += 4;
                for (int c = 0; c < 4; c++) for (int x = 0; x < o.w;) { int n = d[at++]; if (n > 128) { byte v = d[at++]; for (n -= 128; n > 0; n--) row[x++ * 4 + c] = v; } else for (; n > 0; n--) row[x++ * 4 + c] = d[at++]; }
            }
            else { Buffer.BlockCopy(d, at, row, 0, row.Length); at += row.Length; }
            for (int x = 0; x < o.w; x++) { float k = row[x * 4 + 3] == 0 ? 0 : (float)Math.Pow(2, row[x * 4 + 3] - 136); for (int c = 0; c < 3; c++) o.p[(y * o.w + x) * 3 + c] = row[x * 4 + c] * k; }
        }
        return o;
    }

    // Resamples a picture for heights "to" (top row) down to "from" (bottom row), where 1 is straight up and 0 the horizon. Wide pictures (3:1 and more) hold only the part above the horizon.
    public static Light3 Fit(Light3 s, int w, int h, float from, float to, float gain)
    {
        var o = new Light3(w, h); bool upper = s.w >= s.h * 3; int nx = Math.Max(1, Math.Min(8, (int)Math.Ceiling(s.w / (double)w))), ny = Math.Max(1, Math.Min(8, (int)Math.Ceiling(s.h * (upper ? 1 : 0.5) * (to - from) / h)));
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++) for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++)
            {
                double up = to - (y + (j + 0.5) / ny) / h * (to - from), v = (upper ? 1 - up : (1 - up) / 2) * s.h - 0.5, u = (x + (i + 0.5) / nx) / w * s.w - 0.5; int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v); float fx = (float)(u - x0), fy = (float)(v - y0);
                for (int k = 0; k < 4; k++) { float part = (k % 2 == 0 ? 1 - fx : fx) * (k < 2 ? 1 - fy : fy) * gain / (nx * ny); int p = (Math.Max(0, Math.Min(s.h - 1, y0 + k / 2)) * s.w + ((x0 + k % 2) % s.w + s.w) % s.w) * 3; for (int c = 0; c < 3; c++) o.p[(y * w + x) * 3 + c] += s.p[p + c] * part; }
            }
        });
        return o;
    }

    // Softens a small full-sphere picture, for the fog.
    static Light3 Blur(Light3 a, int turns, int reach)
    {
        for (int t = 0; t < turns; t++) foreach (bool across in new[] { true, false })
        {
            var b = new Light3(a.w, a.h); for (int y = 0; y < a.h; y++) for (int x = 0; x < a.w; x++) for (int c = 0; c < 3; c++) { float s = 0; for (int k = -reach; k <= reach; k++) s += Math.Min(200, a.p[((across ? y : Math.Max(0, Math.Min(a.h - 1, y + k))) * a.w + (across ? (x + k + a.w) % a.w : x)) * 3 + c]); b.p[(y * a.w + x) * 3 + c] = s / (2 * reach + 1); }
            a = b;
        }
        return a;
    }

    static Light3 Half(Light3 a) { var o = new Light3(Math.Max(1, a.w / 2), Math.Max(1, a.h / 2)); for (int y = 0; y < o.h; y++) for (int x = 0; x < o.w; x++) for (int c = 0; c < 3; c++) { float s = 0; for (int k = 0; k < 4; k++) s += a.p[(Math.Min(a.h - 1, y * 2 + k / 2) * a.w + Math.Min(a.w - 1, x * 2 + k % 2)) * 3 + c]; o.p[(y * o.w + x) * 3 + c] = s / 4; } return o; }

    public delegate void Setter(ExportContext c, string file, int index, object o, string field, params float[] v);

    // options: { file, brightness (1), fog (true) }
    public static void Replace(ExportContext c, string file, List<object> parts, JObject options, Setter set, bool still)
    {
        dynamic sky = parts.FirstOrDefault(o => o.GetType().Name == "SkyComponentData"); EbxAssetEntry entry = sky == null ? null : Game.Target(sky.PanoramicTexture), fog = sky == null ? null : Game.Target(sky.SkyGradientTexture); if (entry == null || Why(TextureOf(entry)) != null) throw new Exception("The sky picture of this map can't be replaced.");
        var user = Load(c.UserFile((string)options["file"])); if (user.w < 64 || user.h < 32) throw new Exception("The sky picture is too small. Use one at least 1024 pixels wide."); float k = Math.Max(0.05f, Math.Min(20, (float?)options["brightness"] ?? 1));
        var t = TextureOf(entry); if (still) set(c, file, parts.IndexOf((object)sky), sky, "FlowDistance", 0); // the cloud drift was painted for the original clouds
        string ask = options["file"] + "|" + k + "|" + options["fog"]; if (done.TryGetValue(t.ChunkId, out var before)) { if (before != ask) throw new Exception("Two weathers of this map share one sky picture. Choose the same picture for both."); return; }
        done[t.ChunkId] = ask; float from = (float)sky.PanoramicUVMinY, to = (float)sky.PanoramicUVMaxY, was = Level(Read(t, 512)); if (to - from < 0.2f) { from = 0; to = 1; }
        float gain = was / Level(Fit(user, 512, 128, from, to, 1)) * k; Store(c, entry, t, Fit(user, t.Width, t.Height, from, to, gain));
        if ((bool?)options["fog"] == false || fog == null) return; var f = TextureOf(fog); if (Why(f) != null || c.HasChunk(f.ChunkId)) return;
        var around = Fit(user, 256, 128, -1, 1, gain); if (user.w >= user.h * 3) for (int y = 64; y < 128; y++) Array.Copy(around.p, 62 * 256 * 3, around.p, y * 256 * 3, 256 * 3); around = Blur(around, 3, 5); Store(c, fog, f, Fit(around, f.Width, f.Height, -1, 1, 1));
    }

    static readonly Dictionary<Guid, string> done = new Dictionary<Guid, string>(); // weathers can share a picture

    static void Store(ExportContext c, EbxAssetEntry entry, Texture t, Light3 picture)
    {
        string f = Format(t); var data = new MemoryStream(); for (int m = 0; m < t.MipCount; m++) { if (m > 0) picture = Half(picture); var b = Write(f, picture); if (b.Length != t.MipSizes[m]) throw new Exception("The sky picture of this map has an unknown layout."); data.Write(b, 0, b.Length); }
        if (data.Length != t.ChunkSize) throw new Exception("The sky picture of this map has an unknown layout."); var raw = data.ToArray(); dynamic root = Am.GetEbx(entry, true).RootObject; ResAssetEntry res = Am.GetResEntry((ulong)root.Resource); var head = Game.ReadAll(Am.GetRes(res));
        if (!Am.ModifyChunk(t.ChunkId, raw)) throw new Exception("A game file could not be replaced."); var chunk = Am.GetChunkEntry(t.ChunkId); var made = chunk.ModifiedEntry;
        // The header says where the second and third size start in the packed data, a row of blocks of at most 64 KB.
        var packed = made.Data; long real = 0; uint one = 0, two = 0; for (int p = 0; p < packed.Length;) { real += packed[p + 1] << 16 | packed[p + 2] << 8 | packed[p + 3]; p += 8 + ((packed[p + 5] & 0xF) << 16 | packed[p + 6] << 8 | packed[p + 7]); if (real == t.MipSizes[0]) one = two = (uint)p; else if (real == (long)t.MipSizes[0] + t.MipSizes[1]) two = (uint)p; }
        if (t.MipCount <= 1) one = two = 0; made.LogicalOffset = 0; made.LogicalSize = (uint)raw.Length; made.RangeStart = 0; made.RangeEnd = (uint)packed.Length; made.FirstMip = 0; made.IsDirty = true; made.H32 = Fnv1.HashString(res.Name.ToLower());
        c.Chunk(t.ChunkId, raw); if (BitConverter.ToUInt32(head, 0) != one || BitConverter.ToUInt32(head, 4) != two) { BitConverter.GetBytes(one).CopyTo(head, 0); BitConverter.GetBytes(two).CopyTo(head, 4); c.Res(res.Name, head); }
    }
}
