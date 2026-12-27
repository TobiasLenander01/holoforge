// Turns a game level into files the editor can show: scene.json, transforms.bin, meshes.bin, textures.bin, terrain.bin.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frosty.Core;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json;
using MeshSet = MeshSetPlugin.Resources.MeshSet;
using MeshSetLod = MeshSetPlugin.Resources.MeshSetLod;

sealed class LayerInfo { public string name, file, group; public bool on; public float[] matrix; public bool locked, placed; }
sealed class PartInfo { public int mesh; public float[] m; }
sealed class ItemInfo { public string name; public List<PartInfo> parts = new List<PartInfo>(); public bool copy; public string why; }
sealed class SectionInfo { public int start, count, tex, mat; [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int cut; }
sealed class MeshInfo { public string name; public int vertex, vertices, index, indices; public float[] box; public List<SectionInfo> sections = new List<SectionInfo>(); [JsonIgnore] public Dictionary<int, List<(uint, Guid)>> slots; }
sealed class TextureInfo { public int offset, size, width, height; public string format; [JsonIgnore] public bool cut; }
sealed class GridInfo { public int size, offset; public float x, z, step; }
sealed class ScenePlace { public string kind; public int layer, item, obj, n, havok; }

sealed class Scene
{
    public int format = Importer.Format;
    public uint game;
    public string level, name;
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool bare; // only the land: the scenery of the map was left out
    public List<LayerInfo> layers = new List<LayerInfo>();
    public List<ItemInfo> items = new List<ItemInfo>();
    public List<int[]> nocopy = new List<int[]>(); // [layer, item]
    public List<MeshInfo> meshes = new List<MeshInfo>();
    public List<TextureInfo> textures = new List<TextureInfo>();
    public List<GridInfo> terrain = new List<GridInfo>();
    public Dictionary<string, object> features = new Dictionary<string, object>();
    // One row per object: kind (0 placed object, 1 static), layer, item, object index in its file, instance number, collision number.
    public List<int[]> objects = new List<int[]>();
    public float[] start;
}

sealed partial class Importer
{
    public const int Format = 6;
    readonly string level, folder;
    string leaveOut; // the scenery, when only the land is wanted
    int triangles = 1200, pixels = 128; // how detailed models and pictures get
    readonly Scene scene = new Scene();
    readonly List<float> transforms = new List<float>();
    readonly Dictionary<string, int> itemIds = new Dictionary<string, int>(), meshIds = new Dictionary<string, int>();
    readonly HashSet<int> levelBundles = new HashSet<int>();
    readonly Dictionary<Guid, int> textureIds = new Dictionary<Guid, int>();
    readonly Dictionary<Guid, Dictionary<int, Guid>> materials = new Dictionary<Guid, Dictionary<int, Guid>>();
    readonly HashSet<(Guid, Guid)> networked = new HashSet<(Guid, Guid)>();
    readonly HashSet<string> visited = new HashSet<string>();
    readonly MemoryStream meshData = new MemoryStream(), textureData = new MemoryStream();
    static AssetManager Am => Game.Am;

    public Importer(string level, string folder, bool bare = false) { this.level = level; this.folder = folder; scene.bare = bare; }

    public void Run()
    {
        var root = Am.GetEbxEntry(level);
        if (root == null || root.Type != "LevelData") throw new Exception("That map is not in the game: " + level);
        string scenery = scene.bare ? NewMaps.Scenery(root) : null; if (scene.bare && scenery == null) throw new Exception("The land of this map can't be used without its scenery.");
        Directory.CreateDirectory(folder);
        scene.level = root.Name; scene.name = root.Name.Substring(root.Name.LastIndexOf('/') + 1); scene.game = App.FileSystem.Head;
        string home = root.Name.Substring(0, root.Name.LastIndexOf('/') + 1).ToLower(); if (scenery != null) leaveOut = home + scenery;

        Game.Progress(8, "Reading materials");
        var bundles = levelBundles;
        foreach (var e in Am.EnumerateEbx()) if (e.Name.ToLower().StartsWith(home)) foreach (int b in e.Bundles) bundles.Add(b);
        foreach (var e in Am.EnumerateEbx("NetworkRegistryAsset").Where(x => x.Name.ToLower().StartsWith(home))) ReadNetworked(Am.GetEbx(e, true));
        foreach (var e in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Any(bundles.Contains))) ReadMaterials(Am.GetEbx(e, true));

        Game.Progress(20, "Reading objects");
        Visit(root, Mat.Identity, true, scene.name);

        Game.Progress(75, "Reading the ground");
        ReadTerrain(home, bundles);
        if (scene.objects.Count == 0) throw new Exception("This map has no objects the editor can read.");

        var context = new ImportContext { scene = scene, folder = folder, home = home, level = root, bundles = bundles, previews = textureIds, Preview = TextureOf, TextureFile = TextureFile }; int step = 0;
        foreach (var f in Feature.All)
        {
            Game.Progress(82 + 2 * step++, "Reading " + f.Key);
            // A map stays usable when one tool can't read it.
            try { var section = f.Import(context); if (section != null) scene.features[f.Key] = section; } catch (Exception e) { Console.Error.WriteLine($"Skipped {f.Key}: {e}"); }
        }

        Game.Progress(97, "Saving");
        var raw = new byte[transforms.Count * 4]; Buffer.BlockCopy(transforms.ToArray(), 0, raw, 0, raw.Length);
        File.WriteAllBytes(Path.Combine(folder, "transforms.bin"), raw);
        File.WriteAllBytes(Path.Combine(folder, "meshes.bin"), meshData.ToArray());
        File.WriteAllBytes(Path.Combine(folder, "textures.bin"), textureData.ToArray());
        File.WriteAllText(Path.Combine(folder, "scene.json"), JsonConvert.SerializeObject(scene)); // last: marks the import as complete
        Game.Progress(100, $"{scene.objects.Count} objects, {scene.meshes.Count} models, {scene.textures.Count} textures");
    }

    void ReadNetworked(EbxAsset asset)
    {
        foreach (dynamic o in asset.Objects) if (Game.Has(o, "Objects")) foreach (var p in o.Objects) if (p.Type == PointerRefType.External) networked.Add(((Guid)p.External.FileGuid, (Guid)p.External.ClassGuid));
    }

    // How likely a texture is the material's main colour.
    public static int Rank(string parameter, string file)
    {
        int r = parameter.Contains("basecolor") || parameter.Contains("diffuse") || parameter.Contains("albedo") ? 5 : file.EndsWith("_cs") || file.EndsWith("_c") || file.EndsWith("_d") ? 4 : file.Contains("_cs") || file.EndsWith("_ca") || file.Contains("basecolor") ? 3 : parameter.Contains("color") ? 2 : 0;
        return parameter.Contains("detail") || parameter.Contains("mask") || parameter.Contains("normal") ? Math.Min(r, 1) : r;
    }

    // Materials that use a shader graph directly name no textures in the variation databases. Theirs are in the compiled shader settings of the model.
    sealed class Settings
    {
        readonly Depot depot; readonly List<Depot.Block> lods;
        public Settings(ResAssetEntry mesh, MeshSet set)
        {
            var res = Am.GetResEntry(mesh.Name.ToLower() + "_mesh/blocks") ?? Am.GetResEntry(mesh.Name.ToLower() + "/blocks"); if (res == null) return;
            depot = new Depot(Game.ReadAll(Am.GetRes(res)), res.ResMeta); var all = depot.Lods.ToList(); lods = new List<Depot.Block>();
            for (int i = 0; i < set.Lods.Count; i++) { ulong hash = Depot.LodHash(set.NameHash, 0, i); lods.Add(all.FirstOrDefault(b => depot.HashOf(b) == hash)); }
        }
        public List<(uint, Guid)> Of(int lod, int section) => depot == null || lods[lod] == null || section >= lods[lod].children.Count ? new List<(uint, Guid)>() : depot.Textures(lods[lod].children[section]).ToList();
    }

    // The shader settings name textures by their inner id.
    Dictionary<Guid, Guid> inner;
    Guid TextureFile(Guid id)
    {
        if (inner == null)
        {
            inner = new Dictionary<Guid, Guid>();
            foreach (string type in new[] { "TextureAsset", "TextureArrayAsset" }) foreach (var e in Am.EnumerateEbx(type).Where(x => x.Bundles.Any(levelBundles.Contains)))
                try { inner[(Guid)((dynamic)Am.GetEbx(e, true).RootObject).GetInstanceGuid().ExportedGuid] = e.Guid; } catch (Exception) { }
        }
        return inner.TryGetValue(id, out var file) ? file : Guid.Empty;
    }

    List<(uint, Guid)> Known(List<(uint, Guid)> list) => list.Select(x => (x.Item1, TextureFile(x.Item2))).Where(x => x.Item2 != Guid.Empty).ToList();
    Guid Colour(List<(uint, Guid)> list) => list.Select(x => (x.Item2, rank: Rank("", Am.GetEbxEntry(x.Item2).Name.ToLower()))).Where(x => x.rank > 0).OrderByDescending(x => x.rank).Select(x => x.Item1).FirstOrDefault();

    void ReadMaterials(EbxAsset asset)
    {
        foreach (dynamic entry in ((dynamic)asset.RootObject).Entries)
        {
            var mesh = Game.Target(entry.Mesh); if (mesh == null || (materials.ContainsKey(mesh.Guid) && (uint)entry.VariationAssetNameHash != 0)) continue;
            var list = new Dictionary<int, Guid>(); int i = 0;
            foreach (dynamic material in entry.Materials)
            {
                Guid best = Guid.Empty; int rank = 0;
                foreach (dynamic p in material.TextureParameters)
                {
                    if (p.Value.Type != PointerRefType.External) continue;
                    string n = ((string)p.ParameterName).ToLower(); var file = Am.GetEbxEntry((Guid)p.Value.External.FileGuid); string f = file?.Name.ToLower() ?? "";
                    int r = Rank(n, f);
                    if (r > rank) { rank = r; best = (Guid)p.Value.External.FileGuid; }
                }
                if (best != Guid.Empty) list[i] = best;
                i++;
            }
            materials[mesh.Guid] = list;
        }
    }

    void Visit(EbxAssetEntry file, Mat parent, bool on, string group)
    {
        if (!visited.Add(file.Name.ToLower() + "|" + string.Join(",", parent.V))) return;
        var asset = Am.GetEbx(file, true); int layer = scene.layers.Count;
        scene.layers.Add(new LayerInfo { name = file.Name.Substring(file.Name.LastIndexOf('/') + 1), file = file.Name, group = group, on = on, matrix = parent.V });
        if (scene.layers.Count % 10 == 0) Game.Progress(Math.Min(74, 20 + scene.layers.Count / 4), "Reading " + scene.layers[layer].name);
        var objects = asset.Objects.ToList();
        for (int i = 0; i < objects.Count; i++)
        {
            dynamic o = objects[i]; string type = objects[i].GetType().Name;
            if (type == "SubWorldReferenceObjectData" || type == "LayerReferenceObjectData")
            {
                EbxAssetEntry child = Game.Target(o.Blueprint);
                if (child == null && type[0] == 'S') child = Am.GetEbxEntry((string)o.BundleName);
                if (child == null) continue;
                bool sub = type[0] == 'S'; if (sub && leaveOut != null && child.Name.Equals(leaveOut, StringComparison.OrdinalIgnoreCase)) continue;
                Visit(child, Mat.From(o.BlueprintTransform).Then(parent), on && (!sub || (bool)o.AutoLoad), sub ? child.Name.Substring(child.Name.LastIndexOf('/') + 1) : group);
            }
            else if (type == "ObjectReferenceObjectData" || type == "SpatialPrefabReferenceObjectData")
            {
                EbxAssetEntry blueprint = Game.Target(o.Blueprint); if (blueprint == null) continue;
                int item = Item(blueprint);
                bool net = networked.Contains((file.Guid, (Guid)o.GetInstanceGuid().ExportedGuid));
                Add(0, layer, item, i, net ? 1 : 0, -1, Mat.From(o.BlueprintTransform).Then(parent));
            }
            else if (type == "StaticModelGroupEntityData") Statics(o, layer, i, parent);
        }
    }

    readonly List<EbxAssetEntry> blueprints = new List<EbxAssetEntry>();

    void Add(int kind, int layer, int item, int obj, int n, int havok, Mat m) { if (kind == 0) scene.layers[layer].placed = true; scene.objects.Add(new[] { kind, layer, item, obj, n, havok }); transforms.AddRange(m.V); }

    // Where a copy of a static object can go: a layer that loads together with the original, in a part of the map that already carries the object's files.
    public static LayerInfo Host(Scene scene, LayerInfo layer, EbxAssetEntry blueprint) =>
        scene.layers.Where(l => l.group == layer.group && l.on == layer.on && Am.GetEbxEntry(l.file).Type == "LayerData" && Am.GetEbxEntry(l.file).Bundles.Any(blueprint.Bundles.Contains))
            .OrderByDescending(l => l.placed).ThenBy(l => l.file).FirstOrDefault();

    public static ResAssetEntry CollisionOf(string file) => Am.GetResEntry(file.ToLower() + "/staticmodelgroup_physics_win32");

    void Statics(dynamic group, int layer, int obj, Mat parent)
    {
        var entry = CollisionOf(scene.layers[layer].file); Havok havok = null;
        if (entry != null) havok = new Havok(Game.ReadAll(Am.GetRes(entry)), entry.ResMeta);
        scene.layers[layer].locked = havok != null && havok.Extra;
        int n = 0, h = 0, expected = 0;
        foreach (dynamic m in group.MemberDatas) if (m.InstanceTransforms.Count == 0) expected += (int)m.InstanceCount;
        if (expected != (havok?.Count ?? 0)) throw new Exception($"{scene.layers[layer].name}: the collision file holds {havok?.Count ?? 0} objects, the map lists {expected}.");
        foreach (dynamic m in group.MemberDatas)
        {
            int count = (int)m.InstanceCount; bool own = m.InstanceTransforms.Count > 0;
            EbxAssetEntry blueprint = Game.Target(m.MemberType);
            int item = blueprint == null ? -1 : Item(blueprint, Game.Target(m.MeshAsset), (int)m.NetworkIdCountPerInstance > 0);
            for (int i = 0; i < count; i++, n++)
            {
                int slot = own ? -1 : h++;
                if (item >= 0) Add(1, layer, item, obj, n, slot, (own ? Mat.From(m.InstanceTransforms[i]) : havok.Get(slot)).Then(parent));
            }
        }
    }

    int Item(EbxAssetEntry blueprint, EbxAssetEntry mesh = null, bool network = false)
    {
        string key = blueprint.Name + "|" + mesh?.Name + "|" + network;
        if (itemIds.TryGetValue(key, out int id)) return id;
        var item = new ItemInfo { name = blueprint.Name.Substring(blueprint.Name.LastIndexOf('/') + 1), copy = !network, why = network ? "it takes part in online state" : null };
        itemIds[key] = id = scene.items.Count; scene.items.Add(item); blueprints.Add(blueprint);
        if (mesh != null) { int m = Mesh(mesh); if (m >= 0) item.parts.Add(new PartInfo { mesh = m }); }
        else Parts(blueprint, Mat.Identity, item.parts, 0);
        return id;
    }

    void Parts(EbxAssetEntry blueprint, Mat at, List<PartInfo> parts, int depth)
    {
        if (depth > 6 || parts.Count > 400) return;
        dynamic root = Am.GetEbx(blueprint, true).RootObject; var list = new List<dynamic>();
        if (Game.Has(root, "Object") && root.Object.Type == PointerRefType.Internal) list.Add(root.Object.Internal);
        if (Game.Has(root, "Objects")) foreach (var p in root.Objects) if (p.Type == PointerRefType.Internal) list.Add(p.Internal);
        foreach (dynamic o in list)
        {
            if (Game.Has(o, "BlueprintTransform") && Game.Has(o, "Blueprint")) { EbxAssetEntry child = Game.Target(o.Blueprint); if (child != null && !child.Type.Contains("Effect") && !child.Type.Contains("Logic")) Parts(child, Mat.From(o.BlueprintTransform).Then(at), parts, depth + 1); }
            else if (Game.Has(o, "Mesh") && Game.Target(o.Mesh) != null) { int m = Mesh(Game.Target(o.Mesh)); if (m >= 0) parts.Add(new PartInfo { mesh = m, m = Mat.From(o.Transform).Then(at).V }); }
        }
    }

    int Mesh(EbxAssetEntry entry)
    {
        if (meshIds.TryGetValue(entry.Name, out int id)) return id;
        meshIds[entry.Name] = -1;
        try { id = ReadMesh(entry); } catch (Exception e) { Console.Error.WriteLine($"Skipped model {entry.Name}: {e.Message}"); id = -1; }
        return meshIds[entry.Name] = id;
    }

    int ReadMesh(EbxAssetEntry entry)
    {
        dynamic asset = Am.GetEbx(entry, true).RootObject;
        var res = Am.GetResEntry((ulong)asset.MeshSetResource); if (res == null) return -1;
        var set = Am.GetResAs<MeshSet>(res);
        MeshSetLod lod = null;
        foreach (var l in set.Lods) { lod = l; if (l.Sections.Sum(s => (long)s.PrimitiveCount) <= triangles) break; }
        if (lod == null) return -1;
        var chunk = Am.GetChunkEntry(lod.ChunkId); byte[] data = chunk != null ? Game.ReadAll(Am.GetChunk(chunk)) : lod.InlineData; if (data == null) return -1;

        var use = new HashSet<int>(); for (int c = 0; c < Math.Min(3, lod.CategorySubsetIndices.Count); c++) foreach (byte s in lod.CategorySubsetIndices[c]) use.Add(s);
        materials.TryGetValue(entry.Guid, out var textures);
        var info = new MeshInfo { name = entry.Name, vertex = (int)meshData.Position }; Settings settings = null; bool Bare(MeshSetPlugin.Resources.MeshSetSection s) => textures == null || !textures.ContainsKey(s.MaterialId);
        if (set.Lods.Any(l => l.Sections.Any(Bare)))
        {
            settings = new Settings(res, set); info.slots = new Dictionary<int, List<(uint, Guid)>>();
            for (int l = 0; l < set.Lods.Count; l++) for (int s = 0; s < set.Lods[l].Sections.Count; s++)
            {
                var section = set.Lods[l].Sections[s]; if (!Bare(section) || section.PrimitiveCount == 0 || !set.Lods[l].CategorySubsetIndices.Take(3).Any(c => c.Contains((byte)s))) continue;
                if (!info.slots.TryGetValue(section.MaterialId, out var list)) info.slots[section.MaterialId] = list = new List<(uint, Guid)>();
                foreach (var x in Known(settings.Of(l, s))) if (!list.Any(y => y.Item2 == x.Item2)) list.Add(x);
            }
        }
        var points = new BinaryWriter(meshData); var indices = new List<uint>(); var box = new[] { 1e9f, 1e9f, 1e9f, -1e9f, -1e9f, -1e9f };
        for (int s = 0; s < lod.Sections.Count; s++)
        {
            var section = lod.Sections[s]; if (!use.Contains(s) || section.VertexCount == 0 || section.PrimitiveCount == 0) continue;
            var decl = section.GeometryDeclDesc[0]; int count = (int)section.VertexCount; var start = new int[decl.Streams.Length];
            for (int k = 1; k < start.Length; k++) start[k] = start[k - 1] + decl.Streams[k - 1].VertexStride * count;
            var pos = decl.Elements.FirstOrDefault(e => e.Usage == VertexElementUsage.Pos); var uv = decl.Elements.FirstOrDefault(e => e.Usage == VertexElementUsage.TexCoord0); var bone = decl.Elements.FirstOrDefault(e => e.Usage == VertexElementUsage.BoneIndices);
            if (pos.Usage != VertexElementUsage.Pos) continue;
            bool half = pos.Format == VertexElementFormat.Half3 || pos.Format == VertexElementFormat.Half4; if (!half && pos.Format != VertexElementFormat.Float3 && pos.Format != VertexElementFormat.Float4) continue;
            bool parts = lod.Type == MeshSetPlugin.Resources.MeshType.MeshType_Composite && lod.PartTransforms.Count > 0 && bone.Usage == VertexElementUsage.BoneIndices;
            int At(GeometryDeclarationDesc.Element e, int v) => (int)section.VertexOffset + start[e.StreamIndex] + v * decl.Streams[e.StreamIndex].VertexStride + e.Offset;
            uint baseVertex = (uint)info.vertices;
            for (int v = 0; v < count; v++)
            {
                int p = At(pos, v); var q = new float[3];
                for (int k = 0; k < 3; k++) q[k] = half ? HalfUtils.Unpack(BitConverter.ToUInt16(data, p + k * 2)) : BitConverter.ToSingle(data, p + k * 4);
                if (parts)
                {
                    int b = bone.Format == VertexElementFormat.UShort4 ? BitConverter.ToUInt16(data, At(bone, v)) : data[At(bone, v)]; if (b < section.BoneList.Count) b = section.BoneList[b];
                    if (b < lod.PartTransforms.Count) { var (x, y, z) = Mat.From(lod.PartTransforms[b]).Point(q[0], q[1], q[2]); q[0] = x; q[1] = y; q[2] = z; }
                }
                for (int k = 0; k < 3; k++) { if (float.IsNaN(q[k]) || Math.Abs(q[k]) > 1e6) throw new Exception("bad point"); points.Write(q[k]); box[k] = Math.Min(box[k], q[k]); box[k + 3] = Math.Max(box[k + 3], q[k]); }
                if (uv.Usage == VertexElementUsage.TexCoord0 && uv.Format == VertexElementFormat.Half2) points.Write(BitConverter.ToUInt32(data, At(uv, v)));
                else if (uv.Usage == VertexElementUsage.TexCoord0 && uv.Format == VertexElementFormat.Float2) { points.Write(HalfUtils.Pack(BitConverter.ToSingle(data, At(uv, v)))); points.Write(HalfUtils.Pack(BitConverter.ToSingle(data, At(uv, v) + 4))); }
                else points.Write(0u);
            }
            int size = lod.IndexUnitSize / 8, from = (int)lod.VertexBufferSize + (int)section.StartIndex * size, total = (int)section.PrimitiveCount * 3;
            Guid texture = Guid.Empty; if (Bare(section)) texture = Colour(Known(settings.Of(set.Lods.IndexOf(lod), s))); else texture = textures[section.MaterialId]; int picture = texture == Guid.Empty ? -1 : TextureOf(texture);
            info.sections.Add(new SectionInfo { start = indices.Count, count = total, mat = section.MaterialId, tex = picture, cut = picture >= 0 && scene.textures[picture].cut && Cuts(lod, s) ? 1 : 0 });
            for (int k = 0; k < total; k++) { uint v = size == 2 ? BitConverter.ToUInt16(data, from + k * 2) : BitConverter.ToUInt32(data, from + k * 4); if (v >= count) throw new Exception("bad index"); indices.Add(v + baseVertex); }
            info.vertices += count;
        }
        if (indices.Count == 0) { meshData.SetLength(info.vertex); return -1; }
        info.index = (int)meshData.Position; info.indices = indices.Count; info.box = box;
        foreach (uint i in indices) points.Write(i);
        scene.meshes.Add(info);
        return scene.meshes.Count - 1;
    }

    int TextureOf(Guid file)
    {
        if (textureIds.TryGetValue(file, out int id)) return id;
        textureIds[file] = -1;
        try
        {
            dynamic asset = Am.GetEbx(Am.GetEbxEntry(file), true).RootObject;
            var t = Am.GetResAs<Texture>(Am.GetResEntry((ulong)asset.Resource)); if (t.Data == null) return -1;
            string format = t.PixelFormat; if (!format.StartsWith("BC1") && !format.StartsWith("BC3") && !format.StartsWith("BC7")) return -1;
            int mip = 0, w = t.Width, h = t.Height; while (mip < t.MipCount - 1 && Math.Max(w, h) > pixels) { mip++; w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); }
            byte[] data = Game.ReadAll(t.Data); long tail = 0; int slices = Math.Max(1, (int)t.SliceCount);
            for (int k = mip; k < t.MipCount; k++) tail += (long)t.MipSizes[k] * slices;
            int block = format.StartsWith("BC1") ? 8 : 16, size = Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * block; long at = data.Length - tail;
            if (at < 0 || at + size > data.Length) return -1;
            scene.textures.Add(new TextureInfo { offset = (int)textureData.Position, size = size, width = w, height = h, format = format.Substring(0, 3), cut = Cut(data, tail, t, mip, format.Substring(0, 3), Am.GetEbxEntry(file).Name) });
            textureData.Write(data, (int)at, size);
            return textureIds[file] = scene.textures.Count - 1;
        }
        catch (Exception e) { Console.Error.WriteLine($"Skipped texture {file}: {e.Message}"); return -1; }
    }

    // Solid parts also use the fourth channel, for other things. When the game cuts a part out, it also does so in the depth pass, which then needs texture coordinates.
    static bool Cuts(MeshSetLod lod, int s)
    {
        var use = lod.CategorySubsetIndices; if (use.Count < 4 || !use[0].Contains((byte)s)) return true; var own = lod.Sections[s];
        var depth = use[3].Where(d => d == s || (lod.Sections[d].MaterialId == own.MaterialId && lod.Sections[d].PrimitiveCount == own.PrimitiveCount)).ToList();
        return depth.Count == 0 || depth.Any(d => lod.Sections[d].GeometryDeclDesc[0].Elements.Any(e => e.Usage == VertexElementUsage.TexCoord0));
    }

    // Leaves, grates and the like: the fourth channel is a stencil, so nearly every pixel is either there or not. In "_CS" pictures it is the shine.
    static bool Cut(byte[] data, long tail, Texture t, int mip, string kind, string name)
    {
        if (kind == "BC1" || t.SliceCount > 1 || !t.PixelFormat.EndsWith("SRGB") || TexFile.ChannelsOf(name).EndsWith("S")) return false;
        long at = data.Length - tail; if (mip > 0) at -= t.MipSizes[--mip]; int w = Math.Max(1, t.Width >> mip), h = Math.Max(1, t.Height >> mip); if (at < 0) return false;
        var p = Codec.Decode(kind, data, w, h, (int)at); int gone = 0, there = 0, n = w * h; for (int i = 3; i < p.Px.Length; i += 4) if (p.Px[i] < 40) gone++; else if (p.Px[i] > 190) there++;
        return gone > n * 0.03 && there > n * 0.05 && gone + there > n * 0.7;
    }

    void ReadTerrain(string home, HashSet<int> bundles)
    {
        // Some maps keep nearly all scenery in a part that the game's modes switch on. Show such parts, or the map would look empty.
        var seen = scene.objects.Where(o => scene.items[o[2]].parts.Count > 0).GroupBy(o => scene.layers[o[1]].group).ToDictionary(g => g.Key, g => g.Count());
        int all = seen.Values.Sum(), shown = scene.objects.Count(o => scene.layers[o[1]].on && scene.items[o[2]].parts.Count > 0);
        if (shown * 10 < all) foreach (var l in scene.layers) if (seen.TryGetValue(l.group, out int count) && count * 5 >= all) l.on = true;

        // Find what can't be copied now, so the editor never offers it.
        foreach (var pair in scene.objects.Where(o => o[0] == 1 && scene.items[o[2]].copy).Select(o => (o[1], o[2])).Distinct())
            if (Host(scene, scene.layers[pair.Item1], blueprints[pair.Item2]) == null) scene.nocopy.Add(new[] { pair.Item1, pair.Item2 });

        // Centre on where most visible objects stand.
        var xs = new List<float>(); var ys = new List<float>(); var zs = new List<float>();
        for (int i = 0; i < scene.objects.Count; i++) if (scene.layers[scene.objects[i][1]].on) { xs.Add(transforms[i * 12 + 9]); ys.Add(transforms[i * 12 + 10]); zs.Add(transforms[i * 12 + 11]); }
        if (xs.Count == 0) { xs.Add(0); ys.Add(0); zs.Add(0); }
        xs.Sort(); ys.Sort(); zs.Sort(); float cx = xs[xs.Count / 2], cy = ys[ys.Count / 2], cz = zs[zs.Count / 2];
        scene.start = new[] { cx, cy, cz };

        var res = Am.EnumerateRes((uint)ResourceType.TerrainStreamingTree).FirstOrDefault(r => r.Name.ToLower().StartsWith(home));
        var output = new MemoryStream();
        if (res != null)
        {
            try
            {
                // Only maps of the campaign keep parts of the ground in other files.
                var ground = new HeightTree(Game.ReadAll(Am.GetRes(res))); if (ground.nodes.Any(n => n.away)) throw new Exception("Parts of the ground are kept somewhere else."); if (scene.bare) { ground.Close(); ground.Even(); } // Feature.Ground does the same when the mod is made
                float mx = cx, mz = cz; int wide = 1025; if (scene.bare) (mx, mz, wide) = Reach(home, bundles, cx, cz);
                foreach (var (n, step) in new[] { (wide, 1f), (513, 16f) })
                {
                    float x0 = (float)Math.Floor((step > 1 ? cx : mx) - (n - 1) / 2 * step), z0 = (float)Math.Floor((step > 1 ? cz : mz) - (n - 1) / 2 * step); var grid = Enumerable.Repeat(float.NaN, n * n).ToArray();
                    Paint(ground, ground.root, grid, n, x0, z0, step);
                    scene.terrain.Add(new GridInfo { size = n, step = step, x = x0, z = z0, offset = (int)output.Position });
                    var raw = new byte[grid.Length * 4]; Buffer.BlockCopy(grid, 0, raw, 0, raw.Length); output.Write(raw, 0, raw.Length);
                }
            }
            catch (Exception e) { Console.Error.WriteLine("Ground skipped: " + e); scene.terrain.Clear(); output.SetLength(0); }
        }
        File.WriteAllBytes(Path.Combine(folder, "terrain.bin"), output.ToArray());
    }

    // Coarse squares first, then finer ones on top, until the ground is as detailed as the grid.
    // The middle and size of the fine ground of bare land. It has to hold every place where players start, in all modes, and some land around them:
    // new land only goes where the fine ground is, so a mode outside it would still be played on the old hills.
    const int Around = 330, Widest = 2049; // Around: how far new land reaches, FULL + BAND in shared/landscapes.js
    (float x, float z, int size) Reach(string home, HashSet<int> bundles, float cx, float cz)
    {
        var spots = GroundFeature.Spots(new ImportContext { scene = scene, folder = folder, home = home, bundles = bundles }); if (spots.Count == 0) return (cx, cz, 1025);
        double x0 = spots.Min(s => s[0]), x1 = spots.Max(s => s[0]), z0 = spots.Min(s => s[2]), z1 = spots.Max(s => s[2]); int size = (int)Math.Ceiling(Math.Max(x1 - x0, z1 - z0) + 2 * Around); size += size % 2;
        return ((float)Math.Round((x0 + x1) / 2), (float)Math.Round((z0 + z1) / 2), Math.Max(1025, Math.Min(Widest, size + 1)));
    }

    static void Paint(HeightTree t, HeightTree.Node node, float[] grid, int n, float x0, float z0, float step)
    {
        float end = (n - 1) * step, spacing = t.Step(node); if (node.x1 <= node.x0 || node.x1 < x0 || node.x0 > x0 + end || node.z1 < z0 || node.z0 > z0 + end) return;
        if (node.data >= 0) Fill(node.x0, node.z0, node.x1, node.z1, t.side, t.edge, spacing, t.tall, (x, z) => t.Sample(node, x, z), grid, n, x0, z0, step);
        if (spacing > step * 0.75f) foreach (var child in node.children) Paint(t, child, grid, n, x0, z0, step);
    }
    static void Fill(float minX, float minZ, float maxX, float maxZ, int dim, int edge, float spacing, float tall, Func<int, int, int> sample, float[] grid, int n, float x0, float z0, float step)
    {
        int ix0 = Math.Max(0, (int)Math.Ceiling((minX - x0) / step)), ix1 = Math.Min(n - 1, (int)Math.Floor((maxX - x0) / step)), iz0 = Math.Max(0, (int)Math.Ceiling((minZ - z0) / step)), iz1 = Math.Min(n - 1, (int)Math.Floor((maxZ - z0) / step));
        float V(int x, int z) => sample(Math.Min(dim - 1, x), Math.Min(dim - 1, z)) / 65535f * tall;
        for (int iz = iz0; iz <= iz1; iz++) for (int ix = ix0; ix <= ix1; ix++)
        {
            float fx = (x0 + ix * step - minX) / spacing + edge, fz = (z0 + iz * step - minZ) / spacing + edge; int gx = (int)fx, gz = (int)fz; float tx = fx - gx, tz = fz - gz;
            float a = V(gx, gz), c = tx > 0 ? V(gx + 1, gz) : a, d = tz > 0 ? V(gx, gz + 1) : a, e = tx > 0 && tz > 0 ? V(gx + 1, gz + 1) : tx > 0 ? c : d;
            grid[iz * n + ix] = a == 0 || c == 0 || d == 0 || e == 0 ? float.NaN : (a * (1 - tx) + c * tx) * (1 - tz) + (d * (1 - tx) + e * tx) * tz; // height 0 marks a hole
        }
    }
}
