// Makes new game files for the user's models. Every new file starts as a copy of a simple one of the game ("donor"), so all settings this code doesn't know stay valid.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Frosty.Core;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using MeshSetPlugin.Resources;

// A mesh of the map with one plain material, in the same bundle as the objects that will be placed.
sealed class Donor
{
    // The shader of most props: colour + smoothness, normal + detail pattern + metal, glow, mask.
    public const string Shader = "Shaders/Presets/Walrus/SS_PropsPreset", White = "cbe1b056-dce5-36ca-7228-eb5b4332aa64";
    public static readonly uint Colour = Depot.Hash("_BaseColor"), Normal = Depot.Hash("_Normal"), Glow = Depot.Hash("_Emissive"), Mask = Depot.Hash("_Mask");
    // The shader of some plants, for cut-out leaves: colour with the shape in the fourth channel, bumps + shine. No wind, no colours or other numbers per point. Its own parts for depth and shadow are cut the same way.
    // The game draws anything from small plants to whole islands far away with it, all with the same points.
    public const string LeafShader = "Objects/Nature/Beach/_BeachBase/_ObjectPresetShaders/SS_BeachBase_VegetationPresetShader";
    public readonly bool Leaf; public uint ColourSlot => Depot.Hash(ColourName); public uint NormalSlot => Depot.Hash(NormalName); public string ColourName => Leaf ? "BaseColor" : "_BaseColor"; public string NormalName => Leaf ? "Normals" : "_Normal";
    public EbxAssetEntry Asset; public ResAssetEntry Res, Blocks; public MeshSet Set; public byte[] SetData, BlockData;
    static AssetManager Am => Game.Am;

    public static readonly string[] FallbackDonors =
    {
        "objects/props/objectsets/hoth/blankets/blankets_02_mesh",
        "s5_1/objects/_galacticrepublic/props/barrierclonebase_01/rep_barrierclonebase_02_mesh",
        "objects/props/objectsets/takodana/shielddecorative_01/shielddecorative_01_mesh",
        "levels/mp/kashyyyk_01/prefabs/kashyyykbase_interiorpropcluster_02_mesh"
    };

    static bool HasTextures(dynamic look) { int n = 0; foreach (dynamic p in look.TextureParameters) if ((string)p.ParameterName == "_BaseColor" || (string)p.ParameterName == "_Normal") n++; return n == 2; }
    static bool UsableOn(EbxAssetEntry level, Donor d) { if (d == null) return false; var need = Shaders.Of(d.Asset); return Shaders.On(level, need).Count == need.Count; }

    // Finds a simple 1-material SS_PropsPreset RigidMeshAsset donor and host LayerData/bundle usable on this map.
    // Prioritizes level.Bundles when preferLevelBundle or scene.bare is true so added terrain meshes load in every game mode.
    public static Donor Resolve(Scene scene, EbxAssetEntry level, bool preferLevelBundle, string preferredDonor, out int bundleId, out LayerInfo hostLayer, out List<int> hostLayerIndices)
    {
        bundleId = -1; hostLayer = null; hostLayerIndices = new List<int>();
        var shader = Am.GetEbxEntry(Shader); if (shader == null) return null;
        var counts = new int[scene.layers.Count]; foreach (var o in scene.objects) if (scene.items[o[2]].parts.Count > 0) counts[o[1]]++;
        var hosts = new Dictionary<int, List<int>>();
        for (int i = 0; i < scene.layers.Count; i++)
        {
            var l = scene.layers[i];
            if (!l.on || Regex.IsMatch(l.file + "|" + l.group, "Lobby|Menu|SplitScreen", RegexOptions.IgnoreCase)) continue;
            var e = Am.GetEbxEntry(l.file);
            if (e == null || e.Type != "LayerData" || e.Bundles.Count != 1) continue;
            int b = e.Bundles[0];
            if (scene.bare && !level.Bundles.Contains(b)) continue;
            if (!Am.EnumerateEbx("MeshVariationDatabase").Any(db => db.Bundles.Contains(b))) continue;
            if (!hosts.TryGetValue(b, out var list)) hosts[b] = list = new List<int>();
            list.Add(i);
        }
        if (hosts.Count == 0) return null;

        var orderedHosts = hosts
            .OrderByDescending(h => (preferLevelBundle || scene.bare) && level.Bundles.Contains(h.Key) ? 1 : 0)
            .ThenByDescending(h => h.Value.Sum(i => counts[i]))
            .ToList();

        int scenery = scene.bare && NewMaps.Scenery(level) != null ? Am.GetBundleId("win32/" + level.Name.Substring(0, level.Name.LastIndexOf('/') + 1) + NewMaps.Scenery(level)) : -1;

        void SelectHost(KeyValuePair<int, List<int>> h, out int bId, out LayerInfo layer, out List<int> indices)
        {
            bId = h.Key;
            var sorted = h.Value.OrderByDescending(i => scene.layers[i].placed).ThenByDescending(i => counts[i]).ToList();
            layer = scene.layers[sorted[0]];
            indices = sorted.OrderBy(i => i).ToList();
        }

        // 1. Honor previously selected donor if still valid and shaders are loaded on this level.
        if (!string.IsNullOrEmpty(preferredDonor))
        {
            var d = From(Am.GetEbxEntry(preferredDonor));
            if (d != null && (!scene.bare || UsableOn(level, d)))
            {
                var h = orderedHosts.FirstOrDefault(x => scene.bare || d.Asset.Bundles.Contains(x.Key));
                if (h.Value == null) h = orderedHosts[0];
                SelectHost(h, out bundleId, out hostLayer, out hostLayerIndices);
                return d;
            }
        }

        // 2. Search local MeshVariationDatabases (same logic as ModelsFeature.Import).
        foreach (var h in orderedHosts.Take(6))
        {
            int searchBundle = scene.bare && scenery >= 0 ? scenery : h.Key;
            var found = new HashSet<EbxAssetEntry>();
            foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Contains(searchBundle)))
                foreach (dynamic e in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
                {
                    if (e.Materials.Count != 1 || (uint)e.VariationAssetNameHash != 0 || (Guid)e.Materials[0].SurfaceShaderGuid != shader.Guid || !HasTextures(e.Materials[0])) continue;
                    EbxAssetEntry mesh = Game.Target(e.Mesh);
                    if (mesh != null && mesh.Type == "RigidMeshAsset" && mesh.Bundles.Contains(searchBundle)) found.Add(mesh);
                }
            var donors = found.OrderBy(m => m.Name, StringComparer.Ordinal).Take(60).Select(From).Where(d => d != null).ToList();
            if (scene.bare) donors.RemoveAll(d => !UsableOn(level, d));
            if (donors.Count == 0) continue;
            SelectHost(h, out bundleId, out hostLayer, out hostLayerIndices);
            return donors.OrderBy(d => Math.Abs(d.Set.Lods.Count - 4)).ThenBy(d => d.Asset.Name, StringComparer.Ordinal).First();
        }

        // 3. Fallback to global SS_PropsPreset meshes whose compiled shaders are loaded on level.
        SelectHost(orderedHosts[0], out bundleId, out hostLayer, out hostLayerIndices);
        var fallback = new List<Donor>();
        foreach (string name in FallbackDonors)
        {
            var e = Am.GetEbxEntry(name); if (e == null) continue;
            var d = From(e); if (d != null && UsableOn(level, d)) fallback.Add(d);
        }
        if (fallback.Count > 0) return fallback.OrderBy(d => Math.Abs(d.Set.Lods.Count - 4)).ThenBy(d => d.Asset.Name, StringComparer.Ordinal).First();

        // 4. Last-resort scan across all RigidMeshAssets matching SS_PropsPreset.
        foreach (var e in Am.EnumerateEbx("RigidMeshAsset").Where(x => x.Name.IndexOf("prop", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.Name, StringComparer.Ordinal).Take(200))
        {
            var d = From(e);
            if (d != null && UsableOn(level, d)) return d;
        }
        return null;
    }

    // Null when it isn't as simple as needed.
    public static Donor From(EbxAssetEntry e) { if (e == null) return null; try { return new Donor(e); } catch (Exception) { return null; } }
    static Donor FromPlant(EbxAssetEntry e) { try { return new Donor(e, true); } catch (Exception) { return null; } }

    // A plant that always loads with this map, or null.
    public static Donor Leaves(EbxAssetEntry level, int bundle)
    {
        var shader = Am.GetEbxEntry(LeafShader); if (shader == null || bundle < 0 || !GameAssets.Loaded(level).Contains(bundle)) return null; var found = new HashSet<EbxAssetEntry>();
        foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Contains(bundle))) foreach (dynamic e in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
            if (e.Materials.Count == 1 && (uint)e.VariationAssetNameHash == 0 && (Guid)e.Materials[0].SurfaceShaderGuid == shader.Guid) { EbxAssetEntry m = Game.Target(e.Mesh); if (m != null && m.Type == "RigidMeshAsset" && m.Bundles.Contains(bundle)) found.Add(m); }
        return found.Select(FromPlant).Where(d => d != null && d.Set.Lods.Count > 2).Where(d => { var need = Shaders.Of(d.Asset); return Shaders.On(level, need).Count == need.Count; }).OrderBy(d => d.Set.Lods.Count).ThenBy(d => d.Asset.Name, StringComparer.Ordinal).FirstOrDefault();
    }
    static void Need(bool ok, string what) { if (!ok) throw new Exception(what); }

    public Donor(EbxAssetEntry e, bool leaf = false)
    {
        Leaf = leaf; dynamic root = Am.GetEbx(e, true).RootObject; Asset = e; Res = Am.GetResEntry((ulong)root.MeshSetResource); Blocks = Am.GetResEntry(e.Name.ToLower() + "_mesh/blocks"); Need(Res != null && Blocks != null, "files");
        Need(root.Materials.Count == 1 && (ulong)root.OccluderMeshResource == 0, "materials or occluder");
        SetData = Game.ReadAll(Am.GetRes(Res)); BlockData = Game.ReadAll(Am.GetRes(Blocks)); Set = Fresh();
        Need(Set.Type == MeshType.MeshType_Rigid && Set.SaveBytes().SequenceEqual(SetData) && Set.ResourceMeta.SequenceEqual(Res.ResMeta), "mesh file");
        foreach (var l in Set.Lods)
        {
            Need(l.ChunkId != Guid.Empty && Am.GetChunkEntry(l.ChunkId) != null && l.IndexUnitSize == 16 && l.AdjacencyBufferSize == 0 && l.Sections.Count > 1, "level");
            var use = l.CategorySubsetIndices; Need(use.Count > 4 && use[0].SequenceEqual(new byte[] { 0 }) && use[1].Count + use[2].Count == 0 && !use.Skip(3).SelectMany(c => c).Any(s => s == 0), "parts " + string.Join("|", use.Select(c => string.Join(",", c))));
            for (int i = 0; i < l.Sections.Count; i++) { string g = Layout(l.Sections[i].GeometryDeclDesc[0]); Need(l.Sections[i].BonesPerVertex == 0 && l.Sections[i].BoneList.Count == 0 && (i > 0 ? g == (leaf ? LeafDepth : Depth) : (!leaf && g == Main + Second) || g == Main + "/28"), "points " + i + " " + g); }
        }
        var depot = new Depot(BlockData, Blocks.ResMeta); Need(depot.Lods.Count() == Set.Lods.Count, "looks");
        foreach (var v in depot.Blocks.Where(b => b.kind == Depot.Kind.Settings).SelectMany(b => b.values)) Need(v.type == Depot.Texture || v.name == 0xf3d731d2 || v.name == 0x715bdf68 || (leaf && v.name == Depot.Hash("Smoothness")), "own setting " + v.name.ToString("x8")); // others are own colours or effects
        for (int i = 0; i < Set.Lods.Count; i++)
        {
            var b = depot.Lods.First(x => depot.HashOf(x) == Depot.LodHash(Set.NameHash, 0, i)); Need(b.children.Count == Set.Lods[i].Sections.Count, "sections");
            foreach (var s in b.children) { var t = depot.Textures(s).ToLookup(x => x.name, x => x.id); if (leaf) Need(t.Count == 2 && t.Contains(ColourSlot) && t.Contains(NormalSlot), "pictures"); else Need(t.Contains(Colour) && t.Contains(Normal) && t[Glow].Concat(t[Mask]).All(x => x == new Guid(White)), "pictures"); }
        }
    }

    public MeshSet Fresh() => Am.GetResAs<MeshSet>(Res);

    const string Main = "Pos:Half3@0+0 BinormalSign:Half@0+6 Normal:Half4@0+8 Tangent:Half4@0+16 TexCoord0:Half2@0+24 ", Second = "TexCoord1:Half2@0+28 /32", Depth = "Pos:Half4@0+0 /8", LeafDepth = "Pos:Half4@0+0 TexCoord0:Half2@0+8 /12";
    static string Layout(GeometryDeclarationDesc g) => string.Concat(g.Elements.Where(e => e.Usage != VertexElementUsage.Unknown).Select(e => $"{e.Usage}:{e.Format}@{e.StreamIndex}+{e.Offset} ")) + "/" + g.Streams[0].VertexStride;
}

sealed class ModelAssets
{
    readonly ExportContext c; readonly Donor donor; readonly int bundle;
    static AssetManager Am => Game.Am;
    public ModelAssets(ExportContext c, Donor donor, int bundle) 
    {
        this.c = c; this.donor = donor; this.bundle = bundle;
        foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Contains(bundle))) foreach (dynamic e in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
            if (row == null && (uint)e.VariationAssetNameHash == 0 && Game.Target(e.Mesh)?.Guid == donor.Asset.Guid) { list = db; row = e; }
        if (row == null) Borrow(); if (row == null) throw new Exception("The model for the new object is not registered on this map.");
    }

    // On bare land the donor belongs to the scenery that was left out. What it needs then has to load with the land.
    void Borrow()
    {
        list = Am.EnumerateEbx("MeshVariationDatabase").FirstOrDefault(x => x.Bundles.Contains(bundle)); if (list == null) return;
        foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Any(donor.Asset.Bundles.Contains))) foreach (dynamic e in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
            if (row == null && (uint)e.VariationAssetNameHash == 0 && Game.Target(e.Mesh)?.Guid == donor.Asset.Guid) row = e;
        if (row == null) return; var cargo = new Cargo(GameAssets.Loaded(Am.GetEbxEntry(c.scene.level), bundle)); cargo.AddNeeds(donor.Asset, null);
        foreach (dynamic p in ((dynamic)row).Materials[0].TextureParameters) { var file = (EbxAssetEntry)Game.Target(p.Value); if (file != null) cargo.Add(file); }
        foreach (var id in new Depot(donor.BlockData, donor.Blocks.ResMeta).Pictures) cargo.Add(GameAssets.Textures.TryGetValue(id, out var file) ? file : throw new Exception("one of its pictures is missing"));
        foreach (string name in new[] { Empty, Solid }) { var e = Am.GetEbxEntry(name); cargo.AddNeeds(e, (EbxAssetEntry)Game.Target(((dynamic)Am.GetEbx(e, true).RootObject).Object.Internal.Mesh)); }
        cargo.Load(c, bundle);
    }

    public static string Text(byte[] data) { using (var md5 = MD5.Create()) return BitConverter.ToString(md5.ComputeHash(data)).Replace("-", "").ToLower(); }
    public static Guid Id(string text) { using (var md5 = MD5.Create()) return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(text))); }
    static uint Hash(string name) => (uint)Fnv1.HashString(name.ToLower());
    public static PointerRef To(EbxAsset a) => new PointerRef(new EbxImportReference { FileGuid = a.FileGuid, ClassGuid = a.RootInstanceGuid });

    // ---- Files ----

    public static EbxAsset Copy(EbxAssetEntry from, string name) { var a = Am.GetEbx(from, true); Rename(a, name); return a; }
    public static void Rename(EbxAsset a, string name) => Rename(a, name, Id("file " + name), Id("root " + name));
    public static void Rename(EbxAsset a, string name, Guid file, Guid root) { a.SetFileGuid(file); dynamic r = a.RootObject; r.SetInstanceGuid(new AssetClassGuid(root, (int)r.GetInstanceGuid().InternalId)); r.Name = name; }

    void Add(string name, EbxAsset asset, params ResAssetEntry[] parts)
    {
        if (Am.GetEbxEntry(name) != null || Am.GetEbxEntry(asset.FileGuid) != null) throw new Exception("A new file has the same name as an existing one.");
        asset.Update(); var e = Am.AddEbx(name, asset, bundle); foreach (var r in parts) e.LinkAsset(r); c.AddedEbx(name);
    }

    ResAssetEntry AddRes(string name, ResourceType type, byte[] meta, byte[] data)
    {
        if (Am.GetResEntry(name) != null) throw new Exception("A new file has the same name as an existing one.");
        c.AddedRes(name, data); return Am.AddRes(name, type, (byte[])meta.Clone(), data, bundle);
    }

    Guid AddChunk(string name, byte[] data)
    {
        var b = Id("chunk " + name).ToByteArray(); b[15] |= 1; var id = new Guid(b); if (Am.GetChunkEntry(id) != null) throw new Exception("A new file has the same name as an existing one.");
        Am.AddChunk(data, id, null, bundle); c.AddedChunk(id, data); return id;
    }

    // ---- Pictures ----

    // Ordinary pictures of a prop, whose settings the new ones copy.
    const string Picture = "s5_1/objects/_galacticrepublic/props/barrierclonebase_01/T_BarrierCloneBase_02";
    static readonly TexFile colourFile = Usual("_CS", "BC7_SRGB"), normalFile = Usual("_NAM", "BC7_UNORM");
    static TexFile Usual(string end, string format) { var e = Am.GetEbxEntry(Picture + end); var t = e == null ? null : new TexFile(e); return t != null && t.Why() == null && t.Format == format ? t : throw new Exception("The game's files are not as expected."); }

    // The bundle's list of model looks, and the donor's row in it.
    EbxAssetEntry list; object row;

    // How much of a picture is there, and the same picture with that much of it there.
    public static double Cover(Pic p) { int n = 0; for (int i = 3; i < p.Px.Length; i += 4) if (p.Px[i] >= 128) n++; return n / (double)(p.W * p.H); }
    static Pic Keep(Pic p, double cover)
    {
        var count = new int[257]; for (int i = 3; i < p.Px.Length; i += 4) count[p.Px[i]]++; int best = 128; double off = 2, n = p.W * p.H, sum = 0; for (int t = 255; t >= 8; t--) { sum += count[t]; if (Math.Abs(sum / n - cover) < off) { off = Math.Abs(sum / n - cover); best = t; } }
        return p.Map((q, i) => q[i + 3] = (byte)Math.Min(255, q[i + 3] * 128 / best));
    }

    public EbxAsset Texture(string name, uint slot, Pic pic, double cover = 0)
    {
        var from = slot == Donor.Colour ? colourFile : normalFile;
        var mips = new List<Pic> { pic }; while (mips.Last().W > 1 || mips.Last().H > 1) mips.Add(mips.Last().Resize(Math.Max(1, mips.Last().W / 2), Math.Max(1, mips.Last().H / 2), from.Srgb)); if (cover > 0) { mips = mips.Select(p => Keep(p, cover)).ToList(); pic = mips[0]; }
        return Texture(name, slot, pic, mips);
    }

    public EbxAsset Texture(string name, uint slot, Pic pic, IList<Pic> customMips)
    {
        var from = slot == Donor.Colour ? colourFile : normalFile;
        var mips = customMips;
        var parts = Codec.Encode("BC7", mips); var data = parts.SelectMany(p => p).ToArray(); Codec.Check("BC7", data, pic);
        var head = (byte[])from.Head.Clone(); void Put(int at, byte[] b) => b.CopyTo(head, at);
        Put(22, BitConverter.GetBytes((ushort)pic.W)); Put(24, BitConverter.GetBytes((ushort)pic.H)); head[30] = (byte)mips.Count; head[31] = (byte)(Math.Max(pic.W, pic.H) >= 256 ? 2 : 0); // as the game's own
        for (int i = 0; i < 15; i++) Put(48 + i * 4, BitConverter.GetBytes(i < parts.Count ? parts[i].Length : 0));
        Put(108, BitConverter.GetBytes(data.Length)); Put(112, BitConverter.GetBytes(Hash(name))); Put(32, AddChunk(name, data).ToByteArray());
        var res = Am.AddRes(name, ResourceType.Texture, (byte[])from.Res.ResMeta.Clone(), head, bundle); TexFile.Store(head, data, res); Am.ModifyRes(name, head, res.ResMeta); c.AddedRes(name, head);
        var asset = Copy(from.Asset, name); ((dynamic)asset.RootObject).Resource = new ResourceRef(res.ResRid); Add(name, asset, res); return asset;
    }

    static int Side(int n) { int s = 4; while (s < 2048 && s * 1.42 < n) s *= 2; return s; }
    static readonly double[] Linear = Enumerable.Range(0, 256).Select(i => Light(i / 255.0)).ToArray();
    static double Light(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    static byte Byte(double v) => (byte)(Math.Max(0, Math.Min(1, v)) * 255 + 0.5);

    // The game packs a material into two pictures: colour + smoothness, and bumps (2) + detail pattern + metal.
    // 25 is the detail pattern nearly all of the game's own pictures use; it is almost flat.
    (EbxAsset, EbxAsset) Material(string name, ModelFile.Material m, Func<string, Pic> picture)
    {
        Pic colour = m.texture == null ? null : picture(m.texture), surface = m.surface == null ? null : picture(m.surface), normal = m.normal == null ? null : picture(m.normal); const int Plain = 64;
        var a = new[] { colour, surface }.Where(p => p != null).ToList(); int w = a.Count == 0 ? Plain : a.Max(p => Side(p.W)), h = a.Count == 0 ? Plain : a.Max(p => Side(p.H));
        Pic cp = colour?.Resize(w, h, true), sp = surface?.Resize(w, h, false); var tint = m.color.Select(v => Light(v)).ToArray();
        var cs = new Pic(w, h).Map((p, i) =>
        {
            for (int k = 0; k < 3; k++) { double v = (cp == null ? 1 : Linear[cp.Px[i + k]]) * tint[k]; p[i + k] = Byte(v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055); }
            p[i + 3] = Byte(1 - m.rough * (sp == null ? 1 : sp.Px[i + 1] / 255.0));
        });
        a = new[] { normal, surface }.Where(p => p != null).ToList(); w = a.Count == 0 ? Plain : a.Max(p => Side(p.W)); h = a.Count == 0 ? Plain : a.Max(p => Side(p.H)); Pic np = normal?.Resize(w, h, false); sp = surface?.Resize(w, h, false);
        var nam = new Pic(w, h).Map((p, i) => { p[i] = np == null ? (byte)128 : np.Px[i]; p[i + 1] = np == null ? (byte)128 : np.Px[i + 1]; p[i + 2] = 25; p[i + 3] = Byte(m.metal * (sp == null ? 1 : sp.Px[i + 2] / 255.0)); });
        return (Texture(name + "_cs", Donor.Colour, cs), Texture(name + "_nam", Donor.Normal, nam));
    }

    // ---- Shape ----

    static FieldInfo Private(Type t, string name) => t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new Exception("This version of Frosty is not supported.");
    static AxisAlignedBox BoxOf(float[] b) => new AxisAlignedBox { min = new Vec3 { x = b[0], y = b[1], z = b[2] }, max = new Vec3 { x = b[3], y = b[4], z = b[5] } };

    // Texture positions per metre, which the game uses to stream pictures in the right size.
    static float Density(ModelFile.Part p)
    {
        double world = 0, flat = 0; double V(int i, int k) => p.V[p.I[i] * 12 + k];
        for (int i = 0; i < p.I.Length; i += 3)
        {
            double ax = V(i + 1, 0) - V(i, 0), ay = V(i + 1, 1) - V(i, 1), az = V(i + 1, 2) - V(i, 2), bx = V(i + 2, 0) - V(i, 0), by = V(i + 2, 1) - V(i, 1), bz = V(i + 2, 2) - V(i, 2), x = ay * bz - az * by, y = az * bx - ax * bz, z = ax * by - ay * bx;
            world += Math.Sqrt(x * x + y * y + z * z); flat += Math.Abs((V(i + 1, 10) - V(i, 10)) * (V(i + 2, 11) - V(i, 11)) - (V(i + 2, 10) - V(i, 10)) * (V(i + 1, 11) - V(i, 11)));
        }
        return world <= 0 || flat <= 0 ? 1 : (float)Math.Max(0.001, Math.Min(1000, Math.Sqrt(flat / world)));
    }

    // The donor's first section is what you see; the others are plain shapes for depth and shadows, with texture positions when they are cut out.
    static byte[] Build(MeshSetLod lod, ModelFile.Part part, float[] shift, float detail, float tile)
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms); var lists = new List<int[]>(); float density = Density(part), second = tile > 0 ? Math.Max(1f, (float)Math.Round(detail * tile)) : detail / density; void Half(float v) => w.Write(HalfUtils.Pack(v)); var v0 = part.V;
        bool cut = lod.Sections[1].GeometryDeclDesc[0].Streams[0].VertexStride == 12; uint At(int i) => cut ? HalfUtils.Pack(v0[i * 12 + 10] - shift[0]) | (uint)HalfUtils.Pack(v0[i * 12 + 11] - shift[1]) << 16 : 0;
        var ids = new Dictionary<(ulong, uint), int>(); var points = new List<(ulong, uint)>(); var depth = new int[part.Points];
        for (int i = 0; i < part.Points; i++)
        {
            ulong key = 0; for (int k = 0; k < 3; k++) key |= (ulong)HalfUtils.Pack(v0[i * 12 + k]) << (16 * k); key |= (ulong)HalfUtils.Pack(1f) << 48;
            if (!ids.TryGetValue((key, At(i)), out int id)) { ids[(key, At(i))] = id = points.Count; points.Add((key, At(i))); } depth[i] = id;
        }
        var ratios = Private(typeof(MeshSetSection), "m_texCoordRatios"); uint start = 0;
        for (int s = 0; s < lod.Sections.Count; s++)
        {
            var section = lod.Sections[s]; section.VertexOffset = (uint)ms.Position; section.StartIndex = start; section.PrimitiveCount = (uint)part.I.Length / 3; start += (uint)part.I.Length;
            if (s == 0)
            {
                section.VertexCount = (uint)part.Points; lists.Add(part.I); bool two = section.GeometryDeclDesc[0].Streams[0].VertexStride == 32; var r = (List<float>)ratios.GetValue(section); r[0] = density; if (two) r[1] = density * second;
                for (int i = 0; i < v0.Length; i += 12)
                {
                    Half(v0[i]); Half(v0[i + 1]); Half(v0[i + 2]); Half(-v0[i + 9]); Half(v0[i + 3]); Half(v0[i + 4]); Half(v0[i + 5]); Half(1);
                    Half(-v0[i + 6]); Half(-v0[i + 7]); Half(-v0[i + 8]); Half(1); float u = v0[i + 10] - shift[0], v = v0[i + 11] - shift[1]; Half(u); Half(v); if (two) { Half(u * second); Half(v * second); }
                }
            }
            else { section.VertexCount = (uint)points.Count; lists.Add(part.I.Select(i => depth[i]).ToArray()); foreach (var (p, uv) in points) { w.Write(p); if (cut) w.Write(uv); } }
        }
        while (ms.Position % 16 != 0) w.Write((byte)0); lod.VertexBufferSize = (uint)ms.Position;
        foreach (var l in lists) foreach (int i in l) w.Write((ushort)i);
        while ((ms.Position - lod.VertexBufferSize) % 16 != 0) w.Write((byte)0); lod.IndexBufferSize = (uint)ms.Position - lod.VertexBufferSize;
        return ms.ToArray();
    }

    // A donor with two levels gets the first and the third, so that far away objects stay cheap.
    public static int LevelFor(int i, int donor, int own) => Math.Min(donor == 2 ? i * 2 : i, own - 1);

    // One material of the user's model as a game mesh. Returns the new mesh file.
    public EbxAsset Mesh(string name, ModelFile model, int material, Func<string, Pic> picture, PointerRef? distances = null) => Mesh(name, model, material, Material(name + "_t", model.Materials[material], picture), distances);
    public EbxAsset Mesh(string name, ModelFile model, int material, (EbxAsset colour, EbxAsset normal) pictures, PointerRef? distances = null, float[] whole = null, float tile = 0) // tile: metres one picture covers on the ground; fine detail then repeats a whole number of times in it, so tiles meet
    {
        name += "_mesh"; var (colour, normal) = pictures;
        var set = donor.Fresh(); uint before = set.NameHash; set.FullName = name; var full = model.Lods.Select(l => l[material]).FirstOrDefault(p => p.I.Length > 3) ?? model.Lods[0][material]; var box = whole ?? ModelFile.Box(model.Lods.Select(l => l[material])); object boxed = BoxOf(box); Private(typeof(MeshSet), "m_boundingBox").SetValue(set, boxed);
        // Small numbers keep their precision, and pictures repeat, so whole steps can go.
        var shift = new[] { (float)Math.Floor(Enumerable.Range(0, full.Points).Average(i => (double)full.V[i * 12 + 10])), (float)Math.Floor(Enumerable.Range(0, full.Points).Average(i => (double)full.V[i * 12 + 11])) };
        var ratios0 = (List<float>)Private(typeof(MeshSetSection), "m_texCoordRatios").GetValue(set.Lods[0].Sections[0]);
        float detail = ratios0.Count > 1 ? ratios0[1] : 1f; var chunks = new List<Guid>();
        for (int i = 0; i < set.Lods.Count; i++) { var lod = set.Lods[i]; lod.Name = name; var data = Build(lod, model.Lods[LevelFor(i, set.Lods.Count, model.Lods.Count)][material], shift, detail, tile); chunks.Add(lod.ChunkId = AddChunk(name + " " + i, data)); }
        byte[] raw = set.SaveBytes(); var res = AddRes(name, ResourceType.MeshSet, set.ResourceMeta, raw); foreach (var id in chunks) res.LinkAsset(Am.GetChunkEntry(id));

        var asset = Copy(donor.Asset, name); dynamic root = asset.RootObject; root.MeshSetResource = new ResourceRef(res.ResRid); root.NameHash = set.NameHash; if (distances != null) root.LodGroup = distances.Value;
        void Swap(dynamic parameters) { foreach (dynamic p in parameters) { string n = p.ParameterName; if (n == donor.ColourName) p.Value = To(colour); else if (n == donor.NormalName) p.Value = To(normal); } }
        Swap(root.Materials[0].Internal.Shader.TextureParameters);
        var blocks = AddRes(name + "_mesh/blocks", ResourceType.ShaderBlockDepot, donor.Blocks.ResMeta, Settings(set, before, asset, colour, normal)); res.LinkAsset(blocks); Add(name, asset, res);

        // The bundle's list of model looks tells the game which pictures belong to a model.
        var looks = c.Open(list.Name); c.Allow(list.Name, c.IndexOf(looks, looks.RootObject) + ".Entries"); dynamic made = Exporter.Clone(row); made.Mesh = To(asset); dynamic look = made.Materials[0];
        // The game finds the settings by this number: it is the name of a block in the settings file. The donor's own number would lead nowhere, and the game crashes.
        look.MaterialId = unchecked((long)Rename((ulong)(long)look.MaterialId, set.NameHash));
        look.Material = new PointerRef(new EbxImportReference { FileGuid = asset.FileGuid, ClassGuid = (Guid)root.Materials[0].Internal.GetInstanceGuid().ExportedGuid }); Swap(look.TextureParameters);
        ((dynamic)looks.RootObject).Entries.Add(made); added++; return asset;
    }

    static ulong Rename(ulong name, uint mesh) => name == 0 ? 0 : name ^ mesh; // 0 is the game's name for an empty block

    byte[] Settings(MeshSet set, uint before, EbxAsset mesh, EbxAsset colour, EbxAsset normal)
    {
        var d = new Depot((byte[])donor.BlockData.Clone(), donor.Blocks.ResMeta); void Put(int at, byte[] b) => b.CopyTo(d.Data, at);
        var own = Enumerable.Range(0, set.Lods.Count).ToDictionary(i => Depot.LodHash(before, 0, i), i => i);
        for (int i = 0; i < set.Lods.Count; i++)
        {
            var block = d.Lods.First(b => d.HashOf(b) == Depot.LodHash(before, 0, i));
            for (int s = 0; s < block.children.Count; s++) foreach (var v in d.Values(block.children[s]))
            {
                var section = set.Lods[i].Sections[s];
                if (v.name == 0x2ce44ca6) Put(v.at, BitConverter.GetBytes(section.PrimitiveCount)); else if (v.name == 0x4ba39a5e) Put(v.at, BitConverter.GetBytes(section.VertexOffset)); else if (v.name == 0xff5aceba) Put(v.at, BitConverter.GetBytes(section.StartIndex));
            }
        }
        foreach (var v in d.Blocks.SelectMany(b => b.values).Where(v => v.type == Depot.Texture)) if (v.name == donor.ColourSlot) Put(v.at, colour.RootInstanceGuid.ToByteArray()); else if (v.name == donor.NormalSlot) Put(v.at, normal.RootInstanceGuid.ToByteArray());
        // New names for all blocks, so they never replace the donor's.
        foreach (var b in d.Blocks)
        {
            int at = b.kind == Depot.Kind.Names ? b.at + 8 : b.at; ulong h = d.HashOf(b); Put(at, BitConverter.GetBytes((b.kind == Depot.Kind.Lod || b.kind == Depot.Kind.Variation) && own.TryGetValue(h, out int lod) ? Depot.LodHash(set.NameHash, 0, lod) : Rename(h, set.NameHash)));
            if (b.kind == Depot.Kind.Mesh) Put(b.at + 24, mesh.RootInstanceGuid.ToByteArray());
        }
        return d.Data;
    }

    // ---- Objects ----

    public const string Empty = "Objects/Props/ObjectSets/Jakku/O_JAK_Cloth_01/O_JAK_Cloth_01_C", Solid = "Objects/Props/ObjectSets/_Generic/CatwalkSystem_01/CatwalkSystemPlatform_128x128x128_01";
    int added;

    // What gets placed: the mesh and, when there is a box, something to bump into.
    public EbxAsset Blueprint(string name, EbxAsset mesh, float[] box, float[] solid)
    {
        var asset = Copy(Am.GetEbxEntry(solid == null ? Empty : Solid), name); dynamic body = ((dynamic)asset.RootObject).Object.Internal; body.Mesh = To(mesh); dynamic bounds = body.PartBoundingBoxes[0], lo = bounds.min, hi = bounds.max;
        lo.x = box[0]; lo.y = box[1]; lo.z = box[2]; hi.x = box[3]; hi.y = box[4]; hi.z = box[5]; bounds.min = lo; bounds.max = hi; body.PartBoundingBoxes[0] = bounds;
        if (solid != null)
        {
            var from = Am.GetEbxEntry(Solid + "_Physics_Win32"); var data = Am.GetResEntry((ulong)((dynamic)Am.GetEbx(from, true).RootObject).Resource); string file = name + "_physics_win32";
            var res = AddRes(file, ResourceType.HavokPhysicsData, data.ResMeta, BoxShape.Make(Game.ReadAll(Am.GetRes(data)), solid)); var physics = Copy(from, file); ((dynamic)physics.RootObject).Resource = new ResourceRef(res.ResRid); Add(file, physics, res);
            foreach (dynamic o in asset.Objects) if (o.GetType().Name == "RigidBodyData") o.Asset = To(physics);
        }
        Add(name, asset); return asset;
    }

    // An object of the game with another mesh. Its collision and all other parts stay.
    public EbxAsset Blueprint(string name, EbxAssetEntry like, EbxAsset mesh) { var asset = Copy(like, name); ((dynamic)asset.RootObject).Object.Internal.Mesh = To(mesh); Add(name, asset); return asset; }

    // The same steps as Exporter.Copies.
    public void Place(LayerInfo host, EbxAsset blueprint, float[] m) => Place(c, host, To(blueprint), m);
    public static void Place(ExportContext c, LayerInfo host, PointerRef blueprint, float[] m)
    {
        var asset = c.Open(host.file); var like = asset.Objects.FirstOrDefault(x => x.GetType().Name == "ObjectReferenceObjectData" && ((dynamic)x).ObjectVariation.Type == PointerRefType.Null && Game.Target(((dynamic)x).Blueprint)?.Type == "ObjectBlueprint") ?? TypeLibrary.CreateObject("ObjectReferenceObjectData");
        dynamic made = Exporter.Clone(like); Guid id = Utils.GenerateDeterministicGuid(asset.Objects, (Type)made.GetType(), asset.FileGuid); var b = id.ToByteArray();
        made.SetInstanceGuid(new AssetClassGuid(id, -1)); made.Flags = (uint)((b[3] & 1) << 24 | b[2] << 16 | b[1] << 8 | b[0]); made.Blueprint = blueprint;
        dynamic t = made.BlueprintTransform; new Mat(m).Then(new Mat(host.matrix).Inverse()).WriteTo(t); made.BlueprintTransform = t;
        asset.AddObject(made); asset.AddDependency(blueprint.External.FileGuid); ((dynamic)asset.RootObject).Objects.Add(new PointerRef((object)made)); c.Allow(host.file, "+" + (asset.Objects.Count() - 1));
    }

    // Everything that was in the list of looks must still be there, unchanged.
    public void Check() => Check(c, list.Name, added);
    public static void Check(ExportContext c, string list, int added)
    {
        dynamic was = Game.Load(list).RootObject, now = c.Open(list).RootObject; int n = was.Entries.Count; if (now.Entries.Count < n + added) throw new Exception("The list of models was damaged.");
        for (int i = 0; i < n; i++) if (Look(was.Entries[i]) != Look(now.Entries[i])) throw new Exception("The list of models was damaged.");
    }
    static string Look(dynamic e)
    {
        string At(PointerRef p) => p.Type == PointerRefType.External ? p.External.ToString() : p.Type.ToString(); var s = new StringBuilder(At(e.Mesh) + (uint)e.VariationAssetNameHash);
        foreach (dynamic m in e.Materials) { s.Append(At(m.Material) + At(m.MaterialVariation) + m.MaterialId + m.SurfaceShaderGuid + m.SurfaceShaderId); foreach (dynamic p in m.TextureParameters) s.Append((string)p.ParameterName + At(p.Value)); }
        return s.ToString();
    }
}

// A solid box: the game's own file for a box-shaped prop with other sizes. The file holds the shape twice, for 32-bit and 64-bit programs.
static class BoxShape
{
    static float F(byte[] d, int at) => BitConverter.ToSingle(d, at);
    static List<int> Shapes(byte[] d)
    {
        var l = new List<int>(); for (int i = 0x90; i + 0x40 < d.Length; i += 16) if (U(d, i + 0x20) == 8 && U(d, i + 0x22) == 0x20 && U(d, i + 0x30) == 8 && U(d, i + 0x34) == 6 && U(d, i + 0x38) == 24) l.Add(i);
        if (l.Count != 2) throw new Exception("The game's box shape is not as expected."); return l;
    }
    static int U(byte[] d, int at) => BitConverter.ToUInt16(d, at);

    // Lowest and highest corner; fails when it isn't a straight box.
    public static float[] Read(byte[] d, int shape)
    {
        var b = new[] { 1e9f, 1e9f, 1e9f, -1e9f, -1e9f, -1e9f }; int v = shape + 0x20 + U(d, shape + 0x22), p = shape + 0x30 + U(d, shape + 0x32);
        for (int i = 0; i < 8; i++) for (int k = 0; k < 3; k++) { float x = F(d, v + i * 16 + k * 4); b[k] = Math.Min(b[k], x); b[k + 3] = Math.Max(b[k + 3], x); }
        for (int i = 0; i < 8; i++) for (int k = 0; k < 3; k++) { float x = F(d, v + i * 16 + k * 4); if (Math.Min(Math.Abs(x - b[k]), Math.Abs(x - b[k + 3])) > 0.001f) throw new Exception("The game's box shape is not as expected."); }
        for (int i = 0; i < 6; i++) { int axis = Enumerable.Range(0, 3).First(k => Math.Abs(F(d, p + i * 16 + k * 4)) > 0.99f); float n = F(d, p + i * 16 + axis * 4), at = -F(d, p + i * 16 + 12) * n; if (Math.Abs(at - b[n > 0 ? axis + 3 : axis]) > 0.001f) throw new Exception("The game's box shape is not as expected."); }
        return b;
    }

    public static byte[] Make(byte[] game, float[] box)
    {
        var d = (byte[])game.Clone(); void Put(int at, float x) => BitConverter.GetBytes(x).CopyTo(d, at); var to = (float[])box.Clone();
        for (int k = 0; k < 3; k++) if (to[k + 3] - to[k] < 0.05f) { float mid = (to[k] + to[k + 3]) / 2; to[k] = mid - 0.025f; to[k + 3] = mid + 0.025f; } // thin sheets need some thickness
        double Volume(float[] b) => (double)(b[3] - b[0]) * (b[4] - b[1]) * (b[5] - b[2]);
        for (int k = 0; k < 3; k++) { Put(0x50 + k * 4, to[k]); Put(0x60 + k * 4, to[k + 3]); }
        foreach (int shape in Shapes(game))
        {
            var was = Read(game, shape); int v = shape + 0x20 + U(game, shape + 0x22), p = shape + 0x30 + U(game, shape + 0x32);
            for (int i = 0; i < 8; i++) for (int k = 0; k < 3; k++) { float x = F(game, v + i * 16 + k * 4); Put(v + i * 16 + k * 4, Math.Abs(x - was[k]) < Math.Abs(x - was[k + 3]) ? to[k] : to[k + 3]); }
            for (int i = 0; i < 6; i++) { int axis = Enumerable.Range(0, 3).First(k => Math.Abs(F(game, p + i * 16 + k * 4)) > 0.99f); float n = F(game, p + i * 16 + axis * 4); Put(p + i * 16 + 12, n > 0 ? -to[axis + 3] : to[axis]); }
            // Weight and centre, packed: three 16-bit numbers and a shared scale. Then the same volume twice.
            float size = (float)Volume(was); int mass = -1; for (int i = shape + 0x100; i < Math.Min(game.Length - 8, shape + 0x260); i += 4) if (Math.Abs(F(game, i) - size) < size * 0.02f && F(game, i) == F(game, i + 4)) { mass = i; break; }
            if (mass < 0) throw new Exception("The game's box shape is not as expected.");
            double x0 = to[3] - to[0], y0 = to[4] - to[1], z0 = to[5] - to[2], m = Volume(to);
            Pack(d, mass - 24, (to[0] + to[3]) / 2, (to[1] + to[4]) / 2, (to[2] + to[5]) / 2); Pack(d, mass - 16, m / 8 * (y0 * y0 + z0 * z0), m / 8 * (x0 * x0 + z0 * z0), m / 8 * (x0 * x0 + y0 * y0));
            for (int k = 0; k < 4; k++) BitConverter.GetBytes((ushort)(k == 3 ? 0x8000 + 30000 : 0x8000)).CopyTo(d, mass - 8 + k * 2); // weight lies along the axes
            Put(mass, (float)m); Put(mass + 4, (float)m);
        }
        foreach (int shape in Shapes(d)) { var now = Read(d, shape); for (int k = 0; k < 6; k++) if (now[k] != to[k]) throw new Exception("The solid box could not be made."); }
        return d;
    }

    public static double[] Unpack(byte[] d, int at) { double scale = BitConverter.ToSingle(BitConverter.GetBytes(U(d, at + 6) << 16), 0); return Enumerable.Range(0, 3).Select(k => BitConverter.ToInt16(d, at + k * 2) * 65536.0 * scale).ToArray(); }
    static void Pack(byte[] d, int at, params double[] v)
    {
        double top = Math.Max(1e-9, v.Max(Math.Abs)); int e = (int)Math.Floor(Math.Log(top, 2)) + 1; if (top / Math.Pow(2, e) * 32768 > 32767) e++; // top / 2^e < 1
        for (int k = 0; k < 3; k++) BitConverter.GetBytes((short)Math.Round(v[k] / Math.Pow(2, e) * 32768)).CopyTo(d, at + k * 2);
        BitConverter.GetBytes((ushort)((e - 31 + 127) << 7)).CopyTo(d, at + 6);
    }
}
