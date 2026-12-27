// When a map lacks the shaders of an object: the same shape with the ordinary shader for props, and the object's own main pictures.
// Only for solid things. Anything with cut-out leaves, glass or no clear main picture is refused, because it would look wrong.
using System;
using System.Collections.Generic;
using System.Linq;
using Frosty.Core;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using MeshSetPlugin.Resources;

sealed class Lookalike
{
    static AssetManager Am => Game.Am;
    public sealed class Skin { public EbxAssetEntry Colour, Normal; }
    public readonly EbxAssetEntry Mesh; public readonly List<Skin> Skins = new List<Skin>();
    readonly MeshSet set; readonly List<List<(int section, int skin)>> lods = new List<List<(int, int)>>();
    static void Need(bool ok, string why) { if (!ok) throw new Exception(why); }

    // Reads only what is needed to know whether it works. The message of an exception says why not.
    public Lookalike(EbxAssetEntry mesh)
    {
        Mesh = mesh; Need(mesh.Type == "RigidMeshAsset", "it has several parts"); set = Am.GetResAs<MeshSet>(Am.GetResEntry(mesh.Name.ToLower())); var blocks = Am.GetResEntry(Shaders.BlocksOf(mesh)); var size = (dynamic)set.BoundingBox;
        Need(new[] { size.min.x, size.min.y, size.min.z, size.max.x, size.max.y, size.max.z }.All(v => Math.Abs((float)v) <= 256), "it is too large"); // points are kept less exactly than in the game's largest models
        var d = new Depot(Game.ReadAll(Am.GetRes(blocks)), blocks.ResMeta);
        // Simpler levels for far away often merge their pictures into others. Those are left out, and the last good one is used from there on.
        Level(d, 0); int all = Skins.Count; Need(all <= 6, "it has too many materials");
        for (int i = 1; i < set.Lods.Count; i++)
        {
            bool good; try { Level(d, i); good = Skins.Count == all && lods[i].Select(x => x.skin).Distinct().Count() == all; } catch (Exception) { good = false; }
            if (!good) { Skins.RemoveRange(all, Skins.Count - all); if (lods.Count > i) lods.RemoveAt(i); break; }
        }
    }

    void Level(Depot d, int i)
    {
        var lod = set.Lods[i]; var use = lod.CategorySubsetIndices; var list = new List<(int, int)>(); var block = d.Lods.FirstOrDefault(b => d.HashOf(b) == Depot.LodHash(set.NameHash, 0, i)); Need(block != null && block.children.Count == lod.Sections.Count, "its settings are not as expected");
        Need(use.Skip(1).Take(2).All(c => c.All(s => lod.Sections[s].PrimitiveCount == 0)), "it is partly see-through"); Need(lod.Type == MeshType.MeshType_Rigid, "it has several parts");
        foreach (byte s in use[0])
        {
            var section = lod.Sections[s]; if (section.PrimitiveCount == 0) continue; Need(section.VertexCount <= 65535, "it is too detailed");
            bool depth = use.Count > 3 && use[3].Any(x => (x == s || (lod.Sections[x].MaterialId == section.MaterialId && lod.Sections[x].PrimitiveCount == section.PrimitiveCount)) && lod.Sections[x].GeometryDeclDesc[0].Elements.Any(e => e.Usage == VertexElementUsage.TexCoord0)); Need(!depth, "it has cut-out parts");
            var files = d.Textures(block.children[s]).Select(t => GameAssets.Textures.TryGetValue(t.id, out var f) ? f : null).Where(f => f != null).Distinct().ToList(); var skin = new Skin();
            skin.Colour = files.Select(f => (f, r: Importer.Rank("", f.Name.ToLower()))).Where(x => x.r > 0).OrderByDescending(x => x.r).Select(x => x.f).FirstOrDefault(); Need(skin.Colour != null, "it has no main picture"); string kind = TexFile.ChannelsOf(skin.Colour.Name); Need(!kind.EndsWith("A") && !kind.EndsWith("O"), "it has cut-out parts");
            string stem = Stem(skin.Colour.Name); skin.Normal = files.Where(f => TexFile.ChannelsOf(f.Name).StartsWith("N")).OrderByDescending(f => Stem(f.Name) == stem).ThenBy(f => f.Name.ToLower().Contains("detail")).FirstOrDefault();
            int at = Skins.FindIndex(x => x.Colour == skin.Colour && x.Normal == skin.Normal); if (at < 0) { at = Skins.Count; Skins.Add(skin); } list.Add((s, at));
        }
        Need(list.Count > 0, "it has nothing to see"); lods.Add(list);
    }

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
            levels.Add(parts);
        }
        return new ModelFile(Mesh.Name, levels);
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
        var pos = Get(VertexElementUsage.Pos, 3); var normal = Get(VertexElementUsage.Normal, 3); var along = Get(VertexElementUsage.Tangent, 3); var sign = Get(VertexElementUsage.BinormalSign, 1); var across = Get(VertexElementUsage.Binormal, 3); var uv = Get(VertexElementUsage.TexCoord0, 2);
        Need(pos != null && normal != null && along != null && uv != null && (sign != null || across != null), "its shape has an unknown layout");
        for (int p = 0; p < count; p++)
        {
            float[] n = normal(p), t = along(p), c = uv(p); float w;
            if (sign != null) w = sign(p)[0]; else { var b = across(p); w = (n[1] * t[2] - n[2] * t[1]) * b[0] + (n[2] * t[0] - n[0] * t[2]) * b[1] + (n[0] * t[1] - n[1] * t[0]) * b[2] > 0 ? -1 : 1; }
            v.AddRange(pos(p)); v.AddRange(n); v.Add(-t[0]); v.Add(-t[1]); v.Add(-t[2]); v.Add(w < 0 ? 1 : -1); v.AddRange(c);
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

    // Bumps in the first two channels, a flat detail pattern, and metal.
    public static EbxAsset Bumps(EbxAssetEntry e, string name, ModelAssets assets)
    {
        if (e == null) return assets.Texture(name, Donor.Normal, new Pic(16, 16).Map((p, i) => { p[i] = p[i + 1] = 128; p[i + 2] = 25; }));
        var t = File(e, 1024, out var pic); bool metal = t.Channels.Length == 4 && t.Channels[3] == 'M'; return assets.Texture(name, Donor.Normal, pic.Map((p, i) => { p[i + 2] = 25; if (!metal) p[i + 3] = 0; }));
    }
}
