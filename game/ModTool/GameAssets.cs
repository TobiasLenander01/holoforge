// Objects of the whole game: which ones can stand on any map, which compiled shaders they need, and which files belong to them.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using MeshSetPlugin.Resources;

// A model's settings file names its compiled shaders. The shaders themselves are in the "RvmDatabase" files: one for each map and for each bundle that is always loaded.
// In the untouched game every model finds all its shaders in its own map's file or in an always loaded one, so this tells whether a model can be drawn.
static class Shaders
{
    // For DirectX 11 and 12, and what these add on NVIDIA cards. All four belong together.
    public static readonly uint[] Files = { 0x8DA16895, 0xF7CC814D, 0x6B4B6E85, 0x50E8E7EE };
    static AssetManager Am => Game.Am;

    public static string BlocksOf(EbxAssetEntry mesh) => mesh.Name.ToLower() + "_mesh/blocks";
    public static HashSet<(Guid, int)> Of(EbxAssetEntry mesh) => Of(Am.GetResEntry(BlocksOf(mesh)) ?? throw new Exception("its settings are missing"));
    public static HashSet<(Guid, int)> Of(ResAssetEntry blocks)
    {
        var d = new Depot(Game.ReadAll(Am.GetRes(blocks)), blocks.ResMeta); var l = new HashSet<(Guid, int)>();
        foreach (var b in d.Blocks.Where(b => b.kind == Depot.Kind.Variation)) { int from = BitConverter.ToInt32(d.Data, b.at + 8), n = BitConverter.ToInt32(d.Data, b.at + 16); for (int i = 0; i < n; i++) l.Add((d.GuidAt(from + i * 20), BitConverter.ToInt32(d.Data, from + i * 20 + 16))); }
        return l;
    }

    // Short name of a shader for the page.
    public static string Name((Guid id, int n) s) { var b = s.id.ToByteArray(); uint h = 2166136261; foreach (byte x in b.Concat(BitConverter.GetBytes(s.n))) h = (h ^ x) * 16777619; return h.ToString("x8"); }

    // Every shader any model of the game asks for.
    public static HashSet<(Guid, int)> All()
    {
        var all = new ConcurrentDictionary<(Guid, int), bool>();
        Parallel.ForEach(Am.EnumerateRes((uint)ResourceType.ShaderBlockDepot).Where(r => r.Name.EndsWith("_mesh/blocks")).ToList(), r => { try { foreach (var s in Of(r)) all[s] = true; } catch (Exception) { } });
        return new HashSet<(Guid, int)>(all.Keys);
    }

    // Which of the wanted shaders a file holds. Its table has the number, twelve empty bytes, then the id.
    public static HashSet<(Guid, int)> In(ResAssetEntry file, HashSet<(Guid, int)> wanted)
    {
        var data = Game.ReadAll(Am.GetRes(file)); uint At(int p) => BitConverter.ToUInt32(data, p); var have = new HashSet<(Guid, int)>(); var first = new BitArray(1 << 24); var id = new byte[16];
        foreach (var w in wanted) first[(int)(BitConverter.ToUInt32(w.Item1.ToByteArray(), 0) & 0xffffff)] = true;
        for (int i = 16; i + 16 <= data.Length; i += 4)
        {
            if (!first[(int)(At(i) & 0xffffff)] || At(i - 4) != 0 || At(i - 8) != 0 || At(i - 12) != 0) continue;
            Buffer.BlockCopy(data, i, id, 0, 16); var key = (new Guid(id), (int)At(i - 16)); if (wanted.Contains(key)) have.Add(key);
        }
        return have;
    }

    // What a map can draw: its own shaders and those that are always loaded. The files for DirectX 11 and 12 hold the same ones.
    public static HashSet<(Guid, int)> On(EbxAssetEntry level, HashSet<(Guid, int)> wanted)
    {
        var bundles = GameAssets.Loaded(level); var have = new HashSet<(Guid, int)>(); foreach (var r in Am.EnumerateRes(Files[0]).Where(r => r.Bundles.Any(bundles.Contains))) have.UnionWith(In(r, wanted)); return have;
    }
}

static class GameAssets
{
    static AssetManager Am => Game.Am;
    static string Bundle(int id) => Am.GetBundleEntry(id).Name;

    // Bundles that are loaded on every multiplayer map. The game never repeats their files in a map's own bundles.
    static HashSet<int> always;
    public static HashSet<int> Always => always ?? (always = new HashSet<int>(Am.EnumerateBundles(BundleType.SharedBundle).Where(b => { string n = b.Name.ToLower(); return n.Contains("/sharedbundles/common/") || n.Contains("/sharedbundles/frontend+mp/") || n.EndsWith("/wrgameconfiguration") || n.EndsWith("/default_settings"); }).Select(b => Am.GetBundleId(b))));
    public static HashSet<int> Loaded(EbxAssetEntry level, params int[] more) => new HashSet<int>(Always.Concat(level.Bundles).Concat(more));

    // Models that are ordinary scenery.
    public static bool IsModel(EbxAssetEntry e) => e.Type == "RigidMeshAsset" || e.Type == "CompositeMeshAsset";

    static readonly HashSet<string> plain = new HashSet<string> { "ObjectBlueprint", "StaticModelEntityData", "HealthStateData", "PartComponentData", "RigidBodyData", "DefaultPhysicsCallbackHandlerData", "StaticModelPhysicsComponentData", "StaticModelHealthComponentData", "SoundEffectEntityData" };
    static readonly HashSet<string> known = new HashSet<string> { "SchematicsAsset", "RigidMeshAsset", "CompositeMeshAsset", "HavokAsset", "MeshLodGroup", "ShaderGraph", "SurfaceShaderPreset", "ExternalShaderBooleanDescription", "ExternalShaderSwitchDescription", "TextureAsset", "TextureArrayAsset", "AtlasTextureAsset", "VertexShaderFragmentAsset", "SoundPatchConfigurationAsset", "SoundPatchAsset", "SoundWaveAsset" };

    // Why an object can't stand anywhere but at its original places, or null.
    public static string Never(EbxAssetEntry entry, EbxAsset asset)
    {
        dynamic root = asset.RootObject; if (root.Object.Type != PointerRefType.Internal || ((object)root.Object.Internal).GetType().Name != "StaticModelEntityData") return "It is not plain scenery.";
        dynamic body = root.Object.Internal, net = body.NetworkInfo; bool online = (uint)net.NetworkIdCount > 0 || (uint)net.ChildNetworkIdCount > 0; foreach (dynamic r in net.PartNetworkIdRanges) online |= (uint)r.First != uint.MaxValue;
        foreach (dynamic o in asset.Objects) if (o.GetType().Name == "PartComponentData") online |= (bool)o.IsNetworkable;
        if (online) return "It takes part in the online game.";
        if (Game.Target(body.Mesh) == null) return "It has no model.";
        if (asset.Objects.Any(o => !plain.Contains(o.GetType().Name)) || root.Objects.Count > 0 || root.PropertyConnections.Count > 0 || root.EventConnections.Count > 0 || root.LinkConnections.Count > 0) return "It has moving parts or effects.";
        return Needs(entry).Any(e => e != entry && !known.Contains(e.Type)) ? "It breaks into pieces or has effects." : null;
    }

    // A logic file names its class only in words, so no reference leads there. The game always loads the two together, and crashes without the class.
    public static EbxAssetEntry ClassOf(EbxAssetEntry schematics) => Am.GetEbxEntry(((dynamic)Am.GetEbx(schematics, true).RootObject).InstanceType.Name.ToString()) ?? throw new Exception("a file it needs is missing");

    // The file and everything it refers to, except what is loaded on every map.
    static List<EbxAssetEntry> Needs(EbxAssetEntry entry)
    {
        var seen = new HashSet<EbxAssetEntry>(); var next = new Stack<EbxAssetEntry>(); next.Push(entry);
        while (next.Count > 0) { var e = next.Pop(); if (seen.Count > 500 || e.Bundles.Any(Always.Contains) || !seen.Add(e) || (e != entry && !known.Contains(e.Type))) continue; foreach (var id in e.EnumerateDependencies()) { var d = Am.GetEbxEntry(id); if (d != null) next.Push(d); } }
        return seen.ToList();
    }

    // Inner id of every texture of the game, as model settings use it.
    static ConcurrentDictionary<Guid, EbxAssetEntry> textures;
    public static ConcurrentDictionary<Guid, EbxAssetEntry> Textures
    {
        get
        {
            if (textures != null) return textures; var all = new ConcurrentDictionary<Guid, EbxAssetEntry>();
            Parallel.ForEach(Am.EnumerateEbx().Where(e => e.Type.EndsWith("TextureAsset") || e.Type == "TextureArrayAsset").ToList(), e => { try { all[(Guid)((dynamic)Am.GetEbx(e, true).RootObject).GetInstanceGuid().ExportedGuid] = e; } catch (Exception) { } });
            return textures = all;
        }
    }
}

// All files a map still lacks for some objects: found by following every reference, and leaving out what the map already has.
sealed class Cargo
{
    readonly HashSet<int> loaded; static AssetManager Am => Game.Am;
    public readonly HashSet<EbxAssetEntry> Ebx = new HashSet<EbxAssetEntry>(); public readonly HashSet<ResAssetEntry> Res = new HashSet<ResAssetEntry>(); public readonly HashSet<ChunkAssetEntry> Chunks = new HashSet<ChunkAssetEntry>();
    public readonly List<(AssetEntry from, AssetEntry to)> Links = new List<(AssetEntry, AssetEntry)>();
    public readonly Dictionary<EbxAssetEntry, object> Looks = new Dictionary<EbxAssetEntry, object>();       // model -> its row in the lists of model looks
    public Cargo(HashSet<int> loaded) { this.loaded = loaded; }
    bool Here(AssetEntry e) => e.Bundles.Concat(e.AddedBundles).Any(loaded.Contains);

    public void Add(EbxAssetEntry e)
    {
        if (Here(e) || !Ebx.Add(e)) return;
        foreach (var id in e.EnumerateDependencies()) Add(Am.GetEbxEntry(id) ?? throw new Exception("a file it needs is missing"));
        foreach (var o in Am.GetEbx(e, true).Objects) Walk(e, o);
        if (e.Type == "SchematicsAsset") Add(GameAssets.ClassOf(e));
        if (e.Type == "ShaderGraph") { var r = Am.GetResEntry(e.Name.ToLower() + "_graph/blocks"); if (r != null) Add(e, r); }
        if (e.Type == "SoundWaveAsset") foreach (dynamic c in ((dynamic)Am.GetEbx(e, true).RootObject).Chunks) AddChunk(e, (Guid)c.ChunkId);
        if (!GameAssets.IsModel(e)) return;
        var blocks = Am.GetResEntry(Shaders.BlocksOf(e)) ?? throw new Exception("its settings are missing"); Add(e, blocks);
        Looks[e] = Look(e); Walk(null, Looks[e]);
    }

    // The game has a list per bundle that tells which materials and pictures belong to a model.
    static readonly Dictionary<string, object> lists = new Dictionary<string, object>();
    static object Look(EbxAssetEntry mesh)
    {
        foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Any(mesh.Bundles.Contains) && x.EnumerateDependencies().Contains(mesh.Guid)).OrderBy(x => x.OriginalSize))
        {
            if (!lists.TryGetValue(db.Name, out var list)) lists[db.Name] = list = Am.GetEbx(db, true).RootObject;
            foreach (dynamic row in ((dynamic)list).Entries) if ((uint)row.VariationAssetNameHash == 0 && Game.Target(row.Mesh) == mesh) return row;
        }
        throw new Exception("its materials are not registered");
    }

    // Everything a changed copy of a file needs, except one of its parts.
    public void AddNeeds(EbxAssetEntry e, EbxAssetEntry except) { foreach (var id in e.EnumerateDependencies()) { var d = Am.GetEbxEntry(id) ?? throw new Exception("a file it needs is missing"); if (d != except) Add(d); } }

    // Data files are named by number or id somewhere inside the objects; pointers in a look lead to pictures and materials.
    void Walk(EbxAssetEntry owner, object o)
    {
        if (o == null || o is string || o is CString || o.GetType().IsPrimitive || o.GetType().IsEnum || o is Guid) return;
        if (o is ResourceRef r) { ulong id = r; if (id != 0 && owner != null) Add(owner, Am.GetResEntry(id) ?? throw new Exception("a file it needs is missing")); return; }
        if (o is PointerRef p) { if (owner == null && p.Type == PointerRefType.External) Add(Am.GetEbxEntry(p.External.FileGuid) ?? throw new Exception("a file it needs is missing")); return; }
        if (o is IEnumerable list) { foreach (var x in list) Walk(owner, x); return; }
        foreach (var f in o.GetType().GetProperties()) if (f.CanRead && f.GetIndexParameters().Length == 0 && !f.Name.StartsWith("__") && !f.PropertyType.IsPrimitive) Walk(owner, f.GetValue(o));
    }

    void Add(AssetEntry owner, ResAssetEntry r)
    {
        if (Here(r) || !Res.Add(r)) return; Links.Add((owner, r));
        switch ((ResourceType)r.ResType)
        {
            // The settings of a model and the standard settings of a shader both name pictures; the game crashes if one of them isn't there.
            case ResourceType.ShaderBlockDepot: foreach (var id in new Depot(Game.ReadAll(Am.GetRes(r)), r.ResMeta).Pictures) Add(GameAssets.Textures.TryGetValue(id, out var file) ? file : throw new Exception("one of its pictures is missing")); break;
            case ResourceType.MeshSet: foreach (var lod in Am.GetResAs<MeshSet>(r).Lods) if (lod.ChunkId != Guid.Empty) AddChunk(r, lod.ChunkId); break;
            case ResourceType.Texture: var b = new byte[16]; Buffer.BlockCopy(Game.ReadAll(Am.GetRes(r)), 32, b, 0, 16); AddChunk(r, new Guid(b)); break;
            case ResourceType.HavokPhysicsData: case ResourceType.OccluderMesh: break;
            default: throw new Exception("it has a kind of file the editor doesn't know");
        }
    }

    void AddChunk(AssetEntry owner, Guid id)
    {
        var c = Am.GetChunkEntry(id) ?? throw new Exception("a file it needs is missing");
        if (c.Bundles.Count == 0) { if (Frosty.Core.App.FileSystem.GetManifestChunk(id) == null) throw new Exception("a file it needs can't be loaded there"); return; } // streamed from anywhere, belongs to no bundle
        if (Here(c) || !Chunks.Add(c)) return; Links.Add((owner, c));
    }

    // From now on all these files load with that part of the map too.
    public void Load(ExportContext c, int bundle)
    {
        foreach (var x in Links)
        {
            x.from.LinkAsset(x.to); // a data chunk is registered under the name of the file it belongs to
            if (x.to is ChunkAssetEntry chunk && x.from is ResAssetEntry res && res.ResType == (uint)ResourceType.Texture)
            {
                chunk.FirstMip = Game.ReadAll(Am.GetRes(res))[31];
                if (chunk.H32 == 0) chunk.H32 = Frosty.Hash.Fnv1.HashString(res.Name.ToLower());
            }
        }
        foreach (var x in Ebx) c.Bring(x, bundle); foreach (var x in Res) c.Bring(x, bundle); foreach (var x in Chunks) c.Bring(x, bundle);
    }
}
