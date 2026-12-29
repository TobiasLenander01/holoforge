// Writes the user's edits as a Frosty mod, then reopens the mod and checks it before handing it over.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Frosty.Core;
using Frosty.Core.IO;
using Frosty.Core.Mod;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

sealed class EditFile
{
    public sealed class Edit { public int i; public float[] m; public bool remove; }
    // Where the map goes: a planet of its own ("new"), or the place of a map of the game ("replace"). Without it, the map replaces itself.
    public sealed class Target { public string kind, name, path, level, cover; public List<string> modes; public bool menus = true; public Dictionary<string, string> places; }
    public Target target; public string about; // about: a text for the menus
    public string title, description;
    public List<Edit> edits = new List<Edit>(), copies = new List<Edit>();
    public List<string> skip = new List<string>(), copy = new List<string>(); // for finding what the game trips over: kinds of changes to leave out, and files of the map the planet gets an unchanged copy of
    public List<string> settings = new List<string>(); // console commands that run when the map starts, see EngineSettings
    public int fade = -1; // for tests: 0 to 255 is how strongly the big colour picture lies over new land, -1 leaves it as the map has it
    public string files, folder; // folder with the files the user added; optional imported map folder for multi-donor mods
    public Dictionary<string, JToken> features = new Dictionary<string, JToken>();
}

sealed class Exporter
{
    readonly Scene scene; readonly float[] original; readonly EditFile input; readonly string output;
    readonly Dictionary<string, EbxAsset> files = new Dictionary<string, EbxAsset>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, HashSet<string>> allowed = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string, byte[]> resources = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, byte[]> metas = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<Guid, byte[]> chunks = new Dictionary<Guid, byte[]>(), addedChunks = new Dictionary<Guid, byte[]>();
    public readonly HashSet<string> addedEbx = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, byte[]> addedRes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, HashSet<int>> brought = new Dictionary<string, HashSet<int>>(); // game file -> more bundles it goes to
    public readonly List<string> notes = new List<string>();
    readonly string folder;
    static AssetManager Am => Game.Am;

    public Exporter(string folder, string edits, string output)
    {
        scene = JsonConvert.DeserializeObject<Scene>(File.ReadAllText(Path.Combine(folder, "scene.json")));
        if (scene.format != Importer.Format || scene.game != App.FileSystem.Head) throw new Exception("The game or the editor was updated since this map was opened. Load the map from the game again.");
        var raw = File.ReadAllBytes(Path.Combine(folder, "transforms.bin")); original = new float[raw.Length / 4]; Buffer.BlockCopy(raw, 0, original, 0, raw.Length);
        input = JsonConvert.DeserializeObject<EditFile>(File.ReadAllText(edits)); this.output = output; this.folder = folder;
    }

    Mat Original(int i) => new Mat(original.Skip(i * 12).Take(12).ToArray());
    public void Allow(string file, string path) { Open(file); allowed[file].Add(path); }
    public void PutRes(string name, byte[] data, byte[] meta) { resources[name] = data; if (meta != null) metas[name] = meta; }
    public void PutChunk(Guid id, byte[] data) => chunks[id] = data;
    static string Key(AssetEntry e) => e is EbxAssetEntry ? "ebx " + e.Name.ToLower() : e is ResAssetEntry ? "res " + e.Name.ToLower() : "chunk " + ((ChunkAssetEntry)e).Id;
    public void Bring(AssetEntry e, int bundle) { if (!brought.TryGetValue(Key(e), out var l)) brought[Key(e)] = l = new HashSet<int>(); l.Add(Frosty.Hash.Fnv1.HashString(Am.GetBundleEntry(bundle).Name.ToLower())); }
    public EbxAsset Open(string file)
    {
        if (!files.TryGetValue(file, out var a)) { files[file] = a = Game.Load(file); allowed[file] = new HashSet<string>(); }
        return a;
    }
    Dictionary<int, EditFile.Edit> moved;
    public float[] Placed(int i) { moved = moved ?? input.edits.ToDictionary(e => e.i); return !moved.TryGetValue(i, out var e) ? Original(i).V : e.remove ? null : e.m; }
    string Name(int i) => scene.items[scene.objects[i][2]].name;
    static bool Sound(float[] m) => m != null && m.Length == 12 && m.All(v => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) < 100000);

    // Several planets in one mod: each edit file becomes one of them (and may specify its own imported map folder).
    public static void Together(string folder, IEnumerable<string> edits, string output)
    {
        NewMaps all = null;
        foreach (string e in edits)
        {
            var raw = JsonConvert.DeserializeObject<EditFile>(File.ReadAllText(e));
            var x = new Exporter(string.IsNullOrWhiteSpace(raw.folder) ? folder : raw.folder, e, output);
            x.Run(all = all ?? new NewMaps { title = x.input.title, description = x.input.description });
        }
        if (all == null) throw new Exception("There is no planet to make.");
        all.Finish(output);
    }
    public bool Skip(string kind) => input.skip.Contains(kind); public int Fade => input.fade;

    public void Run(NewMaps into = null)
    {
        string where = input.target?.kind; if (where != null && where != "new" && where != "replace") throw new Exception("This project was made with a newer version of the editor."); bool own = scene.bare || where == "new" || (where == "replace" && !scene.level.Equals(input.target.level, StringComparison.OrdinalIgnoreCase));
        if (into != null && where != "new") throw new Exception("Only planets of their own can share a mod."); if (where == "new") scene.name = input.target.path?.Split('/').Last() ?? ""; // added files are named after the map they are for
        if (!own && input.edits.Count == 0 && input.copies.Count == 0 && input.features.Count == 0) throw new Exception("Nothing has been changed yet, so there is nothing to export.");
        foreach (var e in input.edits.Concat(input.copies)) if (e.i < 0 || e.i >= scene.objects.Count || (!e.remove && !Sound(e.m))) throw new Exception("The edit list is damaged.");
        Game.Progress(20, "Applying your changes");
        Edits(); Copies();
        var context = new ExportContext(this, scene, folder, input.files);
        foreach (var f in Feature.All) if (input.features.TryGetValue(f.Key, out var changes) && changes != null && changes.Type != JTokenType.Null) f.Export(context, changes);
        // The stored far shadows show the hills and buildings that empty land no longer has.
        if (scene.bare && !Skip("shadows") && ((input.features.TryGetValue("light", out var light) ? light as JObject : null)?["farShadows"] ?? "keep").ToString() == "keep") LightFeature.FarShadows(context, "off");
        if (scene.bare && !Skip("weather")) LightFeature.OneWeather(context);
        if (context.MeshGround && !Skip("groundshadow")) LightFeature.NoGroundShadows(context);
        EngineSettings.Add(context, input.settings);
        foreach (string n in input.copy) Open(n);
        foreach (var k in input.features.Keys) if (!Feature.All.Any(f => f.Key == k)) throw new Exception("This project uses a tool this version doesn't have: " + k);

        Game.Progress(70, "Checking the changes");
        foreach (var f in files) { f.Value.Update(); Compare(f.Key, Game.Load(f.Key), f.Value); Am.ModifyEbx(Am.GetEbxEntry(f.Key).Name, f.Value); }
        foreach (var c in resources) Packing.ModifyRes(c.Key, c.Value, metas.TryGetValue(c.Key, out var meta) ? meta : Am.GetResEntry(c.Key).ResMeta);
        foreach (var s in chunks) if (!Am.ModifyChunk(s.Key, s.Value)) throw new Exception("A game file could not be replaced.");

        Game.Progress(76, "Checking the rules of the game");
        new GameRules(scene.level, scene.bare ? NewMaps.Scenery(Am.GetEbxEntry(scene.level)) : null).Check(files.Keys, addedEbx, brought.Keys.Where(k => k.StartsWith("ebx ")).Select(k => k.Substring(4)));

        string summary = $"{input.edits.Count(e => !e.remove)} moved, {input.edits.Count(e => e.remove)} removed, {input.copies.Count} copied" + string.Concat(notes.Select(n => ", " + n));
        if (own)
        {
            var edited = new Edited { files = files, resources = resources, addedRes = addedRes, chunks = chunks, addedChunks = addedChunks, addedEbx = addedEbx, brought = brought.Keys };
            Game.Progress(100, summary + NewMaps.Publish(input, scene, edited, output, into)); return;
        }
        Game.Progress(80, "Writing the mod");
        string temp = output + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(output));
        try
        {
            new FrostyProject().WriteToMod(temp, new ModSettings { Title = input.title, Author = "Map editor", Category = "Map", Version = "1", Description = input.description ?? "", Link = "" }, false, CancellationToken.None); FieldOrder.Check();
            Game.Progress(90, "Checking the finished mod"); Verify(temp);
            if (File.Exists(output)) File.Delete(output);
            File.Move(temp, output);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Game.Progress(100, summary);
    }

    // Removed objects shrink to 1% and sink out of sight; nothing that refers to them breaks.
    static Mat Gone(Mat m, float y) { var v = (float[])m.V.Clone(); for (int k = 0; k < 9; k++) v[k] *= 0.01f; v[10] = Math.Min(v[10], y); return new Mat(v); }

    void Edits()
    {
        var statics = new Dictionary<int, Dictionary<int, EditFile.Edit>>();
        foreach (var e in input.edits)
        {
            var o = scene.objects[e.i]; var layer = scene.layers[o[1]]; var back = new Mat(layer.matrix).Inverse();
            if (o[0] == 1 && layer.locked) throw new Exception($"{Name(e.i)} cannot be edited: this part of the map uses a collision format the editor does not know.");
            if (o[5] >= 0) { if (!statics.TryGetValue(o[1], out var list)) statics[o[1]] = list = new Dictionary<int, EditFile.Edit>(); list[o[5]] = e; continue; }
            var was = Original(e.i); var to = (e.remove ? Gone(was, was.V[10] - 200) : new Mat(e.m)).Then(back);
            var asset = Open(layer.file); dynamic target = asset.Objects.ElementAt(o[3]);
            if (o[0] == 0)
            {
                dynamic t = target.BlueprintTransform; Same(Mat.From(t).Then(new Mat(layer.matrix)), was, e.i); to.WriteTo(t); target.BlueprintTransform = t;
                allowed[layer.file].Add($"{o[3]}.BlueprintTransform");
            }
            else
            {
                int n = o[4], m = 0; foreach (dynamic member in target.MemberDatas)
                {
                    int count = (int)member.InstanceCount; if (n >= count) { n -= count; m++; continue; }
                    dynamic t = member.InstanceTransforms[n]; Same(Mat.From(t).Then(new Mat(layer.matrix)), was, e.i); to.WriteTo(t); member.InstanceTransforms[n] = t;
                    allowed[layer.file].Add($"{o[3]}.MemberDatas[{m}].InstanceTransforms[{n}]"); break;
                }
            }
        }
        foreach (var g in statics)
        {
            var layer = scene.layers[g.Key]; var back = new Mat(layer.matrix).Inverse(); var entry = Importer.CollisionOf(layer.file); byte[] data = Game.ReadAll(Am.GetRes(entry));
            Havok before = new Havok(data, entry.ResMeta), after = new Havok(data, entry.ResMeta); var moves = new Dictionary<int, Mat>();
            foreach (var e in g.Value) { Same(before.Get(e.Key).Then(new Mat(layer.matrix)), Original(e.Value.i), e.Value.i); moves[e.Key] = e.Value.remove ? Gone(before.Get(e.Key), before.LowestPoint) : new Mat(e.Value.m).Then(back); }
            after.Apply(moves); after.Check(before, moves); resources[entry.Name] = after.Data;
        }
    }

    void Same(Mat a, Mat b, int i) { for (int k = 0; k < 12; k++) if (Math.Abs(a.V[k] - b.V[k]) > 0.01f) throw new Exception($"{Name(i)} is not where the editor expected it. Load the map from the game again."); }

    void Copies()
    {
        foreach (var c in input.copies)
        {
            var o = scene.objects[c.i]; var layer = scene.layers[o[1]]; if (!scene.items[o[2]].copy || (o[0] == 0 && o[4] == 1)) throw new Exception($"{Name(c.i)} cannot be copied: it takes part in online state.");
            var source = Game.Load(layer.file).Objects.ElementAt(o[3]); PointerRef blueprint; uint variation = 0; LayerInfo host = layer;
            if (o[0] == 0) blueprint = ((dynamic)source).Blueprint;
            else
            {
                int n = o[4]; dynamic member = null; foreach (dynamic m in ((dynamic)source).MemberDatas) { if (n < (int)m.InstanceCount) { member = m; break; } n -= (int)m.InstanceCount; }
                if (n < member.InstanceObjectVariation.Count) variation = (uint)member.InstanceObjectVariation[n];
                EbxAssetEntry entry = Game.Target(member.MemberType); dynamic root = Am.GetEbx(entry, true).RootObject;
                blueprint = new PointerRef(new EbxImportReference { FileGuid = entry.Guid, ClassGuid = (Guid)root.GetInstanceGuid().ExportedGuid });
                host = Host(layer, entry);
            }
            var asset = Open(host.file); var like = o[0] == 0 ? source : asset.Objects.FirstOrDefault(x => x.GetType().Name == "ObjectReferenceObjectData") ?? TypeLibrary.CreateObject("ObjectReferenceObjectData");
            dynamic made = Clone(like); Guid id = Utils.GenerateDeterministicGuid(asset.Objects, (Type)made.GetType(), asset.FileGuid); var b = id.ToByteArray();
            made.SetInstanceGuid(new AssetClassGuid(id, -1)); made.Flags = (uint)((b[3] & 1) << 24 | b[2] << 16 | b[1] << 8 | b[0]);
            made.Blueprint = blueprint; if (o[0] == 1) made.ObjectVariation = Variation(variation, asset);
            dynamic t = made.BlueprintTransform; new Mat(c.m).Then(new Mat(host.matrix).Inverse()).WriteTo(t); made.BlueprintTransform = t;
            asset.AddObject(made); asset.AddDependency(blueprint.External.FileGuid);
            ((dynamic)asset.RootObject).Objects.Add(new PointerRef((object)made)); allowed[host.file].Add("+" + (asset.Objects.Count() - 1));
        }
    }

    LayerInfo Host(LayerInfo layer, EbxAssetEntry blueprint)
    {
        return Importer.Host(scene, layer, blueprint) ?? throw new Exception($"{blueprint.Name.Substring(blueprint.Name.LastIndexOf('/') + 1)} cannot be copied: no suitable layer was found in that part of the map.");
    }

    PointerRef Variation(uint hash, EbxAsset asset)
    {
        if (hash == 0) return new PointerRef();
        foreach (var e in Am.EnumerateEbx("ObjectVariation")) if ((uint)Frosty.Hash.Fnv1.HashString(e.Name.ToLower()) == hash)
        { dynamic root = Am.GetEbx(e, true).RootObject; asset.AddDependency(e.Guid); return new PointerRef(new EbxImportReference { FileGuid = e.Guid, ClassGuid = (Guid)root.GetInstanceGuid().ExportedGuid }); }
        return new PointerRef();
    }

    static bool Simple(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Guid) || t == typeof(PointerRef) || t == typeof(CString) || t == typeof(ResourceRef);
    static IEnumerable<System.Reflection.PropertyInfo> Fields(Type t) => t.GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.Name.StartsWith("__"));
    public static object Clone(object o)
    {
        if (o == null || Simple(o.GetType())) return o;
        object made = Activator.CreateInstance(o.GetType());
        if (o is IList list) { foreach (var x in list) ((IList)made).Add(Clone(x)); return made; }
        foreach (var p in Fields(o.GetType())) if (p.CanWrite) p.SetValue(made, Clone(p.GetValue(o)));
        return made;
    }

    // Everything outside the allowed list must be exactly as the game has it.
    void Compare(string file, EbxAsset game, EbxAsset ours)
    {
        List<object> a = game.Objects.ToList(), b = ours.Objects.ToList(); var ok = allowed[file]; int added = ok.Count(x => x[0] == '+');
        if (b.Count != a.Count + added) throw new Exception("A map file has the wrong number of objects.");
        var ia = new Dictionary<object, int>(new ByReference()); var ib = new Dictionary<object, int>(new ByReference()); for (int i = 0; i < a.Count; i++) ia[a[i]] = i; for (int i = 0; i < b.Count; i++) ib[b[i]] = i;
        object root = game.RootObject;
        void Walk(object x, object y, string path)
        {
            if (ok.Contains(path)) return;
            if (x == null || y == null) { if (x != y) throw new Exception("Unexpected change in " + file + " at " + path); return; }
            var t = x.GetType();
            if (x is PointerRef p) { var q = (PointerRef)y; bool same = p.Type == q.Type && (p.Type == PointerRefType.Null || (p.Type == PointerRefType.External ? p.External == q.External : ia[p.Internal] == ib[q.Internal])); if (!same) throw new Exception("Unexpected change in " + file + " at " + path); return; }
            if (Simple(t)) { if (!x.Equals(y) && x.ToString() != y.ToString()) throw new Exception("Unexpected change in " + file + " at " + path); return; }
            if (x is IList l) { var m = (IList)y; int extra = added > 0 && path == ia[root] + ".Objects" ? added : 0; if (m.Count != l.Count + extra) throw new Exception("Unexpected change in " + file + " at " + path); for (int i = 0; i < l.Count; i++) Walk(l[i], m[i], path + "[" + i + "]"); return; }
            foreach (var f in Fields(t)) Walk(f.GetValue(x), f.GetValue(y), path + "." + f.Name);
        }
        for (int i = 0; i < a.Count; i++) Walk(a[i], b[i], i.ToString());
    }
    sealed class ByReference : IEqualityComparer<object> { bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b); public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }

    void Verify(string file)
    {
        using (var reader = new FrostyModReader(new FileStream(file, FileMode.Open, FileAccess.Read)))
        {
            reader.ReadModDetails(); var want = new Dictionary<string, Func<byte[]>>();
            foreach (var f in files) want["ebx " + f.Key.ToLower()] = () => Game.Bytes(f.Value);
            foreach (var n in addedEbx) want["ebx " + n.ToLower()] = () => Game.Bytes(Am.GetEbx(Am.GetEbxEntry(n)));
            foreach (var x in resources.Concat(addedRes)) want["res " + x.Key.ToLower()] = () => x.Value;
            foreach (var x in chunks.Concat(addedChunks)) want["chunk " + x.Key] = () => x.Value;
            var left = new HashSet<string>(want.Keys.Concat(brought.Keys));
            foreach (var r in reader.ReadResources())
            {
                if (r.Type == ModResourceType.Embedded) continue;
                string key = r.Type.ToString().ToLower() + " " + r.Name.ToLower(); if (!left.Remove(key)) throw new Exception("The mod holds something unexpected: " + key);
                if (brought.TryGetValue(key, out var bundles) && (!bundles.SetEquals(r.AddedBundles) || (!want.ContainsKey(key) && r.IsModified))) throw new Exception("A game file would not load with this map: " + key);
                if (!want.ContainsKey(key)) continue;
                byte[] raw; using (var cas = new CasReader(new MemoryStream(reader.GetResourceData(r)))) raw = cas.Read();
                if (r.Type == ModResourceType.Ebx) { EbxAsset back; using (var e = EbxReader.CreateReader(new MemoryStream(raw), App.FileSystem)) back = e.ReadAsset<EbxAsset>(); raw = Game.Bytes(back); }
                if (!Packing.Same(raw, want[key]())) throw new Exception("The mod does not match your changes: " + key);
            }
            if (left.Count > 0) throw new Exception("The mod is missing " + left.First());
        }
    }
}
