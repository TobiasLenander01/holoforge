// Puts the user's track into the game's own music files. Each file keeps its exact length, size and headers;
// only the sound inside is replaced (EA XAS; stereo at 48 or 44.1 kHz, a few with 4 or 6 channels).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NAudio.Wave;

static class Music
{
    sealed class Block { public int At, Samples, Channels; public long First; }

    // Stereo at the wanted sample rate.
    public static short[] Read(string file, int rate)
    {
        try
        {
            using (var source = new MediaFoundationReader(file))
            using (var convert = new MediaFoundationResampler(source, new WaveFormat(rate, 16, 2)) { ResamplerQuality = 60 })
            {
                var ms = new MemoryStream(); var buffer = new byte[1 << 16]; int n;
                while ((n = convert.Read(buffer, 0, buffer.Length)) > 0) { ms.Write(buffer, 0, n); if (ms.Length > 400L << 20) throw new Exception("The track is longer than 35 minutes."); }
                var pcm = new short[ms.Length / 2]; Buffer.BlockCopy(ms.GetBuffer(), 0, pcm, 0, pcm.Length * 2);
                if (pcm.Length < rate * 2 * 5) throw new Exception("The track is shorter than 5 seconds.");
                return Trim(pcm, rate);
            }
        }
        catch (Exception e) when (!e.Message.StartsWith("The track")) { throw new Exception("The music file could not be read. Use MP3, WAV, FLAC or M4A. (" + e.Message + ")"); }
    }

    // Drops silence at both ends, so a repeat has no long gap.
    static short[] Trim(short[] pcm, int rate)
    {
        int a = 0, b = pcm.Length - 1; while (a < b && Math.Abs((int)pcm[a]) < 160) a++; while (b > a && Math.Abs((int)pcm[b]) < 160) b--;
        a = Math.Max(0, (a & ~1) - rate / 10); b = Math.Min(pcm.Length, (b | 1) + 1 + rate / 5 * 2); return pcm.Skip(a).Take((b - a) & ~1).ToArray();
    }

    // One piece of music in a file: it plays from Start to End; the part from Loop on repeats (Loop = End: nothing repeats).
    public sealed class Piece { public long Start, Loop, LoopEnd, End; }
    public sealed class Layout { public int Channels, Rate; public long Samples; public List<long> Parts = new List<long>(); } // Parts: samples in each segment

    static int U(byte[] d, int o) => d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3];

    // offset: where the sound starts (a few files begin with a seek table).
    static List<Block> Blocks(byte[] d, int offset, Layout layout = null)
    {
        var list = new List<Block>(); int p = offset, channels = 0, rate = 0; long at = 0; bool open = false;
        while (p + 4 <= d.Length)
        {
            int size = U(d, p) & 0xffffff;
            if (d[p] == 0x48 && size >= 12)
            {
                int ch = (d[p + 5] >> 2) + 1, hz = U(d, p + 4) & 0x3ffff; if (d[p + 4] != 0x14 || channels > 0 && (ch != channels || hz != rate)) throw new Exception("not XAS");
                channels = ch; rate = hz; open = true; layout?.Parts.Add(U(d, p + 8) & 0x3fffffff); p += size;
            }
            else if (d[p] == 0x44 && open) { int n = U(d, p + 4); if (size != 8 + (n + 127) / 128 * 76 * channels || p + size > d.Length) throw new Exception("odd block size"); list.Add(new Block { At = p + 8, Samples = n, Channels = channels, First = at }); at += n; p += size; }
            else if (d[p] == 0x45) { open = false; p += Math.Max(4, size); }
            else if (d[p] == 0 && !open) p++;
            else throw new Exception("unknown data at " + p);
        }
        if (list.Count == 0) throw new Exception("no sound blocks");
        if (layout != null) { layout.Channels = channels; layout.Rate = rate; layout.Samples = at; if (layout.Parts.Sum() != at) throw new Exception("the parts have a different length"); }
        return list;
    }

    public static Layout Look(byte[] d, int offset = 0) { var l = new Layout(); Blocks(d, offset, l); return l; }

    // An empty (silent) file laid out exactly the way the game's own files are.
    public static byte[] Blank(int channels, int rate, IEnumerable<long> parts)
    {
        var o = new MemoryStream(); void W(uint v) { o.WriteByte((byte)(v >> 24)); o.WriteByte((byte)(v >> 16)); o.WriteByte((byte)(v >> 8)); o.WriteByte((byte)v); }
        foreach (long part in parts)
        {
            W(0x4800000C); W((uint)(0x14 << 24 | channels - 1 << 18 | rate)); W(0x40000000u | (uint)part);
            int full = ((rate / 5 + 127) / 128 + 1) * 128; // as in every music file of the game
            for (long left = part; left > 0; left -= full) { int n = (int)Math.Min(left, full), bytes = (n + 127) / 128 * 76 * channels; W(0x44000000u | (uint)(8 + bytes)); W((uint)n); o.Write(new byte[bytes], 0, bytes); }
            W(0x45000004);
        }
        return o.ToArray();
    }

    static double Loudness(short[] s) { double t = 0; long n = 0; for (int i = 0; i < s.Length; i += 7) { t += (double)s[i] * s[i]; n++; } return Math.Sqrt(t / Math.Max(1, n)); }

    // The user's song as an endless signal: it starts again with a short crossfade when it runs out.
    public sealed class Song
    {
        readonly short[] pcm; readonly long period; readonly int blend; public readonly double Loud; public readonly int Rate; public readonly long Length;
        public Song(short[] pcm, int rate) { this.pcm = pcm; Rate = rate; Length = pcm.Length / 2; blend = rate / 2; period = Length - blend; Loud = Loudness(pcm); }
        public double At(long t, int c)
        {
            if (t < 0) return 0; long u = t % period; double v = pcm[u * 2 + c];
            if (t >= period && u < blend) { double w = u / (double)blend; v = v * w + pcm[(period + u) * 2 + c] * (1 - w); }
            return v;
        }
    }

    static double Limit(double v) { double a = Math.Abs(v); return a <= 24000 ? v : Math.Sign(v) * (24000 + 8000 * Math.Tanh((a - 24000) / 8000)); }

    // What plays at sample t of a file: short fades at both ends of a piece, and repeats that join without a gap.
    static double Mix(Song song, Piece p, long t, long shift, int c)
    {
        long n = p.End - p.Start; double fadeIn = Math.Min(song.Rate * 0.05, n * 0.05), fadeOut = Math.Min(song.Rate * 1.5, n * 0.15);
        double v = song.At(t + shift, c) * Math.Min(1, (t - p.Start + 1) / fadeIn);
        if (p.LoopEnd <= p.Loop) return v * Math.Min(1, (p.End - t) / fadeOut);
        if (t >= p.LoopEnd) return song.At(t - p.LoopEnd + p.Loop + shift, c) * ((p.End - t) / (double)(p.End - p.LoopEnd)); // the ending after the repeats
        double blend = Math.Min(song.Rate, (p.LoopEnd - p.Loop) / 4.0), w = (t - (p.LoopEnd - blend)) / blend;
        return w <= 0 ? v : v * Math.Cos(w * Math.PI / 2) + song.At(t - p.LoopEnd + p.Loop + shift, c) * Math.Sin(w * Math.PI / 2);
    }

    // Replaces the sound inside d. start: position in the song (samples) at the start of the file. song null: silence.
    // loudness: of the original. Returns the matched quality in dB.
    public static double Fill(byte[] d, int offset, IList<Piece> pieces, Song song, long start, double volume, double loudness)
    {
        var blocks = Blocks(d, offset); double gain = song == null ? 0 : Math.Max(0.1, Math.Min(4, loudness / Math.Max(1, song.Loud))) * volume;
        double signal = 0, noise = 0; var gate = new object();
        Parallel.ForEach(blocks, b =>
        {
            double sig = 0, err = 0; var want = new short[128]; var got = new short[128]; var piece = pieces.LastOrDefault(x => x.Start <= b.First) ?? pieces[0];
            for (int f = 0; f * 128 < b.Samples; f++) for (int c = 0; c < b.Channels; c++)
            {
                for (int i = 0; i < 128; i++) { long t = b.First + f * 128 + i; want[i] = song == null || t >= b.First + b.Samples ? (short)0 : (short)Limit(Mix(song, piece, t, start, c & 1) * gain); }
                int o = b.At + (f * b.Channels + c) * 76; Encode(want, d, o); DecodeFrame(d, o, got, 0);
                for (int i = 0; i < 128; i++) { sig += (double)want[i] * want[i]; double e = want[i] - got[i]; err += e * e; }
            }
            lock (gate) { signal += sig; noise += err; }
        });
        return signal == 0 ? 99 : 10 * Math.Log10(signal / Math.Max(1, noise));
    }

    static readonly int[] C1 = { 0, 240, 460, 392 }, C2 = { 0, 0, -208, -220 };

    static void Encode(short[] s, byte[] d, int o)
    {
        for (int k = 0; k < 4; k++)
        {
            int b = k * 32, s0 = Math.Min(32752, (s[b] + 8) >> 4 << 4), s1 = Math.Min(32752, (s[b + 1] + 8) >> 4 << 4);
            long best = long.MaxValue; int bestC = 0, bestS = 0; var bestN = new int[30]; var n = new int[30];
            for (int c = 0; c < 4; c++)
            {
                int peak = 1; for (int i = 2; i < 32; i++) peak = Math.Max(peak, Math.Abs(s[b + i] - (s[b + i - 1] * C1[c] + s[b + i - 2] * C2[c] >> 8)));
                int fit = 0; while (fit < 12 && 7 << 12 - fit - 1 >= peak) fit++;
                for (int shift = Math.Max(0, fit - 1); shift <= Math.Min(12, fit + 1); shift++)
                {
                    int p1 = s1, p2 = s0; long e = 0;
                    for (int i = 2; i < 32 && e < best; i++)
                    {
                        int pred = p1 * C1[c] + p2 * C2[c] + 128, step = 20 - shift, q = Math.Max(-8, Math.Min(7, (((s[b + i] << 8) - pred) + (1 << step - 1)) >> step)), v = pred + (q << step) >> 8;
                        while (v > 32767) v = pred + (--q << step) >> 8; while (v < -32768) v = pred + (++q << step) >> 8;
                        n[i - 2] = q; long x = s[b + i] - v; e += x * x; p2 = p1; p1 = v;
                    }
                    if (e < best) { best = e; bestC = c; bestS = shift; Array.Copy(n, bestN, 30); }
                }
            }
            d[o + k * 4] = (byte)(s0 & 0xF0 | bestC); d[o + k * 4 + 1] = (byte)(s0 >> 8); d[o + k * 4 + 2] = (byte)(s1 & 0xF0 | bestS); d[o + k * 4 + 3] = (byte)(s1 >> 8);
            for (int r = 0; r < 15; r++) d[o + 16 + k + r * 4] = (byte)((bestN[r * 2] & 15) << 4 | bestN[r * 2 + 1] & 15);
        }
    }

    static void DecodeFrame(byte[] d, int o, short[] s, int at)
    {
        for (int k = 0; k < 4; k++, at += 32)
        {
            int h = o + k * 4, c = d[h] & 15, shift = d[h + 2] & 15; s[at] = (short)(d[h] & 0xF0 | d[h + 1] << 8); s[at + 1] = (short)(d[h + 2] & 0xF0 | d[h + 3] << 8);
            for (int i = 2; i < 32; i++) { int x = d[o + 16 + k + (i - 2) / 2 * 4], q = (i & 1) == 0 ? x >> 4 : x & 15; if (q > 7) q -= 16; s[at + i] = (short)Math.Max(-32768, Math.Min(32767, s[at + i - 1] * C1[c & 3] + s[at + i - 2] * C2[c & 3] + (q << 20 - shift) + 128 >> 8)); }
        }
    }

    // How loud the original is, from every fifth frame.
    public static double LoudnessOf(byte[] d, int offset)
    {
        var o = new List<short>(); var frame = new short[128];
        foreach (var b in Blocks(d, offset)) for (int f = 0; f < (b.Samples + 127) / 128 * b.Channels; f += 5) { DecodeFrame(d, b.At + f * 76, frame, 0); o.AddRange(frame); }
        return Loudness(o.ToArray());
    }

    // All channels, interleaved.
    public static short[] Decode(byte[] d, int offset)
    {
        var blocks = Blocks(d, offset); int ch = blocks[0].Channels; var o = new short[blocks.Sum(b => (long)b.Samples) * ch]; var frame = new short[128];
        foreach (var b in blocks) for (int f = 0; f * 128 < b.Samples; f++) for (int c = 0; c < ch; c++)
        {
            DecodeFrame(d, b.At + (f * ch + c) * 76, frame, 0);
            for (int i = 0; i < 128 && f * 128 + i < b.Samples; i++) o[(b.First + f * 128 + i) * ch + c] = frame[i];
        }
        return o;
    }
}
