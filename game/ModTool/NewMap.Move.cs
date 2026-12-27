// Gives a new map its own copy of every file that was changed, so the level of the game it started as stays as it is.
// A copy has another id, so every file that refers to it needs a copy as well, up to the level itself. All other files are shared with the original level.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Frosty.Core;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;

// What the exporter changed on the level of the game, before it goes to the new map.
sealed class Edited
{
    public Dictionary<string, EbxAsset> files = new Dictionary<string, EbxAsset>(); public Dictionary<string, byte[]> resources = new Dictionary<string, byte[]>(), addedRes = new Dictionary<string, byte[]>();
    public Dictionary<Guid, byte[]> chunks = new Dictionary<Guid, byte[]>(), addedChunks = new Dictionary<Guid, byte[]>(); public ICollection<string> addedEbx = new List<string>(), brought = new List<string>();
}

sealed partial class NewMaps
{
    const string Poses = "animations/antanimations/";

    // A bundle of the original level that the new map has its own version of. Carried: files that only the new version gets.
    sealed class Part { public BundleEntry Home, Bundle; public int HomeId, Id; public string Name; public HashSet<AssetEntry> Carried = new HashSet<AssetEntry>(); }

    // What in the copies has to point somewhere else.
    sealed class Moves
    {
        public readonly Dictionary<Guid, Guid> files = new Dictionary<Guid, Guid>(), chunks = new Dictionary<Guid, Guid>(); public readonly Dictionary<(Guid, Guid), Guid> roots = new Dictionary<(Guid, Guid), Guid>();
        public readonly Dictionary<ulong, ulong> data = new Dictionary<ulong, ulong>(); public readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // found: the names as the file spelled them
        public Moves Back()
        {
            var b = new Moves(); foreach (var x in files) b.files[x.Value] = x.Key; foreach (var x in chunks) b.chunks[x.Value] = x.Key; foreach (var x in data) b.data[x.Value] = x.Key; foreach (var x in names) b.names[x.Value] = x.Key;
            foreach (var x in roots) b.roots[(files[x.Key.Item1], x.Value)] = x.Key.Item2; return b;
        }
        public object Value(object v)
        {
            if (v is PointerRef p) { if (p.Type != PointerRefType.External || !files.TryGetValue(p.External.FileGuid, out var f)) return v; return new PointerRef(new EbxImportReference { FileGuid = f, ClassGuid = roots.TryGetValue((p.External.FileGuid, p.External.ClassGuid), out var r) ? r : p.External.ClassGuid }); }
            if (v is ResourceRef d) return data.TryGetValue((ulong)d, out ulong n) ? new ResourceRef(n) : v;
            if (v is Guid g) return chunks.TryGetValue(g, out var c) ? c : v;
            if (!(v is CString || v is string)) return v; string old = v.ToString(); if (!names.TryGetValue(old, out var t)) return v; found[t] = old; return v is CString ? new CString(t) : (object)t;
        }
        public void Apply(EbxAsset asset) { foreach (var o in asset.Objects) Visit(o, Value); asset.Update(); }
    }

    static bool Leaf(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Guid) || t == typeof(PointerRef) || t == typeof(CString) || t == typeof(ResourceRef);
    static readonly Dictionary<Type, System.Reflection.PropertyInfo[]> fields = new Dictionary<Type, System.Reflection.PropertyInfo[]>(); static readonly HashSet<Type> plain = new HashSet<Type>();
    static System.Reflection.PropertyInfo[] Fields(Type t) { if (!fields.TryGetValue(t, out var f)) fields[t] = f = t.GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !p.Name.StartsWith("__") && !p.PropertyType.IsPrimitive && !p.PropertyType.IsEnum).ToArray(); return f; }

    // Goes through every value of an object. Values that come back different are replaced.
    static void Visit(object o, Func<object, object> change)
    {
        if (o == null) return;
        if (o is IList list) { var item = o.GetType().GetGenericArguments()[0]; if (item.IsPrimitive || item.IsEnum) return; for (int i = 0; i < list.Count; i++) if (Leaf(item)) { var was = list[i]; var now = change(was); if (!ReferenceEquals(was, now)) list[i] = now; } else Visit(list[i], change); return; }
        foreach (var f in Fields(o.GetType())) { var was = f.GetValue(o); if (was == null) continue; if (Leaf(f.PropertyType)) { var now = change(was); if (!ReferenceEquals(was, now)) f.SetValue(o, now); } else Visit(was, change); }
    }

    static EbxAsset Read(byte[] data) { using (var r = EbxReader.CreateReader(new MemoryStream(data), App.FileSystem)) return r.ReadAsset<EbxAsset>(); }
    static EbxAsset Now(EbxAssetEntry e) => e.IsModified && e.ModifiedEntry != null ? Read(Game.Bytes(Am.GetEbx(e))) : Am.GetEbx(e, true); // a copy of its own, with the changes
    static Guid RootOf(EbxAsset a) => (Guid)((dynamic)a.RootObject).GetInstanceGuid().ExportedGuid;

    // These are also named by things that can't be followed, such as compiled shaders. They stay shared with the original level.
    static bool Shared(EbxAssetEntry e) => e.Type.Contains("Texture") || e.Type.Contains("Mesh") && e.Type != "MeshVariationDatabase" || e.Type.Contains("Wave") || e.Type.Contains("Movie");
    static bool Shared(ResAssetEntry e) => (ResourceType)e.ResType == ResourceType.Texture || (ResourceType)e.ResType == ResourceType.MeshSet || (ResourceType)e.ResType == ResourceType.ShaderBlockDepot;

    // Files the game finds by the name of the bundle alone.
    static IEnumerable<AssetEntry> Bound(string name) => new AssetEntry[] { Am.GetEbxEntry(name), Am.GetEbxEntry(name + "_networkregistry_win32"), Am.GetEbxEntry(name + "/meshvariationdb_win32"), Am.GetEbxEntry(Poses + name + "_win32_antstate"), Am.GetResEntry(Poses + name + "_win32_antstate") }.Where(e => e != null);

    // The part of a level with its scenery, if the land can be used without it: it loads with the level and nothing else in the level uses it.
    public static string Scenery(EbxAssetEntry level)
    {
        var asset = Am.GetEbx(level, true); dynamic root = asset.RootObject; string home = level.Name.Substring(0, level.Name.LastIndexOf('/') + 1);
        foreach (string part in new[] { "World_Content", "Content" })
        {
            var o = asset.Objects.FirstOrDefault(x => x.GetType().Name == "SubWorldReferenceObjectData" && ((string)((dynamic)x).BundleName).Equals(home + part, StringComparison.OrdinalIgnoreCase)); if (o == null || !(bool)((dynamic)o).AutoLoad) continue; bool used = false;
            foreach (var links in new[] { root.EventConnections, root.PropertyConnections, root.LinkConnections }) foreach (dynamic l in links) used |= Points(l.Source, o) || Points(l.Target, o);
            if (!used && ((List<PointerRef>)root.Objects).Count(p => Points(p, o)) == 1) return part;
        }
        return null;
    }

    // Which game modes a part of a level is for. Parts that aren't here are for all of them.
    static readonly (string part, string[] modes)[] ForModes =
    {
        ("FantasyBattle", new[] { "PlanetaryBattles" }), ("TeamDeathmatch", new[] { "Blast" }), ("HeroArena", new[] { "HeroesVersusVillains", "Mode6", "Blast" }), ("HeroesV", new[] { "HeroesVersusVillains", "Mode6", "Blast" }),
        ("PlanetaryMissions", new[] { "PlanetaryMissions" }), ("Mode9", new[] { "Mode9", "ModeDefend" }), ("ModeDefend", new[] { "Mode9", "ModeDefend" }), ("Mode6", new[] { "Mode6" })
    };

    // Nobody sees the parts for modes that the new map doesn't offer. Without changes there, they stay the original level's, which keeps the mod small.
    static void Drop(Edited edited, EbxAssetEntry level, List<string> modes)
    {
        string home = "win32/" + level.Name.Substring(0, level.Name.LastIndexOf('/') + 1); var idle = new HashSet<int>();
        foreach (var b in Am.EnumerateBundles().Where(b => b.Name.StartsWith(home, StringComparison.OrdinalIgnoreCase))) { string part = b.Name.Substring(home.Length); if (ForModes.Any(m => part.StartsWith(m.part, StringComparison.OrdinalIgnoreCase) && !m.modes.Any(modes.Contains))) idle.Add(Am.GetBundleId(b)); }
        if (idle.Count == 0) return; foreach (var e in Am.EnumerateEbx().Where(e => e.AddedBundles.Count > 0)) idle.ExceptWith(e.AddedBundles); // new objects went there
        bool Idle(AssetEntry e) => e.Bundles.Count > 0 && e.Bundles.All(idle.Contains) && e.AddedBundles.Count == 0;
        foreach (string n in edited.files.Keys.Where(n => Idle(Am.GetEbxEntry(n))).ToList()) { Am.RevertAsset(Am.GetEbxEntry(n)); edited.files.Remove(n); }
        foreach (string n in edited.resources.Keys.Where(n => Idle(Am.GetResEntry(n))).ToList()) { Am.RevertAsset(Am.GetResEntry(n)); edited.resources.Remove(n); }
    }

    void Make(Map map, Edited edited)
    {
        if (!Regex.IsMatch(map.path ?? "", "^[A-Za-z0-9_]+(/[A-Za-z0-9_]+)+$")) throw new Exception("The path of a new map can only have letters, numbers, _ and /.");
        var m = new Made { Map = map, From = Am.GetEbxEntry(map.from) }; if (m.From?.Type != "LevelData") throw new Exception(map.from + " is not a level of the game.");
        string home = m.From.Name.Substring(0, m.From.Name.LastIndexOf('/') + 1).ToLower(), main = KeyOf(m.From.Name).ToLower(), folder = map.path.Substring(0, map.path.LastIndexOf('/') + 1), key = KeyOf(map.path), tail = home.Substring(Math.Max(0, home.IndexOf("levels/")));
        if (Am.GetEbxEntry(map.path) != null || Am.EnumerateBundles().Any(b => b.Name.StartsWith("win32/" + folder, StringComparison.OrdinalIgnoreCase))) throw new Exception("There already is a map at " + map.path + ".");
        made.Add(m); var bundles = Am.EnumerateBundles().Where(b => b.Name.ToLower().StartsWith("win32/" + home)).ToDictionary(b => Am.GetBundleId(b)); int homeId = Am.GetBundleId(BundleOf("win32/" + m.From.Name));

        // The level without the parts that are left out.
        var level = Now(m.From); dynamic root = level.RootObject; var gone = new HashSet<Guid>(); int size = level.Objects.Count();
        foreach (string part in map.without)
        {
            string file = m.From.Name.Substring(0, home.Length) + part;
            var o = level.Objects.FirstOrDefault(x => x.GetType().Name == "SubWorldReferenceObjectData" && ((string)((dynamic)x).BundleName).Equals(file, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"{map.from} has no part called {part}.");
            foreach (var links in new[] { root.EventConnections, root.PropertyConnections, root.LinkConnections }) foreach (dynamic l in links) if (Points(l.Source, o) || Points(l.Target, o)) throw new Exception($"{part} can't be left out: other parts of the level use it.");
            if (((List<PointerRef>)root.Objects).RemoveAll(p => Points(p, o)) != 1) throw new Exception($"{part} can't be left out: it is not a plain part of the level.");
            gone.Add((Guid)((dynamic)o).GetInstanceGuid().ExportedGuid);
        }
        level.Update(); if (level.Objects.Count() != size - map.without.Count) throw new Exception("Leaving out a part removed more than that part.");

        // Who refers to what in the level's own files.
        var own = Am.EnumerateEbx().Where(e => !e.IsAdded && (e.Name.ToLower().StartsWith(home) || (e.Name.ToLower().Contains(tail) && e.Bundles.Count > 0 && e.Bundles.All(bundles.ContainsKey)))).ToList();
        var users = new Dictionary<object, List<EbxAssetEntry>>(); void Uses(EbxAssetEntry e, object what) { if (!users.TryGetValue(what, out var l)) users[what] = l = new List<EbxAssetEntry>(); if (l.Count == 0 || l[l.Count - 1] != e) l.Add(e); }
        var bundleNames = new HashSet<string>(bundles.Values.Select(b => b.Name.Substring(6)), StringComparer.OrdinalIgnoreCase);
        foreach (var e in own)
        {
            // Only the level's own folder names bundles and data files. For the rest the list of references is enough.
            if (!e.Name.ToLower().StartsWith(home) && !e.HasModifiedData) { foreach (var id in e.EnumerateDependencies()) Uses(e, id); continue; }
            var asset = e == m.From ? level : Am.GetEbx(e); foreach (var id in asset.Dependencies) Uses(e, id);
            foreach (var o in asset.Objects) Visit(o, v => { if (v is ResourceRef r) { if ((ulong)r != 0) Uses(e, (ulong)r); } else if (v is Guid g) { if (g != Guid.Empty) Uses(e, g); } else if (v is CString s && bundleNames.Contains(s.ToString()) && o.GetType().Name == "SubWorldReferenceObjectData") Uses(e, s.ToString().ToLower()); return v; });
        }

        // Everything that needs a copy.
        var moved = new HashSet<AssetEntry>(); var parts = new Dictionary<int, Part>(); var ownSet = new HashSet<EbxAssetEntry>(own); var next = new Queue<AssetEntry>();
        void Move(AssetEntry e) { if (moved.Add(e)) { next.Enqueue(e); foreach (int b in e.Bundles) if (bundles.ContainsKey(b)) Take(b); } }
        void Take(int b)
        {
            if (parts.ContainsKey(b)) return; string name = bundles[b].Name.Substring(6); parts[b] = new Part { Home = bundles[b], HomeId = b, Name = name };
            foreach (var e in Bound(name)) Move(e);
        }
        Take(homeId); foreach (string n in new[] { "", "_networkregistry_win32", "/meshvariationdb_win32" }) Own(m.From.Name + n); if (Am.GetResEntry(Poses + m.From.Name + "_win32_antstate") == null) throw new Exception("The level has no animation file.");
        foreach (var f in edited.files) { var e = Am.GetEbxEntry(f.Key); if (ownSet.Contains(e) && !Shared(e)) Move(e); }
        foreach (var r in edited.resources) { var e = Am.GetResEntry(r.Key); if (!Shared(e) && e.Name.ToLower().StartsWith(home)) { if (e.ResRid == 0 || !users.ContainsKey(e.ResRid)) throw new Exception(e.Name + " can't get a copy for the new map."); Move(e); } }
        foreach (var c in edited.chunks) if (users.TryGetValue(c.Key, out var owners) && owners.All(o => !Shared(o))) Move(Am.GetChunkEntry(c.Key));
        while (next.Count > 0)
        {
            var e = next.Dequeue(); var keys = new List<object>(); if (e is EbxAssetEntry x) { keys.Add(x.Guid); if (x.Type == "SubWorldData" || x.Type == "LevelData") keys.Add(x.Name.ToLower()); } else if (e is ResAssetEntry r) { if (r.ResRid != 0) keys.Add(r.ResRid); } else keys.Add(((ChunkAssetEntry)e).Id);
            foreach (var k in keys) if (users.TryGetValue(k, out var l)) foreach (var u in l) if (u != e) { if (Shared(u)) throw new Exception(u.Name + " can't get a copy for the new map."); Move(u); }
        }

        // Names, ids and bundles for the copies.
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var moves = new Moves();
        string NewName(string old)
        {
            string low = old.ToLower(), before = low.StartsWith(Poses) ? Poses : "", rest = old.Substring(before.Length), name;
            if (!rest.ToLower().StartsWith(home)) name = folder + "Parts/" + KeyOf(rest);
            else { rest = rest.Substring(home.Length); bool top = Regex.IsMatch(rest, "^" + Regex.Escape(main) + "(/|_networkregistry_win32$|_win32_antstate$|$)", RegexOptions.IgnoreCase); name = folder + (top ? key + rest.Substring(main.Length) : rest); }
            return before + (before == "" ? name : name.ToLower());
        }
        foreach (var p in parts.Values) { p.Bundle = Am.AddBundle("win32/" + NewName(p.Name).ToLower(), p.Home.Type, p.Home.SuperBundleId); p.Id = Am.GetBundleId(p.Bundle); moves.names[p.Name] = NewName(p.Name); m.Parts.Add(p); }
        m.Main = parts[homeId]; int[] Into(AssetEntry e) => e.Bundles.Where(parts.ContainsKey).Select(b => parts[b].Id).Distinct().ToArray();

        // Data files first: the other files name them by number.
        var records = new Dictionary<Guid, (int owner, int mip)>(); foreach (var p in parts.Values) foreach (var x in Records(p.Home)) records[x.id] = (x.owner, x.mip);
        foreach (ResAssetEntry e in moved.OfType<ResAssetEntry>().ToList())
        {
            string name = NewName(e.Name).ToLower(); byte[] raw = Game.ReadAll(Am.GetRes(e)); if (edited.resources.TryGetValue(e.Name, out var want) && !Packing.Same(want, raw)) throw new Exception("A changed file was not kept: " + e.Name);
            if (!used.Add("res " + name)) throw new Exception("Two files of the new map would have the same name: " + name);
            var made = Packing.AddRes(name, (ResourceType)e.ResType, (byte[])(e.ModifiedEntry?.ResMeta ?? e.ResMeta).Clone(), raw, Into(e)); if (e.ResRid == 0) made.ResRid = 0; else moves.data[e.ResRid] = made.ResRid; // files found by name have number 0, like in the game
            if (e.Name.ToLower().StartsWith(home)) moves.names[e.Name] = NewName(e.Name); m.Twins[made] = e; fresh["res " + name] = () => raw;
        }
        foreach (var e in moved.OfType<EbxAssetEntry>()) { string name = NewName(e.Name); if (!used.Add(name)) throw new Exception("Two files of the new map would have the same name: " + name); moves.files[e.Guid] = ModelAssets.Id("file " + name); moves.roots[(e.Guid, RootOf(Am.GetEbx(e, true)))] = ModelAssets.Id("root " + name); }
        foreach (var e in moved.OfType<ChunkAssetEntry>())
        {
            var b = ModelAssets.Id("chunk " + map.path.ToLower() + e.Id).ToByteArray(); b[15] |= 1; var id = new Guid(b); byte[] raw = Game.ReadAll(Am.GetChunk(e)); if (!Packing.Same(raw, edited.chunks[e.Id])) throw new Exception("A changed file was not kept.");
            Am.AddChunk(raw, id, null, Into(e)); var made = Am.GetChunkEntry(id); made.ModifiedEntry.H32 = Fnv1.HashString(NewName(users[e.Id].Single().Name).ToLower()); made.ModifiedEntry.FirstMip = records.TryGetValue(e.Id, out var note) ? note.mip : -1;
            moves.chunks[e.Id] = id; m.Twins[made] = e; fresh["chunk " + id] = () => raw;
        }

        // The copies. Turned back, each one has to be exactly the file it was made from.
        var back = moves.Back();
        foreach (var e in moved.OfType<EbxAssetEntry>().ToList())
        {
            var asset = e == m.From ? level : Now(e); string name = NewName(e.Name), oldName = ((dynamic)asset.RootObject).Name.ToString();
            if (gone.Count > 0 && e.Name.Equals(m.From.Name + "_networkregistry_win32", StringComparison.OrdinalIgnoreCase)) ((List<PointerRef>)((dynamic)asset.RootObject).Objects).RemoveAll(p => p.Type == PointerRefType.External && p.External.FileGuid == m.From.Guid && gone.Contains(p.External.ClassGuid));
            asset.Update(); byte[] was = Game.Bytes(asset); var oldRoot = RootOf(asset);
            moves.found.Clear(); moves.Apply(asset); foreach (var x in moves.found) back.names[x.Key] = x.Value; ModelAssets.Rename(asset, name); asset.Update(); byte[] now = Game.Bytes(asset);
            var test = Read(now); back.Apply(test); ModelAssets.Rename(test, oldName, e.Guid, oldRoot); test.Update(); if (!Packing.Same(Game.Bytes(test), was)) throw new Exception("A copy for the new map is not the same as the original: " + e.Name);
            Add(name, asset, Into(e)); m.Twins[Am.GetEbxEntry(name)] = e; if (e == m.From) m.Level = asset; else if (e.Name.Equals(m.From.Name + "_networkregistry_win32", StringComparison.OrdinalIgnoreCase)) m.Registry = asset;
        }

        // The original level gets its own files back. What was added to it goes to the new map only.
        foreach (var e in moved) if (e.IsModified) { var others = e.AddedBundles.Where(b => made.Any(x => x != m && x.Parts.Any(p => p.Id == b))).ToList(); Am.RevertAsset(e); foreach (int b in others) e.AddToBundle(b); } // planets made before this one still load it
        Leave(edited, moved, m); foreach (var p in m.Parts) Fill(p, moved, records);
        Describe(m);
    }

    // Files that are shared with other maps can't have a copy, so they change everywhere.
    void Leave(Edited edited, HashSet<AssetEntry> moved, Made m)
    {
        var stay = new List<byte[]>(); var stayDepots = new List<ResAssetEntry>();
        foreach (var f in edited.files) if (!moved.Contains(Am.GetEbxEntry(f.Key))) { var a = f.Value; fresh["ebx " + f.Key.ToLower()] = () => Game.Bytes(a); if (a.Dependencies.Any(d => Am.GetEbxEntry(d)?.IsAdded == true)) throw new Exception(f.Key + " can't be changed for the new map only."); everywhere.Add(f.Key); }
        foreach (var r in edited.resources) if (!moved.Contains(Am.GetResEntry(r.Key))) { var e = Am.GetResEntry(r.Key); var d = r.Value; fresh["res " + r.Key.ToLower()] = () => d; stay.Add(d); if ((ResourceType)e.ResType == ResourceType.ShaderBlockDepot) stayDepots.Add(e); everywhere.Add(r.Key); }
        foreach (var c in edited.chunks) if (!moved.Contains(Am.GetChunkEntry(c.Key))) { var d = c.Value; fresh["chunk " + c.Key] = () => d; everywhere.Add(c.Key.ToString()); }
        foreach (string n in edited.addedEbx) { string name = n; fresh["ebx " + n.ToLower()] = () => Game.Bytes(Am.GetEbx(Am.GetEbxEntry(name))); } foreach (var r in edited.addedRes) { var d = r.Value; fresh["res " + r.Key.ToLower()] = () => d; }
        foreach (var c in edited.addedChunks) { var d = c.Value; fresh["chunk " + c.Key] = () => d; if (stay.Any(s => Holds(s, c.Key))) keep.Add(Am.GetChunkEntry(c.Key)); }
        // Textures referenced by a shared ShaderBlockDepot stay in the original map's bundle too so it never crashes.
        foreach (var dep in stayDepots)
        {
            foreach (var picId in new Depot(edited.resources[dep.Name], dep.ModifiedEntry?.ResMeta ?? dep.ResMeta).Pictures)
            {
                if (!GameAssets.Textures.TryGetValue(picId, out var texEbx)) continue;
                keep.Add(texEbx);
                var texRes = Am.GetResEntry(texEbx.Name.ToLower());
                if (texRes == null) { dynamic root = Am.GetEbx(texEbx, true).RootObject; if (Game.Has(root, "Resource")) texRes = Am.GetResEntry((ulong)root.Resource); }
                if (texRes != null)
                {
                    keep.Add(texRes);
                    var head = Game.ReadAll(Am.GetRes(texRes)); var b = new byte[16]; Buffer.BlockCopy(head, 32, b, 0, 16);
                    var chk = Am.GetChunkEntry(new Guid(b)); if (chk != null) keep.Add(chk);
                }
            }
        }
        foreach (string k in edited.brought) if (!fresh.ContainsKey(k)) brought.Add(k);
    }
    readonly HashSet<string> everywhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase); readonly HashSet<AssetEntry> keep = new HashSet<AssetEntry>();
    static bool Holds(byte[] data, Guid id) { var b = id.ToByteArray(); for (int i = 0; i + 16 <= data.Length; i++) { if (data[i] != b[0] || data[i + 1] != b[1]) continue; int k = 2; while (k < 16 && data[i + k] == b[k]) k++; if (k == 16) return true; } return false; }

    // Everything else in a bundle of the original level is loaded unchanged with the new map as well.
    void Fill(Part p, HashSet<AssetEntry> moved, Dictionary<Guid, (int owner, int mip)> records)
    {
        foreach (var e in Everything(p.HomeId))
        {
            if (moved.Contains(e)) continue; e.AddToBundle(p.Id);
            if (e.AddedBundles.Contains(p.HomeId) && !keep.Contains(e)) { e.AddedBundles.RemoveAll(b => b == p.HomeId); p.Carried.Add(e); }
            if (e is ChunkAssetEntry c && records.TryGetValue(c.Id, out var note)) { c.H32 = note.owner; c.FirstMip = note.mip; if (c.ModifiedEntry != null && c.ModifiedEntry.H32 == 0) c.ModifiedEntry.H32 = note.owner; }
            if (!fresh.ContainsKey(Key(e))) brought.Add(Key(e));
        }
    }
}
