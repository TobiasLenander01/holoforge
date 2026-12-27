// Makes a mod with new maps: levels under a path of their own, next to the game's levels instead of in place of one.
// A new map starts as a copy of a level of the game. Parts can be left out, everything else is loaded from the game's own files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Frosty.Core;
using Frosty.Core.IO;
using Frosty.Core.Mod;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json;

sealed partial class NewMaps
{
    public sealed class Map
    {
        public string name;                               // shown in the menus of the game and in Kyber
        public string path;                               // Custom/Levels/Bare_01/Bare_01
        public string from;                               // the level of the game it starts as
        public List<string> without = new List<string>(); // parts of that level to leave out, such as World_Content
        public List<string> modes;                        // game modes offered in Kyber, by the names the game uses
    }
    public string title, description;
    public List<Map> maps = new List<Map>();

    // One of the game's own files that a new map loads too, or a new file.
    sealed class Made { public Map Map; public EbxAssetEntry From; public BundleEntry Home, Bundle; public int HomeId, Id; public EbxAsset Level, Description, Registry, Info; public EbxAssetEntry InfoFrom; public HashSet<AssetEntry> Replaced = new HashSet<AssetEntry>(); }

    const string Settings = "win32/gameplay/wrgameconfiguration", Listing = "KyberLevelDeclarationData";
    static AssetManager Am => Game.Am;
    readonly Dictionary<string, Func<byte[]>> fresh = new Dictionary<string, Func<byte[]>>(); readonly HashSet<string> brought = new HashSet<string>(); readonly List<Made> made = new List<Made>();
    static int Hash(string bundle) => Fnv1.HashString(bundle.ToLower());
    static BundleEntry BundleOf(string name) => Am.EnumerateBundles().FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception("The game has no part called " + name);
    static bool Points(PointerRef p, object to) => p.Type == PointerRefType.Internal && ReferenceEquals(p.Internal, to);

    public static void Run(string plan, string output)
    {
        var p = JsonConvert.DeserializeObject<NewMaps>(File.ReadAllText(plan)); if (p.maps.Count == 0) throw new Exception("There is no map to make.");
        foreach (var m in p.maps) { Game.Progress(20, "Making " + m.name); p.Make(m); }
        p.Announce(); Game.Progress(50, "Adding the maps to the menus"); p.Menus(); Game.Progress(60, "Checking the rules of the game"); foreach (var m in p.made) Check(m); p.CheckMenus();
        Game.Progress(70, "Writing the mod"); string temp = output + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(output));
        try
        {
            // Kyber looks for the list of maps only in mods of this category.
            new FrostyProject().WriteToMod(temp, new ModSettings { Title = p.title, Author = "Map editor", Category = "Map", Version = "1", Description = p.description ?? "", Link = "" }, false, CancellationToken.None);
            byte[] listing = p.List(); AddListing(temp, listing); Game.Progress(90, "Checking the finished mod"); p.Verify(temp, listing);
            if (File.Exists(output)) File.Delete(output); File.Move(temp, output);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Game.Progress(100, $"{p.maps.Count} new maps, {p.fresh.Count} new or changed files, {p.brought.Count} files of the game");
    }

    // ---- The level ----

    void Make(Map map)
    {
        if (!Regex.IsMatch(map.path ?? "", "^[A-Za-z0-9_]+(/[A-Za-z0-9_]+)+$")) throw new Exception("The path of a new map can only have letters, numbers, _ and /.");
        var m = new Made { Map = map, From = Am.GetEbxEntry(map.from) }; if (m.From?.Type != "LevelData") throw new Exception(map.from + " is not a level of the game.");
        if (Am.GetEbxEntry(map.path) != null || Am.EnumerateBundles().Any(b => Hash(b.Name) == Hash("win32/" + map.path))) throw new Exception("There already is a map at " + map.path + ".");
        m.Home = BundleOf("win32/" + m.From.Name); m.HomeId = Am.GetBundleId(m.Home); m.Bundle = Am.AddBundle("win32/" + map.path.ToLower(), BundleType.SubLevel, m.Home.SuperBundleId); m.Id = Am.GetBundleId(m.Bundle); made.Add(m);

        m.Level = Copy(m, m.From, map.path); dynamic root = m.Level.RootObject;
        var gone = new HashSet<Guid>();
        foreach (string part in map.without)
        {
            string file = m.From.Name.Substring(0, m.From.Name.LastIndexOf('/') + 1) + part;
            var o = m.Level.Objects.FirstOrDefault(x => x.GetType().Name == "SubWorldReferenceObjectData" && ((string)((dynamic)x).BundleName).Equals(file, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"{map.from} has no part called {part}.");
            foreach (var links in new[] { root.EventConnections, root.PropertyConnections, root.LinkConnections }) foreach (dynamic l in links) if (Points(l.Source, o) || Points(l.Target, o)) throw new Exception($"{part} can't be left out: other parts of the level use it.");
            var list = (List<PointerRef>)root.Objects; if (list.RemoveAll(p => Points(p, o)) != 1) throw new Exception($"{part} can't be left out: it is not a plain part of the level.");
            gone.Add((Guid)((dynamic)o).GetInstanceGuid().ExportedGuid);
        }
        Add(m, map.path, m.Level);
        if (map.without.Count > 0 && m.Level.Objects.Count() != Am.GetEbx(m.From, true).Objects.Count() - map.without.Count) throw new Exception("Leaving out a part removed more than that part.");

        // Files the game finds by the name of the level alone.
        string low = map.path.ToLower(), was = m.From.Name.ToLower();
        m.Registry = Copy(m, Own(was + "_networkregistry_win32"), low + "_networkregistry_Win32"); var online = (List<PointerRef>)((dynamic)m.Registry.RootObject).Objects;
        for (int i = online.Count - 1; i >= 0; i--)
        {
            var e = online[i].External; if (online[i].Type != PointerRefType.External || e.FileGuid != m.From.Guid) continue;
            if (gone.Contains(e.ClassGuid)) online.RemoveAt(i); else online[i] = new PointerRef(new EbxImportReference { FileGuid = m.Level.FileGuid, ClassGuid = e.ClassGuid });
        }
        Add(m, low + "_networkregistry_Win32", m.Registry);
        Add(m, low + "/MeshVariationDb_Win32", Copy(m, Own(was + "/meshvariationdb_win32"), low + "/MeshVariationDb_Win32"));
        string poses = "animations/antanimations/" + low + "_win32_antstate", from = "animations/antanimations/" + was + "_win32_antstate"; var data = Am.GetResEntry(from) ?? throw new Exception("The level has no animation file."); m.Replaced.Add(data);
        byte[] raw = Game.ReadAll(Am.GetRes(data)); var res = Am.AddRes(poses, (ResourceType)data.ResType, (byte[])data.ResMeta.Clone(), raw, m.Id); res.ResRid = data.ResRid; fresh["res " + poses] = () => raw; // found by name, so its number is 0 like in the game
        Add(m, poses, Copy(m, Own(from), poses));

        Fill(m); Describe(m);
    }

    static EbxAssetEntry Own(string name) => Am.GetEbxEntry(name) ?? throw new Exception("The level has no file " + name);
    static EbxAsset Copy(Made m, EbxAssetEntry from, string name) { m.Replaced.Add(from); return ModelAssets.Copy(from, name); }
    void Add(Made m, string name, EbxAsset asset, int? bundle = null)
    {
        if (Am.GetEbxEntry(name) != null || Am.GetEbxEntry(asset.FileGuid) != null) throw new Exception("A new file has the same name as an existing one: " + name);
        asset.Update(); Am.AddEbx(name, asset, bundle ?? m.Id); fresh["ebx " + name.ToLower()] = () => Game.Bytes(asset);
    }

    // Everything else in the level's own bundle is loaded unchanged with the new map as well.
    void Fill(Made m)
    {
        foreach (var x in Records(m.Home)) { var c = Am.GetChunkEntry(x.id) ?? throw new Exception("A data file of the level is missing."); c.H32 = x.owner; c.FirstMip = x.mip; }
        foreach (var e in Everything(m.HomeId)) if (!m.Replaced.Contains(e)) { e.AddToBundle(m.Id); brought.Add(Key(e)); }
    }
    static IEnumerable<AssetEntry> Everything(int bundle) => Am.EnumerateEbx().Where(e => e.IsInBundle(bundle)).Cast<AssetEntry>().Concat(Am.EnumerateRes().Where(e => e.IsInBundle(bundle))).Concat(Am.EnumerateChunks().Where(e => e.IsInBundle(bundle))).ToList();
    static string Key(AssetEntry e) => e is EbxAssetEntry ? "ebx " + e.Name.ToLower() : e is ResAssetEntry ? "res " + e.Name.ToLower() : "chunk " + ((ChunkAssetEntry)e).Id;

    // A bundle notes the owner of every data chunk, and where a picture starts to stream. Frosty doesn't keep these notes.
    // They are in another order than the chunks, so the owner's file tells which chunks are meant: it holds their ids.
    static List<(Guid id, int owner, int mip)> Records(BundleEntry bundle)
    {
        DbObject b; var fs = App.FileSystem; var file = fs.GetManifestBundle(bundle.Name.ToLower())?.files[0] ?? throw new Exception("The level's file list was not found.");
        using (var reader = new NativeReader(new FileStream(fs.ResolvePath(file.file), FileMode.Open, FileAccess.Read))) using (var sb = new BinarySbReader(reader.CreateViewStream(file.offset, file.size), 0, null)) b = sb.ReadDbObject();
        var left = new HashSet<Guid>(List(b.GetValue<DbObject>("chunks")).Select(c => c.GetValue<Guid>("id"))); int id = Am.GetBundleId(bundle); var files = new Dictionary<int, AssetEntry>(); var all = new List<(Guid, int, int)>();
        foreach (var e in Am.EnumerateEbx().Where(e => e.IsInBundle(id))) files[Hash(e.Name)] = e; foreach (var e in Am.EnumerateRes().Where(e => e.IsInBundle(id))) files[Hash(e.Name)] = e;
        foreach (var notes in List(b.GetValue<DbObject>("chunkMeta")).GroupBy(n => n.GetValue<int>("h32")))
        {
            if (!files.TryGetValue(notes.Key, out var owner)) throw new Exception("The owner of a data file is unknown.");
            byte[] data = owner is ResAssetEntry r ? Game.ReadAll(Am.GetRes(r)) : Game.Bytes(Am.GetEbx((EbxAssetEntry)owner, true)), part = new byte[16]; int count = 0, mip = Mip(notes.First());
            for (int i = 0; i + 16 <= data.Length; i++) { Buffer.BlockCopy(data, i, part, 0, 16); var x = new Guid(part); if (!left.Remove(x)) continue; all.Add((x, notes.Key, mip)); count++; }
            if (count != notes.Count() || notes.Any(n => Mip(n) != mip)) throw new Exception("The data files of " + owner.Name + " could not be matched.");
        }
        if (left.Count > 0) throw new Exception("A data file of the level has no owner."); return all;
    }
    static int Mip(DbObject note) { var meta = note.GetValue<DbObject>("meta"); return meta != null && meta.HasValue("firstMip") ? meta.GetValue<int>("firstMip") : -1; }
    static List<DbObject> List(DbObject o) { var l = new List<DbObject>(); if (o != null) foreach (DbObject x in o) l.Add(x); return l; }

    // ---- Making it known ----

    // The game only starts levels that have a description and are on its list of levels.
    void Describe(Made m)
    {
        string name = m.Map.path.ToLower() + "/description"; m.Description = ModelAssets.Copy(Own(m.From.Name.ToLower() + "/description"), name); dynamic d = m.Description.RootObject;
        d.LevelGuid = m.Level.RootInstanceGuid; d.LevelName = Text(d.LevelName, m.Map.path); int found = 0;
        for (int i = 0; i < d.Bundles.Count; i++) { dynamic b = d.Bundles[i]; if (!((string)b.Name).Equals(m.From.Name, StringComparison.OrdinalIgnoreCase)) continue; b.Name = Text(b.Name, m.Map.path); d.Bundles[i] = b; found++; }
        if (found != 1) throw new Exception("The description of the level has an unknown layout.");
        var can = Modes(d); m.Map.modes = m.Map.modes ?? can; var not = m.Map.modes.FirstOrDefault(x => !can.Contains(x)); if (not != null) throw new Exception($"{m.Map.from} has no game mode {not}.");
        Add(m, name, m.Description, Am.GetBundleId(BundleOf(Settings)));
    }
    static dynamic Text(object like, string value) => like is CString ? (object)new CString(value) : value;
    static List<string> Modes(dynamic description) { var l = new List<string>(); foreach (dynamic c in description.Categories) if ((string)c.Category == "GameMode") foreach (var x in c.Mode) l.Add(x.ToString()); return l; }

    void Announce()
    {
        var e = Own("LevelListReport"); var list = Am.GetEbx(e, true); foreach (var m in made) ((dynamic)list.RootObject).BuiltLevels.Add(m.Description.FileGuid);
        list.Update(); Am.ModifyEbx(e.Name, list); fresh["ebx " + e.Name.ToLower()] = () => Game.Bytes(list);
    }

    // The list of maps for Kyber. It reads one byte per letter, so other letters are written as \u codes.
    byte[] List() => Encoding.ASCII.GetBytes(JsonConvert.SerializeObject(new { version = 1, maps = maps.Select(m => new { name = m.name, id = m.path, image = "", supportedModes = m.modes }), modes = new object[0] }, new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii }));

    // Kyber only finds the list as the sixth part of a mod, after the icon and four pictures. Frosty's writer has no way to put it there.
    static void AddListing(string file, byte[] listing)
    {
        long offsetAt, countAt, resourcesAt, insertAt, table; int count;
        using (var r = new FrostyModReader(new FileStream(file, FileMode.Open, FileAccess.Read)))
        {
            r.ReadModDetails(); resourcesAt = r.Position; r.Position = 12; offsetAt = 12; table = r.ReadLong(); countAt = r.Position; count = r.ReadInt(); r.Position = resourcesAt; int parts = r.ReadInt(); if (parts < 5) throw new Exception("The mod has an unknown layout.");
            for (int i = 0; i < 5; i++) { if (r.ReadByte() != (byte)ModResourceType.Embedded) throw new Exception("The mod has an unknown layout."); int index = r.ReadInt(); r.ReadNullTerminatedString(); if (index != -1) throw new Exception("The mod has an unknown layout."); if (r.ReadInt() != 0) throw new Exception("The mod has an unknown layout."); }
            insertAt = r.Position;
        }
        var part = new MemoryStream(); using (var w = new BinaryWriter(part, Encoding.ASCII, true)) { w.Write((byte)ModResourceType.Embedded); w.Write(count); w.Write(Encoding.ASCII.GetBytes(Listing + "\0")); w.Write(new byte[20]); w.Write((long)listing.Length); w.Write((byte)0); w.Write(0); w.Write((byte)0); w.Write(0); }
        string next = file + "2";
        try
        {
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read)) using (var to = new FileStream(next, FileMode.Create)) using (var w = new BinaryWriter(to))
            {
                void Take(long until) { var b = new byte[1 << 20]; while (from.Position < until) { int n = from.Read(b, 0, (int)Math.Min(b.Length, until - from.Position)); if (n <= 0) throw new Exception("The mod could not be read."); to.Write(b, 0, n); } }
                Take(insertAt); part.WriteTo(to); var rest = new byte[table - insertAt]; for (int at = 0; at < rest.Length;) { int n = from.Read(rest, at, rest.Length - at); if (n <= 0) throw new Exception("The mod could not be read."); at += n; }
                byte[] sorted = NewFirst(rest); to.Write(sorted, 0, sorted.Length); Take(table + count * 16L); w.Write(from.Length - table - count * 16L); w.Write((long)listing.Length); Take(from.Length); w.Write(listing);
                byte[] old = new byte[4]; from.Position = resourcesAt; from.Read(old, 0, 4); to.Position = resourcesAt; w.Write(BitConverter.ToInt32(old, 0) + 1); to.Position = offsetAt; w.Write(table + part.Length); to.Position = countAt; w.Write(count + 1);
            }
            File.Delete(file); File.Move(next, file);
        }
        finally { if (File.Exists(next)) File.Delete(next); }
    }

    // Kyber tells new files apart by their number: a new one takes the place of a file with the same number that is already in the bundle's list, but
    // only in one of its two lists. The game's shader and animation files all have number 0, so then every later file is read as the wrong one and the
    // game crashes. An unchanged file never takes a place, so the new files have to come first.
    static byte[] NewFirst(byte[] parts)
    {
        var first = new List<(int from, int size)>(); var last = new List<(int, int)>();
        using (var r = new BinaryReader(new MemoryStream(parts), Encoding.ASCII))
        {
            void Skip(long n) { if (n < 0 || r.BaseStream.Position + n > parts.Length) throw new Exception("The mod has an unknown layout."); r.BaseStream.Position += n; }
            void SkipText() { while (r.ReadByte() != 0) { } }
            while (r.BaseStream.Position < parts.Length)
            {
                int from = (int)r.BaseStream.Position; var type = (ModResourceType)r.ReadByte(); bool data = r.ReadInt32() != -1; SkipText();
                if (data) { Skip(20 + 8 + 1 + 4); SkipText(); } Skip(r.ReadInt32() * 4L);
                switch (type)
                {
                    case ModResourceType.Ebx: break;
                    case ModResourceType.Res: Skip(4 + 8); Skip(r.ReadInt32()); break;
                    case ModResourceType.Chunk: Skip(6 * 4); break;
                    case ModResourceType.Bundle: SkipText(); Skip(4); break;
                    default: throw new Exception("The mod has an unknown layout.");
                }
                (data && type == ModResourceType.Res ? first : last).Add((from, (int)r.BaseStream.Position - from));
            }
        }
        var sorted = new MemoryStream(parts.Length); foreach (var (from, size) in first.Concat(last)) sorted.Write(parts, from, size); return sorted.ToArray();
    }

    // ---- Checks ----

    static Exception Crash(string what) => new Exception("This map would not work, so the mod was not made: " + what + ".");
    static IEnumerable<int> In(AssetEntry e) => e.Bundles.Concat(e.AddedBundles);

    // What holds for all 44 levels of the game has to hold for a new one.
    static void Check(Made m)
    {
        dynamic d = m.Description.RootObject, level = m.Level.RootObject; string low = m.Map.path.ToLower();
        if ((Guid)d.LevelGuid != m.Level.RootInstanceGuid || (string)d.LevelName != m.Map.path || (string)level.Name != m.Map.path) throw Crash("the description names another level");
        if (!((IEnumerable<Guid>)((dynamic)Am.GetEbx(Own("LevelListReport")).RootObject).BuiltLevels).Contains(m.Description.FileGuid)) throw Crash("it is not on the list of levels");
        foreach (string n in new[] { low, low + "_networkregistry_win32", low + "/meshvariationdb_win32", "animations/antanimations/" + low + "_win32_antstate" }) if (!In(Own(n)).SequenceEqual(new[] { m.Id })) throw Crash(n + " would not load");

        // The new bundle holds the same files as the original one, except for the copies.
        var old = Everything(m.HomeId); var now = new HashSet<AssetEntry>(Everything(m.Id)); int copies = m.Replaced.Count;
        if (now.Count != old.Count() || old.Count(e => !now.Contains(e)) != copies || m.Replaced.Any(now.Contains)) throw Crash("its files are not complete");
        foreach (ChunkAssetEntry c in now.Where(e => e is ChunkAssetEntry)) if (c.H32 == 0) throw Crash("a data file has no owner");
        foreach (var r in now.OfType<ResAssetEntry>().Where(r => r.ResType == (uint)ResourceType.Texture))
        {
            var head = Game.ReadAll(Am.GetRes(r)); var id = new byte[16]; Buffer.BlockCopy(head, 32, id, 0, 16); var c = Am.GetChunkEntry(new Guid(id));
            if (c != null && now.Contains(c) && c.H32 != Fnv1.HashString(r.Name.ToLower())) throw Crash("the picture " + r.Name + " has the wrong data");
        }

        // Whatever a file refers to is in the new bundle, or the original level did not have it there either.
        var loaded = new HashSet<int> { m.Id }; foreach (dynamic b in d.Bundles) loaded.Add(Am.GetBundleId(BundleOf("win32/" + (string)b.Name)));
        var before = new HashSet<int>(loaded.Where(b => b != m.Id)) { m.HomeId }; var twin = new Dictionary<Guid, Guid> { [m.Level.FileGuid] = m.From.Guid };
        bool There(Guid id, HashSet<int> bundles) { var e = Am.GetEbxEntry(id); return e != null && In(e).Any(bundles.Contains); }
        foreach (var e in now.OfType<EbxAssetEntry>()) foreach (var id in Am.GetEbx(e).Dependencies) if (!There(id, loaded) && There(twin.TryGetValue(id, out var t) ? t : id, before)) throw Crash(e.Name + " needs " + (Am.GetEbxEntry(id)?.Name ?? "a missing file") + ", which would not load");

        var ids = new HashSet<Guid>(m.Level.Objects.Select(o => (Guid)((dynamic)o).GetInstanceGuid().ExportedGuid));
        foreach (PointerRef p in ((dynamic)m.Registry.RootObject).Objects) if (p.External.FileGuid == m.From.Guid || (p.External.FileGuid == m.Level.FileGuid && !ids.Contains(p.External.ClassGuid))) throw Crash("its list of online objects names one that is not there");
        foreach (var o in m.Level.Objects.Where(o => o.GetType().Name == "SubWorldReferenceObjectData")) BundleOf("win32/" + (string)((dynamic)o).BundleName);
    }

    void Verify(string file, byte[] listing)
    {
        using (var reader = new FrostyModReader(new FileStream(file, FileMode.Open, FileAccess.Read)))
        {
            reader.ReadModDetails(); var all = reader.ReadResources(); var left = new HashSet<string>(fresh.Keys.Concat(brought).Concat(made.Select(m => "bundle " + m.Bundle.Name.ToLower())));
            if (all[5].Type != ModResourceType.Embedded || all[5].Name != Listing || !reader.GetResourceData(all[5]).SequenceEqual(listing)) throw new Exception("Kyber would not find the list of maps.");
            foreach (var m in made)
            {
                var numbers = new HashSet<ulong>(); int bundle = Hash(m.Bundle.Name);
                foreach (var r in all.Where(r => r.Type == ModResourceType.Res && r.AddedBundles.Contains(bundle))) if (!numbers.Add(Am.GetResEntry(r.Name).ResRid) && r.IsModified) throw Crash("Kyber would mix up " + r.Name + " with another file");
            }
            foreach (var r in all)
            {
                if (r.Type == ModResourceType.Embedded) continue; string key = r.Type.ToString().ToLower() + " " + r.Name.ToLower(); if (!left.Remove(key)) throw new Exception("The mod holds something unexpected: " + key); if (r.Type == ModResourceType.Bundle) continue;
                AssetEntry e = r.Type == ModResourceType.Ebx ? Am.GetEbxEntry(r.Name) : r.Type == ModResourceType.Res ? (AssetEntry)Am.GetResEntry(r.Name) : Am.GetChunkEntry(new Guid(r.Name));
                if (!new HashSet<int>(r.AddedBundles).SetEquals(e.AddedBundles.Select(b => Hash(Am.GetBundleEntry(b).Name)))) throw new Exception("A file would not load with the new map: " + key);
                if (r.IsModified != fresh.ContainsKey(key)) throw new Exception("The mod does not match the new map: " + key); if (!r.IsModified) continue;
                byte[] raw; if (r.HasHandler != (e.Type == TextType)) throw new Exception("The mod does not match the new map: " + key); if (r.HasHandler) { if (r.Handler != Hash(TextType) || !reader.GetResourceData(r).SequenceEqual(fresh[key]())) throw new Exception("The mod does not match the new map: " + key); continue; }
                using (var cas = new CasReader(new MemoryStream(reader.GetResourceData(r)))) raw = cas.Read();
                if (r.Type == ModResourceType.Ebx) { EbxAsset back; using (var x = EbxReader.CreateReader(new MemoryStream(raw), App.FileSystem)) back = x.ReadAsset<EbxAsset>(); raw = Game.Bytes(back); }
                if (!raw.SequenceEqual(fresh[key]())) throw new Exception("The mod does not match the new map: " + key);
            }
            if (left.Count > 0) throw new Exception("The mod is missing " + left.First());
        }
    }
}
