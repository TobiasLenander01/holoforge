// Lets the user replace or recolour the pictures on the map's models. A picture keeps its size, format and streaming layout.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// The header of a game texture (132 bytes), kept as raw bytes so that nothing unknown gets lost.
sealed class TexFile
{
    public readonly EbxAssetEntry Asset; public readonly ResAssetEntry Res; public readonly byte[] Head;
    static readonly Dictionary<int, string> formats = new Dictionary<int, string>();

    public TexFile(EbxAssetEntry asset)
    {
        Asset = asset; Res = Game.Am.GetResEntry(asset.Name.ToLower());
        if (Res == null) { dynamic root = Game.Am.GetEbx(asset, true).RootObject; if (Game.Has(root, "Resource")) Res = Game.Am.GetResEntry((ulong)root.Resource); }
        if (Res == null || Res.ResType != (uint)ResourceType.Texture) throw new Exception(asset.Name + " is not a picture.");
        Head = Game.ReadAll(Game.Am.GetRes(Res)); if (Head.Length != 132) throw new Exception("This picture has an unknown layout: " + asset.Name);
    }

    int U16(int p) => BitConverter.ToUInt16(Head, p);
    public int Type => BitConverter.ToInt32(Head, 8);
    public int Flags => U16(20); public int W => U16(22); public int H => U16(24); public int Slices => Math.Max(1, U16(28)); public int Mips => Head[30]; public int FirstMip => Head[31];
    public Guid Chunk { get { var b = new byte[16]; Buffer.BlockCopy(Head, 32, b, 0, 16); return new Guid(b); } }
    public int MipSize(int i) => BitConverter.ToInt32(Head, 48 + i * 4);
    public int ChunkSize => BitConverter.ToInt32(Head, 108);
    public string Format { get { int f = BitConverter.ToInt32(Head, 12); if (!formats.TryGetValue(f, out var s)) formats[f] = s = Enum.Parse(TypeLibrary.GetType("RenderFormat"), f.ToString()).ToString().Replace("RenderFormat_", ""); return s; } }
    public string Kind => Codec.Kind(Format);
    public bool Srgb => Format.EndsWith("SRGB") || (Flags & 2) != 0;
    public (int w, int h) Mip(int i) => (Math.Max(1, W >> i), Math.Max(1, H >> i));

    // Why the picture can't be replaced, or null.
    public string Why()
    {
        if (Type == 1 || Type == 6) return "it is a surroundings picture with six sides";
        if (Type != 0 || Slices != 1) return "it holds several pictures in layers";
        if (Kind == null) return "its format can only be shown";
        if ((Flags & ~3) != 0) return "it is loaded in a special way";
        long sum = 0; for (int i = 0; i < Mips; i++) { var (w, h) = Mip(i); if (Codec.Size(Kind, w, h) != MipSize(i)) return "its layout is not known"; sum += MipSize(i); }
        return sum != ChunkSize || Mips == 0 || FirstMip >= Mips ? "its layout is not known" : Game.Am.GetChunkEntry(Chunk) == null ? "its data is missing" : null;
    }

    public byte[] Data() => Game.ReadAll(Game.Am.GetChunk(Game.Am.GetChunkEntry(Chunk)));
    public Pic Read(int mip = 0, byte[] data = null) { int at = 0; for (int i = 0; i < mip; i++) at += MipSize(i); var (w, h) = Mip(mip); return Codec.Decode(Kind, data ?? Data(), w, h, at); }

    // What each channel holds, from the game's naming habit: _CS = colour + smoothness, _NAM = normal (2 channels) + ambient occlusion + metal.
    public string Channels => ChannelsOf(Asset.Name);
    public static string ChannelsOf(string name)
    {
// A last letter after a number is a variant: "..._CS_01_A".
        var m = Regex.Match(name, @"_(RGBA|RGB|[CDNEAMSOWHRL]{2,5}|[CDNEMOSR])(?:_\d+)?(?:(?<=\d)_[A-Za-z])?$"); if (!m.Success) m = Regex.Match(name, @"_(RGBA|RGB|[CDNEAMSOWHRL]{2,5})_[A-Za-z]+$"); if (!m.Success) return "";
        string s = m.Groups[1].Value; if (s[0] == 'R') return s == "RGBA" ? "1234" : s == "RGB" ? "123" : s;
        s = s.Replace("AO", "O"); var o = new StringBuilder(); foreach (char ch in s) o.Append(ch, ch == 'C' || ch == 'D' || ch == 'E' ? 3 : ch == 'N' ? 2 : 1);
        s = o.ToString().Replace('D', 'C'); return s.Length <= 4 ? s : "";
    }

    // Header and chunk for new contents. The game loads only the small mips with the map and streams the rest, so it needs to know where they start in the packed data.
    // Used for new pictures too: then the chunk is already in the manager.
    public static void Store(byte[] head, byte[] data, ResAssetEntry owner)
    {
        var am = Game.Am; var b = new byte[16]; Buffer.BlockCopy(head, 32, b, 0, 16); var id = new Guid(b); int mips = head[30], first = head[31]; long mip0 = BitConverter.ToUInt32(head, 48), mip1 = BitConverter.ToUInt32(head, 52);
        if (!am.ModifyChunk(id, data)) throw new Exception("A game file could not be replaced.");
        var chunk = am.GetChunkEntry(id); var made = chunk.ModifiedEntry; uint skipped = 0; for (int i = 0; i < first; i++) skipped += BitConverter.ToUInt32(head, 48 + i * 4);
        var (one, two, starts) = Offsets(made.Data, mip0, mip1); if (mips <= 1) one = two = 0;
        made.LogicalOffset = skipped; made.LogicalSize = (uint)data.Length - skipped; made.FirstMip = first;
        made.RangeStart = starts[skipped / 0x10000 * 0x10000]; made.RangeEnd = (uint)made.Data.Length; made.IsDirty = true;
        BitConverter.GetBytes(one).CopyTo(head, 0); BitConverter.GetBytes(two).CopyTo(head, 4);
        owner.LinkAsset(chunk);
    }

    // Packed data is a row of blocks of at most 64 KB each. Gives the packed position after mip 0, after mip 1 and of every block.
    public static (uint one, uint two, Dictionary<long, uint> starts) Offsets(byte[] packed, long mip0, long mip1)
    {
        long real = 0; int p = 0; uint one = 0, two = 0; var starts = new Dictionary<long, uint>();
        while (p < packed.Length)
        {
            starts[real] = (uint)p; int size = packed[p] << 24 | packed[p + 1] << 16 | packed[p + 2] << 8 | packed[p + 3], length = (packed[p + 5] & 0xF) << 16 | packed[p + 6] << 8 | packed[p + 7];
            real += size & 0xFFFFFF; p += 8 + length;
            if (real == mip0) one = two = (uint)p; else if (real == mip0 + mip1) two = (uint)p;
        }
        return (one, two, starts);
    }
}

sealed class TexturesFeature : Feature
{
    public override string Key => "textures";
    static AssetManager Am => Game.Am;

    sealed class Use { public List<List<(string, Guid)>> materials; public bool main; public readonly HashSet<Guid> extra = new HashSet<Guid>(); }

    static string RoleOf(string parameter, TexFile t)
    {
        string channels = t.Channels == "" && t.Srgb ? "CCC" : t.Channels;
        string p = parameter.ToLower();
        if (p.Contains("detail") || p.Contains("breakup") || p.Contains("tiling")) return "detail";
        if (p.Contains("emissive") && !p.Contains("normal") || channels.StartsWith("E")) return "glow";
        if (channels.StartsWith("C") || Regex.IsMatch(p, "basecolou?r|diffuse|albedo|^_?cs$|^_?c$")) return "color";
        if (channels.StartsWith("N") || p.Contains("normal")) return "normal";
        return "mask";
    }

    public override object Import(ImportContext c)
    {
        var used = new Dictionary<Guid, Use>();
        foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Any(c.bundles.Contains)))
            foreach (dynamic entry in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
            {
                EbxAssetEntry mesh = Game.Target(entry.Mesh); if (mesh == null) continue; bool main = (uint)entry.VariationAssetNameHash == 0;
                var materials = new List<List<(string, Guid)>>();
                foreach (dynamic m in entry.Materials) { var l = new List<(string, Guid)>(); foreach (dynamic p in m.TextureParameters) if (p.Value.Type == PointerRefType.External) l.Add(((string)p.ParameterName, (Guid)p.Value.External.FileGuid)); materials.Add(l); }
                if (!used.TryGetValue(mesh.Guid, out var u)) used[mesh.Guid] = u = new Use();
                if (u.materials == null || main) { if (u.materials != null && !u.main) foreach (var x in u.materials.SelectMany(l => l)) u.extra.Add(x.Item2); u.materials = materials; u.main = main; }
                else foreach (var x in materials.SelectMany(l => l)) u.extra.Add(x.Item2);
            }

        var parameters = new List<string>(); var ids = new Dictionary<Guid, int>(); var list = new List<Dictionary<string, object>>(); var maps = new List<string>(); string own = Place(c.level.Name);
        int Parameter(string n) { int i = parameters.IndexOf(n); if (i < 0) { i = parameters.Count; parameters.Add(n); } return i; }
        int Texture(Guid id, string parameter)
        {
            if (ids.TryGetValue(id, out int i)) return i;
            ids[id] = -1; var e = Am.GetEbxEntry(id); if (e == null) return -1;
            TexFile t; try { t = new TexFile(e); } catch (Exception) { return -1; }
            var o = new Dictionary<string, object> { ["name"] = e.Name, ["w"] = t.W, ["h"] = t.H, ["format"] = t.Format, ["channels"] = t.Channels, ["role"] = RoleOf(parameter, t), ["preview"] = c.previews.TryGetValue(id, out int p) ? p : -1, ["uses"] = 0 };
            var places = e.Bundles.Select(b => Place(Am.GetBundleEntry(b).Name)).Where(x => x != own).Distinct().ToList();
            var at = places.Where(x => x != "").Select(x => { int k = maps.IndexOf(x); if (k < 0) { k = maps.Count; maps.Add(x); } return k; }).ToList(); if (at.Count > 0) o["maps"] = at; if (places.Contains("")) o["shared"] = true;
            string why = t.Why(); if (why != null) o["why"] = why;
            list.Add(o); return ids[id] = list.Count - 1;
        }

        var meshes = new List<object>(); bool any = false; var names = new Dictionary<uint, string>(); foreach (string n in used.Values.SelectMany(u => u.materials).SelectMany(l => l).Select(x => x.Item1).Distinct()) names[Depot.Hash(n)] = n;
        foreach (var m in c.scene.meshes)
        {
            var e = Am.GetEbxEntry(m.name); Use u = null; if (e != null) used.TryGetValue(e.Guid, out u);
            if (m.slots != null && e != null)
            {
                if (u == null) used[e.Guid] = u = new Use { materials = new List<List<(string, Guid)>>() };
                foreach (var x in m.slots) { while (u.materials.Count <= x.Key) u.materials.Add(new List<(string, Guid)>()); if (u.materials[x.Key].Count == 0) u.materials[x.Key] = x.Value.Select(y => (names.TryGetValue(y.Item1, out var n) ? n : "", y.Item2)).ToList(); }
            }
            if (u == null) { meshes.Add(0); continue; }
            var rows = u.materials.Select(l => l.SelectMany(x => new[] { Parameter(x.Item1), Texture(x.Item2, x.Item1) }).ToArray()).ToList(); any = true;
            var extra = u.extra.Except(u.materials.SelectMany(l => l).Select(x => x.Item2)).Select(x => Texture(x, "")).Where(x => x >= 0).ToArray();
            meshes.Add(extra.Length > 0 ? (object)new { m = rows, v = extra } : new { m = rows });
        }
        // The ground's textures are in the shader settings of its layers.
        var ground = new SortedSet<int>();
        var terrains = Am.EnumerateEbx("TerrainData").Select(e => e.Name.ToLower()).Where(n => n.StartsWith(c.home)).Select(n => n.Substring(0, n.LastIndexOf('/') + 1)).ToList();
        foreach (var r in Am.EnumerateRes((uint)ResourceType.ShaderBlockDepot).Where(r => terrains.Any(r.Name.StartsWith)))
        {
            Depot d; try { d = new Depot(Game.ReadAll(Am.GetRes(r)), r.ResMeta); } catch (Exception) { continue; }
            foreach (var x in d.Blocks.SelectMany(b => b.values).Where(v => v.type == Depot.Texture)) { Guid file = c.TextureFile(d.GuidAt(x.at)); if (file == Guid.Empty) continue; c.Preview(file); int i = Texture(file, names.TryGetValue(x.name, out var n) ? n : ""); if (i >= 0) { ground.Add(i); if (c.previews.TryGetValue(file, out int p)) list[i]["preview"] = p; } }
        }
        foreach (var u in used.Values) foreach (var id in u.materials.SelectMany(l => l).Select(x => x.Item2).Concat(u.extra).Distinct()) if (ids.TryGetValue(id, out int i) && i >= 0) list[i]["uses"] = (int)list[i]["uses"] + 1;
        return any || ground.Count > 0 ? new { parameters, maps, list, meshes, ground } : null;
    }

    // "win32/S7/Levels/Kashyyyk_02/Content" -> "Kashyyyk_02"; "" for files that belong to no map.
    static string Place(string name) { var m = Regex.Match(name, @"(?:^|/)levels/(?:mp/|sp/|coop/)?([^/]+)", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value.ToLower() : ""; }

    sealed class Adjust { public float brightness = 1, contrast = 1, saturation = 1; public float[] tint; }
    sealed class Change { public string file, use; public bool flipGreen; public Adjust adjust; }

    public override void Export(ExportContext c, JToken edits)
    {
        int done = 0; var pictures = new Dictionary<string, Pic>(); var changes = edits.ToObject<Dictionary<string, Change>>();
        foreach (var e in changes)
        {
            string name = e.Key.Substring(e.Key.LastIndexOf('/') + 1); var asset = Am.GetEbxEntry(e.Key) ?? throw new Exception($"The picture {name} is not in the game.");
            var t = new TexFile(asset); string why = t.Why(); if (why != null) throw new Exception($"{name} cannot be replaced: {why}."); var change = e.Value;
            if (change == null || (change.file == null && change.adjust == null && !change.flipGreen)) continue;
            Game.Progress(25 + 40 * done / changes.Count, "Preparing " + name);
            Pic user = null; if (change.file != null && !pictures.TryGetValue(change.file, out user)) pictures[change.file] = user = Pic.Load(c.UserFile(change.file));
            Apply(c, t, user, change); done++;
        }
        if (done > 0) c.Note(done == 1 ? "1 texture replaced" : done + " textures replaced");
    }

    static void Apply(ExportContext c, TexFile t, Pic user, Change change)
    {
        byte[] before = t.Data(); var original = t.Read(0, before); string role = RoleOf("", t), kind = t.Kind;
        var pic = original;
        if (user != null)
        {
            // Without a wish, only the part a normal picture has is replaced: colour, or the two directions of a normal map. The rest (shine, metal...) stays.
            string use = change.use ?? (role == "normal" ? "rg" : role == "color" || role == "glow" ? "rgb" : user.HasAlpha ? "rgba" : "rgb");
            if (use.Length == 0 || use.Any(x => "rgba".IndexOf(x) < 0)) throw new Exception("The list of picture channels is not valid.");
            var fit = user.Resize(t.W, t.H, t.Srgb); var set = use.Select(x => "rgba".IndexOf(x)).ToArray();
            pic = new Pic(t.W, t.H, (byte[])original.Px.Clone()); for (int i = 0; i < pic.Px.Length; i += 4) foreach (int k in set) pic.Px[i + k] = fit.Px[i + k];
        }
        if (change.flipGreen) pic = pic.Map((p, i) => p[i + 1] = (byte)(255 - p[i + 1]));
        if (t.Channels == "NN" && (user != null || change.flipGreen)) pic = pic.Map((p, i) => p[i + 2] = Codec.Blue(p[i], p[i + 1]));
        if (change.adjust != null && (role == "normal" || t.Channels.StartsWith("N"))) throw new Exception($"{t.Asset.Name.Substring(t.Asset.Name.LastIndexOf('/') + 1)} holds surface bumps, not colours. Replace it with a normal map instead.");
        if (change.adjust != null) pic = Recolour(pic, change.adjust);

        var mips = new List<Pic> { pic }; for (int i = 1; i < t.Mips; i++) { var (w, h) = t.Mip(i); mips.Add(mips[i - 1].Resize(w, h, t.Srgb)); }
        var parts = Codec.Encode(kind, mips); var data = parts.SelectMany(p => p).ToArray(); if (data.Length != before.Length) throw new Exception("A replaced picture has the wrong size.");
        Codec.Check(kind, data, pic);
        var head = (byte[])t.Head.Clone(); TexFile.Store(head, data, t.Res); c.Res(t.Res.Name, head); c.AddedChunk(t.Chunk, data);
        c.ReplacedTextures.Add(t.Asset.Guid);
    }

    // The same steps, in the same order, as adjustPixel in textures.js.
    static Pic Recolour(Pic pic, Adjust a)
    {
        var tint = a.tint ?? new[] { 1f, 1f, 1f }; if (tint.Length != 3 || tint.Concat(new[] { a.brightness, a.contrast, a.saturation }).Any(v => float.IsNaN(v) || v < 0 || v > 4)) throw new Exception("A colour change is out of range.");
        return pic.Map((p, i) =>
        {
            float r = p[i] / 255f, g = p[i + 1] / 255f, b = p[i + 2] / 255f, y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            for (int k = 0; k < 3; k++) { float v = k == 0 ? r : k == 1 ? g : b; v = y + (v - y) * a.saturation; v = ((v - 0.5f) * a.contrast + 0.5f) * a.brightness * tint[k]; p[i + k] = (byte)(Math.Max(0, Math.Min(1, v)) * 255 + 0.5f); }
        });
    }

    public static string FileName(string asset) => ((uint)Fnv1.HashString(asset.ToLower())).ToString("x8");

    // textures preview <out folder> <asset,...> [largest side, 1024]: <hash>.png, plus <hash>-a.png when the fourth channel holds something.
    public override void Command(string[] a)
    {
        if (a.Length < 3 || a[0] != "preview") throw new Exception("Usage: textures preview <out folder> <asset,...> [size]");
        int limit = a.Length > 3 ? int.Parse(a[3]) : 1024; Directory.CreateDirectory(a[1]); var made = new Dictionary<string, object>(); string list = Path.Combine(a[1], "previews.json");
        if (File.Exists(list)) try { foreach (var p in Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(list))) made[p.Key] = p.Value; } catch (JsonException) { } // pictures made earlier stay listed
        foreach (string name in a[2].Split(','))
        {
            try
            {
                var t = new TexFile(Am.GetEbxEntry(name) ?? throw new Exception("Not in the game.")); if (t.Kind == null) throw new Exception("This format can't be shown.");
                int mip = 0; while (mip < t.Mips - 1 && Math.Max(t.W, t.H) >> mip > limit) mip++;
                int at = 0; for (int i = 0; i < mip; i++) at += t.MipSize(i) * t.Slices; var (w, h) = t.Mip(mip); var pic = Codec.Decode(t.Kind, t.Data(), w, h, at); string file = FileName(name); bool alpha = pic.HasAlpha;
                if (alpha) pic.Map((p, i) => { p[i] = p[i + 1] = p[i + 2] = p[i + 3]; p[i + 3] = 255; }).Save(Path.Combine(a[1], file + "-a.png"));
                pic.Map((p, i) => p[i + 3] = 255).Save(Path.Combine(a[1], file + ".png")); made[name] = new { file, w, h, alpha, channels = t.Channels };
            }
            catch (Exception e) { made[name] = new { error = e.Message }; }
        }
        File.WriteAllText(list, JsonConvert.SerializeObject(made)); Game.Progress(100, made.Count + " pictures");
    }
}
