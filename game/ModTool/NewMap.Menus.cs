// Puts new maps in the game's own menus, so they can be chosen in Arcade and Instant Action.
// A menu keeps only the number of the chosen place. The lists it uses must therefore stay equally long and in the same order.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    static readonly (string setting, string places, string names)[] Choices =
    {
        ("Gameplay/Profiles/SkirmishParams/BlastLevelToPlay", "BlastLevelReferencesToPlay", "BlastLevelToPlay"), ("Gameplay/Profiles/SkirmishParams/OnslaughtLevelToPlay", "OnSlaughtReferencesLevelToPlay", "OnslaughtLevelToPlay"), ("Gameplay/Profiles/SkirmishParams/DuelLevelToPlay", "DuelReferencesLevelToPlay", "DuelLevelToPlay"),
        ("Gameplay/Profiles/InstantActionParams/InstantActionLevelToPlay", "InstantActionLevelReference", "InstantActionLevelToPlay"), ("Gameplay/Profiles/InstantActionParams/ModeELevelToPlay", "ModeELevelRef", "ModeELevels"), ("Gameplay/Profiles/InstantActionParams/ModeFLevelToPlay", "ModeFLevelRef", "ModeFLevels")
    };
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
        foreach (var m in made)
        {
            // Some levels have a second entry for a part of the level. The one that is offered most is the level itself.
            var from = infos.Where(i => ((string)i.root.LevelId).Equals(m.From.Name, StringComparison.OrdinalIgnoreCase)).Select(i => i.file).OrderByDescending(f => lists.Values.Count(l => l.Contains(f.Guid))).FirstOrDefault() ?? throw new Exception(m.Map.from + " is not in the menus of the game.");
            string key = KeyOf(m.Map.path), was = KeyOf(m.From.Name), id = "ID_HOLOFORGE_" + key.ToUpper(), shown = m.Map.name.ToUpper(), file = "Custom/UI/Data/GameModes/Levels/" + key;
            if (!keys.Add(key)) throw new Exception("There already is a map called " + key + " in the menus."); uint text = TextId(id); texts.Add(text, shown);

            var info = ModelAssets.Copy(from, file); dynamic r = info.RootObject; r.Key = Text(r.Key, key); r.LevelId = Text(r.LevelId, m.Map.path); ((dynamic)((PointerRef)r.LevelName).Internal).StringHash = (int)text;
            if (((PointerRef)r.LevelAurebesh).Type == PointerRefType.Internal) { dynamic a = ((PointerRef)r.LevelAurebesh).Internal; a.String = Text(a.String, shown); }
            Add(m, file, info, from.Bundles[0]); var entry = Am.GetEbxEntry(file); foreach (int b in from.Bundles.Skip(1)) entry.AddToBundle(b); m.Info = info; m.InfoFrom = from;
            var pointer = new PointerRef(new EbxImportReference { FileGuid = info.FileGuid, ClassGuid = info.RootInstanceGuid });

            foreach (var l in lists.Where(l => l.Value.Contains(from.Guid))) ((dynamic)Change(l.Key.Name).RootObject).Levels.Add(pointer);
            foreach (var c in Choices)
            {
                var options = Change(Options); dynamic places = Places(options, c.places); var all = (List<PointerRef>)places.ItemLevelReferences; int at = all.FindIndex(p => To(p, from.Guid)); if (at < 0) continue;
                dynamic setting = Change(c.setting).RootObject, labels = Labels(options, c.names); if (setting.Items.Count != all.Count || labels.ItemDescriptions.Count != all.Count) throw new Exception("The menu lists of the game have an unknown layout.");
                all.Add(pointer); dynamic item = Exporter.Clone((object)setting.Items[at]); item.DisplayName = Text(item.DisplayName, id); item.Default = false; setting.Items.Add(item);
                dynamic word = TypeLibrary.CreateObject("LocalizedStringId"); word.SetInstanceGuid(new AssetClassGuid(-1)); word.StringHash = (int)text; options.AddObject(word);
                dynamic label = Exporter.Clone((object)labels.ItemDescriptions[at]); label.ItemDescription = new PointerRef((object)word); labels.ItemDescriptions.Add(label);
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
        var options = Am.GetEbx(Own(Options)); int offered = 0;
        foreach (var m in made)
        {
            dynamic r = m.Info.RootObject; string key = KeyOf(m.Map.path); if ((string)r.LevelId != m.Map.path || (string)r.Key != key) throw Crash("the menus would start another map"); if (!texts.ContainsKey((uint)(int)((dynamic)((PointerRef)r.LevelName).Internal).StringHash)) throw Crash("it has no name in the menus");
            var home = new HashSet<int>(In(Am.GetEbxEntry(m.Info.FileGuid))); if (!home.SetEquals(m.InfoFrom.Bundles)) throw Crash("the menus would not load it");
            bool Has(object list, Guid file) => ((List<PointerRef>)list).Any(p => To(p, file));
            foreach (var e in Am.EnumerateEbx("GameModeInformationAsset")) { object l = ((dynamic)Am.GetEbx(e).RootObject).Levels; if (Has(l, m.Info.FileGuid) != Has(l, m.InfoFrom.Guid)) throw Crash("a game mode does not offer it"); }
            foreach (var c in Choices)
            {
                dynamic places = Places(options, c.places), setting = Am.GetEbx(Own(c.setting)).RootObject, labels = Labels(options, c.names); var all = (List<PointerRef>)places.ItemLevelReferences;
                if (Has(all, m.Info.FileGuid) != Has(all, m.InfoFrom.Guid)) throw Crash("a menu does not offer it"); if (Has(all, m.Info.FileGuid)) offered++;
                if (setting.Items.Count != all.Count || labels.ItemDescriptions.Count != all.Count || ((IEnumerable<object>)setting.Items).Count(i => ((dynamic)i).Default) != 1) throw Crash("the menu lists do not match");
            }
            foreach (string screen in Screens) foreach (dynamic look in Am.GetEbx(Own(screen)).Objects.Where(o => o.GetType().Name == "PlanetLevelAssetLookupEntityData")) { var names = ((IEnumerable<object>)look.LevelLookupData).Select(x => (string)((dynamic)x).LevelKey).ToList(); if (names.Contains(key) != names.Contains(KeyOf(m.From.Name))) throw Crash("a menu does not know its planet"); }
        }
        if (offered == 0) throw Crash("no offline menu would offer it");
    }
}
