// Frosty compresses files piece by piece, one after the other. Every piece stands on its own, so here they are done at the same time, with the same result.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Frosty.Core;
using FrostySdk;
using FrostySdk.Managers;

static class Packing
{
    const int Piece = 0x10000;

    static byte[] Compress(byte[] raw)
    {
        if (raw.Length <= Piece * 4) return Utils.CompressFile(raw);
        var parts = new byte[(raw.Length + Piece - 1) / Piece][];
        Parallel.For(0, parts.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, i => { var part = new byte[Math.Min(Piece, raw.Length - i * Piece)]; Buffer.BlockCopy(raw, i * Piece, part, 0, part.Length); parts[i] = Utils.CompressFile(part); });
        // When one piece doesn't get smaller, Frosty leaves the whole file as it is. Byte 5 of a piece tells how it is packed.
        if (parts.Any(p => p[5] >> 4 == 7 && p[4] == 0)) return Utils.CompressFile(raw);
        var all = new byte[parts.Sum(p => (long)p.Length)]; int at = 0; foreach (var p in parts) { Buffer.BlockCopy(p, 0, all, at, p.Length); at += p.Length; } return all;
    }

    static void Put(ResAssetEntry e, byte[] raw) { e.ModifiedEntry.Data = Compress(raw); e.ModifiedEntry.OriginalSize = raw.Length; e.ModifiedEntry.Sha1 = Utils.GenerateSha1(e.ModifiedEntry.Data); }

    public static ResAssetEntry AddRes(string name, ResourceType type, byte[] meta, byte[] raw, params int[] bundles) { if (type == ResourceType.SwfMovie) return App.AssetManager.AddRes(name, type, meta, raw, bundles); var e = App.AssetManager.AddRes(name, type, meta, new byte[0], bundles); Put(e, raw); return e; }
    public static void ModifyRes(string name, byte[] raw, byte[] meta) { var e = App.AssetManager.GetResEntry(name); if (e == null || e.ResType == (uint)ResourceType.SwfMovie) { App.AssetManager.ModifyRes(name, raw, meta); return; } App.AssetManager.ModifyRes(name, new byte[0], meta); Put(e, raw); }

    public static bool Same(byte[] a, byte[] b) { if (a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }
}
