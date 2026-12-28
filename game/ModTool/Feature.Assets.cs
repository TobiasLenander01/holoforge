// Brings objects from any map of the game to this one, with their own models, pictures, sounds and collision.
// No game data goes into the mod: it lists which of the game's files have to load with this map as well.
using System;
using System.Collections.Generic;
using System.Linq;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

sealed class AssetsFeature : Feature
{
    public override string Key => "assets";
    static AssetManager Am => Game.Am;
    const int MaxPlaced = 2000, MaxKinds = 80;
    const string NoShader = "This map lacks the material it is drawn with.";
    sealed class Info { public bool possible; [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string why; public string bundle; public int layer; public List<int> layers; public object limits, refused; public bool simple; [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool leaves; }
    sealed class Placed { public string asset; public float[] m; public int? layer; }
    sealed class Edits { public List<Placed> placed = new List<Placed>(); public bool extraShaders; }

    public override void Command(string[] a)
    {
        if (a.Length == 2 && a[0] == "list") Catalogue.List(a[1]);
        else if (a.Length == 3 && a[0] == "preview") AssetPreview.Make(a[1], a[2].Split(','));
        else throw new Exception("Usage: assets list <out.json>, or assets preview <out folder> <asset,...>");
    }

    public override object Import(ImportContext c)
    {
        var scene = c.scene; var count = new int[scene.layers.Count]; foreach (var o in scene.objects) if (scene.items[o[2]].parts.Count > 0) count[o[1]]++;
        // Layers that are always there, by the bundle that brings them. The bundle needs a list of model looks.
        IGrouping<int, int> hosts = scene.layers.Select((l, i) => (l, i, e: Am.GetEbxEntry(l.file))).Where(x => x.l.on && x.e.Type == "LayerData" && x.e.Bundles.Count == 1 && c.Holds(x.e.Bundles[0]) && Looks(x.e.Bundles[0]) != null).GroupBy(x => x.e.Bundles[0], x => x.i).OrderByDescending(g => g.Sum(i => count[i])).FirstOrDefault();
        // The same part that the user's own models go to, when there is one: then missing shaders can be replaced.
        var own = scene.features.TryGetValue("models", out var models) && models != null ? JObject.FromObject(models) : null; bool simple = own != null && (bool)own["possible"];
        if (simple) { int b = Am.GetBundleId((string)own["bundle"]); if (Looks(b) != null) hosts = own["layers"].Select(l => (int)l).GroupBy(l => b).First(); else simple = false; }
        if (hosts == null) return new Info { why = "This map has no part that new objects could be added to." };
        if (!Am.EnumerateRes(Shaders.Files[0]).Any(r => r.Bundles.Any(c.level.Bundles.Contains))) return new Info { why = "This map keeps its shaders in a way the editor does not know." };
        var layers = hosts.OrderByDescending(i => scene.layers[i].placed).ThenByDescending(i => count[i]).ToList(); var have = Shaders.On(c.level, Shaders.All()).Select(Shaders.Name).OrderBy(s => s, StringComparer.Ordinal);
        return new Info { possible = true, bundle = Am.GetBundleEntry(hosts.Key).Name, layer = layers[0], layers = layers.OrderBy(i => i).ToList(), limits = new { placed = MaxPlaced, kinds = MaxKinds }, refused = new { reasons = new[] { NoShader }, shaders = have }, simple = simple, leaves = simple && Donor.Leaves(c.level, hosts.Key) != null };
    }

    static Dictionary<int, EbxAssetEntry> looks;
    static EbxAssetEntry Looks(int bundle)
    {
        if (looks == null) { looks = new Dictionary<int, EbxAssetEntry>(); foreach (var e in Am.EnumerateEbx("MeshVariationDatabase")) foreach (int b in e.Bundles) if (!looks.ContainsKey(b)) looks[b] = e; }
        return looks.TryGetValue(bundle, out var x) ? x : null;
    }
    static string Short(string name) => name.Substring(name.LastIndexOf('/') + 1);

    public override void Export(ExportContext c, JToken edits)
    {
        var e = edits.ToObject<Edits>(); if (e.placed.Count == 0) return;
        var info = c.scene.features.TryGetValue(Key, out var section) ? ((JToken)section).ToObject<Info>() : null; if (info == null || !info.possible) throw new Exception(info?.why ?? "Objects from other maps cannot be added to this map.");
        if (e.placed.Count > MaxPlaced) throw new Exception($"There are {e.placed.Count} objects from other maps on this map. The most that works is {MaxPlaced}.");
        var kinds = e.placed.GroupBy(p => p.asset ?? "", StringComparer.OrdinalIgnoreCase).ToList(); if (kinds.Count > MaxKinds) throw new Exception($"This map uses {kinds.Count} different objects from other maps. The most that works is {MaxKinds}.");
        int bundle = Am.GetBundleId(info.bundle); var level = Am.GetEbxEntry(c.scene.level); var list = bundle < 0 ? null : Looks(bundle); if (list == null) throw new Exception("The game was updated since this map was opened. Load the map from the game again.");
        var need = new Dictionary<string, (EbxAssetEntry entry, EbxAsset asset, EbxAssetEntry mesh, HashSet<(Guid, int)> shaders)>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in kinds)
        {
            string name = Short(kind.Key); var entry = Am.GetEbxEntry(kind.Key); if (entry == null || entry.Type != "ObjectBlueprint") throw new Exception($"\"{name}\" is not an object of the game.");
            var asset = Am.GetEbx(entry, true); string never = GameAssets.Never(entry, asset); if (never != null) throw new Exception($"{name} cannot be placed: {never.Substring(0, 1).ToLower() + never.Substring(1)}");
            var mesh = (EbxAssetEntry)Game.Target(((dynamic)asset.RootObject).Object.Internal.Mesh); need[kind.Key] = (entry, asset, mesh, Shaders.Of(mesh));
        }
        Game.Progress(25, "Checking shaders"); var missing = new HashSet<(Guid, int)>(need.Values.SelectMany(x => x.shaders)); missing.ExceptWith(Shaders.On(level, missing)); if (missing.Count > 0 && e.extraShaders) { ExtraShaders(c, level, missing); missing.Clear(); }
        Donor leaf = info.simple && need.Values.Any(n => n.shaders.Overlaps(missing)) ? Donor.Leaves(level, bundle) : null;
        var failed = need.Values.Where(n => n.shaders.Overlaps(missing)).Select(n => (n, why: NotSimple(info, n.mesh, leaf != null))).Where(x => x.why != null).ToList(); int others = failed.Count - 1;
        if (others >= 0) throw new Exception($"{Short(failed[0].n.entry.Name)}{(others > 0 ? $" and {others} other {(others == 1 ? "object" : "objects")}" : "")} cannot be placed here: this map does not have the shaders needed, and {failed[0].why}. Remove {(others > 0 ? "them" : "it")} to make the mod.");

        var cargo = new Cargo(GameAssets.Loaded(level, bundle)); ModelAssets assets = null, leaves = null; var pictures = new Dictionary<string, EbxAsset>(); int done = 0, simple = 0; string home = "custom/" + System.Text.RegularExpressions.Regex.Replace(c.scene.name.ToLower(), "[^a-z0-9]+", "_") + "/game/";
        foreach (var kind in kinds)
        {
            string name = Short(kind.Key); Game.Progress(28 + 38 * done++ / kinds.Count, "Getting " + name); var n = need[kind.Key]; var blueprints = new List<EbxAsset> { n.asset };
            try
            {
                if (!n.shaders.Overlaps(missing)) cargo.Add(n.entry);
                else { if (assets == null) assets = new ModelAssets(c, Donor.From(Am.GetEbxEntry(DonorOf(c))) ?? throw new Exception("the map has no simple model to start from"), bundle); if (leaves == null && leaf != null) leaves = new ModelAssets(c, leaf, bundle); blueprints = Simple(n.entry, n.mesh, home, assets, leaves, cargo, pictures); simple++; }
            }
            catch (Exception x) when (!(x is OutOfMemoryException)) { throw new Exception($"{name} cannot be placed here: {x.Message.TrimEnd('.')}."); }
            foreach (var p in kind) foreach (var asset in blueprints)
            {
                if (p.m == null || p.m.Length != 12 || p.m.Any(v => float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 100000)) throw new Exception($"The place of {name} is not valid.");
                int layer = p.layer ?? info.layer; if (!info.layers.Contains(layer)) throw new Exception($"{name} cannot be added to that part of the map.");
                ModelAssets.Place(c, c.scene.layers[layer], ModelAssets.To(asset), p.m);
            }
        }

        cargo.Load(c, bundle);

        // The bundle's list of model looks tells the game which pictures belong to a model.
        if (cargo.Looks.Count > 0)
        {
            var looks = c.Open(list.Name); dynamic root = looks.RootObject; int before = ((dynamic)Game.Load(list.Name).RootObject).Entries.Count; c.Allow(list.Name, c.IndexOf(looks, looks.RootObject) + ".Entries"); foreach (var row in cargo.Looks.Values) root.Entries.Add((dynamic)Exporter.Clone(row));
            ModelAssets.Check(c, list.Name, root.Entries.Count - before);
        }
        c.Note(e.placed.Count == 1 ? "1 object from the game's collection added" : e.placed.Count + " objects from the game's collection added"); if (simple > 0) c.Note(simple == 1 ? "1 kind with a simpler look" : simple + " kinds with a simpler look");
    }

    static string DonorOf(ExportContext c) => (string)((JToken)c.scene.features["models"])["donor"];
    static string NotSimple(Info info, EbxAssetEntry mesh, bool leaves) { if (!info.simple) return "the map has no simple model to replace them"; try { new Lookalike(mesh, leaves); return null; } catch (Exception x) when (!(x is OutOfMemoryException)) { return x.Message; } }

    // Trees need to be seen from far away, and to cast shadows there: every map with this group of distances shows its largest things with it.
    const string Far = "LodGroups/LodGroupGenericHuge";

    // The object with the ordinary shader for props, and that of a plant for cut-out leaves. One blueprint per material; the first one is a copy of the object's own, with its collision.
    static List<EbxAsset> Simple(EbxAssetEntry entry, EbxAssetEntry mesh, string home, ModelAssets assets, ModelAssets leaves, Cargo cargo, Dictionary<string, EbxAsset> pictures)
    {
        var like = new Lookalike(mesh, leaves != null); var model = like.Model(); var made = new List<EbxAsset>(); PointerRef distances = ((dynamic)Am.GetEbx(mesh, true).RootObject).LodGroup; var group = Game.Target(distances);
        if (like.Leafy && like.Height >= 10) { group = Am.GetEbxEntry(Far) ?? throw new Exception("a file it needs is missing"); distances = ModelAssets.To(Am.GetEbx(group, true)); }
        if (group != null) cargo.Add(group); string Name(EbxAssetEntry e) => home + Short(e.Name).ToLower() + "_" + TexturesFeature.FileName(e.Name);
        EbxAsset Once(string name, Func<EbxAsset> make) => pictures.TryGetValue(name, out var a) ? a : pictures[name] = make();
        // All parts of a leafy object share one box, so that they change and vanish together.
        var whole = like.Leafy ? ModelFile.Box(model.Lods.SelectMany(l => l.Values)) : null; bool solid = ((IEnumerable<object>)Am.GetEbx(entry, true).Objects).Any(o => o.GetType().Name == "RigidBodyData"); if (like.Parts && solid) throw new Exception("it has several parts"); var trunk = solid ? null : like.Trunk(model);
        for (int i = 0; i < like.Skins.Count; i++)
        {
            int k = i; if (like.Skins[i].Cut)
            {
                var s = like.Skins[i]; string flat = s.Normal == null ? home + "flat_ns" : Name(s.Normal) + "_ns"; var ca = Once(Name(s.Colour) + "_ca", () => Lookalike.Leaves(s, Name(s.Colour) + "_ca", leaves)); var ns = Once(flat, () => Lookalike.LeafBumps(s.Normal, flat, leaves));
                Finish(i, Once(Name(mesh) + "_" + i, () => leaves.Mesh(Name(mesh) + "_" + k, model, k, (ca, ns), group == null ? (PointerRef?)null : distances, whole))); continue;
            }
            var skin = like.Skins[i]; var colour = Once(Name(skin.Colour) + "_cs", () => Lookalike.Colour(skin.Colour, Name(skin.Colour) + "_cs", assets, cargo)); string bumps = skin.Normal == null ? home + "flat_nam" : Name(skin.Normal) + "_nam";
            var normal = Once(bumps, () => Lookalike.Bumps(skin.Normal, bumps, assets)); var shape = Once(Name(mesh) + "_" + i, () => assets.Mesh(Name(mesh) + "_" + k, model, k, (colour, normal), group == null ? (PointerRef?)null : distances, whole)); Finish(i, shape);
        }
        // The first solid part of a tree without collision gets the box around its trunk.
        void Finish(int i, EbxAsset shape)
        {
            bool stem = trunk != null && i == like.Skins.FindIndex(s => !s.Cut);
            made.Add(stem ? assets.Blueprint(Name(entry) + (i == 0 ? "" : "_" + i), shape, whole, trunk) : i == 0 && (solid || !like.Leafy) ? assets.Blueprint(Name(entry), entry, shape) : assets.Blueprint(Name(entry) + (i == 0 ? "" : "_" + i), shape, whole ?? ModelFile.Box(model.Lods.Select(l => l[i])), null));
        }
        cargo.AddNeeds(entry, mesh); return made;
    }

    // A test for people who know what they do: also loads the shader files of other maps. The game keeps several such files at once, but whether it accepts another map's is not proven.
    static void ExtraShaders(ExportContext c, EbxAssetEntry level, HashSet<(Guid, int)> wanted)
    {
        var from = Am.EnumerateRes(Shaders.Files[0]).Where(r => r.Bundles.Count > 0 && r.OriginalSize < 100000000).OrderBy(r => r.OriginalSize).ToList(); var left = new HashSet<(Guid, int)>(wanted); var have = from.ToDictionary(r => r, r => Shaders.In(r, wanted));
        for (int n = 0; left.Count > 0; n++)
        {
            var best = from.OrderByDescending(r => have[r].Count(left.Contains)).First(); if (n == 2 || !have[best].Overlaps(left)) throw new Exception("These objects need the shaders of too many other maps. Use fewer kinds."); left.ExceptWith(have[best]);
            string start = best.Name.Substring(0, best.Name.LastIndexOf('/') + 1); foreach (uint type in Shaders.Files) foreach (var r in Am.EnumerateRes(type).Where(r => r.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase)).ToList()) c.Bring(r, level.Bundles[0]);
        }
    }
}
