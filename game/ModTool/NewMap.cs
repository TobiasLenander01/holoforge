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
        public List<string> modes;                        // game modes offered, by the names the game uses
        public string cover, about;                       // a picture (jpg) for Kyber, and a text for the menus
        public string instead;                            // the level of the game whose place it takes in the menus
        public bool menus = true;                         // offered in the menus of the game
        public Dictionary<string, string> places;         // own names for the command posts ("A" to "H"), for the area ("area") and for the planet it lies on ("planet")
        public bool scratch;                              // land of its own, so the planet of the map it starts as means nothing
    }
    public string title, description;
    public List<Map> maps = new List<Map>();

    // One of the game's own files that a new map loads too, or a new file.
    sealed class Made
    {
        public Map Map; public EbxAssetEntry From, InfoFrom, Place; public EbxAsset Level, Description, Registry, Info, World; public Part Main; public List<Part> Parts = new List<Part>();
        public Dictionary<AssetEntry, AssetEntry> Twins = new Dictionary<AssetEntry, AssetEntry>(); // a copy, and the file of the game it was made from
    }

    const string Settings = "win32/gameplay/wrgameconfiguration", Listing = "KyberLevelDeclarationData";
    static AssetManager Am => Game.Am;
    readonly Dictionary<string, Func<byte[]>> fresh = new Dictionary<string, Func<byte[]>>(); readonly HashSet<string> brought = new HashSet<string>(); readonly List<Made> made = new List<Made>();
    static int Hash(string bundle) => Fnv1.HashString(bundle.ToLower());
    static BundleEntry BundleOf(string name) => Am.EnumerateBundles().FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception("The game has no part called " + name);
    static bool Points(PointerRef p, object to) => p.Type == PointerRefType.Internal && ReferenceEquals(p.Internal, to);

    public static void Run(string plan, string output)
    {
        var p = JsonConvert.DeserializeObject<NewMaps>(File.ReadAllText(plan)); if (p.maps.Count == 0) throw new Exception("There is no map to make.");
        foreach (var m in p.maps) { Game.Progress(20, "Making " + m.name); p.Make(m, new Edited()); }
        p.Finish(output); Game.Progress(100, $"{p.maps.Count} new maps, {p.fresh.Count} new or changed files, {p.brought.Count} files of the game");
    }

    // An edited map, as a map of its own. Returns what to tell the user.
    public static string Publish(EditFile input, Scene scene, Edited edited, string output, NewMaps into = null)
    {
        var t = input.target; var level = Am.GetEbxEntry(scene.level); var map = new Map { from = level.Name, about = input.about, scratch = scene.bare }; if (scene.bare) map.without.Add(Scenery(level) ?? throw new Exception("The land of this map can't be used without its scenery.")); var play = Maps.Play(level.Name);
        if (t?.kind == "new") { map.name = t.name; map.path = t.path; map.menus = t.menus; map.modes = t.modes; map.places = t.places; if (t.cover != null) map.cover = Path.Combine(input.files, Path.GetFileName(t.cover)); }
        else
        {
            var place = Am.GetEbxEntry(t?.level ?? scene.level); if (place?.Type != "LevelData") throw new Exception(t.level + " is not a level of the game."); string key = KeyOf(place.Name);
            map.name = input.title; map.path = $"Custom/Levels/{key}_Replaced/{key}_Replaced"; map.instead = place.Name; map.modes = play.Intersect(Maps.Play(place.Name)).ToList(); if (map.modes.Count == 0) throw new Exception($"{KeyOf(level.Name)} and {key} have no game mode in common, so one can't take the place of the other. Choose another map, or make a planet of its own.");
        }
        if (string.IsNullOrWhiteSpace(map.name) || map.name.Length > 60) throw new Exception("The planet needs a name of at most 60 letters."); var not = (map.modes ?? play).FirstOrDefault(x => !play.Contains(x)); if (not != null) throw new Exception($"{KeyOf(level.Name)} has no game mode {not}.");
        var p = into ?? new NewMaps { title = input.title, description = input.description }; p.maps.Add(map); map.modes = map.modes ?? play; Game.Progress(78, "Making " + map.name); if (map.places?.Count > 0) p.NamePlaces(scene, map, edited); Drop(edited, level, map.modes); p.Make(map, edited); if (into == null) p.Finish(output);
        return p.everywhere.Count == 0 ? "" : $", {p.everywhere.Count} shared files also change on the original map";
    }

    public void Finish(string output)
    {
        var p = this;
        // In multi-planet mods, any shared texture kept in a donor bundle must also load with earlier planets sharing that donor bundle.
        foreach (var e in p.keep) foreach (var part in p.made.SelectMany(m => m.Parts)) if (e.IsInBundle(part.HomeId) && !e.IsInBundle(part.Id)) e.AddToBundle(part.Id);
        p.Announce(); Game.Progress(82, "Adding the map to the menus"); p.Menus(); Game.Progress(84, "Checking the rules of the game"); foreach (var m in p.made) Check(m); p.CheckMenus();
        Game.Progress(88, "Writing the mod"); string temp = output + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(output));
        try
        {
            // Kyber looks for the list of maps only in mods of this category.
            new FrostyProject().WriteToMod(temp, new ModSettings { Title = p.title, Author = "Map editor", Category = "Map", Version = "1", Description = p.description ?? "", Link = "" }, false, CancellationToken.None); FieldOrder.Check();
            byte[] listing = p.List(); AddListing(temp, listing); Game.Progress(94, "Checking the finished mod"); p.Verify(temp, listing);
            if (File.Exists(output)) File.Delete(output); File.Move(temp, output);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // ---- The level ----

    static EbxAssetEntry Own(string name) => Am.GetEbxEntry(name) ?? throw new Exception("The level has no file " + name);
    void Add(string name, EbxAsset asset, params int[] bundles)
    {
        if (Am.GetEbxEntry(name) != null || Am.GetEbxEntry(asset.FileGuid) != null) throw new Exception("A new file has the same name as an existing one: " + name);
        asset.Update(); Am.AddEbx(name, asset, bundles); fresh["ebx " + name.ToLower()] = () => Game.Bytes(asset);
    }
    static IEnumerable<AssetEntry> Everything(int bundle) => Am.EnumerateEbx().Where(e => e.IsInBundle(bundle)).Cast<AssetEntry>().Concat(Am.EnumerateRes().Where(e => e.IsInBundle(bundle))).Concat(Am.EnumerateChunks().Where(e => e.IsInBundle(bundle))).ToList();
    static string Key(AssetEntry e) => e is EbxAssetEntry ? "ebx " + e.Name.ToLower() : e is ResAssetEntry ? "res " + e.Name.ToLower() : "chunk " + ((ChunkAssetEntry)e).Id;

    // A bundle notes the owner of every data chunk, and where a picture starts to stream. Frosty doesn't keep these notes.
    // They are in another order than the chunks, so the owner's file tells which chunks are meant: it holds their ids.
    static List<(Guid id, int owner, int mip)> Records(BundleEntry bundle)
    {
        DbObject b; var fs = App.FileSystem; var file = fs.GetManifestBundle(bundle.Name.ToLower())?.files[0] ?? throw new Exception("The level's file list was not found.");
        using (var reader = new NativeReader(new FileStream(fs.ResolvePath(file.file), FileMode.Open, FileAccess.Read))) using (var sb = new BinarySbReader(reader.CreateViewStream(file.offset, file.size), 0, null)) b = sb.ReadDbObject();
        var left = new HashSet<Guid>(List(b.GetValue<DbObject>("chunks")).Select(c => c.GetValue<Guid>("id"))); int id = Am.GetBundleId(bundle); var files = new Dictionary<int, AssetEntry>(); var all = new List<(Guid, int, int)>(); var starts = new HashSet<ulong>(left.Select(x => BitConverter.ToUInt64(x.ToByteArray(), 0)));
        foreach (var e in Am.EnumerateEbx().Where(e => e.IsInBundle(id))) files[Hash(e.Name)] = e; foreach (var e in Am.EnumerateRes().Where(e => e.IsInBundle(id))) files[Hash(e.Name)] = e;
        foreach (var notes in List(b.GetValue<DbObject>("chunkMeta")).GroupBy(n => n.GetValue<int>("h32")))
        {
            if (!files.TryGetValue(notes.Key, out var owner)) throw new Exception("The owner of a data file is unknown.");
            byte[] data = Original(owner), part = new byte[16]; int count = 0, mip = Mip(notes.First());
            for (int i = 0; i + 16 <= data.Length; i++) { if (!starts.Contains(BitConverter.ToUInt64(data, i))) continue; Buffer.BlockCopy(data, i, part, 0, 16); var x = new Guid(part); if (!left.Remove(x)) continue; all.Add((x, notes.Key, mip)); count++; }
            if (count != notes.Count() || notes.Any(n => Mip(n) != mip)) throw new Exception("The data files of " + owner.Name + " could not be matched.");
        }
        if (left.Count > 0) throw new Exception("A data file of the level has no owner."); return all;
    }
    // The file as the game has it, also when it was changed.
    static byte[] Original(AssetEntry e)
    {
        var changed = e.ModifiedEntry; e.ModifiedEntry = null; try { return e is ResAssetEntry r ? Game.ReadAll(Am.GetRes(r)) : Game.Bytes(Am.GetEbx((EbxAssetEntry)e, true)); } finally { e.ModifiedEntry = changed; }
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
        Add(name, m.Description, Am.GetBundleId(BundleOf(Settings)));
    }
    static dynamic Text(object like, string value) => like is CString ? (object)new CString(value) : value;
    public static List<string> Modes(dynamic description) { var l = new List<string>(); foreach (dynamic c in description.Categories) if ((string)c.Category == "GameMode") foreach (var x in c.Mode) l.Add(x.ToString()); return l; }

    void Announce()
    {
        var e = Own("LevelListReport"); var list = Am.GetEbx(e, true); foreach (var m in made) ((dynamic)list.RootObject).BuiltLevels.Add(m.Description.FileGuid);
        list.Update(); Am.ModifyEbx(e.Name, list); fresh["ebx " + e.Name.ToLower()] = () => Game.Bytes(list);
    }

    // The list of maps for Kyber. It reads one byte per letter, so other letters are written as \u codes.
    byte[] List() => Encoding.ASCII.GetBytes(JsonConvert.SerializeObject(new { version = 1, maps = maps.Select(m => new { name = m.name, id = m.path, image = m.cover == null ? "" : Convert.ToBase64String(File.ReadAllBytes(m.cover)), supportedModes = m.modes }), modes = new object[0] }, new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii }));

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
        foreach (string n in new[] { low, low + "_networkregistry_win32", low + "/meshvariationdb_win32", Poses + low + "_win32_antstate" }) if (!In(Own(n)).SequenceEqual(new[] { m.Main.Id })) throw Crash(n + " would not load");

        var always = new HashSet<int>(); foreach (dynamic b in d.Bundles) if (!((string)b.Name).Equals(m.Map.path, StringComparison.OrdinalIgnoreCase)) always.Add(Am.GetBundleId(BundleOf("win32/" + (string)b.Name)));
        var first = m.Twins.GroupBy(t => t.Value).ToDictionary(g => g.Key, g => g.Single().Key); var guids = m.Twins.Where(t => t.Key is EbxAssetEntry).ToDictionary(t => ((EbxAssetEntry)t.Key).Guid, t => ((EbxAssetEntry)t.Value).Guid);
        var originals = new HashSet<Guid>(guids.Values);
        bool There(Guid id, HashSet<int> bundles) { var e = Am.GetEbxEntry(id); return e != null && In(e).Any(bundles.Contains); }
        foreach (var p in m.Parts)
        {
            // The new bundle holds the same files as the original one, with the copies in place of what they were made from.
            var now = new HashSet<AssetEntry>(Everything(p.Id)); var want = new HashSet<AssetEntry>(Everything(p.HomeId).Select(e => first.TryGetValue(e, out var copy) ? copy : e).Concat(p.Carried)); if (!now.SetEquals(want)) throw Crash("the files of " + p.Name + " are not complete");
            if (now.Any(first.ContainsKey) || Everything(p.HomeId).Any(m.Twins.ContainsKey)) throw Crash("the original level and the new map are mixed up");
            foreach (string end in new[] { "", "_networkregistry_win32", "/meshvariationdb_win32" }) if (Am.GetEbxEntry(p.Name + end) != null && !now.Contains(Am.GetEbxEntry(p.Bundle.Name.Substring(6) + end))) throw Crash(p.Name + end + " would not be found");
            foreach (ChunkAssetEntry c in now.OfType<ChunkAssetEntry>()) if (Owner(c) == 0) throw Crash("a data file has no owner");
            foreach (var r in now.OfType<ResAssetEntry>().Where(r => r.ResType == (uint)ResourceType.Texture))
            {
                var head = Game.ReadAll(Am.GetRes(r)); var id = new byte[16]; Buffer.BlockCopy(head, 32, id, 0, 16); var c = Am.GetChunkEntry(new Guid(id));
                if (c != null && now.Contains(c) && Owner(c) != Fnv1.HashString(r.Name.ToLower())) throw Crash("the picture " + r.Name + " has the wrong data");
            }
            // Whatever a file refers to is in the new bundle, or the original level did not have it there either.
            var loaded = new HashSet<int>(always) { m.Main.Id, p.Id }; var before = new HashSet<int>(always) { m.Main.HomeId, p.HomeId };
            foreach (var e in now.OfType<EbxAssetEntry>()) foreach (var id in e.HasModifiedData ? Am.GetEbx(e).Dependencies : e.EnumerateDependencies())
            {
                if (originals.Contains(id)) throw Crash(e.Name + " still refers to the original level");
                if (!There(id, loaded) && There(guids.TryGetValue(id, out var t) ? t : id, before)) throw Crash(e.Name + " needs " + (Am.GetEbxEntry(id)?.Name ?? "a missing file") + ", which would not load");
            }
        }
        var ids = new HashSet<Guid>(m.Level.Objects.Select(o => (Guid)((dynamic)o).GetInstanceGuid().ExportedGuid));
        foreach (PointerRef p in ((dynamic)m.Registry.RootObject).Objects) if (p.External.FileGuid == m.Level.FileGuid && !ids.Contains(p.External.ClassGuid)) throw Crash("its list of online objects names one that is not there");
        var moved = m.Parts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var e in m.Twins.Keys.OfType<EbxAssetEntry>().Where(e => e.Type == "LevelData" || e.Type == "SubWorldData")) foreach (var o in Am.GetEbx(e).Objects.Where(o => o.GetType().Name == "SubWorldReferenceObjectData")) { string n = (string)((dynamic)o).BundleName; if (moved.ContainsKey(n)) throw Crash("it would load " + n + " of the original level"); if (n != "") BundleOf("win32/" + n); }
    }
    static int Owner(ChunkAssetEntry c) => c.ModifiedEntry != null ? c.ModifiedEntry.H32 : c.H32;

    void Verify(string file, byte[] listing)
    {
        using (var reader = new FrostyModReader(new FileStream(file, FileMode.Open, FileAccess.Read)))
        {
            reader.ReadModDetails(); var all = reader.ReadResources(); var left = new HashSet<string>(fresh.Keys.Concat(brought).Concat(made.SelectMany(m => m.Parts).Select(p => "bundle " + p.Bundle.Name.ToLower())));
            if (all[5].Type != ModResourceType.Embedded || all[5].Name != Listing || !reader.GetResourceData(all[5]).SequenceEqual(listing)) throw new Exception("Kyber would not find the list of maps.");
            foreach (var p in made.SelectMany(m => m.Parts))
            {
                var numbers = new HashSet<ulong>(); int bundle = Hash(p.Bundle.Name);
                foreach (var r in all.Where(r => r.Type == ModResourceType.Res && r.AddedBundles.Contains(bundle))) if (!numbers.Add(Am.GetResEntry(r.Name).ResRid) && r.IsModified) throw Crash("Kyber would mix up " + r.Name + " with another file");
            }
            foreach (var r in all)
            {
                if (r.Type == ModResourceType.Embedded) continue; string key = r.Type.ToString().ToLower() + " " + r.Name.ToLower(); if (!left.Remove(key)) throw new Exception("The mod holds something unexpected: " + key); if (r.Type == ModResourceType.Bundle) continue;
                AssetEntry e = r.Type == ModResourceType.Ebx ? Am.GetEbxEntry(r.Name) : r.Type == ModResourceType.Res ? (AssetEntry)Am.GetResEntry(r.Name) : Am.GetChunkEntry(new Guid(r.Name));
                var into = new HashSet<int>(e.AddedBundles.Select(b => Hash(Am.GetBundleEntry(b).Name))); if (e is ChunkAssetEntry && e.IsAdded && e.ModifiedEntry.AddToChunkBundle) into.Add(Hash("chunks")); // large pictures are streamed from the general list
                if (!into.SetEquals(r.AddedBundles)) throw new Exception("A file would not load with the new map: " + key);
                if (r.IsModified != fresh.ContainsKey(key)) throw new Exception("The mod does not match the new map: " + key); if (!r.IsModified) continue;
                byte[] raw; if (r.HasHandler != (e.Type == TextType)) throw new Exception("The mod does not match the new map: " + key); if (r.HasHandler) { if (r.Handler != Hash(TextType) || !reader.GetResourceData(r).SequenceEqual(fresh[key]())) throw new Exception("The mod does not match the new map: " + key); continue; }
                using (var cas = new CasReader(new MemoryStream(reader.GetResourceData(r)))) raw = cas.Read();
                if (r.Type == ModResourceType.Ebx) { EbxAsset back; using (var x = EbxReader.CreateReader(new MemoryStream(raw), App.FileSystem)) back = x.ReadAsset<EbxAsset>(); raw = Game.Bytes(back); }
                if (!Packing.Same(raw, fresh[key]())) throw new Exception("The mod does not match the new map: " + key);
            }
            if (left.Count > 0) throw new Exception("The mod is missing " + left.First());
        }
    }
}
