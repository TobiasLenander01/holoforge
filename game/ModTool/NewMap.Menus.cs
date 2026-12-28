// Puts new maps in the game's own menus, so they can be chosen in Arcade and Instant Action.
// A menu keeps only the number of the chosen place. The lists it uses must therefore stay equally long and in the same order.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Frosty.Core;
using Frosty.Core.IO;
using Frosty.Core.Mod;
using Frosty.Hash;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;

sealed partial class NewMaps
{
    const string Options = "UI/Metadata/OptionsEnumUIMetaData", Loading = "UI/Configuration/WSUILoadingScreenSettings", TextType = "FsUITextDatabase";
    // The setting that keeps the number, and the lists of places and of their names in the options file that the number points into.
    static readonly (string setting, string places, string names, string mode)[] Choices =
    {
        ("Gameplay/Profiles/SkirmishParams/BlastLevelToPlay", "BlastLevelReferencesToPlay", "BlastLevelToPlay", "Blast"), ("Gameplay/Profiles/SkirmishParams/OnslaughtLevelToPlay", "OnSlaughtReferencesLevelToPlay", "OnslaughtLevelToPlay", "Blast"), ("Gameplay/Profiles/SkirmishParams/DuelLevelToPlay", "DuelReferencesLevelToPlay", "DuelLevelToPlay", "Blast"),
        ("Gameplay/Profiles/InstantActionParams/InstantActionLevelToPlay", "InstantActionLevelReference", "InstantActionLevelToPlay", "Mode1"), ("Gameplay/Profiles/InstantActionParams/ModeELevelToPlay", "ModeELevelRef", "ModeELevels", "Mode9"), ("Gameplay/Profiles/InstantActionParams/ModeFLevelToPlay", "ModeFLevelRef", "ModeFLevels", "ModeDefend")
    };
    // The game has another name for a mode when it is played without a server.
    static readonly Dictionary<string, string> Offline = new Dictionary<string, string> { ["SkirmishBlast"] = "Blast", ["SkirmishOnslaught"] = "Blast", ["SkirmishDuel"] = "Blast", ["SkirmishSpaceBlast"] = "SpaceBattle", ["SkirmishSpaceOnslaught"] = "SpaceBattle", ["Mode8"] = "Mode1", ["ModeE"] = "Mode9", ["ModeF"] = "ModeDefend" };
    public static bool IsOffline(string mode) => Offline.ContainsKey(mode);
    static string ModeOf(EbxAssetEntry list) { string id = (string)((dynamic)Am.GetEbx(list, true).RootObject).GameModeId; return Offline.TryGetValue(id, out var o) ? o : id; }
    static bool Offers(EbxAssetEntry list, List<Guid> levels, Made m) => levels.Contains(m.InfoFrom.Guid) && (m.Place == null || levels.Contains(m.Place.Guid)) && m.Map.modes.Contains(ModeOf(list));
    // These screens look up the planet and the sides by the name of the map.
    static readonly string[] Screens = { "UI/Frontend/Screens/Play/Skirmish/SkirmishSettingsScreen", "UI/Frontend/Screens/Play/InstantAction/InstantActionSettingsScreen" };

    readonly Dictionary<string, EbxAsset> changed = new Dictionary<string, EbxAsset>(); readonly Dictionary<uint, string> texts = new Dictionary<uint, string>();
    EbxAsset Change(string name) { if (!changed.TryGetValue(name, out var a)) changed[name] = a = Am.GetEbx(Own(name), true); return a; }
    static string KeyOf(string path) => path.Substring(path.LastIndexOf('/') + 1);
    static uint TextId(string id) { uint h = 0xFFFFFFFF; foreach (char c in id) h = c + 33 * h; return h; }
    static bool To(PointerRef p, Guid file) => p.Type == PointerRefType.External && p.External.FileGuid == file;
    static dynamic Places(EbxAsset options, string id) => options.Objects.Single(o => o.GetType().Name == "UIOptionLevelEnumMetaData" && (string)((dynamic)o).TelemetryId == id);
    static dynamic Labels(EbxAsset options, string id) => options.Objects.Single(o => o.GetType().Name == "UIOptionEnumMetaData" && (string)((dynamic)o).TelemetryId == id);

    void Menus()
    {
        var lists = Am.EnumerateEbx("GameModeInformationAsset").ToDictionary(e => e, e => ((List<PointerRef>)((dynamic)Am.GetEbx(e, true).RootObject).Levels).Select(p => p.External.FileGuid).ToList());
        var infos = Am.EnumerateEbx("LevelInformationAsset").Select(e => (file: e, root: (dynamic)Am.GetEbx(e, true).RootObject)).ToList(); var keys = new HashSet<string>(infos.Select(i => (string)i.root.Key), StringComparer.OrdinalIgnoreCase);
        // Some levels have a second entry for a part of the level. The one that is offered most is the level itself.
        EbxAssetEntry InfoOf(string level) => infos.Where(i => ((string)i.root.LevelId).Equals(level, StringComparison.OrdinalIgnoreCase)).Select(i => i.file).OrderByDescending(f => lists.Values.Count(l => l.Contains(f.Guid))).FirstOrDefault() ?? throw new Exception(level + " is not in the menus of the game.");
        foreach (var m in made.Where(m => m.Map.menus))
        {
            var from = m.InfoFrom = InfoOf(m.From.Name); var place = m.Map.instead == null ? null : m.Place = InfoOf(m.Map.instead);
            string key = KeyOf(m.Map.path), was = KeyOf(m.From.Name), id = "ID_HOLOFORGE_" + key.ToUpper(), shown = m.Map.name.ToUpper(), file = "Custom/UI/Data/GameModes/Levels/" + key;
            if (!keys.Add(key)) throw new Exception("There already is a map called " + key + " in the menus."); uint text = TextId(id); texts.Add(text, shown);

            var info = ModelAssets.Copy(from, file); dynamic r = info.RootObject; r.Key = Text(r.Key, key); r.LevelId = Text(r.LevelId, m.Map.path); ((dynamic)((PointerRef)r.LevelName).Internal).StringHash = (int)text;
            if (((PointerRef)r.LevelAurebesh).Type == PointerRefType.Internal) { dynamic a = ((PointerRef)r.LevelAurebesh).Internal; a.String = Text(a.String, shown); }
            if (!string.IsNullOrWhiteSpace(m.Map.about)) { uint about = TextId(id + "_ABOUT"); texts.Add(about, m.Map.about.Trim()); foreach (dynamic word in Stories(info)) word.StringHash = (int)about; }
            Planet(m, r, id, shown); Add(file, info, from.Bundles.ToArray()); m.Info = info;
            var pointer = new PointerRef(new EbxImportReference { FileGuid = info.FileGuid, ClassGuid = info.RootInstanceGuid });

            // A new place goes at the end. One that takes the place of another map stands exactly where that one stood.
            foreach (var l in lists.Where(l => Offers(l.Key, l.Value, m)))
            {
                var levels = (List<PointerRef>)((dynamic)Change(l.Key.Name).RootObject).Levels; if (place == null) levels.Add(pointer); else for (int i = 0; i < levels.Count; i++) if (To(levels[i], place.Guid)) levels[i] = pointer;
            }
            foreach (var c in Choices)
            {
                var options = Change(Options); dynamic places = Places(options, c.places); var all = (List<PointerRef>)places.ItemLevelReferences; int at = all.FindIndex(p => To(p, from.Guid)), spot = place == null ? all.Count : all.FindIndex(p => To(p, place.Guid)); if (at < 0 || spot < 0 || !m.Map.modes.Contains(c.mode)) continue;
                dynamic setting = Change(c.setting).RootObject, labels = Labels(options, c.names); if (setting.Items.Count != all.Count || labels.ItemDescriptions.Count != all.Count) throw new Exception("The menu lists of the game have an unknown layout.");
                dynamic item = Exporter.Clone((object)setting.Items[place == null ? at : spot]); item.DisplayName = Text(item.DisplayName, id);
                dynamic word = TypeLibrary.CreateObject("LocalizedStringId"); word.SetInstanceGuid(new AssetClassGuid(-1)); word.StringHash = (int)text; options.AddObject(word);
                dynamic label = Exporter.Clone((object)labels.ItemDescriptions[at]); label.ItemDescription = new PointerRef((object)word);
                if (place == null) { item.Default = false; all.Add(pointer); setting.Items.Add(item); labels.ItemDescriptions.Add(label); } else { all[spot] = pointer; setting.Items[spot] = item; labels.ItemDescriptions[spot] = label; }
            }
            foreach (string screen in Screens) foreach (dynamic look in Change(screen).Objects.Where(o => o.GetType().Name == "PlanetLevelAssetLookupEntityData"))
                foreach (dynamic x in look.LevelLookupData) if ((string)x.LevelKey == was) { dynamic y = Exporter.Clone((object)x); y.LevelKey = Text(y.LevelKey, key); look.LevelLookupData.Add(y); break; }
            dynamic screens = ((dynamic)Change(Loading).RootObject).MPLoadLevelScreenOverrides;
            foreach (dynamic x in screens) if (((string)x.LevelName).Equals(m.From.Name, StringComparison.OrdinalIgnoreCase)) { dynamic y = Exporter.Clone((object)x); y.LevelName = Text(y.LevelName, m.Map.path); screens.Add(y); break; }
        }
        foreach (var c in changed) { var a = c.Value; a.Update(); Am.ModifyEbx(c.Key, a); fresh["ebx " + c.Key.ToLower()] = () => Game.Bytes(a); }
        Words();
    }

    // ---- Names ----

    // The descriptions of a map: one for all, and often another one for each game mode, which is what the loading screen shows.
    static List<object> Stories(EbxAsset info)
    {
        dynamic r = info.RootObject; var all = new List<PointerRef> { (PointerRef)r.LevelDescription }; foreach (dynamic x in r.LevelDescriptionOverrides) all.Add((PointerRef)x.LevelDescription);
        return all.Where(p => p.Type != PointerRefType.Null).Select(p => p.Type == PointerRefType.Internal && p.Internal.GetType().Name == "LocalizedStringId" ? p.Internal : throw new Exception("The description of this map can't be changed.")).ToList();
    }

    // While a map loads, the game shows the name of its planet above its own. A planet is a small file that the map's entry in the menus points to; it holds a name and a number, and other parts of the game know the planet by that number.
    void Planet(Made m, dynamic info, string id, string shown)
    {
        string name = null; m.Map.places?.TryGetValue("planet", out name); if (name == null && m.Map.scratch && m.Map.instead == null) name = m.Map.name; if (name == null) return; if (string.IsNullOrWhiteSpace(name) || name.Length > 40) throw new Exception("The name of the planet needs 1 to 40 letters.");
        var from = (EbxAssetEntry)Game.Target((PointerRef)info.Planet) ?? throw new Exception("This map has no planet, so it can't get a name."); string file = "Custom/UI/Data/GameModes/Planets/" + KeyOf(m.Map.path); name = name.Trim().ToUpper();
        var world = ModelAssets.Copy(from, file); uint text = TextId(id + "_PLANET"); texts.Add(text, name); ((dynamic)((PointerRef)((dynamic)world.RootObject).PlanetName).Internal).StringHash = (int)text; Add(file, world, from.Bundles.ToArray()); m.World = world;
        info.Planet = new PointerRef(new EbxImportReference { FileGuid = world.FileGuid, ClassGuid = world.RootInstanceGuid });
        // The line below it needs no second mention of the planet: "ALDERAAN" and "THAWING FOREST". The menus keep the full name.
        string area = null; m.Map.places?.TryGetValue("area", out area); string rest = shown.StartsWith(name + " ") ? shown.Substring(name.Length + 1).Trim(' ', '-', ':', ',') : shown == name && !string.IsNullOrWhiteSpace(area) ? area.Trim().ToUpper() : null; if (string.IsNullOrEmpty(rest)) return;
        uint line = TextId(id + "_LINE"); texts.Add(line, rest); ((dynamic)((PointerRef)info.LevelName).Internal).StringHash = (int)line; if (((PointerRef)info.LevelAurebesh).Type == PointerRefType.Internal) { dynamic a = ((PointerRef)info.LevelAurebesh).Internal; a.String = Text(a.String, rest); }
    }


    // What the game shows for a command post and for the place where the battle is. A name in the level is the id of a text: "..._OBJECTIVE_KASHYYYK_A", "..._LEVELS_KACHIRO_BEACH". The names of ships are left as they are.
    static readonly Regex post = new Regex("_OBJECTIVE_(?:[A-Z0-9_]+_)?([A-H])$"), area = new Regex("^ID_PLAY_SCR_LEVELS_"), ship = new Regex("DREADNOUGHT|DREADNAUGHT|VENATOR|CRUISER|DESTROYER|FRIGATE|SHIP");
    const string Area = "area";

    // Gives those places names of their own. Only the level's own files change, so the original map keeps its names.
    void NamePlaces(Scene scene, Map map, Edited edited)
    {
        var bad = map.places.FirstOrDefault(p => !Regex.IsMatch(p.Key, "^([A-H]|area|planet)$") || string.IsNullOrWhiteSpace(p.Value) || p.Value.Length > 40); if (bad.Key != null) throw new Exception($"The name for \"{bad.Key}\" can't be used. Names are for the command posts A to H, for \"area\" and for \"planet\", with 1 to 40 letters.");
        var found = new Dictionary<string, List<(string file, int i, string id)>>(); foreach (string file in scene.layers.Select(l => l.file).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            int i = -1; foreach (object o in Game.Load(file).Objects)
            {
                i++; if (o.GetType().Name != "CheckedLocalizedStringEntityData") continue; string id = ((dynamic)o).Sid.ToString(); var m = post.Match(id); string what = m.Success ? m.Groups[1].Value : area.IsMatch(id) && !ship.IsMatch(id) ? Area : null; if (what == null) continue;
                if (!found.TryGetValue(what, out var list)) found[what] = list = new List<(string, int, string)>(); list.Add((file, i, id));
            }
        }
        var letters = found.Keys.Where(k => k != Area).OrderBy(k => k).ToList(); string from = KeyOf(map.from);
        foreach (var p in map.places.Where(p => p.Key != "planet"))
        {
            if (!found.TryGetValue(p.Key, out var spots)) throw new Exception(p.Key == Area ? $"The name of the area was not found on {from}, so it can't get another one. Leave out \"area\"." : letters.Count == 0 ? $"The command posts of {from} were not found, so they can't get other names." : $"{from} has no command post {p.Key}. It has {string.Join(", ", letters)}.");
            var ids = spots.Select(s => s.id).Distinct().ToList(); if (ids.Count > 1) throw new Exception((p.Key == Area ? "The area" : "Command post " + p.Key) + $" of {from} has more than one name in the game ({string.Join(", ", ids)}), so it can't get another one.");
            string own = "ID_HOLOFORGE_" + KeyOf(map.path).ToUpper() + (p.Key == Area ? "_AREA" : "_POST_" + p.Key); texts.Add(TextId(own), p.Value.Trim());
            foreach (var (file, i, _) in spots)
            {
                if (!edited.files.TryGetValue(file, out var a)) { a = Game.Load(file); edited.files[file] = a; }
                dynamic text = a.Objects.ElementAt(i); text.Sid = Text(text.Sid, own); a.Update(); Am.ModifyEbx(Am.GetEbxEntry(file).Name, a);
            }
        }
    }

    // Names are added to the game's texts in every language. The mod only holds the new ones, so other mods can add theirs.
    void Words()
    {
        var data = new MemoryStream(); using (var w = new BinaryWriter(data, Encoding.Unicode, true))
        {
            w.Write(Encoding.ASCII.GetBytes("FsLocalizationPlugin.ModifiedFsLocalizationAsset, FsLocalizationPlugin\0")); w.Write(0xABCD0001); w.Write(texts.Count);
            foreach (var t in texts) { w.Write(t.Key); w.Write(Encoding.Unicode.GetBytes(t.Value + "\0")); }
        }
        // Frosty only writes such a part with a plugin for it, and this is all that plugin would do.
        var handlers = (Dictionary<uint, Type>)typeof(PluginManager).GetField("m_customHandlers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(App.PluginManager); handlers[(uint)Hash(TextType)] = typeof(WordWriter);
        foreach (var e in Am.EnumerateEbx(TextType).ToList()) { e.ModifiedEntry = new ModifiedAssetEntry { DataObject = data.ToArray(), IsDirty = true }; e.IsDirty = true; fresh["ebx " + e.Name.ToLower()] = data.ToArray; }
    }
    public sealed class WordWriter : ICustomActionHandler
    {
        public HandlerUsage Usage => HandlerUsage.Merge;
        public void SaveToMod(FrostyModWriter writer, AssetEntry entry) => writer.AddResource(new WordPart(entry, writer.ResourceManifest));
        public IEnumerable<string> GetResourceActions(string name, byte[] data) => throw new NotSupportedException();
        public object Load(object existing, byte[] newData) => throw new NotSupportedException();
        public void Modify(AssetEntry origEntry, AssetManager am, RuntimeResources runtimeResources, object data, out byte[] outData) => throw new NotSupportedException();
    }
    sealed class WordPart : EditorModResource
    {
        public override ModResourceType Type => ModResourceType.Ebx;
        public WordPart(AssetEntry entry, FrostyModWriter.Manifest manifest) : base(entry)
        {
            var data = (byte[])entry.ModifiedEntry.DataObject; name = entry.Name.ToLower(); sha1 = Utils.GenerateSha1(data); resourceIndex = manifest.Add(sha1, data); size = data.Length; handlerHash = Hash(TextType);
        }
    }

    // ---- Checks ----

    // What holds for all 47 places in the menus of the game has to hold for a new one.
    void CheckMenus()
    {
        EbxAsset options = Am.GetEbx(Own(Options)), before = Am.GetEbx(Own(Options), true); int offered = 0;
        foreach (var m in made.Where(m => m.Map.menus))
        {
            dynamic r = m.Info.RootObject; string key = KeyOf(m.Map.path); if ((string)r.LevelId != m.Map.path || (string)r.Key != key) throw Crash("the menus would start another map"); if (!texts.ContainsKey((uint)(int)((dynamic)((PointerRef)r.LevelName).Internal).StringHash)) throw Crash("it has no name in the menus");
            var home = new HashSet<int>(In(Am.GetEbxEntry(m.Info.FileGuid))); if (!home.SetEquals(m.InfoFrom.Bundles)) throw Crash("the menus would not load it");
            var planet = (EbxAssetEntry)Game.Target((PointerRef)r.Planet); if (planet == null || !home.IsSubsetOf(In(planet))) throw Crash("its planet would not load"); dynamic world = Am.GetEbx(planet).RootObject; uint word = (uint)(int)((dynamic)((PointerRef)world.PlanetName).Internal).StringHash; if ((m.World != null) != texts.ContainsKey(word)) throw Crash("its planet has no name");
            if (!string.IsNullOrWhiteSpace(m.Map.about) && Stories(m.Info).Any(s => !texts.TryGetValue((uint)(int)((dynamic)s).StringHash, out var said) || said != m.Map.about.Trim())) throw Crash("it still has the description of another map");
            bool Has(object list, Guid file) => ((List<PointerRef>)list).Any(p => To(p, file));
            foreach (var e in Am.EnumerateEbx("GameModeInformationAsset")) { object l = ((dynamic)Am.GetEbx(e).RootObject).Levels, old = ((dynamic)Am.GetEbx(e, true).RootObject).Levels; bool offers = Offers(e, ((List<PointerRef>)old).Select(p => p.External.FileGuid).ToList(), m); if (Has(l, m.Info.FileGuid) != offers || !Has(l, m.InfoFrom.Guid) && Has(old, m.InfoFrom.Guid) && !made.Any(x => x.Place == m.InfoFrom) || offers && m.Place != null && Has(l, m.Place.Guid)) throw Crash("a game mode does not offer it"); }
            foreach (var c in Choices)
            {
                dynamic places = Places(options, c.places), setting = Am.GetEbx(Own(c.setting)).RootObject, labels = Labels(options, c.names); var all = (List<PointerRef>)places.ItemLevelReferences;
                var old = (List<PointerRef>)Places(before, c.places).ItemLevelReferences; bool offers = m.Map.modes.Contains(c.mode) && Has(old, m.InfoFrom.Guid) && (m.Place == null || Has(old, m.Place.Guid)); if (Has(all, m.Info.FileGuid) != offers) throw Crash("a menu does not offer it"); if (offers) offered++; if (m.Place != null && all.Count(p => To(p, m.Info.FileGuid)) != (offers ? 1 : 0)) throw Crash("a menu offers it twice");
                if (setting.Items.Count != all.Count || labels.ItemDescriptions.Count != all.Count || ((IEnumerable<object>)setting.Items).Count(i => ((dynamic)i).Default) != 1) throw Crash("the menu lists do not match");
            }
            foreach (string screen in Screens) foreach (dynamic look in Am.GetEbx(Own(screen)).Objects.Where(o => o.GetType().Name == "PlanetLevelAssetLookupEntityData")) { var names = ((IEnumerable<object>)look.LevelLookupData).Select(x => (string)((dynamic)x).LevelKey).ToList(); if (names.Contains(key) != names.Contains(KeyOf(m.From.Name))) throw Crash("a menu does not know its planet"); }
        }
        if (offered == 0 && made.Any(m => m.Map.menus && m.Map.modes.Any(x => Choices.Any(c => c.mode == x) && Maps.Play(m.From.Name).Contains(x)))) throw Crash("no offline menu would offer it");
    }
}
