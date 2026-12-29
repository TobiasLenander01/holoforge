// DOES NOT WORK in the released game (lab run 6): the objects arrive in the map, but a list of commands does nothing, even when it is started by hand.
// Kept for now because it is only used when an edits file has "settings". See terrain-fix-progress.md, section 20.
// Changes settings of the game's engine while a map is loaded, such as how sharp it paints the ground. No file of the game holds the settings
// of the ground, but a map can run console commands by itself: a delay that starts with the map sends an event to a list of commands.
// Maps of the game do the same, for example S9/Paintball/Levels/MP/Paintball_01/Setup with a setting of the sky.
// The objects sit in a layer, but their link sits in the level that the layer belongs to: none of the 7630 layers of the game has links of its own,
// and all 183 delays that start by themselves in 8 of its maps are linked from there. In a layer the game never sees the link (test mods 28 and 30).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;

static class EngineSettings
{
    const string Example = "Cinematics/Prefabs/Logic/DisableDOF"; // a file of the game with exactly these two objects and the link between them
    static readonly Regex Command = new Regex(@"^(?:(\d+(?:\.\d+)?): )?(both )?([A-Za-z]+\.[A-Za-z0-9]+ [A-Za-z0-9_.\-]+)$");

    // commands: "VisualTerrain.TextureClodEnable 0", or with seconds to wait first: "8: VisualTerrain.TextureClodEnable 0".
    // Everything happens on the player's side, or on both sides (player and server, as in the game's own DisableDOF) with the word "both": "8: both VisualTerrain.X 0".
    public static void Add(ExportContext c, IEnumerable<string> commands)
    {
        var list = commands.Select(t => (text: t, m: Command.Match(t ?? ""))).ToList(); if (list.Count == 0) return; foreach (var (text, m) in list) if (!m.Success) throw new Exception("This is not a setting with a value: " + text);
        // The part with the land loads together with the map, whatever the game mode.
        string file = Land(c) ?? throw new Exception("The part of this map with its land was not found."), holder = c.scene.level; var asset = c.Open(file); int was = asset.Objects.Count(); var made = new List<(object wait, object run)>();
        var level = c.Open(holder); if (!Holds(level, asset.FileGuid)) throw new Exception("The level of this map does not hold the part with its land."); dynamic root = level.RootObject; int links = root.EventConnections.Count;
        PointerRef To(dynamic o) => new PointerRef(new EbxImportReference { FileGuid = asset.FileGuid, ClassGuid = ((AssetClassGuid)o.GetInstanceGuid()).ExportedGuid });
        foreach (var group in list.GroupBy(x => (at: x.m.Groups[1].Success ? float.Parse(x.m.Groups[1].Value, CultureInfo.InvariantCulture) : 0f, both: x.m.Groups[2].Success)).OrderBy(g => g.Key.at).ThenBy(g => g.Key.both))
        {
            var like = Game.Load(Example); dynamic link = Exporter.Clone(((dynamic)like.RootObject).EventConnections[0]);
            dynamic wait = New(asset, like, "DelayEntityData", false, group.Key.both), run = New(asset, like, "ConsoleCommandEntityData", true, group.Key.both); wait.Delay = group.Key.at;
            run.Commands.Clear(); foreach (var x in group) run.Commands.Add(new CString(x.m.Groups[3].Value));
            link.Source = To(wait); link.Target = To(run); link.TargetType = Enum.Parse(link.TargetType.GetType(), group.Key.both ? "EventConnectionTargetType_ClientAndServer" : "EventConnectionTargetType_Client"); root.EventConnections.Add(link); made.Add((wait, run));
        }
        for (int i = was; i < was + 2 * made.Count; i++) c.Allow(file, "+" + i); c.Allow(holder, c.IndexOf(level, level.RootObject) + ".EventConnections");
        Check(asset, level, links, made); c.Note($"{list.Count} engine setting{(list.Count == 1 ? "" : "s")}");
    }

    static string Land(ExportContext c)
    {
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1); var level = Game.Am.GetEbxEntry(c.scene.level);
        return Game.Am.EnumerateEbx("LayerData").Where(e => e.Name.StartsWith(home, StringComparison.OrdinalIgnoreCase) && e.Bundles.Any(level.Bundles.Contains)).FirstOrDefault(e => Game.Load(e.Name).Objects.Any(o => o.GetType().Name == "TerrainEntityData"))?.Name;
    }

    static bool Holds(EbxAsset level, Guid layer) => level.Objects.Any(o => o.GetType().Name == "LayerReferenceObjectData" && ((PointerRef)((dynamic)o).Blueprint) is var p && p.Type == PointerRefType.External && p.External.FileGuid == layer);

    static object New(EbxAsset asset, EbxAsset like, string type, bool gets, bool both)
    {
        dynamic o = Exporter.Clone(like.Objects.First(x => x.GetType().Name == type)); Guid id = Utils.GenerateDeterministicGuid(asset.Objects, (Type)o.GetType(), asset.FileGuid);
        o.SetInstanceGuid(new AssetClassGuid(id, -1)); o.Realm = Enum.Parse(o.Realm.GetType(), both ? "Realm_ClientAndServer" : "Realm_Client"); o.Flags = Flags(id, gets, both); asset.AddObject(o); ((dynamic)asset.RootObject).Objects.Add(new PointerRef((object)o)); return o;
    }

    // Checked in 365 objects of these two types in the game: 25 bits come from the id (seen wherever the id is written out), and the next two say on which side events reach the object (1 = client, 2 = server).
    static uint Flags(Guid id, bool gets, bool both) { var b = id.ToByteArray(); return (gets ? (both ? 3u : 1u) << 25 : 0) | (uint)((b[3] & 1) << 24 | b[2] << 16 | b[1] << 8 | b[0]); }

    static void Check(EbxAsset asset, EbxAsset level, int before, List<(object wait, object run)> made)
    {
        var bad = new Exception("The engine settings could not be added safely, so no mod was made."); dynamic root = level.RootObject; if (root.EventConnections.Count != before + made.Count || ((dynamic)asset.RootObject).EventConnections.Count != 0) throw bad; int at = before;
        bool Is(PointerRef p, AssetClassGuid id) => p.Type == PointerRefType.External && p.External.FileGuid == asset.FileGuid && p.External.ClassGuid == id.ExportedGuid;
        foreach (var (w, r) in made)
        {
            dynamic wait = w, run = r, link = root.EventConnections[at++]; AssetClassGuid a = wait.GetInstanceGuid(), b = run.GetInstanceGuid(); if (!a.IsExported || !b.IsExported || a.ExportedGuid == b.ExportedGuid || asset.Objects.Count(o => { AssetClassGuid g = ((dynamic)o).GetInstanceGuid(); return g.ExportedGuid == a.ExportedGuid || g.ExportedGuid == b.ExportedGuid; }) != 2) throw bad;
            if (!Is((PointerRef)link.Source, a) || !Is((PointerRef)link.Target, b) || (int)link.SourceEvent.Id != 0x0b87df4b || (int)link.TargetEvent.Id != 0x20d14a5a) throw bad;
            if (!(bool)wait.AutoStart || (bool)wait.RunOnce || (float)wait.Delay < 0 || wait.TimeDeltaType.ToString() != "TimeDeltaType_World" || wait.Realm.ToString() != run.Realm.ToString() || !run.Realm.ToString().StartsWith("Realm_Client") || run.Commands.Count == 0 || (string)run.DynamicCommand != "") throw bad;
        }
    }
}
