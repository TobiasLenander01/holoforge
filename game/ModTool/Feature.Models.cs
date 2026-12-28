// Brings the user's own models into the map: new meshes, pictures, solid boxes, and objects that use them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

sealed class ModelsFeature : Feature
{
    public override string Key => "models";
    static AssetManager Am => Game.Am;
    const int MaxModels = 40, MaxPlaced = 500;
    const string Far = "LodGroups/LodGroupGenericGargantuan"; // the game's distances for its largest scenery: full detail up to 1 km, visible up to 15 km
    sealed class Info { public bool possible; public string why, donor, bundle; public int layer; public List<int> layers; public object limits; }

    public override object Import(ImportContext c)
    {
        var scene = c.scene; var count = new int[scene.layers.Count]; foreach (var o in scene.objects) if (scene.items[o[2]].parts.Count > 0) count[o[1]]++;
        // Layers that are always there, by the bundle that brings them.
        var hosts = new Dictionary<int, List<int>>();
        for (int i = 0; i < scene.layers.Count; i++) { var l = scene.layers[i]; var e = Am.GetEbxEntry(l.file); if (!l.on || e.Type != "LayerData" || e.Bundles.Count != 1 || !c.Holds(e.Bundles[0])) continue; if (!hosts.TryGetValue(e.Bundles[0], out var list)) hosts[e.Bundles[0]] = list = new List<int>(); list.Add(i); }
        var shader = Am.GetEbxEntry(Donor.Shader); if (hosts.Count == 0 || shader == null) return new Info { why = "This map has no part that new objects could be added to." };
        // On bare land the only example is in the scenery that was left out. The land keeps the shaders for it.
        int scenery = scene.bare ? Am.GetBundleId("win32/" + c.level.Name.Substring(0, c.level.Name.LastIndexOf('/') + 1) + NewMaps.Scenery(c.level)) : -1;
        foreach (var h in hosts.OrderByDescending(h => h.Value.Sum(i => count[i])).Take(6))
        {
            var found = new HashSet<EbxAssetEntry>();
            foreach (var db in Am.EnumerateEbx("MeshVariationDatabase").Where(x => x.Bundles.Contains(scene.bare ? scenery : h.Key))) foreach (dynamic e in ((dynamic)Am.GetEbx(db, true).RootObject).Entries)
            {
                if (e.Materials.Count != 1 || (uint)e.VariationAssetNameHash != 0 || (Guid)e.Materials[0].SurfaceShaderGuid != shader.Guid || !Pictures(e.Materials[0])) continue;
                EbxAssetEntry mesh = Game.Target(e.Mesh); if (mesh != null && mesh.Type == "RigidMeshAsset" && mesh.Bundles.Contains(scene.bare ? scenery : h.Key)) found.Add(mesh);
            }
            var donors = found.OrderBy(m => m.Name, StringComparer.Ordinal).Take(60).Select(Donor.From).Where(d => d != null).ToList(); if (scene.bare) donors.RemoveAll(d => { var need = Shaders.Of(d.Asset); return Shaders.On(c.level, need).Count != need.Count; }); if (donors.Count == 0) continue;
            var best = donors.OrderBy(d => Math.Abs(d.Set.Lods.Count - 4)).ThenBy(d => d.Asset.Name, StringComparer.Ordinal).First();
            var layers = h.Value.OrderByDescending(i => scene.layers[i].placed).ThenByDescending(i => count[i]).ToList();
            return new Info { possible = true, donor = best.Asset.Name, bundle = Am.GetBundleEntry(h.Key).Name, layer = layers[0], layers = layers.OrderBy(i => i).ToList(), limits = new { models = MaxModels, placed = MaxPlaced } };
        }
        return new Info { why = "This map has no simple model that new ones could be based on." };
    }

    static bool Pictures(dynamic look) { int n = 0; foreach (dynamic p in look.TextureParameters) if ((string)p.ParameterName == "_BaseColor" || (string)p.ParameterName == "_Normal") n++; return n == 2; }

    sealed class Model { public string id, file, name, collision; public bool backdrop; public Dictionary<string, string> pictures = new Dictionary<string, string>(); }
    sealed class Placed { public string model; public float[] m; public int? layer; }
    sealed class Edits { public List<Model> models = new List<Model>(); public List<Placed> placed = new List<Placed>(); }

    public override void Export(ExportContext c, JToken edits)
    {
        var e = edits.ToObject<Edits>(); if (e.placed.Count == 0) return;
        var info = c.scene.features.TryGetValue(Key, out var section) ? ((JToken)section).ToObject<Info>() : null; if (info == null || !info.possible) throw new Exception(info?.why ?? "Your own models cannot be added to this map.");
        if (e.placed.Count > MaxPlaced) throw new Exception($"There are {e.placed.Count} of your own objects on this map. The most that works is {MaxPlaced}.");
        var used = e.models.Where(m => e.placed.Any(p => p.model == m.id)).ToList(); if (used.Count > MaxModels) throw new Exception($"This map uses {used.Count} of your own models. The most that works is {MaxModels}.");
        if (used.Select(m => m.id).Distinct().Count() != used.Count || e.placed.Any(p => used.All(m => m.id != p.model))) throw new Exception("The list of your own models is damaged.");
        int bundle = Am.GetBundleId(info.bundle); var donor = Donor.From(Am.GetEbxEntry(info.donor)); if (bundle < 0 || donor == null) throw new Exception("The game was updated since this map was opened. Load the map from the game again.");
        var assets = new ModelAssets(c, donor, bundle); string home = "custom/" + Regex.Replace(c.scene.name.ToLower(), "[^a-z0-9]+", "_") + "/"; int done = 0;
        PointerRef? far = null; if (used.Any(m => m.backdrop)) { var group = Am.GetEbxEntry(Far) ?? throw new Exception("The game's settings for far scenery are missing."); var cargo = new Cargo(GameAssets.Loaded(Am.GetEbxEntry(c.scene.level), bundle)); cargo.Add(group); cargo.Load(c, bundle); far = ModelAssets.To(Am.GetEbx(group, true)); }
        foreach (var m in used)
        {
            string name = m.name ?? m.file; Game.Progress(25 + 40 * done++ / used.Count, "Preparing " + name); string file = c.UserFile(m.file); var model = new ModelFile(file); var pics = new Dictionary<string, Pic>();
            Pic Picture(string n) { if (!m.pictures.TryGetValue(n, out string user)) user = n; if (!pics.TryGetValue(user, out var p)) pics[user] = p = Pic.Load(c.UserFile(user)); return p; }
            string plain = Regex.Replace(name.ToLower(), "[^a-z0-9]+", "_").Trim('_'); if (plain.Length > 32) plain = plain.Substring(0, 32); string path = $"{home}{(plain == "" ? "model" : plain)}_{ModelAssets.Text(System.Text.Encoding.UTF8.GetBytes(m.id + ModelAssets.Text(File.ReadAllBytes(file)))).Substring(0, 8)}";
            string solid = m.collision ?? "none"; if (solid != "none" && solid != "box" && solid != "boxes") throw new Exception($"{name} has an unknown kind of collision.");
            var whole = ModelFile.Box(model.Lods[0].Values);
            for (int i = 0; i < model.Materials.Count; i++)
            {
                string part = model.Materials.Count == 1 ? path : path + "_" + (i + 1); var mesh = assets.Mesh(part, model, i, Picture, m.backdrop ? far : null); var box = ModelFile.Box(new[] { model.Lods[0][i] });
                var blueprint = assets.Blueprint(part, mesh, ModelFile.Box(model.Lods.Select(l => l[i])), solid == "boxes" ? box : solid == "box" && i == 0 ? whole : null);
                foreach (var p in e.placed.Where(p => p.model == m.id))
                {
                    if (p.m == null || p.m.Length != 12 || p.m.Any(v => float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 100000)) throw new Exception($"The place of {name} is not valid.");
                    int layer = p.layer ?? info.layer; if (!info.layers.Contains(layer)) throw new Exception($"{name} cannot be added to that part of the map."); assets.Place(c.scene.layers[layer], blueprint, p.m);
                }
            }
        }
        assets.Check(); c.Note(e.placed.Count == 1 ? "1 object of your own added" : e.placed.Count + " objects of your own added");
    }
}
