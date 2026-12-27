using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Frosty.Hash;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json.Linq;

// The planet of a map: the picture in the menu (a round portrait in a square texture, light already painted in) and the movie on the loading screen.
sealed class PlanetFeature : Feature
{
    static AssetManager Am => Game.Am;
    public override string Key => "planet";
    const string Preview = "planet.bin";
    const float Most = 10; // of a colour or strength

    // ---------- finding the planet ----------

    // One of the two round shapes: the planet itself or its atmosphere.
    sealed class Shape { public EbxAssetEntry texture, look; public ResAssetEntry shader; public Dictionary<string, int> values = new Dictionary<string, int>(); public byte[] data; }
    sealed class Found { public string prefab; public Shape planet, air; public EbxAssetEntry movie; }
    static readonly string[] Settings = { "EmissiveColor", "Opacity", "EmissiveIntensityScale" };
    static uint Hash(string s) => (uint)Fnv1.HashString(s.ToLower());

    // level name -> name of its loading movie. The game has this list as plain names.
    static Dictionary<string, string> MovieNames()
    {
        var list = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var e = Am.GetEbxEntry("UI/Configuration/WSUILoadingScreenSettings"); if (e == null) return list;
        foreach (dynamic row in ((dynamic)Am.GetEbx(e, true).RootObject).MPLoadLevelScreenOverrides) if ((string)row.LevelName != "" && (string)row.GameModeName == "") list[(string)row.LevelName] = (string)row.MovieName;
        return list;
    }

    // level name -> the planet's prefab in the menu.
    static Dictionary<string, EbxAssetEntry> Prefabs(Dictionary<string, string> movies)
    {
        var byName = new Dictionary<string, EbxAssetEntry>(StringComparer.OrdinalIgnoreCase); const string start = "PF_PlanetFrontend";
        foreach (var e in Am.EnumerateEbx("SpatialPrefabBlueprint")) if (e.Filename.StartsWith(start) && e.Filename.EndsWith("_01")) byName[e.Filename.Substring(start.Length, e.Filename.Length - start.Length - 3)] = e;
        var list = new Dictionary<string, EbxAssetEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Am.EnumerateEbx("LevelInformationAsset"))
        {
            dynamic info = Am.GetEbx(e, true).RootObject; EbxAssetEntry planet = Game.Target(info.Planet); string level = info.LevelId; if (planet == null || level == "") continue;
            string other = movies.TryGetValue(level, out var m) ? m.Substring(m.LastIndexOf('/') + 1).Replace("Planet_", "").Split('_')[0] : "";
            if (byName.TryGetValue(planet.Filename, out var prefab) || byName.TryGetValue(other, out prefab)) list[level] = prefab;
        }
        return list;
    }

    static Found Find(string level, Dictionary<string, EbxAssetEntry> prefabs, Dictionary<string, string> movies)
    {
        var f = new Found(); if (movies.TryGetValue(level, out var movie)) f.movie = Am.GetEbxEntry(movie);
        if (!prefabs.TryGetValue(level, out var prefab)) return f.movie == null ? null : f;
        f.prefab = prefab.Name; var table = Am.EnumerateEbx("MeshVariationDatabase").FirstOrDefault(e => e.Name.StartsWith("levels/frontend/holograms/", StringComparison.OrdinalIgnoreCase)); if (table == null) return f; dynamic looks = Am.GetEbx(table, true).RootObject;
        foreach (dynamic o in Am.GetEbx(prefab, true).Objects)
        {
            if (((object)o).GetType().Name != "ObjectReferenceObjectData") continue; EbxAssetEntry blueprint = Game.Target(o.Blueprint), look = Game.Target(o.ObjectVariation); if (blueprint == null || blueprint.Name.Contains("Rings")) continue;
            var mesh = blueprint.EnumerateDependencies().Select(g => Am.GetEbxEntry(g)).FirstOrDefault(e => e != null && e.Type.EndsWith("MeshAsset")); if (mesh == null) continue; uint variation = look == null ? 0 : Hash(look.Name);
            var s = new Shape { look = look }; foreach (dynamic entry in looks.Entries) if ((uint)entry.VariationAssetNameHash == variation && Game.Target(entry.Mesh) == mesh) foreach (dynamic material in entry.Materials) foreach (dynamic t in material.TextureParameters) s.texture = s.texture ?? Game.Target(t.Value);
            if (s.texture != null && !s.texture.Filename.StartsWith("T_Planet")) s.texture = null; // a plain grey the whole game uses
            s.shader = Am.GetResEntry(look == null ? mesh.Name.ToLower() + "_mesh/blocks" : look.Name.ToLower() + "/" + mesh.Filename.ToLower() + "_" + Hash(mesh.Name) + "/shaderblocks_variation/blocks");
            if (s.shader != null) { s.data = Game.ReadAll(Am.GetRes(s.shader)); s.values = Values(s.data, s.shader.ResMeta); }
            if (blueprint.Filename.Contains("Atmosphere")) f.air = s; else f.planet = s;
        }
        return f;
    }

    // Shader settings: a list of blocks (position, kind); kind 1 holds the values a look has. Gives the position of each value we know.
    static Dictionary<string, int> Values(byte[] d, byte[] meta)
    {
        var found = new Dictionary<string, int>(); int n = BitConverter.ToInt32(meta, 12);
        for (int i = 0; i < n; i++)
        {
            if (BitConverter.ToInt32(d, i * 16 + 8) != 1) continue; int p = BitConverter.ToInt32(d, BitConverter.ToInt32(d, i * 16) + 8), count = BitConverter.ToInt32(d, p); p += 4;
            for (int k = 0; k < count; k++)
            {
                uint type = BitConverter.ToUInt32(d, p + 8), name = (uint)(BitConverter.ToUInt16(d, p + 14) << 16 | BitConverter.ToUInt16(d, p + 6)); int size = type == 0xad0abfd3 ? 16 : BitConverter.ToInt32(d, p + 16);
                var known = Settings.FirstOrDefault(s => Hash(s) == name); if (known != null && size == 16) found[known] = p + 20; p += 20 + size;
            }
        }
        return found;
    }
    static float[] Get(Shape s, string name, int n) => s != null && s.values.TryGetValue(name, out int at) ? Enumerable.Range(0, n).Select(i => (float)Math.Round(BitConverter.ToSingle(s.data, at + i * 4), 4)).ToArray() : null;

    static (Texture t, ResAssetEntry res) Open(EbxAssetEntry e) { dynamic root = Am.GetEbx(e, true).RootObject; ResAssetEntry res = Am.GetResEntry((ulong)root.Resource); return (Am.GetResAs<Texture>(res), res); }
    static bool Fits(Texture t) => t.Type == TextureType.TT_2d && t.SliceCount == 1 && t.FirstMip == 0 && Bc.Supported(t.PixelFormat) && t.ChunkSize == t.MipSizes.Take(t.MipCount).Sum(s => s) && t.Data.Length == t.ChunkSize && t.MipSizes[0] == Bc.MipSize(t.PixelFormat, t.Width, t.Height);

    // Most planets are fully opaque with black around them. Where the alpha is used it cuts the shape out.
    static bool Cut(byte[] rgba) { int clear = 0; for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] < 128) clear++; return clear > rgba.Length / 400; }

    // ---------- import ----------

    public override object Import(ImportContext c)
    {
        var movies = MovieNames(); var prefabs = Prefabs(movies); string level = c.level.Name; var f = Find(level, prefabs, movies); if (f == null) return null;
        var bytes = new MemoryStream(); object texture = null, air = null, movie = null; string name = "", film = movies.TryGetValue(level, out var n) ? n : "";
        object Picture(Shape s, bool planet)
        {
            var (t, _) = Open(s.texture); if (!Fits(t)) return null; byte[] all = Game.ReadAll(t.Data); int at = 0, w = t.Width, h = t.Height, m = 0; while (w > (planet ? 1024 : 512)) { at += (int)t.MipSizes[m++]; w /= 2; h /= 2; }
            int offset = (int)bytes.Length; bytes.Write(all, at, (int)t.MipSizes[m]);
            return new { name = s.texture.Name, width = (int)t.Width, height = (int)t.Height, format = t.PixelFormat, mips = (int)t.MipCount, cut = planet && Cut(Bc.Decode(t.PixelFormat, all, 0, t.Width, t.Height)), preview = new { file = Preview, offset, size = (int)t.MipSizes[m], width = w, height = h } };
        }
        if (f.planet?.texture != null) texture = Picture(f.planet, true); if (f.air?.texture != null) air = Picture(f.air, false);
        if (f.movie != null)
        {
            dynamic root = Am.GetEbx(f.movie, true).RootObject; var data = Game.ReadAll(Am.GetChunk(Am.GetChunkEntry((Guid)root.ChunkGuid))); var v = Film.Read(data);
            movie = new { name = f.movie.Name, chunk = (Guid)root.ChunkGuid, codec = v.codec, v.width, v.height, v.fps, seconds = v.seconds, kb = data.Length / 1024, maps = movies.Where(x => string.Equals(x.Value, film, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).OrderBy(x => x).ToList() };
        }
        if (texture == null && movie == null) return null;
        if (bytes.Length > 0) File.WriteAllBytes(c.FileFor(Preview), bytes.ToArray());
        if (f.prefab != null) { name = f.prefab.Substring(f.prefab.LastIndexOf('/') + 1).Replace("PF_PlanetFrontend", "").Replace("_01", ""); } else name = film.Substring(film.LastIndexOf('/') + 1).Replace("Planet_", "").Replace("_01", "");
        float[] tint = Get(f.planet, "EmissiveColor", 3), glow = Get(f.air, "EmissiveColor", 3);
        return new
        {
            name = name.ToLower() == "dqar" ? "D'Qar" : System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])", " "), texture, tint = texture == null ? null : tint ?? new[] { 1f, 1f, 1f }, painted = texture != null && tint == null, airTexture = air,
            atmosphere = glow == null ? null : new { color = glow, opacity = Get(f.air, "Opacity", 1)?[0], strength = Get(f.air, "EmissiveIntensityScale", 1)?[0] }, movie,
            maps = f.prefab == null ? new List<string>() : prefabs.Where(x => x.Value.Name == f.prefab).Select(x => x.Key).OrderBy(x => x).ToList()
        };
    }

    // movie <file.webm> <chunk>: the original loading movie as a file a browser can play.
    public override void Command(string[] args)
    {
        if (args.Length != 3 || args[0] != "movie" || !Guid.TryParse(args[2], out var id)) { base.Command(args); return; } if (File.Exists(args[1])) return;
        var entry = Am.GetChunkEntry(id) ?? throw new Exception("The loading movie was not found in the game."); var data = Game.ReadAll(Am.GetChunk(entry)); Film.Read(data);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))); File.WriteAllBytes(args[1] + ".tmp", data); File.Move(args[1] + ".tmp", args[1]); Game.Progress(100, "Loading movie ready");
    }

    // ---------- export ----------

    sealed class Edits { public string texture, movie; public float[] tint; public Air atmosphere; }
    sealed class Air { public float[] color; public float? opacity, strength; }

    public override void Export(ExportContext c, JToken json)
    {
        Edits e; try { e = json.ToObject<Edits>(); } catch (Exception) { throw new Exception("The planet settings of this project are damaged."); }
        var movies = MovieNames(); var f = Find(c.scene.level, Prefabs(movies), movies) ?? throw new Exception("This map has no planet to change.");
        if (e.tint != null) Check(e.tint, 3); if (e.atmosphere?.color != null) Check(e.atmosphere.color, 3); if (e.atmosphere?.opacity != null) Check(new[] { e.atmosphere.opacity.Value }, 1); if (e.atmosphere?.strength != null) Check(new[] { e.atmosphere.strength.Value }, 1);
        if (e.texture != null || e.tint != null)
        {
            if (f.planet?.texture == null) throw new Exception("The planet picture of this map cannot be changed."); bool painted = e.tint != null && !f.planet.values.ContainsKey("EmissiveColor");
            if (e.texture != null || painted) Paint(c, f.planet, e.texture == null ? null : c.UserFile(e.texture), painted ? e.tint : null);
            if (e.tint != null && !painted) Set(c, f.planet, new Dictionary<string, float[]> { ["EmissiveColor"] = e.tint });
            c.Note(e.texture != null ? "new planet picture" : "planet colour changed");
        }
        if (e.atmosphere != null)
        {
            var set = new Dictionary<string, float[]>(); if (e.atmosphere.color != null) set["EmissiveColor"] = e.atmosphere.color; if (e.atmosphere.opacity != null) set["Opacity"] = new[] { Math.Min(1, e.atmosphere.opacity.Value) }; if (e.atmosphere.strength != null) set["EmissiveIntensityScale"] = new[] { e.atmosphere.strength.Value };
            if (set.Count > 0) { if (f.air == null || set.Keys.Any(k => !f.air.values.ContainsKey(k))) throw new Exception("This planet has no atmosphere that can be changed."); Set(c, f.air, set); c.Note("atmosphere changed"); }
        }
        if (e.movie != null) { if (f.movie == null) throw new Exception("This map has no loading movie."); Movie(c, f.movie, c.UserFile(e.movie)); }
    }

    static void Check(float[] v, int n) { if (v.Length != n || v.Any(x => float.IsNaN(x) || x < 0 || x > Most)) throw new Exception("A colour or strength of the planet is out of range."); }

    static void Paint(ExportContext c, Shape s, string file, float[] tint)
    {
        var (t, res) = Open(s.texture); if (!Fits(t)) throw new Exception("The planet picture of this map cannot be changed."); string format = t.PixelFormat; int w = t.Width, h = t.Height; byte[] was = Bc.Decode(format, Game.ReadAll(t.Data), 0, w, h), now = was;
        if (file != null)
        {
            var (rgba, pw, ph) = Bc.Load(file); if (Math.Min(pw, ph) < 64) throw new Exception("The planet picture is too small. Please use one with at least 512 by 512 pixels.");
            if (pw != ph) { int side = Math.Min(pw, ph), x0 = (pw - side) / 2, y0 = (ph - side) / 2; var square = new byte[side * side * 4]; for (int y = 0; y < side; y++) Buffer.BlockCopy(rgba, ((y + y0) * pw + x0) * 4, square, y * side * 4, side * 4); rgba = square; pw = ph = side; }
            if (!Cut(was)) for (int i = 0; i < rgba.Length; i += 4) { int a = rgba[i + 3]; if (a < 255) for (int q = 0; q < 3; q++) rgba[i + q] = (byte)(rgba[i + q] * a / 255); rgba[i + 3] = 255; }
            now = Bc.Resize(rgba, pw, ph, w, h, Bc.Srgb(format));
        }
        if (tint != null) { var table = tint.Select(v => Enumerable.Range(0, 256).Select(i => { double l = Math.Min(1, v * (i <= 10 ? i / 255.0 / 12.92 : Math.Pow((i / 255.0 + 0.055) / 1.055, 2.4))); return (byte)(255 * (l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055) + 0.5); }).ToArray()).ToArray(); now = (byte[])now.Clone(); for (int i = 0; i < now.Length; i++) if ((i & 3) != 3) now[i] = table[i & 3][now[i]]; }
        var data = Bc.EncodeMips(format, now, w, h, t.MipCount); if (data.Length != t.ChunkSize) throw new Exception("The planet picture of this map has an unknown layout.");
        var back = Bc.Decode(format, data, 0, w, h); double error = 0; for (int i = 0; i < back.Length; i++) error += (back[i] - now[i]) * (back[i] - now[i]); if (error / back.Length > 60) throw new Exception("The planet picture could not be converted well enough.");
        Store(c, t, res, data);
    }

    // The header says where the second and third size start in the packed data, a row of blocks of at most 64 KB.
    static void Store(ExportContext c, Texture t, ResAssetEntry res, byte[] data)
    {
        if (!Am.ModifyChunk(t.ChunkId, data)) throw new Exception("A game file could not be replaced."); var made = Am.GetChunkEntry(t.ChunkId).ModifiedEntry; var packed = made.Data; long real = 0; uint one = 0, two = 0;
        for (int p = 0; p < packed.Length;) { real += packed[p + 1] << 16 | packed[p + 2] << 8 | packed[p + 3]; p += 8 + ((packed[p + 5] & 0xF) << 16 | packed[p + 6] << 8 | packed[p + 7]); if (real == t.MipSizes[0]) one = two = (uint)p; else if (real == (long)t.MipSizes[0] + t.MipSizes[1]) two = (uint)p; }
        if (t.MipCount <= 1) one = two = 0; made.LogicalOffset = 0; made.LogicalSize = (uint)data.Length; made.RangeStart = 0; made.RangeEnd = (uint)packed.Length; made.FirstMip = 0; made.IsDirty = true; made.H32 = Fnv1.HashString(res.Name.ToLower());
        var head = Game.ReadAll(Am.GetRes(res)); BitConverter.GetBytes(one).CopyTo(head, 0); BitConverter.GetBytes(two).CopyTo(head, 4); c.Chunk(t.ChunkId, data); c.Res(res.Name, head);
    }

    // The game reads these values from the shader file. The look's own file has them too, so both stay the same.
    static void Set(ExportContext c, Shape s, Dictionary<string, float[]> values)
    {
        foreach (var v in values) for (int i = 0; i < v.Value.Length; i++) BitConverter.GetBytes(v.Value[i]).CopyTo(s.data, s.values[v.Key] + i * 4);
        c.Res(s.shader.Name, s.data); if (s.look == null) return; var asset = c.Open(s.look.Name); int n = -1;
        foreach (dynamic o in asset.Objects)
        {
            n++; if (((object)o).GetType().Name != "MeshMaterialVariation") continue; IList list = o.Shader.VectorParameters;
            for (int k = 0; k < list.Count; k++)
            {
                dynamic p = list[k]; if (!values.TryGetValue((string)p.ParameterName, out var v)) continue; dynamic x = p.Value; x.x = v[0]; if (v.Length == 3) { x.y = v[1]; x.z = v[2]; }
                p.Value = x; list[k] = p; c.Allow(s.look.Name, $"{n}.Shader.VectorParameters[{k}].Value");
            }
        }
    }

    static void Movie(ExportContext c, EbxAssetEntry entry, string file)
    {
        if (new FileInfo(file).Length > 40 << 20) throw new Exception("The loading movie is too large. Please use one of at most 40 MB."); var data = File.ReadAllBytes(file); var v = Film.Read(data); string wrong = v.Wrong(); if (wrong != null) throw new Exception("The loading movie cannot be used: " + wrong);
        var asset = c.Open(entry.Name); dynamic root = asset.RootObject; root.ChunkSize = (uint)data.Length; c.Allow(entry.Name, c.IndexOf(asset, asset.RootObject) + ".ChunkSize"); c.Chunk((Guid)root.ChunkGuid, data); c.Note("new loading movie");
    }

    // What a WebM movie holds. All loading movies of the game are VP8, 1920 x 1080, 30 pictures a second, about 10 seconds, without alpha.
    sealed class Film
    {
        public string type = "", codec = ""; public int width, height, frames, videos; public double seconds, fps; public bool alpha, index, key, open;
        double scale = 1, last; int number = 1, track, kind;

        public static Film Read(byte[] d)
        {
            var f = new Film(); if (d.Length < 64 || d[0] != 0x1A || d[1] != 0x45 || d[2] != 0xDF || d[3] != 0xA3) throw new Exception("The loading movie is not a WebM file.");
            f.Walk(d, 0, d.Length, 0); f.seconds = Math.Round(f.seconds * f.scale / 1000, 3); if (f.frames > 1 && f.last > 0) f.fps = Math.Round((f.frames - 1) * 1000 / (f.last * f.scale), 2); return f;
        }

        void Walk(byte[] d, int p, int end, long time)
        {
            while (p < end)
            {
                int n = 1; while (n <= 4 && (d[p] & 0x100 >> n) == 0) n++; if (n > 4 || p + n >= end) break; uint id = 0; for (int i = 0; i < n; i++) id = id << 8 | d[p + i]; p += n;
                int m = 1; while (m <= 8 && (d[p] & 0x100 >> m) == 0) m++; if (m > 8 || p + m > end) break; long size = d[p] & 0xFF >> m, all = 0xFF >> m; for (int i = 1; i < m; i++) { size = size << 8 | d[p + i]; all = all << 8 | 255; } p += m;
                if (size == all) { open = true; size = end - p; } if (size > end - p) { open = true; size = end - p; } int s = (int)size;
                long Int() { long v = 0; for (int i = 0; i < s && i < 8; i++) v = v << 8 | d[p + i]; return v; }
                double Real() { var b = new byte[s]; Buffer.BlockCopy(d, p, b, 0, s); Array.Reverse(b); return s == 4 ? BitConverter.ToSingle(b, 0) : s == 8 ? BitConverter.ToDouble(b, 0) : 0; }
                switch (id)
                {
                    case 0x1A45DFA3: case 0x18538067: case 0x1549A966: case 0x1654AE6B: Walk(d, p, p + s, time); break;
                    case 0xAE: track = kind = 0; string was = codec; codec = ""; Walk(d, p, p + s, time); if (kind == 1) { videos++; if (videos == 1) number = track; else codec = was; } else codec = was; break;
                    case 0xE0: if (videos == 0) Walk(d, p, p + s, time); break;
                    case 0x1F43B675: Walk(d, p, p + s, 0); break; case 0xE7: time = Int(); break; case 0xA0: Walk(d, p, p + s, time); break;
                    case 0x4282: type = Encoding.ASCII.GetString(d, p, s).TrimEnd('\0'); break; case 0x2AD7B1: scale = Int() / 1e6; break; case 0x4489: seconds = Real(); break;
                    case 0xD7: track = (int)Int(); break; case 0x83: kind = (int)Int(); break; case 0x86: codec = Encoding.ASCII.GetString(d, p, s).TrimEnd('\0'); break;
                    case 0xB0: width = (int)Int(); break; case 0xBA: height = (int)Int(); break; case 0x53C0: alpha = Int() == 1; break; case 0x1C53BB6B: index = true; break;
                    case 0xA3: case 0xA1: if (s > 14 && (d[p] & 127) == number) { if (frames == 0) key = (d[p + 4] & 1) == 0 && d[p + 7] == 0x9D && d[p + 8] == 0x01 && d[p + 9] == 0x2A && ((d[p + 10] | d[p + 11] << 8) & 0x3FFF) == width && ((d[p + 12] | d[p + 13] << 8) & 0x3FFF) == height; frames++; last = Math.Max(last, time + (short)(d[p + 1] << 8 | d[p + 2])); } break;
                }
                p += s;
            }
        }

        public string Wrong() => type != "webm" ? "it is not a WebM file." : videos != 1 ? "it must hold exactly one video." : codec != "V_VP8" ? "it must be made with VP8." : width != 1920 || height != 1080 ? $"it must be 1920 by 1080 pixels, this one is {width} by {height}." : alpha ? "it must not be transparent."
            : open || !index || seconds <= 0 ? "it has no length or no index. Let the editor make it." : frames < 2 || !key ? "it is damaged." : fps < 10 || fps > 60 ? "it must have about 30 pictures a second." : seconds > 60 ? "it must be at most 60 seconds long." : null;
    }
}
