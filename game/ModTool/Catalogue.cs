// The list of everything in the game that can be placed on a map, with friendly groups worked out from the game's own file names.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Frosty.Core;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json;

static class Catalogue
{
    public const int Format = 2;
    static AssetManager Am => Game.Am;
    sealed class Item { public string name, mesh, cat, sub, planet = ""; public int[] maps; public float[] size; [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] shaders; [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string why; [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool simple; [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool leaves; }

    static bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);

    // Not scenery, or only there to help the game.
    static bool Helper(string name)
    {
        string last = name.Substring(name.LastIndexOf('/') + 1);
        return Has(last, "occlu|shadow|proxy|colli[sd]|blocker|dummy|placeholder|invisible|enlighten|lightprobe|raycast|_portal|killvolume|^fx_|_fx(_|$)|meshp_|_hologram|cutscene|cinematic|_criterion|_test(_|$)|lightblock|_volume(_|$)|navmesh|debugmesh|_gi(_|$)|_uw(_|$)")
            || Has(name, "^fx/|^characters/|^gameplay/(equipment|kits|abilities|characters|pickups|prefabs)/|^cinematics/|^ai/|^lighting/|^placeholders/|^ui/|/fx/|/cinematics?/|/cards/|/frontend/|/healthstatecollision|/lightmeshes?/|^addons/");
    }

    // Words of the name, so that "light" doesn't match "Lightsaber" or "Flight".
    static HashSet<string> Words(string s) => new HashSet<string>(Regex.Matches(s, "[A-Z]+(?![a-z])|[A-Z]?[a-z]+").Cast<Match>().Select(m => m.Value.ToLower()));
    static bool Any(HashSet<string> w, string list) => list.Split(' ').Any(x => w.Contains(x) || w.Contains(x + "s"));

    static (string, string) Group(string name)
    {
        string last = name.Substring(name.LastIndexOf('/') + 1), p = name.ToLower(); var w = Words(last); var all = Words(name.Replace("ToBeDeleted_TempInTransition", "")); bool nature = p.Contains("/nature/") && !Has(last, "interior|addon_|addontree|cables|_wires|hangarsnow|mazcastle_|scrapmetal") && !(Has(p, "temple/") && !Any(w, "vine ivy plant root tree bush rock moss grass leaf leaves fern log"));
        if (Any(w, "backdrop bd skybox planet moon billboard horizon vista matte") || p.Contains("backdrop") || p.Contains("/planet") || (Any(w, "cloud") && !Any(w, "car") && !Has(name, "clouds_0"))) return ("Backdrops", Any(all, "cloud") ? "Clouds" : Any(all, "planet moon") ? "Planets" : "Far away scenery");
        if (Any(w, "decal") || p.Contains("decals/")) return ("Decals", Any(w, "sign logo text number symbol") ? "Signs" : Any(w, "dirt dust leak stain rust damage crack scorch burn") ? "Dirt and damage" : "Other decals");
        if (p.StartsWith("gameplay/vehicles/") || p.Contains("/landmarks/") || Any(w, "atst atat aat mtt laat xwing ywing awing bwing starfighter speeder speederbike landspeeder sandcrawler skiff fighter bomber freighter cruiser destroyer frigate corvette shuttle walker tank falcon transport podracer"))
        {
            if (!nature) return ("Vehicles", Has(name, "/capital/|/corvette/|stardestroyer|cruiser|frigate|venator|dreadn") ? "Large ships" : Has(name, "/ground/|/stationary/|speeder|skiff|crawler|walker|tank|at-?[sa]t|aat|mtt|turret|ski") ? "Ground" : Has(name, "/air/|wing|fighter|shuttle|falcon|bomber|transport|laat|ship|interceptor|slave|tie") ? "Aircraft" : "Other vehicles");
        }
        if (Any(w, "tree trunk pine palm mangrove wroshyr sapling branch") && !Any(w, "house interior addon pipe railing beam lamp light bulb platform hut") && !p.Contains("/architecture/")) return ("Nature", "Trees");
        if (Any(w, "bush fern grass plant ivy vine leaf leaves foliage flower shrub weed reed moss mushroom fungus shrubbery hedge lily cactus thorn algae seaweed coral kelp undergrowth petal") && (nature || !p.Contains("/architecture/") || Any(w, "ivy vine bush hedge plant"))) return ("Nature", Any(w, "mushroom fungus") ? "Mushrooms" : "Plants");
        if (Any(w, "log root stump twig driftwood wood stick") && nature) return ("Nature", "Logs and roots");
        if (!Has(last, "cables|_wires|hangarsnow|mazcastle_") && Any(w, "rock boulder cliff stone pebble stalactite stalagmite cave canyon ravine crystal rockwall rockcluster mountain gravel") && (nature || !p.Contains("/architecture/")) || nature && Any(w, "arch mesa spire")) return ("Nature", Any(w, "crystal") ? "Crystals" : Any(w, "cave") ? "Caves" : "Rocks");
        if (!Has(last, "cables|hangarsnow") && Any(w, "ice snow icicle glacier snowpile icewall")) return ("Nature", "Ice and snow");
        if (nature) return ("Nature", Any(w, "ground terrain dirt mud sand dune mound soil patch beach") ? "Ground" : Any(w, "water waterfall river puddle") ? "Water" : Has(last, "rock|cliff|stone") ? "Rocks" : Has(last, "tree") ? "Trees" : Has(last, "plant|leaf|fern|grass|bush") ? "Plants" : "Other nature");
        if (Any(w, "lamp light lantern spotlight floodlight streetlight lightpole chandelier torch candle ceilinglight walllight neon")) return ("Lights", Any(w, "wall") ? "Wall lights" : Any(w, "ceiling roof") ? "Ceiling lights" : Any(w, "floor street pole flood stand") ? "Standing lights" : "Other lights");
        if (Has(p, "/architecture/|temple/|treegiant") || Any(w, "building house hut tower wall floor ceiling roof door gate doorway window stair staircase pillar column bridge platform catwalk corridor hallway room balcony railing fence ramp hangar bunker trench facade"))
        {
            string s = Any(w, "door gate doorway doorframe hatch blastdoor elevator") ? "Doors" : Any(w, "window glass") ? "Windows" : Any(w, "stair staircase steps ramp ladder") ? "Stairs and ramps" : Any(w, "pillar column support beam strut girder arch truss") ? "Pillars and beams" : Any(w, "railing rail fence barrier handrail") ? "Railings and fences"
                : Any(w, "bridge catwalk walkway platform balcony") ? "Bridges and platforms" : Any(w, "roof ceiling dome") ? "Roofs and ceilings" : Any(w, "floor ground road street pavement tile pad") ? "Floors and roads" : Any(w, "wall facade panel cladding trim corner") ? "Walls" : Any(w, "building house hut tower bunker palace temple base") ? "Whole buildings"
                : Any(w, "pipe cable duct vent tube wire") ? "Pipes and cables" : Has(last, "interior|hallway|corridor|room|hangar") ? "Interior parts" : "Building parts";
            return ("Buildings", s);
        }
        string q = Any(w, "crate box container case chest cargo pallet") ? "Crates" : Any(w, "barrel drum canister tank keg jar vase pot basket bottle cylinder") ? "Barrels and pots" : Any(w, "cable pipe wire hose tube duct vent") ? "Pipes and cables" : Any(w, "console computer screen monitor terminal panel display keypad holotable hologram") ? "Consoles and screens"
            : Any(w, "chair table bench bed shelf desk seat stool couch sofa locker cabinet rug carpet curtain cupboard throne") ? "Furniture" : Any(w, "droid astromech protocol robot r2 r5 bb8 gonk mousedroid") || p.Contains("_droids/") ? "Droids" : Any(w, "blaster rifle weapon gun helmet armor ammo grenade turret cannon missile bomb torpedo") ? "Weapons and gear"
            : Any(w, "statue sculpture idol monument totem") ? "Statues" : Any(w, "flag banner cloth tarp fabric tent canvas sail awning rope net") ? "Cloth and flags" : Any(w, "debris rubble wreck scrap junk broken ruin damaged destroyed trash") ? "Debris" : Any(w, "sign signpost poster billboard") ? "Signs"
            : Any(w, "generator machine engine fan reactor antenna dish pump crane vaporator moisture satellite radar conveyor lift charger battery") ? "Machines" : Any(w, "barrier barricade sandbag cover fence railing") ? "Barriers" : Any(w, "food fruit cup plate bowl meat bread tool bucket toolbox book") ? "Small things" : p.Contains("/livingworld/") ? "Animals" : "Other props";
        return ("Props", q);
    }

    static readonly string[] order = { "Nature", "Buildings", "Props", "Lights", "Vehicles", "Decals", "Backdrops" };
    // Names of places in file names -> what people call them.
    static readonly (string pattern, string planet)[] planets = {
        ("yavin", "Yavin 4"), ("hoth", "Hoth"), ("endor|forestbase|forestburnt", "Endor"), ("tatooine|mos_?eisley|jabba", "Tatooine"), ("jakku", "Jakku"), ("takodana", "Takodana"), ("starkiller", "Starkiller Base"), ("kamino", "Kamino"), ("naboo|theed", "Naboo"), ("kashyyyk", "Kashyyyk"), ("bespin|cloudcity", "Bespin"), ("crait", "Crait"),
        ("kessel", "Kessel"), ("geonosis", "Geonosis"), ("felucia", "Felucia"), ("scarif", "Scarif"), ("vardos", "Vardos"), ("pillio", "Pillio"), ("sullust|volcanic", "Sullust"), ("death_?star", "Death Star II"), ("fondor", "Fondor"), ("ajan_?kloss|paintball", "Ajan Kloss"), ("mc85", "MC85 Star Cruiser"), ("mustafar", "Mustafar"), ("athulla", "Athulla") };
    static string Planet(string text) { foreach (var (pattern, planet) in planets) if (Has(text, pattern)) return planet; return ""; }

    // The campaign's levels are named by mission.
    static readonly Dictionary<string, string> story = new Dictionary<string, string> { { "end", "Endor" }, { "fon", "Fondor" }, { "pil", "Pillio" }, { "var", "Vardos" }, { "nab", "Naboo" }, { "tak", "Takodana" }, { "bes", "Bespin" }, { "sul", "Sullust" }, { "jak", "Jakku" }, { "lib", "Prologue" }, { "ath", "Athulla" }, { "sta", "Starkiller Base" } };

    // Which map a bundle belongs to; null for shared ones.
    static Func<int, string> Places()
    {
        var levels = Am.EnumerateEbx("LevelData").Where(e => !e.Name.Contains("RootLevel") && !e.Name.EndsWith("/Frontend")).Select(e => (dir: "win32/" + e.Name.Substring(0, e.Name.LastIndexOf('/') + 1).ToLower(), name: e.Name.Substring(e.Name.LastIndexOf('/') + 1))).ToList(); var known = new ConcurrentDictionary<int, string>();
        return b => known.GetOrAdd(b, id =>
        {
            string n = Am.GetBundleEntry(id).Name.ToLower(); foreach (var (dir, name) in levels) if (n.StartsWith(dir)) return name;
            var m = Regex.Match(n, @"levels/sp/(?:a\d/)?m\d([a-z]{3})(?:/|$)"); return m.Success && story.TryGetValue(m.Groups[1].Value, out var s) ? "Story: " + s : null;
        });
    }

    public static void List(string output)
    {
        var place = Places(); var ids = new HashSet<Guid>(Am.EnumerateEbx().Where(GameAssets.IsModel).Select(e => e.Guid)); var always = GameAssets.Always;
        var todo = Am.EnumerateEbx("ObjectBlueprint").Where(e => !Helper(e.Name) && e.EnumerateDependencies().Any(ids.Contains) && e.Bundles.Any(b => place(b) != null || always.Contains(b))).ToList();
        var found = new ConcurrentBag<(Item item, HashSet<(Guid, int)> need, string[] maps)>(); int done = 0, bad = 0; Game.Progress(10, "Looking at " + todo.Count + " objects");
        var ready = GameAssets.Textures; Parallel.ForEach(todo, e =>
        {
            int n = System.Threading.Interlocked.Increment(ref done); if (n % 1000 == 0) lock (found) Game.Progress(10 + 80 * n / todo.Count, "Looking at objects");
            try
            {
                var asset = Am.GetEbx(e, true); string why = GameAssets.Never(e, asset); if (why == "It is not plain scenery." || why == "It has no model.") return;
                var mesh = (EbxAssetEntry)Game.Target(((dynamic)asset.RootObject).Object.Internal.Mesh); if (!GameAssets.IsModel(mesh)) return; var need = Shaders.Of(mesh); if (need.Count == 0) return;
                var maps = e.Bundles.Select(place).Where(m => m != null).Distinct().ToArray(); var (cat, sub) = Group(e.Name); string planet = Planet(e.Name);
                if (planet == "") { var on = maps.Select(m => Planet(m)).Distinct().ToList(); if (on.Count == 1) planet = on[0]; }
                found.Add((new Item { name = e.Name, mesh = mesh.Name, cat = cat, sub = sub, planet = planet, size = Size(mesh), why = why, simple = why == null && Simple(mesh, false), leaves = why == null && Simple(mesh, true) && !Simple(mesh, false) }, need, maps));
            }
            catch (Exception x) { System.Threading.Interlocked.Increment(ref bad); Console.Error.WriteLine($"Skipped {e.Name}: {x.Message}"); }
        });
        Game.Progress(92, "Saving the list");
        var names = found.SelectMany(f => f.maps).Distinct().OrderBy(m => m.StartsWith("Story")).ThenBy(m => m, StringComparer.Ordinal).ToList(); var shaders = found.Where(f => f.item.why == null).SelectMany(f => f.need).Select(Shaders.Name).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var at = shaders.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i); foreach (var (item, need, maps) in found) { item.maps = maps.Select(m => names.IndexOf(m)).OrderBy(i => i).ToArray(); if (item.why == null) item.shaders = need.Select(s => at[Shaders.Name(s)]).Distinct().OrderBy(i => i).ToArray(); }
        var list = found.Select(f => f.item).OrderBy(i => Array.IndexOf(order, i.cat)).ThenBy(i => i.sub, StringComparer.Ordinal).ThenBy(i => i.name.Substring(i.name.LastIndexOf('/') + 1), StringComparer.OrdinalIgnoreCase).ThenBy(i => i.name, StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))); File.WriteAllText(output, JsonConvert.SerializeObject(new { format = Format, game = App.FileSystem.Head, maps = names, categories = order, shaders, list }));
        Game.Progress(100, $"{list.Count} objects, {list.Count(i => i.why == null)} of them for other maps" + (bad > 0 ? $", {bad} could not be read" : ""));
    }

    static bool Simple(EbxAssetEntry mesh, bool leaves) { try { new Lookalike(mesh, leaves); return true; } catch (Exception) { return false; } }

    // Width, height and depth in metres. A model file starts with its lowest and highest corner.
    static float[] Size(EbxAssetEntry mesh)
    {
        var res = Am.GetResEntry(mesh.Name.ToLower()); if (res == null || res.ResType != (uint)ResourceType.MeshSet) return null; var d = Game.ReadAll(Am.GetRes(res)); var s = new float[3];
        for (int k = 0; k < 3; k++) { s[k] = (float)Math.Round(BitConverter.ToSingle(d, 16 + k * 4) - BitConverter.ToSingle(d, k * 4), 2); if (float.IsNaN(s[k]) || s[k] < 0 || s[k] > 100000) return null; }
        return s;
    }
}
