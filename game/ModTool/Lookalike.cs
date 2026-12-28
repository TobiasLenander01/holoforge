// When a map lacks the shaders of an object: the same shape with the ordinary shader for props, and the object's own main pictures.
// Glass, moving parts and things without a clear main picture are refused, because they would look wrong. Cut-out leaves need a map with a plant that can lend its shader (Donor.Leaf).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Frosty.Core;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using MeshSetPlugin.Resources;

sealed class Lookalike
{
    static AssetManager Am => Game.Am;
    public sealed class Skin { public EbxAssetEntry Colour, Normal; public bool Cut; }
    public readonly EbxAssetEntry Mesh; public readonly List<Skin> Skins = new List<Skin>();
    readonly MeshSet set; readonly bool leaves; readonly List<List<(int section, int skin)>> lods = new List<List<(int, int)>>();
    static void Need(bool ok, string why) { if (!ok) throw new Exception(why); }
    // It has cut-out parts, or solid ones that only their pictures tell apart from those. Such an object may have other pictures far away, e.g. a flat picture of the tree.
    public bool Leafy { get; private set; }
    public bool Parts => set.Type == MeshType.MeshType_Composite;
    public float Height => (float)(((dynamic)set.BoundingBox).max.y - ((dynamic)set.BoundingBox).min.y);

    // Light shines through leaves. A metal grate would look wrong like that.
    static readonly Regex Plant = new Regex("/nature/|/vines|tree|bush|plant|fern|grass|ivy|palm|leaf|leaves|shrub|flower", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Leaves whose shader reads more than the fourth channel of the colour picture. True = the bare twigs are there, and the leaves on them are in the fourth channel of the bumps. False = that channel is something else.
    static readonly Dictionary<string, bool> known = new Dictionary<string, bool> { { "t_forestbase_treelarge_branches_01_n", true }, { "t_forestbase_treelarge_billboard_01_n", false } };
    static bool Twigs(EbxAssetEntry normal) => normal != null && known.TryGetValue(normal.Name.Substring(normal.Name.LastIndexOf('/') + 1).ToLower(), out bool more) && more;

    // Reads only what is needed to know whether it works. The message of an exception says why not.
    public Lookalike(EbxAssetEntry mesh, bool leaves = false)
    {
        Mesh = mesh; this.leaves = leaves = leaves && Plant.IsMatch(mesh.Name); Need(mesh.Type == "RigidMeshAsset" || (leaves && mesh.Type == "CompositeMeshAsset"), "it has several parts"); set = Am.GetResAs<MeshSet>(Am.GetResEntry(mesh.Name.ToLower())); var blocks = Am.GetResEntry(Shaders.BlocksOf(mesh)); var size = (dynamic)set.BoundingBox;
        Need(new[] { size.min.x, size.min.y, size.min.z, size.max.x, size.max.y, size.max.z }.All(v => Math.Abs((float)v) <= 256), "it is too large"); // points are kept less exactly than in the game's largest models
        var d = new Depot(Game.ReadAll(Am.GetRes(blocks)), blocks.ResMeta);
        // Simpler levels for far away often merge their pictures into others. Those are left out, and the last good one is used from there on.
        Level(d, 0); int all = Skins.Count; Need(all <= 6, "it has too many materials"); Need(Leafy || !Parts, "it has several parts"); Need(!Leafy || Skins.Any(s => s.Cut), "it has cut-out parts");
        for (int i = 1; i < set.Lods.Count; i++)
        {
            bool good; try { Level(d, i); good = Leafy ? Skins.Count <= 6 : Skins.Count == all && lods[i].Select(x => x.skin).Distinct().Count() == all; } catch (Exception) { good = false; }
            if (good) { if (Leafy) all = Skins.Count; } else { Skins.RemoveRange(all, Skins.Count - all); if (lods.Count > i) lods.RemoveAt(i); break; }
        }
    }

    void Level(Depot d, int i)
    {
        var lod = set.Lods[i]; var use = lod.CategorySubsetIndices; var list = new List<(int, int)>(); var block = d.Lods.FirstOrDefault(b => d.HashOf(b) == Depot.LodHash(set.NameHash, 0, i)); Need(block != null && block.children.Count == lod.Sections.Count, "its settings are not as expected");
        Need(use.Skip(1).Take(2).All(c => c.All(s => lod.Sections[s].PrimitiveCount == 0)), "it is partly see-through"); Need(lod.Type == MeshType.MeshType_Rigid || (leaves && lod.Type == MeshType.MeshType_Composite), "it has several parts");
        if (Parts) Need(lod.PartTransforms.All(p => { var v = Mat.From(p).V; return Enumerable.Range(0, 9).All(k => Math.Abs(v[k] - (k % 4 == 0 ? 1 : 0)) < 0.001f); }), "it has several parts");
        foreach (byte s in use[0])
        {
            var section = lod.Sections[s]; if (section.PrimitiveCount == 0) continue; Need(section.VertexCount <= 65535, "it is too detailed");
            var depth = use.Count <= 3 ? new List<byte>() : use[3].Where(x => (x == s || (lod.Sections[x].MaterialId == section.MaterialId && lod.Sections[x].PrimitiveCount == section.PrimitiveCount)) && lod.Sections[x].GeometryDeclDesc[0].Elements.Any(e => e.Usage == VertexElementUsage.TexCoord0)).ToList(); bool plain = depth.Count == 0; Need(plain || (leaves && (i == 0 || Leafy)), "it has cut-out parts");
            var files = d.Textures(block.children[s]).Select(t => GameAssets.Textures.TryGetValue(t.id, out var f) ? f : null).Where(f => f != null).Distinct().ToList(); var skin = new Skin();
            skin.Colour = files.Select(f => (f, r: Importer.Rank("", f.Name.ToLower()))).Where(x => x.r > 0).OrderByDescending(x => x.r).Select(x => x.f).FirstOrDefault(); Need(skin.Colour != null, "it has no main picture"); string kind = TexFile.ChannelsOf(skin.Colour.Name); Need(plain ? !kind.EndsWith("A") && !kind.EndsWith("O") : !kind.EndsWith("O"), "it has cut-out parts");
            // A separate part for depth with texture positions is only there to cut. One that is drawn twice as it is may just as well be solid: then the picture decides.
            if (!plain) { Leafy = true; skin.Cut = Stencil(skin.Colour); Need(skin.Cut || (depth.All(x => x == s) && !kind.EndsWith("A")), "it is cut out in a way the editor doesn't know"); }
            string stem = Stem(skin.Colour.Name); skin.Normal = files.Where(f => TexFile.ChannelsOf(f.Name).StartsWith("N")).OrderByDescending(f => Stem(f.Name) == stem).ThenBy(f => f.Name.ToLower().Contains("detail")).FirstOrDefault();
            if (skin.Cut && skin.Normal != null) Need(!Stencil(skin.Normal) || known.ContainsKey(skin.Normal.Name.Substring(skin.Normal.Name.LastIndexOf('/') + 1).ToLower()), "it is cut out in a way the editor doesn't know");
            int at = Skins.FindIndex(x => x.Colour == skin.Colour && x.Normal == skin.Normal && x.Cut == skin.Cut); if (at < 0) { at = Skins.Count; Skins.Add(skin); } list.Add((s, at));
        }
        Need(list.Count > 0, "it has nothing to see"); lods.Add(list);
    }

    // Nearly every pixel is either there or not. The same rule as for the picture in the editor.
    static readonly ConcurrentDictionary<EbxAssetEntry, bool> stencils = new ConcurrentDictionary<EbxAssetEntry, bool>();
    static bool Stencil(EbxAssetEntry e) => stencils.GetOrAdd(e, x =>
    {
        var t = new TexFile(x); Need(t.Type == 0 && t.Slices == 1 && t.Kind != null, "its pictures have an unknown format"); if (t.Kind == "BC1" || t.Kind == "BC5" || TexFile.ChannelsOf(x.Name).EndsWith("S")) return false; int mip = 0; while (mip < t.Mips - 1 && Math.Max(t.W, t.H) >> mip > 512) mip++;
        var p = t.Read(mip); int gone = 0, there = 0, n = p.W * p.H; for (int i = 3; i < p.Px.Length; i += 4) if (p.Px[i] < 40) gone++; else if (p.Px[i] > 190) there++; return gone > n * 0.03 && there > n * 0.05 && gone + there > n * 0.7;
    });

    static string Stem(string name) => name.ToLower().Substring(0, Math.Max(0, name.LastIndexOf('_')));

    // The visible parts in the layout of the user's own models: for each level of detail, one part per pair of pictures.
    public ModelFile Model()
    {
        var levels = new List<Dictionary<int, ModelFile.Part>>();
        for (int i = 0; i < lods.Count; i++)
        {
            var lod = set.Lods[i]; var chunk = Am.GetChunkEntry(lod.ChunkId); var data = chunk != null ? Game.ReadAll(Am.GetChunk(chunk)) : lod.InlineData; Need(data != null, "its shape is missing"); var parts = new Dictionary<int, ModelFile.Part>();
            foreach (var g in lods[i].GroupBy(x => x.skin))
            {
                var v = new List<float>(); var index = new List<int>(); foreach (var (s, _) in g) Read(lod, lod.Sections[s], data, v, index);
                Need(v.Count / 12 <= 65535, "it is too detailed"); parts[g.Key] = new ModelFile.Part { V = v.ToArray(), I = index.ToArray() };
            }
            // Every level needs every part. One without area is never seen.
            if (Leafy) for (int k = 0; k < Skins.Count; k++) if (!parts.ContainsKey(k)) { var v = parts.Values.First().V.Take(12).ToArray(); parts[k] = new ModelFile.Part { V = v, I = new int[3] }; }
            levels.Add(parts);
        }
        if (Leafy && levels.Count == 2) levels.Insert(1, levels[0]); // its flat picture is meant for far away, not for the second of three levels
        return new ModelFile(Mesh.Name, levels);
    }

    // Something to bump into for a tree without collision of its own: a box around its trunk, up to three quarters of its height, because many trees are set deep into the ground.
    public float[] Trunk(ModelFile model)
    {
        int solid = Skins.FindIndex(s => !s.Cut); if (solid < 0 || !Leafy || Height < 10) return null; var v = model.Lods[0][solid].V; var index = model.Lods[0][solid].I; float low = float.MaxValue, high = float.MinValue; for (int i = 0; i < v.Length; i += 12) { low = Math.Min(low, v[i + 1]); high = Math.Max(high, v[i + 1]); }
        float At(List<float> l, double p) => l[(int)((l.Count - 1) * p)];
        // Where the trunk's edges cross a height: from there comes its width, not from branches or roots. A few heights together, because it leans and gets thinner.
        var slices = new List<float[]>(); foreach (float part in new[] { 0.04f, 0.1f, 0.16f, 0.22f, 0.28f, 0.34f, 0.4f, 0.46f, 0.52f })
        {
            float y = low + Height * part; var x = new List<float>(); var z = new List<float>();
            for (int i = 0; i < index.Length; i += 3) for (int k = 0; k < 3; k++) { int a = index[i + k] * 12, b = index[i + (k + 1) % 3] * 12; if (v[a + 1] > y || v[b + 1] <= y) continue; float t = (y - v[a + 1]) / (v[b + 1] - v[a + 1]); x.Add(v[a] + (v[b] - v[a]) * t); z.Add(v[a + 2] + (v[b + 2] - v[a + 2]) * t); }
            if (x.Count < 3) continue; x.Sort(); z.Sort(); slices.Add(new[] { At(x, 0.1), At(z, 0.1), At(x, 0.9), At(z, 0.9) });
        }
        float Wide(float[] q) => Math.Max(q[2] - q[0], q[3] - q[1]); if (slices.Count == 0) return null; var widths = slices.Select(Wide).OrderBy(w => w).ToList(); float usual = widths[widths.Count / 2]; var trunk = slices.Where(q => Wide(q) <= usual * 1.6f).ToList();
        float Mean(int k) => trunk.Average(q => q[k]); float top = Math.Min(high, low + Height * 0.75f), ground = Math.Max(low - Height / 10, Math.Min(low, (float)((dynamic)set.BoundingBox).min.y)); // the lower end of some trunks is an object of its own
        return usual > Height / 8 ? null : new[] { Mean(0), ground, Mean(1), Mean(2), top, Mean(3) };
    }

    // The game stores directions along a picture the other way round, and the third one either as a sign or in full.
    static void Read(MeshSetLod lod, MeshSetSection section, byte[] d, List<float> v, List<int> index)
    {
        var decl = section.GeometryDeclDesc[0]; int first = v.Count / 12, count = (int)section.VertexCount; var start = new int[decl.Streams.Length]; for (int k = 1; k < start.Length; k++) start[k] = start[k - 1] + decl.Streams[k - 1].VertexStride * count;
        Func<int, float[]> Get(VertexElementUsage usage, int n)
        {
            var e = decl.Elements.FirstOrDefault(x => x.Usage == usage); if (e.Usage != usage) return null; bool full = e.Format.ToString().StartsWith("Float"); Need(full || e.Format.ToString().StartsWith("Half"), "its shape has an unknown layout");
            int at = (int)section.VertexOffset + start[e.StreamIndex] + e.Offset, step = decl.Streams[e.StreamIndex].VertexStride; return p => { var o = new float[n]; for (int k = 0; k < n; k++) o[k] = full ? BitConverter.ToSingle(d, at + p * step + k * 4) : HalfUtils.Unpack(BitConverter.ToUInt16(d, at + p * step + k * 2)); return o; };
        }
        var bone = lod.Type == MeshType.MeshType_Composite ? decl.Elements.FirstOrDefault(x => x.Usage == VertexElementUsage.BoneIndices) : default; float[] Move(int p)
        {
            if (lod.Type != MeshType.MeshType_Composite) return new float[3]; Need(bone.Usage == VertexElementUsage.BoneIndices && bone.Format == VertexElementFormat.UShort4, "its shape has an unknown layout"); int b = BitConverter.ToUInt16(d, (int)section.VertexOffset + start[bone.StreamIndex] + bone.Offset + p * decl.Streams[bone.StreamIndex].VertexStride);
            if (b < section.BoneList.Count) b = section.BoneList[b]; Need(b < lod.PartTransforms.Count, "its shape is not as expected"); return Mat.From(lod.PartTransforms[b]).V.Skip(9).Take(3).ToArray();
        }
        var pos = Get(VertexElementUsage.Pos, 3); var normal = Get(VertexElementUsage.Normal, 3); var along = Get(VertexElementUsage.Tangent, 3); var sign = Get(VertexElementUsage.BinormalSign, 1); var across = Get(VertexElementUsage.Binormal, 3); var uv = Get(VertexElementUsage.TexCoord0, 2);
        Need(pos != null && normal != null && along != null && uv != null && (sign != null || across != null), "its shape has an unknown layout");
        for (int p = 0; p < count; p++)
        {
            float[] n = normal(p), t = along(p), c = uv(p); float w;
            if (sign != null) w = sign(p)[0]; else { var b = across(p); w = (n[1] * t[2] - n[2] * t[1]) * b[0] + (n[2] * t[0] - n[0] * t[2]) * b[1] + (n[0] * t[1] - n[1] * t[0]) * b[2] > 0 ? -1 : 1; }
            float[] q = pos(p), m = Move(p); for (int k = 0; k < 3; k++) v.Add(q[k] + m[k]); v.AddRange(n); v.Add(-t[0]); v.Add(-t[1]); v.Add(-t[2]); v.Add(w < 0 ? 1 : -1); v.AddRange(c);
        }
        int size = lod.IndexUnitSize / 8, from = (int)lod.VertexBufferSize + (int)section.StartIndex * size;
        for (int k = 0; k < section.PrimitiveCount * 3; k++) { int x = size == 2 ? BitConverter.ToUInt16(d, from + k * 2) : BitConverter.ToInt32(d, from + k * 4); Need(x >= 0 && x < count, "its shape is not as expected"); index.Add(first + x); }
    }

    static TexFile File(EbxAssetEntry e, int limit, out Pic pic)
    {
        var t = new TexFile(e); Need(t.Type == 0 && t.Slices == 1 && t.Kind != null, "its pictures have an unknown format"); int mip = 0; while (mip < t.Mips - 1 && Math.Max(t.W, t.H) >> mip > limit) mip++;
        var (w, h) = t.Mip(mip); Need(w >= 4 && h >= 4 && (w & (w - 1)) == 0 && (h & (h - 1)) == 0, "its pictures have an unknown size"); pic = t.Read(mip); return t;
    }

    // Colour with shine in the fourth channel: as it is when the game's file is packed that way, repacked otherwise.
    public static EbxAsset Colour(EbxAssetEntry e, string name, ModelAssets assets, Cargo cargo)
    {
        var t = File(e, 1024, out var pic); if (t.Channels == "CCCS" && t.Format == "BC7_SRGB" && t.Why() == null) { cargo.Add(e); return Am.GetEbx(e, true); }
        bool shine = t.Channels == "CCCS", convert = !t.Srgb && t.Channels.StartsWith("C") && t.Format.Contains("FLOAT"); Need(!convert, "its pictures have an unknown format");
        return assets.Texture(name, Donor.Colour, shine ? pic : pic.Map((p, i) => p[i + 3] = 50));
    }

    // Leaves: colour with the cut-out shape in the fourth channel, at 1024 pixels or less. What is left of thin twigs stays the same on every smaller copy, otherwise trees would go bald far away.
    public static EbxAsset Leaves(Skin s, string name, ModelAssets assets)
    {
        var t = File(s.Colour, 2048, out var pic); Need(t.Srgb && t.Channels.StartsWith("C"), "its pictures have an unknown format");
        if (Twigs(s.Normal)) { File(s.Normal, 2048, out var more); more = more.Resize(pic.W, pic.H, false); pic = pic.Map((p, i) => p[i + 3] = Math.Max(p[i + 3], more.Px[i + 3])); }
        double cover = ModelAssets.Cover(pic); Need(cover > 0.02 && cover < 0.98, "it is cut out in a way the editor doesn't know"); int by = Math.Max(1, Math.Max(pic.W, pic.H) / 1024); if (by > 1) pic = pic.Resize(Math.Max(4, pic.W / by), Math.Max(4, pic.H / by), true);
        return assets.Texture(name, Donor.Colour, pic, cover);
    }

    // Bumps, a little shine, and the usual value of the lender's own picture in the fourth channel, which the game's names don't explain.
    public static EbxAsset LeafBumps(EbxAssetEntry e, string name, ModelAssets assets)
    {
        if (e == null) return assets.Texture(name, Donor.Normal, new Pic(16, 16).Map((p, i) => { p[i] = p[i + 1] = 128; p[i + 2] = 80; p[i + 3] = 116; }));
        File(e, 1024, out var pic); return assets.Texture(name, Donor.Normal, pic.Map((p, i) => { p[i + 2] = 80; p[i + 3] = 116; }));
    }

    // Bumps in the first two channels, a flat detail pattern, and metal.
    public static EbxAsset Bumps(EbxAssetEntry e, string name, ModelAssets assets)
    {
        if (e == null) return assets.Texture(name, Donor.Normal, new Pic(16, 16).Map((p, i) => { p[i] = p[i + 1] = 128; p[i + 2] = 25; }));
        var t = File(e, 1024, out var pic); bool metal = t.Channels.Length == 4 && t.Channels[3] == 'M'; return assets.Texture(name, Donor.Normal, pic.Map((p, i) => { p[i + 2] = 25; if (!metal) p[i + 3] = 0; }));
    }
}
